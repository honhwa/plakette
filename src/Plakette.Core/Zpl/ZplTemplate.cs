// SPDX-License-Identifier: MIT
using System.Globalization;
using Plakette.Core.Data;
using Plakette.Core.Data.Databases;
using Plakette.Core.Export;
using Plakette.Core.Model;
using Plakette.Core.Printing;
using Plakette.Core.Printing.Languages;
using Plakette.Core.Resources;

namespace Plakette.Core.Zpl;

/// <summary>Ein Feld (<c>^FN</c>) einer ZPL-Vorlage.</summary>
/// <param name="Number">Die Feldnummer.</param>
/// <param name="Name">Die Variable, deren Wert das Feld bekommt; bei Inhalten aus Text und Werten ein Name aus dem Objekt.</param>
/// <param name="Source">Der Inhalt des Objekts, wenn das Feld seinen ganzen Inhalt nimmt; null bei genau einer Variablen.</param>
/// <param name="Sample">Die Daten des Felds mit den Vorschauwerten (Beispiel).</param>
/// <param name="PrinterForm">Die Daten stehen in der Form des Druckers (z. B. Zeichensatzwechsel), nicht als Wert der Variablen.</param>
/// <param name="ItemId">Das Objekt des Felds.</param>
/// <param name="References">Die Datenquellen, die der Inhalt des Objekts verwendet.</param>
public sealed record ZplTemplateField(int Number, string Name, string? Source, string Sample, bool PrinterForm, string ItemId, IReadOnlyList<string> References);

/// <summary>Eine geschriebene ZPL-Vorlage.</summary>
/// <param name="Bytes">Die Datei (UTF-8 ohne BOM).</param>
/// <param name="FormatPath">Das gespeicherte Format im Drucker, z. B. <c>R:VERSAND.ZPL</c>.</param>
/// <param name="Fields">Die Felder nach Nummer.</param>
/// <param name="Notes">Was sich nicht als Feld abbilden ließ bzw. was die sendende Anwendung liefern muss (übersetzt).</param>
public sealed record ZplTemplateResult(byte[] Bytes, string FormatPath, IReadOnlyList<ZplTemplateField> Fields, IReadOnlyList<string> Notes);

/// <summary>
/// 1.5: ZPL-Vorlage mit Feldern – das Etikett als gespeichertes Format (<c>^DF</c> … <c>^XZ</c>) wie „Im Drucker speichern“,
/// mit einem <c>^FN</c>-Feld je Objekt mit Datenquellen, so wie ERP-Systeme Vorlagen mit <c>^XF</c> und Werten für
/// <c>^FN</c> abrufen. Am Anfang stehen als <c>^FX</c>-Kommentare die Kennung <see cref="Marker"/>, je Feld
/// <c>FNn = Variable</c> und ein Abruf-Beispiel; der ZPL-Import gibt den Variablen damit beim Wiedereinlesen ihre Namen.
/// </summary>
public static class ZplTemplate
{
    /// <summary>Kennung im ersten Kommentar der Vorlage (sprachneutral, wie die Kennungen der JSON-Dateien).</summary>
    public const string Marker = "plakette-template 1";

    /// <summary>Warum aus diesem Etikett keine Vorlage werden kann (übersetzt); null = es geht.</summary>
    public static string? Refusal(LabelDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (Refusal(PrinterLanguages.Resolve(document, null)) is { } language) return language;
        if (document.Setup.Printer?.WholeLabelAsGraphic == true) return ExportStrings.Export_Template_WholeGraphic;
        return null;
    }

    /// <summary>
    /// Warum in <paramref name="language"/> keine Vorlage geht (übersetzt); null bei ZPL. Gespeicherte Formate mit
    /// <c>^DF</c>/<c>^FN</c> gibt es nur in ZPL – ein ausdrücklicher ZPL-Weg, keine Fähigkeit aus dem Sprachkatalog.
    /// </summary>
    public static string? Refusal(PrinterLanguage language) => language == PrinterLanguage.Zpl
        ? null
        : string.Format(CultureInfo.CurrentCulture, ExportStrings.Export_Template_NotZpl, PrinterLanguages.DisplayName(language));

    /// <summary>Kann aus diesem Etikett eine Vorlage werden (Druckersprache ZPL, nicht als ganze Grafik)?</summary>
    public static bool IsSupported(LabelDocument document) => Refusal(document) is null;

    /// <summary>
    /// Schreibt die Vorlage für den Auftrag <paramref name="job"/> (erstes Etikett seines Dokuments; Formatname und
    /// Speicherort aus <see cref="Printing.Jobs.JobSettings"/> bzw. dem Etikett). <paramref name="file"/> ist die ganze Datei
    /// für die Hinweise zu weiteren Etiketten und Formularen (null = das Dokument des Auftrags).
    /// </summary>
    /// <exception cref="ZplException">Keine Vorlage möglich, oder Daten, Einrichtung bzw. ein Objekt ungültig (übersetzte Meldungen).</exception>
    public static ZplTemplateResult Write(PrintJob job, LabelDataEngine engine, LabelDocument? file = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(job);
        ArgumentNullException.ThrowIfNull(engine);
        if (Refusal(job.Document) is { } refusal) throw ZplException.General(refusal);
        var bytes = ZplWriter.WriteTemplate(job, engine, ZplWriter.MaxJobBytes, ct, out var path, out var fields, out var graphics);
        return new ZplTemplateResult(bytes, path, fields, Notes(job.Document, file ?? job.Document, fields, graphics));
    }

    /// <summary>
    /// Die Vorlage des Etiketts <paramref name="labelIndex"/> mit den Werten der Vorschau (Standardwerte, Startwerte, die
    /// Zeit von <paramref name="clock"/>; Datenbankfelder als Platzhalter) – wie die Schnell-Exporte des Designers.
    /// </summary>
    /// <exception cref="ZplException">Keine Vorlage möglich, oder Daten, Einrichtung bzw. ein Objekt ungültig.</exception>
    public static ZplTemplateResult WritePreview(LabelDocument document, int labelIndex, IClock clock, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(clock);
        var (job, engine) = PreviewJob(document, labelIndex, clock);
        return Write(job, engine, document, ct);
    }

    /// <summary>
    /// Ein Auftrag über ein Etikett mit den Werten der Vorschau: Pflichtangaben nicht geprüft, Datenbankfelder als
    /// Platzhalter, nichts reserviert (auch für „Druckdaten“ im Speichern-unter-Dialog).
    /// </summary>
    public static (PrintJob Job, LabelDataEngine Engine) PreviewJob(LabelDocument document, int labelIndex, IClock clock)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(clock);
        var view = LabelExport.View(document, labelIndex, null);
        var databases = DatabaseJob.Placeholders(view);
        var none = new Dictionary<string, string>();
        var starts = new Dictionary<string, long>();
        var data = DataJob.Prepare(view, 1, 1, none, starts, clock,
            new DataJobOptions { Options = DataEngineOptions.Default with { SkipRequiredCheck = true }, Databases = databases }, reserve: false);
        var job = new PrintJob(view, 1, 1, none, starts) { Data = data.Context, Databases = databases };
        return (job, data.Engine);
    }

    /// <summary>
    /// Liest eine Zuordnung <c>FNn = Name …</c> aus einem Kommentar der Vorlage; <paramref name="name"/> ist das erste Wort
    /// nach „=“ (dahinter darf eine Angabe in Klammern stehen).
    /// </summary>
    public static bool TryParseMapping(string? comment, out int number, out string name)
    {
        number = 0;
        name = "";
        var text = (comment ?? "").Trim();
        if (!text.StartsWith("FN", StringComparison.Ordinal)) return false;
        int equals = text.IndexOf('=', StringComparison.Ordinal);
        if (equals < 3 || !int.TryParse(text.AsSpan(2, equals - 2).Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out number)) return false;
        var rest = text[(equals + 1)..].Trim();
        int space = rest.IndexOf(' ', StringComparison.Ordinal);
        name = space < 0 ? rest : rest[..space];
        return number > 0 && Variable.IsValidName(name);
    }

    /// <summary>Die Hinweise: was die Vorlage nicht als Feld abbildet bzw. was die sendende Anwendung liefern muss.</summary>
    private static List<string> Notes(LabelDocument document, LabelDocument file, IReadOnlyList<ZplTemplateField> fields, IReadOnlyList<string> graphics)
    {
        var notes = new List<string>();
        string Format(string pattern, params object[] args) => string.Format(CultureInfo.CurrentCulture, pattern, args);
        if (fields.Count == 0) notes.Add(ExportStrings.Export_Template_NoFields);
        var whole = fields.Where(f => f.Source is not null).Select(f => Invariant($"FN{f.Number} {f.Name}")).ToList();
        if (whole.Count > 0) notes.Add(Format(ExportStrings.Export_Template_NoteWholeObject, string.Join(", ", whole)));
        var printerForm = fields.Where(f => f.PrinterForm).Select(f => Invariant($"FN{f.Number} ({f.Name})")).ToList();
        if (printerForm.Count > 0) notes.Add(Format(ExportStrings.Export_Template_NotePrinterForm, string.Join(", ", printerForm)));
        if (graphics.Count > 0) notes.Add(Format(ExportStrings.Export_Template_NoteGraphic, string.Join(", ", graphics)));
        // Werte, die Plakette sonst beim Druck bildet: Funktionen, Datenbankfelder, Zähler, Datum und Uhrzeit, Sondervariablen
        var label = document.PrimaryLabel;
        var calculated = fields.SelectMany(f => f.References).Distinct(StringComparer.OrdinalIgnoreCase).Where(name =>
        {
            if (name.Contains('.', StringComparison.Ordinal)) return true;
            if ((label.Functions ?? []).Any(f => f is not null && string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase))) return true;
            var variable = (label.Variables ?? []).FirstOrDefault(v => v is not null && string.Equals(v.Name, name, StringComparison.OrdinalIgnoreCase));
            return variable is not null and not (PromptVariable or ConstantVariable);
        }).ToList();
        if (calculated.Count > 0) notes.Add(Format(ExportStrings.Export_Template_NoteCalculated, string.Join(", ", calculated)));
        int labels = (file.Labels ?? []).Count(l => l is not null);
        if (labels > 1) notes.Add(Format(ExportStrings.Export_Template_NoteOtherLabels, label.Name, labels));
        if ((file.Forms ?? []).Count > 0) notes.Add(ExportStrings.Export_Template_NoteForms);
        return notes;
    }

    private static string Invariant(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);
}
