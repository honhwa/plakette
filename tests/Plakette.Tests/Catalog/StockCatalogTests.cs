// SPDX-License-Identifier: MIT
using System.Text;
using Plakette.Core.Catalog;
using Plakette.Core.Model;
using Plakette.Tests.TestSupport;

namespace Plakette.Tests.Catalog;

/// <summary>B11: Etikettenkatalog (E7) – eingebaute Einträge, eigene und Firmenkatalog, Suche, Import/Export, Prüfung.</summary>
public sealed class StockCatalogTests
{
    [Fact]
    public void Eingebauter_Katalog_hat_gueltige_generische_Eintraege_jeder_Familie()
    {
        var stocks = StockCatalog.BuiltIn;
        Assert.True(stocks.Count >= 60, $"nur {stocks.Count} Einträge");
        Assert.Equal(stocks.Count, stocks.Select(s => s.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.All(stocks, s =>
        {
            Assert.StartsWith("plakette.", s.Id, StringComparison.Ordinal);
            Assert.Null(StockCatalogFile.Problem(s));
            Assert.Equal(StockSource.BuiltIn, s.Source);
            Assert.Equal("Plakette", s.Author);
            Assert.Contains(s.Family, StockNames.BuiltInFamilies);
            Assert.All(s.Flags ?? [], f => Assert.Contains(f, StockNames.BuiltInFlags));
            // Eigene Einträge: keine Artikelnummern oder Hersteller aus fremden Katalogen
            Assert.Equal("", s.PartNumber);
            Assert.Equal("", s.Manufacturer);
            Assert.True(StockLayout.FitsPaper(Apply(s).Setup), s.Id);
        });
        foreach (var family in StockNames.BuiltInFamilies) Assert.Contains(stocks, s => s.Family == family);
        // Laborvorlagen (IC-726), Versand A6 und 4 × 6 Zoll, Regal, Bögen A4
        Assert.Contains(stocks, s => s.Family == "lab" && (s.Flags ?? []).Contains("tube") && s.Columns == 3);
        Assert.Contains(stocks, s => s.Id == "plakette.shipping.a6" && s.WidthMm == 105 && s.HeightMm == 148);
        Assert.Contains(stocks, s => s.Id == "plakette.shipping.4x6" && Math.Abs(s.WidthMm - 101.6) < 1e-9 && s.Unit == DisplayUnit.Inch);
        var a4 = Assert.Single(stocks, s => s.Id == "plakette.a4.3x8");
        Assert.Equal((PaperKind.Sheet, "A4", 210.0, 297.0, 3, 8), (a4.Paper, a4.PaperFormat, a4.PaperWidthMm!.Value, a4.PaperHeightMm!.Value, a4.Columns, a4.Rows));
    }

    [Fact]
    public void Namen_von_Familien_und_Merkmalen_sind_uebersetzt_unbekannte_bleiben()
    {
        Assert.Equal("Labor (Röhrchen, Objektträger, Beutel)", StockNames.Family("lab"));
        Assert.Equal("Bögen A4", StockNames.Family("sheetA4"));
        Assert.Equal("Ohne Familie", StockNames.Family(""));
        Assert.Equal("Hausmarke", StockNames.Family("Hausmarke"));
        Assert.Equal("Röhrchen", StockNames.Flag("tube"));
        Assert.Equal("eigenes", StockNames.Flag("eigenes"));
        Assert.Equal("Firmenkatalog", StockNames.Source(StockSource.Company));
        Assert.Equal("ACME intern", StockNames.Source(StockSource.Company, "ACME intern"));
    }

    [Fact]
    public void Anzeigename_aus_den_Massen_mit_Layout()
    {
        var stock = StockCatalog.BuiltIn.First(s => s.Id == "plakette.roll.100x50");
        Assert.Equal("100 × 50 mm", stock.DisplayName);
        Assert.Equal("70 × 37 mm · 3 × 8", StockCatalog.BuiltIn.First(s => s.Id == "plakette.a4.3x8").DisplayName);
        Assert.Equal("4 × 6 Zoll", StockCatalog.BuiltIn.First(s => s.Id == "plakette.inch.4x6").DisplayName);
        Assert.Equal("A6 (105 × 148 mm)", StockCatalog.BuiltIn.First(s => s.Id == "plakette.shipping.a6").DisplayName);
    }

    [Fact]
    public void Suche_findet_Namen_Masse_Familie_und_Merkmale()
    {
        var catalog = StockCatalog.BuiltInOnly();
        Assert.Equal(StockCatalog.BuiltIn.Count, catalog.Search("").Count);
        Assert.Contains(catalog.Search("100x150"), s => s.Id == "plakette.roll.100x150");
        Assert.All(catalog.Search("röhrchen"), s => Assert.Equal("lab", s.Family));
        Assert.NotEmpty(catalog.Search("Röhrchen 25"));
        Assert.All(catalog.Search("Versand A6"), s => Assert.Equal("shipping", s.Family));
        Assert.Empty(catalog.Search("gibtesnicht"));
        Assert.Empty(catalog.Search("", StockSource.User));
    }

    [Fact]
    public void Eigene_Eintraege_speichern_aendern_loeschen_mit_eindeutigem_Namen_je_Familie()
    {
        using var temp = new TempFolder();
        var path = temp.File("eigen.json");
        var catalog = StockCatalog.Load(path, null);
        Assert.True(catalog.CanEdit);
        var saved = catalog.Save(new LabelStock { Name = "Hauskarton", Family = "Lager", WidthMm = 120, HeightMm = 80, Author = "Till" });
        Assert.Equal("user.hauskarton", saved.Id);
        Assert.Equal(StockSource.User, saved.Source);
        Assert.True(File.Exists(path));
        Assert.Contains("\"format\": \"plakette-label-catalog\"", File.ReadAllText(path), StringComparison.Ordinal);

        // OB-152: gleicher Name in derselben Familie ist ein Fehler, in einer anderen nicht
        var ex = Assert.Throws<StockCatalogException>(() => catalog.Save(new LabelStock { Name = "Hauskarton", Family = "Lager", WidthMm = 50, HeightMm = 30 }));
        Assert.Contains("„Hauskarton“", ex.Message, StringComparison.Ordinal);
        Assert.Equal("user.hauskarton-2", catalog.Save(new LabelStock { Name = "Hauskarton", Family = "Versand", WidthMm = 50, HeightMm = 30 }).Id);
        Assert.Throws<StockCatalogException>(() => catalog.Save(new LabelStock { Name = "Zu klein", WidthMm = 1, HeightMm = 30 }));

        var reloaded = StockCatalog.Load(path, null);
        Assert.Equal(2, reloaded.UserEntries.Count);
        var change = reloaded.Find("user.hauskarton")!.Clone();
        change.HeightMm = 90;
        reloaded.Save(change);
        Assert.Equal(90, StockCatalog.Load(path, null).Find("user.hauskarton")!.HeightMm);
        Assert.True(reloaded.Remove("user.hauskarton"));
        Assert.False(reloaded.Remove("user.hauskarton"));
        Assert.Single(StockCatalog.Load(path, null).UserEntries);
    }

    [Fact]
    public void Ohne_Datei_lassen_sich_keine_eigenen_Eintraege_speichern()
    {
        var catalog = StockCatalog.BuiltInOnly();
        Assert.False(catalog.CanEdit);
        Assert.Throws<StockCatalogException>(() => catalog.Save(new LabelStock { Name = "x" }));
    }

    [Fact]
    public void Firmenkatalog_wird_gelesen_und_eigene_Eintraege_verdecken_gleiche_Kennungen()
    {
        using var temp = new TempFolder();
        var company = temp.File("firma.json");
        StockCatalog.Export(company, [new LabelStock { Id = "acme.regal", Name = "Regal ACME", Family = "shelf", WidthMm = 90, HeightMm = 30 },
            new LabelStock { Id = "plakette.roll.100x50", Name = "Firmenrolle", WidthMm = 100, HeightMm = 50 }], "ACME intern");
        var user = temp.File("eigen.json");
        StockCatalog.Export(user, [new LabelStock { Id = "acme.regal", Name = "Mein Regal", WidthMm = 91, HeightMm = 30 }]);

        var catalog = StockCatalog.Load(user, company);
        Assert.Equal("ACME intern", catalog.CompanyName);
        Assert.Equal(2, catalog.CompanyEntries.Count);
        Assert.Equal("Mein Regal", catalog.Find("acme.regal")!.Name);
        Assert.Equal("Firmenrolle", catalog.Find("plakette.roll.100x50")!.Name);
        Assert.Equal(StockSource.Company, catalog.Find("plakette.roll.100x50")!.Source);
        Assert.Equal(StockCatalog.BuiltIn.Count + 1, catalog.Entries.Count);
        Assert.Empty(catalog.Problems);

        // Fehlt der Firmenkatalog, ist das ein Hinweis, kein Absturz
        var missing = StockCatalog.Load(user, temp.File("weg.json"));
        Assert.Contains(missing.Problems, p => p.Contains("weg.json", StringComparison.Ordinal));
    }

    [Fact]
    public void Import_ersetzt_oder_uebergeht_und_Export_schreibt_offenes_JSON()
    {
        using var temp = new TempFolder();
        var catalog = StockCatalog.Load(temp.File("eigen.json"), null);
        catalog.Save(new LabelStock { Id = "a", Name = "A", WidthMm = 50, HeightMm = 20 });
        var file = temp.File("tausch.json");
        StockCatalog.Export(file, [new LabelStock { Id = "a", Name = "A neu", WidthMm = 60, HeightMm = 20 }, new LabelStock { Id = "b", Name = "B", WidthMm = 30, HeightMm = 20 }]);

        var keep = catalog.Import(file, replace: false);
        Assert.Equal((1, 0, 1), (keep.Added, keep.Replaced, keep.Skipped));
        Assert.Equal(50, catalog.Find("a")!.WidthMm);
        var replace = catalog.Import(file, replace: true);
        Assert.Equal((0, 2, 0), (replace.Added, replace.Replaced, replace.Skipped));
        Assert.Equal(60, catalog.Find("a")!.WidthMm);

        var json = File.ReadAllText(file);
        Assert.DoesNotContain("\r", json, StringComparison.Ordinal);
        Assert.EndsWith("}\n", json, StringComparison.Ordinal);
        Assert.Contains("\"widthMm\": 60", json, StringComparison.Ordinal);
        // Standardwerte stehen nicht in der Datei
        Assert.DoesNotContain("\"columns\"", json, StringComparison.Ordinal);
    }

    [Fact]
    public void Unbekannte_Felder_bleiben_erhalten_und_unguelige_Eintraege_werden_uebergangen()
    {
        const string json = """
            {
              // Kommentar
              "format": "plakette-label-catalog",
              "version": 1,
              "x-quelle": { "von": "Hand" },
              "stocks": [
                { "id": "gut", "widthMm": 40, "heightMm": 20, "x-sap": "4711", "unit": "zukunft", "printer": { "driver": "D", "neu": 1 } },
                { "id": "", "widthMm": 40, "heightMm": 20 },
                { "id": "zu-gross", "widthMm": 4000, "heightMm": 20 },
                { "id": "negativ", "widthMm": 40, "heightMm": 20, "marginLeftMm": -1 },
              ],
            }
            """;
        var problems = new List<string>();
        var document = StockCatalogFile.Parse(Encoding.UTF8.GetBytes(json), "test.json", problems);
        var stock = Assert.Single(document.Stocks);
        Assert.Equal(DisplayUnit.Millimeter, stock.Unit);
        Assert.Equal(3, problems.Count);
        var text = StockCatalogFile.Serialize(document);
        Assert.Contains("\"x-sap\": \"4711\"", text, StringComparison.Ordinal);
        Assert.Contains("\"x-quelle\"", text, StringComparison.Ordinal);
        Assert.Contains("\"neu\": 1", text, StringComparison.Ordinal);
        Assert.Equal("D", stock.Printer!.Driver);
    }

    [Theory]
    [InlineData("{ kaputt", "beschädigt")]
    [InlineData("{ \"format\": \"anders\", \"stocks\": [] }", "kein Etikettenkatalog")]
    [InlineData("{ \"format\": \"plakette-label-catalog\", \"version\": 7, \"stocks\": [] }", "neueren Plakette")]
    public void Kaputte_fremde_und_neuere_Dateien_werden_abgelehnt(string json, string message)
    {
        var ex = Assert.Throws<StockCatalogException>(() => StockCatalogFile.Parse(Encoding.UTF8.GetBytes(json), "k.json"));
        Assert.Contains(message, ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Zu_grosse_Datei_wird_vor_dem_Lesen_abgelehnt()
    {
        using var temp = new TempFolder();
        var path = temp.File("gross.json");
        using (var stream = File.Create(path)) stream.SetLength(StockCatalogFile.MaxBytes + 1);
        var ex = Assert.Throws<StockCatalogException>(() => StockCatalogFile.Read(path));
        Assert.Contains("größer als 16 MB", ex.Message, StringComparison.Ordinal);
    }

    private static LabelDefinition Apply(LabelStock stock)
    {
        var label = new LabelDefinition();
        StockLayout.Apply(label, stock);
        return label;
    }
}
