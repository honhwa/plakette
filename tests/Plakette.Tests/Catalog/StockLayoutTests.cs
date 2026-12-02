// SPDX-License-Identifier: MIT
using System.Globalization;
using Plakette.Core.Catalog;
using Plakette.Core.Format;
using Plakette.Core.Model;
using Plakette.Core.Settings;

namespace Plakette.Tests.Catalog;

/// <summary>B11: Vorlage übernehmen, vergleichen, aus dem Etikett bilden; Layout je Richtung; Papierformate; Einheiten.</summary>
public sealed class StockLayoutTests
{
    private static LabelStock Sheet() => StockCatalog.BuiltIn.First(s => s.Id == "plakette.a4.3x8");

    [Fact]
    public void Vorlage_uebernehmen_setzt_Masse_Layout_Papier_und_merkt_Kennung_und_Namen()
    {
        var label = new LabelDefinition();
        label.Setup.WidthMm = 33;
        StockLayout.Apply(label, Sheet());
        var setup = label.Setup;
        Assert.Equal((70.0, 37.0), (setup.WidthMm, setup.HeightMm));
        Assert.Equal((3, 8, 0.0, 0.5), (setup.Layout.Columns, setup.Layout.Rows, setup.Layout.MarginLeftMm, setup.Layout.MarginTopMm));
        Assert.Equal((PaperKind.Sheet, "A4", 210.0, 297.0), (setup.Paper.Kind, setup.Paper.FormatName, setup.Paper.WidthMm!.Value, setup.Paper.HeightMm!.Value));
        Assert.Equal("plakette.a4.3x8", label.StockId);
        Assert.Equal("70 × 37 mm · 3 × 8", label.StockName);
        Assert.True(StockLayout.Matches(setup, Sheet()));

        // Laborvorlage empfiehlt 300 dpi: nur mit takeDpi
        var tube = StockCatalog.BuiltIn.First(s => s.Id == "plakette.lab.tube.25x10");
        StockLayout.Apply(label, tube);
        Assert.Equal(203, label.Setup.Dpi);
        StockLayout.Apply(label, tube, takeDpi: true);
        Assert.Equal(300, label.Setup.Dpi);
        Assert.Equal(PaperKind.Roll, label.Setup.Paper.Kind);
        Assert.Null(label.Setup.Paper.WidthMm);
    }

    [Fact]
    public void Abweichende_Masse_werden_erkannt()
    {
        var label = new LabelDefinition();
        StockLayout.Apply(label, Sheet());
        label.Setup.WidthMm = 71;
        label.Setup.Layout.Columns = 2;
        Assert.Equal(["widthMm", "layout.columns"], StockLayout.Differences(label.Setup, Sheet()));
        Assert.False(StockLayout.Matches(label.Setup, Sheet()));
        label.Setup.WidthMm = 70.005;
        label.Setup.Layout.Columns = 3;
        Assert.True(StockLayout.Matches(label.Setup, Sheet()));
    }

    [Fact]
    public void Eintrag_aus_dem_Etikett_und_aktualisieren()
    {
        var label = new LabelDefinition();
        label.Setup.WidthMm = 80;
        label.Setup.HeightMm = 40;
        label.Setup.Dpi = 300;
        label.Setup.Media = MediaType.BlackMark;
        label.Setup.DisplayUnit = DisplayUnit.Inch;
        label.Setup.Layout.Columns = 2;
        label.Setup.Layout.HorizontalGapMm = 3;
        label.Setup.Layout.CornerRadiusXMm = 2;
        var stock = StockLayout.FromLabel(label, "x", "Eigen", "Lager");
        Assert.Equal((80.0, 40.0, 300, MediaType.BlackMark, DisplayUnit.Inch, 2, 3.0, 2.0), (stock.WidthMm, stock.HeightMm, stock.Dpi!.Value, stock.Media, stock.Unit, stock.Columns, stock.HorizontalGapMm, stock.CornerRadiusXMm));
        Assert.True(StockLayout.Matches(label.Setup, stock));
        label.Setup.HeightMm = 45;
        StockLayout.Update(stock, label);
        Assert.Equal(45, stock.HeightMm);
    }

    [Fact]
    public void Layout_je_Richtung_mit_berechneten_Raendern_beim_Blatt()
    {
        var label = new LabelDefinition();
        StockLayout.Apply(label, Sheet());
        var (h, v) = StockLayout.Describe(label.Setup);
        Assert.Equal(new AxisLayout(0, 70, 3, 0, 0, 210), h);
        Assert.Equal(new AxisLayout(0.5, 37, 8, 0, 0.5, 297), v with { LastMarginMm = Math.Round(v.LastMarginMm, 6), TotalMm = Math.Round(v.TotalMm, 6) });
        label.Setup.Layout.Columns = 4;
        Assert.False(StockLayout.FitsPaper(label.Setup));
        Assert.Equal(-70, StockLayout.ComputedMargins(label.Setup).Right, 6);
        // Querformat dreht das Blatt
        label.Setup.Paper.Orientation = PaperOrientation.Landscape;
        Assert.Equal((297.0, 210.0), StockLayout.PaperSize(label.Setup));
        // Rolle: gespeicherte Ränder
        var roll = new LabelDefinition();
        roll.Setup.Layout.MarginRightMm = 1.5;
        Assert.Equal(1.5, StockLayout.ComputedMargins(roll.Setup).Right);
        Assert.Null(StockLayout.PaperSize(roll.Setup));
        Assert.True(StockLayout.FitsPaper(roll.Setup));
    }

    [Fact]
    public void Papierformate_nach_Norm_mit_benutzerdefiniertem_Format()
    {
        Assert.Equal(41, PaperFormats.All.Count);
        Assert.Equal(PaperFormats.All.Count, PaperFormats.All.Select(f => f.Name).Distinct().Count());
        Assert.Equal(new PaperFormat("A4", 210, 297), PaperFormats.Find("a4"));
        Assert.Equal("Letter", PaperFormats.Match(279.4, 215.9)!.Name);
        Assert.Equal("German Legal Fanfold", PaperFormats.All[^1].Name);
        Assert.Null(PaperFormats.Match(123, 45));
        Assert.Null(PaperFormats.Find(null));
    }

    [Theory]
    [InlineData(DisplayUnit.Millimeter, 203, 25.4, "25,4")]
    [InlineData(DisplayUnit.Centimeter, 203, 2.54, "2,54")]
    [InlineData(DisplayUnit.Inch, 203, 1, "1")]
    // Punkte des Druckkopfs: 8 bzw. 24 je mm (ZPL-009)
    [InlineData(DisplayUnit.Dots, 203, 203.2, "203,2")]
    [InlineData(DisplayUnit.Dots, 600, 609.6, "609,6")]
    [InlineData(DisplayUnit.Pixel, 203, 96, "96")]
    [InlineData(DisplayUnit.Point, 203, 72, "72")]
    [InlineData(DisplayUnit.Mil, 203, 1000, "1000")]
    public void Anzeigeeinheiten_rechnen_einen_Zoll_um(DisplayUnit unit, int dpi, double value, string text)
    {
        Assert.Equal(value, DisplayUnits.FromMm(25.4, unit, dpi), 9);
        Assert.Equal(25.4, DisplayUnits.ToMm(value, unit, dpi), 9);
        Assert.Equal(text, DisplayUnits.Format(25.4, unit, dpi, CultureInfo.GetCultureInfo("de-DE")));
        Assert.Equal(unit, DisplayUnits.FromSetting(DisplayUnits.ToSetting(unit)));
    }

    [Fact]
    public void Anzeigeeinheit_des_Etiketts_vor_der_Einstellung()
    {
        Assert.Equal(DisplayUnit.Inch, DisplayUnits.Effective(new LabelSetup(), MeasureUnit.Inch));
        Assert.Equal(DisplayUnit.Mil, DisplayUnits.Effective(new LabelSetup { DisplayUnit = DisplayUnit.Mil }, MeasureUnit.Inch));
        Assert.Equal("Punkte", DisplayUnits.Symbol(DisplayUnit.Dots));
        Assert.Equal("Druckerpunkte", DisplayUnits.DisplayName(DisplayUnit.Dots));
        Assert.Equal(7, DisplayUnits.All.Count);
    }

    [Fact]
    public void Neue_Anzeigeeinheiten_und_Name_der_Vorlage_im_Dateiformat()
    {
        var document = new LabelDocument();
        document.PrimaryLabel.StockId = "plakette.a4.3x8";
        document.PrimaryLabel.StockName = "70 × 37 mm · 3 × 8";
        document.Setup.DisplayUnit = DisplayUnit.Mil;
        var json = LabelFile.Serialize(document);
        Assert.Contains("\"stockName\": \"70 × 37 mm · 3 × 8\"", json, StringComparison.Ordinal);
        Assert.Contains("\"displayUnit\": \"mil\"", json, StringComparison.Ordinal);
        var back = LabelFile.Deserialize(json);
        Assert.Equal("70 × 37 mm · 3 × 8", back.PrimaryLabel.StockName);
        Assert.Equal(DisplayUnit.Mil, back.Setup.DisplayUnit);
        foreach (var unit in new[] { "pixel", "point", "mil" })
            Assert.Contains(unit, LabelFile.Serialize(new LabelDocument { Setup = new LabelSetup { DisplayUnit = Enum.Parse<DisplayUnit>(unit, true) } }), StringComparison.Ordinal);
        // Leerer Name wird beim Normalisieren null (und nicht gespeichert)
        document.PrimaryLabel.StockName = "  ";
        Assert.DoesNotContain("stockName", LabelFile.Serialize(LabelValidator.Normalize(document)), StringComparison.Ordinal);
    }

    [Fact]
    public void Pruefregeln_Eckenradius_und_Blatt_zu_klein()
    {
        var document = new LabelDocument();
        document.Setup.WidthMm = 20;
        document.Setup.Layout.CornerRadiusXMm = 11;
        Assert.Contains(LabelValidator.Validate(document), i => i.Code == "label.layout.cornerRadius" && i.Severity == IssueSeverity.Warning);
        document.Setup.Layout.CornerRadiusXMm = 10;
        Assert.DoesNotContain(LabelValidator.Validate(document), i => i.Code == "label.layout.cornerRadius");

        document.Setup.Paper = new PaperSettings { Kind = PaperKind.Sheet, WidthMm = 50, HeightMm = 50 };
        document.Setup.Layout.Columns = 3;
        var issue = Assert.Single(LabelValidator.Validate(document), i => i.Code == "label.paper.tooSmall");
        Assert.Equal("Etikett: 3 × 1 Etiketten passen nicht auf das Blatt (50 × 50 mm).", issue.Message);
    }
}
