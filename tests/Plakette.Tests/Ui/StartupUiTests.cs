// SPDX-License-Identifier: MIT
using Avalonia.Threading;
using Plakette.Core.Format;
using Plakette.Core.Model;
using Plakette.Tests.TestSupport;
using Plakette.UI;

namespace Plakette.Tests.Ui;

/// <summary>
/// Start mit Etikett (Spezifikation §9.1 „plakette datei.plakette öffnet die Datei“, §9.3 „Beim Start zuletzt
/// geöffnetes Etikett laden“): <see cref="AppState.OpenOnStart"/> und die Seite, mit der das Fenster beginnt.
/// </summary>
public sealed class StartupUiTests
{
    /// <summary>Speichert ein kleines Etikett mit einem Text nach <paramref name="path"/>.</summary>
    private static void SaveLabel(string path, string content = "Vom Start")
    {
        var doc = new LabelDocument { Setup = { WidthMm = 40, HeightMm = 20 } };
        doc.Items.Add(new TextItem { Name = "Zeile", Content = content, X = 1, Y = 1 });
        LabelFile.Save(doc, path);
    }

    [Fact]
    public void Datei_aus_der_Befehlszeile_wird_geladen_und_das_Fenster_zeigt_den_Designer()
    {
        using var temp = new TempFolder();
        var path = temp.File("start.plakette");
        SaveLabel(path);
        UiSession.Run(() =>
        {
            using var state = AppState.OpenDemo(strict: false);
            state.OpenOnStart(path);

            var text = Assert.IsType<TextItem>(Assert.Single(state.Document.Items));
            Assert.Equal("Vom Start", text.Content);
            Assert.Equal(Path.GetFullPath(path), state.DocumentPath);
            Assert.False(state.IsDirty);
            Assert.Null(state.StartupProblem);
            Assert.Equal(Path.GetFullPath(path), state.Settings.RecentFiles.FirstOrDefault());

            var window = new MainWindow(state);
            window.ShowStartDocument();
            window.Show();
            try
            {
                Dispatcher.UIThread.RunJobs();
                Assert.Equal("designer", window.CurrentSlug);
                Assert.Equal("Plakette – Demo – start.plakette", window.Title);
                Assert.False(window.InfoBar.IsVisible);
            }
            finally
            {
                window.CloseDiscarding();
            }
        });
    }

    [Fact]
    public void Fehlende_Datei_wird_nach_dem_Oeffnen_des_Fensters_gemeldet()
    {
        using var temp = new TempFolder();
        var path = temp.File("fehlt.plakette");
        UiSession.Run(() =>
        {
            using var state = AppState.OpenDemo(strict: false);
            var before = state.Document;
            state.OpenOnStart(path);

            Assert.Same(before, state.Document);
            Assert.Null(state.DocumentPath);
            Assert.NotNull(state.StartupProblem);
            Assert.Contains("fehlt.plakette", state.StartupProblem);

            var window = new MainWindow(state);
            window.ShowStartDocument();
            window.Show();
            try
            {
                Dispatcher.UIThread.RunJobs();
                Assert.Equal("start", window.CurrentSlug);
                Assert.True(window.InfoBar.IsVisible);
                Assert.Equal(state.StartupProblem, window.InfoText.Text);
            }
            finally
            {
                window.CloseDiscarding();
            }
        });
    }

    [Fact]
    public void Kaputte_Datei_wird_als_Startproblem_gemeldet()
    {
        using var temp = new TempFolder();
        var path = temp.File("kaputt.plakette");
        File.WriteAllText(path, "{ kein JSON");
        UiSession.Run(() =>
        {
            using var state = AppState.OpenDemo(strict: false);
            state.OpenOnStart(path);

            Assert.Null(state.DocumentPath);
            Assert.NotNull(state.StartupProblem);
            Assert.Contains("kaputt.plakette", state.StartupProblem);
        });
    }

    [Fact]
    public void Mit_Einstellung_wird_die_zuletzt_verwendete_Datei_geladen()
    {
        using var temp = new TempFolder();
        var path = temp.File("zuletzt.plakette");
        SaveLabel(path, "Zuletzt");
        UiSession.Run(() =>
        {
            using var state = AppState.OpenDemo(strict: false);
            state.UpdateSettings(s => s with { OpenLastOnStart = true, RecentFiles = [path] });
            state.OpenOnStart(null);

            Assert.Equal(Path.GetFullPath(path), state.DocumentPath);
            Assert.Equal("Zuletzt", Assert.IsType<TextItem>(Assert.Single(state.Document.Items)).Content);
            Assert.False(state.IsDirty);
            Assert.Null(state.StartupProblem);
        });
    }

    [Fact]
    public void Ohne_Einstellung_bleibt_das_neue_Etikett_und_die_Startseite()
    {
        using var temp = new TempFolder();
        var path = temp.File("zuletzt.plakette");
        SaveLabel(path, "Zuletzt");
        UiSession.Run(() =>
        {
            using var state = AppState.OpenDemo(strict: false);
            state.UpdateSettings(s => s with { OpenLastOnStart = false, RecentFiles = [path] });
            var before = state.Document;
            state.OpenOnStart(null);

            Assert.Same(before, state.Document);
            Assert.Null(state.DocumentPath);
            Assert.Null(state.StartupProblem);

            var window = new MainWindow(state);
            window.ShowStartDocument();
            window.Show();
            try
            {
                Assert.Equal("start", window.CurrentSlug);
            }
            finally
            {
                window.CloseDiscarding();
            }
        });
    }

    [Fact]
    public void Eine_nicht_mehr_vorhandene_zuletzt_verwendete_Datei_wird_still_uebergangen()
    {
        using var temp = new TempFolder();
        var path = temp.File("weg.plakette");
        UiSession.Run(() =>
        {
            using var state = AppState.OpenDemo(strict: false);
            state.UpdateSettings(s => s with { OpenLastOnStart = true, RecentFiles = [path] });
            state.OpenOnStart(null);

            Assert.Null(state.DocumentPath);
            Assert.Null(state.StartupProblem);
        });
    }
}
