// SPDX-License-Identifier: MIT
using Plakette.Core.Rendering;
using SkiaSharp;

namespace Plakette.Core.Printing.Languages;

/// <summary>
/// Ein 1-Bit-Bild in Druckerpunkten: Zeilen von oben nach unten, je Zeile <see cref="RowBytes"/> Bytes, höchstwertiges Bit
/// zuerst, 1 = schwarz (wie ZPL <c>^GFA</c>). Füllbits am Zeilenende sind 0.
/// </summary>
internal sealed class MonoBitmap
{
    /// <summary>Schwelle der 1-Bit-Wandlung (wie im ZPL und in der Vorschau des Designers).</summary>
    public const int Threshold = 128;

    public MonoBitmap(int width, int height)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(width);
        ArgumentOutOfRangeException.ThrowIfNegative(height);
        Width = width;
        Height = height;
        RowBytes = (width + 7) / 8;
        Bits = new byte[(long)RowBytes * height];
    }

    private MonoBitmap(int width, int height, int rowBytes, byte[] bits)
    {
        Width = width;
        Height = height;
        RowBytes = rowBytes;
        Bits = bits;
    }

    /// <summary>Breite in Punkten.</summary>
    public int Width { get; }

    /// <summary>Höhe in Punkten.</summary>
    public int Height { get; }

    /// <summary>Bytes je Zeile.</summary>
    public int RowBytes { get; }

    /// <summary>Die Bits (1 = schwarz).</summary>
    public byte[] Bits { get; }

    /// <summary>Wandelt ein Bild mit <see cref="Threshold"/> in 1 Bit (ohne Rastern; die Bilder sind schon 1-Bit gerendert).</summary>
    public static MonoBitmap From(SKBitmap bitmap)
    {
        ArgumentNullException.ThrowIfNull(bitmap);
        var (bytes, widthBytes, height) = MonochromeImage.FromBitmap(bitmap, Threshold, false);
        return new MonoBitmap(bitmap.Width, height, widthBytes, bytes);
    }

    /// <summary>Ist der Punkt (<paramref name="x"/>, <paramref name="y"/>) schwarz?</summary>
    public bool Get(int x, int y) => (Bits[y * RowBytes + (x >> 3)] & (0x80 >> (x & 7))) != 0;

    /// <summary>Setzt den Punkt (<paramref name="x"/>, <paramref name="y"/>) schwarz.</summary>
    public void Set(int x, int y) => Bits[y * RowBytes + (x >> 3)] |= (byte)(0x80 >> (x & 7));

    /// <summary>Ist kein Punkt schwarz?</summary>
    public bool IsEmpty => Bits.All(b => b == 0);

    /// <summary>
    /// Das kleinste Rechteck um alle schwarzen Punkte (in Punkten dieses Bildes); null, wenn das Bild leer ist.
    /// </summary>
    public DotRect? BlackBounds()
    {
        int top = -1, bottom = -1, left = Width, right = -1;
        for (int y = 0; y < Height; y++)
        {
            int rowStart = y * RowBytes;
            bool any = false;
            for (int b = 0; b < RowBytes; b++)
            {
                byte value = Bits[rowStart + b];
                if (value == 0) continue;
                any = true;
                for (int bit = 0; bit < 8; bit++)
                {
                    if ((value & (0x80 >> bit)) == 0) continue;
                    int x = b * 8 + bit;
                    if (x < left) left = x;
                    if (x > right) right = x;
                }
            }
            if (!any) continue;
            if (top < 0) top = y;
            bottom = y;
        }
        return top < 0 ? null : new DotRect(left, top, right - left + 1, bottom - top + 1);
    }

    /// <summary>Ausschnitt <paramref name="area"/> als neues Bild.</summary>
    public MonoBitmap Crop(DotRect area)
    {
        var result = new MonoBitmap(area.Width, area.Height);
        for (int y = 0; y < area.Height; y++)
            for (int x = 0; x < area.Width; x++)
                if (Get(area.X + x, area.Y + y)) result.Set(x, y);
        return result;
    }

    /// <summary>Um 180° gedreht.</summary>
    public MonoBitmap Rotate180()
    {
        var result = new MonoBitmap(Width, Height);
        for (int y = 0; y < Height; y++)
            for (int x = 0; x < Width; x++)
                if (Get(x, y)) result.Set(Width - 1 - x, Height - 1 - y);
        return result;
    }

    /// <summary>Alle Punkte schwarz?</summary>
    public bool IsSolid()
    {
        for (int y = 0; y < Height; y++)
            for (int x = 0; x < Width; x++)
                if (!Get(x, y)) return false;
        return Width > 0 && Height > 0;
    }

    /// <summary>
    /// Ist das Bild ein Rahmen mit gleicher Strichstärke an allen vier Seiten (innen weiß)? Liefert die Stärke, sonst null.
    /// Ein ganz schwarzes Bild ist kein Rahmen (<see cref="IsSolid"/>).
    /// </summary>
    public int? FrameThickness()
    {
        if (Width < 3 || Height < 3) return null;
        int thickness = 0;
        while (thickness < Width / 2 && thickness < Height / 2 && Get(thickness, Height / 2)) thickness++;
        if (thickness == 0 || thickness * 2 >= Width || thickness * 2 >= Height) return null;
        for (int y = 0; y < Height; y++)
        {
            for (int x = 0; x < Width; x++)
            {
                bool edge = x < thickness || y < thickness || x >= Width - thickness || y >= Height - thickness;
                if (Get(x, y) != edge) return null;
            }
        }
        return thickness;
    }

    /// <summary>Verknüpft <paramref name="other"/> an (<paramref name="left"/>, <paramref name="top"/>) mit ODER (was außerhalb liegt, fällt weg).</summary>
    public void Or(MonoBitmap other, int left, int top)
    {
        ArgumentNullException.ThrowIfNull(other);
        for (int y = 0; y < other.Height; y++)
        {
            int ty = top + y;
            if (ty < 0 || ty >= Height) continue;
            for (int x = 0; x < other.Width; x++)
            {
                int tx = left + x;
                if (tx < 0 || tx >= Width) continue;
                if (other.Get(x, y)) Set(tx, ty);
            }
        }
    }

    /// <summary>Füllt das Rechteck schwarz (was außerhalb liegt, fällt weg).</summary>
    public void Fill(int left, int top, int width, int height)
    {
        for (int y = Math.Max(0, top); y < Math.Min(Height, top + height); y++)
            for (int x = Math.Max(0, left); x < Math.Min(Width, left + width); x++)
                Set(x, y);
    }

    /// <summary>Gleiche Größe und gleiche Punkte?</summary>
    public bool SameAs(MonoBitmap other) =>
        other.Width == Width && other.Height == Height && other.RowBytes == RowBytes && other.Bits.AsSpan().SequenceEqual(Bits);

    /// <summary>Die Bits mit 0 = schwarz (EPL2 <c>GW</c>, TSPL <c>BITMAP</c>); Füllbits am Zeilenende weiß.</summary>
    public byte[] InvertedBits()
    {
        var result = new byte[Bits.Length];
        for (int i = 0; i < Bits.Length; i++) result[i] = (byte)~Bits[i];
        return result;
    }

    /// <summary>Höhe auf ein Vielfaches von <paramref name="multiple"/> aufgefüllt (weiße Zeilen unten).</summary>
    public MonoBitmap PadHeight(int multiple)
    {
        int height = (Height + multiple - 1) / multiple * multiple;
        if (height == Height) return this;
        var bits = new byte[(long)RowBytes * height];
        Bits.CopyTo(bits, 0);
        return new MonoBitmap(Width, height, RowBytes, bits);
    }
}
