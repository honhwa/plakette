// SPDX-License-Identifier: MIT
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Plakette.Core.Extensibility;
using Plakette.Core.Resources;
using Plakette.Core.Settings.Secrets;
using Plakette.Import.NiceLabel.Mapping;
using Plakette.Tests.TestSupport;
using Plakette.Tests.Ui;
using Plakette.UI;
using Plakette.UI.Import;
using Plakette.UI.Options;
using Plakette.UI.Pages;

namespace Plakette.Tests.Import.NiceLabel;

/// <summary>
/// Sammlung für Tests, die den Katalog der Module und den Geheimnisspeicher des Programms tauschen (nicht parallel zu anderen
/// Tests, die <see cref="PlaketteModules.Current"/> lesen).
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class GlobalModulesCollection
{
    /// <summary>Name der Sammlung.</summary>
    public const string Name = "GlobalModules";
}

/// <summary>
/// Passwortabfrage beim Öffnen von Dateien aus ZebraDesigner 3/NiceLabel (ohne Bildschirm): Abbrechen, falsches Passwort
/// fragt erneut mit Hinweis, richtiges Passwort mit „merken“ landet im geschützten Speicher, das gemerkte Passwort lässt sich
/// in den Einstellungen ändern und löschen.
/// </summary>
[Collection(GlobalModulesCollection.Name)]
public sealed class NiceLabelPasswordUiTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose() => _temp.Dispose();

    /// <summary>Verschlüsselung zum Testen: kehrt die Bytes um und hängt eine Kennung an (gilt als Schutz des Systems).</summary>
    private sealed class ReversingProtector : ISecretProtector
    {
        public SecretProtection Protection => SecretProtection.WindowsDpapi;

        public byte[] Protect(byte[] plain) => [0x42, .. plain.Reverse()];

        public byte[] Unprotect(byte[] protectedData) => protectedData[1..].Reverse().ToArray();
    }

    /// <summary>
    /// Führt <paramref name="test"/> mit eingebautem Import und eigenem, geschützt ablegendem Geheimnisspeicher aus
    /// (globaler Zustand zurückgesetzt).
    /// </summary>
    private void With(Action<IModuleSecretStore> test)
    {
        var previousModules = PlaketteModules.Current;
        var previousSecrets = PlaketteSecrets.Current;
        var store = new ProtectedSecretStore(_temp.File("geheimnisse-" + Guid.NewGuid().ToString("N") + ".json"), new ReversingProtector(), null);
        PlaketteModules.Use(NiceLabelTestFiles.Catalog());
        PlaketteSecrets.Use(store);
        try
        {
            test(store);
        }
        finally
        {
            PlaketteModules.Use(previousModules);
            PlaketteSecrets.Use(previousSecrets);
        }
    }

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    [Fact]
    public void Abbrechen_laesst_das_offene_Etikett_unveraendert()
    {
        var path = NiceLabelTestFiles.Container(_temp.File("alt.nlbl"));
        With(store => UiSession.Run(() =>
        {
            using var state = AppState.OpenDemo(strict: false);
            var requests = new List<ImportPasswordRequest>();
            state.AskImportPassword = request => { requests.Add(request); return Task.FromResult<ImportPasswordAnswer?>(null); };
            var notices = new List<string>();
            state.Notice += (_, text) => notices.Add(text);
            var document = state.Document;

            Assert.False(state.OpenFile(path));
            Dispatcher.UIThread.RunJobs();

            var request = Assert.Single(requests);
            Assert.Equal(("alt.nlbl", PlaketteConversion.ImporterId, NiceLabelLabelImporter.ZipPasswordKey, false),
                (request.FileName, request.ImporterId, request.SecretKey, request.Wrong));
            Assert.Same(document, state.Document);
            Assert.Contains(notices, n => n.Contains("alt.nlbl", StringComparison.Ordinal));
            Assert.False(store.Contains(PlaketteConversion.ImporterId, NiceLabelLabelImporter.ZipPasswordKey));
        }));
    }

    [Fact]
    public void Falsches_Passwort_fragt_erneut_richtiges_ohne_merken_gilt_fuer_diesen_Lauf()
    {
        var first = NiceLabelTestFiles.Container(_temp.File("eins.nlbl"));
        var second = NiceLabelTestFiles.Container(_temp.File("zwei.nlbl"));
        With(store => UiSession.Run(() =>
        {
            using var state = AppState.OpenDemo(strict: false);
            var answers = new Queue<ImportPasswordAnswer>([new("falsch-123", false), new(NiceLabelTestFiles.TestPassword, false)]);
            var requests = new List<ImportPasswordRequest>();
            state.AskImportPassword = request => { requests.Add(request); return Task.FromResult<ImportPasswordAnswer?>(answers.Dequeue()); };

            state.OpenFile(first);
            Dispatcher.UIThread.RunJobs();

            Assert.Equal([false, true], requests.Select(r => r.Wrong));
            Assert.Equal(NiceLabelTestFiles.LabelName, state.Document.Labels.Single().Name);
            Assert.Null(state.DocumentPath);
            Assert.True(state.IsDirty);
            // Nicht gemerkt: nicht im geschützten Speicher, aber für diesen Lauf bekannt – die zweite Datei öffnet ohne Frage
            Assert.False(store.Contains(PlaketteConversion.ImporterId, NiceLabelLabelImporter.ZipPasswordKey));
            Assert.True(state.OpenFile(second));
            Assert.Equal(2, requests.Count);
        }));
    }

    [Fact]
    public void Dialog_falsch_dann_richtig_und_merken_speichert_im_geschuetzten_Speicher()
    {
        var path = NiceLabelTestFiles.Container(_temp.File("alt.nlbl"));
        With(store => UiSession.Run(() =>
        {
            using var state = AppState.OpenDemo(strict: false);
            var window = new MainWindow(state);
            window.Show();
            try
            {
                // Ziehen aufs Fenster geht denselben Weg wie Öffnen, Startseite und „Öffnen mit“
                WindowOptions.OpenDropped(window, state, path);
                Dispatcher.UIThread.RunJobs();
                var dialog = Assert.IsType<ImportPasswordDialog>(ImportPasswordDialog.LastOpened);
                Assert.True(dialog.IsVisible);
                Assert.Equal(ImportPasswordStrings.ImportPassword_Title_Container, dialog.Title);
                Assert.Contains(dialog.GetLogicalDescendants().OfType<TextBlock>(), t => t.Text == ImportPasswordStrings.ImportPassword_Text_Container);
                Assert.Equal('•', dialog.PasswordBox.PasswordChar);
                Assert.True(dialog.RememberBox.IsChecked);
                Assert.False(dialog.ErrorText.IsVisible);

                dialog.PasswordBox.Text = "falsch-123";
                Click(dialog.OpenButton);
                Dispatcher.UIThread.RunJobs();

                var again = Assert.IsType<ImportPasswordDialog>(ImportPasswordDialog.LastOpened);
                Assert.NotSame(dialog, again);
                Assert.True(again.ErrorText.IsVisible);
                Assert.Equal("", dialog.PasswordBox.Text);
                again.PasswordBox.Text = NiceLabelTestFiles.TestPassword;
                Click(again.OpenButton);
                Dispatcher.UIThread.RunJobs();

                Assert.False(again.IsVisible);
                Assert.Equal(NiceLabelTestFiles.LabelName, state.Document.Labels.Single().Name);
                Assert.True(NiceLabelTestFiles.HasPassword(store, NiceLabelTestFiles.TestPassword));
                // Nach der Eingabe zeigt das Fenster das übernommene Etikett
                Assert.Equal("designer", window.CurrentSlug);
            }
            finally
            {
                window.CloseDiscarding();
            }
        }));
    }

    [Fact]
    public void Dialog_abbrechen_oeffnet_nichts()
    {
        var path = NiceLabelTestFiles.Container(_temp.File("alt.nlbl"));
        With(store => UiSession.Run(() =>
        {
            using var state = AppState.OpenDemo(strict: false);
            var window = new MainWindow(state);
            window.Show();
            try
            {
                var document = state.Document;
                state.OpenFile(path);
                Dispatcher.UIThread.RunJobs();
                var dialog = Assert.IsType<ImportPasswordDialog>(ImportPasswordDialog.LastOpened);
                dialog.PasswordBox.Text = NiceLabelTestFiles.TestPassword;
                Click(dialog.CancelButton);
                Dispatcher.UIThread.RunJobs();

                Assert.False(dialog.IsVisible);
                Assert.Same(document, state.Document);
                Assert.False(store.Contains(PlaketteConversion.ImporterId, NiceLabelLabelImporter.ZipPasswordKey));
            }
            finally
            {
                window.CloseDiscarding();
            }
        }));
    }

    [Fact]
    public void Gemerktes_Passwort_oeffnet_ohne_Frage()
    {
        var path = NiceLabelTestFiles.Container(_temp.File("alt.nlbl"));
        With(store => UiSession.Run(() =>
        {
            store.Set(PlaketteConversion.ImporterId, NiceLabelLabelImporter.ZipPasswordKey, NiceLabelTestFiles.TestPassword);
            using var state = AppState.OpenDemo(strict: false);
            state.AskImportPassword = _ => throw new InvalidOperationException("darf nicht fragen");
            Assert.True(state.OpenFile(path));
            Assert.Equal(NiceLabelTestFiles.LabelName, state.Document.Labels.Single().Name);
        }));
    }

    [Fact]
    public void Etikettenpasswort_hat_einen_eigenen_Text()
    {
        UiSession.Run(() =>
        {
            var dialog = new ImportPasswordDialog(new ImportPasswordRequest("alt.lbl", PlaketteConversion.ImporterId, NiceLabelLabelImporter.LabelPasswordKey, Wrong: true));
            Assert.Equal(ImportPasswordStrings.ImportPassword_Title_Label, dialog.Title);
            Assert.Contains(dialog.GetLogicalDescendants().OfType<TextBlock>(), t => t.Text == ImportPasswordStrings.ImportPassword_Text_Label);
            Assert.DoesNotContain(dialog.GetLogicalDescendants().OfType<TextBlock>(), t => t.Text == ImportPasswordStrings.ImportPassword_Text_Container);
            Assert.True(dialog.ErrorText.IsVisible);
            Assert.DoesNotContain("falsch", new ImportPasswordAnswer("falsch-123", true).ToString(), StringComparison.Ordinal);
        });
    }

    /// <summary>Ein Dialogfenster: OK mit <paramref name="password"/> (und „merken“ wie vorgewählt) bzw. Abbrechen.</summary>
    private static void Answer(string? password)
    {
        var dialog = Assert.IsType<ImportPasswordDialog>(ImportPasswordDialog.LastOpened);
        Assert.True(dialog.IsVisible);
        if (password is null) Click(dialog.CancelButton);
        else
        {
            dialog.PasswordBox.Text = password;
            Click(dialog.OpenButton);
        }
        Dispatcher.UIThread.RunJobs();
    }

    [Fact]
    public void Oeffnen_mit_beim_Start_fragt_nach_dem_Fenster_nach_dem_Passwort()
    {
        var path = NiceLabelTestFiles.Container(_temp.File("alt.nlbl"));
        With(store => UiSession.Run(() =>
        {
            // Reihenfolge wie in App.OnFrameworkInitializationCompleted: erst die Startdatei, dann das Hauptfenster
            using var state = AppState.OpenDemo(strict: false);
            var before = ImportPasswordDialog.LastOpened;
            state.OpenOnStart(path);
            Assert.Null(state.StartupProblem);
            Assert.Equal(Path.GetFullPath(path), state.PendingStartImport);

            var window = new MainWindow(state);
            window.ShowStartDocument();
            window.Show();
            try
            {
                Dispatcher.UIThread.RunJobs();
                Assert.NotSame(before, ImportPasswordDialog.LastOpened);
                Answer(NiceLabelTestFiles.TestPassword);
                Assert.Equal(NiceLabelTestFiles.LabelName, state.Document.Labels.Single().Name);
                Assert.Equal("designer", window.CurrentSlug);
                Assert.Null(state.PendingStartImport);
            }
            finally
            {
                window.CloseDiscarding();
            }
        }));
    }

    [Fact]
    public void In_neuem_Reiter_bleibt_der_bisherige_Reiter_unberuehrt()
    {
        var path = NiceLabelTestFiles.Container(_temp.File("alt.nlbl"));
        var own = _temp.File("eigen.plakette");
        Core.Format.LabelFile.Save(new Core.Model.LabelDocument(), own);
        With(store => UiSession.Run(() =>
        {
            using var state = AppState.OpenDemo(strict: false);
            var window = new MainWindow(state);
            window.Show();
            try
            {
                Assert.True(state.OpenFile(own));
                var first = state.ActiveTab;
                var task = state.OpenInNewTabAsync(path);
                Dispatcher.UIThread.RunJobs();
                Assert.Equal(2, state.Tabs.Count);
                Answer(NiceLabelTestFiles.TestPassword);

                Assert.True(task.IsCompletedSuccessfully && task.Result);
                Assert.Equal(2, state.Tabs.Count);
                Assert.NotSame(first, state.ActiveTab);
                Assert.Equal(NiceLabelTestFiles.LabelName, state.Document.Labels.Single().Name);
                Assert.Null(state.DocumentPath);
                // Der erste Reiter hat noch seine Datei
                Assert.Equal(Path.GetFullPath(own), first.Path);

                // Abgebrochen: der neue Reiter verschwindet wieder, der aktive ist der vorige
                state.SwitchTab(first);
                var second = NiceLabelTestFiles.Container(_temp.File("zwei.nlbl"), "anderes-Passwort-9");
                var cancelled = state.OpenInNewTabAsync(second);
                Dispatcher.UIThread.RunJobs();
                Answer(null);
                Assert.True(cancelled.IsCompletedSuccessfully);
                Assert.False(cancelled.Result);
                Assert.Equal(2, state.Tabs.Count);
                Assert.Same(first, state.ActiveTab);
                Assert.Equal(Path.GetFullPath(own), state.DocumentPath);
            }
            finally
            {
                window.CloseDiscarding();
            }
        }));
    }

    /// <summary>Ein Dateidialog, der immer <paramref name="path"/> wählt und die Optionen an <paramref name="asked"/> meldet.</summary>
    private static IStorageProvider Picker(string path, Action<FilePickerOpenOptions>? asked = null)
    {
        var file = Plakette.Tests.Ui.ShortcutUiTests.CallProxy.Create<IStorageFile>((method, _) => method.Name switch
        {
            "get_Name" => Path.GetFileName(path),
            "get_Path" => new Uri(path),
            "get_CanBookmark" => false,
            nameof(IDisposable.Dispose) => null,
            _ => throw new NotSupportedException(method.Name),
        });
        return Plakette.Tests.Ui.ShortcutUiTests.CallProxy.Create<IStorageProvider>((method, args) => method.Name switch
        {
            "get_CanOpen" or "get_CanSave" => true,
            "get_CanPickFolder" => false,
            nameof(IStorageProvider.OpenFilePickerAsync) => Picked(args),
            nameof(IStorageProvider.TryGetFolderFromPathAsync) => Task.FromResult<IStorageFolder?>(null),
            _ => throw new NotSupportedException(method.Name),
        });
        Task<IReadOnlyList<IStorageFile>> Picked(object?[]? args)
        {
            asked?.Invoke((FilePickerOpenOptions)args![0]!);
            return Task.FromResult<IReadOnlyList<IStorageFile>>([file]);
        }
    }

    [Fact]
    public void Abgewaehltes_merken_bleibt_nach_falschem_Passwort_abgewaehlt()
    {
        var path = NiceLabelTestFiles.Container(_temp.File("alt.nlbl"));
        With(store => UiSession.Run(() =>
        {
            using var state = AppState.OpenDemo(strict: false);
            var window = new MainWindow(state);
            window.Show();
            try
            {
                state.OpenFile(path);
                Dispatcher.UIThread.RunJobs();
                var dialog = Assert.IsType<ImportPasswordDialog>(ImportPasswordDialog.LastOpened);
                Assert.True(dialog.RememberBox.IsChecked);
                dialog.RememberBox.IsChecked = false;
                dialog.PasswordBox.Text = "falsch-123";
                Click(dialog.OpenButton);
                Dispatcher.UIThread.RunJobs();

                // Die Wahl des Benutzers gilt weiter, nicht wieder die Vorwahl
                var again = Assert.IsType<ImportPasswordDialog>(ImportPasswordDialog.LastOpened);
                Assert.NotSame(dialog, again);
                Assert.True(again.ErrorText.IsVisible);
                Assert.False(again.RememberBox.IsChecked);
                again.PasswordBox.Text = NiceLabelTestFiles.TestPassword;
                Click(again.OpenButton);
                Dispatcher.UIThread.RunJobs();

                Assert.Equal(NiceLabelTestFiles.LabelName, state.Document.Labels.Single().Name);
                Assert.False(store.Contains(PlaketteConversion.ImporterId, NiceLabelLabelImporter.ZipPasswordKey));
                Assert.True(state.HasSessionSecret(PlaketteConversion.ImporterId, NiceLabelLabelImporter.ZipPasswordKey));
            }
            finally
            {
                window.CloseDiscarding();
            }
        }));
    }

    [Fact]
    public void Karte_der_Startseite_mit_nlbl_wechselt_nach_dem_Passwort_zum_Designer()
    {
        var path = NiceLabelTestFiles.Container(_temp.File("alt.nlbl"));
        With(store => UiSession.Run(() =>
        {
            using var state = AppState.OpenDemo(strict: false);
            var window = new MainWindow(state);
            state.Storage = () => Picker(path);
            window.Show();
            try
            {
                Dispatcher.UIThread.RunJobs();
                window.ShowPage("start");
                Dispatcher.UIThread.RunJobs();
                Assert.Equal("start", window.CurrentSlug);
                var choose = window.PageFor("start").GetLogicalDescendants().OfType<Button>().Single(b => b.Name == "ZplImportChoose");
                Click(choose);
                Dispatcher.UIThread.RunJobs();
                Answer(NiceLabelTestFiles.TestPassword);

                Assert.Equal(NiceLabelTestFiles.LabelName, state.Document.Labels.Single().Name);
                Assert.Equal("designer", window.CurrentSlug);
            }
            finally
            {
                window.CloseDiscarding();
            }
        }));
    }

    [Fact]
    public void Oeffnen_Dialog_bietet_die_Dateien_an_und_fragt_nach_dem_Passwort()
    {
        var path = NiceLabelTestFiles.Container(_temp.File("alt.nlbl"));
        With(store => UiSession.Run(() =>
        {
            using var state = AppState.OpenDemo(strict: false);
            var window = new MainWindow(state);
            FilePickerOpenOptions? asked = null;
            var storage = Picker(path, options => asked = options);
            state.Storage = () => storage;
            window.Show();
            try
            {
                window.OpenDocument();
                Dispatcher.UIThread.RunJobs();
                var patterns = asked!.FileTypeFilter!.SelectMany(t => t.Patterns ?? []).ToList();
                foreach (var pattern in new[] { "*.nlbl", "*.nsln", "*.slnx" }) Assert.Contains(pattern, patterns);
                Answer(NiceLabelTestFiles.TestPassword);
                Assert.Equal(NiceLabelTestFiles.LabelName, state.Document.Labels.Single().Name);
                Assert.Equal("designer", window.CurrentSlug);
            }
            finally
            {
                window.CloseDiscarding();
            }
        }));
    }

    [Fact]
    public void Zweite_Datei_waehrend_der_Abfrage_gibt_einen_Hinweis_statt_eines_Fehlers()
    {
        var first = NiceLabelTestFiles.Container(_temp.File("a.nlbl"));
        var second = NiceLabelTestFiles.Container(_temp.File("b.nlbl"));
        With(store => UiSession.Run(() =>
        {
            using var state = AppState.OpenDemo(strict: false);
            var pending = new TaskCompletionSource<ImportPasswordAnswer?>();
            state.AskImportPassword = _ => pending.Task;
            var notices = new List<(NoticeKind Kind, string Text)>();
            state.Notice += (kind, text) => notices.Add((kind, text));

            var opening = state.OpenFileAsync(first);
            Dispatcher.UIThread.RunJobs();
            Assert.True(state.IsAskingImportPassword);
            var busy = state.OpenFileAsync(second);
            Dispatcher.UIThread.RunJobs();
            Assert.True(busy.IsCompletedSuccessfully);
            Assert.False(busy.Result);
            var notice = Assert.Single(notices);
            Assert.Equal(NoticeKind.Info, notice.Kind);
            Assert.Contains("b.nlbl", notice.Text, StringComparison.Ordinal);

            pending.SetResult(new ImportPasswordAnswer(NiceLabelTestFiles.TestPassword, false));
            Dispatcher.UIThread.RunJobs();
            Assert.True(opening.IsCompletedSuccessfully && opening.Result);
        }));
    }

    [Fact]
    public void Gemerktes_falsches_Passwort_fragt_ohne_Fehlerhinweis()
    {
        var path = NiceLabelTestFiles.Container(_temp.File("alt.nlbl"));
        With(store => UiSession.Run(() =>
        {
            store.Set(PlaketteConversion.ImporterId, NiceLabelLabelImporter.ZipPasswordKey, "veraltet-1");
            using var state = AppState.OpenDemo(strict: false);
            var requests = new List<ImportPasswordRequest>();
            state.AskImportPassword = request => { requests.Add(request); return Task.FromResult<ImportPasswordAnswer?>(null); };
            state.OpenFile(path);
            Dispatcher.UIThread.RunJobs();
            // Der gemerkte Wert passt nicht, eingegeben hat der Benutzer aber noch nichts: kein roter Hinweis
            Assert.False(Assert.Single(requests).Wrong);
        }));
    }

    [Fact]
    public void Etikettenpasswort_und_Ablage_nur_mit_Dateirechten_sind_nicht_vorgewaehlt()
    {
        // Etikettenpasswort (vom Benutzer gesetzt): nie ungefragt dauerhaft merken
        Assert.False(AppState.Request("alt.lbl", PlaketteConversion.ImporterId, NiceLabelLabelImporter.LabelPasswordKey, false).RememberByDefault);
        var previous = PlaketteSecrets.Current;
        try
        {
            PlaketteSecrets.Use(new ProtectedSecretStore(_temp.File("geschuetzt.json"), new ReversingProtector(), null));
            var normal = AppState.Request("alt.nlbl", PlaketteConversion.ImporterId, NiceLabelLabelImporter.ZipPasswordKey, false);
            Assert.True(normal.RememberByDefault);
            Assert.Null(normal.StorageWarning);

            // Nur im Speicher (Demo ohne Ablage): gemerkt hieße nur bis zum Beenden – nicht vorgewählt, mit Hinweis
            PlaketteSecrets.Use(new MemorySecretStore());
            var memory = AppState.Request("alt.nlbl", PlaketteConversion.ImporterId, NiceLabelLabelImporter.ZipPasswordKey, false);
            Assert.False(memory.RememberByDefault);
            Assert.NotNull(memory.StorageWarning);
            Assert.Equal(ImportPasswordStrings.ImportPassword_MemoryOnly, memory.StorageWarning);

            // Linux ohne Schlüsselbund: Werte nur durch Dateirechte geschützt – nicht vorgewählt, mit Hinweis
            PlaketteSecrets.Use(new ProtectedSecretStore(_temp.File("geheimnisse.json"), null, null));
            var fileOnly = AppState.Request("alt.nlbl", PlaketteConversion.ImporterId, NiceLabelLabelImporter.ZipPasswordKey, false);
            Assert.False(fileOnly.RememberByDefault);
            Assert.Equal(OptionsStrings.Options_Secrets_WarningFileOnly, fileOnly.StorageWarning);
            UiSession.Run(() =>
            {
                var dialog = new ImportPasswordDialog(fileOnly);
                Assert.False(dialog.RememberBox.IsChecked);
                Assert.True(dialog.StorageWarning.IsVisible);
                Assert.Equal(OptionsStrings.Options_Secrets_WarningFileOnly, dialog.StorageWarning.Text);
                var normalDialog = new ImportPasswordDialog(normal);
                Assert.True(normalDialog.RememberBox.IsChecked);
                Assert.False(normalDialog.StorageWarning.IsVisible);
            });
        }
        finally
        {
            PlaketteSecrets.Use(previous);
        }
    }

    [Fact]
    public void Loeschen_in_den_Einstellungen_vergisst_auch_das_Passwort_dieses_Laufs()
    {
        var path = NiceLabelTestFiles.Container(_temp.File("alt.nlbl"));
        With(store => UiSession.Run(() =>
        {
            using var state = AppState.OpenDemo(strict: false);
            var window = new MainWindow(state);
            window.Show();
            try
            {
                var requests = 0;
                state.AskImportPassword = _ => { requests++; return Task.FromResult<ImportPasswordAnswer?>(new(NiceLabelTestFiles.TestPassword, false)); };
                state.OpenFile(path);
                Dispatcher.UIThread.RunJobs();
                Assert.Equal(1, requests);
                Assert.False(store.Contains(PlaketteConversion.ImporterId, NiceLabelLabelImporter.ZipPasswordKey));

                window.ShowPage("einstellungen");
                Dispatcher.UIThread.RunJobs();
                var page = (SettingsPage)window.PageFor("einstellungen");
                Assert.Contains(page.GetLogicalDescendants().OfType<TextBlock>(), t => t.Text == ImportPasswordStrings.ImportPassword_Settings_Session);
                Click(page.GetLogicalDescendants().OfType<Button>().First(b => Equals(b.Tag, "nlblPasswordDelete")));
                Assert.Contains(page.GetLogicalDescendants().OfType<TextBlock>(), t => t.Text == ImportPasswordStrings.ImportPassword_Settings_None);

                // Danach fragt Plakette wieder
                state.NewDocument();
                state.OpenFile(path);
                Dispatcher.UIThread.RunJobs();
                Assert.Equal(2, requests);
            }
            finally
            {
                window.CloseDiscarding();
            }
        }));
    }

    [Fact]
    public void Einstellungen_aendern_und_loeschen_das_gemerkte_Passwort()
    {
        With(store => UiSession.Run(() =>
        {
            using var state = AppState.OpenDemo(strict: false);
            var window = new MainWindow(state);
            window.Show();
            try
            {
                window.ShowPage("einstellungen");
                Dispatcher.UIThread.RunJobs();
                var page = (SettingsPage)window.PageFor("einstellungen");
                var box = page.GetLogicalDescendants().OfType<TextBox>().First(b => Equals(b.Tag, "nlblPassword"));
                Assert.Equal('•', box.PasswordChar);

                // Leeres Feld: ein Hinweis statt stillschweigend nichts
                var notices = new List<string>();
                state.Notice += (_, text) => notices.Add(text);
                Click(page.GetLogicalDescendants().OfType<Button>().First(b => Equals(b.Tag, "nlblPasswordSave")));
                Assert.Contains(ImportPasswordStrings.ImportPassword_Settings_Empty, notices);
                Assert.False(store.Contains(PlaketteConversion.ImporterId, NiceLabelLabelImporter.ZipPasswordKey));

                box.Text = "neues-Passwort-1";
                Click(page.GetLogicalDescendants().OfType<Button>().First(b => Equals(b.Tag, "nlblPasswordSave")));
                Assert.Equal("", box.Text);
                Assert.True(NiceLabelTestFiles.HasPassword(store, "neues-Passwort-1"));
                Assert.Contains(page.GetLogicalDescendants().OfType<TextBlock>(), t => t.Text == ImportPasswordStrings.ImportPassword_Settings_Stored);
                Assert.DoesNotContain(page.GetLogicalDescendants().OfType<TextBlock>(), t => t.Text?.Contains("neues-Passwort-1", StringComparison.Ordinal) == true);

                Click(page.GetLogicalDescendants().OfType<Button>().First(b => Equals(b.Tag, "nlblPasswordDelete")));
                Assert.False(store.Contains(PlaketteConversion.ImporterId, NiceLabelLabelImporter.ZipPasswordKey));
                Assert.Contains(page.GetLogicalDescendants().OfType<TextBlock>(), t => t.Text == ImportPasswordStrings.ImportPassword_Settings_None);
            }
            finally
            {
                window.CloseDiscarding();
            }
        }));
    }

    [Fact]
    public void Allgemeines_Ueberschreiben_ersetzt_das_Passwort_dieses_Laufs()
    {
        var path = NiceLabelTestFiles.Container(_temp.File("alt.nlbl"));
        With(store => UiSession.Run(() =>
        {
            using var state = AppState.OpenDemo(strict: false);
            var window = new MainWindow(state);
            window.Show();
            try
            {
                var requests = 0;
                state.AskImportPassword = _ => { requests++; return Task.FromResult<ImportPasswordAnswer?>(new(NiceLabelTestFiles.TestPassword, false)); };
                state.OpenFile(path);
                Dispatcher.UIThread.RunJobs();
                Assert.Equal(1, requests);
                Assert.True(state.HasSessionSecret(PlaketteConversion.ImporterId, NiceLabelLabelImporter.ZipPasswordKey));

                window.ShowPage("einstellungen");
                Dispatcher.UIThread.RunJobs();
                var page = (SettingsPage)window.PageFor("einstellungen");
                Assert.Contains(page.GetLogicalDescendants().OfType<TextBlock>(), t => t.Text == ImportPasswordStrings.ImportPassword_Settings_Session);
                var controls = page.GetLogicalDescendants().ToList();
                var module = controls.OfType<ComboBox>().First(c => c.Items.OfType<ComboBoxItem>().Any(i => Equals(i.Tag, PlaketteConversion.ImporterId)));
                module.SelectedItem = module.Items.OfType<ComboBoxItem>().First(i => Equals(i.Tag, PlaketteConversion.ImporterId));
                controls.OfType<TextBox>().Single(t => Equals(t.Tag, "secretKey")).Text = NiceLabelLabelImporter.ZipPasswordKey;
                controls.OfType<TextBox>().Single(t => Equals(t.Tag, "secretValue")).Text = "anders-1";
                Click(controls.OfType<Button>().Single(b => Equals(b.Tag, "secretSave")));
                Dispatcher.UIThread.RunJobs();

                // Der gespeicherte Wert gilt sofort, das Passwort dieses Laufs nicht mehr; die Anzeige folgt
                Assert.True(NiceLabelTestFiles.HasPassword(store, "anders-1"));
                Assert.False(state.HasSessionSecret(PlaketteConversion.ImporterId, NiceLabelLabelImporter.ZipPasswordKey));
                Assert.Contains(page.GetLogicalDescendants().OfType<TextBlock>(), t => t.Text == ImportPasswordStrings.ImportPassword_Settings_Stored);

                // Der nächste Import nimmt den neuen (hier falschen) Wert und fragt deshalb wieder
                state.NewDocument();
                state.OpenFile(path);
                Dispatcher.UIThread.RunJobs();
                Assert.Equal(2, requests);
            }
            finally
            {
                window.CloseDiscarding();
            }
        }));
    }
}
