// SPDX-License-Identifier: MIT
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using Plakette.Core.Format;
using Plakette.Core.Forms;
using Plakette.Core.Library;
using Plakette.Core.Model;

namespace Plakette.Tests.Security;

/// <summary>SEC-034: Kennwortschutz mit 600 000 Runden für neue Hashes, alte bleiben prüfbar, Längen aus der Datei begrenzt.</summary>
public sealed class PasswordHashTests
{
    private static string OldFormHash(string password, int rounds, int length)
    {
        var salt = new byte[16];
        var hash = Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(password), salt, rounds, HashAlgorithmName.SHA256, length);
        return $"pbkdf2-sha256${rounds}${Convert.ToBase64String(salt)}${Convert.ToBase64String(hash)}";
    }

    [Fact]
    public void Neue_Hashes_haben_600000_Runden()
    {
        Assert.StartsWith("pbkdf2-sha256$600000$", FormPasswords.Hash("geheim"), StringComparison.Ordinal);
        var document = new LabelDocument();
        DocumentProtector.Protect(document, "geheim");
        Assert.Equal(600_000, document.Protection!.Iterations);
        Assert.True(DocumentProtector.Verify(document, "geheim"));
    }

    [Fact]
    public void Hashes_mit_100000_Runden_bleiben_gueltig()
    {
        Assert.True(FormPasswords.Verify("geheim", OldFormHash("geheim", 100_000, 32)));
        Assert.False(FormPasswords.Verify("falsch", OldFormHash("geheim", 100_000, 32)));
    }

    [Fact]
    public void Laenge_und_Runden_aus_der_Datei_legen_das_Pruefen_nicht_lahm()
    {
        // 1 000 Runden, aber 1 MiB Ausgabe: wären 32 768 Blöcke – jetzt sofort abgelehnt
        var stored = $"pbkdf2-sha256$1000${Convert.ToBase64String(new byte[16])}${Convert.ToBase64String(new byte[1024 * 1024])}";
        var watch = Stopwatch.StartNew();
        Assert.False(FormPasswords.Verify("x", stored));
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(2), watch.Elapsed.ToString());
        Assert.False(FormPasswords.Verify("x", OldFormHash("x", 1000, 32).Replace("$1000$", "$9000000$", StringComparison.Ordinal)));
        var document = new LabelDocument
        {
            Protection = new DocumentProtection { Method = DocumentProtector.Method, Iterations = 9_000_000, Salt = Convert.ToBase64String(new byte[16]), Hash = Convert.ToBase64String(new byte[32]) },
        };
        Assert.False(DocumentProtector.Verify(document, "x"));
    }

    [Fact]
    public void Etikett_mit_100000_Runden_aus_einer_Datei_bleibt_pruefbar()
    {
        var salt = new byte[16];
        var document = new LabelDocument
        {
            Protection = new DocumentProtection
            {
                Iterations = 100_000,
                Salt = Convert.ToBase64String(salt),
                Hash = Convert.ToBase64String(Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes("alt"), salt, 100_000, HashAlgorithmName.SHA256, 32)),
            },
        };
        var loaded = LabelFile.Deserialize(LabelFile.Serialize(document));
        Assert.True(DocumentProtector.Verify(loaded, "alt"));
        // Neue Kennwörter speichern ihre Rundenzahl ausdrücklich
        DocumentProtector.Protect(document, "neu");
        Assert.Contains("600000", LabelFile.Serialize(document), StringComparison.Ordinal);
    }
}
