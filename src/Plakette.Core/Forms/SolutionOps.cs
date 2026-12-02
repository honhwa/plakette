// SPDX-License-Identifier: MIT
using System.Globalization;
using Plakette.Core.Data;
using Plakette.Core.Format;
using Plakette.Core.Model;
using Plakette.Core.Rendering.Images;
using Plakette.Core.Resources;

namespace Plakette.Core.Forms;

/// <summary>Zusammenfassung einer Solution (Kapitel 14 FO-093): Name, Zahl der Etiketten und Formulare, Fehler.</summary>
/// <param name="Name">Name (Dateiname bzw. Name des ersten Etiketts).</param>
/// <param name="Labels">Zahl der Etiketten.</param>
/// <param name="Forms">Zahl der Formulare.</param>
/// <param name="Errors">Fehler der Prüfung (Etiketten und Formulare).</param>
/// <param name="Warnings">Warnungen der Prüfung.</param>
/// <param name="StartForm">Name des Startformulars; null = keins.</param>
public sealed record SolutionSummary(string Name, int Labels, int Forms, int Errors, int Warnings, string? StartForm);

/// <summary>
/// Arbeiten an einer Solution (mehrere Etiketten und Formulare in einer <c>.plakette</c>, Kapitel 14 FO-090, NL-014 …
/// NL-017): Etikett bzw. Formular hinzufügen, Startformular, Import und Export von Teilen, Zusammenfassung, ein einzelnes
/// Etikett als eigene Datei für Druck und Vorschau.
/// </summary>
public static class SolutionOps
{
    /// <summary>Endung einer exportierten Formulardatei (eine <c>.plakette</c> mit nur Formularen und Variablen).</summary>
    public const string FormExtension = ".plakette";

    /// <summary>Ein Dokument mit genau diesem Etikett (Kopie) und den eingebetteten Dateien, wie der Druck es erwartet (<c>Labels[0]</c>).</summary>
    public static LabelDocument SingleLabel(LabelDocument document, LabelDefinition label)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(label);
        var single = new LabelDocument { Labels = [label], Assets = document.Assets ?? [], SolutionVariables = document.SolutionVariables ?? [] };
        var copy = LabelFile.Deserialize(LabelFile.Serialize(single));
        if (LabelImages.BaseDirectory(document) is { } folder) LabelImages.SetBaseDirectory(copy, folder);
        return copy;
    }

    /// <summary>Fügt ein neues, leeres Etikett hinzu (Größe wie das erste) und gibt es zurück.</summary>
    public static LabelDefinition AddLabel(LabelDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        var template = document.Labels.FirstOrDefault()?.Setup;
        var label = new LabelDefinition
        {
            Id = FormAccess.NewId("label-", document.Labels.Select(l => l.Id)),
            Setup = new LabelSetup { WidthMm = template?.WidthMm ?? 100, HeightMm = template?.HeightMm ?? 50, Dpi = template?.Dpi ?? 203 },
        };
        label.Name = string.Format(CultureInfo.CurrentCulture, FormStrings.Form_Solution_NewLabelName, document.Labels.Count + 1);
        document.Labels.Add(label);
        return label;
    }

    /// <summary>Fügt ein neues, leeres Formular hinzu und gibt es zurück (ohne Startformular wird es das Startformular).</summary>
    public static FormDefinition AddForm(LabelDocument document, string? name = null)
    {
        ArgumentNullException.ThrowIfNull(document);
        var form = new FormDefinition { Id = FormAccess.NewId("form-", document.Forms.Select(f => f.Id)) };
        form.Name = name ?? string.Format(CultureInfo.CurrentCulture, FormStrings.Form_Solution_NewFormName, document.Forms.Count + 1);
        form.Set("programVersion", ProgramVersion);
        document.Forms.Add(form);
        document.StartFormId ??= form.Id;
        return form;
    }

    /// <summary>Version des Programms, die in neuen Formularen steht (FO-102).</summary>
    public static string ProgramVersion =>
        typeof(SolutionOps).Assembly.GetName().Version?.ToString(3) ?? "0";

    /// <summary>Entfernt ein Formular samt Verweisen (Startformular, Druck- und Store-Formular der Etiketten).</summary>
    public static void RemoveForm(LabelDocument document, FormDefinition form)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(form);
        document.Forms.Remove(form);
        if (string.Equals(document.StartFormId, form.Id, StringComparison.OrdinalIgnoreCase)) document.StartFormId = null;
        foreach (var label in document.Labels)
        {
            if (string.Equals(label.PrintFormId, form.Id, StringComparison.OrdinalIgnoreCase)) label.PrintFormId = null;
            if (string.Equals(label.StoreFormId, form.Id, StringComparison.OrdinalIgnoreCase)) label.StoreFormId = null;
        }
    }

    /// <summary>Entfernt ein Etikett (das letzte bleibt).</summary>
    public static bool RemoveLabel(LabelDocument document, LabelDefinition label)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (document.Labels.Count <= 1) return false;
        return document.Labels.Remove(label);
    }

    /// <summary>Macht ein Formular zum Startformular (FO-094, UI-173).</summary>
    public static void SetStartForm(LabelDocument document, FormDefinition form)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(form);
        document.StartFormId = form.Id;
    }

    /// <summary>Verdoppelt ein Formular (Zwischenablage der Solution, UI-170) unter neuer Kennung.</summary>
    public static FormDefinition DuplicateForm(LabelDocument document, FormDefinition form)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(form);
        var copy = FormClipboard.CopyForm(form);
        copy.Id = FormAccess.NewId("form-", document.Forms.Select(f => f.Id));
        copy.Name = string.Format(CultureInfo.CurrentCulture, FormStrings.Form_Solution_CopyName, form.Name);
        document.Forms.Add(copy);
        return copy;
    }

    /// <summary>Verdoppelt ein Etikett unter neuer Kennung.</summary>
    public static LabelDefinition DuplicateLabel(LabelDocument document, LabelDefinition label)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(label);
        var copy = SingleLabel(document, label).Labels[0];
        copy.Id = FormAccess.NewId("label-", document.Labels.Select(l => l.Id));
        copy.Name = string.Format(CultureInfo.CurrentCulture, FormStrings.Form_Solution_CopyName, label.Name);
        document.Labels.Add(copy);
        return copy;
    }

    /// <summary>
    /// Übernimmt Etiketten, Formulare und Variablen der Solution aus einer anderen Datei (Import, UI-174). Kennungen und
    /// Namen, die es schon gibt, werden nummeriert; Verweise in den übernommenen Teilen folgen. Gibt die Zahl der Teile zurück.
    /// </summary>
    public static int Import(LabelDocument target, LabelDocument source, bool labels = true, bool forms = true)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(source);
        int count = 0;
        var formIds = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (forms)
        {
            foreach (var form in source.Forms)
            {
                var copy = FormClipboard.CopyForm(form);
                if (target.Forms.Any(f => string.Equals(f.Id, copy.Id, StringComparison.OrdinalIgnoreCase)))
                    copy.Id = FormAccess.NewId("form-", target.Forms.Select(f => f.Id));
                formIds[form.Id] = copy.Id;
                target.Forms.Add(copy);
                count++;
            }
            foreach (var variable in source.SolutionVariables)
            {
                if (target.SolutionVariables.Any(v => string.Equals(v.Name, variable.Name, StringComparison.OrdinalIgnoreCase))) continue;
                target.SolutionVariables.Add(variable);
            }
        }
        if (labels)
        {
            foreach (var label in source.Labels)
            {
                var copy = SingleLabel(source, label);
                var definition = copy.Labels[0];
                if (target.Labels.Any(l => string.Equals(l.Id, definition.Id, StringComparison.OrdinalIgnoreCase)))
                    definition.Id = FormAccess.NewId("label-", target.Labels.Select(l => l.Id));
                definition.PrintFormId = definition.PrintFormId is { } p && formIds.TryGetValue(p, out var pn) ? pn : forms ? definition.PrintFormId : null;
                definition.StoreFormId = definition.StoreFormId is { } s && formIds.TryGetValue(s, out var sn) ? sn : forms ? definition.StoreFormId : null;
                foreach (var asset in copy.Assets)
                    if (LabelAssets.Find(target, asset.Id) is null) target.Assets.Add(asset);
                target.Labels.Add(definition);
                count++;
            }
        }
        return count;
    }

    /// <summary>Eine Datei mit nur diesem Formular und den Variablen der Solution (Export, UI-174).</summary>
    public static LabelDocument ExportForm(LabelDocument document, FormDefinition form)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(form);
        var result = new LabelDocument { Forms = [FormClipboard.CopyForm(form)], StartFormId = form.Id };
        foreach (var variable in document.SolutionVariables) result.SolutionVariables.Add(variable);
        return LabelFile.Deserialize(LabelFile.Serialize(result));
    }

    /// <summary>
    /// Anzeigename eines Etiketts der Datei: sein Name, sonst „Etikett n“ (Stelle in der Datei) – nie die Kennung
    /// (UX-016, UX-020).
    /// </summary>
    public static string LabelName(LabelDocument document, LabelDefinition label)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(label);
        if (!string.IsNullOrWhiteSpace(label.Name)) return label.Name;
        int index = (document.Labels ?? []).IndexOf(label);
        return string.Format(System.Globalization.CultureInfo.CurrentCulture, FormStrings.Form_Ui_LabelNumber, Math.Max(1, index + 1));
    }

    /// <summary>Die Zusammenfassung (FO-093) mit den Befunden von <see cref="LabelValidator.Validate"/> und <see cref="FormValidator.Validate"/>.</summary>
    public static SolutionSummary Summarize(LabelDocument document, string? path)
    {
        ArgumentNullException.ThrowIfNull(document);
        var issues = LabelValidator.Validate(document);
        string name = path is not null ? Path.GetFileNameWithoutExtension(path) : document.Labels.FirstOrDefault()?.Name ?? "";
        var start = document.Forms.FirstOrDefault(f => string.Equals(f.Id, document.StartFormId, StringComparison.OrdinalIgnoreCase));
        return new SolutionSummary(name, document.Labels.Count, document.Forms.Count, issues.Count(i => i.Severity == IssueSeverity.Error),
            issues.Count(i => i.Severity == IssueSeverity.Warning), start?.Name is { Length: > 0 } n ? n : start?.Id);
    }

    /// <summary>Alle Namen, die Formulare kennen: Variablen der Solution und der Etiketten.</summary>
    public static IReadOnlyList<string> VariableNames(LabelDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        return document.SolutionVariables.Select(v => v.Name)
            .Concat(document.Labels.SelectMany(l => l.Variables).Select(v => v.Name))
            .Where(n => !string.IsNullOrEmpty(n)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>Legt eine Variable der Solution an (Eingabe), wenn es den Namen noch nicht gibt.</summary>
    public static Variable EnsureVariable(LabelDocument document, string name, string defaultValue = "")
    {
        ArgumentNullException.ThrowIfNull(document);
        var existing = document.SolutionVariables.FirstOrDefault(v => string.Equals(v.Name, name, StringComparison.OrdinalIgnoreCase))
            ?? document.Labels.SelectMany(l => l.Variables).FirstOrDefault(v => string.Equals(v.Name, name, StringComparison.OrdinalIgnoreCase));
        if (existing is not null) return existing;
        var variable = new PromptVariable { Name = name, DefaultValue = defaultValue, AskAtPrint = false };
        document.SolutionVariables.Add(variable);
        return variable;
    }
}

/// <summary>Ein PDF als Etiketten (eine Seite je Etikett, Bild in Seitengröße) für die Aktion „PDF-Dokument drucken“.</summary>
public static class PdfLabels
{
    /// <summary>Legt die Etiketten an.</summary>
    /// <exception cref="FormActionException">Die Datei ist kein lesbares PDF (übersetzte Meldung).</exception>
    public static LabelDocument Create(byte[] data, string fileName, int dpi)
    {
        ArgumentNullException.ThrowIfNull(data);
        ImageInfo first;
        try
        {
            first = LabelImages.Read(data, fileName, 1);
        }
        catch (ImageDecodeException ex)
        {
            throw new FormActionException(ex.Message);
        }
        if (first.Format != ImageFormat.Pdf) throw new FormActionException(string.Format(CultureInfo.CurrentCulture, FormStrings.Form_Run_NotPdf, fileName));
        var document = new LabelDocument { Labels = [] };
        string asset = LabelAssets.Add(document, data, "application/pdf", fileName);
        for (int page = 1; page <= Math.Min(first.PageCount, ImageLimits.MaxPage); page++)
        {
            var info = page == 1 ? first : LabelImages.Read(data, fileName, page);
            double width = Math.Clamp(info.WidthMm, 1, LabelSetup.MaxWidthMm);
            double height = Math.Clamp(info.HeightMm, 1, LabelSetup.MaxHeightMm);
            var label = new LabelDefinition
            {
                Id = string.Create(CultureInfo.InvariantCulture, $"page-{page}"),
                Name = fileName,
                Setup = new LabelSetup { WidthMm = width, HeightMm = height, Dpi = dpi is 300 or 600 ? dpi : 203 },
            };
            label.MainPage.Items.Add(new ImageItem
            {
                Id = LabelItem.NewId(), AssetId = asset, OriginalFileName = fileName, Page = page, WidthMm = width, HeightMm = height, Fit = ImageFit.Stretch,
            });
            document.Labels.Add(label);
        }
        return document;
    }
}

/// <summary>Druckerstatus aus der Antwort auf <c>~HS</c> (öffentliche ZPL-Referenz: drei Zeilen mit Kennzeichen).</summary>
public sealed record PrinterStatus(bool PaperOut, bool Paused, bool HeadOpen, bool RibbonOut, bool BufferFull, bool OverTemperature)
{
    /// <summary>Bereit (kein Kennzeichen gesetzt).</summary>
    public bool Ready => !(PaperOut || Paused || HeadOpen || RibbonOut || BufferFull || OverTemperature);

    /// <summary>Kurztext in der Sprache der Oberfläche.</summary>
    public string Describe()
    {
        var parts = new List<string>();
        if (PaperOut) parts.Add(FormStrings.Form_Status_PaperOut);
        if (Paused) parts.Add(FormStrings.Form_Status_Paused);
        if (HeadOpen) parts.Add(FormStrings.Form_Status_HeadOpen);
        if (RibbonOut) parts.Add(FormStrings.Form_Status_RibbonOut);
        if (BufferFull) parts.Add(FormStrings.Form_Status_BufferFull);
        if (OverTemperature) parts.Add(FormStrings.Form_Status_OverTemperature);
        return parts.Count == 0 ? FormStrings.Form_Status_Ready : string.Join(", ", parts);
    }
}

/// <summary>Liest die Antwort auf <c>~HS</c>.</summary>
public static class PrinterStatusParser
{
    /// <summary>
    /// Zerlegt die Antwort (Zeichenfolgen zwischen STX und ETX, Felder durch Komma getrennt); null, wenn sie nicht passt.
    /// Zeile 1: Kommunikation, Papier aus (2), Pause (3), …, Puffer voll (6), …, Übertemperatur (12);
    /// Zeile 2: …, Kopf offen (3), Band aus (4).
    /// </summary>
    public static PrinterStatus? Parse(string answer)
    {
        if (string.IsNullOrEmpty(answer)) return null;
        var lines = answer.Split('\u0002', StringSplitOptions.RemoveEmptyEntries)
            .Select(l => l.Split('\u0003')[0].Trim()).Where(l => l.Length > 0).ToArray();
        if (lines.Length < 2) return null;
        var first = lines[0].Split(',');
        var second = lines[1].Split(',');
        if (first.Length < 12 || second.Length < 5) return null;
        static bool On(string[] fields, int index) => index < fields.Length && fields[index].Trim() == "1";
        return new PrinterStatus(On(first, 1), On(first, 2), On(second, 2), On(second, 3), On(first, 5), On(first, 11));
    }
}
