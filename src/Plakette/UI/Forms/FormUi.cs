// SPDX-License-Identifier: MIT
using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Plakette.Core.Forms;
using Plakette.Core.Model;
using Plakette.Core.Resources;
using Plakette.UI.Databases;

namespace Plakette.UI.Forms;

/// <summary>Bausteine der Formular-Oberfläche (Lupe-Stil): Texte, Knöpfe, Farben, Schriften, Meldungen, Eingaben.</summary>
internal static class FormUi
{
    /// <summary>Symbol „Formulare“ (Navigation).</summary>
    public const string FormGlyph = "";

    /// <summary>Text mit Stilklasse.</summary>
    public static TextBlock Text(string text, string style = "body", bool wrap = true) => DatabaseUi.Text(text, style, wrap);

    /// <summary>Knopf nur mit Symbol.</summary>
    public static Button Tool(string glyph, string name) => DatabaseUi.Tool(glyph, name);

    /// <summary>Knopf mit Text (und Symbol).</summary>
    public static Button Button(string text, string? glyph = null, bool accent = false, string? tip = null) => DatabaseUi.Button(text, glyph, accent, tip);

    private static string Format(string pattern, params object?[] args) => string.Format(CultureInfo.CurrentCulture, pattern, args);

    /// <summary>Farbe aus <c>#RRGGBB</c>/<c>#AARRGGBB</c>; null bei leer oder ungültig.</summary>
    public static IBrush? Brush(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || !LabelColor.TryParse(value, out _)) return null;
        return Color.TryParse(value.Trim(), out var color) ? new SolidColorBrush(color) : null;
    }

    /// <summary>Punkt (Schriftgröße im Formular) in geräteunabhängige Pixel.</summary>
    public static double Points(double pt) => Math.Clamp(pt, 4, 200) * 96.0 / 72.0;

    /// <summary>Text eines Auswahlwerts (aus dem Katalog) als Liste für ein Kombinationsfeld.</summary>
    public static List<(string Label, string Value)> Choices(FormProperty property) =>
        (property.Choices ?? []).Select(c => (FormCatalog.ChoiceName(c), c)).ToList();

    // ================= Meldungen =================

    /// <summary>
    /// Meldung mit Titel, Text, Schaltflächen und Symbol (Aktion „Meldung“, FO-236/237). Antwort: <c>ok</c>, <c>cancel</c>,
    /// <c>yes</c>, <c>no</c>, <c>abort</c>, <c>retry</c>, <c>ignore</c>; Esc und Schließen = die letzte (abbrechende) Wahl.
    /// </summary>
    public static async Task<string> MessageAsync(Visual owner, string title, string text, string buttons, string icon)
    {
        string[] answers = buttons switch
        {
            "okCancel" => ["ok", "cancel"],
            "abortRetryIgnore" => ["abort", "retry", "ignore"],
            "yesNoCancel" => ["yes", "no", "cancel"],
            "yesNo" => ["yes", "no"],
            "retryCancel" => ["retry", "cancel"],
            _ => ["ok"],
        };
        var dialog = DatabaseUi.NewWindow(title.Length > 0 ? title : FormStrings.Form_Ui_MessageTitle, 460, 200);
        dialog.SizeToContent = SizeToContent.Height;
        dialog.CanResize = false;
        string result = answers[^1];
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8, Margin = new Thickness(0, 20, 0, 0) };
        Button? first = null;
        foreach (var answer in answers)
        {
            var button = new Button { Content = FormStrings.ResourceManager.GetString("Form_Ui_Answer_" + answer, FormStrings.Culture) ?? answer, MinWidth = 96 };
            AutomationProperties.SetName(button, (string)button.Content!);
            if (first is null) { first = button; button.Classes.Add("accent"); button.IsDefault = true; }
            button.Click += (_, _) => { result = answer; dialog.Close(); };
            row.Children.Add(button);
        }
        string glyph = icon switch { "error" => "", "warning" => "", "question" => "", "information" => "", _ => "" };
        var body = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
        if (glyph.Length > 0)
        {
            var symbol = new TextBlock { Text = glyph, FontSize = 22, Margin = new Thickness(0, 2, 16, 0), VerticalAlignment = VerticalAlignment.Top };
            symbol.Classes.Add("icon");
            symbol.SetResource(TextBlock.ForegroundProperty, icon is "error" ? "SystemFillColorCriticalBrush" : icon is "warning" ? "SystemFillColorCautionBrush" : "AccentTextFillColorPrimaryBrush");
            body.Children.Add(symbol);
        }
        var message = Text(text);
        message.Name = "MessageText";
        Grid.SetColumn(message, 1);
        body.Children.Add(message);
        var root = new StackPanel { Margin = new Thickness(24, 20, 24, 20) };
        root.Children.Add(body);
        root.Children.Add(row);
        dialog.Content = root;
        dialog.Opened += (_, _) => first?.Focus();
        await DatabaseUi.ShowAsync(dialog, owner);
        return result;
    }

    /// <summary>Fragt nach einem Text (Kennwort mit <paramref name="password"/>); null bei Abbruch.</summary>
    public static async Task<string?> AskTextAsync(Visual owner, string title, string label, string value = "", bool password = false)
    {
        var dialog = DatabaseUi.NewWindow(title, 420, 180);
        dialog.SizeToContent = SizeToContent.Height;
        var box = new TextBox { Text = value, PasswordChar = password ? '•' : default, Margin = new Thickness(0, 6, 0, 0) };
        AutomationProperties.SetName(box, label);
        string? result = null;
        var ok = Button(FormStrings.Form_Ui_Answer_ok, accent: true);
        ok.IsDefault = true;
        ok.Click += (_, _) => { result = box.Text ?? ""; dialog.Close(); };
        var cancel = Button(FormStrings.Form_Ui_Answer_cancel);
        cancel.IsCancel = true;
        cancel.Click += (_, _) => dialog.Close();
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8, Margin = new Thickness(0, 16, 0, 0) };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        var root = new StackPanel { Margin = new Thickness(20) };
        root.Children.Add(Text(label));
        root.Children.Add(box);
        root.Children.Add(buttons);
        dialog.Content = root;
        dialog.Opened += (_, _) => box.Focus();
        await DatabaseUi.ShowAsync(dialog, owner);
        return result;
    }

    /// <summary>Rückfrage der Richtlinie für eine Aktion mit Wirkung nach außen (Ja = einmal erlauben).</summary>
    public static Task<bool> ConfirmRiskAsync(Visual owner, FormRisk risk, string text) =>
        Dialogs.ConfirmAsync(owner, FormStrings.Form_Ui_ConfirmTitle, Format(FormStrings.Form_Ui_ConfirmText, FormSession.RiskName(risk), text), warning: true);

    /// <summary>Kurzer Inhalt einer Aktion für den Baum (Inhaltsansicht, UI-935): die wichtigsten gesetzten Parameter.</summary>
    public static string Summary(FormAction action)
    {
        var descriptor = FormCatalog.Action(action.Type);
        string name = action.Name.Length > 0 ? action.Name : descriptor?.DisplayName ?? action.Type;
        var parts = (action.Parameters ?? []).Take(3).Select(p => (FormCatalog.PropertyName(p.Key), p.Value.Replace('\n', ' ')))
            .Select(p => p.Item1 + ": " + (p.Item2.Length > 30 ? p.Item2[..30] + "…" : p.Item2)).ToList();
        string text = parts.Count == 0 ? name : name + " – " + string.Join(", ", parts);
        if (!action.Enabled) text = Format(FormStrings.Form_Ui_ActionDisabled, text);
        if (action.Condition is { } condition) text += " ⟨" + condition + "⟩";
        return text;
    }
}
