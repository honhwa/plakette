// SPDX-License-Identifier: MIT
namespace Plakette.Tests.Printing.Languages.BrotherQl;

/// <summary>Eine Seite eines Brother-QL-Auftrags, wie <see cref="QlJob.Parse"/> sie liest.</summary>
/// <param name="PrintInfo">Die zehn Bytes n1 … n10 von <c>ESC i z</c>.</param>
/// <param name="Various">Parameter von <c>ESC i M</c>.</param>
/// <param name="CutEvery">Parameter von <c>ESC i A</c>; null = nicht gesendet.</param>
/// <param name="Expanded">Parameter von <c>ESC i K</c>.</param>
/// <param name="Margin">Rand aus <c>ESC i d</c> in Punkten.</param>
/// <param name="Raster">Die Rasterzeilen (je 90 Bytes).</param>
/// <param name="End">Das Seitenende (<c>0Ch</c> oder <c>1Ah</c>).</param>
internal sealed record QlPage(byte[] PrintInfo, byte Various, byte? CutEvery, byte Expanded, int Margin, IReadOnlyList<byte[]> Raster, byte End);

/// <summary>
/// Ein kleiner Leser für die Strukturprüfungen der Tests von C4 (nicht der unabhängige Prüf-Leser von C3): zerlegt die
/// Bytes streng in der Reihenfolge, die der Erzeuger schreibt, und scheitert bei jeder Abweichung.
/// </summary>
/// <param name="Invalidate">Zahl der <c>00h</c> am Anfang.</param>
/// <param name="Pages">Die Seiten.</param>
internal sealed record QlJob(int Invalidate, IReadOnlyList<QlPage> Pages)
{
    /// <summary>Liest einen Auftrag; jede Abweichung vom erwarteten Aufbau ist ein Testfehler.</summary>
    public static QlJob Parse(byte[] bytes)
    {
        int at = 0;
        while (at < bytes.Length && bytes[at] == 0) at++;
        int invalidate = at;
        Expect(bytes, ref at, 0x1B, 0x40);
        var pages = new List<QlPage>();
        while (true)
        {
            Expect(bytes, ref at, 0x1B, 0x69, 0x61, 0x01);
            Expect(bytes, ref at, 0x1B, 0x69, 0x7A);
            var info = Take(bytes, ref at, 10);
            Expect(bytes, ref at, 0x1B, 0x69, 0x4D);
            byte various = Take(bytes, ref at, 1)[0];
            byte? every = null;
            if (bytes.AsSpan(at).StartsWith(new byte[] { 0x1B, 0x69, 0x41 }))
            {
                at += 3;
                every = Take(bytes, ref at, 1)[0];
            }
            Expect(bytes, ref at, 0x1B, 0x69, 0x4B);
            byte expanded = Take(bytes, ref at, 1)[0];
            Expect(bytes, ref at, 0x1B, 0x69, 0x64);
            var margin = Take(bytes, ref at, 2);
            var raster = new List<byte[]>();
            while (at < bytes.Length && bytes[at] == (byte)'g')
            {
                Expect(bytes, ref at, (byte)'g', 0x00, 0x5A);
                raster.Add(Take(bytes, ref at, 90));
            }
            byte end = Take(bytes, ref at, 1)[0];
            Assert.True(end is 0x0C or 0x1A, $"Seitenende {end:X2} bei {at - 1}");
            pages.Add(new QlPage(info, various, every, expanded, margin[0] | margin[1] << 8, raster, end));
            if (end == 0x1A)
            {
                Assert.Equal(bytes.Length, at);
                return new QlJob(invalidate, pages);
            }
        }
    }

    /// <summary>Die Zahl der Rasterzeilen aus <c>ESC i z</c> (n5 … n8, Little-Endian).</summary>
    public static int RasterCount(byte[] info) => info[4] | info[5] << 8 | info[6] << 16 | info[7] << 24;

    private static void Expect(byte[] bytes, ref int at, params byte[] expected)
    {
        Assert.True(at + expected.Length <= bytes.Length && bytes.AsSpan(at, expected.Length).SequenceEqual(expected),
            $"Erwartet {Convert.ToHexString(expected)} bei {at}, gefunden {Convert.ToHexString(bytes.AsSpan(at, Math.Min(expected.Length, bytes.Length - at)))}");
        at += expected.Length;
    }

    private static byte[] Take(byte[] bytes, ref int at, int count)
    {
        Assert.True(at + count <= bytes.Length, $"Daten enden bei {at}");
        var result = bytes.AsSpan(at, count).ToArray();
        at += count;
        return result;
    }
}
