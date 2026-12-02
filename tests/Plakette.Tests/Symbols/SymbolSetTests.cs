// SPDX-License-Identifier: MIT
using System.Globalization;
using Plakette.Core.Data;
using Plakette.Core.Localization;
using Plakette.Core.Model;
using Plakette.Core.Printing;
using Plakette.Core.Printing.Languages;
using Plakette.Core.Rendering;
using Plakette.Core.Symbols;
using Plakette.Tests.Printing.Languages.BrotherPt;
using Plakette.Tests.TestSupport;
using SkiaSharp;
using static Plakette.Tests.Objects.ObjectTestSupport;

namespace Plakette.Tests.Symbols;

/// <summary>
/// Spezifikation 0.3 §7 C16b: die Symbole fürs Etikett – mindestens 60 eigene Zeichnungen in Kategorien, Namen in fünf
/// Sprachen, einheitliche Strichstärken, lesbar auch klein, Suche in allen Sprachen, Einfügen schwarz oder weiß auf
/// schwarz, Druck als Grafik in ZPL und Brother P-touch.
/// </summary>
public sealed class SymbolSetTests
{
    private static readonly IReadOnlyList<SymbolDefinition> New = SymbolSet.Build();

    public static TheoryData<string, string> NewSymbols()
    {
        var data = new TheoryData<string, string>();
        foreach (var symbol in New) data.Add(symbol.Library, symbol.Id);
        return data;
    }

    [Fact]
    public void Mindestens_60_neue_Symbole_in_Kategorien_mit_eindeutigen_Kennungen()
    {
        Assert.True(New.Count >= 60, New.Count.ToString(CultureInfo.InvariantCulture));
        Assert.Equal(SymbolLibrary.All.Count, SymbolLibrary.All.Select(s => s.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        // Jede Kategorie aus der Spezifikation ist vertreten
        foreach (var library in new[] { SymbolSet.Safety, SymbolSet.Electrical, SymbolSet.Marks, SymbolSet.Tools, SymbolSet.Building, SymbolSet.Communication })
            Assert.True(SymbolLibrary.In(library).Count >= 6, library);
        Assert.Contains(SymbolLibrary.In(SymbolLibrary.Arrows), s => s.Id == "rotate-right");
        Assert.Contains(SymbolLibrary.In(SymbolLibrary.Packaging), s => s.Id == "do-not-stack");
        Assert.Contains(SymbolLibrary.In(SymbolLibrary.Recycling), s => s.Id == "waste-bin");
        // Jede Bibliothek steht in der Liste der Bibliotheken, jedes neue Symbol ist über die Bibliothek erreichbar
        Assert.All(New, s => Assert.Contains(s.Library, SymbolLibrary.Libraries));
        Assert.All(New, s => Assert.Same(s.Id, SymbolLibrary.Find(s.Library, s.Id)!.Id));
        Assert.Equal(SymbolLibrary.Libraries.Count, SymbolLibrary.Libraries.Distinct().Count());
        Assert.All(SymbolLibrary.Libraries, l => Assert.NotEmpty(SymbolLibrary.In(l)));
    }

    [Theory]
    [MemberData(nameof(NewSymbols))]
    public void Jedes_neue_Symbol_hat_Namen_in_fuenf_Sprachen_und_eine_eigene_Lizenz(string library, string id)
    {
        var symbol = SymbolLibrary.Find(library, id)!;
        Assert.Equal(SymbolSet.License, symbol.License);
        foreach (var code in UiLanguage.Supported)
        {
            var culture = CultureInfo.GetCultureInfo(code);
            var name = SymbolNames.Lookup(id, culture);
            Assert.False(string.IsNullOrWhiteSpace(name), code + " " + id);
            Assert.NotEqual(library, SymbolNames.LibraryName(library, culture));
        }
    }

    [Theory]
    [MemberData(nameof(NewSymbols))]
    public void Jedes_neue_Symbol_nutzt_die_einheitlichen_Strichstaerken_und_bleibt_im_Feld(string library, string id)
    {
        var symbol = SymbolLibrary.Find(library, id)!;
        var bounds = SKRect.Empty;
        foreach (var part in symbol.Parts)
        {
            using var path = SKPath.ParseSvgPathData(part.Path);
            Assert.NotNull(path);
            Assert.False(path!.IsEmpty, part.Path);
            if (part.Kind is SymbolPartKind.Stroke)
                Assert.Contains(part.StrokeWidth, new[] { SymbolShapes.Detail, SymbolShapes.Stroke });
            if (part.Kind is SymbolPartKind.EraseStroke)
                Assert.Contains(part.StrokeWidth, new[] { SymbolShapes.Detail, SymbolShapes.Stroke, SymbolShapes.Halo });
            if (part.Kind is SymbolPartKind.Erase or SymbolPartKind.EraseStroke) continue;
            var b = path.TightBounds;
            b.Inflate(part.StrokeWidth / 2, part.StrokeWidth / 2);
            bounds = bounds.IsEmpty ? b : SKRect.Union(bounds, b);
        }
        // Mit halber Strichstärke im Feld 100 × 100, nicht zu klein gezeichnet
        Assert.InRange(bounds.Left, -0.5f, 100);
        Assert.InRange(bounds.Top, -0.5f, 100);
        Assert.InRange(bounds.Right, 0, 100.5f);
        Assert.InRange(bounds.Bottom, 0, 100.5f);
        Assert.True(Math.Max(bounds.Width, bounds.Height) >= 76, $"{id}: {bounds}");
    }

    [Theory]
    [MemberData(nameof(NewSymbols))]
    public void Jedes_neue_Symbol_wird_gezeichnet_auch_klein_auf_6_mm_Band(string library, string id)
    {
        // 20 mm bei 203 dpi wie die Symbole aus 0.2
        var item = new SymbolItem { Id = "s", Library = library, SymbolId = id, WidthMm = 20, HeightMm = 20 };
        var placed = Assert.Single(Arrange(Doc(item)));
        Assert.Null(placed.Error);
        using (var bitmap = Render(Doc(item)))
        {
            Assert.InRange(Coverage(bitmap, 0, 0, Dots(20), Dots(20)), 0.05, 0.75);
            Assert.Equal(0, Coverage(bitmap, Dots(20) + 1, 0, 20, Dots(20)));
        }

        // 4 mm bei 180 dpi (6-mm-Band): kein schwarzer Fleck, kein leeres Feld – das Motiv bleibt aus Tinte und Papier
        var small = new LabelDocument { Setup = { Dpi = 203, WidthMm = 10, HeightMm = 6 } };
        small.Items.Add(new SymbolItem { Id = "s", X = 1, Y = 1, Library = library, SymbolId = id, WidthMm = 4, HeightMm = 4 });
        using var tiny = LabelRenderer.Render(small, ResolvedLabel.Empty, new RenderOptions { DotsPerMm = _ => 180 / 25.4 });
        int side = (int)Math.Round(4 * 180 / 25.4), left = (int)Math.Round(180 / 25.4);
        double ink = Coverage(tiny, left, left, side, side);
        Assert.InRange(ink, 0.05, 0.8);
    }

    [Fact]
    public void Strichstaerken_sind_auf_dem_kleinsten_Band_mindestens_zwei_Punkte_breit()
    {
        // Symbol 4 mm auf 6-mm-Band bei 180 dpi: 1 Einheit des Felds = 4 · 180 / 25,4 / 100 Punkte
        double dotsPerUnit = 4 * 180 / 25.4 / 100;
        Assert.True(SymbolShapes.Detail * dotsPerUnit >= 1.6);
        Assert.True(SymbolShapes.Stroke * dotsPerUnit >= 2.2);
    }

    [Fact]
    public void Suche_findet_Namen_in_jeder_Sprache_ohne_Akzente_und_Kategorien()
    {
        var previous = CultureInfo.CurrentUICulture;
        try
        {
            foreach (var ui in new[] { "en", "de", "zh-Hans" })
            {
                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(ui);
                foreach (var word in new[] { "Stecker", "plug", "enchufe", "fiche", "插头" })
                    Assert.Contains(SymbolNames.Search(word), s => s.Id == "plug");
                Assert.Contains(SymbolNames.Search("gluhlampe"), s => s.Id == "light-bulb");
                Assert.Contains(SymbolNames.Search("GLÜHLAMPE"), s => s.Id == "light-bulb");
                Assert.Contains(SymbolNames.Search("Hausmüll"), s => s.Id == "no-household-waste");
                // Zwei Wörter: beide müssen passen
                Assert.Equal(["arrow-up-right"], SymbolNames.Search("Pfeil rechts oben").Select(s => s.Id));
                // Name der Bibliothek findet ihre Symbole
                Assert.Equal(SymbolLibrary.In(SymbolSet.Tools).Count, SymbolNames.Search("Werkzeug").Count(s => s.Library == SymbolSet.Tools));
                // GHS aus 0.2 über die Namen in ObjectStrings
                Assert.Contains(SymbolNames.Search("flamme"), s => s.Id == "ghs02");
            }
            Assert.Equal(SymbolLibrary.All.Count, SymbolNames.Search("").Count);
            Assert.Equal(SymbolLibrary.In(SymbolSet.Electrical), SymbolNames.Search(null, SymbolSet.Electrical));
            Assert.Empty(SymbolNames.Search("xyzzy"));
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }

    [Fact]
    public void Groesse_wird_fuer_schmale_Etiketten_vorgeschlagen()
    {
        Assert.Equal(15, SymbolPlacement.SuggestedSize(100, 60));
        Assert.Equal(9, SymbolPlacement.SuggestedSize(50, 12));
        Assert.Equal(4.5, SymbolPlacement.SuggestedSize(30, 6));
        Assert.Equal(SymbolPlacement.MinSizeMm, SymbolPlacement.SuggestedSize(30, 1));
        Assert.Equal(15, SymbolPlacement.SuggestedSize(0, 0));
    }

    [Fact]
    public void Einfuegen_schwarz_ist_ein_Symbolobjekt()
    {
        var symbol = SymbolLibrary.Find(SymbolSet.Electrical, "plug")!;
        var item = Assert.IsType<SymbolItem>(SymbolPlacement.Create(symbol, 9, SymbolLook.Black));
        Assert.Equal((SymbolSet.Electrical, "plug", 9.0, 9.0, false), (item.Library, item.SymbolId, item.WidthMm, item.HeightMm, item.Inverted));
        Assert.Same(item, SymbolPlacement.SymbolOf(item));
    }

    [Fact]
    public void Weiss_auf_schwarz_druckt_als_Rechteck_und_invertierte_Grafik_wie_die_Vorschau()
    {
        var symbol = SymbolLibrary.Find(SymbolSet.Marks, "check")!;
        var group = Assert.IsType<GroupItem>(SymbolPlacement.Create(symbol, 20, SymbolLook.WhiteOnBlack));
        var plate = Assert.IsType<RectangleItem>(group.Items[0]);
        var mark = Assert.IsType<SymbolItem>(group.Items[1]);
        Assert.Equal(FillStyle.Solid, plate.FillStyle);
        Assert.True(mark.Inverted);
        Assert.Equal(2.4, mark.X);
        Assert.Equal(15.2, mark.WidthMm);
        Assert.Same(mark, SymbolPlacement.SymbolOf(group));
        group.X = 10;
        group.Y = 10;
        var doc = Doc(group);
        using var bitmap = Render(doc);
        // Rand der Fläche schwarz, Strich des Hakens weiß, Ecke innen ohne Haken schwarz
        Assert.True(Black(bitmap, Dots(10.6), Dots(20)));
        Assert.True(Black(bitmap, Dots(13), Dots(13)));
        double ink = Coverage(bitmap, Dots(10), Dots(10), Dots(20), Dots(20));
        Assert.InRange(ink, 0.6, 0.97);
        // ZPL: gefülltes ^GB und das Symbol als Grafik mit ^FR
        var zpl = ToZpl(doc);
        Assert.Contains("^GB", zpl, StringComparison.Ordinal);
        Assert.Contains("^FR\n^GFA", zpl, StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(NewSymbols))]
    public void Druck_in_ZPL_ist_die_Grafik_der_Vorschau(string library, string id)
    {
        var item = new SymbolItem { Id = "s", X = 5, Y = 5, Library = library, SymbolId = id, WidthMm = 12, HeightMm = 12 };
        AssertGraphicIsRendererImage(ToZpl(Doc(item)), item, "");
    }

    [Fact]
    public void Druck_auf_Brother_P_touch_enthaelt_die_Grafik()
    {
        static LabelDocument Tape(bool withSymbol)
        {
            var doc = new LabelDocument { Setup = { Dpi = 203, WidthMm = 40, HeightMm = 12, Media = MediaType.Continuous } };
            doc.Setup.Printer = new PrinterBinding { Language = PrinterLanguage.BrotherPt };
            if (withSymbol)
                doc.Items.Add(SymbolPlacement.Create(SymbolLibrary.Find(SymbolSet.Safety, "warning-voltage")!, 8, SymbolLook.Black) is var s
                    ? With(s, 10, 2) : null!);
            return doc;
        }
        static LabelItem With(LabelItem item, double x, double y)
        {
            item.X = x;
            item.Y = y;
            return item;
        }
        var clock = new FixedClock(new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.FromHours(1)));
        byte[] Job(bool withSymbol) => PrinterLanguages.WriteJob(
            new PrintJob(Tape(withSymbol), 1, 1, new Dictionary<string, string>(), new Dictionary<string, long>()), clock, PrinterLanguage.BrotherPt);

        var empty = BrotherPtReferenceReader.Read(Job(false));
        var result = BrotherPtReferenceReader.Read(Job(true));
        Assert.Empty(result.Problems);
        Assert.Equal(0, Assert.Single(empty.Pages).Canvas!.BlackCount());
        // 8 mm bei 180 dpi: 57 × 57 Punkte, das Dreieck mit Blitz bedeckt einen Teil davon
        int black = Assert.Single(result.Pages).Canvas!.BlackCount();
        int area = 57 * 57;
        Assert.InRange(black, area * 0.12, area * 0.6);
    }

    [Fact]
    public void Vorschaubild_ist_quadratisch_schwarz_auf_weiss_bzw_weiss_auf_schwarz()
    {
        var symbol = SymbolLibrary.Find(SymbolSet.Marks, "cross")!;
        using var black = SymbolPreview.Render(symbol, 64);
        using var white = SymbolPreview.Render(symbol, 64, SymbolLook.WhiteOnBlack);
        Assert.Equal((64, 64), (black.Width, black.Height));
        Assert.True(black.GetPixel(32, 32).Red < 128);
        Assert.True(black.GetPixel(2, 32).Red > 128);
        Assert.True(white.GetPixel(32, 32).Red > 128);
        Assert.True(white.GetPixel(32, 3).Red < 128);
    }

    /// <summary>
    /// Kein Test: mit der Umgebungsvariable <c>PLAKETTE_C16B_SHEET</c> (Ordner) schreibt er eine Übersicht aller Symbole
    /// in zwei Größen (groß und wie auf 6-mm-Band bei 180 dpi, 1 Bit) zum Ansehen.
    /// </summary>
    [Fact]
    public void Uebersicht_zum_Ansehen()
    {
        var folder = Environment.GetEnvironmentVariable("PLAKETTE_C16B_SHEET");
        if (string.IsNullOrEmpty(folder)) return;
        Directory.CreateDirectory(folder);
        const int cell = 140, columns = 10;
        var all = SymbolLibrary.All;
        int rows = (all.Count + columns - 1) / columns;
        using var sheet = new SKBitmap(columns * cell, rows * cell);
        using var canvas = new SKCanvas(sheet);
        canvas.Clear(SKColors.White);
        using var font = new SKFont(SKTypeface.Default, 10);
        using var text = new SKPaint { Color = SKColors.Gray, IsAntialias = true };
        for (int i = 0; i < all.Count; i++)
        {
            int x = i % columns * cell, y = i / columns * cell;
            using var big = SymbolPreview.Render(all[i], 96);
            canvas.DrawBitmap(big, x + 4, y + 4);
            // klein: 28 Punkte, 1 Bit, vergrößert
            using var small = SymbolPreview.Render(all[i], 28);
            for (int py = 0; py < 28; py++)
                for (int px = 0; px < 28; px++)
                    if (small.GetPixel(px, py).Red < 128)
                        canvas.DrawRect(x + 104 + px, y + 4 + py, 1, 1, new SKPaint { Color = SKColors.Black });
            canvas.DrawText(all[i].Id, x + 4, y + 120, font, text);
        }
        using var data = sheet.Encode(SKEncodedImageFormat.Png, 100);
        File.WriteAllBytes(Path.Combine(folder, "symbole.png"), data.ToArray());
    }
}
