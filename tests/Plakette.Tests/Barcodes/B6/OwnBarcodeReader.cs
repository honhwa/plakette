// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Text;
using Plakette.Core.Barcodes.Symbologies;
using Plakette.Core.Model;
using SkiaSharp;

namespace Plakette.Tests.Barcodes.B6;

/// <summary>
/// Prüfleser für die Typen, die zxing-cpp nicht lesen kann (MSI, Plessey, Pharmacode, POSTNET, PLANET, RM4SCC, KIX):
/// liest das gerenderte Bild (nicht die Module des Kodierers) nach den öffentlichen Beschreibungen zurück. Das Bild wird
/// vorher in die ungedrehte Lage gebracht.
/// </summary>
internal static class OwnBarcodeReader
{
    /// <summary>Liest den Inhalt; null, wenn nichts Gültiges gefunden wird.</summary>
    public static string? Read(SKBitmap bitmap, Symbology symbology, Rotation rotation)
    {
        using var upright = Unrotate(bitmap, rotation);
        return symbology switch
        {
            Symbology.Msi => Msi(upright),
            Symbology.Plessey => Plessey(upright),
            Symbology.Pharmacode => Pharmacode(upright),
            Symbology.Postnet or Symbology.Planet => Postnet(upright, symbology == Symbology.Planet),
            Symbology.RoyalMail4State or Symbology.Kix => Royal(upright, symbology == Symbology.Kix),
            _ => throw new ArgumentOutOfRangeException(nameof(symbology)),
        };
    }

    /// <summary>Kann dieser Leser den Typ?</summary>
    public static bool Handles(Symbology symbology) => symbology is Symbology.Msi or Symbology.Plessey or Symbology.Pharmacode
        or Symbology.Postnet or Symbology.Planet or Symbology.RoyalMail4State or Symbology.Kix;

    /// <summary>Bild in die ungedrehte Lage bringen.</summary>
    internal static SKBitmap Unrotate(SKBitmap source, Rotation rotation)
    {
        bool swap = rotation is Rotation.R90 or Rotation.R270;
        // Farbformat ausdrücklich wie die Vorlage (BGRA, das zxing-cpp-Bild in BarcodeTestReader): new SKBitmap(w, h) nimmt das
        // Format der Plattform, unter macOS RGBA
        var result = new SKBitmap(new SKImageInfo(swap ? source.Height : source.Width, swap ? source.Width : source.Height, source.ColorType, source.AlphaType));
        using var canvas = new SKCanvas(result);
        canvas.Clear(SKColors.White);
        switch (rotation)
        {
            case Rotation.R90:
                canvas.Translate(0, source.Width);
                canvas.RotateDegrees(-90);
                break;
            case Rotation.R180:
                canvas.Translate(source.Width, source.Height);
                canvas.RotateDegrees(180);
                break;
            case Rotation.R270:
                canvas.Translate(source.Height, 0);
                canvas.RotateDegrees(90);
                break;
        }
        canvas.DrawBitmap(source, 0, 0);
        return result;
    }

    private static bool Dark(SKBitmap b, int x, int y) => b.GetPixel(x, y).Red < 128;

    /// <summary>Zeile, in der die meisten Striche schwarz sind (oberes Drittel der dunklen Fläche).</summary>
    private static List<(bool Dark, int Length)> Runs(SKBitmap b)
    {
        int top = -1, bottom = -1;
        for (int y = 0; y < b.Height; y++)
        {
            bool any = false;
            for (int x = 0; x < b.Width && !any; x++) any = Dark(b, x, y);
            if (any && top < 0) top = y;
            if (any) bottom = y;
        }
        int row = top + (bottom - top) / 4;
        var runs = new List<(bool, int)>();
        int start = -1;
        for (int x = 0; x < b.Width; x++)
        {
            if (Dark(b, x, row)) { start = x; break; }
        }
        if (start < 0) return runs;
        int end = start;
        for (int x = b.Width - 1; x >= 0; x--)
        {
            if (Dark(b, x, row)) { end = x; break; }
        }
        bool current = true;
        int length = 0;
        for (int x = start; x <= end; x++)
        {
            bool d = Dark(b, x, row);
            if (d == current) length++;
            else
            {
                runs.Add((current, length));
                current = d;
                length = 1;
            }
        }
        runs.Add((current, length));
        return runs;
    }

    private static bool[] Wide(List<(bool Dark, int Length)> runs)
    {
        int min = runs.Min(r => r.Length), max = runs.Max(r => r.Length);
        double threshold = (min + max) / 2.0;
        return [.. runs.Select(r => r.Length > threshold)];
    }

    private static string? Msi(SKBitmap b)
    {
        var runs = Runs(b);
        var wide = Wide(runs);
        // Start: breiter Strich, schmale Lücke; Stopp: schmal, breit, schmal
        if (runs.Count < 2 + 8 + 3 || !wide[0] || wide[1]) return null;
        int dataElements = runs.Count - 2 - 3;
        if (dataElements % 8 != 0) return null;
        var sb = new StringBuilder();
        for (int i = 2; i < 2 + dataElements; i += 8)
        {
            int digit = 0;
            for (int bit = 0; bit < 4; bit++) digit = digit * 2 + (wide[i + bit * 2] ? 1 : 0);
            if (digit > 9) return null;
            sb.Append((char)('0' + digit));
        }
        return sb.ToString();
    }

    private static string? Plessey(SKBitmap b)
    {
        var runs = Runs(b);
        var wide = Wide(runs);
        // Start 8 Elemente, Stopp 9 Elemente, dazwischen Paare (Strich, Lücke): breiter Strich = 1
        int data = runs.Count - 8 - 9;
        if (data <= 0 || data % 2 != 0) return null;
        var bits = new List<bool>();
        for (int i = 8; i < 8 + data; i += 2) bits.Add(wide[i]);
        if (bits.Count < 8 || (bits.Count - 8) % 4 != 0) return null;
        var payload = bits.Take(bits.Count - 8).ToList();
        var crc = CheckDigits.PlesseyCrcBits(payload);
        if (!crc.SequenceEqual(bits.Skip(bits.Count - 8))) return null;
        var sb = new StringBuilder();
        for (int i = 0; i < payload.Count; i += 4)
        {
            int v = 0;
            for (int bit = 0; bit < 4; bit++) if (payload[i + bit]) v |= 1 << bit;
            sb.Append("0123456789ABCDEF"[v]);
        }
        return sb.ToString();
    }

    private static string? Pharmacode(SKBitmap b)
    {
        var runs = Runs(b).Where(r => r.Dark).ToList();
        if (runs.Count == 0) return null;
        var wide = Wide(runs);
        if (runs.Min(r => r.Length) * 2 > runs.Max(r => r.Length) && runs.Select(r => r.Length).Distinct().Count() == 1)
            wide = new bool[runs.Count];
        return OwnEncoders.PharmacodeValue(wide).ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>Striche eines Post-Barcodes: Spalten mit schwarzen Pixeln, je Strich oberste und unterste schwarze Zeile.</summary>
    private static List<(int Top, int Bottom)> Bars(SKBitmap b)
    {
        var bars = new List<(int, int)>();
        int x = 0;
        while (x < b.Width)
        {
            int top = int.MaxValue, bottom = -1;
            bool any = false;
            int start = x;
            while (x < b.Width)
            {
                int t = -1, bt = -1;
                for (int y = 0; y < b.Height; y++)
                {
                    if (!Dark(b, x, y)) continue;
                    if (t < 0) t = y;
                    bt = y;
                }
                if (t < 0) break;
                any = true;
                top = Math.Min(top, t);
                bottom = Math.Max(bottom, bt);
                x++;
            }
            if (any) bars.Add((top, bottom));
            if (x == start) x++;
        }
        return bars;
    }

    private static readonly string[] s_postnet = ["11000", "00011", "00101", "00110", "01001", "01010", "01100", "10001", "10010", "10100"];

    private static string? Postnet(SKBitmap b, bool planet)
    {
        var bars = Bars(b);
        if (bars.Count < 2) return null;
        int top = bars.Min(x => x.Top), bottom = bars.Max(x => x.Bottom);
        int middle = (top + bottom) / 2;
        var full = bars.Select(x => x.Top < middle).ToList();
        if (!full[0] || !full[^1] || (bars.Count - 2) % 5 != 0) return null;
        var sb = new StringBuilder();
        for (int i = 1; i < bars.Count - 1; i += 5)
        {
            var code = new string([.. full.Skip(i).Take(5).Select(f => (f != planet) ? '1' : '0')]);
            int digit = Array.IndexOf(s_postnet, code);
            if (digit < 0) return null;
            sb.Append((char)('0' + digit));
        }
        string all = sb.ToString();
        if (all.Sum(c => c - '0') % 10 != 0) return null;
        return all[..^1];
    }

    private static string? Royal(SKBitmap b, bool kix)
    {
        var bars = Bars(b);
        if (bars.Count == 0) return null;
        int top = bars.Min(x => x.Top), bottom = bars.Max(x => x.Bottom);
        int height = bottom - top + 1;
        var kinds = bars.Select(x =>
        {
            bool up = x.Top < top + height / 6, down = x.Bottom > bottom - height / 6;
            return up && down ? PostalBar.Full : up ? PostalBar.Ascender : down ? PostalBar.Descender : PostalBar.Tracker;
        }).ToList();
        if (!kix)
        {
            if (kinds[0] != PostalBar.Ascender || kinds[^1] != PostalBar.Full) return null;
            kinds = kinds.Skip(1).Take(kinds.Count - 2).ToList();
        }
        if (kinds.Count % 4 != 0) return null;
        var sb = new StringBuilder();
        for (int i = 0; i < kinds.Count; i += 4)
        {
            if (OwnEncoders.RoyalCharacter([.. kinds.Skip(i).Take(4)]) is not { } c) return null;
            sb.Append(c);
        }
        string text = sb.ToString();
        return kix ? text : text[..^1];
    }
}
