// SPDX-License-Identifier: MIT
using System.Diagnostics;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Plakette.Core.Data;
using Plakette.Core.Data.Databases;
using Plakette.Core.Model;
using Plakette.Core.Resources;
using Plakette.Core.Settings;
using Plakette.UI.Databases;
using Plakette.UI.Options;

namespace Plakette.UI.DataSources;

/// <summary>
/// Seite <i>Datenquellen</i> (nur in der vollständigen Ansicht): Verbindungen einmal anlegen, testen, benennen und speichern
/// („Artikel-DB“, „Kundenliste.xlsx“) – mit dem Datenbank-Assistenten, Passwörter nur im geschützten Anmeldespeicher.
/// Links die Liste (eigene, Firmenvorgaben, aus Bibliotheken) mit Suche, rechts die gewählte Datenquelle mit Art, Ziel,
/// Anmeldung, Tabellen und Feldern, Filter, Sortierung und Suchfeld. Befehle: neu, bearbeiten, testen, Datensätze ansehen,
/// kopieren, löschen, im Designer verwenden und „Etikett drucken“. Unten die Datei mit den Datenquellen der Firma.
/// </summary>
internal sealed class DataSourcesPage : UserControl, IPage
{
    private readonly AppState _state;
    private readonly TextBox _search = new() { Width = 220, Tag = "search" };
    private readonly ListBox _list = new() { Tag = "list" };
    private readonly StackPanel _details = new() { Spacing = 6, Tag = "details" };
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(2, 6, 0, 0), Tag = "status" };
    private readonly StackPanel _empty = new() { Spacing = 10, Tag = "empty", MaxWidth = 640, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly Grid _body;
    private readonly TextBox _companyFile = new() { IsReadOnly = true, MinWidth = 320, Tag = "companyFile" };
    private readonly Button _companyPick;
    private readonly Button _companyClear;
    private readonly List<Button> _needsSelection = [];
    private readonly List<Button> _needsOwn = [];
    private bool _filling;

    internal DataSourcesPage(AppState state)
    {
        _state = state;
        Focusable = false;
        _search.PlaceholderText = DatabaseStrings.Database_Saved_SearchHint;
        Avalonia.Automation.AutomationProperties.SetName(_search, DatabaseStrings.Database_Saved_Search);
        Avalonia.Automation.AutomationProperties.SetName(_list, DatabaseStrings.Database_Saved_Nav);

        // Neu: Menü mit den Arten (wie „+“ der Datenbanken im Designer)
        var add = ToolButton("", DatabaseStrings.Database_Saved_New, () => { });
        var menu = new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedLeft };
        foreach (var kind in DatabaseUi.Kinds)
        {
            var item = new MenuItem { Header = string.Format(CultureInfo.CurrentCulture, DatabaseStrings.Database_Panel_AddKind, DatabaseUi.KindName(kind)) };
            item.Click += (_, _) => Ui.Run(_state, () => NewAsync(kind), DatabaseStrings.Database_Saved_New);
            menu.Items.Add(item);
        }
        menu.Items.Add(new Separator());
        var all = new MenuItem { Header = DatabaseStrings.Database_Panel_AddAll };
        all.Click += (_, _) => Ui.Run(_state, () => NewAsync(null), DatabaseStrings.Database_Saved_New);
        menu.Items.Add(all);
        add.Flyout = menu;

        var bar = new WrapPanel { Orientation = Orientation.Horizontal, ItemSpacing = 8, LineSpacing = 8 };
        bar.Children.Add(add);
        bar.Children.Add(Selected(ToolButton("", DatabaseStrings.Database_Saved_Edit, () => Ui.Run(_state, EditAsync, DatabaseStrings.Database_Saved_Edit)), own: true));
        bar.Children.Add(Selected(ToolButton("", DatabaseStrings.Database_Saved_Test, () => Ui.Run(_state, TestAsync, DatabaseStrings.Database_Saved_Test))));
        bar.Children.Add(Selected(ToolButton("", DatabaseStrings.Database_Saved_Records, () => Ui.Run(_state, BrowseAsync, DatabaseStrings.Database_Saved_Records))));
        bar.Children.Add(Selected(ToolButton("", DatabaseStrings.Database_Saved_Duplicate, () => Ui.Run(_state, () => { Duplicate(); return Task.CompletedTask; }, DatabaseStrings.Database_Saved_Duplicate))));
        bar.Children.Add(Selected(ToolButton("", DatabaseStrings.Database_Saved_Delete, () => Ui.Run(_state, DeleteAsync, DatabaseStrings.Database_Saved_Delete)), own: true));
        bar.Children.Add(Selected(ToolButton("", DatabaseStrings.Database_Saved_UseInDesigner, UseInDesigner)));
        bar.Children.Add(Selected(ToolButton("", DatabaseStrings.Database_Saved_PrintLabel, () => Ui.Run(_state, PrintAsync, DatabaseStrings.Database_Saved_PrintLabel))));
        bar.Children.Add(ToolButton("", DatabaseStrings.Database_Browser_Refresh, Reload));
        bar.Children.Add(_search);
        var barCard = new Border { Child = bar, Padding = new Thickness(8), Margin = new Thickness(0, 0, 0, 10) };
        barCard.Classes.Add("card");

        _body = new Grid { ColumnDefinitions = new ColumnDefinitions("*,10,380") };
        _body.Children.Add(Card(_list, 0));
        _body.Children.Add(Card(new ScrollViewer { Content = _details, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled }, 2));

        _companyPick = OptionsBuilder.Button("", DatabaseStrings.Database_Saved_CompanyPick, () => Ui.Run(_state, PickCompanyFileAsync, DatabaseStrings.Database_Saved_CompanyPick));
        _companyClear = OptionsBuilder.Button("", DatabaseStrings.Database_Saved_CompanyClear, () => _state.UpdateSettings(s => s with { DataSourcesFile = "" }));
        var company = new WrapPanel { Orientation = Orientation.Horizontal, ItemSpacing = 8, LineSpacing = 6, Margin = new Thickness(0, 10, 0, 0) };
        var companyLabel = new TextBlock { Text = DatabaseStrings.Database_Saved_CompanyFile, VerticalAlignment = VerticalAlignment.Center };
        companyLabel.Classes.Add("caption");
        company.Children.Add(companyLabel);
        Avalonia.Automation.AutomationProperties.SetName(_companyFile, DatabaseStrings.Database_Saved_CompanyFile);
        company.Children.Add(_companyFile);
        company.Children.Add(_companyPick);
        company.Children.Add(_companyClear);
        ToolTip.SetTip(company, DatabaseStrings.Database_Saved_CompanyTip);

        var bottom = new StackPanel();
        bottom.Children.Add(_status);
        bottom.Children.Add(company);

        BuildEmpty();
        var root = new DockPanel { Margin = new Thickness(36, 0, 24, 16) };
        DockPanel.SetDock(barCard, Dock.Top);
        DockPanel.SetDock(bottom, Dock.Bottom);
        root.Children.Add(barCard);
        root.Children.Add(bottom);
        root.Children.Add(_empty);
        root.Children.Add(_body);
        Content = root;

        _search.TextChanged += (_, _) => { if (!_filling) Fill(); };
        _list.SelectionChanged += (_, _) => { if (!_filling) ShowDetails(); };
        _list.DoubleTapped += (_, _) =>
        {
            if (Selection is { ReadOnly: false }) Ui.Run(_state, EditAsync, DatabaseStrings.Database_Saved_Edit);
        };
        void OnChanged() => Fill();
        void OnSettings(PlaketteSettings old, PlaketteSettings now) => SyncCompany();
        this.WhileAttached(() =>
        {
            _state.DataSourcesChanged += OnChanged;
            _state.SettingsChanged += OnSettings;
        }, () =>
        {
            _state.DataSourcesChanged -= OnChanged;
            _state.SettingsChanged -= OnSettings;
        });
        SyncCompany();
        Fill();
    }

    // ================= Zustand (auch für Tests) =================

    /// <summary>Die angezeigten Datenquellen (nach der Suche).</summary>
    internal IReadOnlyList<SavedDataSourceEntry> Shown { get; private set; } = [];

    /// <summary>Die gewählte Datenquelle.</summary>
    internal SavedDataSourceEntry? Selection => _list.SelectedItem is Control { Tag: SavedDataSourceEntry entry } ? entry : null;

    /// <summary>Die Zeile unten (Ergebnis des Tests, Probleme beim Lesen).</summary>
    internal string StatusText => _status.Text ?? "";

    /// <summary>Der rechte Bereich (Tests).</summary>
    internal StackPanel Details => _details;

    /// <summary>Wird die Liste leer gezeigt (Hinweis „noch keine Datenquelle“)?</summary>
    internal bool ShowsEmpty => _empty.IsVisible;

    /// <summary>Laufender Test im Hintergrund (Tests warten darauf).</summary>
    internal Task Pending { get; private set; } = Task.CompletedTask;

    /// <summary>Der zuletzt geöffnete Assistent (Tests).</summary>
    internal DatabaseWizard? LastWizard { get; private set; }

    /// <summary>Der zuletzt geöffnete Datensatz-Browser (Tests).</summary>
    internal RecordBrowser? LastBrowser { get; private set; }

    /// <summary>Der zuletzt geöffnete Dialog „Etikett aus Datenquelle drucken“ (Tests).</summary>
    internal DataSourcePrintDialog? LastPrintDialog { get; private set; }

    /// <summary>Rückfrage Ja/Nein (Tests: feste Antwort statt Fenster).</summary>
    internal Func<string, string, Task<bool>>? Confirm { get; set; }

    /// <summary>Wählt eine Datenquelle nach Name aus (Tests).</summary>
    internal void Select(string name)
    {
        _list.SelectedItem = _list.Items.OfType<Control>().FirstOrDefault(c => c.Tag is SavedDataSourceEntry e && string.Equals(e.Source.Name, name, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Setzt den Suchtext (Tests).</summary>
    internal void SetSearch(string text) => _search.Text = text;

    // ================= Seite =================

    /// <inheritdoc/>
    public void OnShown()
    {
        SyncCompany();
        Fill();
    }

    /// <inheritdoc/>
    public void OnHidden() { }

    /// <inheritdoc/>
    public async Task PrepareScreenshotAsync()
    {
        _search.Text = "";
        Fill();
        if (Shown.Count > 0) _list.SelectedIndex = 0;
        await Ui.IdleAsync();
    }

    /// <summary>Liest die Dateien neu (auch die der Firma und der Bibliotheken).</summary>
    internal void Reload()
    {
        _status.Text = "";
        _state.DataSources.Reload();
        Fill();
    }

    private void Fill()
    {
        var keep = Selection?.Source.Id;
        var search = (_search.Text ?? "").Trim();
        var entries = _state.DataSources.Entries;
        Shown = search.Length == 0 ? entries : entries.Where(e => Matches(e, search)).ToList();
        _filling = true;
        try
        {
            _list.Items.Clear();
            foreach (var entry in Shown) _list.Items.Add(Row(entry));
            _list.SelectedItem = _list.Items.OfType<Control>().FirstOrDefault(c => c.Tag is SavedDataSourceEntry e && e.Source.Id == keep)
                ?? _list.Items.OfType<Control>().FirstOrDefault();
        }
        finally
        {
            _filling = false;
        }
        bool none = entries.Count == 0;
        _empty.IsVisible = none;
        _body.IsVisible = !none;
        if (_state.DataSources.Problems.Count > 0) _status.Text = string.Join(" ", _state.DataSources.Problems);
        ShowDetails();
    }

    private static bool Matches(SavedDataSourceEntry entry, string search)
    {
        var d = entry.Source.Definition ?? new DatabaseSource();
        var c = d.Connection ?? new DatabaseConnection();
        return new[] { entry.Source.Name, entry.Source.Description, d.Name, DatabaseUi.KindName(d.Kind), c.FilePath, c.Server, c.Database, c.Dsn }
            .Any(t => t?.Contains(search, StringComparison.CurrentCultureIgnoreCase) == true);
    }

    private Control Row(SavedDataSourceEntry entry)
    {
        var panel = new StackPanel { Margin = new Thickness(4, 4) };
        var head = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        head.Children.Add(new TextBlock { Text = entry.Source.Name, FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
        if (entry.Origin != SavedDataSourceOrigin.User)
        {
            var badge = new Border { CornerRadius = new CornerRadius(8), Padding = new Thickness(6, 0), VerticalAlignment = VerticalAlignment.Center };
            badge.SetResource(Border.BackgroundProperty, "SubtleFillColorSecondaryBrush");
            badge.Child = new TextBlock { Text = OriginName(entry), FontSize = 11 };
            head.Children.Add(badge);
        }
        panel.Children.Add(head);
        var line = new TextBlock { Text = Target(entry.Source.Definition), FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis };
        line.SetResource(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
        panel.Children.Add(line);
        Avalonia.Automation.AutomationProperties.SetName(panel, entry.Source.Name);
        return new ListBoxItem { Content = panel, Tag = entry };
    }

    /// <summary>Art und Ziel in einer Zeile (ohne Geheimnis).</summary>
    internal static string Target(DatabaseSource? definition)
    {
        if (definition is null) return "";
        var target = DatabaseConnector.DescribeTarget(definition);
        return target.Length == 0 ? DatabaseUi.KindName(definition.Kind) : DatabaseUi.KindName(definition.Kind) + " · " + target;
    }

    /// <summary>Herkunft in der Sprache der Oberfläche.</summary>
    internal static string OriginName(SavedDataSourceEntry entry) => entry.Origin switch
    {
        SavedDataSourceOrigin.Company => DatabaseStrings.Database_Saved_OriginCompany,
        SavedDataSourceOrigin.Library => string.Format(CultureInfo.CurrentCulture, DatabaseStrings.Database_Saved_OriginLibrary,
            Path.GetFileName(Path.GetDirectoryName(entry.Location) ?? entry.Location)),
        _ => DatabaseStrings.Database_Saved_OriginUser,
    };

    private void ShowDetails()
    {
        _details.Children.Clear();
        var entry = Selection;
        foreach (var button in _needsSelection) button.IsEnabled = entry is not null;
        foreach (var button in _needsOwn) button.IsEnabled = entry is { ReadOnly: false };
        if (entry is null) return;
        var d = entry.Source.Definition ?? new DatabaseSource();
        var c = d.Connection ?? new DatabaseConnection();
        _details.Children.Add(new TextBlock { Text = entry.Source.Name, FontSize = 18, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap });
        if (!string.IsNullOrWhiteSpace(entry.Source.Description)) _details.Children.Add(new TextBlock { Text = entry.Source.Description, TextWrapping = TextWrapping.Wrap });
        Fact(DatabaseStrings.Database_Saved_Kind, DatabaseUi.KindName(d.Kind));
        var target = DatabaseConnector.DescribeTarget(d);
        if (target.Length > 0) Fact(DatabaseStrings.Database_Saved_Target, target);
        if (!string.IsNullOrWhiteSpace(c.UserName)) Fact(DatabaseStrings.Database_Connection_User, c.UserName);
        Fact(DatabaseStrings.Database_Connection_Authentication, LoginText(d));
        Fact(DatabaseStrings.Database_Saved_FieldName, Core.Data.Template.Placeholder((string.IsNullOrWhiteSpace(d.Name) ? "…" : d.Name) + "." + DatabaseStrings.Database_Saved_ExampleField));
        var tables = (d.Tables ?? []).Where(t => t is not null && !string.IsNullOrWhiteSpace(t.Name)).Select(t => t.Name).ToList();
        if (tables.Count > 0) Fact(DatabaseStrings.Database_Saved_Tables, string.Join(", ", tables));
        if (!string.IsNullOrWhiteSpace(d.Query)) Fact(DatabaseStrings.Database_Saved_Query, d.Query.Trim());
        var fields = SqlQueryBuilder.AllFields(d).Where(f => f.Include).Select(f => f.Name).ToList();
        if (fields.Count > 0) Fact(DatabaseStrings.Database_Saved_Fields, string.Join(", ", fields));
        if (d.Filter is { } filter && !SqlQueryBuilder.IsEmpty(filter)) Fact(DatabaseStrings.Database_Saved_Filter, DatabaseStrings.Database_Saved_FilterOn);
        if ((d.Sort ?? []).Count > 0) Fact(DatabaseStrings.Database_Saved_Sort, string.Join(", ", d.Sort!.Where(s => s is not null).Select(s => s.Field + (s.Descending ? " ↓" : " ↑"))));
        if (!string.IsNullOrWhiteSpace(d.SearchField)) Fact(DatabaseStrings.Database_Saved_SearchField, d.SearchField);
        Fact(DatabaseStrings.Database_Saved_Origin, entry.Origin == SavedDataSourceOrigin.User ? OriginName(entry) : OriginName(entry) + " – " + entry.Location);
        var hint = new TextBlock { Text = entry.ReadOnly ? DatabaseStrings.Database_Saved_ReadOnlyHint : DatabaseStrings.Database_Saved_UseHint, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) };
        hint.Classes.Add("caption");
        _details.Children.Add(hint);
    }

    private void Fact(string label, string value)
    {
        var caption = new TextBlock { Text = label, Margin = new Thickness(0, 6, 0, 0) };
        caption.Classes.Add("caption");
        _details.Children.Add(caption);
        _details.Children.Add(new SelectableTextBlock { Text = value, TextWrapping = TextWrapping.Wrap });
    }

    private static string LoginText(DatabaseSource definition)
    {
        var c = definition.Connection ?? new DatabaseConnection();
        return c.Authentication switch
        {
            DatabaseAuthentication.Integrated => DatabaseStrings.Database_Auth_Integrated,
            DatabaseAuthentication.Prompt => DatabaseStrings.Database_Auth_Prompt,
            DatabaseAuthentication.CredentialStore => DatabaseLogins.Current.IsSaved(definition)
                ? DatabaseStrings.Database_Saved_PasswordStored : DatabaseStrings.Database_Saved_PasswordMissing,
            _ => DatabaseStrings.Database_Auth_None,
        };
    }

    private void BuildEmpty()
    {
        _empty.Children.Add(new TextBlock { Text = DatabaseStrings.Database_Saved_EmptyTitle, FontSize = 18, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap });
        _empty.Children.Add(new TextBlock { Text = DatabaseStrings.Database_Saved_EmptyText, TextWrapping = TextWrapping.Wrap });
        var create = OptionsBuilder.Button("", DatabaseStrings.Database_Saved_EmptyButton, () => Ui.Run(_state, () => NewAsync(null), DatabaseStrings.Database_Saved_New));
        create.Classes.Add("accent");
        create.HorizontalAlignment = HorizontalAlignment.Left;
        _empty.Children.Add(create);
    }

    private void SyncCompany()
    {
        _companyFile.Text = _state.Settings.DataSourcesFile.Length == 0 ? DatabaseStrings.Database_Saved_CompanyNone : _state.Settings.DataSourcesFile;
        bool locked = _state.IsLocked(nameof(PlaketteSettings.DataSourcesFile)) || _state.IsDemo;
        _companyPick.IsEnabled = !locked;
        _companyClear.IsEnabled = !locked && _state.Settings.DataSourcesFile.Length > 0;
        if (_state.IsLocked(nameof(PlaketteSettings.DataSourcesFile))) ToolTip.SetTip(_companyPick, DatabaseStrings.Database_Saved_CompanyLocked);
    }

    // ================= Befehle =================

    /// <summary>Neue Datenquelle mit dem Datenbank-Assistenten (mit Art: ohne Auswahl der Art).</summary>
    internal async Task NewAsync(DatabaseKind? kind)
    {
        var wizard = DatabaseWizard.ForSaved(_state, SystemClock.Instance, null, kind);
        LastWizard = wizard;
        await wizard.ShowAsync(this);
        AfterWizard(wizard);
    }

    /// <summary>Gewählte (eigene) Datenquelle bearbeiten.</summary>
    internal async Task EditAsync()
    {
        if (Selection is not { ReadOnly: false } entry) return;
        var wizard = DatabaseWizard.ForSaved(_state, SystemClock.Instance, entry);
        LastWizard = wizard;
        await wizard.ShowAsync(this);
        AfterWizard(wizard);
    }

    private void AfterWizard(DatabaseWizard wizard)
    {
        if (wizard.SavedResult is not { } saved) return;
        Fill();
        Select(saved.Source.Name);
        _status.Text = string.Format(CultureInfo.CurrentCulture, DatabaseStrings.Database_Saved_Saved, saved.Source.Name);
    }

    /// <summary>Als eigene Datenquelle kopieren (auch Firmenvorgaben und Bibliothek: dann änderbar).</summary>
    internal void Duplicate()
    {
        if (Selection is not { } entry) return;
        var copy = SavedDataSources.Clone(entry.Source);
        copy.Id = SavedDataSources.NewId();
        var names = new HashSet<string>(_state.DataSources.Entries.Select(e => e.Source.Name), StringComparer.OrdinalIgnoreCase);
        string name = string.Format(CultureInfo.CurrentCulture, DatabaseStrings.Database_Saved_CopyName, entry.Source.Name);
        for (int i = 2; names.Contains(name); i++) name = string.Format(CultureInfo.CurrentCulture, DatabaseStrings.Database_Saved_CopyNameN, entry.Source.Name, i);
        copy.Name = name.Length > SavedDataSources.MaxNameLength ? name[..SavedDataSources.MaxNameLength] : name;
        // Der Schlüssel im Anmeldespeicher gehört zur Kopie (das Passwort gibt man beim Bearbeiten neu ein)
        if (copy.Definition?.Connection is { Authentication: DatabaseAuthentication.CredentialStore } c) c.CredentialKey = SavedDataSources.CredentialKeyFor(copy);
        try
        {
            var saved = _state.DataSources.Save(copy);
            Fill();
            Select(saved.Source.Name);
            _status.Text = string.Format(CultureInfo.CurrentCulture, DatabaseStrings.Database_Saved_Saved, saved.Source.Name);
        }
        catch (SavedDataSourceException ex)
        {
            _status.Text = ex.Message;
        }
    }

    /// <summary>Gewählte (eigene) Datenquelle löschen – Etiketten mit Verweis nutzen dann ihre mitgenommene Kopie.</summary>
    internal async Task DeleteAsync()
    {
        if (Selection is not { ReadOnly: false } entry) return;
        var text = string.Format(CultureInfo.CurrentCulture, DatabaseStrings.Database_Saved_DeleteConfirm, entry.Source.Name);
        bool ok = Confirm is { } confirm ? await confirm(DatabaseStrings.Database_Saved_Delete, text) : await Dialogs.ConfirmAsync(this, DatabaseStrings.Database_Saved_Delete, text, warning: true);
        if (!ok) return;
        try
        {
            _state.DataSources.Remove(entry.Source.Id);
            _status.Text = string.Format(CultureInfo.CurrentCulture, DatabaseStrings.Database_Saved_Deleted, entry.Source.Name);
        }
        catch (SavedDataSourceException ex)
        {
            _status.Text = ex.Message;
        }
        Fill();
    }

    /// <summary>
    /// Verbindung testen: öffnet die Datenbank bzw. liest die Datei und zählt die Datensätze (höchstens 10 000). Ziele auf
    /// anderen Rechnern gelten bei eigenen Datenquellen und Firmenvorgaben als bestätigt, sonst wird gefragt; „beim Öffnen
    /// abfragen“ fragt nach Benutzer und Passwort.
    /// </summary>
    internal async Task TestAsync()
    {
        if (Selection is not { } entry) return;
        var definition = SavedDataSources.Clone(entry.Source.Definition ?? new DatabaseSource());
        if (string.IsNullOrWhiteSpace(definition.Name)) definition.Name = DatabaseSchema.DatabaseNameFor(entry.Source.Name, new HashSet<string>(StringComparer.OrdinalIgnoreCase));
        for (int attempt = 0; attempt < 3; attempt++)
        {
            _status.Text = DatabaseStrings.Database_Connection_Testing;
            var context = TestContext(entry, definition);
            var work = Task.Run(() =>
            {
                try
                {
                    var records = DatabaseReader.Read(definition, context, new Dictionary<string, string>(), 10_000, CancellationToken.None);
                    return (Records: (RecordSet?)records, Error: (DatabaseException?)null);
                }
                catch (DatabaseException ex)
                {
                    return (Records: (RecordSet?)null, Error: ex);
                }
            });
            Pending = work;
            var (records, error) = await work;
            if (records is not null)
            {
                _status.Text = string.Format(CultureInfo.CurrentCulture, records.Truncated ? DatabaseStrings.Database_Saved_TestOkMany : DatabaseStrings.Database_Saved_TestOk,
                    entry.Source.Name, records.Count);
                return;
            }
            _status.Text = error!.Message;
            if (!await ResolveAsync(entry, definition, error)) return;
        }
    }

    // Rahmen des Tests: ohne Ordner eines Etiketts (Pfade der Datenquelle sind voll), Ziel bestätigt bei eigenen und Firmenvorgaben
    private DatabaseContext TestContext(SavedDataSourceEntry entry, DatabaseSource definition)
    {
        var cache = _state.Databases.Context();
        var context = new DatabaseContext { Logins = cache.Logins, ConfirmedTargets = cache.ConfirmedTargets, AllowUnencrypted = cache.AllowUnencrypted, DataSources = cache.DataSources };
        var trusted = new List<string>();
        if (entry.Trusted && DatabaseConnector.RemoteTarget(definition, context) is { } target) trusted.Add(target);
        if (entry.Trusted && DatabaseConnector.QueryKey(definition) is { } key) trusted.Add(key);
        return trusted.Count == 0 ? context : context.WithConfirmed(trusted);
    }

    private async Task<bool> ResolveAsync(SavedDataSourceEntry entry, DatabaseSource definition, DatabaseException error)
    {
        switch (error.Kind)
        {
            case DatabaseErrorKind.RemoteBlocked when DatabaseConnector.RemoteTarget(definition) is { } target:
            {
                var text = string.Format(CultureInfo.CurrentCulture, DatabaseStrings.Database_Remote_Text, target, entry.Source.Name);
                bool ok = Confirm is { } confirm ? await confirm(DatabaseStrings.Database_Remote_Title, text) : await Dialogs.ConfirmAsync(this, DatabaseStrings.Database_Remote_Title, text, warning: true);
                if (!ok) return false;
                _state.Databases.Confirm(target);
                return true;
            }
            case DatabaseErrorKind.QueryNotConfirmed when DatabaseConnector.QueryKey(definition) is { } key:
            {
                var text = string.Format(CultureInfo.CurrentCulture, DatabaseStrings.Database_Query_Text, entry.Source.Name, DatabaseConnector.DescribeTarget(definition), definition.Query?.Trim());
                bool ok = Confirm is { } confirm ? await confirm(DatabaseStrings.Database_Query_Title, text) : await Dialogs.ConfirmAsync(this, DatabaseStrings.Database_Query_Title, text, warning: true);
                if (!ok) return false;
                _state.Databases.Confirm(key);
                return true;
            }
            case DatabaseErrorKind.LoginFailed when definition.Connection?.Authentication == DatabaseAuthentication.Prompt:
                return await LoginDialog.AskAsync(this, definition);
            default:
                return false;
        }
    }

    /// <summary>Datensätze ansehen (Datensatz-Browser mit Suche) – über ein Etikett im Speicher, das auf die Datenquelle verweist.</summary>
    internal async Task BrowseAsync()
    {
        if (Selection is not { } entry) return;
        var document = new LabelDocument();
        var database = SavedDataSources.ForLabel(entry, new HashSet<string>(StringComparer.OrdinalIgnoreCase));
        document.PrimaryLabel.Databases.Add(database);
        // Eigene Datenquellen und Firmenvorgaben: Ziel und Abfrage gelten als bestätigt
        var context = TestContext(entry, database);
        foreach (var target in context.ConfirmedTargets) if (!_state.Databases.IsConfirmed(target)) _state.Databases.Confirm(target);
        var browser = RecordBrowser.ForDesigner(_state, document, SystemClock.Instance, database.Name);
        LastBrowser = browser;
        await browser.ShowAsync(this);
    }

    /// <summary>Im Designer verwenden: die Datenquelle kommt als Datenbank mit Verweis ins offene Etikett.</summary>
    internal void UseInDesigner()
    {
        if (Selection is not { } entry) return;
        _state.RequestPage("designer");
        _state.RequestUseDataSource(entry);
    }

    /// <summary>„Etikett aus Datenquelle drucken“ mit der gewählten Datenquelle.</summary>
    internal async Task PrintAsync()
    {
        var dialog = new DataSourcePrintDialog(_state, Selection);
        LastPrintDialog = dialog;
        await dialog.ShowAsync(this);
    }

    private async Task PickCompanyFileAsync()
    {
        if (TopLevel.GetTopLevel(this)?.StorageProvider is not { CanOpen: true } storage) return;
        var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = DatabaseStrings.Database_Saved_CompanyFile,
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType(DatabaseStrings.Database_Saved_FileType) { Patterns = ["*.json"] }, FilePickerFileTypes.All],
        });
        if (files.Count == 0 || files[0].TryGetLocalPath() is not { } path) return;
        _state.UpdateSettings(s => s with { DataSourcesFile = path });
        Trace.TraceInformation("Plakette: Datenquellen der Firma aus {0}", path);
    }

    // ================= Hilfen =================

    private Button Selected(Button button, bool own = false)
    {
        (own ? _needsOwn : _needsSelection).Add(button);
        button.IsEnabled = false;
        return button;
    }

    private static Button ToolButton(string glyph, string text, Action click)
    {
        var button = OptionsBuilder.Button(glyph, text, click);
        ToolTip.SetTip(button, text);
        return button;
    }

    private static Border Card(Control content, int column)
    {
        var card = new Border { Child = content, Padding = new Thickness(6) };
        card.Classes.Add("card");
        Grid.SetColumn(card, column);
        return card;
    }
}
