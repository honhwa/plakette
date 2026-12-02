// SPDX-License-Identifier: MIT
using System.Diagnostics;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Plakette.Core.Resources;
using SkiaSharp;

namespace Plakette.UI.Rendering;

/// <summary>
/// Die eine Umwandlung eines von <c>LabelRenderer</c> gezeichneten <see cref="SKBitmap"/> in ein Avalonia-Bild
/// (<see cref="WriteableBitmap"/>, BGRA, vormultipliziert, 96 dpi) für Designer und Seite Drucken.
/// </summary>
/// <remarks>
/// Als Objekt hält die Klasse das Vorschaubild der Arbeitsfläche: Bei gleicher Größe wird dasselbe Bild
/// wiederverwendet (kein neues Bild je Mausbewegung beim Ziehen); ein Bild anderer Größe ersetzt das alte, das sofort
/// freigegeben wird. <see cref="ToAvalonia"/> legt dagegen für jede Vorschau ein neues Bild an.
/// </remarks>
internal sealed class PreviewBitmap : IDisposable
{
    private WriteableBitmap? _bitmap;

    /// <summary>Das aktuelle Bild; null vor dem ersten <see cref="Update"/> und nach <see cref="Dispose"/>.</summary>
    public WriteableBitmap? Bitmap => _bitmap;

    /// <summary>Wie oft ein neues Bild angelegt wurde (Tests: Wiederverwendung).</summary>
    public int Allocations { get; private set; }

    /// <summary>
    /// Übernimmt die Pixel von <paramref name="source"/> in das gehaltene Bild; der Aufrufer gibt
    /// <paramref name="source"/> weiterhin selbst frei. Lassen sich die Pixel nicht umwandeln, bleibt es still beim
    /// bisherigen Inhalt.
    /// </summary>
    public void Update(SKBitmap source)
    {
        ArgumentNullException.ThrowIfNull(source);
        var size = SizeOf(source);
        if (_bitmap is null || _bitmap.PixelSize != size)
        {
            _bitmap?.Dispose();
            _bitmap = NewBitmap(size);
            Allocations++;
        }
        CopyPixels(source, _bitmap);
    }

    /// <summary>Gibt das Bild frei.</summary>
    public void Dispose()
    {
        _bitmap?.Dispose();
        _bitmap = null;
    }

    /// <summary>
    /// Kopiert <paramref name="source"/> in ein neues <see cref="WriteableBitmap"/> (BGRA, vormultipliziert, 96 dpi).
    /// Das Skia-Bild bleibt beim Aufrufer und kann danach freigegeben werden.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// Die Pixel ließen sich nicht umwandeln; die Meldung ist übersetzt (<see cref="PrintStrings.Print_Page_PreviewConvertFailed"/>),
    /// die Einzelheiten stehen im Trace.
    /// </exception>
    public static WriteableBitmap ToAvalonia(SKBitmap source)
    {
        ArgumentNullException.ThrowIfNull(source);
        WriteableBitmap? target = null;
        bool copied;
        try
        {
            target = NewBitmap(SizeOf(source));
            copied = CopyPixels(source, target);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Texte von .NET, Avalonia und Skia sind nicht übersetzt: nur in den Trace
            target?.Dispose();
            Trace.TraceError($"Plakette: Vorschaubild ({source.Width} × {source.Height}, {source.ColorType}) nicht umwandelbar: {ex}");
            throw new InvalidOperationException(PrintStrings.Print_Page_PreviewConvertFailed, ex);
        }
        catch
        {
            target?.Dispose();
            throw;
        }
        if (copied) return target;
        target.Dispose();
        Trace.TraceError($"Plakette: Vorschaubild ({source.Width} × {source.Height}, {source.ColorType}) nicht umwandelbar: PeekPixels/ReadPixels lieferte keine BGRA-Pixel.");
        throw new InvalidOperationException(PrintStrings.Print_Page_PreviewConvertFailed);
    }

    /// <summary>
    /// Maßstab für die Vorschau eines Etiketts mit <paramref name="widthDots"/> × <paramref name="heightDots"/> Punkten:
    /// 1 Pixel je Punkt, bei großen Etiketten kleiner, sodass die längere Kante höchstens <paramref name="maxSide"/>
    /// Pixel hat.
    /// </summary>
    public static double ScaleFor(int widthDots, int heightDots, int maxSide)
    {
        int longest = Math.Max(1, Math.Max(widthDots, heightDots));
        return longest <= maxSide ? 1 : (double)maxSide / longest;
    }

    /// <summary>Größe des Avalonia-Bilds zu <paramref name="source"/> (mindestens 1 × 1).</summary>
    private static PixelSize SizeOf(SKBitmap source) => new(Math.Max(1, source.Width), Math.Max(1, source.Height));

    /// <summary>Ein neues, leeres Avalonia-Bild der Größe <paramref name="size"/> (BGRA, vormultipliziert, 96 dpi).</summary>
    private static WriteableBitmap NewBitmap(PixelSize size) =>
        new(size, new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);

    /// <summary>
    /// Kopiert die Pixel von <paramref name="source"/> nach <paramref name="target"/>; false, wenn Skia keine Pixel
    /// liefert. ReadPixels wandelt die Farbanordnung um (unter Linux liefert Skia oft RGBA statt BGRA).
    /// </summary>
    private static bool CopyPixels(SKBitmap source, WriteableBitmap target)
    {
        using var buffer = target.Lock();
        var info = new SKImageInfo(target.PixelSize.Width, target.PixelSize.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var pixels = source.PeekPixels();
        return pixels is not null && pixels.ReadPixels(info, buffer.Address, buffer.RowBytes, 0, 0);
    }
}
