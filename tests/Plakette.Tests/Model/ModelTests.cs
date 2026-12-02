// SPDX-License-Identifier: MIT
using System.Text.Json;
using System.Text.RegularExpressions;
using Plakette.Core.Data;
using Plakette.Core.Model;

namespace Plakette.Tests.Model;

/// <summary>Einheiten (Spezifikation §3) und Datenmodell (§4).</summary>
public sealed class ModelTests
{
    // Ganze Punkte je mm des Druckkopfs (ZPL-009): 203 dpi = 8, 300 dpi = 12, 600 dpi = 24 Punkte je mm
    [Theory]
    [InlineData(25.4, 203, 203)]  // 203,2
    [InlineData(25.4, 300, 305)]  // 304,8
    [InlineData(100, 203, 800)]
    [InlineData(100, 300, 1200)]
    [InlineData(70, 300, 840)]
    [InlineData(100, 600, 2400)]
    [InlineData(10, 300, 120)]
    [InlineData(0.125, 203, 1)]
    [InlineData(0.06, 203, 0)]    // 0,48
    [InlineData(0, 600, 0)]
    [InlineData(-10, 203, -80)]
    public void Millimeter_in_Punkte(double mm, int dpi, int dots) => Assert.Equal(dots, Units.ToDots(mm, dpi));

    [Theory]
    [InlineData(152, 6.0)]
    [InlineData(203, 8.0)]
    [InlineData(300, 12.0)]
    [InlineData(406, 16.0)]
    [InlineData(600, 24.0)]
    [InlineData(96, 96 / 25.4)]
    [InlineData(72, 72 / 25.4)]
    public void Punkte_je_Millimeter_des_Druckkopfs(int dpi, double perMm) => Assert.Equal(perMm, Units.DotsPerMm(dpi), 12);

    [Fact]
    public void Halbe_Punkte_werden_von_null_weg_gerundet()
    {
        // Genau x,5 Punkte (in double exakt): Mittelwerte runden weg von null, nicht zur geraden Zahl
        Assert.Equal(3, Units.ToDots(0.25, 254));     // 2,5
        Assert.Equal(1, Units.ToDots(0.0635, 200));   // 0,5
        Assert.Equal(38, Units.ToDots(3.175, 300));   // 37,5
        Assert.Equal(-38, Units.ToDots(-3.175, 300)); // −37,5
    }

    [Fact]
    public void Punkte_in_Millimeter_und_Zoll()
    {
        Assert.Equal(25.375, Units.ToMm(203, 203), 10);
        Assert.Equal(100.0, Units.ToMm(1200, 300), 10);
        Assert.Equal(10.0, Units.ToMm(Units.ToDots(10, 600), 600), 1);
        Assert.Equal(4.0, Units.MmToInch(101.6), 10);
        Assert.Equal(152.4, Units.InchToMm(6), 10);
    }

    [Fact]
    public void Ungueltige_Aufloesung_wirft()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Units.ToDots(1, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => Units.ToMm(1, -203));
    }

    [Fact]
    public void Standardwerte_wie_im_Vertrag()
    {
        var document = new LabelDocument();
        Assert.Equal(2, document.FormatVersion);
        var label = Assert.Single(document.Labels);
        var page = Assert.Single(label.Pages);
        Assert.Equal(("label-1", "page-1", PageRole.Body, PageSide.Front), (label.Id, page.Id, page.Role, page.Side));
        Assert.Same(page.Items, document.Items);
        Assert.Empty(page.Layers);
        Assert.Empty(document.Forms);
        Assert.Equal(100, document.Setup.WidthMm);
        Assert.Equal(50, document.Setup.HeightMm);
        Assert.Equal(203, document.Setup.Dpi);
        Assert.Equal(MediaType.Gap, document.Setup.Media);
        Assert.Null(document.Setup.Darkness);
        Assert.Null(document.Setup.SpeedIps);
        Assert.Empty(document.Items);
        Assert.Empty(document.Variables);

        var text = new TextItem();
        Assert.Equal("Text", text.Content);
        Assert.Equal(TextFont.Printer, text.Font);
        Assert.Equal(4.0, text.FontHeightMm);
        Assert.Null(text.FontWidthMm);
        Assert.Null(text.FontFamily);
        Assert.Null(text.BoxWidthMm);
        Assert.Equal(1, text.MaxLines);
        Assert.Equal(TextAlign.Left, text.Alignment);

        var barcode = new BarcodeItem();
        Assert.Equal(Symbology.Code128, barcode.Symbology);
        Assert.Equal("12345678", barcode.Content);
        Assert.Equal(2, barcode.ModuleWidthDots);
        Assert.Equal(15, barcode.HeightMm);
        Assert.Equal(HumanReadablePosition.Below, barcode.HumanReadable);
        Assert.False(barcode.CheckDigit);
        Assert.Equal(3.0, barcode.Ratio);
        Assert.Equal(QrErrorCorrection.M, barcode.QrErrorCorrection);

        Assert.Equal((30, 0.5), (new LineItem().LengthMm, new LineItem().ThicknessMm));
        var rectangle = new RectangleItem();
        Assert.Equal((30, 20, 0.5, false, 0), (rectangle.WidthMm, rectangle.HeightMm, rectangle.ThicknessMm, rectangle.Filled, rectangle.Rounding));
        var ellipse = new EllipseItem();
        Assert.Equal((20, 20, 0.5, false), (ellipse.WidthMm, ellipse.HeightMm, ellipse.ThicknessMm, ellipse.Filled));
        var image = new ImageItem();
        Assert.Equal((30, 30, 128, true), (image.WidthMm, image.HeightMm, image.Threshold, image.Dither));

        var prompt = new PromptVariable();
        Assert.Equal(AllowedCharacters.Any, prompt.Allowed);
        Assert.Null(prompt.MaxLength);
        var counter = new CounterVariable();
        Assert.Equal((1L, 1L, 1, 0, false), (counter.Start, counter.Step, counter.RepeatEach, counter.Digits, counter.PromptForStart));
        var date = new DateTimeVariable();
        Assert.Equal(("dd.MM.yyyy", 0), (date.Format, date.OffsetDays));
    }

    [Fact]
    public void Neue_Kennung_hat_acht_Hex_Zeichen_und_ist_zufaellig()
    {
        var ids = Enumerable.Range(0, 200).Select(_ => LabelItem.NewId()).ToList();
        Assert.All(ids, id => Assert.Matches(new Regex("^[0-9a-f]{8}$"), id));
        Assert.True(ids.Distinct().Count() > 195);
        Assert.Matches(new Regex("^[0-9a-f]{8}$"), new TextItem().Id);
    }

    [Fact]
    public void Kopie_ist_tief_und_hat_eine_neue_Kennung()
    {
        using var extra = JsonDocument.Parse("""{ "zukunft": 1 }""");
        var original = new TextItem
        {
            Name = "Text 1", X = 1.5, Y = 2.5, Rotation = Rotation.R270, Locked = true, Inverted = true, Content = "a{b}",
            Font = TextFont.Graphic, FontWidthMm = 3, BoxWidthMm = 40, MaxLines = 3, Alignment = TextAlign.Justify,
            Extra = new() { ["zukunft"] = extra.RootElement.GetProperty("zukunft").Clone() },
        };

        var copy = (TextItem)original.Clone();

        Assert.NotEqual(original.Id, copy.Id);
        Assert.Equal(8, copy.Id.Length);
        Assert.Equal((original.Name, original.X, original.Y, original.Rotation, original.Locked, original.Inverted, original.Content),
            (copy.Name, copy.X, copy.Y, copy.Rotation, copy.Locked, copy.Inverted, copy.Content));
        Assert.Equal((original.Font, original.FontWidthMm, original.BoxWidthMm, original.MaxLines, original.Alignment),
            (copy.Font, copy.FontWidthMm, copy.BoxWidthMm, copy.MaxLines, copy.Alignment));
        Assert.NotSame(original.Extra, copy.Extra);
        Assert.Equal(1, copy.Extra!["zukunft"].GetInt32());

        copy.Content = "geändert";
        Assert.Equal("a{b}", original.Content);
    }

    [Fact]
    public void Jeder_Objekttyp_kopiert_sich_als_eigener_Typ()
    {
        LabelItem[] items = [new TextItem(), new BarcodeItem(), new LineItem(), new RectangleItem(), new EllipseItem(), new ImageItem()];
        foreach (var item in items)
        {
            var copy = item.Clone();
            Assert.IsType(item.GetType(), copy);
            Assert.NotEqual(item.Id, copy.Id);
        }
    }

    [Theory]
    [InlineData("Artikel", true)]
    [InlineData("_intern", true)]
    [InlineData("Größe2", true)]
    [InlineData("名称", true)]
    [InlineData("a_1", true)]
    [InlineData("1a", false)]
    [InlineData("", false)]
    [InlineData("mit Leer", false)]
    [InlineData("a-b", false)]
    [InlineData("a{b", false)]
    [InlineData("a\n", false)]
    public void Variablennamen(string name, bool valid) => Assert.Equal(valid, Variable.IsValidName(name));

    [Fact]
    public void Variablenname_hoechstens_fuenfzig_Zeichen()
    {
        Assert.True(Variable.IsValidName(new string('a', 50)));
        Assert.False(Variable.IsValidName(new string('a', 51)));
        Assert.False(Variable.IsValidName(null));
    }
}
