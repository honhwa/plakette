// SPDX-License-Identifier: MIT
using System.Text;
using Plakette.Core.Catalog;
using Plakette.Core.Data;
using Plakette.Core.Data.Databases;
using Plakette.Core.Format;
using Plakette.Core.Model;
using Plakette.Core.Printing;
using Plakette.Tests.TestSupport;

namespace Plakette.Tests.Catalog;

/// <summary>B11: Etikett-Prüfung (E9) – jeder Fall der Liste wird gefunden; wo es geht, behebt „Beheben“ ihn.</summary>
public sealed class LabelCheckTests
{
    private static readonly IClock Clock = new FixedClock(new DateTimeOffset(2026, 11, 28, 8, 0, 0, TimeSpan.Zero));

    private static LabelDocument Doc(params LabelItem[] items)
    {
        var document = new LabelDocument { Setup = { WidthMm = 100, HeightMm = 50 } };
        document.Items.AddRange(items);
        return LabelValidator.Normalize(document);
    }

    private static IReadOnlyList<LabelCheckIssue> Run(LabelDocument document, LabelCheckOptions? options = null) =>
        LabelCheck.Run(document, options ?? new LabelCheckOptions { Clock = Clock });

    private static LabelCheckIssue One(LabelDocument document, string code, LabelCheckOptions? options = null) =>
        Assert.Single(Run(document, options), i => i.Code == code);

    private static BarcodeItem Barcode(string id, double x, double y, string content = "12345678") =>
        new() { Id = id, Name = id, X = x, Y = y, Content = content, HeightMm = 10, HumanReadable = HumanReadablePosition.None };

    [Fact]
    public void Sauberes_Etikett_hat_keine_Befunde()
    {
        var document = Doc(new TextItem { Id = "t", X = 5, Y = 5, Content = "Hallo" }, Barcode("b", 20, 20));
        Assert.Empty(Run(document));
    }

    [Fact]
    public void Schrift_zu_klein_fuer_die_Aufloesung_mit_Behebung()
    {
        var document = Doc(new TextItem { Id = "t", Name = "Klein", X = 5, Y = 5, Content = "Hallo", FontHeightMm = 1 });
        var issue = One(document, "check.font.tooSmall");
        Assert.Equal(IssueSeverity.Warning, issue.Severity);
        Assert.Equal("t", issue.ItemId);
        Assert.Equal("Objekt „Klein“: Schrifthöhe 1 mm sind bei 203 dpi nur 8 Punkte – zu klein zum Lesen; lesbar ab 12 Punkten (1,5 mm).", issue.Message);
        Assert.True(LabelCheck.Apply(document, issue));
        Assert.Equal(1.5, ((TextItem)document.Items[0]).FontHeightMm);
        Assert.DoesNotContain(Run(document), i => i.Code == "check.font.tooSmall");
        // Bei 600 dpi sind 1 mm 24 Punkte – lesbar
        document.Setup.Dpi = 600;
        ((TextItem)document.Items[0]).FontHeightMm = 1;
        Assert.DoesNotContain(Run(document), i => i.Code == "check.font.tooSmall");
    }

    [Fact]
    public void Modul_unter_einem_Viertelmillimeter_mit_Behebung()
    {
        var document = Doc(Barcode("b", 20, 20));
        document.Setup.Dpi = 600;
        var issue = One(document, "check.barcode.module");
        Assert.Contains("0,08 mm (2 Punkte bei 600 dpi)", issue.Message, StringComparison.Ordinal);
        Assert.Equal("Modulbreite auf 6 Punkte (0,25 mm) setzen", issue.FixText);
        Assert.True(LabelCheck.Apply(document, issue));
        Assert.Equal(6, ((BarcodeItem)document.Items[0]).ModuleWidthDots);
        Assert.DoesNotContain(Run(document), i => i.Code == "check.barcode.module");
    }

    [Fact]
    public void Ruhezone_am_Rand_wird_gefunden_und_durch_Verschieben_behoben()
    {
        var document = Doc(Barcode("b", 0, 20));
        var issue = One(document, "check.barcode.quietZone");
        Assert.Contains("Ruhezone", issue.Message, StringComparison.Ordinal);
        Assert.True(issue.CanFix);
        Assert.True(LabelCheck.Apply(document, issue));
        // Code 128: 10 Module Ruhezone links, Modul 2 Punkte → 20 Punkte = 2,5 mm
        Assert.Equal(2.5, document.Items[0].X, 3);
        Assert.DoesNotContain(Run(document), i => i.Code == "check.barcode.quietZone");
    }

    [Fact]
    public void Objekt_in_der_Ruhezone_und_gedrehter_Barcode()
    {
        var document = Doc(Barcode("b", 20, 20), new TextItem { Id = "t", Name = "Nah", X = 18.5, Y = 22, Content = "x", FontHeightMm = 3 });
        var issue = One(document, "check.barcode.quietZone");
        Assert.Contains("Objekt „Nah“ liegt in der Ruhezone", issue.Message, StringComparison.Ordinal);
        Assert.False(issue.CanFix);
        // Mit eingeschlossener Ruhezone reicht der Abstand im Objekt
        var inside = Doc(Barcode("q", 0, 20));
        ((BarcodeItem)inside.Items[0]).QuietZones = true;
        Assert.DoesNotContain(Run(inside), i => i.Code == "check.barcode.quietZone");
    }

    [Fact]
    public void Ausserhalb_des_Druckbereichs_teilweise_und_ganz()
    {
        var document = Doc(new RectangleItem { Id = "r", Name = "Kasten", X = 90, Y = 10, WidthMm = 20, HeightMm = 10 });
        var part = One(document, "check.item.outside");
        Assert.Equal(IssueSeverity.Warning, part.Severity);
        Assert.Equal("Objekt „Kasten“ ragt über den Druckbereich hinaus und wird abgeschnitten.", part.Message);
        Assert.True(LabelCheck.Apply(document, part));
        Assert.InRange(document.Items[0].X, 79.9, 80.1);
        Assert.Empty(Run(document));

        var away = Doc(new RectangleItem { Id = "r", Name = "Weg", X = 150, Y = 10, WidthMm = 20, HeightMm = 10 });
        var all = One(away, "check.item.outside");
        Assert.Equal(IssueSeverity.Error, all.Severity);
        Assert.Contains("wird nicht gedruckt", all.Message, StringComparison.Ordinal);
        // Relativ positioniert: nicht automatisch verschieben
        away.Items[0].RelativeX = new HorizontalPlacement { OffsetMm = 150 };
        Assert.False(One(away, "check.item.outside").CanFix);
    }

    [Fact]
    public void Barcodes_ueberdecken_sich()
    {
        var document = Doc(Barcode("a", 20, 20), Barcode("b", 25, 22));
        var issue = Assert.Single(Run(document), i => i.Code == "check.barcode.overlap");
        Assert.Equal("Barcode „b“ überdeckt Barcode „a“.", issue.Message);
        Assert.Equal("b", issue.ItemId);
    }

    [Fact]
    public void Kontrast_invertierter_Barcode_mit_Behebung()
    {
        var barcode = Barcode("b", 20, 20);
        barcode.Inverted = true;
        var document = Doc(barcode);
        var issue = One(document, "check.contrast.inverted");
        Assert.Equal("Normal drucken", issue.FixText);
        Assert.True(LabelCheck.Apply(document, issue));
        Assert.False(document.Items[0].Inverted);
    }

    [Fact]
    public void Kontrast_Inverse_darueber_und_dunkle_Flaeche_darunter()
    {
        var over = Doc(Barcode("b", 20, 20), new InverseItem { Id = "i", Name = "Balken", X = 15, Y = 15, WidthMm = 60, HeightMm = 20 });
        Assert.Equal("Barcode „b“: „Balken“ liegt darüber und invertiert ihn.", One(over, "check.contrast.inverse").Message);

        var under = Doc(new RectangleItem { Id = "r", Name = "Fläche", X = 15, Y = 15, WidthMm = 60, HeightMm = 20, FillStyle = FillStyle.Solid }, Barcode("b", 20, 20));
        Assert.Equal("Barcode „b“ liegt auf der dunklen Fläche „Fläche“ – kein Kontrast.", One(under, "check.contrast.dark").Message);
    }

    [Fact]
    public void Zu_helle_Farbe_wird_weiss_gedruckt_mit_Behebung()
    {
        var document = Doc(new LineItem { Id = "l", Name = "Hell", X = 5, Y = 5, LengthMm = 20, Color = "#FFEEEEEE" });
        var issue = One(document, "check.contrast.lightColor");
        Assert.Equal("Objekt „Hell“: Die Farbe #FFEEEEEE wird weiß gedruckt und bleibt auf weißem Material unsichtbar.", issue.Message);
        Assert.True(LabelCheck.Apply(document, issue));
        Assert.Null(document.Items[0].Color);
        Assert.DoesNotContain(Run(document), i => i.Code == "check.contrast.lightColor");
    }

    [Fact]
    public void Abweichung_von_der_Vorlage_und_Aufloesung_des_Druckers_mit_Behebung()
    {
        var document = Doc(new TextItem { Id = "t", X = 5, Y = 5, Content = "x" });
        StockLayout.Apply(document.PrimaryLabel, StockCatalog.BuiltIn.First(s => s.Id == "plakette.roll.100x50"));
        document.Setup.WidthMm = 90;
        document.Setup.Printer = new PrinterBinding { PrinterId = "p", PrinterName = "Lager" };
        var options = new LabelCheckOptions { Clock = Clock, Catalog = StockCatalog.BuiltInOnly(), Printers = [new PrinterDefinition("p", "Lager", PrinterKind.Network, "1.2.3.4", 300)] };
        var issues = Run(document, options);
        var stock = Assert.Single(issues, i => i.Code == "check.stock.mismatch");
        Assert.Equal("Die Maße des Etiketts passen nicht mehr zur Etikettenvorlage „100 × 50 mm“.", stock.Message);
        var dpi = Assert.Single(issues, i => i.Code == "check.printer.dpi");
        Assert.Equal("Das Etikett hat 203 dpi, der Drucker „Lager“ druckt mit 300 dpi.", dpi.Message);
        Assert.Equal(2, LabelCheck.ApplyAll(document, issues));
        Assert.Equal((100.0, 300), (document.Setup.WidthMm, document.Setup.Dpi));
        Assert.Empty(Run(document, options));
    }

    [Fact]
    public void Ungueltiger_Inhalt_fuer_einzelne_Datensaetze()
    {
        using var temp = new TempFolder();
        File.WriteAllText(temp.File("artikel.csv"), "Nr;Name\n4006381333931;Gut\n12;Kurz\n4006381333932;Prüfziffer\n4006381333931;Gut\n", new UTF8Encoding(false));
        var document = Doc(new BarcodeItem { Id = "b", Name = "EAN", Symbology = Symbology.Ean13, Content = "{Artikel.Nr}", X = 10, Y = 10, HeightMm = 15 });
        document.PrimaryLabel.Databases =
        [
            new DatabaseSource
            {
                Name = "Artikel", Kind = DatabaseKind.Csv, Connection = new DatabaseConnection { FilePath = "artikel.csv" },
                TextFile = new TextFileSettings { Delimiter = ";" },
                Tables = [new DatabaseTable { Fields = [new DatabaseField { Name = "Nr" }, new DatabaseField { Name = "Name" }] }],
            },
        ];
        var job = DatabaseJob.Load(document, new DatabaseContext { LabelFolder = temp.Path }, new Dictionary<string, string>(), new Dictionary<string, long>(), Clock, null, CancellationToken.None);
        Assert.Empty(job.Errors);
        var options = new LabelCheckOptions { Clock = Clock, Context = new DataContext { Databases = job } };
        var issue = One(document, "check.records.invalid", options);
        Assert.Equal(IssueSeverity.Error, issue.Severity);
        Assert.StartsWith("Objekt „EAN“: ungültig für 2 von 4 Datensätzen (zuerst Datensatz 2:", issue.Message, StringComparison.Ordinal);
        Assert.Equal("b", issue.ItemId);
        // Ohne Datensätze wird nur der erste geprüft (gültig)
        Assert.DoesNotContain(Run(document, new LabelCheckOptions { Clock = Clock, Context = new DataContext { Databases = job }, CheckRecords = false }), i => i.Code == "check.records.invalid");
        // Grenze der Prüfung
        var limited = Run(document, new LabelCheckOptions { Clock = Clock, Context = new DataContext { Databases = job }, MaxRecords = 2 });
        Assert.Contains(limited, i => i.Code == "check.records.limit");
    }

    [Fact]
    public void Nicht_druckbare_Einstellungen_und_Fehler_am_Objekt_sind_Fehler()
    {
        var document = Doc(new BarcodeItem { Id = "b", Name = "EAN", Symbology = Symbology.Ean13, Content = "abc", X = 10, Y = 10 });
        // Seitenlayout druckt B10; randloses Papier druckt ZPL nicht (nur Raster, B17)
        document.Setup.Paper.Borderless = true;
        var issues = Run(document);
        Assert.Contains(issues, i => i.Code == "check.print.unsupported" && i.Message.Contains("setup.paper.borderless", StringComparison.Ordinal));
        var item = Assert.Single(issues, i => i.Code == "check.item.error");
        Assert.Equal(IssueSeverity.Error, item.Severity);
        Assert.Equal("b", item.ItemId);
        // Fehler zuerst
        Assert.Equal(IssueSeverity.Error, issues[0].Severity);
    }

    [Fact]
    public void Eckenradius_ist_nur_Darstellung_und_haelt_den_Druck_nicht_auf()
    {
        var document = Doc(new TextItem { Id = "t", X = 5, Y = 5, Content = "x" });
        document.Setup.Layout.CornerRadiusXMm = 3;
        document.Setup.Layout.CornerRadiusYMm = 3;
        Assert.Empty(Run(document));
        Assert.Contains("^XA", Core.Zpl.ZplWriter.Write(document, ResolvedLabel.Empty, 1), StringComparison.Ordinal);
    }

    [Fact]
    public void Pruefregeln_des_Formats_und_Pflichteingaben()
    {
        var document = Doc(new TextItem { Id = "t", X = 5, Y = 5, Content = "{Unbekannt}" });
        Assert.Contains(Run(document), i => i.Code == "item.placeholder");
        Assert.DoesNotContain(Run(document, new LabelCheckOptions { Clock = Clock, IncludeValidation = false }), i => i.Code == "item.placeholder");
        // Eine Pflichteingabe ohne Standardwert fragt der Druck ab – kein Befund
        var prompt = Doc(new TextItem { Id = "t", X = 5, Y = 5, Content = "{Charge}" });
        prompt.Variables.Add(new PromptVariable { Name = "Charge", Required = true });
        Assert.DoesNotContain(Run(prompt), i => i.Code == "check.data.error");
    }
}
