// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Plakette.Core.Devices.Discovery;

/// <summary>
/// SNMP v1 nur lesend (RFC 1157, BER nach X.690): eine GetRequest mit einer Community, Antwort mit OCTET-STRING- und
/// OBJECT-IDENTIFIER-Werten. Genug, um Name, Beschreibung und Hersteller (Spezifikation 0.3 §7 C6 Nr. 3: <c>sysObjectID</c>,
/// <c>hrDeviceDescr</c>) eines Netzwerkdruckers zu lesen. Fehlerstatus und abgeschnittene Pakete ergeben „keine Antwort“,
/// nie eine Ausnahme.
/// </summary>
public static class SnmpQuery
{
    /// <summary>sysDescr.0 (Systembeschreibung, meist Hersteller und Modell).</summary>
    public const string SysDescr = "1.3.6.1.2.1.1.1.0";

    /// <summary>sysName.0 (Name des Geräts).</summary>
    public const string SysName = "1.3.6.1.2.1.1.5.0";

    /// <summary>sysObjectID.0 (RFC 1213: Kennung des Geräts unter dem Zweig des Herstellers, 1.3.6.1.4.1.&lt;Nummer&gt;…).</summary>
    public const string SysObjectId = "1.3.6.1.2.1.1.2.0";

    /// <summary>hrDeviceDescr.1 (RFC 2790, Host Resources MIB: Beschreibung des ersten Geräts, bei Druckern meist Hersteller und Modell).</summary>
    public const string HrDeviceDescr = "1.3.6.1.2.1.25.3.2.1.3.1";

    /// <summary>Präfix der Kennungen unter „private.enterprises“ (RFC 1155); die nächste Zahl ist die IANA Private Enterprise Number.</summary>
    private const string EnterprisesPrefix = "1.3.6.1.4.1.";

    /// <summary>Die IANA Private Enterprise Number aus einem Wert von <c>sysObjectID</c>; null = keine.</summary>
    public static long? EnterpriseNumber(string? objectId)
    {
        if (objectId is null || !objectId.StartsWith(EnterprisesPrefix, StringComparison.Ordinal)) return null;
        var rest = objectId[EnterprisesPrefix.Length..];
        int dot = rest.IndexOf('.', StringComparison.Ordinal);
        return long.TryParse(dot < 0 ? rest : rest[..dot], NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : null;
    }

    /// <summary>Fragt die Werte ab; leer, wenn keine (gültige) Antwort kam.</summary>
    public static async Task<IReadOnlyDictionary<string, string>> GetAsync(IPEndPoint endpoint, string community, IReadOnlyList<string> oids, TimeSpan timeout, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(endpoint);
        int requestId = Random.Shared.Next(1, int.MaxValue);
        var request = BuildGet(community, requestId, oids);
        try
        {
            using var udp = new UdpClient(endpoint.AddressFamily);
            await udp.SendAsync(request, endpoint, ct).ConfigureAwait(false);
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(timeout);
            while (true)
            {
                var answer = await udp.ReceiveAsync(limit.Token).ConfigureAwait(false);
                var parsed = Parse(answer.Buffer, requestId, out bool refused);
                if (parsed is not null) return parsed;
                // Fehlerstatus auf diese Anfrage (z. B. noSuchName): keine Werte, nicht bis zum Zeitlimit warten
                if (refused) return new Dictionary<string, string>();
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return new Dictionary<string, string>();
        }
        catch (SocketException)
        {
            return new Dictionary<string, string>();
        }
    }

    /// <summary>GetRequest (Version 0 = v1) als BER.</summary>
    public static byte[] BuildGet(string community, int requestId, IReadOnlyList<string> oids)
    {
        var bindings = oids.Select(oid => Tlv(0x30, [.. Tlv(0x06, EncodeOid(oid)), .. Tlv(0x05, [])])).SelectMany(b => b).ToArray();
        byte[] pdu = Tlv(0xA0, [.. Integer(requestId), .. Integer(0), .. Integer(0), .. Tlv(0x30, bindings)]);
        return Tlv(0x30, [.. Integer(0), .. Tlv(0x04, Encoding.ASCII.GetBytes(community ?? "")), .. pdu]);
    }

    /// <summary>
    /// Die Werte einer GetResponse mit dieser Kennung (OID → Text; Werte der Art OBJECT IDENTIFIER in Punktschreibweise);
    /// null bei einer anderen bzw. ungültigen oder abgeschnittenen Nachricht oder einem Fehlerstatus.
    /// </summary>
    public static IReadOnlyDictionary<string, string>? ParseResponse(byte[] message, int requestId) => Parse(message, requestId, out _);

    /// <summary>Wie <see cref="ParseResponse"/>; <paramref name="refused"/> = Antwort auf diese Anfrage mit Fehlerstatus.</summary>
    private static IReadOnlyDictionary<string, string>? Parse(byte[] message, int requestId, out bool refused)
    {
        refused = false;
        try
        {
            int at = 0;
            var message0 = Read(message, ref at, 0x30);
            int m = 0;
            Read(message0, ref m, 0x02);
            Read(message0, ref m, 0x04);
            var pdu = Read(message0, ref m, 0xA2);
            int p = 0;
            if (ToInt(Read(pdu, ref p, 0x02)) != requestId) return null;
            if (ToInt(Read(pdu, ref p, 0x02)) != 0)
            {
                refused = true;
                return null;
            }
            Read(pdu, ref p, 0x02);
            var list = Read(pdu, ref p, 0x30);
            var result = new Dictionary<string, string>(StringComparer.Ordinal);
            int l = 0;
            while (l < list.Length)
            {
                var binding = Read(list, ref l, 0x30);
                int b = 0;
                string oid = DecodeOid(Read(binding, ref b, 0x06));
                byte tag = binding[b];
                var value = Read(binding, ref b, tag);
                if (tag == 0x04) result[oid] = Encoding.UTF8.GetString(value).TrimEnd('\0');
                // Spezifikation 0.3 §7 C6 Nr. 3: sysObjectID ist ein OBJECT IDENTIFIER (Tag 06h); ein ungültiger Wert ist kein
                // Beleg (die übrigen Werte der Antwort gelten weiter)
                else if (tag == 0x06 && TryDecodeOid(value) is { } objectId) result[oid] = objectId;
            }
            return result;
        }
        catch (Exception ex) when (ex is IndexOutOfRangeException or ArgumentOutOfRangeException or FormatException or OverflowException)
        {
            return null;
        }
    }

    private static byte[] Tlv(byte tag, byte[] value) => [tag, .. Length(value.Length), .. value];

    private static byte[] Length(int length) => length < 0x80 ? [(byte)length]
        : length < 0x100 ? [0x81, (byte)length] : [0x82, (byte)(length >> 8), (byte)length];

    private static byte[] Integer(int value)
    {
        var bytes = new List<byte>();
        uint v = (uint)value;
        do
        {
            bytes.Insert(0, (byte)v);
            v >>= 8;
        } while (v != 0);
        if ((bytes[0] & 0x80) != 0 && value >= 0) bytes.Insert(0, 0);
        return Tlv(0x02, bytes.ToArray());
    }

    private static byte[] EncodeOid(string oid)
    {
        var parts = oid.Split('.').Select(p => uint.Parse(p, NumberStyles.None, CultureInfo.InvariantCulture)).ToArray();
        if (parts.Length < 2) throw new FormatException();
        var bytes = new List<byte> { (byte)(parts[0] * 40 + parts[1]) };
        foreach (var part in parts.Skip(2))
        {
            var chunk = new List<byte> { (byte)(part & 0x7F) };
            for (uint v = part >> 7; v != 0; v >>= 7) chunk.Insert(0, (byte)(0x80 | (v & 0x7F)));
            bytes.AddRange(chunk);
        }
        return bytes.ToArray();
    }

    /// <summary>
    /// Ein OBJECT IDENTIFIER nach X.690 §8.19 in Punktschreibweise. Streng: Jede Unterkennung ist eine Zahl zur Basis 128
    /// (Bit 8 = es folgt ein Byte), kürzestmöglich (kein führendes 80h), höchstens 32 Bit; das letzte Byte hat Bit 8 nicht
    /// gesetzt. Die erste Unterkennung trägt die ersten beiden Bögen (§8.19.4: X·40 + Y, X = 0, 1 oder 2; bei X = 2 auch
    /// über 79 und mehrbytig). Sonst <see cref="FormatException"/>.
    /// </summary>
    private static string DecodeOid(byte[] bytes)
    {
        if (bytes.Length == 0) throw new FormatException();
        var subIds = new List<uint>();
        uint value = 0;
        bool started = false;
        foreach (byte b in bytes)
        {
            // §8.19.2: kein führendes Byte 80h (nicht kürzestmöglich)
            if (!started && b == 0x80) throw new FormatException();
            // Mehr als 32 Bit: vor dem Schieben ablehnen (Verschiebungen in C# laufen nie über)
            if (value > uint.MaxValue >> 7) throw new FormatException();
            value = value << 7 | (uint)(b & 0x7F);
            started = true;
            if ((b & 0x80) == 0)
            {
                subIds.Add(value);
                value = 0;
                started = false;
            }
        }
        // Abgeschnitten: das letzte Byte kündigt ein weiteres an
        if (started) throw new FormatException();
        uint first = subIds[0];
        var parts = new List<uint>(subIds.Count + 1);
        if (first < 40) parts.AddRange([0, first]);
        else if (first < 80) parts.AddRange([1, first - 40]);
        else parts.AddRange([2, first - 80]);
        parts.AddRange(subIds.Skip(1));
        return string.Join('.', parts);
    }

    /// <summary>Wie <see cref="DecodeOid"/>; null statt einer Ausnahme.</summary>
    private static string? TryDecodeOid(byte[] bytes)
    {
        try
        {
            return DecodeOid(bytes);
        }
        catch (FormatException)
        {
            return null;
        }
    }

    private static int ToInt(byte[] bytes)
    {
        if (bytes.Length is 0 or > 4) throw new FormatException();
        int value = (sbyte)bytes[0];
        for (int i = 1; i < bytes.Length; i++) value = value << 8 | bytes[i];
        return value;
    }

    /// <summary>Liest ein TLV mit dem erwarteten Tag und liefert den Wert.</summary>
    private static byte[] Read(byte[] data, ref int at, byte tag)
    {
        if (data[at] != tag) throw new FormatException();
        at++;
        int length = data[at++];
        if ((length & 0x80) != 0)
        {
            int count = length & 0x7F;
            if (count is 0 or > 3) throw new FormatException();
            length = 0;
            for (int i = 0; i < count; i++) length = length << 8 | data[at++];
        }
        if (at + length > data.Length) throw new FormatException();
        var value = data.AsSpan(at, length).ToArray();
        at += length;
        return value;
    }
}
