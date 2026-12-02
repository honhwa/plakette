// SPDX-License-Identifier: MIT
using System.Text.Json.Nodes;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Plakette.Core.Extensibility;
using Plakette.Core.Format;
using Plakette.Core.Library;
using Plakette.Core.Model;
using Plakette.Core.Settings;
using Plakette.Core.Settings.Policies;
using Plakette.Tests.TestSupport;
using Plakette.UI;
using Plakette.UI.Library;
using Plakette.UI.Pages;

namespace Plakette.Tests.Ui;

/// <summary>
/// B14 in der Oberfläche: Seite Bibliothek, Sperre im Designer (nicht ausgecheckt, Kennwort, Betriebsart), Einchecken,
/// Vergleich, Konsole, Einstellungen und Seite Start.
/// </summary>
public sealed class LibraryUiTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose() => _temp.Dispose();

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private static Button ButtonWithText(Control root, string text) =>
        root.GetLogicalDescendants().OfType<Button>().First(b => Equals(b.Tag, text) || b.GetLogicalDescendants().OfType<TextBlock>().Any(t => t.Text == text));

    private string Root => _temp.File("bib");

    /// <summary>Zustand mit einer Bibliothek (zwei Vorlagen) in den Einstellungen.</summary>
    private AppState State(SettingsLayers? layers = null)
    {
        var library = TemplateLibrary.Create(Root, LibraryUser.Current());
        foreach (var name in new[] { "Versand/Paket", "Lager/Regal" })
        {
            var document = new LabelDocument { Setup = { WidthMm = 50, HeightMm = 25 } };
            document.Items.Add(new TextItem { Id = "titel001", Name = "Titel", Content = name, X = 2, Y = 2 });
            if (!File.Exists(library.FullPath(name))) library.Add(name, LabelFile.SerializeToUtf8(document), "erste");
        }
        var state = AppState.OpenWith(_temp.File("einstellungen.json"), layers);
        state.UpdateSettings(s => s with { LibraryFolders = [Root] });
        return state;
    }

    private static MainWindow Show(AppState state)
    {
        var window = new MainWindow(state) { Width = 1400, Height = 900 };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    [Fact]
    public void Seite_Bibliothek_listet_sucht_und_oeffnet_ausgecheckt_zum_Bearbeiten()
    {
        UiSession.Run(async () =>
        {
            using var state = State();
            var window = Show(state);
            try
            {
                window.ShowPage("bibliothek");
                Dispatcher.UIThread.RunJobs();
                var page = (LibraryPage)window.PageFor("bibliothek");
                Assert.Equal(2, page.Entries.Count);
                page.SetSearch("regal");
                Dispatcher.UIThread.RunJobs();
                Assert.Equal("Lager/Regal.plakette", Assert.Single(page.Entries).Path);
                page.SetSearch("");
                Dispatcher.UIThread.RunJobs();

                page.Select("Versand/Paket.plakette");
                Assert.NotNull(page.SelectedEntry);
                await page.OpenAsync(page.SelectedEntry!, checkOut: true);
                Dispatcher.UIThread.RunJobs();

                Assert.Equal("designer", window.CurrentSlug);
                Assert.Equal(EditLockReason.None, state.EditLock);
                var designer = (DesignerPage)window.PageFor("designer");
                Assert.False(designer.LockBanner.IsVisible);

                // Ändern, speichern, einchecken mit Kommentar (UI-936)
                designer.Session.Edit(d => ((TextItem)d.Items[0]).Content = "Neu");
                Assert.True(state.CheckInCurrent("geändert"));
                var library = state.OpenLibrary(Root);
                var entry = library.Get("Versand/Paket");
                Assert.Equal(2, entry.Latest!.Number);
                Assert.Equal("geändert", entry.Latest.Comment);
                Assert.Null(entry.CheckOut);
                // Danach ist die Vorlage wieder schreibgeschützt
                Assert.Equal(EditLockReason.NotCheckedOut, state.EditLock);
                Dispatcher.UIThread.RunJobs();
                Assert.True(designer.LockBanner.IsVisible);
            }
            finally
            {
                window.CloseDiscarding();
            }
        });
    }

    [Fact]
    public void Nicht_ausgecheckte_Vorlage_ist_schreibgeschuetzt_bis_zum_Auschecken()
    {
        UiSession.Run(() =>
        {
            using var state = State();
            var window = Show(state);
            var notices = new List<string>();
            state.Notice += (_, text) => notices.Add(text);
            try
            {
                var library = state.OpenLibrary(Root);
                Assert.True(state.OpenFile(library.FullPath("Lager/Regal.plakette")));
                window.ShowPage("designer");
                Dispatcher.UIThread.RunJobs();
                var designer = (DesignerPage)window.PageFor("designer");

                Assert.Equal(EditLockReason.NotCheckedOut, state.EditLock);
                Assert.True(designer.LockBanner.IsVisible);
                Assert.False(designer.BodyGrid.IsEnabled);
                // Speichern verweigert (UI-018), mit Meldung
                Assert.False(state.SaveTo(library.FullPath("Lager/Regal.plakette")));
                Assert.Contains(notices, n => n.Contains("auschecken", StringComparison.OrdinalIgnoreCase));

                // Ein Kollege hat sie ausgecheckt: kein Auschecken-Knopf, Meldung mit Name
                Click(ButtonWithText(designer.LockBanner, Core.Resources.LibraryStrings.Library_Ui_CheckOut));
                Dispatcher.UIThread.RunJobs();
                Assert.Equal(EditLockReason.None, state.EditLock);
                Assert.False(designer.LockBanner.IsVisible);
                Assert.True(designer.BodyGrid.IsEnabled);
                Assert.True(state.SaveTo(library.FullPath("Lager/Regal.plakette")));

                var other = TemplateLibrary.Open(Root, new LibraryUser("kollege", "anderer-pc"));
                Assert.Equal(LibraryErrorKind.Locked, Assert.Throws<LibraryException>(() => other.CheckOut("Lager/Regal")).Kind);
                state.DiscardCheckOutCurrent();
                other.CheckOut("Lager/Regal");
                state.RefreshLibraryItem();
                Dispatcher.UIThread.RunJobs();
                Assert.Equal(EditLockReason.CheckedOutByOther, state.EditLock);
                Assert.Contains("kollege", ((TextBlock)designer.LockBanner.GetLogicalDescendants().OfType<TextBlock>().First(t => Equals(t.Tag, "lockText"))).Text);
            }
            finally
            {
                window.CloseDiscarding();
            }
        });
    }

    [Fact]
    public void Kennwortschutz_sperrt_den_Designer_bis_zum_Entsperren_und_Rueckgaengig_hebt_ihn_auf()
    {
        UiSession.Run(() =>
        {
            using var state = AppState.OpenWith(_temp.File("einstellungen.json"));
            var window = Show(state);
            try
            {
                window.ShowPage("designer");
                Dispatcher.UIThread.RunJobs();
                var designer = (DesignerPage)window.PageFor("designer");
                state.Protect("Geheim");
                Dispatcher.UIThread.RunJobs();
                Assert.NotNull(state.Document.Protection);
                Assert.Equal(EditLockReason.None, state.EditLock);
                var path = _temp.File("geschuetzt.plakette");
                Assert.True(state.SaveTo(path));
                Assert.DoesNotContain("Geheim", File.ReadAllText(path));

                // Erneut öffnen: gesperrt (UI-016, UI-431), Entsperren mit Kennwort (UI-866/867)
                Assert.True(state.OpenFile(path));
                Dispatcher.UIThread.RunJobs();
                Assert.Equal(EditLockReason.Protected, state.EditLock);
                Assert.True(designer.LockBanner.IsVisible);
                ButtonWithText(designer.LockBanner, Core.Resources.LibraryStrings.Library_Unlock_Button);
                Assert.False(state.TryUnlock("falsch"));
                Assert.True(state.TryUnlock("Geheim"));
                Dispatcher.UIThread.RunJobs();
                Assert.False(designer.LockBanner.IsVisible);
                state.Relock();
                Assert.Equal(EditLockReason.Protected, state.EditLock);
                // Gesperrt: Rückgängig ändert nichts
                state.RequestUndo();
                Assert.NotNull(state.Document.Protection);
                Assert.True(state.TryUnlock("Geheim"));

                // Schutz aufheben ist ein Schritt mit Rückgängig
                state.Unprotect();
                Assert.Null(state.Document.Protection);
                designer.Session.Undo();
                Assert.NotNull(state.Document.Protection);
            }
            finally
            {
                window.CloseDiscarding();
            }
        });
    }

    [Fact]
    public void Nur_drucken_blendet_den_Designer_aus_und_ohne_Speichern_verweigert_das_Speichern()
    {
        UiSession.Run(() =>
        {
            using var state = AppState.OpenWith(_temp.File("einstellungen.json"));
            var window = Show(state);
            try
            {
                state.UpdateSettings(s => s with { OperatorMode = OperatorMode.PrintOnly });
                Dispatcher.UIThread.RunJobs();
                var nav = window.GetLogicalDescendants().OfType<NavButton>().First(n => n.Name == "NavDesigner");
                Assert.False(nav.IsVisible);
                window.ShowPage("designer");
                Dispatcher.UIThread.RunJobs();
                Assert.Equal("drucken", window.CurrentSlug);
                Assert.False(state.SaveTo(_temp.File("a.plakette")));

                state.UpdateSettings(s => s with { OperatorMode = OperatorMode.NoSave });
                Dispatcher.UIThread.RunJobs();
                Assert.True(nav.IsVisible);
                Assert.Equal(EditLockReason.None, state.EditLock);
                Assert.False(state.SaveTo(_temp.File("a.plakette")));
                Assert.False(File.Exists(_temp.File("a.plakette")));

                state.UpdateSettings(s => s with { OperatorMode = OperatorMode.ReadOnly });
                window.ShowPage("designer");
                Dispatcher.UIThread.RunJobs();
                var designer = (DesignerPage)window.PageFor("designer");
                Assert.Equal(EditLockReason.Operator, state.EditLock);
                Assert.True(designer.LockBanner.IsVisible);
                // Verkleinerte Leiste: Drucken bleibt (UI-015)
                Click(ButtonWithText(designer.LockBanner, Core.Resources.Strings.App_Nav_Print));
                Dispatcher.UIThread.RunJobs();
                Assert.Equal("drucken", window.CurrentSlug);
            }
            finally
            {
                window.CloseDiscarding();
            }
        });
    }

    [Fact]
    public void Richtlinie_erzwingt_die_Betriebsart_auf_der_Seite_Einstellungen()
    {
        UiSession.Run(() =>
        {
            var layers = SettingsLayers.Load([], [new FixedSettingsSource("test", new JsonObject { ["operator.mode"] = "ReadOnly" })]);
            using var state = AppState.OpenWith(_temp.File("einstellungen.json"), layers);
            var window = Show(state);
            try
            {
                Assert.Equal(OperatorMode.ReadOnly, state.Settings.OperatorMode);
                state.UpdateSettings(s => s with { OperatorMode = OperatorMode.Full });
                Assert.Equal(OperatorMode.ReadOnly, state.Settings.OperatorMode);
                window.ShowPage("einstellungen");
                Dispatcher.UIThread.RunJobs();
                var page = (SettingsPage)window.PageFor("einstellungen");
                var mode = page.GetLogicalDescendants().OfType<ComboBox>().First(c => Equals(c.Tag, nameof(PlaketteSettings.OperatorMode)));
                Assert.False(mode.IsEnabled);
                Assert.Contains(page.GetLogicalDescendants().OfType<CheckBox>(), c => Equals(c.Tag, nameof(PlaketteSettings.LibraryRequireCheckOut)));
            }
            finally
            {
                window.CloseDiscarding();
            }
        });
    }

    [Fact]
    public void Verlauf_Vergleich_Zurueckrollen_Freigabe_und_Papierkorb_auf_der_Seite()
    {
        UiSession.Run(async () =>
        {
            using var state = State();
            var library = state.OpenLibrary(Root);
            var changed = LabelFile.Load(library.FullPath("Versand/Paket.plakette"));
            ((TextItem)changed.Items[0]).Content = "zweite Fassung";
            library.Commit("Versand/Paket", LabelFile.SerializeToUtf8(changed), "zwei");
            var window = Show(state);
            try
            {
                window.ShowPage("bibliothek");
                Dispatcher.UIThread.RunJobs();
                var page = (LibraryPage)window.PageFor("bibliothek");
                // UX-013: Bei der Freigabe fragt die Seite nach dem Anmeldenamen – die Antwort ist er selbst
                page.AskText = (_, label, initial) => Task.FromResult<string?>(label.Contains(Core.Production.Signature.CurrentUser(), StringComparison.Ordinal)
                    ? Core.Production.Signature.CurrentUser() : string.IsNullOrEmpty(initial) ? "Kommentar" : initial);
                page.Confirm = (_, _) => Task.FromResult(true);
                page.ShowComparison = (_, _) => Task.CompletedTask;
                page.DesktopFolder = _temp.Path;
                page.Select("Versand/Paket.plakette");

                // Vergleich zweier Versionen: Bild- und Eigenschaftsdiff
                page.SelectVersions(1, 2);
                await page.CompareAsync(page.SelectedEntry!);
                Assert.NotNull(page.LastComparison);
                Assert.Contains(page.LastComparison!.Changes, c => c.After == "zweite Fassung");
                Assert.False(page.LastComparison.Image!.Same);
                var view = LibraryDialogs.ComparisonView(page.LastComparison, () => { });
                Assert.NotEmpty(view.GetLogicalDescendants().OfType<ListBox>().Single(l => Equals(l.Tag, "changes")).Items);

                // Zurückrollen auf Version 1
                page.SelectVersions(1);
                await page.RollbackAsync(page.SelectedEntry!);
                Dispatcher.UIThread.RunJobs();
                Assert.Equal(3, library.Get("Versand/Paket").Latest!.Number);

                // Freigeben mit Name und Zeit
                page.Select("Versand/Paket.plakette");
                await page.ApproveAsync(page.SelectedEntry!);
                Assert.True(library.Get("Versand/Paket").LatestApproved);
                Assert.Contains(LibraryUser.Current().Name, LibraryDialogs.HistoryText(library.Get("Versand/Paket"), library.Approvals("Versand/Paket")));

                // Version öffnen: neues, unbenanntes Etikett
                page.Select("Versand/Paket.plakette");
                page.OpenVersion(page.SelectedEntry!, 2);
                Assert.Null(state.DocumentPath);
                Assert.Equal("zweite Fassung", ((TextItem)state.Document.Items[0]).Content);

                // Verknüpfung zum Drucken
                page.Select("Versand/Paket.plakette");
                page.CreateShortcut(page.SelectedEntry!);
                Assert.Single(Directory.GetFiles(_temp.Path, "*" + PrintShortcut.Extension(PrintShortcut.ForThisSystem)));

                // Papierkorb
                window.ShowPage("bibliothek");
                Dispatcher.UIThread.RunJobs();
                page.Select("Lager/Regal.plakette");
                Click(ButtonWithText(page, Core.Resources.LibraryStrings.Library_Ui_Delete));
                Dispatcher.UIThread.RunJobs();
                Assert.Single(page.Entries);
                page.ShowTrash(true);
                Dispatcher.UIThread.RunJobs();
                Assert.Single(page.TrashEntries);
            }
            finally
            {
                window.CloseDiscarding();
            }
        });
    }

    [Fact]
    public void Konsole_aendert_das_Etikett_als_Schritt_mit_Rueckgaengig()
    {
        UiSession.Run(() =>
        {
            using var state = AppState.OpenWith(_temp.File("einstellungen.json"));
            var window = Show(state);
            try
            {
                window.ShowPage("designer");
                Dispatcher.UIThread.RunJobs();
                var designer = (DesignerPage)window.PageFor("designer");
                int before = state.Document.Items.Count;
                var answer = LibraryDialogs.Run(state, "add text Hallo");
                Assert.Equal(before + 1, state.Document.Items.Count);
                Assert.Contains(state.Document.Items.Last().Id, answer);
                Assert.True(state.IsDirty);
                designer.Session.Undo();
                Assert.Equal(before, state.Document.Items.Count);
                Assert.NotEmpty(LibraryDialogs.Run(state, "help"));
                var console = LibraryDialogs.ConsoleView(state);
                Assert.Contains(console.GetLogicalDescendants().OfType<TextBox>(), t => Equals(t.Tag, "input"));
            }
            finally
            {
                window.CloseDiscarding();
            }
        });
    }

    [Fact]
    public void Seite_Start_bietet_Bibliothek_und_Umwandlung_alter_Vorlagen()
    {
        UiSession.Run(() =>
        {
            using var state = State();
            var window = Show(state);
            try
            {
                var start = (StartPage)window.PageFor("start");
                Click(ButtonWithText(start, Core.Resources.LibraryStrings.Library_Start_OpenButton));
                Dispatcher.UIThread.RunJobs();
                Assert.Equal("bibliothek", window.CurrentSlug);

                Directory.CreateDirectory(_temp.File("alt"));
                File.WriteAllText(_temp.File("alt", "a.sample"), "SAMPLE\ntext:alt\n");
                var catalog = new ModuleCatalog();
                catalog.AddImporter(new Plakette.Import.Sample.SampleImporter());
                var results = MigrationDialog.Convert(state, catalog, _temp.File("alt"), Root, recursive: true, overwrite: false);
                Assert.Null(Assert.Single(results).Error);
                Assert.Equal(LibraryVersionKind.Import, state.OpenLibrary(Root).Get("alt/a").Latest!.Kind);
            }
            finally
            {
                window.CloseDiscarding();
            }
        });
    }
}
