// SPDX-License-Identifier: MIT
namespace Plakette.Core.Printing.Languages;

/// <summary>
/// Gemeinsame Bildformate der Druckersprachen (Spezifikation 0.3 §4.6): ein Bild, das eine Sprache erst in den Drucker lädt
/// (DPL, cab JScript), geht als monochromes Windows-BMP.
/// </summary>
internal static class BitmapFormats
{
    /// <summary>
    /// Punkte je Meter, die DPL in den BMP-Kopf schreibt – fest für jede Auflösung (203 dpi ≈ 7992), wie in 0.2; die
    /// Angabe ist dort nur Information. Eine Änderung braucht eine Begründung (§4.6, C7b).
    /// </summary>
    public const uint DplPixelsPerMeter = 7992;

    /// <summary>
    /// Punkte je Meter für eine Auflösung: <c>round(dpi / 0,0254)</c> (300 → 11811, 600 → 23622), z. B. für cab JScript.
    /// </summary>
    public static uint PixelsPerMeter(int dpi) => (uint)Math.Round(dpi / 0.0254, MidpointRounding.AwayFromZero);

    /// <summary>
    /// Windows-BMP mit 1 Bit je Punkt, unkomprimiert: Dateikopf (14 Bytes), Informationskopf (40 Bytes), Farbtabelle mit
    /// zwei Einträgen (Farbe 0 schwarz, 1 weiß), Zeilen von unten nach oben, jede Zeile auf 4 Bytes aufgefüllt;
    /// <paramref name="pixelsPerMeter"/> waagrecht und senkrecht im Informationskopf.
    /// </summary>
    public static byte[] Bmp(MonoBitmap image, uint pixelsPerMeter)
    {
        ArgumentNullException.ThrowIfNull(image);
        int stride = (image.RowBytes + 3) / 4 * 4;
        int pixelBytes = stride * image.Height;
        const int headerBytes = 14 + 40 + 8;
        var bytes = new byte[headerBytes + pixelBytes];
        void U16(int at, int value) => BitConverter.TryWriteBytes(bytes.AsSpan(at, 2), (ushort)value);
        void U32(int at, uint value) => BitConverter.TryWriteBytes(bytes.AsSpan(at, 4), value);
        bytes[0] = (byte)'B';
        bytes[1] = (byte)'M';
        U32(2, (uint)bytes.Length);
        U32(10, headerBytes);
        U32(14, 40);
        U32(18, (uint)image.Width);
        U32(22, (uint)image.Height);
        U16(26, 1);
        U16(28, 1);
        U32(34, (uint)pixelBytes);
        U32(38, pixelsPerMeter);
        U32(42, pixelsPerMeter);
        U32(46, 2);
        // Farbtabelle: 0 = schwarz, 1 = weiß
        bytes[54 + 4] = bytes[54 + 5] = bytes[54 + 6] = 0xFF;
        var inverted = image.InvertedBits();
        for (int y = 0; y < image.Height; y++)
            inverted.AsSpan(y * image.RowBytes, image.RowBytes).CopyTo(bytes.AsSpan(headerBytes + (image.Height - 1 - y) * stride));
        return bytes;
    }
}
