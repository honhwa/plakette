// SPDX-License-Identifier: MIT
using System.Reflection;
using Avalonia.Threading;
using Plakette.Core.Model;
using Plakette.UI;
using Plakette.UI.Pages;

namespace Plakette.Tests.Ui;

/// <summary>
/// Die Seiten Designer, Drucken und Drucker hören nur auf den Zustand, solange sie im Baum hängen: Lösen meldet ab,
/// Anhängen meldet wieder an (genau einmal) und holt Verpasstes nach.
/// </summary>
public sealed class PageSubscriptionUiTests
{
    private static readonly string[] Events = ["DocumentChanged", "SettingsChanged", "UndoRequested", "RedoRequested", "Notice"];

    /// <summary>Wie oft hört <paramref name="listener"/> (die Seite oder ihr Designer-Arbeitsstand) auf ein Ereignis des Zustands?</summary>
    private static int Listening(AppState state, object listener)
    {
        int count = 0;
        foreach (var name in Events)
        {
            var field = typeof(AppState).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!;
            if (field.GetValue(state) is Delegate handler)
                count += handler.GetInvocationList().Count(d => ReferenceEquals(d.Target, listener));
        }
        return count;
    }

    [Fact]
    public void Seiten_melden_sich_beim_Loesen_ab_und_beim_Anhaengen_genau_einmal_wieder_an()
    {
        UiSession.Run(() =>
        {
            var state = AppState.OpenDemo(strict: true);
            using var owner = state;
            var window = new MainWindow(state);
            window.Show();
            var designer = (DesignerPage)window.PageFor("designer");
            var print = (PrintPage)window.PageFor("drucken");
            var printers = (PrintersPage)window.PageFor("drucker");
            try
            {
                foreach (var (slug, page) in new (string, object)[] { ("designer", designer), ("drucken", print), ("drucker", printers) })
                {
                    window.ShowPage(slug);
                    Dispatcher.UIThread.RunJobs();
                    int attached = Listening(state, page);
                    Assert.True(attached > 0, slug);

                    // Andere Seite: gelöst, keine Abos mehr; zurück: dieselben Abos wie vorher, nicht doppelt
                    window.ShowPage("info");
                    Dispatcher.UIThread.RunJobs();
                    Assert.Equal(0, Listening(state, page));
                    window.ShowPage(slug);
                    Dispatcher.UIThread.RunJobs();
                    Assert.Equal(attached, Listening(state, page));
                }

                // Etikett gewechselt, während Designer und Drucken gelöst waren: beim Anhängen erkannt
                Assert.Equal(0, Listening(state, designer.Session));
                window.ShowPage("designer");
                Dispatcher.UIThread.RunJobs();
                Assert.Equal(1, Listening(state, designer.Session));
                designer.Session.Nudge(1, 0, fine: false);
                designer.Session.Select([state.Document.Items[1].Id]);
                designer.Session.Nudge(1, 0, fine: false);
                Assert.True(designer.Session.History.CanUndo);
                window.ShowPage("info");
                Dispatcher.UIThread.RunJobs();
                Assert.Equal(0, Listening(state, designer.Session));
                state.NewDocument(new LabelSetup { WidthMm = 60, HeightMm = 30 });
                window.ShowPage("designer");
                Dispatcher.UIThread.RunJobs();
                Assert.Same(state.Document, designer.Session.Document);
                Assert.False(designer.Session.History.CanUndo); // Rückgängig gilt nicht über Etikettengrenzen
                Assert.Empty(designer.Session.Selection);
            }
            finally
            {
                window.CloseDiscarding();
            }

            // Fenster zu: keine Seite hängt mehr am Zustand
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(0, Listening(state, designer));
            Assert.Equal(0, Listening(state, designer.Session));
            Assert.Equal(0, Listening(state, print));
            Assert.Equal(0, Listening(state, printers));
        });
    }

    [Fact]
    public void Nie_gezeigter_Designer_haelt_den_Zustand_nicht_fest()
    {
        UiSession.Run(() =>
        {
            var state = AppState.OpenDemo(strict: true);
            using var owner = state;
            var window = new MainWindow(state);
            window.Show();
            var designer = (DesignerPage)window.PageFor("designer");
            try
            {
                // Start, dann Drucken – der Designer kommt nie in den Baum und hört deshalb auch nicht zu
                Dispatcher.UIThread.RunJobs();
                Assert.Equal(0, Listening(state, designer));
                Assert.Equal(0, Listening(state, designer.Session));
                window.ShowPage("drucken");
                Dispatcher.UIThread.RunJobs();
                Assert.Equal(0, Listening(state, designer.Session));

                // Inzwischen ein anderes Etikett: beim ersten Zeigen holt der Designer es nach
                state.NewDocument(new LabelSetup { WidthMm = 60, HeightMm = 30 });
                window.ShowPage("designer");
                Dispatcher.UIThread.RunJobs();
                Assert.Equal(1, Listening(state, designer.Session));
                Assert.Same(state.Document, designer.Session.Document);
                Assert.False(designer.Session.History.CanUndo);
                window.ShowPage("drucken");
                Dispatcher.UIThread.RunJobs();
            }
            finally
            {
                window.CloseDiscarding();
            }

            Dispatcher.UIThread.RunJobs();
            Assert.Equal(0, Listening(state, designer));
            Assert.Equal(0, Listening(state, designer.Session));
        });
    }

    [Fact]
    public void Fenster_zu_ohne_den_Designer_je_zu_zeigen_laesst_keine_Abos_zurueck()
    {
        UiSession.Run(() =>
        {
            var state = AppState.OpenDemo(strict: true);
            using var owner = state;
            var window = new MainWindow(state);
            window.Show();
            var designer = (DesignerPage)window.PageFor("designer");
            var printers = (PrintersPage)window.PageFor("drucker");
            try
            {
                window.ShowPage("drucken");
                Dispatcher.UIThread.RunJobs();
            }
            finally
            {
                window.CloseDiscarding();
            }

            Dispatcher.UIThread.RunJobs();
            Assert.Equal(0, Listening(state, designer));
            Assert.Equal(0, Listening(state, designer.Session));
            Assert.Equal(0, Listening(state, printers));
        });
    }
}
