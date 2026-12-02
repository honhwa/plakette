// SPDX-License-Identifier: MIT
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using Plakette.Core.Devices.Profiles;

namespace Plakette.Core.Devices.Discovery;

/// <summary>Wie ein Drucker gefunden wurde.</summary>
[Flags]
public enum DiscoverySource
{
    /// <summary>Nicht gefunden.</summary>
    None = 0,
    /// <summary>Rohdaten-Port (9100) antwortet.</summary>
    Port = 1,
    /// <summary>DNS-SD über Multicast-DNS (mDNS).</summary>
    Mdns = 2,
    /// <summary>SNMP (Systembeschreibung, Name).</summary>
    Snmp = 4,
    /// <summary>ZPL-Abfrage (<c>~HI</c>).</summary>
    Zpl = 8,
}

/// <summary>Ein gefundener Netzwerkdrucker.</summary>
/// <param name="Host">IP-Adresse (bzw. Name aus mDNS).</param>
/// <param name="Port">Port der Rohdaten (9100) bzw. aus mDNS.</param>
/// <param name="Name">Name laut mDNS bzw. SNMP; null = unbekannt.</param>
/// <param name="Model">Modell bzw. Beschreibung laut SNMP, mDNS oder ZPL; null = unbekannt.</param>
/// <param name="Sources">Woher die Angaben stammen.</param>
public sealed record DiscoveredPrinter(string Host, int Port, string? Name, string? Model, DiscoverySource Sources)
{
    /// <summary>Adresse für einen Netzwerkdrucker („host“ oder „host:port“).</summary>
    public string Address => Port == Printing.NetworkTransport.DefaultPort ? Host : Printing.NetworkTransport.DisplayEndpoint(Host, Port);

    /// <summary>Spezifikation 0.3 §7 C6: alle Belege für den Sprachvorschlag (mDNS, SNMP, <c>~HI</c>).</summary>
    public PrinterEvidence Evidence { get; init; } = PrinterEvidence.None;

    /// <summary>Hersteller: der erkannte aus der Herstellertabelle, sonst der laut Gerät; null = unbekannt.</summary>
    public string? Manufacturer => LanguageSuggestion.FindManufacturer(Evidence)?.Entry.Name ?? Evidence.Manufacturers.FirstOrDefault()?.Text;

    /// <summary>Befehlssätze und Druckdatenformate laut Gerät (mDNS <c>usb_CMD</c>, <c>pdl</c>); leer = unbekannt.</summary>
    public IReadOnlyList<string> CommandSets => [.. Evidence.CommandSets.Select(c => c.Text).Distinct(StringComparer.OrdinalIgnoreCase)];

    /// <summary>Vorgeschlagene Sprache und Profil mit Begründung; der stärkere Beleg gewinnt (<see cref="LanguageSuggestion"/>).</summary>
    public Suggestion Suggestion => LanguageSuggestion.Suggest(Evidence);
}

/// <summary>Einstellungen der Suche.</summary>
public sealed class DiscoveryOptions
{
    /// <summary>Port der Rohdaten.</summary>
    public int Port { get; init; } = Printing.NetworkTransport.DefaultPort;

    /// <summary>Wartezeit je Adresse beim Verbinden.</summary>
    public TimeSpan ConnectTimeout { get; init; } = TimeSpan.FromMilliseconds(400);

    /// <summary>Gleichzeitige Verbindungsversuche.</summary>
    public int Parallelism { get; init; } = 64;

    /// <summary>Größte Zahl der Adressen je Netz (größere Netze werden um die eigene Adresse herum durchsucht).</summary>
    public int MaxHostsPerNetwork { get; init; } = 1024;

    /// <summary>Zu durchsuchende Adressen; null = die Netze der eigenen Netzwerkkarten (IPv4).</summary>
    public IReadOnlyList<IPAddress>? Addresses { get; init; }

    /// <summary>Auch über mDNS suchen (Opt-in: sendet eine Anfrage an alle Geräte im Netz).</summary>
    public bool UseMdns { get; init; }

    /// <summary>Auch über SNMP fragen (Opt-in: fragt jeden gefundenen Drucker nach Name und Beschreibung).</summary>
    public bool UseSnmp { get; init; }

    /// <summary>SNMP-Community (nur lesen).</summary>
    public string SnmpCommunity { get; init; } = "public";

    /// <summary>SNMP-Port (Tests: Simulator).</summary>
    public int SnmpPort { get; init; } = 161;

    /// <summary>Wartezeit je SNMP-Anfrage (Tests: länger, damit ein ausgelasteter Rechner den Simulator nicht verpasst).</summary>
    public TimeSpan SnmpTimeout { get; init; } = TimeSpan.FromSeconds(1);

    /// <summary>
    /// Gefundene Drucker als ZPL-Drucker erkennen (<c>~HI</c>). SEC-043 (Spezifikation 0.3 §7 C6 Nr. 6): <c>~HI</c> geht nur an
    /// Geräte mit einem Beleg auf ZPL (<see cref="LanguageSuggestion.HasZplEvidence"/>), außer mit <see cref="QueryZplAll"/>.
    /// </summary>
    public bool QueryZpl { get; init; } = true;

    /// <summary>
    /// <c>~HI</c> an jedes gefundene Gerät senden, auch ohne Beleg auf ZPL (Verhalten bis 0.2; Befehlszeile
    /// <c>--zpl-alle</c>/<c>--query-zpl-all</c>).
    /// </summary>
    public bool QueryZplAll { get; init; }

    /// <summary>Wartezeit auf mDNS-Antworten.</summary>
    public TimeSpan MdnsWait { get; init; } = TimeSpan.FromSeconds(2);

    /// <summary>Nur Tests: liefert die mDNS-Treffer statt einer Anfrage ins Netz; null = <see cref="MdnsQuery.BrowseAsync"/>.</summary>
    internal Func<CancellationToken, Task<IReadOnlyList<DiscoveredPrinter>>>? MdnsBrowse { get; init; }
}

/// <summary>
/// Druckersuche im Netz (B17, Kapitel 14 IC-527): verbindet sich mit dem Rohdaten-Port (9100) jeder Adresse der eigenen
/// IPv4-Netze, auf Wunsch (Opt-in) zusätzlich DNS-SD über mDNS (<c>_pdl-datastream._tcp</c>, <c>_printer._tcp</c>,
/// <c>_ipp._tcp</c>) und SNMP v1 (Systembeschreibung und -name); gefundene Drucker werden mit <c>~HI</c> als
/// ZPL-Drucker erkannt. Es wird nur gelesen, nie gedruckt.
/// </summary>
/// <remarks>
/// Spezifikation 0.3 §7 C6: Jeder Treffer bekommt einen Sprachvorschlag (<see cref="DiscoveredPrinter.Suggestion"/>) aus den
/// Belegen von mDNS (<c>usb_MFG</c>, <c>usb_MDL</c>, <c>usb_CMD</c>, <c>pdl</c>), SNMP (zusätzlich <c>sysObjectID</c> und
/// <c>hrDeviceDescr</c>) und <c>~HI</c>. SEC-043: <c>~HI</c> geht nur an Geräte mit einem Beleg auf ZPL, nie an ein Gerät
/// ohne Beleg (z. B. einen cab-JScript- oder Brother-QL-Drucker), außer mit <see cref="DiscoveryOptions.QueryZplAll"/>.
/// </remarks>
public static class PrinterDiscovery
{
    /// <summary>Sucht Drucker; <paramref name="progress"/> meldet jeden gefundenen sofort.</summary>
    public static async Task<IReadOnlyList<DiscoveredPrinter>> DiscoverAsync(DiscoveryOptions options, IProgress<DiscoveredPrinter>? progress, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(options);
        var found = new ConcurrentDictionary<string, DiscoveredPrinter>(StringComparer.OrdinalIgnoreCase);
        void Report(DiscoveredPrinter printer)
        {
            var merged = found.AddOrUpdate(printer.Host + ":" + printer.Port, printer, (_, old) => Merge(old, printer));
            progress?.Report(merged);
        }

        var addresses = options.Addresses ?? LocalNetworkAddresses(options.MaxHostsPerNetwork);
        var tasks = new List<Task> { ScanAsync(addresses, options, Report, ct) };
        if (options.UseMdns) tasks.Add(MdnsSafeAsync(options, Report, ct));
        await Task.WhenAll(tasks).ConfigureAwait(false);

        var list = found.Values.ToList();
        if (options.UseSnmp || options.QueryZpl)
        {
            using var gate = new SemaphoreSlim(16);
            var details = list.Select(async printer =>
            {
                await gate.WaitAsync(ct).ConfigureAwait(false);
                try
                {
                    return await DetailsAsync(printer, options, ct).ConfigureAwait(false);
                }
                finally
                {
                    gate.Release();
                }
            });
            list = (await Task.WhenAll(details).ConfigureAwait(false)).ToList();
            foreach (var printer in list) Report(printer);
        }
        return found.Values.OrderBy(p => IPAddress.TryParse(p.Host, out var ip) ? Sortable(ip) : ulong.MaxValue).ThenBy(p => p.Host, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>Port-Suche: jede Adresse, gleichzeitig höchstens <see cref="DiscoveryOptions.Parallelism"/>.</summary>
    private static async Task ScanAsync(IReadOnlyList<IPAddress> addresses, DiscoveryOptions options, Action<DiscoveredPrinter> report, CancellationToken ct)
    {
        using var gate = new SemaphoreSlim(Math.Clamp(options.Parallelism, 1, 256));
        var tasks = addresses.Select(async address =>
        {
            await gate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                if (await IsOpenAsync(address, options.Port, options.ConnectTimeout, ct).ConfigureAwait(false))
                    report(new DiscoveredPrinter(address.ToString(), options.Port, null, null, DiscoverySource.Port));
            }
            finally
            {
                gate.Release();
            }
        });
        await Task.WhenAll(tasks).ConfigureAwait(false);
    }

    /// <summary>Nimmt <paramref name="address"/> auf <paramref name="port"/> eine Verbindung an?</summary>
    internal static async Task<bool> IsOpenAsync(IPAddress address, int port, TimeSpan timeout, CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(timeout);
        try
        {
            using var client = new TcpClient(address.AddressFamily);
            await client.ConnectAsync(address, port, limit.Token).ConfigureAwait(false);
            return true;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return false;
        }
        catch (SocketException)
        {
            return false;
        }
    }

    private static async Task MdnsSafeAsync(DiscoveryOptions options, Action<DiscoveredPrinter> report, CancellationToken ct)
    {
        try
        {
            var found = options.MdnsBrowse is { } browse ? await browse(ct).ConfigureAwait(false) : await MdnsQuery.BrowseAsync(options.MdnsWait, ct).ConfigureAwait(false);
            foreach (var printer in found) report(printer);
        }
        catch (Exception ex) when (ex is SocketException or IOException or InvalidOperationException)
        {
            Trace.TraceWarning($"Plakette: mDNS-Suche nicht möglich: {ex.GetType().Name} {ex.Message}");
        }
    }

    /// <summary>Name, Modell und Belege für den Sprachvorschlag über SNMP bzw. ZPL.</summary>
    private static async Task<DiscoveredPrinter> DetailsAsync(DiscoveredPrinter printer, DiscoveryOptions options, CancellationToken ct)
    {
        var result = printer;
        if (options.UseSnmp && IPAddress.TryParse(printer.Host, out var ip))
        {
            var endpoint = new IPEndPoint(ip, options.SnmpPort);
            var answer = await SnmpQuery.GetAsync(endpoint, options.SnmpCommunity,
                [SnmpQuery.SysDescr, SnmpQuery.SysName, SnmpQuery.SysObjectId], options.SnmpTimeout, ct).ConfigureAwait(false);
            if (answer.Count > 0)
            {
                answer.TryGetValue(SnmpQuery.SysName, out var name);
                answer.TryGetValue(SnmpQuery.SysDescr, out var description);
                answer.TryGetValue(SnmpQuery.SysObjectId, out var objectId);
                var descriptions = new List<EvidenceText>();
                if (Blank(description) is { } text) descriptions.Add(new EvidenceText(text, EvidenceSource.Snmp));
                // Eigene Anfrage: Fehlt hrDeviceDescr.1, meldet SNMP v1 für die ganze Anfrage einen Fehler (noSuchName)
                var device = await SnmpQuery.GetAsync(endpoint, options.SnmpCommunity, [SnmpQuery.HrDeviceDescr], options.SnmpTimeout, ct).ConfigureAwait(false);
                if (device.TryGetValue(SnmpQuery.HrDeviceDescr, out var deviceText) && Blank(deviceText) is { } hr) descriptions.Add(new EvidenceText(hr, EvidenceSource.Snmp));
                result = Merge(result, new DiscoveredPrinter(printer.Host, printer.Port, Blank(name), Blank(description), DiscoverySource.Snmp)
                {
                    Evidence = new PrinterEvidence { Descriptions = descriptions, EnterpriseNumber = SnmpQuery.EnterpriseNumber(objectId) },
                });
            }
        }
        // SEC-043: ~HI nur mit Beleg auf ZPL (oder ausdrücklich an alle)
        if (options.QueryZpl && (options.QueryZplAll || LanguageSuggestion.HasZplEvidence(result.Evidence)))
        {
            var evidence = new PrinterEvidence { ZplQueried = true };
            string? model = null;
            try
            {
                var definition = new Printing.PrinterDefinition("discovery", printer.Host, Printing.PrinterKind.Network, printer.Address);
                var text = await PrinterQuery.ExchangeAsync(definition, "~HI", t => t.Contains('\u0003'), ct).ConfigureAwait(false);
                if (PrinterQuery.ParseIdentity(text) is { } identity)
                {
                    model = Blank(identity.Model);
                    evidence = evidence with { ZplAnswered = true, ZplModel = model };
                }
            }
            catch (IOException)
            {
                // Kein ZPL-Drucker oder er antwortet nicht – gefunden bleibt er trotzdem
            }
            result = Merge(result, new DiscoveredPrinter(printer.Host, printer.Port, null, model,
                evidence.ZplAnswered ? DiscoverySource.Zpl : DiscoverySource.None) { Evidence = evidence });
        }
        return result;
    }

    private static string? Blank(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    /// <summary>Zwei Treffer desselben Geräts zusammen; die Belege werden vereint, der stärkere bestimmt den Vorschlag.</summary>
    internal static DiscoveredPrinter Merge(DiscoveredPrinter old, DiscoveredPrinter now) =>
        new(old.Host, old.Port, old.Name ?? now.Name, old.Model ?? now.Model, old.Sources | now.Sources) { Evidence = old.Evidence.Merge(now.Evidence) };

    /// <summary>Die Adressen der eigenen IPv4-Netze (ohne Netz- und Broadcast-Adresse und ohne die eigene), je Netz höchstens <paramref name="maxPerNetwork"/>.</summary>
    public static IReadOnlyList<IPAddress> LocalNetworkAddresses(int maxPerNetwork)
    {
        var result = new List<IPAddress>();
        var own = new HashSet<uint>();
        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up || nic.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                foreach (var unicast in nic.GetIPProperties().UnicastAddresses)
                {
                    if (unicast.Address.AddressFamily != AddressFamily.InterNetwork || unicast.IPv4Mask is null) continue;
                    own.Add(ToUInt(unicast.Address));
                    result.AddRange(Hosts(unicast.Address, unicast.PrefixLength, maxPerNetwork));
                }
            }
        }
        catch (NetworkInformationException ex)
        {
            Trace.TraceWarning($"Plakette: Netzwerkkarten nicht lesbar: {ex.Message}");
        }
        return result.Where(a => !own.Contains(ToUInt(a))).DistinctBy(ToUInt).ToList();
    }

    /// <summary>Die Adressen des Netzes von <paramref name="address"/>/<paramref name="prefix"/>; größere Netze um die Adresse herum.</summary>
    public static IEnumerable<IPAddress> Hosts(IPAddress address, int prefix, int max)
    {
        if (address.AddressFamily != AddressFamily.InterNetwork || prefix is < 8 or > 30) yield break;
        uint ip = ToUInt(address);
        uint mask = prefix == 0 ? 0 : uint.MaxValue << (32 - prefix);
        uint network = ip & mask, broadcast = network | ~mask;
        uint first = network + 1, last = broadcast - 1;
        if (last - first + 1 > (uint)max)
        {
            // Großes Netz: ein Block von max Adressen um die eigene Adresse
            uint half = (uint)max / 2;
            first = Math.Max(first, ip > half ? ip - half : first);
            last = Math.Min(last, first + (uint)max - 1);
        }
        for (uint a = first; a <= last && a != 0; a++) yield return FromUInt(a);
    }

    private static uint ToUInt(IPAddress address)
    {
        var bytes = address.GetAddressBytes();
        return (uint)(bytes[0] << 24 | bytes[1] << 16 | bytes[2] << 8 | bytes[3]);
    }

    private static IPAddress FromUInt(uint value) => new([(byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value]);

    private static ulong Sortable(IPAddress ip) => ip.AddressFamily == AddressFamily.InterNetwork ? ToUInt(ip) : ulong.MaxValue - 1;
}
