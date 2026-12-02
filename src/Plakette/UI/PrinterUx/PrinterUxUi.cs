// SPDX-License-Identifier: MIT
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Plakette.Core.Devices;
using Plakette.Core.Resources;

namespace Plakette.UI.PrinterUx;

/// <summary>
/// Gleichmäßige Kacheln in Spalten (Spezifikation 0.3 §7 C15): so viele Spalten, wie mit <see cref="MinTileWidth"/> in die
/// Breite passen; alle Kacheln einer Zeile sind gleich hoch.
/// </summary>
internal sealed class TileGrid : Panel
{
    /// <summary>Kleinste Breite einer Kachel.</summary>
    public double MinTileWidth { get; set; } = 220;

    /// <summary>Abstand zwischen den Kacheln.</summary>
    public double Spacing { get; set; } = 8;

    /// <summary>Höchstzahl der Spalten.</summary>
    public int MaxColumns { get; set; } = 3;

    private int Columns(double width) =>
        double.IsFinite(width) ? Math.Clamp((int)Math.Floor((width + Spacing) / (MinTileWidth + Spacing)), 1, MaxColumns) : MaxColumns;

    /// <inheritdoc/>
    protected override Size MeasureOverride(Size availableSize)
    {
        var visible = Children.Where(c => c.IsVisible).ToList();
        int columns = Columns(availableSize.Width);
        double width = double.IsFinite(availableSize.Width) ? availableSize.Width : columns * MinTileWidth + (columns - 1) * Spacing;
        double tile = Math.Max(0, (width - (columns - 1) * Spacing) / columns);
        double height = 0;
        for (int row = 0; row * columns < visible.Count; row++)
        {
            double rowHeight = 0;
            foreach (var child in visible.Skip(row * columns).Take(columns))
            {
                child.Measure(new Size(tile, double.PositiveInfinity));
                rowHeight = Math.Max(rowHeight, child.DesiredSize.Height);
            }
            height += rowHeight + (row > 0 ? Spacing : 0);
        }
        return new Size(width, height);
    }

    /// <inheritdoc/>
    protected override Size ArrangeOverride(Size finalSize)
    {
        var visible = Children.Where(c => c.IsVisible).ToList();
        int columns = Columns(finalSize.Width);
        double tile = Math.Max(0, (finalSize.Width - (columns - 1) * Spacing) / columns);
        double y = 0;
        for (int row = 0; row * columns < visible.Count; row++)
        {
            var items = visible.Skip(row * columns).Take(columns).ToList();
            double rowHeight = items.Max(c => c.DesiredSize.Height);
            for (int i = 0; i < items.Count; i++) items[i].Arrange(new Rect(i * (tile + Spacing), y, tile, rowHeight));
            y += rowHeight + Spacing;
        }
        return finalSize;
    }
}

/// <summary>Bausteine der Oberfläche von C15 (Kacheln, Abzeichen, Abschnitte) im Stil der übrigen Seiten.</summary>
internal static class PrinterUxUi
{
    /// <summary>Text in einer Klasse des Themas.</summary>
    public static TextBlock Text(string text, string cssClass = "body", bool wrap = true)
    {
        var block = new TextBlock { Text = text, TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap };
        if (!wrap) block.TextTrimming = TextTrimming.CharacterEllipsis;
        block.Classes.Add(cssClass);
        return block;
    }

    /// <summary>Kleine Überschrift über einer Gruppe (wie „Gängige Größen“).</summary>
    public static TextBlock Heading(string text)
    {
        var block = Text(text, "caption");
        block.Margin = new Thickness(0, 14, 0, 6);
        return block;
    }

    /// <summary>
    /// Eine Kachel (Knopf im Kartenstil): Symbol der Geräteart im Kreis, Titel, eine Zeile (z. B. Hersteller), ein kurzer
    /// Satz und das Material als kleines Schild mit seinem Symbol.
    /// </summary>
    public static Button Tile(DeviceType? type, string title, string? line1, string? line2, MediaKind? media = null)
    {
        var symbol = DeviceIcons.Circle(type, 52);
        symbol.VerticalAlignment = VerticalAlignment.Top;
        var stack = new StackPanel { Margin = new Thickness(12, 0, 0, 0) };
        stack.Children.Add(Text(title, "bodyStrong"));
        if (!string.IsNullOrEmpty(line1)) stack.Children.Add(Spaced(Text(line1, "caption"), 1));
        if (!string.IsNullOrEmpty(line2))
        {
            stack.Children.Add(Spaced(Text(line2, "caption"), 6));
        }
        if (media is { } kind) stack.Children.Add(Tag(PrinterFamilies.MediaName(kind), DeviceIcons.Create(kind, 15)));
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
        grid.Children.Add(symbol);
        Grid.SetColumn(stack, 1);
        grid.Children.Add(stack);
        var button = new Button
        {
            Content = grid,
            Padding = new Thickness(14, 12),
            VerticalAlignment = VerticalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Top,
        };
        button.Classes.Add("card");
        button.Classes.Add("tile");
        AutomationProperties.SetName(button, title);
        return button;
    }

    /// <summary>Ein kleines Schild (z. B. das Material) mit dezentem Rand und auf Wunsch einem Symbol davor.</summary>
    public static Border Tag(string text, Control? icon = null)
    {
        var label = Text(text, "caption");
        label.FontSize = 12;
        label.VerticalAlignment = VerticalAlignment.Center;
        Control content = label;
        if (icon is not null)
        {
            icon.VerticalAlignment = VerticalAlignment.Center;
            icon.Margin = new Thickness(-2, 0, 6, 0);
            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
            grid.Children.Add(icon);
            Grid.SetColumn(label, 1);
            grid.Children.Add(label);
            content = grid;
        }
        var tag = new Border
        {
            Child = content,
            Padding = new Thickness(8, 2),
            CornerRadius = new CornerRadius(10),
            BorderThickness = new Thickness(1),
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 8, 0, 0),
        };
        tag.SetResource(Border.BorderBrushProperty, "ControlStrokeColorDefaultBrush");
        tag.SetResource(Border.BackgroundProperty, "SubtleFillColorSecondaryBrush");
        return tag;
    }
    private static TextBlock Spaced(TextBlock block, double top)
    {
        block.Margin = new Thickness(0, top, 0, 0);
        return block;
    }

    /// <summary>Ein Auswahlknopf (Chip) mit Inhalt, der wie die Knöpfe der gängigen Größen aussieht und gewählt hervorgehoben ist.</summary>
    public static ToggleButton Chip(object content, string name)
    {
        var chip = new ToggleButton { Content = content, Margin = new Thickness(0, 0, 8, 8), Padding = new Thickness(12, 7), MinHeight = 34 };
        chip.Classes.Add("chip");
        AutomationProperties.SetName(chip, name);
        return chip;
    }

    /// <summary>Ein Link-Knopf mit Pfeil (<paramref name="back"/>: davor nach links, sonst danach nach rechts).</summary>
    public static Button Link(string text, bool back)
    {
        var icon = DeviceIcons.Outline(back ? DeviceIcons.BackData : DeviceIcons.ForwardData, 14, "AccentTextFillColorPrimaryBrush", 2);
        icon.VerticalAlignment = VerticalAlignment.Center;
        icon.Margin = back ? new Thickness(0, 0, 4, 0) : new Thickness(4, 0, 0, 0);
        var label = new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center, FontSize = 13 };
        label.SetResource(TextBlock.ForegroundProperty, "AccentTextFillColorPrimaryBrush");
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        if (back) row.Children.Add(icon);
        row.Children.Add(label);
        if (!back) row.Children.Add(icon);
        var button = new Button { Content = row, Padding = new Thickness(6, 4) };
        button.Classes.Add("ghost");
        AutomationProperties.SetName(button, text);
        return button;
    }

    /// <summary>
    /// Kopf einer Familie: großes Symbol, Name, Hersteller, Sprachen und Auflösungen, darunter Material und
    /// Anschlüsse mit ihren Symbolen.
    /// </summary>
    public static Control FamilyHeader(PrinterFamily family, string? title = null)
    {
        var stack = new StackPanel { Margin = new Thickness(14, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        stack.Children.Add(Text(title ?? family.DisplayName, "subtitle"));
        stack.Children.Add(Spaced(Text(Join(title is null ? null : family.DisplayName, family.ManufacturerName), "caption"), 2));
        stack.Children.Add(Spaced(Text(Join(family.LanguageText, family.ResolutionText), "caption"), 2));
        var symbols = SymbolRow(family);
        symbols.Margin = new Thickness(0, 8, 0, 0);
        stack.Children.Add(symbols);
        var circle = DeviceIcons.Circle(family.Type, 56);
        circle.VerticalAlignment = VerticalAlignment.Top;
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
        grid.Children.Add(circle);
        Grid.SetColumn(stack, 1);
        grid.Children.Add(stack);
        return grid;
    }

    /// <summary>Material und Anschlüsse einer Familie als Zeile von Symbolen mit Text (umbrechend).</summary>
    public static WrapPanel SymbolRow(PrinterFamily family)
    {
        var row = new WrapPanel { Orientation = Orientation.Horizontal };
        row.Classes.Add("familySymbols");
        void Add(Control icon, string text)
        {
            var item = DeviceIcons.WithText(icon, text);
            item.Margin = new Thickness(0, 0, 14, 4);
            row.Children.Add(item);
        }
        Add(DeviceIcons.Create(family.Media, 16), family.MediaName);
        foreach (var connection in DeviceIcons.Connections.Where(c => family.Connections.HasFlag(c)))
            Add(DeviceIcons.Create(connection, 16), PrinterFamilies.ConnectionText(connection));
        return row;
    }

    /// <summary>Teile mit „ · “ verbunden (leere fallen weg).</summary>
    public static string Join(params string?[] parts) => string.Join(" · ", parts.Where(p => !string.IsNullOrWhiteSpace(p)));
}
