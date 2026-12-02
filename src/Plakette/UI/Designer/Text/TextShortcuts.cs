// SPDX-License-Identifier: MIT
using Avalonia.Input;
using Plakette.Core.Model;
using Plakette.Core.Rendering;
using Plakette.Core.Settings;

namespace Plakette.UI.Designer;

/// <summary>
/// Tastenkürzel für Texte (Kapitel 14 UI-695 … UI-697): Strg+B fett, Strg+I kursiv, Strg+U unterstrichen (macOS: ⌘) –
/// für alle gewählten Texte und Textfelder in einem Schritt. Ist eines nicht gesetzt, werden alle gesetzt, sonst alle
/// zurückgenommen.
/// </summary>
internal static class TextShortcuts
{
    /// <summary>Behandelt die Taste, wenn sie ein Textkürzel ist und Texte gewählt sind.</summary>
    public static void OnKeyDown(DesignerSession session, KeyEventArgs e)
    {
        var primary = OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control;
        if (e.Handled || e.KeyModifiers != primary) return;
        if (e.Key is not (Key.B or Key.I or Key.U)) return;
        if (Toggle(session, e.Key)) e.Handled = true;
    }

    /// <summary>Schaltet den Stil der Taste bei allen gewählten Texten um; false = kein Text gewählt.</summary>
    internal static bool Toggle(DesignerSession session, Key key)
    {
        var texts = session.Selection.Select(id => Find(session.Items, id)).OfType<TextItemBase>().ToList();
        if (texts.Count == 0) return false;
        Func<TextItemBase, bool> get = key switch
        {
            Key.B => t => t.Bold,
            Key.I => t => t.Italic,
            _ => t => t.Underline,
        };
        bool value = !texts.All(get);
        session.Edit(_ =>
        {
            foreach (var text in texts)
            {
                switch (key)
                {
                    case Key.B: text.Bold = value; break;
                    case Key.I: text.Italic = value; break;
                    default: text.Underline = value; break;
                }
            }
        });
        return true;
    }

    private static LabelItem? Find(IEnumerable<LabelItem> items, string id)
    {
        foreach (var item in items)
        {
            if (string.Equals(item.Id, id, StringComparison.OrdinalIgnoreCase)) return item;
            if (item is GroupItem group && Find(group.Items, id) is { } child) return child;
        }
        return null;
    }
}

/// <summary>Einstellungen für neue Texte (Kapitel 14 OB-583, SE-031, DR-158): die Standard-Druckerschrift.</summary>
internal static class TextDefaults
{
    /// <summary>Setzt bei einem neuen Text mit Druckerschrift die Standard-Druckerschrift der Einstellungen.</summary>
    public static LabelItem Apply(LabelItem item, PlaketteSettings settings)
    {
        if (item is TextItemBase { Font: TextFont.Printer, PrinterFont: null } text)
        {
            string font = PrinterFonts.Normalize(settings.DefaultPrinterFont);
            text.PrinterFont = font == PrinterFonts.Scalable ? null : font;
        }
        return item;
    }
}
