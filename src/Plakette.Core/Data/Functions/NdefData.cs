// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Text;
using Plakette.Core.Resources;

namespace Plakette.Core.Data;

/// <summary>
/// NDEF-Nachricht (NFC Forum: NDEF, URI-, Text- und Smart-Poster-RTD, Connection Handover) als Hex-Daten für ein
/// NFC-Tag-Objekt oder HF-RFID-Blöcke; auf Wunsch mit Capability Container und NDEF-TLV (Typ-2-Tag).
/// </summary>
internal static class NdefData
{
    /// <summary>Abkürzungen der URI-RTD (Code 1 … 35); Code 0 = keine.</summary>
    private static readonly string[] s_uriPrefixes =
    [
        "", "http://www.", "https://www.", "http://", "https://", "tel:", "mailto:", "ftp://anonymous:anonymous@", "ftp://ftp.",
        "ftps://", "sftp://", "smb://", "nfs://", "ftp://", "dav://", "news:", "telnet://", "imap:", "rtsp://", "urn:", "pop:",
        "sip:", "sips:", "tftp:", "btspp://", "btl2cap://", "btgoep://", "tcpobex://", "irdaobex://", "file://", "urn:epc:id:",
        "urn:epc:tag:", "urn:epc:pat:", "urn:epc:raw:", "urn:epc:", "urn:nfc:",
    ];

    private sealed record Record(byte Tnf, byte[] Type, byte[] Payload, byte[]? Id = null);

    public static FunctionResult Evaluate(NfcFunction function, IFunctionContext context)
    {
        var records = new List<Record>();
        foreach (var source in function.Records ?? [])
        {
            if (source is null) continue;
            var built = Build(source, context);
            if (built.Error is not null) return FunctionResult.Fail(built.Error);
            records.AddRange(built.Records!);
        }
        byte[] message = Message(records);
        // B17 (DR-423): ein Typ-2-Tag fasst mit Capability Container höchstens 0xFFFE Bytes Nachricht (TLV mit drei Bytes Länge)
        if (function.IncludeCapabilityContainer && message.Length > 0xFFFE)
            return FunctionResult.Fail(string.Format(CultureInfo.CurrentCulture, DeviceStrings.Device_Nfc_TooLarge, message.Length, 0xFFFE));
        if (function.IncludeCapabilityContainer) message = WithCapabilityContainer(message);
        return FunctionResult.Ok(Convert.ToHexString(message));
    }

    private static (List<Record>? Records, string? Error) Build(NdefRecord source, IFunctionContext context)
    {
        string? Render(string? input, out string? error)
        {
            var result = context.Render(input);
            error = result.Error;
            return result.Value;
        }
        string? error;
        switch (source.Kind)
        {
            case NdefRecordKind.Empty:
                return ([new Record(0, [], [])], null);
            case NdefRecordKind.Text:
            {
                var text = Render(source.Text, out error);
                if (error is not null) return (null, error);
                // B17: Pflichtangaben (DR-415, DR-416) und kodierbarer Sprachcode (DR-423)
                if (string.IsNullOrEmpty(text)) return (null, DeviceStrings.Device_Nfc_TextMissing);
                if (string.IsNullOrWhiteSpace(source.Language)) return (null, DeviceStrings.Device_Nfc_LanguageMissing);
                if (LanguageProblem(source.Language) is { } bad) return (null, bad);
                return ([TextRecord(text!, source.Language, source.Utf16)], null);
            }
            case NdefRecordKind.SmartPoster:
            {
                var uri = Render(source.Uri, out error);
                if (error is not null) return (null, error);
                if (string.IsNullOrWhiteSpace(uri)) return (null, DeviceStrings.Device_Nfc_UriMissing);
                var inner = new List<Record> { UriRecord(uri!) };
                var languages = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var title in source.Titles ?? [])
                {
                    if (title is null) continue;
                    var text = Render(title.Text, out error);
                    if (error is not null) return (null, error);
                    // B17: Sprache je Titel nötig und eindeutig (DR-398, DR-416, DR-417)
                    if (string.IsNullOrWhiteSpace(title.Language)) return (null, DeviceStrings.Device_Nfc_LanguageMissing);
                    if (LanguageProblem(title.Language) is { } bad) return (null, bad);
                    if (!languages.Add(title.Language.Trim()))
                        return (null, string.Format(CultureInfo.CurrentCulture, DeviceStrings.Device_Nfc_LanguageDuplicate, title.Language.Trim()));
                    inner.Add(TextRecord(text!, title.Language, source.Utf16));
                }
                if (source.Action != SmartPosterAction.None)
                    inner.Add(new Record(1, Ascii("act"), [(byte)(source.Action switch { SmartPosterAction.Execute => 0, SmartPosterAction.Save => 1, _ => 2 })]));
                if (!string.IsNullOrWhiteSpace(source.TypeName)) inner.Add(new Record(1, Ascii("t"), Encoding.UTF8.GetBytes(source.TypeName.Trim())));
                if (source.Size is { } size and >= 0)
                    inner.Add(new Record(1, Ascii("s"), [(byte)(size >> 24), (byte)(size >> 16), (byte)(size >> 8), (byte)size]));
                return ([new Record(1, Ascii("Sp"), Message(inner))], null);
            }
            case NdefRecordKind.Custom:
            {
                var payload = Render(source.Payload, out error);
                if (error is not null) return (null, error);
                // B17 (DR-418): Nutzdaten nötig
                if (string.IsNullOrEmpty(payload)) return (null, DeviceStrings.Device_Nfc_PayloadMissing);
                byte[] bytes;
                if (source.PayloadIsHex)
                {
                    if (!TryHex(payload!, out bytes)) return (null, string.Format(CultureInfo.CurrentCulture, DataStrings.Data_Nfc_HexInvalid, payload));
                }
                else bytes = source.Utf16 ? Encoding.BigEndianUnicode.GetBytes(payload!) : Encoding.UTF8.GetBytes(payload!);
                byte tnf = source.TypeNameFormat switch
                {
                    NdefTypeNameFormat.Empty => 0,
                    NdefTypeNameFormat.WellKnown => 1,
                    NdefTypeNameFormat.Mime => 2,
                    NdefTypeNameFormat.AbsoluteUri => 3,
                    NdefTypeNameFormat.Unknown => 5,
                    NdefTypeNameFormat.Unchanged => 6,
                    _ => 4,
                };
                return ([new Record(tnf, Encoding.UTF8.GetBytes(source.TypeName ?? ""), bytes)], null);
            }
            case NdefRecordKind.BluetoothHandover:
                return Bluetooth(source);
            default:
            {
                var uri = Render(source.Uri, out error);
                if (error is not null) return (null, error);
                // B17 (DR-414): URI nötig
                if (string.IsNullOrWhiteSpace(uri)) return (null, DeviceStrings.Device_Nfc_UriMissing);
                return ([UriRecord(uri!)], null);
            }
        }
    }

    private static Record UriRecord(string uri)
    {
        int code = 0;
        // Längste passende Abkürzung
        for (int i = 1; i < s_uriPrefixes.Length; i++)
            if (uri.StartsWith(s_uriPrefixes[i], StringComparison.OrdinalIgnoreCase) && s_uriPrefixes[i].Length > s_uriPrefixes[code].Length) code = i;
        var rest = Encoding.UTF8.GetBytes(uri[s_uriPrefixes[code].Length..]);
        var payload = new byte[rest.Length + 1];
        payload[0] = (byte)code;
        rest.CopyTo(payload, 1);
        return new Record(1, Ascii("U"), payload);
    }

    private static Record TextRecord(string text, string language, bool utf16)
    {
        var lang = Ascii(language.Trim());
        if (lang.Length > 63) lang = lang[..63];
        var body = utf16 ? Encoding.BigEndianUnicode.GetBytes(text) : Encoding.UTF8.GetBytes(text);
        var payload = new byte[1 + lang.Length + body.Length];
        payload[0] = (byte)((utf16 ? 0x80 : 0) | lang.Length);
        lang.CopyTo(payload, 1);
        body.CopyTo(payload, 1 + lang.Length);
        return new Record(1, Ascii("T"), payload);
    }

    /// <summary>
    /// Bluetooth-Kopplung als statische Übergabe: Handover-Select-Datensatz (Version) mit Verweis auf den
    /// OOB-Datensatz „application/vnd.bluetooth.ep.oob“ (Geräteadresse, lokaler Name, Geräteklasse, Dienstklassen).
    /// </summary>
    private static (List<Record>? Records, string? Error) Bluetooth(NdefRecord source)
    {
        if (source.SecurePairing) return (null, DataStrings.Data_Nfc_SecurePairing);
        // B17 (DR-422): Geräteadresse nötig, bevor ihr Format geprüft wird
        if (string.IsNullOrWhiteSpace(source.DeviceAddress)) return (null, DeviceStrings.Device_Nfc_AddressMissing);
        var address = (source.DeviceAddress ?? "").Split(':');
        if (address.Length != 6 || !address.All(p => p.Length == 2 && TryHex(p, out _)))
            return (null, string.Format(CultureInfo.CurrentCulture, DataStrings.Data_Nfc_AddressInvalid, source.DeviceAddress ?? ""));
        var oob = new List<byte>();
        // Adresse im OOB-Block in umgekehrter Reihenfolge (niederwertiges Byte zuerst)
        for (int i = 5; i >= 0; i--) oob.Add(byte.Parse(address[i], NumberStyles.HexNumber, CultureInfo.InvariantCulture));
        if (!string.IsNullOrEmpty(source.LocalName))
        {
            var name = Encoding.UTF8.GetBytes(source.LocalName);
            oob.Add((byte)(name.Length + 1));
            oob.Add(0x09);
            oob.AddRange(name);
        }
        if (!string.IsNullOrEmpty(source.DeviceClass))
        {
            if (!TryHex(source.DeviceClass, out var cod) || cod.Length != 3)
                return (null, string.Format(CultureInfo.CurrentCulture, DeviceStrings.Device_Nfc_DeviceClassInvalid, source.DeviceClass));
            oob.Add(4);
            oob.Add(0x0D);
            oob.AddRange(cod.Reverse());
        }
        if (!string.IsNullOrEmpty(source.ServiceClasses))
        {
            if (!TryHex(source.ServiceClasses, out var uuids) || uuids.Length % 2 != 0)
                return (null, string.Format(CultureInfo.CurrentCulture, DeviceStrings.Device_Nfc_ServiceClassesInvalid, source.ServiceClasses));
            oob.Add((byte)(uuids.Length + 1));
            oob.Add(0x03);
            for (int i = 0; i < uuids.Length; i += 2)
            {
                oob.Add(uuids[i + 1]);
                oob.Add(uuids[i]);
            }
        }
        int total = oob.Count + 2;
        var payload = new List<byte> { (byte)total, (byte)(total >> 8) };
        payload.AddRange(oob);
        byte[] id = Ascii("0");
        // Alternative Carrier: Zustand „aktiv“, Verweis auf den Datensatz „0“, keine Zusatzdaten
        var carrier = new Record(1, Ascii("ac"), [0x01, (byte)id.Length, .. id, 0x00]);
        byte version = (byte)((Math.Clamp(source.MajorVersion, 0, 15) << 4) | Math.Clamp(source.MinorVersion, 0, 15));
        var select = new Record(1, Ascii("Hs"), [version, .. Message([carrier])]);
        var oobRecord = new Record(2, Ascii("application/vnd.bluetooth.ep.oob"), payload.ToArray(), id);
        return ([select, oobRecord], null);
    }

    /// <summary>NDEF-Nachricht: Datensätze mit MB/ME, kurze Form bei Nutzdaten unter 256 Bytes.</summary>
    private static byte[] Message(IReadOnlyList<Record> records)
    {
        var bytes = new List<byte>();
        for (int i = 0; i < records.Count; i++)
        {
            var r = records[i];
            bool shortRecord = r.Payload.Length < 256;
            byte header = (byte)(r.Tnf & 0x07);
            if (i == 0) header |= 0x80;
            if (i == records.Count - 1) header |= 0x40;
            if (shortRecord) header |= 0x10;
            if (r.Id is not null) header |= 0x08;
            bytes.Add(header);
            bytes.Add((byte)r.Type.Length);
            if (shortRecord) bytes.Add((byte)r.Payload.Length);
            else
            {
                int n = r.Payload.Length;
                bytes.AddRange([(byte)(n >> 24), (byte)(n >> 16), (byte)(n >> 8), (byte)n]);
            }
            if (r.Id is not null) bytes.Add((byte)r.Id.Length);
            bytes.AddRange(r.Type);
            if (r.Id is not null) bytes.AddRange(r.Id);
            bytes.AddRange(r.Payload);
        }
        if (records.Count == 0) bytes.AddRange([0xD0, 0x00, 0x00]);
        return bytes.ToArray();
    }

    /// <summary>Capability Container eines Typ-2-Tags (E1 10 Größe/8 00), NDEF-TLV (03 Länge Nachricht) und Ende-TLV (FE).</summary>
    private static byte[] WithCapabilityContainer(byte[] message)
    {
        var tlv = new List<byte> { 0x03 };
        if (message.Length < 0xFF) tlv.Add((byte)message.Length);
        else tlv.AddRange([0xFF, (byte)(message.Length >> 8), (byte)message.Length]);
        tlv.AddRange(message);
        tlv.Add(0xFE);
        int size = Math.Min(255, (tlv.Count + 7) / 8);
        return [0xE1, 0x10, (byte)size, 0x00, .. tlv];
    }

    private static byte[] Ascii(string text) => Encoding.ASCII.GetBytes(text);

    /// <summary>B17 (DR-423): Ein Sprachcode muss ASCII sein (Buchstaben, Ziffern, „-“) und in 63 Bytes passen (RTD Text).</summary>
    private static string? LanguageProblem(string language)
    {
        var code = language.Trim();
        return code.Length <= 63 && code.All(c => char.IsAsciiLetterOrDigit(c) || c == '-')
            ? null
            : string.Format(CultureInfo.CurrentCulture, DeviceStrings.Device_Nfc_NotEncodable, code);
    }

    private static bool TryHex(string text, out byte[] bytes)
    {
        string clean = new((text ?? "").Where(c => !char.IsWhiteSpace(c) && c != ':' && c != '-').ToArray());
        try
        {
            bytes = clean.Length % 2 == 0 ? Convert.FromHexString(clean) : [];
            return clean.Length % 2 == 0;
        }
        catch (FormatException)
        {
            bytes = [];
            return false;
        }
    }
}
