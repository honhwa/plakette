// SPDX-License-Identifier: MIT
using System.Globalization;

namespace Plakette.Core.Data.Databases;

/// <summary>
/// Rahmen zum Öffnen von Datenbanken: Ordner des Etiketts (relative Pfade), Anmeldungen, Zeitlimits, Größengrenzen und
/// welche Ziele auf anderen Rechnern geöffnet werden dürfen.
/// </summary>
/// <remarks>
/// Ein Etikett aus fremder Quelle darf nicht unbemerkt eine Datei auf einem anderen Rechner (UNC-Pfad, Netzlaufwerk, nach
/// <see cref="Security.PathGuard"/>) oder einen Server auf einem anderen Rechner öffnen – sonst gingen Anmeldedaten (NTLM,
/// eingegebene Passwörter) an diesen Rechner. Solche Ziele öffnet der Leser nur, wenn <see cref="AllowRemote"/> gesetzt ist
/// oder das Ziel in <see cref="ConfirmedTargets"/> steht (<see cref="DatabaseConnector.RemoteTarget"/>); sonst kommt
/// <see cref="DatabaseErrorKind.RemoteBlocked"/>. Ebenso läuft eigenes SQL aus der Datei nur bestätigt
/// (<see cref="DatabaseConnector.QueryKey"/>) oder mit <see cref="AllowCustomQueries"/>, und immer nur lesend.
/// </remarks>
public sealed class DatabaseContext
{
    /// <summary>Standard-Zeitlimit zum Verbinden.</summary>
    public static readonly TimeSpan DefaultConnectTimeout = TimeSpan.FromSeconds(15);

    /// <summary>Standard-Zeitlimit einer Abfrage.</summary>
    public static readonly TimeSpan DefaultCommandTimeout = TimeSpan.FromSeconds(30);

    /// <summary>Größte Datei (CSV, Excel, dBASE), die gelesen wird: 256 MiB.</summary>
    public const long DefaultMaxFileBytes = 256L * 1024 * 1024;

    /// <summary>Größte Datenmenge entpackt (xlsx/xlsm): 1 GiB.</summary>
    public const long DefaultMaxUnpackedBytes = 1024L * 1024 * 1024;

    /// <summary>Höchstzahl der Datensätze je Datenbank und Auftrag.</summary>
    public const int DefaultMaxRecords = 1_000_000;

    /// <summary>Ordner der Etikettdatei; relative Pfade gelten ab hier. Null = Arbeitsordner (Etikett noch nicht gespeichert).</summary>
    public string? LabelFolder { get; init; }

    /// <summary>Woher Benutzer und Passwort kommen (Abfrage, Anmeldespeicher).</summary>
    public IDatabaseLogins Logins { get; init; } = DatabaseLogins.Current;

    /// <summary>Ziele auf anderen Rechnern ohne Rückfrage öffnen (Vorlagenordner der Produktion, Befehlszeile mit Option, Tests).</summary>
    public bool AllowRemote { get; init; }

    /// <summary>Eigene SQL-Abfragen der Datei ohne Rückfrage ausführen (Vorlagenordner der Produktion, Befehlszeile mit Option); immer nur lesend.</summary>
    public bool AllowCustomQueries { get; init; }

    /// <summary>
    /// Verbindungen zu Servern auf anderen Rechnern ohne geprüftes TLS (Einstellung bzw. Richtlinie
    /// <c>database.allowUnencrypted</c>, nie aus der Datei); aus = TLS mit Prüfung von Zertifikat und Name.
    /// </summary>
    public bool AllowUnencrypted { get; init; }

    /// <summary>
    /// Ziele auf anderen Rechnern (<see cref="DatabaseConnector.RemoteTarget"/>) und eigene Abfragen
    /// (<see cref="DatabaseConnector.QueryKey"/>), die der Benutzer bestätigt hat.
    /// </summary>
    public IReadOnlySet<string> ConfirmedTargets { get; init; } = new HashSet<string>();

    /// <summary>Zeitlimit zum Verbinden (gilt, wenn die Verbindung keines nennt).</summary>
    public TimeSpan ConnectTimeout { get; init; } = DefaultConnectTimeout;

    /// <summary>Zeitlimit einer Abfrage (gilt, wenn die Verbindung keines nennt).</summary>
    public TimeSpan CommandTimeout { get; init; } = DefaultCommandTimeout;

    /// <summary>Größte Datei in Bytes.</summary>
    public long MaxFileBytes { get; init; } = DefaultMaxFileBytes;

    /// <summary>Größte entpackte Datenmenge in Bytes (Schutz gegen ZIP-Bomben).</summary>
    public long MaxUnpackedBytes { get; init; } = DefaultMaxUnpackedBytes;

    /// <summary>Höchstzahl der Datensätze je Datenbank.</summary>
    public int MaxRecords { get; init; } = DefaultMaxRecords;

    /// <summary>Kultur für Zahlen und Datum in Textform.</summary>
    public CultureInfo Culture { get; init; } = CultureInfo.CurrentCulture;

    /// <summary>
    /// Gespeicherte Datenquellen, auf die Datenbanken des Etiketts verweisen (<see cref="DatabaseSource.SavedSource"/>);
    /// Standard: die des Programms (<see cref="SavedDataSources.Current"/>).
    /// </summary>
    public SavedDataSources DataSources { get; init; } = SavedDataSources.Current;

    /// <summary>Derselbe Rahmen mit weiteren bestätigten Zielen.</summary>
    public DatabaseContext WithConfirmed(IEnumerable<string> targets)
    {
        ArgumentNullException.ThrowIfNull(targets);
        var confirmed = new HashSet<string>(ConfirmedTargets, StringComparer.OrdinalIgnoreCase);
        confirmed.UnionWith(targets);
        return new DatabaseContext
        {
            LabelFolder = LabelFolder,
            Logins = Logins,
            AllowRemote = AllowRemote,
            AllowCustomQueries = AllowCustomQueries,
            AllowUnencrypted = AllowUnencrypted,
            ConfirmedTargets = confirmed,
            ConnectTimeout = ConnectTimeout,
            CommandTimeout = CommandTimeout,
            MaxFileBytes = MaxFileBytes,
            MaxUnpackedBytes = MaxUnpackedBytes,
            MaxRecords = MaxRecords,
            Culture = Culture,
            DataSources = DataSources,
        };
    }

    /// <summary>
    /// Die Datenbank, wie sie geöffnet wird (Verweis auf eine gespeicherte Datenquelle aufgelöst), und der Rahmen dazu:
    /// Verweist sie auf eine eigene Datenquelle oder eine Firmenvorgabe (<see cref="SavedDataSourceEntry.Trusted"/>),
    /// gelten deren Ziel und – wenn das Etikett dieselbe eigene Abfrage nennt – diese Abfrage als bestätigt (nicht im Bereich
    /// der KI).
    /// </summary>
    public (DatabaseSource Source, DatabaseContext Context, DataSourceResolution Resolution) Effective(DatabaseSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        var resolution = DataSources.Resolve(source);
        // Im Bereich der KI gibt es keine Bestätigungen (§6.8): Ziele und eigenes SQL prüft der Leser wie sonst auch
        if (resolution.Entry is not { Trusted: true } entry || Security.PathGuard.IsTrustedHostsOnly) return (resolution.Effective, this, resolution);
        var effective = resolution.Effective;
        var trusted = new List<string>();
        if (DatabaseConnector.RemoteTarget(effective, this) is { } target) trusted.Add(target);
        if (DatabaseConnector.QueryKey(effective) is { } key
            && string.Equals(effective.Query?.Trim(), entry.Source.Definition?.Query?.Trim(), StringComparison.Ordinal))
            trusted.Add(key);
        return (effective, trusted.Count == 0 ? this : WithConfirmed(trusted), resolution);
    }

    /// <summary>Der volle Pfad einer Datei der Datenbank (relativ ab <see cref="LabelFolder"/>).</summary>
    public string ResolvePath(string path)
    {
        var full = DatabasePaths.Resolve(path, LabelFolder);
        // B18 (UI-844): eine fehlende Datei im Ordner der Datenbanken bzw. neben dem Etikett suchen
        if (Security.PathGuard.Classify(full).IsLocal && !File.Exists(full) && Settings.FolderFallback.FindMissing(full, Settings.FolderKind.Database, LabelFolder) is { } found)
            return found;
        return full;
    }
}
