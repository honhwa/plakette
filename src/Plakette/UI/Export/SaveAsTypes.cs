// SPDX-License-Identifier: MIT
using System.Globalization;
using Avalonia.Platform.Storage;
using Plakette.Core.Extensibility;
using Plakette.Core.Format;
using Plakette.Core.Model;
using Plakette.Core.Printing.Languages;
using Plakette.Core.Resources;
using Plakette.Core.Zpl;

namespace Plakette.UI.Export;

/// <summary>Was „Speichern unter“ mit einem Dateityp schreibt.</summary>
internal enum SaveAsKind
{
    /// <summary>Das Etikett als <c>.plakette</c> (offenes JSON-Format) – das einzige echte Speichern.</summary>
    Label,
    /// <summary>ZPL-Vorlage mit Feldern (<c>^DF</c> mit <c>^FN</c> und der Zuordnung als <c>^FX</c>) – ein Export.</summary>
    ZplTemplate,
    /// <summary>Druckdaten in der Druckersprache des Etiketts mit den Vorschauwerten – ein Export.</summary>
    PrintData,
    /// <summary>PDF, SVG, PNG oder das Format eines Moduls über seinen Exporter – ein Export.</summary>
    Export,
}

/// <summary>Ein Dateityp des Dialogs „Speichern unter“.</summary>
/// <param name="Kind">Was geschrieben wird.</param>
/// <param name="Name">Name im Dialog (mit Muster, z. B. „PDF-Dokument (*.pdf)“).</param>
/// <param name="Extensions">Die Endungen mit Punkt; die erste ist die Standardendung.</param>
/// <param name="Exporter">Der Exporter bei <see cref="SaveAsKind.Export"/>.</param>
/// <param name="Language">Die Druckersprache bei <see cref="SaveAsKind.PrintData"/>.</param>
internal sealed record SaveAsType(SaveAsKind Kind, string Name, IReadOnlyList<string> Extensions, ILabelExporter? Exporter = null, PrinterLanguage? Language = null)
{
    /// <summary>Der Dateityp für den Dialog.</summary>
    public FilePickerFileType PickerType => new(Name) { Patterns = [.. Extensions.Select(e => "*" + e)] };

    /// <summary>Wird in diesem Typ nur exportiert (Pfad und Zustand des Dokuments bleiben)?</summary>
    public bool IsExport => Kind != SaveAsKind.Label;
}

/// <summary>
/// 1.5: Die Dateitypen von „Speichern unter“ – <c>.plakette</c> (Standard), ZPL-Vorlage mit Feldern (nur bei Etiketten in
/// ZPL), Druckdaten in der Sprache des Etiketts (nicht bei Raster über den Treiber), PDF, SVG, PNG und die Formate der
/// Module – und welcher Typ zu einem gewählten Pfad gehört.
/// </summary>
internal static class SaveAsTypes
{
    /// <summary>Die Dateitypen für <paramref name="document"/>; der erste ist <c>.plakette</c>.</summary>
    public static IReadOnlyList<SaveAsType> For(LabelDocument document, IReadOnlyList<ILabelExporter> exporters)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(exporters);
        var list = new List<SaveAsType> { new(SaveAsKind.Label, Strings.App_FileType_Label, [LabelFile.Extension]) };
        // Eine Vorlage gibt es nur in ZPL; Etiketten anderer Sprachen bekommen den Typ nicht angeboten
        if (ZplTemplate.IsSupported(document)) list.Add(new(SaveAsKind.ZplTemplate, ExportStrings.Export_SaveAs_TypeTemplate, [".zpl"]));
        var language = PrinterLanguages.Resolve(document, null);
        if (PrinterLanguages.IsRaw(language))
        {
            string extension = PrinterLanguages.Extension(language);
            list.Add(new(SaveAsKind.PrintData, Format(ExportStrings.Export_SaveAs_TypePrintData, PrinterLanguages.DataName(language), extension), [extension], Language: language));
        }
        string[] builtIn = ["pdf", "svg", "png"];
        foreach (var exporter in exporters.OrderBy(e => Array.IndexOf(builtIn, e.Id) is int i and >= 0 ? i : builtIn.Length))
        {
            var extensions = exporter.Extensions.Where(e => e.StartsWith('.')).ToList();
            if (extensions.Count == 0) continue;
            string name = exporter.Id switch
            {
                "pdf" => ExportStrings.Export_SaveAs_TypePdf,
                "svg" => ExportStrings.Export_SaveAs_TypeSvg,
                "png" => ExportStrings.Export_SaveAs_TypePng,
                _ => Format(ExportStrings.Export_SaveAs_TypeOther, exporter.DisplayName, extensions[0]),
            };
            list.Add(new(SaveAsKind.Export, name, extensions, exporter));
        }
        return list;
    }

    /// <summary>
    /// Der Typ für den gewählten Pfad: Passt die Endung zum gewählten Typ, gilt er; sonst entscheidet eine bekannte Endung
    /// (bei <c>.zpl</c> ohne Wahl die Druckdaten); ohne Endung bzw. mit einer unbekannten der gewählte Typ, sonst
    /// <c>.plakette</c>. So landet nie ein Export in einer Datei mit der Endung <c>.plakette</c>.
    /// </summary>
    public static SaveAsType Resolve(IReadOnlyList<SaveAsType> types, string path, string? selectedName)
    {
        ArgumentNullException.ThrowIfNull(types);
        ArgumentNullException.ThrowIfNull(path);
        var selected = selectedName is null ? null : types.FirstOrDefault(t => string.Equals(t.Name, selectedName, StringComparison.Ordinal));
        string extension = Path.GetExtension(path);
        if (extension.Length > 0)
        {
            if (selected is not null && Matches(selected, extension)) return selected;
            var byExtension = types.Where(t => Matches(t, extension)).ToList();
            if (byExtension.Count > 0) return byExtension.FirstOrDefault(t => t.Kind == SaveAsKind.PrintData) ?? byExtension[0];
        }
        return selected ?? types[0];
    }

    /// <summary>Der Pfad mit der Standardendung des Typs, wenn er keine Endung hat.</summary>
    public static string WithExtension(string path, SaveAsType type) =>
        Path.GetExtension(path).Length == 0 ? path + type.Extensions[0] : path;

    private static bool Matches(SaveAsType type, string extension) => type.Extensions.Contains(extension, StringComparer.OrdinalIgnoreCase);

    private static string Format(string pattern, params object[] args) => string.Format(CultureInfo.CurrentCulture, pattern, args);
}
