// SPDX-License-Identifier: MIT
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Plakette.Core.Forms;
using Plakette.Core.Model;
using Plakette.Core.Resources;

namespace Plakette.UI.Forms;

/// <summary>Was die Editoren zur Auswahl anbieten: Variablen, Etiketten, Formulare, Objekte, Datenbanken, Drucker.</summary>
internal sealed record FormEditorContext(IReadOnlyList<string> Variables, IReadOnlyList<(string Display, string Value)> Labels,
    IReadOnlyList<(string Display, string Value)> Forms, IReadOnlyList<(string Display, string Value)> Objects, IReadOnlyList<string> Databases,
    IReadOnlyList<string> Printers)
{
    /// <summary>Der Zusammenhang einer Datei und eines Formulars (null = an einer Variablen eines Etiketts).</summary>
    public static FormEditorContext For(LabelDocument document, FormDefinition? form, IEnumerable<string> printers) => new(
        SolutionOps.VariableNames(document),
        document.Labels.Select(l => (l.Name.Length > 0 ? l.Name + " (" + l.Id + ")" : l.Id, l.Id)).ToList(),
        document.Forms.Select(f => (f.Name.Length > 0 ? f.Name : f.Id, f.Id)).ToList(),
        form is null ? [] : form.AllObjects().Select(o => ((o.Name.Length > 0 ? o.Name : o.Id) + " – " + FormCatalog.ObjectName(o.Type), o.Id)).ToList(),
        (form?.Databases ?? []).Concat(document.Forms.SelectMany(f => f.Databases)).Concat(document.Labels.SelectMany(l => l.Databases))
            .Select(d => d.Name).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
        printers.ToList());
}

/// <summary>
/// Editoren für Einstellungen nach dem Katalog (Formular, Objekt, Aktion): je Art des Werts ein passender Editor (Text,
/// Zahl, Ja/Nein, Auswahl, Variable, Etikett, Formular, Objekt, Datenbank, Drucker, mehrzeilig). Übernommen wird beim
/// Verlassen bzw. Enter (Text) und sofort (Auswahl, Ja/Nein).
/// </summary>
internal sealed class FormPropertyEditor : StackPanel
{
    private readonly Dictionary<string, Control> _editors = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Action> _commits = new(StringComparer.Ordinal);

    public FormPropertyEditor() => Spacing = 6;

    /// <summary>Die Editoren je Name (Tests).</summary>
    internal IReadOnlyDictionary<string, Control> Editors => _editors;

    /// <summary>Ist der Editor schreibgeschützt (gesperrtes Formular)?</summary>
    public bool ReadOnly { get; set; }

    /// <summary>Zeigt Gruppen von Einstellungen.</summary>
    public void Show(IEnumerable<(string Group, IReadOnlyList<FormProperty> Properties)> groups, Func<string, string> get, Action<string, string> set, FormEditorContext context)
    {
        Children.Clear();
        _editors.Clear();
        _commits.Clear();
        foreach (var (group, properties) in groups)
        {
            if (properties.Count == 0) continue;
            var rows = new StackPanel { Spacing = 6 };
            foreach (var property in properties) rows.Children.Add(Row(property, get, set, context));
            Children.Add(Card(group, rows));
        }
    }

    /// <summary>Eine Karte mit Überschrift (Lupe-Stil).</summary>
    public static Border Card(string title, Control content)
    {
        var panel = new StackPanel { Spacing = 6 };
        panel.Children.Add(FormUi.Text(title, "bodyStrong"));
        panel.Children.Add(content);
        var card = new Border { Child = panel, Padding = new Thickness(12, 10), Margin = new Thickness(0, 0, 0, 8) };
        card.Classes.Add("card");
        return card;
    }

    private Control Row(FormProperty property, Func<string, string> get, Action<string, string> set, FormEditorContext context)
    {
        string label = property.DisplayName;
        Control editor = property.Kind switch
        {
            FormValueKind.Boolean => Check(property, get, set),
            FormValueKind.Choice => Choice(property, get, set),
            FormValueKind.Variable => Editable(property, get, set, context.Variables.Select(v => (v, v)).ToList()),
            FormValueKind.Label => Editable(property, get, set, context.Labels),
            FormValueKind.Form => Editable(property, get, set, context.Forms),
            FormValueKind.Object => Editable(property, get, set, context.Objects),
            FormValueKind.Database => Editable(property, get, set, context.Databases.Select(d => (d, d)).ToList()),
            FormValueKind.Printer => Editable(property, get, set, context.Printers.Select(p => (p, p)).ToList()),
            FormValueKind.Lines => Box(property, get, set, multiline: true),
            _ => Box(property, get, set, multiline: property.Key is "script" or "xslt" or "commands" or "sql" or "content" or "text" && property.Kind is FormValueKind.Text or FormValueKind.Template),
        };
        AutomationProperties.SetName(editor, label);
        editor.IsEnabled = !ReadOnly;
        _editors[property.Key] = editor;
        if (editor is CheckBox) return editor;
        var row = new StackPanel { Spacing = 2 };
        row.Children.Add(FormUi.Text(label + (property.Required ? " *" : ""), "caption"));
        row.Children.Add(editor);
        return row;
    }

    private static CheckBox Check(FormProperty property, Func<string, string> get, Action<string, string> set)
    {
        var box = new CheckBox { Content = property.DisplayName, IsChecked = FormAccess.IsTrue(get(property.Key)) };
        box.IsCheckedChanged += (_, _) => set(property.Key, FormAccess.Text(box.IsChecked == true));
        return box;
    }

    private static ComboBox Choice(FormProperty property, Func<string, string> get, Action<string, string> set)
    {
        var choices = FormUi.Choices(property);
        var combo = new ComboBox { ItemsSource = choices.Select(c => c.Label).ToList(), HorizontalAlignment = HorizontalAlignment.Stretch };
        combo.SelectedIndex = choices.FindIndex(c => c.Value == get(property.Key));
        combo.SelectionChanged += (_, _) =>
        {
            if (combo.SelectedIndex >= 0) set(property.Key, choices[combo.SelectedIndex].Value);
        };
        return combo;
    }

    /// <summary>Auswahl mit freier Eingabe (auch Platzhalter wie <c>{Etikett}</c>): Anzeige → Wert.</summary>
    private AutoCompleteBox Editable(FormProperty property, Func<string, string> get, Action<string, string> set, IReadOnlyList<(string Display, string Value)> items)
    {
        var box = new AutoCompleteBox
        {
            ItemsSource = items.Select(i => i.Value).Distinct().ToList(),
            Text = get(property.Key),
            FilterMode = AutoCompleteFilterMode.ContainsOrdinal,
            MinimumPrefixLength = 0,
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        ToolTip.SetTip(box, string.Join("\n", items.Take(20).Select(i => i.Display == i.Value ? i.Value : i.Value + " = " + i.Display)));
        void Commit()
        {
            string value = box.Text ?? "";
            if (value != get(property.Key)) set(property.Key, value);
        }
        box.LostFocus += (_, _) => Commit();
        box.DropDownClosed += (_, _) => Commit();
        _commits[property.Key] = Commit;
        box.KeyDown += (_, e) => { if (e.Key == Key.Enter) Commit(); };
        return box;
    }

    private TextBox Box(FormProperty property, Func<string, string> get, Action<string, string> set, bool multiline)
    {
        var box = new TextBox
        {
            Text = get(property.Key),
            AcceptsReturn = multiline,
            TextWrapping = multiline ? Avalonia.Media.TextWrapping.Wrap : Avalonia.Media.TextWrapping.NoWrap,
            MinHeight = multiline ? 64 : 0,
        };
        if (property.Kind == FormValueKind.Secret) ToolTip.SetTip(box, FormStrings.Form_Ui_SecretHint);
        else if (property.Kind is FormValueKind.Template or FormValueKind.File) ToolTip.SetTip(box, string.Format(System.Globalization.CultureInfo.CurrentCulture, FormStrings.Form_Ui_TemplateHint, "{Charge}", "{{", "}}"));
        else if (property.Kind == FormValueKind.Formula) ToolTip.SetTip(box, FormStrings.Form_Ui_FormulaHint);
        void Commit()
        {
            string value = box.Text ?? "";
            if (value != get(property.Key)) set(property.Key, value);
        }
        box.LostFocus += (_, _) => Commit();
        box.KeyDown += (_, e) => { if (e.Key == Key.Enter && !multiline) Commit(); };
        _commits[property.Key] = Commit;
        return box;
    }

    /// <summary>Übernimmt den Text eines Editors (Tests; wie Verlassen des Felds).</summary>
    internal void Commit(string key, string value)
    {
        switch (_editors[key])
        {
            case TextBox box:
                box.Text = value;
                _commits[key]();
                break;
            case AutoCompleteBox auto:
                auto.Text = value;
                _commits[key]();
                break;
            case CheckBox check:
                check.IsChecked = FormAccess.IsTrue(value);
                break;
            case ComboBox combo when combo.ItemsSource is IList<string> labels:
                combo.SelectedIndex = labels.IndexOf(FormCatalog.ChoiceName(value));
                break;
        }
    }
}
