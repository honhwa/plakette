// SPDX-License-Identifier: MIT
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using Plakette.Core.Resources;
using SkiaSharp;
using Svg;
using Svg.Skia;

namespace Plakette.Core.Rendering.Images;

/// <summary>
/// SVG (auch gzip-komprimiert als SVGZ) mit Svg.Skia als Vektor: im Druck in der Auflösung des Druckers gerastert,
/// Breite/Höhe/viewBox und Einheiten wertet Svg.Skia aus. Vor dem Lesen wird die Datei bereinigt: keine Entitäten
/// (DTD), keine Skripte, Ereignisse oder fremden Objekte, keine Verweise auf andere Dateien oder das Netz (nur „#…“ und
/// eingebettete „data:“-Bilder), höchstens <see cref="ImageLimits.MaxSvgElements"/> Elemente nach dem Auflösen aller
/// &lt;use&gt;-Verweise. Eingebettete SVG-Bilder („data:image/svg+xml“, auch gzip) werden ebenso bereinigt, mit demselben
/// Budget für Elemente, Tiefe und Zeit (SEC-002); andere eingebettete Daten als Rasterbilder fallen weg. JavaScript bleibt aus.
/// </summary>
internal static partial class SvgDecoder
{
    private const string XLink = "http://www.w3.org/1999/xlink";

    static SvgDecoder()
    {
        // Svg.Custom liest sonst Bilder, Elemente und Entitäten aus Dateien oder dem Netz nach
        SvgDocument.ResolveExternalImages = ExternalType.None;
        SvgDocument.ResolveExternalElements = ExternalType.None;
        SvgDocument.ResolveExternalXmlEntites = ExternalType.None;
        SvgDocument.DisableDtdProcessing = true;
    }

    public static DecodedImage Decode(byte[] data)
    {
        string text = Sanitize(Unzip(data));
        var svg = new SKSvg();
        try
        {
            svg.Settings.EnableJavaScript = false;
            svg.Settings.EnableExternalJavaScript = false;
            var picture = svg.FromSvg(text) ?? throw ImageDecodeException.Damaged();
            var bounds = picture.CullRect;
            if (!(bounds.Width > 0 && bounds.Height > 0) || !float.IsFinite(bounds.Width) || !float.IsFinite(bounds.Height))
                throw ImageDecodeException.Damaged();
            return new PictureImage(picture, bounds, ImageFormat.Svg, svg);
        }
        catch
        {
            svg.Dispose();
            throw;
        }
    }

    /// <summary>SVGZ entpacken (höchstens <see cref="ImageLimits.MaxFileBytes"/>), sonst den Text lesen.</summary>
    private static byte[] Unzip(byte[] data)
    {
        if (data.Length < 2 || data[0] != 0x1F || data[1] != 0x8B) return data;
        using var input = new MemoryStream(data, writable: false);
        using var gzip = new GZipStream(input, CompressionMode.Decompress);
        using var output = new MemoryStream();
        var chunk = new byte[81920];
        int read;
        while ((read = gzip.Read(chunk)) > 0)
        {
            output.Write(chunk, 0, read);
            if (output.Length > ImageLimits.MaxFileBytes) throw new ImageDecodeException(ImageStrings.Image_Error_SvgUnsafe);
        }
        return output.ToArray();
    }

    /// <summary>Größte Tiefe eingebetteter SVG-Bilder („data:image/svg+xml“ in einem SVG in einem SVG …).</summary>
    internal const int MaxEmbeddedDepth = 4;

    /// <summary>Höchstdauer der Bereinigung eines SVG samt aller eingebetteten SVG-Bilder.</summary>
    internal static readonly TimeSpan SanitizeTimeLimit = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Gemeinsames Budget einer Bereinigung über alle eingebetteten Dokumente: Elemente (nach dem Auflösen der
    /// Verweise), Tiefe der Einbettung und Zeit.
    /// </summary>
    private sealed class Budget(TimeSpan limit)
    {
        private readonly System.Diagnostics.Stopwatch _watch = System.Diagnostics.Stopwatch.StartNew();

        public long Elements;

        public int Depth;

        public void Check()
        {
            if (_watch.Elapsed > limit || Elements > ImageLimits.MaxSvgElements) throw new ImageDecodeException(ImageStrings.Image_Error_SvgUnsafe);
        }
    }

    /// <summary>Bereinigt das SVG (siehe Klasse) und gibt den Text zurück.</summary>
    /// <exception cref="ImageDecodeException">Entitäten, zu viele Elemente, zu tief, zu lange, Kreise über &lt;use&gt; oder kein SVG.</exception>
    internal static string Sanitize(byte[] data) => Sanitize(data, new Budget(SanitizeTimeLimit));

    /// <summary>Für Tests: mit eigener Höchstdauer.</summary>
    internal static string Sanitize(byte[] data, TimeSpan limit) => Sanitize(data, new Budget(limit));

    private static string Sanitize(byte[] data, Budget budget)
    {
        string text;
        try
        {
            text = new UTF8Encoding(false, true).GetString(data);
        }
        catch (DecoderFallbackException)
        {
            text = Encoding.Latin1.GetString(data);
        }
        if (text.Contains("<!ENTITY", StringComparison.OrdinalIgnoreCase)) throw new ImageDecodeException(ImageStrings.Image_Error_SvgUnsafe);
        XDocument document;
        try
        {
            var settings = new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Ignore,
                XmlResolver = null,
                MaxCharactersFromEntities = 0,
                MaxCharactersInDocument = ImageLimits.MaxFileBytes,
            };
            using var reader = XmlReader.Create(new StringReader(text), settings);
            document = XDocument.Load(reader, LoadOptions.None);
        }
        catch (XmlException ex)
        {
            throw ImageDecodeException.Damaged(ex);
        }
        var root = document.Root;
        if (root is null || root.Name.LocalName != "svg") throw ImageDecodeException.Damaged();
        budget.Check();

        // Verarbeitungsanweisungen (z. B. xml-stylesheet) und alles Ausführbare entfernen
        document.DescendantNodes().OfType<XProcessingInstruction>().ToList().ForEach(p => p.Remove());
        root.DescendantsAndSelf().Where(e => e.Name.LocalName is "script" or "foreignObject" or "iframe" or "handler" or "listener")
            .ToList().ForEach(e => e.Remove());
        // Kosten eingebetteter SVG-Bilder je Element (zählen bei jedem Verweis auf das Element mit)
        var embedded = new Dictionary<XElement, long>();
        int count = 0;
        foreach (var element in root.DescendantsAndSelf())
        {
            if (++count % 1024 == 0) budget.Check();
            foreach (var attribute in element.Attributes().ToList())
            {
                string name = attribute.Name.LocalName;
                if (name.StartsWith("on", StringComparison.OrdinalIgnoreCase)) attribute.Remove();
                else if (name == "href" && !IsLocalReference(attribute.Value)) attribute.Remove();
                else if (name == "href" && IsDataUri(attribute.Value))
                {
                    if (SanitizeDataUri(attribute.Value, budget, out long cost) is { } safe)
                    {
                        attribute.Value = safe;
                        if (cost > 0) embedded[element] = embedded.GetValueOrDefault(element) + cost;
                    }
                    else attribute.Remove();
                }
                else if (name == "style" || attribute.Value.Contains("url(", StringComparison.OrdinalIgnoreCase)) attribute.Value = Neutralize(attribute.Value);
            }
            if (element.Name.LocalName == "style") element.Value = Neutralize(element.Value);
        }
        budget.Elements += CheckComplexity(root, embedded, budget);
        budget.Check();
        return document.ToString(SaveOptions.DisableFormatting);
    }

    private static bool IsDataUri(string value) => value.TrimStart().StartsWith("data:", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Ein eingebettetes Bild („data:…“): Rasterbilder (PNG, JPEG, GIF, WebP, BMP) bleiben, wenn ihr Inhalt dazu passt;
    /// ein SVG (auch gzip-komprimiert) wird entpackt, mit demselben Budget bereinigt und neu eingebettet; alles andere fällt
    /// weg (null). <paramref name="cost"/> = Elemente des eingebetteten SVG.
    /// </summary>
    private static string? SanitizeDataUri(string value, Budget budget, out long cost)
    {
        cost = 0;
        var v = value.Trim();
        int comma = v.IndexOf(',', StringComparison.Ordinal);
        if (comma < 5) return null;
        var meta = v[5..comma].ToLowerInvariant();
        var parts = meta.Split(';', StringSplitOptions.TrimEntries);
        var mediaType = parts[0];
        bool base64 = parts.Contains("base64");
        var payload = v[(comma + 1)..];
        if (payload.Length > ImageLimits.MaxFileBytes / 3 * 4 + 1024) throw new ImageDecodeException(ImageStrings.Image_Error_SvgUnsafe);
        byte[] bytes;
        try
        {
            bytes = base64 ? Convert.FromBase64String(payload.Trim()) : Encoding.UTF8.GetBytes(Uri.UnescapeDataString(payload));
        }
        catch (FormatException)
        {
            return null;
        }
        if (bytes.Length >= 2 && bytes[0] == 0x1F && bytes[1] == 0x8B) bytes = Unzip(bytes);
        var format = ImageFormats.Detect(bytes);
        if (format is ImageFormat.Png or ImageFormat.Jpeg or ImageFormat.Gif or ImageFormat.WebP or ImageFormat.Bmp
            && mediaType is "" or "image/png" or "image/jpeg" or "image/jpg" or "image/gif" or "image/webp" or "image/bmp")
            return v;
        if (format != ImageFormat.Svg && mediaType is not ("image/svg+xml" or "image/svg")) return null;
        if (budget.Depth >= MaxEmbeddedDepth) throw new ImageDecodeException(ImageStrings.Image_Error_SvgUnsafe);
        budget.Depth++;
        long before = budget.Elements;
        string inner;
        try
        {
            inner = Sanitize(bytes, budget);
        }
        finally
        {
            budget.Depth--;
        }
        cost = budget.Elements - before;
        // Das eingebettete Dokument zählt bei jedem Verweis auf sein Element (CheckComplexity), hier nicht doppelt
        budget.Elements = before;
        return "data:image/svg+xml;base64," + Convert.ToBase64String(Encoding.UTF8.GetBytes(inner));
    }

    /// <summary>Verweise nur innerhalb der Datei („#id“) oder auf eingebettete Bilder („data:“).</summary>
    private static bool IsLocalReference(string value)
    {
        var v = value.Trim();
        return v.StartsWith('#') || v.StartsWith("data:", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>CSS: @import und url(…) auf fremde Ziele entfernen.</summary>
    private static string Neutralize(string css)
    {
        css = ImportRule().Replace(css, "");
        return ExternalUrl().Replace(css, "none");
    }

    [GeneratedRegex(@"@import[^;]*;?", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ImportRule();

    [GeneratedRegex(@"url\(\s*(['""]?)(?!\s*#|\s*data:image/(?:png|jpe?g|gif|webp|bmp)[;,])[^)]*\)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ExternalUrl();

    /// <summary>
    /// Zählt die Elemente nach dem Auflösen aller &lt;use&gt;-Verweise (eine Kette von Verweisen kann sich sonst
    /// vervielfachen) und lehnt Kreise ab.
    /// </summary>
    private static long CheckComplexity(XElement root, Dictionary<XElement, long> embedded, Budget budget)
    {
        var byId = new Dictionary<string, XElement>(StringComparer.Ordinal);
        foreach (var element in root.DescendantsAndSelf())
            if (element.Attribute("id")?.Value is { Length: > 0 } id) byId.TryAdd(id, element);
        var cost = new Dictionary<XElement, long>();
        var active = new HashSet<XElement>();

        long Cost(XElement element, int depth)
        {
            if (cost.TryGetValue(element, out long known)) return known;
            // Tiefe Verschachtelung brächte auch Svg.Skia (rekursiv) an den Rand des Stapels
            if (depth > MaxDepth || !active.Add(element)) throw new ImageDecodeException(ImageStrings.Image_Error_SvgUnsafe);
            long total = 1 + embedded.GetValueOrDefault(element);
            if (cost.Count % 1024 == 0) budget.Check();
            foreach (var child in element.Elements())
            {
                total += Cost(child, depth + 1);
                if (total + budget.Elements > ImageLimits.MaxSvgElements) throw new ImageDecodeException(ImageStrings.Image_Error_SvgUnsafe);
            }
            if (element.Name.LocalName is "use" or "tref" or "textPath" or "feImage" or "pattern" or "linearGradient" or "radialGradient")
            {
                string? reference = (element.Attribute(XName.Get("href", XLink)) ?? element.Attribute("href"))?.Value;
                if (reference is { Length: > 1 } && reference[0] == '#' && byId.TryGetValue(reference[1..], out var target))
                    total += Cost(target, depth + 1);
            }
            if (total + budget.Elements > ImageLimits.MaxSvgElements) throw new ImageDecodeException(ImageStrings.Image_Error_SvgUnsafe);
            active.Remove(element);
            cost[element] = total;
            return total;
        }

        return Cost(root, 0);
    }

    /// <summary>Größte Tiefe der Verschachtelung (Elemente und &lt;use&gt;-Verweise).</summary>
    private const int MaxDepth = 200;
}
