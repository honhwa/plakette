// SPDX-License-Identifier: MIT
using System.Diagnostics;
using System.Globalization;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Plakette.Core.Data;
using Plakette.Core.Data.Databases;
using Plakette.Core.Model;
using Plakette.Core.Resources;

namespace Plakette.UI.Databases;

/// <summary>Seiten Willkommen, Art, Verbindung, Textdatei und Tabellen/Felder.</summary>
internal sealed partial class DatabaseWizard
{
    private TextBlock _testStatus = DatabaseUi.Text("", "caption");
    private RecordGrid _structurePreview = new() { Height = 220 };
    private StackPanel _fieldRows = new() { Spacing = 4 };
    private ListBox? _tableList;
    private TextBox? _filePathBox;

    /// <summary>Datei eingeben wie im Feld der Verbindung (Tests).</summary>
    internal void SetFilePath(string path)
    {
        if (_filePathBox is not null) _filePathBox.Text = path;
        Source.Connection.FilePath = path;
    }
    private string? ParameterProblem { get; set; }

    /// <summary>Das Ergebnis von „Verbindung testen“ (Tests).</summary>
    internal string TestStatus => _testStatus.Text ?? "";

    /// <summary>Die Vorschau der Textdatei (Tests).</summary>
    internal RecordGrid StructurePreview => _structurePreview;

    /// <summary>Beispiel eines Platzhalters in Hinweisen („{Name}“).</summary>
    private static string ExampleVariable => Core.Data.Template.Placeholder(DesignerStrings.Designer_Props_Name);

    // ================= Willkommen, Art =================

    private Control WelcomePage()
    {
        var panel = new StackPanel { Spacing = 10 };
        panel.Children.Add(DatabaseUi.Text(DatabaseStrings.Database_Welcome_Text));
        foreach (var line in new[] { DatabaseStrings.Database_Welcome_Step1, DatabaseStrings.Database_Welcome_Step2, DatabaseStrings.Database_Welcome_Step3, DatabaseStrings.Database_Welcome_Step4 })
            panel.Children.Add(DatabaseUi.Text("•  " + line));
        panel.Children.Add(Hint(DatabaseStrings.Database_Welcome_Secrets));
        return panel;
    }

    private Control KindPage()
    {
        var list = new ListBox { SelectionMode = SelectionMode.Single };
        list.Classes.Add("choice");
        Avalonia.Automation.AutomationProperties.SetName(list, DatabaseStrings.Database_Step_Kind);
        foreach (var kind in DatabaseUi.Kinds)
        {
            var row = new StackPanel { Margin = new Thickness(4, 6) };
            row.Children.Add(DatabaseUi.Text(DatabaseUi.KindName(kind), "bodyStrong"));
            var hint = DatabaseConnector.Unavailable(new DatabaseSource { Kind = kind, Connection = new DatabaseConnection { Dsn = "x" } }) ?? KindHint(kind);
            row.Children.Add(DatabaseUi.Text(hint, "caption"));
            list.Items.Add(new ListBoxItem { Content = row, Tag = kind });
        }
        list.SelectedItem = list.Items.OfType<ListBoxItem>().FirstOrDefault(i => (DatabaseKind)i.Tag! == Source.Kind);
        list.SelectionChanged += (_, _) =>
        {
            if (list.SelectedItem is ListBoxItem { Tag: DatabaseKind kind }) SetKind(kind);
        };
        return list;
    }

    private static string KindHint(DatabaseKind kind) => kind switch
    {
        DatabaseKind.Csv => DatabaseStrings.Database_KindHint_Csv,
        DatabaseKind.Excel => DatabaseStrings.Database_KindHint_Excel,
        DatabaseKind.Access => DatabaseStrings.Database_KindHint_Access,
        DatabaseKind.SqlServer => DatabaseStrings.Database_KindHint_SqlServer,
        DatabaseKind.Odbc => DatabaseStrings.Database_KindHint_Odbc,
        DatabaseKind.Sqlite => DatabaseStrings.Database_KindHint_Sqlite,
        DatabaseKind.PostgreSql or DatabaseKind.MySql => DatabaseStrings.Database_KindHint_Server,
        DatabaseKind.Oracle => DatabaseStrings.Database_Error_OracleOdbc,
        _ => DatabaseStrings.Database_KindHint_Dbase,
    };

    /// <summary>Wechselt die Art; Einstellungen, die zur alten Art gehörten, fallen weg.</summary>
    internal void SetKind(DatabaseKind kind)
    {
        if (Source.Kind == kind) return;
        Source.Kind = kind;
        Source.TextFile = kind == DatabaseKind.Csv ? Source.TextFile ?? new TextFileSettings() : null;
        Source.Tables = [];
        Source.Query = null;
        _extraTables.Clear();
        SyncSteps();
    }

    // ================= Verbindung =================

    private Control ConnectionPage()
    {
        // Je Seite neue Steuerelemente: ein Element kann nur in einem Baum hängen
        _testStatus = DatabaseUi.Text("", "caption");
        var c = Source.Connection ??= new DatabaseConnection();
        var panel = new StackPanel();
        panel.Children.Add(DatabaseUi.Text(string.Format(CultureInfo.CurrentCulture, DatabaseStrings.Database_Connection_Intro, DatabaseUi.KindName(Source.Kind)), "bodyStrong"));
        panel.Children.Add(Separator());
        // Verweis auf eine gespeicherte Datenquelle: Änderungen hier gelten nur für dieses Etikett
        if (_linked is not null) panel.Children.Add(Hint(string.Format(CultureInfo.CurrentCulture, DatabaseStrings.Database_Saved_LinkedHint, _linked.Source.Name)));
        if (DatabaseConnector.Unavailable(Source) is { } unavailable && Source.Kind != DatabaseKind.Oracle) panel.Children.Add(Hint(unavailable));

        bool file = Source.Kind is DatabaseKind.Csv or DatabaseKind.Excel or DatabaseKind.Access or DatabaseKind.Sqlite or DatabaseKind.Dbase;
        bool server = Source.Kind is DatabaseKind.SqlServer or DatabaseKind.PostgreSql or DatabaseKind.MySql;
        bool dsn = Source.Kind is DatabaseKind.Odbc or DatabaseKind.Oracle;

        if (file || Source.Kind == DatabaseKind.SqlServer)
        {
            var path = new TextBox { Text = c.FilePath ?? "", Name = "FilePath" };
            _filePathBox = path;
            DatabaseUi.OnEdited(path, _ => c.FilePath = string.IsNullOrWhiteSpace(path.Text) ? null : path.Text.Trim());
            var browse = DatabaseUi.Button(DatabaseStrings.Database_Connection_Browse, "");
            browse.Click += async (_, _) =>
            {
                if (await PickFileAsync() is { } picked) path.Text = picked;
            };
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
            row.Children.Add(path);
            Grid.SetColumn(browse, 1);
            browse.Margin = new Thickness(8, 0, 0, 0);
            row.Children.Add(browse);
            var label = Source.Kind == DatabaseKind.SqlServer ? DatabaseStrings.Database_Connection_MdfFile : DatabaseStrings.Database_Connection_File;
            panel.Children.Add(DatabaseUi.Labeled(label, row, DatabaseStrings.Database_Connection_RelativeHint));
            Avalonia.Automation.AutomationProperties.SetName(path, label);
        }
        if (server)
        {
            var host = new TextBox { Text = c.Server ?? "", PlaceholderText = Source.Kind == DatabaseKind.SqlServer ? DatabaseStrings.Database_Connection_InstanceWatermark : DatabaseStrings.Database_Connection_HostWatermark };
            DatabaseUi.OnEdited(host, _ => c.Server = string.IsNullOrWhiteSpace(host.Text) ? null : host.Text.Trim());
            var port = new NumericUpDown { Minimum = 0, Maximum = 65535, Value = c.Port, FormatString = "0", Width = 140, HorizontalAlignment = HorizontalAlignment.Left };
            port.ValueChanged += (_, _) => c.Port = port.Value is { } p && p > 0 ? (int)p : null;
            var database = new TextBox { Text = c.Database ?? "" };
            DatabaseUi.OnEdited(database, _ => c.Database = string.IsNullOrWhiteSpace(database.Text) ? null : database.Text.Trim());
            panel.Children.Add(DatabaseUi.Labeled(DatabaseStrings.Database_Connection_Server, host));
            panel.Children.Add(DatabaseUi.Labeled(DatabaseStrings.Database_Connection_Port, port, DatabaseStrings.Database_Connection_PortHint));
            panel.Children.Add(DatabaseUi.Labeled(DatabaseStrings.Database_Connection_Database, database));
        }
        if (dsn)
        {
            var sources = OdbcCatalog.Sources();
            var box = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch, ItemsSource = sources.Select(s => s.Name).ToList(), PlaceholderText = DatabaseStrings.Database_Connection_DsnNone };
            var manual = new TextBox { Text = c.Dsn ?? "", PlaceholderText = DatabaseStrings.Database_Connection_DsnManual };
            var driver = DatabaseUi.Text("", "caption");
            void ShowDriver()
            {
                var entry = sources.FirstOrDefault(s => string.Equals(s.Name, c.Dsn, StringComparison.OrdinalIgnoreCase));
                driver.Text = entry is null ? "" : string.Format(CultureInfo.CurrentCulture, DatabaseStrings.Database_Connection_Driver, entry.Driver.Length == 0 ? "?" : entry.Driver,
                    entry.System ? DatabaseStrings.Database_Connection_SystemDsn : DatabaseStrings.Database_Connection_UserDsn);
            }
            box.SelectedItem = sources.FirstOrDefault(s => string.Equals(s.Name, c.Dsn, StringComparison.OrdinalIgnoreCase))?.Name;
            box.SelectionChanged += (_, _) =>
            {
                if (box.SelectedItem is string name) manual.Text = name;
            };
            DatabaseUi.OnEdited(manual, _ =>
            {
                c.Dsn = string.IsNullOrWhiteSpace(manual.Text) ? null : manual.Text.Trim();
                ShowDriver();
            });
            ShowDriver();
            var admin = DatabaseUi.Button(DatabaseStrings.Database_Connection_OdbcAdmin, "");
            admin.Click += (_, _) => OpenOdbcAdministrator();
            panel.Children.Add(DatabaseUi.Labeled(DatabaseStrings.Database_Connection_Dsn, box));
            panel.Children.Add(DatabaseUi.Labeled(DatabaseStrings.Database_Connection_DsnName, manual));
            panel.Children.Add(driver);
            admin.Margin = new Thickness(0, 6, 0, 10);
            panel.Children.Add(admin);
        }
        if (server || dsn || Source.Kind == DatabaseKind.Access) panel.Children.Add(LoginSection(c));
        panel.Children.Add(AdvancedSection(c));

        var test = DatabaseUi.Button(DatabaseStrings.Database_Connection_Test, "");
        test.Click += (_, _) => TestConnection();
        var testRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Margin = new Thickness(0, 6, 0, 0) };
        testRow.Children.Add(test);
        _testStatus.VerticalAlignment = VerticalAlignment.Center;
        testRow.Children.Add(_testStatus);
        panel.Children.Add(testRow);
        return panel;
    }

    private Control LoginSection(DatabaseConnection c)
    {
        var panel = new StackPanel();
        var modes = new List<DatabaseAuthentication> { DatabaseAuthentication.None };
        if (Source.Kind != DatabaseKind.Access) modes.Add(DatabaseAuthentication.Integrated);
        modes.Add(DatabaseAuthentication.Prompt);
        modes.Add(DatabaseAuthentication.CredentialStore);
        var auth = new ComboBox { ItemsSource = modes.Select(AuthName).ToList(), SelectedIndex = Math.Max(0, modes.IndexOf(c.Authentication)), MinWidth = 260 };
        var user = new TextBox { Text = c.UserName ?? "" };
        var password = new TextBox { PasswordChar = '•', Text = _password };
        var key = new TextBox { Text = c.CredentialKey ?? "", PlaceholderText = "plakette/…" };
        var userBlock = DatabaseUi.Labeled(DatabaseStrings.Database_Connection_User, user);
        var passwordBlock = DatabaseUi.Labeled(DatabaseStrings.Database_Connection_Password, password, DatabaseStrings.Database_Connection_PasswordHint);
        var keyBlock = DatabaseUi.Labeled(DatabaseStrings.Database_Connection_CredentialKey, key, DatabaseStrings.Database_Connection_CredentialKeyHint);
        void Sync()
        {
            var mode = modes[Math.Max(0, auth.SelectedIndex)];
            c.Authentication = mode;
            userBlock.IsVisible = mode is DatabaseAuthentication.Prompt or DatabaseAuthentication.CredentialStore;
            passwordBlock.IsVisible = userBlock.IsVisible;
            keyBlock.IsVisible = mode == DatabaseAuthentication.CredentialStore;
            if (mode != DatabaseAuthentication.CredentialStore) c.CredentialKey = null;
            else if (string.IsNullOrWhiteSpace(key.Text))
                key.Text = _saved is not null ? SavedDataSources.CredentialKeyFor(_saved)
                    : "plakette/" + (string.IsNullOrWhiteSpace(Source.Name) ? DatabaseUi.KindName(Source.Kind) : Source.Name).ToLowerInvariant().Replace(' ', '-');
        }
        auth.SelectionChanged += (_, _) => Sync();
        DatabaseUi.OnEdited(user, _ => c.UserName = string.IsNullOrWhiteSpace(user.Text) ? null : user.Text.Trim());
        DatabaseUi.OnEdited(password, _ => _password = password.Text ?? "");
        DatabaseUi.OnEdited(key, _ => c.CredentialKey = string.IsNullOrWhiteSpace(key.Text) ? null : key.Text.Trim());
        panel.Children.Add(DatabaseUi.Labeled(DatabaseStrings.Database_Connection_Authentication, auth));
        panel.Children.Add(userBlock);
        panel.Children.Add(passwordBlock);
        panel.Children.Add(keyBlock);
        Sync();
        return panel;
    }

    private static string AuthName(DatabaseAuthentication mode) => mode switch
    {
        DatabaseAuthentication.Integrated => DatabaseStrings.Database_Auth_Integrated,
        DatabaseAuthentication.Prompt => DatabaseStrings.Database_Auth_Prompt,
        DatabaseAuthentication.CredentialStore => DatabaseStrings.Database_Auth_CredentialStore,
        _ => DatabaseStrings.Database_Auth_None,
    };

    /// <summary>Erweitert: Zeitlimit und weitere Parameter „Name=Wert“ je Zeile (ohne Geheimnisse) – eigener Editor der Verbindung.</summary>
    private Control AdvancedSection(DatabaseConnection c)
    {
        var panel = new StackPanel { Margin = new Thickness(0, 4, 0, 4) };
        var timeout = new NumericUpDown { Minimum = 1, Maximum = 600, Value = c.TimeoutSeconds, FormatString = "0", Width = 140, HorizontalAlignment = HorizontalAlignment.Left, PlaceholderText = "15" };
        timeout.ValueChanged += (_, _) => c.TimeoutSeconds = timeout.Value is { } t ? (int)t : null;
        var parameters = new TextBox
        {
            AcceptsReturn = true,
            Height = 90,
            FontFamily = new FontFamily("Cascadia Mono, Consolas, Menlo, monospace"),
            Text = string.Join(Environment.NewLine, (c.Parameters ?? []).Select(p => p.Key + "=" + p.Value)),
            PlaceholderText = "TrustServerCertificate=True",
        };
        var problem = DatabaseUi.ErrorLine();
        DatabaseUi.OnEdited(parameters, _ =>
        {
            var result = new SortedDictionary<string, string>(StringComparer.Ordinal);
            ParameterProblem = null;
            foreach (var line in (parameters.Text ?? "").ReplaceLineEndings("\n").Split('\n'))
            {
                if (line.Trim().Length == 0) continue;
                int eq = line.IndexOf('=', StringComparison.Ordinal);
                var name = (eq < 0 ? line : line[..eq]).Trim();
                if (name.Length == 0 || eq < 0) { ParameterProblem = string.Format(CultureInfo.CurrentCulture, DatabaseStrings.Database_Connection_ParameterSyntax, line.Trim()); continue; }
                if (DatabaseConnector.IsSecretName(name)) { ParameterProblem = string.Format(CultureInfo.CurrentCulture, DatabaseStrings.Database_Connection_ParameterSecret, name); continue; }
                result[name] = line[(eq + 1)..].Trim();
            }
            c.Parameters = result;
            problem.Show(ParameterProblem);
        });
        var expander = new Expander { Header = DatabaseStrings.Database_Connection_Advanced, HorizontalAlignment = HorizontalAlignment.Stretch };
        panel.Children.Add(DatabaseUi.Labeled(DatabaseStrings.Database_Connection_Timeout, timeout, DatabaseStrings.Database_Connection_TimeoutHint));
        panel.Children.Add(DatabaseUi.Labeled(DatabaseStrings.Database_Connection_Parameters, parameters, DatabaseStrings.Database_Connection_ParametersHint));
        panel.Children.Add(problem.Box);
        expander.Content = panel;
        expander.IsExpanded = c.TimeoutSeconds is not null || (c.Parameters?.Count ?? 0) > 0;
        return expander;
    }

    /// <summary>Verbindung testen: öffnet die Datenbank bzw. liest die Datei an.</summary>
    internal void TestConnection()
    {
        _testStatus.Text = DatabaseStrings.Database_Connection_Testing;
        _testStatus.ClearValue(TextBlock.ForegroundProperty);
        var source = Clone(Source);
        var context = Context();
        Run(ct =>
        {
            DatabaseReader.Test(source, context, ct);
            return true;
        }, _ =>
        {
            _testStatus.Text = DatabaseStrings.Database_Connection_TestOk;
            _testStatus.SetResource(TextBlock.ForegroundProperty, "SystemFillColorSuccessBrush");
        }, message =>
        {
            _testStatus.Text = message;
            _testStatus.SetResource(TextBlock.ForegroundProperty, "SystemFillColorCriticalBrush");
        });
    }

    /// <summary>Datei wählen; liegt sie im Ordner des Etiketts oder darunter, wird der Pfad relativ.</summary>
    private async Task<string?> PickFileAsync()
    {
        if (TopLevel.GetTopLevel(Window)?.StorageProvider is not { CanOpen: true } storage) return null;
        var extensions = Source.Kind == DatabaseKind.SqlServer ? DatabasePaths.Extensions[DatabaseKind.SqlServer]
            : DatabasePaths.Extensions.TryGetValue(Source.Kind, out var e) ? e : [];
        var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = DatabaseStrings.Database_Connection_File,
            AllowMultiple = false,
            // B18 (UI-842): Startort ist der Ordner der Datenbanken aus den Optionen
            SuggestedStartLocation = await Options.WindowOptions.StartFolderAsync(storage, _state.Settings.DatabaseFolder),
            FileTypeFilter =
            [
                new FilePickerFileType(DatabaseUi.KindName(Source.Kind)) { Patterns = extensions.Select(x => "*" + x).ToList() },
                new FilePickerFileType(DatabaseStrings.Database_Connection_AllFiles) { Patterns = ["*"] },
            ],
        });
        if (files.Count == 0 || files[0].TryGetLocalPath() is not { } path) return null;
        // Gespeicherte Datenquelle: immer der volle Pfad (gilt für alle Etiketten)
        return SavedMode ? path : DatabasePaths.ForSaving(path, _state.Databases.Context().LabelFolder);
    }

    /// <summary>Windows: ODBC-Datenquellen-Administrator; Linux/macOS: Hinweis auf die Dateien von unixODBC/iODBC.</summary>
    private void OpenOdbcAdministrator()
    {
        if (OperatingSystem.IsWindows())
        {
            try
            {
                Process.Start(new ProcessStartInfo("odbcad32.exe") { UseShellExecute = true });
                return;
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
            {
                Trace.TraceWarning($"Plakette: ODBC-Verwaltung nicht gestartet: {ex.Message}");
            }
        }
        var files = string.Join(", ", OdbcCatalog.IniFiles("odbc.ini").Select(f => f.Path));
        _testStatus.Text = string.Format(CultureInfo.CurrentCulture, DatabaseStrings.Database_Connection_OdbcFiles, files);
    }

    // ================= Textdatei =================

    private Control TextStructurePage()
    {
        _structurePreview = new RecordGrid { Height = 220 };
        var t = Source.TextFile ??= new TextFileSettings();
        var panel = new StackPanel();

        var encodings = new List<(string Name, FileEncoding Encoding, int? CodePage)>
        {
            (DatabaseStrings.Database_Text_EncodingAuto, FileEncoding.Auto, null),
            ("UTF-8", FileEncoding.Utf8, null),
            (DatabaseStrings.Database_Text_Utf16, FileEncoding.Utf16, null),
            (DatabaseStrings.Database_Text_Utf16BigEndian, FileEncoding.Utf16BigEndian, null),
            ("Windows-1252", FileEncoding.Windows1252, null),
            ("ASCII", FileEncoding.Ascii, null),
        };
        foreach (var cp in TextFileReader.CommonCodePages.Where(cp => cp is not (65001 or 1252)))
            encodings.Add((string.Format(CultureInfo.CurrentCulture, DatabaseStrings.Database_Text_CodePage, cp, CodePageName(cp)), FileEncoding.Auto, cp));
        var encoding = new ComboBox { ItemsSource = encodings.Select(e => e.Name).ToList(), MinWidth = 300 };
        encoding.SelectedIndex = Math.Max(0, encodings.FindIndex(e => t.CodePage is { } cp ? e.CodePage == cp : e.CodePage is null && e.Encoding == t.Encoding));
        encoding.SelectionChanged += (_, _) =>
        {
            var chosen = encodings[Math.Max(0, encoding.SelectedIndex)];
            t.Encoding = chosen.Encoding;
            t.CodePage = chosen.CodePage;
            RefreshStructure();
        };
        panel.Children.Add(DatabaseUi.Labeled(DatabaseStrings.Database_Text_Encoding, encoding, DatabaseStrings.Database_Text_EncodingHint));

        var delimited = new RadioButton { Content = DatabaseStrings.Database_Text_Delimited, GroupName = "structure", IsChecked = t.Structure == TextFileStructure.Delimited };
        var fixedWidth = new RadioButton { Content = DatabaseStrings.Database_Text_FixedWidth, GroupName = "structure", IsChecked = t.Structure == TextFileStructure.FixedWidth };
        var structure = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 16 };
        structure.Children.Add(delimited);
        structure.Children.Add(fixedWidth);
        panel.Children.Add(DatabaseUi.Labeled(DatabaseStrings.Database_Text_Structure, structure));

        // Trennzeichen
        var delimiterPanel = new StackPanel();
        var choices = new (string Text, string Value)[] { (DatabaseStrings.Database_Text_Tab, "\t"), (DatabaseStrings.Database_Text_Semicolon, ";"), (DatabaseStrings.Database_Text_Comma, ","), (DatabaseStrings.Database_Text_Other, "") };
        var other = new TextBox { Width = 80, Text = choices.Any(ch => ch.Value == TextFileReader.Delimiter(t)) ? "" : t.Delimiter };
        var radios = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
        foreach (var (text, value) in choices)
        {
            var radio = new RadioButton { Content = text, GroupName = "delimiter", IsChecked = value.Length > 0 ? TextFileReader.Delimiter(t) == value : !choices.Take(3).Any(ch => ch.Value == TextFileReader.Delimiter(t)) };
            radio.IsCheckedChanged += (_, _) =>
            {
                if (radio.IsChecked != true) return;
                t.Delimiter = value.Length > 0 ? value : (other.Text ?? "").Length > 0 ? other.Text! : t.Delimiter;
                RefreshStructure();
            };
            radios.Children.Add(radio);
        }
        DatabaseUi.OnEdited(other, _ =>
        {
            if (!string.IsNullOrEmpty(other.Text)) { t.Delimiter = other.Text; ((RadioButton)radios.Children[^1]).IsChecked = true; RefreshStructure(); }
        });
        radios.Children.Add(other);
        Avalonia.Automation.AutomationProperties.SetName(other, DatabaseStrings.Database_Text_Other);
        delimiterPanel.Children.Add(DatabaseUi.Labeled(DatabaseStrings.Database_Text_Delimiter, radios));
        var qualifiers = new[] { ("\"", "\""), ("'", "'"), (DatabaseStrings.Database_Text_QualifierNone, "") };
        var qualifier = new ComboBox { ItemsSource = qualifiers.Select(q => q.Item1).ToList(), SelectedIndex = Math.Max(0, Array.FindIndex(qualifiers, q => q.Item2 == (t.Qualifier ?? ""))), MinWidth = 140 };
        qualifier.SelectionChanged += (_, _) => { t.Qualifier = qualifiers[Math.Max(0, qualifier.SelectedIndex)].Item2; RefreshStructure(); };
        delimiterPanel.Children.Add(DatabaseUi.Labeled(DatabaseStrings.Database_Text_Qualifier, qualifier, DatabaseStrings.Database_Text_QualifierHint));
        panel.Children.Add(delimiterPanel);

        // Feste Breite: Spaltenumbrüche
        var breaksPanel = new StackPanel();
        var breaks = new TextBox { Text = string.Join(", ", BreaksOf(Source)), PlaceholderText = "5, 15, 18" };
        var suggest = DatabaseUi.Button(DatabaseStrings.Database_Text_SuggestBreaks);
        var ruler = new TextBlock { FontFamily = new FontFamily("Cascadia Mono, Consolas, Menlo, monospace"), FontSize = 12, TextWrapping = TextWrapping.NoWrap };
        DatabaseUi.OnEdited(breaks, _ => ApplyBreaks(breaks.Text, ruler));
        suggest.Click += (_, _) =>
        {
            var lines = PreviewLines(30);
            breaks.Text = string.Join(", ", TextFileReader.SuggestBreaks(lines));
        };
        var breakRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        breakRow.Children.Add(breaks);
        Grid.SetColumn(suggest, 1);
        suggest.Margin = new Thickness(8, 0, 0, 0);
        breakRow.Children.Add(suggest);
        breaksPanel.Children.Add(DatabaseUi.Labeled(DatabaseStrings.Database_Text_Breaks, breakRow, DatabaseStrings.Database_Text_BreaksHint));
        breaksPanel.Children.Add(new ScrollViewer { Content = ruler, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto, MaxHeight = 120 });
        panel.Children.Add(breaksPanel);

        var header = new CheckBox { Content = DatabaseStrings.Database_Text_HeaderRow, IsChecked = t.HeaderRow };
        header.IsCheckedChanged += (_, _) => { t.HeaderRow = header.IsChecked == true; RefreshStructure(); };
        var start = new NumericUpDown { Minimum = 1, Maximum = 1_000_000, Value = t.StartRow, FormatString = "0", Width = 140, HorizontalAlignment = HorizontalAlignment.Left };
        start.ValueChanged += (_, _) => { t.StartRow = (int)(start.Value ?? 1); RefreshStructure(); };
        panel.Children.Add(header);
        panel.Children.Add(DatabaseUi.Labeled(DatabaseStrings.Database_Text_StartRow, start));

        var detect = DatabaseUi.Button(DatabaseStrings.Database_Text_Detect, "");
        detect.Click += (_, _) =>
        {
            if (ReadText() is not { } text) return;
            var suggested = TextFileReader.Suggest(text);
            t.Delimiter = suggested.Delimiter;
            t.HeaderRow = suggested.HeaderRow;
            GoTo(WizardStep.TextStructure);
        };
        panel.Children.Add(detect);
        panel.Children.Add(Separator());
        panel.Children.Add(DatabaseUi.Text(DatabaseStrings.Database_Text_Preview, "bodyStrong"));
        var frame = new Border { Child = _structurePreview, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Margin = new Thickness(0, 6, 0, 0) };
        frame.SetResource(Border.BorderBrushProperty, "CardStrokeColorDefaultBrush");
        panel.Children.Add(frame);

        void SyncStructure()
        {
            t.Structure = fixedWidth.IsChecked == true ? TextFileStructure.FixedWidth : TextFileStructure.Delimited;
            delimiterPanel.IsVisible = t.Structure == TextFileStructure.Delimited;
            breaksPanel.IsVisible = t.Structure == TextFileStructure.FixedWidth;
            if (t.Structure == TextFileStructure.FixedWidth) ApplyBreaks(breaks.Text, ruler);
            RefreshStructure();
        }
        delimited.IsCheckedChanged += (_, _) => SyncStructure();
        fixedWidth.IsCheckedChanged += (_, _) => SyncStructure();
        delimiterPanel.IsVisible = t.Structure == TextFileStructure.Delimited;
        breaksPanel.IsVisible = t.Structure == TextFileStructure.FixedWidth;
        if (t.Structure == TextFileStructure.FixedWidth) ApplyBreaks(breaks.Text, ruler);
        RefreshStructure();
        return panel;
    }

    private static string CodePageName(int codePage)
    {
        try { return Encoding.GetEncoding(codePage).WebName; }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException) { return ""; }
    }

    private static IEnumerable<int> BreaksOf(DatabaseSource source) =>
        SqlQueryBuilder.AllFields(source).Where(f => f.Offset is > 0).Select(f => f.Offset!.Value).Distinct().Order();

    /// <summary>Spaltenumbrüche als Felder fester Breite (Namen der vorhandenen Felder bleiben, wo die Lage passt).</summary>
    private void ApplyBreaks(string? text, TextBlock ruler)
    {
        var positions = (text ?? "").Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries)
            .Select(s => int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : -1).Where(n => n > 0).Distinct().Order().ToList();
        var lines = PreviewLines(10);
        int width = lines.Count == 0 ? (positions.LastOrDefault() + 10) : lines.Max(l => l.Length);
        var old = SqlQueryBuilder.AllFields(Source);
        var fields = TextFileReader.FieldsFromBreaks(positions, width, i => string.Format(CultureInfo.InvariantCulture, "{0}{1}", DatabaseStrings.Database_Name_Field, i));
        foreach (var field in fields)
        {
            var match = old.FirstOrDefault(f => f.Offset == field.Offset && f.Width == field.Width);
            if (match is not null) { field.Name = match.Name; field.Type = match.Type; field.Include = match.Include; field.DateFormat = match.DateFormat; }
        }
        Source.Tables = [new DatabaseTable { Fields = fields }];
        var sb = new StringBuilder();
        foreach (var line in lines)
        {
            var marked = new StringBuilder(line);
            foreach (var p in positions.OrderDescending()) if (p <= marked.Length) marked.Insert(p, '|');
            sb.AppendLine(marked.ToString());
        }
        ruler.Text = sb.ToString();
        RefreshStructure();
    }

    /// <summary>Der Text der Datei (für Vorschau und Erkennung); null bei einem Fehler (steht in der Fehlerzeile).</summary>
    private string? ReadText()
    {
        try
        {
            var context = Context();
            return TextFileReader.ReadText(DatabaseReader.FilePath(Source, context), Source.TextFile ?? new TextFileSettings(), context);
        }
        catch (DatabaseException ex)
        {
            _error.Show(ex.Message);
            return null;
        }
    }

    private IReadOnlyList<string> PreviewLines(int count) => ReadText() is { } text ? TextFileReader.PreviewLines(text, count) : [];

    /// <summary>Zeichnet die Vorschau der Textdatei mit den eingestellten Werten neu.</summary>
    private void RefreshStructure()
    {
        if (Step != WizardStep.TextStructure || ReadText() is not { } text)
        {
            if (Step == WizardStep.TextStructure) _structurePreview.Show(RecordSet.Empty);
            return;
        }
        _error.Show(null);
        try
        {
            var fields = Source.TextFile?.Structure == TextFileStructure.FixedWidth ? SqlQueryBuilder.AllFields(Source) : [];
            _structurePreview.Show(TextFileReader.Parse(text, Source.TextFile, fields, 1000, 50, CancellationToken.None));
        }
        catch (DatabaseException ex)
        {
            _error.Show(ex.Message);
        }
    }

    // ================= Tabellen und Felder =================

    private Control TablesPage()
    {
        _fieldRows = new StackPanel { Spacing = 4 };
        var panel = new StackPanel();
        bool fixedWidth = Source.Kind == DatabaseKind.Csv && Source.TextFile?.Structure == TextFileStructure.FixedWidth;
        bool hasTables = Source.Kind is not (DatabaseKind.Csv or DatabaseKind.Dbase);
        if (Source.Tables.Count == 0) Source.Tables.Add(new DatabaseTable());
        var table = Source.Tables[0];

        if (hasTables)
        {
            _tableList = new ListBox { Height = 140, SelectionMode = Editing || SavedMode ? SelectionMode.Single : SelectionMode.Multiple };
            _tableList.Classes.Add("table");
            Avalonia.Automation.AutomationProperties.SetName(_tableList, DatabaseStrings.Database_Tables_Available);
            var status = DatabaseUi.Text(DatabaseStrings.Database_Tables_Loading, "caption");
            panel.Children.Add(DatabaseUi.Labeled(DatabaseStrings.Database_Tables_Available, _tableList, Editing ? null : DatabaseStrings.Database_Tables_SeveralHint));
            panel.Children.Add(status);
            var source = Clone(Source);
            var context = Context();
            Run(ct => DatabaseReader.Tables(source, context, ct), tables =>
            {
                status.Text = tables.Count == 0 ? DatabaseStrings.Database_Tables_None : "";
                _syncing = true;
                _tableList.ItemsSource = tables;
                foreach (var name in Source.Tables.Select(t => t.Name).Concat(_extraTables))
                    if (tables.FirstOrDefault(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase)) is { } found) _tableList.SelectedItems!.Add(found);
                _syncing = false;
            }, message => status.Text = message);
            _tableList.SelectionChanged += (_, _) =>
            {
                if (_syncing) return;
                var chosen = _tableList.SelectedItems!.OfType<string>().ToList();
                SelectTables(chosen);
            };

            // Eigene Abfrage mit Parametern
            var custom = new CheckBox { Content = DatabaseStrings.Database_Tables_CustomQuery, IsChecked = !string.IsNullOrWhiteSpace(Source.Query) };
            var query = new TextBox { AcceptsReturn = true, Height = 110, Text = Source.Query ?? "", FontFamily = new FontFamily("Cascadia Mono, Consolas, Menlo, monospace"), PlaceholderText = "SELECT … WHERE Nr = @nr" };
            var parameters = new TextBox
            {
                AcceptsReturn = true,
                Height = 60,
                Text = string.Join(Environment.NewLine, Source.QueryParameters.Select(p => p.Name + "=" + p.Value)),
                PlaceholderText = "nr={Artikel}",
            };
            var convert = DatabaseUi.Button(DatabaseStrings.Database_Tables_ToQuery);
            var readFields = DatabaseUi.Button(DatabaseStrings.Database_Tables_ReadFields, "");
            var queryPanel = new StackPanel { IsVisible = custom.IsChecked == true };
            queryPanel.Children.Add(DatabaseUi.Labeled(DatabaseStrings.Database_Tables_Query, query, DatabaseStrings.Database_Tables_QueryHint));
            queryPanel.Children.Add(DatabaseUi.Labeled(DatabaseStrings.Database_Tables_Parameters, parameters, string.Format(CultureInfo.CurrentCulture, DatabaseStrings.Database_Tables_ParametersHint, ExampleVariable)));
            var queryButtons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            queryButtons.Children.Add(readFields);
            queryPanel.Children.Add(queryButtons);
            custom.IsCheckedChanged += (_, _) =>
            {
                queryPanel.IsVisible = custom.IsChecked == true;
                Source.Query = custom.IsChecked == true && !string.IsNullOrWhiteSpace(query.Text) ? query.Text : null;
                RebuildFields();
            };
            DatabaseUi.OnEdited(query, _ => Source.Query = custom.IsChecked == true && !string.IsNullOrWhiteSpace(query.Text) ? query.Text : null);
            DatabaseUi.OnEdited(parameters, _ => Source.QueryParameters = (parameters.Text ?? "").ReplaceLineEndings("\n").Split('\n')
                .Where(l => l.Contains('=', StringComparison.Ordinal)).Select(l => new QueryParameter { Name = l[..l.IndexOf('=', StringComparison.Ordinal)].Trim(), Value = l[(l.IndexOf('=', StringComparison.Ordinal) + 1)..].Trim() })
                .Where(p => p.Name.Length > 0).ToList());
            convert.Click += (_, _) =>
            {
                // Tabelle in Abfrage umwandeln: die erzeugte SQL-Abfrage als eigene Abfrage, Felder bleiben
                try
                {
                    var probe = Clone(Source);
                    probe.Query = null;
                    probe.Filter = null;
                    probe.Sort = [];
                    if (DatabaseReader.Query(probe, Values(), null, CultureInfo.CurrentCulture) is { } sql)
                    {
                        custom.IsChecked = true;
                        query.Text = sql.Text;
                        foreach (var field in SqlQueryBuilder.AllFields(Source))
                            if (field.Column is { } column && column.LastIndexOf('.') is var dot and > 0) field.Column = column[(dot + 1)..];
                    }
                }
                catch (DatabaseException ex)
                {
                    _error.Show(ex.Message);
                }
            };
            readFields.Click += (_, _) => DiscoverFields(null);
            panel.Children.Add(custom);
            panel.Children.Add(convert);
            convert.Margin = new Thickness(0, 6, 0, 6);
            panel.Children.Add(queryPanel);
            panel.Children.Add(Separator());
        }
        else
        {
            panel.Children.Add(Hint(DatabaseStrings.Database_Tables_FileHasOneTable));
        }

        // Felder
        var header = new Grid { ColumnDefinitions = FieldColumns(fixedWidth), Margin = new Thickness(0, 0, 0, 4) };
        string[] titles = fixedWidth
            ? [DatabaseStrings.Database_Field_Include, DatabaseStrings.Database_Field_Name, DatabaseStrings.Database_Field_Column, DatabaseStrings.Database_Field_Type, DatabaseStrings.Database_Field_Offset, DatabaseStrings.Database_Field_Width, DatabaseStrings.Database_Field_DateFormat, ""]
            : [DatabaseStrings.Database_Field_Include, DatabaseStrings.Database_Field_Name, DatabaseStrings.Database_Field_Column, DatabaseStrings.Database_Field_Type, DatabaseStrings.Database_Field_DateFormat, ""];
        for (int i = 0; i < titles.Length; i++)
        {
            var title = DatabaseUi.Text(titles[i], "caption", wrap: false);
            Grid.SetColumn(title, i);
            header.Children.Add(title);
        }
        panel.Children.Add(DatabaseUi.Text(DatabaseStrings.Database_Fields_Title, "bodyStrong"));
        panel.Children.Add(Hint(string.Format(CultureInfo.CurrentCulture, DatabaseStrings.Database_Fields_Hint, Core.Data.Template.Placeholder(DatabaseStrings.Database_Connection_Database + "." + DatabaseStrings.Database_Filter_Field))));
        panel.Children.Add(header);
        panel.Children.Add(_fieldRows);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 8, 0, 0) };
        var add = DatabaseUi.Button(DatabaseStrings.Database_Fields_Add, "");
        add.Click += (_, _) =>
        {
            var taken = new HashSet<string>(SqlQueryBuilder.AllFields(Source).Select(f => f.Name), StringComparer.OrdinalIgnoreCase);
            var field = new DatabaseField { Name = DatabaseSchema.NameFor(DatabaseStrings.Database_Name_Field, taken) };
            if (fixedWidth) { field.Offset = SqlQueryBuilder.AllFields(Source).Select(f => (f.Offset ?? 0) + (f.Width ?? 0)).DefaultIfEmpty(0).Max(); field.Width = 10; }
            table.Fields.Add(field);
            RebuildFields();
        };
        var discover = DatabaseUi.Button(DatabaseStrings.Database_Fields_Discover, "");
        discover.Click += (_, _) => DiscoverFields(table.Name);
        buttons.Children.Add(add);
        if (!fixedWidth) buttons.Children.Add(discover);
        panel.Children.Add(buttons);

        if (table.Fields.Count == 0 && !fixedWidth && (!hasTables || !string.IsNullOrWhiteSpace(table.Name) || !string.IsNullOrWhiteSpace(Source.Query))) DiscoverFields(hasTables ? table.Name : null);
        else RebuildFields();
        return panel;
    }

    /// <summary>Wählt Tabellen: die erste ist diese Datenbank, weitere werden beim Fertigstellen eigene Datenbanken.</summary>
    internal void SelectTables(IReadOnlyList<string> tables)
    {
        _extraTables.Clear();
        if (tables.Count == 0) return;
        var first = tables[0];
        if (Source.Tables.Count == 0 || !string.Equals(Source.Tables[0].Name, first, StringComparison.OrdinalIgnoreCase))
        {
            Source.Tables = [new DatabaseTable { Name = first }];
            Source.Query = null;
            DiscoverFields(first);
        }
        _extraTables.AddRange(tables.Skip(1));
    }

    /// <summary>Liest die Felder der Tabelle (bzw. der eigenen Abfrage) aus der Datenbank; vorhandene Einstellungen gleicher Spalten bleiben.</summary>
    internal void DiscoverFields(string? table)
    {
        var source = Clone(Source);
        var context = Context();
        var values = Values();
        Run(ct => DatabaseReader.Fields(source, string.IsNullOrWhiteSpace(source.Query) ? table : null, context, values, ct), fields =>
        {
            if (Source.Tables.Count == 0) Source.Tables.Add(new DatabaseTable { Name = table ?? "" });
            var old = Source.Tables[0].Fields;
            var merged = fields.Select(f =>
            {
                var match = old.FirstOrDefault(o => string.Equals(o.Column ?? o.Name, f.Column ?? f.Name, StringComparison.OrdinalIgnoreCase));
                if (match is null) return f;
                match.NativeType = f.NativeType ?? match.NativeType;
                return match;
            }).ToList();
            Source.Tables[0].Fields = merged;
            RebuildFields();
        }, message =>
        {
            _error.Show(message);
            RebuildFields();
        });
    }

    private static ColumnDefinitions FieldColumns(bool fixedWidth) => fixedWidth
        ? new ColumnDefinitions("34,170,130,120,70,70,110,Auto")
        : new ColumnDefinitions("34,190,170,130,120,Auto");

    /// <summary>Baut die Zeilen der Felder neu (Einlesen, Name, Spalte, Datentyp, Offset/Breite, Datumsformat, Reihenfolge, Löschen).</summary>
    private void RebuildFields()
    {
        _fieldRows.Children.Clear();
        if (Source.Tables.Count == 0) return;
        var table = Source.Tables[0];
        bool fixedWidth = Source.Kind == DatabaseKind.Csv && Source.TextFile?.Structure == TextFileStructure.FixedWidth;
        var used = UsedFields();
        var types = Enum.GetValues<DatabaseFieldType>();
        for (int index = 0; index < table.Fields.Count; index++)
        {
            var field = table.Fields[index];
            int at = index;
            var row = new Grid { ColumnDefinitions = FieldColumns(fixedWidth) };
            var include = new CheckBox { IsChecked = field.Include, MinWidth = 0 };
            Avalonia.Automation.AutomationProperties.SetName(include, DatabaseStrings.Database_Field_Include);
            include.IsCheckedChanged += (_, _) => field.Include = include.IsChecked == true;
            var name = new TextBox { Text = field.Name, Margin = new Thickness(0, 0, 6, 0) };
            Avalonia.Automation.AutomationProperties.SetName(name, DatabaseStrings.Database_Field_Name);
            DatabaseUi.OnEdited(name, _ => field.Name = (name.Text ?? "").Trim());
            var column = DatabaseUi.Text(field.Column ?? field.Name, "caption", wrap: false);
            column.VerticalAlignment = VerticalAlignment.Center;
            ToolTip.SetTip(column, field.NativeType is null ? field.Column : (field.Column ?? field.Name) + " (" + field.NativeType + ")");
            var type = new ComboBox { ItemsSource = types.Select(SqlQueryBuilder.TypeName).ToList(), SelectedIndex = Array.IndexOf(types, field.Type), Margin = new Thickness(0, 0, 6, 0), HorizontalAlignment = HorizontalAlignment.Stretch };
            Avalonia.Automation.AutomationProperties.SetName(type, DatabaseStrings.Database_Field_Type);
            type.SelectionChanged += (_, _) => field.Type = types[Math.Max(0, type.SelectedIndex)];
            var date = new TextBox { Text = field.DateFormat ?? "", PlaceholderText = "dd.MM.yyyy" };
            Avalonia.Automation.AutomationProperties.SetName(date, DatabaseStrings.Database_Field_DateFormat);
            DatabaseUi.OnEdited(date, _ => field.DateFormat = string.IsNullOrWhiteSpace(date.Text) ? null : date.Text.Trim());
            var cells = new List<Control> { include, name, column, type };
            if (fixedWidth)
            {
                var offset = new NumericUpDown { Minimum = 0, Maximum = 100_000, Value = field.Offset ?? 0, FormatString = "0", Margin = new Thickness(0, 0, 6, 0), ShowButtonSpinner = false };
                offset.ValueChanged += (_, _) => field.Offset = (int)(offset.Value ?? 0);
                var width = new NumericUpDown { Minimum = 1, Maximum = 100_000, Value = field.Width ?? 1, FormatString = "0", Margin = new Thickness(0, 0, 6, 0), ShowButtonSpinner = false };
                width.ValueChanged += (_, _) => field.Width = (int)(width.Value ?? 1);
                Avalonia.Automation.AutomationProperties.SetName(offset, DatabaseStrings.Database_Field_Offset);
                Avalonia.Automation.AutomationProperties.SetName(width, DatabaseStrings.Database_Field_Width);
                cells.Add(offset);
                cells.Add(width);
            }
            cells.Add(date);
            var actions = new StackPanel { Orientation = Orientation.Horizontal };
            var up = DatabaseUi.Tool("", DatabaseStrings.Database_Fields_Up);
            up.IsEnabled = at > 0;
            up.Click += (_, _) => { (table.Fields[at - 1], table.Fields[at]) = (table.Fields[at], table.Fields[at - 1]); RebuildFields(); };
            var down = DatabaseUi.Tool("", DatabaseStrings.Database_Fields_Down);
            down.IsEnabled = at < table.Fields.Count - 1;
            down.Click += (_, _) => { (table.Fields[at + 1], table.Fields[at]) = (table.Fields[at], table.Fields[at + 1]); RebuildFields(); };
            var delete = DatabaseUi.Tool("", DatabaseStrings.Database_Fields_Delete);
            // Löschen nicht, wenn eine eigene Abfrage die Felder liefert oder das Etikett das Feld verwendet
            string? blocked = !string.IsNullOrWhiteSpace(Source.Query) ? DatabaseStrings.Database_Fields_DeleteQuery
                : used.Contains(field.Name) ? string.Format(CultureInfo.CurrentCulture, DatabaseStrings.Database_Fields_DeleteUsed, field.Name) : null;
            delete.IsEnabled = blocked is null;
            if (blocked is not null) ToolTip.SetTip(delete, blocked);
            delete.Click += (_, _) => { table.Fields.RemoveAt(at); RebuildFields(); };
            actions.Children.Add(up);
            actions.Children.Add(down);
            actions.Children.Add(delete);
            cells.Add(actions);
            for (int i = 0; i < cells.Count; i++)
            {
                Grid.SetColumn(cells[i], i);
                row.Children.Add(cells[i]);
            }
            _fieldRows.Children.Add(row);
        }
        if (table.Fields.Count == 0) _fieldRows.Children.Add(Hint(DatabaseStrings.Database_Fields_None));
    }

    /// <summary>Feldnamen dieser Datenbank, die das Etikett verwendet (Objekte, Bedingungen, Kopien, Filter anderer Datenbanken).</summary>
    private HashSet<string> UsedFields()
    {
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var name = _originalName ?? Source.Name;
        if (string.IsNullOrEmpty(name)) return used;
        foreach (var reference in References(ViewDocument))
        {
            int dot = reference.IndexOf('.', StringComparison.Ordinal);
            if (dot > 0 && string.Equals(reference[..dot], name, StringComparison.OrdinalIgnoreCase)) used.Add(reference[(dot + 1)..]);
        }
        foreach (var link in CurrentLabel.DatabaseLinks ?? [])
        {
            if (link is null) continue;
            if (string.Equals(link.Master, name, StringComparison.OrdinalIgnoreCase)) used.Add(link.MasterField);
            if (string.Equals(link.Detail, name, StringComparison.OrdinalIgnoreCase)) used.Add(link.DetailField);
        }
        return used;
    }

    /// <summary>Alle Platzhalter in Inhalten und Bedingungen der Objekte (mit Objekt) – für Verwendung und Löschschutz.</summary>
    internal static IEnumerable<string> References(LabelDocument document) => Usages(document).Select(u => u.Reference);

    /// <summary>Wo welche Datenquelle verwendet wird: Platzhalter und das Objekt (Anzeigename).</summary>
    internal static IEnumerable<(string Reference, string Where)> Usages(LabelDocument document)
    {
        foreach (var item in ItemTree.Flatten(document.Items))
        {
            string where = Plakette.Core.Model.ItemKinds.MessageName(item);
            string? content = item switch { TextItemBase t => t.Content, BarcodeItem b => b.Content, _ => null };
            foreach (var name in Template.Parse(content).ReferencedNames) yield return (name, where);
            if (item.Condition is { } condition)
                foreach (var name in Template.Parse(condition.Left).ReferencedNames.Concat(Template.Parse(condition.Right).ReferencedNames)) yield return (name, where);
        }
        foreach (var database in document.PrimaryLabel.Databases ?? [])
        {
            if (database is null) continue;
            foreach (var name in Template.Parse(database.Records?.CopiesPerRecord).ReferencedNames) yield return (name, database.Name);
        }
    }
}
