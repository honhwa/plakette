// SPDX-License-Identifier: MIT
using System.Security.Cryptography;
using System.Text;
using Plakette.Core.Model;

namespace Plakette.Core.Library;

/// <summary>
/// Setzt und prüft den Kennwortschutz eines Etiketts (<see cref="DocumentProtection"/>): PBKDF2 mit SHA-256, 16 Byte
/// Salz, 32 Byte Prüfwert, Vergleich in fester Zeit. Das Kennwort selbst wird nirgends gespeichert.
/// </summary>
public static class DocumentProtector
{
    /// <summary>Kennung des Verfahrens im Dateiformat.</summary>
    public const string Method = "pbkdf2-sha256";

    /// <summary>
    /// Wiederholungen für neue Kennwörter (SEC-034: 600 000 wie die Empfehlung von OWASP für PBKDF2-SHA256; Dateien mit
    /// 100 000 aus 0.2 bleiben prüfbar, die Zahl steht je Datei im Schutz).
    /// </summary>
    public const int DefaultIterations = 600_000;

    /// <summary>Kleinste und größte erlaubte Wiederholungszahl beim Prüfen (Schutz vor manipulierten Dateien, die das Prüfen lahmlegen).</summary>
    internal const int MinIterations = 1_000, MaxIterations = 2_000_000;

    /// <summary>Kürzestes Kennwort.</summary>
    public const int MinLength = 1;

    /// <summary>Ist das Etikett geschützt?</summary>
    public static bool IsProtected(LabelDocument document) => document?.Protection is not null;

    /// <summary>Schützt das Etikett mit <paramref name="password"/> (ein vorhandener Schutz wird ersetzt).</summary>
    /// <exception cref="ArgumentException">Kennwort leer.</exception>
    public static void Protect(LabelDocument document, string password)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (string.IsNullOrEmpty(password) || password.Length < MinLength) throw new ArgumentException(Resources.LibraryStrings.Library_Protect_Empty, nameof(password));
        var salt = RandomNumberGenerator.GetBytes(16);
        document.Protection = new DocumentProtection
        {
            Method = Method,
            Iterations = DefaultIterations,
            Salt = Convert.ToBase64String(salt),
            Hash = Convert.ToBase64String(Derive(password, salt, DefaultIterations)),
        };
    }

    /// <summary>Hebt den Schutz auf.</summary>
    public static void Unprotect(LabelDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        document.Protection = null;
    }

    /// <summary>Stimmt das Kennwort? Ein ungeschütztes Etikett gilt als entsperrt; ein unbekanntes Verfahren nie. Wirft nie.</summary>
    public static bool Verify(LabelDocument document, string? password)
    {
        if (document?.Protection is not { } protection) return true;
        if (password is null || !string.Equals(protection.Method, Method, StringComparison.Ordinal)
            || protection.Iterations is < MinIterations or > MaxIterations) return false;
        try
        {
            var salt = Convert.FromBase64String(protection.Salt);
            var expected = Convert.FromBase64String(protection.Hash);
            if (salt.Length < 8 || expected.Length != 32) return false;
            return CryptographicOperations.FixedTimeEquals(Derive(password, salt, protection.Iterations), expected);
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private static byte[] Derive(string password, byte[] salt, int iterations) =>
        Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(password), salt, iterations, HashAlgorithmName.SHA256, 32);
}
