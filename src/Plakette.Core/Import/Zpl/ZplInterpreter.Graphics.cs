// SPDX-License-Identifier: MIT
using System.IO.Compression;
using System.Runtime.InteropServices;
using Plakette.Core.Extensibility;
using Plakette.Core.Model;
using Plakette.Core.Rendering;
using SkiaSharp;

namespace Plakette.Core.Import.Zpl;

// Grafikbefehle: Rechteck, Kreis, Ellipse, schräge Linie, Symbol, Grafikfeld und abgelegte Grafiken als Bild
internal sealed partial class ZplInterpreter
{
    private void GraphicField(Field field)
    {
        var command = field.Graphic!;
        string location = Location(field.Line, command.Display);
        var p = command.Split();
        var (x, y) = Origin(field);
        bool reverse = field.Reverse || _printer.Reverse;
        switch (command.Name)
        {
            case "GB":
            {
                int t = Math.Max(1, Coordinate(p, 2) ?? 1);
                int w = Math.Max(t, Coordinate(p, 0) ?? t), h = Math.Max(t, Coordinate(p, 1) ?? t);
                bool white = Upper(p, 3) == 'W';
                int rounding = (int)Math.Clamp(ZplGraphics.Number(p.Length > 4 ? p[4] : null) ?? 0, 0, RectangleItem.MaxRounding);
                if (field.Typeset) y -= h;
                LabelItem item;
                if (rounding == 0 && (h <= t) != (w <= t))
                {
                    // Linie: der Strich ist so dick wie die kleinere Kante
                    bool horizontal = w >= h;
                    item = new LineItem
                    {
                        LengthMm = Mm(horizontal ? w : h),
                        ThicknessMm = Mm(horizontal ? h : w),
                        Angle = horizontal ? 0 : 90,
                        Style = white ? LineStyle.Erase : LineStyle.Solid,
                    };
                }
                else
                {
                    item = new RectangleItem
                    {
                        WidthMm = Mm(w),
                        HeightMm = Mm(h),
                        ThicknessMm = Mm(t),
                        OutlineStyle = white ? LineStyle.Erase : LineStyle.Solid,
                        Rounding = rounding,
                    };
                }
                Shape(item, x, y, w, h, reverse, location, item is LineItem ? "line" : "box");
                break;
            }
            case "GC":
            {
                int d = Math.Max(3, Coordinate(p, 0) ?? 3);
                int t = Math.Max(1, Coordinate(p, 1) ?? 1);
                if (field.Typeset) y -= d;
                var item = new EllipseItem
                {
                    WidthMm = Mm(d),
                    HeightMm = Mm(d),
                    ThicknessMm = Mm(t),
                    OutlineStyle = Upper(p, 2) == 'W' ? LineStyle.Erase : LineStyle.Solid,
                };
                Shape(item, x, y, d, d, reverse, location, "circle");
                break;
            }
            case "GE":
            {
                int t = Math.Max(1, Coordinate(p, 2) ?? 1);
                int w = Math.Max(3, Coordinate(p, 0) ?? t), h = Math.Max(3, Coordinate(p, 1) ?? t);
                if (field.Typeset) y -= h;
                var item = new EllipseItem
                {
                    WidthMm = Mm(w),
                    HeightMm = Mm(h),
                    ThicknessMm = Mm(t),
                    OutlineStyle = Upper(p, 3) == 'W' ? LineStyle.Erase : LineStyle.Solid,
                };
                Shape(item, x, y, w, h, reverse, location, "ellipse");
                break;
            }
            case "GD":
                Diagonal(field, p, x, y, reverse, location);
                break;
            case "GS":
                GraphicSymbol(field, p, x, y, reverse, location);
                break;
            case "GF":
                GraphicFieldData(field, command, p, x, y, reverse, location);
                break;
            case "XG" or "IM":
            {
                string name = StoredName(p[0], ".GRF");
                if (FindGraphic(p[0], ref name) is not { } stored)
                {
                    Add(ImportOutcome.Missing, "graphic.missing", location, null, name);
                    return;
                }
                int mx = 1, my = 1;
                if (command.Name == "XG")
                {
                    mx = (int)Math.Clamp(ZplGraphics.Number(p.Length > 1 ? p[1] : null) ?? 1, 1, 10);
                    my = (int)Math.Clamp(ZplGraphics.Number(p.Length > 2 ? p[2] : null) ?? 1, 1, 10);
                }
                // SEC-017: Die Vergrößerung zählt zum Grafik-Budget und muss auf das größte Etikett passen – vor dem Anlegen
                long width = (long)stored.Width * mx, height = (long)stored.Height * my;
                int maxWidth = Dots(LabelSetup.MaxWidthMm), maxHeight = Dots(LabelSetup.MaxHeightMm);
                if (width > maxWidth || height > maxHeight)
                {
                    Add(ImportOutcome.Missing, "graphic.tooLarge", location, null, Number(width), Number(height), Number(maxWidth), Number(maxHeight));
                    return;
                }
                long bytes = (width + 7) / 8 * height;
                if (_decodedBytes + bytes > _graphicBudget)
                {
                    Add(ImportOutcome.Missing, "graphic.budget", location, null, (_graphicBudget / (1024.0 * 1024)).ToString("0.###", _culture));
                    return;
                }
                var bitmap = stored.Magnify(mx, my);
                _decodedBytes += bytes;
                if (field.Typeset) y -= bitmap.Height;
                Image(bitmap, x, y, reverse, location, StorageOf(name), name);
                break;
            }
        }
    }

    private void Shape(LabelItem item, int x, int y, int w, int h, bool reverse, string location, string code)
    {
        item.X = Mm(x);
        item.Y = Mm(y);
        item.Inverted = reverse;
        Extend(_format!, x + w, y + h);
        AddItem(item, location, code);
    }

    /// <summary>
    /// <c>^GDw,h,t,c,o</c>: schräge Linie im Kasten w × h mit waagerechter Stärke t, „L“ = von links oben nach rechts unten.
    /// Gesucht sind Länge, Stärke und Winkel einer Linie, die Plakette als genau diesen Kasten zeichnet (wie
    /// <c>DiagonalLineDrawing</c>); flacher als 30° gibt es den Druckerbefehl im Modell nicht (angenähert).
    /// </summary>
    private void Diagonal(Field field, string[] p, int x, int y, bool reverse, string location)
    {
        int t = Math.Max(1, Coordinate(p, 2) ?? 1);
        int w = Math.Max(Math.Max(3, t + 1), Coordinate(p, 0) ?? t), h = Math.Max(3, Coordinate(p, 1) ?? t);
        bool left = Upper(p, 4) is 'L' or '\\';
        bool white = Upper(p, 3) == 'W';
        if (field.Typeset) y -= h;
        double dx = w - t, dy = h;
        double theta = Math.Atan2(dy, dx) * 180 / Math.PI;
        double angle = left ? theta : 180 - theta;
        double radians = angle * Math.PI / 180;
        double sin = Math.Abs(Math.Sin(radians)), cos = Math.Abs(Math.Cos(radians));
        int length0 = (int)Math.Round(Math.Sqrt(dx * dx + dy * dy), MidpointRounding.AwayFromZero);
        int thickness0 = Math.Max(1, (int)Math.Round(t * sin, MidpointRounding.AwayFromZero));
        (int Length, int Thickness)? exact = null;
        for (int dl = 0; dl <= 3 && exact is null; dl++)
        {
            foreach (int length in new[] { length0 - dl, length0 + dl }.Distinct())
            {
                for (int thickness = Math.Max(1, thickness0 - 3); thickness <= thickness0 + 3 && exact is null; thickness++)
                {
                    int tt = Math.Max(1, (int)Math.Round(thickness / sin, MidpointRounding.AwayFromZero));
                    int hh = (int)Math.Round(length * sin, MidpointRounding.AwayFromZero);
                    int ww = (int)Math.Round(length * cos, MidpointRounding.AwayFromZero) + tt;
                    if (tt == t && hh == h && ww == w) exact = (length, thickness);
                }
                if (exact is not null) break;
            }
        }
        var (len, thick) = exact ?? (length0, thickness0);
        var item = new LineItem
        {
            LengthMm = Mm(len),
            ThicknessMm = Mm(thick),
            Angle = angle,
            Style = white ? LineStyle.Erase : LineStyle.Solid,
            X = Mm(x),
            Y = Mm(y),
            Inverted = reverse,
        };
        if (exact is null || sin < 0.5) Add(ImportOutcome.Approximated, "diagonal.approximated", location);
        Extend(_format!, x + w, y + h);
        AddItem(item, location, "diagonal");
    }

    /// <summary>
    /// <c>^GSo,h,w</c> mit <c>^FD</c> A–E: Grafiksymbole ®, ©, ™ als Text mit Schrift 0 (angenähert); UL- und CSA-Zeichen
    /// gibt es in Plakette nicht.
    /// </summary>
    private void GraphicSymbol(Field field, string[] p, int x, int y, bool reverse, string location)
    {
        string data = Decode(field).Trim();
        string? text = data.Length == 0 ? null : char.ToUpperInvariant(data[0]) switch
        {
            'A' => "®",
            'B' => "©",
            'C' => "™",
            _ => null,
        };
        if (text is null)
        {
            Add(ImportOutcome.Missing, "symbol.unsupported", location, null, data);
            return;
        }
        char o = Orientation(p, 0) ?? _printer.FieldOrientation;
        int h = Math.Max(1, Coordinate(p, 1) ?? _printer.DefaultFontHeight);
        int w = Math.Max(1, Coordinate(p, 2) ?? h);
        var item = new TextItem
        {
            Font = TextFont.Printer,
            FontHeightMm = FontMm(h, location),
            FontWidthMm = w != h ? FontMm(w, location) : null,
            Angle = Angle(o),
            Content = text,
            Inverted = reverse,
            X = Mm(x),
            Y = Mm(y),
        };
        Extend(_format!, x + w, y + h);
        Add(ImportOutcome.Approximated, "symbol", location, item.Id, text);
        if (_format!.Items.Count < MaxItemsPerLabel && _itemsTotal < MaxItemsTotal)
        {
            _format.Items.Add(item);
            _itemsTotal++;
        }
    }

    /// <summary><c>^GFa,b,c,d,data</c>: Grafikfeld als eingebettetes Bild (A = Hex/Base64/Z64, B = binär, C = herstellereigen komprimiert).</summary>
    private void GraphicFieldData(Field field, ZplCommand command, string[] p, int x, int y, bool reverse, string location)
    {
        char kind = Upper(p, 0) ?? 'A';
        if (kind == 'C')
        {
            Add(ImportOutcome.Missing, "graphic.format", location, null, "^GFC");
            return;
        }
        // Daten nach dem vierten Trennzeichen (dürfen bei B selbst Kommas enthalten)
        var parts = command.Parameters.Split(command.Delimiter, 5);
        long total = ZplGraphics.Number(parts.Length > 2 ? parts[2] : null) ?? 0;
        long widthBytes = ZplGraphics.Number(parts.Length > 3 ? parts[3] : null) ?? 0;
        string data = parts.Length > 4 ? parts[4] : "";
        if (Decode(data, kind == 'B', total, widthBytes, location, "^GF") is not { } bitmap) return;
        if (field.Typeset) y -= bitmap.Height;
        Image(bitmap, x, y, reverse, location, null, null);
    }

    /// <summary>Grafikdaten mit allen Grenzen lesen; Fehler stehen im Bericht (null).</summary>
    private ZplBitmap? Decode(string data, bool binary, long total, long widthBytes, string location, string command)
    {
        int maxWidthBytes = (Dots(LabelSetup.MaxWidthMm) + 7) / 8, maxHeight = Dots(LabelSetup.MaxHeightMm);
        long rows = widthBytes > 0 ? (total + widthBytes - 1) / widthBytes : 0;
        if (widthBytes > maxWidthBytes || rows > maxHeight)
        {
            Add(ImportOutcome.Missing, "graphic.tooLarge", location, null, Number(widthBytes * 8), Number(rows), Number(maxWidthBytes * 8), Number(maxHeight));
            return null;
        }
        if (total > 0 && _decodedBytes + total > _graphicBudget)
        {
            Add(ImportOutcome.Missing, "graphic.budget", location, null, (_graphicBudget / (1024.0 * 1024)).ToString("0.###", _culture));
            return null;
        }
        var result = ZplGraphics.Decode(data, binary, total, widthBytes, maxWidthBytes, maxHeight, out var bitmap);
        switch (result)
        {
            case GraphicDecode.Ok:
                _decodedBytes += total;
                return bitmap;
            case GraphicDecode.TooLarge:
                Add(ImportOutcome.Missing, "graphic.tooLarge", location, null, Number(widthBytes * 8), Number(rows), Number(maxWidthBytes * 8), Number(maxHeight));
                return null;
            case GraphicDecode.Unsupported:
                Add(ImportOutcome.Missing, "graphic.format", location, null, command);
                return null;
            default:
                Add(ImportOutcome.Missing, "graphic.invalid", location, null, command);
                return null;
        }
    }

    /// <summary>Ein 1-Bit-Bild als eingebettetes PNG (gleiche Daten nur einmal), genau Punkt für Punkt, Schwelle statt Rastern.</summary>
    private void Image(ZplBitmap bitmap, int x, int y, bool reverse, string location, PrinterStorage? storage, string? name)
    {
        byte[] png = Png(bitmap);
        string assetId = LabelAssets.Add(_document, png, "image/png", name);
        var item = new ImageItem
        {
            AssetId = assetId,
            WidthMm = Mm(bitmap.Width),
            HeightMm = Mm(bitmap.Height),
            Fit = ImageFit.Stretch,
            DitherMode = DitherMode.Threshold,
            Threshold = 128,
            StoreInPrinter = storage,
            X = Mm(x),
            Y = Mm(y),
            Inverted = reverse,
        };
        Extend(_format!, x + bitmap.Width, y + bitmap.Height);
        if (name is null) AddItem(item, location, "graphic", Number(bitmap.Width), Number(bitmap.Height));
        else AddItem(item, location, "graphic.stored", name);
    }

    /// <summary>Abgelegte Grafik zum Namen; ohne Laufwerk in der Datei auch auf einem anderen Laufwerk (wie der Drucker sucht).</summary>
    private ZplBitmap? FindGraphic(string parameter, ref string name)
    {
        if (_graphics.TryGetValue(name, out var exact)) return exact;
        string given = parameter.Split(',')[0].Trim();
        if (given.Length >= 2 && given[1] == ':') return null;
        string bare = name[2..];
        foreach (var (key, bitmap) in _graphics)
        {
            if (!string.Equals(key[2..], bare, StringComparison.Ordinal)) continue;
            name = key;
            return bitmap;
        }
        return null;
    }

    /// <summary>Speicherort im Drucker zum Laufwerk eines Namens (<c>R:</c>, <c>E:</c>, <c>B:</c>); A: und Z: wie R:.</summary>
    private static PrinterStorage StorageOf(string name) => name[0] switch
    {
        'E' => PrinterStorage.Flash,
        'B' => PrinterStorage.Card,
        _ => PrinterStorage.Ram,
    };

    /// <summary>PNG (Graustufen) aus einem 1-Bit-Bild.</summary>
    internal static byte[] Png(ZplBitmap bitmap)
    {
        int width = Math.Max(1, bitmap.Width), height = Math.Max(1, bitmap.Height);
        using var sk = new SKBitmap(new SKImageInfo(width, height, SKColorType.Gray8, SKAlphaType.Opaque));
        var row = new byte[sk.RowBytes];
        nint pixels = sk.GetPixels();
        for (int yy = 0; yy < height; yy++)
        {
            for (int xx = 0; xx < width; xx++) row[xx] = yy < bitmap.Height && xx < bitmap.Width && bitmap.IsBlack(xx, yy) ? (byte)0 : (byte)255;
            Marshal.Copy(row, 0, pixels + yy * sk.RowBytes, sk.RowBytes);
        }
        using var image = SKImage.FromBitmap(sk);
        using var encoded = image.Encode(SKEncodedImageFormat.Png, 100);
        return encoded.ToArray();
    }

    /// <summary><c>^ILd:o.x</c>: abgelegtes Bild als Hintergrund an den Ursprung des Etiketts.</summary>
    private void ImageLoad(ZplCommand command)
    {
        string location = Location(command.Line, command.Display);
        string name = StoredName(command.Parameters, ".GRF");
        if (FindGraphic(command.Parameters, ref name) is not { } stored)
        {
            Add(ImportOutcome.Missing, "graphic.missing", location, null, name);
            return;
        }
        var f = _format!;
        f.SetupHomeX ??= _printer.HomeX;
        f.SetupHomeY ??= _printer.HomeY;
        Image(stored, 0, 0, _printer.Reverse, location, StorageOf(name), name);
    }

    // ================= Abgelegte Grafiken und Schriften =================

    /// <summary><c>~DGd:o.x,t,w,data</c>: Grafik ablegen (für <c>^XG</c>/<c>^IM</c> derselben Datei).</summary>
    private void DownloadGraphic(ZplCommand command)
    {
        string location = _format is null ? FileLocation(command.Line, command.Display) : Location(command.Line, command.Display);
        var parts = command.Parameters.Split(command.Delimiter, 4);
        string name = StoredName(parts[0], ".GRF");
        long total = ZplGraphics.Number(parts.Length > 1 ? parts[1] : null) ?? 0;
        long widthBytes = ZplGraphics.Number(parts.Length > 2 ? parts[2] : null) ?? 0;
        if (_graphics.Count >= MaxStoredGraphics && !_graphics.ContainsKey(name))
        {
            Once(ImportOutcome.Missing, "limit.graphics", location, Number(MaxStoredGraphics));
            return;
        }
        if (Decode(parts.Length > 3 ? parts[3] : "", false, total, widthBytes, location, "~DG") is not { } bitmap) return;
        _graphics[name] = bitmap;
        Add(ImportOutcome.Taken, "graphic.download", location, null, name, Number(bitmap.Width), Number(bitmap.Height));
    }

    /// <summary>
    /// <c>~DYd:f,b,x,t,w,data</c>: Objekt ablegen. Grafiken (<c>G</c>, GRF) und PNG (<c>P</c>) werden Bilder für
    /// <c>^XG</c>/<c>^IM</c>; Schriften (<c>T</c>, <c>E</c>, <c>B</c> …) bleiben ein Verweis auf den Namen.
    /// </summary>
    private void DownloadObject(ZplCommand command)
    {
        string location = _format is null ? FileLocation(command.Line, command.Display) : Location(command.Line, command.Display);
        var parts = command.Parameters.Split(command.Delimiter, 6);
        char format = Upper(parts, 1) ?? 'A';
        char extension = Upper(parts, 2) ?? 'G';
        string ext = extension switch
        {
            'G' => ".GRF",
            'P' => ".PNG",
            'T' => ".TTF",
            'E' => ".TTE",
            'B' => ".FNT",
            'X' => ".PCX",
            _ => "." + extension,
        };
        string name = StoredName(parts[0], ext);
        if (Path.GetExtension(name) != ext) name = Path.ChangeExtension(name, ext);
        long total = ZplGraphics.Number(parts.Length > 3 ? parts[3] : null) ?? 0;
        long widthBytes = ZplGraphics.Number(parts.Length > 4 ? parts[4] : null) ?? 0;
        string data = parts.Length > 5 ? parts[5] : "";
        if (extension is 'T' or 'E' or 'B' or 'O')
        {
            Add(ImportOutcome.Approximated, "font.download", location, null, name);
            return;
        }
        if (format == 'C' || extension is not ('G' or 'P'))
        {
            Add(ImportOutcome.Missing, "graphic.format", location, null, "~DY " + name);
            return;
        }
        if (_graphics.Count >= MaxStoredGraphics && !_graphics.ContainsKey(name))
        {
            Once(ImportOutcome.Missing, "limit.graphics", location, Number(MaxStoredGraphics));
            return;
        }
        ZplBitmap? bitmap;
        if (extension == 'G')
        {
            bitmap = Decode(data, format == 'B', total, widthBytes, location, "~DY");
        }
        else
        {
            bitmap = PngBitmap(data, format == 'B', total, location);
        }
        if (bitmap is null) return;
        _graphics[name] = bitmap;
        Add(ImportOutcome.Taken, "graphic.download", location, null, name, Number(bitmap.Width), Number(bitmap.Height));
    }

    /// <summary>PNG-Daten (binär, Hex oder <c>:B64:</c>/<c>:Z64:</c>) → 1-Bit-Bild mit Schwelle 128; Größe vorab geprüft.</summary>
    private ZplBitmap? PngBitmap(string data, bool binary, long total, string location)
    {
        byte[]? bytes = binary ? [.. data.Select(c => (byte)c)] : TextBytes(data.Trim(), total);
        if (bytes is null || total > MaxDecodedGraphicBytes)
        {
            Add(ImportOutcome.Missing, "graphic.invalid", location, null, "~DY");
            return null;
        }
        using var stream = new MemoryStream(bytes, writable: false);
        using var codec = SKCodec.Create(stream);
        if (codec is null)
        {
            Add(ImportOutcome.Missing, "graphic.invalid", location, null, "~DY");
            return null;
        }
        int maxWidth = Dots(LabelSetup.MaxWidthMm), maxHeight = Dots(LabelSetup.MaxHeightMm);
        var info = codec.Info;
        if (info.Width > maxWidth || info.Height > maxHeight || info.Width <= 0 || info.Height <= 0)
        {
            Add(ImportOutcome.Missing, "graphic.tooLarge", location, null, Number(info.Width), Number(info.Height), Number(maxWidth), Number(maxHeight));
            return null;
        }
        // SEC-017: entpackt 4 Bytes je Punkt, dazu das 1-Bit-Bild – vor dem Entpacken gegen das Budget
        long unpacked = (long)info.Width * info.Height * 4 + (info.Width + 7L) / 8 * info.Height;
        if (_decodedBytes + unpacked > _graphicBudget)
        {
            Add(ImportOutcome.Missing, "graphic.budget", location, null, (_graphicBudget / (1024.0 * 1024)).ToString("0.###", _culture));
            return null;
        }
        using var decoded = new SKBitmap(new SKImageInfo(info.Width, info.Height, SKColorType.Bgra8888, SKAlphaType.Unpremul));
        if (codec.GetPixels(decoded.Info, decoded.GetPixels()) is not (SKCodecResult.Success or SKCodecResult.IncompleteInput))
        {
            Add(ImportOutcome.Missing, "graphic.invalid", location, null, "~DY");
            return null;
        }
        int widthBytes = (info.Width + 7) / 8;
        var bits = new byte[widthBytes * info.Height];
        for (int y = 0; y < info.Height; y++)
        {
            for (int x = 0; x < info.Width; x++)
            {
                var c = decoded.GetPixel(x, y);
                double luminance = c.Alpha < 128 ? 255 : 0.299 * c.Red + 0.587 * c.Green + 0.114 * c.Blue;
                if (luminance < 128) bits[y * widthBytes + (x >> 3)] |= (byte)(0x80 >> (x & 7));
            }
        }
        _decodedBytes += bits.Length;
        Add(ImportOutcome.Approximated, "graphic.png", location, null, Number(info.Width), Number(info.Height));
        return new ZplBitmap(widthBytes, info.Height, bits);
    }

    /// <summary>Hex oder <c>:B64:</c>/<c>:Z64:</c> zu Bytes (zlib höchstens <paramref name="total"/> Bytes); null = ungültig.</summary>
    private static byte[]? TextBytes(string data, long total)
    {
        if (data.StartsWith(":B64:", StringComparison.OrdinalIgnoreCase) || data.StartsWith(":Z64:", StringComparison.OrdinalIgnoreCase))
        {
            string body = data[5..];
            int colon = body.IndexOf(':', StringComparison.Ordinal);
            if (colon >= 0) body = body[..colon];
            byte[] decoded;
            try { decoded = Convert.FromBase64String(body); }
            catch (FormatException) { return null; }
            if (data[1] is not ('Z' or 'z')) return decoded;
            if (total <= 0 || total > MaxDecodedGraphicBytes) return null;
            var output = new byte[total];
            try
            {
                using var inflate = new ZLibStream(new MemoryStream(decoded, writable: false), CompressionMode.Decompress);
                int read = 0;
                while (read < output.Length)
                {
                    int n = inflate.Read(output, read, output.Length - read);
                    if (n == 0) break;
                    read += n;
                }
                return output[..read];
            }
            catch (InvalidDataException) { return null; }
        }
        if (data.Length % 2 != 0 || data.Length / 2 > MaxDecodedGraphicBytes) return null;
        try { return Convert.FromHexString(data); }
        catch (FormatException) { return null; }
    }
}
