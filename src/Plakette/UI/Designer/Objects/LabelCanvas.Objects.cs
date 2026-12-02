// SPDX-License-Identifier: MIT
using Avalonia;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Plakette.Core.Model;
using Plakette.Core.Rendering;
using Plakette.Core.Rendering.Images;

namespace Plakette.UI.Designer;

// B4 auf der Arbeitsfläche: Vorlagenbilder halbtransparent über dem Etikett (E2), Marken der unsichtbaren RFID-/NFC-Tags,
// Endpunkte und Dreh-Anfasser der Linien (Kapitel 14 UI-503, UI-504)
internal sealed partial class LabelCanvas
{
    /// <summary>Gemerkte Bilder der Vorlagenbilder je Bilddaten (höchstens vier).</summary>
    private readonly Dictionary<string, Bitmap?> _tracingBitmaps = new(StringComparer.Ordinal);

    /// <summary>
    /// Die Anfasser der gewählten Linie auf der Fläche: Anfang, Ende, Drehen (Bildschirm). Ziehen und Zeichnen übernimmt
    /// die Arbeitsfläche (B3, <c>Canvas/LabelCanvas.Input.cs</c>, <c>Overlay.cs</c>); B4 hatte dieselben Anfasser.
    /// </summary>
    internal IReadOnlyList<(int Kind, Point Point)> LineHandles()
    {
        if (_session?.SingleItem is not LineItem { Locked: false } line || _session.Analysis.For(line) is null) return [];
        var ends = LineEnds(line).ToList();
        if (ends.Count != 2) return [];
        var list = new List<(int Kind, Point Point)> { (1, ends[0]), (2, ends[1]) };
        if (RotateHandle(line) is { } rotate) list.Add((3, rotate));
        return list;
    }

    /// <summary>
    /// Über dem Etikettenbild: Vorlagenbilder mit ihrer Deckkraft (nie gedruckt, auch in der 1-Bit-Ansicht sichtbar) und
    /// die Marken der RFID- und NFC-Tags.
    /// </summary>
    private void DrawObjectOverlays(DrawingContext context)
    {
        if (_session is null) return;
        var used = new HashSet<string>(StringComparer.Ordinal);
        foreach (var info in _session.Analysis.Items)
        {
            switch (info.Item)
            {
                case TracingImageItem tracing when info.Error is null && LabelImages.TracingImageKey(_session.Document, tracing) is { } key:
                    // Jedes Format von B7, auch verknüpfte und eingebettete Dateien (Kennung ändert sich mit der Datei)
                    used.Add(key);
                    if (TracingBitmap(key, tracing) is not { } bitmap) break;
                    double w = tracing.WidthMm * PixelsPerMm, h = tracing.HeightMm * PixelsPerMm;
                    var bounds = ToScreen(info.BoundsMm);
                    var center = bounds.Center;
                    var transform = Matrix.CreateTranslation(-w / 2, -h / 2) * Matrix.CreateRotation(ItemGeometry.NormalizeAngle(tracing.Angle) * Math.PI / 180)
                        * Matrix.CreateTranslation(center.X, center.Y);
                    using (context.PushOpacity(Math.Clamp(tracing.OpacityPercent, 1, 100) / 100.0))
                    using (context.PushTransform(transform))
                        context.DrawImage(bitmap, new Rect(0, 0, w, h));
                    break;
                case RfidTagItem or NfcTagItem:
                    var area = ToScreen(info.BoundsMm);
                    var pen = new Pen(SelectionBrush, 1, new DashStyle([3, 2], 0));
                    context.DrawRectangle(FrameFill, pen, area, 3, 3);
                    var text = new FormattedText(info.Item is RfidTagItem ? "RFID" : "NFC", System.Globalization.CultureInfo.InvariantCulture,
                        FlowDirection.LeftToRight, Typeface.Default, Math.Clamp(area.Height * 0.45, 8, 16), SelectionBrush);
                    context.DrawText(text, new Point(area.Center.X - text.Width / 2, area.Center.Y - text.Height / 2));
                    break;
            }
        }
        // Bilder, die es nicht mehr gibt, freigeben
        foreach (var key in _tracingBitmaps.Keys.Where(k => !used.Contains(k)).ToList())
        {
            _tracingBitmaps[key]?.Dispose();
            _tracingBitmaps.Remove(key);
        }
    }

    /// <summary>Größte Seite des Bildes eines Vorlagenbilds auf der Arbeitsfläche in Pixeln.</summary>
    private const int TracingMaxPixels = 4096;

    /// <summary>Das Bild eines Vorlagenbilds (einmal je Kennung gelesen); null bei unlesbaren Daten.</summary>
    private Bitmap? TracingBitmap(string key, TracingImageItem tracing)
    {
        if (_tracingBitmaps.TryGetValue(key, out var cached)) return cached;
        Bitmap? bitmap = null;
        if (_session is not null && LabelImages.TracingPreview(_session.Document, tracing, TracingMaxPixels, out _) is { } data)
        {
            try
            {
                using var stream = new MemoryStream(data);
                bitmap = new Bitmap(stream);
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or IOException or NotSupportedException)
            {
                bitmap = null;
            }
        }
        _tracingBitmaps[key] = bitmap;
        return bitmap;
    }
}
