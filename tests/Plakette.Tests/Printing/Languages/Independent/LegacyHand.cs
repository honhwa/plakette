// SPDX-License-Identifier: MIT
using System.Text;

namespace Plakette.Tests.Printing.Languages.Independent;

/// <summary>Hilfen der Handfälle (Spezifikation 0.3 §4.7 Nr. 5): Bytes zusammensetzen, Punktbilder als Text vergleichen.</summary>
internal static class LegacyHand
{
    /// <summary>Setzt Text (ASCII) und Bytefolgen zu einem Auftrag zusammen.</summary>
    public static byte[] Bytes(params object[] parts)
    {
        var result = new List<byte>();
        foreach (var part in parts)
        {
            if (part is string text) result.AddRange(Encoding.ASCII.GetBytes(text));
            else if (part is byte[] bytes) result.AddRange(bytes);
            else throw new ArgumentException("Teil muss Text oder Bytes sein", nameof(parts));
        }
        return [.. result];
    }

    /// <summary>Das einzige Format eines Auftrags ohne Probleme.</summary>
    public static LegacyReferenceLabel Single(LegacyReferenceJob job)
    {
        Assert.True(job.Problems.Count == 0, job.ToString());
        return Assert.Single(job.Labels);
    }

    /// <summary>Vergleicht das Punktbild mit Zeilen aus „X“ (schwarz) und „.“ (weiß).</summary>
    public static void AssertDots(LegacyReferenceLabel label, params string[] rows)
    {
        var actual = new string[label.Height];
        for (int y = 0; y < label.Height; y++)
        {
            var sb = new StringBuilder(label.Width);
            for (int x = 0; x < label.Width; x++) sb.Append(label.Dots[y, x] ? 'X' : '.');
            actual[y] = sb.ToString();
        }
        Assert.Equal(rows, actual);
    }
}
