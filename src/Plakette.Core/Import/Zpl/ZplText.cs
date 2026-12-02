// SPDX-License-Identifier: MIT
using System.Text;

namespace Plakette.Core.Import.Zpl;

/// <summary>
/// Zeichensätze von <c>^CI</c> und die Hex-Maskierung von <c>^FH</c>: Felddaten sind Bytes, die erst nach dem Auflösen
/// von <c>^FH</c> mit dem Zeichensatz des Formats gelesen werden (so kommen auch UTF-8-Folgen wie <c>_C3_A4</c> richtig an).
/// </summary>
internal static class ZplText
{
    /// <summary>
    /// Kodierung zu <c>^CI</c>: 0–13 Codepage 850 (die Länderzeichensätze 1–12 ersetzen einzelne ASCII-Zeichen, das wird
    /// angenähert), 27 Windows-1252, 28 UTF-8, 29/30 UTF-16 BE/LE, 31 Windows-1255, 33–36 Windows-1250/1251/1253/1254, 15
    /// Shift-JIS, 16 EUC-JP; sonst Windows-1252 (angenähert). <paramref name="exact"/> sagt, ob die Abbildung genau ist.
    /// </summary>
    public static Encoding EncodingFor(int ci, out bool exact)
    {
        exact = ci is 0 or 13 or 27 or 28 or 29 or 30;
        int codePage = ci switch
        {
            >= 0 and <= 13 => 850,
            27 => 1252,
            28 => 65001,
            29 => 1201,
            30 => 1200,
            31 => 1255,
            33 => 1250,
            34 => 1251,
            35 => 1253,
            36 => 1254,
            15 => 932,
            16 => 51932,
            _ => 1252,
        };
        if (ci is 31 or >= 33 and <= 36 or 15 or 16) exact = true;
        return codePage switch
        {
            65001 => new UTF8Encoding(false, false),
            1200 => new UnicodeEncoding(false, false),
            1201 => new UnicodeEncoding(true, false),
            _ => CodePagesEncodingProvider.Instance.GetEncoding(codePage) ?? Encoding.Latin1,
        };
    }

    /// <summary>
    /// Felddaten (ein Zeichen je Byte) zu Text: mit <paramref name="hexIndicator"/> werden <c>Kennzeichen</c> + zwei
    /// Hex-Ziffern zu einem Byte, dann gilt <paramref name="encoding"/>.
    /// </summary>
    public static string Decode(string raw, char? hexIndicator, Encoding encoding)
    {
        var bytes = new List<byte>(raw.Length);
        for (int i = 0; i < raw.Length; i++)
        {
            char c = raw[i];
            if (hexIndicator is { } indicator && c == indicator && i + 2 < raw.Length && Hex(raw[i + 1]) is { } high && Hex(raw[i + 2]) is { } low)
            {
                bytes.Add((byte)(high * 16 + low));
                i += 2;
                continue;
            }
            bytes.Add((byte)c);
        }
        return encoding.GetString(bytes.ToArray());
    }

    private static int? Hex(char c) => c switch
    {
        >= '0' and <= '9' => c - '0',
        >= 'A' and <= 'F' => c - 'A' + 10,
        >= 'a' and <= 'f' => c - 'a' + 10,
        _ => null,
    };

    /// <summary>Zeichen eines Kommandos als Bytes (Latin-1-Sicht) im Zeichensatz gelesen (Namen, Eingabeaufforderungen).</summary>
    public static string Plain(string raw, Encoding encoding) => Decode(raw, null, encoding);
}
