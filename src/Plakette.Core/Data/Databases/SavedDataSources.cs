// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Plakette.Core.Format;
using Plakette.Core.Model;
using Plakette.Core.Resources;
using Plakette.Core.Settings;

namespace Plakette.Core.Data.Databases;

/// <summary>Woher eine gespeicherte Datenquelle kommt.</summary>
public enum SavedDataSourceOrigin
{
    /// <summary>Vom Benutzer angelegt (seine Datei <c>datenquellen.json</c> neben den Einstellungen); änderbar.</summary>
    User,
    /// <summary>Vorgabe der Firma (Einstellung bzw. Richtlinie <c>dataSources.file</c>); nur lesen.</summary>
    Company,
    /// <summary>Aus einer Vorlagenbibliothek (<c>datenquellen.json</c> im Ordner der Bibliothek); nur lesen.</summary>
    Library,
}

/// <summary>
/// Eine gespeicherte Datenquelle: Name, Beschreibung und die Definition einer Datenbank (Art, Verbindung ohne Passwort,
/// Textdatei, Tabellen und Felder, Filter, Sortierung, Suchfeld). Etiketten verweisen über <see cref="DataSourceReference"/>
/// darauf.
/// </summary>
public sealed class SavedDataSource
{
    /// <summary>Kennung (z. B. „ds-3f2a9c41b0e7“), bleibt beim Umbenennen gleich.</summary>
    public string Id { get; set; } = "";

    /// <summary>Anzeigename (z. B. „Artikel-DB“, „Kundenliste.xlsx“), eindeutig ohne Groß-/Kleinschreibung.</summary>
    public string Name { get; set; } = "";

    /// <summary>Freie Beschreibung.</summary>
    public string Description { get; set; } = "";

    /// <summary>
    /// Die Definition; <see cref="DatabaseSource.Name"/> ist der Name, unter dem die Felder im Etikett heißen
    /// (<c>{Name.Feld}</c>). Passwörter stehen nie hier.
    /// </summary>
    public DatabaseSource Definition { get; set; } = new();

    /// <summary>Unbekannte Felder; bleiben beim Speichern erhalten.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; set; }
}

/// <summary>Eine gespeicherte Datenquelle mit ihrer Herkunft.</summary>
/// <param name="Source">Die Datenquelle (nicht verändern – <see cref="SavedDataSources.Save"/> nimmt eine Kopie).</param>
/// <param name="Origin">Herkunft.</param>
/// <param name="Location">Datei, aus der sie stammt.</param>
public sealed record SavedDataSourceEntry(SavedDataSource Source, SavedDataSourceOrigin Origin, string Location)
{
    /// <summary>Nur lesen (Firmenvorgabe oder Bibliothek)?</summary>
    public bool ReadOnly => Origin != SavedDataSourceOrigin.User;

    /// <summary>
    /// Gilt das Ziel als vom Benutzer bzw. Administrator festgelegt (eigene Datenquelle, Firmenvorgabe)? Dann öffnet ein
    /// Etikett, das darauf verweist, Server und Dateien auf anderen Rechnern ohne Rückfrage – ein fremdes Etikett kann das
    /// Ziel nicht ändern. Datenquellen einer Bibliothek (von jedem mit Schreibrecht änderbar) fragen wie bisher.
    /// </summary>
    public bool Trusted => Origin is SavedDataSourceOrigin.User or SavedDataSourceOrigin.Company;
}

/// <summary>Die Auflösung einer Datenbank des Etiketts.</summary>
/// <param name="Effective">Die Datenbank, wie sie geöffnet wird (mit Verweis: Art, Verbindung und Textdatei der gespeicherten).</param>
/// <param name="Entry">Die gespeicherte Datenquelle; null ohne Verweis oder wenn sie fehlt.</param>
/// <param name="Missing">Verweis, aber keine gespeicherte Datenquelle dazu – es gilt die mitgenommene Kopie.</param>
public sealed record DataSourceResolution(DatabaseSource Effective, SavedDataSourceEntry? Entry, bool Missing);

/// <summary>Eine Datei mit gespeicherten Datenquellen, die nur gelesen wird.</summary>
/// <param name="Path">Pfad der Datei.</param>
/// <param name="Origin">Herkunft (<see cref="SavedDataSourceOrigin.Company"/> oder <see cref="SavedDataSourceOrigin.Library"/>).</param>
public sealed record SharedDataSourceFile(string Path, SavedDataSourceOrigin Origin);

/// <summary>Fehler beim Speichern einer gespeicherten Datenquelle (übersetzt).</summary>
public sealed class SavedDataSourceException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// Die gespeicherten Datenquellen: eigene (Datei <see cref="FileName"/> neben den Einstellungen, änderbar), Vorgaben der
/// Firma (Einstellung bzw. Richtlinie <c>dataSources.file</c>) und die der Vorlagenbibliotheken (<see cref="FileName"/>
/// im Ordner der Bibliothek), beide nur lesend. Gleiche Namen: Firmenvorgabe vor eigener vor Bibliothek.
/// </summary>
/// <remarks>
/// <para>Datei: JSON mit <c>"plaketteDataSources": 1</c> und der Liste <c>dataSources</c> (Schema
/// <c>docs/schema/plakette-datasources-1.schema.json</c>). Passwörter stehen nie darin: Mit „im Anmeldespeicher“ liegt das
/// Passwort im geschützten Speicher des Systems, gebunden an Ziel und <c>credentialKey</c> (<see cref="DatabaseLogins"/>).</para>
/// <para>Ein Etikett verweist mit <see cref="DatabaseSource.SavedSource"/> auf eine gespeicherte Datenquelle; beim Öffnen
/// gelten dann deren Art, Verbindung und Textdatei (<see cref="Resolve"/>) – eine Änderung an der Datenquelle wirkt auf
/// alle Etiketten. Tabellen, Felder, Filter, Sortierung und Auswahl bleiben die des Etiketts. Fehlt die Datenquelle (anderer
/// Rechner), gilt die Kopie im Etikett.</para>
/// <para>Threadsicher: gelesen wird ein unveränderlicher Stand, der beim Laden und Speichern ausgetauscht wird.</para>
/// </remarks>
public sealed class SavedDataSources
{
    /// <summary>Name der Datei (eigene neben den Einstellungen, gemeinsame im Ordner einer Bibliothek).</summary>
    public const string FileName = "datenquellen.json";

    /// <summary>Kennung der Datei (Schlüssel mit der Version 1).</summary>
    public const string Marker = "plaketteDataSources";

    /// <summary>Längster Name.</summary>
    public const int MaxNameLength = 80;

    /// <summary>Größte Datei, die gelesen wird (4 MiB).</summary>
    private const long MaxFileBytes = 4L * 1024 * 1024;

    private static SavedDataSources s_current = new(null, []);
    private readonly Lock _lock = new();
    private Snapshot? _snapshot;

    /// <summary>Mit der eigenen Datei (null = nur im Speicher, z. B. Demo) und den gemeinsamen Dateien.</summary>
    public SavedDataSources(string? userFile, IReadOnlyList<SharedDataSourceFile> shared)
    {
        ArgumentNullException.ThrowIfNull(shared);
        UserFile = userFile is null ? null : Path.GetFullPath(userFile);
        Shared = shared;
    }

    /// <summary>Die gespeicherten Datenquellen des Programms (ohne <see cref="Use"/>: keine).</summary>
    public static SavedDataSources Current => Volatile.Read(ref s_current);

    /// <summary>Setzt die Datenquellen des Programms (App, Befehlszeile und MCP beim Start, Tests). Gibt die vorigen zurück.</summary>
    public static SavedDataSources Use(SavedDataSources sources)
    {
        ArgumentNullException.ThrowIfNull(sources);
        return Interlocked.Exchange(ref s_current, sources);
    }

    /// <summary>
    /// Für Einstellungen: eigene Datei neben <paramref name="settingsPath"/> (null = Standardordner), Firmenvorgabe
    /// <see cref="PlaketteSettings.DataSourcesFile"/> und <see cref="FileName"/> in jeder Vorlagenbibliothek.
    /// </summary>
    public static SavedDataSources ForSettings(string? settingsPath, PlaketteSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var folder = Path.GetDirectoryName(Path.GetFullPath(settingsPath ?? SettingsStore.DefaultPath)) ?? AppPaths.ConfigDirectory;
        return new SavedDataSources(Path.Combine(folder, FileName), SharedFiles(settings));
    }

    /// <summary>Die gemeinsamen Dateien nach den Einstellungen (Firmenvorgabe, Bibliotheken).</summary>
    public static IReadOnlyList<SharedDataSourceFile> SharedFiles(PlaketteSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var list = new List<SharedDataSourceFile>();
        if (!string.IsNullOrWhiteSpace(settings.DataSourcesFile))
            list.Add(new SharedDataSourceFile(settings.DataSourcesFile.Trim(), SavedDataSourceOrigin.Company));
        foreach (var folder in settings.LibraryFolders ?? [])
        {
            if (string.IsNullOrWhiteSpace(folder)) continue;
            list.Add(new SharedDataSourceFile(Path.Combine(folder.Trim(), FileName), SavedDataSourceOrigin.Library));
        }
        return list;
    }

    /// <summary>Die eigene Datei; null = nur im Speicher (nichts wird geschrieben).</summary>
    public string? UserFile { get; }

    /// <summary>Die gemeinsamen Dateien (nur lesen).</summary>
    public IReadOnlyList<SharedDataSourceFile> Shared { get; }

    /// <summary>
    /// Die Dateien beim Zugriff auf Änderungen prüfen (höchstens einmal je <see cref="RefreshInterval"/>; Zeitpunkt und Größe
    /// der Datei) und dann neu lesen – für den MCP-Server, der neben der App läuft und deren Änderungen sonst erst nach einem
    /// Neustart sähe. Die App selbst liest nach dem eigenen Speichern neu (<see cref="Reload"/>).
    /// </summary>
    public bool RefreshOnChange { get; init; }

    /// <summary>Kürzester Abstand zwischen zwei Prüfungen der Dateien (<see cref="RefreshOnChange"/>).</summary>
    public static readonly TimeSpan RefreshInterval = TimeSpan.FromSeconds(1);

    /// <summary>Alle Datenquellen: Firmenvorgaben, eigene, Bibliotheken (je nach Namen sortiert).</summary>
    public IReadOnlyList<SavedDataSourceEntry> Entries => Load().Entries;

    /// <summary>Probleme beim Lesen der Dateien (übersetzt); leer = keine.</summary>
    public IReadOnlyList<string> Problems => Load().Problems;

    /// <summary>Die Datenquellen haben sich geändert (gespeichert, gelöscht, neu gelesen) – auf dem Thread des Aufrufers.</summary>
    public event Action? Changed;

    /// <summary>Liest beim nächsten Zugriff neu (z. B. nach einer Änderung an einer gemeinsamen Datei).</summary>
    public void Reload()
    {
        lock (_lock) _snapshot = null;
        Changed?.Invoke();
    }

    /// <summary>Die Datenquelle mit diesem Namen oder dieser Kennung (ohne Groß-/Kleinschreibung); null = keine.</summary>
    public SavedDataSourceEntry? Find(string? nameOrId)
    {
        if (string.IsNullOrWhiteSpace(nameOrId)) return null;
        var key = nameOrId.Trim();
        var entries = Entries;
        return entries.FirstOrDefault(e => string.Equals(e.Source.Name, key, StringComparison.OrdinalIgnoreCase))
            ?? entries.FirstOrDefault(e => string.Equals(e.Source.Id, key, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Die Datenquelle zu einem Verweis: erst über die Kennung, sonst über den Namen; null = keine.</summary>
    public SavedDataSourceEntry? Find(DataSourceReference? reference)
    {
        if (reference is null) return null;
        var entries = Entries;
        if (!string.IsNullOrWhiteSpace(reference.Id)
            && entries.FirstOrDefault(e => string.Equals(e.Source.Id, reference.Id.Trim(), StringComparison.OrdinalIgnoreCase)) is { } byId)
            return byId;
        return string.IsNullOrWhiteSpace(reference.Name) ? null
            : entries.FirstOrDefault(e => string.Equals(e.Source.Name, reference.Name.Trim(), StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Die Datenbank, wie sie geöffnet wird: ohne Verweis unverändert; mit Verweis eine Kopie mit Art, Verbindung und
    /// Textdatei der gespeicherten Datenquelle (Name, Tabellen, Felder, Filter, Sortierung und Auswahl bleiben die des
    /// Etiketts). Fehlt die Datenquelle, gilt die Kopie im Etikett (<see cref="DataSourceResolution.Missing"/>).
    /// </summary>
    public DataSourceResolution Resolve(DatabaseSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (source.SavedSource is not { } reference) return new DataSourceResolution(source, null, false);
        if (Find(reference) is not { } entry) return new DataSourceResolution(source, null, true);
        var effective = Clone(source);
        Apply(effective, entry.Source.Definition);
        return new DataSourceResolution(effective, entry, false);
    }

    /// <summary>
    /// Bringt die mitgenommenen Kopien im Etikett auf den Stand der gespeicherten Datenquellen (Art, Verbindung, Textdatei,
    /// Kennung und Name im Verweis) – vor dem Speichern und Exportieren, damit ein weitergegebenes Etikett die aktuelle
    /// Definition (ohne Passwort) mitnimmt. true, wenn sich etwas geändert hat.
    /// </summary>
    public bool RefreshEmbedded(LabelDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        bool changed = false;
        foreach (var label in document.Labels ?? [])
        {
            foreach (var database in label?.Databases ?? [])
            {
                if (database?.SavedSource is not { } reference || Find(reference) is not { } entry) continue;
                var before = JsonSerializer.Serialize(database, LabelFile.JsonOptions);
                Apply(database, entry.Source.Definition);
                reference.Id = entry.Source.Id;
                reference.Name = entry.Source.Name;
                if (JsonSerializer.Serialize(database, LabelFile.JsonOptions) != before) changed = true;
            }
        }
        return changed;
    }

    /// <summary>
    /// Eine neue Datenbank für ein Etikett aus der gespeicherten Datenquelle: Kopie der Definition mit Verweis, unter einem
    /// freien Namen (<paramref name="taken"/>: Namen der Variablen, Funktionen und Datenbanken des Etiketts).
    /// </summary>
    public static DatabaseSource ForLabel(SavedDataSourceEntry entry, ISet<string> taken)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(taken);
        var copy = Clone(entry.Source.Definition);
        var wanted = string.IsNullOrWhiteSpace(copy.Name) ? entry.Source.Name : copy.Name;
        copy.Name = Variable.IsValidName(wanted) && !taken.Contains(wanted) ? wanted : DatabaseSchema.NameFor(wanted, taken);
        copy.SavedSource = new DataSourceReference { Id = entry.Source.Id, Name = entry.Source.Name };
        copy.NeedsReconnect = false;
        copy.ReconnectHint = null;
        return copy;
    }

    /// <summary>
    /// Speichert eine eigene Datenquelle (neu oder ersetzt die mit derselben Kennung; ohne Kennung bekommt sie eine). Die
    /// Datei wird dafür neu gelesen, damit Änderungen eines anderen Plakette nicht verloren gehen.
    /// </summary>
    /// <returns>Der gespeicherte Eintrag.</returns>
    /// <exception cref="SavedDataSourceException">Name fehlt, ist zu lang oder vergeben, Geheimnis in den Parametern, Datei nicht schreibbar.</exception>
    public SavedDataSourceEntry Save(SavedDataSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        var copy = Clone(source);
        copy.Name = (copy.Name ?? "").Trim();
        copy.Description = (copy.Description ?? "").Trim();
        if (string.IsNullOrWhiteSpace(copy.Id)) copy.Id = NewId();
        copy.Definition ??= new DatabaseSource();
        copy.Definition.SavedSource = null;
        copy.Definition.NeedsReconnect = false;
        copy.Definition.ReconnectHint = null;
        if (Check(copy, Entries) is { } problem) throw new SavedDataSourceException(problem);
        if (Find(copy.Id) is { ReadOnly: true } shared)
            throw new SavedDataSourceException(string.Format(CultureInfo.CurrentCulture, DatabaseStrings.Database_Saved_ReadOnly, shared.Source.Name));
        lock (_lock)
        {
            var list = ReadUserList();
            int at = list.FindIndex(s => string.Equals(s.Id, copy.Id, StringComparison.OrdinalIgnoreCase));
            if (at >= 0) list[at] = copy;
            else list.Add(copy);
            WriteUserList(list);
            _snapshot = null;
        }
        Changed?.Invoke();
        return Find(copy.Id) ?? new SavedDataSourceEntry(copy, SavedDataSourceOrigin.User, UserFile ?? "");
    }

    /// <summary>Löscht eine eigene Datenquelle (das Passwort im Anmeldespeicher bleibt, bis es auf der Seite Einstellungen entfernt wird).</summary>
    /// <exception cref="SavedDataSourceException">Nur lesen oder Datei nicht schreibbar.</exception>
    public void Remove(string id)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        if (Find(id) is { ReadOnly: true } shared)
            throw new SavedDataSourceException(string.Format(CultureInfo.CurrentCulture, DatabaseStrings.Database_Saved_ReadOnly, shared.Source.Name));
        lock (_lock)
        {
            var list = ReadUserList();
            if (list.RemoveAll(s => string.Equals(s.Id, id, StringComparison.OrdinalIgnoreCase)) == 0) return;
            WriteUserList(list);
            _snapshot = null;
        }
        Changed?.Invoke();
    }

    /// <summary>
    /// Was gegen das Speichern spricht (übersetzt); null = in Ordnung. Name fehlt, zu lang, Steuerzeichen, schon vergeben
    /// (auch an eine Firmenvorgabe oder Bibliothek); Name der Definition kein gültiger Name; Geheimnis in den Parametern.
    /// </summary>
    public static string? Check(SavedDataSource source, IEnumerable<SavedDataSourceEntry> others)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(others);
        var name = (source.Name ?? "").Trim();
        if (name.Length == 0) return DatabaseStrings.Database_Saved_NameMissing;
        if (name.Length > MaxNameLength) return string.Format(CultureInfo.CurrentCulture, DatabaseStrings.Database_Saved_NameTooLong, MaxNameLength);
        if (name.Any(char.IsControl)) return string.Format(CultureInfo.CurrentCulture, DatabaseStrings.Database_Saved_NameInvalid, name);
        if (others.Any(o => !string.Equals(o.Source.Id, source.Id, StringComparison.OrdinalIgnoreCase)
            && string.Equals(o.Source.Name, name, StringComparison.OrdinalIgnoreCase)))
            return string.Format(CultureInfo.CurrentCulture, DatabaseStrings.Database_Saved_NameTaken, name);
        var definition = source.Definition ?? new DatabaseSource();
        if (!string.IsNullOrEmpty(definition.Name) && !Variable.IsValidName(definition.Name))
            return string.Format(CultureInfo.CurrentCulture, Strings.Data_Variable_NameInvalid, definition.Name, Variable.MaxNameLength);
        foreach (var key in definition.Connection?.Parameters?.Keys ?? Enumerable.Empty<string>())
            if (DatabaseConnector.IsSecretName(key))
                return string.Format(CultureInfo.CurrentCulture, DatabaseStrings.Database_Error_SecretParameter, name, key);
        return null;
    }

    /// <summary>Eine neue Kennung „ds-“ mit 12 Hex-Zeichen.</summary>
    public static string NewId() => "ds-" + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(6));

    /// <summary>Der Schlüssel im Anmeldespeicher, den eine neue Datenquelle bekommt (<c>credentialKey</c>).</summary>
    public static string CredentialKeyFor(SavedDataSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        return "plakette/datenquelle/" + (string.IsNullOrWhiteSpace(source.Id) ? "neu" : source.Id.Trim().ToLowerInvariant());
    }

    /// <summary>Tiefe Kopie über das Dateiformat (alle Eigenschaften, auch unbekannte).</summary>
    public static DatabaseSource Clone(DatabaseSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        return JsonSerializer.Deserialize<DatabaseSource>(JsonSerializer.Serialize(source, LabelFile.JsonOptions), LabelFile.JsonOptions) ?? new DatabaseSource();
    }

    /// <summary>Tiefe Kopie einer gespeicherten Datenquelle.</summary>
    public static SavedDataSource Clone(SavedDataSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        return JsonSerializer.Deserialize<SavedDataSource>(JsonSerializer.Serialize(source, LabelFile.JsonOptions), LabelFile.JsonOptions) ?? new SavedDataSource();
    }

    /// <summary>Die Datei als JSON-Text (eingerückt, Zeilenende <c>\n</c>).</summary>
    public static string Serialize(IEnumerable<SavedDataSource> sources)
    {
        ArgumentNullException.ThrowIfNull(sources);
        var list = new JsonArray();
        foreach (var source in sources) list.Add(JsonSerializer.SerializeToNode(source, LabelFile.JsonOptions));
        var root = new JsonObject { [Marker] = 1, ["dataSources"] = list };
        return root.ToJsonString(new JsonSerializerOptions { WriteIndented = true, NewLine = "\n", Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }) + "\n";
    }

    /// <summary>Liest den Inhalt einer Datei; ohne Kennung bzw. mit anderer Version ein übersetzter Fehler.</summary>
    /// <exception cref="SavedDataSourceException">Kein JSON, keine Datei mit Datenquellen.</exception>
    public static List<SavedDataSource> Parse(string json, string sourceName)
    {
        ArgumentNullException.ThrowIfNull(json);
        JsonNode? node;
        try
        {
            node = JsonNode.Parse(json, new JsonNodeOptions { PropertyNameCaseInsensitive = true },
                new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        }
        catch (JsonException ex)
        {
            throw new SavedDataSourceException(string.Format(CultureInfo.CurrentCulture, DatabaseStrings.Database_Saved_FileBroken, sourceName, ex.Message), ex);
        }
        if (node is not JsonObject root || root[Marker] is not JsonValue version || !version.TryGetValue<int>(out int v) || v != 1)
            throw new SavedDataSourceException(string.Format(CultureInfo.CurrentCulture, DatabaseStrings.Database_Saved_FileVersion, sourceName, Marker));
        try
        {
            var list = root["dataSources"]?.Deserialize<List<SavedDataSource>>(LabelFile.JsonOptions) ?? [];
            return list.Where(s => s is not null).ToList();
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException or InvalidOperationException)
        {
            throw new SavedDataSourceException(string.Format(CultureInfo.CurrentCulture, DatabaseStrings.Database_Saved_FileBroken, sourceName, ex.Message), ex);
        }
    }

    // ================= Laden und Schreiben =================

    /// <summary>Art, Verbindung und Textdatei der Definition auf die Datenbank übertragen (Kopien).</summary>
    private static void Apply(DatabaseSource target, DatabaseSource definition)
    {
        var copy = Clone(definition);
        target.Kind = copy.Kind;
        target.Connection = copy.Connection ?? new DatabaseConnection();
        target.TextFile = copy.TextFile;
        target.NeedsReconnect = false;
        target.ReconnectHint = null;
    }

    private Snapshot Load()
    {
        var current = Volatile.Read(ref _snapshot);
        if (current is not null && !Stale(current)) return current;
        lock (_lock)
        {
            // Inzwischen von einem anderen Aufruf neu gelesen (oder nicht veraltet): diesen Stand nehmen
            if (_snapshot is not null && (!ReferenceEquals(_snapshot, current) || current is null)) return _snapshot;
            var stamps = RefreshOnChange ? Stamps() : [];
            var entries = new List<SavedDataSourceEntry>();
            var problems = new List<string>();
            var user = new List<SavedDataSourceEntry>();
            var company = new List<SavedDataSourceEntry>();
            var library = new List<SavedDataSourceEntry>();
            if (UserFile is not null)
            {
                try
                {
                    foreach (var source in ReadUserList()) user.Add(new SavedDataSourceEntry(source, SavedDataSourceOrigin.User, UserFile));
                }
                catch (SavedDataSourceException ex)
                {
                    problems.Add(ex.Message);
                }
            }
            else
            {
                foreach (var source in _memory) user.Add(new SavedDataSourceEntry(Clone(source), SavedDataSourceOrigin.User, ""));
            }
            foreach (var shared in Shared)
            {
                List<SavedDataSource> list;
                try
                {
                    if (!File.Exists(shared.Path)) continue;
                    list = ReadFile(shared.Path);
                }
                catch (SavedDataSourceException ex)
                {
                    problems.Add(ex.Message);
                    continue;
                }
                catch (Exception ex) when (FileProblems.IsExpected(ex) || ex is ArgumentException)
                {
                    problems.Add(string.Format(CultureInfo.CurrentCulture, DatabaseStrings.Database_Saved_FileBroken, shared.Path, FileProblems.Describe(ex)));
                    continue;
                }
                var folder = Path.GetDirectoryName(Path.GetFullPath(shared.Path));
                foreach (var source in list)
                {
                    // Relative Dateipfade gelten ab dem Ordner der gemeinsamen Datei (z. B. eine Liste neben der Bibliothek)
                    if (source.Definition?.Connection?.FilePath is { Length: > 0 } path && folder is not null && !Path.IsPathFullyQualified(path))
                        source.Definition.Connection.FilePath = DatabasePaths.Resolve(path, folder);
                    (shared.Origin == SavedDataSourceOrigin.Company ? company : library).Add(new SavedDataSourceEntry(source, shared.Origin, shared.Path));
                }
            }
            // Gleiche Namen: Firmenvorgabe vor eigener vor Bibliothek; gleiche Kennungen nur einmal
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in company.Concat(user).Concat(library))
            {
                var name = (entry.Source.Name ?? "").Trim();
                if (name.Length == 0) continue;
                entry.Source.Name = name;
                entry.Source.Definition ??= new DatabaseSource();
                if (string.IsNullOrWhiteSpace(entry.Source.Id)) entry.Source.Id = StableId(entry.Location, name);
                if (!names.Add(name) || !ids.Add(entry.Source.Id)) continue;
                entries.Add(entry);
            }
            entries.Sort((a, b) => string.Compare(a.Source.Name, b.Source.Name, StringComparison.CurrentCultureIgnoreCase));
            var snapshot = new Snapshot(entries, problems) { FileStamps = stamps, CheckedAt = Environment.TickCount64 };
            Volatile.Write(ref _snapshot, snapshot);
            return snapshot;
        }
    }

    // Ohne eigene Datei (Demo, Tests): nur im Speicher
    private readonly List<SavedDataSource> _memory = [];

    private List<SavedDataSource> ReadUserList()
    {
        if (UserFile is null) return _memory.Select(Clone).ToList();
        try
        {
            var list = File.Exists(UserFile) ? ReadFile(UserFile) : [];
            // Von Hand ohne Kennung eingetragen: dieselbe Kennung wie beim Anzeigen, damit Speichern sie ersetzt statt verdoppelt
            foreach (var source in list.Where(s => string.IsNullOrWhiteSpace(s.Id) && !string.IsNullOrWhiteSpace(s.Name)))
                source.Id = StableId(UserFile, source.Name.Trim());
            return list;
        }
        catch (Exception ex) when (FileProblems.IsExpected(ex))
        {
            throw new SavedDataSourceException(string.Format(CultureInfo.CurrentCulture, DatabaseStrings.Database_Saved_FileBroken, UserFile, FileProblems.Describe(ex)), ex);
        }
    }

    private void WriteUserList(List<SavedDataSource> list)
    {
        if (UserFile is null)
        {
            _memory.Clear();
            _memory.AddRange(list.Select(Clone));
            return;
        }
        try
        {
            // Wie die Einstellungen: unter Linux und macOS nur für den Benutzer lesbar (Server, Benutzer, Pfade)
            AtomicFile.Write(UserFile, Encoding.UTF8.GetBytes(Serialize(list)), ownerOnly: true);
        }
        catch (Exception ex) when (FileProblems.IsExpected(ex))
        {
            throw new SavedDataSourceException(string.Format(CultureInfo.CurrentCulture, DatabaseStrings.Database_Saved_SaveFailed, FileProblems.Describe(ex)), ex);
        }
    }

    private static List<SavedDataSource> ReadFile(string path)
    {
        var info = new FileInfo(path);
        if (info.Exists && info.Length > MaxFileBytes)
            throw new SavedDataSourceException(string.Format(CultureInfo.CurrentCulture, DatabaseStrings.Database_Saved_FileBroken, path,
                string.Format(CultureInfo.CurrentCulture, Strings.Core_File_TooLarge, info.Length / (1024 * 1024))));
        var bytes = AtomicFile.ReadAllBytes(path);
        var json = Encoding.UTF8.GetString(SettingsStore.SkipUtf8Bom(bytes));
        if (string.IsNullOrWhiteSpace(json)) return [];
        return Parse(json, path);
    }

    // Kennung einer Datenquelle ohne eigene (von Hand geschriebene gemeinsame Datei): aus Ort und Name, gleich bei jedem Lesen
    private static string StableId(string location, string name)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(location.ToLowerInvariant() + "\u001F" + name.ToLowerInvariant()));
        return "ds-" + Convert.ToHexStringLower(hash, 0, 6);
    }

    private sealed record Snapshot(IReadOnlyList<SavedDataSourceEntry> Entries, IReadOnlyList<string> Problems)
    {
        /// <summary>Zeitpunkt und Größe der gelesenen Dateien (nur mit <see cref="RefreshOnChange"/>).</summary>
        public IReadOnlyList<(long Ticks, long Length)> FileStamps { get; init; } = [];

        /// <summary>Wann die Dateien zuletzt geprüft wurden (<see cref="Environment.TickCount64"/>).</summary>
        public long CheckedAt;
    }

    /// <summary>Hat sich eine der Dateien seit dem Lesen von <paramref name="snapshot"/> geändert? Nur mit <see cref="RefreshOnChange"/>.</summary>
    private bool Stale(Snapshot snapshot)
    {
        if (!RefreshOnChange) return false;
        long now = Environment.TickCount64;
        if (now - Interlocked.Read(ref snapshot.CheckedAt) < (long)RefreshInterval.TotalMilliseconds) return false;
        if (!Stamps().SequenceEqual(snapshot.FileStamps)) return true;
        Interlocked.Exchange(ref snapshot.CheckedAt, now);
        return false;
    }

    /// <summary>Zeitpunkt und Größe der eigenen und der gemeinsamen Dateien (fehlt eine oder ist sie nicht lesbar: eigene Werte).</summary>
    private List<(long Ticks, long Length)> Stamps()
    {
        var list = new List<(long, long)>();
        foreach (var path in Shared.Select(f => f.Path).Prepend(UserFile))
        {
            if (path is null) continue;
            try
            {
                var info = new FileInfo(path);
                list.Add(info.Exists ? (info.LastWriteTimeUtc.Ticks, info.Length) : (0L, -1L));
            }
            catch (Exception ex) when (FileProblems.IsExpected(ex) || ex is ArgumentException)
            {
                list.Add((0L, -2L));
            }
        }
        return list;
    }
}
