// SPDX-License-Identifier: MIT
using System.Globalization;
using Plakette.Tests.Printing.Languages.Independent;

namespace Plakette.Tests.Printing.Languages.BrotherPt;

/// <summary>
/// Spezifikation 0.3 §7 C14 Abnahme 3: Handfälle des unabhängigen Prüf-Lesers für Brother P-touch-Raster
/// (<see cref="BrotherPtReferenceReader"/>) mit von Hand gerechneten Bytes nach dem Handbuch „Software Developer's
/// Manual – Raster Command Reference PT-E550W/P750W/P710BT“, Version 1.02 – ohne Erzeuger. Das Zurücklesen der Golden
/// Files steht in <c>BrotherPtGoldenReadTests</c>.
/// </summary>
public sealed class BrotherPtReferenceTests
{
    /// <summary>Invalidate (100 × 00h) und ESC @ (§2.1 (1)).</summary>
    private static readonly byte[] s_start = [.. new byte[100], 0x1B, 0x40];

    /// <summary>Rastermodus ESC i a 01h, automatische Statusmeldungen an ESC i ! 00h (§2.1 (2) Nr. 1 und 2).</summary>
    private const string Mode = "1B 69 61 01 1B 69 21 00 ";

    /// <summary>
    /// ESC i z für 12 mm, 8 Rasterzeilen, erste Seite: n1 = 84h (Breite, Wiederherstellung), n2 = 0, n3 = 12 = 0Ch,
    /// n4 = 0, n5 … n8 = 8 = 08h 00 00 00, n9 = 0, n10 = 0 (§4 „ESC i z“).
    /// </summary>
    private const string Info12 = "1B 69 7A 84 00 0C 00 08 00 00 00 00 00 ";

    /// <summary>Ohne Auto-Schnitt ESC i M 00h, kein Kettendruck ESC i K 08h, Rand 14 Punkte ESC i d 0Eh 00h (§2.3.3: 2 mm).</summary>
    private const string Cut = "1B 69 4D 00 1B 69 4B 08 1B 69 64 0E 00 ";

    [Fact]
    public void Handfall_8x2_Grafik_oben_links_im_Druckbereich_ohne_Kompression()
    {
        // 12 mm: 29 Nadeln rechter Rand (oben), Breitenversatz 7 Punkte. Punkt (x, y) des Abschnitts: Rasterzeile
        // r = x − 14, Bit i = 29 + (y − 7). y = 7 → Bit 29 = Byte 3, Maske 04h; y = 8 → Bit 30 = Byte 3, Maske 02h.
        // Zeile y 7: „#.##...#“, Zeile y 8: „..##..##“ → Byte 3 je Rasterzeile: 04, 00, 06, 06, 00, 00, 02, 06.
        byte[] byte3 = [0x04, 0x00, 0x06, 0x06, 0x00, 0x00, 0x02, 0x06];
        var lines = byte3.SelectMany(b => Uncompressed((3, b)));
        var bytes = Concat(s_start, Hex(Mode + Info12 + Cut + "4D 00"), [.. lines], [0x1A]);

        var result = BrotherPtReferenceReader.Read(bytes);

        Assert.Empty(result.Problems);
        Assert.Equal(100, result.InvalidateBytes);
        var page = Assert.Single(result.Pages);
        Assert.Equal((12, 14, 0, 8), (page.WidthMm!.Value, page.Margin!.Value, page.Compression!.Value, page.Lines));
        Assert.False(page.AutoCut);
        Assert.True(page.NoChainPrinting);
        var expected = new IndependentCanvas(36, 84);
        Draw(expected, 14, 7, "#.##...#", "..##..##");
        Assert.Null(page.Canvas!.Difference(expected));
    }

    [Fact]
    public void Handfall_TIFF_mit_Sonderbytes_und_Leerzeilen()
    {
        // 24 mm: keine Randnadeln, Breitenversatz 21. Zeile 0 = 16 Bytes 00 00 00 1B 1A 0C 5A 47 00 … 00: PackBits
        // FEh 00h (3 × 00h), 04h 1B 1A 0C 5A 47 (5 Bytes wie sie sind), F9h 00h (8 × 00h) = 10 Bytes → G 0Ah 00h.
        // Danach zwei Leerzeilen Z (nur mit TIFF). Bits von 1Bh (Byte 3): 27, 28, 30, 31; 1Ah (Byte 4): 35, 36, 38;
        // 0Ch (Byte 5): 44, 45; 5Ah (Byte 6): 49, 51, 52, 54; 47h (Byte 7): 57, 61, 62, 63. y = 21 + Bit.
        var info = "1B 69 7A 84 00 18 00 03 00 00 00 00 00 ";
        var bytes = Concat(s_start, Hex(Mode + info + "1B 69 4D 40 1B 69 4B 08 1B 69 64 0E 00 4D 02"),
            Hex("47 0A 00 FE 00 04 1B 1A 0C 5A 47 F9 00"), Hex("5A 5A"), [0x1A]);

        var result = BrotherPtReferenceReader.Read(bytes);

        Assert.Empty(result.Problems);
        var page = Assert.Single(result.Pages);
        Assert.Equal((24, 3, 2), (page.WidthMm!.Value, page.Lines, page.ZeroLines));
        Assert.True(page.AutoCut);
        var expected = new IndependentCanvas(31, 170);
        foreach (int bit in new[] { 27, 28, 30, 31, 35, 36, 38, 44, 45, 49, 51, 52, 54, 57, 61, 62, 63 }) expected[14, 21 + bit] = true;
        Assert.Null(page.Canvas!.Difference(expected));
    }

    [Fact]
    public void PackBits_wie_im_Beispiel_des_Handbuchs()
    {
        // §4 „M“: 20 × 00h → EDh 00h, 2 × 22h → FFh 22h, sechs verschiedene Bytes → 05h und die Bytes
        var line = BrotherPtReferenceReader.Unpack(Hex("ED 00 FF 22 05 23 BA BF A2 22 2B"), out var error);
        Assert.Null(error);
        Assert.Equal([.. new byte[20], 0x22, 0x22, 0x23, 0xBA, 0xBF, 0xA2, 0x22, 0x2B], line);
        Assert.Null(BrotherPtReferenceReader.Unpack(Hex("05 23 BA"), out error));
        Assert.NotNull(error);
    }

    [Fact]
    public void Zwei_Seiten_n9_und_Seitenenden()
    {
        // Seite 1: n9 = 0, Ende 0Ch; Seite 2: n9 = 1, Ende 1Ah. Je 3 Leerzeilen (Länge 31 Punkte = Minimum §2.3.4).
        string Info(int page) => $"1B 69 7A 84 00 0C 00 03 00 00 00 0{page} 00 ";
        var bytes = Concat(s_start,
            Hex(Mode + Info(0) + Cut + "4D 02 5A 5A 5A 0C"),
            Hex(Mode + Info(1) + Cut + "4D 02 5A 5A 5A 1A"));

        var result = BrotherPtReferenceReader.Read(bytes);

        Assert.Empty(result.Problems);
        Assert.Equal(2, result.Pages.Count);
        Assert.Equal([(byte?)0x0C, (byte?)0x1A], result.Pages.Select(p => p.End));
        Assert.Equal([0, 1], result.Pages.Select(p => p.StartingPage!.Value));
        Assert.All(result.Pages, p => Assert.Equal(31, p.Canvas!.Width));
    }

    [Theory]
    // ESC i A gibt es beim PT-P710BT nicht
    [InlineData("1B 69 41 01", "4D 02 5A 5A 5A", "ESC i A")]
    // Z nur mit TIFF
    [InlineData("", "4D 00 5A 5A 5A", "Z nur mit TIFF")]
    // Nadel 0 liegt beim 12-mm-Band im rechten Rand (PackBits 00h 80h = ein Byte 80h, F2h 00h = 15 × 00h)
    [InlineData("", "4D 02 47 04 00 00 80 F2 00 5A 5A", "außerhalb des Druckbereichs")]
    // Zahl der Rasterzeilen stimmt nicht mit ESC i z überein
    [InlineData("", "4D 02 5A 5A", "nennt 3 Rasterzeilen")]
    // Kompression 1 ist reserviert
    [InlineData("", "4D 01 5A 5A 5A", "Kompression 1")]
    public void Probleme_werden_gemeldet(string extra, string data, string problem)
    {
        var bytes = Concat(s_start, Hex(Mode + "1B 69 7A 84 00 0C 00 03 00 00 00 00 00 " + Cut + extra + " " + data + " 1A"));
        var result = BrotherPtReferenceReader.Read(bytes);
        Assert.Contains(result.Problems, p => p.Contains(problem, StringComparison.Ordinal));
    }

    [Fact]
    public void Falscher_Anfang_und_fehlendes_Ende_sind_Probleme()
    {
        var bytes = Concat(new byte[64], Hex("1B 40 " + Mode + "1B 69 7A 84 00 0C 00 03 00 00 00 00 00 " + Cut + "4D 02 5A 5A 5A"));
        var result = BrotherPtReferenceReader.Read(bytes);
        Assert.Contains(result.Problems, p => p.Contains("64 Bytes", StringComparison.Ordinal));
        Assert.Contains(result.Problems, p => p.Contains("1Ah fehlt", StringComparison.Ordinal));
    }

    /// <summary>Eine Rasterzeile ohne Kompression: G 10h 00h und 16 Bytes, darin die genannten Bytes gesetzt.</summary>
    internal static byte[] Uncompressed(params (int Index, byte Value)[] set)
    {
        var line = new byte[3 + 16];
        line[0] = (byte)'G';
        line[1] = 16;
        foreach (var (index, value) in set) line[3 + index] = value;
        return line;
    }

    /// <summary>Hex-Text („1B 69 …“) als Bytes.</summary>
    internal static byte[] Hex(string text) =>
        [.. text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(h => byte.Parse(h, NumberStyles.HexNumber, CultureInfo.InvariantCulture))];

    internal static byte[] Concat(params byte[][] parts) => [.. parts.SelectMany(p => p)];

    private static void Draw(IndependentCanvas canvas, int left, int top, params string[] rows)
    {
        for (int y = 0; y < rows.Length; y++)
            for (int x = 0; x < rows[y].Length; x++)
                if (rows[y][x] == '#') canvas[left + x, top + y] = true;
    }
}
