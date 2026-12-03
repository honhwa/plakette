// SPDX-License-Identifier: MIT
using System.Globalization;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Plakette.Core.Resources;
using Plakette.UI;
using Plakette.UI.Library;
using Plakette.UI.Options;
using Plakette.UI.Pages;

namespace Plakette.Tests.Ui;

/// <summary>
/// Suche in den Einstellungen (Strg+F, macOS ⌘F): filtert alle Bereiche nach Titel, Beschreibung, Name der Einstellung,
/// Kurzname der Richtlinie, Synonymen und den englischen Texten; Esc leert. Dazu die Primärtaste je Plattform.
/// </summary>
public sealed class SettingsSearchUiTests
{
    private static RawInputModifiers Command => OperatingSystem.IsMacOS() ? RawInputModifiers.Meta : RawInputModifiers.Control;

    private static void WithSettings(string language, Action<AppState, MainWindow, SettingsPage> test)
    {
        UiSession.Run(() =>
        {
            var previous = CultureInfo.CurrentUICulture;
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
            try
            {
                using var state = AppState.OpenDemo(strict: false);
                var window = new MainWindow(state) { Width = 1200, Height = 800 };
                window.Show();
                try
                {
                    window.ShowPage("einstellungen");
                    Dispatcher.UIThread.RunJobs();
                    test(state, window, (SettingsPage)window.PageFor("einstellungen"));
                }
                finally
                {
                    window.CloseDiscarding();
                }
            }
            finally
            {
                CultureInfo.CurrentUICulture = previous;
            }
        });
    }

    private static void Search(SettingsPage page, string text)
    {
        page.SearchBox.Text = text;
        Dispatcher.UIThread.RunJobs();
    }

    private static IEnumerable<string> HitHeaders(SettingsPage page) =>
        page.Search.Hits.OfType<SettingCard>().Select(c => c.Header);

    [Fact]
    public void Suche_filtert_Karten_und_klappt_Bereiche_ohne_Treffer_ein() => WithSettings("de", (state, window, page) =>
    {
        Search(page, "raster");
        Assert.Contains(PageStrings.Page_Settings_Snap, HitHeaders(page));
        Assert.Contains(PageStrings.Page_Settings_GridSize, HitHeaders(page));
        Assert.All(page.Search.Hits, hit => Assert.True(hit.IsVisible && hit.Classes.Contains(SettingsSearch.HitClass)));
        Assert.True(page.GridHeader.IsVisible);
        // Bereich ohne Treffer eingeklappt, Sprungmarken während der Suche aus
        Assert.False(page.FilesHeader.IsVisible);
        Assert.False(page.FolderCard.IsVisible);
        Assert.False(page.SectionLinks.IsVisible);
        Assert.False(page.NoMatchText.IsVisible);

        // Esc leert und zeigt wieder alles
        page.SearchBox.Focus();
        window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("", page.SearchBox.Text);
        Assert.True(page.FilesHeader.IsVisible);
        Assert.True(page.FolderCard.IsVisible);
        Assert.True(page.SectionLinks.IsVisible);
        Assert.DoesNotContain(SettingsSearch.HitClass, page.FolderCard.Classes);
    });

    [Fact]
    public void Suche_findet_Schluesselnamen_Richtlinien_Synonyme_und_Englisch() => WithSettings("de", (state, window, page) =>
    {
        // Kurzname der Richtlinie
        Search(page, "ai.allowPrint");
        Assert.Equal([LiveStrings.Live_Settings_AllowPrint], HitHeaders(page));
        // Name der Einstellung
        Search(page, "OpenLastOnStart");
        Assert.Equal([PageStrings.Page_Settings_OpenLast], HitHeaders(page));
        // Englisch als Rückfall in der deutschen Oberfläche
        Search(page, "snap to grid");
        Assert.Contains(PageStrings.Page_Settings_Snap, HitHeaders(page));
        // Synonym: Gitter → Raster; Groß-/Kleinschreibung und Umlaute egal
        Search(page, "GITTER");
        Assert.Contains(PageStrings.Page_Settings_Snap, HitHeaders(page));
        Search(page, "ubersetzung");
        Assert.Contains(PageStrings.Page_Settings_Language, HitHeaders(page));
        // Mehrere Wörter: alle müssen passen
        Search(page, "raster zoll");
        Assert.DoesNotContain(PageStrings.Page_Settings_Snap, HitHeaders(page));
    });

    [Fact]
    public void Ohne_Treffer_erscheint_ein_Hinweis() => WithSettings("en", (state, window, page) =>
    {
        Search(page, "xyzzy");
        Assert.Empty(page.Search.Hits);
        Assert.True(page.NoMatchText.IsVisible);
        Assert.Contains("xyzzy", page.NoMatchText.Text);
        Assert.False(page.GeneralHeader.IsVisible);
        Search(page, "");
        Assert.False(page.NoMatchText.IsVisible);
        Assert.True(page.GeneralHeader.IsVisible);
    });

    [Theory]
    [InlineData("de")]
    [InlineData("en")]
    [InlineData("es")]
    [InlineData("fr")]
    [InlineData("zh-Hans")]
    public void Primaertaste_F_fokussiert_das_Suchfeld(string language) => WithSettings(language, (state, window, page) =>
    {
        Assert.Contains(OperatingSystem.IsMacOS() ? "⌘F" : CanvasStrings.Canvas_Key_Ctrl + "+F", page.SearchBox.PlaceholderText);
        window.KeyPressQwerty(PhysicalKey.F, Command);
        Dispatcher.UIThread.RunJobs();
        Assert.True(page.SearchBox.IsFocused);
        // Jeder Bereich der Seite ist durchsuchbar: die Überschrift jedes Bereichs findet ihre Karten
        foreach (var title in page.Options.Sections.Select(s => s.Title).Take(6))
        {
            Search(page, title);
            Assert.NotEmpty(page.Search.Hits);
        }
    });

    [Fact]
    public void Primaertaste_F_fokussiert_die_Suche_der_Bibliothek_und_stoert_im_Designer_nicht() => UiSession.Run(() =>
    {
        using var state = AppState.OpenDemo(strict: false);
        var window = new MainWindow(state) { Width = 1200, Height = 800 };
        window.Show();
        try
        {
            window.ShowPage("bibliothek");
            Dispatcher.UIThread.RunJobs();
            var library = (LibraryPage)window.PageFor("bibliothek");
            window.KeyPressQwerty(PhysicalKey.F, Command);
            Dispatcher.UIThread.RunJobs();
            var focused = window.FocusManager!.GetFocusedElement() as TextBox;
            Assert.NotNull(focused);
            Assert.True(library.IsVisualAncestorOf(focused));
            Assert.Equal(LibraryStrings.Library_Ui_SearchHint, focused.PlaceholderText);

            window.ShowPage("designer");
            Dispatcher.UIThread.RunJobs();
            window.KeyPressQwerty(PhysicalKey.F, Command);
            Dispatcher.UIThread.RunJobs();
        }
        finally
        {
            window.CloseDiscarding();
        }
    });

    [Fact]
    public void Primaertaste_ist_unter_macOS_die_Befehlstaste()
    {
        Assert.Equal(KeyModifiers.Meta, Shortcuts.PrimaryFor(mac: true));
        Assert.Equal(KeyModifiers.Control, Shortcuts.PrimaryFor(mac: false));
        Assert.Equal("Cmd+C", Shortcuts.GestureFor(mac: true, "C"));
        Assert.Equal("Ctrl+C", Shortcuts.GestureFor(mac: false, "C"));
        Assert.Equal("⌘F", Shortcuts.DisplayFor(mac: true, "F"));
        // Das Menükürzel lässt sich lesen und hat unter macOS die Befehlstaste
        Assert.Equal(KeyModifiers.Meta, KeyGesture.Parse(Shortcuts.GestureFor(mac: true, "E")).KeyModifiers);
        Assert.Equal(Shortcuts.PrimaryFor(OperatingSystem.IsMacOS()), Shortcuts.Primary);
    }
}
