// SPDX-License-Identifier: MIT
using System.Net;
using Plakette.Core.Devices.Discovery;
using Plakette.Core.Devices.Profiles;
using Plakette.Core.Model;

namespace Plakette.Tests.Printers.Discovery;

/// <summary>
/// Spezifikation 0.3 §7 C6 Abnahme 3 und 7, SEC-043: <c>~HI</c> geht nur an Geräte mit einem Beleg auf ZPL. Die Simulatoren
/// zählen die empfangenen Bytes; durchsucht wird nur 127.0.0.1 (<see cref="DiscoveryOptions.Addresses"/>), SNMP geht an
/// den eigenen Simulator (<see cref="DiscoveryOptions.SnmpPort"/>), mDNS nie ins Netz (<see cref="DiscoveryOptions.MdnsBrowse"/>).
/// </summary>
public sealed class DiscoveryIdentityTests
{
    private static Dictionary<string, string> Snmp(string description, string objectId) => new()
    {
        [SnmpQuery.SysDescr] = description,
        [SnmpQuery.SysName] = "LAGER-7",
        [SnmpQuery.SysObjectId] = "oid:" + objectId,
    };

    /// <summary>Großzügige Wartezeit auf den SNMP-Simulator (ausgelastete Testrechner).</summary>
    internal static readonly TimeSpan SnmpWait = TimeSpan.FromSeconds(15);

    private static Task<IReadOnlyList<DiscoveredPrinter>> Discover(RawPortSimulator raw, Func<DiscoveryOptions, DiscoveryOptions>? adjust = null)
    {
        var options = new DiscoveryOptions { Addresses = [IPAddress.Loopback], Port = raw.Port, ConnectTimeout = TimeSpan.FromSeconds(2) };
        return PrinterDiscovery.DiscoverAsync(adjust?.Invoke(options) ?? options, null, CancellationToken.None);
    }

    [Fact]
    public async Task Standard_ohne_mDNS_und_SNMP_sendet_kein_HI()
    {
        using var raw = new RawPortSimulator();
        var printer = Assert.Single(await Discover(raw));
        Assert.Equal("", raw.Received);
        Assert.False(printer.Evidence.ZplQueried);
        Assert.Equal((PrinterLanguage.Zpl, SuggestionConfidence.Low, LanguageSuggestion.ReasonNone),
            (printer.Suggestion.Language, printer.Suggestion.Confidence, printer.Suggestion.ReasonCode));
        Assert.False(printer.Sources.HasFlag(DiscoverySource.Zpl));
    }

    [Fact]
    public async Task Mit_ZPL_alle_geht_HI_an_jedes_Geraet()
    {
        using var raw = new RawPortSimulator();
        var printer = Assert.Single(await Discover(raw, o => new DiscoveryOptions
        {
            Addresses = o.Addresses, Port = o.Port, ConnectTimeout = o.ConnectTimeout, QueryZplAll = true,
        }));
        Assert.Equal("~HI", raw.Received);
        Assert.True(printer.Evidence.ZplQueried);
        Assert.Equal(("SIM-ZPL-1", PrinterLanguage.Zpl, SuggestionConfidence.High), (printer.Model, printer.Suggestion.Language, printer.Suggestion.Confidence));
    }

    [Fact]
    public async Task cab_ueber_SNMP_bekommt_kein_HI_und_JScript()
    {
        using var raw = new RawPortSimulator();
        // IANA 15865 = cab; das Modell ist erfunden
        using var snmp = new SnmpSimulator(Snmp("cab Beispiel 4/300", "1.3.6.1.4.1.15865.1.4"));
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var printer = Assert.Single(await Discover(raw, o => new DiscoveryOptions
        {
            Addresses = o.Addresses, Port = o.Port, ConnectTimeout = o.ConnectTimeout, UseSnmp = true, SnmpPort = snmp.Port, SnmpTimeout = SnmpWait,
        }));
        Assert.Equal("", raw.Received);
        Assert.False(printer.Evidence.ZplQueried);
        Assert.Equal(("LAGER-7", "cab Beispiel 4/300", "cab"), (printer.Name, printer.Model, printer.Manufacturer));
        Assert.Equal((PrinterLanguage.Jscript, "jscript-4in", SuggestionConfidence.Medium), (printer.Suggestion.Language, printer.Suggestion.ProfileId, printer.Suggestion.Confidence));
        // Zwei Anfragen: Systemgruppe, dann hrDeviceDescr.1 (fehlt → Fehlerstatus, kein Absturz, kein Warten bis zum Zeitlimit)
        Assert.Equal(2, snmp.Requests);
        Assert.True(clock.Elapsed < SnmpWait, $"Suche dauerte {clock.Elapsed}");
    }

    [Fact]
    public async Task Zebra_ueber_SNMP_bekommt_HI()
    {
        using var raw = new RawPortSimulator("SIM-ZEBRA");
        // IANA 10642 = Zebra; Beschreibung ohne Herstellernamen
        using var snmp = new SnmpSimulator(Snmp("Muster 203dpi", "1.3.6.1.4.1.10642.1.1"));
        var printer = Assert.Single(await Discover(raw, o => new DiscoveryOptions
        {
            Addresses = o.Addresses, Port = o.Port, ConnectTimeout = o.ConnectTimeout, UseSnmp = true, SnmpPort = snmp.Port, SnmpTimeout = SnmpWait,
        }));
        Assert.Equal("~HI", raw.Received);
        Assert.True(printer.Sources.HasFlag(DiscoverySource.Zpl));
        Assert.Equal((PrinterLanguage.Zpl, SuggestionConfidence.High, LanguageSuggestion.ReasonZplAnswer), (printer.Suggestion.Language, printer.Suggestion.Confidence, printer.Suggestion.ReasonCode));
        Assert.Equal("SIM-ZEBRA", printer.Suggestion.ReasonArgs[0]);
    }

    [Fact]
    public async Task hrDeviceDescr_ergaenzt_die_Beschreibung()
    {
        using var raw = new RawPortSimulator();
        using var snmp = new SnmpSimulator(new Dictionary<string, string>
        {
            [SnmpQuery.SysDescr] = "Netzwerkkarte 2.1",
            [SnmpQuery.SysName] = "B",
            [SnmpQuery.SysObjectId] = "oid:1.3.6.1.4.1.99999999.1",
            [SnmpQuery.HrDeviceDescr] = "TSC Muster-2",
        });
        var printer = Assert.Single(await Discover(raw, o => new DiscoveryOptions
        {
            Addresses = o.Addresses, Port = o.Port, ConnectTimeout = o.ConnectTimeout, UseSnmp = true, SnmpPort = snmp.Port, SnmpTimeout = SnmpWait,
        }));
        Assert.Equal("", raw.Received);
        Assert.Equal((PrinterLanguage.Tspl, "tspl"), (printer.Suggestion.Language, printer.Suggestion.ProfileId));
    }

    [Fact]
    public async Task cab_mit_usb_CMD_ZPL_ueber_mDNS_wird_cab_zpl()
    {
        using var raw = new RawPortSimulator("SIM-CAB-ZPL");
        var mdns = new DiscoveredPrinter("127.0.0.1", raw.Port, "Halle-2", "Beispiel 4", DiscoverySource.Mdns)
        {
            Evidence = new PrinterEvidence
            {
                Manufacturers = [new EvidenceText("cab", EvidenceSource.Mdns)],
                CommandSets = [new EvidenceText("ZPL", EvidenceSource.Mdns)],
            },
        };
        var printer = Assert.Single(await Discover(raw, o => new DiscoveryOptions
        {
            Addresses = o.Addresses, Port = o.Port, ConnectTimeout = o.ConnectTimeout, UseMdns = true,
            MdnsBrowse = _ => Task.FromResult<IReadOnlyList<DiscoveredPrinter>>([mdns]),
        }));
        Assert.Equal("~HI", raw.Received);
        Assert.Equal((PrinterLanguage.Zpl, "cab-zpl", SuggestionConfidence.High), (printer.Suggestion.Language, printer.Suggestion.ProfileId, printer.Suggestion.Confidence));
        Assert.Equal("Halle-2", printer.Name);
    }

    [Fact]
    public async Task Brother_QL_ueber_mDNS_bekommt_kein_HI()
    {
        using var raw = new RawPortSimulator();
        var mdns = new DiscoveredPrinter("127.0.0.1", raw.Port, "Buero", null, DiscoverySource.Mdns)
        {
            Evidence = new PrinterEvidence
            {
                Manufacturers = [new EvidenceText("Brother", EvidenceSource.Mdns)],
                Descriptions = [new EvidenceText("QL-999X", EvidenceSource.Mdns)],
            },
        };
        var printer = Assert.Single(await Discover(raw, o => new DiscoveryOptions
        {
            Addresses = o.Addresses, Port = o.Port, ConnectTimeout = o.ConnectTimeout, UseMdns = true,
            MdnsBrowse = _ => Task.FromResult<IReadOnlyList<DiscoveredPrinter>>([mdns]),
        }));
        Assert.Equal("", raw.Received);
        Assert.Equal((PrinterLanguage.BrotherQl, "brotherql-62mm"), (printer.Suggestion.Language, printer.Suggestion.ProfileId));
    }
}
