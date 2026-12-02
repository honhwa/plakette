// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Text;
using Plakette.Core.Data;
using Plakette.Core.Extensibility;
using Plakette.Core.Format;
using Plakette.Core.Import.Zpl;
using Plakette.Core.Model;
using Plakette.Core.Rendering;
using Plakette.Core.Zpl;

namespace Plakette.Tests.Import;

/// <summary>Kurzschreibweisen für die Tests des ZPL-Imports (B12): Import, 1-Bit-Raster des eigenen Renderers, Rundreise.</summary>
internal static class ZplImportSupport
{
    /// <summary>Importiert ZPL-Text (UTF-8) mit fester Auflösung; das Ergebnis ist normalisiert.</summary>
    public static ImportResult ImportZpl(string zpl, int dpi = 203, string? label = null) => ImportZpl(Encoding.UTF8.GetBytes(zpl), dpi, label);

    /// <summary>Importiert Bytes mit fester Auflösung; das Ergebnis ist normalisiert.</summary>
    public static ImportResult ImportZpl(byte[] data, int dpi = 203, string? label = null)
    {
        var settings = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [ZplImporter.DpiSetting] = dpi.ToString(CultureInfo.InvariantCulture) };
        if (label is not null) settings[ZplImporter.LabelSetting] = label;
        var result = new ZplImporter().Import(new MemoryStream(data), "test.zpl", new ImportOptions { Settings = settings },
            CancellationToken.None);
        LabelValidator.Normalize(result.Document);
        return result;
    }

    /// <summary>Werte des ersten Etiketts (Variablen mit ihren Standardwerten, Zähler mit dem Start).</summary>
    public static ResolvedLabel Values(LabelDocument document) =>
        new LabelDataEngine(document, new Dictionary<string, string>(), new Dictionary<string, long>(), new FixedClock(new DateTimeOffset(2026, 11, 28, 12, 0, 0, TimeSpan.Zero))).Resolve(0);

    /// <summary>Das Etikett als 1-Bit-Raster des Renderers (Schwelle 128): eine Zeile je String, „#“ schwarz.</summary>
    public static bool[,] Raster(LabelDocument document)
    {
        using var bitmap = LabelRenderer.Render(document, Values(document), new RenderOptions());
        var bits = new bool[bitmap.Height, bitmap.Width];
        for (int y = 0; y < bitmap.Height; y++)
            for (int x = 0; x < bitmap.Width; x++)
                bits[y, x] = bitmap.GetPixel(x, y).Red < 128;
        return bits;
    }

    /// <summary>ZPL des ersten Etiketts, wie Plakette es druckt.</summary>
    public static string ToZpl(LabelDocument document) => ZplWriter.Write(document, Values(document), 1);

    /// <summary>Fehler der Anordnung (ein Objekt mit Fehler wäre ein stiller Unterschied).</summary>
    public static IReadOnlyList<string> Errors(LabelDocument document)
    {
        using var arrangement = LabelArrangement.Arrange(document, Values(document), RenderTarget.Print);
        return [.. arrangement.Items.Where(i => i.Error is not null).Select(i => i.Item.GetType().Name + ": " + i.Error)];
    }

    /// <summary>Anzahl unterschiedlicher Punkte zweier Raster (verschiedene Größe = alle).</summary>
    public static int Difference(bool[,] a, bool[,] b)
    {
        if (a.GetLength(0) != b.GetLength(0) || a.GetLength(1) != b.GetLength(1)) return int.MaxValue;
        int count = 0;
        for (int y = 0; y < a.GetLength(0); y++)
            for (int x = 0; x < a.GetLength(1); x++)
                if (a[y, x] != b[y, x]) count++;
        return count;
    }

    /// <summary>Schwarze Punkte eines Rasters.</summary>
    public static int Black(bool[,] a)
    {
        int count = 0;
        foreach (bool b in a)
            if (b) count++;
        return count;
    }
}
