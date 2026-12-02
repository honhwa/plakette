// SPDX-License-Identifier: MIT
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Plakette.Tests.Printers.Discovery;

/// <summary>
/// Spezifikation 0.3 §7 C6 Abnahme 3 und 7: Simulatoren nur auf 127.0.0.1 – ein Rohdaten-Port, der jedes empfangene Byte zählt
/// und auf <c>~HI</c> wie ein ZPL-Drucker antwortet, und ein SNMP-v1-Agent mit festen Werten. Kein echtes Netz.
/// </summary>
internal sealed class RawPortSimulator : IDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource _stop = new();
    private readonly StringBuilder _received = new();
    private readonly string? _identity;

    /// <summary>Startet; <paramref name="identity"/> = Modell in der Antwort auf <c>~HI</c> (null = keine Antwort).</summary>
    public RawPortSimulator(string? identity = "SIM-ZPL-1")
    {
        _identity = identity;
        _listener.Start();
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _ = Task.Run(AcceptAsync);
    }

    /// <summary>Port des Simulators.</summary>
    public int Port { get; }

    /// <summary>Alle empfangenen Bytes als Text (Latin-1).</summary>
    public string Received
    {
        get
        {
            lock (_received) return _received.ToString();
        }
    }

    private async Task AcceptAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await _listener.AcceptTcpClientAsync(_stop.Token);
            }
            catch (Exception ex) when (ex is OperationCanceledException or SocketException or ObjectDisposedException)
            {
                return;
            }
            _ = Task.Run(() => ServeAsync(client));
        }
    }

    private async Task ServeAsync(TcpClient client)
    {
        using (client)
        {
            try
            {
                var stream = client.GetStream();
                var buffer = new byte[256];
                using var limit = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
                limit.CancelAfter(TimeSpan.FromSeconds(5));
                int n;
                while ((n = await stream.ReadAsync(buffer, limit.Token)) > 0)
                {
                    string text = Encoding.Latin1.GetString(buffer, 0, n);
                    lock (_received) _received.Append(text);
                    if (text.Contains("~HI", StringComparison.Ordinal) && _identity is not null)
                        await stream.WriteAsync(Encoding.ASCII.GetBytes("\u0002" + _identity + ",V1.0,12,8192KB\u0003"), limit.Token);
                }
            }
            catch (Exception ex) when (ex is OperationCanceledException or IOException or ObjectDisposedException)
            {
            }
        }
    }

    public void Dispose()
    {
        _stop.Cancel();
        _listener.Stop();
        _stop.Dispose();
    }
}

/// <summary>
/// SNMP-v1-Agent für Tests: beantwortet GetRequests (RFC 1157) mit festen Werten; fehlt ein Wert, kommt der Fehlerstatus
/// noSuchName (2) wie bei SNMP v1. Werte, die mit „oid:“ beginnen, gehen als OBJECT IDENTIFIER (Tag 06h).
/// </summary>
internal sealed class SnmpSimulator : IDisposable
{
    private readonly UdpClient _udp = new(new IPEndPoint(IPAddress.Loopback, 0));
    private readonly CancellationTokenSource _stop = new();
    private readonly IReadOnlyDictionary<string, string> _values;

    public SnmpSimulator(IReadOnlyDictionary<string, string> values)
    {
        _values = values;
        Port = ((IPEndPoint)_udp.Client.LocalEndPoint!).Port;
        _ = Task.Run(ServeAsync);
    }

    /// <summary>Port des Agenten.</summary>
    public int Port { get; }

    /// <summary>Zahl der beantworteten Anfragen.</summary>
    public int Requests => Volatile.Read(ref _requests);

    private int _requests;

    private async Task ServeAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            UdpReceiveResult incoming;
            try
            {
                incoming = await _udp.ReceiveAsync(_stop.Token);
            }
            catch (Exception ex) when (ex is OperationCanceledException or SocketException or ObjectDisposedException)
            {
                return;
            }
            var (id, oids) = Ber.ReadGetRequest(incoming.Buffer);
            Interlocked.Increment(ref _requests);
            int missing = oids.FindIndex(o => !_values.ContainsKey(o));
            var reply = missing >= 0
                ? Ber.Response(id, 2, missing + 1, oids.Select(o => (o, (string?)null)).ToList())
                : Ber.Response(id, 0, 0, oids.Select(o => (o, (string?)_values[o])).ToList());
            try
            {
                await _udp.SendAsync(reply, incoming.RemoteEndPoint, _stop.Token);
            }
            catch (Exception ex) when (ex is OperationCanceledException or SocketException or ObjectDisposedException)
            {
                return;
            }
        }
    }

    public void Dispose()
    {
        _stop.Cancel();
        _udp.Dispose();
        _stop.Dispose();
    }
}

/// <summary>Eigene, kleine BER-Kodierung für die Tests (X.690), unabhängig von <c>SnmpQuery</c>.</summary>
internal static class Ber
{
    /// <summary>Ein TLV mit kurzer bzw. langer Längenangabe.</summary>
    public static byte[] Tlv(byte tag, params byte[][] parts)
    {
        var value = parts.SelectMany(p => p).ToArray();
        byte[] length = value.Length < 0x80 ? [(byte)value.Length]
            : value.Length < 0x100 ? [0x81, (byte)value.Length] : [0x82, (byte)(value.Length >> 8), (byte)value.Length];
        return [tag, .. length, .. value];
    }

    /// <summary>Ganze Zahl (4 Byte, Zweierkomplement).</summary>
    public static byte[] Int(int value) => Tlv(0x02, [(byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value]);

    /// <summary>OBJECT IDENTIFIER in Punktschreibweise.</summary>
    public static byte[] Oid(string dotted)
    {
        var parts = dotted.Split('.').Select(long.Parse).ToArray();
        var bytes = new List<byte> { (byte)(parts[0] * 40 + parts[1]) };
        foreach (var part in parts.Skip(2))
        {
            var chunk = new List<byte> { (byte)(part & 0x7F) };
            for (long v = part >> 7; v != 0; v >>= 7) chunk.Insert(0, (byte)(0x80 | (v & 0x7F)));
            bytes.AddRange(chunk);
        }
        return Tlv(0x06, bytes.ToArray());
    }

    /// <summary>
    /// GetResponse (Tag A2h) mit Fehlerstatus und Werten (null = NULL, „oid:…“ = OBJECT IDENTIFIER, „oidhex:…“ = OBJECT
    /// IDENTIFIER aus diesen Bytes in Hex, auch ungültig, sonst OCTET STRING).
    /// </summary>
    public static byte[] Response(int id, int errorStatus, int errorIndex, IReadOnlyList<(string Oid, string? Value)> bindings)
    {
        static byte[] Value(string? value) =>
            value is null ? Tlv(0x05)
            : value.StartsWith("oidhex:", StringComparison.Ordinal) ? Tlv(0x06, Convert.FromHexString(value[7..]))
            : value.StartsWith("oid:", StringComparison.Ordinal) ? Oid(value[4..])
            : Tlv(0x04, Encoding.UTF8.GetBytes(value));
        var list = bindings.Select(b => Tlv(0x30, Oid(b.Oid), Value(b.Value))).ToArray();
        return Tlv(0x30, Tlv(0x02, [0]), Tlv(0x04, Encoding.ASCII.GetBytes("public")),
            Tlv(0xA2, Int(id), Int(errorStatus), Int(errorIndex), Tlv(0x30, list)));
    }

    /// <summary>Kennung und OIDs einer GetRequest.</summary>
    public static (int Id, List<string> Oids) ReadGetRequest(byte[] message)
    {
        int at = 0;
        var outer = Read(message, ref at);
        int m = 0;
        Read(outer, ref m); // Version
        Read(outer, ref m); // Community
        var pdu = Read(outer, ref m);
        int p = 0;
        var idBytes = Read(pdu, ref p);
        int id = 0;
        foreach (var b in idBytes) id = id << 8 | b;
        Read(pdu, ref p);
        Read(pdu, ref p);
        var list = Read(pdu, ref p);
        var oids = new List<string>();
        int l = 0;
        while (l < list.Length)
        {
            var binding = Read(list, ref l);
            int b = 0;
            oids.Add(OidText(Read(binding, ref b)));
        }
        return (id, oids);
    }

    private static string OidText(byte[] bytes)
    {
        var parts = new List<long> { bytes[0] / 40, bytes[0] % 40 };
        long value = 0;
        foreach (var b in bytes.Skip(1))
        {
            value = value << 7 | (long)(b & 0x7F);
            if ((b & 0x80) == 0)
            {
                parts.Add(value);
                value = 0;
            }
        }
        return string.Join('.', parts);
    }

    private static byte[] Read(byte[] data, ref int at)
    {
        at++; // Tag
        int length = data[at++];
        if ((length & 0x80) != 0)
        {
            int count = length & 0x7F;
            length = 0;
            for (int i = 0; i < count; i++) length = length << 8 | data[at++];
        }
        var value = data.AsSpan(at, length).ToArray();
        at += length;
        return value;
    }
}
