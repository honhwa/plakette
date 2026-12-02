// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Numerics;
using System.Text;
using Plakette.Core.Data;
using Plakette.Core.Resources;

namespace Plakette.Core.Printing.Jobs;

/// <summary>
/// EPC-Kodierung nach dem GS1 EPC Tag Data Standard (Kapitel 14 DA-428 … DA-437, DR-322 … DR-346): aus den Feldern eines
/// Schemas die Binärkodierung als Hex für ein RFID-Datenfeld. Namen der Felder (<see cref="EpcFunction.Fields"/>, Eingänge
/// mit Platzhaltern): <c>companyPrefix</c> und je Schema <c>itemReference</c> (mit Indikatorziffer vorn), <c>serial</c>,
/// <c>serialReference</c> (SSCC, mit Erweiterungsziffer vorn), <c>locationReference</c>, <c>extension</c>,
/// <c>assetType</c>, <c>assetReference</c>, <c>serviceReference</c>, <c>documentType</c>, <c>generalManager</c>,
/// <c>objectClass</c>, <c>cageCode</c>, <c>partNumber</c>. Statt Präfix und Referenz geht auch der ganze Schlüssel
/// (<c>gtin</c> mit 13 oder 14 Ziffern, <c>sscc</c>, <c>gln</c>, <c>grai</c>, <c>giai</c>, <c>gsrn</c>, <c>gdti</c>) mit
/// <c>companyPrefixLength</c>. Die 64-Bit-Schemas brauchen die Tabelle der Firmenpräfix-Indizes von GS1 und sind ein Fehler.
/// </summary>
public static class EpcEncoder
{
    /// <summary>Die Feldnamen je Schema (für Designer und Prüfung).</summary>
    public static IReadOnlyList<string> FieldNames(EpcScheme scheme) => scheme switch
    {
        EpcScheme.Sgtin96 or EpcScheme.Sgtin198 or EpcScheme.Sgtin96Ean13 => ["companyPrefix", "itemReference", "serial", "gtin", "companyPrefixLength"],
        EpcScheme.Sscc96 or EpcScheme.Sscc96Ean128 => ["companyPrefix", "serialReference", "sscc", "companyPrefixLength"],
        EpcScheme.Sgln96 or EpcScheme.Sgln195 => ["companyPrefix", "locationReference", "extension", "gln", "companyPrefixLength"],
        EpcScheme.Grai96 or EpcScheme.Grai170 => ["companyPrefix", "assetType", "serial", "grai", "companyPrefixLength"],
        EpcScheme.Giai96 or EpcScheme.Giai202 => ["companyPrefix", "assetReference", "giai", "companyPrefixLength"],
        EpcScheme.Gsrn96 => ["companyPrefix", "serviceReference", "gsrn", "companyPrefixLength"],
        EpcScheme.Gdti96 or EpcScheme.Gdti113 => ["companyPrefix", "documentType", "serial", "gdti", "companyPrefixLength"],
        EpcScheme.Gid96 => ["generalManager", "objectClass", "serial"],
        EpcScheme.Dod96 => ["cageCode", "serial"],
        EpcScheme.AdiVar => ["cageCode", "partNumber", "serial"],
        _ => [],
    };

    /// <summary>Die Auswertung der Funktion (Eingänge einsetzen, kodieren).</summary>
    public static FunctionResult Evaluate(EpcFunction function, IFunctionContext context)
    {
        ArgumentNullException.ThrowIfNull(function);
        ArgumentNullException.ThrowIfNull(context);
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, input) in function.Fields ?? [])
        {
            var rendered = context.Render(input);
            if (rendered.Error is not null) return rendered;
            values[name] = rendered.Value ?? "";
        }
        try
        {
            return FunctionResult.Ok(Encode(function.Scheme, function.Filter, values));
        }
        catch (FormatException ex)
        {
            return FunctionResult.Fail(ex.Message);
        }
    }

    /// <summary>Kodiert die Felder <paramref name="fields"/> im Schema <paramref name="scheme"/> mit Filterwert <paramref name="filter"/> als Hex.</summary>
    /// <exception cref="FormatException">Ein Feld fehlt, ist ungültig oder zu groß (übersetzte Meldung).</exception>
    public static string Encode(EpcScheme scheme, int filter, IReadOnlyDictionary<string, string> fields)
    {
        ArgumentNullException.ThrowIfNull(fields);
        var f = new Fields(fields);
        var bits = new BitBuilder();
        switch (scheme)
        {
            case EpcScheme.Sgtin96 or EpcScheme.Sgtin96Ean13 or EpcScheme.Sgtin198:
            {
                var (prefix, reference) = f.Split("gtin", 14, "itemReference", scheme == EpcScheme.Sgtin96Ean13);
                int p = Partition(prefix);
                Header(bits, scheme == EpcScheme.Sgtin198 ? 0x36 : 0x30, filter, p);
                CompanyAndReference(bits, prefix, reference, p, s_sgtin);
                if (scheme == EpcScheme.Sgtin198) bits.Alphanumeric(f.Text("serial", 20), 140);
                else bits.Number(f.Integer("serial", 38, leadingZeros: false), 38);
                break;
            }
            case EpcScheme.Sscc96 or EpcScheme.Sscc96Ean128:
            {
                var (prefix, reference) = f.Split("sscc", 18, "serialReference", false);
                int p = Partition(prefix);
                Header(bits, 0x31, filter, p);
                CompanyAndReference(bits, prefix, reference, p, s_sscc);
                bits.Number(0, 24);
                break;
            }
            case EpcScheme.Sgln96 or EpcScheme.Sgln195:
            {
                var (prefix, reference) = f.Split("gln", 13, "locationReference", false);
                int p = Partition(prefix);
                Header(bits, scheme == EpcScheme.Sgln195 ? 0x39 : 0x32, filter, p);
                CompanyAndReference(bits, prefix, reference, p, s_sgln);
                if (scheme == EpcScheme.Sgln195) bits.Alphanumeric(f.Text("extension", 20), 140);
                else bits.Number(f.Integer("extension", 41, leadingZeros: false), 41);
                break;
            }
            case EpcScheme.Grai96 or EpcScheme.Grai170:
            {
                var (prefix, reference) = f.Split("grai", 13, "assetType", false);
                int p = Partition(prefix);
                Header(bits, scheme == EpcScheme.Grai170 ? 0x37 : 0x33, filter, p);
                CompanyAndReference(bits, prefix, reference, p, s_grai);
                if (scheme == EpcScheme.Grai170) bits.Alphanumeric(f.Text("serial", 16), 112);
                else bits.Number(f.Integer("serial", 38, leadingZeros: false), 38);
                break;
            }
            case EpcScheme.Giai96:
            {
                string prefix = f.Digits("companyPrefix");
                int p = Partition(prefix);
                Header(bits, 0x34, filter, p);
                var (cpBits, _, refBits, refDigits) = s_giai96[p];
                bits.Number(BigInteger.Parse(prefix, CultureInfo.InvariantCulture), cpBits);
                string asset = f.Digits("assetReference");
                if (asset.Length > refDigits || (asset.Length > 1 && asset[0] == '0')) throw Invalid("assetReference", asset);
                bits.Number(BigInteger.Parse(asset, CultureInfo.InvariantCulture), refBits);
                break;
            }
            case EpcScheme.Giai202:
            {
                string prefix = f.Digits("companyPrefix");
                int p = Partition(prefix);
                Header(bits, 0x38, filter, p);
                var (cpBits, _, refBits, refChars) = s_giai202[p];
                bits.Number(BigInteger.Parse(prefix, CultureInfo.InvariantCulture), cpBits);
                bits.Alphanumeric(f.Text("assetReference", refChars), refBits);
                break;
            }
            case EpcScheme.Gsrn96:
            {
                var (prefix, reference) = f.Split("gsrn", 18, "serviceReference", false);
                int p = Partition(prefix);
                Header(bits, 0x2D, filter, p);
                CompanyAndReference(bits, prefix, reference, p, s_gsrn);
                bits.Number(0, 24);
                break;
            }
            case EpcScheme.Gdti96 or EpcScheme.Gdti113:
            {
                var (prefix, reference) = f.Split("gdti", 13, "documentType", false);
                int p = Partition(prefix);
                Header(bits, scheme == EpcScheme.Gdti113 ? 0x3A : 0x2C, filter, p);
                CompanyAndReference(bits, prefix, reference, p, s_gdti);
                if (scheme == EpcScheme.Gdti113)
                {
                    // 17 Ziffern mit führender 1 (bewahrt führende Nullen)
                    string serial = f.Digits("serial");
                    if (serial.Length > 17) throw Invalid("serial", serial);
                    bits.Number(BigInteger.Parse("1" + serial.PadLeft(17, '0'), CultureInfo.InvariantCulture) - BigInteger.Pow(10, 17), 58);
                }
                else bits.Number(f.Integer("serial", 41, leadingZeros: false), 41);
                break;
            }
            case EpcScheme.Gid96:
                bits.Number(0x35, 8);
                bits.Number(f.Integer("generalManager", 28, leadingZeros: true), 28);
                bits.Number(f.Integer("objectClass", 24, leadingZeros: true), 24);
                bits.Number(f.Integer("serial", 36, leadingZeros: true), 36);
                break;
            case EpcScheme.Dod96:
            {
                bits.Number(0x2F, 8);
                CheckFilter(filter, 15);
                bits.Number(filter, 4);
                string cage = f.Text("cageCode", 6).ToUpperInvariant();
                if (cage.Length is < 5 or > 6) throw Invalid("cageCode", cage);
                foreach (char c in cage.PadLeft(6, ' ')) bits.Number(c, 8);
                bits.Number(f.Integer("serial", 36, leadingZeros: true), 36);
                break;
            }
            case EpcScheme.AdiVar:
            {
                bits.Number(0x3B, 8);
                CheckFilter(filter, 63);
                bits.Number(filter, 6);
                string cage = f.Text("cageCode", 6).ToUpperInvariant();
                if (cage.Length is < 5 or > 6) throw Invalid("cageCode", cage);
                // CAGE (5 Zeichen) bzw. DoDAAC (6 Zeichen) in 36 Bit: ein CAGE-Code mit vorangestelltem „#“
                bits.SixBit(cage.PadLeft(6, '#'), terminate: false);
                bits.SixBit(f.Text("partNumber", 32).ToUpperInvariant(), terminate: true);
                bits.SixBit(f.Text("serial", 30).ToUpperInvariant(), terminate: true);
                // Variable Länge: auf ganze Wörter (16 Bit) auffüllen
                bits.PadTo(16);
                break;
            }
            default:
                throw new FormatException(string.Format(CultureInfo.CurrentCulture, JobStrings.Job_Epc_SchemeUnsupported, scheme));
        }
        return bits.ToHex();
    }

    // Partitionstabellen: (Bits Firmenpräfix, Ziffern Firmenpräfix, Bits Referenz, Ziffern bzw. Zeichen Referenz) je Partition 0 … 6
    private static readonly (int, int, int, int)[] s_sgtin = [(40, 12, 4, 1), (37, 11, 7, 2), (34, 10, 10, 3), (30, 9, 14, 4), (27, 8, 17, 5), (24, 7, 20, 6), (20, 6, 24, 7)];
    private static readonly (int, int, int, int)[] s_sscc = [(40, 12, 18, 5), (37, 11, 21, 6), (34, 10, 24, 7), (30, 9, 28, 8), (27, 8, 31, 9), (24, 7, 34, 10), (20, 6, 38, 11)];
    private static readonly (int, int, int, int)[] s_sgln = [(40, 12, 1, 0), (37, 11, 4, 1), (34, 10, 7, 2), (30, 9, 11, 3), (27, 8, 14, 4), (24, 7, 17, 5), (20, 6, 21, 6)];
    private static readonly (int, int, int, int)[] s_grai = [(40, 12, 4, 0), (37, 11, 7, 1), (34, 10, 10, 2), (30, 9, 14, 3), (27, 8, 17, 4), (24, 7, 20, 5), (20, 6, 24, 6)];
    private static readonly (int, int, int, int)[] s_giai96 = [(40, 12, 42, 13), (37, 11, 45, 14), (34, 10, 48, 15), (30, 9, 52, 16), (27, 8, 55, 17), (24, 7, 58, 18), (20, 6, 62, 19)];
    private static readonly (int, int, int, int)[] s_giai202 = [(40, 12, 148, 18), (37, 11, 151, 19), (34, 10, 154, 20), (30, 9, 158, 21), (27, 8, 161, 22), (24, 7, 164, 23), (20, 6, 168, 24)];
    private static readonly (int, int, int, int)[] s_gsrn = [(40, 12, 18, 5), (37, 11, 21, 6), (34, 10, 24, 7), (30, 9, 28, 8), (27, 8, 31, 9), (24, 7, 34, 10), (20, 6, 38, 11)];
    private static readonly (int, int, int, int)[] s_gdti = [(40, 12, 1, 0), (37, 11, 4, 1), (34, 10, 7, 2), (30, 9, 11, 3), (27, 8, 14, 4), (24, 7, 17, 5), (20, 6, 21, 6)];

    /// <summary>Partition aus der Länge des Firmenpräfixes (6 … 12 Ziffern).</summary>
    private static int Partition(string prefix)
    {
        if (prefix.Length is < 6 or > 12) throw Invalid("companyPrefix", prefix);
        return 12 - prefix.Length;
    }

    private static void Header(BitBuilder bits, int header, int filter, int partition)
    {
        bits.Number(header, 8);
        CheckFilter(filter, 7);
        bits.Number(filter, 3);
        bits.Number(partition, 3);
    }

    private static void CheckFilter(int filter, int max)
    {
        if (filter < 0 || filter > max) throw new FormatException(string.Format(CultureInfo.CurrentCulture, JobStrings.Job_Epc_Filter, filter, max));
    }

    private static void CompanyAndReference(BitBuilder bits, string prefix, string reference, int partition, (int, int, int, int)[] table)
    {
        var (cpBits, _, refBits, refDigits) = table[partition];
        if (reference.Length != refDigits) throw new FormatException(string.Format(CultureInfo.CurrentCulture, JobStrings.Job_Epc_ReferenceLength, refDigits, prefix.Length, reference));
        bits.Number(BigInteger.Parse(prefix, CultureInfo.InvariantCulture), cpBits);
        bits.Number(refDigits == 0 ? BigInteger.Zero : BigInteger.Parse(reference, CultureInfo.InvariantCulture), refBits);
    }

    private static FormatException Invalid(string field, string value) =>
        new(string.Format(CultureInfo.CurrentCulture, JobStrings.Job_Epc_FieldInvalid, field, value));

    /// <summary>Die Felder einer Kodierung mit Prüfung.</summary>
    private sealed class Fields(IReadOnlyDictionary<string, string> values)
    {
        private string? Raw(string name) => values.TryGetValue(name, out var v) ? v.Trim() : null;

        public string Text(string name, int maxLength)
        {
            string value = Raw(name) ?? throw new FormatException(string.Format(CultureInfo.CurrentCulture, JobStrings.Job_Epc_FieldMissing, name));
            if (value.Length == 0 || value.Length > maxLength) throw Invalid(name, value);
            return value;
        }

        public string Digits(string name)
        {
            string value = Raw(name) ?? throw new FormatException(string.Format(CultureInfo.CurrentCulture, JobStrings.Job_Epc_FieldMissing, name));
            if (value.Length == 0 || !value.All(char.IsAsciiDigit)) throw Invalid(name, value);
            return value;
        }

        public BigInteger Integer(string name, int bitCount, bool leadingZeros)
        {
            string digits = Digits(name);
            if (!leadingZeros && digits.Length > 1 && digits[0] == '0') throw Invalid(name, digits);
            var number = BigInteger.Parse(digits, CultureInfo.InvariantCulture);
            if (number >= BigInteger.One << bitCount) throw Invalid(name, digits);
            return number;
        }

        /// <summary>
        /// Firmenpräfix und Referenz: aus den Feldern bzw. aus dem ganzen Schlüssel (<paramref name="key"/> mit
        /// <paramref name="keyLength"/> Ziffern und Prüfziffer am Ende) und <c>companyPrefixLength</c>. Bei GTIN und SSCC
        /// steht die Indikator- bzw. Erweiterungsziffer vor der Referenz.
        /// </summary>
        public (string Prefix, string Reference) Split(string key, int keyLength, string referenceName, bool ean13)
        {
            if (Raw(key) is { Length: > 0 } whole)
            {
                if (!whole.All(char.IsAsciiDigit)) throw Invalid(key, whole);
                if (ean13 && whole.Length == 13) whole = "0" + whole;
                if (key == "gtin" && whole.Length == 13) whole = "0" + whole;
                if (whole.Length != keyLength) throw Invalid(key, whole);
                string lengthText = Raw("companyPrefixLength") ?? throw new FormatException(string.Format(CultureInfo.CurrentCulture, JobStrings.Job_Epc_FieldMissing, "companyPrefixLength"));
                if (!int.TryParse(lengthText, NumberStyles.None, CultureInfo.InvariantCulture, out int cpLength) || cpLength is < 6 or > 12)
                    throw Invalid("companyPrefixLength", lengthText);
                // GTIN/SSCC: erste Ziffer (Indikator/Erweiterung) vor die Referenz; Prüfziffer am Ende weglassen
                bool leadingDigit = key is "gtin" or "sscc";
                string body = whole[..^1];
                if (key is "grai" or "gdti" or "gln") body = whole[..13][..^1];
                if (leadingDigit)
                {
                    string prefix = body.Substring(1, cpLength);
                    return (prefix, body[0] + body[(1 + cpLength)..]);
                }
                if (key == "gsrn") return (body[..cpLength], body[cpLength..]);
                return (body[..cpLength], body[cpLength..]);
            }
            return (Digits("companyPrefix"), Raw(referenceName) is { } r && (r.Length == 0 || r.All(char.IsAsciiDigit)) ? r : Digits(referenceName));
        }
    }

    /// <summary>Baut eine Bitfolge (höchstwertiges Bit zuerst).</summary>
    private sealed class BitBuilder
    {
        private readonly List<bool> _bits = [];

        public void Number(BigInteger value, int count)
        {
            if (value < 0 || value >= BigInteger.One << count) throw new FormatException(string.Format(CultureInfo.CurrentCulture, JobStrings.Job_Epc_FieldInvalid, "", value));
            for (int i = count - 1; i >= 0; i--) _bits.Add(((value >> i) & 1) == 1);
        }

        /// <summary>7-Bit-Zeichen (Zeichensatz von GS1 AI 82), mit Nullen auf <paramref name="count"/> Bits aufgefüllt.</summary>
        public void Alphanumeric(string text, int count)
        {
            int start = _bits.Count;
            foreach (char c in text)
            {
                if (!IsAi82(c)) throw new FormatException(string.Format(CultureInfo.CurrentCulture, JobStrings.Job_Epc_Character, c, text));
                Number(c, 7);
            }
            while (_bits.Count - start < count) _bits.Add(false);
        }

        /// <summary>6-Bit-Zeichen (ADI: A–Z, 0–9, „-“, „/“), auf Wunsch mit Ende 000000.</summary>
        public void SixBit(string text, bool terminate)
        {
            foreach (char c in text)
            {
                if (!(c is (>= 'A' and <= 'Z') or (>= '0' and <= '9') or '-' or '/' or '#')) throw new FormatException(string.Format(CultureInfo.CurrentCulture, JobStrings.Job_Epc_Character, c, text));
                Number(c & 0x3F, 6);
            }
            if (terminate) Number(0, 6);
        }

        public void PadTo(int multiple)
        {
            while (_bits.Count % multiple != 0) _bits.Add(false);
        }

        /// <summary>Hex in ganzen Wörtern (16 Bit, wie Gen 2 schreibt; z. B. SGTIN-198 → 208 Bit).</summary>
        public string ToHex()
        {
            PadTo(16);
            var sb = new StringBuilder(_bits.Count / 4);
            for (int i = 0; i < _bits.Count; i += 4)
            {
                int nibble = (_bits[i] ? 8 : 0) | (_bits[i + 1] ? 4 : 0) | (_bits[i + 2] ? 2 : 0) | (_bits[i + 3] ? 1 : 0);
                sb.Append("0123456789ABCDEF"[nibble]);
            }
            return sb.ToString();
        }

        private static bool IsAi82(char c) =>
            c is (>= 'A' and <= 'Z') or (>= 'a' and <= 'z') or (>= '0' and <= '9') or '!' or '"' or '%' or '&' or '\'' or '(' or ')' or '*' or '+' or ','
                or '-' or '.' or '/' or ':' or ';' or '<' or '=' or '>' or '?' or '_';
    }
}
