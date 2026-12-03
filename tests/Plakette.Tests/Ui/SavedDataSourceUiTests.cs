// SPDX-License-Identifier: MIT
using System.Text;
using Avalonia.Controls;
using Avalonia.Threading;
using Plakette.Core.Data;
using Plakette.Core.Data.Databases;
using Plakette.Core.Format;
using Plakette.Core.Model;
using Plakette.Core.Settings;
using Plakette.Tests.TestSupport;
using Plakette.UI;
using Plakette.UI.Databases;
using Plakette.UI.DataSources;
using Plakette.UI.Pages;

namespace Plakette.Tests.Ui;

/// <summary>
/// Seite <i>Datenquellen</i> ohne Bildschirm: nur in der vollständigen Ansicht, Liste mit Suche und Einzelheiten, anlegen
/// mit dem Datenbank-Assistenten, testen, kopieren, löschen, im Designer verwenden, „Als Datenquelle speichern“ und
/// „Etikett aus Datenquelle drucken“ bis zur Auswahl der Datensätze auf der Seite Drucken. Nur Dateien im Temp-Ordner.
/// </summary>
public sealed class SavedDataSourceUiTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose() => _temp.Dispose();

    private static void Run(Func<AppState, MainWindow, Task> test, string slug = "datenquellen")
    {
        UiSession.Run(async () =>
        {
            using var state = AppState.OpenDemo(strict: false);
            state.Databases.Synchronous = true;
            var window = new MainWindow(state) { Width = 1400, Height = 900 };
            window.Show();
            try
            {
                window.ShowPage(slug);
                Dispatcher.UIThread.RunJobs();
                await test(state, window);
            }
            finally
            {
                window.CloseDiscarding();
            }
        });
    }

    private static DataSourcesPage Page(MainWindow window) => (DataSourcesPage)window.PageFor("datenquellen");

    private string Csv(string name, string content)
    {
        var path = _temp.File(name);
        File.WriteAllText(path, content, new UTF8Encoding(false));
        return path;
    }

    [Fact]
    public void Seite_nur_in_der_vollstaendigen_Ansicht()
    {
        Run((state, window) =>
        {
            Assert.True(window.NavDataSources.IsVisible);
            Assert.Equal("datenquellen", window.CurrentSlug);
            state.UpdateSettings(s => s with { ViewMode = ViewMode.Simple });
            Dispatcher.UIThread.RunJobs();
            Assert.False(window.NavDataSources.IsVisible);
            Assert.Equal("start", window.CurrentSlug);
            Assert.False(SimpleView.ShowsPage("datenquellen", simple: true));
            // Die Karte auf der Seite Start bleibt, weil es eine Datenquelle gibt (Demo)
            Assert.True(((StartPage)window.PageFor("start")).DataSourceCard.IsVisible);
            state.UpdateSettings(s => s with { ViewMode = ViewMode.Full });
            Dispatcher.UIThread.RunJobs();
            Assert.True(window.NavDataSources.IsVisible);
            return Task.CompletedTask;
        });
    }

    [Fact]
    public void Liste_Suche_Einzelheiten_und_Test_der_Demo_Datenquelle()
    {
        Run(async (state, window) =>
        {
            var page = Page(window);
            var entry = Assert.Single(page.Shown);
            Assert.Equal("Artikelliste.csv", entry.Source.Name);
            Assert.False(page.ShowsEmpty);
            Assert.Same(entry, page.Selection);
            var texts = page.Details.Children.OfType<TextBlock>().Select(t => t.Text).ToList();
            Assert.Contains("Artikelliste.csv", texts);
            Assert.Contains(page.Details.Children.OfType<SelectableTextBlock>(), t => t.Text == "Sku, Ean, Size, Stock");
            Assert.Contains(page.Details.Children.OfType<SelectableTextBlock>(), t => t.Text == "{Items.Feld}");

            page.SetSearch("gibt es nicht");
            Dispatcher.UIThread.RunJobs();
            Assert.Empty(page.Shown);
            page.SetSearch("csv");
            Dispatcher.UIThread.RunJobs();
            Assert.Single(page.Shown);

            await page.TestAsync();
            Assert.Equal("Verbindung zu „Artikelliste.csv“ in Ordnung – 4 Datensätze.", page.StatusText);
        });
    }

    [Fact]
    public void Neue_Datenquelle_mit_dem_Assistenten_kopieren_und_loeschen()
    {
        var csv = Csv("kunden.csv", "Kunde;Ort\nMeier;Baden\nMüller;Wettingen\n");
        Run(async (state, window) =>
        {
            var page = Page(window);
            var pending = page.NewAsync(DatabaseKind.Csv);
            Dispatcher.UIThread.RunJobs();
            var wizard = page.LastWizard!;
            Assert.True(wizard.SavedMode);
            Assert.Equal([WizardStep.Welcome, WizardStep.Connection, WizardStep.TextStructure, WizardStep.Tables, WizardStep.Data, WizardStep.Saved], wizard.Steps);
            Assert.True(wizard.Move(+1));
            wizard.SetFilePath(csv);
            Assert.True(wizard.Move(+1), wizard.ErrorText);
            wizard.Source.TextFile!.Delimiter = ";";
            Assert.True(wizard.Move(+1), wizard.ErrorText);
            await wizard.Pending;
            Assert.Equal(["Kunde", "Ort"], wizard.Source.Tables[0].Fields.Select(f => f.Name));
            Assert.True(wizard.Move(+1), wizard.ErrorText);
            await wizard.Pending;
            Assert.True(wizard.Move(+1), wizard.ErrorText);
            Assert.Equal(WizardStep.Saved, wizard.Step);
            Assert.Equal("kunden.csv", wizard.SavedName);
            wizard.SavedName = "Kundenliste";
            wizard.SavedDescription = "Alle Kunden";
            Assert.True(wizard.Finish(), wizard.ErrorText);
            await pending;

            var saved = state.DataSources.Find("Kundenliste")!;
            Assert.Equal(SavedDataSourceOrigin.User, saved.Origin);
            Assert.Equal(csv, saved.Source.Definition.Connection.FilePath);
            // Ohne eigenen Namen der Felder: aus dem Namen der Datenquelle
            Assert.Equal("Kundenliste", saved.Source.Definition.Name);
            Assert.Equal("Kundenliste", page.Selection!.Source.Name);
            Assert.Equal(2, page.Shown.Count);

            // Name vergeben: der Assistent bleibt auf der Seite „Name und Speichern“
            var again = DatabaseWizard.ForSaved(state, SystemClock.Instance, null, DatabaseKind.Csv);
            again.Window.Show();
            again.SetFilePath(csv);
            again.Source.TextFile!.Delimiter = ";";
            again.Source.Tables = [new DatabaseTable { Fields = [new DatabaseField { Name = "Kunde" }] }];
            again.SavedName = "kundenliste";
            Assert.False(again.Finish());
            Assert.Equal(WizardStep.Saved, again.Step);
            Assert.Contains("Kundenliste", again.ErrorText, StringComparison.OrdinalIgnoreCase);
            again.Window.Close();

            page.Duplicate();
            Assert.Equal("Kundenliste (Kopie)", page.Selection!.Source.Name);
            page.Confirm = (_, _) => Task.FromResult(true);
            await page.DeleteAsync();
            Assert.Null(state.DataSources.Find("Kundenliste (Kopie)"));
            Assert.Equal(2, page.Shown.Count);
        });
    }

    [Fact]
    public void Im_Designer_verwenden_und_Verweis_im_Etikett()
    {
        Run((state, window) =>
        {
            var page = Page(window);
            page.Select("Artikelliste.csv");
            page.UseInDesigner();
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("designer", window.CurrentSlug);
            var database = Assert.Single(state.Document.PrimaryLabel.Databases);
            Assert.Equal("Items", database.Name);
            Assert.Equal("ds-demo00000001", database.SavedSource!.Id);
            Assert.Equal(DatabaseKind.Csv, database.Kind);
            Assert.True(state.IsDirty);

            var panel = ((DesignerPage)window.PageFor("designer")).DatabasePanel;
            Assert.False(panel.EmptyHint.IsVisible);
            Assert.Contains(panel.List.Items.OfType<ListBoxItem>(), i => Avalonia.Automation.AutomationProperties.GetName(i) == "Items.Ean");

            // Verweis lösen: die Datenbank behält die Verbindung und gilt nur noch für dieses Etikett
            panel.List.SelectedItem = panel.List.Items.OfType<ListBoxItem>().First(i => i.Tag is DatabaseSource);
            panel.Unlink();
            Assert.Null(state.Document.PrimaryLabel.Databases[0].SavedSource);
            Assert.Equal(state.DemoDataSourceFile, state.Document.PrimaryLabel.Databases[0].Connection.FilePath);
            return Task.CompletedTask;
        });
    }

    [Fact]
    public void Datenbank_des_Etiketts_als_Datenquelle_speichern()
    {
        var csv = Csv("lager.csv", "Platz;Bestand\nA1;5\n");
        Run((state, window) =>
        {
            var designer = (DesignerPage)window.PageFor("designer");
            var panel = designer.DatabasePanel;
            Assert.True(panel.EmptyHint.IsVisible);
            designer.Session.Edit(document => document.PrimaryLabel.Databases.Add(new DatabaseSource
            {
                Name = "Lager",
                Connection = new DatabaseConnection { FilePath = csv },
                TextFile = new TextFileSettings { Delimiter = ";" },
                Tables = [new DatabaseTable { Fields = [new DatabaseField { Name = "Platz" }] }],
            }));
            panel.Refresh(force: true);
            panel.List.SelectedItem = panel.List.Items.OfType<ListBoxItem>().First(i => i.Tag is DatabaseSource);
            var saved = panel.SaveAsSource()!;
            Assert.Equal("Lager", saved.Source.Name);
            Assert.Equal(csv, saved.Source.Definition.Connection.FilePath);
            Assert.Null(saved.Source.Definition.SavedSource);
            Assert.Equal(saved.Source.Id, state.Document.PrimaryLabel.Databases[0].SavedSource!.Id);
            window.ShowPage("datenquellen");
            Dispatcher.UIThread.RunJobs();
            Assert.Contains(Page(window).Shown, e => e.Source.Name == "Lager");
            return Task.CompletedTask;
        }, slug: "designer");
    }

    [Fact]
    public void Etikett_aus_Datenquelle_drucken_bis_zur_Auswahl_der_Datensaetze()
    {
        Run(async (state, window) =>
        {
            // Ein Etikett, das noch nicht auf die Datenquelle verweist, aber eine Datenbank hat
            var document = new LabelDocument { Setup = { WidthMm = 50, HeightMm = 25 } };
            document.PrimaryLabel.Databases.Add(new DatabaseSource
            {
                Name = "Liste",
                Connection = new DatabaseConnection { FilePath = "fehlt.csv" },
                TextFile = new TextFileSettings { Delimiter = ";" },
                Tables = [new DatabaseTable { Fields = [new DatabaseField { Name = "Sku" }, new DatabaseField { Name = "Ean" }] }],
            });
            document.Items.Add(new TextItem { Content = "{Liste.Sku}", X = 2, Y = 2 });
            var path = _temp.File("regal.plakette");
            LabelFile.Save(document, path);
            state.UpdateSettings(s => s with { RecentFiles = [path] });

            var dialog = new DataSourcePrintDialog(state, null);
            dialog.Window.Show();
            Assert.Equal("Artikelliste.csv", dialog.Source!.Source.Name);
            var template = Assert.Single(dialog.Templates);
            Assert.Null(template.Database);
            Assert.Equal(["Liste"], template.Databases);
            dialog.SelectTemplate(path);
            Assert.True(await dialog.ContinueAsync(), dialog.ErrorText);
            Dispatcher.UIThread.RunJobs();

            Assert.Equal("drucken", window.CurrentSlug);
            Assert.Equal(path, state.DocumentPath);
            Assert.Equal("ds-demo00000001", state.Document.PrimaryLabel.Databases[0].SavedSource!.Id);
            var card = ((PrintPage)window.PageFor("drucken")).Records;
            Dispatcher.UIThread.RunJobs();
            var browser = card.LastBrowser!;
            Assert.Equal(4, browser.Records.Rows.Count);
            browser.SearchBox.Text = "B-2001";
            Dispatcher.UIThread.RunJobs();
            Assert.Single(browser.Records.Visible);
            browser.SearchBox.Text = "";
            Dispatcher.UIThread.RunJobs();
            browser.Records.CheckRange(1, 2);
            browser.Accept();
            await card.ChoosePending;
            Assert.Equal([0, 1], card.Chosen["Liste"]);
            Assert.False(state.ChooseRecordsOnPrint);

            // Jetzt verweist das Etikett darauf: beim nächsten Mal steht es als „verwendet diese Datenquelle“ oben
            Assert.True(state.SaveTo(path));
            var next = new DataSourcePrintDialog(state, state.DataSources.Entries[0]);
            Assert.Equal("Liste", Assert.Single(next.Templates).Database);
            Assert.DoesNotContain("password", File.ReadAllText(path), StringComparison.OrdinalIgnoreCase);
        });
    }
}
