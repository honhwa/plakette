// SPDX-License-Identifier: MIT
using Plakette.Core.Barcodes.Symbologies;
using Plakette.Core.Data;
using Plakette.Core.Model;
using Plakette.Core.Rendering;

namespace Plakette.Tests.Barcodes.B6;

/// <summary>Lage der Teile eines Barcodes (B6): Ruhezonen, Trägerbalken, Klarschrift, Zusatzcode, Anker (E4).</summary>
public sealed class BarcodeLayoutTests
{
    private static BarcodeLayout Layout(BarcodeItem item, string? content = null)
    {
        using var drawing = BarcodeDrawing.Create(item, content ?? item.Content, 203);
        Assert.Null(drawing.Error);
        return drawing.Layout!;
    }

    [Fact]
    public void Ruhezonen_vergroessern_das_Objekt_um_die_Module_der_Symbologie()
    {
        var item = new BarcodeItem { Symbology = Symbology.Ean13, Content = "590123412345", ModuleWidthDots = 2 };
        var without = Layout(item);
        item.QuietZones = true;
        var with = Layout(item);
        // EAN-13: links 11, rechts 7 Module; die führende Ziffer liegt in der linken Ruhezone
        Assert.Equal(11 * 2, with.BarsX);
        Assert.Equal(without.BarsWidth, with.BarsWidth);
        Assert.Equal(with.BarsX + with.BarsWidth + 7 * 2, with.Width);
        var qr = new BarcodeItem { Symbology = Symbology.QrCode, Content = "Q", ModuleWidthDots = 3, QuietZones = true };
        var qrLayout = Layout(qr);
        Assert.Equal(4 * 3, qrLayout.BarsX);
        Assert.Equal(qrLayout.BarsWidth + 2 * 4 * 3, qrLayout.Width);
    }

    [Fact]
    public void Traegerbalken_oben_unten_und_als_Rahmen()
    {
        var item = new BarcodeItem { Symbology = Symbology.Itf14, Content = "1234567890123", ModuleWidthDots = 2, BearerBar = BearerBar.Horizontal, BearerBarThickness = 3 };
        var horizontal = Layout(item);
        Assert.Equal(2, horizontal.BearerBars.Count);
        Assert.Equal(6, horizontal.BarsY);
        Assert.All(horizontal.BearerBars, b => Assert.Equal(6, b.Height));
        item.BearerBar = BearerBar.Frame;
        var frame = Layout(item);
        Assert.Equal(4, frame.BearerBars.Count);
        Assert.Equal(horizontal.Width + 12, frame.Width);
    }

    [Theory]
    [InlineData(Symbology.Itf14, "1234567890123", BearerBar.Frame)]
    [InlineData(Symbology.Itf14, "1234567890123", BearerBar.Horizontal)]
    [InlineData(Symbology.Itf16, "123456789012345", BearerBar.Frame)]
    public void ITF_mit_Traegerbalken_hat_immer_die_Ruhezone(Symbology symbology, string content, BearerBar bearer)
    {
        // ZPL-011 (GS1 General Specifications): 10 X Ruhezone innerhalb der Trägerbalken, sonst unlesbar
        var item = new BarcodeItem { Symbology = symbology, Content = content, ModuleWidthDots = 2, BearerBar = bearer, BearerBarThickness = 3 };
        var layout = Layout(item);
        int frame = bearer == BearerBar.Frame ? 6 : 0;
        Assert.Equal(frame + 10 * 2, layout.BarsX);
        Assert.Equal(layout.BarsX + layout.BarsWidth + 10 * 2 + frame, layout.Width);
        // Ohne Trägerbalken bleibt es bei der Einstellung (Standard: keine Ruhezone)
        item.BearerBar = BearerBar.None;
        Assert.Equal(0, Layout(item).BarsX);
    }

    [Fact]
    public void EAN_Klarschrift_in_Gruppen_mit_verlaengerten_Begrenzungsstrichen()
    {
        var item = new BarcodeItem { Symbology = Symbology.Ean13, Content = "590123412345", ModuleWidthDots = 2 };
        var layout = Layout(item);
        Assert.Equal(["5", "901234", "123457"], layout.Texts.Select(t => t.Text));
        // Linker, mittlerer und rechter Begrenzungsstrich je zwei Striche
        Assert.Equal(6, layout.Extras.Count);
        Assert.All(layout.Extras, e => Assert.Equal(layout.BarsY + layout.BarHeight, e.Y));
        item.QuietZoneMarkers = true;
        Assert.Contains(Layout(item).Texts, t => t.Text == ">");
        item.HumanReadable = HumanReadablePosition.Above;
        Assert.Single(Layout(item).Texts);
    }

    [Fact]
    public void Zusatzcode_rechts_mit_Ziffern_darueber()
    {
        var item = new BarcodeItem { Symbology = Symbology.Ean13Plus2, Content = "590123412345712", ModuleWidthDots = 2 };
        var layout = Layout(item);
        Assert.NotNull(layout.AddOnRuns);
        Assert.Equal(layout.BarsX + layout.BarsWidth + SymbolEncoder.AddOnGap * 2, layout.AddOnX);
        Assert.Contains(layout.Texts, t => t.Text == "12" && t.Area.X == layout.AddOnX);
        Assert.True(layout.AddOnY > layout.BarsY);
    }

    [Fact]
    public void Schwebende_Klarschrift_gehoert_nicht_zum_Objekt()
    {
        var item = new BarcodeItem { Content = "SCHWEBT", HumanReadable = HumanReadablePosition.FloatingAbove, ModuleWidthDots = 2, HeightMm = 10 };
        var layout = Layout(item);
        Assert.Equal(layout.BarHeight, layout.Height);
        var text = Assert.Single(layout.Texts);
        Assert.True(text.Outside);
        Assert.True(text.Area.Bottom <= 0);
    }

    [Fact]
    public void Leerraumkorrektur_und_Zeichenabstand_machen_breiter()
    {
        var item = new BarcodeItem { Symbology = Symbology.Code39, Content = "ABC", ModuleWidthDots = 2, Ratio = 3 };
        var plain = Layout(item);
        item.SpaceCorrectionDots = 1;
        var corrected = Layout(item);
        int spaces = plain.Runs.Length / 2;
        Assert.Equal(plain.BarsWidth + spaces, corrected.BarsWidth);
        item.SpaceCorrectionDots = 0;
        item.InterCharacterGap = 3;
        // *ABC* → vier Zwischenräume, je 2 Module breiter
        Assert.Equal(plain.BarsWidth + 4 * 2 * 2, Layout(item).BarsWidth);
    }

    [Theory]
    [InlineData(2, 2.5, 5, 2.5, 25)]
    [InlineData(3, 2.5, 7, 2.33, 24)]
    [InlineData(1, 2.0, 2, 2.0, 20)]
    [InlineData(1, 2.2, 2, 2.0, 20)]
    [InlineData(3, 2.2, 6, 2.0, 20)]
    [InlineData(2, 2.4, 4, 2.0, 20)]
    [InlineData(3, 2.55, 7, 2.33, 24)]
    [InlineData(3, 3.0, 9, 3.0, 30)]
    [InlineData(9, 2.2, 19, 2.11, 22)]
    public void Tatsaechliches_Verhaeltnis_auf_dem_Druckerraster(int module, double ratio, int wide, double actual, int zplTenths)
    {
        // ZPL-008: Verhältnis auf 0,1 gerundet, mal Modul, auf ganze Punkte abgeschnitten (wie der Drucker); ^BY bekommt
        // das kleinste Verhältnis, das dieselbe Breite ergibt – abgeschnitten und gerundet gleich
        Assert.Equal(wide, BarcodeLayout.WideDots(module, ratio));
        Assert.Equal(actual, BarcodeLayout.ActualRatio(module, ratio), 2);
        int tenths = BarcodeLayout.ZplRatioTenths(module, ratio);
        Assert.Equal(zplTenths, tenths);
        Assert.Equal(wide, tenths * module / 10);
    }

    [Fact]
    public void PDF417_Zeilenhoehe_als_Vielfaches_des_Moduls()
    {
        var item = new BarcodeItem { Symbology = Symbology.Pdf417, Content = "Zeilenhöhe", ModuleWidthDots = 2, Pdf417RowHeightFactor = 4 };
        var layout = Layout(item);
        Assert.Equal(8, layout.RowHeight);
        item.Pdf417RowHeightFactor = null;
        Assert.True(Layout(item).RowHeight >= 2);
    }

    [Fact]
    public void MaxiCode_hat_die_feste_Groesse_der_Norm()
    {
        var item = new BarcodeItem { Symbology = Symbology.MaxiCode, Content = "PLAKETTE" };
        var layout = Layout(item);
        Assert.Equal(Units.ToDots(BarcodeLayout.MaxiCodeWidthMm, 203), layout.Width);
        item.ModuleWidthDots = 7;
        Assert.Equal(layout.Width, Layout(item).Width);
    }

    [Theory]
    [InlineData(AnchorPoint.Center)]
    [InlineData(AnchorPoint.TopCenter)]
    [InlineData(AnchorPoint.BottomRight)]
    public void Wachsender_Barcode_bleibt_am_Ankerpunkt(AnchorPoint anchor)
    {
        // E4: Ein längerer Inhalt verbreitert den Barcode um den Ankerpunkt, er wandert nicht nach rechts
        var item = new BarcodeItem { Content = "12", X = 50, Y = 20, Anchor = anchor, ModuleWidthDots = 2 };
        var shortBounds = LabelLayout.Measure(item, "12", 203).Bounds;
        var longBounds = LabelLayout.Measure(item, "1234567890ABCDEF", 203).Bounds;
        Assert.True(longBounds.Width > shortBounds.Width);
        int x = Units.ToDots(50, 203);
        switch (anchor)
        {
            case AnchorPoint.BottomRight:
                Assert.Equal(x, shortBounds.Right);
                Assert.Equal(x, longBounds.Right);
                break;
            default:
                Assert.Equal(x, shortBounds.X + shortBounds.Width / 2);
                Assert.Equal(x, longBounds.X + longBounds.Width / 2);
                break;
        }
    }

    [Fact]
    public void Inhaltsmaske_wirkt_auf_den_kodierten_Inhalt()
    {
        var item = new BarcodeItem { Content = "AD951", Rules = new ContentRules { Mask = "**C - **/*/" }, ModuleWidthDots = 2 };
        using var drawing = BarcodeDrawing.Create(item, "AD951", 203);
        Assert.Equal("ADC - 95/1/", drawing.Content);
        Assert.Equal("ADC - 95/1/", SymbologyRoundTripTests.Read(item, 203, Rotation.R0));
        item.Rules = new ContentRules { Allowed = AllowedCharacters.Digits };
        Assert.NotNull(LabelLayout.Measure(item, "AD951", 203).Error);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void Spiegeln_aendert_die_Groesse_nicht(bool horizontal, bool vertical)
    {
        var item = new BarcodeItem { Content = "SPIEGEL", ModuleWidthDots = 2 };
        var plain = LabelLayout.Measure(item, item.Content, 203).Bounds;
        item.MirrorHorizontal = horizontal;
        item.MirrorVertical = vertical;
        var mirrored = LabelLayout.Measure(item, item.Content, 203);
        Assert.Null(mirrored.Error);
        Assert.Equal(plain, mirrored.Bounds);
    }

    [Fact]
    public void Eigene_Klarschrift_skaliert_mit_dem_Modul()
    {
        var item = new BarcodeItem { Content = "FONT", ModuleWidthDots = 2, HumanReadableFont = new BarcodeFont { HeightMm = 3 } };
        int two = Layout(item).TextHeight;
        item.ModuleWidthDots = 4;
        int four = Layout(item).TextHeight;
        Assert.InRange(four, 2 * two - 1, 2 * two + 1);
        item.HumanReadableAutoScale = false;
        Assert.Equal(two, Layout(item).TextHeight);
    }
}
