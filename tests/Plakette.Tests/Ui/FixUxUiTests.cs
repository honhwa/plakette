// SPDX-License-Identifier: MIT
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Plakette.Core.Forms;
using Plakette.Core.Format;
using Plakette.Core.Model;
using Plakette.Tests.TestSupport;
using Plakette.UI;
using Plakette.UI.Designer;
using Plakette.UI.Pages;

namespace Plakette.Tests.Ui;

/// <summary>
/// Befunde der Prüfung „Bedienung wie ein Kunde“ in der Oberfläche: lesbare Namen (UX-003), Vorlagen ohne Importmodul
/// (UX-006), eine Zeile Befehlsleiste (UX-005), F6 (UX-018), Druckstation (UX-016), Demo ohne Warnungen (UX-021) und die
/// Karten „Bedingung“ und „Beschreibung“ (B1-Nachtrag).
/// </summary>
public sealed class FixUxUiTests
{
    private static void With(Action<AppState, MainWindow, DesignerPage> test)
    {
        UiSession.Run(() =>
        {
            using var state = AppState.OpenDemo(strict: false);
            var window = new MainWindow(state) { Width = 1400, Height = 900 };
            window.Show();
            try
            {
                window.ShowPage("designer");
                Dispatcher.UIThread.RunJobs();
                test(state, window, (DesignerPage)window.PageFor("designer"));
            }
            finally
            {
                window.CloseDiscarding();
            }
        });
    }

    [Fact]
    public void Objekte_ohne_Namen_heissen_in_Liste_und_Pruefung_gleich_und_die_Datei_bleibt_unveraendert()
    {
        using var temp = new TempFolder();
        var path = temp.File("alt.plakette");
        var doc = new LabelDocument { Setup = { WidthMm = 60, HeightMm = 30 } };
        doc.Items.Add(new BarcodeItem { Symbology = Symbology.Ean8, Content = "abc", X = 2, Y = 2 });
        doc.Items.Add(new TextItem { Content = "Hallo", X = 2, Y = 20 });
        LabelFile.Save(doc, path);
        string before = File.ReadAllText(path);
        With((state, window, page) =>
        {
            Assert.True(state.OpenFile(path));
            Dispatcher.UIThread.RunJobs();
            var names = page.Tree.Rows.Select(r => page.Tree.RowOf(r.Tag)!.Name).ToList();
            Assert.Equal(["Text 1", "Barcode 1"], names);
            page.Check.RunNow(allRecords: false);
            var issue = Assert.Single(page.Check.List.Issues, i => i.ItemId == state.Document.Items[0].Id);
            Assert.Contains("Barcode 1", issue.Message, StringComparison.Ordinal);
            Assert.DoesNotContain(state.Document.Items[0].Id, issue.Message, StringComparison.Ordinal);
            Assert.False(state.IsDirty);
            Assert.True(state.SaveTo(temp.File("kopie.plakette")));
            Assert.Equal("", state.Document.Items[0].Name);
        });
        Assert.Equal(before, File.ReadAllText(path));
    }

    [Fact]
    public void Vorlagen_ohne_Importmodul_werden_klar_angesagt()
    {
        using var temp = new TempFolder();
        var path = temp.File("alt.nlbl");
        File.WriteAllText(path, "PK");
        With((state, window, page) =>
        {
            var notices = new List<string>();
            state.Notice += (_, text) => notices.Add(text);
            var document = state.Document;
            Assert.False(state.OpenFile(path));
            Assert.Same(document, state.Document);
            var notice = Assert.Single(notices);
            Assert.Contains("alt.nlbl", notice, StringComparison.Ordinal);
            Assert.Contains("Importmodul", notice, StringComparison.Ordinal);
        });
    }

    [Fact]
    public void Befehlsleiste_bleibt_eine_Zeile_und_das_Menue_enthaelt_die_uebrigen_Befehle()
    {
        With((state, window, page) =>
        {
            window.Width = 1000;
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            var bar = page.CommandPanel;
            Assert.NotEmpty(bar.Hidden);
            Assert.True(bar.MoreButton.Bounds.Width > 0);
            Assert.True(bar.Bounds.Height < 60);
            bar.MoreButton.Flyout!.ShowAt(bar.MoreButton);
            Dispatcher.UIThread.RunJobs();
            var menu = Assert.IsType<MenuFlyout>(bar.MoreButton.Flyout);
            Assert.NotEmpty(menu.Items.OfType<MenuItem>());
            menu.Hide();
        });
    }

    [Fact]
    public void F6_wechselt_zwischen_Liste_Flaeche_und_Eigenschaften()
    {
        With((state, window, page) =>
        {
            page.Session.Select([state.Document.Items[0].Id]);
            Dispatcher.UIThread.RunJobs();
            page.Canvas.Focus();
            window.KeyPressQwerty(PhysicalKey.F6, RawInputModifiers.None);
            var focused = window.FocusManager!.GetFocusedElement() as Avalonia.Visual;
            Assert.True(focused is not null && page.PropertyHost.IsVisualAncestorOf(focused), "Fokus nicht in den Eigenschaften");
            window.KeyPressQwerty(PhysicalKey.F6, RawInputModifiers.None);
            focused = window.FocusManager!.GetFocusedElement() as Avalonia.Visual;
            Assert.True(focused is not null && (ReferenceEquals(focused, page.ObjectList) || page.ObjectList.IsVisualAncestorOf(focused)), "Fokus nicht in der Objektliste");
        });
    }

    [Fact]
    public void Karten_Bedingung_und_Beschreibung_am_Objekt()
    {
        With((state, window, page) =>
        {
            var item = state.Document.Items[0];
            page.Session.Select([item.Id]);
            Dispatcher.UIThread.RunJobs();
            Assert.NotNull(page.Properties.Field<TextField>("Beschreibung"));
            var conditional = page.Properties.Field<CheckField>("Nur zeigen und drucken, wenn …")!;
            conditional.CheckBox.IsChecked = true;
            conditional.CheckBox.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            Assert.NotNull(item.Condition);
            Assert.NotNull(page.Properties.Field<TextField>("Formel (statt des Vergleichs)"));
        });
    }

    [Fact]
    public void Demo_zeigt_beim_Oeffnen_keine_Ruhezonen_Warnung()
    {
        With((state, window, page) =>
        {
            page.Check.RunNow(allRecords: false);
            Assert.DoesNotContain(page.Check.List.Issues, i => i.Code == "check.barcode.quietZone");
        });
    }

    [Fact]
    public void Druckstation_beginnt_mit_leerem_Scanfeld_und_nennt_Etiketten_und_Tasten()
    {
        var doc = new LabelDocument();
        doc.Variables.Add(new Core.Data.PromptVariable { Name = "Code", DefaultValue = "4006381333931", AskAtPrint = true });
        var form = BuiltInForms.CreatePrintStation(doc, null);
        var loaded = Assert.Single(form.Events, e => e.Event == FormEvents.Loaded);
        Assert.Contains(loaded.Actions, a => a.Type == FormActionTypes.SetVariable && a.Get("variable") == "Code" && a.Get("value") == "");
        Assert.Contains(form.Objects, o => o.Get("caption").Contains("F9", StringComparison.Ordinal));
        Assert.Contains(form.Objects, o => o.Get("caption").Contains("F10", StringComparison.Ordinal));
        Assert.Equal("Etikett 1", SolutionOps.LabelName(doc, doc.PrimaryLabel));
    }
}
