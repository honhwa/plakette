// SPDX-License-Identifier: MIT
using Plakette.Core.Model;
using Plakette.Core.Rendering.Images;
using SkiaSharp;

namespace Plakette.Core.Rendering;

/// <summary>
/// Vorlagenbild (E2): ein Rahmen Breite × Höhe, der nie gedruckt wird (<see cref="LabelArrangement"/> lässt ihn im Druck
/// weg). Der Renderer zeichnet nichts – die Arbeitsfläche legt das Bild halbtransparent über das Etikettenbild, damit es
/// auch in der 1-Bit-Ansicht sichtbar bleibt (<see cref="LabelImages.TracingPreview"/>). Gelesen wird wie bei den
/// Bildobjekten (B7): eingebettete Daten, eingebettete Datei oder verknüpfte Datei, in jedem lesbaren Format; fehlende
/// oder unlesbare Daten sind ein Fehler am Objekt.
/// </summary>
internal sealed class TracingImageDrawing : ItemDrawing
{
    private readonly int _width, _height;
    private readonly string? _error;

    private TracingImageDrawing(int width, int height, string? error)
    {
        _width = width;
        _height = height;
        _error = error;
    }

    public override int Width => _width;
    public override int Height => _height;
    public override string? Error => _error;

    public static TracingImageDrawing Create(TracingImageItem item, DotPitch dpi)
    {
        int width = LabelLayout.Dots(item.WidthMm, dpi), height = LabelLayout.Dots(item.HeightMm, dpi);
        var source = ImageSources.Resolve(item, out var error);
        if (source is null) return new TracingImageDrawing(width, height, error);
        try
        {
            // Einmal lesen (der Cache von B7 merkt Bild und Fehler); gezeichnet wird es von der Arbeitsfläche
            using var lease = ImageCache.Get(source.Key, source.Page, source.Load);
            return new TracingImageDrawing(width, height, null);
        }
        catch (ImageDecodeException ex)
        {
            return new TracingImageDrawing(width, height, ex.Message);
        }
    }

    /// <summary>Die Bilddaten, wenn sie sich als Bild in einem lesbaren Format lesen lassen; sonst null.</summary>
    internal static byte[]? Decode(string base64)
    {
        try
        {
            var data = Convert.FromBase64String(base64.Trim());
            LabelImages.Read(data, null);
            return data;
        }
        catch (Exception ex) when (ex is FormatException or ImageDecodeException)
        {
            return null;
        }
    }

    public override void Draw(SKCanvas canvas, SKColor color)
    {
    }
}
