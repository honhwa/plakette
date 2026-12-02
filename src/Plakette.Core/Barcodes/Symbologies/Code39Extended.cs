// SPDX-License-Identifier: MIT
using System.Text;

namespace Plakette.Core.Barcodes.Symbologies;

/// <summary>
/// Code 39 Full ASCII (ISO/IEC 16388, Anhang): jedes ASCII-Zeichen als ein oder zwei Zeichen des Grundzeichensatzes
/// ($, %, /, + als Umschalter).
/// </summary>
internal static class Code39Extended
{
    /// <summary>Die Darstellung im Grundzeichensatz; erwartet ASCII (prüft der Aufrufer).</summary>
    public static string Expand(string content)
    {
        var sb = new StringBuilder(content.Length * 2);
        foreach (char c in content) sb.Append(Map(c));
        return sb.ToString();
    }

    /// <summary>Ein ASCII-Zeichen im Grundzeichensatz.</summary>
    public static string Map(char c) => c switch
    {
        '\0' => "%U",
        >= '\u0001' and <= '\u001A' => "$" + (char)('A' + c - 1),
        >= '\u001B' and <= '\u001F' => "%" + (char)('A' + c - 0x1B),
        ' ' or '-' or '.' => c.ToString(),
        '!' or '"' or '#' or '$' or '%' or '&' or '\'' or '(' or ')' or '*' or '+' or ',' => "/" + (char)('A' + c - '!'),
        '/' => "/O",
        >= '0' and <= '9' => c.ToString(),
        ':' => "/Z",
        >= ';' and <= '?' => "%" + (char)('F' + c - ';'),
        '@' => "%V",
        >= 'A' and <= 'Z' => c.ToString(),
        >= '[' and <= '_' => "%" + (char)('K' + c - '['),
        '`' => "%W",
        >= 'a' and <= 'z' => "+" + (char)('A' + c - 'a'),
        >= '{' and <= '\u007F' => "%" + (char)('P' + c - '{'),
        _ => throw new ArgumentOutOfRangeException(nameof(c)),
    };
}
