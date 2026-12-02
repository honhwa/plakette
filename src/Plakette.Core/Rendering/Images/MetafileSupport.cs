// SPDX-License-Identifier: MIT
using System.Buffers.Binary;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using Plakette.Core.Resources;
using SkiaSharp;

namespace Plakette.Core.Rendering.Images;

/// <summary>
/// Rastert Windows-Metadateien (EMF, WMF). Nur Windows hat dafür eine Grafikschnittstelle (GDI); die Umsetzung liegt in
/// Plakette.Platform.Windows und wird über <see cref="PlaketteMetafileRasterizerAttribute"/> gefunden. Sonst gibt es
/// keine, und ein EMF/WMF-Bild ist ein Fehler am Objekt.
/// </summary>
public interface IMetafileRasterizer
{
    /// <summary>Natürliche Größe des Bildes in mm; null, wenn die Daten keine lesbare Metadatei sind.</summary>
    (double WidthMm, double HeightMm)? Measure(byte[] data);

    /// <summary>
    /// Zeichnet die ganze Metadatei in <paramref name="width"/> × <paramref name="height"/> Pixel auf Weiß und gibt die
    /// Pixel als BGRA (Zeilen ohne Lücke, deckend) zurück; null bei unlesbaren Daten.
    /// </summary>
    byte[]? Rasterize(byte[] data, int width, int height);
}

/// <summary>
/// Kennzeichnet die <see cref="IMetafileRasterizer"/>-Umsetzung einer Plattform-Assembly:
/// <c>[assembly: PlaketteMetafileRasterizer(typeof(WindowsMetafiles))]</c>. Der Typ braucht einen öffentlichen
/// parameterlosen Konstruktor.
/// </summary>
[AttributeUsage(AttributeTargets.Assembly, AllowMultiple = false)]
public sealed class PlaketteMetafileRasterizerAttribute(Type rasterizerType) : Attribute
{
    /// <summary>Der Typ der Umsetzung.</summary>
    public Type RasterizerType { get; } = rasterizerType;
}

/// <summary>Findet und nutzt den <see cref="IMetafileRasterizer"/> des Systems (nur Windows).</summary>
public static class MetafileSupport
{
    private static readonly Lock s_gate = new();
    private static IMetafileRasterizer? s_rasterizer;
    private static bool s_searched;

    /// <summary>Der Rasterer des Systems; null außerhalb von Windows.</summary>
    public static IMetafileRasterizer? Current
    {
        get
        {
            lock (s_gate)
            {
                if (!s_searched)
                {
                    s_searched = true;
                    s_rasterizer ??= Discover();
                }
                return s_rasterizer;
            }
        }
    }

    /// <summary>Setzt den Rasterer (Tests); null setzt zurück, der nächste Zugriff sucht erneut.</summary>
    public static void Use(IMetafileRasterizer? rasterizer)
    {
        lock (s_gate)
        {
            s_rasterizer = rasterizer;
            s_searched = rasterizer is not null;
        }
    }

    [UnconditionalSuppressMessage("Trimming", "IL2072", Justification = "Der Typ ist per Attribut referenziert.")]
    private static IMetafileRasterizer? Discover()
    {
        if (!OperatingSystem.IsWindows()) return null;
        try
        {
            var assembly = Assembly.Load(new AssemblyName("Plakette.Platform.Windows"));
            var type = assembly.GetCustomAttribute<PlaketteMetafileRasterizerAttribute>()?.RasterizerType;
            return type is null ? null : Activator.CreateInstance(type) as IMetafileRasterizer;
        }
        catch (Exception ex) when (ex is FileNotFoundException or FileLoadException or BadImageFormatException
            or TypeLoadException or MissingMethodException or TargetInvocationException)
        {
            Trace.TraceWarning($"Plakette: Metadateien nicht verfügbar: {ex.GetType().Name} {ex.Message}");
            return null;
        }
    }

    /// <summary>Liest eine EMF/WMF-Datei; ohne Rasterer (nicht Windows) ist das eine klare Meldung.</summary>
    internal static DecodedImage Decode(byte[] data, ImageFormat format)
    {
        var rasterizer = Current ?? throw new ImageDecodeException(ImageStrings.Image_Error_MetafileWindowsOnly);
        var size = rasterizer.Measure(data) ?? throw ImageDecodeException.Damaged();
        if (!(size.WidthMm > 0 && size.HeightMm > 0) || !double.IsFinite(size.WidthMm) || !double.IsFinite(size.HeightMm))
            throw ImageDecodeException.Damaged();
        return new MetafileImage(rasterizer, data, format, size.WidthMm, size.HeightMm);
    }

    /// <summary>Größe einer Placeable-WMF aus ihrem Kopf (Rechteck in Einheiten je Zoll); null ohne diesen Kopf.</summary>
    public static (double WidthMm, double HeightMm)? PlaceableSize(ReadOnlySpan<byte> data)
    {
        if (data.Length < 22 || BinaryPrimitives.ReadUInt32LittleEndian(data) != 0x9AC6CDD7) return null;
        int left = BinaryPrimitives.ReadInt16LittleEndian(data[6..]), top = BinaryPrimitives.ReadInt16LittleEndian(data[8..]);
        int right = BinaryPrimitives.ReadInt16LittleEndian(data[10..]), bottom = BinaryPrimitives.ReadInt16LittleEndian(data[12..]);
        int inch = BinaryPrimitives.ReadUInt16LittleEndian(data[14..]);
        if (inch <= 0) return null;
        return (Math.Abs(right - left) * 25.4 / inch, Math.Abs(bottom - top) * 25.4 / inch);
    }

    private sealed class MetafileImage(IMetafileRasterizer rasterizer, byte[] data, ImageFormat format, double widthMm, double heightMm) : RasterizedVectorImage
    {
        public override ImageFormat Format => format;
        public override int PixelWidth => Math.Max(1, (int)Math.Round(widthMm * 96 / 25.4));
        public override int PixelHeight => Math.Max(1, (int)Math.Round(heightMm * 96 / 25.4));
        public override double WidthMm => widthMm;
        public override double HeightMm => heightMm;
        public override long Bytes => base.Bytes + data.Length;

        protected override SKBitmap Rasterize(int width, int height)
        {
            var pixels = rasterizer.Rasterize(data, width, height) ?? throw new InvalidOperationException(ImageStrings.Image_Error_Damaged);
            if (pixels.Length < (long)width * height * 4) throw new InvalidOperationException(ImageStrings.Image_Error_Damaged);
            var bitmap = LabelRenderer.Allocate(width, height, SKAlphaType.Opaque);
            System.Runtime.InteropServices.Marshal.Copy(pixels, 0, bitmap.GetPixels(), width * height * 4);
            bitmap.NotifyPixelsChanged();
            return bitmap;
        }
    }
}
