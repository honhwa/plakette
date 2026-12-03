// SPDX-License-Identifier: MIT
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Plakette.Core.Data;
using Plakette.Core.Data.Databases;
using Plakette.Core.Settings;
using Plakette.Core.Format;
using Plakette.Core.Model;
using Plakette.Core.Resources;
using Plakette.UI.Designer;

namespace Plakette.UI.Databases;

/// <summary>Die Seiten des Datenbank-Assistenten.</summary>
internal enum WizardStep
{
    /// <summary>Willkommen.</summary>
    Welcome,
    /// <summary>Art der Datenbank.</summary>
    Kind,
    /// <summary>Verbindung: Datei, Server, DSN, Anmeldung, erweiterte Parameter, Verbindung testen.</summary>
    Connection,
    /// <summary>Aufbau einer Textdatei: Kodierung, getrennt/feste Breite, Trennzeichen, Qualifizierer, Kopfzeile.</summary>
    TextStructure,
    /// <summary>Tabellen und Felder, eigene Abfrage.</summary>
    Tables,
    /// <summary>Daten, Filter, Sortierung, SQL, Suche und Verknüpfung.</summary>
    Data,
    /// <summary>Etiketten je Datensatz und Datensatzauswahl.</summary>
    Copies,
    /// <summary>Objekte aufs Etikett legen.</summary>
    Objects,
    /// <summary>Verwendung im Etikett (nur beim Bearbeiten).</summary>
    Usage,
    /// <summary>Gespeicherte Datenquelle: Name, Beschreibung, Name der Felder im Etikett (Seite <i>Datenquellen</i>).</summary>
    Saved,
}

/// <summary>
/// Datenbank-Assistent: verbindet das Etikett Schritt für Schritt mit einer Datenbank (neu) bzw. zeigt alle Einstellungen
/// einer vorhandenen als frei wählbare Seiten (bearbeiten). Gearbeitet wird an einer Kopie; „Fertig“ übernimmt sie als
/// ein Schritt für Rückgängig, legt auf Wunsch je Feld ein Textobjekt an und speichert ein Passwort nur im
/// Anmeldespeicher bzw. für diese Sitzung – nie in der Etikettdatei. Für die Seite <i>Datenquellen</i> legt derselbe
/// Assistent gespeicherte Datenquellen an bzw. bearbeitet sie (<see cref="ForSaved"/>): ohne Etikett, mit der Seite
/// „Name und Speichern“ statt Etiketten je Datensatz und Objekten.
/// </summary>
internal sealed partial class DatabaseWizard
{
    private readonly AppState _state;
    private readonly DesignerSession? _session;
    // Gespeicherte Datenquelle (Seite Datenquellen): kein Etikett, nur ein leeres zum Prüfen von Namen und Werten
    private readonly LabelDocument _scratch = new();
    private readonly SavedDataSource? _saved;
    // Verweis der bearbeiteten Datenbank auf eine gespeicherte Datenquelle und deren Verbindung beim Öffnen
    private readonly SavedDataSourceEntry? _linked;
    private readonly string? _linkedConnection;
    private readonly IClock _clock;
    private readonly string? _originalName;
    private readonly ListBox _stepList = new();
    private readonly ContentControl _page = new();
    private readonly TextBlock _pageTitle = DatabaseUi.Text("", "subtitle");
    private readonly (Grid Box, TextBlock Text) _error = DatabaseUi.ErrorLine();
    private readonly Button _back = DatabaseUi.Button(DatabaseStrings.Database_Wizard_Back);
    private readonly Button _next = DatabaseUi.Button(DatabaseStrings.Database_Wizard_Next, accent: true);
    private readonly Button _finish = DatabaseUi.Button(DatabaseStrings.Database_Wizard_Finish, "", accent: true);
    private readonly Button _cancel = DatabaseUi.Button(DatabaseStrings.Database_Wizard_Cancel);
    private readonly HashSet<WizardStep> _visited = [];
    private readonly List<string> _extraTables = [];
    private DatabaseLink? _link;
    private string _password = "";
    private bool _createObjects = true;
    private bool _syncing;

    private DatabaseWizard(AppState state, DesignerSession? session, IClock clock, DatabaseSource? existing, DatabaseKind? kind, SavedDataSource? saved = null)
    {
        _state = state;
        _session = session;
        _clock = clock;
        _saved = saved;
        var label = CurrentLabel;
        if (existing is not null)
        {
            _originalName = existing.Name;
            Source = Clone(existing);
            // Verweis auf eine gespeicherte Datenquelle: der Assistent zeigt deren Verbindung (gilt beim Öffnen)
            if (session is not null && existing.SavedSource is not null && state.DataSources.Resolve(existing) is { Entry: { } entry } resolution)
            {
                _linked = entry;
                Source = Clone(resolution.Effective);
                _linkedConnection = ConnectionKey(Source);
            }
            _link = Clone((label.DatabaseLinks ?? []).FirstOrDefault(l => string.Equals(l.Detail, existing.Name, StringComparison.OrdinalIgnoreCase)));
            _createObjects = false;
        }
        else
        {
            Source = new DatabaseSource { Kind = kind ?? DatabaseKind.Csv };
            if (Source.Kind == DatabaseKind.Csv) Source.TextFile = new TextFileSettings();
        }
        KindChosen = existing is not null || kind is not null;

        var title = saved is not null
            ? existing is null ? DatabaseStrings.Database_Saved_NewTitle : string.Format(CultureInfo.CurrentCulture, DatabaseStrings.Database_Saved_EditTitle, saved.Name)
            : existing is null ? DatabaseStrings.Database_Wizard_Title : string.Format(CultureInfo.CurrentCulture, DatabaseStrings.Database_Wizard_EditTitle, existing.Name);
        Window = DatabaseUi.NewWindow(title, 980, 680);
        Window.Content = Build();
        GoTo(Steps[0]);
    }

    /// <summary>Das Fenster.</summary>
    public Window Window { get; }

    /// <summary>Die Datenbank, an der der Assistent arbeitet (Kopie).</summary>
    internal DatabaseSource Source { get; private set; }

    /// <summary>Bearbeiten statt neu anlegen?</summary>
    internal bool Editing => _originalName is not null;

    /// <summary>Wurde die Art beim Öffnen festgelegt (Schaltfläche je Art)?</summary>
    internal bool KindChosen { get; }

    /// <summary>Die aktuelle Seite.</summary>
    internal WizardStep Step { get; private set; }

    /// <summary>Wurde mit „Fertig“ übernommen?</summary>
    internal bool Finished { get; private set; }

    /// <summary>Für eine gespeicherte Datenquelle (Seite <i>Datenquellen</i>) statt für ein Etikett?</summary>
    internal bool SavedMode => _saved is not null;

    /// <summary>Die gespeicherte Datenquelle nach „Fertig“ (nur <see cref="SavedMode"/>); sonst null.</summary>
    internal SavedDataSourceEntry? SavedResult { get; private set; }

    /// <summary>Die gespeicherte Datenquelle, auf die die bearbeitete Datenbank verweist; null = keine.</summary>
    internal SavedDataSourceEntry? Linked => _linked;

    /// <summary>Name der gespeicherten Datenquelle (Seite „Name und Speichern“).</summary>
    internal string SavedName
    {
        get => _saved?.Name ?? "";
        set { if (_saved is not null) _saved.Name = value; }
    }

    /// <summary>Beschreibung der gespeicherten Datenquelle.</summary>
    internal string SavedDescription
    {
        get => _saved?.Description ?? "";
        set { if (_saved is not null) _saved.Description = value; }
    }

    // Das bearbeitete Etikett bzw. (gespeicherte Datenquelle) ein leeres
    private LabelDocument ViewDocument => _session?.View ?? _scratch;

    private Core.Model.LabelDefinition CurrentLabel => _session?.CurrentLabel ?? _scratch.PrimaryLabel;

    private List<Variable> SessionVariables => _session?.Variables ?? _scratch.PrimaryLabel.Variables;

    /// <summary>Laufende Arbeit im Hintergrund (Tabellen, Felder, Vorschau, Test) – Tests warten darauf.</summary>
    internal Task Pending { get; private set; } = Task.CompletedTask;

    /// <summary>Die angezeigte Fehlermeldung; leer = keine.</summary>
    internal string ErrorText => _error.Text.Text ?? "";

    /// <summary>Die Seiten in Reihenfolge (je nach Art und neu/bearbeiten).</summary>
    internal IReadOnlyList<WizardStep> Steps
    {
        get
        {
            var steps = new List<WizardStep>();
            if (!Editing) steps.Add(WizardStep.Welcome);
            if (!Editing && !KindChosen) steps.Add(WizardStep.Kind);
            steps.Add(WizardStep.Connection);
            if (Source.Kind == DatabaseKind.Csv) steps.Add(WizardStep.TextStructure);
            steps.Add(WizardStep.Tables);
            steps.Add(WizardStep.Data);
            if (SavedMode)
            {
                steps.Add(WizardStep.Saved);
                return steps;
            }
            steps.Add(WizardStep.Copies);
            steps.Add(Editing ? WizardStep.Usage : WizardStep.Objects);
            return steps;
        }
    }

    /// <summary>Neue Datenbank; mit <paramref name="kind"/> beginnt der Assistent ohne Auswahl der Art.</summary>
    public static DatabaseWizard New(AppState state, DesignerSession session, IClock clock, DatabaseKind? kind = null) => new(state, session, clock, null, kind);

    /// <summary>Vorhandene Datenbank bearbeiten (alle Seiten frei wählbar).</summary>
    public static DatabaseWizard Edit(AppState state, DesignerSession session, IClock clock, DatabaseSource source) => new(state, session, clock, source, null);

    /// <summary>
    /// Gespeicherte Datenquelle anlegen (<paramref name="entry"/> null, mit <paramref name="kind"/> ohne Auswahl der Art)
    /// bzw. eine eigene bearbeiten (Seite <i>Datenquellen</i>). „Fertig“ speichert sie in <see cref="AppState.DataSources"/>.
    /// </summary>
    public static DatabaseWizard ForSaved(AppState state, IClock clock, SavedDataSourceEntry? entry, DatabaseKind? kind = null)
    {
        var saved = entry is null ? new SavedDataSource { Id = SavedDataSources.NewId() } : SavedDataSources.Clone(entry.Source);
        return new DatabaseWizard(state, null, clock, saved.Definition is { } definition && entry is not null ? definition : null, kind, saved);
    }

    /// <summary>Zeigt den Assistenten modal und wartet.</summary>
    public Task ShowAsync(Visual owner) => DatabaseUi.ShowAsync(Window, owner);

    // ================= Rahmen =================

    private Control Build()
    {
        _stepList.Classes.Add("choice");
        _stepList.SelectionMode = SelectionMode.Single;
        _stepList.Width = 210;
        _stepList.Margin = new Thickness(0, 0, 16, 0);
        Avalonia.Automation.AutomationProperties.SetName(_stepList, DatabaseStrings.Database_Wizard_Steps);
        _stepList.SelectionChanged += (_, _) =>
        {
            if (_syncing || _stepList.SelectedItem is not ListBoxItem { Tag: WizardStep step }) return;
            if (CanJumpTo(step)) GoTo(step);
            else SyncSteps();
        };

        _back.Click += (_, _) => Move(-1);
        _next.Click += (_, _) => Move(+1);
        _finish.Click += (_, _) => Finish();
        _cancel.Click += (_, _) => Window.Close();
        _cancel.IsCancel = true;

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(_back);
        buttons.Children.Add(_next);
        buttons.Children.Add(_finish);
        buttons.Children.Add(_cancel);
        var footer = new DockPanel { Margin = new Thickness(0, 12, 0, 0) };
        DockPanel.SetDock(buttons, Dock.Right);
        footer.Children.Add(buttons);
        footer.Children.Add(_error.Box);
        _error.Box.VerticalAlignment = VerticalAlignment.Center;

        var scroller = new ScrollViewer { Content = _page, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled, Padding = new Thickness(0, 0, 12, 0) };
        var right = new DockPanel();
        DockPanel.SetDock(_pageTitle, Dock.Top);
        _pageTitle.Margin = new Thickness(0, 0, 0, 12);
        right.Children.Add(_pageTitle);
        right.Children.Add(scroller);

        var body = new DockPanel();
        DockPanel.SetDock(_stepList, Dock.Left);
        body.Children.Add(_stepList);
        body.Children.Add(right);

        var root = new DockPanel { Margin = new Thickness(20) };
        DockPanel.SetDock(footer, Dock.Bottom);
        root.Children.Add(footer);
        root.Children.Add(body);
        return root;
    }

    private static string StepName(WizardStep step) => step switch
    {
        WizardStep.Welcome => DatabaseStrings.Database_Step_Welcome,
        WizardStep.Kind => DatabaseStrings.Database_Step_Kind,
        WizardStep.Connection => DatabaseStrings.Database_Step_Connection,
        WizardStep.TextStructure => DatabaseStrings.Database_Step_TextStructure,
        WizardStep.Tables => DatabaseStrings.Database_Step_Tables,
        WizardStep.Data => DatabaseStrings.Database_Step_Data,
        WizardStep.Copies => DatabaseStrings.Database_Step_Copies,
        WizardStep.Objects => DatabaseStrings.Database_Step_Objects,
        WizardStep.Saved => DatabaseStrings.Database_Step_Saved,
        _ => DatabaseStrings.Database_Step_Usage,
    };

    /// <summary>Beim Bearbeiten ist jede Seite wählbar, neu nur schon besuchte und die nächste.</summary>
    private bool CanJumpTo(WizardStep step) => Editing || _visited.Contains(step);

    private void SyncSteps()
    {
        _syncing = true;
        try
        {
            var items = Steps.Select(s => new ListBoxItem
            {
                Content = StepName(s),
                Tag = s,
                IsEnabled = CanJumpTo(s) || s == Step,
            }).ToList();
            _stepList.ItemsSource = items;
            _stepList.SelectedItem = items.FirstOrDefault(i => (WizardStep)i.Tag! == Step);
        }
        finally
        {
            _syncing = false;
        }
        var steps = Steps;
        int at = steps.ToList().IndexOf(Step);
        _back.IsEnabled = at > 0;
        _next.IsVisible = at < steps.Count - 1;
        _finish.IsVisible = Editing || at == steps.Count - 1;
    }

    /// <summary>Zeigt eine Seite (baut sie aus dem Stand der Kopie neu).</summary>
    internal void GoTo(WizardStep step)
    {
        Step = step;
        _visited.Add(step);
        _error.Show(null);
        _pageTitle.Text = StepName(step);
        _page.Content = step switch
        {
            WizardStep.Welcome => WelcomePage(),
            WizardStep.Kind => KindPage(),
            WizardStep.Connection => ConnectionPage(),
            WizardStep.TextStructure => TextStructurePage(),
            WizardStep.Tables => TablesPage(),
            WizardStep.Data => DataPage(),
            WizardStep.Copies => CopiesPage(),
            WizardStep.Objects => ObjectsPage(),
            WizardStep.Saved => SavedPage(),
            _ => UsagePage(),
        };
        SyncSteps();
    }

    /// <summary>Eine Seite vor (nach Prüfung der aktuellen) bzw. zurück.</summary>
    internal bool Move(int direction)
    {
        var steps = Steps.ToList();
        int at = steps.IndexOf(Step);
        if (direction > 0 && CheckPage(Step) is { } problem)
        {
            _error.Show(problem);
            return false;
        }
        int target = Math.Clamp(at + direction, 0, steps.Count - 1);
        if (target == at) return false;
        GoTo(steps[target]);
        return true;
    }

    /// <summary>Der Fehler der Seite, der „Weiter“ verhindert; null = in Ordnung.</summary>
    private string? CheckPage(WizardStep step)
    {
        var c = Source.Connection ??= new DatabaseConnection();
        switch (step)
        {
            case WizardStep.Connection:
                if (DatabaseConnector.Unavailable(Source) is { } reason) return reason;
                switch (Source.Kind)
                {
                    case DatabaseKind.Csv or DatabaseKind.Excel or DatabaseKind.Access or DatabaseKind.Sqlite or DatabaseKind.Dbase:
                        if (string.IsNullOrWhiteSpace(c.FilePath)) return DatabaseStrings.Database_Wizard_FileRequired;
                        break;
                    case DatabaseKind.Odbc or DatabaseKind.Oracle:
                        if (string.IsNullOrWhiteSpace(c.Dsn)) return DatabaseStrings.Database_Wizard_DsnRequired;
                        break;
                    default:
                        if (string.IsNullOrWhiteSpace(c.Server) && !(Source.Kind == DatabaseKind.SqlServer && !string.IsNullOrWhiteSpace(c.FilePath)))
                            return DatabaseStrings.Database_Wizard_ServerRequired;
                        break;
                }
                if (ParameterProblem is { } parameters) return parameters;
                return null;
            case WizardStep.Tables:
                if (string.IsNullOrWhiteSpace(Source.Query) && Source.Kind is not (DatabaseKind.Csv or DatabaseKind.Dbase)
                    && !Source.Tables.Any(t => !string.IsNullOrWhiteSpace(t.Name)))
                    return DatabaseStrings.Database_Wizard_TableRequired;
                if (!SqlQueryBuilder.AllFields(Source).Any(f => f.Include)) return DatabaseStrings.Database_Wizard_FieldsRequired;
                return FieldProblem();
            case WizardStep.Data:
                return FilterProblem(Source.Filter);
            case WizardStep.Saved when _saved is not null:
                return SavedDataSources.Check(_saved, _state.DataSources.Entries);
            default:
                return null;
        }
    }

    /// <summary>Feldnamen gültig und eindeutig?</summary>
    private string? FieldProblem()
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var field in SqlQueryBuilder.AllFields(Source))
        {
            if (!Variable.IsValidName(field.Name))
                return string.Format(CultureInfo.CurrentCulture, Strings.Data_Variable_NameInvalid, field.Name, Variable.MaxNameLength);
            if (!names.Add(field.Name)) return string.Format(CultureInfo.CurrentCulture, Strings.Data_Variable_NameDuplicate, field.Name);
        }
        return null;
    }

    /// <summary>Bedingung ohne Feld (Designprüfung „Feld nicht gewählt“).</summary>
    private static string? FilterProblem(FilterGroup? group)
    {
        if (group is null) return null;
        if ((group.Conditions ?? []).Any(c => c is not null && string.IsNullOrWhiteSpace(c.Field))) return DatabaseStrings.Database_Filter_FieldMissing;
        foreach (var child in group.Groups ?? [])
            if (FilterProblem(child) is { } problem) return problem;
        return null;
    }

    // ================= Fertig =================

    /// <summary>
    /// Übernimmt die Datenbank ins Etikett (ein Schritt für Rückgängig), mit Verknüpfung und – neu und gewünscht – je
    /// Feld einem Textobjekt; legt das Passwort im Anmeldespeicher bzw. für diese Sitzung ab. false bei einem Fehler.
    /// </summary>
    internal bool Finish()
    {
        if (_saved is not null && string.IsNullOrWhiteSpace(_saved.Name)) _saved.Name = SuggestedSavedName();
        foreach (var step in Steps)
        {
            if (step is WizardStep.Welcome or WizardStep.Kind) continue;
            if (CheckPage(step) is { } problem)
            {
                if (Step != step) GoTo(step);
                _error.Show(problem);
                return false;
            }
        }
        if (_saved is not null) return FinishSaved(_saved);
        var session = _session!;
        var label = session.CurrentLabel;
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var v in session.Variables) if (v is not null) taken.Add(v.Name);
        foreach (var f in label.Functions ?? []) if (f is not null) taken.Add(f.Name);
        foreach (var d in label.Databases ?? []) if (d is not null && !string.Equals(d.Name, _originalName, StringComparison.OrdinalIgnoreCase)) taken.Add(d.Name);

        if (string.IsNullOrWhiteSpace(Source.Name))
            Source.Name = DatabaseSchema.DatabaseNameFor(Source.Tables.FirstOrDefault(t => !string.IsNullOrWhiteSpace(t.Name))?.Name ?? Source.Connection.FilePath ?? Source.Connection.Dsn ?? Source.Connection.Database, taken);
        else if (!Variable.IsValidName(Source.Name))
        {
            _error.Show(string.Format(CultureInfo.CurrentCulture, Strings.Data_Variable_NameInvalid, Source.Name, Variable.MaxNameLength));
            return false;
        }
        else if (taken.Contains(Source.Name))
        {
            _error.Show(string.Format(CultureInfo.CurrentCulture, Strings.Data_Variable_NameDuplicate, Source.Name));
            return false;
        }
        taken.Add(Source.Name);
        Source.NeedsReconnect = false;
        Source.ReconnectHint = null;
        // Verweis auf eine gespeicherte Datenquelle: Wer die Verbindung hier ändert, löst ihn (gilt dann nur für dieses Etikett)
        if (_linked is not null && ConnectionKey(Source) != _linkedConnection) Source.SavedSource = null;

        // Weitere gewählte Tabellen werden eigene Datenbanken (je Datenbank eine Tabelle)
        var created = new List<DatabaseSource> { Source };
        foreach (var table in _extraTables)
        {
            var extra = Clone(Source);
            extra.Name = DatabaseSchema.DatabaseNameFor(table, taken);
            extra.Tables = [new DatabaseTable { Name = table }];
            extra.Filter = null;
            extra.Sort = [];
            extra.SearchField = null;
            created.Add(extra);
        }
        SavePassword(created);
        // Was der Benutzer im Assistenten selbst eingerichtet hat, gilt als bestätigt (Ziel und eigene Abfrage)
        var cacheContext = _state.Databases.Context();
        foreach (var made in created)
        {
            if (DatabaseConnector.RemoteTarget(made, cacheContext) is { } remote && !_state.Databases.IsConfirmed(remote)) _state.Databases.Confirm(remote);
            if (DatabaseConnector.QueryKey(made) is { } query && !_state.Databases.IsConfirmed(query)) _state.Databases.Confirm(query);
        }

        var oldName = _originalName;
        var source = Source;
        var link = _link is { } l && !string.IsNullOrWhiteSpace(l.Master) && !string.IsNullOrWhiteSpace(l.MasterField) && !string.IsNullOrWhiteSpace(l.DetailField) ? l : null;
        session.Edit(document =>
        {
            var target = document.PrimaryLabel;
            var list = target.Databases ??= [];
            int at = oldName is null ? -1 : list.FindIndex(d => string.Equals(d?.Name, oldName, StringComparison.OrdinalIgnoreCase));
            if (at >= 0) list[at] = source;
            else list.Add(source);
            list.AddRange(created.Skip(1));
            var links = target.DatabaseLinks ??= [];
            links.RemoveAll(x => x is not null && string.Equals(x.Detail, oldName ?? source.Name, StringComparison.OrdinalIgnoreCase));
            if (oldName is not null && !string.Equals(oldName, source.Name, StringComparison.OrdinalIgnoreCase))
                Rename(document, oldName, source.Name);
            if (link is not null)
            {
                link.Detail = source.Name;
                links.Add(link);
            }
            if (_createObjects && oldName is null) AddObjects(document, source);
        });
        Finished = true;
        Window.Close();
        return true;
    }

    /// <summary>
    /// Gespeicherte Datenquelle übernehmen: Name der Felder (falls leer), Schlüssel im Anmeldespeicher, Passwort, Ziel und
    /// eigene Abfrage als bestätigt, dann speichern. false bei einem Fehler (steht in der Fehlerzeile).
    /// </summary>
    private bool FinishSaved(SavedDataSource saved)
    {
        if (string.IsNullOrWhiteSpace(Source.Name))
            Source.Name = DatabaseSchema.DatabaseNameFor(saved.Name, new HashSet<string>(StringComparer.OrdinalIgnoreCase));
        Source.NeedsReconnect = false;
        Source.ReconnectHint = null;
        Source.SavedSource = null;
        // Gespeicherte Datenquellen gelten für alle Etiketten: Dateien mit vollem Pfad
        if (Source.Connection?.FilePath is { Length: > 0 } file && !Path.IsPathFullyQualified(file))
        {
            try { Source.Connection.FilePath = Path.GetFullPath(file); }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { /* bleibt, wie eingegeben; der Leser meldet es */ }
        }
        if (Source.Connection?.Authentication == DatabaseAuthentication.CredentialStore && string.IsNullOrWhiteSpace(Source.Connection.CredentialKey))
            Source.Connection.CredentialKey = SavedDataSources.CredentialKeyFor(saved);
        saved.Definition = Source;
        try
        {
            SavedResult = _state.DataSources.Save(saved);
        }
        catch (SavedDataSourceException ex)
        {
            _error.Show(ex.Message);
            return false;
        }
        SavePassword([Source]);
        var cacheContext = _state.Databases.Context();
        if (DatabaseConnector.RemoteTarget(Source, cacheContext) is { } remote && !_state.Databases.IsConfirmed(remote)) _state.Databases.Confirm(remote);
        if (DatabaseConnector.QueryKey(Source) is { } query && !_state.Databases.IsConfirmed(query)) _state.Databases.Confirm(query);
        Finished = true;
        Window.Close();
        return true;
    }

    /// <summary>Vorschlag für den Namen einer gespeicherten Datenquelle: Datei, Datenbank, DSN bzw. Tabelle.</summary>
    internal string SuggestedSavedName()
    {
        var c = Source.Connection ?? new DatabaseConnection();
        if (!string.IsNullOrWhiteSpace(c.FilePath)) return Path.GetFileName(c.FilePath.Trim());
        if (!string.IsNullOrWhiteSpace(c.Database)) return c.Database.Trim();
        if (!string.IsNullOrWhiteSpace(c.Dsn)) return c.Dsn.Trim();
        return Source.Tables.FirstOrDefault(t => !string.IsNullOrWhiteSpace(t.Name))?.Name ?? DatabaseUi.KindName(Source.Kind);
    }

    /// <summary>Art, Verbindung und Textdatei als Text (Vergleich: hat der Benutzer die Verbindung geändert?).</summary>
    private static string ConnectionKey(DatabaseSource source) =>
        source.Kind + "\u001F" + JsonSerializer.Serialize(source.Connection, LabelFile.JsonOptions) + "\u001F" + JsonSerializer.Serialize(source.TextFile, LabelFile.JsonOptions);

    /// <summary>Passwort ablegen: Anmeldespeicher (gebunden an das Ziel) bzw. nur für diese Sitzung; danach aus dem Feld löschen.</summary>
    private void SavePassword(List<DatabaseSource> sources)
    {
        if (_password.Length == 0) return;
        foreach (var source in sources)
        {
            switch (source.Connection?.Authentication)
            {
                case DatabaseAuthentication.CredentialStore:
                    if (string.IsNullOrWhiteSpace(source.Connection.CredentialKey)) source.Connection.CredentialKey = "plakette/" + source.Name.ToLowerInvariant();
                    DatabaseLogins.Current.Save(source, _password);
                    // Name für die Seite Einstellungen: Art, Server, Datenbank, Benutzer statt Schlüssel mit Prüfwert
                    _state.UpdateSettings(s => ViewMemory.WithSecretName(s, DatabaseLogins.ModuleId, DatabaseLogins.StoreKey(source), DatabaseUi.Describe(source)));
                    break;
                case DatabaseAuthentication.Prompt:
                    DatabaseLogins.Current.Remember(source, source.Connection.UserName, _password);
                    break;
            }
        }
        _password = "";
    }

    /// <summary>Verweise auf „Alt.Feld“ in Inhalten werden „Neu.Feld“ (Umbenennen der Datenbank).</summary>
    private static void Rename(LabelDocument document, string oldName, string newName)
    {
        foreach (var item in ItemTree.Flatten(document.Items))
        {
            switch (item)
            {
                case TextItemBase text:
                    text.Content = RenameIn(text.Content, oldName, newName);
                    break;
                case BarcodeItem barcode:
                    barcode.Content = RenameIn(barcode.Content, oldName, newName);
                    break;
            }
        }
        foreach (var link in document.PrimaryLabel.DatabaseLinks ?? [])
        {
            if (link is null) continue;
            if (string.Equals(link.Master, oldName, StringComparison.OrdinalIgnoreCase)) link.Master = newName;
        }
    }

    /// <summary>Ersetzt „{Alt.“ durch „{Neu.“ in einem Inhalt (nur in Platzhaltern).</summary>
    internal static string RenameIn(string? content, string oldName, string newName)
    {
        var template = Template.Parse(content);
        if (!template.IsValid) return content ?? "";
        var sb = new System.Text.StringBuilder();
        foreach (var part in template.Parts)
        {
            if (!part.IsPlaceholder)
            {
                sb.Append(Template.Escape(part.Text));
                continue;
            }
            var name = part.Text;
            int dot = name.IndexOf('.', StringComparison.Ordinal);
            if (dot > 0 && string.Equals(name[..dot], oldName, StringComparison.OrdinalIgnoreCase)) name = newName + name[dot..];
            sb.Append(Template.Placeholder(name));
        }
        return sb.ToString();
    }

    /// <summary>Je eingelesenem Feld ein Textobjekt untereinander, oben links beginnend (Erzeugen der Objekte).</summary>
    private static void AddObjects(LabelDocument document, DatabaseSource source)
    {
        const double step = 5;
        double y = 2;
        foreach (var field in SqlQueryBuilder.AllFields(source).Where(f => f.Include))
        {
            var item = new TextItem { Name = field.Name, Content = Template.Placeholder(source.Name + "." + field.Name), X = 2, Y = y };
            while (ItemTree.Flatten(document.Items).Any(i => string.Equals(i.Id, item.Id, StringComparison.OrdinalIgnoreCase))) item.Id = LabelItem.NewId();
            document.Items.Add(item);
            y += step;
            if (y > document.Setup.HeightMm - step) y = 2;
        }
    }

    // ================= Hilfen =================

    /// <summary>Tiefe Kopie über das Dateiformat (alle Eigenschaften, auch unbekannte).</summary>
    private static DatabaseSource Clone(DatabaseSource source)
    {
        var document = new LabelDocument();
        document.PrimaryLabel.Databases = [source];
        var copy = LabelFile.DeserializeExact(LabelFile.Serialize(document));
        return copy.PrimaryLabel.Databases[0];
    }

    private static DatabaseLink? Clone(DatabaseLink? link) => link is null ? null : new DatabaseLink
    {
        Master = link.Master,
        MasterField = link.MasterField,
        Detail = link.Detail,
        DetailField = link.DetailField,
    };

    /// <summary>Rahmen zum Lesen im Assistenten: wie der Zwischenspeicher, mit dem eben eingegebenen Passwort.</summary>
    private DatabaseContext Context()
    {
        var context = _state.Databases.Context();
        // Gespeicherte Datenquelle: Pfade gelten nicht ab dem Ordner des offenen Etiketts
        if (SavedMode) context = new DatabaseContext { Logins = context.Logins, ConfirmedTargets = context.ConfirmedTargets, AllowUnencrypted = context.AllowUnencrypted, DataSources = context.DataSources };
        var target = DatabaseConnector.RemoteTarget(Source, context);
        // Was der Benutzer hier selbst eingibt, ist bestätigt (Ziel und eigene Abfrage)
        var confirmed = new HashSet<string>(context.ConfirmedTargets, StringComparer.OrdinalIgnoreCase);
        if (target is not null) confirmed.Add(target);
        if (DatabaseConnector.QueryKey(Source) is { } key) confirmed.Add(key);
        return new DatabaseContext
        {
            LabelFolder = context.LabelFolder,
            ConfirmedTargets = confirmed,
            AllowUnencrypted = context.AllowUnencrypted,
            Logins = _password.Length > 0 ? new TypedLogin(Source.Connection?.UserName, _password) : context.Logins,
            Culture = CultureInfo.CurrentCulture,
        };
    }

    /// <summary>Das eben eingegebene Passwort für Tests und Vorschau im Assistenten.</summary>
    private sealed class TypedLogin(string? user, string password) : IDatabaseLogins
    {
        public DatabaseLogin? Get(DatabaseSource database) => new(user, new Core.Extensibility.SecretValue(password));
    }

    /// <summary>Werte der Variablen (Standardwerte) für Filter und Parameter.</summary>
    private IReadOnlyDictionary<string, string> Values() => DatabaseUi.DefaultValues(ViewDocument, _clock);

    /// <summary>Startet Arbeit im Hintergrund; das Ergebnis kommt auf dem UI-Thread an <paramref name="done"/>.</summary>
    private void Run<T>(Func<CancellationToken, T> work, Action<T> done, Action<string> failed)
    {
        var source = Clone(Source);
        Pending = RunAsync();

        async Task RunAsync()
        {
            try
            {
                var result = await Task.Run(() => work(CancellationToken.None));
                done(result);
            }
            catch (DatabaseException ex)
            {
                failed(ex.Message);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                Trace.TraceError($"Plakette: Datenbank-Assistent: {ex}");
                failed(string.Format(CultureInfo.CurrentCulture, DatabaseStrings.Database_Error_QueryFailed, ex.GetType().Name));
            }
            _ = source;
        }
    }

    private static TextBlock Hint(string text)
    {
        var block = DatabaseUi.Text(text, "caption");
        block.Margin = new Thickness(0, 0, 0, 10);
        return block;
    }

    private static Border Separator() => new() { Height = 1, Margin = new Thickness(0, 8, 0, 12), Background = Brushes.Transparent };

    private static string Json(object value) => JsonSerializer.Serialize(value);
}
