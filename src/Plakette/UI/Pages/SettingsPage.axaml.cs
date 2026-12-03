// SPDX-License-Identifier: MIT
using System.Globalization;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Plakette.Core.Localization;
using Plakette.Core.Resources;
using Plakette.Core.Settings;
using Plakette.Services;

namespace Plakette.UI.Pages;

/// <summary>Eintrag der Sprachauswahl: Code ("" = Systemsprache) und angezeigter Name.</summary>
public sealed record LanguageChoice(string Code, string Label);

/// <summary>
/// Einstellungen (Spezifikation §9.3): Sprache, Einheit, Raster (Größe, anzeigen, fangen), Standardordner, zuletzt
/// geöffnetes Etikett beim Start laden. Jede Änderung gilt und speichert sofort.
/// </summary>
public partial class SettingsPage : UserControl, IPage, ISearchPage
{
    private readonly AppState _state = null!;
    private readonly Options.OptionsSections _options = null!;
    private bool _loading;
    private bool _shown;

    /// <summary>Für den XAML-Vorschauer.</summary>
    public SettingsPage() => InitializeComponent();

    internal SettingsPage(AppState state)
    {
        InitializeComponent();
        _state = state;
        GridBox.Minimum = (decimal)SettingsStore.MinGridMm;
        GridBox.Maximum = (decimal)SettingsStore.MaxGridMm;
        GridSizeCard.Description = string.Format(CultureInfo.CurrentCulture, PageStrings.Page_Settings_GridSizeText,
            SettingsStore.MinGridMm.ToString("0.0", CultureInfo.CurrentCulture), SettingsStore.MaxGridMm.ToString("0", CultureInfo.CurrentCulture));
        BuildLanguages();
        state.SettingsChanged += (_, _) => { if (!_loading && _shown) Load(); };
        state.SettingsProblemChanged += UpdateProblem;

        StoreText.Text = state.IsDemo && !state.Strict
            ? PageStrings.Page_Settings_StoreDemo
            : string.Format(CultureInfo.CurrentCulture, PageStrings.Page_Settings_StoredIn, DisplayPath(SafeSettingsPath()));
        StoreFolderLink.IsVisible = !state.IsDemo || state.Strict;
        // B18: alle weiteren Bereiche der Optionen und die Sprungmarken oben
        _options = new Options.OptionsSections(state, OptionsHost);
        BuildSectionLinks();
        // C10: Abschnitt „KI-Assistenten“ (UI/Ai/SettingsPage.Ai.cs)
        BuildAiSection();
        LockByPolicy();
        AttachSearch();
        Load();
    }

    // ================= Suche =================

    private Options.SettingsSearch _search = null!;

    /// <summary>Die Suche (Tests).</summary>
    internal Options.SettingsSearch Search => _search;

    private void AttachSearch()
    {
        SearchBox.PlaceholderText = string.Format(CultureInfo.CurrentCulture, OptionsStrings.Options_Search_Placeholder, Shortcuts.Display("F"));
        var keys = PolicyControls().ToDictionary(p => p.Control, p => p.Property);
        _search = new Options.SettingsSearch([SettingsRoot], keys, [SectionLinks, StoreRow], [ProblemNotice, SearchBox, NoMatchText]);
        SearchBox.TextChanged += (_, _) => ApplySearch();
        SearchBox.KeyDown += (_, e) =>
        {
            if (e.Key != Avalonia.Input.Key.Escape || string.IsNullOrEmpty(SearchBox.Text)) return;
            SearchBox.Text = "";
            e.Handled = true;
        };
    }

    private void ApplySearch()
    {
        int hits = _search.Apply(SearchBox.Text);
        NoMatchText.Text = string.Format(CultureInfo.CurrentCulture, OptionsStrings.Options_Search_NoMatch, SearchBox.Text?.Trim());
        NoMatchText.IsVisible = hits == 0;
        Scroller.Offset = default;
    }

    /// <summary>Setzt den Suchtext (Bilder von <c>--screenshots</c>, Tests); leer = alles zeigen.</summary>
    internal void SetSearchText(string text) => SearchBox.Text = text;

    /// <inheritdoc/>
    public bool FocusSearch()
    {
        SearchBox.Focus();
        SearchBox.SelectAll();
        return true;
    }

    /// <summary>Die Abschnitte (Optionen) zum Hinspringen.</summary>
    internal Options.OptionsSections Options => _options;

    private void BuildSectionLinks()
    {
        var sections = new List<(string Title, Control Target)>
        {
            (PageStrings.Page_Settings_GeneralSection, GeneralHeader),
            (PageStrings.Page_Settings_GridSection, GridHeader),
            (PageStrings.Page_Settings_FilesSection, FilesHeader),
        };
        sections.AddRange(_options.Sections.Select(s => (s.Title, (Control)s.Header)));
        foreach (var (title, target) in sections)
        {
            var link = new Button { Content = title, Padding = new Avalonia.Thickness(10, 4) };
            link.Click += (_, _) => target.BringIntoView();
            SectionLinks.Children.Add(link);
        }
    }

    /// <summary>Die Steuerelemente der festen Karten oben mit dem Namen ihrer Einstellung.</summary>
    private (Control Control, string Property)[] PolicyControls() =>
    [
        (LanguageBox, nameof(PlaketteSettings.Language)), (UnitBox, nameof(PlaketteSettings.Unit)), (GridBox, nameof(PlaketteSettings.GridMm)),
        (ShowGridToggle, nameof(PlaketteSettings.ShowGrid)), (SnapToggle, nameof(PlaketteSettings.SnapToGrid)),
        (FolderButton, nameof(PlaketteSettings.LastFolder)), (OpenLastToggle, nameof(PlaketteSettings.OpenLastOnStart)),
    ];

    /// <summary>Was eine Richtlinie festlegt, lässt sich hier nicht ändern (Kapitel 14 IC-346).</summary>
    private void LockByPolicy()
    {
        foreach (var (control, property) in PolicyControls())
        {
            if (!_state.IsLocked(property)) continue;
            control.IsEnabled = false;
            ToolTip.SetTip(control, Core.Resources.OptionsStrings.Options_Policy_LockedTip);
        }
    }

    /// <inheritdoc/>
    public void OnShown()
    {
        _shown = true;
        Load();
    }

    /// <inheritdoc/>
    public void OnHidden() => _shown = false;

    /// <inheritdoc/>
    public Task PrepareScreenshotAsync()
    {
        Scroller.Offset = default;
        Load();
        return Ui.IdleAsync();
    }

    // ================= Laden =================

    private void Load()
    {
        _loading = true;
        try
        {
            var s = _state.Settings;
            UpdateProblem();
            var language = UiLanguage.Normalize(s.Language);
            LanguageBox.SelectedItem = LanguageBox.Items.OfType<LanguageChoice>().FirstOrDefault(c => c.Code == language);
            UnitBox.SelectedItem = UnitBox.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (string?)i.Tag == s.Unit.ToString()) ?? UnitBox.Items[0];
            GridBox.Value = (decimal)Math.Round(s.GridMm, 2);
            ShowGridToggle.IsChecked = s.ShowGrid;
            SnapToggle.IsChecked = s.SnapToGrid;
            FolderCard.Description = s.LastFolder.Length == 0
                ? PageStrings.Page_Settings_FolderNone
                : string.Format(CultureInfo.CurrentCulture, PageStrings.Page_Settings_FolderText, DisplayPath(s.LastFolder));
            OpenLastToggle.IsChecked = s.OpenLastOnStart;
            _options?.Load();
        }
        finally
        {
            _loading = false;
        }
    }

    private void UpdateProblem()
    {
        ProblemNotice.IsVisible = _state.SettingsProblem is not null;
        ProblemText.Text = _state.SettingsProblem ?? "";
    }

    // ================= Ändern =================

    /// <summary>Auswahl: Systemsprache, dann jede Sprache mit eigener Sprachdatei unter ihrem eigenen Namen.</summary>
    private void BuildLanguages()
    {
        var choices = new List<LanguageChoice> { new("", Strings.Language_System) };
        choices.AddRange(UiLanguage.Supported.Select(code => new LanguageChoice(code, UiLanguage.DisplayName(code))));
        LanguageBox.ItemsSource = choices;
    }

    /// <summary>Gespeichert wird sofort; die Oberfläche wechselt die Sprache erst beim nächsten Start.</summary>
    private void Language_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_loading || LanguageBox?.SelectedItem is not LanguageChoice choice) return;
        _state.UpdateSettings(s => s with { Language = choice.Code });
    }

    private void Unit_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_loading || UnitBox?.SelectedItem is not ComboBoxItem { Tag: string tag } || !Enum.TryParse<MeasureUnit>(tag, out var unit)) return;
        _state.UpdateSettings(s => s with { Unit = unit });
    }

    private void Grid_ValueChanged(object? sender, NumericUpDownValueChangedEventArgs e)
    {
        if (_loading || e.NewValue is not { } value) return;
        _state.UpdateSettings(s => s with { GridMm = (double)value });
    }

    private void ShowGrid_Click(object? sender, RoutedEventArgs e) =>
        _state.UpdateSettings(s => s with { ShowGrid = ShowGridToggle.IsChecked == true });

    private void Snap_Click(object? sender, RoutedEventArgs e) =>
        _state.UpdateSettings(s => s with { SnapToGrid = SnapToggle.IsChecked == true });

    private void OpenLast_Click(object? sender, RoutedEventArgs e) =>
        _state.UpdateSettings(s => s with { OpenLastOnStart = OpenLastToggle.IsChecked == true });

    private void ChooseFolder_Click(object? sender, RoutedEventArgs e) => Ui.Run(_state, async () =>
    {
        if (await _state.PickFolderAsync() is { } folder) _state.UpdateSettings(s => s with { LastFolder = folder });
    }, Strings.App_Command_ChooseFolder);

    private void OpenFolder_Click(object? sender, RoutedEventArgs e)
    {
        var folder = Path.GetDirectoryName(SafeSettingsPath()) ?? "";
        if (folder.Length == 0 || !Directory.Exists(folder))
        {
            _state.Report(NoticeKind.Info, PageStrings.Page_Shared_FolderMissing);
            return;
        }
        if (Shell.ShowInExplorer(folder) is { } error) _state.Report(NoticeKind.Warning, error);
    }

    private static string SafeSettingsPath()
    {
        try { return SettingsStore.DefaultPath; }
        catch (Exception ex) when (ex is not OutOfMemoryException) { return "einstellungen.json"; }
    }

    /// <summary>Pfad mit „~“ statt dem Benutzerordner (Linux und macOS), unter Windows unverändert.</summary>
    private static string DisplayPath(string path)
    {
        if (OperatingSystem.IsWindows()) return path;
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return home.Length > 0 && path.StartsWith(home, StringComparison.Ordinal) ? "~" + path[home.Length..] : path;
    }
}
