// SPDX-License-Identifier: MIT
using System.Text;

namespace Plakette.Tests.Printing.Languages.Independent;

/// <summary>
/// Handfälle des SBPL-Prüf-Lesers (Spezifikation 0.3 §4.7 Nr. 5): Bytes von Hand nach der „CL4NX/CL6NX Programming
/// Reference“ (SATO, SBPL) geschrieben, das erwartete Punktbild von Hand gezeichnet – ohne Erzeuger.
/// </summary>
public sealed class SbplReferenceTests
{
    private static readonly LegacyReaderOptions Dpi203 = new(203);

    /// <summary>Text mit „~“ als ESC (1Bh).</summary>
    private static string E(string text) => text.Replace('~', '\x1B');

    private static readonly string[] Empty10 = Enumerable.Repeat("................", 10).ToArray();

    [Fact]
    public void Linie_und_Grafik_8x2_mit_Kopfwerten()
    {
        // <A1>00100016: Höhe 10, Breite 16 Punkte. <FW>02H0004 an H1/V1: x 1–4, Zeilen 1–2 (Breite 2 nach unten).
        // <G>H001001 an H8/V2: 1 Byte × 1 Einheit zu 8 Zeilen; nur die ersten zwei Zeilen tragen Punkte (8 × 2), Bit 1 =
        // schwarz: F0h → x 8–11 in Zeile 2, 0Fh → x 12–15 in Zeile 3. <Q>000003
        var bytes = Encoding.ASCII.GetBytes(E("~A~A100100016~#E3~CS3~H0001~V0001~FW02H0004~H0008~V0002~GH001001F00F000000000000~Q000003~Z"));
        var label = LegacyHand.Single(SbplReferenceReader.Read(bytes, Dpi203));
        var rows = (string[])Empty10.Clone();
        rows[1] = ".XXXX...........";
        rows[2] = ".XXXX...XXXX....";
        rows[3] = "............XXXX";
        LegacyHand.AssertDots(label, rows);
        Assert.Equal((3, LegacyMedia.NotSent, 3, 3), (label.Quantity, label.Media, label.Darkness, label.Speed));
    }

    [Fact]
    public void Binaere_Grafik_mit_ESC_in_den_Daten()
    {
        // <G>B001001: genau 8 Datenbytes; 1Bh (ESC) darin ist Grafik: 0001 1011 → x 3, 4, 6, 7 – der nächste Befehl beginnt
        // erst nach dem achten Byte
        var bytes = LegacyHand.Bytes(E("~A~A100100016~H0001~V0001~GB001001"), new byte[] { 0x1B, 0x1B, 0, 0, 0, 0, 0, 0 }, E("~Q000001~Z"));
        var label = LegacyHand.Single(SbplReferenceReader.Read(bytes, Dpi203));
        var rows = (string[])Empty10.Clone();
        rows[1] = "....XX.XX.......";
        rows[2] = "....XX.XX.......";
        LegacyHand.AssertDots(label, rows);
    }

    [Fact]
    public void Senkrechte_Linie_und_zwei_Etiketten()
    {
        var bytes = Encoding.ASCII.GetBytes(E("~A~A100020004~H0001~V0001~FW02V0001~Z~A~A100020004~Q000002~Z"));
        var job = SbplReferenceReader.Read(bytes, Dpi203);
        Assert.True(job.Problems.Count == 0, job.ToString());
        Assert.Equal(2, job.Labels.Count);
        LegacyHand.AssertDots(job.Labels[0], "....", ".XX.");
        Assert.Equal([1, 2], job.Labels.Select(l => l.Quantity));
    }

    [Theory]
    [InlineData("~A~A100100016~H0000~V0001~FW02H0004~Z", "<H>: 0")]
    [InlineData("~A~A100100016~H0001~V0000~FW02H0004~Z", "<V>: 0")]
    [InlineData("~A~A100100016~H0001~V0001~FW01H0004~Z", "Linienbreite 1")]
    [InlineData("~A~A100100016~#E6~Z", "<#E>")]
    [InlineData("~A~A100100016~CS11~Z", "<CS>: 11 außerhalb 2 … 10")]
    [InlineData("~A~A100100016~CS1~Z", "<CS>: 1 außerhalb")]
    [InlineData("~A~A100100016~CS 4~Z", "<CS>: „ 4“")]
    [InlineData("~A~A100100016~Q 2~Z", "<Q>")]
    [InlineData("~A~A100100016~H 001~V0001~FW02H0004~Z", "<H>: „ 001“")]
    [InlineData("~A~A100100016~Q0~Z", "<Q>")]
    [InlineData("~A~A100100016~XMABC~Z", "Unbekannter")]
    [InlineData("~A~H0001~V0001~FW02H0004~Z", "ohne <A1>")]
    [InlineData("~A~A100100016", "ohne <Z>")]
    [InlineData("~A~A100100016~H0010~V0001~FW02H0008~Z", "außerhalb")]
    [InlineData("~A~A100100016~H0001~V0004~GH00100100000000000000FF~Z", "außerhalb")]
    public void Verstoesse_gegen_das_Handbuch_sind_Probleme(string text, string expected)
    {
        var job = SbplReferenceReader.Read(Encoding.ASCII.GetBytes(E(text)), Dpi203);
        Assert.Contains(job.Problems, p => p.Contains(expected, StringComparison.Ordinal));
    }

    [Fact]
    public void Startpunkt_0_und_Linienbreite_1_mit_der_Lesart_von_Plakette()
    {
        // Lesart der Ausgabe von Plakette (C7b): <H>0/<V>0 ist der Startpunkt selbst, <FW>01 zeichnet eine Punktreihe.
        // Mit den Optionen sind beides Hinweise statt Probleme; ohne sie bleiben es Probleme (Verstoesse_… oben).
        var bytes = Encoding.ASCII.GetBytes(E("~A~A100040008~H0000~V0000~FW01H0004~H0007~V0001~FW01V0003~Z"));
        var options = new LegacyReaderOptions(203, SbplStartPointZero: true, SbplLineWidthOne: true);
        var job = SbplReferenceReader.Read(bytes, options);
        var label = LegacyHand.Single(job);
        LegacyHand.AssertDots(label, "XXXX....", ".......X", ".......X", ".......X");
        Assert.Contains(job.Notes, n => n.StartsWith("<H>0", StringComparison.Ordinal));
        Assert.Contains(job.Notes, n => n.StartsWith("<V>0", StringComparison.Ordinal));
        Assert.Contains(job.Notes, n => n.Contains("Linienbreite 1", StringComparison.Ordinal));
        var strict = SbplReferenceReader.Read(bytes, Dpi203);
        Assert.Contains(strict.Problems, p => p.StartsWith("<H>: 0", StringComparison.Ordinal));
        Assert.Contains(strict.Problems, p => p.Contains("Linienbreite 1", StringComparison.Ordinal));
    }

    [Fact]
    public void Geschwindigkeit_ausserhalb_aendert_nichts()
    {
        // <CS> (S. 327–328): „command error will occur and print speed will not be changed“ – ohne vorheriges <CS> bleibt
        // die Geschwindigkeit nicht gesendet, nach <CS>4 bleibt 4
        var alone = SbplReferenceReader.Read(Encoding.ASCII.GetBytes(E("~A~A100100016~CS11~Z")), Dpi203);
        Assert.Contains(alone.Problems, p => p.Contains("<CS>: 11 außerhalb", StringComparison.Ordinal));
        Assert.Null(Assert.Single(alone.Labels).Speed);
        var after = SbplReferenceReader.Read(Encoding.ASCII.GetBytes(E("~A~A100100016~CS4~CS14~Z")), Dpi203);
        Assert.Contains(after.Problems, p => p.Contains("<CS>: 14 außerhalb", StringComparison.Ordinal));
        Assert.Equal(4, Assert.Single(after.Labels).Speed);
    }

    [Theory]
    // CL4NX Plus/CL6NX Plus Operator Manual, Seite [Speed]: CL4NX Plus 2 … 14 Zoll/s bei 203 und 305 dpi, 2 … 6 bei 609 dpi
    [InlineData(203, 14, true)]
    [InlineData(203, 15, false)]
    [InlineData(300, 14, true)]
    [InlineData(600, 6, true)]
    [InlineData(600, 7, false)]
    public void Geschwindigkeit_nach_Aufloesung_des_CL4NX_Plus(int dpi, int speed, bool valid)
    {
        var options = new LegacyReaderOptions(dpi, SbplModel: LegacySbplModel.Cl4nxPlus);
        var job = SbplReferenceReader.Read(Encoding.ASCII.GetBytes(E($"~A~A100100016~CS{speed}~Z")), options);
        Assert.Equal(valid, !job.Problems.Any(p => p.StartsWith("<CS>", StringComparison.Ordinal)));
        Assert.Equal(valid ? speed : null, Assert.Single(job.Labels).Speed);
    }

    [Theory]
    // <CS> (S. 327–328; CL4NX/CL6NX Operator Manual, Seite [Speed]): CL4NX 2 … 10 Zoll/s bei 203 dpi, 2 … 8 bei 305 dpi,
    // 2 … 6 bei 609 dpi
    [InlineData(203, 10, true)]
    [InlineData(300, 8, true)]
    [InlineData(300, 9, false)]
    [InlineData(600, 6, true)]
    [InlineData(600, 7, false)]
    public void Geschwindigkeit_nach_Aufloesung_des_CL4NX(int dpi, int speed, bool valid)
    {
        var job = SbplReferenceReader.Read(Encoding.ASCII.GetBytes(E($"~A~A100100016~CS{speed}~Z")), new LegacyReaderOptions(dpi));
        Assert.Equal(valid, !job.Problems.Any(p => p.StartsWith("<CS>", StringComparison.Ordinal)));
    }
}
