// SPDX-License-Identifier: MIT
using Plakette.Core.Export;
using Plakette.Core.Extensibility;
using Plakette.Core.Model;
using SkiaSharp;

namespace Plakette.Tests.Export;

/// <summary>Einstellungen der Exporter und Bogenlayout (B13).</summary>
public sealed class ExportSettingsTests
{
    private static ExportSettings Parse(params (string Key, string Value)[] values) =>
        ExportSettings.Parse(values.ToDictionary(v => v.Key, v => v.Value));

    [Fact]
    public void Standard_ist_Vektor_ohne_Farben_wie_das_Etikett()
    {
        var settings = ExportSettings.Parse(null);
        Assert.Equal(ExportMode.Vector, settings.Mode);
        Assert.Equal(ExportSheetKind.Label, settings.Sheet);
        Assert.False(settings.HasColors);
    }

    [Fact]
    public void Werte_deutsch_und_englisch_und_Gross_Kleinschreibung_egal()
    {
        var settings = Parse(("MODE", "gedruckt"), ("foreground", "#000080"), ("background", "#80FFFFFF"), ("sheet", "a4"), ("orientation", "quer"),
            ("columns", "3"), ("rows", "8"), ("marginLeft", "4.5"), ("gapY", "0"), ("outline", "ja"), ("proof", ""), ("pdfa", "false"), ("title", "T"));
        Assert.Equal(ExportMode.Printed, settings.Mode);
        Assert.Equal(new SKColor(0, 0, 0x80), settings.Foreground);
        // Durchsichtigkeit mit Weiß verrechnet
        Assert.Equal(new SKColor(0xFF, 0xFF, 0xFF), settings.Background);
        Assert.Equal(ExportSheetKind.Custom, settings.Sheet);
        Assert.Equal((210.0, 297.0), settings.SheetSize);
        Assert.True(settings.Landscape);
        Assert.Equal(3, settings.Columns);
        Assert.Equal(8, settings.Rows);
        Assert.Equal(4.5, settings.MarginLeft);
        Assert.Equal(0, settings.GapY);
        Assert.True(settings.Outline);
        Assert.True(settings.Proof);
        Assert.False(settings.PdfA);
        Assert.Equal("T", settings.Title);
        Assert.Equal((100.0, 150.0), Parse(("sheet", "100x150")).SheetSize);
        Assert.Equal(ExportSheetKind.Single, Parse(("sheet", "einzeln")).Sheet);
        Assert.Equal("#00FF7F", ExportSettings.ColorText(new SKColor(0, 255, 127)));
    }

    [Theory]
    [InlineData("mode", "bunt", "bunt")]
    [InlineData("foreground", "rot", "rot")]
    [InlineData("sheet", "A9", "A9")]
    [InlineData("sheet", "0x10", "0x10")]
    [InlineData("columns", "0", "0")]
    [InlineData("columns", "101", "101")]
    [InlineData("marginTop", "-1", "-1")]
    [InlineData("outline", "vielleicht", "vielleicht")]
    [InlineData("orientation", "schräg", "schräg")]
    [InlineData("farbe", "#000000", "farbe")]
    public void Ungueltige_Werte_und_unbekannte_Schluessel_sind_Fehler(string key, string value, string inMessage)
    {
        var ex = Assert.Throws<LabelExportException>(() => Parse((key, value)));
        Assert.Contains(inMessage, ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Ungenutzte_Schluessel_ergeben_Hinweise()
    {
        var hints = ExportSettings.Unused(new Dictionary<string, string> { ["sheet"] = "a4", ["mode"] = "vector" }, [ExportKeys.Mode], "PNG");
        Assert.Single(hints);
        Assert.Contains("sheet", hints[0], StringComparison.Ordinal);
        Assert.Contains("PNG", hints[0], StringComparison.Ordinal);
    }

    [Fact]
    public void Bogen_berechnet_so_viele_Felder_wie_passen_in_Fuellreihenfolge()
    {
        var setup = new LabelSetup { WidthMm = 50, HeightMm = 30 };
        var sheet = ExportSheet.For(setup, 50, 30, Parse(("sheet", "A4"), ("marginLeft", "10"), ("marginTop", "10"), ("gapX", "5"), ("gapY", "2")));
        Assert.Equal(210, sheet.PageWidthMm);
        Assert.Equal(297, sheet.PageHeightMm);
        Assert.Equal(3 * 9, sheet.PerPage);
        Assert.Equal((10.0, 10.0), sheet.Cells[0]);
        Assert.Equal((65.0, 10.0), sheet.Cells[1]);
        Assert.Equal((10.0, 42.0), sheet.Cells[3]);

        // Querformat, feste Spalten/Zeilen
        var landscape = ExportSheet.For(setup, 50, 30, Parse(("sheet", "A4"), ("orientation", "landscape"), ("columns", "2"), ("rows", "2")));
        Assert.Equal(297, landscape.PageWidthMm);
        Assert.Equal(4, landscape.PerPage);
    }

    [Fact]
    public void Bogen_aus_der_Einrichtung_mit_Reihenfolge_und_Startecke()
    {
        var setup = new LabelSetup
        {
            WidthMm = 40, HeightMm = 20,
            Paper = new PaperSettings { Kind = PaperKind.Sheet, WidthMm = 100, HeightMm = 50 },
            Layout = new PageLayoutSettings { Columns = 2, Rows = 2, HorizontalGapMm = 10, VerticalGapMm = 10, Order = LayoutOrder.Vertical, StartCorner = LayoutCorner.BottomRight },
        };
        var sheet = ExportSheet.For(setup, 40, 20, ExportSettings.Parse(null));
        Assert.Equal(100, sheet.PageWidthMm);
        Assert.Equal([(50.0, 30.0), (50.0, 0.0), (0.0, 30.0), (0.0, 0.0)], sheet.Cells);

        // Rolle mehrbahnig: Seite so breit wie die Bahnen
        var roll = new LabelSetup { WidthMm = 30, HeightMm = 20, Layout = new PageLayoutSettings { Columns = 3, HorizontalGapMm = 2 } };
        var lanes = ExportSheet.For(roll, 30, 20, ExportSettings.Parse(null));
        Assert.Equal(94, lanes.PageWidthMm, 6);
        Assert.Equal(20, lanes.PageHeightMm);
        Assert.Equal(3, lanes.PerPage);

        // Ohne Layout: eine Seite je Etikett; Proof macht die Seite höher
        var single = ExportSheet.For(new LabelSetup { WidthMm = 30, HeightMm = 20 }, 30, 20, Parse(("proof", "true")));
        Assert.Equal(20 + ExportSheet.ProofCaptionMm, single.PageHeightMm);
    }

    [Fact]
    public void Etikett_passt_nicht_auf_den_Bogen()
    {
        var setup = new LabelSetup { WidthMm = 250, HeightMm = 30 };
        var ex = Assert.Throws<LabelExportException>(() => ExportSheet.For(setup, 250, 30, Parse(("sheet", "A4"))));
        Assert.Contains("250", ex.Message, StringComparison.Ordinal);
        Assert.Throws<LabelExportException>(() => ExportSheet.For(new LabelSetup { WidthMm = 50, HeightMm = 30 }, 50, 30, Parse(("sheet", "A4"), ("columns", "5"))));
    }
}
