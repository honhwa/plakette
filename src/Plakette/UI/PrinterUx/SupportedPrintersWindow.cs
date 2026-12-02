// SPDX-License-Identifier: MIT
using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Plakette.Core.Devices;
using Plakette.Core.Resources;
using Plakette.UI.Catalog;

namespace Plakette.UI.PrinterUx;

/// <summary>
/// Übersicht „Unterstützte Drucker“ (Spezifikation 0.3 §7 C15 Nr. 4): alle Familien des Katalogs, gruppiert nach Druckerart
/// oder Hersteller, je mit Sprache, Auflösungen, Material und Anschlüssen (mit ihren Symbolen) und Link zur Doku
/// (<c>docs/printers.md</c>). Den Prüfstand an echten Druckern nennt nur die Doku (C16c). Erreichbar von der Startseite
/// und aus „Drucker hinzufügen“.
/// </summary>
internal sealed class SupportedPrintersWindow
{
    /// <summary>Die Doku der Übersicht im Repository (englisch).</summary>
    internal const string DocsUrl = AppInfo.RepositoryUrl + "/blob/main/docs/printers.md";

    private readonly AppState _state;
    private readonly StackPanel _list = new();
    private readonly ToggleButton _byType, _byMaker;

    /// <summary>Das Fenster mit der Übersicht.</summary>
    public SupportedPrintersWindow(AppState state)
    {
        _state = state;
        Window = CatalogUi.NewWindow(PrinterUxStrings.PrinterUx_Overview_Title, 900, 720);
        _byType = PrinterUxUi.Chip(PrinterUxStrings.PrinterUx_Overview_ByType, PrinterUxStrings.PrinterUx_Overview_ByType);
        _byMaker = PrinterUxUi.Chip(PrinterUxStrings.PrinterUx_Overview_ByMaker, PrinterUxStrings.PrinterUx_Overview_ByMaker);
        _byType.Click += (_, _) => Group(byMaker: false);
        _byMaker.Click += (_, _) => Group(byMaker: true);

        var title = PrinterUxUi.Text(PrinterUxStrings.PrinterUx_Overview_Title, "subtitle");
        var intro = PrinterUxUi.Text(PrinterUxStrings.PrinterUx_Overview_Intro, "caption");
        intro.Margin = new Thickness(0, 4, 0, 10);
        var group = new StackPanel { Orientation = Orientation.Horizontal, Children = { _byType, _byMaker } };
        var top = new StackPanel { Children = { title, intro, group } };
        var docs = PrinterUxUi.Link(PrinterUxStrings.PrinterUx_Overview_Docs, back: false);
        docs.Click += (_, _) => Open(DocsUrl);
        var close = CatalogUi.Button(PrinterUxStrings.PrinterUx_Overview_Close, accent: true);
        close.Click += (_, _) => Window.Close();
        var footer = new DockPanel { Margin = new Thickness(0, 12, 0, 0) };
        DockPanel.SetDock(close, Dock.Right);
        footer.Children.Add(close);
        footer.Children.Add(docs);
        docs.HorizontalAlignment = HorizontalAlignment.Left;
        var scroller = new ScrollViewer { Content = _list, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Padding = new Thickness(0, 0, 12, 0) };
        var root = new DockPanel { Margin = new Thickness(24, 20) };
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(footer, Dock.Bottom);
        root.Children.Add(top);
        root.Children.Add(footer);
        root.Children.Add(scroller);
        Window.Content = root;
        Group(byMaker: false);
    }

    /// <summary>Das Fenster.</summary>
    public Window Window { get; }

    /// <summary>Gruppiert nach Hersteller statt nach Druckerart?</summary>
    public bool ByMaker { get; private set; }

    /// <summary>Die Überschriften der Gruppen in der gezeigten Reihenfolge (Tests).</summary>
    internal IReadOnlyList<string> Groups { get; private set; } = [];

    /// <summary>Die Zeilen je Familie (Kennung → Zeile, Tests).</summary>
    internal Dictionary<string, Control> Rows { get; } = new(StringComparer.Ordinal);

    /// <summary>Öffnet einen Link im Browser (Tests ersetzen es).</summary>
    internal static Func<Uri, string?> OpenLink { get; set; } = Services.Shell.OpenLink;

    /// <summary>Zeigt die Übersicht modal über <paramref name="owner"/>.</summary>
    public static Task ShowAsync(Visual owner, AppState state) => CatalogUi.ShowAsync(new SupportedPrintersWindow(state).Window, owner);

    /// <summary>Baut die Liste gruppiert nach Druckerart oder nach Hersteller.</summary>
    public void Group(bool byMaker)
    {
        ByMaker = byMaker;
        _byType.IsChecked = !byMaker;
        _byMaker.IsChecked = byMaker;
        _list.Children.Clear();
        Rows.Clear();
        var groups = byMaker
            ? PrinterFamilies.All.GroupBy(f => f.ManufacturerName).OrderBy(g => g.Key.Length == 0 || g.First().Manufacturer.Length == 0 ? 1 : 0)
                .ThenBy(g => g.Key, StringComparer.CurrentCultureIgnoreCase).Select(g => (Title: g.Key, Type: (DeviceType?)null, Families: g.ToList()))
            : PrinterFamilies.Types.Select(t => (Title: PrinterFamilies.TypeName(t), Type: (DeviceType?)t, Families: PrinterFamilies.All.Where(f => f.Type == t).ToList()));
        var titles = new List<string>();
        foreach (var (groupTitle, type, families) in groups)
        {
            titles.Add(groupTitle);
            var heading = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, titles.Count == 1 ? 4 : 18, 0, 8) };
            if (type is { } t)
            {
                var icon = DeviceIcons.Create(t, 20, "AccentTextFillColorPrimaryBrush");
                icon.Margin = new Thickness(0, 0, 8, 0);
                heading.Children.Add(icon);
            }
            var text = PrinterUxUi.Text(groupTitle, "bodyStrong");
            text.VerticalAlignment = VerticalAlignment.Center;
            heading.Children.Add(text);
            _list.Children.Add(heading);
            if (type is { } tt)
            {
                var summary = PrinterUxUi.Text(PrinterFamilies.TypeSummary(tt), "caption");
                summary.Margin = new Thickness(0, -4, 0, 8);
                _list.Children.Add(summary);
            }
            foreach (var family in families)
            {
                var row = Row(family);
                Rows[family.Id] = row;
                _list.Children.Add(row);
            }
        }
        Groups = titles;
    }

    /// <summary>
    /// Eine Familie als Karte: links Symbol, Name, Hersteller und Satz mit Link zur Doku, rechts Sprache, Material und
    /// Anschlüsse, Material und Anschlüsse je mit ihrem Symbol.
    /// </summary>
    private Control Row(PrinterFamily family)
    {
        var name = PrinterUxUi.Text(family.DisplayName, "bodyStrong");
        var maker = PrinterUxUi.Text(PrinterUxUi.Join(family.ManufacturerName, family.TypeName), "caption");
        var summary = PrinterUxUi.Text(family.Summary, "caption");
        summary.SetResource(TextBlock.ForegroundProperty, "TextFillColorPrimaryBrush");
        summary.Margin = new Thickness(0, 4, 0, 0);
        var docs = PrinterUxUi.Link(PrinterUxStrings.PrinterUx_Overview_DocsShort, back: false);
        docs.Margin = new Thickness(-6, 2, 0, 0);
        docs.Click += (_, _) => Open(DocsUrl + "#" + family.Id);
        AutomationProperties.SetName(docs, string.Format(CultureInfo.CurrentCulture, PrinterUxStrings.PrinterUx_Overview_DocsFor, family.DisplayName));
        var left = new StackPanel { Margin = new Thickness(12, 0, 16, 0), Children = { name, maker, summary, docs } };

        var facts = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), RowDefinitions = new RowDefinitions("Auto,Auto,Auto") };
        void Fact(int row, string label, Control value)
        {
            var l = PrinterUxUi.Text(label, "caption");
            l.Margin = new Thickness(0, 3, 10, 3);
            value.Margin = new Thickness(0, 3, 0, 3);
            Grid.SetRow(l, row);
            Grid.SetRow(value, row);
            Grid.SetColumn(value, 1);
            facts.Children.Add(l);
            facts.Children.Add(value);
        }
        TextBlock Value(string text)
        {
            var v = PrinterUxUi.Text(text, "caption");
            v.SetResource(TextBlock.ForegroundProperty, "TextFillColorPrimaryBrush");
            return v;
        }
        Fact(0, PrinterUxStrings.PrinterUx_Overview_Language, Value(PrinterUxUi.Join(family.LanguageText, family.ResolutionText)));
        Fact(1, PrinterUxStrings.PrinterUx_Overview_Media, DeviceIcons.WithText(DeviceIcons.Create(family.Media, 16), family.MediaName));
        var connections = new WrapPanel { Orientation = Orientation.Horizontal };
        foreach (var connection in DeviceIcons.Connections.Where(c => family.Connections.HasFlag(c)))
        {
            var item = DeviceIcons.WithText(DeviceIcons.Create(connection, 16), PrinterFamilies.ConnectionText(connection));
            item.Margin = new Thickness(0, 0, 14, 2);
            connections.Children.Add(item);
        }
        Fact(2, PrinterUxStrings.PrinterUx_Overview_Connection, connections);

        var circle = DeviceIcons.Circle(family.Type, 40);
        circle.VerticalAlignment = VerticalAlignment.Top;
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,5*,6*") };
        grid.Children.Add(circle);
        Grid.SetColumn(left, 1);
        grid.Children.Add(left);
        Grid.SetColumn(facts, 2);
        grid.Children.Add(facts);
        var card = new Border { Child = grid, Padding = new Thickness(14, 12) };
        card.Classes.Add("card");
        AutomationProperties.SetName(card, family.DisplayName);
        return card;
    }

    private void Open(string url)
    {
        if (OpenLink(new Uri(url)) is { } error) _state.Report(NoticeKind.Warning, error);
    }
}
