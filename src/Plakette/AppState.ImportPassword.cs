// SPDX-License-Identifier: MIT
using System.Diagnostics;
using System.Globalization;
using Plakette.Core.Extensibility;
using Plakette.Core.Resources;
using Plakette.Core.Settings.Secrets;
using Plakette.Import.NiceLabel.Mapping;

namespace Plakette;

/// <summary>Frage nach einem Passwort beim Import (Datei aus ZebraDesigner 3/NiceLabel bzw. geschütztes <c>.lbl</c>).</summary>
/// <param name="FileName">Name der Datei (ohne Ordner).</param>
/// <param name="ImporterId">Kennung des Importers, dessen geheimer Wert fehlt.</param>
/// <param name="SecretKey">Schlüssel des geheimen Werts (z. B. das Passwort des Containers).</param>
/// <param name="Wrong">Das eben in diesem Dialog eingegebene Passwort passte nicht (Fehlerhinweis im Dialog).</param>
/// <param name="RememberByDefault">„Passwort merken“ vorgewählt (nur beim Containerpasswort und nur bei einer Ablage mit Schutz des Systems).</param>
/// <param name="StorageWarning">Hinweis, wenn die Ablage schwächer geschützt ist als ein Schlüsselbund des Systems; sonst null.</param>
internal sealed record ImportPasswordRequest(string FileName, string ImporterId, string SecretKey, bool Wrong,
    bool RememberByDefault = true, string? StorageWarning = null);

/// <summary>Wofür die Passwortabfrage läuft (bestimmt den Hinweis nach „Abbrechen“).</summary>
internal enum ImportPasswordPurpose
{
    /// <summary>Etikett öffnen bzw. importieren.</summary>
    Open,
    /// <summary>Stapel-Umwandlung: kein Hinweis, das Fenster der Umwandlung sagt selbst, dass abgebrochen wurde.</summary>
    Convert,
    /// <summary>Datenquellen aus der Datei übernehmen.</summary>
    DataSource,
}

/// <summary>Antwort der Passwortabfrage.</summary>
/// <param name="Password">Das eingegebene Passwort (wird nie angezeigt, geloggt oder in Meldungen genannt).</param>
/// <param name="Remember">Im geschützten Speicher merken (sonst nur für diesen Lauf).</param>
internal sealed record ImportPasswordAnswer(string Password, bool Remember)
{
    /// <summary>Nie das Passwort selbst.</summary>
    public override string ToString() => $"ImportPasswordAnswer(Remember={Remember})";
}

/// <summary>
/// Passwortabfrage beim Import: Scheitert ein Import an einem fehlenden oder falschen Passwort
/// (<see cref="LabelImportException.Problem"/>), fragt die Oberfläche danach (<see cref="AskImportPassword"/>) und versucht es
/// erneut – bei falschem Passwort mit Fehlerhinweis, bis es passt oder abgebrochen wird. Gilt für jeden Weg, der über
/// <see cref="OpenFileAsync"/> bzw. <see cref="ImportFileAsync"/> öffnet (Startseite, Öffnen-Dialog, Ziehen, „Öffnen mit“,
/// Reiter); sie warten das Ende der Abfrage ab, damit der Aufrufer danach zum Designer wechselt bzw. den neuen Reiter behält.
/// </summary>
internal sealed partial class AppState
{
    /// <summary>Fragt nach einem Passwort; null = abgebrochen. Ohne (Tests ohne Fenster, Screenshots) wird nur gemeldet.</summary>
    public Func<ImportPasswordRequest, Task<ImportPasswordAnswer?>>? AskImportPassword { get; set; }

    /// <summary>Eingegebene, nicht gemerkte Passwörter: gelten bis zum Ende dieses Laufs, nur im Speicher.</summary>
    private readonly MemorySecretStore _sessionSecrets = new();

    /// <summary>Die zuletzt von <see cref="OpenFile"/> gestartete Passwortabfrage (abgeholt von <see cref="OpenFileAsync"/>).</summary>
    private Task<bool>? _pendingPrompt;

    /// <summary>Beim Start (<see cref="OpenOnStart"/>): eine Datei, die ein Passwort braucht, wartet auf das Hauptfenster.</summary>
    private bool _deferPasswordPrompt;

    /// <summary>Läuft gerade eine Passwortabfrage (der Dialog ist offen)?</summary>
    internal bool IsAskingImportPassword { get; private set; }

    /// <summary>
    /// Eine beim Start übergebene Datei („Öffnen mit“, Doppelklick), die ein Passwort braucht: das Hauptfenster öffnet sie
    /// mit Abfrage, sobald es da ist (<see cref="TakePendingStartImport"/>).
    /// </summary>
    internal string? PendingStartImport { get; private set; }

    /// <summary>Holt die beim Start zurückgestellte Datei ab (einmal); null, wenn keine wartet.</summary>
    internal string? TakePendingStartImport()
    {
        var path = PendingStartImport;
        PendingStartImport = null;
        return path;
    }

    /// <summary>
    /// Öffnet wie <see cref="OpenFile"/> und wartet eine dabei nötige Passwortabfrage ab: true, wenn am Ende ein Etikett
    /// geöffnet ist (auch erst nach der Eingabe des Passworts).
    /// </summary>
    public async Task<bool> OpenFileAsync(string path)
    {
        _pendingPrompt = null;
        if (OpenFile(path)) return true;
        return await TakePendingPrompt();
    }

    /// <summary>Wie <see cref="ImportFile"/>, wartet aber eine dabei nötige Passwortabfrage ab.</summary>
    public async Task<bool> ImportFileAsync(string path, IReadOnlyDictionary<string, string> settings)
    {
        _pendingPrompt = null;
        if (ImportFile(path, settings)) return true;
        return await TakePendingPrompt();
    }

    private Task<bool> TakePendingPrompt()
    {
        var prompt = _pendingPrompt ?? Task.FromResult(false);
        _pendingPrompt = null;
        return prompt;
    }

    /// <summary>Optionen mit den Passwörtern dieses Laufs vor den übergebenen bzw. gemerkten geheimen Werten.</summary>
    private ImportOptions WithImportSecrets(ImportOptions options) => new()
    {
        SourcePath = options.SourcePath,
        Settings = options.Settings,
        Secrets = new LayeredSecretSource(_sessionSecrets, options.Secrets ?? PlaketteSecrets.Current),
        Culture = options.Culture,
        MaxInputBytes = options.MaxInputBytes,
    };

    /// <summary>Scheiterte der Import an einem Passwort, nach dem sich fragen lässt?</summary>
    private static bool IsPasswordProblem(LabelImportException ex) =>
        ex.Problem != ImportProblem.None && ex.ImporterId is not null && ex.SecretKey is not null;

    /// <summary>
    /// Startet die Passwortabfrage, wenn <paramref name="ex"/> an einem Passwort scheiterte und jemand fragen kann; true =
    /// erledigt ohne Fehlermeldung (die Abfrage läuft, das Öffnen geht nach der Eingabe weiter; bzw. beim Start wartet die
    /// Datei auf das Fenster, bzw. es läuft schon eine Abfrage – dann ein Hinweis).
    /// </summary>
    private bool StartPasswordPrompt(string full, ImportOptions options, LabelImportException ex)
    {
        if (!IsPasswordProblem(ex)) return false;
        if (AskImportPassword is null)
        {
            if (!_deferPasswordPrompt) return false;
            // „Öffnen mit“ beim Start: das Fenster gibt es noch nicht – danach mit Abfrage öffnen statt Fehler zu melden
            PendingStartImport = full;
            return true;
        }
        if (IsAskingImportPassword)
        {
            // Der Dialog ist schon offen (z. B. eine zweite Datei gezogen): nicht still scheitern, sondern sagen, was zu tun ist
            Report(NoticeKind.Info, string.Format(CultureInfo.CurrentCulture, ImportPasswordStrings.ImportPassword_Busy, Path.GetFileName(full)));
            _pendingPrompt = Task.FromResult(false);
            return true;
        }
        _pendingPrompt = PromptAndRetryAsync(full, options, ex.ImporterId!, ex.SecretKey!, Document);
        return true;
    }

    /// <summary>
    /// Fragt nach dem Passwort und importiert erneut, bis es passt oder abgebrochen wird. Ein gemerktes Passwort geht in den
    /// geschützten Speicher, sonst in den Speicher dieses Laufs. Der Hinweis „falsch“ erscheint nur nach einer Eingabe in
    /// diesem Dialog, nicht schon, weil ein gemerkter Wert nicht passte. Hat sich das offene Etikett inzwischen geändert
    /// (anderer Reiter), wird wie sonst beim Verlassen gefragt. Der Hinweis nach „Abbrechen“ richtet sich nach
    /// <paramref name="purpose"/>.
    /// </summary>
    internal async Task<bool> PromptAndRetryAsync(string full, ImportOptions options, string importerId, string secretKey, Core.Model.LabelDocument? before,
        bool apply = true, ImportPasswordPurpose purpose = ImportPasswordPurpose.Open) =>
        await PromptCoreAsync(full, options, importerId, secretKey, before, apply, purpose) == PromptOutcome.Done;

    /// <summary>Ausgang einer Passwortabfrage.</summary>
    private enum PromptOutcome
    {
        /// <summary>Passwort passte, der Import gelang (bzw. wurde übernommen).</summary>
        Done,
        /// <summary>Abgebrochen bzw. kein Passwort eingegeben.</summary>
        Cancelled,
        /// <summary>Aus einem anderen Grund gescheitert (bereits gemeldet).</summary>
        Failed,
    }

    private async Task<PromptOutcome> PromptCoreAsync(string full, ImportOptions options, string importerId, string secretKey, Core.Model.LabelDocument? before,
        bool apply, ImportPasswordPurpose purpose)
    {
        var ask = AskImportPassword;
        if (ask is null) return PromptOutcome.Failed;
        var entered = new MemorySecretStore();
        bool wrong = false;
        // Die Wahl „Passwort merken“ der letzten Eingabe: nach einem falschen Passwort bleibt sie erhalten
        bool? remember = null;
        IsAskingImportPassword = true;
        try
        {
            while (true)
            {
                var answer = await ask(Request(Path.GetFileName(full), importerId, secretKey, wrong, remember));
                if (answer is null || answer.Password.Length == 0)
                {
                    var notice = purpose switch
                    {
                        ImportPasswordPurpose.Open => ImportPasswordStrings.ImportPassword_Cancelled,
                        ImportPasswordPurpose.DataSource => ImportPasswordStrings.ImportPassword_DataSourceCancelled,
                        _ => null,
                    };
                    if (notice is not null) Report(NoticeKind.Info, string.Format(CultureInfo.CurrentCulture, notice, Path.GetFileName(full)));
                    return PromptOutcome.Cancelled;
                }
                entered.Set(importerId, secretKey, answer.Password.AsSpan());
                var attempt = new ImportOptions
                {
                    SourcePath = options.SourcePath,
                    Settings = options.Settings,
                    Secrets = new LayeredSecretSource(entered, options.Secrets),
                    Culture = options.Culture,
                    MaxInputBytes = options.MaxInputBytes,
                };
                ImportResult result;
                try
                {
                    result = LabelImport.ImportFile(PlaketteModules.Current, full, attempt, CancellationToken.None);
                }
                catch (LabelImportException again) when (IsPasswordProblem(again))
                {
                    // Dasselbe Passwort falsch: noch einmal mit Hinweis
                    if (again.SecretKey == secretKey && again.ImporterId == importerId)
                    {
                        entered.Remove(importerId, secretKey);
                        wrong = true;
                        remember = answer.Remember;
                        continue;
                    }
                    // Das Passwort passte, es fehlt aber ein weiteres: das erste behalten, nach dem nächsten fragen
                    Keep(entered, importerId, secretKey, answer.Remember);
                    (importerId, secretKey, wrong, remember) = (again.ImporterId!, again.SecretKey!, false, null);
                    continue;
                }
                catch (LabelImportException other)
                {
                    Report(NoticeKind.Error, other.Message);
                    return PromptOutcome.Failed;
                }
                Keep(entered, importerId, secretKey, answer.Remember);
                if (!apply) return PromptOutcome.Done;
                if (!ReferenceEquals(Document, before) && !await ConfirmLeaveAsync()) return PromptOutcome.Failed;
                return ApplyImported(full, result) ? PromptOutcome.Done : PromptOutcome.Failed;
            }
        }
        finally
        {
            IsAskingImportPassword = false;
        }
    }

    /// <summary>
    /// Die Frage an den Dialog: „Passwort merken“ ist nur beim Containerpasswort vorgewählt (ein vom Benutzer gesetztes
    /// Etikettenpasswort wird nicht ungefragt dauerhaft abgelegt) und nur, wenn die Ablage vom System geschützt ist; ist sie
    /// nur durch Dateirechte geschützt bzw. nur im Speicher, sagt der Dialog das und es ist nicht vorgewählt. Nach einem
    /// falschen Passwort gilt die Wahl der letzten Eingabe (<paramref name="remember"/>) statt der Vorwahl.
    /// </summary>
    internal static ImportPasswordRequest Request(string fileName, string importerId, string secretKey, bool wrong, bool? remember = null)
    {
        var protection = StoreProtection(out var warning);
        bool preset = remember ?? (secretKey == NiceLabelLabelImporter.ZipPasswordKey
            && protection is { } p && p != SecretProtection.FileOnly && p != SecretProtection.MemoryOnly);
        return new ImportPasswordRequest(fileName, importerId, secretKey, wrong, preset, warning);
    }

    /// <summary>
    /// Schutz der Ablage der geheimen Werte. Ein Speicher ohne Ablage (Demo) gilt als <see cref="SecretProtection.MemoryOnly"/>
    /// mit Hinweis; null, wenn die Ablage nicht antwortet.
    /// </summary>
    private static SecretProtection? StoreProtection(out string? warning)
    {
        warning = null;
        try
        {
            var current = PlaketteSecrets.Current;
            var store = (current as Services.Options.LazySecretStore)?.Store ?? current as ProtectedSecretStore;
            if (store is null)
            {
                // Gemerkt hieße hier nur: bis zum Beenden
                warning = ImportPasswordStrings.ImportPassword_MemoryOnly;
                return SecretProtection.MemoryOnly;
            }
            warning = store.Warning;
            return store.Protection;
        }
        catch (Exception ex) when (ex is SecretStoreException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Die geheimen Werte für Importe aus der Oberfläche: Passwörter dieses Laufs vor den gemerkten.</summary>
    internal ISecretSource ImportSecrets => new LayeredSecretSource(_sessionSecrets, PlaketteSecrets.Current);

    /// <summary>Gilt für diesen Lauf ein eingegebenes, nicht gemerktes Passwort?</summary>
    internal bool HasSessionSecret(string importerId, string secretKey) => _sessionSecrets.Contains(importerId, secretKey);

    /// <summary>
    /// Vergisst ein Passwort ganz: das gemerkte im geschützten Speicher und das nur für diesen Lauf eingegebene (Einstellungen
    /// „Passwort löschen“). Wirft <see cref="SecretStoreException"/>, wenn die Ablage nicht antwortet.
    /// </summary>
    internal void ForgetImportSecret(string importerId, string secretKey)
    {
        _sessionSecrets.Remove(importerId, secretKey);
        PlaketteSecrets.Current.Remove(importerId, secretKey);
    }

    /// <summary>Ein neues Passwort in den Einstellungen: das bisher nur für diesen Lauf eingegebene gilt nicht mehr.</summary>
    internal void ForgetSessionSecret(string importerId, string secretKey) => _sessionSecrets.Remove(importerId, secretKey);

    /// <summary>Endungen der Container, die ein Passwort brauchen können.</summary>
    private static readonly string[] PasswordContainers = [".nlbl", ".nsln", ".slnz"];

    /// <summary>Höchstzahl der Dateien, an denen vor einer Stapel-Umwandlung geprüft wird, ob ein Passwort fehlt.</summary>
    internal const int BatchPasswordProbeLimit = 20;

    /// <summary>
    /// Vor einer Stapel-Umwandlung aus der Oberfläche: fehlt das Passwort der Dateien aus ZebraDesigner 3/NiceLabel im Ordner
    /// noch, einmal danach fragen. Geprüft wird der Reihe nach (höchstens <see cref="BatchPasswordProbeLimit"/> Dateien), bis
    /// eine Datei an einem Passwort scheitert (dann die Abfrage an dieser Datei) oder sich ein verschlüsselter Container mit
    /// dem bekannten Passwort lesen ließ; unverschlüsselte und aus anderem Grund scheiternde Dateien werden übergangen – das
    /// meldet die Umwandlung selbst. Ohne Abfrage (Tests ohne Fenster) oder ohne solche Dateien geschieht nichts. false = die
    /// Abfrage wurde abgebrochen (dann soll die Umwandlung nicht laufen), sonst true.
    /// </summary>
    internal async Task<bool> EnsureBatchPasswordAsync(string folder, bool recursive)
    {
        if (AskImportPassword is null || IsAskingImportPassword || !Directory.Exists(folder)) return true;
        List<string> candidates;
        try
        {
            candidates = Directory.EnumerateFiles(folder, "*", recursive ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly)
                .Where(f => PasswordContainers.Contains(Path.GetExtension(f), StringComparer.OrdinalIgnoreCase))
                .Order(StringComparer.OrdinalIgnoreCase)
                .Where(f => LabelImport.HasImporterFor(PlaketteModules.Current, f))
                .Take(BatchPasswordProbeLimit)
                .ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return true;
        }
        var options = WithImportSecrets(new ImportOptions());
        foreach (var file in candidates)
        {
            var probe = new ContainerPasswordProbe(options.Secrets!);
            var attempt = new ImportOptions
            {
                SourcePath = options.SourcePath,
                Settings = options.Settings,
                Secrets = probe,
                Culture = options.Culture,
                MaxInputBytes = options.MaxInputBytes,
            };
            try
            {
                LabelImport.ImportFile(PlaketteModules.Current, file, attempt, CancellationToken.None);
                // Ein verschlüsselter Container ließ sich mit dem bekannten Passwort lesen: nichts zu fragen
                if (probe.Supplied) return true;
                // Unverschlüsselt: sagt nichts über die übrigen Dateien – die nächste prüfen
            }
            catch (LabelImportException ex) when (IsPasswordProblem(ex))
            {
                return await PromptCoreAsync(file, options, ex.ImporterId!, ex.SecretKey!, null, apply: false, ImportPasswordPurpose.Convert)
                    != PromptOutcome.Cancelled;
            }
            catch (LabelImportException)
            {
                // Die Datei scheitert aus einem anderen Grund (z. B. beschädigt) – das meldet die Umwandlung selbst
            }
        }
        return true;
    }

    /// <summary>Reicht geheime Werte durch und merkt sich, ob dabei ein Containerpasswort geliefert wurde.</summary>
    private sealed class ContainerPasswordProbe(ISecretSource inner) : ISecretSource
    {
        /// <summary>Hat der Import ein Containerpasswort abgefragt und bekommen (der Container ist verschlüsselt)?</summary>
        internal bool Supplied { get; private set; }

        public Core.Extensibility.SecretValue? Get(string moduleId, string key)
        {
            var value = inner.Get(moduleId, key);
            if (value is not null && key == NiceLabelLabelImporter.ZipPasswordKey) Supplied = true;
            return value;
        }
    }

    /// <summary>Ein passendes Passwort merken (geschützter Speicher) oder für diesen Lauf behalten.</summary>
    private void Keep(MemorySecretStore entered, string importerId, string secretKey, bool remembered)
    {
        using var value = entered.Get(importerId, secretKey);
        if (value is null) return;
        if (remembered)
        {
            try
            {
                value.Use(span => { PlaketteSecrets.Current.Set(importerId, secretKey, span); return 0; });
                _sessionSecrets.Remove(importerId, secretKey);
                return;
            }
            catch (SecretStoreException ex)
            {
                // Die Meldung der Ablage nennt nie den Wert
                Trace.TraceWarning($"Plakette: Passwort des Imports nicht gemerkt: {ex.GetType().Name}");
                Report(NoticeKind.Warning, string.Format(CultureInfo.CurrentCulture, ImportPasswordStrings.ImportPassword_RememberFailed, ex.Message));
            }
        }
        value.Use(span => { _sessionSecrets.Set(importerId, secretKey, span); return 0; });
    }
}
