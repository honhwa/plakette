// SPDX-License-Identifier: MIT
using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Plakette.Core.Data;
using Plakette.Core.Data.Databases;
using Plakette.Core.Resources;

namespace Plakette.UI.Databases;

/// <summary>Bausteine der Datenbank-Oberfläche im Stil der übrigen Fenster (Lupe): Fenster, Knöpfe, Beschriftungen, Fehler.</summary>
internal static class DatabaseUi
{
    /// <summary>
    /// Ein Fenster mit den Farben und der Schrift der App; beim Öffnen auf den Arbeitsbereich des Bildschirms verkleinert
    /// (kleiner Bildschirm, hohe Skalierung), damit die Knöpfe unten erreichbar bleiben.
    /// </summary>
    public static Window NewWindow(string title, double width, double height)
    {
        var window = new Window
        {
            Title = title,
            Width = width,
            Height = height,
            MinWidth = Math.Min(width, 420),
            MinHeight = Math.Min(height, 300),
            CanMinimize = false,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
        };
        window.SetResource(TemplatedControl.BackgroundProperty, "ApplicationBackgroundBrush");
        window.SetResource(TemplatedControl.FontFamilyProperty, "UiFont");
        window.SetResource(TemplatedControl.ForegroundProperty, "TextFillColorPrimaryBrush");
        window.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape && !e.Handled) window.Close();
        };
        window.Opened += (_, _) => Options.WindowOptions.FitToScreen(window);
        return window;
    }

    /// <summary>Zeigt das Fenster modal über dem Fenster von <paramref name="owner"/> (ohne sichtbares Fenster frei) und wartet.</summary>
    public static async Task ShowAsync(Window dialog, Visual owner)
    {
        if (TopLevel.GetTopLevel(owner) is Window window && window.IsVisible)
        {
            await dialog.ShowDialog(window);
            return;
        }
        var done = new TaskCompletionSource();
        dialog.Closed += (_, _) => done.TrySetResult();
        dialog.Show();
        await done.Task;
    }

    /// <summary>Knopf mit Symbol (Zeichen der Symbolschrift) und Text.</summary>
    public static Button Button(string text, string? glyph = null, bool accent = false, string? tip = null)
    {
        object content = text;
        if (glyph is not null)
        {
            // Raster statt waagerechtem StackPanel: Wird es eng (schmales Fenster, lange Sprache), kürzt der Text mit „…“
            // (voller Text im Tooltip), statt am Rand des Knopfs abgeschnitten zu werden
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
            var icon = new TextBlock { Text = glyph };
            icon.Classes.Add("glyph");
            row.Children.Add(icon);
            var label = new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
            Grid.SetColumn(label, 1);
            row.Children.Add(label);
            content = row;
            tip ??= text;
        }
        var button = new Button { Content = content, MinHeight = 32 };
        if (accent) button.Classes.Add("accent");
        AutomationProperties.SetName(button, text);
        if (tip is not null) ToolTip.SetTip(button, tip);
        return button;
    }

    /// <summary>Knopf nur mit Symbol (Befehlsleiste), Name und Hinweis für Bildschirmleser.</summary>
    public static Button Tool(string glyph, string name, double size = 12)
    {
        var icon = new TextBlock { Text = glyph, FontSize = size };
        icon.Classes.Add("icon");
        var button = new Button { Content = icon };
        button.Classes.Add("tool");
        ToolTip.SetTip(button, name);
        AutomationProperties.SetName(button, name);
        return button;
    }

    /// <summary>
    /// Ruft <paramref name="apply"/> nur auf, wenn sich der Text wirklich geändert hat. Avalonia meldet „Text geändert“
    /// nachträglich auch für den Anfangswert; der darf das Modell nicht überschreiben.
    /// </summary>
    public static void OnEdited(TextBox box, Action<string> apply)
    {
        string last = box.Text ?? "";
        box.TextChanged += (_, _) =>
        {
            var now = box.Text ?? "";
            if (now == last) return;
            last = now;
            apply(now);
        };
    }

    /// <summary>Text in einer Klasse des Themas.</summary>
    public static TextBlock Text(string text, string cssClass = "body", bool wrap = true)
    {
        var block = new TextBlock { Text = text, TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap };
        if (!wrap) block.TextTrimming = TextTrimming.CharacterEllipsis;
        block.Classes.Add(cssClass);
        return block;
    }

    /// <summary>Beschriftung über einem Eingabefeld, verbunden für Bildschirmleser.</summary>
    public static StackPanel Labeled(string label, Control control, string? hint = null)
    {
        var panel = new StackPanel { Spacing = 4, Margin = new Thickness(0, 0, 0, 10) };
        panel.Children.Add(Text(label, "caption"));
        AutomationProperties.SetName(control, label);
        panel.Children.Add(control);
        if (hint is not null) panel.Children.Add(Text(hint, "caption"));
        return panel;
    }

    /// <summary>Fehlerzeile (rot) mit Symbol; leer = unsichtbar.</summary>
    public static (Grid Box, TextBlock Text) ErrorLine()
    {
        var icon = new TextBlock { Text = "", Margin = new Thickness(0, 1, 8, 0), VerticalAlignment = VerticalAlignment.Top };
        icon.Classes.Add("icon");
        icon.SetResource(TextBlock.ForegroundProperty, "SystemFillColorCriticalBrush");
        var text = Text("", "caption");
        text.SetResource(TextBlock.ForegroundProperty, "SystemFillColorCriticalBrush");
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), IsVisible = false };
        grid.Children.Add(icon);
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);
        return (grid, text);
    }

    /// <summary>Zeigt bzw. verbirgt eine Fehlerzeile.</summary>
    public static void Show(this (Grid Box, TextBlock Text) line, string? message)
    {
        line.Text.Text = message ?? "";
        line.Box.IsVisible = !string.IsNullOrEmpty(message);
    }

    /// <summary>Anzeigename einer Datenbankart in der Sprache der Oberfläche.</summary>
    /// <summary>
    /// Verständlicher Name einer Anmeldung (ohne Geheimnis): Art, Server und Port, Datenbank bzw. DSN bzw. Datei, Benutzer
    /// – für die Liste der geheimen Werte auf der Seite Einstellungen.
    /// </summary>
    public static string Describe(DatabaseSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        var c = source.Connection ?? new DatabaseConnection();
        var parts = new List<string> { KindName(source.Kind) };
        void Add(string label, string? value)
        {
            if (!string.IsNullOrWhiteSpace(value)) parts.Add(string.Format(CultureInfo.CurrentCulture, DatabaseStrings.Database_Secret_Part, label, value.Trim()));
        }
        Add(DatabaseStrings.Database_Connection_Server, c.Port is { } port && !string.IsNullOrWhiteSpace(c.Server)
            ? c.Server.Trim() + ":" + port.ToString(CultureInfo.InvariantCulture) : c.Server);
        Add(DatabaseStrings.Database_Connection_Database, c.Database);
        Add(DatabaseStrings.Database_Connection_Dsn, c.Dsn);
        Add(DatabaseStrings.Database_Connection_File, c.FilePath is { Length: > 0 } file ? Path.GetFileName(file) : null);
        Add(DatabaseStrings.Database_Connection_User, c.UserName);
        return string.Join(" · ", parts);
    }

    public static string KindName(DatabaseKind kind) => kind switch
    {
        DatabaseKind.Csv => DatabaseStrings.Database_Kind_Csv,
        DatabaseKind.Excel => DatabaseStrings.Database_Kind_Excel,
        DatabaseKind.Access => DatabaseStrings.Database_Kind_Access,
        DatabaseKind.Odbc => DatabaseStrings.Database_Kind_Odbc,
        DatabaseKind.SqlServer => DatabaseStrings.Database_Kind_SqlServer,
        DatabaseKind.Sqlite => DatabaseStrings.Database_Kind_Sqlite,
        DatabaseKind.PostgreSql => DatabaseStrings.Database_Kind_PostgreSql,
        DatabaseKind.MySql => DatabaseStrings.Database_Kind_MySql,
        DatabaseKind.Oracle => DatabaseStrings.Database_Kind_Oracle,
        DatabaseKind.Dbase => DatabaseStrings.Database_Kind_Dbase,
        _ => kind.ToString(),
    };

    /// <summary>Die Arten in der Reihenfolge der Auswahl.</summary>
    public static readonly DatabaseKind[] Kinds =
    [
        DatabaseKind.Csv, DatabaseKind.Excel, DatabaseKind.Access, DatabaseKind.SqlServer, DatabaseKind.Odbc,
        DatabaseKind.Sqlite, DatabaseKind.PostgreSql, DatabaseKind.MySql, DatabaseKind.Oracle, DatabaseKind.Dbase,
    ];

    /// <summary>
    /// Bietet an, was einen Ladefehler behebt: ein Ziel auf einem anderen Rechner bestätigen bzw. Benutzer und Passwort
    /// eingeben. true, wenn danach neu geladen wird.
    /// </summary>
    public static async Task<bool> ResolveAsync(AppState state, Visual owner, LoadedDatabase loaded)
    {
        var source = loaded.Source;
        switch (loaded.ErrorKind)
        {
            case DatabaseErrorKind.RemoteBlocked when DatabaseConnector.RemoteTarget(source, state.Databases.Context()) is { } target:
                if (!await Dialogs.ConfirmAsync(owner, DatabaseStrings.Database_Remote_Title,
                    string.Format(CultureInfo.CurrentCulture, DatabaseStrings.Database_Remote_Text, target, source.Name), warning: true)) return false;
                state.Databases.Confirm(target);
                return true;
            // SEC-005: eigenes SQL der Datei erst nach Bestätigung (Ziel und Text gebunden)
            case DatabaseErrorKind.QueryNotConfirmed when DatabaseConnector.QueryKey(source) is { } key:
                if (!await Dialogs.ConfirmAsync(owner, DatabaseStrings.Database_Query_Title,
                    string.Format(CultureInfo.CurrentCulture, DatabaseStrings.Database_Query_Text, source.Name, DatabaseConnector.DescribeTarget(source), source.Query?.Trim()), warning: true)) return false;
                state.Databases.Confirm(key);
                return true;
            case DatabaseErrorKind.LoginFailed when source.Connection?.Authentication == DatabaseAuthentication.Prompt:
                if (!await LoginDialog.AskAsync(owner, source)) return false;
                state.Databases.Reload();
                return true;
            default:
                return false;
        }
    }

    /// <summary>Text des Knopfs, der einen Ladefehler behebt; null = keiner.</summary>
    public static string? ResolveLabel(LoadedDatabase loaded) => loaded.ErrorKind switch
    {
        DatabaseErrorKind.RemoteBlocked => DatabaseStrings.Database_Remote_Allow,
        DatabaseErrorKind.QueryNotConfirmed when DatabaseConnector.QueryKey(loaded.Source) is not null => DatabaseStrings.Database_Query_Allow,
        DatabaseErrorKind.LoginFailed when loaded.Source.Connection?.Authentication == DatabaseAuthentication.Prompt => DatabaseStrings.Database_Login_Button,
        _ => null,
    };

    /// <summary>Die Hauptquellen (in keiner Verknüpfung Detail).</summary>
    public static List<DatabaseSource> Roots(Core.Model.LabelDocument document)
    {
        var label = document.PrimaryLabel;
        var details = new HashSet<string>((label.DatabaseLinks ?? []).Where(l => l is not null).Select(l => l.Detail), StringComparer.OrdinalIgnoreCase);
        return (label.Databases ?? []).Where(d => d is not null && !details.Contains(d.Name)).ToList();
    }

    /// <summary>Werte der Variablen ohne Eingaben (Designer).</summary>
    public static IReadOnlyDictionary<string, string> DefaultValues(Core.Model.LabelDocument document, IClock clock) =>
        DatabaseJob.VariableValues(document, new Dictionary<string, string>(), new Dictionary<string, long>(), clock);
}

/// <summary>Benutzer und Passwort beim Öffnen einer Datenbank („beim Öffnen abfragen“): gilt nur im Speicher dieses Laufs.</summary>
internal static class LoginDialog
{
    /// <summary>Fragt nach; true, wenn der Benutzer „Anmelden“ gewählt hat (die Anmeldung ist dann gemerkt).</summary>
    public static async Task<bool> AskAsync(Visual owner, DatabaseSource source)
    {
        var dialog = DatabaseUi.NewWindow(DatabaseStrings.Database_Login_Title, 420, 300);
        dialog.SizeToContent = SizeToContent.Height;
        dialog.CanResize = false;
        var user = new TextBox { Text = source.Connection?.UserName ?? "" };
        var password = new TextBox { PasswordChar = '•', RevealPassword = false };
        bool ok = false;
        var login = DatabaseUi.Button(DatabaseStrings.Database_Login_Button, accent: true);
        login.IsDefault = true;
        var cancel = DatabaseUi.Button(DatabaseStrings.Database_Wizard_Cancel);
        cancel.IsCancel = true;
        login.Click += (_, _) =>
        {
            DatabaseLogins.Current.Remember(source, string.IsNullOrWhiteSpace(user.Text) ? null : user.Text.Trim(), password.Text ?? "");
            password.Text = "";
            ok = true;
            dialog.Close();
        };
        cancel.Click += (_, _) => dialog.Close();
        var root = new StackPanel { Margin = new Thickness(24, 20, 24, 20) };
        root.Children.Add(DatabaseUi.Text(string.Format(CultureInfo.CurrentCulture, DatabaseStrings.Database_Login_Text, source.Name)));
        // SEC-018: wohin das Passwort geht – Server mit Port und Datenbank, DSN bzw. Datei
        if (DatabaseConnector.DescribeTarget(source) is { Length: > 0 } target)
            root.Children.Add(DatabaseUi.Text(string.Format(CultureInfo.CurrentCulture, DatabaseStrings.Database_Login_Server, target)));
        root.Children.Add(new Border { Height = 12 });
        root.Children.Add(DatabaseUi.Labeled(DatabaseStrings.Database_Connection_User, user));
        root.Children.Add(DatabaseUi.Labeled(DatabaseStrings.Database_Connection_Password, password, DatabaseStrings.Database_Login_Hint));
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8, Margin = new Thickness(0, 12, 0, 0) };
        buttons.Children.Add(login);
        buttons.Children.Add(cancel);
        root.Children.Add(buttons);
        dialog.Content = root;
        dialog.Opened += (_, _) => (string.IsNullOrEmpty(user.Text) ? user : password).Focus();
        LastOpened = dialog;
        await DatabaseUi.ShowAsync(dialog, owner);
        return ok;
    }

    /// <summary>Das zuletzt geöffnete Fenster (Tests).</summary>
    internal static Window? LastOpened { get; private set; }
}
