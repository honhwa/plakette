// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Diagnostics;
using Avalonia.Threading;
using Plakette.Core.Format;
using Plakette.Core.Resources;

namespace Plakette;

/// <summary>
/// Wiederherstellung nach einem Absturz (IC-387): Reiter mit ungespeicherten Änderungen werden alle
/// <see cref="RecoveryInterval"/> in einen Ordner neben den Einstellungen geschrieben. Endet Plakette ordentlich (Fenster
/// geschlossen nach der Rückfrage), wird der Ordner geleert; sonst öffnet der nächste Start die Etiketten wieder in Reitern.
/// </summary>
internal sealed partial class AppState
{
    private DispatcherTimer? _recoveryTimer;

    /// <summary>Wie oft gesichert wird.</summary>
    public static readonly TimeSpan RecoveryInterval = TimeSpan.FromSeconds(30);

    /// <summary>Ordner der Wiederherstellungsdateien; null = keine Wiederherstellung (Demo, Screenshots, Tests).</summary>
    public string? RecoveryFolder { get; private set; }

    /// <summary>
    /// Schaltet die Wiederherstellung ein (Ordner „Wiederherstellung“ neben <c>einstellungen.json</c>): öffnet zuerst, was
    /// ein abgebrochener Lauf hinterlassen hat, dann sichert ein Zeitgeber die ungespeicherten Reiter.
    /// </summary>
    public void EnableRecovery()
    {
        if (_settingsFile is null || Path.GetDirectoryName(_settingsFile.FilePath) is not { } folder) return;
        EnableRecovery(Path.Combine(folder, "Wiederherstellung"), startTimer: true);
    }

    /// <summary>Wie <see cref="EnableRecovery()"/> mit eigenem Ordner (Tests ohne Zeitgeber).</summary>
    internal void EnableRecovery(string folder, bool startTimer)
    {
        RecoveryFolder = folder;
        int restored = RestoreRecovery();
        if (restored > 0)
        {
            var message = string.Format(CultureInfo.CurrentCulture, CanvasStrings.Canvas_Recovery_Restored, restored);
            StartupProblem = StartupProblem is null ? message : StartupProblem + " " + message;
        }
        if (!startTimer) return;
        _recoveryTimer = new DispatcherTimer { Interval = RecoveryInterval };
        _recoveryTimer.Tick += (_, _) => SaveRecovery();
        _recoveryTimer.Start();
    }

    private string RecoveryPath(DocumentTab tab) => Path.Combine(RecoveryFolder!, "reiter-" + tab.RecoveryKey + LabelFile.Extension);

    /// <summary>Sichert jeden Reiter mit ungespeicherten Änderungen, löscht die Sicherung der übrigen; liefert die Zahl der Sicherungen.</summary>
    public int SaveRecovery()
    {
        if (RecoveryFolder is null) return 0;
        int saved = 0;
        try
        {
            Directory.CreateDirectory(RecoveryFolder);
            foreach (var tab in Tabs)
            {
                var path = RecoveryPath(tab);
                if (!TabDirty(tab))
                {
                    if (File.Exists(path)) File.Delete(path);
                    continue;
                }
                LabelFile.Save(ReferenceEquals(tab, ActiveTab) ? Document : tab.Document, path);
                saved++;
            }
            // Sicherungen geschlossener Reiter
            var keep = Tabs.Select(RecoveryPath).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var file in Directory.EnumerateFiles(RecoveryFolder, "reiter-*" + LabelFile.Extension))
                if (!keep.Contains(file)) File.Delete(file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or LabelFileException)
        {
            // Die Sicherung darf die Arbeit nie stören; der nächste Takt versucht es wieder
            Trace.TraceWarning($"Plakette: Wiederherstellung nicht gesichert: {ex.GetType().Name}");
        }
        return saved;
    }

    /// <summary>Öffnet die Sicherungen eines abgebrochenen Laufs in neuen Reitern (ungespeichert) und löscht sie; liefert ihre Zahl.</summary>
    internal int RestoreRecovery()
    {
        if (RecoveryFolder is null || !Directory.Exists(RecoveryFolder)) return 0;
        int restored = 0;
        foreach (var file in Directory.EnumerateFiles(RecoveryFolder, "reiter-*" + LabelFile.Extension).OrderBy(f => File.GetLastWriteTimeUtc(f)).ToList())
        {
            try
            {
                var document = LabelFile.Load(file);
                // Ein unberührter, leerer erster Reiter wird ersetzt, sonst kommt ein neuer dazu
                if (restored > 0 || IsDirty || DocumentPath is not null || Document.Items.Count > 0) NewTab();
                ReplaceDocument(document, edited: true);
                File.Delete(file);
                restored++;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or LabelFileException)
            {
                Trace.TraceWarning($"Plakette: Wiederherstellung nicht lesbar: {ex.GetType().Name}");
            }
        }
        return restored;
    }

    /// <summary>Ordentliches Ende: alle Sicherungen löschen (nach der Rückfrage zu ungespeicherten Änderungen).</summary>
    public void ClearRecovery()
    {
        _recoveryTimer?.Stop();
        if (RecoveryFolder is null || !Directory.Exists(RecoveryFolder)) return;
        try
        {
            foreach (var file in Directory.EnumerateFiles(RecoveryFolder, "reiter-*" + LabelFile.Extension)) File.Delete(file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Trace.TraceWarning($"Plakette: Wiederherstellung nicht gelöscht: {ex.GetType().Name}");
        }
    }
}
