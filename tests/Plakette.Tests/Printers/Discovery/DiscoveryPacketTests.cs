// SPDX-License-Identifier: MIT
using System.Text;
using Plakette.Core.Devices.Discovery;
using Plakette.Core.Devices.Profiles;
using Plakette.Core.Model;

namespace Plakette.Tests.Printers.Discovery;

/// <summary>
/// Spezifikation 0.3 §7 C6 Abnahme 2: selbst gebaute BER-Pakete (<c>sysObjectID</c> als OID, Fehlerstatus, abgeschnitten) und
/// mDNS-Pakete mit <c>usb_MFG</c>, <c>usb_MDL</c>, <c>usb_CMD</c> und <c>pdl</c>.
/// </summary>
public sealed class DiscoveryPacketTests
{
    [Fact]
    public void SNMP_sysObjectID_als_OID()
    {
        var message = Ber.Response(7, 0, 0,
        [
            (SnmpQuery.SysDescr, "Muster Etikettendrucker"),
            (SnmpQuery.SysObjectId, "oid:1.3.6.1.4.1.15865.1.2.300"),
        ]);
        var values = SnmpQuery.ParseResponse(message, 7);
        Assert.NotNull(values);
        Assert.Equal("1.3.6.1.4.1.15865.1.2.300", values[SnmpQuery.SysObjectId]);
        Assert.Equal(15865, SnmpQuery.EnterpriseNumber(values[SnmpQuery.SysObjectId]));
        Assert.Equal("Muster Etikettendrucker", values[SnmpQuery.SysDescr]);
    }

    [Theory]
    [InlineData("1.3.6.1.4.1.10642", 10642L)]
    [InlineData("1.3.6.1.4.1.2435.2.3", 2435L)]
    [InlineData("1.3.6.1.2.1.1.2", null)]
    [InlineData("1.3.6.1.4.1.", null)]
    [InlineData("1.3.6.1.4.1.x.1", null)]
    [InlineData(null, null)]
    public void Enterprise_Number_aus_sysObjectID(string? oid, long? expected) => Assert.Equal(expected, SnmpQuery.EnterpriseNumber(oid));

    [Fact]
    public void SNMP_Fehlerstatus_ist_kein_Beleg()
    {
        // noSuchName (2) für den ersten Wert: wie SNMP v1 bei einem fehlenden hrDeviceDescr.1
        var message = Ber.Response(9, 2, 1, [(SnmpQuery.HrDeviceDescr, null)]);
        Assert.Null(SnmpQuery.ParseResponse(message, 9));
        // andere Kennung
        Assert.Null(SnmpQuery.ParseResponse(Ber.Response(9, 0, 0, [(SnmpQuery.SysDescr, "x")]), 10));
    }

    [Fact]
    public void SNMP_abgeschnittene_Pakete_werfen_nie()
    {
        var message = Ber.Response(11, 0, 0, [(SnmpQuery.SysDescr, "cab Muster"), (SnmpQuery.SysObjectId, "oid:1.3.6.1.4.1.15865.1")]);
        for (int length = 0; length < message.Length; length++)
            Assert.Null(SnmpQuery.ParseResponse(message[..length], 11));
        Assert.NotNull(SnmpQuery.ParseResponse(message, 11));
        // Unsinnige Längen und Tags
        Assert.Null(SnmpQuery.ParseResponse([0x30, 0x84, 0xFF, 0xFF, 0xFF, 0xFF], 1));
        Assert.Null(SnmpQuery.ParseResponse([0x30, 0x03, 0x02, 0x01], 1));
        Assert.Null(SnmpQuery.ParseResponse([], 1));
    }

    [Theory]
    // Unterkennung über 32 Bit: 1.3.6.1.4.1.(2^32 + 15865).1 – darf nicht still zu cab (15865) werden
    [InlineData("2B06010401908080FB7901")]
    // Abgeschnitten: das letzte Byte kündigt ein weiteres an
    [InlineData("2B06010401FB")]
    [InlineData("2B0601040181")]
    // Nicht kürzestmöglich (führendes 80h, X.690 §8.19.2)
    [InlineData("2B0601040180FB79")]
    // Erste Unterkennung abgeschnitten bzw. leer
    [InlineData("88")]
    [InlineData("")]
    public void SNMP_ungueltige_OID_ist_kein_Beleg(string hex)
    {
        var message = Ber.Response(13, 0, 0, [(SnmpQuery.SysDescr, "Muster Etikettendrucker"), (SnmpQuery.SysObjectId, "oidhex:" + hex)]);
        var values = SnmpQuery.ParseResponse(message, 13);
        // Die übrigen Werte gelten weiter, die ungültige Kennung fehlt (kein Hersteller, keine Ausnahme)
        Assert.NotNull(values);
        Assert.Equal("Muster Etikettendrucker", values[SnmpQuery.SysDescr]);
        Assert.False(values.ContainsKey(SnmpQuery.SysObjectId));
        var evidence = new PrinterEvidence { EnterpriseNumber = SnmpQuery.EnterpriseNumber(values.GetValueOrDefault(SnmpQuery.SysObjectId)) };
        Assert.Null(evidence.EnterpriseNumber);
        Assert.Null(LanguageSuggestion.FindManufacturer(evidence));
    }

    [Theory]
    // X.690 §8.19.4: erste Unterkennung = X·40 + Y; bei X = 2 auch über 79 und mehrbytig
    [InlineData("883703", "2.999.3")]
    [InlineData("50", "2.0")]
    [InlineData("4F", "1.39")]
    [InlineData("00", "0.0")]
    [InlineData("2B06010401FB7901", "1.3.6.1.4.1.15865.1")]
    // Größte 32-Bit-Unterkennung
    [InlineData("2B8FFFFFFF7F", "1.3.4294967295")]
    public void SNMP_OID_nach_X690(string hex, string expected)
    {
        var values = SnmpQuery.ParseResponse(Ber.Response(14, 0, 0, [(SnmpQuery.SysObjectId, "oidhex:" + hex)]), 14);
        Assert.NotNull(values);
        Assert.Equal(expected, values[SnmpQuery.SysObjectId]);
    }

    [Fact]
    public void mDNS_TXT_mit_Hersteller_Modell_und_Befehlssaetzen()
    {
        var printers = MdnsQuery.Printers(MdnsQuery.Parse(Answer("Lager-3", ["usb_MFG=cab", "usb_MDL=Beispiel 4/300", "usb_CMD=JSCRIPT,ZPL", "pdl=application/octet-stream"])));
        var printer = Assert.Single(printers);
        Assert.Equal(("10.9.8.7", 9100, "Lager-3", "Beispiel 4/300"), (printer.Host, printer.Port, printer.Name!, printer.Model!));
        Assert.Equal("cab", printer.Manufacturer);
        Assert.Equal(["JSCRIPT", "ZPL", "application/octet-stream"], printer.CommandSets);
        // Hauptsprache des Herstellers unter den Befehlssätzen
        Assert.Equal((PrinterLanguage.Jscript, "jscript-4in", SuggestionConfidence.High), (printer.Suggestion.Language, printer.Suggestion.ProfileId, printer.Suggestion.Confidence));
    }

    [Fact]
    public void mDNS_cab_mit_ZPL_Beleg_ist_cab_zpl()
    {
        var printer = Assert.Single(MdnsQuery.Printers(MdnsQuery.Parse(Answer("Halle", ["ty=Muster 2", "usb_MFG=cab", "usb_CMD=ZPL"]))));
        Assert.Equal("Muster 2", printer.Model);
        Assert.Equal((PrinterLanguage.Zpl, "cab-zpl"), (printer.Suggestion.Language, printer.Suggestion.ProfileId));
        Assert.True(LanguageSuggestion.HasZplEvidence(printer.Evidence));
    }

    [Fact]
    public void mDNS_pdl_als_MIME_Typ_und_ohne_TXT()
    {
        var pdl = Assert.Single(MdnsQuery.Printers(MdnsQuery.Parse(Answer("A", ["pdl=application/vnd.example-zpl"]))));
        Assert.Equal((PrinterLanguage.Zpl, SuggestionConfidence.High), (pdl.Suggestion.Language, pdl.Suggestion.Confidence));
        var none = Assert.Single(MdnsQuery.Printers(MdnsQuery.Parse(Answer("B", []))));
        Assert.Equal((PrinterLanguage.Zpl, SuggestionConfidence.Low), (none.Suggestion.Language, none.Suggestion.Confidence));
        Assert.Null(none.Manufacturer);
        Assert.Empty(none.CommandSets);
    }

    [Fact]
    public void mDNS_abgeschnitten_wirft_nie()
    {
        var answer = Answer("C", ["usb_MFG=Zebra", "usb_CMD=ZPL"]);
        for (int length = 0; length < answer.Length; length++)
            _ = MdnsQuery.Printers(MdnsQuery.Parse(answer[..length]));
    }

    [Fact]
    public void Zusammenfuehren_staerkerer_Beleg_gewinnt()
    {
        var port = new DiscoveredPrinter("10.0.0.5", 9100, null, null, DiscoverySource.Port);
        var snmp = new DiscoveredPrinter("10.0.0.5", 9100, "LAGER", "cab Muster", DiscoverySource.Snmp)
        {
            Evidence = new PrinterEvidence { Descriptions = [new EvidenceText("cab Muster", EvidenceSource.Snmp)] },
        };
        var mdns = new DiscoveredPrinter("10.0.0.5", 9100, "Lager-mdns", null, DiscoverySource.Mdns)
        {
            Evidence = new PrinterEvidence { CommandSets = [new EvidenceText("ZPL", EvidenceSource.Mdns)] },
        };
        var merged = PrinterDiscovery.Merge(PrinterDiscovery.Merge(port, snmp), mdns);
        Assert.Equal(DiscoverySource.Port | DiscoverySource.Snmp | DiscoverySource.Mdns, merged.Sources);
        Assert.Equal("LAGER", merged.Name);
        Assert.Equal("cab", merged.Manufacturer);
        Assert.Equal((PrinterLanguage.Zpl, "cab-zpl", SuggestionConfidence.High), (merged.Suggestion.Language, merged.Suggestion.ProfileId, merged.Suggestion.Confidence));
        // Ohne den ZPL-Beleg bleibt cab JScript
        Assert.Equal(PrinterLanguage.Jscript, PrinterDiscovery.Merge(port, snmp).Suggestion.Language);
    }

    /// <summary>Antwort mit PTR, SRV, TXT und A für den Rohdaten-Dienst (eigener Aufbau nach RFC 1035/6763).</summary>
    internal static byte[] Answer(string instance, IReadOnlyList<string> txt)
    {
        var bytes = new List<byte> { 0, 0, 0x84, 0, 0, 0, 0, 4, 0, 0, 0, 0 };
        static byte[] Encoded(string name)
        {
            var list = new List<byte>();
            foreach (var label in name.Split('.'))
            {
                var data = Encoding.UTF8.GetBytes(label);
                list.Add((byte)data.Length);
                list.AddRange(data);
            }
            list.Add(0);
            return list.ToArray();
        }
        void Record(string name, int type, byte[] data)
        {
            bytes.AddRange(Encoded(name));
            bytes.AddRange([0, (byte)type, 0, 1, 0, 0, 0, 120, (byte)(data.Length >> 8), (byte)data.Length]);
            bytes.AddRange(data);
        }
        var service = instance + "._pdl-datastream._tcp.local";
        Record("_pdl-datastream._tcp.local", 12, Encoded(service));
        Record(service, 33, [0, 0, 0, 0, 0x23, 0x8C, .. Encoded("muster.local")]);
        var text = new List<byte>();
        foreach (var entry in txt)
        {
            var data = Encoding.UTF8.GetBytes(entry);
            text.Add((byte)data.Length);
            text.AddRange(data);
        }
        if (text.Count == 0) text.Add(0);
        Record(service, 16, text.ToArray());
        Record("muster.local", 1, [10, 9, 8, 7]);
        return bytes.ToArray();
    }
}
