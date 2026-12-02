// SPDX-License-Identifier: MIT
using System.Net;
using System.Net.Sockets;
using System.Text;
using Plakette.Core.Devices.Profiles;

namespace Plakette.Core.Devices.Discovery;

/// <summary>Ein Eintrag einer DNS-Antwort (nur die Arten, die die Suche braucht).</summary>
/// <param name="Name">Name des Eintrags.</param>
/// <param name="Type">Art (12 PTR, 33 SRV, 16 TXT, 1 A).</param>
/// <param name="Text">PTR: Ziel; SRV: Zielrechner; A: Adresse; TXT: Einträge, getrennt durch U+001F.</param>
/// <param name="Port">SRV: Port, sonst 0.</param>
public sealed record DnsRecord(string Name, int Type, string Text, int Port);

/// <summary>
/// Druckersuche über DNS-SD und Multicast-DNS (RFC 6762, RFC 6763): eine Anfrage nach PTR-Einträgen der Druckerdienste an
/// 224.0.0.251:5353 von einem eigenen Port (Antworten kommen dann direkt zurück), Auswertung von PTR, SRV, TXT und A.
/// </summary>
public static class MdnsQuery
{
    /// <summary>Die gesuchten Dienste: Rohdaten (9100), LPD, IPP.</summary>
    public static IReadOnlyList<string> Services { get; } = ["_pdl-datastream._tcp.local", "_printer._tcp.local", "_ipp._tcp.local"];

    private const int TypeA = 1, TypePtr = 12, TypeTxt = 16, TypeSrv = 33;

    /// <summary>Fragt im lokalen Netz und wartet <paramref name="wait"/> auf Antworten.</summary>
    public static async Task<IReadOnlyList<DiscoveredPrinter>> BrowseAsync(TimeSpan wait, CancellationToken ct)
    {
        using var udp = new UdpClient(AddressFamily.InterNetwork);
        udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
        udp.Client.Bind(new IPEndPoint(IPAddress.Any, 0));
        var query = BuildQuery(Services);
        await udp.SendAsync(query, new IPEndPoint(IPAddress.Parse("224.0.0.251"), 5353), ct).ConfigureAwait(false);
        var records = new List<DnsRecord>();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(wait);
        try
        {
            while (true)
            {
                var answer = await udp.ReceiveAsync(timeout.Token).ConfigureAwait(false);
                records.AddRange(Parse(answer.Buffer));
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
        }
        return Printers(records);
    }

    /// <summary>Eine Anfrage (Kennung 0, ohne Rekursion) mit einer PTR-Frage je Dienst.</summary>
    public static byte[] BuildQuery(IReadOnlyList<string> services)
    {
        var bytes = new List<byte> { 0, 0, 0, 0, 0, (byte)services.Count, 0, 0, 0, 0, 0, 0 };
        foreach (var service in services)
        {
            foreach (var label in service.Split('.', StringSplitOptions.RemoveEmptyEntries))
            {
                var data = Encoding.UTF8.GetBytes(label);
                bytes.Add((byte)data.Length);
                bytes.AddRange(data);
            }
            bytes.Add(0);
            bytes.AddRange([0, TypePtr, 0, 1]);
        }
        return bytes.ToArray();
    }

    /// <summary>Die Einträge einer Antwort (Antworten, Autorität, Zusätze); fehlerhafte Pakete ergeben, was bis dahin lesbar war.</summary>
    public static IReadOnlyList<DnsRecord> Parse(byte[] message)
    {
        var result = new List<DnsRecord>();
        if (message is null || message.Length < 12) return result;
        int questions = message[4] << 8 | message[5];
        int records = (message[6] << 8 | message[7]) + (message[8] << 8 | message[9]) + (message[10] << 8 | message[11]);
        int at = 12;
        try
        {
            for (int q = 0; q < questions; q++)
            {
                ReadName(message, ref at);
                at += 4;
            }
            for (int r = 0; r < records && at < message.Length; r++)
            {
                string name = ReadName(message, ref at);
                int type = message[at] << 8 | message[at + 1];
                int length = message[at + 8] << 8 | message[at + 9];
                at += 10;
                int start = at;
                if (start + length > message.Length) break;
                switch (type)
                {
                    case TypePtr:
                    {
                        int p = start;
                        result.Add(new DnsRecord(name, type, ReadName(message, ref p), 0));
                        break;
                    }
                    case TypeSrv:
                    {
                        int port = message[start + 4] << 8 | message[start + 5];
                        int p = start + 6;
                        result.Add(new DnsRecord(name, type, ReadName(message, ref p), port));
                        break;
                    }
                    case TypeA when length == 4:
                        result.Add(new DnsRecord(name, type, new IPAddress(message.AsSpan(start, 4)).ToString(), 0));
                        break;
                    case TypeTxt:
                    {
                        var parts = new List<string>();
                        int p = start;
                        while (p < start + length)
                        {
                            int n = message[p++];
                            if (p + n > start + length) break;
                            parts.Add(Encoding.UTF8.GetString(message, p, n));
                            p += n;
                        }
                        result.Add(new DnsRecord(name, type, string.Join('\u001F', parts), 0));
                        break;
                    }
                }
                at = start + length;
            }
        }
        catch (IndexOutOfRangeException)
        {
            // Abgeschnittenes Paket: was gelesen ist, gilt
        }
        catch (ArgumentOutOfRangeException)
        {
        }
        return result;
    }

    /// <summary>
    /// Drucker aus den Einträgen: je Dienstinstanz (PTR) Zielrechner und Port (SRV), Adresse (A), Modell aus TXT („ty“,
    /// „product“, sonst „usb_MDL“). Spezifikation 0.3 §7 C6 Nr. 4: dazu die Belege für den Sprachvorschlag aus TXT laut
    /// Bonjour Printing Specification – <c>usb_MFG</c> (Hersteller), <c>usb_MDL</c> (Modell), <c>usb_CMD</c>
    /// (Befehlssätze wie in der IEEE-1284-Gerätekennung, durch Komma getrennt) und <c>pdl</c> (Druckdatenformate als
    /// MIME-Typen, durch Komma getrennt).
    /// </summary>
    public static IReadOnlyList<DiscoveredPrinter> Printers(IReadOnlyList<DnsRecord> records)
    {
        var result = new List<DiscoveredPrinter>();
        foreach (var ptr in records.Where(r => r.Type == TypePtr && Services.Any(s => r.Name.Equals(s, StringComparison.OrdinalIgnoreCase))))
        {
            var srv = records.FirstOrDefault(r => r.Type == TypeSrv && r.Name.Equals(ptr.Text, StringComparison.OrdinalIgnoreCase));
            if (srv is null) continue;
            var address = records.FirstOrDefault(r => r.Type == TypeA && r.Name.Equals(srv.Text, StringComparison.OrdinalIgnoreCase))?.Text;
            var txt = records.FirstOrDefault(r => r.Type == TypeTxt && r.Name.Equals(ptr.Text, StringComparison.OrdinalIgnoreCase))?.Text ?? "";
            string? model = null, maker = null, deviceModel = null;
            var descriptions = new List<EvidenceText>();
            var commandSets = new List<EvidenceText>();
            foreach (var entry in txt.Split('\u001F'))
            {
                int eq = entry.IndexOf('=', StringComparison.Ordinal);
                if (eq <= 0) continue;
                var key = entry[..eq];
                var value = entry[(eq + 1)..].Trim();
                if (key.Equals("ty", StringComparison.OrdinalIgnoreCase) || (model is null && key.Equals("product", StringComparison.OrdinalIgnoreCase)))
                {
                    model = value.Trim('(', ')', ' ');
                    if (model.Length > 0) descriptions.Add(new EvidenceText(model, EvidenceSource.Mdns));
                }
                else if (key.Equals("usb_MFG", StringComparison.OrdinalIgnoreCase) && value.Length > 0) maker = value;
                else if (key.Equals("usb_MDL", StringComparison.OrdinalIgnoreCase) && value.Length > 0) deviceModel = value;
                else if (key.Equals("usb_CMD", StringComparison.OrdinalIgnoreCase) || key.Equals("pdl", StringComparison.OrdinalIgnoreCase))
                    commandSets.AddRange(value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                        .Select(part => new EvidenceText(part, EvidenceSource.Mdns)));
            }
            if (deviceModel is not null) descriptions.Add(new EvidenceText(deviceModel, EvidenceSource.Mdns));
            string instance = ptr.Text.EndsWith("." + ptr.Name, StringComparison.OrdinalIgnoreCase) ? ptr.Text[..^(ptr.Name.Length + 1)] : ptr.Text;
            // Rohdaten-Dienst: sein Port; LPD/IPP: der Rohdaten-Port 9100 (Etikettendrucker nehmen ihn fast immer an)
            int port = ptr.Name.StartsWith("_pdl-datastream", StringComparison.OrdinalIgnoreCase) ? srv.Port : Printing.NetworkTransport.DefaultPort;
            result.Add(new DiscoveredPrinter(address ?? srv.Text.TrimEnd('.'), port, instance, model ?? deviceModel, DiscoverySource.Mdns)
            {
                Evidence = new PrinterEvidence
                {
                    Manufacturers = maker is null ? [] : [new EvidenceText(maker, EvidenceSource.Mdns)],
                    Descriptions = descriptions,
                    CommandSets = commandSets,
                },
            });
        }
        return result.DistinctBy(p => p.Host + ":" + p.Port, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>Ein Name mit Verweisen (Komprimierung, RFC 1035 §4.1.4), höchstens 16 Sprünge.</summary>
    private static string ReadName(byte[] message, ref int at)
    {
        var labels = new List<string>();
        int position = at, jumps = 0;
        bool jumped = false;
        while (true)
        {
            int length = message[position];
            if (length == 0)
            {
                position++;
                break;
            }
            if ((length & 0xC0) == 0xC0)
            {
                int target = (length & 0x3F) << 8 | message[position + 1];
                if (!jumped) at = position + 2;
                jumped = true;
                if (++jumps > 16) break;
                position = target;
                continue;
            }
            labels.Add(Encoding.UTF8.GetString(message, position + 1, length));
            position += 1 + length;
        }
        if (!jumped) at = position;
        return string.Join('.', labels);
    }
}
