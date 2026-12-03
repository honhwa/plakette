// SPDX-License-Identifier: MIT
using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Plakette.Core.Data;
using Plakette.Core.Format;
using Plakette.Core.Forms;
using Plakette.Core.Model;
using Plakette.Core.Resources;

namespace Plakette.UI.Forms;

/// <summary>
/// Die Seite Formulare (Formular-Designer, Kapitel 14 UI-020 … UI-239, FO-090 … FO-210, NL-014 … NL-030): links die
/// Solution (Etiketten, Formulare, Variablen der Solution), in der Mitte Befehlsleiste, Werkzeugkasten und Arbeitsfläche,
/// rechts Eigenschaften, Ereignisse mit Aktionen und die Prüfung. Formulare laufen eingebettet oder im eigenen Fenster,
/// auf Wunsch mit Debugger.
/// </summary>
internal sealed partial class FormsPage : UserControl, IPage
{
    private readonly TreeView _tree = new();
    private readonly FormView _preview;
    private readonly FormCanvas _canvas;
    private readonly ScrollViewer _canvasScroll = new() { HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto };
    private readonly ContentControl _center = new();
    private readonly StackPanel _properties = new() { Spacing = 8 };
    private readonly StackPanel _events = new() { Spacing = 8 };
    private readonly ListBox _issues = new();
    private readonly TabControl _tabs = new();
    private readonly WrapPanel _toolbox = new();
    private readonly TextBlock _status = FormUi.Text("", "caption");
    private readonly List<Button> _formButtons = [];
    private readonly Stack<string> _undo = new();
    private readonly Stack<string> _redo = new();
    private FormView? _embedded;
    private string? _selectedEvent;
    private object? _treeSelection;

    /// <summary>Für den XAML-Vorschauer nicht gedacht.</summary>
    public FormsPage() : this(null!)
    {
    }

    internal FormsPage(AppState state)
    {
        State = state;
        _preview = new FormView(state, state is null ? new FormServices() : FormAppServices.For(state), FormActionPolicy.ConfirmAll);
        _canvas = new FormCanvas(_preview);
        _canvas.SelectionChanged += ShowSelection;
        _canvas.Changing += Snapshot;
        _canvas.Changed += () => { Edited(); ShowSelection(); };
        _canvas.KeyDown += OnCanvasKey;
        _canvasScroll.Content = new Border { Child = _canvas, Margin = new Thickness(12), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
        _center.Content = _canvasScroll;
        AutomationProperties.SetName(_tree, FormStrings.Form_Ui_Solution);
        _tree.SelectionChanged += (_, _) => OnTreeSelection();
        // Kein waagerechter Bildlauf: lange Namen kürzen (TreeHeader) statt rechts aus der Spalte zu laufen
        ScrollViewer.SetHorizontalScrollBarVisibility(_tree, Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled);
        _issues.Classes.Add("table");
        _issues.DoubleTapped += (_, _) =>
        {
            if (_issues.SelectedItem is ListBoxItem { Tag: FormIssue issue } && Form is { } form && issue.ObjectId is { } id && form.FindObject(id) is { } obj)
                _canvas.Select([obj]);
        };
        BuildToolbox();
        var propertiesScroll = new ScrollViewer { Content = _properties };
        var eventsScroll = new ScrollViewer { Content = _events };
        _tabs.Items.Add(new TabItem { Header = FormStrings.Form_Ui_TabProperties, Content = propertiesScroll });
        _tabs.Items.Add(new TabItem { Header = FormStrings.Form_Ui_TabEvents, Content = eventsScroll });
        _tabs.Items.Add(new TabItem { Header = FormStrings.Form_Ui_TabCheck, Content = _issues });

        var left = new DockPanel { Margin = new Thickness(0, 0, 8, 0) };
        var solutionBar = SolutionBar();
        DockPanel.SetDock(solutionBar, Dock.Top);
        left.Children.Add(solutionBar);
        left.Children.Add(_tree);
        var middle = new DockPanel();
        var commands = CommandBar();
        DockPanel.SetDock(commands, Dock.Top);
        DockPanel.SetDock(_toolbox, Dock.Top);
        DockPanel.SetDock(_status, Dock.Bottom);
        middle.Children.Add(commands);
        middle.Children.Add(_toolbox);
        middle.Children.Add(_status);
        middle.Children.Add(_center);
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("230,*,360"), Margin = new Thickness(24, 0, 24, 12) };
        // Schmales Fenster: Baum und Eigenschaften geben Platz ab, damit die Mitte (Befehle, Fläche) nicht verschwindet
        grid.SizeChanged += (_, e) => FitColumns(grid, e.NewSize.Width);
        grid.Children.Add(left);
        Grid.SetColumn(middle, 1);
        grid.Children.Add(middle);
        _tabs.Margin = new Thickness(8, 0, 0, 0);
        Grid.SetColumn(_tabs, 2);
        grid.Children.Add(_tabs);
        Content = grid;
        AddHandler(KeyDownEvent, OnPageKey, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        if (state is not null)
            this.WhileAttached(() =>
            {
                state.DocumentChanged += OnDocumentChanged;
                state.UndoRequested += Undo;
                state.RedoRequested += Redo;
            }, () =>
            {
                state.DocumentChanged -= OnDocumentChanged;
                state.UndoRequested -= Undo;
                state.RedoRequested -= Redo;
            });
    }

    internal AppState State { get; }

    /// <summary>Breite, ab der Baum (230) und Eigenschaften (360) ihre volle Breite haben und die Mitte genug Platz behält.</summary>
    private const double FullColumnsFrom = 900;

    /// <summary>Spaltenbreiten zur Breite der Seite: voll ab <see cref="FullColumnsFrom"/>, darunter anteilig mit Untergrenze.</summary>
    internal static (double Left, double Right) ColumnWidths(double width) =>
        width >= FullColumnsFrom ? (230, 360) : (Math.Max(150, Math.Round(width * 0.25)), Math.Max(220, Math.Round(width * 0.38)));

    private static void FitColumns(Grid grid, double width)
    {
        var (left, right) = ColumnWidths(width);
        if (grid.ColumnDefinitions[0].Width.Value != left) grid.ColumnDefinitions[0].Width = new GridLength(left);
        if (grid.ColumnDefinitions[2].Width.Value != right) grid.ColumnDefinitions[2].Width = new GridLength(right);
    }

    private LabelDocument Document => State.Document;

    /// <summary>Das gewählte Formular; null = keins.</summary>
    internal FormDefinition? Form { get; private set; }

    /// <summary>Die Arbeitsfläche (Tests).</summary>
    internal FormCanvas Canvas => _canvas;

    /// <summary>Die Eigenschaften (Tests).</summary>
    internal StackPanel PropertyPanel => _properties;

    /// <summary>Die Ereignisse (Tests).</summary>
    internal StackPanel EventPanel => _events;

    /// <summary>Der Aktions-Editor des gewählten Ereignisses (Tests); null = keiner.</summary>
    internal ActionEditor? Actions { get; private set; }

    /// <summary>Das eingebettet laufende Formular (Tests); null = keins.</summary>
    internal FormView? Embedded => _embedded;

    /// <summary>Die Befunde der Prüfung (Tests).</summary>
    internal IReadOnlyList<FormIssue> Issues { get; private set; } = [];

    /// <summary>Die Zwischenablage (Tests setzen einen Speicher).</summary>
    internal ActionEditor.IClipboardText? Clipboard { get; set; }

    private ActionEditor.IClipboardText ClipboardText => Clipboard ??= new TopLevelClipboard(this);

    /// <inheritdoc/>
    public void OnShown()
    {
        _generation = State.LabelGeneration;
        RefreshTree();
        if (Form is null || !Document.Forms.Contains(Form)) SelectForm(Document.Forms.FirstOrDefault(f => f.Id == Document.StartFormId) ?? Document.Forms.FirstOrDefault());
        else ShowForm();
    }

    /// <inheritdoc/>
    public void OnHidden() => StopEmbedded();

    /// <inheritdoc/>
    public Task PrepareScreenshotAsync()
    {
        OnShown();
        return Ui.IdleAsync();
    }

    private int _generation = -1;

    private void OnDocumentChanged()
    {
        // Nur ein anderes Etikett (Neu, Öffnen, Ersetzen) beginnt neu; „ungespeichert“ allein lässt Auswahl und Rückgängig stehen
        if (State.LabelGeneration == _generation && Form is not null && Document.Forms.Contains(Form))
        {
            RefreshTree();
            return;
        }
        _generation = State.LabelGeneration;
        _undo.Clear();
        _redo.Clear();
        Form = null;
        RefreshTree();
        SelectForm(Document.Forms.FirstOrDefault(f => f.Id == Document.StartFormId) ?? Document.Forms.FirstOrDefault());
    }

    private static string Format(string pattern, params object?[] args) => string.Format(CultureInfo.CurrentCulture, pattern, args);

    // ================= Rückgängig =================

    /// <summary>Merkt den Stand vor einer Änderung (Formulare, Startformular, Variablen der Solution, Formularverweise der Etiketten).</summary>
    internal void Snapshot(string what)
    {
        _undo.Push(Capture());
        _redo.Clear();
        if (_undo.Count > 200) _undo.TryPop(out _);
    }

    private string Capture()
    {
        var carrier = new LabelDocument { Forms = Document.Forms, StartFormId = Document.StartFormId, SolutionVariables = Document.SolutionVariables, Labels = [] };
        foreach (var label in Document.Labels)
            carrier.Labels.Add(new LabelDefinition { Id = label.Id, PrintFormId = label.PrintFormId, StoreFormId = label.StoreFormId, ScriptLanguage = label.ScriptLanguage, Pages = [] });
        return LabelFile.Serialize(carrier);
    }

    private void Restore(string json)
    {
        var carrier = LabelFile.Deserialize(json);
        string? formId = Form?.Id;
        Document.Forms = carrier.Forms;
        Document.StartFormId = carrier.StartFormId;
        Document.SolutionVariables = carrier.SolutionVariables;
        foreach (var label in Document.Labels)
            if (carrier.Labels.FirstOrDefault(l => l.Id == label.Id) is { } saved)
            {
                label.PrintFormId = saved.PrintFormId;
                label.StoreFormId = saved.StoreFormId;
                label.ScriptLanguage = saved.ScriptLanguage;
            }
        State.MarkEdited();
        RefreshTree();
        SelectForm(Document.Forms.FirstOrDefault(f => f.Id == formId) ?? Document.Forms.FirstOrDefault());
    }

    /// <summary>Rückgängig (Strg+Z).</summary>
    internal void Undo()
    {
        if (!_undo.TryPop(out var json)) return;
        _redo.Push(Capture());
        Restore(json);
    }

    /// <summary>Wiederholen (Strg+Y).</summary>
    internal void Redo()
    {
        if (!_redo.TryPop(out var json)) return;
        _undo.Push(Capture());
        Restore(json);
    }

    /// <summary>Nach einer Änderung: ungespeichert, Fläche und Prüfung neu.</summary>
    internal void Edited()
    {
        State.MarkEdited();
        _canvas.Refresh();
        RefreshIssues();
    }

    private void Change(string what, Action change, bool refreshTree = false)
    {
        if (Locked) return;
        Snapshot(what);
        change();
        Edited();
        if (refreshTree) RefreshTree();
    }

    /// <summary>Ist das gewählte Formular gesperrt bzw. kennwortgeschützt und nicht entsperrt (FO-099 … FO-101)?</summary>
    internal bool Locked => Form is { } form && !FormPasswords.CanEdit(form) && !_unlocked.Contains(form.Id);

    private readonly HashSet<string> _unlocked = new(StringComparer.OrdinalIgnoreCase);

    // ================= Solution =================

    private StackPanel SolutionBar()
    {
        var bar = new StackPanel { Spacing = 4 };
        bar.Children.Add(FormUi.Text(FormStrings.Form_Ui_Solution, "bodyStrong"));
        var row = new WrapPanel();
        var addForm = FormUi.Tool("", FormStrings.Form_Ui_AddForm);
        var menu = new MenuFlyout();
        void Item(string header, Action action)
        {
            var item = new MenuItem { Header = header };
            item.Click += (_, _) => action();
            menu.Items.Add(item);
        }
        Item(FormStrings.Form_Ui_NewEmptyForm, () => AddForm(null));
        Item(FormStrings.Form_Ui_NewPrintForm, () => AddForm(d => BuiltInForms.CreatePrintForm(d, CurrentLabel)));
        Item(FormStrings.Form_Ui_NewSimplePrintForm, () => AddForm(d => BuiltInForms.CreatePrintForm(d, CurrentLabel, BuiltInPrintForm.Simple)));
        Item(FormStrings.Form_Ui_NewNoFilePrintForm, () => AddForm(d => BuiltInForms.CreatePrintForm(d, CurrentLabel, BuiltInPrintForm.NoPrintToFile)));
        Item(FormStrings.Form_Ui_NewStoreForm, () => AddForm(d => BuiltInForms.CreateStoreForm(d, CurrentLabel)));
        Item(FormStrings.Form_Ui_NewDeveloperStoreForm, () => AddForm(d => BuiltInForms.CreateDeveloperStoreForm(d, CurrentLabel)));
        Item(FormStrings.Form_Ui_NewPrintStation, () => AddForm(d => BuiltInForms.CreatePrintStation(d, State.Settings.PrintStationFolder.Length > 0 ? State.Settings.PrintStationFolder : null)));
        addForm.Flyout = menu;
        var addLabel = FormUi.Tool("", FormStrings.Form_Ui_AddLabel);
        addLabel.Click += (_, _) => AddLabel();
        var addVariable = FormUi.Tool("", FormStrings.Form_Ui_AddVariable);
        addVariable.Click += (_, _) => AddSolutionVariable();
        var start = FormUi.Tool("", FormStrings.Form_Ui_SetStartForm);
        start.Click += (_, _) => SetStartForm();
        var duplicate = FormUi.Tool("", FormStrings.Form_Ui_Duplicate);
        duplicate.Click += (_, _) => DuplicateSelected();
        var delete = FormUi.Tool("", FormStrings.Form_Ui_DeleteElement);
        delete.Click += (_, _) => _ = DeleteTreeSelectionAsync();
        var import = FormUi.Tool("", FormStrings.Form_Ui_Import);
        import.Click += (_, _) => _ = ImportAsync();
        var export = FormUi.Tool("", FormStrings.Form_Ui_Export);
        export.Click += (_, _) => _ = ExportAsync();
        foreach (var b in new[] { addForm, addLabel, addVariable, start, duplicate, delete, import, export }) row.Children.Add(b);
        bar.Children.Add(row);
        return bar;
    }

    /// <summary>Das Etikett für neue Druck- und Store-Formulare: im Baum gewählt, sonst das erste.</summary>
    private LabelDefinition CurrentLabel => _treeSelection as LabelDefinition ?? Document.Labels[0];

    /// <summary>Eintrag des Baums: kürzt in schmaler Spalte mit „…“, voller Text im Tooltip.</summary>
    private static TextBlock TreeHeader(string text)
    {
        var block = new TextBlock { Text = text, TextTrimming = TextTrimming.CharacterEllipsis };
        ToolTip.SetTip(block, text);
        return block;
    }

    /// <summary>Baut den Baum der Solution (UI-020).</summary>
    internal void RefreshTree()
    {
        if (State is null) return;
        var labels = new TreeViewItem { Header = TreeHeader(FormStrings.Form_Ui_Labels), IsExpanded = true };
        foreach (var label in Document.Labels)
            labels.Items.Add(new TreeViewItem { Header = TreeHeader(SolutionOps.LabelName(Document, label)), Tag = label });
        var forms = new TreeViewItem { Header = TreeHeader(FormStrings.Form_Ui_Forms), IsExpanded = true };
        foreach (var form in Document.Forms)
        {
            string name = form.Name.Length > 0 ? form.Name : form.Id;
            if (string.Equals(form.Id, Document.StartFormId, StringComparison.OrdinalIgnoreCase)) name = Format(FormStrings.Form_Ui_StartFormMarker, name);
            forms.Items.Add(new TreeViewItem { Header = TreeHeader(name), Tag = form });
        }
        var variables = new TreeViewItem { Header = TreeHeader(FormStrings.Form_Ui_SolutionVariables), IsExpanded = true };
        foreach (var variable in Document.SolutionVariables)
            variables.Items.Add(new TreeViewItem { Header = TreeHeader(variable.OnChange.Count > 0 ? "⚡ " + variable.Name : variable.Name), Tag = variable });
        _tree.ItemsSource = new[] { labels, forms, variables };
        var summary = SolutionOps.Summarize(Document, State.DocumentPath);
        // UX-020: ungespeichert „Unbenannt“ statt eines leeren Namens vor dem Doppelpunkt
        _status.Text = Format(FormStrings.Form_Ui_SolutionSummary, summary.Name.Length > 0 ? summary.Name : Strings.App_Document_Untitled,
            summary.Labels, summary.Forms, summary.Errors, summary.Warnings, summary.StartForm ?? "–");
    }

    private void OnTreeSelection()
    {
        if (_tree.SelectedItem is not TreeViewItem { Tag: { } tag }) return;
        _treeSelection = tag;
        switch (tag)
        {
            case FormDefinition form:
                SelectForm(form);
                break;
            case LabelDefinition label:
                ShowLabel(label);
                break;
            case Variable variable:
                ShowVariable(variable);
                break;
        }
    }

    /// <summary>Wählt ein Formular und zeigt es auf der Fläche (mit Kennwort: erst nach Eingabe).</summary>
    internal void SelectForm(FormDefinition? form)
    {
        StopEmbedded();
        Form = form;
        _canvas.Select([]);
        if (form is not null && form.Get("passwordHash").Length > 0 && !_unlocked.Contains(form.Id)) _ = AskPasswordAsync(form, form.Get("passwordHash"));
        ShowForm();
    }

    private async Task AskPasswordAsync(FormDefinition form, string hash)
    {
        var password = await FormUi.AskTextAsync(this, FormStrings.Form_Ui_PasswordTitle, FormStrings.Form_Ui_PasswordPrompt, password: true);
        if (password is not null && FormPasswords.Verify(password, hash))
        {
            if (!FormAccess.IsTrue(form.Get("locked"))) _unlocked.Add(form.Id);
            ShowForm();
        }
        else State.Report(NoticeKind.Warning, FormStrings.Form_Ui_PasswordWrong);
    }

    private void ShowForm()
    {
        _canvas.Grid = (State?.Settings.FormGridX ?? 10, State?.Settings.FormGridY ?? 10);
        _canvas.ReadOnly = Locked;
        if (State is not null) _canvas.Show(Document, State.DocumentPath, Form is { } f && (FormPasswords.CanEdit(f) || _unlocked.Contains(f.Id) || f.Get("passwordHash").Length == 0) ? f : null);
        _toolbox.IsEnabled = Form is not null && !Locked;
        // UX-020: Ausführen, Sperren und Tab-Reihenfolge nur mit einem Formular
        foreach (var button in _formButtons) button.IsEnabled = Form is not null;
        ShowSelection();
        RefreshIssues();
    }

    private void AddForm(Func<LabelDocument, FormDefinition>? create)
    {
        FormDefinition? created = null;
        Change(FormStrings.Form_Ui_AddForm, () =>
        {
            created = create?.Invoke(Document) ?? SolutionOps.AddForm(Document);
            if (create is null) created.Set("fontName", State.Settings.FormFontName);
        }, refreshTree: true);
        SelectForm(created);
    }

    private void AddLabel()
    {
        Change(FormStrings.Form_Ui_AddLabel, () => SolutionOps.AddLabel(Document), refreshTree: true);
    }

    private void AddSolutionVariable()
    {
        Change(FormStrings.Form_Ui_AddVariable, () =>
        {
            var name = DataSourceTransfer.FreeName("Variable", SolutionOps.VariableNames(Document).ToList());
            Document.SolutionVariables.Add(new PromptVariable { Name = name, AskAtPrint = false });
        }, refreshTree: true);
    }

    private void SetStartForm()
    {
        if (Form is not { } form) return;
        Change(FormStrings.Form_Ui_SetStartForm, () => SolutionOps.SetStartForm(Document, form), refreshTree: true);
    }

    private void DuplicateSelected()
    {
        switch (_treeSelection)
        {
            case FormDefinition form:
                FormDefinition? copy = null;
                Change(FormStrings.Form_Ui_Duplicate, () => copy = SolutionOps.DuplicateForm(Document, form), refreshTree: true);
                SelectForm(copy);
                break;
            case LabelDefinition label:
                Change(FormStrings.Form_Ui_Duplicate, () => SolutionOps.DuplicateLabel(Document, label), refreshTree: true);
                break;
        }
    }

    private async Task DeleteTreeSelectionAsync()
    {
        switch (_treeSelection)
        {
            case FormDefinition form when await Dialogs.ConfirmAsync(this, FormStrings.Form_Ui_DeleteElement, Format(FormStrings.Form_Ui_DeleteFormQuestion, form.Name)):
                Change(FormStrings.Form_Ui_DeleteElement, () => SolutionOps.RemoveForm(Document, form), refreshTree: true);
                SelectForm(Document.Forms.FirstOrDefault());
                break;
            case LabelDefinition label when Document.Labels.Count > 1 && await Dialogs.ConfirmAsync(this, FormStrings.Form_Ui_DeleteElement, Format(FormStrings.Form_Ui_DeleteLabelQuestion, label.Name.Length > 0 ? label.Name : label.Id)):
                Change(FormStrings.Form_Ui_DeleteElement, () => SolutionOps.RemoveLabel(Document, label), refreshTree: true);
                        break;
            case Variable variable:
                Change(FormStrings.Form_Ui_DeleteElement, () => Document.SolutionVariables.Remove(variable), refreshTree: true);
                break;
        }
    }

    private async Task ImportAsync()
    {
        if (State.Storage?.Invoke() is not { } storage) return;
        var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = FormStrings.Form_Ui_Import,
            FileTypeFilter = [new FilePickerFileType(FormStrings.Form_Ui_FileType) { Patterns = ["*" + LabelFile.Extension] }],
            SuggestedStartLocation = await StartFolderAsync(storage),
        });
        if (files.Count == 0 || files[0].TryGetLocalPath() is not { } path) return;
        try
        {
            var source = LabelFile.Load(path);
            int count = 0;
            Change(FormStrings.Form_Ui_Import, () => count = SolutionOps.Import(Document, source), refreshTree: true);
                State.Report(NoticeKind.Success, Format(FormStrings.Form_Ui_Imported, count, Path.GetFileName(path)));
        }
        catch (LabelFileException ex)
        {
            State.Report(NoticeKind.Error, ex.Message);
        }
    }

    private async Task ExportAsync()
    {
        if (Form is not { } form || State.Storage?.Invoke() is not { } storage) return;
        var file = await storage.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = FormStrings.Form_Ui_Export,
            SuggestedFileName = (form.Name.Length > 0 ? form.Name : form.Id) + LabelFile.Extension,
            FileTypeChoices = [new FilePickerFileType(FormStrings.Form_Ui_FileType) { Patterns = ["*" + LabelFile.Extension] }],
            SuggestedStartLocation = await StartFolderAsync(storage),
        });
        if (file?.TryGetLocalPath() is not { } path) return;
        try
        {
            LabelFile.Save(SolutionOps.ExportForm(Document, form), path);
            State.Report(NoticeKind.Success, Format(FormStrings.Form_Ui_Exported, form.Name, Path.GetFileName(path)));
        }
        catch (LabelFileException ex)
        {
            State.Report(NoticeKind.Error, ex.Message);
        }
    }

    private async Task<IStorageFolder?> StartFolderAsync(IStorageProvider storage)
    {
        var folder = Core.Settings.FolderFallback.Folder(State.Settings, Core.Settings.FolderKind.Forms);
        if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) return null;
        try { return await storage.TryGetFolderFromPathAsync(folder); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { return null; }
    }

    // ================= Befehle =================

    private WrapPanel CommandBar()
    {
        var bar = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
        void Add(string glyph, string text, Action action, string name)
        {
            var button = FormUi.Button(text, glyph);
            button.Name = name;
            button.Margin = new Thickness(0, 0, 6, 4);
            button.Click += (_, _) => action();
            // UX-020: nur mit einem Formular wählbar
            button.IsEnabled = Form is not null;
            _formButtons.Add(button);
            bar.Children.Add(button);
        }
        Add("", FormStrings.Form_Ui_Run, () => _ = RunAsync(debug: false), "RunForm");
        Add("", FormStrings.Form_Ui_RunDebug, () => _ = RunAsync(debug: true), "DebugForm");
        Add("", FormStrings.Form_Ui_RunEmbedded, () => _ = RunEmbeddedAsync(), "RunEmbedded");
        Add("", FormStrings.Form_Ui_Lock, () => _ = ToggleLockAsync(), "LockForm");
        Add("", FormStrings.Form_Ui_TabOrderMarkers, () => { _canvas.ShowTabOrder = !_canvas.ShowTabOrder; _canvas.Refresh(); }, "TabOrder");
        // Spezifikation §7 C19: Verknüpfung, die nur dieses Formular startet (macOS: keine)
        if (FormDesktopShortcuts.Supported) Add("", FormStrings.Form_Shortcut_Command, () => _ = CreateShortcutAsync(), "CreateShortcut");
        return bar;
    }

    private void BuildToolbox()
    {
        foreach (var descriptor in FormCatalog.Objects.Where(o => o.Type != FormObjectTypes.Group))
        {
            var button = FormUi.Button(descriptor.DisplayName);
            button.Name = "Tool-" + descriptor.Type;
            button.Margin = new Thickness(0, 0, 4, 4);
            button.Click += (_, _) => AddObject(descriptor.Type);
            _toolbox.Children.Add(button);
        }
    }

    /// <summary>Fügt ein Objekt der Art hinzu (unter die gewählten, sonst oben links) und wählt es.</summary>
    internal FormObject? AddObject(string type)
    {
        if (Form is not { } form || Locked) return null;
        int offset = 10 * (form.Objects.Count % 20);
        var obj = FormAccess.NewObject(form, type, 20 + offset, 20 + offset);
        obj.Set("fontName", State.Settings.FormFontName == "Segoe UI" ? null : State.Settings.FormFontName);
        Change(FormStrings.Form_Ui_AddObject, () => form.Objects.Add(obj));
        _canvas.Select([obj]);
        return obj;
    }

    /// <summary>Führt das gewählte Formular in eigenem Fenster aus (UI-109, Strg+R), mit Debugger (Strg+F9).</summary>
    internal async Task<FormRunnerWindow?> RunAsync(bool debug, string? formId = null)
    {
        var id = formId ?? Form?.Id ?? Document.StartFormId;
        if (id is null && Document.Forms.Count == 0)
        {
            State.Report(NoticeKind.Warning, FormStrings.Form_Ui_NoForm);
            return null;
        }
        try
        {
            return await FormRunnerWindow.OpenAsync(TopLevel.GetTopLevel(this) as Window, State, Document, State.DocumentPath, id, null, debug);
        }
        catch (FormActionException ex)
        {
            State.Report(NoticeKind.Error, ex.Message);
            return null;
        }
    }

    /// <summary>C19: Verknüpfung auf dem Desktop, die nur das gewählte Formular startet (<c>--nur-formular</c>).</summary>
    internal Task<string?> CreateShortcutAsync(string? folder = null) =>
        Form is { } form ? FormShortcutDialog.ShowAsync(this, State, form, folder) : Task.FromResult<string?>(null);

    /// <summary>Führt das gewählte Formular eingebettet in der Seite aus (FO-320).</summary>
    internal async Task RunEmbeddedAsync()
    {
        if (Form is not { } form) return;
        StopEmbedded();
        var view = new FormView(State, FormAppServices.For(State), FormAppServices.Policy(State));
        var stop = FormUi.Button(FormStrings.Form_Ui_StopEmbedded, "");
        stop.Click += (_, _) => StopEmbedded();
        view.CloseRequested += StopEmbedded;
        var dock = new DockPanel();
        DockPanel.SetDock(stop, Dock.Top);
        stop.HorizontalAlignment = HorizontalAlignment.Left;
        dock.Children.Add(stop);
        dock.Children.Add(view);
        _center.Content = dock;
        _embedded = view;
        _toolbox.IsEnabled = false;
        await view.OpenAsync(Document, State.DocumentPath, form.Id, null);
    }

    private void StopEmbedded()
    {
        if (_embedded is not { } view) return;
        _embedded = null;
        _ = view.CloseAsync();
        _center.Content = _canvasScroll;
        _toolbox.IsEnabled = Form is not null && !Locked;
        // UX-020: Ausführen, Sperren und Tab-Reihenfolge nur mit einem Formular
        foreach (var button in _formButtons) button.IsEnabled = Form is not null;
    }

    /// <summary>Formular sperren bzw. mit dem Sperr-Kennwort entsperren (FO-099, FO-101).</summary>
    private async Task ToggleLockAsync()
    {
        if (Form is not { } form) return;
        if (Locked)
        {
            string hash = form.Get("lockPasswordHash");
            var password = hash.Length == 0 ? "" : await FormUi.AskTextAsync(this, FormStrings.Form_Ui_PasswordTitle, FormStrings.Form_Ui_UnlockPrompt, password: true);
            if (password is null) return;
            if (!FormPasswords.Verify(password, hash))
            {
                State.Report(NoticeKind.Warning, FormStrings.Form_Ui_PasswordWrong);
                return;
            }
            _unlocked.Add(form.Id);
            Snapshot(FormStrings.Form_Ui_Lock);
            form.Set("locked", null);
            Edited();
        }
        else
        {
            Change(FormStrings.Form_Ui_Lock, () => form.Set("locked", "true"));
            _unlocked.Remove(form.Id);
        }
        ShowForm();
    }

    // ================= Tastatur =================

    private void OnPageKey(object? sender, KeyEventArgs e)
    {
        var primary = OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control;
        if (e.KeyModifiers == primary && e.Key == Key.R) { _ = RunAsync(debug: false); e.Handled = true; }
        else if (e.KeyModifiers == primary && e.Key == Key.F9) { _ = RunAsync(debug: true); e.Handled = true; }
        else if (e.KeyModifiers == (primary | KeyModifiers.Shift) && e.Key == Key.R)
        {
            // Standardformular (Startformular) öffnen (UI-710)
            SelectForm(Document.Forms.FirstOrDefault(f => f.Id == Document.StartFormId) ?? Document.Forms.FirstOrDefault());
            e.Handled = true;
        }
    }

    private void OnCanvasKey(object? sender, KeyEventArgs e)
    {
        var primary = OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control;
        bool grid = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        switch (e.Key)
        {
            case Key.Delete: DeleteObjects(); break;
            case Key.Left: _canvas.Nudge(-1, 0, grid); break;
            case Key.Right: _canvas.Nudge(1, 0, grid); break;
            case Key.Up: _canvas.Nudge(0, -1, grid); break;
            case Key.Down: _canvas.Nudge(0, 1, grid); break;
            case Key.D when e.KeyModifiers == primary: DuplicateObjects(); break;
            case Key.C when e.KeyModifiers == primary: _ = CopyObjectsAsync(cut: false); break;
            case Key.X when e.KeyModifiers == primary: _ = CopyObjectsAsync(cut: true); break;
            case Key.V when e.KeyModifiers == primary: _ = PasteObjectsAsync(); break;
            case Key.G when e.KeyModifiers == primary: GroupObjects(); break;
            case Key.G when e.KeyModifiers == (primary | KeyModifiers.Shift): UngroupObjects(); break;
            case Key.PageUp: Reorder(1); break;
            case Key.PageDown: Reorder(-1); break;
            default: return;
        }
        e.Handled = true;
    }

    /// <summary>Die Liste, in der ein Objekt steht (Formular oder Gruppe).</summary>
    private List<FormObject>? Owner(FormObject obj) =>
        Form is null ? null : Form.Objects.Contains(obj) ? Form.Objects : Form.AllObjects().FirstOrDefault(o => o.Items.Contains(obj))?.Items;

    /// <summary>Löscht die gewählten Objekte.</summary>
    internal void DeleteObjects()
    {
        var selected = _canvas.Selection.ToList();
        if (selected.Count == 0) return;
        Change(FormStrings.Form_Ui_DeleteObject, () => { foreach (var obj in selected) Owner(obj)?.Remove(obj); });
        _canvas.Select([]);
    }

    /// <summary>Verdoppelt die gewählten Objekte (Strg+D, UI-711) mit neuen Kennungen.</summary>
    internal void DuplicateObjects()
    {
        if (Form is not { } form || _canvas.Selection.Count == 0) return;
        var copies = FormClipboard.PasteObjects(FormClipboard.CopyObjects(_canvas.Selection), form) ?? [];
        foreach (var copy in copies)
        {
            copy.Set("left", FormAccess.Text(FormAccess.ToDouble(copy.Get("left")) + _canvas.Grid.X));
            copy.Set("top", FormAccess.Text(FormAccess.ToDouble(copy.Get("top")) + _canvas.Grid.Y));
        }
        Change(FormStrings.Form_Ui_Duplicate, () => form.Objects.AddRange(copies));
        _canvas.Select(copies);
    }

    private async Task CopyObjectsAsync(bool cut)
    {
        if (_canvas.Selection.Count == 0) return;
        await ClipboardText.SetAsync(FormClipboard.CopyObjects(_canvas.Selection));
        if (cut) DeleteObjects();
    }

    /// <summary>Fügt Objekte aus der Zwischenablage ein (eigenes Format, UI-543).</summary>
    internal async Task PasteObjectsAsync()
    {
        if (Form is not { } form || Locked) return;
        var objects = FormClipboard.PasteObjects(await ClipboardText.GetAsync(), form);
        if (objects is not { Count: > 0 }) return;
        Change(FormStrings.Form_Ui_Paste, () => form.Objects.AddRange(objects));
        _canvas.Select(objects);
    }

    /// <summary>Gruppiert die gewählten Objekte (FO-188): Rahmen = umschließendes Rechteck, Kinder relativ dazu.</summary>
    internal void GroupObjects()
    {
        if (Form is not { } form || _canvas.Selection.Count < 2 || _canvas.Selection.Any(o => !form.Objects.Contains(o))) return;
        var selected = _canvas.Selection.ToList();
        double left = selected.Min(o => FormAccess.ToDouble(o.Get("left"))), top = selected.Min(o => FormAccess.ToDouble(o.Get("top")));
        double right = selected.Max(o => FormAccess.ToDouble(o.Get("left")) + FormAccess.ToDouble(o.Get("width"))),
            bottom = selected.Max(o => FormAccess.ToDouble(o.Get("top")) + FormAccess.ToDouble(o.Get("height")));
        var group = FormAccess.NewObject(form, FormObjectTypes.Group, (int)left, (int)top);
        group.Set("width", FormAccess.Text(right - left));
        group.Set("height", FormAccess.Text(bottom - top));
        Change(FormStrings.Form_Ui_Group, () =>
        {
            int index = selected.Min(o => form.Objects.IndexOf(o));
            foreach (var obj in selected.OrderBy(o => form.Objects.IndexOf(o)))
            {
                form.Objects.Remove(obj);
                obj.Set("left", FormAccess.Text(FormAccess.ToDouble(obj.Get("left")) - left));
                obj.Set("top", FormAccess.Text(FormAccess.ToDouble(obj.Get("top")) - top));
                group.Items.Add(obj);
            }
            form.Objects.Insert(Math.Min(index, form.Objects.Count), group);
        });
        _canvas.Select([group]);
    }

    /// <summary>Löst eine gewählte Gruppe auf.</summary>
    internal void UngroupObjects()
    {
        if (Form is not { } form || _canvas.Selection is not [{ Type: FormObjectTypes.Group } group] || !form.Objects.Contains(group)) return;
        double left = FormAccess.ToDouble(group.Get("left")), top = FormAccess.ToDouble(group.Get("top"));
        var children = group.Items.ToList();
        Change(FormStrings.Form_Ui_Ungroup, () =>
        {
            int index = form.Objects.IndexOf(group);
            form.Objects.Remove(group);
            foreach (var child in children)
            {
                child.Set("left", FormAccess.Text(FormAccess.ToDouble(child.Get("left")) + left));
                child.Set("top", FormAccess.Text(FormAccess.ToDouble(child.Get("top")) + top));
            }
            form.Objects.InsertRange(index, children);
        });
        _canvas.Select(children);
    }

    /// <summary>Z-Reihenfolge (FO-134): nach vorn (+1) bzw. hinten (−1).</summary>
    internal void Reorder(int delta)
    {
        if (_canvas.Selection is not [var obj] || Owner(obj) is not { } list) return;
        int index = list.IndexOf(obj), target = Math.Clamp(index + delta, 0, list.Count - 1);
        if (target == index) return;
        Change(FormStrings.Form_Ui_Reorder, () => { list.RemoveAt(index); list.Insert(target, obj); });
    }

    // ================= Prüfung =================

    private void RefreshIssues()
    {
        Issues = Form is { } form && State is not null ? FormValidator.Validate(Document, form) : [];
        _issues.ItemsSource = Issues.Select(i =>
        {
            var item = new ListBoxItem { Tag = i, Content = FormUi.Text((i.Severity == IssueSeverity.Error ? "⛔ " : "⚠ ") + i.Message, "body") };
            return item;
        }).ToList();
        ((TabItem)_tabs.Items[2]!).Header = Issues.Count == 0 ? FormStrings.Form_Ui_TabCheck : Format(FormStrings.Form_Ui_TabCheckCount, Issues.Count);
    }
}
