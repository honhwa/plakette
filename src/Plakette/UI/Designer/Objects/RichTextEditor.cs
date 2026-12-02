// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using TextBlock = Avalonia.Controls.TextBlock;
using Plakette.Core.Data;
using Plakette.Core.Model;
using Plakette.Core.Rendering;
using Plakette.Core.Resources;
using Plakette.UI.Rendering;

namespace Plakette.UI.Designer;

/// <summary>
/// Eigener Editor für formatierten Text (Kapitel 14 UI-538, UI-917): oben die Formatierung der Auswahl (fett, kursiv,
/// unterstrichen, durchgestrichen, Schrift, Größe in pt, Farbe) und des Absatzes (Ausrichtung, Zeilenabstand), darunter
/// Suchen und Ersetzen, in der Mitte der Text und unten die Vorschau aus demselben Renderer wie der Druck. RTF aus der
/// Zwischenablage ersetzt den Inhalt. „Übernehmen“ schreibt die Absätze in einem Schritt ins Objekt.
/// </summary>
internal sealed class RichTextEditor : Window
{
    private readonly RichTextItem _item;
    private readonly ResolvedLabel _data;
    private readonly int _dpi;
    private readonly RichTextModel _model;
    private readonly TextBox _text = new() { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, NewLine = "\n", MinHeight = 120 };
    private readonly ToggleButton _bold, _italic, _underline, _strikeout;
    private readonly TextBox _family = new() { Width = 140, PlaceholderText = "Inter" };
    private readonly TextBox _size = new() { Width = 64 };
    private readonly TextBox _color = new() { Width = 96, PlaceholderText = "#000000" };
    private readonly ComboBox _align = new() { Width = 130 };
    private readonly TextBox _spacing = new() { Width = 64 };
    private readonly TextBox _find = new() { Width = 160 };
    private readonly TextBox _replace = new() { Width = 160 };
    private readonly CheckBox _matchCase = new();
    private readonly TextBlock _status = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
    private readonly Image _preview = new() { Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, HorizontalAlignment = HorizontalAlignment.Left };
    private bool _syncing;
    private int _lastStart, _lastEnd;

    /// <summary>Ergebnis: die Absätze nach „Übernehmen“, sonst null.</summary>
    public List<RichTextParagraph>? Result { get; private set; }

    /// <summary>Das bearbeitete Modell (Tests).</summary>
    internal RichTextModel Model => _model;

    /// <summary>Das Textfeld (Tests).</summary>
    internal TextBox TextBox => _text;

    public RichTextEditor(RichTextItem item, ResolvedLabel data, int dpi)
    {
        _item = item;
        _data = data;
        _dpi = dpi;
        _model = RichTextModel.From(item.Paragraphs ?? []);
        Title = ObjectStrings.Object_Editor_Title;
        Width = 820;
        Height = 620;
        MinWidth = 520;
        MinHeight = 400;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        this.SetResource(TemplatedControl.BackgroundProperty, "ApplicationBackgroundBrush");
        this.SetResource(TemplatedControl.FontFamilyProperty, "UiFont");
        this.SetResource(TemplatedControl.ForegroundProperty, "TextFillColorPrimaryBrush");

        _bold = Toggle(ObjectStrings.Object_Editor_BoldShort, ObjectStrings.Object_Editor_Bold, b => b.FontWeight = FontWeight.Bold, (f, v) => f with { Bold = v });
        _italic = Toggle(ObjectStrings.Object_Editor_ItalicShort, ObjectStrings.Object_Editor_Italic, b => b.FontStyle = FontStyle.Italic, (f, v) => f with { Italic = v });
        _underline = Toggle(ObjectStrings.Object_Editor_UnderlineShort, ObjectStrings.Object_Editor_Underline, b => b.TextDecorations = TextDecorations.Underline, (f, v) => f with { Underline = v });
        _strikeout = Toggle(ObjectStrings.Object_Editor_StrikeoutShort, ObjectStrings.Object_Editor_Strikeout, b => b.TextDecorations = TextDecorations.Strikethrough, (f, v) => f with { Strikeout = v });

        foreach (var (label, _) in Alignments) _align.Items.Add(new ComboBoxItem { Content = label });
        SetName(_family, ObjectStrings.Object_Editor_Font);
        SetName(_size, ObjectStrings.Object_Editor_Size);
        SetName(_color, ObjectStrings.Object_Editor_Color);
        SetName(_align, ObjectStrings.Object_Editor_Alignment);
        SetName(_spacing, ObjectStrings.Object_Editor_LineSpacing);
        SetName(_find, ObjectStrings.Object_Editor_Find);
        SetName(_replace, ObjectStrings.Object_Editor_Replace);
        SetName(_text, ObjectStrings.Object_Editor_Text);
        _matchCase.Content = ObjectStrings.Object_Editor_MatchCase;

        var toolbar = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
        foreach (var control in new Control[]
        {
            _bold, _italic, _underline, _strikeout, Gap(),
            Caption(ObjectStrings.Object_Editor_Font), _family, Caption(ObjectStrings.Object_Editor_SizeUnit), _size,
            Caption(ObjectStrings.Object_Editor_Color), _color, Gap(),
            Caption(ObjectStrings.Object_Editor_Alignment), _align, Caption(ObjectStrings.Object_Editor_LineSpacingUnit), _spacing, Gap(),
            Command(ObjectStrings.Object_Editor_PasteRtf, () => _ = PasteRtfAsync()),
        })
        {
            control.Margin = new Thickness(0, 0, 6, 6);
            control.VerticalAlignment = VerticalAlignment.Center;
            toolbar.Children.Add(control);
        }

        var search = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
        foreach (var control in new Control[]
        {
            Caption(ObjectStrings.Object_Editor_Find), _find, Caption(ObjectStrings.Object_Editor_Replace), _replace, _matchCase,
            Command(ObjectStrings.Object_Editor_FindNext, () => FindNext()),
            Command(ObjectStrings.Object_Editor_ReplaceOne, () => ReplaceOne()),
            Command(ObjectStrings.Object_Editor_ReplaceAll, () => ReplaceAll()),
            _status,
        })
        {
            control.Margin = new Thickness(0, 0, 6, 6);
            control.VerticalAlignment = VerticalAlignment.Center;
            search.Children.Add(control);
        }

        var ok = new Button { Content = ObjectStrings.Object_Editor_Apply, MinWidth = 110, IsDefault = false };
        ok.Classes.Add("accent");
        ok.Click += (_, _) => Accept();
        var cancel = new Button { Content = ObjectStrings.Object_Editor_Cancel, MinWidth = 110, Margin = new Thickness(8, 0, 0, 0), IsCancel = true };
        cancel.Click += (_, _) => Close();
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);

        var previewCaption = new TextBlock { Text = ObjectStrings.Object_Editor_Preview, Margin = new Thickness(0, 10, 0, 4) };
        previewCaption.Classes.Add("caption");
        var previewHost = new Border { Child = _preview, Padding = new Thickness(8), Background = Brushes.White, CornerRadius = new CornerRadius(4) };
        var center = new Grid { RowDefinitions = new RowDefinitions("*,Auto,*") };
        center.Children.Add(_text);
        Grid.SetRow(previewCaption, 1);
        center.Children.Add(previewCaption);
        var scroller = new ScrollViewer { Content = previewHost, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto };
        Grid.SetRow(scroller, 2);
        center.Children.Add(scroller);

        var root = new DockPanel { Margin = new Thickness(20, 16, 20, 16) };
        DockPanel.SetDock(toolbar, Dock.Top);
        DockPanel.SetDock(search, Dock.Top);
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(toolbar);
        root.Children.Add(search);
        root.Children.Add(buttons);
        root.Children.Add(center);
        Content = root;

        _text.Text = _model.Text;
        _text.PropertyChanged += (_, e) =>
        {
            if (_syncing) return;
            if (e.Property == TextBox.TextProperty)
            {
                _model.SetText(_text.Text ?? "");
                UpdatePreview();
            }
            else if (e.Property == TextBox.SelectionStartProperty || e.Property == TextBox.SelectionEndProperty || e.Property == TextBox.CaretIndexProperty)
            {
                RememberSelection();
                ShowFormat();
            }
        };
        Commit(_family, v =>
        {
            string? family = string.IsNullOrWhiteSpace(v) ? null : v.Trim();
            ApplyFormat(f => f with { FontFamily = family });
            return true;
        });
        Commit(_size, v =>
        {
            if (!double.TryParse(v, NumberStyles.Float, CultureInfo.CurrentCulture, out var pt) || !double.IsFinite(pt)) return false;
            double mm = Math.Clamp(pt * Units.MmPerInch / 72, TextItemBase.MinFontMm, TextItemBase.MaxFontMm);
            ApplyFormat(f => f with { FontHeightMm = Math.Round(mm, 3) });
            return true;
        });
        Commit(_color, v =>
        {
            string? color = string.IsNullOrWhiteSpace(v) ? null : v.Trim();
            if (color is not null && !LabelColor.TryParse(color, out _)) return false;
            ApplyFormat(f => f with { Color = color });
            return true;
        });
        Commit(_spacing, v =>
        {
            if (!double.TryParse(string.IsNullOrWhiteSpace(v) ? "0" : v, NumberStyles.Float, CultureInfo.CurrentCulture, out var mm) || !double.IsFinite(mm)) return false;
            mm = Math.Clamp(mm, -TextItemBase.MaxSpacingMm, TextItemBase.MaxSpacingMm);
            _model.ApplyParagraphs(_lastStart, _lastEnd - _lastStart, p => p with { LineSpacingMm = mm });
            UpdatePreview();
            return true;
        });
        _align.SelectionChanged += (_, _) =>
        {
            if (_syncing || _align.SelectedIndex < 0) return;
            var value = Alignments[_align.SelectedIndex].Value;
            _model.ApplyParagraphs(_lastStart, _lastEnd - _lastStart, p => p with { Alignment = value });
            UpdatePreview();
        };
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) Close();
        };
        Opened += (_, _) => _text.Focus();
        ShowFormat();
        UpdatePreview();
    }

    private static readonly (string Label, TextAlign Value)[] Alignments =
    [
        (DesignerStrings.Designer_TextAlign_Left, TextAlign.Left),
        (DesignerStrings.Designer_TextAlign_Center, TextAlign.Center),
        (DesignerStrings.Designer_TextAlign_Right, TextAlign.Right),
        (DesignerStrings.Designer_TextAlign_Justify, TextAlign.Justify),
    ];

    private static void SetName(Control control, string name)
    {
        Avalonia.Automation.AutomationProperties.SetName(control, name);
        ToolTip.SetTip(control, name);
    }

    private static TextBlock Caption(string text)
    {
        var block = new TextBlock { Text = text };
        block.Classes.Add("caption");
        return block;
    }

    private static Control Gap() => new Border { Width = 8 };

    private static Button Command(string text, Action action)
    {
        var button = new Button { Content = text };
        Avalonia.Automation.AutomationProperties.SetName(button, text);
        button.Click += (_, _) => action();
        return button;
    }

    private ToggleButton Toggle(string text, string name, Action<TextBlock> style, Func<CharFormat, bool, CharFormat> set)
    {
        var label = new TextBlock { Text = text, MinWidth = 14, TextAlignment = TextAlignment.Center };
        style(label);
        var button = new ToggleButton { Content = label, MinWidth = 34 };
        SetName(button, name);
        button.IsCheckedChanged += (_, _) =>
        {
            if (_syncing) return;
            bool value = button.IsChecked == true;
            ApplyFormat(f => set(f, value));
        };
        return button;
    }

    /// <summary>Übernimmt die Eingabe eines Felds mit Eingabe oder beim Verlassen; ungültig = rot umrandet.</summary>
    private void Commit(TextBox box, Func<string, bool> apply)
    {
        void Run()
        {
            if (_syncing) return;
            bool ok = apply(box.Text ?? "");
            if (ok) box.ClearValue(TextBox.BorderBrushProperty);
            else box.SetResource(TextBox.BorderBrushProperty, "SystemFillColorCriticalBrush");
        }
        box.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            Run();
            e.Handled = true;
        };
        box.LostFocus += (_, _) => Run();
    }

    private void RememberSelection()
    {
        int start = Math.Min(_text.SelectionStart, _text.SelectionEnd), end = Math.Max(_text.SelectionStart, _text.SelectionEnd);
        // Klicks in die Werkzeugleiste nehmen dem Textfeld den Fokus; die Auswahl davor bleibt das Ziel
        _lastStart = Math.Clamp(start, 0, _model.Text.Length);
        _lastEnd = Math.Clamp(end, 0, _model.Text.Length);
    }

    /// <summary>Formatierung der Auswahl (bzw. zum Weiterschreiben) ändern.</summary>
    internal void ApplyFormat(Func<CharFormat, CharFormat> change)
    {
        _model.Apply(_lastStart, _lastEnd - _lastStart, change);
        UpdatePreview();
        ShowFormat();
    }

    /// <summary>Zeigt die Formatierung an der Auswahl in den Werkzeugen.</summary>
    private void ShowFormat()
    {
        var format = _lastEnd > _lastStart ? _model.FormatAt(_lastStart) : _model.FormatForTyping(_lastStart);
        var paragraph = _model.Paragraph(_model.ParagraphOf(_lastStart));
        _syncing = true;
        try
        {
            _bold.IsChecked = format.Bold;
            _italic.IsChecked = format.Italic;
            _underline.IsChecked = format.Underline;
            _strikeout.IsChecked = format.Strikeout;
            if (!_family.IsFocused) _family.Text = format.FontFamily ?? "";
            if (!_size.IsFocused) _size.Text = Math.Round(format.FontHeightMm * 72 / Units.MmPerInch, 1).ToString(CultureInfo.CurrentCulture);
            if (!_color.IsFocused) _color.Text = format.Color ?? "";
            if (!_spacing.IsFocused) _spacing.Text = paragraph.LineSpacingMm.ToString(CultureInfo.CurrentCulture);
            _align.SelectedIndex = Array.FindIndex(Alignments, a => a.Value == paragraph.Alignment);
        }
        finally { _syncing = false; }
    }

    /// <summary>Vorschau aus dem Renderer (wie gedruckt, Platzhalter mit den Werten des Designers).</summary>
    private void UpdatePreview()
    {
        var copy = (RichTextItem)_item.Clone();
        copy.Paragraphs = _model.ToParagraphs();
        copy.Angle = 0;
        copy.Inverted = false;
        string content = RichTextDrawing.ResolveContent(copy, _data, out _);
        try
        {
            using var drawing = LabelLayout.Prepare(copy, content, _dpi);
            _status.Text = drawing.Error ?? "";
            if (drawing.Error is not null && drawing is not RichTextDrawing) return;
            var probe = (RichTextItem)copy.Clone();
            probe.IgnoreOverflow = true;
            using var bitmap = LabelRenderer.RenderItem(probe, content, _dpi);
            var old = _preview.Source as IDisposable;
            _preview.Source = PreviewBitmap.ToAvalonia(bitmap);
            old?.Dispose();
        }
        catch (Exception ex) when (ex is InvalidOperationException or InsufficientMemoryException or ArgumentException)
        {
            _status.Text = ex.Message;
        }
    }

    /// <summary>Sucht weiter ab der Auswahl und wählt die Fundstelle.</summary>
    internal bool FindNext()
    {
        int index = _model.Find(_find.Text ?? "", _lastEnd, _matchCase.IsChecked == true);
        if (index < 0)
        {
            _status.Text = ObjectStrings.Object_Editor_NotFound;
            return false;
        }
        Select(index, (_find.Text ?? "").Length);
        _status.Text = "";
        return true;
    }

    /// <summary>Ersetzt die gewählte Fundstelle (oder sucht zuerst) und geht zur nächsten.</summary>
    internal void ReplaceOne()
    {
        string search = _find.Text ?? "";
        if (search.Length == 0) return;
        var comparison = _matchCase.IsChecked == true ? StringComparison.Ordinal : StringComparison.CurrentCultureIgnoreCase;
        if (_lastEnd - _lastStart != search.Length || !string.Equals(_model.Text.Substring(_lastStart, _lastEnd - _lastStart), search, comparison))
        {
            FindNext();
            return;
        }
        _model.Replace(_lastStart, search.Length, _replace.Text ?? "");
        SyncText();
        Select(_lastStart + (_replace.Text ?? "").Length, 0);
        FindNext();
    }

    /// <summary>Ersetzt alle Fundstellen.</summary>
    internal int ReplaceAll()
    {
        int count = _model.ReplaceAll(_find.Text ?? "", _replace.Text ?? "", _matchCase.IsChecked == true);
        SyncText();
        _status.Text = string.Format(CultureInfo.CurrentCulture, ObjectStrings.Object_Editor_Replaced, count);
        return count;
    }

    /// <summary>Suchbegriff und Ersetzung (Tests).</summary>
    internal void SetSearch(string find, string replace)
    {
        _find.Text = find;
        _replace.Text = replace;
    }

    private void Select(int start, int length)
    {
        _syncing = true;
        try
        {
            _text.SelectionStart = start;
            _text.SelectionEnd = start + length;
            _text.CaretIndex = start + length;
        }
        finally { _syncing = false; }
        _lastStart = start;
        _lastEnd = start + length;
        ShowFormat();
    }

    private void SyncText()
    {
        _syncing = true;
        try { _text.Text = _model.Text; }
        finally { _syncing = false; }
        UpdatePreview();
    }

    /// <summary>Ersetzt den Inhalt durch RTF (oder einfachen Text) aus der Zwischenablage.</summary>
    private async Task PasteRtfAsync()
    {
        if (Clipboard is not { } clipboard) return;
        var paragraphs = await RichTextClipboard.ReadAsync(clipboard);
        if (paragraphs is null)
        {
            _status.Text = ObjectStrings.Object_Editor_NoRtf;
            return;
        }
        Load(paragraphs);
    }

    /// <summary>Ersetzt den Inhalt durch diese Absätze (RTF einfügen; Tests).</summary>
    internal void Load(IEnumerable<RichTextParagraph> paragraphs)
    {
        _model.Load(paragraphs);
        SyncText();
        Select(0, 0);
    }

    private void Accept()
    {
        Result = _model.ToParagraphs();
        Close();
    }
}

/// <summary>Formatierten Text aus der Zwischenablage lesen (RTF, sonst einfacher Text).</summary>
internal static class RichTextClipboard
{
    /// <summary>Formatname von RTF in der Zwischenablage (Windows, macOS, Linux mit Avalonia).</summary>
    public const string RtfFormat = "Rich Text Format";

    /// <summary>RTF als Daten der Zwischenablage (Bytes im Format des Systems).</summary>
    private static readonly DataFormat<byte[]> s_rtf = DataFormat.CreateBytesPlatformFormat(RtfFormat);

    /// <summary>Die Absätze aus RTF in der Zwischenablage, sonst aus dem einfachen Text; null, wenn es keinen Text gibt oder das RTF unlesbar ist.</summary>
    public static async Task<List<RichTextParagraph>?> ReadAsync(Avalonia.Input.Platform.IClipboard clipboard)
    {
        object? data = null;
        try
        {
            using var transfer = await clipboard.TryGetDataAsync();
            if (transfer is not null && transfer.Contains(s_rtf)) data = await transfer.TryGetValueAsync(s_rtf);
        }
        catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException or System.Runtime.InteropServices.COMException)
        {
            data = null;
        }
        string? rtf = data switch
        {
            string s => s,
            byte[] bytes => Encoding.Latin1.GetString(bytes).TrimEnd('\0'),
            _ => null,
        };
        if (rtf is not null && RtfReader.LooksLikeRtf(rtf))
        {
            try
            {
                return RtfReader.Read(rtf);
            }
            catch (FormatException)
            {
                return null;
            }
        }
        string? text = await clipboard.TryGetTextAsync();
        if (string.IsNullOrEmpty(text)) return null;
        if (RtfReader.LooksLikeRtf(text))
        {
            try
            {
                return RtfReader.Read(text);
            }
            catch (FormatException)
            {
                return null;
            }
        }
        return text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n')
            .Select(line => new RichTextParagraph { Runs = [new RichTextRun { Text = Template.Escape(line) }] }).ToList();
    }
}
