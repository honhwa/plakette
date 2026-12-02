// SPDX-License-Identifier: MIT
using System.Security.Cryptography;
using System.Text;

namespace Plakette.Core.Production;

/// <summary>
/// Token der lokalen Druck-API: 32 zufällige Bytes (Base64url). Gespeichert wird nur sein SHA-256 – wer die
/// Einstellungen lesen kann, kennt das Token damit nicht.
/// </summary>
public static class ApiToken
{
    /// <summary>Ein neues Token (einmal zeigen, nirgends speichern).</summary>
    public static string Create()
    {
        Span<byte> bytes = stackalloc byte[32];
        RandomNumberGenerator.Fill(bytes);
        return Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    /// <summary>SHA-256 des Tokens als Hex in Kleinbuchstaben.</summary>
    public static string Hash(string token)
    {
        ArgumentNullException.ThrowIfNull(token);
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token.Trim())));
    }

    /// <summary>Ist <paramref name="value"/> ein SHA-256 in Hex?</summary>
    public static bool IsHash(string? value) =>
        value is not null && value.Trim().Length == 64 && value.Trim().All(Uri.IsHexDigit);

    /// <summary>Passt das vorgelegte Token zum gespeicherten Hash? Vergleich in fester Zeit; ohne Hash nie.</summary>
    public static bool Matches(string? presented, string? storedHash)
    {
        if (string.IsNullOrWhiteSpace(presented) || !IsHash(storedHash)) return false;
        var expected = Convert.FromHexString(storedHash!.Trim());
        var actual = SHA256.HashData(Encoding.UTF8.GetBytes(presented.Trim()));
        return CryptographicOperations.FixedTimeEquals(expected, actual);
    }
}
