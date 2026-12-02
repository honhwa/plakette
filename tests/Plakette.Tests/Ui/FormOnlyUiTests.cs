// SPDX-License-Identifier: MIT
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Plakette.Core.Format;
using Plakette.Core.Forms;
using Plakette.Core.Model;
using Plakette.Core.Production;
using Plakette.Core.Resources;
using Plakette.Core.Settings;
using Plakette.Services.Production;
using Plakette.Tests.Forms;
using Plakette.Tests.Production;
using Plakette.Tests.TestSupport;
using Plakette.UI;
using Plakette.UI.Forms;

namespace Plakette.Tests.Ui;

/// <summary>
/// Spezifikation §7 C19: <c>--nur-formular</c> – Startangaben, nur das Formularfenster (kein Hauptfenster), Schließen beendet
/// Plakette, Fehler als kleine Meldung mit Exitcode 3, und die Verknüpfung „Verknüpfung erstellen …“ der Seite Formulare.
/// </summary>
public sealed class FormOnlyUiTests
{
    /// <summary>Die Lebensdauer im Test: merkt Hauptfenster und Exitcode.</summary>
    private sealed class TestHost : FormOnlyStart.IHost
    {
        public List<Window> MainWindows { get; } = [];

        public int? ExitCode { get; private set; }

        public int Shutdowns { get; private set; }

        public void SetMainWindow(Window window) => MainWindows.Add(window);

        public void Shutdown(int exitCode)
        {
            ExitCode = exitCode;
            Shutdowns++;
        }

        public void ShutdownExplicitly() { }

        public void OnExit(Action action) { }
    }

    /// <summary>Eine Datei mit zwei Formularen: „start“ (Startformular, Titel, Knopf „Beenden“) und „zwei“.</summary>
    internal static (LabelDocument Document, FormObject Quit) Solution()
    {
        var document = FormTest.Document();
        var start = new FormDefinition { Id = "start", Name = "Wareneingang" };
        start.Set("title", "Wareneingang {Menge}");
        var quit = FormAccess.NewObject(start, FormObjectTypes.Button, 10, 10);
        quit.Events.Add(new FormEventBinding { Event = FormEvents.Click, Actions = [FormTest.A(FormActionTypes.Quit)] });
        start.Objects.Add(quit);
        document.Forms.Add(start);
        document.Forms.Add(new FormDefinition { Id = "zwei", Name = "Zweites" });
        document.StartFormId = "start";
        return (document, quit);
    }

    internal static string Save(TempFolder folder, LabelDocument document, string name = "loesung.plakette")
    {
        var path = folder.File(name);
        LabelFile.Save(document, path);
        return path;
    }

    private static StartOptions Options(string? file, string formOnly = "") =>
        new(AppMode.Normal, FilePath: file) { FormOnly = formOnly };

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    internal static async Task Until(Func<bool> condition)
    {
        for (int i = 0; i < 200 && !condition(); i++)
        {
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(10);
        }
        Assert.True(condition());
    }

    // ================= Startangaben =================

    [Fact]
    public void Startangabe_nur_Formular_deutsch_und_englisch_mit_und_ohne_Kennung()
    {
        var de = StartOptions.ParseStartArguments(["a.plakette", "--nur-formular=zwei", "--drucker", "Zebra", "--wert", "Menge=3"])!;
        Assert.Equal(AppMode.Normal, de.Mode);
        Assert.Equal("zwei", de.FormOnly);
        Assert.Null(de.RunForm);
        Assert.Equal(Path.GetFullPath("a.plakette"), de.FilePath);
        Assert.Equal("Zebra", FormStart.Presets(de)[BuiltInForms.PrinterVariable]);
        Assert.Equal("3", FormStart.Presets(de)["Menge"]);
        var en = StartOptions.ParseStartArguments(["--form-only", "a.plakette", "--read-only", "--new-window"])!;
        Assert.Equal(("", true), (en.FormOnly, en.ReadOnly));
        Assert.Equal(Path.GetFullPath("a.plakette"), en.FilePath);
        // Ohne Datei: die Oberfläche meldet es (kleine Meldung statt Befehlszeile)
        Assert.Equal((AppMode.Normal, (string?)null), (StartOptions.ParseStartArguments(["--form-only"])!.Mode, StartOptions.ParseStartArguments(["--form-only"])!.FilePath));
    }

    [Theory]
    [InlineData("--formular")]
    [InlineData("--druckstation")]
    [InlineData("--neue-solution")]
    [InlineData("--neu")]
    [InlineData("--seite=designer")]
    [InlineData("--beispiel=asset-tag-50x25")]
    public void Nur_Formular_vertraegt_keine_Angaben_fuer_das_Hauptfenster(string other)
    {
        Assert.Equal(AppMode.CommandLine, StartOptions.ParseStartArguments(["--nur-formular", other])!.Mode);
    }

    [Fact]
    public void Formular_Startangaben_gehen_nie_an_ein_laufendes_Plakette()
    {
        // Endet vor dem Lesen der Einstellungen – die des Benutzers bleiben unberührt
        Assert.False(UI.Options.AppOptions.HandOverToRunningInstance(Options("a.plakette")));
        Assert.False(UI.Options.AppOptions.HandOverToRunningInstance(new StartOptions(AppMode.Normal, "a.plakette") { RunForm = "" }));
        Assert.False(UI.Options.AppOptions.HandOverToRunningInstance(new StartOptions(AppMode.Normal, "a.plakette") { PrintStation = true }));
    }

    // ================= Nur das Formular =================

    [Fact]
    public void Nur_das_Formularfenster_ist_Hauptfenster_und_Beenden_schliesst_Plakette()
    {
        UiSession.Run(async () =>
        {
            using var folder = new TempFolder();
            var (document, quit) = Solution();
            var path = Save(folder, document);
            using var state = AppState.OpenDemo(strict: false);
            var host = new TestHost();
            var window = await FormOnlyStart.RunAsync(host, state, new StartOptions(AppMode.Normal, path) { FormOnly = "", Values = new Dictionary<string, string> { ["Menge"] = "7" } });
            try
            {
                var runner = Assert.IsType<FormRunnerWindow>(window);
                Assert.Equal([runner], host.MainWindows);
                Assert.True(runner.IsVisible);
                Assert.True(runner.ShowInTaskbar);
                Assert.NotNull(runner.Icon);
                Assert.Equal("start", runner.View.Session!.Current!.Id);
                Assert.Equal("Wareneingang 7", runner.Title);
                Assert.Equal(path, state.DocumentPath);
                Assert.Null(host.ExitCode);
                // Aktion „Beenden“ (Formular schließen) beendet Plakette
                Click(Assert.IsAssignableFrom<Button>(runner.View.Controls[quit.Id]));
                await Until(() => host.ExitCode is not null);
                Assert.Equal((0, 1), (host.ExitCode!.Value, host.Shutdowns));
                Assert.False(runner.IsVisible);
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void Schliessen_des_Fensters_beendet_Plakette_und_das_genannte_Formular_laeuft()
    {
        UiSession.Run(async () =>
        {
            using var folder = new TempFolder();
            var path = Save(folder, Solution().Document);
            using var state = AppState.OpenDemo(strict: false);
            var host = new TestHost();
            var window = await FormOnlyStart.RunAsync(host, state, Options(path, "ZWEI"));
            var runner = Assert.IsType<FormRunnerWindow>(window);
            Assert.Equal("zwei", runner.View.Session!.Current!.Id);
            window.Close();
            await Until(() => host.ExitCode is not null);
            Assert.Equal(0, host.ExitCode);
            // Die Datei kommt nicht in die zuletzt verwendeten Dateien
            Assert.DoesNotContain(path, state.Settings.RecentFiles);
        });
    }

    public static TheoryData<string> Fehlerfaelle => ["keineDatei", "fehlt", "kaputt", "ohneFormular", "unbekannt", "startFormularFehlt", "keinStartformular"];

    [Theory]
    [MemberData(nameof(Fehlerfaelle))]
    public void Fehler_zeigen_eine_kleine_Meldung_und_enden_mit_Exitcode_3(string fall)
    {
        UiSession.Run(async () =>
        {
            using var folder = new TempFolder();
            string? path = null;
            string formOnly = "";
            string expected;
            switch (fall)
            {
                case "keineDatei":
                    expected = FormStrings.Form_FormOnly_NoFile;
                    break;
                case "fehlt":
                    path = folder.File("weg.plakette");
                    expected = string.Format(FormStrings.Form_FormOnly_FileMissing, path);
                    break;
                case "kaputt":
                    path = folder.File("kaputt.plakette");
                    File.WriteAllText(path, "{ kein JSON");
                    expected = "kaputt.plakette";
                    break;
                case "ohneFormular":
                    path = Save(folder, FormTest.Document());
                    expected = string.Format(FormStrings.Form_FormOnly_NoForm, "loesung.plakette");
                    break;
                case "unbekannt":
                    path = Save(folder, Solution().Document);
                    formOnly = "gibtsnicht";
                    expected = string.Format(FormStrings.Form_FormOnly_UnknownForm, "loesung.plakette", "gibtsnicht");
                    break;
                case "keinStartformular":
                    // Formulare, aber keins als Startformular und keine Kennung: nicht einfach das erste (§7 C19)
                    var ohneStart = Solution().Document;
                    ohneStart.StartFormId = null;
                    path = Save(folder, ohneStart);
                    expected = string.Format(FormStrings.Form_FormOnly_NoStartForm, "loesung.plakette");
                    break;
                default:
                    var document = Solution().Document;
                    document.StartFormId = "verschwunden";
                    path = Save(folder, document);
                    expected = string.Format(FormStrings.Form_FormOnly_UnknownForm, "loesung.plakette", "verschwunden");
                    break;
            }
            using var state = AppState.OpenDemo(strict: false);
            var host = new TestHost();
            var window = await FormOnlyStart.RunAsync(host, state, Options(path, formOnly));
            try
            {
                Assert.IsNotType<FormRunnerWindow>(window);
                Assert.IsNotType<MainWindow>(window);
                Assert.Equal([window], host.MainWindows);
                Assert.Equal(FormStrings.Form_FormOnly_ErrorTitle, window.Title);
                var text = window.GetLogicalDescendants().OfType<TextBlock>().Single(t => t.Name == "FormOnlyError");
                Assert.Contains(expected, text.Text, StringComparison.Ordinal);
                Assert.Null(host.ExitCode);
                Click(window.GetLogicalDescendants().OfType<Button>().Single(b => b.Name == "FormOnlyClose"));
                await Until(() => host.ExitCode is not null);
                Assert.Equal(FormOnlyStart.ExitError, host.ExitCode);
                Assert.Equal(3, FormOnlyStart.ExitError);
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void Formular_schliessen_schon_beim_Laden_beendet_Plakette_ohne_Fehlermeldung()
    {
        UiSession.Run(async () =>
        {
            using var folder = new TempFolder();
            var (document, _) = Solution();
            // „Drucken beim Laden, dann beenden“: Aktion „Formular schließen“ im Ereignis „geladen“
            document.Forms[0].Events.Add(new FormEventBinding { Event = FormEvents.Loaded, Actions = [FormTest.A(FormActionTypes.Quit)] });
            var path = Save(folder, document);
            using var state = AppState.OpenDemo(strict: false);
            var host = new TestHost();
            var window = await FormOnlyStart.RunAsync(host, state, Options(path));
            try
            {
                var runner = Assert.IsType<FormRunnerWindow>(window);
                Assert.True(runner.ClosedBeforeShow);
                Assert.False(runner.IsVisible);
                Assert.Equal([runner], host.MainWindows);
                await Until(() => host.ExitCode is not null);
                Assert.Equal((0, 1), (host.ExitCode!.Value, host.Shutdowns));
            }
            finally
            {
                window.Close();
            }
        });
    }

    /// <summary>Eine Lebensdauer, die beim Setzen des Hauptfensters scheitert.</summary>
    private sealed class BrokenHost : FormOnlyStart.IHost
    {
        public int? ExitCode { get; private set; }

        public void SetMainWindow(Window window) => throw new InvalidOperationException("Test");

        public void Shutdown(int exitCode) => ExitCode = exitCode;

        public void ShutdownExplicitly() { }

        public void OnExit(Action action) { }
    }

    [Fact]
    public void Unerwarteter_Fehler_beendet_Plakette_mit_Exitcode_3_statt_unsichtbar_weiterzulaufen()
    {
        UiSession.Run(async () =>
        {
            using var state = AppState.OpenDemo(strict: false);
            var host = new BrokenHost();
            // Ohne Datei: die Fehlermeldung wird gebaut, das Setzen als Hauptfenster scheitert
            Assert.Null(await FormOnlyStart.GuardedAsync(host, state, Options(null)));
            Assert.Equal(FormOnlyStart.ExitError, host.ExitCode);
        });
    }

    [Fact]
    public void Meldungen_ohne_Fusszeile_erscheinen_ueber_dem_Formular()
    {
        UiSession.Run(async () =>
        {
            using var folder = new TempFolder();
            var path = Save(folder, Solution().Document);
            using var state = AppState.OpenDemo(strict: false);
            var host = new TestHost();
            var window = await FormOnlyStart.RunAsync(host, state, Options(path));
            Window? message = null;
            try
            {
                state.Report(NoticeKind.Error, "Drucker nicht erreichbar");
                state.Report(NoticeKind.Info, "nur Info");
                await Until(() => (message = window.OwnedWindows.FirstOrDefault()) is not null);
                Assert.Single(window.OwnedWindows);
                Assert.Contains(message!.GetLogicalDescendants().OfType<TextBlock>(), t => t.Text == "Drucker nicht erreichbar");
            }
            finally
            {
                message?.Close();
                window.Close();
            }
        });
    }

    // ================= Verknüpfung =================

    [Fact]
    public void Argumente_und_Befehlszeile_der_Verknuepfung()
    {
        var args = FormDesktopShortcuts.Arguments(@"C:\Etiketten\Waren eingang.plakette", "start", null);
        Assert.Equal(["--form-only=start", @"C:\Etiketten\Waren eingang.plakette"], args);
        Assert.Equal(@"--form-only=start ""C:\Etiketten\Waren eingang.plakette""", FormDesktopShortcuts.WindowsCommandLine(args));
        // Regeln von CommandLineToArgvW: Backslashes vor Anführungszeichen verdoppeln, leere Argumente in Anführungszeichen
        Assert.Equal(@"""a\\\""b"" """" ""C:\Ordner mit Leerzeichen\\""", FormDesktopShortcuts.WindowsCommandLine([@"a\""b", "", @"C:\Ordner mit Leerzeichen\"]));
        using var folder = new TempFolder();
        var own = folder.File("einstellungen.json");
        Assert.Equal(["--form-only=f", "x.plakette", "--settings", own], FormDesktopShortcuts.Arguments("x.plakette", "f", own));
        Assert.Equal(2, FormDesktopShortcuts.Arguments("x.plakette", "f", SettingsStore.DefaultPath).Count);
    }

    [Fact]
    public void Desktop_Datei_nach_der_Spezifikation()
    {
        var entry = FormDesktopShortcuts.DesktopEntry("Wareneingang", "Öffnet nur das Formular", "/opt/plakette/Plakette",
            ["--form-only=start", "/home/anna/Etiketten/100% $Ware \"neu\".plakette"]);
        Assert.StartsWith("[Desktop Entry]\nType=Application\n", entry, StringComparison.Ordinal);
        Assert.Contains("\nName=Wareneingang\n", entry, StringComparison.Ordinal);
        // %% für %, Anführungszeichen um Argumente mit reservierten Zeichen, \" \$ darin – und der Backslash der Maskierung
        // selbst als \\ (allgemeine Regel für Zeichenketten)
        Assert.Contains("\nExec=/opt/plakette/Plakette --form-only=start \"/home/anna/Etiketten/100%% \\\\$Ware \\\\\"neu\\\\\".plakette\"\n", entry, StringComparison.Ordinal);
        Assert.Contains("\nPath=/home/anna/Etiketten\n", entry, StringComparison.Ordinal);
        Assert.Contains("\nTerminal=false\n", entry, StringComparison.Ordinal);
    }

    [Fact]
    public void Name_Ort_und_Temp_Hinweis_der_Verknuepfung()
    {
        Assert.Equal("Waren eingang", FormDesktopShortcuts.SafeName("Waren: eingang?. "));
        Assert.Equal("", FormDesktopShortcuts.SafeName(" /\\ "));
        using var folder = new TempFolder();
        File.WriteAllText(folder.File("F" + FormDesktopShortcuts.Extension), "");
        Assert.Equal(folder.File("F (2)" + FormDesktopShortcuts.Extension), FormDesktopShortcuts.FreePath(folder.Path, "F", FormDesktopShortcuts.Extension));
        Assert.True(FormDesktopShortcuts.InTempFolder(folder.File("a.plakette")));
        Assert.False(FormDesktopShortcuts.InTempFolder(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Etiketten", "a.plakette")));
    }

    [WindowsFact]
    public void Windows_Verknuepfung_startet_Plakette_nur_mit_dem_Formular()
    {
        using var folder = new TempFolder();
        var label = Save(folder, Solution().Document, "mit leer zeichen.plakette");
        var exe = folder.File("Plakette.exe");
        File.WriteAllText(exe, "");
        var path = FormDesktopShortcuts.Create(folder.Path, "Waren: eingang", "Öffnet nur das Formular", exe, label, "start", null);
        Assert.Equal(folder.File("Waren eingang.lnk"), path);
        if (!OperatingSystem.IsWindows()) return;
        var link = Interop.ShellLink.Load(path);
        Assert.Equal(exe, link.Target, ignoreCase: true);
        Assert.Equal($"--form-only=start \"{label}\"", link.Arguments);
        Assert.Equal(folder.Path, link.WorkingDirectory, ignoreCase: true);
        Assert.Equal("Öffnet nur das Formular", link.Description);
        Assert.Equal(exe, link.IconPath, ignoreCase: true);
    }

    [LinuxFact]
    public void Linux_Verknuepfung_ist_eine_ausfuehrbare_Desktop_Datei()
    {
        using var folder = new TempFolder();
        var label = Save(folder, Solution().Document);
        var path = FormDesktopShortcuts.Create(folder.Path, "Wareneingang", "Öffnet nur das Formular", "/opt/plakette/Plakette", label, "start", null);
        Assert.Equal(folder.File("Wareneingang.desktop"), path);
        Assert.Contains($"Exec=/opt/plakette/Plakette --form-only=start {label}\n", File.ReadAllText(path), StringComparison.Ordinal);
        if (!OperatingSystem.IsWindows()) Assert.True(File.GetUnixFileMode(path).HasFlag(UnixFileMode.UserExecute));
    }

    [Fact]
    public void Seite_Formulare_erstellt_die_Verknuepfung_erst_nach_dem_Speichern()
    {
        UiSession.Run(async () =>
        {
            using var folder = new TempFolder();
            using var state = AppState.OpenDemo(strict: false);
            var form = Solution().Document.Forms[0];
            // Ungespeichert: Hinweis, kein Dialog
            string? notice = null;
            state.Notice += (_, text) => notice = text;
            Assert.Null(FormShortcutDialog.Prepare(state, form, folder.Path));
            Assert.Equal(FormStrings.Form_Shortcut_SaveFirst, notice);

            var path = Save(folder, Solution().Document);
            Assert.Null(state.OpenForFormOnly(path));
            var dialog = FormShortcutDialog.Prepare(state, state.Document.Forms[0], folder.Path)!;
            dialog.Window.Show();
            try
            {
                var texts = dialog.Window.GetLogicalDescendants().OfType<TextBlock>().ToList();
                // Datei im Temp-Ordner: Hinweis
                Assert.Contains(texts, t => t.Name == "ShortcutTempHint");
                var name = dialog.Window.GetLogicalDescendants().OfType<TextBox>().Single(t => t.Name == "ShortcutName");
                Assert.Equal("Wareneingang", name.Text);
                name.Text = "  ";
                dialog.Create();
                Assert.Null(dialog.Created);
                Assert.Equal(FormStrings.Form_Shortcut_NameMissing, texts.Single(t => t.Name == "ShortcutError").Text);
                if (!FormDesktopShortcuts.Supported) return;
                name.Text = "Wareneingang Halle 2";
                dialog.Create();
                Assert.Equal(folder.File("Wareneingang Halle 2" + FormDesktopShortcuts.Extension), dialog.Created);
                Assert.True(File.Exists(dialog.Created));
                Assert.False(dialog.Window.IsVisible);
                Assert.Equal(string.Format(FormStrings.Form_Shortcut_Created, dialog.Created), notice);
            }
            finally
            {
                dialog.Window.Close();
            }
            await Task.CompletedTask;
        });
    }

    [Fact]
    public void Befehl_Verknuepfung_erstellen_steht_in_der_Befehlsleiste()
    {
        UiSession.Run(() =>
        {
            var (document, _) = Solution();
            using var state = AppState.OpenDemo(strict: false);
            state.ReplaceDocument(document, edited: false);
            var window = new MainWindow(state) { Width = 1600, Height = 1000 };
            window.Show();
            try
            {
                window.ShowPage("formulare");
                Dispatcher.UIThread.RunJobs();
                var page = (FormsPage)window.PageFor("formulare");
                var button = page.GetLogicalDescendants().OfType<Button>().SingleOrDefault(b => b.Name == "CreateShortcut");
                Assert.Equal(FormDesktopShortcuts.Supported, button is not null);
                if (button is not null) Assert.True(button.IsEnabled);
            }
            finally
            {
                window.Close();
            }
        });
    }
}

/// <summary>C19: Nur das Formular betreibt Protokoll und Freigabesperre, aber keine Hotfolder und keine Druck-API.</summary>
[Collection(ProductionCollection.Name)]
public sealed class FormOnlyProductionTests
{
    /// <summary>Die Lebensdauer im Test: merkt Hauptfenster, Art des Endes, Aufräumen und Exitcode.</summary>
    private sealed class TestLifetime : FormOnlyStart.IHost
    {
        private readonly List<Action> _exit = [];

        public Window? MainWindow { get; private set; }

        public bool Explicit { get; private set; }

        public int? ExitCode { get; private set; }

        public void SetMainWindow(Window window) => MainWindow = window;

        public void Shutdown(int exitCode) => ExitCode = exitCode;

        public void ShutdownExplicitly() => Explicit = true;

        public void OnExit(Action action) => _exit.Add(action);

        /// <summary>Löst das Ende der Lebensdauer aus (Aufräumen).</summary>
        public void RaiseExit()
        {
            foreach (var action in _exit) action();
            _exit.Clear();
        }
    }

    [Fact]
    public void Start_aus_App_ohne_Hauptfenster_ohne_Wiederherstellung_und_nur_mit_Monitor()
    {
        var previous = ProductionMonitor.Current;
        try
        {
            UiSession.Run(async () =>
            {
                using var folder = new TempFolder();
                var path = FormOnlyUiTests.Save(folder, FormOnlyUiTests.Solution().Document);
                var state = AppState.OpenDemo(strict: false);
                var desktop = new TestLifetime();
                try
                {
                    FormOnlyStart.Start(desktop, state, new StartOptions(AppMode.Normal, path) { FormOnly = "" });
                    Assert.True(desktop.Explicit);
                    Assert.True(state.Production is { MonitorOnly: true });
                    Assert.Null(state.RecoveryFolder);
                    await FormOnlyUiTests.Until(() => desktop.MainWindow is not null);
                    // Das einzige Fenster ist das Formular – kein Hauptfenster
                    var runner = Assert.IsType<FormRunnerWindow>(desktop.MainWindow);
                    Assert.True(runner.IsVisible);
                    runner.Close();
                    await FormOnlyUiTests.Until(() => desktop.ExitCode is not null);
                    Assert.Equal(0, desktop.ExitCode);
                }
                finally
                {
                    desktop.MainWindow?.Close();
                    desktop.RaiseExit();
                }
                Assert.Null(state.Production);
            });
        }
        finally
        {
            ProductionMonitor.Use(previous);
        }
    }

    [Fact]
    public async Task Nur_Monitor_ohne_Hotfolder_und_Druck_API()
    {
        var previous = ProductionMonitor.Current;
        using var folder = new TempFolder();
        var settings = new PlaketteSettings
        {
            Production = new ProductionSettings
            {
                Hotfolders = [new HotfolderDefinition { Name = "H", Folder = folder.Path }],
                Api = new PrintApiSettings { Enabled = true, Port = 1 },
            },
        };
        var host = new ProductionHost(() => settings, () => new Core.Platform.UnsupportedPlatform("Test"), readOnlyStart: true, monitorOnly: true);
        try
        {
            await host.ApplyAsync();
            Assert.Empty(host.Hotfolders);
            Assert.Null(host.Api);
            Assert.Null(host.ApiProblem);
            Assert.NotNull(ProductionMonitor.Current);
            Assert.True(ProductionMonitor.Current!.Settings.ReadOnly);
        }
        finally
        {
            await host.DisposeAsync();
            ProductionMonitor.Use(previous);
        }
    }
}
