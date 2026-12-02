// SPDX-License-Identifier: MIT
using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Plakette.Core.Extensibility;
using Plakette.Core.Resources;
using Plakette.Core.Settings.Secrets;

namespace Plakette.Core.Production;

/// <summary>Wie weit einer Freigabe zu trauen ist (<see cref="ApprovalTrust.Check"/>).</summary>
public enum ApprovalState
{
    /// <summary>Mit einem Schlüssel aus der Richtlinie gültig signiert.</summary>
    Trusted,
    /// <summary>Ohne Signatur (ältere Fassung bzw. Freigeber ohne Schlüssel).</summary>
    Unsigned,
    /// <summary>Signiert mit einem Schlüssel, der nicht in der Richtlinie steht.</summary>
    UnknownKey,
    /// <summary>Signatur passt nicht zum Inhalt (Eintrag verändert).</summary>
    BadSignature,
}

/// <summary>
/// Signierte Freigaben (SEC-008): Jeder Freigebende hat ein Schlüsselpaar ECDSA P-256. Der private Schlüssel liegt im
/// geschützten Geheimnisspeicher seines Kontos (Windows DPAPI, Schlüsselbund), der öffentliche steht in der Richtlinie
/// <c>production.approverKeys</c> (nur Administratoren). Signiert werden Fingerabdruck, Name, Pfad, Freigebender, Zeit,
/// Rechner und Bedeutung der Freigabe.
/// </summary>
public static class ApprovalSigning
{
    /// <summary>Name des privaten Schlüssels im Geheimnisspeicher (Modul <see cref="ProductionLog.SecretModule"/>).</summary>
    public const string KeyName = "approval-signing-key";

    private const string PayloadTag = "plakette-approval-1";

    /// <summary>
    /// Legt ein neues Schlüsselpaar an (ersetzt ein vorhandenes) und gibt den öffentlichen Schlüssel zurück (Base64,
    /// SubjectPublicKeyInfo) – ihn trägt der Administrator in die Richtlinie ein.
    /// </summary>
    /// <exception cref="ProductionException">Der Geheimnisspeicher nimmt den Schlüssel nicht an.</exception>
    public static string CreateKey(IModuleSecretStore secrets)
    {
        ArgumentNullException.ThrowIfNull(secrets);
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var pkcs8 = ecdsa.ExportPkcs8PrivateKey();
        try
        {
            secrets.Set(ProductionLog.SecretModule, KeyName, Convert.ToBase64String(pkcs8));
        }
        catch (SecretStoreException ex)
        {
            throw new ProductionException(ex.Message, ex);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(pkcs8);
        }
        return Convert.ToBase64String(ecdsa.ExportSubjectPublicKeyInfo());
    }

    /// <summary>Der öffentliche Schlüssel des Kontos (Base64); null = keiner angelegt.</summary>
    public static string? PublicKey(IModuleSecretStore secrets)
    {
        using var key = PrivateKey(secrets);
        return key is null ? null : Convert.ToBase64String(key.ExportSubjectPublicKeyInfo());
    }

    /// <summary>Kennung eines öffentlichen Schlüssels (16 Hex-Zeichen seines SHA-256); null = kein gültiger Schlüssel.</summary>
    public static string? KeyId(string publicKey)
    {
        try
        {
            var bytes = Convert.FromBase64String(publicKey.Trim());
            using var ecdsa = ECDsa.Create();
            ecdsa.ImportSubjectPublicKeyInfo(bytes, out _);
            return Convert.ToHexStringLower(SHA256.HashData(bytes), 0, 8);
        }
        catch (Exception ex) when (ex is FormatException or CryptographicException or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>Signiert die Freigabe mit dem Schlüssel des Kontos; ohne Schlüssel unverändert.</summary>
    public static Approval Sign(Approval approval, IModuleSecretStore secrets)
    {
        ArgumentNullException.ThrowIfNull(approval);
        using var key = PrivateKey(secrets);
        if (key is null) return approval;
        var spki = key.ExportSubjectPublicKeyInfo();
        var signature = key.SignData(Payload(approval), HashAlgorithmName.SHA256);
        return approval with
        {
            KeyId = Convert.ToHexStringLower(SHA256.HashData(spki), 0, 8),
            Signature = Convert.ToBase64String(signature),
        };
    }

    /// <summary>Die signierten Bytes: feste Felder als JSON-Liste (eindeutig, ohne Rückzug – der macht nur unwirksamer).</summary>
    internal static byte[] Payload(Approval a) => JsonSerializer.SerializeToUtf8Bytes(new[]
    {
        PayloadTag, a.Hash.ToLowerInvariant(), a.Name, a.Path, a.ApprovedBy,
        a.ApprovedAt.ToString("O", CultureInfo.InvariantCulture), a.Machine, a.Comment,
    });

    private static ECDsa? PrivateKey(IModuleSecretStore secrets)
    {
        ArgumentNullException.ThrowIfNull(secrets);
        SecretValue? value;
        try { value = secrets.Get(ProductionLog.SecretModule, KeyName); }
        catch (SecretStoreException ex)
        {
            Trace.TraceWarning($"Plakette: Freigabeschlüssel nicht lesbar ({ex.GetType().Name})");
            return null;
        }
        if (value is null) return null;
        using (value)
        {
            byte[]? bytes = null;
            try
            {
                bytes = Convert.FromBase64String(value.Use(text => text.ToString()));
                var ecdsa = ECDsa.Create();
                ecdsa.ImportPkcs8PrivateKey(bytes, out _);
                return ecdsa;
            }
            catch (Exception ex) when (ex is FormatException or CryptographicException)
            {
                Trace.TraceWarning($"Plakette: Freigabeschlüssel unbrauchbar ({ex.GetType().Name})");
                return null;
            }
            finally
            {
                if (bytes is not null) CryptographicOperations.ZeroMemory(bytes);
            }
        }
    }
}

/// <summary>
/// Vertrauensanker der Freigaben: die öffentlichen Schlüssel der Freigebenden aus der Richtlinie. Ohne Anker gilt jede
/// Freigabe der Liste (wie vor SEC-008; die Datei ist dann nur durch ihre Dateirechte geschützt).
/// </summary>
public sealed class ApprovalTrust
{
    private readonly Dictionary<string, byte[]> _keys = new(StringComparer.Ordinal);

    /// <summary>Ohne Anker.</summary>
    public static ApprovalTrust None { get; } = new([]);

    /// <summary>Mit den öffentlichen Schlüsseln (Base64, SubjectPublicKeyInfo); ungültige werden übergangen und gemeldet.</summary>
    public ApprovalTrust(IEnumerable<string>? publicKeys)
    {
        var invalid = new List<string>();
        foreach (var key in publicKeys ?? [])
        {
            if (string.IsNullOrWhiteSpace(key)) continue;
            if (ApprovalSigning.KeyId(key) is { } id) _keys[id] = Convert.FromBase64String(key.Trim());
            else invalid.Add(key.Length > 12 ? key[..12] + "…" : key);
        }
        Problem = invalid.Count == 0 ? null
            : string.Format(CultureInfo.CurrentCulture, ProductionStrings.Production_Approval_KeyInvalid, string.Join(", ", invalid));
    }

    /// <summary>Gibt es Anker? Dann gelten nur gültig signierte Freigaben.</summary>
    public bool HasAnchors => _keys.Count > 0;

    /// <summary>Hinweis zu unbrauchbaren Schlüsseln in der Richtlinie; null = keiner.</summary>
    public string? Problem { get; }

    /// <summary>Kennungen der Anker.</summary>
    public IReadOnlyCollection<string> KeyIds => _keys.Keys;

    /// <summary>Prüft die Signatur der Freigabe gegen die Anker.</summary>
    public ApprovalState Check(Approval approval)
    {
        ArgumentNullException.ThrowIfNull(approval);
        if (string.IsNullOrEmpty(approval.Signature) || string.IsNullOrEmpty(approval.KeyId)) return ApprovalState.Unsigned;
        if (!_keys.TryGetValue(approval.KeyId, out var spki)) return ApprovalState.UnknownKey;
        try
        {
            using var ecdsa = ECDsa.Create();
            ecdsa.ImportSubjectPublicKeyInfo(spki, out _);
            return ecdsa.VerifyData(ApprovalSigning.Payload(approval), Convert.FromBase64String(approval.Signature), HashAlgorithmName.SHA256)
                ? ApprovalState.Trusted : ApprovalState.BadSignature;
        }
        catch (Exception ex) when (ex is FormatException or CryptographicException)
        {
            return ApprovalState.BadSignature;
        }
    }

    /// <summary>Zählt die Freigabe? Ohne Anker jede gültige, mit Ankern nur gültig signierte.</summary>
    public bool Accepts(Approval approval) => approval.IsValid && (!HasAnchors || Check(approval) == ApprovalState.Trusted);
}
