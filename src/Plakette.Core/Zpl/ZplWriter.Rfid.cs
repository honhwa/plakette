// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Numerics;
using System.Text;
using Plakette.Core.Data;
using Plakette.Core.Model;
using Plakette.Core.Resources;

namespace Plakette.Core.Zpl;

// B10: RFID im ZPL (Kapitel 14 DR-296 … DR-385, DR-501 … DR-505): Einrichtung ^RS/^RW/^RR, Schreiben ^RFW, Passwörter,
// Sperren ^RLM/^RLB, Read & Print ^RFR mit ^FN
public static partial class ZplWriter
{
    /// <summary>Größte Zahl der Versuche mit neuen Etiketten (<c>^RS</c> n).</summary>
    private const int MaxRfidLabelsToTry = 10;

    /// <summary>Größte Zahl der Wiederholungen beim Schreiben (<c>^RR</c>).</summary>
    private const int MaxRfidRetries = 10;

    /// <summary>Text eines RFID-Datenfelds als Hex-Bytes (für <c>^RFW,H</c>); wirft eine übersetzte Meldung.</summary>
    /// <param name="type">Datentyp des Felds.</param>
    /// <param name="value">Der eingesetzte Wert.</param>
    /// <exception cref="FormatException">Der Wert passt nicht zum Datentyp (übersetzte Meldung).</exception>
    public static string RfidHex(RfidDataType type, string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        string text = value.Trim();
        string hex;
        switch (type)
        {
            case RfidDataType.Hex or RfidDataType.Block or RfidDataType.Epc:
                hex = text.Replace(" ", "", StringComparison.Ordinal).ToUpperInvariant();
                if (hex.Length == 0 || hex.Any(c => !Uri.IsHexDigit(c)) || hex.Length % 2 != 0)
                    throw new FormatException(string.Format(CultureInfo.CurrentCulture, JobStrings.Job_Rfid_HexInvalid, value));
                break;
            case RfidDataType.Ascii or RfidDataType.StringLeft or RfidDataType.StringRight:
                if (value.Any(c => c > 0x7F)) throw new FormatException(string.Format(CultureInfo.CurrentCulture, JobStrings.Job_Rfid_AsciiInvalid, value));
                hex = Convert.ToHexString(Encoding.ASCII.GetBytes(value));
                break;
            case RfidDataType.WideStringLeft or RfidDataType.WideStringRight:
                hex = Convert.ToHexString(Encoding.BigEndianUnicode.GetBytes(value));
                break;
            case RfidDataType.Numeric or RfidDataType.BinaryBigEndian or RfidDataType.BinaryLittleEndian:
                if (text.Length == 0 || !text.All(char.IsAsciiDigit) || !BigInteger.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var number))
                    throw new FormatException(string.Format(CultureInfo.CurrentCulture, JobStrings.Job_Rfid_NumberInvalid, value));
                byte[] bytes = number.ToByteArray(isUnsigned: true, isBigEndian: true);
                if (bytes.Length == 0) bytes = [0];
                if (type == RfidDataType.BinaryLittleEndian) Array.Reverse(bytes);
                hex = Convert.ToHexString(bytes);
                break;
            default:
                throw new FormatException(string.Format(CultureInfo.CurrentCulture, JobStrings.Job_Rfid_HexInvalid, value));
        }
        // Gen 2 schreibt in Wörtern (2 Bytes): Zeichenketten links- bzw. rechtsbündig mit 00, Zahlen vorn aufgefüllt
        if (hex.Length % 4 != 0)
        {
            bool right = type is RfidDataType.StringRight or RfidDataType.WideStringRight or RfidDataType.Numeric or RfidDataType.BinaryBigEndian;
            bool left = type is RfidDataType.Ascii or RfidDataType.StringLeft or RfidDataType.WideStringLeft or RfidDataType.BinaryLittleEndian;
            if (right) hex = "00" + hex;
            else if (left) hex += "00";
            else throw new FormatException(string.Format(CultureInfo.CurrentCulture, JobStrings.Job_Rfid_WordLength, value));
        }
        return hex;
    }

    /// <summary>Ein Passwort des Tags (Zugang, Kill) als 8 Hex-Zeichen: 8 Hex-Zeichen, eine Zahl (32 Bit) oder 4 ASCII-Zeichen.</summary>
    /// <exception cref="FormatException">Keines davon (übersetzte Meldung).</exception>
    public static string RfidPassword(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        string text = value.Trim();
        if (text.Length == 8 && text.All(Uri.IsHexDigit)) return text.ToUpperInvariant();
        if (text.Length > 0 && text.All(char.IsAsciiDigit) && uint.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out uint number))
            return number.ToString("X8", CultureInfo.InvariantCulture);
        if (text.Length == 4 && text.All(c => c is >= ' ' and <= '~')) return Convert.ToHexString(Encoding.ASCII.GetBytes(text));
        throw new FormatException(string.Format(CultureInfo.CurrentCulture, JobStrings.Job_Rfid_PasswordInvalid));
    }

    private static char LockLetter(RfidLockAction action) => action switch
    {
        RfidLockAction.Lock or RfidLockAction.Relock => 'L',
        RfidLockAction.Unlock => 'U',
        RfidLockAction.PermanentLock or RfidLockAction.PermanentRelock => 'P',
        RfidLockAction.PermanentUnlock => 'O',
        _ => ' ',
    };

    /// <summary>Blocklisten „1,3,5-7“ als zusammenhängende Bereiche (Start, Anzahl); null bei einem Fehler.</summary>
    internal static List<(int Start, int Count)>? BlockRanges(string list)
    {
        var result = new List<(int, int)>();
        foreach (var part in list.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var bounds = part.Split('-', StringSplitOptions.TrimEntries);
            if (bounds.Length is < 1 or > 2 || !int.TryParse(bounds[0], NumberStyles.None, CultureInfo.InvariantCulture, out int start)) return null;
            int end = start;
            if (bounds.Length == 2 && !int.TryParse(bounds[1], NumberStyles.None, CultureInfo.InvariantCulture, out end)) return null;
            if (end < start) return null;
            result.Add((start, end - start + 1));
        }
        return result.Count == 0 ? null : result;
    }

    private sealed partial class BlockWriter
    {
        /// <summary>Feldnummern für gelesene Tag-Daten (Read &amp; Print): Kennung des Objekts → Nummer.</summary>
        private readonly Dictionary<string, int> _readNumbers = new(StringComparer.Ordinal);

        /// <summary>
        /// Der RFID-Tag eines Etiketts als ZPL (Gen 2): Einrichtung <c>^RS8,p,v,n,e</c>, Leistung <c>^RW</c>,
        /// Wiederholungen <c>^RR</c>, je Datenfeld <c>^RFW,H,Block,Bytes,Bank</c> (die EPC-Bank ab Wort 2), Passwörter
        /// <c>^RFW,H,P</c>, Sperren <c>^RLB</c> (Blöcke dauerhaft) und <c>^RLM,k,a,e,u</c>. Ohne „Auf den Tag schreiben“
        /// nur die Einrichtung.
        /// </summary>
        private string TagField(RfidTagItem rfid)
        {
            // Was Plakette (noch) nicht als ZPL senden kann, ist ein Fehler am Objekt – nie still weggelassen
            string? unsupported = rfid.VerifyWrite ? "verifyWrite" : rfid.CheckValidEpc ? "checkValidEpc" : rfid.Eas is not null ? "eas"
                : rfid.PowerLevel != RfidPowerLevel.Normal ? "powerLevel" : rfid.MarginRead ? "marginRead" : null;
            if (unsupported is not null) throw ItemError(rfid, string.Format(CultureInfo.CurrentCulture, JobStrings.Job_Rfid_NotPrinted, unsupported));

            var sb = new StringBuilder();
            string tagType = "8";
            if (rfid.TagType is { } type)
            {
                string compact = type.Replace(" ", "", StringComparison.Ordinal);
                if (!(compact.Equals("gen2", StringComparison.OrdinalIgnoreCase) || compact == "8" || compact.Equals("epcgen2", StringComparison.OrdinalIgnoreCase)
                      || compact.Equals("uhfgen2", StringComparison.OrdinalIgnoreCase)))
                    throw ItemError(rfid, string.Format(CultureInfo.CurrentCulture, JobStrings.Job_Rfid_TagType, type));
            }
            if (rfid.MaxBadTags is { } bad && bad is < 1 or > MaxRfidLabelsToTry)
                throw ItemError(rfid, string.Format(CultureInfo.CurrentCulture, JobStrings.Job_Rfid_LabelsToTry, bad, MaxRfidLabelsToTry));
            if (rfid.Retries is { } retries && retries > MaxRfidRetries)
                throw ItemError(rfid, string.Format(CultureInfo.CurrentCulture, JobStrings.Job_Rfid_Retries, retries, MaxRfidRetries));
            if (rfid.TagType is not null || rfid.ProgramPositionMm is not null || rfid.VoidLengthMm is not null || rfid.MaxBadTags is not null || rfid.ErrorHandling is not null)
            {
                string position = rfid.ProgramPositionMm is { } mm
                    ? (mm >= 0 ? "F" : "B") + Math.Round(Math.Abs(mm), MidpointRounding.AwayFromZero).ToString(CultureInfo.InvariantCulture) : "";
                string voidLength = rfid.VoidLengthMm is { } v ? Units.ToDots(v, _dpi).ToString(CultureInfo.InvariantCulture) : "";
                string tries = rfid.MaxBadTags?.ToString(CultureInfo.InvariantCulture) ?? "";
                string handling = rfid.ErrorHandling switch
                {
                    RfidErrorHandling.Pause => "P",
                    RfidErrorHandling.Error => "E",
                    RfidErrorHandling.None => "N",
                    _ => "",
                };
                sb.Append(Invariant($"^RS{tagType},{position},{voidLength},{tries},{handling}").TrimEnd(',')).Append('\n');
            }
            if (rfid.ReadPower is not null || rfid.WritePower is not null || rfid.Antenna is not null)
                sb.Append(Invariant($"^RW{rfid.ReadPower},{rfid.WritePower},{rfid.Antenna}").TrimEnd(',')).Append('\n');
            if (rfid.Retries is { } r) sb.Append(Invariant($"^RR{r}\n"));
            if (!rfid.WriteEnabled) return sb.ToString();

            char kill = ' ', access = ' ', epc = ' ', user = ' ';
            var blockLocks = new List<(int Start, int Count)>();
            foreach (var field in rfid.Fields ?? [])
            {
                if (field is null) continue;
                string value = Render(rfid, field.Data);
                // Ein leeres Feld schreibt nichts (z. B. nur Sperren)
                if (value.Length > 0)
                {
                    string hex;
                    try
                    {
                        hex = RfidHex(field.DataType, value);
                    }
                    catch (FormatException ex)
                    {
                        throw ItemError(rfid, ex.Message);
                    }
                    if (field.EpcHeader is { } header && !hex.StartsWith(header.Replace(" ", "", StringComparison.Ordinal).ToUpperInvariant(), StringComparison.Ordinal))
                        throw ItemError(rfid, string.Format(CultureInfo.CurrentCulture, JobStrings.Job_Rfid_EpcHeader, header, hex));
                    (int bank, int block) = field.Bank switch
                    {
                        RfidBank.Epc => (1, 2 + field.StartBlock),
                        RfidBank.User => (3, field.StartBlock),
                        RfidBank.Reserved => (0, field.StartBlock),
                        RfidBank.Tid => throw ItemError(rfid, JobStrings.Job_Rfid_TidReadOnly),
                        _ => throw ItemError(rfid, string.Format(CultureInfo.CurrentCulture, JobStrings.Job_Rfid_BankNotGen2, field.Bank)),
                    };
                    if (field.Bank == RfidBank.Epc && field.StartBlock == 0)
                    {
                        // Der ganze EPC (Referenz ^RF, m): genau 96 Bit über „E“ (EPC 96-bit, jeder RFID-Drucker), jede
                        // andere Länge über „A“ – der Drucker passt die Länge in den PC-Bits an (ZPL-010). Über Bank 1
                        // ab Wort 2 bliebe die alte Länge im PC-Wort stehen
                        sb.Append(Invariant($"^RFW,H,,,{(hex.Length == 24 ? 'E' : 'A')}^FD{hex}^FS\n"));
                    }
                    else sb.Append(Invariant($"^RFW,H,{block},{hex.Length / 2},{bank}^FD{hex}^FS\n"));
                }
                if (field.Lock == RfidLockAction.Preserve) continue;
                char letter = LockLetter(field.Lock);
                if (field.LockBlocks is { } list)
                {
                    if (field.Bank != RfidBank.User || field.Lock != RfidLockAction.PermanentLock)
                        throw ItemError(rfid, JobStrings.Job_Rfid_BlockLock);
                    var ranges = BlockRanges(list) ?? throw ItemError(rfid, string.Format(CultureInfo.CurrentCulture, JobStrings.Job_Rfid_BlockList, list));
                    blockLocks.AddRange(ranges);
                    continue;
                }
                switch (field.Bank)
                {
                    case RfidBank.Epc: epc = letter; break;
                    case RfidBank.User: user = letter; break;
                    case RfidBank.Reserved: kill = letter; access = letter; break;
                    default: throw ItemError(rfid, string.Format(CultureInfo.CurrentCulture, JobStrings.Job_Rfid_BankNotLockable, field.Bank));
                }
            }

            string? accessHex = null, killHex = null;
            try
            {
                if (rfid.AccessPassword is { } a && Render(rfid, a) is { Length: > 0 } accessValue) accessHex = RfidPassword(accessValue);
                if (rfid.KillPassword is { } k && Render(rfid, k) is { Length: > 0 } killValue) killHex = RfidPassword(killValue);
            }
            catch (FormatException ex)
            {
                throw ItemError(rfid, ex.Message);
            }
            if (accessHex is not null || killHex is not null) sb.Append(Invariant($"^RFW,H,P^FD{accessHex ?? ""}{(killHex is null ? "" : "," + killHex)}^FS\n"));

            // Sperren und Entsperren (umkehrbar) verlangen ein eigenes Zugangspasswort (DR-361)
            bool reversible = new[] { kill, access, epc, user }.Any(c => c is 'L' or 'U');
            if (reversible && accessHex is null or "00000000") throw ItemError(rfid, JobStrings.Job_Rfid_LockNeedsPassword);
            foreach (var (start, count) in blockLocks) sb.Append(Invariant($"^RLB,{start},{count}^FS\n"));
            if (kill != ' ' || access != ' ' || epc != ' ' || user != ' ')
            {
                string locks = Invariant($"^RLM,{L(kill)},{L(access)},{L(epc)},{L(user)}").TrimEnd(',');
                sb.Append(locks).Append("^FS\n");
            }
            return sb.ToString();

            static string L(char c) => c == ' ' ? "" : c.ToString();
        }

        /// <summary>Setzt die Werte in einen Inhalt des Tags ein; ein Fehler ist ein Fehler am Objekt.</summary>
        private string Render(LabelItem item, string? content)
        {
            var template = Template.Parse(content ?? "");
            if (!template.IsValid) throw ItemError(item, template.Error!);
            try
            {
                return template.Render(_data.Values);
            }
            catch (TemplateException ex)
            {
                throw ItemError(item, ex.Message);
            }
        }

        /// <summary>Die Quelle für Read &amp; Print eines Texts oder Barcodes; null = keine.</summary>
        private static RfidReadSource? ReadSource(LabelItem item) => item switch
        {
            TextItem text => text.ReadFromTag,
            BarcodeItem barcode => barcode.ReadFromTag,
            _ => null,
        };

        /// <summary>
        /// Read &amp; Print (DR-377 … DR-385, DR-503): <c>^RFR,f,Block,Bytes,Bank^FN{n}^FS</c> liest den Tag in das Feld
        /// <c>n</c>, das Objekt druckt <c>^FN{n}</c> statt seiner Daten. Nur als Druckerelement (DR-294).
        /// </summary>
        private string ReadAndPrint(LabelItem item, RfidReadSource read, string field, bool graphic)
        {
            if (graphic) throw ItemError(item, JobStrings.Job_Rfid_ReadNeedsElement);
            if (read.Format == RfidReadFormat.Numeric) throw ItemError(item, string.Format(CultureInfo.CurrentCulture, JobStrings.Job_Rfid_NotPrinted, "readFromTag.format"));
            char format = read.Format == RfidReadFormat.Ascii ? 'A' : 'H';
            string location;
            if (read.Source == RfidReadSourceKind.Epc && read.Start == 0 && read.Length == 0)
            {
                location = ",,E";
            }
            else
            {
                int bank = read.Source switch { RfidReadSourceKind.TagId => 2, RfidReadSourceKind.User => 3, _ => 1 };
                int start = read.Start, count = read.Length;
                if (read.Unit == RfidReadUnit.Bytes)
                {
                    if (start % 2 != 0) throw ItemError(item, JobStrings.Job_Rfid_ReadStart);
                    start /= 2;
                }
                else count *= 2;
                if (count == 0)
                {
                    if (read.Source != RfidReadSourceKind.TagId) throw ItemError(item, JobStrings.Job_Rfid_ReadLength);
                    count = 8;
                }
                if (bank == 1) start += 2;
                location = Invariant($"{start},{count},{bank}");
            }
            if (!_readNumbers.TryGetValue(item.Id ?? "", out int number))
            {
                number = ReadFieldBase + _readNumbers.Count + 1;
                if (number > MaxFieldNumber) throw ItemError(item, JobStrings.Job_Store_TooManyFields);
                _readNumbers[item.Id ?? ""] = number;
            }
            string replaced = FieldData().Replace(field, Invariant($"^FN{number}^FS"));
            return Invariant($"^RFR,{format},{location}^FN{number}^FS\n") + replaced;
        }
    }
}
