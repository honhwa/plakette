// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Text;

namespace Plakette.Tests.Zpl.Independent;

/// <summary>
/// Unabhängiger Leser für das ZPL, das Plakette sendet (Prüfung ZPL-007): zerlegt ein Format in Felder und rekonstruiert
/// je Feld, was der Drucker daraus macht – die kodierten Daten eines Barcodes, die Zeilen eines Feldblocks, die Werte
/// eines Zählers. Er ist allein aus der öffentlichen ZPL-Programmieranleitung (docs.zebra.com: <c>^FH</c>, <c>^FD</c>,
/// <c>^FB</c>, <c>^SF</c>, <c>^SN</c>, <c>^BY</c> und die Barcodebefehle) und öffentlichen Normen geschrieben und benutzt
/// bewusst keinen Code von Plakette (weder Writer noch Import noch Kodierer), damit er dessen Annahmen nicht teilt.
/// </summary>
/// <remarks>
/// Grenzen: kein Bild, keine Lage oder Größe der Striche, keine Schriftmetrik; nur <c>^CI28</c> (UTF-8); <c>^BC</c> nur
/// Modus N; Zweifelsfälle der Referenz (Kennzeichen von <c>^FH</c> ohne zwei Hex-Ziffern, unbekannte Folgen in
/// <c>^FB</c>, <c>~</c> in den Felddaten, ungültige Paare in Code 128) werden nicht geraten, sondern als
/// <see cref="ZplReferenceField.Problems"/> gemeldet – die Tests verlangen, dass Plakette keine sendet.
/// </remarks>
internal static class ZplReferenceReader
{
    /// <summary>Markierung für FNC1 in einer rekonstruierten Nachricht.</summary>
    public const char Fnc1 = '₁';

    /// <summary>Markierung für FNC2.</summary>
    public const char Fnc2 = '₂';

    /// <summary>Markierung für FNC3.</summary>
    public const char Fnc3 = '₃';

    /// <summary>Markierung für FNC4.</summary>
    public const char Fnc4 = '₄';

    /// <summary>Liest alle Formate (<c>^XA</c> … <c>^XZ</c>) eines Auftrags.</summary>
    public static List<ZplReferenceFormat> Read(string zpl)
    {
        var formats = new List<ZplReferenceFormat>();
        ZplReferenceFormat? format = null;
        var field = new FieldState();
        int module = 2;
        string ratio = "3.0";
        int height = 10;
        foreach (var (name, parameters) in Commands(zpl))
        {
            switch (name)
            {
                case "XA":
                    format = new ZplReferenceFormat();
                    formats.Add(format);
                    module = 2;
                    ratio = "3.0";
                    height = 10;
                    field = new FieldState();
                    continue;
                case "XZ":
                    format = null;
                    continue;
            }
            if (format is null) continue;
            var p = parameters.Split(',');
            switch (name)
            {
                case "CI":
                    format.Utf8 = parameters.Trim() == "28";
                    break;
                case "PQ":
                    format.Quantity = int.Parse(p[0], CultureInfo.InvariantCulture);
                    break;
                case "BY":
                    if (p[0].Length > 0) module = int.Parse(p[0], CultureInfo.InvariantCulture);
                    if (p.Length > 1 && p[1].Length > 0) ratio = p[1];
                    if (p.Length > 2 && p[2].Length > 0) height = int.Parse(p[2], CultureInfo.InvariantCulture);
                    break;
                case "FO":
                case "FT":
                    field.X = int.Parse(p[0], CultureInfo.InvariantCulture);
                    field.Y = int.Parse(p[1], CultureInfo.InvariantCulture);
                    break;
                case "FH":
                    // Referenz ^FH: Standard ist der Unterstrich
                    field.Indicator = parameters.Length > 0 ? parameters[0] : '_';
                    break;
                case "FB":
                    field.Block = p;
                    break;
                case "FD":
                    field.Raw = (field.Raw ?? "") + parameters;
                    break;
                case "SF":
                    field.SerialMask = p[0];
                    field.SerialIncrement = p.Length > 1 ? p[1] : "1";
                    break;
                case "SN":
                    field.SerialNumber = p;
                    break;
                case "GF":
                    field.Graphic = true;
                    break;
                case "FS":
                    format.Fields.Add(Finish(field, module, ratio, height, format.Utf8));
                    field = new FieldState();
                    break;
                default:
                    if (name.Length == 2 && name[0] == 'B' && name != "BY")
                    {
                        field.Barcode = name;
                        field.BarcodeParameters = p;
                    }
                    else if (name.Length == 2 && name[0] == 'A') field.Font = name + parameters;
                    break;
            }
        }
        return formats;
    }

    /// <summary>
    /// Befehle mit ihren Parametern. Ein Befehl beginnt mit <c>^</c> oder <c>~</c> und hat zwei Zeichen; seine Parameter
    /// reichen bis zum nächsten Präfix. Zeilenumbrüche zwischen Befehlen ignoriert der Drucker, in den Felddaten nicht.
    /// </summary>
    private static IEnumerable<(string Name, string Parameters)> Commands(string zpl)
    {
        int i = 0;
        while (i < zpl.Length)
        {
            char c = zpl[i];
            if (c is not ('^' or '~'))
            {
                i++;
                continue;
            }
            if (i + 2 >= zpl.Length) yield break;
            string name = zpl.Substring(i + 1, 2).ToUpperInvariant();
            int start = i + 3;
            // ^FD endet nur am Formatpräfix; ein ~ in den Daten wäre ein Steuerbefehl (siehe Finish)
            int end = start;
            while (end < zpl.Length && zpl[end] != '^' && (name == "FD" || zpl[end] != '~')) end++;
            string parameters = zpl[start..end];
            if (name != "FD") parameters = parameters.Replace("\r", "", StringComparison.Ordinal).Replace("\n", "", StringComparison.Ordinal);
            yield return (name, parameters);
            i = end;
        }
    }

    private sealed class FieldState
    {
        public int X, Y;
        public char? Indicator;
        public string[]? Block;
        public string? Raw;
        public string? Barcode;
        public string[] BarcodeParameters = [];
        public string? SerialMask, SerialIncrement;
        public string[]? SerialNumber;
        public bool Graphic;
        public string? Font;
    }

    private static ZplReferenceField Finish(FieldState f, int module, string ratio, int height, bool utf8)
    {
        var problems = new List<string>();
        string raw = f.Raw ?? "";
        if (raw.Contains('~', StringComparison.Ordinal)) problems.Add("~ in den Felddaten");
        if (!utf8 && raw.Any(c => c > 0x7F)) problems.Add("Nicht-ASCII ohne ^CI28");
        string data = DecodeHex(raw, f.Indicator, problems);
        var result = new ZplReferenceField
        {
            X = f.X,
            Y = f.Y,
            HexIndicator = f.Indicator,
            RawData = raw,
            Data = data,
            Barcode = f.Barcode,
            BarcodeParameters = f.BarcodeParameters,
            Module = module,
            Ratio = ratio,
            Height = height,
            Graphic = f.Graphic,
            Font = f.Font,
            FieldBlock = f.Block,
            SerialMask = f.SerialMask,
            SerialIncrement = f.SerialIncrement,
            SerialNumber = f.SerialNumber,
            Problems = problems,
        };
        if (f.Barcode is not null) ZplReferenceBarcodes.Decode(result);
        else if (f.Block is not null) result.Lines = BlockLines(data, problems);
        else result.Lines = [data];
        return result;
    }

    /// <summary>
    /// <c>^FH</c>: das Kennzeichen und zwei Hex-Ziffern ergeben ein Byte (Referenz: „must be followed by at least two
    /// hexadecimal characters“). Fehlen sie, sagt die Referenz nicht, was geschieht – ein Problem.
    /// </summary>
    private static string DecodeHex(string raw, char? indicator, List<string> problems)
    {
        var bytes = new List<byte>(raw.Length);
        var utf8 = Encoding.UTF8.GetBytes(raw);
        for (int i = 0; i < utf8.Length; i++)
        {
            byte b = utf8[i];
            if (indicator is { } ind && b == ind)
            {
                if (i + 2 < utf8.Length && IsHex(utf8[i + 1]) && IsHex(utf8[i + 2]))
                {
                    bytes.Add(byte.Parse(Encoding.ASCII.GetString(utf8, i + 1, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture));
                    i += 2;
                    continue;
                }
                problems.Add("^FH: Kennzeichen ohne zwei Hex-Ziffern an Stelle " + i.ToString(CultureInfo.InvariantCulture));
            }
            bytes.Add(b);
        }
        return new UTF8Encoding(false, true).GetString(bytes.ToArray());
    }

    private static bool IsHex(byte b) => b is >= (byte)'0' and <= (byte)'9' or >= (byte)'A' and <= (byte)'F' or >= (byte)'a' and <= (byte)'f';

    /// <summary>
    /// Zeilen eines Feldblocks (Referenz <c>^FB</c>): <c>\&amp;</c> Zeilenumbruch. <c>\(*)</c> (weicher Trennstrich) und
    /// <c>\\</c> (Backslash nur unter <c>^CI13</c>) sendet Plakette nicht, jeder andere Backslash ist undefiniert: Problem.
    /// </summary>
    private static List<string> BlockLines(string data, List<string> problems)
    {
        var lines = new List<string>();
        var current = new StringBuilder();
        for (int i = 0; i < data.Length; i++)
        {
            if (data[i] == '\\')
            {
                if (i + 1 < data.Length && data[i + 1] == '&')
                {
                    lines.Add(current.ToString());
                    current.Clear();
                    i++;
                    continue;
                }
                problems.Add("^FB: Backslash ohne bekannte Folge an Stelle " + i.ToString(CultureInfo.InvariantCulture));
            }
            current.Append(data[i]);
        }
        lines.Add(current.ToString());
        return lines;
    }

    /// <summary>
    /// Werte eines Zählers für die Etiketten 1 … <paramref name="labels"/> (Referenz <c>^SF</c>): Maske und Schrittweite
    /// stehen rechtsbündig über den Daten; „D“ zählt dezimal, „H“ hexadezimal mit Übertrag nach links, „%“ bleibt.
    /// </summary>
    public static List<string> SerialValues(ZplReferenceField field, int labels)
    {
        var values = new List<string>();
        string current = field.Data;
        for (int n = 0; n < labels; n++)
        {
            values.Add(current);
            if (field.SerialMask is { } mask) current = AddMasked(current, mask, field.SerialIncrement ?? "1");
            else if (field.SerialNumber is { } sn) current = AddSerial(current, sn.Length > 1 && sn[1].Length > 0 ? long.Parse(sn[1], CultureInfo.InvariantCulture) : 1);
        }
        return values;
    }

    private static string AddMasked(string value, string mask, string increment)
    {
        var chars = value.ToCharArray();
        int carry = 0;
        for (int k = 1; k <= mask.Length; k++)
        {
            int pos = chars.Length - k;
            if (pos < 0) break;
            char m = char.ToUpperInvariant(mask[^k]);
            char inc = k <= increment.Length ? increment[^k] : '0';
            int radix = m switch { 'D' => 10, 'H' => 16, _ => 0 };
            if (radix == 0) continue;
            int digit = Convert.ToInt32(chars[pos].ToString(), radix);
            int add = inc == '%' ? 0 : Convert.ToInt32(inc.ToString(), 16);
            if (add >= radix) add = 0;
            int sum = digit + add + carry;
            carry = sum / radix;
            chars[pos] = char.ToUpperInvariant(Convert.ToString(sum % radix, radix)[0]);
        }
        return new string(chars);
    }

    private static string AddSerial(string value, long step)
    {
        int start = value.Length;
        while (start > 0 && char.IsAsciiDigit(value[start - 1])) start--;
        string digits = value[start..];
        long number = long.Parse(digits, CultureInfo.InvariantCulture) + step;
        return value[..start] + number.ToString(CultureInfo.InvariantCulture).PadLeft(digits.Length, '0');
    }
}

/// <summary>Ein Format (<c>^XA</c> … <c>^XZ</c>) mit seinen Feldern.</summary>
internal sealed class ZplReferenceFormat
{
    /// <summary>Die Felder in der Reihenfolge des Formats.</summary>
    public List<ZplReferenceField> Fields { get; } = [];

    /// <summary>Druckmenge aus <c>^PQ</c>.</summary>
    public int Quantity { get; set; } = 1;

    /// <summary>Ob <c>^CI28</c> gilt.</summary>
    public bool Utf8 { get; set; }
}

/// <summary>Ein Feld (bis <c>^FS</c>) und was der Drucker daraus macht.</summary>
internal sealed class ZplReferenceField
{
    public int X { get; init; }
    public int Y { get; init; }
    public char? HexIndicator { get; init; }
    public string RawData { get; init; } = "";

    /// <summary>Felddaten nach <c>^FH</c> (UTF-8).</summary>
    public string Data { get; init; } = "";

    public string? Barcode { get; init; }
    public string[] BarcodeParameters { get; init; } = [];
    public int Module { get; init; }
    public string Ratio { get; init; } = "";
    public int Height { get; init; }
    public bool Graphic { get; init; }
    public string? Font { get; init; }
    public string[]? FieldBlock { get; init; }
    public string? SerialMask { get; init; }
    public string? SerialIncrement { get; init; }
    public string[]? SerialNumber { get; init; }

    /// <summary>Zeilen eines Textfelds (mit <c>^FB</c> getrennt an <c>\&amp;</c>).</summary>
    public List<string> Lines { get; set; } = [];

    /// <summary>Die Nachricht, die ein Leser aus dem Barcode meldet (FNC als <see cref="ZplReferenceReader.Fnc1"/> …).</summary>
    public string? Message { get; set; }

    /// <summary>Code 128: die Symbolwerte (Start und Daten, ohne Prüf- und Stoppzeichen).</summary>
    public List<int>? Code128Values { get; set; }

    /// <summary>Was die Referenz offen lässt oder verbietet – Plakette darf so etwas nicht senden.</summary>
    public List<string> Problems { get; init; } = [];
}
