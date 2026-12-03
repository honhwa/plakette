// SPDX-License-Identifier: MIT
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Plakette.Core.Data;
using Plakette.Core.Data.Databases;
using Plakette.Core.Model;
using Plakette.Core.Resources;

namespace Plakette.UI.Databases;

/// <summary>
/// Datensätze auf der Seite Drucken: je führender Datenbank die Zahl der Datensätze und die Auswahl (alle bzw. wie im
/// Etikett eingestellt, gewählte, Nachschlagen per Scan), Etiketten je Datensatz, wenn sie beim Druck änderbar sind,
/// Aktualisieren und die Fehler der Datenbanken mit dem Knopf, der sie behebt (Zugriff erlauben, Anmelden).
/// </summary>
internal sealed class RecordCard : UserControl
{
    private readonly AppState _state;
    private readonly Action _changed;
    private readonly StackPanel _rows = new() { Spacing = 10 };
    private readonly Dictionary<string, IReadOnlyList<int>> _chosen = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _search = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> _copies = new(StringComparer.OrdinalIgnoreCase);
    private LabelDocument? _document;
    private IClock _clock = SystemClock.Instance;
    private string _signature = "";
    private int _generation = -1;

    public RecordCard(AppState state, Action changed)
    {
        _state = state;
        _changed = changed;
        var title = DatabaseUi.Text(DatabaseStrings.Database_Card_Title, "section");
        var refresh = DatabaseUi.Tool("", DatabaseStrings.Database_Browser_Refresh, 14);
        refresh.Click += (_, _) => _state.Databases.Reload();
        var head = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        head.Children.Add(title);
        Grid.SetColumn(refresh, 1);
        refresh.VerticalAlignment = VerticalAlignment.Bottom;
        head.Children.Add(refresh);
        var card = new Border { Child = _rows, Padding = new Thickness(14, 12) };
        card.Classes.Add("card");
        var root = new StackPanel();
        root.Children.Add(head);
        root.Children.Add(card);
        Content = root;
        IsVisible = false;
        void OnData()
        {
            Rebuild();
            _changed();
        }
        this.WhileAttached(() => _state.Databases.Changed += OnData, () => _state.Databases.Changed -= OnData);
    }

    /// <summary>Die gewählten Datensätze je Datenbank (Tests).</summary>
    internal IReadOnlyDictionary<string, IReadOnlyList<int>> Chosen => _chosen;

    /// <summary>Der zuletzt geöffnete Datensatz-Browser (Tests).</summary>
    internal RecordBrowser? LastBrowser { get; private set; }

    /// <summary>Die Suchfelder (Nachschlagen per Scan) je Datenbank (Tests).</summary>
    internal Dictionary<string, TextBox> SearchBoxes { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Übernimmt das offene Etikett: Auswahl bleibt beim selben Etikett, ein anderes (<see cref="AppState.LabelGeneration"/>)
    /// beginnt ohne Auswahl.
    /// </summary>
    public void Sync(LabelDocument document, int generation, IClock clock)
    {
        _document = document;
        _clock = clock;
        if (generation != _generation)
        {
            _generation = generation;
            _chosen.Clear();
            _search.Clear();
            _copies.Clear();
            _signature = "";
        }
        IsVisible = DatabaseJob.HasDatabases(document);
        Rebuild();
    }

    /// <summary>
    /// Der Plan für den Auftrag aus den geladenen Daten und der Auswahl; null ohne Datenbanken. Laden die Daten noch,
    /// kommt statt des Plans der Hinweis (er sperrt den Druck).
    /// </summary>
    public (DatabaseJob? Job, string? Pending) Job(LabelDocument document, IReadOnlyDictionary<string, string> prompts, IReadOnlyDictionary<string, long> starts, IClock clock)
    {
        if (!DatabaseJob.HasDatabases(document)) return (null, null);
        var values = DatabaseJob.VariableValues(document, prompts, starts, clock);
        if (_state.Databases.Data(document, values) is not { } data) return (null, DatabaseStrings.Database_Card_Loading);
        return (DatabaseJob.Build(document, data, values, Selections()), null);
    }

    /// <summary>Die Auswahl beim Druck je Datenbank.</summary>
    public Dictionary<string, DatabaseSelection> Selections()
    {
        var result = new Dictionary<string, DatabaseSelection>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in _chosen.Keys.Concat(_search.Keys).Concat(_copies.Keys).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            result[name] = new DatabaseSelection
            {
                Rows = _chosen.GetValueOrDefault(name),
                Search = _search.GetValueOrDefault(name),
                Copies = _copies.TryGetValue(name, out var copies) ? copies : null,
            };
        }
        return result;
    }

    /// <summary>Setzt die gewählten Datensätze (null = keine Auswahl, Einstellung des Etiketts gilt).</summary>
    internal void Choose(string database, IReadOnlyList<int>? rows)
    {
        if (rows is null || rows.Count == 0) _chosen.Remove(database);
        else _chosen[database] = rows;
        _signature = "";
        Rebuild();
        _changed();
    }

    /// <summary>Nachschlagen per Scan: Schlüssel im Suchfeld (leer = aus).</summary>
    internal void Search(string database, string? key)
    {
        if (string.IsNullOrWhiteSpace(key)) _search.Remove(database);
        else _search[database] = key.Trim();
        _signature = "";
        Rebuild();
        _changed();
    }

    /// <summary>Datensätze wählen (Datensatz-Browser mit Suche, Haken und Bereich); übernimmt die Auswahl mit „Übernehmen“.</summary>
    internal async Task ChooseAsync()
    {
        if (_document is null) return;
        var document = _document;
        var browser = RecordBrowser.ForSelection(_state, document, _clock, _chosen);
        LastBrowser = browser;
        await browser.ShowAsync(this);
        if (!browser.Accepted) return;
        var chosen = browser.Chosen;
        foreach (var root in DatabaseUi.Roots(document)) Choose(root.Name, chosen.GetValueOrDefault(root.Name));
    }

    /// <summary>Wird gleich (sobald die Daten geladen sind) die Auswahl der Datensätze gezeigt? (Tests)</summary>
    internal Task ChoosePending { get; private set; } = Task.CompletedTask;

    private void Rebuild()
    {
        if (_document is not { } document || !IsVisible) return;
        var values = DatabaseJob.VariableValues(document, new Dictionary<string, string>(), new Dictionary<string, long>(), _clock);
        var data = _state.Databases.Data(document, values);
        var roots = DatabaseUi.Roots(document);
        var signature = string.Join("\n", roots.Select(r => r.Name + "|" + r.SearchField + "|" + r.Records?.CopiesChangeableAtPrint + "|" + r.Records?.Mode + "|" + r.Records?.ShowAtPrint))
            + "|" + (data is null ? "-" : string.Join(",", data.Databases.Values.Select(l => l.Source.Name + ":" + (l.Records?.Count.ToString(CultureInfo.InvariantCulture) ?? l.Error))))
            + "|" + string.Join(",", _chosen.Select(c => c.Key + c.Value.Count)) + "|" + string.Join(",", _search.Select(c => c.Key + c.Value));
        if (signature == _signature) return;
        _signature = signature;
        _rows.Children.Clear();
        SearchBoxes.Clear();
        foreach (var root in roots)
        {
            LoadedDatabase? loaded = null;
            data?.Databases.TryGetValue(root.Name, out loaded);
            _rows.Children.Add(Row(root, loaded, data is null));
        }
        // Detailquellen (Verknüpfung) zeigen nur ihren Zustand
        var details = (document.PrimaryLabel.Databases ?? []).Where(d => d is not null && !roots.Contains(d)).ToList();
        foreach (var detail in details)
        {
            LoadedDatabase? loaded = null;
            data?.Databases.TryGetValue(detail.Name, out loaded);
            var text = loaded?.Error ?? (loaded?.Records is { } r ? string.Format(CultureInfo.CurrentCulture, DatabaseStrings.Database_Card_Detail, detail.Name, r.Count) : DatabaseStrings.Database_Card_Loading);
            _rows.Children.Add(DatabaseUi.Text(text, "caption"));
        }
        // „Etikett aus Datenquelle drucken“: sobald die Datensätze geladen sind, gleich zur Auswahl (Suche, Filter, Haken)
        if (_state.ChooseRecordsOnPrint && data is not null)
        {
            _state.ChooseRecordsOnPrint = false;
            if (roots.Any(r => data.Databases.TryGetValue(r.Name, out var l) && l.Records is not null))
            {
                var pending = new TaskCompletionSource();
                ChoosePending = pending.Task;
                Avalonia.Threading.Dispatcher.UIThread.Post(async () =>
                {
                    try { await ChooseAsync(); }
                    finally { pending.TrySetResult(); }
                });
            }
        }
    }

    private Control Row(DatabaseSource source, LoadedDatabase? loaded, bool loading)
    {
        var panel = new StackPanel { Spacing = 6 };
        var settings = source.Records ?? new RecordSelection();
        string summary;
        if (loading) summary = DatabaseStrings.Database_Card_Loading;
        else if (loaded?.Records is { } records)
        {
            string choice = _search.TryGetValue(source.Name, out var key) ? string.Format(CultureInfo.CurrentCulture, DatabaseStrings.Database_Card_Search, key)
                : _chosen.TryGetValue(source.Name, out var rows) ? string.Format(CultureInfo.CurrentCulture, DatabaseStrings.Database_Card_Chosen, rows.Count)
                : DatabaseWizard.ModeName(settings.Mode);
            summary = string.Format(CultureInfo.CurrentCulture, DatabaseStrings.Database_Card_Summary, source.Name, records.Count, choice);
        }
        else summary = source.Name;
        panel.Children.Add(DatabaseUi.Text(summary, "bodyStrong"));
        if (!loading && loaded?.Error is { } error)
        {
            var line = DatabaseUi.ErrorLine();
            line.Show(error);
            panel.Children.Add(line.Box);
            if (DatabaseUi.ResolveLabel(loaded) is { } label)
            {
                var resolve = DatabaseUi.Button(label);
                resolve.HorizontalAlignment = HorizontalAlignment.Left;
                resolve.Click += async (_, _) => await DatabaseUi.ResolveAsync(_state, this, loaded);
                panel.Children.Add(resolve);
            }
            return panel;
        }
        if (settings.ShowAtPrint && !_chosen.ContainsKey(source.Name) && !_search.ContainsKey(source.Name))
            panel.Children.Add(DatabaseUi.Text(DatabaseStrings.Database_Card_ChooseHint, "caption"));

        var buttons = new WrapPanel { Orientation = Orientation.Horizontal };
        var choose = DatabaseUi.Button(DatabaseStrings.Database_Card_Choose, "");
        choose.Margin = new Thickness(0, 0, 8, 4);
        choose.IsEnabled = loaded?.Records is not null;
        choose.Click += async (_, _) => await ChooseAsync();
        buttons.Children.Add(choose);
        if (_chosen.ContainsKey(source.Name) || _search.ContainsKey(source.Name))
        {
            var reset = DatabaseUi.Button(DatabaseStrings.Database_Card_Reset);
            reset.Margin = new Thickness(0, 0, 8, 4);
            reset.Click += (_, _) =>
            {
                _search.Remove(source.Name);
                Choose(source.Name, null);
            };
            buttons.Children.Add(reset);
        }
        panel.Children.Add(buttons);

        if (!string.IsNullOrEmpty(source.SearchField))
        {
            var search = new TextBox { Text = _search.GetValueOrDefault(source.Name) ?? "", PlaceholderText = string.Format(CultureInfo.CurrentCulture, DatabaseStrings.Database_Card_SearchHint, source.SearchField) };
            search.KeyDown += (_, e) =>
            {
                if (e.Key != Key.Enter) return;
                e.Handled = true;
                Search(source.Name, search.Text);
            };
            search.LostFocus += (_, _) =>
            {
                if ((search.Text ?? "").Trim() != (_search.GetValueOrDefault(source.Name) ?? "")) Search(source.Name, search.Text);
            };
            SearchBoxes[source.Name] = search;
            panel.Children.Add(DatabaseUi.Labeled(DatabaseStrings.Database_Card_Lookup, search));
        }
        if (settings.CopiesChangeableAtPrint)
        {
            var copies = new NumericUpDown { Minimum = 0, Maximum = Core.Zpl.ZplWriter.MaxQuantity, FormatString = "0", Width = 140, HorizontalAlignment = HorizontalAlignment.Left,
                Value = _copies.TryGetValue(source.Name, out var c) ? c : int.TryParse(settings.CopiesPerRecord, NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : null };
            copies.ValueChanged += (_, _) =>
            {
                if (copies.Value is { } v) _copies[source.Name] = (int)v;
                else _copies.Remove(source.Name);
                _changed();
            };
            panel.Children.Add(DatabaseUi.Labeled(DatabaseStrings.Database_Card_Copies, copies));
        }
        return panel;
    }
}
