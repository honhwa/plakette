// SPDX-License-Identifier: MIT
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Plakette.Core.Model;
using Plakette.Core.Rendering;
using TextBlock = Avalonia.Controls.TextBlock;
using Plakette.Core.Resources;

namespace Plakette.UI.Designer;

/// <summary>
/// Schriftauswahl (Kapitel 14 UI-083, UI-361, OB-564 … OB-566, UI-988): Druckerschriften mit Druckersymbol zuerst, dann
/// alle Systemschriften; die Wahl einer Druckerschrift stellt den Text auf Druckerschrift (<c>printerFont</c>), die Wahl
/// einer Systemschrift auf Grafikschrift (<c>fontFamily</c>). Mit Suche nach Anfangsbuchstaben.
/// </summary>
internal sealed class FontPickerField : IPropertyField
{
    /// <summary>Druckersymbol der Schriftliste (Symbolschrift „Plakette Icons“, wie die Seite Drucker).</summary>
    internal const string PrinterGlyph = "";

    private readonly FieldContext _context;
    private readonly TextItemBase _text;
    private readonly ComboBox _box;
    private readonly List<FontEntry> _entries;
    private bool _refreshing;

    public FontPickerField(FieldContext context, TextItemBase text, bool printerFontsOnly, int dpi)
    {
        _context = context;
        _text = text;
        var loaded = text.Font == TextFont.Printer && PrinterFonts.IsLoadedName(text.PrinterFont) ? [PrinterFonts.Normalize(text.PrinterFont)] : Array.Empty<string>();
        _entries = FontCatalog.Entries(printerFontsOnly, loaded).ToList();
        // Eine Grafikschrift, die es hier nicht gibt (anderer Rechner), bleibt sichtbar
        if (text.Font == TextFont.Graphic && Current() is { } family && !_entries.Any(e => !e.IsPrinterFont && string.Equals(e.Name, family, StringComparison.OrdinalIgnoreCase)))
            _entries.Insert(0, new FontEntry(family, false, null));
        if (text.Font == TextFont.Printer && PrinterFonts.Find(text.PrinterFont) is { } unknown && !_entries.Any(e => e.IsPrinterFont && e.Name == unknown.Name))
            _entries.Insert(0, new FontEntry(unknown.Name, true, unknown));

        _box = new ComboBox
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            IsTextSearchEnabled = true,
            MaxDropDownHeight = 420,
        };
        foreach (var entry in _entries)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            var icon = new TextBlock { Text = entry.IsPrinterFont ? PrinterGlyph : "", Width = 16, VerticalAlignment = VerticalAlignment.Center };
            icon.Classes.Add("icon");
            row.Children.Add(icon);
            row.Children.Add(new TextBlock { Text = Label(entry, dpi), TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center });
            var item = new ComboBoxItem { Content = row };
            // Suche mit Anfangsbuchstaben (IsTextSearchEnabled) über den Namen der Schrift
            TextSearch.SetText(item, entry.Name);
            Avalonia.Automation.AutomationProperties.SetName(item, Label(entry, dpi));
            _box.Items.Add(item);
        }
        _box.SelectionChanged += (_, _) =>
        {
            if (_refreshing || _box.SelectedIndex < 0) return;
            var entry = _entries[_box.SelectedIndex];
            if (IsCurrent(entry)) return;
            _context.Session.Edit(_ => Apply(_text, entry));
            _context.RequestRebuild();
        };
        View = FieldLayout.Labeled(TextStrings.Text_Props_FontName, _box, null);
        Refresh();
    }

    /// <inheritdoc/>
    public Control View { get; }

    /// <summary>Die Klappliste (Tests).</summary>
    public ComboBox ComboBox => _box;

    /// <summary>Die Einträge in der Reihenfolge der Liste (Tests).</summary>
    public IReadOnlyList<FontEntry> Entries => _entries;

    /// <summary>Wählt einen Eintrag nach Namen (Tests, Tastatur).</summary>
    public void Select(string name, bool printerFont)
    {
        int index = _entries.FindIndex(e => e.IsPrinterFont == printerFont && string.Equals(e.Name, name, StringComparison.OrdinalIgnoreCase));
        if (index >= 0) _box.SelectedIndex = index;
    }

    /// <summary>Stellt einen Text auf die Schrift des Eintrags.</summary>
    internal static void Apply(TextItemBase text, FontEntry entry)
    {
        if (entry.IsPrinterFont)
        {
            text.Font = TextFont.Printer;
            text.PrinterFont = entry.Name == PrinterFonts.Scalable ? null : entry.Name;
        }
        else
        {
            text.Font = TextFont.Graphic;
            text.FontFamily = string.Equals(entry.Name, EmbeddedFonts.InterFamily, StringComparison.OrdinalIgnoreCase) ? null : entry.Name;
        }
    }

    /// <summary>Anzeige eines Eintrags: Druckerschriften mit Art und Matrix, Systemschriften mit ihrem Namen.</summary>
    internal static string Label(FontEntry entry, int dpi)
    {
        if (!entry.IsPrinterFont || entry.Printer is not { } info) return entry.Name;
        return info.Kind switch
        {
            PrinterFontKind.Scalable => string.Format(CultureInfo.CurrentCulture, TextStrings.Text_Font_PrinterScalable, info.Name),
            PrinterFontKind.Bitmap when PrinterFonts.Matrix(info.Name, dpi) is { } m =>
                string.Format(CultureInfo.CurrentCulture, TextStrings.Text_Font_PrinterBitmap, info.Name, m.Height, m.Width, info.Family),
            PrinterFontKind.Loaded => string.Format(CultureInfo.CurrentCulture, TextStrings.Text_Font_PrinterLoaded, info.Name),
            _ => string.Format(CultureInfo.CurrentCulture, TextStrings.Text_Font_PrinterNotShown, info.Name),
        };
    }

    private string? Current() => _text.Font == TextFont.Printer ? PrinterFonts.Normalize(_text.PrinterFont) : _text.FontFamily ?? EmbeddedFonts.InterFamily;

    private bool IsCurrent(FontEntry entry) =>
        entry.IsPrinterFont == (_text.Font == TextFont.Printer) && string.Equals(entry.Name, Current(), StringComparison.OrdinalIgnoreCase);

    /// <inheritdoc/>
    public void Refresh()
    {
        _refreshing = true;
        try { _box.SelectedIndex = _entries.FindIndex(IsCurrent); }
        finally { _refreshing = false; }
    }
}
