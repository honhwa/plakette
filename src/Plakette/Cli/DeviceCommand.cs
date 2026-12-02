// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Text.Json.Nodes;
using Plakette.Core.Data;
using Plakette.Core.Devices;
using Plakette.Core.Devices.Discovery;
using Plakette.Core.Devices.Profiles;
using Plakette.Core.Devices.Serial;
using Plakette.Core.Model;
using Plakette.Core.Printing;
using Plakette.Core.Resources;
using Plakette.Core.Settings;

namespace Plakette.Cli;

/// <summary>
/// B17: Befehle für Druckwege und Geräte – <c>drucker-suchen</c>/<c>discover-printers</c> (Suche im Netz, Port 9100, auf
/// Wunsch <c>--mdns</c>, <c>--snmp</c>) und <c>drucker-abfragen</c>/<c>query-printer</c> (Kennung, Zustand, Schriften eines
/// ZPL-Netzwerkdruckers); dazu das Lesen serieller Eingaben vor <c>drucken</c>.
/// </summary>
internal static class DeviceCommand
{
    /// <summary>Serielle Ports (Tests: Simulator).</summary>
    internal static ISerialPorts SerialPorts { get; set; } = SystemSerialPorts.Instance;

    /// <summary>Die Hilfe der Befehle.</summary>
    /// <remarks>Die Erklärung der Ausgabe und der Optionen der Druckersuche (C6) steht direkt unter <c>drucker-suchen</c>.</remarks>
    internal static string Help() => Format(DeviceStrings.Device_Cli_Help, CommandLine.CommandName, DiscoveryStrings.Discovery_Cli_Help);

    /// <summary>Führt den Befehl aus; Exitcode 0 oder 3.</summary>
    public static int Run(string command, IReadOnlyList<string> args, CliContext context)
    {
        if (args.Any(CommandLine.IsHelpWord))
        {
            context.Output.WriteLine(Help());
            return CommandLine.ExitOk;
        }
        if (command is not ("drucker-suchen" or "discover-printers")) return Query(args, context);
        // Mit --json auch ein falscher Aufruf als ein JSON-Objekt auf stdout, nichts auf stderr (wie B14Commands)
        bool json = args.Any(a => a.Trim().Equals("--json", StringComparison.OrdinalIgnoreCase));
        try
        {
            return Discover(args, context);
        }
        catch (UsageException ex) when (json)
        {
            var response = new Batch.CliResponse("discover-printers", json: true, context);
            response.Error(Batch.CliCodes.Usage, ex.Message + (ex.Usage is null ? "" : Environment.NewLine + ex.Usage));
            return response.Finish(CommandLine.ExitError);
        }
    }

    /// <summary>Nur Tests: die durchsuchten Adressen; null = die eigenen Netze.</summary>
    internal static IReadOnlyList<System.Net.IPAddress>? DiscoveryAddresses { get; set; }

    /// <summary>Nur Tests: SNMP-Port der Suche (Simulator).</summary>
    internal static int DiscoverySnmpPort { get; set; } = 161;

    /// <summary>Nur Tests: Wartezeit je SNMP-Anfrage der Suche.</summary>
    internal static TimeSpan DiscoverySnmpTimeout { get; set; } = TimeSpan.FromSeconds(1);

    /// <summary>Nur Tests: mDNS-Treffer statt einer Anfrage ins Netz; null = mDNS über das Netz.</summary>
    internal static Func<CancellationToken, Task<IReadOnlyList<DiscoveredPrinter>>>? DiscoveryMdns { get; set; }

    /// <summary>
    /// <c>drucker-suchen</c>/<c>discover-printers</c>. Spezifikation 0.3 §7 C6 Nr. 8: Jede Zeile hat hinten die Spalten Sprache
    /// (Kürzel wie „jscript“) und Begründung (vorhandene Spalten unverändert); <c>--json</c> gibt alle Felder aus;
    /// <c>--zpl-alle</c>/<c>--query-zpl-all</c> sendet <c>~HI</c> an jedes gefundene Gerät (SEC-043).
    /// </summary>
    private static int Discover(IReadOnlyList<string> args, CliContext context)
    {
        bool mdns = false, snmp = false, zplAll = false, json = false;
        int port = NetworkTransport.DefaultPort;
        for (int i = 0; i < args.Count; i++)
        {
            switch (args[i].Trim().ToLowerInvariant())
            {
                case "--mdns":
                    mdns = true;
                    break;
                case "--snmp":
                    snmp = true;
                    break;
                case "--zpl-alle" or "--query-zpl-all":
                    zplAll = true;
                    break;
                case "--json":
                    json = true;
                    break;
                case "--port" when i + 1 < args.Count && int.TryParse(args[i + 1], NumberStyles.None, CultureInfo.InvariantCulture, out port) && port is >= 1 and <= 65535:
                    i++;
                    break;
                default:
                    throw new UsageException(Format(CliStrings.Cli_UnknownCommand, args[i]), Help());
            }
        }
        var settings = SettingsStore.Load(context.SettingsPath, out _);
        var options = new DiscoveryOptions
        {
            Port = port,
            UseMdns = mdns || settings.DiscoveryMdns,
            UseSnmp = snmp || settings.DiscoverySnmp,
            SnmpCommunity = settings.SnmpCommunity,
            QueryZplAll = zplAll,
            Addresses = DiscoveryAddresses,
            SnmpPort = DiscoverySnmpPort,
            SnmpTimeout = DiscoverySnmpTimeout,
            MdnsBrowse = DiscoveryMdns,
        };
        var found = Task.Run(() => PrinterDiscovery.DiscoverAsync(options, null, context.CancellationToken), context.CancellationToken).GetAwaiter().GetResult();
        if (json)
        {
            var response = new Batch.CliResponse("discover-printers", json: true, context);
            response.Result["count"] = found.Count;
            response.Result["printers"] = new JsonArray([.. found.Select(p => (JsonNode?)ToJson(p))]);
            return response.Finish(CommandLine.ExitOk);
        }
        foreach (var printer in found)
        {
            var suggestion = printer.Suggestion;
            // Neue Spalten nur hinten: Sprache (Kürzel) und Begründung; Tabulatoren im Text würden Spalten verschieben
            context.Output.WriteLine(string.Join("\t", new[]
            {
                printer.Address, printer.Name ?? "", printer.Model ?? "", LanguageSuggestion.LanguageKey(suggestion), suggestion.Reason,
            }.Select(Cell)));
        }
        context.Error.WriteLine(Format(DeviceStrings.Device_Ui_DiscoverFound, found.Count));
        return CommandLine.ExitOk;
    }

    /// <summary>
    /// Ein Feld der Tab-Ausgabe: Steuerzeichen (Tabulator, Zeilenumbruch, ESC und C1-Zeichen, <see cref="char.IsControl(char)"/>)
    /// werden zu Leerzeichen. Name, Modell und Begründung stammen vom Gerät; so verschiebt es weder Spalten noch schickt es
    /// Steuerfolgen (ANSI) an das Terminal.
    /// </summary>
    internal static string Cell(string text) => string.Create(text.Length, text, static (span, source) =>
    {
        for (int i = 0; i < source.Length; i++) span[i] = char.IsControl(source[i]) ? ' ' : source[i];
    });

    /// <summary>Alle Felder eines Treffers für <c>--json</c> (Spezifikation 0.3 §7 C6 Abnahme 5).</summary>
    private static JsonObject ToJson(DiscoveredPrinter printer)
    {
        var suggestion = printer.Suggestion;
        return new JsonObject
        {
            ["address"] = printer.Address,
            ["host"] = printer.Host,
            ["port"] = printer.Port,
            ["name"] = printer.Name,
            ["model"] = printer.Model,
            ["sources"] = new JsonArray([.. Enum.GetValues<DiscoverySource>()
                .Where(s => s != DiscoverySource.None && printer.Sources.HasFlag(s))
                .Select(s => (JsonNode?)s.ToString().ToLowerInvariant())]),
            ["manufacturer"] = printer.Manufacturer,
            ["commandSets"] = new JsonArray([.. printer.CommandSets.Select(c => (JsonNode?)c)]),
            ["identityQueried"] = printer.Evidence.ZplQueried,
            ["language"] = LanguageSuggestion.LanguageKey(suggestion),
            ["languageName"] = LanguageSuggestion.DisplayName(suggestion with { ProfileId = null }),
            ["profileId"] = suggestion.ProfileId,
            ["confidence"] = suggestion.ConfidenceCode,
            ["reason"] = suggestion.Reason,
            ["reasonCode"] = suggestion.ReasonCode,
            ["reasonArgs"] = new JsonArray([.. suggestion.ReasonArgs.Select(a => (JsonNode?)a)]),
        };
    }

    private static int Query(IReadOnlyList<string> args, CliContext context)
    {
        if (args.Count != 1) throw new UsageException(Format(DeviceStrings.Device_Cli_QueryUsage, CommandLine.CommandName), Help());
        var settings = SettingsStore.Load(context.SettingsPath, out _);
        var target = args[0].Trim();
        var printer = settings.Printers.FirstOrDefault(p => p.Id.Equals(target, StringComparison.OrdinalIgnoreCase) || p.Name.Equals(target, StringComparison.OrdinalIgnoreCase))
            ?? new PrinterDefinition("cli", target, PrinterKind.Network, target);
        try
        {
            var report = Task.Run(() => PrinterQuery.QueryAsync(printer, context.CancellationToken), context.CancellationToken).GetAwaiter().GetResult();
            context.Output.WriteLine(UI.Devices.DeviceUi.Report(report));
            // Spezifikation 0.3 §4.5: auch eine Sprache mit eigenem Statusprotokoll, die geantwortet hat, ist Erfolg
            return report.Answered ? CommandLine.ExitOk : CommandLine.ExitError;
        }
        catch (IOException ex)
        {
            context.Error.WriteLine(Format(CliStrings.Cli_Error, ex.Message));
            return CommandLine.ExitError;
        }
    }

    /// <summary>
    /// Liest die serielle Eingabe jeder Variablen mit „beim Druck lesen“, deren Wert nicht über <c>--var</c> kam; Fehler
    /// kommen in <paramref name="problems"/>.
    /// </summary>
    public static void ReadSerial(LabelDocument document, Dictionary<string, string> prompts, CliContext context, List<string> problems)
    {
        foreach (var prompt in document.Variables.OfType<PromptVariable>())
        {
            if (prompt.SerialInput is not { ReadAtPrint: true } serial || prompts.ContainsKey(prompt.Name)) continue;
            try
            {
                prompts[prompt.Name] = Task.Run(() => SerialReader.ReadAsync(SerialPorts, serial, context.CancellationToken), context.CancellationToken).GetAwaiter().GetResult().Value;
            }
            catch (IOException ex)
            {
                problems.Add(Format(DeviceStrings.Device_Ui_SerialReadFailed, prompt.Name, ex.Message));
            }
        }
    }

    private static string Format(string format, params object?[] args) => string.Format(CultureInfo.CurrentCulture, format, args);
}
