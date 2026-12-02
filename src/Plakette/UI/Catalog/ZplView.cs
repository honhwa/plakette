// SPDX-License-Identifier: MIT
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Plakette.Core.Resources;
using Plakette.Core.Zpl;

namespace Plakette.UI.Catalog;

/// <summary>
/// Live-ZPL-Ansicht neben der Fläche (E14, IC-439, IC-714): das ZPL, das der Druck senden würde, zeilenweise; die Zeilen
/// der gewählten Objekte sind markiert, ein Klick auf eine Zeile wählt ihr Objekt. Sehr lange Zeilen (Grafikdaten)
/// werden in der Anzeige gekürzt, „Kopieren“ nimmt das ganze ZPL. Fehler am Etikett stehen statt des ZPL da.
/// </summary>
internal sealed class ZplView : Border
{
    /// <summary>Längste Zeile in der Anzeige (Zeichen).</summary>
    public const int MaxLineChars = 160;

    private static readonly FontFamily Mono = new("Cascadia Mono, Consolas, Menlo, DejaVu Sans Mono, Liberation Mono, monospace");
    private readonly Func<ZplPreview> _write;
    private readonly Action<string?> _select;
    private readonly ListBox _lines = new() { SelectionMode = SelectionMode.Single };
    private readonly TextBlock _error = CatalogUi.Text("", "caption");
    private readonly TextBlock _status = CatalogUi.Text("", "caption", wrap: false);
    private IReadOnlyCollection<string> _marked = [];
    private bool _pending, _syncing;

    /// <summary>Mit dem Erzeugen des ZPL (wirft <see cref="ZplException"/>) und dem Wählen eines Objekts (null = keins).</summary>
    public ZplView(Func<ZplPreview> write, Action<string?> select, Action close)
    {
        _write = write;
        _select = select;
        Width = 340;
        _lines.FontFamily = Mono;
        _lines.FontSize = 11;
        AutomationProperties.SetName(_lines, CatalogStrings.Catalog_Zpl_Title);
        _lines.SelectionChanged += (_, _) =>
        {
            if (_syncing || _lines.SelectedIndex < 0 || Preview is null) return;
            _select(Preview.ItemAt(_lines.SelectedIndex));
        };
        var copy = CatalogUi.Button(CatalogStrings.Catalog_Zpl_Copy);
        copy.Click += async (_, _) =>
        {
            if (Preview is not null) await new Designer.SystemClipboard(() => TopLevel.GetTopLevel(this)?.Clipboard).SetAsync(new Designer.ClipboardContent(Text: Preview.Text));
        };
        var hide = CatalogUi.Button(CatalogStrings.Catalog_Check_Hide);
        hide.Click += (_, _) => close();
        var header = new DockPanel { Margin = new Thickness(8, 4) };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        buttons.Children.Add(copy);
        buttons.Children.Add(hide);
        DockPanel.SetDock(buttons, Dock.Right);
        header.Children.Add(buttons);
        var title = CatalogUi.Text(CatalogStrings.Catalog_Zpl_Title, "bodyStrong", wrap: false);
        title.VerticalAlignment = VerticalAlignment.Center;
        header.Children.Add(title);
        var root = new DockPanel();
        DockPanel.SetDock(header, Dock.Top);
        root.Children.Add(header);
        DockPanel.SetDock(_status, Dock.Bottom);
        _status.Margin = new Thickness(8, 2, 8, 4);
        root.Children.Add(_status);
        DockPanel.SetDock(_error, Dock.Top);
        _error.Margin = new Thickness(8, 0, 8, 4);
        _error.SetResource(TextBlock.ForegroundProperty, "SystemFillColorCriticalBrush");
        root.Children.Add(_error);
        root.Children.Add(_lines);
        Child = root;
        BorderThickness = new Thickness(1, 0, 0, 0);
        this.SetResource(BorderBrushProperty, "DividerStrokeColorDefaultBrush");
        this.SetResource(BackgroundProperty, "ApplicationBackgroundBrush");
    }

    /// <summary>Das gezeigte ZPL; null bei einem Fehler.</summary>
    public ZplPreview? Preview { get; private set; }

    /// <summary>Der angezeigte Fehler; leer = keiner.</summary>
    public string ErrorText => _error.Text ?? "";

    /// <summary>Die markierten Zeilen (0-basiert, Tests).</summary>
    public IReadOnlyList<int> MarkedLines { get; private set; } = [];

    /// <summary>Die Zeilenliste (Tests).</summary>
    public ListBox Lines => _lines;

    /// <summary>Neu erzeugen nach der laufenden Eingabe (gebündelt).</summary>
    public void Request()
    {
        if (_pending || !IsVisible) return;
        _pending = true;
        Dispatcher.UIThread.Post(() =>
        {
            if (_pending) Refresh();
        }, DispatcherPriority.Background);
    }

    /// <summary>Erzeugt das ZPL jetzt.</summary>
    public void Refresh()
    {
        _pending = false;
        try
        {
            Preview = _write();
            _error.Text = "";
            _error.IsVisible = false;
        }
        catch (ZplException ex)
        {
            Preview = null;
            _error.Text = string.Join(Environment.NewLine, ex.Errors.Select(e => e.Message).Distinct().Take(8));
            _error.IsVisible = true;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or InsufficientMemoryException)
        {
            Preview = null;
            _error.Text = ex.Message;
            _error.IsVisible = true;
        }
        _syncing = true;
        try
        {
            _lines.Items.Clear();
            if (Preview is not null)
                foreach (var line in Preview.Lines)
                {
                    var item = new ListBoxItem { Content = ZplPreview.Shorten(line, MaxLineChars), Padding = new Thickness(6, 0), MinHeight = 18 };
                    if (line.Length > MaxLineChars) ToolTip.SetTip(item, string.Format(System.Globalization.CultureInfo.CurrentCulture, CatalogStrings.Catalog_Zpl_LongLine, line.Length));
                    _lines.Items.Add(item);
                }
        }
        finally { _syncing = false; }
        _status.Text = Preview is null ? "" : string.Format(System.Globalization.CultureInfo.CurrentCulture, CatalogStrings.Catalog_Zpl_Status,
            Preview.Lines.Length, System.Text.Encoding.UTF8.GetByteCount(Preview.Text));
        Mark(_marked);
    }

    /// <summary>Markiert die Zeilen der Objekte mit diesen Kennungen und rollt zur ersten.</summary>
    public void Mark(IReadOnlyCollection<string> itemIds)
    {
        _marked = itemIds;
        MarkedLines = Preview?.LinesOf(itemIds) ?? [];
        var marked = new HashSet<int>(MarkedLines);
        for (int i = 0; i < _lines.Items.Count; i++)
        {
            if (_lines.Items[i] is not ListBoxItem item) continue;
            if (marked.Contains(i)) item.SetResource(BackgroundProperty, "AccentFillColorTertiaryBrush");
            else item.Background = Brushes.Transparent;
            item.FontWeight = marked.Contains(i) ? FontWeight.SemiBold : FontWeight.Normal;
        }
        if (MarkedLines.Count > 0 && _lines.Items[MarkedLines[0]] is ListBoxItem first) first.BringIntoView();
    }

    /// <summary>Wählt Zeile <paramref name="line"/> (wie ein Klick).</summary>
    public void ClickLine(int line) => _lines.SelectedIndex = line;
}
