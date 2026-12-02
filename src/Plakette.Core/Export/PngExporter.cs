// SPDX-License-Identifier: MIT
using System.Globalization;
using Plakette.Core.Extensibility;
using Plakette.Core.Model;
using Plakette.Core.Resources;

namespace Plakette.Core.Export;

/// <summary>
/// PNG (E6): genau das 1-Bit-Druckraster des Etiketts – 1 Pixel = 1 Druckerpunkt in der Auflösung des Etiketts oder in
/// <see cref="ExportOptions.Dpi"/> (203, 300, 600), Bittiefe 1, Auflösung in der Datei. Druck- und Hintergrundfarbe
/// ergeben eine Palette. Ein Etikett je Datei.
/// </summary>
public sealed class PngExporter : ILabelExporter
{
    private static readonly string[] s_used = [ExportKeys.Mode, ExportKeys.Foreground, ExportKeys.Background, ExportKeys.Title];

    /// <inheritdoc/>
    public string Id => "png";

    /// <inheritdoc/>
    public string DisplayName => ExportStrings.Export_Format_Png;

    /// <inheritdoc/>
    public IReadOnlyList<string> Extensions { get; } = [".png"];

    /// <inheritdoc/>
    public ExportResult Export(LabelDocument document, Stream output, ExportOptions options, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(options);
        var settings = ExportSettings.Parse(options.Settings);
        var warnings = new List<string>(ExportSettings.Unused(options.Settings, s_used, DisplayName));
        if (settings.Mode == ExportMode.Vector && options.Settings.Keys.Contains(ExportKeys.Mode, StringComparer.OrdinalIgnoreCase)) warnings.Add(ExportStrings.Export_Png_AlwaysPrinted);
        var targets = LabelExport.Targets(document, options);
        if (targets.Count > 1)
            throw new LabelExportException(string.Format(CultureInfo.CurrentCulture, ExportStrings.Export_OneLabelOnly, DisplayName, targets.Count));
        cancellationToken.ThrowIfCancellationRequested();
        var view = LabelExport.View(document, targets[0].LabelIndex, options.Dpi);
        using var raster = LabelExport.PrintRaster(view, targets[0].Data);
        cancellationToken.ThrowIfCancellationRequested();
        var counting = new LabelExport.CountingStream(output);
        MonochromePng.Write(counting, raster, view.Setup.Dpi, settings.Foreground, settings.Background, settings.Title);
        counting.Flush();
        return new ExportResult(counting.Count, warnings);
    }
}
