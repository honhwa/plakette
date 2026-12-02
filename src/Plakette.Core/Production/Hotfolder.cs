// SPDX-License-Identifier: MIT
using System.Diagnostics;
using System.Globalization;
using System.Text;
using Plakette.Core.Data;
using Plakette.Core.Format;
using Plakette.Core.Platform;
using Plakette.Core.Resources;
using Plakette.Core.Settings;

namespace Plakette.Core.Production;

/// <summary>Stand eines Hotfolders (Trigger-Details, UI-939).</summary>
/// <param name="Name">Name des Hotfolders.</param>
/// <param name="Folder">Überwachter Ordner.</param>
/// <param name="Running">Läuft.</param>
/// <param name="Processed">Erledigte Dateien seit dem Start.</param>
/// <param name="Failed">Gescheiterte Dateien seit dem Start.</param>
/// <param name="LastFile">Zuletzt verarbeitete Datei.</param>
/// <param name="LastTime">Wann.</param>
/// <param name="LastMessage">Ergebnis der letzten Datei bzw. Grund, warum der Ordner nicht überwacht wird.</param>
/// <param name="LastSuccess">Die letzte Datei war erfolgreich.</param>
public sealed record HotfolderStatus(string Name, string Folder, bool Running, int Processed, int Failed, string? LastFile,
    DateTimeOffset? LastTime, string? LastMessage, bool LastSuccess);

/// <summary>
/// Ein überwachter Ordner (Hotfolder, Kapitel 14 IC-569, IC-637, IC-674, IC-685): Auftragsdateien (CSV, JSON, XML, Befehle)
/// werden gedruckt, sobald sie fertig geschrieben sind. Erledigte Dateien kommen in den Ordner „Erledigt“ (oder werden
/// gelöscht), gescheiterte mit einer Datei <c>…fehler.txt</c> in den Ordner „Fehler“.
/// </summary>
/// <remarks>
/// Der Ordner wird in festen Abständen gelesen (zuverlässig auch auf Netzlaufwerken); eine Datei gilt als fertig, wenn
/// Größe und Zeitstempel zwischen zwei Blicken gleich bleiben. Zum Verarbeiten wird sie in den Unterordner
/// <c>.in-arbeit</c> verschoben – so verarbeiten zwei Plakette nie dieselbe Datei. Vorlagen (<c>.plakette</c>) und
/// Dateien, die mit „.“ oder „~“ beginnen, werden übergangen.
/// </remarks>
public sealed class Hotfolder : IAsyncDisposable
{
    private readonly Func<PlaketteSettings> _settings;
    private readonly IClock _clock;
    private readonly Func<IPlatform> _platform;
    private readonly Dictionary<string, (long Size, DateTime Time)> _seen = new(SettingsStore.PathComparer);
    private readonly object _gate = new();
    private CancellationTokenSource? _stop;
    private Task? _loop;
    private HotfolderStatus _status;
    private bool _recovered;

    /// <summary>Unterordner für Dateien in Arbeit.</summary>
    public const string WorkFolderName = ".in-arbeit";

    /// <summary>Mit Definition, geltenden Einstellungen (Drucker, abgeschaltete Funktionen), Uhr und Plattform.</summary>
    public Hotfolder(HotfolderDefinition definition, Func<PlaketteSettings> settings, IClock clock, Func<IPlatform> platform)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(platform);
        Definition = HotfolderDefinition.Normalize(definition);
        _settings = settings;
        _clock = clock;
        _platform = platform;
        _status = new HotfolderStatus(Name, Definition.Folder, false, 0, 0, null, null, null, true);
    }

    /// <summary>Die Definition.</summary>
    public HotfolderDefinition Definition { get; }

    /// <summary>Name des Auslösers: der eingestellte Name, sonst der Name des Ordners.</summary>
    public string Name => Definition.Name.Length > 0 ? Definition.Name : Path.GetFileName(Definition.Folder.TrimEnd('/', '\\'));

    /// <summary>Der aktuelle Stand.</summary>
    public HotfolderStatus Status
    {
        get { lock (_gate) return _status; }
    }

    /// <summary>Der Stand hat sich geändert (aus einem Hintergrund-Thread).</summary>
    public event Action<HotfolderStatus>? StatusChanged;

    /// <summary>Beginnt die Überwachung (ohne Wirkung, wenn sie schon läuft oder der Ordner fehlt – der Grund steht dann im Stand).</summary>
    public void Start()
    {
        lock (_gate)
        {
            if (_loop is not null) return;
            if (Definition.Folder.Length == 0 || !Directory.Exists(Definition.ResolvedFolder))
            {
                _status = _status with { Running = false, LastMessage = string.Format(CultureInfo.CurrentCulture, ProductionStrings.Production_Hotfolder_FolderMissing, Definition.Folder), LastSuccess = false };
            }
            else if (SettingsStore.PathComparer.Equals(Definition.ResolvedErrorFolder, Definition.ResolvedFolder)
                || (Definition.DoneAction == HotfolderDoneAction.Move && SettingsStore.PathComparer.Equals(Definition.ResolvedDoneFolder, Definition.ResolvedFolder)))
            {
                // Abgelegte Dateien kämen sonst sofort wieder an die Reihe
                _status = _status with { Running = false, LastMessage = ProductionStrings.Production_Hotfolder_SameFolder, LastSuccess = false };
            }
            else
            {
                _stop = new CancellationTokenSource();
                var token = _stop.Token;
                _loop = Task.Run(() => LoopAsync(token), CancellationToken.None);
                _status = _status with { Running = true };
            }
        }
        Notify();
        if (Status.Running)
            ProductionMonitor.Current?.RecordAutomation(ProductionSource.Hotfolder, Name,
                string.Format(CultureInfo.CurrentCulture, ProductionStrings.Production_Hotfolder_Started, Definition.ResolvedFolder), true);
    }

    /// <summary>Beendet die Überwachung und wartet auf die laufende Datei.</summary>
    public async Task StopAsync()
    {
        Task? loop;
        lock (_gate)
        {
            loop = _loop;
            _stop?.Cancel();
            _loop = null;
        }
        if (loop is null) return;
        try { await loop.ConfigureAwait(false); }
        catch (OperationCanceledException) { }
        lock (_gate) _status = _status with { Running = false };
        _stop?.Dispose();
        _stop = null;
        Notify();
        ProductionMonitor.Current?.RecordAutomation(ProductionSource.Hotfolder, Name, ProductionStrings.Production_Hotfolder_Stopped, true);
    }

    /// <inheritdoc/>
    public async ValueTask DisposeAsync() => await StopAsync().ConfigureAwait(false);

    private async Task LoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await ProcessPendingAsync(waitUntilStable: true, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // Der Ordner bleibt überwacht; der Grund steht im Stand und im Trace
                Trace.TraceWarning($"Plakette: Hotfolder „{Name}“: {ex.GetType().Name} {ex.Message}");
                lock (_gate) _status = _status with { LastMessage = ex.Message, LastSuccess = false };
                Notify();
            }
            await Task.Delay(TimeSpan.FromSeconds(Definition.PollSeconds), ct).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Verarbeitet die fertigen Dateien im Ordner einmal (der Takt der Überwachung; Tests und <c>watch --einmal</c> rufen es
    /// direkt). Mit <paramref name="waitUntilStable"/> gilt eine Datei erst als fertig, wenn sie seit dem letzten Aufruf
    /// gleich geblieben ist.
    /// </summary>
    /// <returns>Zahl der verarbeiteten Dateien.</returns>
    /// <exception cref="OperationCanceledException"><paramref name="ct"/> wurde abgebrochen.</exception>
    public async Task<int> ProcessPendingAsync(bool waitUntilStable, CancellationToken ct)
    {
        string folder = Definition.ResolvedFolder;
        if (!Directory.Exists(folder)) return 0;
        if (!_recovered)
        {
            _recovered = true;
            RecoverOrphans();
        }
        string pattern = Definition.Pattern.Length == 0 ? "*" : Definition.Pattern;
        var files = Directory.GetFiles(folder, pattern, SearchOption.TopDirectoryOnly).Where(Candidate).Order(StringComparer.Ordinal).ToList();
        foreach (var gone in _seen.Keys.Where(k => !files.Contains(k, SettingsStore.PathComparer)).ToList()) _seen.Remove(gone);
        int done = 0;
        foreach (var file in files)
        {
            ct.ThrowIfCancellationRequested();
            FileInfo info;
            try { info = new FileInfo(file); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { continue; }
            if (!info.Exists) continue;
            var stamp = (info.Length, info.LastWriteTimeUtc);
            if (waitUntilStable && (!_seen.TryGetValue(file, out var last) || last != stamp))
            {
                _seen[file] = stamp;
                continue;
            }
            _seen.Remove(file);
            if (await ProcessFileAsync(file, ct).ConfigureAwait(false)) done++;
        }
        return done;
    }

    private static bool Candidate(string path)
    {
        string name = Path.GetFileName(path);
        if (name.StartsWith('.') || name.StartsWith('~')) return false;
        if (LabelFile.IsLabelPath(path)) return false;
        return !name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase) && !name.EndsWith(".part", StringComparison.OrdinalIgnoreCase)
            && !name.EndsWith(ErrorSuffix, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// SEC-035: Dateien, die nach einem Absturz oder Stopp mitten im Auftrag in <see cref="WorkFolderName"/> liegen
    /// geblieben sind, kommen mit einer Fehlerdatei in den Ordner „Fehler“ (nie still verloren; nicht erneut gedruckt, weil
    /// ein Teil schon gedruckt sein kann). Dateien, die ein anderer Prozess gerade bearbeitet (offen), bleiben.
    /// </summary>
    /// <returns>Zahl der abgelegten Dateien.</returns>
    public int RecoverOrphans()
    {
        string work = Path.Combine(Definition.ResolvedFolder, WorkFolderName);
        if (!Directory.Exists(work)) return 0;
        int count = 0;
        foreach (var file in Directory.GetFiles(work))
        {
            try
            {
                // In Arbeit bei einem anderen Prozess: der hält die Datei offen
                using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None)) { }
                string name = Path.GetFileName(file);
                string message = string.Format(CultureInfo.CurrentCulture, ProductionStrings.Production_Hotfolder_Orphaned, name);
                Fail(file, name, [message]);
                count++;
                lock (_gate) _status = _status with { Failed = _status.Failed + 1, LastFile = name, LastTime = _clock.Now, LastMessage = message, LastSuccess = false };
                Notify();
                ProductionMonitor.Current?.RecordAutomation(ProductionSource.Hotfolder, Name, message, false, file);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Trace.TraceWarning($"Plakette: Hotfolder „{Name}“: liegen gebliebene Datei nicht abgelegt: {ex.GetType().Name}");
            }
        }
        return count;
    }

    /// <summary>Endung der Fehlerdatei neben einer gescheiterten Auftragsdatei.</summary>
    public const string ErrorSuffix = ".fehler.txt";

    /// <summary>Eine Datei: übernehmen, lesen, drucken, ablegen. false = noch gesperrt (nächster Takt).</summary>
    private async Task<bool> ProcessFileAsync(string file, CancellationToken ct)
    {
        string name = Path.GetFileName(file);
        string work = Path.Combine(Definition.ResolvedFolder, WorkFolderName, name);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(work)!);
            if (File.Exists(work)) File.Delete(work);
            File.Move(file, work);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Wird noch geschrieben oder hat ein anderer übernommen
            return false;
        }

        var messages = new List<string>();
        bool success;
        int labels = 0, jobs = 0;
        // Offen halten, solange der Auftrag läuft: so erkennt ein anderer Prozess, dass die Datei nicht liegen geblieben ist
        FileStream? busy = null;
        try
        {
            busy = new FileStream(work, FileMode.Open, FileAccess.Read, FileShare.Read);
            var bytes = await ReadAsync(work, ct).ConfigureAwait(false);
            var parsed = CommandFiles.Parse(CommandFiles.Decode(bytes), name, Definition.Format, Definition, ct);
            jobs = parsed.Count;
            var runner = new JobRunner(new JobRunnerOptions
            {
                TemplateFolder = Definition.ResolvedTemplateFolder,
                DefaultTemplate = Definition.DefaultTemplate.Length == 0 ? null : Definition.DefaultTemplate,
                ForceTemplate = Definition.ForceTemplate && Definition.DefaultTemplate.Length > 0,
                DefaultPrinter = Definition.Printer.Length == 0 ? null : Definition.Printer,
                Settings = _settings(),
                OutputFolder = Definition.ResolvedDoneFolder,
                Preview = Definition.Preview,
                Source = ProductionSource.Hotfolder,
                Trigger = Name,
                DataFile = file,
                Clock = _clock,
                Platform = _platform,
                // SEC-011: ein begonnenes Senden läuft auch beim Stopp zu Ende
                SendToCompletion = true,
            });
            Directory.CreateDirectory(Definition.ResolvedDoneFolder);
            var outcomes = await runner.RunAsync(parsed, ct).ConfigureAwait(false);
            success = outcomes.All(o => o.Success);
            labels = outcomes.Where(o => o.Success).Sum(o => o.Labels);
            foreach (var outcome in outcomes)
                messages.Add(outcome.Success
                    ? string.Format(CultureInfo.CurrentCulture, ProductionStrings.Production_Hotfolder_JobDone, outcome.Job.Location, outcome.Message)
                    : outcome.Message);
            if (parsed.Count == 0)
            {
                success = false;
                messages.Add(ProductionStrings.Production_Hotfolder_NoJobs);
            }
        }
        catch (CommandFileException ex)
        {
            success = false;
            messages.Add(ex.Message);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            success = false;
            messages.Add(ex.Message);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Stopp mitten im Auftrag: Die Datei bleibt in Arbeit und wird beim nächsten Start als liegen geblieben gemeldet
            busy?.Dispose();
            throw;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // SEC-035: jeder andere Fehler legt die Datei als gescheitert ab, statt sie still in Arbeit liegen zu lassen
            Trace.TraceWarning($"Plakette: Hotfolder „{Name}“: {ex.GetType().Name} {ex.Message}");
            success = false;
            messages.Add(string.Format(CultureInfo.CurrentCulture, ProductionStrings.Production_Hotfolder_Unexpected, ex.GetType().Name, ex.Message));
        }
        finally
        {
            busy?.Dispose();
        }

        string summary = success
            ? string.Format(CultureInfo.CurrentCulture, ProductionStrings.Production_Hotfolder_FileDone, name, jobs, labels)
            : string.Format(CultureInfo.CurrentCulture, ProductionStrings.Production_Hotfolder_FileFailed, name, messages.FirstOrDefault(m => m.Length > 0) ?? "");
        try
        {
            if (success) Finish(work, name);
            else Fail(work, name, messages);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Trace.TraceWarning($"Plakette: Hotfolder „{Name}“: Datei {name} nicht abgelegt: {ex.Message}");
            summary += " " + ex.Message;
        }
        lock (_gate)
        {
            _status = _status with
            {
                Processed = _status.Processed + (success ? 1 : 0),
                Failed = _status.Failed + (success ? 0 : 1),
                LastFile = name,
                LastTime = _clock.Now,
                LastMessage = summary,
                LastSuccess = success,
            };
        }
        Notify();
        ProductionMonitor.Current?.RecordAutomation(ProductionSource.Hotfolder, Name, summary, success, file);
        return true;
    }

    private static async Task<byte[]> ReadAsync(string path, CancellationToken ct)
    {
        var info = new FileInfo(path);
        if (info.Length > CommandFiles.MaxBytes)
            throw new CommandFileException(string.Format(CultureInfo.CurrentCulture, ProductionStrings.Production_Command_TooLarge, CommandFiles.MaxBytes / (1024 * 1024)));
        return await File.ReadAllBytesAsync(path, ct).ConfigureAwait(false);
    }

    private void Finish(string work, string name)
    {
        if (Definition.DoneAction == HotfolderDoneAction.Delete)
        {
            File.Delete(work);
            return;
        }
        string target = Unique(Path.Combine(Definition.ResolvedDoneFolder, name));
        Directory.CreateDirectory(Definition.ResolvedDoneFolder);
        File.Move(work, target);
    }

    private void Fail(string work, string name, IReadOnlyList<string> messages)
    {
        Directory.CreateDirectory(Definition.ResolvedErrorFolder);
        string target = Unique(Path.Combine(Definition.ResolvedErrorFolder, name));
        File.Move(work, target);
        var text = new StringBuilder();
        text.AppendLine(string.Format(CultureInfo.CurrentCulture, ProductionStrings.Production_Hotfolder_ErrorHeader, name, _clock.Now.ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture)));
        foreach (var message in messages.Where(m => m.Length > 0)) text.AppendLine(message);
        File.WriteAllText(target + ErrorSuffix, text.ToString(), new UTF8Encoding(false));
    }

    /// <summary>Ein freier Dateiname: gibt es die Datei schon, kommt ein Zeitstempel davor.</summary>
    private string Unique(string path)
    {
        if (!File.Exists(path)) return path;
        string folder = Path.GetDirectoryName(path)!;
        string stamp = _clock.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        for (int i = 1; ; i++)
        {
            string candidate = Path.Combine(folder, stamp + (i > 1 ? "-" + i.ToString(CultureInfo.InvariantCulture) : "") + "-" + Path.GetFileName(path));
            if (!File.Exists(candidate)) return candidate;
        }
    }

    private void Notify()
    {
        try { StatusChanged?.Invoke(Status); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { Trace.TraceWarning($"Plakette: Beobachter des Hotfolders gescheitert: {ex.Message}"); }
    }
}
