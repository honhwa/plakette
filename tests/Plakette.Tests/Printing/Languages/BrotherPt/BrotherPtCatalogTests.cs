// SPDX-License-Identifier: MIT
using Plakette.Core.Catalog;
using Plakette.Core.Devices.Profiles;
using Plakette.Core.Format;
using Plakette.Core.Model;
using Plakette.Core.Printing;
using Plakette.Core.Printing.Languages;
using Plakette.Core.Resources;
using Plakette.Tests.TestSupport;

namespace Plakette.Tests.Printing.Languages.BrotherPt;

/// <summary>
/// Spezifikation 0.3 §7 C14: Beschreibung der Sprache „Brother P-touch raster“, Profil <c>brother-pt-p710bt</c>, Erkennung
/// über den Treibernamen (C6), Bandtabelle (Raster Command Reference PT-E550W/P750W/P710BT 1.02, §2.3.2/§2.3.5), Bänder
/// als Etikettenvorrat und Formatversion (E1).
/// </summary>
public sealed class BrotherPtCatalogTests
{
    [Fact]
    public void Sprache_wird_gedruckt_und_steht_in_der_Auswahl()
    {
        var info = PrinterLanguageCatalog.Find(PrinterLanguage.BrotherPt)!;
        Assert.Same(info, PrinterLanguageCatalog.Find("brotherPt"));
        Assert.True(info.Implemented);
        Assert.Contains(PrinterLanguage.BrotherPt, PrinterLanguages.All);
        Assert.Contains(Plakette.UI.Devices.DeviceUi.LanguageChoices(), c => c.Value == PrinterLanguage.BrotherPt);
        Assert.Equal((".bin", 3, "brother-pt-p710bt", true), (info.Extension, info.MinFormatVersion, info.DefaultProfileId, info.Raw));
        Assert.Equal(PtRasterStrings.PtRaster_Language, info.DisplayName());
        Assert.Equal(PtRasterStrings.PtRaster_FileType, info.FileTypeName());
        Assert.Null(info.Status);
        Assert.Equal(LanguageCapabilities.None with { RotationStep = 1 }, info.Capabilities);
        Assert.Equal(["cutter"], info.Support.Setup);
        Assert.IsType<BrotherPtWriter>(PrinterLanguages.CreateWriter(C14Documents.Pt(50, 12), PrinterLanguage.BrotherPt));
        // Vor Raster, nach Brother QL (§4.2: neue Kürzel vor Raster)
        var order = PrinterLanguageCatalog.All.Select(i => i.Language).ToList();
        Assert.Equal(order.IndexOf(PrinterLanguage.BrotherQl) + 1, order.IndexOf(PrinterLanguage.BrotherPt));
        Assert.Equal(order.IndexOf(PrinterLanguage.Raster) - 1, order.IndexOf(PrinterLanguage.BrotherPt));
    }

    [Fact]
    public void Profil_PT_P710BT_nicht_an_echten_Druckern_geprueft()
    {
        var profile = PrinterProfiles.Find("brother-pt-p710bt")!;
        Assert.Equal(PrinterLanguage.BrotherPt, profile.Language);
        Assert.Equal([180], profile.Resolutions);
        Assert.Equal(18.1, profile.MaxPrintWidthMm);
        Assert.False(profile.Query || profile.UnlimitedPrint || profile.CompressedGraphics || profile.Rfid || profile.PrinterCounters);
        var notes = profile.Notes!;
        Assert.True(notes.NotCheckedOnHardware);
        Assert.Contains("Raster Command Reference PT-E550W/P750W/P710BT, Version 1.02", notes.Source, StringComparison.Ordinal);
        Assert.Equal(PtRasterStrings.PtRaster_Profile_Hint, notes.Hint!());
        Assert.Equal(PtRasterStrings.PtRaster_Profile_P710bt, profile.DisplayName);
        Assert.Single(PrinterProfiles.All, p => p.Language == PrinterLanguage.BrotherPt);

        // Ein Drucker ohne passende Profilkennung bekommt das Standardprofil; keine Statusabfrage vor und nach dem Druck
        var printer = new PrinterDefinition("pt", "PT", PrinterKind.System, "Brother PT-P710BT") { Language = PrinterLanguage.BrotherPt, ProfileId = "zpl-4in" };
        Assert.Same(profile, PrinterProfiles.For(printer));
        Assert.False(PrintGate.ChecksStatus(printer, new PrintRoute()));
    }

    [Theory]
    [InlineData("Brother PT-P710BT", PrinterLanguage.BrotherPt)]
    [InlineData("brother pt-p710bt", PrinterLanguage.BrotherPt)]
    // QL und TD bleiben unverändert
    [InlineData("Brother QL-820NWB", PrinterLanguage.BrotherQl)]
    [InlineData("Brother TD-4550DNWB", PrinterLanguage.Raster)]
    [InlineData("Brother PTX", PrinterLanguage.Raster)]
    [InlineData("ZBrother PT-P710BT", PrinterLanguage.Raster)]
    [InlineData("Brother PT-P710BTX", PrinterLanguage.Raster)]
    [InlineData("Brother PT-P710BT (Kopie 1)", PrinterLanguage.BrotherPt)]
    // Nur das abgedeckte Modell: andere P-touch-Treiber (anderer Kopf bzw. andere Befehle) drucken weiter als Raster
    [InlineData("Brother PT-P900W", PrinterLanguage.Raster)]
    [InlineData("Brother PT-P950NW", PrinterLanguage.Raster)]
    [InlineData("Brother PT-P750W", PrinterLanguage.Raster)]
    [InlineData("Brother PT-E550W", PrinterLanguage.Raster)]
    public void Treiberwort_Brother_PT_P710BT_als_ganzes_Wort(string driver, PrinterLanguage expected) =>
        Assert.Equal(expected, PrinterProfiles.SuggestLanguage(driver));

    [Fact]
    public void Erkennung_schlaegt_Sprache_und_Profil_vor()
    {
        // Spezifikation 0.3 §7 C14 Abnahme 4 (C6): Treibername der Windows-Warteschlange
        var suggestion = LanguageSuggestion.Suggest(new PrinterEvidence { DriverName = "Brother PT-P710BT" });
        Assert.Equal((PrinterLanguage.BrotherPt, "brother-pt-p710bt"), (suggestion.Language, suggestion.ProfileId));
        Assert.Equal(SuggestionConfidence.Medium, suggestion.Confidence);
        // Gefundenes Gerät: Hersteller und Modell (mDNS) ergeben den engeren Eintrag
        var mdns = LanguageSuggestion.Suggest(new PrinterEvidence
        {
            Manufacturers = [new EvidenceText("Brother", EvidenceSource.Mdns)],
            Descriptions = [new EvidenceText("PT-P710BT", EvidenceSource.Mdns)],
        });
        Assert.Equal((PrinterLanguage.BrotherPt, "brother-pt-p710bt"), (mdns.Language, mdns.ProfileId));
        // Brother QL und die übrigen Brother-Geräte bleiben, wie sie waren; keine ~HI-Abfrage an P-touch
        Assert.Equal(PrinterLanguage.BrotherQl, LanguageSuggestion.Suggest(new PrinterEvidence { DriverName = "Brother QL-820NWB" }).Language);
        Assert.Equal((PrinterLanguage.Zpl, (string?)null), (LanguageSuggestion.Suggest(new PrinterEvidence { DriverName = "Brother HL-L2350DW" }).Language,
            LanguageSuggestion.Suggest(new PrinterEvidence { DriverName = "Brother HL-L2350DW" }).ProfileId));
        Assert.False(LanguageSuggestion.HasZplEvidence(new PrinterEvidence { DriverName = "Brother PT-P710BT" }));
        Assert.Contains(ManufacturerTable.ProfileIds, p => p == ("brother-pt-p710bt", PrinterLanguage.BrotherPt));
        // Andere P-touch-Geräte bekommen den Eintrag „Brother“ wie vor C14, nie das Profil des PT-P710BT
        var p900 = LanguageSuggestion.Suggest(new PrinterEvidence
        {
            Manufacturers = [new EvidenceText("Brother", EvidenceSource.Mdns)],
            Descriptions = [new EvidenceText("PT-P900W", EvidenceSource.Mdns)],
        });
        Assert.NotEqual(PrinterLanguage.BrotherPt, p900.Language);
        Assert.NotEqual(PrinterLanguage.BrotherPt, LanguageSuggestion.Suggest(new PrinterEvidence { DriverName = "Brother PT-P900W" }).Language);
    }

    [Fact]
    public void Baender_als_Etikettenvorrat()
    {
        // §7 C14: Bänder TZe 6 … 24 mm als Endlosband wählbar; 3,5 mm nicht (Etiketten mindestens 5 mm hoch)
        var tapes = StockCatalog.BuiltIn.Where(s => s.Id.StartsWith("plakette.tape.", StringComparison.Ordinal)).ToList();
        Assert.Equal([6.0, 9.0, 12.0, 18.0, 24.0], tapes.Select(s => s.HeightMm));
        foreach (var stock in tapes)
        {
            Assert.Equal(MediaType.Continuous, stock.Media);
            Assert.Equal($"TZe {stock.HeightMm:0} mm", stock.DisplayName);
            var doc = new LabelDocument();
            StockLayout.Apply(doc.PrimaryLabel, stock);
            Assert.Empty(BrotherPtMedia.Problems(doc.Setup));
            Assert.Equal(stock.HeightMm, BrotherPtMedia.Find(doc.Setup)!.NominalMm);
        }
    }

    [Fact]
    public void Datei_mit_P_touch_braucht_Formatversion_3()
    {
        // E1 (§5.1): eine Bindung an eine Sprache aus 0.3 → Version 3; das Kürzel im Dateiformat ist „brotherPt“
        var doc = C14Documents.Pt(50, 12);
        Assert.Equal(3, LabelFile.RequiredVersion(doc));
        var json = LabelFile.Serialize(doc);
        Assert.Contains("\"language\": \"brotherPt\"", json, StringComparison.Ordinal);
        Assert.Contains("\"formatVersion\": 3", json, StringComparison.Ordinal);
        var back = LabelFile.Deserialize(json);
        Assert.Equal(PrinterLanguage.BrotherPt, back.Setup.Printer!.Language);
    }
}
