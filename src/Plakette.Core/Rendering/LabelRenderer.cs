// SPDX-License-Identifier: MIT
using System.Globalization;
using Plakette.Core.Data;
using Plakette.Core.Model;
using Plakette.Core.Resources;
using SkiaSharp;

namespace Plakette.Core.Rendering;

/// <summary>Einstellungen für <see cref="LabelRenderer.Render"/>.</summary>
public sealed record RenderOptions
{
    /// <summary>Pixel je Druckerpunkt (1 = ein Pixel je Punkt).</summary>
    public double Scale { get; init; } = 1;

    /// <summary>
    /// Gesetzt: 1-Bit-Ausgabe, Pixel dunkler als die Schwelle (0 … 255) werden schwarz, sonst weiß – 0 = alles weiß,
    /// 255 = alles außer reinem Weiß schwarz.
    /// </summary>
    public int? MonochromeThreshold { get; init; }

    /// <summary>Fehler (z. B. ungültiger Barcode) rot am Objekt zeigen – für Designer und Vorschau, nie für den Druck.</summary>
    public bool ShowErrors { get; init; }

    /// <summary>
    /// Druck und Druckvorschau (Standard: nur, was gedruckt wird) oder Designer (auch nicht druckbare Objekte,
    /// Entwurfsebenen und Vorlagenbilder, ohne im Designer ausgeblendete Ebenen).
    /// </summary>
    public RenderTarget Target { get; init; } = RenderTarget.Print;

    /// <summary>
    /// Punktraster je Auflösung (Spezifikation 0.3 §4.6, z. B. <c>PrinterLanguageInfo.DotsPerMm</c> der Sprache des Drucks):
    /// Vorschau und Erzeuger einer Sprache rendern mit demselben Raster. null = das der ZPL-Drucker
    /// (<see cref="Units.DotsPerMm(int)"/>, Ausgabe wie 0.2).
    /// </summary>
    public Func<int, double>? DotsPerMm { get; init; }
}

/// <summary>
/// Zeichnet ein Etikett (Spezifikation §6.4): weiß, 1 Pixel = 1 Punkt (× <see cref="RenderOptions.Scale"/>), Objekte in
/// der Reihenfolge von <see cref="LabelArrangement"/> (Ebenen, Gruppen, relative Positionen);
/// <see cref="LabelItem.Inverted"/> wirkt wie ZPL <c>^FR</c> (schwarz ↔ weiß im Objektbereich).
/// </summary>
public static class LabelRenderer
{
    /// <summary>
    /// Größte Bildfläche in Pixeln (Etikett × Maßstab bzw. ein einzelnes Objekt). Das größte zulässige Etikett
    /// (400 × 1000 mm bei 600 dpi = 24 Punkte je mm, 9600 × 24000 Punkte) passt bei Maßstab 1 gerade hinein; größer wird abgelehnt.
    /// </summary>
    public const long MaxPixels = 230_400_000;

    /// <summary>Farbe der Fehlermarkierung.</summary>
    private static readonly SKColor s_errorColor = new(0xD1, 0x34, 0x38);

    /// <summary>Das Etikett mit den Werten <paramref name="data"/> als Bild. Der Aufrufer gibt das Bild frei.</summary>
    /// <exception cref="ArgumentOutOfRangeException">Maßstab nicht positiv oder das Bild würde größer als <see cref="MaxPixels"/>.</exception>
    /// <exception cref="InsufficientMemoryException">Der Speicher für das Bild reicht nicht (übersetzte Meldung).</exception>
    /// <exception cref="InvalidOperationException">
    /// Bilddaten erweisen sich erst beim Zeichnen als unvollständig (nur möglich, wenn ihre Prüfung beim Vorbereiten
    /// mangels Speicher entfiel); die Meldung ist übersetzt. Sonst sind solche Daten ein Objektfehler.
    /// </exception>
    public static SKBitmap Render(LabelDocument document, ResolvedLabel data, RenderOptions options)
    {
        ArgumentNullException.ThrowIfNull(document);
        return RenderPage(document, document.PrimaryLabel.MainPage, data, options);
    }

    /// <summary>
    /// B10: eine bestimmte Seite des ersten Etiketts (Rückseite, Kopf, Fuß) als Bild in der Höhe der Seite
    /// (<see cref="LabelPage.HeightMm"/>, sonst die des Etiketts). Der Hintergrund gehört zur Hauptseite.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">Wie <see cref="Render"/>.</exception>
    public static SKBitmap RenderPage(LabelDocument document, LabelPage page, ResolvedLabel data, RenderOptions options)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(page);
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(options);
        if (!double.IsFinite(options.Scale) || options.Scale <= 0) throw new ArgumentOutOfRangeException(nameof(options));

        DotPitch dpi = DotPitch.Of(document.Setup.Dpi, options.DotsPerMm);
        var label = document.PrimaryLabel;
        bool main = ReferenceEquals(page, label.MainPage);
        int labelWidth = LabelLayout.Dots(document.Setup.WidthMm, dpi), labelHeight = LabelLayout.Dots(page.HeightMm ?? document.Setup.HeightMm, dpi);
        int width = Math.Max(1, (int)Math.Ceiling(labelWidth * options.Scale));
        int height = Math.Max(1, (int)Math.Ceiling(labelHeight * options.Scale));
        if ((long)width * height > MaxPixels)
            throw new ArgumentOutOfRangeException(nameof(options), string.Format(CultureInfo.CurrentCulture, DesignerStrings.Render_TooLarge, width, height));

        var bitmap = Allocate(width, height);
        try
        {
            using (var canvas = new SKCanvas(bitmap))
            {
                canvas.Clear(SKColors.White);
                canvas.Scale((float)options.Scale);
                // B7: Hintergrund des Etiketts (Farbe nur im Designer, Bild im Druck nur mit „mitdrucken“)
                if (main) Images.BackgroundDrawing.Draw(canvas, document, options.Target, options.ShowErrors, dpi);
                using var arrangement = LabelArrangement.Arrange(label, page, data, options.Target, document, dpi);
                foreach (var placed in arrangement.Items) DrawItem(canvas, placed, options.ShowErrors);
                canvas.Flush();
            }
            if (options.MonochromeThreshold is { } threshold) ApplyThreshold(bitmap, Math.Clamp(threshold, 0, 255));
            return bitmap;
        }
        catch
        {
            bitmap.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Ein Objekt allein als Bild in der Größe seines umschließenden Rechtecks (nach der Drehung), schwarz auf weiß,
    /// ohne Invertieren (das übernimmt ZPL <c>^FR</c>) – für die Grafik-Anteile im ZPL (<c>^GFA</c>). Der Aufrufer gibt
    /// das Bild frei.
    /// </summary>
    /// <exception cref="InvalidOperationException">Das Objekt hat einen Fehler (z. B. ungültige Bilddaten); die Meldung ist übersetzt.</exception>
    /// <exception cref="InsufficientMemoryException">Der Speicher für das Bild reicht nicht (übersetzte Meldung).</exception>
    public static SKBitmap RenderItem(LabelItem item, string resolvedContent, DotPitch dpi)
    {
        ArgumentNullException.ThrowIfNull(item);
        using var drawing = LabelLayout.Prepare(item, resolvedContent, dpi);
        return RenderItem(item, drawing, dpi);
    }

    /// <summary>Wie <see cref="RenderItem(LabelItem, string, int)"/>, mit einem schon vorbereiteten Objekt (Text mit Größengruppe, B7: Bilder im ZPL ohne zweites Lesen der Datei).</summary>
    internal static SKBitmap RenderItem(LabelItem item, ItemDrawing drawing, DotPitch dpi) => RenderItem(item, drawing, dpi, SKColors.Black);

    /// <summary>
    /// Wie <see cref="RenderItem(LabelItem, ItemDrawing, int)"/> mit der Tinte <paramref name="ink"/>: Weiß zeichnet ein
    /// Objekt in heller Farbe (weiße Tinte) schwarz – die Maske der weißen Schrift im ZPL.
    /// </summary>
    internal static SKBitmap RenderItem(LabelItem item, ItemDrawing drawing, DotPitch dpi, SKColor ink)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(drawing);
        if (drawing.Error is { } error) throw new InvalidOperationException(error);
        var bounds = LabelLayout.BoundsOf(item, drawing.Width, drawing.Height, dpi, drawing.Prerotated);
        if ((long)bounds.Width * bounds.Height > MaxPixels)
            throw new InvalidOperationException(string.Format(CultureInfo.CurrentCulture, DesignerStrings.Render_TooLarge, bounds.Width, bounds.Height));
        var bitmap = Allocate(Math.Max(1, bounds.Width), Math.Max(1, bounds.Height));
        try
        {
            using var canvas = new SKCanvas(bitmap);
            canvas.Clear(SKColors.White);
            canvas.Translate(-bounds.X, -bounds.Y);
            DrawRotated(canvas, drawing, item.Angle, bounds, ink);
            canvas.Flush();
            return bitmap;
        }
        catch
        {
            bitmap.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Vorschau gelesener Tag-Daten (Read &amp; Print, B10): der Vorschauwert, sonst „?“ in der Länge der gelesenen
    /// Daten (Hex: zwei Zeichen je Byte; ohne Länge 16 für die Tag-Kennung und Nutzdaten, 24 für die EPC).
    /// </summary>
    public static string ReadPreview(RfidReadSource read)
    {
        ArgumentNullException.ThrowIfNull(read);
        if (!string.IsNullOrEmpty(read.Preview)) return read.Preview;
        int bytes = read.Unit == RfidReadUnit.Blocks ? read.Length * 2 : read.Length;
        int chars = bytes > 0
            ? (read.Format == RfidReadFormat.Hex ? bytes * 2 : bytes)
            : read.Source == RfidReadSourceKind.Epc ? 24 : 16;
        return new string('?', Math.Clamp(chars, 1, 512));
    }

    /// <summary>
    /// Inhalt eines Text- oder Barcode-Objekts (auch Textfeld und Text auf Bogen) mit eingesetzten Werten; beim
    /// formatierten Text die Inhalte der Stücke, getrennt durch U+001F; bei einem verknüpften Bild dessen Pfad (B7);
    /// bei anderen Objekten leer. Fehler (Syntax,
    /// fehlender Wert) als übersetzte Meldung in <paramref name="error"/>.
    /// </summary>
    public static string ResolveContent(LabelItem item, ResolvedLabel data, out string? error)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(data);
        error = null;
        if (item is RichTextItem rich) return RichTextDrawing.ResolveContent(rich, data, out error);
        // B10: Read & Print – der Inhalt kommt beim Druck vom Tag; die Vorschau zeigt den Vorschauwert bzw. „?“
        if (item is TextItem { ReadFromTag: { } read }) return ReadPreview(read);
        if (item is BarcodeItem { ReadFromTag: { } barcodeRead }) return ReadPreview(barcodeRead);
        string? source = item switch
        {
            TextItemBase text => text.Content,
            BarcodeItem barcode => barcode.Content,
            // B7: verknüpftes Bild bzw. Bild aus einer Datenquelle – der Inhalt ist der Pfad mit eingesetzten Werten
            ImageItem image when Images.ImageSources.UsesPath(image) => image.Path,
            _ => null,
        };
        if (source is null) return "";
        var template = Template.Parse(source);
        if (!template.IsValid)
        {
            error = template.Error;
            return source;
        }
        try
        {
            string value = template.Render(data.Values);
            // Inhaltsregeln der Texte (B5 mit den Regeln von B6): erlaubte Zeichen und Längen prüfen, dann die
            // Inhaltsmaske – auf den eingesetzten Inhalt, für Vorschau und Druck gleich
            if (item is not TextItemBase) return value;
            var masked = ContentMask.ApplyRules(item.Rules, value, out var ruleError);
            error = ruleError;
            return masked;
        }
        catch (TemplateException ex)
        {
            error = ex.Message;
            return source;
        }
    }

    /// <summary>
    /// Neues BGRA-Bild. Scheitert Skia am Speicher („Unable to allocate pixels“), wird daraus eine
    /// <see cref="InsufficientMemoryException"/> mit übersetzter Meldung.
    /// </summary>
    internal static SKBitmap Allocate(int width, int height, SKAlphaType alphaType = SKAlphaType.Premul)
    {
        try
        {
            var bitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Bgra8888, alphaType));
            if (bitmap.GetPixels() != IntPtr.Zero) return bitmap;
            bitmap.Dispose();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            throw new InsufficientMemoryException(string.Format(CultureInfo.CurrentCulture, DesignerStrings.Render_TooLarge, width, height), ex);
        }
        throw new InsufficientMemoryException(string.Format(CultureInfo.CurrentCulture, DesignerStrings.Render_TooLarge, width, height));
    }

    /// <summary>
    /// Was im Druck unter einem Objekt liegt: Hintergrundbild und die ersten <paramref name="count"/> Objekte der
    /// Anordnung, als Bild des Rechtecks <paramref name="area"/> (für weiße Schrift im ZPL). Der Aufrufer gibt es frei.
    /// </summary>
    internal static SKBitmap RenderBeneath(LabelDocument document, IReadOnlyList<PlacedItem> items, int count, DotRect area)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(items);
        var bitmap = Allocate(Math.Max(1, area.Width), Math.Max(1, area.Height));
        try
        {
            using var canvas = new SKCanvas(bitmap);
            canvas.Clear(SKColors.White);
            canvas.Translate(-area.X, -area.Y);
            Images.BackgroundDrawing.Draw(canvas, document, RenderTarget.Print, false);
            for (int i = 0; i < count && i < items.Count; i++) DrawItem(canvas, items[i], false);
            canvas.Flush();
            return bitmap;
        }
        catch
        {
            bitmap.Dispose();
            throw;
        }
    }

    /// <summary>Zeichnet ein angeordnetes Objekt wie im Druck (Invertieren, Drehung; ohne Fehlermarkierung) – Teile einer <see cref="CompositeDrawing"/>.</summary>
    internal static void DrawPlaced(SKCanvas canvas, PlacedItem placed) => DrawItem(canvas, placed, false);

    internal static void DrawItem(SKCanvas canvas, PlacedItem placed, bool showErrors)
    {
        var bounds = placed.Bounds;
        if (placed.Error is not null || placed.Drawing is not { } drawing)
        {
            if (showErrors && !bounds.IsEmpty) DrawError(canvas, bounds);
            return;
        }
        var item = placed.Item;
        if (!item.Inverted && !drawing.Inverts)
        {
            DrawRotated(canvas, drawing, item.Angle, bounds, SKColors.Black);
            return;
        }
        // ^FR: weiß mit „Differenz“ über das Bisherige gelegt – schwarz ↔ weiß, wo das Objekt zeichnet. Die Ebene nur so
        // groß wie das Objekt: Ohne Grenzen legt Skia je invertiertem Objekt eine Ebene in Größe der ganzen Fläche an.
        using var layerPaint = new SKPaint { BlendMode = SKBlendMode.Difference };
        canvas.SaveLayer(new SKRect(bounds.X, bounds.Y, bounds.Right, bounds.Bottom), layerPaint);
        DrawRotated(canvas, drawing, item.Angle, bounds, SKColors.White);
        canvas.Restore();
    }

    /// <summary>
    /// Zeichnet das ungedrehte Objekt so gedreht (im Uhrzeigersinn um <paramref name="angle"/> Grad), dass sein
    /// umschließendes Rechteck bei <paramref name="bounds"/> liegt: Vierteldrehungen auf ganze Punkte genau, jeder andere
    /// Winkel um die Mitte des Rechtecks (freie Drehung). Eine schon gedrehte Zeichnung wird nur verschoben.
    /// </summary>
    private static void DrawRotated(SKCanvas canvas, ItemDrawing drawing, double angle, DotRect bounds, SKColor color)
    {
        int w = drawing.Width, h = drawing.Height;
        canvas.Save();
        double normalized = drawing.Prerotated ? 0 : ItemGeometry.NormalizeAngle(angle);
        if (!ItemGeometry.IsQuarterTurn(normalized))
        {
            canvas.Translate(bounds.X + bounds.Width / 2f, bounds.Y + bounds.Height / 2f);
            canvas.RotateDegrees((float)normalized);
            canvas.Translate(-w / 2f, -h / 2f);
            drawing.Draw(canvas, color);
            canvas.Restore();
            return;
        }
        switch (ItemGeometry.QuarterTurnOf(normalized))
        {
            case Rotation.R90:
                canvas.Translate(bounds.X + h, bounds.Y);
                canvas.RotateDegrees(90);
                break;
            case Rotation.R180:
                canvas.Translate(bounds.X + w, bounds.Y + h);
                canvas.RotateDegrees(180);
                break;
            case Rotation.R270:
                canvas.Translate(bounds.X, bounds.Y + w);
                canvas.RotateDegrees(270);
                break;
            default:
                canvas.Translate(bounds.X, bounds.Y);
                break;
        }
        drawing.Draw(canvas, color);
        canvas.Restore();
    }

    /// <summary>Fehler: rot getönte Fläche mit Rahmen und Kreuz im umschließenden Rechteck.</summary>
    internal static void DrawError(SKCanvas canvas, DotRect bounds)
    {
        var rect = new SKRect(bounds.X, bounds.Y, bounds.Right, bounds.Bottom);
        using var fill = new SKPaint { Color = s_errorColor.WithAlpha(0x40), Style = SKPaintStyle.Fill };
        canvas.DrawRect(rect, fill);
        float stroke = Math.Max(1, Math.Min(bounds.Width, bounds.Height) / 40f);
        using var line = new SKPaint { Color = s_errorColor, Style = SKPaintStyle.Stroke, StrokeWidth = stroke, IsAntialias = true };
        rect.Inflate(-stroke / 2, -stroke / 2);
        canvas.DrawRect(rect, line);
        canvas.DrawLine(rect.Left, rect.Top, rect.Right, rect.Bottom, line);
        canvas.DrawLine(rect.Left, rect.Bottom, rect.Right, rect.Top, line);
    }

    /// <summary>1-Bit: dunkler als die Schwelle → schwarz, sonst weiß (Helligkeit wie <see cref="MonochromeImage"/>).</summary>
    private static void ApplyThreshold(SKBitmap bitmap, int threshold)
    {
        var pixels = bitmap.GetPixelSpan();
        int rowBytes = bitmap.RowBytes;
        for (int y = 0; y < bitmap.Height; y++)
        {
            for (int x = 0; x < bitmap.Width; x++)
            {
                int i = y * rowBytes + x * 4;
                byte v = MonochromeImage.Luminance(pixels[i + 2], pixels[i + 1], pixels[i]) < threshold ? (byte)0 : (byte)255;
                pixels[i] = pixels[i + 1] = pixels[i + 2] = v;
                pixels[i + 3] = 255;
            }
        }
    }
}

/// <summary>1-Bit-Bilder für ZPL <c>^GFA</c>.</summary>
public static class MonochromeImage
{
    /// <summary>
    /// Wandelt ein Bild in 1 Bit je Pixel (1 = schwarz, höchstwertiges Bit links), Zeilen auf ganze Bytes aufgefüllt.
    /// <paramref name="dither"/>: Floyd-Steinberg statt fester Schwelle <paramref name="threshold"/> (0 … 255).
    /// </summary>
    /// <remarks>
    /// Helligkeit = (77 R + 150 G + 29 B) / 256 nach dem Verrechnen der Transparenz mit Weiß; dunkler als die Schwelle →
    /// schwarz, sonst weiß. Beim Rastern wird die Helligkeit samt dem verteilten Fehler mit der Schwelle verglichen, der
    /// Fehler geht zeilenweise von links nach rechts zu 7/16, 3/16, 5/16 und 1/16 an die Nachbarn (ganzzahlig, also auf
    /// jedem System gleich). Die mittlere Helligkeit bleibt dabei erhalten; die Schwelle verschiebt nur, wo die Punkte
    /// fallen, und hat deshalb beim Rastern nur geringe Wirkung. In beiden Fällen gilt: Schwelle 0 = alles weiß, reines
    /// Weiß (Helligkeit 255) bleibt immer weiß und gibt beim Rastern keinen Fehler weiter. Auffüllbits sind 0 (weiß).
    /// </remarks>
    public static (byte[] Bytes, int WidthBytes, int Height) FromBitmap(SKBitmap bitmap, int threshold, bool dither)
    {
        ArgumentNullException.ThrowIfNull(bitmap);
        var converter = new MonochromeConverter(bitmap.Width, bitmap.Height, threshold, dither);
        if (bitmap.Width == 0 || bitmap.Height == 0) return converter.Result;
        if (MonochromeConverter.IsOpaqueBgra(bitmap))
        {
            converter.AddRows(bitmap, bitmap.Height);
            return converter.Result;
        }
        // Transparenz mit Weiß verrechnen
        using var flat = new SKBitmap(new SKImageInfo(bitmap.Width, bitmap.Height, SKColorType.Bgra8888, SKAlphaType.Opaque));
        using (var canvas = new SKCanvas(flat))
        {
            canvas.Clear(SKColors.White);
            canvas.DrawBitmap(bitmap, 0, 0);
            canvas.Flush();
        }
        converter.AddRows(flat, flat.Height);
        return converter.Result;
    }

    /// <summary>Helligkeit 0 … 255 aus Rot, Grün, Blau (ganzzahlig, 77/150/29).</summary>
    internal static int Luminance(byte red, byte green, byte blue) => (77 * red + 150 * green + 29 * blue) >> 8;
}

/// <summary>
/// Wandelt ein Bild streifenweise (Zeilen von oben nach unten) in 1 Bit je Pixel wie
/// <see cref="MonochromeImage.FromBitmap"/> (dort die Regeln zu Schwelle und Rastern). Der Fehler des Rasterns wandert
/// nur nach rechts und nach unten; Streifen
/// ergeben deshalb genau dasselbe Ergebnis wie das ganze Bild auf einmal – bei kleinem Speicherbedarf.
/// </summary>
internal sealed class MonochromeConverter
{
    private readonly int _width, _height, _threshold, _widthBytes;
    private readonly bool _dither;
    private readonly byte[] _bytes;
    private int[] _current, _next;
    private int _row;

    /// <summary>Neuer Wandler für ein Bild der Größe <paramref name="width"/> × <paramref name="height"/>.</summary>
    public MonochromeConverter(int width, int height, int threshold, bool dither)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(width);
        ArgumentOutOfRangeException.ThrowIfNegative(height);
        _width = width;
        _height = height;
        _threshold = Math.Clamp(threshold, 0, 255);
        _dither = dither;
        _widthBytes = (width + 7) / 8;
        _bytes = new byte[checked(_widthBytes * height)];
        // Fehler in 1/16, damit alles ganzzahlig bleibt
        _current = dither ? new int[width + 2] : [];
        _next = dither ? new int[width + 2] : [];
    }

    /// <summary>Das Ergebnis (vollständig, wenn alle Zeilen übergeben wurden).</summary>
    public (byte[] Bytes, int WidthBytes, int Height) Result => (_bytes, _widthBytes, _height);

    /// <summary>Deckendes BGRA-Bild – lässt sich ohne Verrechnen mit Weiß lesen.</summary>
    public static bool IsOpaqueBgra(SKBitmap bitmap) => bitmap.ColorType == SKColorType.Bgra8888 && bitmap.AlphaType == SKAlphaType.Opaque;

    /// <summary>
    /// Die nächsten <paramref name="rows"/> Zeilen aus den oberen Zeilen von <paramref name="source"/> (deckendes BGRA,
    /// mindestens so breit wie das Bild).
    /// </summary>
    public void AddRows(SKBitmap source, int rows)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (!IsOpaqueBgra(source) || source.Width < _width || rows < 0 || rows > source.Height || _row + rows > _height)
            throw new ArgumentOutOfRangeException(nameof(rows));
        // Schwelle 0: alles weiß, auch beim Rastern
        if (_threshold == 0)
        {
            _row += rows;
            return;
        }
        var pixels = source.GetPixelSpan();
        int rowBytes = source.RowBytes;
        for (int r = 0; r < rows; r++, _row++)
        {
            var line = pixels.Slice(r * rowBytes, _width * 4);
            int offset = _row * _widthBytes;
            if (!_dither)
            {
                for (int x = 0; x < _width; x++)
                {
                    int i = x * 4;
                    if (MonochromeImage.Luminance(line[i + 2], line[i + 1], line[i]) < _threshold) _bytes[offset + (x >> 3)] |= (byte)(0x80 >> (x & 7));
                }
                continue;
            }
            var current = _current;
            var next = _next;
            for (int x = 0; x < _width; x++)
            {
                int i = x * 4;
                int luminance = MonochromeImage.Luminance(line[i + 2], line[i + 1], line[i]);
                // Reines Weiß bleibt weiß und gibt keinen Fehler weiter (keine Punkte im weißen Hintergrund)
                if (luminance == 255) continue;
                int value = luminance + current[x + 1] / 16;
                bool black = value < _threshold;
                int error = value - (black ? 0 : 255);
                if (black) _bytes[offset + (x >> 3)] |= (byte)(0x80 >> (x & 7));
                current[x + 2] += error * 7;
                next[x] += error * 3;
                next[x + 1] += error * 5;
                next[x + 2] += error;
            }
            (_current, _next) = (next, current);
            Array.Clear(_next);
        }
    }
}
