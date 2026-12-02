// SPDX-License-Identifier: MIT
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Plakette.Core.Resources;
using Plakette.Core.Settings;

namespace Plakette.UI.Designer;

/// <summary>Ein Eingabefeld der Eigenschaften; liest seinen Wert bei <see cref="Refresh"/> neu aus dem Etikett.</summary>
internal interface IPropertyField
{
    /// <summary>Das Steuerelement (mit Beschriftung und Fehlerzeile).</summary>
    Control View { get; }

    /// <summary>Wert neu anzeigen – außer im Feld, in dem gerade getippt wird.</summary>
    void Refresh();
}

/// <summary>Was alle Felder brauchen: den Arbeitsstand und den Wunsch, die Karten neu aufzubauen.</summary>
internal sealed class FieldContext(DesignerSession session, Action requestRebuild)
{
    /// <summary>Der Arbeitsstand.</summary>
    public DesignerSession Session { get; } = session;

    /// <summary>Karten neu aufbauen (z. B. andere Schriftart → andere Felder).</summary>
    public Action RequestRebuild { get; } = requestRebuild;

    /// <summary>Anzeigeeinheit.</summary>
    public MeasureUnit Unit => Session.Unit;

    /// <summary>Kultur für Zahlen.</summary>
    public static CultureInfo Culture => CultureInfo.CurrentCulture;
}

/// <summary>Bausteine der Eigenschaftskarten: Beschriftung über dem Feld, Fehlerzeile darunter.</summary>
internal static class FieldLayout
{
    /// <summary>Beschriftung, Feld und Fehlerzeile untereinander.</summary>
    public static StackPanel Labeled(string label, Control editor, TextBlock? error, bool showLabel = true)
    {
        var panel = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
        var caption = new TextBlock { Text = label, Margin = new Thickness(0, 0, 0, 4), IsVisible = showLabel };
        caption.Classes.Add("caption");
        panel.Children.Add(caption);
        panel.Children.Add(editor);
        if (error is not null) panel.Children.Add(error);
        Avalonia.Automation.AutomationProperties.SetName(editor, label);
        return panel;
    }

    /// <summary>Rote Fehlerzeile (verborgen, bis es einen Fehler gibt).</summary>
    public static TextBlock ErrorLine()
    {
        var error = new TextBlock { IsVisible = false, Margin = new Thickness(0, 4, 0, 0), FontSize = 12, TextWrapping = TextWrapping.Wrap };
        error.SetResource(TextBlock.ForegroundProperty, "SystemFillColorCriticalBrush");
        return error;
    }

    /// <summary>Zwei Felder nebeneinander (z. B. X und Y).</summary>
    public static Grid Pair(Control left, Control right)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,12,*") };
        // Bricht eine Beschriftung um, stehen die Felder trotzdem auf einer Höhe
        left.VerticalAlignment = VerticalAlignment.Bottom;
        right.VerticalAlignment = VerticalAlignment.Bottom;
        grid.Children.Add(left);
        Grid.SetColumn(right, 2);
        grid.Children.Add(right);
        return grid;
    }

    /// <summary>Eine Karte mit Überschrift.</summary>
    public static Border Card(string title, IEnumerable<Control> rows)
    {
        var stack = new StackPanel();
        var header = new TextBlock { Text = title, Margin = new Thickness(0, 0, 0, 10) };
        header.Classes.Add("bodyStrong");
        stack.Children.Add(header);
        foreach (var row in rows) stack.Children.Add(row);
        var card = new Border { Child = stack, Margin = new Thickness(0, 0, 0, 8), Padding = new Thickness(14, 12, 14, 4) };
        card.Classes.Add("card");
        return card;
    }

    /// <summary>Grauer Hinweistext.</summary>
    public static TextBlock Caption(string text)
    {
        var block = new TextBlock { Text = text, Margin = new Thickness(0, 0, 0, 10) };
        block.Classes.Add("caption");
        return block;
    }
}

/// <summary>
/// Gemeinsames für Felder mit Textfeld: Übernehmen mit Eingabe oder beim Verlassen, Esc stellt den Wert wieder her (bei
/// Feldern, die jede Eingabe sofort übernehmen, den Wert beim Betreten des Felds).
/// </summary>
internal abstract class TextBoxField : IPropertyField
{
    // Textfeld → Eingabefeld: Tastenkürzel des Hauptfensters (Strg+S …) übernehmen die laufende Eingabe vorher
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<TextBox, TextBoxField> Fields = new();

    protected readonly FieldContext Context;
    protected readonly TextBox Box;
    protected readonly TextBlock Error = FieldLayout.ErrorLine();
    protected bool Refreshing;

    protected TextBoxField(FieldContext context, string label, string? suffix, string? placeholder, bool showLabel = true)
    {
        Context = context;
        Box = new TextBox { PlaceholderText = placeholder, MinWidth = 0, HorizontalAlignment = HorizontalAlignment.Stretch };
        if (suffix is not null)
        {
            var unit = new TextBlock { Text = suffix, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center, FontSize = 12 };
            unit.SetResource(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
            Box.InnerRightContent = unit;
        }
        Box.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && !Box.AcceptsReturn)
            {
                Commit();
                e.Handled = true;
            }
            else if (e.Key == Key.Escape)
            {
                Revert();
                e.Handled = true;
            }
        };
        Box.LostFocus += (_, _) => OnLeave();
        View = FieldLayout.Labeled(label, Box, Error, showLabel);
        Fields.AddOrUpdate(Box, this);
    }

    /// <summary>Das Eingabefeld zu einem Textfeld der Eigenschaften, sonst null.</summary>
    public static TextBoxField? For(TextBox box) => Fields.TryGetValue(box, out var field) ? field : null;

    /// <inheritdoc/>
    public Control View { get; }

    /// <summary>Das Textfeld (Tests).</summary>
    public TextBox TextBox => Box;

    /// <summary>Der angezeigte Fehler, sonst null (Tests).</summary>
    public string? ErrorText => Error.IsVisible ? Error.Text : null;

    /// <inheritdoc/>
    public void Refresh()
    {
        if (Box.IsFocused) return;
        ShowValue();
    }

    /// <summary>Wert aus dem Etikett anzeigen, Fehler löschen.</summary>
    protected void ShowValue()
    {
        Refreshing = true;
        try { Box.Text = Display(); }
        finally { Refreshing = false; }
        ShowError(null);
    }

    protected void ShowError(string? message)
    {
        Error.Text = message;
        Error.IsVisible = message is not null;
        if (message is null) Box.ClearValue(TextBox.BorderBrushProperty);
        else Box.SetResource(TextBox.BorderBrushProperty, "SystemFillColorCriticalBrush");
    }

    /// <summary>Esc: die laufende Eingabe verwerfen und den Wert aus dem Etikett zeigen.</summary>
    protected virtual void Revert() => ShowValue();

    /// <summary>Feld verlassen: übernehmen; bei einem Fehler den gültigen Wert wieder zeigen.</summary>
    protected virtual void OnLeave()
    {
        if (!Commit()) ShowValue();
        Context.Session.EndMerge();
    }

    /// <summary>Text des Werts im Etikett.</summary>
    protected abstract string Display();

    /// <summary>Eingabe übernehmen; false bei ungültiger Eingabe (Fehler wird angezeigt, nichts geändert).</summary>
    public abstract bool Commit();
}

/// <summary>Freier Text; mit <c>live</c> wird jede Eingabe sofort übernommen (eine Eingabe = ein Rückgängig-Schritt).</summary>
internal sealed class TextField : TextBoxField
{
    private readonly Func<string> _get;
    private readonly Func<string, string?> _set;
    private readonly bool _live;
    private readonly bool _multiline;
    private readonly string _mergeKey;
    // Wert beim Betreten des Felds (nur bei sofortiger Übernahme): Esc stellt ihn wieder her
    private string? _original;

    /// <summary>
    /// <paramref name="set"/> übernimmt den Text und liefert null oder eine Fehlermeldung (dann bleibt das Etikett
    /// unverändert).
    /// </summary>
    public TextField(FieldContext context, string label, string mergeKey, Func<string> get, Func<string, string?> set,
        bool live = true, bool multiline = false, string? placeholder = null, bool showLabel = true)
        : base(context, label, null, placeholder, showLabel)
    {
        _get = get;
        _set = set;
        _live = live;
        _multiline = multiline;
        _mergeKey = mergeKey;
        if (multiline)
        {
            // Zeilenumbruch im Inhalt ist „\n“ (Spezifikation §4.3), auf jedem System gleich
            Box.NewLine = "\n";
            Box.AcceptsReturn = true;
            Box.TextWrapping = TextWrapping.Wrap;
            Box.MinHeight = 64;
            Box.MaxHeight = 160;
        }
        // Jede Änderung des Texts sofort übernehmen (auch eingefügter Text); PropertyChanged kommt sofort, nicht verzögert
        Box.PropertyChanged += (_, e) =>
        {
            if (e.Property == TextBox.TextProperty && !Refreshing && _live) Commit();
        };
        Box.GotFocus += (_, _) =>
        {
            if (_live) _original ??= _get();
        };
        ShowValue();
    }

    /// <inheritdoc/>
    protected override string Display() => _get();

    /// <inheritdoc/>
    public override bool Commit()
    {
        var text = Box.Text ?? "";
        // Eingefügter Text kann „\r\n“ oder „\r“ enthalten
        if (_multiline) text = text.ReplaceLineEndings("\n");
        if (text == _get())
        {
            ShowError(null);
            return true;
        }
        string? error = null;
        Context.Session.Edit(_ => error = _set(text), _live ? _mergeKey : null);
        ShowError(error);
        return error is null;
    }

    /// <inheritdoc/>
    protected override void OnLeave()
    {
        _original = null;
        if (!_live) base.OnLeave();
        else
        {
            Commit();
            Context.Session.EndMerge();
        }
    }

    /// <inheritdoc/>
    protected override void Revert()
    {
        // Sofort übernommene Eingaben zurücknehmen: im selben Schritt, der dann ganz wegfällt (Session.Edit)
        if (_live && _original is { } original && original != _get())
        {
            string? error = null;
            Context.Session.Edit(_ => error = _set(original), _mergeKey);
            if (error is not null)
            {
                ShowError(error);
                return;
            }
        }
        ShowValue();
    }

    /// <summary>Text an der Schreibmarke einfügen (Platzhalter) und übernehmen.</summary>
    public void InsertAtCaret(string insert)
    {
        var text = Box.Text ?? "";
        // Ist das Feld nicht im Fokus, beginnt die Eingabe hier (Esc nimmt den Platzhalter mit zurück)
        if (_live && !Box.IsFocused) _original ??= _get();
        int start = Math.Min(Box.SelectionStart, Box.SelectionEnd), end = Math.Max(Box.SelectionStart, Box.SelectionEnd);
        if (start == end) start = end = Box.CaretIndex;
        start = Math.Clamp(start, 0, text.Length);
        end = Math.Clamp(end, start, text.Length);
        Box.Text = text[..start] + insert + text[end..];
        Box.CaretIndex = start + insert.Length;
        if (!_live) Commit();
        Box.Focus();
    }
}

/// <summary>Art einer Zahl im Eingabefeld.</summary>
internal enum NumberKind
{
    /// <summary>Länge: Modell in mm, Anzeige und Eingabe in der eingestellten Einheit.</summary>
    Length,
    /// <summary>Zahl ohne Einheit (z. B. Verhältnis).</summary>
    Decimal,
}

/// <summary>Zahl mit Bereichsprüfung; ungültige Eingaben werden mit Meldung abgelehnt. Optional: leer = kein Wert.</summary>
internal sealed class NumberField : TextBoxField
{
    private readonly NumberKind _kind;
    private readonly double _min, _max;
    private readonly Func<double?> _get;
    private readonly Action<double?> _set;
    private readonly bool _optional, _rebuild;

    public NumberField(FieldContext context, string label, NumberKind kind, double min, double max, Func<double?> get, Action<double?> set,
        bool optional = false, string? placeholder = null, string? suffix = null, bool rebuild = false)
        : base(context, label, kind == NumberKind.Length ? DesignerUnits.Symbol(context.Unit) : suffix, placeholder)
    {
        (_kind, _min, _max, _get, _set, _optional, _rebuild) = (kind, min, max, get, set, optional, rebuild);
        ShowValue();
    }

    private string Format(double value) => _kind == NumberKind.Length
        ? DesignerUnits.Format(value, Context.Unit, FieldContext.Culture)
        : DesignerUnits.FormatNumber(value, FieldContext.Culture);

    /// <inheritdoc/>
    protected override string Display() => _get() is { } value ? Format(value) : "";

    /// <inheritdoc/>
    public override bool Commit()
    {
        var text = (Box.Text ?? "").Trim();
        if (text == Display())
        {
            ShowError(null);
            return true;
        }
        double? value = null;
        if (text.Length == 0)
        {
            if (!_optional)
            {
                ShowError(DesignerStrings.Designer_Error_Number);
                return false;
            }
        }
        else
        {
            bool ok = _kind == NumberKind.Length
                ? DesignerUnits.TryParseLength(text, Context.Unit, FieldContext.Culture, out var mm)
                : DesignerUnits.TryParseNumber(text, FieldContext.Culture, out mm);
            if (!ok)
            {
                ShowError(DesignerStrings.Designer_Error_Number);
                return false;
            }
            // Die Grenzen werden gerundet angezeigt: Wer genau die angezeigte Grenze eingibt, bekommt die echte
            double tolerance = _kind == NumberKind.Length ? DesignerUnits.RangeTolerance(Context.Unit) : DesignerUnits.NumberTolerance;
            if (mm < _min - tolerance || mm > _max + tolerance)
            {
                ShowError(_kind == NumberKind.Length
                    ? string.Format(FieldContext.Culture, DesignerStrings.Designer_Error_RangeUnit, Format(_min), Format(_max), DesignerUnits.Symbol(Context.Unit))
                    : string.Format(FieldContext.Culture, DesignerStrings.Designer_Error_Range, Format(_min), Format(_max)));
                return false;
            }
            value = DesignerGeometry.Clean(Math.Clamp(mm, _min, _max));
        }
        Context.Session.Edit(_ => _set(value));
        ShowValue();
        if (_rebuild) Context.RequestRebuild();
        return true;
    }
}

/// <summary>Ganze Zahl mit Bereichsprüfung (Zähler, Modulbreite …); optional: leer = kein Wert.</summary>
internal sealed class IntegerField : TextBoxField
{
    private readonly long _min, _max;
    private readonly Func<long?> _get;
    private readonly Func<long?, string?> _set;
    private readonly bool _optional;

    /// <summary><paramref name="set"/> liefert null oder eine Fehlermeldung (dann bleibt das Etikett unverändert).</summary>
    public IntegerField(FieldContext context, string label, long min, long max, Func<long?> get, Func<long?, string?> set,
        bool optional = false, string? placeholder = null, string? suffix = null)
        : base(context, label, suffix, placeholder)
    {
        (_min, _max, _get, _set, _optional) = (min, max, get, set, optional);
        ShowValue();
    }

    /// <inheritdoc/>
    protected override string Display() => _get() is { } value ? value.ToString(FieldContext.Culture) : "";

    /// <inheritdoc/>
    public override bool Commit()
    {
        var text = (Box.Text ?? "").Trim();
        if (text == Display())
        {
            ShowError(null);
            return true;
        }
        long? value = null;
        if (text.Length == 0)
        {
            if (!_optional)
            {
                ShowError(DesignerStrings.Designer_Error_Integer);
                return false;
            }
        }
        else
        {
            if (!DesignerUnits.TryParseInteger(text, FieldContext.Culture, out var parsed))
            {
                ShowError(DesignerStrings.Designer_Error_Integer);
                return false;
            }
            if (parsed < _min || parsed > _max)
            {
                ShowError(string.Format(FieldContext.Culture, DesignerStrings.Designer_Error_Range,
                    _min.ToString(FieldContext.Culture), _max.ToString(FieldContext.Culture)));
                return false;
            }
            value = parsed;
        }
        string? error = null;
        Context.Session.Edit(_ => error = _set(value));
        if (error is not null)
        {
            ShowError(error);
            return false;
        }
        ShowValue();
        return true;
    }
}

/// <summary>Auswahl aus festen Werten (Klappliste).</summary>
internal sealed class ChoiceField<T> : IPropertyField
{
    private readonly FieldContext _context;
    private readonly ComboBox _box;
    private readonly IReadOnlyList<(string Label, T Value)> _choices;
    private readonly Func<T> _get;
    private bool _refreshing;

    public ChoiceField(FieldContext context, string label, IReadOnlyList<(string Label, T Value)> choices, Func<T> get, Action<T> set, bool rebuild = false)
    {
        _context = context;
        _choices = choices;
        _get = get;
        _box = new ComboBox
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            // Schmale Karte, lange Übersetzung: die Auswahl mit Auslassungspunkten kürzen (voller Text im Tooltip und in der Liste)
            SelectionBoxItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<object?>(
                (value, _) => new TextBlock { Text = value?.ToString(), TextTrimming = TextTrimming.CharacterEllipsis }),
        };
        foreach (var (text, _) in choices) _box.Items.Add(new ComboBoxItem { Content = text });
        _box.SelectionChanged += (_, _) => ToolTip.SetTip(_box, _box.SelectedIndex >= 0 ? _choices[_box.SelectedIndex].Label : null);
        _box.SelectionChanged += (_, _) =>
        {
            if (_refreshing || _box.SelectedIndex < 0) return;
            var value = _choices[_box.SelectedIndex].Value;
            if (EqualityComparer<T>.Default.Equals(value, _get())) return;
            _context.Session.Edit(_ => set(value));
            if (rebuild) _context.RequestRebuild();
        };
        View = FieldLayout.Labeled(label, _box, null);
        Refresh();
    }

    /// <inheritdoc/>
    public Control View { get; }

    /// <summary>Die Klappliste (Tests).</summary>
    public ComboBox ComboBox => _box;

    /// <inheritdoc/>
    public void Refresh()
    {
        _refreshing = true;
        try
        {
            var current = _get();
            int index = -1;
            for (int i = 0; i < _choices.Count; i++)
                if (EqualityComparer<T>.Default.Equals(_choices[i].Value, current)) index = i;
            _box.SelectedIndex = index;
        }
        finally { _refreshing = false; }
    }
}

/// <summary>Ja/Nein als Kontrollkästchen.</summary>
internal sealed class CheckField : IPropertyField
{
    private readonly CheckBox _box;
    private readonly Func<bool> _get;
    private bool _refreshing;

    public CheckField(FieldContext context, string label, Func<bool> get, Action<bool> set, bool rebuild = false)
    {
        _get = get;
        _box = new CheckBox { Content = new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap }, Margin = new Thickness(0, 0, 0, 6) };
        Avalonia.Automation.AutomationProperties.SetName(_box, label);
        _box.IsCheckedChanged += (_, _) =>
        {
            if (_refreshing) return;
            bool value = _box.IsChecked == true;
            if (value == _get()) return;
            context.Session.Edit(_ => set(value));
            if (rebuild) context.RequestRebuild();
        };
        View = _box;
        Refresh();
    }

    /// <inheritdoc/>
    public Control View { get; }

    /// <summary>Das Kontrollkästchen (Tests).</summary>
    public CheckBox CheckBox => _box;

    /// <inheritdoc/>
    public void Refresh()
    {
        _refreshing = true;
        try { _box.IsChecked = _get(); }
        finally { _refreshing = false; }
    }
}

/// <summary>Nur Anzeige (z. B. gemessene Größe, Wert in der Vorschau), bei jeder Änderung neu berechnet.</summary>
internal sealed class InfoField : IPropertyField
{
    private readonly TextBlock _text;
    private readonly Func<string?> _get;

    public InfoField(Func<string?> get, bool error = false)
    {
        _get = get;
        _text = new TextBlock { Margin = new Thickness(0, 0, 0, 10), TextWrapping = TextWrapping.Wrap };
        if (error)
        {
            _text.FontSize = 13;
            _text.SetResource(TextBlock.ForegroundProperty, "SystemFillColorCriticalBrush");
        }
        else _text.Classes.Add("caption");
        View = _text;
        Refresh();
    }

    /// <inheritdoc/>
    public Control View { get; }

    /// <summary>Der angezeigte Text (Tests).</summary>
    public string? Text => _text.IsVisible ? _text.Text : null;

    /// <inheritdoc/>
    public void Refresh()
    {
        var text = _get();
        _text.Text = text;
        _text.IsVisible = !string.IsNullOrEmpty(text);
    }
}
