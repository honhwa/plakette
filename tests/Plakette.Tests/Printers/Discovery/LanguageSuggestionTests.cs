// SPDX-License-Identifier: MIT
using System.Globalization;
using Plakette.Core.Devices.Profiles;
using Plakette.Core.Model;
using Plakette.Core.Printing.Languages;
using Plakette.Core.Resources;
using Plakette.Tests.TestSupport;

namespace Plakette.Tests.Printers.Discovery;

/// <summary>
/// Spezifikation 0.3 §7 C6 Abnahme 1: Tabellentests mit erfundenen Modellnamen für jede Belegart und ihre Reihenfolge
/// (1 Sprachname, 2 Antwort auf ~HI, 3 Herstellertabelle, 4 Standard ZPL).
/// </summary>
public sealed class LanguageSuggestionTests
{
    private static EvidenceText Mdns(string text) => new(text, EvidenceSource.Mdns);

    private static EvidenceText Snmp(string text) => new(text, EvidenceSource.Snmp);

    [Theory]
    // Beleg 1: Sprachname im Treibernamen (ganze Wörter, ohne Groß-/Kleinschreibung)
    [InlineData("Erfunden L-100 (ZPL)", PrinterLanguage.Zpl, null, SuggestionConfidence.High, LanguageSuggestion.ReasonDriver)]
    [InlineData("Muster Etikett epl2", PrinterLanguage.Epl2, null, SuggestionConfidence.High, LanguageSuggestion.ReasonDriver)]
    [InlineData("Muster Mobil CPCL", PrinterLanguage.Cpcl, null, SuggestionConfidence.High, LanguageSuggestion.ReasonDriver)]
    [InlineData("Muster Band TSPL2", PrinterLanguage.Tspl, null, SuggestionConfidence.High, LanguageSuggestion.ReasonDriver)]
    [InlineData("Muster Industrie DPL", PrinterLanguage.Dpl, null, SuggestionConfidence.High, LanguageSuggestion.ReasonDriver)]
    [InlineData("Muster SBPL", PrinterLanguage.Sbpl, null, SuggestionConfidence.High, LanguageSuggestion.ReasonDriver)]
    [InlineData("Muster X JScript", PrinterLanguage.Jscript, null, SuggestionConfidence.High, LanguageSuggestion.ReasonDriver)]
    // Sprachname mit Hersteller: Profil der Nachbildung des Herstellers
    [InlineData("cab Beispiel 4/300 ZPL", PrinterLanguage.Zpl, "cab-zpl", SuggestionConfidence.High, LanguageSuggestion.ReasonDriver)]
    [InlineData("Honeywell Muster-7 DSim", PrinterLanguage.Dpl, "honeywell-dsim", SuggestionConfidence.High, LanguageSuggestion.ReasonDriver)]
    // Beleg 3: Hersteller als Wort am Anfang
    [InlineData("cab Beispiel 4/300", PrinterLanguage.Jscript, "jscript-4in", SuggestionConfidence.Medium, LanguageSuggestion.ReasonManufacturer)]
    [InlineData("CAB Muster 2", PrinterLanguage.Jscript, "jscript-4in", SuggestionConfidence.Medium, LanguageSuggestion.ReasonManufacturer)]
    [InlineData("ZDesigner Muster-203dpi", PrinterLanguage.Zpl, null, SuggestionConfidence.Medium, LanguageSuggestion.ReasonManufacturer)]
    [InlineData("Brother QL-999X", PrinterLanguage.BrotherQl, "brotherql-62mm", SuggestionConfidence.Medium, LanguageSuggestion.ReasonManufacturer)]
    [InlineData("Datamax Muster", PrinterLanguage.Dpl, "dpl", SuggestionConfidence.Medium, LanguageSuggestion.ReasonManufacturer)]
    [InlineData("TSC Muster-1", PrinterLanguage.Tspl, "tspl", SuggestionConfidence.Medium, LanguageSuggestion.ReasonManufacturer)]
    [InlineData("SATO Muster", PrinterLanguage.Sbpl, "sbpl", SuggestionConfidence.Medium, LanguageSuggestion.ReasonManufacturer)]
    // Hersteller ohne Sprache, die Plakette baut: ZPL ohne Profil, Low (Emulationsprofil nur mit Beleg der emulierten Sprache)
    [InlineData("Bixolon Muster", PrinterLanguage.Zpl, null, SuggestionConfidence.Low, LanguageSuggestion.ReasonManufacturerNoLanguage)]
    [InlineData("Brother TD-Muster", PrinterLanguage.Zpl, null, SuggestionConfidence.Low, LanguageSuggestion.ReasonManufacturerNoLanguage)]
    [InlineData("Brother HL-Muster series", PrinterLanguage.Zpl, null, SuggestionConfidence.Low, LanguageSuggestion.ReasonManufacturerNoLanguage)]
    [InlineData("TOSHIBA e-Muster", PrinterLanguage.Zpl, null, SuggestionConfidence.Low, LanguageSuggestion.ReasonManufacturerNoLanguage)]
    // … mit ZPL-Beleg (Sprachname) aber mit seiner Nachbildung
    [InlineData("Bixolon Muster ZPL", PrinterLanguage.Zpl, "bixolon-bplz", SuggestionConfidence.High, LanguageSuggestion.ReasonDriver)]
    // Kein Beleg: „Scab“, „vocabulary“, „cabinet“ sind nicht cab; „DPLX“ ist kein Sprachname
    [InlineData("Scab Drucker", PrinterLanguage.Zpl, null, SuggestionConfidence.Low, LanguageSuggestion.ReasonNone)]
    [InlineData("vocabulary printer", PrinterLanguage.Zpl, null, SuggestionConfidence.Low, LanguageSuggestion.ReasonNone)]
    [InlineData("cabinet label", PrinterLanguage.Zpl, null, SuggestionConfidence.Low, LanguageSuggestion.ReasonNone)]
    [InlineData("Printer DPLX", PrinterLanguage.Zpl, null, SuggestionConfidence.Low, LanguageSuggestion.ReasonNone)]
    [InlineData("Büro Laser PCL6", PrinterLanguage.Zpl, null, SuggestionConfidence.Low, LanguageSuggestion.ReasonNone)]
    [InlineData(null, PrinterLanguage.Zpl, null, SuggestionConfidence.Low, LanguageSuggestion.ReasonNone)]
    public void Treibername(string? driver, PrinterLanguage language, string? profile, SuggestionConfidence confidence, string reason)
    {
        var suggestion = LanguageSuggestion.Suggest(new PrinterEvidence { DriverName = driver });
        Assert.Equal((language, profile, confidence, reason), (suggestion.Language, suggestion.ProfileId, suggestion.Confidence, suggestion.ReasonCode));
        Assert.False(string.IsNullOrWhiteSpace(suggestion.Reason));
    }

    [Fact]
    public void Befehlssatz_aus_mDNS_ist_Beleg_1()
    {
        var zpl = LanguageSuggestion.Suggest(new PrinterEvidence { CommandSets = [Mdns("ZPL"), Mdns("EPL2")] });
        Assert.Equal((PrinterLanguage.Zpl, SuggestionConfidence.High, LanguageSuggestion.ReasonCommandSet), (zpl.Language, zpl.Confidence, zpl.ReasonCode));
        Assert.Equal(["ZPL", "mdns"], zpl.ReasonArgs);
        // pdl als MIME-Typ: der Sprachname als Wort im Typ
        var pdl = LanguageSuggestion.Suggest(new PrinterEvidence { CommandSets = [Mdns("application/octet-stream"), Mdns("application/vnd.example-tspl")] });
        Assert.Equal(PrinterLanguage.Tspl, pdl.Language);
        Assert.Equal("application/vnd.example-tspl", pdl.ReasonArgs[0]);
    }

    [Fact]
    public void cab_ohne_ZPL_Beleg_ist_JScript_mit_ZPL_Beleg_cab_zpl()
    {
        var cab = new PrinterEvidence { Manufacturers = [Mdns("cab")], Descriptions = [Mdns("Beispiel 4/300")] };
        var jscript = LanguageSuggestion.Suggest(cab);
        Assert.Equal((PrinterLanguage.Jscript, "jscript-4in", SuggestionConfidence.Medium), (jscript.Language, jscript.ProfileId, jscript.Confidence));
        Assert.Equal(["cab", "mdns"], jscript.ReasonArgs);

        // Beleg 1: usb_CMD mit ZPL
        var cmd = LanguageSuggestion.Suggest(cab with { CommandSets = [Mdns("ZPL")] });
        Assert.Equal((PrinterLanguage.Zpl, "cab-zpl", SuggestionConfidence.High), (cmd.Language, cmd.ProfileId, cmd.Confidence));
        Assert.Equal(["ZPL", "mdns", "cab", "mdns"], cmd.ReasonArgs);

        // Beleg 2: gültige Antwort auf ~HI
        var hi = LanguageSuggestion.Suggest(cab with { ZplQueried = true, ZplAnswered = true, ZplModel = "MUSTER" });
        Assert.Equal((PrinterLanguage.Zpl, "cab-zpl", SuggestionConfidence.High, LanguageSuggestion.ReasonZplAnswer), (hi.Language, hi.ProfileId, hi.Confidence, hi.ReasonCode));

        // Befehlssätze mit JScript und ZPL: die Hauptsprache des Herstellers gewinnt
        var both = LanguageSuggestion.Suggest(cab with { CommandSets = [Mdns("ZPL"), Mdns("JScript")] });
        Assert.Equal((PrinterLanguage.Jscript, "jscript-4in"), (both.Language, both.ProfileId));
    }

    [Fact]
    public void Reihenfolge_der_Belege()
    {
        // 1 vor 2: Sprachname schlägt die Antwort auf ~HI
        var named = LanguageSuggestion.Suggest(new PrinterEvidence { CommandSets = [Mdns("EPL2")], ZplAnswered = true });
        Assert.Equal(PrinterLanguage.Epl2, named.Language);
        // 2 vor 3: Antwort auf ~HI schlägt den Hersteller (TSC → TSPL)
        var answer = LanguageSuggestion.Suggest(new PrinterEvidence { Descriptions = [Snmp("TSC Muster")], ZplAnswered = true });
        Assert.Equal((PrinterLanguage.Zpl, SuggestionConfidence.High), (answer.Language, answer.Confidence));
        // 3 vor 4
        var maker = LanguageSuggestion.Suggest(new PrinterEvidence { EnterpriseNumber = 43564 });
        Assert.Equal((PrinterLanguage.Tspl, SuggestionConfidence.Medium), (maker.Language, maker.Confidence));
        Assert.Equal(["TSC", "snmp"], maker.ReasonArgs);
        // 4
        var none = LanguageSuggestion.Suggest(PrinterEvidence.None);
        Assert.Equal((PrinterLanguage.Zpl, null, SuggestionConfidence.Low, LanguageSuggestion.ReasonNone), (none.Language, none.ProfileId, none.Confidence, none.ReasonCode));
    }

    [Fact]
    public void Hersteller_aus_Enterprise_Number_Beschreibung_und_Treiber()
    {
        // IANA: 10642 Zebra, 15865 cab, 2435 Brother
        Assert.Equal("Zebra", LanguageSuggestion.FindManufacturer(new PrinterEvidence { EnterpriseNumber = 10642 })?.Entry.Name);
        Assert.Equal("cab", LanguageSuggestion.FindManufacturer(new PrinterEvidence { EnterpriseNumber = 15865 })?.Entry.Name);
        Assert.Null(LanguageSuggestion.FindManufacturer(new PrinterEvidence { EnterpriseNumber = 99999999 }));
        // Laut Gerät zuerst: usb_MFG schlägt die Beschreibung
        var first = LanguageSuggestion.FindManufacturer(new PrinterEvidence { Manufacturers = [Mdns("Zebra Technologies")], Descriptions = [Snmp("cab Muster")] });
        Assert.Equal(("Zebra", EvidenceSource.Mdns), (first?.Entry.Name, first?.Source));
        // Hersteller und Modell zusammen ergeben den engeren Eintrag (Brother QL)
        var ql = LanguageSuggestion.Suggest(new PrinterEvidence { Manufacturers = [Mdns("Brother")], Descriptions = [Mdns("QL-999X")] });
        Assert.Equal((PrinterLanguage.BrotherQl, "brotherql-62mm"), (ql.Language, ql.ProfileId));
        // Enterprise Number Brother allein: kein QL und ohne ZPL-Beleg kein Emulationsprofil
        var brother = LanguageSuggestion.Suggest(new PrinterEvidence { EnterpriseNumber = 2435 });
        Assert.Equal((PrinterLanguage.Zpl, null, SuggestionConfidence.Low), (brother.Language, brother.ProfileId, brother.Confidence));
        // … mit gültiger Antwort auf ~HI (Beleg 2) das Profil der Nachbildung
        var brotherZpl = LanguageSuggestion.Suggest(new PrinterEvidence { EnterpriseNumber = 2435, ZplQueried = true, ZplAnswered = true });
        Assert.Equal((PrinterLanguage.Zpl, "brother-td-zpl", SuggestionConfidence.High), (brotherZpl.Language, brotherZpl.ProfileId, brotherZpl.Confidence));
    }

    [Fact]
    public void ZPL_Beleg_fuer_die_Kennung_SEC_043()
    {
        Assert.False(LanguageSuggestion.HasZplEvidence(PrinterEvidence.None));
        Assert.False(LanguageSuggestion.HasZplEvidence(new PrinterEvidence { EnterpriseNumber = 15865 }));
        Assert.False(LanguageSuggestion.HasZplEvidence(new PrinterEvidence { Descriptions = [Snmp("Brother QL-999X")] }));
        Assert.False(LanguageSuggestion.HasZplEvidence(new PrinterEvidence { Descriptions = [Snmp("Honeywell Muster")] }));
        Assert.False(LanguageSuggestion.HasZplEvidence(new PrinterEvidence { EnterpriseNumber = 10642, CommandSets = [Mdns("EPL2")] }));
        Assert.True(LanguageSuggestion.HasZplEvidence(new PrinterEvidence { EnterpriseNumber = 10642 }));
        Assert.True(LanguageSuggestion.HasZplEvidence(new PrinterEvidence { CommandSets = [Mdns("ZPL")] }));
        Assert.True(LanguageSuggestion.HasZplEvidence(new PrinterEvidence { EnterpriseNumber = 15865, CommandSets = [Mdns("ZPL")] }));
    }

    [Fact]
    public void Begruendung_in_der_Sprache_der_Oberflaeche()
    {
        var before = CultureInfo.CurrentUICulture;
        try
        {
            foreach (var culture in new[] { "en", "de", "es", "fr", "zh-Hans" })
            {
                CultureInfo.CurrentUICulture = CultureInfo.CurrentCulture = new CultureInfo(culture);
                var cab = LanguageSuggestion.Suggest(new PrinterEvidence { Descriptions = [Snmp("cab Muster")] });
                Assert.Equal(string.Format(CultureInfo.CurrentCulture, DiscoveryStrings.Discovery_Reason_Manufacturer, "cab", DiscoveryStrings.Discovery_Source_Snmp), cab.Reason);
                var cmd = LanguageSuggestion.Suggest(new PrinterEvidence { Descriptions = [Snmp("cab Muster")], CommandSets = [Mdns("ZPL")] });
                Assert.Contains("ZPL", cmd.Reason, StringComparison.Ordinal);
                Assert.Contains("cab", cmd.Reason, StringComparison.Ordinal);
                Assert.Equal(DiscoveryStrings.Discovery_Reason_None, LanguageSuggestion.Suggest(null).Reason);
            }
        }
        finally
        {
            CultureInfo.CurrentUICulture = before;
            CultureInfo.CurrentCulture = before;
        }
    }

    [Fact]
    public void Belege_zusammenfuehren()
    {
        var a = new PrinterEvidence { Manufacturers = [Mdns("cab")], ZplQueried = false };
        var b = new PrinterEvidence { CommandSets = [Mdns("ZPL")], ZplQueried = true, EnterpriseNumber = 15865 };
        var merged = a.Merge(b);
        Assert.Equal((1, 1, true, 15865L), (merged.Manufacturers.Count, merged.CommandSets.Count, merged.ZplQueried, merged.EnterpriseNumber));
        Assert.Same(a, a.Merge(null));
        Assert.Same(b, PrinterEvidence.None.Merge(b));
        Assert.Single(a.Merge(a).Manufacturers);
    }

    /// <summary>Alle Treiberwörter des Sprachkatalogs (§4.2) mit ihrer Sprache.</summary>
    public static TheoryData<string, PrinterLanguage> CatalogKeywords()
    {
        var data = new TheoryData<string, PrinterLanguage>();
        foreach (var info in PrinterLanguageCatalog.All)
            foreach (var keyword in info.DriverKeywords) data.Add(keyword, info.Language);
        return data;
    }

    /// <summary>
    /// Spezifikation 0.3 §4.2: Die Treiberwörter des Katalogs gelten auch für den Vorschlag (eine Regel für Oberfläche und
    /// Import) und stimmen für gedruckte Sprachen mit <see cref="PrinterProfiles.SuggestLanguage"/> überein.
    /// </summary>
    [Theory]
    [MemberData(nameof(CatalogKeywords))]
    public void Treiberwoerter_des_Katalogs(string keyword, PrinterLanguage language)
    {
        var driver = "Muster " + keyword + " 4/300";
        var suggestion = LanguageSuggestion.Suggest(new PrinterEvidence { DriverName = driver });
        Assert.Equal(language, suggestion.Language);
        Assert.Equal(LanguageSuggestion.ReasonDriver, suggestion.ReasonCode);
        Assert.NotEqual(SuggestionConfidence.Low, suggestion.Confidence);
        if (PrinterLanguageCatalog.IsImplemented(language)) Assert.Equal(PrinterProfiles.SuggestLanguage(driver), suggestion.Language);
    }

    /// <summary>
    /// Ein Treiberwort des Katalogs, das kein Sprachname ist (cab JScript ab C2: Gerätefamilie ohne Herstellername), ergibt
    /// die Sprache mit <see cref="SuggestionConfidence.Medium"/>, nicht ZPL.
    /// </summary>
    [LanguageImplementedFact("jscript")]
    public void Treiberwort_ohne_Sprachnamen_SQUIX()
    {
        var suggestion = LanguageSuggestion.Suggest(new PrinterEvidence { DriverName = "SQUIX Muster 4/300" });
        Assert.Equal((PrinterLanguage.Jscript, SuggestionConfidence.Medium, LanguageSuggestion.ReasonDriver),
            (suggestion.Language, suggestion.Confidence, suggestion.ReasonCode));
        // Ein ausdrücklicher Sprachname geht vor: cab-ZPL bleibt cab-ZPL
        var zpl = LanguageSuggestion.Suggest(new PrinterEvidence { DriverName = "cab SQUIX Muster ZPL" });
        Assert.Equal((PrinterLanguage.Zpl, "cab-zpl"), (zpl.Language, zpl.ProfileId));
    }
}
