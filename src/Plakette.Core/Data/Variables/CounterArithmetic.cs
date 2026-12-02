// SPDX-License-Identifier: MIT
using System.Numerics;
using System.Text;

namespace Plakette.Core.Data;

/// <summary>
/// Zählen über Text (Kapitel 14 DA-093, DA-201, DA-203): <see cref="CounterMode.Smart"/> zählt Ziffern, Groß- und
/// Kleinbuchstaben je mit Übertrag in ihrer eigenen Klasse und lässt andere Zeichen stehen (A12 → A13, AZ9 → BA0);
/// <see cref="CounterMode.CharacterSet"/> zählt wie ein Kilometerzähler über einen Zeichenvorrat (das erste Zeichen ist
/// die Null, hexadezimal …09 → …0A). Läuft die vorderste Stelle über, kommt vorn eine Stelle dazu (Z9 → BA0, FF → 100).
/// </summary>
public static class CounterArithmetic
{
    private const string Digits = "0123456789";
    private const string Upper = "ABCDEFGHIJKLMNOPQRSTUVWXYZ";
    private const string Lower = "abcdefghijklmnopqrstuvwxyz";

    /// <summary>
    /// Addiert <paramref name="delta"/> (negativ = abwärts). False, wenn der Wert unter null fiele, ein Zeichen nicht zum
    /// Vorrat gehört oder (Smart) der Wert keine zählbare Stelle hat.
    /// </summary>
    public static bool TryAdd(string value, BigInteger delta, CounterMode mode, string? alphabet, out string result)
    {
        ArgumentNullException.ThrowIfNull(value);
        result = value;
        if (!TryPositions(value, mode, alphabet, out var positions)) return false;
        // Wert der zählbaren Stellen in gemischter Basis (rechts die kleinste Stelle)
        BigInteger number = BigInteger.Zero, weight = BigInteger.One;
        for (int p = positions.Count - 1; p >= 0; p--)
        {
            number += positions[p].Digit * weight;
            weight *= positions[p].Set.Length;
        }
        BigInteger sum = number + delta;
        if (sum < 0) return false;
        var chars = value.ToCharArray();
        BigInteger rest = sum;
        for (int p = positions.Count - 1; p >= 0; p--)
        {
            var set = positions[p].Set;
            chars[positions[p].Index] = set[(int)(rest % set.Length)];
            rest /= set.Length;
        }
        var sb = new StringBuilder();
        if (rest > 0)
        {
            // Übertrag aus der vordersten Stelle: neue Stellen in deren Klasse vorn anfügen
            var set = positions[0].Set;
            var head = new StringBuilder();
            while (rest > 0)
            {
                head.Insert(0, set[(int)(rest % set.Length)]);
                rest /= set.Length;
            }
            int insertAt = positions[0].Index;
            sb.Append(chars, 0, insertAt).Append(head).Append(chars, insertAt, chars.Length - insertAt);
        }
        else sb.Append(chars);
        result = sb.ToString();
        return true;
    }

    /// <summary>
    /// Der Zahlenwert eines Werts im Zählsystem (für Vergleiche mit Minimum und Maximum); null, wenn der Wert nicht
    /// zählbar ist.
    /// </summary>
    public static BigInteger? ToNumber(string value, CounterMode mode, string? alphabet)
    {
        if (!TryPositions(value ?? "", mode, alphabet, out var positions)) return null;
        BigInteger number = BigInteger.Zero, weight = BigInteger.One;
        for (int p = positions.Count - 1; p >= 0; p--)
        {
            number += positions[p].Digit * weight;
            weight *= positions[p].Set.Length;
        }
        return number;
    }

    /// <summary>Vergleicht zwei Werte im Zählsystem; null, wenn einer nicht zählbar ist.</summary>
    public static int? Compare(string left, string right, CounterMode mode, string? alphabet) =>
        ToNumber(left, mode, alphabet) is { } a && ToNumber(right, mode, alphabet) is { } b ? a.CompareTo(b) : null;

    /// <summary>Links mit dem ersten Zeichen des Vorrats auf <paramref name="length"/> auffüllen (feste Länge, DA-218).</summary>
    public static string PadLeft(string value, int length, CounterMode mode, string? alphabet)
    {
        char zero = mode == CounterMode.CharacterSet && !string.IsNullOrEmpty(alphabet) ? alphabet[0] : FirstOfClass(value);
        return value.Length >= length ? value : new string(zero, length - value.Length) + value;
    }

    private static char FirstOfClass(string value)
    {
        foreach (char c in value)
        {
            if (char.IsAsciiDigit(c)) return '0';
            if (char.IsAsciiLetterUpper(c)) return 'A';
            if (char.IsAsciiLetterLower(c)) return 'a';
        }
        return '0';
    }

    private readonly record struct Position(int Index, string Set, int Digit);

    private static bool TryPositions(string value, CounterMode mode, string? alphabet, out List<Position> positions)
    {
        positions = [];
        if (value.Length == 0) return false;
        for (int i = 0; i < value.Length; i++)
        {
            char c = value[i];
            if (mode == CounterMode.CharacterSet)
            {
                if (string.IsNullOrEmpty(alphabet) || alphabet.Length < 2) return false;
                int digit = alphabet.IndexOf(c, StringComparison.Ordinal);
                if (digit < 0) return false;
                positions.Add(new Position(i, alphabet, digit));
            }
            else
            {
                string? set = char.IsAsciiDigit(c) ? Digits : char.IsAsciiLetterUpper(c) ? Upper : char.IsAsciiLetterLower(c) ? Lower : null;
                if (set is not null) positions.Add(new Position(i, set, set.IndexOf(c, StringComparison.Ordinal)));
            }
        }
        return positions.Count > 0;
    }
}
