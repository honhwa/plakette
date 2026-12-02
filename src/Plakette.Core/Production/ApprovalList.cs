// SPDX-License-Identifier: MIT
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Plakette.Core.Resources;

namespace Plakette.Core.Production;

/// <summary>Eine Freigabe einer Fassung (E-Signatur light: Anmeldename, Zeit, Bedeutung; IC-615).</summary>
public sealed record Approval
{
    /// <summary>Fingerabdruck der freigegebenen Fassung (<see cref="TemplateHash"/>).</summary>
    public string Hash { get; init; } = "";

    /// <summary>Dateiname der Vorlage bei der Freigabe.</summary>
    public string Name { get; init; } = "";

    /// <summary>Voller Pfad der Vorlage bei der Freigabe.</summary>
    public string Path { get; init; } = "";

    /// <summary>Wer freigegeben hat (Anmeldename mit Domäne).</summary>
    public string ApprovedBy { get; init; } = "";

    /// <summary>Wann.</summary>
    public DateTimeOffset ApprovedAt { get; init; }

    /// <summary>Rechner der Freigabe.</summary>
    public string Machine { get; init; } = "";

    /// <summary>Bedeutung der Unterschrift bzw. Kommentar (z. B. „Freigegeben für die Produktion“).</summary>
    public string Comment { get; init; } = "";

    /// <summary>Zurückgezogen von; null = gültig.</summary>
    public string? RevokedBy { get; init; }

    /// <summary>Zurückgezogen am.</summary>
    public DateTimeOffset? RevokedAt { get; init; }

    /// <summary>Grund des Rückzugs.</summary>
    public string? RevokeReason { get; init; }

    /// <summary>Kennung des Schlüssels, mit dem signiert wurde (<see cref="ApprovalSigning"/>); null = ohne Signatur.</summary>
    public string? KeyId { get; init; }

    /// <summary>Signatur ECDSA P-256 (Base64) über die festen Felder (<see cref="ApprovalSigning"/>); null = ohne Signatur.</summary>
    public string? Signature { get; init; }

    /// <summary>Gilt die Freigabe (nicht zurückgezogen)?</summary>
    public bool IsValid => RevokedAt is null;
}

/// <summary>Inhalt der Datei der Freigabeliste.</summary>
internal sealed record ApprovalFile
{
    public int FormatVersion { get; init; } = ApprovalList.FormatVersion;
    public List<Approval> Approvals { get; init; } = [];
}

/// <summary>
/// Freigabeliste (Hash-Liste, Kapitel 14 IC-582, IC-643): welche Fassungen von Vorlagen gedruckt werden dürfen, wenn die
/// Freigabesperre an ist. Eine JSON-Datei (lokal oder auf einer Freigabe), geändert nur unter Sperre; jede Freigabe und
/// jeder Rückzug steht zusätzlich im verketteten Protokoll.
/// </summary>
/// <remarks>
/// SEC-008: Prüfen öffnet die Datei nur lesend (Bediener brauchen nur Leserecht, schreiben dürfen nur Freigebende). Mit
/// Vertrauensankern (<see cref="ApprovalTrust"/>, Richtlinie <c>production.approverKeys</c>) zählen nur Einträge mit gültiger
/// Signatur eines dieser Schlüssel – ein von Hand ergänzter Eintrag gibt nichts frei. Grenze: Wer schreiben darf, kann einen
/// Rückzug wieder löschen (die alte Signatur bleibt gültig); deshalb sollen Bediener die Datei nicht beschreiben dürfen.
/// </remarks>
public sealed class ApprovalList(string path, ApprovalTrust? trust = null)
{
    /// <summary>Formatversion der Datei.</summary>
    public const int FormatVersion = 1;

    /// <summary>Dateiname im Ordner des Protokolls.</summary>
    public const string DefaultFileName = "freigaben.json";

    /// <summary>Pfad der Datei.</summary>
    public string Path { get; } = System.IO.Path.GetFullPath(path);

    /// <summary>Die Vertrauensanker (ohne: <see cref="ApprovalTrust.None"/>).</summary>
    public ApprovalTrust Trust { get; } = trust ?? ApprovalTrust.None;

    /// <summary>Alle Einträge (älteste zuerst); fehlt die Datei, keine. Öffnet die Datei nur lesend.</summary>
    /// <exception cref="ProductionException">Datei gesperrt, nicht lesbar oder kaputt.</exception>
    public IReadOnlyList<Approval> Load() => Read();

    /// <summary>Die geltende Freigabe der Fassung, der nach <see cref="Trust"/> zu trauen ist; null = keine.</summary>
    public Approval? Find(string hash) =>
        Load().LastOrDefault(a => Trust.Accepts(a) && string.Equals(a.Hash, hash, StringComparison.OrdinalIgnoreCase));

    /// <summary>Die letzte nicht zurückgezogene Freigabe der Fassung, ohne Rücksicht auf die Signatur (für Meldungen); null = keine.</summary>
    public Approval? FindAny(string hash) =>
        Load().LastOrDefault(a => a.IsValid && string.Equals(a.Hash, hash, StringComparison.OrdinalIgnoreCase));

    /// <summary>Ist die Fassung freigegeben (bei Ankern: gültig signiert)?</summary>
    public bool IsApproved(string hash) => Find(hash) is not null;

    /// <summary>Trägt eine Freigabe ein (eine schon gültige Freigabe derselben Fassung bleibt, es kommt keine zweite dazu).</summary>
    /// <exception cref="ProductionException">Datei gesperrt oder nicht beschreibbar.</exception>
    public Approval Add(Approval approval)
    {
        ArgumentNullException.ThrowIfNull(approval);
        return Update(list =>
        {
            if (list.LastOrDefault(a => Trust.Accepts(a) && string.Equals(a.Hash, approval.Hash, StringComparison.OrdinalIgnoreCase)) is { } existing)
                return (false, existing);
            list.Add(approval);
            return (true, approval);
        });
    }

    /// <summary>Zieht die geltende Freigabe der Fassung zurück; null = es gab keine.</summary>
    /// <exception cref="ProductionException">Datei gesperrt oder nicht beschreibbar.</exception>
    public Approval? Revoke(string hash, string user, DateTimeOffset time, string reason) => Update(list =>
    {
        int index = list.FindLastIndex(a => a.IsValid && string.Equals(a.Hash, hash, StringComparison.OrdinalIgnoreCase));
        if (index < 0) return (false, (Approval?)null);
        var revoked = list[index] with { RevokedBy = user, RevokedAt = time, RevokeReason = reason };
        list[index] = revoked;
        return (true, revoked);
    });

    // Nur lesen: FileShare.Read, damit Bediener mit Leserecht prüfen können; schreibt gerade jemand, kurz warten
    private List<Approval> Read()
    {
        var stopwatch = Stopwatch.StartNew();
        while (true)
        {
            try
            {
                if (!File.Exists(Path)) return [];
                using var stream = new FileStream(Path, FileMode.Open, FileAccess.Read, FileShare.Read);
                return Parse(stream);
            }
            catch (FileNotFoundException)
            {
                return [];
            }
            catch (DirectoryNotFoundException)
            {
                return [];
            }
            catch (IOException) when (stopwatch.Elapsed < ProductionLog.LockTimeout)
            {
                Thread.Sleep(25);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                throw new ProductionException(Format(ProductionStrings.Production_Approval_Locked, Path), ex);
            }
        }
    }

    private List<Approval> Parse(Stream stream)
    {
        List<Approval> list;
        try
        {
            list = stream.Length == 0 ? [] : (JsonSerializer.Deserialize<ApprovalFile>(stream, ProductionLog.JsonOptions)?.Approvals ?? []);
        }
        catch (JsonException ex)
        {
            throw new ProductionException(Format(ProductionStrings.Production_Approval_Broken, Path), ex);
        }
        list.RemoveAll(a => a is null || !ApiToken.IsHash(a.Hash));
        return list;
    }

    private T Update<T>(Func<List<Approval>, (bool Write, T Result)> change)
    {
        var stopwatch = Stopwatch.StartNew();
        FileStream stream;
        while (true)
        {
            try
            {
                string? folder = System.IO.Path.GetDirectoryName(Path);
                // Ohne Datei nur lesen: der Ordner wird erst beim Schreiben angelegt
                if (!File.Exists(Path))
                {
                    var empty = new List<Approval>();
                    var probe = change(empty);
                    if (!probe.Write) return probe.Result;
                    if (folder is not null) Directory.CreateDirectory(folder);
                }
                stream = new FileStream(Path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
                break;
            }
            catch (IOException) when (stopwatch.Elapsed < ProductionLog.LockTimeout)
            {
                Thread.Sleep(25);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                throw new ProductionException(Format(ProductionStrings.Production_Approval_Locked, Path), ex);
            }
        }
        using (stream)
        {
            var list = Parse(stream);
            var (write, result) = change(list);
            if (write)
            {
                try
                {
                    stream.Position = 0;
                    stream.SetLength(0);
                    JsonSerializer.Serialize(stream, new ApprovalFile { Approvals = list }, ProductionLog.JsonOptions);
                    stream.Flush(flushToDisk: true);
                }
                catch (IOException ex)
                {
                    throw new ProductionException(Format(ProductionStrings.Production_Log_WriteFailed, Path, ex.Message), ex);
                }
            }
            return result;
        }
    }

    private static string Format(string pattern, params object?[] args) => string.Format(CultureInfo.CurrentCulture, pattern, args);
}

/// <summary>
/// E-Signatur light (IC-615, IC-693): Die Person bestätigt mit ihrem Anmeldenamen, den sie noch einmal eintippt; Plakette
/// hat keine eigenen Kennwörter, die Anmeldung am System gilt.
/// </summary>
public static class Signature
{
    /// <summary>
    /// Passt die Eingabe zum Anmeldenamen? Ohne Groß-/Kleinschreibung und Leerraum am Rand; mit Domäne („DOMÄNE\name“)
    /// genügt auch der Name allein.
    /// </summary>
    public static bool Confirms(string? typed, string loginName)
    {
        ArgumentNullException.ThrowIfNull(loginName);
        var text = typed?.Trim() ?? "";
        if (text.Length == 0 || loginName.Trim().Length == 0) return false;
        if (string.Equals(text, loginName.Trim(), StringComparison.OrdinalIgnoreCase)) return true;
        int slash = loginName.LastIndexOf('\\');
        return slash >= 0 && string.Equals(text, loginName[(slash + 1)..].Trim(), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Der Anmeldename dieses Prozesses (mit Domäne, wenn es eine gibt).</summary>
    public static string CurrentUser()
    {
        try
        {
            string domain = Environment.UserDomainName ?? "";
            string user = Environment.UserName ?? "";
            return domain.Length == 0 || string.Equals(domain, Environment.MachineName, StringComparison.OrdinalIgnoreCase) ? user : domain + "\\" + user;
        }
        catch (Exception ex) when (ex is InvalidOperationException or PlatformNotSupportedException or System.Security.SecurityException)
        {
            return "";
        }
    }

    /// <summary>Der Rechnername.</summary>
    public static string CurrentMachine()
    {
        try { return Environment.MachineName; }
        catch (InvalidOperationException) { return ""; }
    }
}
