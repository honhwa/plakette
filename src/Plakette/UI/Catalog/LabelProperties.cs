// SPDX-License-Identifier: MIT
using System.Reflection;
using Plakette.Core.Catalog;
using Plakette.Core.Format;
using Plakette.Core.Model;
using Plakette.Core.Printing;
using Plakette.Core.Settings;

namespace Plakette.UI.Catalog;

/// <summary>
/// Die Eigenschaften eines Etiketts als Kopie zum Bearbeiten (UI-735): Assistent für neue Etiketten und Dialog
/// „Etiketteigenschaften“ arbeiten an denselben Daten – Einrichtung (Größe, Material, Papier, Layout, Stil, Drucker) und
/// Angaben (Name, Beschreibung, Autor, Kommentare, Etikettenvorlage). „OK“ bzw. „Fertig“ übernimmt alles auf einmal.
/// </summary>
internal sealed class LabelProperties
{
    /// <summary>Kopie eines Etiketts (nur Einrichtung und Angaben, ohne Seiten).</summary>
    public LabelProperties(LabelDefinition label, PlaketteSettings settings, StockCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(label);
        Settings = settings;
        Catalog = catalog;
        Label = Clone(label);
    }

    /// <summary>Die bearbeitete Kopie.</summary>
    public LabelDefinition Label { get; }

    /// <summary>Einrichtung der Kopie.</summary>
    public LabelSetup Setup => Label.Setup;

    /// <summary>Die Einstellungen (Drucker, Einheit).</summary>
    public PlaketteSettings Settings { get; }

    /// <summary>Der Etikettenkatalog.</summary>
    public StockCatalog Catalog { get; }

    /// <summary>Eine Angabe hat sich geändert (Seiten zeigen sie neu).</summary>
    public event Action? Changed;

    /// <summary>Die Anzeigeeinheit (des Etiketts, sonst der Einstellungen).</summary>
    public DisplayUnit Unit => DisplayUnits.Effective(Setup, Settings.Unit);

    /// <summary>Auflösung des Etiketts.</summary>
    public int Dpi => Units.SupportedDpi.Contains(Setup.Dpi) ? Setup.Dpi : 203;

    /// <summary>Ändert die Kopie und meldet es.</summary>
    public void Change(Action<LabelDefinition> change)
    {
        ArgumentNullException.ThrowIfNull(change);
        change(Label);
        Changed?.Invoke();
    }

    /// <summary>Die gewählte Etikettenvorlage im Katalog; null = keine bzw. nicht (mehr) im Katalog.</summary>
    public LabelStock? Stock => Catalog.Find(Label.StockId);

    /// <summary>Passen die Maße nicht mehr zur gewählten Vorlage (UI-744, OB-153)?</summary>
    public bool StockMismatch => Stock is { } stock && !StockLayout.Matches(Setup, stock);

    /// <summary>Der gebundene Drucker aus den Einstellungen; null = keiner (Drucker des Programms).</summary>
    public PrinterDefinition? Printer =>
        Setup.Printer?.PrinterId is { } id ? Settings.Printers.FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase)) : null;

    /// <summary>Ist es ein Beleg mit variabler Länge (UI-743, UI-761)?</summary>
    public bool IsReceipt => Setup.VariableLength is not null;

    /// <summary>
    /// Bindet das Etikett an einen Drucker (null = Drucker des Programms) und übernimmt dessen Auflösung; mit
    /// <paramref name="fallbackToRoll"/> fällt die Seitengröße auf „Rolle“ zurück (UI-742).
    /// </summary>
    public void SetPrinter(PrinterDefinition? printer, bool fallbackToRoll) => Change(label =>
    {
        var setup = label.Setup;
        if (printer is null)
        {
            if (setup.Printer is { } binding)
            {
                binding.PrinterId = null;
                binding.PrinterName = null;
                if (binding.IsEmpty()) setup.Printer = null;
            }
        }
        else
        {
            setup.Printer ??= new PrinterBinding();
            setup.Printer.PrinterId = printer.Id;
            setup.Printer.PrinterName = printer.Name;
            if (Units.SupportedDpi.Contains(printer.Dpi)) setup.Dpi = printer.Dpi;
        }
        if (fallbackToRoll && setup.Paper is { Kind: PaperKind.Sheet } paper)
        {
            paper.Kind = PaperKind.Roll;
            paper.FormatName = null;
            paper.WidthMm = null;
            paper.HeightMm = null;
        }
    });

    /// <summary>Rolle (Seitengröße folgt dem Etikett) oder Blatt (feste Seite, Standard A4).</summary>
    public void SetPaperKind(PaperKind kind) => Change(label =>
    {
        var paper = label.Setup.Paper ??= new PaperSettings();
        paper.Kind = kind;
        if (kind == PaperKind.Sheet)
        {
            if (paper.WidthMm is null || paper.HeightMm is null)
            {
                var a4 = PaperFormats.Find("A4")!;
                paper.FormatName = a4.Name;
                paper.WidthMm = a4.WidthMm;
                paper.HeightMm = a4.HeightMm;
            }
        }
        else
        {
            paper.FormatName = null;
            paper.WidthMm = null;
            paper.HeightMm = null;
        }
        label.Setup.VariableLength = null;
    });

    /// <summary>Beleg mit variabler Länge an bzw. aus (Rolle, Endlosmaterial).</summary>
    public void SetReceipt(bool receipt) => Change(label =>
    {
        var setup = label.Setup;
        if (receipt)
        {
            setup.VariableLength ??= new VariableLengthSettings();
            setup.Media = MediaType.Continuous;
            var paper = setup.Paper ??= new PaperSettings();
            paper.Kind = PaperKind.Roll;
            paper.FormatName = null;
            paper.WidthMm = null;
            paper.HeightMm = null;
        }
        else setup.VariableLength = null;
    });

    /// <summary>Übernimmt einen Eintrag des Katalogs (Maße, Layout, Papier; OB-111).</summary>
    public void ApplyStock(LabelStock stock) => Change(label => StockLayout.Apply(label, stock, takeDpi: Printer is null));

    /// <summary>Löst die Bindung an die Etikettenvorlage.</summary>
    public void ClearStock() => Change(label =>
    {
        label.StockId = null;
        label.StockName = null;
    });

    /// <summary>Wählt ein festes Papierformat (oder null = benutzerdefiniert).</summary>
    public void SetPaperFormat(PaperFormat? format) => Change(label =>
    {
        var paper = label.Setup.Paper ??= new PaperSettings();
        paper.FormatName = format?.Name;
        if (format is null) return;
        paper.WidthMm = format.WidthMm;
        paper.HeightMm = format.HeightMm;
    });

    // ================= Übernehmen =================

    /// <summary>Unterscheidet sich die Kopie vom Etikett (Einrichtung oder Angaben)?</summary>
    public bool Differs(LabelDefinition label) => !string.Equals(Signature(label), Signature(Label), StringComparison.Ordinal);

    /// <summary>
    /// Schreibt Einrichtung und Angaben in das Etikett. Die Einrichtung bleibt dasselbe Objekt (Felder der Eigenschaften
    /// halten Verweise darauf); ihre Werte kommen aus einer frischen Kopie.
    /// </summary>
    public void ApplyTo(LabelDefinition label)
    {
        ArgumentNullException.ThrowIfNull(label);
        var source = Clone(Label);
        label.Setup ??= new LabelSetup();
        foreach (var property in SetupProperties) property.SetValue(label.Setup, property.GetValue(source.Setup));
        label.Name = source.Name;
        label.Description = source.Description;
        label.Author = source.Author;
        label.Comments = source.Comments;
        label.StockId = source.StockId;
        label.StockName = source.StockName;
    }

    private static readonly PropertyInfo[] SetupProperties = typeof(LabelSetup)
        .GetProperties(BindingFlags.Public | BindingFlags.Instance)
        .Where(p => p.CanRead && p.CanWrite && p.GetIndexParameters().Length == 0)
        .ToArray();

    /// <summary>Kopie der Einrichtung und der Angaben eines Etiketts über das Dateiformat (ohne Seiten).</summary>
    internal static LabelDefinition Clone(LabelDefinition label)
    {
        var probe = Probe(label);
        return LabelFile.Deserialize(LabelFile.Serialize(new LabelDocument { Labels = [probe] })).PrimaryLabel;
    }

    private static string Signature(LabelDefinition label) => LabelFile.Serialize(new LabelDocument { Labels = [Probe(label)] });

    private static LabelDefinition Probe(LabelDefinition label) => new()
    {
        Id = label.Id,
        Name = label.Name,
        Description = label.Description,
        Author = label.Author,
        Comments = label.Comments,
        StockId = label.StockId,
        StockName = label.StockName,
        Setup = label.Setup ?? new LabelSetup(),
    };
}

/// <summary>Hilfen zur Druckerbindung.</summary>
internal static class PrinterBindingExtensions
{
    /// <summary>Hat die Bindung keine Angaben mehr (alles Standard)?</summary>
    public static bool IsEmpty(this PrinterBinding binding) =>
        binding.PrinterId is null && binding.PrinterName is null && binding.DriverName is null && !binding.UseDefaultPrinter
        && !binding.IgnoreStoredSettings && binding.Language == PrinterLanguage.Zpl && binding.DriverData is null && binding.DriverDataFormat is null
        && (binding.Extra is null || binding.Extra.Count == 0);
}
