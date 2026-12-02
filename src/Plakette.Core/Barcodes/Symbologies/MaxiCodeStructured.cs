// SPDX-License-Identifier: MIT
using System.Globalization;
using Plakette.Core.Resources;

namespace Plakette.Core.Barcodes.Symbologies;

/// <summary>
/// MaxiCode Modus 2 und 3 (strukturierte Trägernachricht, ISO/IEC 16023): Postleitzahl, Ländercode und Serviceklasse
/// stehen in der Primärnachricht (10 Datenwörter + 10 Fehlerkorrekturwörter, Reed-Solomon über GF(64) mit
/// x⁶ + x + 1), der Rest der Nachricht in der Sekundärnachricht. Die Bibliothek erzeugt nur die Modi 4–6; Modus 2/3
/// entsteht aus einem Symbol im Modus 4, dessen Sekundärnachricht dieselbe ist (die ersten neun Datenwörter des
/// Modus 4 sind Platzhalter „A“), und der hier berechneten Primärnachricht an deren Stelle.
/// </summary>
internal static class MaxiCodeStructured
{
    /// <summary>
    /// Lage der Bits der 20 Wörter der Primärnachricht im Raster 33 × 30 (je Wort Zeile/Spalte für Bit 5 … 0) – ermittelt
    /// aus Symbolen der Bibliothek und mit dem Leser geprüft (Test <c>MaxiCode_Modi_2_und_3</c>).
    /// </summary>
    private static readonly int[][] s_primary =
    [
        [9, 17, 9, 16, 10, 17, 10, 16, 11, 17, 11, 16],
        [22, 13, 22, 12, 23, 13, 23, 12, 21, 17, 22, 16],
        [9, 13, 9, 12, 10, 13, 10, 12, 12, 10, 20, 10],
        [20, 18, 12, 19, 12, 18, 13, 19, 13, 18, 14, 19],
        [23, 15, 23, 14, 18, 19, 19, 19, 19, 18, 20, 19],
        [15, 8, 17, 8, 21, 10, 23, 11, 22, 15, 22, 14],
        [9, 15, 9, 14, 10, 15, 10, 14, 10, 10, 11, 10],
        [17, 21, 9, 19, 9, 18, 10, 19, 11, 19, 11, 18],
        [15, 6, 16, 6, 17, 7, 17, 6, 15, 21, 15, 20],
        [12, 9, 12, 8, 13, 9, 13, 8, 14, 9, 14, 8],
        [18, 9, 18, 8, 19, 9, 19, 8, 20, 9, 20, 8],
        [21, 19, 21, 18, 22, 19, 22, 18, 23, 19, 23, 18],
        [21, 9, 21, 8, 22, 9, 22, 8, 23, 9, 23, 8],
        [9, 9, 9, 8, 10, 9, 10, 8, 11, 9, 11, 8],
        [12, 21, 12, 20, 13, 21, 13, 20, 14, 21, 14, 20],
        [18, 21, 18, 20, 19, 21, 19, 20, 20, 21, 20, 20],
        [18, 7, 18, 6, 19, 7, 19, 6, 20, 7, 20, 6],
        [12, 7, 12, 6, 13, 7, 13, 6, 14, 7, 14, 6],
        [9, 21, 9, 20, 10, 21, 10, 20, 11, 21, 11, 20],
        [21, 21, 21, 20, 22, 21, 22, 20, 23, 21, 23, 20],
    ];

    private static readonly int[] s_exp = new int[126];
    private static readonly int[] s_log = new int[64];

    static MaxiCodeStructured()
    {
        int v = 1;
        for (int i = 0; i < 63; i++)
        {
            s_exp[i] = v;
            s_log[v] = i;
            v <<= 1;
            if ((v & 64) != 0) v ^= 0x43;
        }
        for (int i = 63; i < 126; i++) s_exp[i] = s_exp[i - 63];
    }

    /// <summary>Die Teile einer strukturierten Nachricht: Postleitzahl, Land, Serviceklasse und die übrige Nachricht.</summary>
    internal readonly record struct Parts(string Postal, int Country, int Service, string Message);

    /// <summary>
    /// Zerlegt den Inhalt: „[)&gt;“ RS „01“ GS „yy“ Postleitzahl GS Land GS Service GS Rest (UPS) oder Postleitzahl GS
    /// Land GS Service GS Rest. Die übrige Nachricht behält den Kopf „[)&gt;“ RS „01“ GS „yy“ – wie die Leser sie
    /// wieder zusammensetzen.
    /// </summary>
    /// <exception cref="BarcodeEncodeException">Aufbau, Postleitzahl, Land oder Service passen nicht (übersetzte Meldung).</exception>
    internal static Parts Parse(int mode, string content)
    {
        const string header = "[)>\u001E01\u001D";
        string prefix = "";
        string body = content;
        if (content.StartsWith(header, StringComparison.Ordinal) && content.Length >= header.Length + 2)
        {
            prefix = content[..(header.Length + 2)];
            body = content[(header.Length + 2)..];
        }
        var fields = body.Split(StructuredContent.GroupSeparator, 4);
        if (fields.Length < 4) throw new BarcodeEncodeException(BarcodeStrings.Barcode_MaxiCode_Structure);
        string postal = fields[0].ToUpperInvariant();
        bool postalOk = mode == 2
            ? postal.Length is >= 1 and <= 9 && postal.All(char.IsAsciiDigit)
            : postal.Length is >= 1 and <= 6 && postal.All(c => char.IsAsciiLetterUpper(c) || char.IsAsciiDigit(c) || c == ' ');
        if (!postalOk) throw new BarcodeEncodeException(BarcodeStrings.Barcode_MaxiCode_Postal);
        if (fields[1].Length != 3 || !fields[1].All(char.IsAsciiDigit)) throw new BarcodeEncodeException(BarcodeStrings.Barcode_MaxiCode_Country);
        if (fields[2].Length != 3 || !fields[2].All(char.IsAsciiDigit)) throw new BarcodeEncodeException(BarcodeStrings.Barcode_MaxiCode_Service);
        return new Parts(postal, int.Parse(fields[1], CultureInfo.InvariantCulture), int.Parse(fields[2], CultureInfo.InvariantCulture), prefix + fields[3]);
    }

    /// <summary>Raster eines Symbols im Modus 2 oder 3.</summary>
    /// <exception cref="BarcodeEncodeException">Inhalt passt nicht oder die Bibliothek lehnt ab (übersetzte Meldung).</exception>
    public static bool[,] Create(int mode, string content)
    {
        var parts = Parse(mode, content);
        // Sekundärnachricht wie im Modus 4: neun Platzhalter „A“ füllen dort die Primärnachricht
        var grid = ZxingCreator.MaxiCode(4, "AAAAAAAAA" + parts.Message, null);
        int[] primary = mode == 2 ? Primary2(parts) : Primary3(parts);
        int[] all = [.. primary, .. ReedSolomon(primary, 10)];
        for (int k = 0; k < 20; k++)
            for (int bit = 0; bit < 6; bit++)
                grid[s_primary[k][2 * (5 - bit)], s_primary[k][2 * (5 - bit) + 1]] = ((all[k] >> bit) & 1) == 1;
        return grid;
    }

    /// <summary>Modus 2: Postleitzahl als Zahl (30 Bit) und ihre Länge (6 Bit), Land und Service je 10 Bit.</summary>
    private static int[] Primary2(Parts p)
    {
        long post = long.Parse(p.Postal, CultureInfo.InvariantCulture);
        int length = p.Postal.Length;
        return
        [
            (int)(((post & 0x03) << 4) | 2),
            (int)((post & 0xfc) >> 2),
            (int)((post & 0x3f00) >> 8),
            (int)((post & 0xfc000) >> 14),
            (int)((post & 0x3f00000) >> 20),
            (int)((post & 0x3c000000) >> 26) | ((length & 0x3) << 4),
            ((length & 0x3c) >> 2) | ((p.Country & 0x3) << 4),
            (p.Country & 0xfc) >> 2,
            ((p.Country & 0x300) >> 8) | ((p.Service & 0xf) << 2),
            (p.Service & 0x3f0) >> 4,
        ];
    }

    /// <summary>Modus 3: sechs Zeichen der Postleitzahl im Codesatz A (je 6 Bit), Land und Service je 10 Bit.</summary>
    private static int[] Primary3(Parts p)
    {
        var c = p.Postal.PadRight(6).Select(ch => ch is >= 'A' and <= 'Z' ? ch - 64 : (int)ch).ToArray();
        return
        [
            ((c[5] & 0x03) << 4) | 3,
            ((c[4] & 0x03) << 4) | ((c[5] & 0x3c) >> 2),
            ((c[3] & 0x03) << 4) | ((c[4] & 0x3c) >> 2),
            ((c[2] & 0x03) << 4) | ((c[3] & 0x3c) >> 2),
            ((c[1] & 0x03) << 4) | ((c[2] & 0x3c) >> 2),
            ((c[0] & 0x03) << 4) | ((c[1] & 0x3c) >> 2),
            ((c[0] & 0x3c) >> 2) | ((p.Country & 0x3) << 4),
            (p.Country & 0xfc) >> 2,
            ((p.Country & 0x300) >> 8) | ((p.Service & 0xf) << 2),
            (p.Service & 0x3f0) >> 4,
        ];
    }

    private static int Mul(int a, int b) => a == 0 || b == 0 ? 0 : s_exp[s_log[a] + s_log[b]];

    /// <summary>Reed-Solomon über GF(64) (x⁶ + x + 1), Generator mit den Nullstellen α¹ … αⁿ.</summary>
    internal static int[] ReedSolomon(int[] data, int count)
    {
        var g = new int[count + 1];
        g[0] = 1;
        for (int i = 0; i < count; i++)
        {
            int root = s_exp[(1 + i) % 63];
            for (int j = i + 1; j > 0; j--) g[j] = g[j - 1] ^ Mul(g[j], root);
            g[0] = Mul(g[0], root);
        }
        var remainder = new int[count];
        foreach (int d in data)
        {
            int factor = d ^ remainder[count - 1];
            for (int j = count - 1; j > 0; j--) remainder[j] = remainder[j - 1] ^ Mul(factor, g[j]);
            remainder[0] = Mul(factor, g[0]);
        }
        var ec = new int[count];
        for (int i = 0; i < count; i++) ec[i] = remainder[count - 1 - i];
        return ec;
    }
}
