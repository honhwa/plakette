// SPDX-License-Identifier: MIT
using Plakette.Core.Barcodes;
using Plakette.Core.Barcodes.Symbologies;
using Plakette.Core.Model;
using SkiaSharp;

namespace Plakette.Core.Rendering;

/// <summary>
/// Barcode (B6): Inhalt nach den Regeln des Objekts geprüft und maskiert, kodiert (<see cref="BarcodeEncoder"/>), Lage
/// aus <see cref="BarcodeLayout"/> – Striche mit Verhältnis, Leerraumkorrektur und Zeichenabstand, Ruhezonen,
/// verlängerte Begrenzungsstriche und Klarschrift in Gruppen (EAN/UPC), Zusatzcode, Trägerbalken, Matrix mit
/// Zeilenhöhe, Post-Barcodes, MaxiCode-Sechsecke mit Zielmuster, Spiegeln. Striche ohne Kantenglättung (OB-541).
/// Bei einem Fehler ein Platzhalter in der Größe von 60 bzw. 21 × 21 Modulen.
/// </summary>
internal sealed class BarcodeDrawing : ItemDrawing
{
    /// <summary>Breite des Platzhalters bei einem Fehler, in Modulen (1D).</summary>
    private const int ErrorModules1D = 60;
    /// <summary>Kantenlänge des Platzhalters bei einem Fehler, in Modulen (2D).</summary>
    private const int ErrorModules2D = 21;

    private readonly BarcodeItem _item;
    private readonly BarcodeResult _result;
    private readonly BarcodeLayout? _layout;
    private readonly int _width, _height;

    private BarcodeDrawing(BarcodeItem item, BarcodeResult result, BarcodeLayout? layout, int width, int height, string content)
    {
        _item = item;
        _result = result;
        _layout = layout;
        _width = width;
        _height = height;
        Content = content;
    }

    public override int Width => _width;
    public override int Height => _height;
    public override string? Error => _result.Error;

    /// <summary>Die Kodierung des Objekts.</summary>
    public BarcodeResult Result => _result;

    /// <summary>Die Lage der Teile (null bei einem Fehler).</summary>
    public BarcodeLayout? Layout => _layout;

    /// <summary>Der kodierte Inhalt nach Regeln und Maske.</summary>
    public string Content { get; }

    /// <summary>Höhe der Klarschriftzeile in Punkten (Spezifikation §6.2).</summary>
    public static int HumanReadableHeight(int moduleDots) => BarcodeLayout.DefaultTextHeight(moduleDots);

    public static BarcodeDrawing Create(BarcodeItem item, string content, DotPitch dpi)
    {
        int module = Math.Clamp(item.ModuleWidthDots, BarcodeItem.MinModuleDots, BarcodeItem.MaxModuleDots);
        bool twoD = BarcodeEncoder.IsTwoDimensional(item.Symbology);
        string effective = ContentMask.ApplyRules(item.Rules, content ?? "", out string? rulesError);
        var result = rulesError is not null
            ? BarcodeResult.Fail(rulesError, twoD)
            : BarcodeEncoder.Encode(item.Symbology, effective, BarcodeOptions.FromItem(item));
        if (result.Symbol is not { } symbol)
        {
            int w = twoD ? ErrorModules2D * module : ErrorModules1D * module;
            int h = twoD ? ErrorModules2D * module : LabelLayout.Dots(item.HeightMm, dpi) + BarcodeLayout.DefaultTextHeight(module);
            return new BarcodeDrawing(item, result, null, w, h, effective);
        }
        var layout = BarcodeLayout.Create(item, symbol, dpi, twoD);
        return new BarcodeDrawing(item, result, layout, Math.Max(1, layout.Width), Math.Max(1, layout.Height), effective);
    }

    /// <summary>
    /// Breiten der Elemente in Punkten, abwechselnd Strich und Lücke, beginnend mit einem Strich (wie 0.1). Mit
    /// Verhältnis: Das schmalste Element ist schmal, alle breiteren sind breit (Verhältnis × Modulbreite, gerundet).
    /// </summary>
    internal static int[] Runs(BarcodeResult result, int module, double? ratio)
    {
        var modules = result.Modules!;
        var row = new bool[modules.GetLength(1)];
        for (int x = 0; x < row.Length; x++) row[x] = modules[0, x];
        return BarcodeLayout.Elements(row, module, ratio, null, 1, 0);
    }

    public override void Draw(SKCanvas canvas, SKColor color)
    {
        if (_layout is not { } layout || _result.Symbol is not { } symbol) return;
        int save = canvas.Save();
        if (_item.MirrorHorizontal || _item.MirrorVertical)
        {
            canvas.Translate(_item.MirrorHorizontal ? _width : 0, _item.MirrorVertical ? _height : 0);
            canvas.Scale(_item.MirrorHorizontal ? -1 : 1, _item.MirrorVertical ? -1 : 1);
        }
        // Farbe des Objekts: hell = weiß (Schwelle 50 % wie die Formen, B4)
        color = ShapeStyles.Ink(_item.Color, color);
        using var paint = Fill(color, false);
        switch (symbol.Shape)
        {
            case SymbolShape.Matrix:
                DrawMatrix(canvas, paint, symbol, layout);
                break;
            case SymbolShape.Hexagonal:
                DrawMaxiCode(canvas, color, symbol, layout);
                break;
            case SymbolShape.Postal:
                foreach (var bar in layout.PostalBars) canvas.DrawRect(bar.X, bar.Y, bar.Width, bar.Height, paint);
                break;
            default:
                DrawRuns(canvas, paint, layout.Runs, layout.BarsX, layout.BarsY, layout.BarHeight);
                if (layout.AddOnRuns is { } addOn) DrawRuns(canvas, paint, addOn, layout.AddOnX, layout.AddOnY, layout.AddOnHeight);
                break;
        }
        foreach (var box in layout.Extras) canvas.DrawRect(box.X, box.Y, box.Width, box.Height, paint);
        foreach (var text in layout.Texts) DrawText(canvas, color, text);
        canvas.RestoreToCount(save);
    }

    private static void DrawRuns(SKCanvas canvas, SKPaint paint, int[] runs, int x0, int y, int height)
    {
        int x = x0;
        for (int i = 0; i < runs.Length; i++)
        {
            if (i % 2 == 0) canvas.DrawRect(x, y, runs[i], height, paint);
            x += runs[i];
        }
    }

    private static void DrawMatrix(SKCanvas canvas, SKPaint paint, EncodedSymbol symbol, BarcodeLayout layout)
    {
        var modules = symbol.Modules;
        int rows = modules.GetLength(0), columns = modules.GetLength(1);
        int m = layout.Module, rh = layout.RowHeight;
        for (int y = 0; y < rows; y++)
        {
            int x = 0;
            while (x < columns)
            {
                if (!modules[y, x])
                {
                    x++;
                    continue;
                }
                int start = x;
                while (x < columns && modules[y, x]) x++;
                canvas.DrawRect(layout.BarsX + start * m, layout.BarsY + y * rh, (x - start) * m, rh, paint);
            }
        }
    }

    /// <summary>MaxiCode: Sechsecke (Spitze oben, Abstand <see cref="BarcodeLayout.HexUnit"/>) und das Zielmuster mit drei Ringen.</summary>
    private static void DrawMaxiCode(SKCanvas canvas, SKColor color, EncodedSymbol symbol, BarcodeLayout layout)
    {
        double u = layout.HexUnit;
        double rowPitch = u * Math.Sqrt(3) / 2;
        double radius = u / 2;
        using var hexPaint = Fill(color, true);
        using var path = new SKPath();
        for (int r = 0; r < 33; r++)
        {
            for (int c = 0; c < 30; c++)
            {
                if (!symbol.Modules[r, c]) continue;
                double cx = layout.BarsX + u * (c + 0.5 + (r % 2 == 1 ? 0.5 : 0));
                double cy = layout.BarsY + rowPitch * r + u / Math.Sqrt(3);
                for (int k = 0; k < 6; k++)
                {
                    double angle = Math.PI / 2 + k * Math.PI / 3;
                    float px = (float)(cx + radius * Math.Cos(angle)), py = (float)(cy - radius * Math.Sin(angle));
                    if (k == 0) path.MoveTo(px, py);
                    else path.LineTo(px, py);
                }
                path.Close();
            }
        }
        canvas.DrawPath(path, hexPaint);
        float centerX = (float)(layout.BarsX + u * 14.5), centerY = (float)(layout.BarsY + rowPitch * 16 + u / Math.Sqrt(3));
        using var ring = new SKPaint { Color = color, IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = (float)(0.785 * u) };
        foreach (double r in new[] { 4.108, 2.539, 0.97 }) canvas.DrawCircle(centerX, centerY, (float)(r * u), ring);
    }

    /// <summary>Klarschrift: Schrift füllt die Höhe der Fläche; zu breit → gestaucht; ausgerichtet links/zentriert/rechts.</summary>
    private void DrawText(SKCanvas canvas, SKColor color, HriText text)
    {
        var area = text.Area;
        if (area.Height <= 0 || area.Width <= 0 || string.IsNullOrEmpty(text.Text)) return;
        SKTypeface typeface;
        bool syntheticBold = false, syntheticItalic = false;
        if (_item.HumanReadableFont is { } custom)
            typeface = EmbeddedFonts.Resolve(custom.Family, custom.Bold, custom.Italic, out syntheticBold, out syntheticItalic);
        else typeface = EmbeddedFonts.InterRegular;
        using var font = new SKFont(typeface, area.Height)
        {
            LinearMetrics = true,
            Subpixel = true,
            Hinting = SKFontHinting.None,
            Edging = SKFontEdging.Antialias,
            Embolden = syntheticBold,
            SkewX = syntheticItalic ? -0.2f : 0,
        };
        font.GetFontMetrics(out var m);
        float extent = m.Descent - m.Ascent;
        float factor = extent > 0 ? area.Height / extent : 1;
        font.Size = area.Height * factor;
        float baseline = area.Y + (extent > 0 ? -m.Ascent * factor : area.Height * 0.8f);
        float width = font.MeasureText(text.Text);
        if (width > area.Width && width > 0)
        {
            font.ScaleX = area.Width / width;
            width = area.Width;
        }
        float x = text.Align switch
        {
            HumanReadableAlign.Left => area.X,
            HumanReadableAlign.Right => area.Right - width,
            _ => area.X + (area.Width - width) / 2,
        };
        using var paint = Fill(color, true);
        canvas.DrawText(text.Text, x, baseline, font, paint);
    }
}
