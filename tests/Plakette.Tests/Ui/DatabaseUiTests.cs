// SPDX-License-Identifier: MIT
using System.Text;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Microsoft.Data.Sqlite;
using Plakette.Core.Data;
using Plakette.Core.Data.Databases;
using Plakette.Core.Extensibility;
using Plakette.Core.Model;
using Plakette.Core.Printing;
using Plakette.Tests.TestSupport;
using Plakette.UI;
using Plakette.UI.Databases;
using Plakette.UI.Pages;

namespace Plakette.Tests.Ui;

/// <summary>
/// Datenbanken in der Oberfläche ohne Bildschirm: Assistent Schritt für Schritt (CSV, Excel, SQLite), Liste im Designer
/// mit Ziehen aufs Etikett, Datensatz-Browser, Seite Drucken mit Auswahl und Nachschlagen, Ziele auf anderen Rechnern,
/// Anmeldung, Speichern unter. Nur Dateien im Temp-Ordner, keine Server.
/// </summary>
public sealed class DatabaseUiTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 28, 9, 0, 0, TimeSpan.FromHours(1));

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private const string Csv = "Nr;Name;Menge\n00123;Schraube;2\n00045;Mutter;1\n00007;Scheibe;3\n";

    private static DatabaseSource Articles() => new()
    {
        Name = "Artikel",
        Kind = DatabaseKind.Csv,
        Connection = new DatabaseConnection { FilePath = "artikel.csv" },
        TextFile = new TextFileSettings { Delimiter = ";" },
        Tables = [new DatabaseTable { Fields = [new DatabaseField { Name = "Nr" }, new DatabaseField { Name = "Name" }, new DatabaseField { Name = "Menge" }] }],
        Records = new RecordSelection { CopiesPerRecord = "{Artikel.Menge}" },
        SearchField = "Nr",
    };

    /// <summary>Etikett im Temp-Ordner gespeichert (relative Pfade), Hauptfenster auf der gewünschten Seite, Daten synchron.</summary>
    private static void With(TempFolder temp, LabelDocument document, string slug, Func<AppState, MainWindow, Task> test, string? printer = null)
    {
        UiSession.Run(async () =>
        {
            using var state = AppState.OpenDemo(strict: false);
            if (printer is not null)
                state.UpdateSettings(s => s with { Printers = [new PrinterDefinition("datei", "Ablage", PrinterKind.File, printer)], DefaultPrinterId = "datei" });
            state.Databases.Synchronous = true;
            state.ReplaceDocument(document, edited: false);
            Assert.True(state.SaveTo(temp.File("etikett.plakette")));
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

    private static DesignerPage Designer(MainWindow window) => (DesignerPage)window.PageFor("designer");

    [Fact]
    public void Assistent_CSV_Schritt_fuer_Schritt_mit_Vorschau_und_Objekten()
    {
        using var temp = new TempFolder();
        File.WriteAllText(temp.File("artikel.csv"), Csv, new UTF8Encoding(false));
        With(temp, new LabelDocument(), "designer", async (state, window) =>
        {
            var page = Designer(window);
            var wizard = DatabaseWizard.New(state, page.Session, new FixedClock(Now), DatabaseKind.Csv);
            wizard.Window.Show();
            Assert.Equal([WizardStep.Welcome, WizardStep.Connection, WizardStep.TextStructure, WizardStep.Tables, WizardStep.Data, WizardStep.Copies, WizardStep.Objects], wizard.Steps);

            Assert.True(wizard.Move(+1));
            Assert.Equal(WizardStep.Connection, wizard.Step);
            Assert.False(wizard.Move(+1));
            Assert.Equal("Wählen Sie die Datei der Datenbank.", wizard.ErrorText);
            wizard.SetFilePath("artikel.csv");
            Dispatcher.UIThread.RunJobs();
            wizard.TestConnection();
            await wizard.Pending;
            Assert.Equal("Die Verbindung funktioniert.", wizard.TestStatus);

            Assert.True(wizard.Move(+1), wizard.ErrorText + "|" + wizard.Step);
            Assert.Equal(WizardStep.TextStructure, wizard.Step);
            wizard.Source.TextFile!.Delimiter = ";";
            wizard.GoTo(WizardStep.TextStructure);
            Assert.Equal(3, wizard.StructurePreview.Rows.Count);

            Assert.True(wizard.Move(+1));
            await wizard.Pending;
            Assert.Equal(["Nr", "Name", "Menge"], wizard.Source.Tables[0].Fields.Select(f => f.Name));

            Assert.True(wizard.Move(+1));
            await wizard.Pending;
            Assert.Equal(3, wizard.DataPreview.Rows.Count);
            Assert.Equal("Dateien werden ohne SQL gelesen; Filter und Sortierung gelten beim Lesen.", wizard.SqlText);
            wizard.Source.Filter = new FilterGroup { Conditions = [new FilterCondition { Field = "Menge", Operator = FilterOperator.GreaterOrEqual, Value = "2" }] };
            wizard.Source.Tables[0].Fields[2].Type = DatabaseFieldType.Number;
            wizard.RefreshData();
            await wizard.Pending;
            Assert.Equal(2, wizard.DataPreview.Rows.Count);
            wizard.Source.Filter = null;

            Assert.True(wizard.Move(+1));
            Assert.Equal(WizardStep.Copies, wizard.Step);
            Assert.True(wizard.Move(+1));
            Assert.Equal(WizardStep.Objects, wizard.Step);
            wizard.CreateObjects = true;
            Assert.True(wizard.Finish());

            var database = Assert.Single(state.Document.PrimaryLabel.Databases);
            Assert.Equal("artikel", database.Name);
            Assert.Equal("artikel.csv", database.Connection.FilePath);
            Assert.Equal(["{artikel.Nr}", "{artikel.Name}", "{artikel.Menge}"], state.Document.Items.OfType<TextItem>().Select(t => t.Content));
            Dispatcher.UIThread.RunJobs();
            // Designer zeigt den ersten Datensatz
            var first = state.Document.Items[0];
            Assert.Equal("00123", page.Session.Analysis.For(first)!.Content);
            Assert.Contains(page.DatabasePanel.List.Items.OfType<ListBoxItem>(), i => Avalonia.Automation.AutomationProperties.GetName(i) == "artikel.Name");

            // Ein Schritt für Rückgängig
            page.Session.Undo();
            Assert.Empty(state.Document.PrimaryLabel.Databases);
            Assert.Empty(state.Document.Items);
        });
    }

    [Fact]
    public void Feld_aufs_Etikett_ziehen_zeigt_den_Datensatz_und_der_Schalter_die_Platzhalter()
    {
        using var temp = new TempFolder();
        File.WriteAllText(temp.File("artikel.csv"), Csv);
        var document = new LabelDocument();
        document.PrimaryLabel.Databases = [Articles()];
        With(temp, document, "designer", (state, window) =>
        {
            var page = Designer(window);
            var item = page.DatabasePanel.DropField("Artikel.Name", (12.3, 4.56));
            Assert.NotNull(item);
            Assert.Equal("{Artikel.Name}", item!.Content);
            Assert.Equal((12.3, 4.6), (item.X, item.Y));
            Assert.Equal("Schraube", page.Session.Analysis.For(item)!.Content);
            Assert.Null(page.Session.Analysis.For(item)!.Error);

            state.Databases.SetPreviewRecord("Artikel", 1);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("Mutter", page.Session.Analysis.For(item)!.Content);

            page.DatabasePanel.OpenSwitch.IsChecked = false;
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("{Artikel.Name}", page.Session.Analysis.For(item)!.Content);
            page.DatabasePanel.OpenSwitch.IsChecked = true;
            return Task.CompletedTask;
        });
    }

    [Fact]
    public void Verwendete_Datenbank_laesst_sich_nicht_loeschen_und_Fehler_steht_in_der_Liste()
    {
        using var temp = new TempFolder();
        var document = new LabelDocument();
        document.PrimaryLabel.Databases = [Articles()];
        document.Items.Add(new TextItem { Name = "Zeile", Content = "{Artikel.Nr}" });
        With(temp, document, "designer", async (state, window) =>
        {
            var notices = new List<string>();
            state.Notice += (_, text) => notices.Add(text);
            var page = Designer(window);
            var row = page.DatabasePanel.List.Items.OfType<ListBoxItem>().First(i => i.Tag is DatabaseSource);
            // Die Datei fehlt: der Fehler steht an der Datenbank
            Assert.Contains(row.GetLogicalDescendants().OfType<TextBlock>(), t => (t.Text ?? "").StartsWith("Die Datei „", StringComparison.Ordinal));
            page.DatabasePanel.List.SelectedItem = row;
            await page.DatabasePanel.DeleteAsync();
            Assert.Single(state.Document.PrimaryLabel.Databases);
            Assert.Contains(notices, n => n.Contains("wird im Etikett verwendet (Zeile)", StringComparison.Ordinal));
        });
    }

    [Fact]
    public void Excel_im_Assistenten_mehrere_Arbeitsblaetter_werden_je_eine_Datenbank()
    {
        using var temp = new TempFolder();
        TestWorkbooks.Articles(temp.File("artikel.xlsx"));
        With(temp, new LabelDocument(), "designer", async (state, window) =>
        {
            var page = Designer(window);
            var wizard = DatabaseWizard.New(state, page.Session, new FixedClock(Now), DatabaseKind.Excel);
            wizard.Source.Connection.FilePath = "artikel.xlsx";
            wizard.GoTo(WizardStep.Tables);
            await wizard.Pending;
            wizard.SelectTables(["Artikel", "Lager"]);
            await wizard.Pending;
            Assert.Equal(["Nr", "Name", "Menge"], wizard.Source.Tables[0].Fields.Select(f => f.Name));
            wizard.CreateObjects = false;
            Assert.True(wizard.Finish());
            Assert.Equal(["Artikel", "Lager"], state.Document.PrimaryLabel.Databases.Select(d => d.Name));
            Assert.Empty(state.Document.Items);
        });
    }

    [Fact]
    public void SQLite_im_Assistenten_Tabellen_eigene_Abfrage_SQL_Register_und_Verknuepfung()
    {
        using var temp = new TempFolder();
        var path = temp.File("lager.db");
        using (var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ConnectionString))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "CREATE TABLE Artikel (Nr TEXT, Name TEXT, Menge INTEGER); INSERT INTO Artikel VALUES ('1','A',5),('2','B',1);";
            command.ExecuteNonQuery();
        }
        var document = new LabelDocument();
        document.PrimaryLabel.Databases = [Articles()];
        document.Variables.Add(new PromptVariable { Name = "Min", DefaultValue = "2" });
        File.WriteAllText(temp.File("artikel.csv"), Csv);
        With(temp, document, "designer", async (state, window) =>
        {
            var page = Designer(window);
            var wizard = DatabaseWizard.New(state, page.Session, new FixedClock(Now), DatabaseKind.Sqlite);
            wizard.Source.Connection.FilePath = "lager.db";
            wizard.GoTo(WizardStep.Tables);
            await wizard.Pending;
            wizard.SelectTables(["Artikel"]);
            await wizard.Pending;
            Assert.Equal(DatabaseFieldType.Number, wizard.Source.Tables[0].Fields[2].Type);

            wizard.Source.Query = "SELECT Nr, Name FROM Artikel WHERE Menge >= @min";
            wizard.Source.QueryParameters = [new QueryParameter { Name = "min", Value = "{Min}" }];
            wizard.DiscoverFields(null);
            await wizard.Pending;
            Assert.Equal(["Nr", "Name"], wizard.Source.Tables[0].Fields.Select(f => f.Name));
            wizard.GoTo(WizardStep.Data);
            await wizard.Pending;
            Assert.Single(wizard.DataPreview.Rows);
            Assert.Contains("WHERE Menge >= @min", wizard.SqlText);
            Assert.Contains("Parameter min = 2", wizard.SqlText);
            Assert.Equal(5, wizard.DataTabs!.ItemCount);

            wizard.SetLink("Artikel", "Nr", "Nr");
            wizard.Source.Name = "Bestand";
            wizard.CreateObjects = false;
            Assert.True(wizard.Finish());
            var link = Assert.Single(state.Document.PrimaryLabel.DatabaseLinks);
            Assert.Equal(("Artikel", "Nr", "Bestand", "Nr"), (link.Master, link.MasterField, link.Detail, link.DetailField));
        });
    }

    [Fact]
    public void Datensatz_Browser_suchen_blaettern_und_auswaehlen()
    {
        using var temp = new TempFolder();
        File.WriteAllText(temp.File("artikel.csv"), Csv);
        var document = new LabelDocument();
        document.PrimaryLabel.Databases = [Articles()];
        With(temp, document, "designer", (state, window) =>
        {
            var browser = RecordBrowser.ForDesigner(state, state.Document, new FixedClock(Now), "Artikel");
            browser.Window.Show();
            Assert.Equal(3, browser.Records.Rows.Count);
            browser.Records.Navigate(2);
            Assert.Equal(2, browser.Records.Current!.Index);
            browser.Records.Navigate(-1);
            Assert.Equal(1, browser.Records.Current!.Index);
            browser.SearchBox.Text = "SCHEIBE";
            Dispatcher.UIThread.RunJobs();
            Assert.Single(browser.Records.Visible);
            browser.Window.Close();

            var select = RecordBrowser.ForSelection(state, state.Document, new FixedClock(Now), null);
            select.Window.Show();
            Assert.True(select.Records.Selectable);
            select.Records.CheckRange(2, 3);
            select.Accept();
            Assert.True(select.Accepted);
            Assert.Equal([1, 2], select.Chosen["Artikel"]);
            return Task.CompletedTask;
        });
    }

    [Fact]
    public void Drucken_mit_CSV_Menge_aus_den_Datensaetzen_Auswahl_und_Nachschlagen()
    {
        using var temp = new TempFolder();
        File.WriteAllText(temp.File("artikel.csv"), Csv);
        var output = temp.File("auftrag.zpl");
        var document = new LabelDocument { Setup = { WidthMm = 50, HeightMm = 25 } };
        document.PrimaryLabel.Databases = [Articles()];
        document.Items.Add(new TextItem { Name = "Zeile", Content = "{Artikel.Nr} {Artikel.Name}", X = 2, Y = 2 });
        With(temp, document, "drucken", async (state, window) =>
        {
            var page = (PrintPage)window.PageFor("drucken");
            page.Clock = new FixedClock(Now);
            page.RefreshNow();
            Assert.True(page.Records.IsVisible);
            Assert.False(page.QuantityBox.IsEnabled);
            Assert.Equal(6, page.Quantity);
            Assert.False(page.HasErrors);
            Assert.Equal("00123 Schraube", page.PreviewValues!.Values["Artikel.Nr"] + " " + page.PreviewValues.Values["Artikel.Name"]);

            page.Records.Choose("Artikel", [1]);
            page.RefreshNow();
            Assert.Equal(1, page.Quantity);
            page.Records.Choose("Artikel", null);

            // Nachschlagen per Scan im Suchfeld
            page.Records.Search("Artikel", "00007");
            page.RefreshNow();
            Assert.Equal(3, page.Quantity);
            Click(page.PrintButton);
            await page.Running;
            var zpl = File.ReadAllText(output);
            // B10: die drei gleichen Etiketten des Datensatzes als ein Block mit Menge 3
            Assert.Equal(1, zpl.Split("^FD00007 Scheibe^FS").Length - 1);
            Assert.Contains("^PQ3,", zpl, StringComparison.Ordinal);
            Assert.DoesNotContain("Schraube", zpl);

            page.Records.Search("Artikel", "999");
            page.RefreshNow();
            Assert.True(page.HasErrors);
            Assert.Contains(page.GeneralErrors, e => e.Contains("Kein Datensatz mit „999“", StringComparison.Ordinal));
        }, printer: output);
    }

    [Fact]
    public void Datei_auf_einem_anderen_Rechner_wird_erst_nach_Bestaetigung_geoeffnet()
    {
        using var temp = new TempFolder();
        var source = Articles();
        source.Connection.FilePath = @"\\plakette-test.invalid\freigabe\artikel.csv";
        var document = new LabelDocument();
        document.PrimaryLabel.Databases = [source];
        document.Items.Add(new TextItem { Content = "{Artikel.Nr}" });
        With(temp, document, "drucken", (state, window) =>
        {
            var page = (PrintPage)window.PageFor("drucken");
            page.RefreshNow();
            Assert.True(page.HasErrors);
            Assert.Contains(page.GeneralErrors, e => e.Contains("liegt auf einem anderen Rechner", StringComparison.Ordinal));
            var loaded = state.Databases.Data(state.Document, new Dictionary<string, string>())!.Databases["Artikel"];
            Assert.Equal(DatabaseErrorKind.RemoteBlocked, loaded.ErrorKind);
            Assert.Equal("Zugriff erlauben", DatabaseUi.ResolveLabel(loaded));
            Assert.False(page.PrintButton.IsEnabled);
            return Task.CompletedTask;
        });
    }

    [Fact]
    public void Anmeldung_beim_Oeffnen_gilt_nur_im_Speicher()
    {
        var old = DatabaseLogins.Use(new DatabaseLogins(new MemorySecretStore()));
        try
        {
            UiSession.Run(async () =>
            {
                var window = new Window { Width = 400, Height = 300 };
                window.Show();
                var source = new DatabaseSource { Name = "Erp", Kind = DatabaseKind.PostgreSql, Connection = new DatabaseConnection { Server = "db", Authentication = DatabaseAuthentication.Prompt } };
                var ask = LoginDialog.AskAsync(window, source);
                Dispatcher.UIThread.RunJobs();
                var dialog = LoginDialog.LastOpened!;
                // SEC-018: der Dialog nennt, wohin das Passwort geht
                Assert.Contains(dialog.GetLogicalDescendants().OfType<TextBlock>(), t => t.Text == "Server: db");
                var boxes = dialog.GetLogicalDescendants().OfType<TextBox>().ToList();
                boxes[0].Text = "anna";
                boxes[1].Text = "geheim";
                Click(dialog.GetLogicalDescendants().OfType<Button>().First(b => b.IsDefault));
                Assert.True(await ask);
                Assert.True(DatabaseLogins.Current.HasSession(source));
                Assert.Equal("anna", DatabaseLogins.Current.Get(source)!.UserName);
                Assert.Equal("", boxes[1].Text);
                window.Close();
            });
        }
        finally
        {
            DatabaseLogins.Use(old);
        }
    }

    [Fact]
    public void Speichern_unter_rechnet_relative_Pfade_um_und_neu_verbinden_loescht_den_Zustand()
    {
        using var temp = new TempFolder();
        File.WriteAllText(temp.File("artikel.csv"), Csv);
        var source = Articles();
        source.NeedsReconnect = true;
        source.ReconnectHint = "Import";
        var document = new LabelDocument();
        document.PrimaryLabel.Databases = [source];
        With(temp, document, "designer", (state, window) =>
        {
            var page = Designer(window);
            var row = page.DatabasePanel.List.Items.OfType<ListBoxItem>().First(i => i.Tag is DatabaseSource);
            Assert.Contains(row.GetLogicalDescendants().OfType<TextBlock>(), t => t.Text == "Verbindung neu wählen");

            var wizard = DatabaseWizard.Edit(state, page.Session, new FixedClock(Now), state.Document.PrimaryLabel.Databases[0]);
            Assert.Contains(WizardStep.Usage, wizard.Steps);
            Assert.DoesNotContain(WizardStep.Welcome, wizard.Steps);
            Assert.True(wizard.Finish());
            Assert.False(state.Document.PrimaryLabel.Databases[0].NeedsReconnect);

            var sub = Directory.CreateDirectory(temp.File("unter")).FullName;
            Assert.True(state.SaveTo(Path.Combine(sub, "kopie.plakette")));
            Assert.Equal("../artikel.csv", state.Document.PrimaryLabel.Databases[0].Connection.FilePath);
            return Task.CompletedTask;
        });
    }
}
