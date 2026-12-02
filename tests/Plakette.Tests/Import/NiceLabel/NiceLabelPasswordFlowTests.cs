// SPDX-License-Identifier: MIT
using System.Diagnostics;
using System.Text;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Plakette.Cli;
using Plakette.Core.Export;
using Plakette.Core.Extensibility;
using Plakette.Core.Platform;
using Plakette.Core.Resources;
using Plakette.Core.Settings;
using Plakette.Core.Settings.Secrets;
using Plakette.Import.NiceLabel.Mapping;
using Plakette.Services.Options;
using Plakette.Tests.TestSupport;
using Plakette.Tests.Ui;
using Plakette.UI;
using Plakette.UI.Import;
using Plakette.UI.Library;
using Plakette.UI.Options;
using Plakette.UI.Pages;

namespace Plakette.Tests.Import.NiceLabel;

/// <summary>
/// Weitere Wege mit dem Passwort der Dateien aus ZebraDesigner 3/NiceLabel: kein Wert in Trace, Hinweisen, Ausgaben oder
/// Dateien; Datenquellen aus einer solchen Datei; Stapel-Umwandlung aus der Oberfläche; „Passwort löschen“ nur mit Wert.
/// </summary>
[Collection(GlobalModulesCollection.Name)]
public sealed class NiceLabelPasswordFlowTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose() => _temp.Dispose();

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    /// <summary>Führt <paramref name="test"/> mit eingebautem Import und <paramref name="store"/> als Ablage aus (globaler Zustand zurückgesetzt).</summary>
    private static void With(IModuleSecretStore store, Action test)
    {
        var previousModules = PlaketteModules.Current;
        var previousSecrets = PlaketteSecrets.Current;
        PlaketteModules.Use(NiceLabelTestFiles.Catalog());
        PlaketteSecrets.Use(store);
        try
        {
            test();
        }
        finally
        {
            PlaketteModules.Use(previousModules);
            PlaketteSecrets.Use(previousSecrets);
        }
    }

    /// <summary>Schreibt alles mit, was über <see cref="Trace"/> ausgegeben wird.</summary>
    private sealed class TraceCapture : IDisposable
    {
        private readonly StringWriter _text = new();
        private readonly TextWriterTraceListener _listener;

        internal TraceCapture()
        {
            _listener = new TextWriterTraceListener(_text);
            Trace.Listeners.Add(_listener);
        }

        public override string ToString()
        {
            _listener.Flush();
            return _text.ToString();
        }

        public void Dispose()
        {
            Trace.Listeners.Remove(_listener);
            _listener.Dispose();
            _text.Dispose();
        }
    }

    /// <summary>Ablage, die beim Merken scheitert (wie ein Schlüsselbund, der nicht antwortet).</summary>
    private sealed class FailingStore : IModuleSecretStore
    {
        public SecretValue? Get(string moduleId, string key) => null;

        public void Set(string moduleId, string key, ReadOnlySpan<char> value) => throw new SecretStoreException("Ablage antwortet nicht");

        public void Remove(string moduleId, string key) { }

        public bool Contains(string moduleId, string key) => false;
    }

    /// <summary>Verschlüsselung zum Testen außerhalb von Windows: kehrt die Bytes um und hängt eine Kennung an.</summary>
    private sealed class ReversingProtector : ISecretProtector
    {
        public SecretProtection Protection => SecretProtection.WindowsDpapi;

        public byte[] Protect(byte[] plain) => [0x42, .. plain.Reverse()];

        public byte[] Unprotect(byte[] protectedData) => protectedData[1..].Reverse().ToArray();
    }

    private (int Code, string Out, string Err) Cli(IReadOnlyDictionary<string, string>? environment, params string[] args)
    {
        var settings = _temp.File("einstellungen.json");
        if (!File.Exists(settings)) SettingsStore.Save(new PlaketteSettings(), settings);
        using var output = new StringWriter();
        using var error = new StringWriter();
        var catalog = NiceLabelTestFiles.Catalog();
        var context = new CliContext(output, error)
        {
            SettingsPath = settings,
            Platform = () => new UnsupportedPlatform(),
            Modules = () => catalog,
            Environment = name => environment is not null && environment.TryGetValue(name, out var value) ? value : null,
            Secrets = () => new MemorySecretStore(),
        };
        var code = CommandLine.Run(args, context);
        return (code, output.ToString(), error.ToString());
    }

    [Fact]
    public void Passwort_erscheint_weder_im_Trace_noch_in_Hinweisen_Ausgaben_oder_Dateien()
    {
        const string wrong = "falsch-Eingabe-4711";
        var path = NiceLabelTestFiles.Container(_temp.File("alt.nlbl"));
        var secretsFile = _temp.File("geheimnisse.json");
        var settingsFile = _temp.File("einstellungen.json");
        var passwordFile = _temp.File("passwort.txt");
        File.WriteAllText(passwordFile, NiceLabelTestFiles.TestPassword + Environment.NewLine);
        var seen = new StringBuilder();
        using var trace = new TraceCapture();
        ISecretProtector protector = OperatingSystem.IsWindows() ? new DpapiProtector() : new ReversingProtector();
        var store = new ProtectedSecretStore(secretsFile, protector, null);

        // Oberfläche: abbrechen, dann falsch, dann richtig mit „merken“ (geschützte Ablage)
        With(store, () => UiSession.Run(() =>
        {
            using var state = AppState.OpenDemo(strict: false);
            state.Notice += (_, text) => seen.AppendLine(text);
            var answers = new Queue<ImportPasswordAnswer?>([null, new(wrong, true), new(NiceLabelTestFiles.TestPassword, true)]);
            state.AskImportPassword = request => { seen.AppendLine(request.ToString()); return Task.FromResult(answers.Dequeue()); };
            state.OpenFile(path);
            Dispatcher.UIThread.RunJobs();
            state.OpenFile(path);
            Dispatcher.UIThread.RunJobs();
            Assert.Empty(answers);
            Assert.Equal(NiceLabelTestFiles.LabelName, state.Document.Labels.Single().Name);
            Assert.True(NiceLabelTestFiles.HasPassword(store, NiceLabelTestFiles.TestPassword));
            SettingsStore.Save(state.Settings, settingsFile);
        }));

        // Die Ablage scheitert beim Merken: Warnung (Trace und Hinweis) ohne den Wert, das Passwort gilt für diesen Lauf
        With(new FailingStore(), () => UiSession.Run(() =>
        {
            using var state = AppState.OpenDemo(strict: false);
            var notices = new List<(NoticeKind Kind, string Text)>();
            state.Notice += (kind, text) => { notices.Add((kind, text)); seen.AppendLine(text); };
            state.AskImportPassword = _ => Task.FromResult<ImportPasswordAnswer?>(new(NiceLabelTestFiles.TestPassword, true));
            state.OpenFile(path);
            Dispatcher.UIThread.RunJobs();
            Assert.Contains(notices, n => n.Kind == NoticeKind.Warning);
            Assert.True(state.HasSessionSecret(PlaketteConversion.ImporterId, NiceLabelLabelImporter.ZipPasswordKey));
        }));
        Assert.Contains("Passwort des Imports nicht gemerkt", trace.ToString(), StringComparison.Ordinal);

        // Befehlszeile: --passwort-datei, PLAKETTE_NLBL_PASSWORD (richtig und falsch), mit und ohne --json
        var runs = new[]
        {
            Cli(null, "importieren", path, _temp.File("a.plakette"), "--passwort-datei", passwordFile),
            Cli(null, "importieren", path, _temp.File("b.plakette"), "--password-file", passwordFile, "--json"),
            Cli(new Dictionary<string, string> { [ImportPasswords.PasswordVariable] = NiceLabelTestFiles.TestPassword }, "importieren", path, _temp.File("c.plakette")),
            Cli(new Dictionary<string, string> { [ImportPasswords.PasswordFileVariable] = passwordFile }, "importieren", path, _temp.File("d.plakette"), "--json"),
            Cli(new Dictionary<string, string> { [ImportPasswords.PasswordVariable] = wrong }, "importieren", path, _temp.File("e.plakette")),
            Cli(new Dictionary<string, string> { [ImportPasswords.PasswordVariable] = wrong }, "importieren", path, _temp.File("f.plakette"), "--json"),
        };
        Assert.All(runs.Take(4), r => Assert.True(r.Code == CommandLine.ExitOk, r.Err));
        Assert.All(runs.Skip(4), r => Assert.NotEqual(CommandLine.ExitOk, r.Code));
        foreach (var (_, output, error) in runs) seen.AppendLine(output).AppendLine(error);

        var everything = seen + trace.ToString();
        foreach (var secret in new[] { NiceLabelTestFiles.TestPassword, wrong })
        {
            Assert.DoesNotContain(secret, everything, StringComparison.Ordinal);
            // Dateien im Testordner (Einstellungen, geschützte Ablage, Etiketten) – außer der Passwortdatei selbst
            var needles = new[] { Encoding.UTF8.GetBytes(secret), Encoding.Unicode.GetBytes(secret) };
            foreach (var file in Directory.EnumerateFiles(_temp.Path, "*", SearchOption.AllDirectories).Where(f => f != passwordFile))
            {
                var bytes = File.ReadAllBytes(file);
                Assert.False(needles.Any(n => bytes.AsSpan().IndexOf(n) >= 0), Path.GetFileName(file));
            }
        }
        Assert.True(File.Exists(secretsFile));
        Assert.True(File.Exists(settingsFile));
    }

    [Fact]
    public void Datenquellen_aus_einer_Datei_mit_Passwort_nutzen_das_gemerkte_und_fragen_sonst()
    {
        var path = NiceLabelTestFiles.Container(_temp.File("daten.nlbl"));
        var store = new MemorySecretStore();
        With(store, () => UiSession.Run(async () =>
        {
            using var state = AppState.OpenDemo(strict: false);
            var window = new MainWindow(state) { Width = 1400, Height = 900 };
            window.Show();
            try
            {
                window.ShowPage("designer");
                Dispatcher.UIThread.RunJobs();
                var page = (DesignerPage)window.PageFor("designer");
                var requests = new List<ImportPasswordRequest>();
                state.AskImportPassword = request => { requests.Add(request); return Task.FromResult<ImportPasswordAnswer?>(new(NiceLabelTestFiles.TestPassword, false)); };

                // Ohne Passwort: Frage wie beim Öffnen, danach gelesen
                Assert.NotNull(await page.ImportDataModelFromAsync(path, DataMergeMode.Replace));
                var request = Assert.Single(requests);
                Assert.Equal(("daten.nlbl", NiceLabelLabelImporter.ZipPasswordKey), (request.FileName, request.SecretKey));

                // Abgebrochen: nichts übernommen, Hinweis statt Fehler
                state.ForgetImportSecret(PlaketteConversion.ImporterId, NiceLabelLabelImporter.ZipPasswordKey);
                state.AskImportPassword = _ => Task.FromResult<ImportPasswordAnswer?>(null);
                Assert.Null(await page.ImportDataModelFromAsync(path, DataMergeMode.Replace));

                // Gemerktes Passwort: ohne Frage
                store.Set(PlaketteConversion.ImporterId, NiceLabelLabelImporter.ZipPasswordKey, NiceLabelTestFiles.TestPassword);
                state.AskImportPassword = _ => throw new InvalidOperationException("darf nicht fragen");
                Assert.NotNull(await page.ImportDataModelFromAsync(path, DataMergeMode.Replace));
            }
            finally
            {
                window.CloseDiscarding();
            }
        }));
    }

    [Fact]
    public void Stapel_Umwandlung_fragt_modal_ueber_ihrem_Fenster_und_laeuft_nur_einmal()
    {
        var folder = Directory.CreateDirectory(_temp.File("alt")).FullName;
        NiceLabelTestFiles.Container(Path.Combine(folder, "eins.nlbl"));
        With(new MemorySecretStore(), () => UiSession.Run(() =>
        {
            using var state = AppState.OpenDemo(strict: false);
            var window = new MainWindow(state);
            window.Show();
            try
            {
                var shown = MigrationDialog.ShowAsync(window, state);
                Dispatcher.UIThread.RunJobs();
                var migration = Assert.Single(window.OwnedWindows);
                var controls = migration.GetLogicalDescendants().ToList();
                controls.OfType<TextBox>().Single(t => Equals(t.Tag, "source")).Text = folder;
                var run = controls.OfType<Button>().Single(b => Equals(b.Tag, "run"));
                var close = controls.OfType<Button>().Single(b => Equals(b.Content, LibraryStrings.Library_Ui_Close));
                var report = controls.OfType<ListBox>().Single(l => Equals(l.Tag, "report"));

                Click(run);
                Dispatcher.UIThread.RunJobs();
                var dialog = Assert.IsType<ImportPasswordDialog>(ImportPasswordDialog.LastOpened);
                Assert.Same(migration, dialog.Owner);
                Assert.False(run.IsEnabled);
                Assert.False(close.IsEnabled);
                // Ein zweiter Klick während der Abfrage startet keinen zweiten Lauf
                Click(run);
                Dispatcher.UIThread.RunJobs();

                var notices = new List<string>();
                state.Notice += (_, text) => notices.Add(text);
                Click(dialog.CancelButton);
                Dispatcher.UIThread.RunJobs();
                // Abgebrochen: nicht umwandeln, kein Fehler je Datei und kein Hinweis „nicht geöffnet“
                Assert.Empty(report.Items);
                Assert.Equal(ImportPasswordStrings.ImportPassword_BatchCancelled, controls.OfType<TextBlock>().Single(t => Equals(t.Tag, "summary")).Text);
                Assert.Empty(notices);
                Assert.False(File.Exists(Path.Combine(folder, "eins.plakette")));
                Assert.True(run.IsEnabled);
                Assert.True(close.IsEnabled);
                Assert.Null(ImportPasswordDialog.LastOpened);

                migration.Close();
                Dispatcher.UIThread.RunJobs();
                Assert.True(shown.IsCompleted);
            }
            finally
            {
                window.CloseDiscarding();
            }
        }));
    }

    [Fact]
    public void Abfrage_ist_modal_zum_Hauptfenster_auch_wenn_nicht_modale_Fenster_offen_sind()
    {
        With(new MemorySecretStore(), () => UiSession.Run(() =>
        {
            using var state = AppState.OpenDemo(strict: false);
            var window = new MainWindow(state);
            window.Show();
            try
            {
                Task<ImportPasswordAnswer?> Ask(string file) => state.AskImportPassword!(
                    AppState.Request(file, PlaketteConversion.ImporterId, NiceLabelLabelImporter.ZipPasswordKey, wrong: false));

                // Nach einem Import bleibt der (nicht modale) Bericht offen, ebenso etwa die Hilfe
                var report = new ImportReport(PlaketteConversion.ImporterId, "eins.nlbl");
                report.Add(ImportOutcome.Missing, "test.missing");
                var reportWindow = new ImportReportWindow(report, null);
                reportWindow.Show(window);
                var other = new Window();
                other.Show(window);
                Dispatcher.UIThread.RunJobs();
                Assert.False(reportWindow.IsDialog);

                // Die Abfrage für die nächste Datei gehört dem Hauptfenster, nicht dem Bericht
                var asked = Ask("zwei.nlbl");
                Dispatcher.UIThread.RunJobs();
                var dialog = Assert.IsType<ImportPasswordDialog>(ImportPasswordDialog.LastOpened);
                Assert.Same(window, dialog.Owner);
                Assert.True(dialog.IsDialog);
                Click(dialog.CancelButton);
                Dispatcher.UIThread.RunJobs();
                Assert.True(asked.IsCompleted);
                Assert.Null(asked.Result);

                // Stapel-Umwandlung (modal) und danach ein nicht modales Fenster: die Abfrage gehört der Stapel-Umwandlung
                var shown = MigrationDialog.ShowAsync(window, state);
                Dispatcher.UIThread.RunJobs();
                var migration = Assert.Single(window.OwnedWindows, w => w.IsDialog);
                var later = new ImportReportWindow(report, null);
                later.Show(window);
                Dispatcher.UIThread.RunJobs();
                asked = Ask("drei.nlbl");
                Dispatcher.UIThread.RunJobs();
                dialog = Assert.IsType<ImportPasswordDialog>(ImportPasswordDialog.LastOpened);
                Assert.Same(migration, dialog.Owner);
                Click(dialog.CancelButton);
                Dispatcher.UIThread.RunJobs();
                Assert.True(asked.IsCompleted);

                later.Close();
                migration.Close();
                other.Close();
                reportWindow.Close();
                Dispatcher.UIThread.RunJobs();
                Assert.True(shown.IsCompleted);
            }
            finally
            {
                window.CloseDiscarding();
            }
        }));
    }

    [Fact]
    public void Stapel_Umwandlung_fragt_auch_wenn_die_erste_Datei_beschaedigt_oder_unverschluesselt_ist()
    {
        var folder = Directory.CreateDirectory(_temp.File("gemischt")).FullName;
        File.WriteAllBytes(Path.Combine(folder, "a.nlbl"), [0x50, 0x4B, 0x03, 0x04, 0x00, 0x01, 0x02]);
        NiceLabelTestFiles.Container(Path.Combine(folder, "b.nlbl"), password: null);
        NiceLabelTestFiles.Container(Path.Combine(folder, "c.nlbl"));
        var store = new MemorySecretStore();
        With(store, () => UiSession.Run(async () =>
        {
            using var state = AppState.OpenDemo(strict: false);
            var requests = new List<ImportPasswordRequest>();
            state.AskImportPassword = request => { requests.Add(request); return Task.FromResult<ImportPasswordAnswer?>(new(NiceLabelTestFiles.TestPassword, true)); };

            await state.EnsureBatchPasswordAsync(folder, recursive: false);
            var request = Assert.Single(requests);
            Assert.Equal("c.nlbl", request.FileName);
            Assert.Equal(NiceLabelLabelImporter.ZipPasswordKey, request.SecretKey);
            Assert.True(NiceLabelTestFiles.HasPassword(store, NiceLabelTestFiles.TestPassword));

            // Mit bekanntem Passwort: der verschlüsselte Container lässt sich lesen, es wird nicht mehr gefragt
            await state.EnsureBatchPasswordAsync(folder, recursive: false);
            Assert.Single(requests);
        }));
    }

    [Fact]
    public void Stapel_Umwandlung_fragt_nicht_ohne_verschluesselte_Dateien()
    {
        var folder = Directory.CreateDirectory(_temp.File("offen")).FullName;
        File.WriteAllBytes(Path.Combine(folder, "a.nlbl"), [0x00, 0x01, 0x02]);
        NiceLabelTestFiles.Container(Path.Combine(folder, "b.nlbl"), password: null);
        With(new MemorySecretStore(), () => UiSession.Run(async () =>
        {
            using var state = AppState.OpenDemo(strict: false);
            int asked = 0;
            state.AskImportPassword = _ => { asked++; return Task.FromResult<ImportPasswordAnswer?>(null); };
            await state.EnsureBatchPasswordAsync(folder, recursive: false);
            Assert.Equal(0, asked);
        }));
    }

    [Fact]
    public void Passwort_loeschen_geht_nur_wenn_eins_da_ist()
    {
        var store = new MemorySecretStore();
        With(store, () => UiSession.Run(() =>
        {
            using var state = AppState.OpenDemo(strict: false);
            var window = new MainWindow(state);
            window.Show();
            try
            {
                window.ShowPage("einstellungen");
                Dispatcher.UIThread.RunJobs();
                var page = (SettingsPage)window.PageFor("einstellungen");
                var delete = page.GetLogicalDescendants().OfType<Button>().First(b => Equals(b.Tag, "nlblPasswordDelete"));
                Assert.False(delete.IsEnabled);

                var box = page.GetLogicalDescendants().OfType<TextBox>().First(b => Equals(b.Tag, "nlblPassword"));
                box.Text = "neues-Passwort-1";
                Click(page.GetLogicalDescendants().OfType<Button>().First(b => Equals(b.Tag, "nlblPasswordSave")));
                Assert.True(delete.IsEnabled);

                Click(delete);
                Assert.False(delete.IsEnabled);
                Assert.Contains(page.GetLogicalDescendants().OfType<TextBlock>(), t => t.Text == ImportPasswordStrings.ImportPassword_Settings_None);
            }
            finally
            {
                window.CloseDiscarding();
            }
        }));
    }
}
