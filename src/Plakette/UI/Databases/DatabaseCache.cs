// SPDX-License-Identifier: MIT
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Avalonia.Threading;
using Plakette.Core.Data;
using Plakette.Core.Data.Databases;
using Plakette.Core.Format;
using Plakette.Core.Model;

namespace Plakette.UI.Databases;

/// <summary>
/// Die geladenen Datenbanken des offenen Etiketts für Designer, Datensatz-Browser und Seite Drucken: lädt im
/// Hintergrund (Threadpool), einmal je Stand der Datenbanken und der Werte in Filtern und Parametern, und meldet
/// <see cref="Changed"/> auf dem UI-Thread. Bestätigte Ziele auf anderen Rechnern gelten bis zum Ende des Programms.
/// </summary>
internal sealed class DatabaseCache
{
    private const int MaxEntries = 4;

    private readonly AppState _state;
    private readonly Dictionary<string, Entry> _entries = new(StringComparer.Ordinal);
    private readonly HashSet<string> _confirmed = new(StringComparer.OrdinalIgnoreCase);
    private int _generation;

    public DatabaseCache(AppState state) => _state = state;

    /// <summary>Neue Daten sind da (oder ein Laden ist fertig), auf dem UI-Thread.</summary>
    public event Action? Changed;

    /// <summary>Datenbanken im Designer öffnen (Laufzeitschalter); aus = Platzhalter statt Daten.</summary>
    public bool OpenInDesigner { get; set; } = true;

    /// <summary>Datensatz, den der Designer zeigt (Index je Datenbank in den gefilterten Datensätzen).</summary>
    public Dictionary<string, int> PreviewRecords { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Zeigt im Designer den Datensatz <paramref name="index"/> der Datenbank (null = wieder den ersten).</summary>
    public void SetPreviewRecord(string database, int? index)
    {
        if (index is { } i) PreviewRecords[database] = i;
        else PreviewRecords.Remove(database);
        Changed?.Invoke();
    }

    /// <summary>Synchron laden statt auf dem Threadpool (Oberflächentests).</summary>
    internal bool Synchronous { get; set; }

    /// <summary>Läuft gerade ein Laden?</summary>
    public bool IsLoading => _entries.Values.Any(e => e.Data is null);

    /// <summary>Der Rahmen zum Öffnen: Ordner des Etiketts, Anmeldungen, bestätigte Ziele.</summary>
    public DatabaseContext Context() => new()
    {
        LabelFolder = _state.DocumentPath is { } path ? Path.GetDirectoryName(path) : null,
        Logins = DatabaseLogins.Current,
        ConfirmedTargets = new HashSet<string>(_confirmed, StringComparer.OrdinalIgnoreCase),
        AllowUnencrypted = _state.Settings.AllowUnencryptedDatabases,
        DataSources = _state.DataSources,
    };

    /// <summary>Ein Ziel auf einem anderen Rechner ist bestätigt; danach wird neu geladen.</summary>
    public void Confirm(string target)
    {
        _confirmed.Add(target);
        Reload();
    }

    /// <summary>Ist das Ziel bestätigt?</summary>
    public bool IsConfirmed(string target) => _confirmed.Contains(target);

    /// <summary>Alles neu laden (Aktualisieren, neue Anmeldung, Datei geändert).</summary>
    public void Reload()
    {
        _entries.Clear();
        _generation++;
        Changed?.Invoke();
    }

    /// <summary>
    /// Die geladenen Daten für dieses Etikett und diese Werte der Variablen; null, solange sie laden (dann kommt
    /// <see cref="Changed"/>). Ohne Datenbanken <see cref="DatabaseData.Empty"/>.
    /// </summary>
    public DatabaseData? Data(LabelDocument document, IReadOnlyDictionary<string, string> values)
    {
        if (!DatabaseJob.HasDatabases(document)) return DatabaseData.Empty;
        var key = (Context().LabelFolder ?? "") + "" + Signature(document, values);
        if (_entries.TryGetValue(key, out var entry)) return entry.Data;
        if (_entries.Count >= MaxEntries) _entries.Remove(_entries.Keys.First());

        // Eine Kopie des Etiketts: der Designer darf weiterarbeiten, während geladen wird
        LabelDocument snapshot;
        try { snapshot = LabelFile.DeserializeExact(LabelFile.Serialize(document)); }
        catch (Exception ex) when (ex is LabelFileException or JsonException or NotSupportedException or ArgumentException)
        {
            Trace.TraceWarning($"Plakette: Etikett für die Datenbanken nicht kopierbar: {ex.Message}");
            return DatabaseData.Empty;
        }
        var context = Context();
        var copy = new Dictionary<string, string>(values, StringComparer.OrdinalIgnoreCase);
        entry = new Entry();
        _entries[key] = entry;
        if (Synchronous)
        {
            entry.Data = DatabaseData.Load(snapshot, context, copy, CancellationToken.None);
            return entry.Data;
        }
        int generation = _generation;
        _ = Task.Run(() => DatabaseData.Load(snapshot, context, copy, CancellationToken.None)).ContinueWith(task =>
        {
            Dispatcher.UIThread.Post(() =>
            {
                if (generation != _generation || !_entries.TryGetValue(key, out var current) || !ReferenceEquals(current, entry)) return;
                if (task.IsFaulted) Trace.TraceError($"Plakette: Datenbanken nicht geladen: {task.Exception}");
                entry.Data = task.IsCompletedSuccessfully ? task.Result : DatabaseData.Empty;
                Changed?.Invoke();
            });
        }, TaskScheduler.Default);
        return null;
    }

    /// <summary>
    /// Der Plan für den Designer: die geladenen Daten mit dem gewählten Vorschau-Datensatz; solange nicht geladen, bei
    /// einem Fehler oder mit ausgeschaltetem Laufzeitschalter Platzhalter. Null ohne Datenbanken.
    /// </summary>
    public DatabaseJob? DesignerJob(LabelDocument document, IClock clock)
    {
        if (!DatabaseJob.HasDatabases(document)) return null;
        if (!OpenInDesigner) return DatabaseJob.Placeholders(document);
        var values = DatabaseJob.VariableValues(document, new Dictionary<string, string>(), new Dictionary<string, long>(), clock);
        if (Data(document, values) is not { } data) return DatabaseJob.Placeholders(document);
        var selections = PreviewRecords.ToDictionary(p => p.Key, p => new DatabaseSelection { Rows = [p.Value] }, StringComparer.OrdinalIgnoreCase);
        var job = DatabaseJob.Build(document, data, values, selections);
        if (job.Errors.Count > 0 && selections.Count > 0) job = DatabaseJob.Build(document, data, values, null);
        return job.Errors.Count > 0 ? DatabaseJob.Placeholders(document) : job;
    }

    /// <summary>Stand der Datenbanken (JSON) und der Werte, die in Filtern, Parametern und Kopien vorkommen.</summary>
    private static string Signature(LabelDocument document, IReadOnlyDictionary<string, string> values)
    {
        var label = document.PrimaryLabel;
        var probe = new LabelDocument();
        probe.PrimaryLabel.Databases = label.Databases;
        probe.PrimaryLabel.DatabaseLinks = label.DatabaseLinks;
        var sb = new StringBuilder(LabelFile.Serialize(probe));
        // Nur Werte, die das Laden beeinflussen (Filterwerte, Parameter) – eine laufende Uhr lädt sonst jede Minute neu
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var source in label.Databases ?? [])
        {
            if (source is null) continue;
            foreach (var parameter in source.QueryParameters ?? []) used.UnionWith(Template.Parse(parameter?.Value).ReferencedNames);
            var groups = new Stack<FilterGroup>();
            if (source.Filter is not null) groups.Push(source.Filter);
            while (groups.Count > 0)
            {
                var group = groups.Pop();
                foreach (var condition in group.Conditions ?? []) used.UnionWith(Template.Parse(condition?.Value).ReferencedNames);
                foreach (var child in group.Groups ?? []) if (child is not null) groups.Push(child);
            }
        }
        foreach (var (name, value) in values.Where(v => used.Contains(v.Key)).OrderBy(v => v.Key, StringComparer.OrdinalIgnoreCase))
            sb.Append('\u001F').Append(name).Append('=').Append(value);
        return sb.ToString();
    }

    private sealed class Entry
    {
        public DatabaseData? Data { get; set; }
    }
}
