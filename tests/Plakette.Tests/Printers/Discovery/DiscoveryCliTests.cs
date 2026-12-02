// SPDX-License-Identifier: MIT
using System.Net;
using System.Text.Json.Nodes;
using Plakette.Cli;
using Plakette.Core.Devices.Discovery;
using Plakette.Core.Devices.Profiles;
using Plakette.Core.Resources;
using Plakette.Tests.TestSupport;

namespace Plakette.Tests.Printers.Discovery;

/// <summary>
/// Spezifikation 0.3 §7 C6 Abnahme 5 und 7: <c>drucker-suchen</c>/<c>discover-printers</c> mit Sprache und Begründung hinten
/// in der Tab-Ausgabe, <c>--json</c> mit allen Feldern, <c>--zpl-alle</c>. Durchsucht wird nur 127.0.0.1 (Test-Haken in
/// <see cref="DeviceCommand"/>, im <c>finally</c> zurückgesetzt).
/// </summary>
public sealed class DiscoveryCliTests
{
    private static (int Exit, string Output, string Error) Run(TempFolder temp, int snmpPort, params string[] args)
    {
        var output = new StringWriter();
        var error = new StringWriter();
        DeviceCommand.DiscoveryAddresses = [IPAddress.Loopback];
        DeviceCommand.DiscoverySnmpPort = snmpPort;
        DeviceCommand.DiscoverySnmpTimeout = DiscoveryIdentityTests.SnmpWait;
        try
        {
            int exit = CommandLine.Run(args, new CliContext(output, error) { SettingsPath = temp.File("einstellungen.json") });
            return (exit, output.ToString(), error.ToString());
        }
        finally
        {
            DeviceCommand.DiscoveryAddresses = null;
            DeviceCommand.DiscoverySnmpPort = 161;
            DeviceCommand.DiscoverySnmpTimeout = TimeSpan.FromSeconds(1);
        }
    }

    private static SnmpSimulator CabAgent() => new(new Dictionary<string, string>
    {
        [SnmpQuery.SysDescr] = "cab Beispiel 4/300",
        [SnmpQuery.SysName] = "HALLE-1",
        [SnmpQuery.SysObjectId] = "oid:1.3.6.1.4.1.15865.1",
    });

    [Fact]
    public void Tab_Ausgabe_hat_Sprache_und_Begruendung_hinten()
    {
        using var temp = new TempFolder();
        using var raw = new RawPortSimulator();
        using var snmp = CabAgent();
        var (exit, output, error) = Run(temp, snmp.Port, "drucker-suchen", "--port", raw.Port.ToString(System.Globalization.CultureInfo.InvariantCulture), "--snmp");
        Assert.Equal(CommandLine.ExitOk, exit);
        var columns = Assert.Single(output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)).Split('\t');
        // Vorhandene Spalten unverändert: Adresse, Name, Modell
        Assert.Equal([$"127.0.0.1:{raw.Port}", "HALLE-1", "cab Beispiel 4/300"], columns[..3]);
        Assert.Equal("jscript", columns[3]);
        var expected = LanguageSuggestion.Suggest(new PrinterEvidence { Descriptions = [new EvidenceText("cab Beispiel 4/300", EvidenceSource.Snmp)] }).Reason;
        Assert.Equal(expected, columns[4]);
        Assert.Equal(5, columns.Length);
        Assert.Equal("", raw.Received);
        Assert.NotEmpty(error);
    }

    [Fact]
    public void Ohne_Beleg_bleiben_die_alten_Spalten_gleich()
    {
        using var temp = new TempFolder();
        using var raw = new RawPortSimulator();
        var (exit, output, _) = Run(temp, 161, "discover-printers", "--port", raw.Port.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal(CommandLine.ExitOk, exit);
        var columns = Assert.Single(output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)).Split('\t');
        Assert.Equal([$"127.0.0.1:{raw.Port}", "", "", "zpl"], columns[..4]);
        Assert.Equal("", raw.Received);
    }

    [Fact]
    public void JSON_mit_allen_Feldern()
    {
        using var temp = new TempFolder();
        using var raw = new RawPortSimulator();
        using var snmp = CabAgent();
        var (exit, output, _) = Run(temp, snmp.Port, "drucker-suchen", "--port", raw.Port.ToString(System.Globalization.CultureInfo.InvariantCulture), "--snmp", "--json");
        Assert.Equal(CommandLine.ExitOk, exit);
        var json = JsonNode.Parse(output)!;
        Assert.Equal("discover-printers", (string?)json["command"]);
        Assert.Equal(1, (int?)json["result"]!["count"]);
        var printer = json["result"]!["printers"]![0]!;
        Assert.Equal("jscript", (string?)printer["language"]);
        Assert.Equal("jscript-4in", (string?)printer["profileId"]);
        Assert.Equal("medium", (string?)printer["confidence"]);
        Assert.False(string.IsNullOrEmpty((string?)printer["reason"]));
        Assert.Equal("manufacturer", (string?)printer["reasonCode"]);
        Assert.Equal("cab", (string?)printer["manufacturer"]);
        Assert.Equal($"127.0.0.1:{raw.Port}", (string?)printer["address"]);
        Assert.Equal("HALLE-1", (string?)printer["name"]);
        Assert.False((bool?)printer["identityQueried"]);
        Assert.Contains("snmp", printer["sources"]!.AsArray().Select(s => (string?)s));
        Assert.Empty(printer["commandSets"]!.AsArray());
        Assert.Equal("", raw.Received);
    }

    [Theory]
    [InlineData("discover-printers", "--json", "--unbekannt")]
    [InlineData("drucker-suchen", "--port", "0", "--json")]
    [InlineData("discover-printers", "--json", "--port")]
    public void Falscher_Aufruf_mit_json_antwortet_als_JSON(params string[] args)
    {
        using var temp = new TempFolder();
        var (exit, output, error) = Run(temp, 161, args);
        Assert.Equal(CommandLine.ExitError, exit);
        Assert.Equal("", error);
        var json = JsonNode.Parse(output)!;
        Assert.Equal("discover-printers", (string?)json["command"]);
        Assert.Equal("error", (string?)json["status"]);
        Assert.Equal("usage", (string?)json["messages"]![0]!["code"]);
        Assert.Equal(CommandLine.ExitError, (int)json["exitCode"]!);
    }

    [Fact]
    public void Falscher_Aufruf_ohne_json_bleibt_Text()
    {
        using var temp = new TempFolder();
        var (exit, output, error) = Run(temp, 161, "discover-printers", "--unbekannt");
        Assert.Equal(CommandLine.ExitError, exit);
        Assert.Equal("", output);
        Assert.Contains("--unbekannt", error);
    }

    [Fact]
    public void MDNS_mit_cab_und_usb_CMD_ZPL_wird_cab_zpl()
    {
        using var temp = new TempFolder();
        using var raw = new RawPortSimulator("SIM-CLI-CAB");
        // mDNS-Treffer wie aus den TXT-Feldern usb_MFG=cab, usb_CMD=ZPL; die Suche fragt nie das echte Netz
        var mdns = new DiscoveredPrinter("127.0.0.1", raw.Port, "Halle-3", "Beispiel 4", DiscoverySource.Mdns)
        {
            Evidence = new PrinterEvidence
            {
                Manufacturers = [new EvidenceText("cab", EvidenceSource.Mdns)],
                CommandSets = [new EvidenceText("ZPL", EvidenceSource.Mdns)],
            },
        };
        DeviceCommand.DiscoveryMdns = _ => Task.FromResult<IReadOnlyList<DiscoveredPrinter>>([mdns]);
        try
        {
            var (exit, output, _) = Run(temp, 161, "discover-printers", "--port", raw.Port.ToString(System.Globalization.CultureInfo.InvariantCulture), "--mdns", "--json");
            Assert.Equal(CommandLine.ExitOk, exit);
            // ZPL-Beleg aus usb_CMD: ~HI geht an das Gerät, der Vorschlag ist dennoch Beleg 1 (Befehlssatz)
            Assert.Equal("~HI", raw.Received);
            var json = JsonNode.Parse(output)!;
            Assert.Equal(1, (int?)json["result"]!["count"]);
            var printer = json["result"]!["printers"]![0]!;
            Assert.Equal(["ZPL"], printer["commandSets"]!.AsArray().Select(s => (string?)s));
            Assert.Equal("cab", (string?)printer["manufacturer"]);
            Assert.Equal(("zpl", "cab-zpl", "high", LanguageSuggestion.ReasonCommandSet), ((string?)printer["language"], (string?)printer["profileId"], (string?)printer["confidence"], (string?)printer["reasonCode"]));
            Assert.True((bool?)printer["identityQueried"]);
            Assert.Contains("mdns", printer["sources"]!.AsArray().Select(s => (string?)s));
            Assert.Equal("Halle-3", (string?)printer["name"]);
        }
        finally
        {
            DeviceCommand.DiscoveryMdns = null;
        }
    }

    [Fact]
    public void ZPL_alle_sendet_HI_an_jedes_Geraet()
    {
        using var temp = new TempFolder();
        using var raw = new RawPortSimulator("SIM-CLI");
        var (exit, output, _) = Run(temp, 161, "drucker-suchen", "--port", raw.Port.ToString(System.Globalization.CultureInfo.InvariantCulture), "--zpl-alle", "--json");
        Assert.Equal(CommandLine.ExitOk, exit);
        Assert.Equal("~HI", raw.Received);
        var printer = JsonNode.Parse(output)!["result"]!["printers"]![0]!;
        Assert.Equal(("zpl", "high", "zplAnswer", true), ((string?)printer["language"], (string?)printer["confidence"], (string?)printer["reasonCode"], (bool?)printer["identityQueried"]));

        using var raw2 = new RawPortSimulator();
        Assert.Equal(CommandLine.ExitOk, Run(temp, 161, "discover-printers", "--port", raw2.Port.ToString(System.Globalization.CultureInfo.InvariantCulture), "--query-zpl-all").Exit);
        Assert.Equal("~HI", raw2.Received);
    }

    [Fact]
    public void Hilfe_nennt_die_neuen_Optionen()
    {
        using var temp = new TempFolder();
        var (exit, output, _) = Run(temp, 161, "drucker-suchen", "--hilfe");
        Assert.Equal(CommandLine.ExitOk, exit);
        Assert.Contains("--zpl-alle", output, StringComparison.Ordinal);
        Assert.Contains("--query-zpl-all", output, StringComparison.Ordinal);
        Assert.Contains("--json", output, StringComparison.Ordinal);
        // Die neuen Optionen und ihre Erklärung stehen direkt beim Befehl drucker-suchen, vor drucker-abfragen und vor dem
        // Hinweis zur seriellen Eingabe (C13)
        int search = output.IndexOf("drucker-suchen|discover-printers", StringComparison.Ordinal);
        int options = output.IndexOf("--query-zpl-all", StringComparison.Ordinal);
        int explanation = output.IndexOf(DiscoveryStrings.Discovery_Cli_Help.Trim(), StringComparison.Ordinal);
        int query = output.IndexOf("drucker-abfragen|query-printer", StringComparison.Ordinal);
        Assert.True(search >= 0 && search < options && options < explanation && explanation < query, output);
    }

    [Fact]
    public void Steuerzeichen_vom_Geraet_erreichen_das_Terminal_nicht()
    {
        using var temp = new TempFolder();
        using var raw = new RawPortSimulator();
        using var snmp = new SnmpSimulator(new Dictionary<string, string>
        {
            [SnmpQuery.SysDescr] = "cab\u001b[31m Muster\u0007\u009b2J",
            [SnmpQuery.SysName] = "HALLE\u001b]0;Titel\u0007-1\ttab",
            [SnmpQuery.SysObjectId] = "oid:1.3.6.1.4.1.15865.1",
        });
        var (exit, output, _) = Run(temp, snmp.Port, "drucker-suchen", "--port", raw.Port.ToString(System.Globalization.CultureInfo.InvariantCulture), "--snmp");
        Assert.Equal(CommandLine.ExitOk, exit);
        var line = Assert.Single(output.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries));
        // Nur die Tabulatoren zwischen den Spalten bleiben; ESC, BEL, CSI (9Bh) und Tabulatoren im Text werden zu Leerzeichen
        Assert.DoesNotContain(line, c => char.IsControl(c) && c != '\t');
        var columns = line.Split('\t');
        Assert.Equal(5, columns.Length);
        Assert.Equal("HALLE ]0;Titel -1 tab", columns[1]);
        Assert.Equal("cab [31m Muster  2J", columns[2]);
    }

    [Theory]
    [InlineData("a\u001bb\u0085c\u007fd\te\rf\ng", "a b c d e f g")]
    [InlineData("cab JScript", "cab JScript")]
    [InlineData("", "")]
    public void Zelle_ohne_Steuerzeichen(string text, string expected) => Assert.Equal(expected, DeviceCommand.Cell(text));
}
