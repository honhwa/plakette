// SPDX-License-Identifier: MIT
using System.Globalization;
using Plakette.Core.Devices.Profiles;
using Plakette.Core.Model;
using Plakette.Core.Printing;
using Plakette.Core.Printing.Languages;
using Plakette.Core.Resources;
using static Plakette.Tests.Printing.Languages.Emulation.EmulationTestSupport;

namespace Plakette.Tests.Printing.Languages.Emulation;

/// <summary>
/// Spezifikation 0.3 §7 C5: die Profile für die Emulationen anderer Hersteller – feste Kennungen, Sprache, Hinweis in fünf
/// Sprachen, „nicht an echten Druckern geprüft“ (nur im Profil, nicht auf der Karte), öffentliche Quelle, nur
/// eingeschränkte Fähigkeiten, Befehlslisten von cab und Brother, Werte des Profils zpl-4in bzw. dpl.
/// </summary>
public sealed class EmulationProfileTests
{
    private static readonly string[] s_cultures = ["en", "de", "es", "fr", "zh-Hans"];

    [Fact]
    public void Alle_Profile_des_Vertrags_stehen_im_Katalog_nach_den_Profilen_aus_0_2()
    {
        var emulations = PrinterProfiles.All.Where(p => p.Notes is { } n && ProfileIds.Contains(p.Id)).Select(p => p.Id).ToList();
        Assert.Equal(ProfileIds, emulations);
        foreach (var id in ProfileIds)
        {
            var profile = Profile(id);
            Assert.Equal(id == "honeywell-dsim" ? PrinterLanguage.Dpl : PrinterLanguage.Zpl, profile.Language);
            Assert.True(profile.Notes!.NotCheckedOnHardware, id);
            // Auswahl auf der Druckerkarte: alle Profile der Sprache
            Assert.Contains(PrinterProfiles.All.Where(p => p.Language == profile.Language), p => p.Id == id);
        }
        // Das Standardprofil der Sprache bleibt das aus 0.2
        Assert.Equal("zpl-4in", PrinterProfiles.For(new PrinterDefinition("z", "Z", PrinterKind.Network, "127.0.0.1")).Id);
        Assert.Equal("dpl", PrinterProfiles.For(new PrinterDefinition("d", "D", PrinterKind.Network, "127.0.0.1") { Language = PrinterLanguage.Dpl }).Id);
    }

    [Fact]
    public void Namen_und_Hinweise_in_fuenf_Sprachen()
    {
        var before = CultureInfo.CurrentUICulture;
        try
        {
            foreach (var culture in s_cultures)
            {
                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
                foreach (var id in ProfileIds)
                {
                    var profile = Profile(id);
                    Assert.False(string.IsNullOrWhiteSpace(profile.DisplayName), id);
                    Assert.NotEqual(id, profile.DisplayName);
                    var hint = profile.Notes!.Hint!.Invoke();
                    Assert.False(string.IsNullOrWhiteSpace(hint), id);
                    // Der Hinweis nennt die Emulation bzw. den Modus des Herstellers
                    Assert.Contains(id switch
                    {
                        "cab-zpl" => "ZPL",
                        "honeywell-zsim" => "ZSim",
                        "honeywell-dsim" => "DSim",
                        "brother-td-zpl" => "P-touch",
                        "bixolon-bplz" => "BPL-Z",
                        "godex-gzpl" => "GZPL",
                        "citizen-zpl" => "ZPL",
                        "toshiba-ba400-zpl" => "ZPL",
                        "sato-szpl" => "SZPL",
                        _ => "ZGL",
                    }, hint, StringComparison.Ordinal);
                }
                // cab: nur die Generation X4, ältere Geräte mit cab JScript
                Assert.Contains("SQUIX", Profile("cab-zpl").Notes!.Hint!(), StringComparison.Ordinal);
                Assert.Contains("JScript", Profile("cab-zpl").Notes!.Hint!(), StringComparison.Ordinal);
                Assert.Contains("5.35", Profile("cab-zpl").Notes!.Hint!(), StringComparison.Ordinal);
            }
        }
        finally
        {
            CultureInfo.CurrentUICulture = before;
        }
    }

    /// <summary>§7 C5 Abnahme 4: jede Quelle nennt eine öffentliche Quelle des Herstellers (Hersteller, Titel), keine Treiber.</summary>
    [Fact]
    public void Jede_Quelle_nennt_eine_oeffentliche_Herstellerquelle()
    {
        foreach (var id in ProfileIds)
        {
            var source = Profile(id).Notes!.Source;
            string maker = id switch
            {
                "cab-zpl" => "cab",
                "honeywell-zsim" or "honeywell-dsim" => "Honeywell",
                "brother-td-zpl" => "Brother",
                "bixolon-bplz" => "Bixolon",
                "godex-gzpl" => "Godex",
                "citizen-zpl" => "Citizen",
                "toshiba-ba400-zpl" => "Toshiba",
                "sato-szpl" => "SATO",
                _ => "Printronix Auto ID",
            };
            Assert.StartsWith(maker + ":", source, StringComparison.Ordinal);
            Assert.Matches("(data sheet|spec sheet|brochure|Manual|Command Reference)", source);
            Assert.DoesNotContain("driver", source, StringComparison.OrdinalIgnoreCase);
        }
        Assert.Contains("ZPL Emulation Manual, edition 09/2026", Profile("cab-zpl").Notes!.Source, StringComparison.Ordinal);
        Assert.Contains("P-touch Template 2.0 Command Reference, version 4.00", Profile("brother-td-zpl").Notes!.Source, StringComparison.Ordinal);
    }

    [Fact]
    public void Faehigkeiten_nur_eingeschraenkt()
    {
        foreach (var id in ProfileIds)
        {
            var profile = Profile(id);
            var notes = profile.Notes!;
            // Profile schränken nur ein (§4.4)
            Assert.NotEqual(true, notes.CompressedGraphics);
            Assert.NotEqual(true, notes.Query);
            Assert.NotEqual(true, notes.Rfid);
            Assert.NotEqual(true, notes.PrinterCounters);
            // Keine Emulation bekommt komprimierte Grafik (keine Befehlsliste nennt Z64/ACS ausdrücklich)
            Assert.False(profile.CompressedGraphics, id);
            bool list = id is "cab-zpl" or "brother-td-zpl";
            Assert.Equal(list, notes.SupportedZplCommands is not null);
            if (!list)
            {
                // Ohne Befehlsliste: keine Statusabfrage, kein RFID, keine Druckerzähler
                Assert.False(profile.Query, id);
                Assert.False(profile.Rfid, id);
                Assert.False(profile.PrinterCounters, id);
            }
        }
        // Die Befehlslisten nennen ~HS bzw. ^RF ausdrücklich: Abfrage bei cab und Brother, RFID nur bei cab
        Assert.True(Profile("cab-zpl").Query);
        Assert.True(Profile("brother-td-zpl").Query);
        Assert.True(Profile("cab-zpl").Rfid);
        Assert.False(Profile("brother-td-zpl").Rfid);
        Assert.True(Profile("cab-zpl").PrinterCounters);
        Assert.True(Profile("brother-td-zpl").PrinterCounters);
    }

    [Fact]
    public void Brother_laesst_die_Geschwindigkeit_aus()
    {
        Assert.Equal(["setup.speedIps"], Profile("brother-td-zpl").Notes!.OmittedSettings);
        foreach (var id in ProfileIds.Where(i => i != "brother-td-zpl")) Assert.Empty(Profile(id).Notes!.OmittedSettings);
    }

    [Fact]
    public void Befehlslisten_nach_den_oeffentlichen_Referenzen()
    {
        var brother = Profile("brother-td-zpl").Notes!.SupportedZplCommands!;
        var cab = Profile("cab-zpl").Notes!.SupportedZplCommands!;
        foreach (var list in new[] { brother, cab })
        {
            Assert.Equal(list.Count, list.Distinct(StringComparer.Ordinal).Count());
            Assert.All(list, c => Assert.Matches(@"^[\^~][A-Z0-9@]{1,2}$", c));
            // Was jeder ZPL-Auftrag von Plakette braucht
            foreach (var basic in new[] { "^XA", "^XZ", "^CI", "^PW", "^LL", "^LH", "^MN", "^PO", "^FO", "^FD", "^FS", "^FH", "^GB", "^GF", "^A", "^A@", "^PQ", "~SD", "^BY", "^BC" })
                Assert.Contains(basic, list);
        }
        // Brother: Kapitel 11 nennt diese Befehle nicht (§7 C5 Tabelle)
        foreach (var missing in new[] { "^PR", "^PP", "^PH", "^XB", "^SO", "^BP", "^RF", "^RS", "~DU" })
            Assert.DoesNotContain(missing, brother);
        // cab: „Command ignored“ bzw. „Barcode not implemented“ stehen nicht in der Liste
        foreach (var missing in new[] { "^B1", "^B4", "^B5", "^BI", "^BJ", "^BK", "^BL", "^BT", "^SF", "^RR", "^HW", "^CC", "^CT", "^JS" })
            Assert.DoesNotContain(missing, cab);
        foreach (var present in new[] { "^BP", "^PR", "^PP", "^PH", "^XB", "^SO", "^SN", "^FC", "^RF", "^RS", "^RW", "^RL", "~HS", "~HI", "~DU", "~DG", "^XG" })
            Assert.Contains(present, cab);
    }

    [Fact]
    public void Masse_wie_die_Profile_aus_0_2()
    {
        var zpl = Profile("zpl-4in");
        var dpl = Profile("dpl");
        foreach (var id in ProfileIds)
        {
            var profile = Profile(id);
            var reference = profile.Language == PrinterLanguage.Dpl ? dpl : zpl;
            Assert.Equal(reference.Resolutions, profile.Resolutions);
            Assert.Equal(reference.MaxPrintWidthMm, profile.MaxPrintWidthMm);
            Assert.Equal(reference.MaxLabelLengthMm, profile.MaxLabelLengthMm);
            Assert.Equal(reference.MaxQuantity, profile.MaxQuantity);
            Assert.Equal(reference.Fonts.Select(f => f.Name), profile.Fonts.Select(f => f.Name));
        }
    }

    [Fact]
    public void Einschraenkungen_nur_bei_Profilen_mit_Befehlsliste()
    {
        Assert.NotEmpty(PrinterProfiles.EmulationRestrictions("cab-zpl"));
        Assert.NotEmpty(PrinterProfiles.EmulationRestrictions("brother-td-zpl"));
        foreach (var id in ProfileIds.Where(i => i is not ("cab-zpl" or "brother-td-zpl")))
            Assert.Empty(PrinterProfiles.EmulationRestrictions(id));
        Assert.Empty(PrinterProfiles.EmulationRestrictions("zpl-4in"));
        Assert.Empty(PrinterProfiles.EmulationRestrictions(null));
        // Jede Einschränkung betrifft einen Befehl der Liste ihres Profils
        foreach (var id in new[] { "cab-zpl", "brother-td-zpl" })
            Assert.All(PrinterProfiles.EmulationRestrictions(id), r => Assert.Contains(r.Command, Profile(id).Notes!.SupportedZplCommands!));
    }

    [Fact]
    public void Druckerkarte_zeigt_Hinweis_und_Quelle_ohne_Pruefstand()
    {
        foreach (var id in ProfileIds)
        {
            var profile = Profile(id);
            var notes = Plakette.UI.Devices.DeviceUi.Notes(profile);
            Assert.Contains(profile.Notes!.Hint!(), notes, StringComparison.Ordinal);
            // Spezifikation 0.3 §7 C16c: kein Hinweis „nicht an echten Druckern geprüft“ in der App (nur in der Doku)
            Assert.DoesNotContain("echten Druckern", notes, StringComparison.Ordinal);
            Assert.Contains(profile.Notes.Source, notes, StringComparison.Ordinal);
            // Fähigkeiten ohne „komprimierte Grafik“
            Assert.DoesNotContain(DeviceStrings.Device_Cap_Compressed, Plakette.UI.Devices.DeviceUi.Capabilities(profile), StringComparison.Ordinal);
        }
    }
}
