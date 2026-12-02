// SPDX-License-Identifier: MIT
using System.Globalization;
using Plakette.Core.Data;
using Plakette.Core.Format;
using Plakette.Core.Model;
using Plakette.Core.Printing;
using Plakette.Core.Rendering;
using Plakette.Core.Resources;

namespace Plakette.Core.Catalog;

/// <summary>
/// Ein Befund der Etikett-Prüfung (E9) mit Ort und, wo möglich, einer Behebung („Beheben“).
/// </summary>
/// <param name="Severity">Fehler (so wird nicht oder falsch gedruckt) oder Warnung (druckbar, vermutlich nicht gemeint).</param>
/// <param name="Code">Feste Kennung der Regel, z. B. „check.barcode.quietZone“ (Befunde des Formats behalten ihren Code).</param>
/// <param name="Message">Meldung in der Sprache der Oberfläche.</param>
/// <param name="ItemId">Objekt; null = Etikett.</param>
public sealed record LabelCheckIssue(IssueSeverity Severity, string Code, string Message, string? ItemId = null)
{
    /// <summary>Datenquelle (Variable, Funktion, Datenbank); null = keine.</summary>
    public string? DataSource { get; init; }

    /// <summary>Behebung: ändert das Dokument (sucht das Objekt über die Kennung) und meldet, ob sich etwas geändert hat.</summary>
    public Func<LabelDocument, bool>? Fix { get; init; }

    /// <summary>Was „Beheben“ tut, in der Sprache der Oberfläche; null = keine Behebung.</summary>
    public string? FixText { get; init; }

    /// <summary>Lässt sich der Befund automatisch beheben?</summary>
    public bool CanFix => Fix is not null;
}

/// <summary>Einstellungen der Etikett-Prüfung.</summary>
public sealed class LabelCheckOptions
{
    /// <summary>Katalog für den Vergleich mit der gewählten Etikettenvorlage; null = ohne.</summary>
    public StockCatalog? Catalog { get; init; }

    /// <summary>Eingerichtete Drucker (Auflösung des gebundenen Druckers); leer = ohne.</summary>
    public IReadOnlyList<PrinterDefinition> Printers { get; init; } = [];

    /// <summary>Umgebung der Daten (Sondervariablen, Datenbanken für die Prüfung aller Datensätze); null = keine.</summary>
    public DataContext? Context { get; init; }

    /// <summary>Uhr für Datum/Uhrzeit.</summary>
    public IClock Clock { get; init; } = SystemClock.Instance;

    /// <summary>Werte der Abfragen (sonst die Standardwerte).</summary>
    public IReadOnlyDictionary<string, string>? PromptValues { get; init; }

    /// <summary>Alle Datensätze der Datenbanken prüfen (Barcode-Inhalt gültig für jeden Datensatz).</summary>
    public bool CheckRecords { get; init; } = true;

    /// <summary>Höchstzahl der geprüften Datensätze bzw. Etiketten.</summary>
    public int MaxRecords { get; init; } = 2000;

    /// <summary>Die Prüfregeln des Formats (<see cref="LabelValidator.Validate"/>) mit aufnehmen.</summary>
    public bool IncludeValidation { get; init; } = true;
}

/// <summary>
/// Etikett-Prüfung (E9, Kapitel 14 UI-922/UI-923, IC-440): findet, was beim Druck schiefgeht oder am Scanner auffällt –
/// Schrift zu klein für die Auflösung, Ruhezone verletzt, Modul unter 0,25 mm, Objekt außerhalb des Druckbereichs,
/// Barcode-Inhalt ungültig für einzelne Datensätze, sich überdeckende Barcodes, schlechter Kontrast (invertiert, auf
/// dunkler Fläche, zu helle Farbe), abweichende Maße der Etikettenvorlage, falsche Auflösung für den Drucker, nicht
/// druckbare Einstellungen und alle Fehler am Objekt. Geprüft wird, was gedruckt wird: die Hauptseite des ersten
/// Etiketts mit der Anordnung des Drucks (<see cref="LabelArrangement"/>, Vorschau = Druck).
/// </summary>
public static partial class LabelCheck
{
    /// <summary>Kleinste lesbare Schrifthöhe in Druckerpunkten (darunter ist ein Zeichen nur noch ein Fleck).</summary>
    public const int MinReadableFontDots = 12;

    /// <summary>Kleinste Modulbreite in mm, die Scanner zuverlässig lesen.</summary>
    public const double MinModuleMm = 0.25;

    /// <summary>Prüft das Dokument; die Befunde in fester Reihenfolge (Fehler zuerst, dann nach Objekten in Zeichenreihenfolge).</summary>
    public static IReadOnlyList<LabelCheckIssue> Run(LabelDocument document, LabelCheckOptions? options = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(document);
        options ??= new LabelCheckOptions();
        var run = new CheckRun(document, options, ct);
        run.Execute();
        return run.Issues.OrderBy(i => i.Severity == IssueSeverity.Error ? 0 : 1).ToList();
    }

    /// <summary>Wendet die Behebung eines Befunds an; false, wenn es keine gibt oder sich nichts geändert hat.</summary>
    public static bool Apply(LabelDocument document, LabelCheckIssue issue)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(issue);
        return issue.Fix?.Invoke(document) ?? false;
    }

    /// <summary>Wendet alle Behebungen an; die Zahl der behobenen Befunde.</summary>
    public static int ApplyAll(LabelDocument document, IEnumerable<LabelCheckIssue> issues)
    {
        ArgumentNullException.ThrowIfNull(issues);
        return issues.Count(issue => Apply(document, issue));
    }

    private static string Format(string pattern, params object[] args) => string.Format(CultureInfo.CurrentCulture, pattern, args);

    private static string Mm(double mm) => Math.Round(mm, 2).ToString("0.##", CultureInfo.CurrentCulture);

    /// <summary>Das Objekt mit der Kennung im ersten Etikett der Datei; null, wenn es fehlt.</summary>
    internal static LabelItem? FindItem(LabelDocument document, string id) => ItemTree.Find(document.PrimaryLabel, id)?.Item;

    /// <summary>Ein Lauf der Prüfung über ein Dokument.</summary>
    private sealed partial class CheckRun(LabelDocument document, LabelCheckOptions options, CancellationToken ct)
    {
        private readonly HashSet<string> _failed = new(StringComparer.Ordinal);
        private int _dpi = 203;

        public List<LabelCheckIssue> Issues { get; } = [];

        private void Add(LabelCheckIssue issue) => Issues.Add(issue);

        public void Execute()
        {
            var label = document.PrimaryLabel;
            var setup = label.Setup ?? new LabelSetup();
            _dpi = Units.SupportedDpi.Contains(setup.Dpi) ? setup.Dpi : 203;

            if (options.IncludeValidation)
                foreach (var issue in LabelValidator.Validate(document).Where(i => i.LabelId is null || i.LabelId == label.Id))
                    Add(new LabelCheckIssue(issue.Severity, issue.Code, issue.Message, issue.ItemId) { DataSource = issue.DataSource });
            foreach (var path in PrintSupport.Unsupported(document))
                Add(new LabelCheckIssue(IssueSeverity.Error, "check.print.unsupported", Format(PrintStrings.Print_Zpl_SettingNotYetSupported, path)));
            CheckSetup(label, setup);

            var engine = new LabelDataEngine(document, options.PromptValues ?? new Dictionary<string, string>(), new Dictionary<string, long>(), options.Clock, options.Context);
            ResolvedLabel data;
            try
            {
                foreach (var error in engine.Validate())
                {
                    if (error.ItemId is { } id)
                    {
                        if (_failed.Add(id)) Add(new LabelCheckIssue(IssueSeverity.Error, "check.item.error", ItemMessage(id, error.Message), id));
                    }
                    else if (error.VariableName is { } name && !AskedAtPrint(name, error.Message))
                        Add(new LabelCheckIssue(IssueSeverity.Error, "check.data.error", error.Message) { DataSource = name });
                }
                data = engine.Resolve(0);
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
            {
                Add(new LabelCheckIssue(IssueSeverity.Error, "check.data.error", ex.Message));
                return;
            }

            using (Rendering.Images.ImageContext.Enter(document))
            {
                try
                {
                    using var arrangement = LabelArrangement.Arrange(document, data, RenderTarget.Print);
                    CheckItems(setup, arrangement.Items);
                }
                catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or InsufficientMemoryException)
                {
                    Add(new LabelCheckIssue(IssueSeverity.Error, "check.item.error", ex.Message));
                }
                if (options.CheckRecords) CheckRecords(engine);
            }
        }

        /// <summary>Pflichteingaben ohne Standardwert sind kein Befund: der Druckdialog fragt sie ab.</summary>
        private bool AskedAtPrint(string name, string message)
        {
            var prompt = document.Variables.OfType<PromptVariable>().FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));
            return prompt is { Required: true } && string.IsNullOrWhiteSpace(prompt.DefaultValue)
                   && message == Format(Strings.Data_Prompt_Required, prompt.Name ?? "");
        }

        private string ItemMessage(string id, string message)
        {
            var item = FindItem(document, id);
            string name = item is null ? id : string.IsNullOrWhiteSpace(item.Name) ? ItemKinds.MessageName(item) : item.Name;
            return Format(Strings.Data_Item_ContentError, name, message);
        }

        private static string Name(LabelItem item) => string.IsNullOrWhiteSpace(item.Name) ? ItemKinds.MessageName(item) : item.Name;

        // ================= Etikett =================

        private void CheckSetup(LabelDefinition label, LabelSetup setup)
        {
            // Maße passen nicht mehr zur gewählten Etikettenvorlage (OB-153, UI-744)
            if (label.StockId is { } stockId && options.Catalog?.Find(stockId) is { } stock && !StockLayout.Matches(setup, stock))
            {
                Add(new LabelCheckIssue(IssueSeverity.Warning, "check.stock.mismatch", Format(CatalogStrings.Catalog_Check_StockMismatch, stock.DisplayName))
                {
                    FixText = CatalogStrings.Catalog_Check_FixRevertStock,
                    Fix = doc =>
                    {
                        StockLayout.Apply(doc.PrimaryLabel, stock);
                        return true;
                    },
                });
            }
            // Auflösung des gebundenen Druckers
            if (setup.Printer?.PrinterId is { } printerId
                && options.Printers.FirstOrDefault(p => string.Equals(p.Id, printerId, StringComparison.OrdinalIgnoreCase)) is { } printer
                && Units.SupportedDpi.Contains(printer.Dpi) && printer.Dpi != setup.Dpi
                && !IgnoresLabelDpi(setup, printer))
            {
                int dpi = printer.Dpi;
                Add(new LabelCheckIssue(IssueSeverity.Warning, "check.printer.dpi", Format(CatalogStrings.Catalog_Check_PrinterDpi, setup.Dpi, printer.Name, dpi))
                {
                    FixText = Format(CatalogStrings.Catalog_Check_FixDpi, dpi),
                    Fix = doc =>
                    {
                        if (doc.PrimaryLabel.Setup.Dpi == dpi) return false;
                        doc.PrimaryLabel.Setup.Dpi = dpi;
                        return true;
                    },
                });
            }
        }

        /// <summary>
        /// Spezifikation 0.3 §7 C14: Druckt das Etikett auf <paramref name="printer"/> in einer Sprache, für die das dpi des
        /// Etiketts nichts über den Druck sagt (Brother P-touch: immer 180 dpi)? Aufgelöst wie beim Druck: ein Drucker mit
        /// ZPL (Standard) übernimmt die Bindung des Etiketts, sonst gilt seine eigene Sprache.
        /// </summary>
        private static bool IgnoresLabelDpi(LabelSetup setup, PrinterDefinition printer)
        {
            var language = Printing.Languages.PrinterLanguages.Fixed(printer) ?? setup.Printer?.Language;
            return language is { } resolved && Printing.Languages.BrotherPtLanguage.IgnoresLabelDpi(resolved);
        }
    }
}
