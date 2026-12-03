// SPDX-License-Identifier: MIT
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Plakette.Core.Model;
using Plakette.Core.Printing;
using Plakette.Core.Resources;

namespace Plakette.UI.Printers;

/// <summary>
/// Einrichtung durch die KI: „Geladene Rolle“ auf der Druckerkarte – welche Etiketten bzw. welches Band gerade im Drucker
/// liegen (Breite, Länge, Material, Druckverfahren, Bezeichnung). Die Zeile zeigt den gemerkten Stand; „Ändern“ öffnet die
/// Eingabe darunter. Die Karte meldet nur Wünsche (<see cref="LoadedMediaChosen"/>); die Seite speichert.
/// </summary>
public partial class PrinterCard
{
    private TextBlock _mediaText = null!;
    private WrapPanel _mediaRow = null!;
    private Button _mediaEditButton = null!;
    private StackPanel _mediaEditor = null!;
    private NumericUpDown _mediaWidthBox = null!, _mediaLengthBox = null!;
    private ComboBox _mediaKindBox = null!, _mediaMethodBox = null!;
    private TextBox _mediaNameBox = null!;
    private TextBlock _mediaError = null!;
    private LoadedMedia? _media;

    /// <summary>Die geladene Rolle wurde geändert (null = entfernt).</summary>
    internal event Action<PrinterCard, LoadedMedia?>? LoadedMediaChosen;

    /// <summary>Der Text der geladenen Rolle (Tests).</summary>
    internal TextBlock LoadedMediaText => _mediaText;

    /// <summary>Der Knopf „Ändern“ (Tests).</summary>
    internal Button LoadedMediaEditButton => _mediaEditButton;

    /// <summary>Die Eingabe (Tests).</summary>
    internal StackPanel LoadedMediaEditor => _mediaEditor;

    /// <summary>Breite, Länge, Material, Verfahren und Bezeichnung der Eingabe (Tests).</summary>
    internal (NumericUpDown Width, NumericUpDown Length, ComboBox Kind, ComboBox Method, TextBox Name) LoadedMediaFields =>
        (_mediaWidthBox, _mediaLengthBox, _mediaKindBox, _mediaMethodBox, _mediaNameBox);

    private void BuildLoadedMedia()
    {
        var title = new TextBlock { Text = DeviceStrings.Device_Media_Title, Classes = { "caption" }, FontSize = 13, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 0, 8, 0) };
        _mediaText = new TextBlock { FontSize = 13, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 12, 0) };
        _mediaEditButton = new Button { Content = DeviceStrings.Device_Media_Edit, Margin = new Thickness(0, 0, 0, 0) };
        Avalonia.Automation.AutomationProperties.SetName(_mediaEditButton, DeviceStrings.Device_Media_Title + ": " + DeviceStrings.Device_Media_Edit);
        _mediaEditButton.Click += (_, _) => OpenMediaEditor(!_mediaEditor.IsVisible);
        var row = _mediaRow = new WrapPanel { Margin = new Thickness(0, 4, 0, 4), Children = { title, _mediaText, _mediaEditButton } };
        ToolTip.SetTip(title, DeviceStrings.Device_Media_Tip);
        ToolTip.SetTip(_mediaText, DeviceStrings.Device_Media_Tip);

        _mediaWidthBox = MmBox(DeviceStrings.Device_Media_WidthLabel);
        _mediaLengthBox = MmBox(DeviceStrings.Device_Media_LengthLabel);
        _mediaKindBox = new ComboBox { Width = 230 };
        _mediaKindBox.Items.Add(new ComboBoxItem { Content = DeviceStrings.Device_Media_Unknown, Tag = null });
        foreach (var kind in new[] { MediaType.Gap, MediaType.BlackMark, MediaType.Continuous })
            _mediaKindBox.Items.Add(new ComboBoxItem { Content = LoadedMedia.MediaName(kind), Tag = kind });
        _mediaKindBox.SelectionChanged += (_, _) => _mediaLengthBox.IsEnabled = !IsContinuous();
        Avalonia.Automation.AutomationProperties.SetName(_mediaKindBox, DeviceStrings.Device_Media_KindLabel);
        _mediaMethodBox = new ComboBox { Width = 170 };
        _mediaMethodBox.Items.Add(new ComboBoxItem { Content = DeviceStrings.Device_Media_Unknown, Tag = null });
        foreach (var method in new[] { PrintMethod.DirectThermal, PrintMethod.ThermalTransfer })
            _mediaMethodBox.Items.Add(new ComboBoxItem { Content = LoadedMedia.MethodName(method), Tag = method });
        Avalonia.Automation.AutomationProperties.SetName(_mediaMethodBox, DeviceStrings.Device_Media_MethodLabel);
        _mediaNameBox = new TextBox { Width = 200, MaxLength = LoadedMedia.MaxNameLength };
        Avalonia.Automation.AutomationProperties.SetName(_mediaNameBox, DeviceStrings.Device_Media_NameLabel);
        _mediaError = new TextBlock { Classes = { "caption" }, FontSize = 12, IsVisible = false, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(2, 0, 0, 4) };
        _mediaError.SetResource(TextBlock.ForegroundProperty, "SystemFillColorCriticalBrush");

        var apply = new Button { Content = DeviceStrings.Device_Media_Apply, Classes = { "accent" }, Margin = new Thickness(0, 0, 8, 6) };
        apply.Click += (_, _) => ApplyMedia();
        var remove = new Button { Content = DeviceStrings.Device_Media_Remove, Margin = new Thickness(0, 0, 8, 6) };
        remove.Click += (_, _) =>
        {
            OpenMediaEditor(false);
            if (_media is not null) LoadedMediaChosen?.Invoke(this, null);
        };
        var cancel = new Button { Content = DeviceStrings.Device_Media_Cancel, Classes = { "ghost" }, Margin = new Thickness(0, 0, 0, 6) };
        cancel.Click += (_, _) => OpenMediaEditor(false);

        StackPanel Labeled(string text, Control control) => new()
        {
            Orientation = Orientation.Horizontal,
            Margin = new Thickness(0, 0, 16, 6),
            Children = { new TextBlock { Text = text, Classes = { "caption" }, FontSize = 13, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 0, 8, 0) }, control },
        };
        _mediaEditor = new StackPanel
        {
            IsVisible = false,
            Margin = new Thickness(0, 2, 0, 4),
            Children =
            {
                new WrapPanel
                {
                    Children =
                    {
                        Labeled(DeviceStrings.Device_Media_WidthLabel, _mediaWidthBox),
                        Labeled(DeviceStrings.Device_Media_LengthLabel, _mediaLengthBox),
                        Labeled(DeviceStrings.Device_Media_KindLabel, _mediaKindBox),
                        Labeled(DeviceStrings.Device_Media_MethodLabel, _mediaMethodBox),
                        Labeled(DeviceStrings.Device_Media_NameLabel, _mediaNameBox),
                    },
                },
                _mediaError,
                new WrapPanel { Children = { apply, remove, cancel } },
            },
        };
        DeviceRow.Children.Add(row);
        DeviceRow.Children.Add(_mediaEditor);
    }

    private static NumericUpDown MmBox(string name)
    {
        var box = new NumericUpDown { Minimum = (decimal)LoadedMedia.MinMm, Maximum = (decimal)LoadedMedia.MaxMm, Increment = 1, FormatString = "0.#", Width = 120 };
        Avalonia.Automation.AutomationProperties.SetName(box, name);
        return box;
    }

    private bool IsContinuous() => _mediaKindBox.SelectedItem is ComboBoxItem { Tag: MediaType.Continuous };

    /// <summary>Zeigt die gemerkte Rolle von <paramref name="printer"/> (Gruppen haben keine).</summary>
    private void ShowLoadedMedia(PrinterDefinition printer)
    {
        _media = printer.LoadedMedia;
        bool group = printer.Kind == PrinterKind.Group;
        _mediaRow.IsVisible = !group;
        if (group) _mediaEditor.IsVisible = false;
        var text = _media?.Describe() ?? DeviceStrings.Device_Media_None;
        if (_media is { Source: LoadedMediaSource.Printer }) text += " (" + DeviceStrings.Device_Media_FromPrinter + ")";
        _mediaText.Text = text;
        _mediaText.SetResource(TextBlock.ForegroundProperty, _media is null ? "TextFillColorSecondaryBrush" : "TextFillColorPrimaryBrush");
    }

    /// <summary>Öffnet bzw. schließt die Eingabe; beim Öffnen mit dem gemerkten Stand vorbelegt.</summary>
    internal void OpenMediaEditor(bool open)
    {
        _mediaError.IsVisible = false;
        _mediaEditor.IsVisible = open;
        if (!open) return;
        _mediaWidthBox.Value = _media?.WidthMm is { } w ? (decimal)w : null;
        _mediaLengthBox.Value = _media?.LengthMm is { } l ? (decimal)l : null;
        _mediaKindBox.SelectedItem = _mediaKindBox.Items.OfType<ComboBoxItem>().FirstOrDefault(i => Equals(i.Tag, _media?.Media));
        _mediaMethodBox.SelectedItem = _mediaMethodBox.Items.OfType<ComboBoxItem>().FirstOrDefault(i => Equals(i.Tag, _media?.Method));
        _mediaNameBox.Text = _media?.Name ?? "";
        _mediaLengthBox.IsEnabled = !IsContinuous();
    }

    /// <summary>„Übernehmen“: prüft die Maße und meldet die neue Rolle (leere Eingabe = entfernen).</summary>
    internal void ApplyMedia()
    {
        double? width = (double?)_mediaWidthBox.Value, length = IsContinuous() ? null : (double?)_mediaLengthBox.Value;
        if (width is { } w && LoadedMedia.Size(w) is null || length is { } l && LoadedMedia.Size(l) is null)
        {
            _mediaError.Text = string.Format(CultureInfo.CurrentCulture, DeviceStrings.Device_Media_Invalid,
                LoadedMedia.MinMm.ToString(CultureInfo.CurrentCulture), LoadedMedia.MaxMm.ToString(CultureInfo.CurrentCulture));
            _mediaError.IsVisible = true;
            return;
        }
        var media = LoadedMedia.Normalize(new LoadedMedia
        {
            WidthMm = width,
            LengthMm = length,
            Media = (_mediaKindBox.SelectedItem as ComboBoxItem)?.Tag as MediaType?,
            Method = (_mediaMethodBox.SelectedItem as ComboBoxItem)?.Tag as PrintMethod?,
            Name = _mediaNameBox.Text,
            Source = LoadedMediaSource.User,
        });
        OpenMediaEditor(false);
        if (!Equals(media, _media)) LoadedMediaChosen?.Invoke(this, media);
    }
}
