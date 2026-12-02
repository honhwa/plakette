// SPDX-License-Identifier: MIT
using System.Globalization;
using Plakette.Core.Model;
using Plakette.Core.Rendering;
using Plakette.Core.Resources;
using Plakette.Core.Zpl;
using static Plakette.Tests.Objects.ObjectTestSupport;

namespace Plakette.Tests.Objects;

/// <summary>Symbolbibliothek (E5), Tabelle, Vorlagenbild (E2), RFID- und NFC-Tag (B4).</summary>
public sealed class ContainerObjectTests
{
    // ---------- Symbole ----------

    public static TheoryData<string, string> AllSymbols()
    {
        var data = new TheoryData<string, string>();
        foreach (var symbol in SymbolLibrary.All) data.Add(symbol.Library, symbol.Id);
        return data;
    }

    [Theory]
    [MemberData(nameof(AllSymbols))]
    public void Jedes_Symbol_wird_gezeichnet_und_hat_Namen_und_Lizenz(string library, string id)
    {
        var symbol = new SymbolItem { Id = "s", Library = library, SymbolId = id, WidthMm = 20, HeightMm = 20 };
        var placed = Assert.Single(Arrange(Doc(symbol)));
        Assert.Null(placed.Error);
        using var bitmap = Render(Doc(symbol));
        double ink = Coverage(bitmap, 0, 0, Dots(20), Dots(20));
        Assert.InRange(ink, 0.03, 0.8);
        // außerhalb des Rahmens nichts
        Assert.Equal(0, Coverage(bitmap, Dots(20) + 1, 0, 20, Dots(20)));
        var definition = SymbolLibrary.Find(library, id)!;
        Assert.False(string.IsNullOrWhiteSpace(definition.License));
        foreach (var culture in new[] { "en", "de", "es", "fr", "zh-Hans" })
        {
            // Namen der Symbole aus 0.2 in ObjectStrings, der neuen aus 0.3 (C16b) in SymbolStrings
            var name = Plakette.Core.Symbols.SymbolNames.Lookup(id, CultureInfo.GetCultureInfo(culture));
            Assert.False(string.IsNullOrWhiteSpace(name), culture + " " + id);
        }
        Assert.Contains(library, SymbolLibrary.Libraries);
        Assert.NotEqual(library, SymbolLibrary.LibraryName(library));
    }

    [Fact]
    public void Bibliothek_hat_GHS_Pfeile_Recycling_und_Verpackung()
    {
        Assert.Equal(9, SymbolLibrary.In("GHS").Count);
        // Seit 0.3 (C16b) ergänzt um weitere Symbole hinter denen aus 0.2
        Assert.Equal(["fragile", "this-way-up", "keep-dry"], SymbolLibrary.In("packaging").Take(3).Select(s => s.Id));
        Assert.NotEmpty(SymbolLibrary.In("arrows"));
        Assert.Equal("recycling", SymbolLibrary.In("recycling")[0].Id);
        Assert.Empty(SymbolLibrary.In("unbekannt"));
        Assert.Equal("ghs07", SymbolLibrary.Find(" ghs ", "GHS07")!.Id);
    }

    [Fact]
    public void Symbol_wird_proportional_eingepasst_und_mittig_gesetzt()
    {
        var symbol = new SymbolItem { Library = "arrows", SymbolId = "arrow-up", WidthMm = 40, HeightMm = 20 };
        using var bitmap = Render(Doc(symbol));
        // 20 × 20 mm in der Mitte, links und rechts je 10 mm frei
        Assert.Equal(0, Coverage(bitmap, 0, 0, Dots(10) - 1, Dots(20)));
        Assert.Equal(0, Coverage(bitmap, Dots(30) + 1, 0, Dots(10) - 2, Dots(20)));
        Assert.True(Black(bitmap, Dots(20), Dots(15)));
    }

    [Fact]
    public void Unbekanntes_Symbol_ist_ein_Fehler_am_Objekt()
    {
        var placed = Assert.Single(Arrange(Doc(new SymbolItem { Library = "ghs", SymbolId = "ghs99" })));
        Assert.Equal("Die Bibliothek „ghs“ hat kein Symbol „ghs99“.", placed.Error);
    }

    [Fact]
    public void Symbol_druckt_als_Grafik_wie_die_Vorschau()
    {
        var symbol = new SymbolItem { Id = "s", X = 5, Y = 5, Library = "ghs", SymbolId = "ghs06" };
        AssertGraphicIsRendererImage(ToZpl(Doc(symbol)), symbol, "");
    }

    // ---------- Tabelle ----------

    private static TableItem Table(params TableRow[] rows) => new()
    {
        Id = "tab", X = 10, Y = 10, BorderThicknessMm = 0.5, CellPaddingMm = 1,
        Columns = [new TableColumn { WidthMm = 20 }, new TableColumn { WidthMm = 30 }, new TableColumn { WidthMm = 10 }],
        Rows = [.. rows],
    };

    private static TableRow Row(double height, params TableCell[] cells) => new() { HeightMm = height, Cells = [.. cells] };

    [Fact]
    public void Tabelle_legt_Zellen_in_freie_Spalten_auch_bei_verbundenen_Zellen()
    {
        var table = Table(
            Row(8, new TableCell { ColumnSpan = 2 }, new TableCell { RowSpan = 2 }),
            Row(10, new TableCell(), new TableCell()));
        using var drawing = Assert.IsType<TableDrawing>(LabelLayout.Prepare(table, "", Dpi));
        Assert.Null(drawing.Error);
        Assert.Equal((Dots(60), Dots(18)), (drawing.Width, drawing.Height));
        Assert.Equal([(0, 0, 1, 2), (0, 2, 2, 1), (1, 0, 1, 1), (1, 1, 1, 1)], drawing.Cells.Select(c => (c.Row, c.Column, c.RowSpan, c.ColumnSpan)));
        Assert.Equal(new DotRect(Dots(20), Dots(8), Dots(50) - Dots(20), Dots(18) - Dots(8)), drawing.Cells[3].Bounds);
        // Innen: keine Linie zwischen den verbundenen Spalten der ersten Zeile, aber in der zweiten
        using var bitmap = Render(Doc(table));
        int x = Dots(10) + Dots(20);
        Assert.False(Black(bitmap, x, Dots(10) + Dots(4)));
        Assert.True(Black(bitmap, x, Dots(10) + Dots(13)));
        // Außen der Rahmen
        Assert.True(Black(bitmap, Dots(10), Dots(10) + Dots(4)));
        Assert.True(Black(bitmap, Dots(10) + Dots(60) - 1, Dots(10) + Dots(4)));
    }

    [Fact]
    public void Tabelle_mit_zu_vielen_Zellen_oder_ohne_Spalten_ist_ein_Fehler()
    {
        var table = Table(Row(8, new TableCell(), new TableCell(), new TableCell(), new TableCell()));
        Assert.Equal("Zeile 1 hat mehr Zellen, als die Tabelle freie Spalten hat.", Assert.Single(Arrange(Doc(table))).Error);
        Assert.Equal("Die Tabelle braucht mindestens eine Spalte und eine Zeile.", Assert.Single(Arrange(Doc(new TableItem()))).Error);
    }

    [Fact]
    public void Zellobjekte_liegen_im_Innenraum_ihrer_Zelle_und_drucken_nativ()
    {
        var text = new TextItem { Id = "t", Content = "Kopf", X = 0, Y = 0 };
        var barcode = new BarcodeItem { Id = "b", Content = "123", HeightMm = 5, X = 1, Y = 0 };
        var table = Table(Row(8, new TableCell { Item = text }, new TableCell { Item = barcode }, new TableCell()));
        var doc = Doc(table);
        var placed = Arrange(doc);
        Assert.Equal(["tab", "t", "b"], placed.Select(p => p.Item.Id));
        Assert.Equal((Dots(10) + Dots(1), Dots(10) + Dots(1)), (placed[1].Bounds.X, placed[1].Bounds.Y));
        Assert.Equal(Dots(10) + Dots(20) + Dots(1) + Dots(1), placed[2].Bounds.X);
        Assert.Equal(1, placed[1].Depth);
        string zpl = ToZpl(doc);
        Assert.Contains($"^FO{Dots(10)},{Dots(10)}\n^GB{Dots(60)},{Dots(8)},{Dots(0.5)},B,0\n^FS\n", zpl, StringComparison.Ordinal);
        Assert.Contains("^A0N,", zpl, StringComparison.Ordinal);
        Assert.Contains("^BCN,", zpl, StringComparison.Ordinal);
        Assert.Contains("^FDKopf^FS", zpl, StringComparison.Ordinal);
    }

    [Fact]
    public void Tabelle_ohne_Innenlinien_und_gestrichelt()
    {
        var table = Table(Row(8, new TableCell(), new TableCell(), new TableCell()));
        table.InnerBorders = false;
        string zpl = ToZpl(Doc(table));
        Assert.Single(zpl.Split("^GB").Skip(1));
        table.BorderStyle = LineStyle.Dashed;
        table.InnerBorders = true;
        zpl = ToZpl(Doc(table));
        Assert.DoesNotContain("^GB", zpl, StringComparison.Ordinal);
        AssertGraphicIsRendererImage(zpl, table, "");
        table.BorderThicknessMm = 0;
        Assert.DoesNotContain("^FO", ToZpl(Doc(table)), StringComparison.Ordinal);
    }

    // ---------- Vorlagenbild, RFID, NFC ----------

    /// <summary>Ein 1 × 1 Pixel großes PNG.</summary>
    private const string Png = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR4nGNgYGD4DwABBAEAX+XDSwAAAABJRU5ErkJggg==";

    [Fact]
    public void Vorlagenbild_nur_im_Designer_mit_lesbaren_Daten()
    {
        var tracing = new TracingImageItem { Id = "v", ImageBase64 = Png, WidthMm = 50, HeightMm = 30 };
        var designer = Assert.Single(Arrange(Doc(tracing), RenderTarget.Designer));
        Assert.Null(designer.Error);
        Assert.False(designer.Printed);
        Assert.Empty(Arrange(Doc(tracing)));
        tracing.ImageBase64 = "kein Bild";
        Assert.NotNull(Assert.Single(Arrange(Doc(tracing), RenderTarget.Designer)).Error);
        Assert.Equal(Png, Convert.ToBase64String(TracingImageDrawing.Decode(Png)!));
    }

    [Fact]
    public void RFID_und_NFC_sind_unsichtbar_im_Designer_ohne_Fehler_RFID_wird_gedruckt_NFC_noch_nicht()
    {
        var rfid = new RfidTagItem { Id = "r", Name = "Tag", Fields = [new RfidDataField { Data = "3000" }] };
        var nfc = new NfcTagItem { Id = "n", Data = "D1" };
        foreach (LabelItem tag in new LabelItem[] { rfid, nfc })
        {
            var doc = Doc(tag);
            var placed = Assert.Single(Arrange(doc, RenderTarget.Designer));
            Assert.Null(placed.Error);
            Assert.Equal((Dots(10), Dots(6)), (placed.Bounds.Width, placed.Bounds.Height));
            using var bitmap = Render(doc);
            Assert.Equal(0, Coverage(bitmap, 0, 0, Dots(10), Dots(6)));
            // B10 schreibt RFID als ZPL; NFC kodiert erst B17
            if (tag is RfidTagItem)
            {
                Assert.Contains("^RFW,H,,,A^FD3000^FS", ToZpl(doc), StringComparison.Ordinal);
                continue;
            }
            var ex = Assert.Throws<ZplException>(() => ToZpl(doc));
            Assert.EndsWith("wird in dieser Version noch nicht gedruckt.", Assert.Single(ex.Errors).Message, StringComparison.Ordinal);
        }
    }
}
