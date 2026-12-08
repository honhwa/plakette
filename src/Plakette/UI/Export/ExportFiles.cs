// SPDX-License-Identifier: MIT
using System.Diagnostics;
using System.Globalization;
using Avalonia.Platform.Storage;
using Plakette.Core.Export;
using Plakette.Core.Extensibility;
using Plakette.Core.Format;
using Plakette.Core.Model;
using Plakette.Core.Rendering.Images;
using Plakette.Core.Resources;

namespace Plakette.UI.Export;

/// <summary>
/// Gemeinsames der Oberfläche für den Export (B13): Dateidialog je Format, Kopie des Etiketts (der Designer darf
/// weiterarbeiten), Schreiben im Hintergrund und die Meldungen.
/// </summary>
internal static class ExportFiles
{
    /// <summary>Die Exporter des Programms (eingebaute und die der Module).</summary>
    public static IReadOnlyList<ILabelExporter> Exporters => LabelExport.Available(PlaketteModules.Current);

    /// <summary>Exporter nach Kennung (eingebaut, wenn kein Modul ihn ersetzt).</summary>
    public static ILabelExporter? Find(string id) => LabelExport.Find(PlaketteModules.Current, id);

    /// <summary>Dateityp eines Exporters für die Dialoge.</summary>
    public static FilePickerFileType FileType(ILabelExporter exporter) => new(exporter.DisplayName)
    {
        Patterns = [.. exporter.Extensions.Select(e => "*" + e)],
    };

    /// <summary>Kopie des Dokuments ohne Normalisieren, mit demselben Ordner für relative Bildpfade.</summary>
    public static LabelDocument Snapshot(LabelDocument source)
    {
        var copy = LabelFile.DeserializeExact(LabelFile.Serialize(source));
        LabelImages.SetBaseDirectory(copy, LabelImages.BaseDirectory(source));
        return copy;
    }

    /// <summary>
    /// Fragt nach der Zieldatei (Speichern-Dialog mit Endung des Formats, Name wie das Etikett); null bei Abbruch oder
    /// ohne Dialog (dann mit Meldung).
    /// </summary>
    public static async Task<string?> PickTargetAsync(AppState state, ILabelExporter exporter, string title)
    {
        if (state.Storage?.Invoke() is not { CanSave: true } storage)
        {
            state.Report(NoticeKind.Error, Strings.App_Document_DialogUnavailable);
            return null;
        }
        IStorageFile? file;
        try
        {
            file = await storage.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = title,
                SuggestedFileName = state.DocumentPath is null ? Strings.App_Document_Untitled : Path.GetFileNameWithoutExtension(state.DocumentPath),
                DefaultExtension = exporter.Extensions.FirstOrDefault()?.TrimStart('.'),
                ShowOverwritePrompt = true,
                FileTypeChoices = [FileType(exporter)],
            });
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            state.Report(NoticeKind.Error, string.Format(CultureInfo.CurrentCulture, Strings.App_Document_DialogFailed, ex.Message));
            return null;
        }
        if (file is null) return null;
        if (file.TryGetLocalPath() is not { } path)
        {
            state.Report(NoticeKind.Warning, Strings.App_Document_NoLocalPath);
            return null;
        }
        return path;
    }

    /// <summary>
    /// Schreibt den Export (im Hintergrund) und meldet Erfolg, Hinweise oder den Fehler; null bei einem Fehler. Mit
    /// <paramref name="note"/> (1.5, „Speichern unter“) kommt der Hinweis an die Erfolgsmeldung, die dann neutral ist.
    /// </summary>
    public static async Task<ExportFilesResult?> WriteAsync(AppState state, ILabelExporter exporter, LabelDocument snapshot, string path, ExportOptions options, CancellationToken ct = default,
        string? note = null)
    {
        ExportFilesResult result;
        try
        {
            result = await Task.Run(() => LabelExport.WriteFiles(exporter, snapshot, path, options, ct), ct);
        }
        catch (LabelExportException ex)
        {
            state.Report(NoticeKind.Error, string.Format(CultureInfo.CurrentCulture, ExportStrings.Export_Ui_Failed, ex.Message));
            return null;
        }
        catch (IOException ex)
        {
            state.Report(NoticeKind.Error, string.Format(CultureInfo.CurrentCulture, ExportStrings.Export_Ui_Failed, ex.Message));
            return null;
        }
        catch (OutOfMemoryException ex)
        {
            Trace.TraceWarning($"Plakette: Export ohne Speicher: {ex.Message}");
            state.Report(NoticeKind.Error, PrintStrings.Print_Service_OutOfMemory);
            return null;
        }
        string done = result.Paths.Count == 1
            ? string.Format(CultureInfo.CurrentCulture, ExportStrings.Export_Ui_Done, result.Paths[0])
            : string.Format(CultureInfo.CurrentCulture, ExportStrings.Export_Ui_DoneFiles, result.Paths.Count, Path.GetDirectoryName(result.Paths[0]));
        if (note is not null) done += " " + note;
        if (result.Warnings.Count > 0) state.Report(NoticeKind.Warning, done + " " + string.Join(" ", result.Warnings));
        else state.Report(note is null ? NoticeKind.Success : NoticeKind.Info, done);
        return result;
    }

    /// <summary>Optionen aus der Wahl im Dialog.</summary>
    public static ExportOptions Options(ExportRequest request, IReadOnlyList<ExportLabel>? labels, int labelIndex = 0) => new()
    {
        LabelIndex = labelIndex,
        Dpi = request.Dpi,
        Settings = request.Settings,
        Labels = labels,
    };
}
