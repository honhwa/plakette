// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using Plakette.Core.Data;
using Plakette.Core.Extensibility;
using Plakette.Core.Model;
using Plakette.Core.Rendering;
using Plakette.Core.Resources;
using SkiaSharp;

namespace Plakette.Core.Export;

/// <summary>
/// SVG (E6): das Etikett als Vektorgrafik in seiner echten Größe (mm, <c>viewBox</c> in Druckerpunkten). Formen und
/// Barcodes als Vektor, Text als Umrisse (unabhängig von installierten Schriften), Bilder als eingebettetes PNG.
/// Invertierte Objekte (<c>^FR</c>, Invertierungsfläche) kann SVG nicht mischen: ihr Bereich kommt als 1-Bit-Raster
/// dessen, was bis dahin gezeichnet ist – wie gedruckt. Ein Etikett je Datei.
/// </summary>
public sealed class SvgExporter : ILabelExporter
{
    private static readonly XNamespace Svg = "http://www.w3.org/2000/svg";
    private static readonly string[] s_used = [ExportKeys.Mode, ExportKeys.Title];

    /// <inheritdoc/>
    public string Id => "svg";

    /// <inheritdoc/>
    public string DisplayName => ExportStrings.Export_Format_Svg;

    /// <inheritdoc/>
    public IReadOnlyList<string> Extensions { get; } = [".svg"];

    /// <inheritdoc/>
    public ExportResult Export(LabelDocument document, Stream output, ExportOptions options, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(options);
        var settings = ExportSettings.Parse(options.Settings);
        var warnings = new List<string>(ExportSettings.Unused(options.Settings, s_used, DisplayName));
        var targets = LabelExport.Targets(document, options);
        if (targets.Count > 1)
            throw new LabelExportException(string.Format(CultureInfo.CurrentCulture, ExportStrings.Export_OneLabelOnly, DisplayName, targets.Count));
        var view = LabelExport.View(document, targets[0].LabelIndex, options.Dpi);
        var data = targets[0].Data;
        var (width, height) = LabelExport.DotSize(view);
        cancellationToken.ThrowIfCancellationRequested();

        using var raw = new MemoryStream();
        if (settings.Mode == ExportMode.Printed) WritePrinted(raw, view, data, width, height);
        else WriteVector(raw, view, data, width, height);
        cancellationToken.ThrowIfCancellationRequested();

        raw.Position = 0;
        var svg = Finish(raw, view, width, height, LabelExport.TitleOf(view, settings), warnings);
        var counting = new LabelExport.CountingStream(output);
        using (var writer = XmlWriter.Create(counting, new XmlWriterSettings { Encoding = new UTF8Encoding(false), Indent = true, IndentChars = "  ", NewLineChars = "\n" }))
            svg.Save(writer);
        counting.Flush();
        return new ExportResult(counting.Count, warnings.Distinct(StringComparer.Ordinal).ToList());
    }

    private static void WritePrinted(Stream raw, LabelDocument view, ResolvedLabel data, int width, int height)
    {
        using var raster = LabelExport.PrintRaster(view, data);
        using (var canvas = SKSvgCanvas.Create(new SKRect(0, 0, width, height), raw))
            canvas.DrawBitmap(raster, 0, 0);
    }

    private static void WriteVector(Stream raw, LabelDocument view, ResolvedLabel data, int width, int height)
    {
        using var arrangement = LabelExport.Arrange(view, data);
        bool inverts = arrangement.Items.Any(p => p.Item.Inverted || p.Drawing is { Inverts: true });
        // Für invertierte Objekte: dasselbe Etikett als Raster, Objekt für Objekt mitgezeichnet
        using var raster = inverts ? LabelRenderer.Allocate(width, height) : null;
        using var rasterCanvas = raster is null ? null : new SKCanvas(raster);
        int drawnUpTo = -1;
        using (var canvas = SKSvgCanvas.Create(new SKRect(0, 0, width, height), raw))
        {
            if (rasterCanvas is not null)
            {
                rasterCanvas.Clear(SKColors.White);
                Rendering.Images.BackgroundDrawing.Draw(rasterCanvas, view, RenderTarget.Print, false);
            }
            LabelExport.Draw(canvas, view, arrangement, (placed, index) =>
            {
                if (rasterCanvas is null) return false;
                for (int i = drawnUpTo + 1; i <= index; i++) LabelRenderer.DrawItem(rasterCanvas, arrangement.Items[i], false);
                drawnUpTo = index;
                if (!placed.Item.Inverted && placed.Drawing is not { Inverts: true }) return false;
                rasterCanvas.Flush();
                var bounds = placed.Bounds;
                var area = SKRectI.Intersect(new SKRectI(bounds.X, bounds.Y, bounds.Right, bounds.Bottom), new SKRectI(0, 0, width, height));
                if (area.IsEmpty) return true;
                using var patch = Patch(raster!, area);
                canvas.DrawBitmap(patch, area.Left, area.Top);
                return true;
            });
        }
    }

    /// <summary>Ausschnitt des Rasters in 1 Bit (Schwelle wie im Druck).</summary>
    private static SKBitmap Patch(SKBitmap raster, SKRectI area)
    {
        var patch = new SKBitmap(new SKImageInfo(area.Width, area.Height, SKColorType.Bgra8888, SKAlphaType.Opaque));
        var source = raster.GetPixelSpan();
        var target = patch.GetPixelSpan();
        for (int y = 0; y < area.Height; y++)
        {
            for (int x = 0; x < area.Width; x++)
            {
                int i = (area.Top + y) * raster.RowBytes + (area.Left + x) * 4;
                byte v = MonochromeImage.Luminance(source[i + 2], source[i + 1], source[i]) < LabelExport.PrintThreshold ? (byte)0 : (byte)255;
                int t = y * patch.RowBytes + x * 4;
                target[t] = target[t + 1] = target[t + 2] = v;
                target[t + 3] = 255;
            }
        }
        return patch;
    }

    /// <summary>Größe in mm, <c>viewBox</c> in Punkten, Titel, Text als Umrisse.</summary>
    private static XDocument Finish(Stream raw, LabelDocument view, int width, int height, string title, List<string> warnings)
    {
        var svg = XDocument.Load(XmlReader.Create(raw, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null }));
        var root = svg.Root!;
        var setup = view.Setup;
        // Größe des Etiketts; die viewBox hat die gerundeten Druckerpunkte
        root.SetAttributeValue("width", Mm(setup.WidthMm) + "mm");
        root.SetAttributeValue("height", Mm(setup.HeightMm) + "mm");
        root.SetAttributeValue("viewBox", string.Create(CultureInfo.InvariantCulture, $"0 0 {width} {height}"));
        if (title.Length > 0) root.AddFirst(new XElement(Svg + "title", title));
        foreach (var text in root.Descendants(Svg + "text").ToList())
        {
            if (TextToPath(text) is { } path) text.ReplaceWith(path);
            else warnings.Add(string.Format(CultureInfo.CurrentCulture, ExportStrings.Export_Svg_TextKept, (string?)text.Attribute("font-family") ?? ""));
        }
        return svg;
    }

    /// <summary>
    /// Ein <c>&lt;text&gt;</c> der SVG-Ausgabe von Skia (je Zeichen eine x-Lage, Leerraum der Einrückung am Rand) als
    /// <c>&lt;path&gt;</c> mit derselben Schrift, wie sie der Renderer auflöst; null, wenn das nicht eindeutig geht.
    /// </summary>
    internal static XElement? TextToPath(XElement text)
    {
        string family = ((string?)text.Attribute("font-family") ?? "").Trim().Trim('"', '\'');
        if (!float.TryParse((string?)text.Attribute("font-size"), NumberStyles.Float, CultureInfo.InvariantCulture, out float size) || size <= 0) return null;
        var xs = Numbers((string?)text.Attribute("x"));
        var ys = Numbers((string?)text.Attribute("y"));
        string content = StripIndent(text.Value);
        var runes = content.EnumerateRunes().ToList();
        if (runes.Count == 0) return new XElement(Svg + "g");
        if (xs.Count != runes.Count || ys.Count is not 1 && ys.Count != runes.Count) return null;
        int weight = int.TryParse((string?)text.Attribute("font-weight"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int w) ? w
            : string.Equals((string?)text.Attribute("font-weight"), "bold", StringComparison.OrdinalIgnoreCase) ? 700 : 400;
        string? style = (string?)text.Attribute("font-style");
        bool italic = style is "italic" or "oblique";
        var typeface = Typeface(family, weight, italic);
        if (typeface is null) return null;
        using var font = new SKFont(typeface, size);
        using var path = new SKPath();
        for (int i = 0; i < runes.Count; i++)
        {
            if (Rune.IsWhiteSpace(runes[i])) continue;
            float y = ys.Count == 1 ? ys[0] : ys[i];
            using var glyph = font.GetTextPath(runes[i].ToString(), new SKPoint(xs[i], y));
            if (glyph is not null) path.AddPath(glyph);
        }
        var result = new XElement(Svg + "path", new XAttribute("d", path.ToSvgPathData()));
        foreach (var attribute in text.Attributes())
        {
            string name = attribute.Name.LocalName;
            if (name is "x" or "y" or "dx" or "dy" || name.StartsWith("font-", StringComparison.Ordinal) || name is "text-anchor" or "letter-spacing" or "word-spacing") continue;
            result.SetAttributeValue(attribute.Name, attribute.Value);
        }
        return result;
    }

    /// <summary>Dieselbe Schrift wie im Renderer: eingebettetes Inter bzw. die Systemschrift dieser Familie.</summary>
    private static SKTypeface? Typeface(string family, int weight, bool italic)
    {
        bool bold = weight >= 600;
        if (family.Length == 0) return null;
        if (string.Equals(family, EmbeddedFonts.InterFamily, StringComparison.OrdinalIgnoreCase)) return bold ? EmbeddedFonts.InterBold : EmbeddedFonts.InterRegular;
        var typeface = EmbeddedFonts.Resolve(family, bold, italic, out _, out _, out bool substituted);
        if (!substituted && typeface is not null) return typeface;
        var system = SKFontManager.Default.MatchFamily(family, new SKFontStyle(weight, (int)SKFontStyleWidth.Normal, italic ? SKFontStyleSlant.Italic : SKFontStyleSlant.Upright));
        return system is not null && string.Equals(system.FamilyName, family, StringComparison.OrdinalIgnoreCase) ? system : null;
    }

    /// <summary>Entfernt die Einrückung, die Skia um den Text schreibt (Zeilenumbruch und Tabulatoren).</summary>
    private static string StripIndent(string value)
    {
        int start = 0, end = value.Length;
        if (start < end && value[start] == '\n')
        {
            start++;
            while (start < end && value[start] == '\t') start++;
        }
        int last = value.LastIndexOf('\n');
        if (last >= start && value.AsSpan(last + 1).Trim('\t').IsEmpty) end = last;
        return value[start..end];
    }

    private static List<float> Numbers(string? list)
    {
        var result = new List<float>();
        if (list is null) return result;
        foreach (var part in list.Split([',', ' '], StringSplitOptions.RemoveEmptyEntries))
            if (float.TryParse(part, NumberStyles.Float, CultureInfo.InvariantCulture, out float v)) result.Add(v);
        return result;
    }

    private static string Mm(double mm) => Math.Round(mm, 3).ToString(CultureInfo.InvariantCulture);
}
