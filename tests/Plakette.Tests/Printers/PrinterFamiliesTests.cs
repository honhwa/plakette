// SPDX-License-Identifier: MIT
using Plakette.Core.Catalog;
using Plakette.Core.Devices;
using Plakette.Core.Devices.Profiles;
using Plakette.Core.Model;
using Plakette.Core.Printing;
using Plakette.Core.Printing.Languages;
using Plakette.Core.Resources;

namespace Plakette.Tests.Printers;

/// <summary>
/// Spezifikation 0.3 §7 C15 Nr. 0 und Abnahme 1: der Katalog der Druckerfamilien – jede Sprache und jedes Profil genau einmal,
/// abgeleitete Angaben aus den Profilen, Filter der Etikettenvorräte je Familie und das Einrichten eines neuen Etiketts.
/// </summary>
public sealed class PrinterFamiliesTests
{
    [Fact]
    public void Jede_Sprache_ist_in_genau_einer_Familie_zu_Hause()
    {
        foreach (var info in PrinterLanguageCatalog.All)
        {
            var homes = PrinterFamilies.All.Where(f => f.NativeLanguages.Contains(info.Language)).ToList();
            Assert.True(homes.Count == 1, $"{info.Key}: {homes.Count} Familien");
            // Die Heimat spricht die Sprache auch (ein Profil der Familie hat sie)
            Assert.Contains(info.Language, homes[0].Languages);
            Assert.Same(homes[0], PrinterFamilies.ForLanguage(info.Language));
        }
        // Keine Familie nennt eine Sprache als ihre, die keins ihrer Profile spricht
        foreach (var family in PrinterFamilies.All)
            Assert.All(family.NativeLanguages, l => Assert.Contains(l, family.Languages));
    }

    [Fact]
    public void Jedes_Profil_steht_in_genau_einer_Familie_und_jede_Kennung_gibt_es()
    {
        foreach (var profile in PrinterProfiles.All)
        {
            var families = PrinterFamilies.All.Where(f => f.ProfileIds.Contains(profile.Id)).ToList();
            Assert.True(families.Count == 1, $"{profile.Id}: {families.Count} Familien");
            Assert.Same(families[0], PrinterFamilies.ForProfile(profile.Id));
        }
        foreach (var family in PrinterFamilies.All)
        {
            Assert.NotEmpty(family.ProfileIds);
            Assert.All(family.ProfileIds, id => Assert.NotNull(PrinterProfiles.Find(id)));
            Assert.Equal(family.ProfileIds.Count, family.Profiles.Count);
        }
        Assert.Equal(PrinterFamilies.All.Count, PrinterFamilies.All.Select(f => f.Id).Distinct().Count());
        // Jede Geräteart hat mindestens eine Familie, und die Übersicht zeigt jede Art
        Assert.Equal(Enum.GetValues<DeviceType>().Order(), PrinterFamilies.Types.Order());
        Assert.All(PrinterFamilies.Types, t => Assert.Contains(PrinterFamilies.All, f => f.Type == t));
    }

    [Fact]
    public void Angaben_kommen_aus_den_Profilen()
    {
        var pt = PrinterFamilies.Find("brother-pt")!;
        Assert.Equal(DeviceType.TapeLabeler, pt.Type);
        Assert.Equal(MediaKind.LaminatedTape, pt.Media);
        Assert.Equal([180], pt.Resolutions);
        Assert.Equal(PrinterLanguage.BrotherPt, pt.LabelLanguage);
        Assert.True(pt.NotCheckedOnHardware);
        Assert.Equal("Brother", pt.Manufacturer);

        var zpl = PrinterFamilies.Find("zpl")!;
        Assert.Equal([203, 300, 600], zpl.Resolutions);
        Assert.False(zpl.NotCheckedOnHardware);
        Assert.Equal(216, zpl.MaxPrintWidthMm);

        // cab: die eigene Sprache zuerst, dann die Emulation
        Assert.Equal([PrinterLanguage.Jscript, PrinterLanguage.Zpl], PrinterFamilies.Find("cab")!.Languages);
        // Bürodrucker: Druckbreite nur durch das Papier begrenzt
        Assert.Null(PrinterFamilies.Find("office")!.MaxPrintWidthMm);
        Assert.Equal(PrinterLanguage.Raster, PrinterFamilies.Find("office")!.LabelLanguage);
    }

    [Fact]
    public void Familie_eines_Druckers_nach_Profil_sonst_nach_Sprache()
    {
        Assert.Equal("brother-pt", PrinterFamilies.ForPrinter(new PrinterDefinition("p", "PT", PrinterKind.System, "Brother PT-P710BT") { Language = PrinterLanguage.BrotherPt })!.Id);
        Assert.Equal("bixolon", PrinterFamilies.ForPrinter(new PrinterDefinition("b", "B", PrinterKind.Network, "127.0.0.1") { ProfileId = "bixolon-bplz" })!.Id);
        Assert.Equal("mobile", PrinterFamilies.ForPrinter(new PrinterDefinition("m", "M", PrinterKind.Network, "127.0.0.1") { ProfileId = "zpl-mobile" })!.Id);
        Assert.Equal("zpl", PrinterFamilies.ForPrinter(new PrinterDefinition("z", "Z", PrinterKind.File, "a.zpl"))!.Id);
        Assert.Equal("office", PrinterFamilies.ForPrinter(new PrinterDefinition("o", "O", PrinterKind.System, "Laser") { Language = PrinterLanguage.Raster })!.Id);
        // Sprache einer neueren Plakette: keine Familie
        Assert.Null(PrinterFamilies.ForPrinter(new PrinterDefinition("x", "X", PrinterKind.File, "a.bin") { Language = (PrinterLanguage)99 }));
        // Druckergruppe: keine Familie (ihre Sprache ist nur der Standard ZPL, die Mitglieder können P-touch oder QL sein)
        Assert.Null(PrinterFamilies.ForPrinter(new PrinterDefinition("g", "G", PrinterKind.Group, "") { Members = ["p", "b"] }));
    }

    [Fact]
    public void Ptouch_bietet_die_Baender_des_Katalogs_mit_freier_Laenge()
    {
        var family = PrinterFamilies.Find("brother-pt")!;
        var formats = PrinterFamilies.Formats(family, StockCatalog.BuiltIn);
        Assert.Equal([6.0, 9, 12, 18, 24], formats.Select(f => f.HeightMm));
        Assert.All(formats, f =>
        {
            Assert.Equal(LengthAxis.Width, f.Length);
            Assert.Equal(MediaType.Continuous, f.Media);
            Assert.Equal(PrinterFamilies.DefaultLengthMm, f.WidthMm);
        });
        Assert.Equal(["plakette.tape.tze6", "plakette.tape.tze9", "plakette.tape.tze12", "plakette.tape.tze18", "plakette.tape.tze24"],
            formats.Select(f => f.Stock?.Id));
        // Der Filter des Katalogs: genau die Bänder
        Assert.Equal(formats.Select(f => f.Stock!.Id), StockCatalog.BuiltIn.Where(s => PrinterFamilies.Fits(family, s)).Select(s => s.Id));
    }

    [Fact]
    public void Brother_QL_bietet_die_Medientabelle()
    {
        var family = PrinterFamilies.Find("brother-ql")!;
        var formats = PrinterFamilies.Formats(family, StockCatalog.BuiltIn);
        Assert.Equal(BrotherQlMedia.All.Count, formats.Count);
        Assert.Equal([12.0, 29, 38, 50, 54, 62], formats.Where(f => f.Length == LengthAxis.Height).Select(f => f.WidthMm));
        var dieCut = formats.Single(f => f.Key == "ql-62x29");
        Assert.Equal((62.0, 29.0, MediaType.Gap, LengthAxis.None), (dieCut.WidthMm, dieCut.HeightMm, dieCut.Media, dieCut.Length));
        // Jedes Format passt zur Medientabelle
        Assert.All(formats, f => Assert.NotNull(BrotherQlMedia.Find(new LabelSetup { WidthMm = f.WidthMm, HeightMm = f.HeightMm, Media = f.Media })));
        Assert.All(formats, f => Assert.Equal(f.Key, PrinterFamilies.FormatKey(family, new LabelSetup { WidthMm = f.WidthMm, HeightMm = f.HeightMm, Media = f.Media })));
    }

    [Fact]
    public void Etikettendrucker_bekommen_Rollenware_bis_zur_Druckbreite()
    {
        var stocks = StockCatalog.BuiltIn;
        var zpl = PrinterFamilies.Find("zpl")!;
        var mobile = PrinterFamilies.Find("mobile")!;
        var office = PrinterFamilies.Find("office")!;
        var cab = PrinterFamilies.Find("cab")!;
        bool Has(PrinterFamily f, string id) => PrinterFamilies.Formats(f, stocks).Any(x => x.Stock?.Id == id);

        Assert.True(Has(zpl, "plakette.roll.100x50"));
        Assert.True(Has(zpl, "plakette.roll.150x100"));
        Assert.False(Has(zpl, "plakette.tape.tze12"));
        Assert.False(Has(zpl, "plakette.a4.2x4"));
        Assert.False(Has(zpl, "plakette.receipt.80"));
        // Mobil: bis 104 mm, mit Belegen
        Assert.False(Has(mobile, "plakette.roll.150x100"));
        Assert.True(Has(mobile, "plakette.receipt.80"));
        // Labor-Etiketten mit 600 dpi nur, wo eine Familie 600 dpi kann
        Assert.True(Has(zpl, "plakette.lab.vial.19x13"));
        Assert.False(Has(mobile, "plakette.lab.vial.19x13"));
        Assert.True(Has(cab, "plakette.lab.vial.19x13"));
        // Bürodrucker: nur Bögen
        Assert.All(PrinterFamilies.Formats(office, stocks), f => Assert.Equal(PaperKind.Sheet, f.Stock!.Paper));
        Assert.True(Has(office, "plakette.a4.2x4"));
        // Gleich große Formate anderer Art sind unterscheidbar
        var continuous = PrinterFamilies.Formats(zpl, stocks).Single(f => f.Stock?.Id == "plakette.continuous.100");
        Assert.NotEqual(PrinterFamilies.Formats(zpl, stocks).Single(f => f.Stock?.Id == "plakette.roll.100x50").Name, continuous.Name);
    }

    [Fact]
    public void Neues_Etikett_fuer_Ptouch_bekommt_Band_Laenge_und_Sprache()
    {
        var family = PrinterFamilies.Find("brother-pt")!;
        var format = PrinterFamilies.Formats(family, []).Single(f => f.Key == "tape-24");
        var label = new LabelDefinition { Setup = new LabelSetup() };
        PrinterFamilies.Apply(label, family, format, 80);
        Assert.Equal((80.0, 24.0, MediaType.Continuous, 203), (label.Setup.WidthMm, label.Setup.HeightMm, label.Setup.Media, label.Setup.Dpi));
        Assert.Equal(PrinterLanguage.BrotherPt, label.Setup.Printer!.Language);
        Assert.Empty(BrotherPtMedia.Problems(label.Setup));
        // Länge außerhalb der Grenzen des Etikettmodells wird begrenzt
        PrinterFamilies.Apply(label, family, format, 2000);
        Assert.Equal(LabelSetup.MaxWidthMm, label.Setup.WidthMm);
    }

    [Fact]
    public void Eigene_Bandlaenge_loest_die_Bindung_an_die_Etikettenvorlage()
    {
        var family = PrinterFamilies.Find("brother-pt")!;
        var catalog = StockCatalog.BuiltInOnly();
        var format = PrinterFamilies.Formats(family, catalog.Entries).Single(f => f.Key == "tape-24");
        Assert.Equal("plakette.tape.tze24", format.Stock!.Id);
        LabelDocument New(double length)
        {
            var label = new LabelDefinition { Setup = new LabelSetup() };
            PrinterFamilies.Apply(label, family, format, length);
            return new LabelDocument { Labels = [label] };
        }
        static bool Mismatch(LabelDocument doc, StockCatalog catalog) =>
            LabelCheck.Run(doc, new LabelCheckOptions { Catalog = catalog }).Any(i => i.Code == "check.stock.mismatch");

        // Länge 70: das Band bleibt, die Bindung an „TZe 24 mm“ (50 mm) fällt weg – keine Warnung, deren Korrektur 50 mm setzte
        var own = New(70);
        Assert.Equal((70.0, 24.0), (own.Setup.WidthMm, own.Setup.HeightMm));
        Assert.Null(own.PrimaryLabel.StockId);
        Assert.Null(own.PrimaryLabel.StockName);
        Assert.False(Mismatch(own, catalog));
        // Die vorgeschlagene Länge passt zum Eintrag: gebunden
        var standard = New(PrinterFamilies.DefaultLengthMm);
        Assert.Equal("plakette.tape.tze24", standard.PrimaryLabel.StockId);
        Assert.False(Mismatch(standard, catalog));

        // Ohne passenden Kandidaten wird eine Bindung gelöst, ein passender bindet
        standard.Setup.WidthMm = 90;
        PrinterFamilies.KeepMatchingStock(standard.PrimaryLabel, null, format.Stock);
        Assert.Null(standard.PrimaryLabel.StockId);
        standard.Setup.WidthMm = PrinterFamilies.DefaultLengthMm;
        PrinterFamilies.KeepMatchingStock(standard.PrimaryLabel, format.Stock);
        Assert.Equal(("plakette.tape.tze24", format.Stock.DisplayName), (standard.PrimaryLabel.StockId, standard.PrimaryLabel.StockName));
    }

    [Fact]
    public void Neues_Etikett_fuer_QL_und_ZPL()
    {
        var ql = PrinterFamilies.Find("brother-ql")!;
        var label = new LabelDefinition { Setup = new LabelSetup() };
        PrinterFamilies.Apply(label, ql, PrinterFamilies.Formats(ql, []).Single(f => f.Key == "ql-62"), 120);
        Assert.Equal((62.0, 120.0, MediaType.Continuous, 300), (label.Setup.WidthMm, label.Setup.HeightMm, label.Setup.Media, label.Setup.Dpi));
        Assert.Equal(PrinterLanguage.BrotherQl, label.Setup.Printer!.Language);
        Assert.Empty(BrotherQlMedia.Problems(label.Setup));

        // ZPL ist der Standard der Bindung: keine Bindung nur für die Sprache
        var zpl = PrinterFamilies.Find("zpl")!;
        var stock = StockCatalog.BuiltIn.Single(s => s.Id == "plakette.roll.57x32");
        var other = new LabelDefinition { Setup = new LabelSetup() };
        PrinterFamilies.Apply(other, zpl, PrinterFamilies.Formats(zpl, [stock]).Single(), dpi: 300);
        Assert.Null(other.Setup.Printer);
        Assert.Equal((57.0, 32.0, 300, "plakette.roll.57x32"), (other.Setup.WidthMm, other.Setup.HeightMm, other.Setup.Dpi, other.StockId));
    }

    [Fact]
    public void Die_Doku_der_Uebersicht_hat_einen_Abschnitt_je_Familie()
    {
        var doc = File.ReadAllText(Path.Combine(Plakette.Tests.Ai.McpTestHost.RepositoryRoot(), "docs", "printers.md"));
        foreach (var family in PrinterFamilies.All)
        {
            Assert.Contains($"<a id=\"{family.Id}\"></a>", doc, StringComparison.Ordinal);
            Assert.Contains($"(#{family.Id})", doc, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Alle_Texte_der_Familien_und_Arten_stehen_in_den_Sprachdateien()
    {
        foreach (var culture in new[] { "en", "de", "es", "fr", "zh-Hans" })
        {
            var info = System.Globalization.CultureInfo.GetCultureInfo(culture);
            foreach (var family in PrinterFamilies.All)
                foreach (var area in new[] { "Name", "Summary", "Setup" })
                    Assert.False(string.IsNullOrWhiteSpace(PrinterUxStrings.ResourceManager.GetString($"PrinterUx_{area}_{family.Id.Replace("-", "", StringComparison.Ordinal)}", info)), $"{culture} {area} {family.Id}");
            foreach (var type in Enum.GetValues<DeviceType>())
            {
                Assert.NotNull(PrinterUxStrings.ResourceManager.GetString($"PrinterUx_Type_{type}", info));
                Assert.NotNull(PrinterUxStrings.ResourceManager.GetString($"PrinterUx_TypeSummary_{type}", info));
            }
            foreach (var media in Enum.GetValues<MediaKind>()) Assert.NotNull(PrinterUxStrings.ResourceManager.GetString($"PrinterUx_Media_{media}", info));
            foreach (var connection in Enum.GetValues<ConnectionKinds>().Where(c => c != ConnectionKinds.None))
                Assert.NotNull(PrinterUxStrings.ResourceManager.GetString($"PrinterUx_Connection_{connection}", info));
        }
    }
}
