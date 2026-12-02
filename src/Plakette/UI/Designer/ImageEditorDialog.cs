// SPDX-License-Identifier: MIT
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Plakette.Core.Rendering.Images;
using Plakette.Core.Resources;

namespace Plakette.UI.Designer;

/// <summary>
/// Bild-Editor (Kapitel 14 UI-998, IC-416): zuschneiden (Ränder in %), drehen in 90°-Schritten, spiegeln, Helligkeit,
/// Kontrast, Graustufen, umkehren – mit Vorschau. Das Ergebnis ist ein PNG mit der Auflösung der Quelle
/// (<see cref="ImageEditing"/>), das der Designer als neues eingebettetes Bild übernimmt.
/// </summary>
internal sealed class ImageEditorDialog
{
    /// <summary>Größte Kante der Vorschau in Pixeln.</summary>
    private const int PreviewSide = 480;

    private readonly byte[] _data;
    private readonly string? _fileName;
    private readonly int _page;
    private readonly Image _preview = new() { Stretch = Stretch.Uniform, Width = PreviewSide, Height = PreviewSide };
    private readonly TextBlock _error = new() { TextWrapping = TextWrapping.Wrap, IsVisible = false };
    private ImageEdit _edit = new();

    private ImageEditorDialog(byte[] data, string? fileName, int page)
    {
        _data = data;
        _fileName = fileName;
        _page = page;
        _error.SetResource(TextBlock.ForegroundProperty, "SystemFillColorCriticalBrush");
    }

    /// <summary>Das aktuelle Ergebnis der Einstellungen (Tests).</summary>
    internal ImageEdit Edit => _edit;

    /// <summary>Zeigt den Editor; das bearbeitete Bild als PNG oder null bei Abbruch.</summary>
    public static async Task<byte[]?> ShowAsync(Window owner, byte[] data, string? fileName, int page)
    {
        var editor = new ImageEditorDialog(data, fileName, page);
        var window = editor.CreateWindow(out var result);
        await window.ShowDialog(owner);
        return result();
    }

    /// <summary>Baut das Fenster; <paramref name="result"/> liefert nach dem Schließen das Ergebnis.</summary>
    internal Window CreateWindow(out Func<byte[]?> result)
    {
        var window = new Window
        {
            Title = ImageStrings.Image_Editor_Title,
            SizeToContent = SizeToContent.WidthAndHeight,
            CanResize = false,
            CanMinimize = false,
            CanMaximize = false,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
        };
        window.SetResource(TemplatedControl.BackgroundProperty, "ApplicationBackgroundBrush");
        window.SetResource(TemplatedControl.FontFamilyProperty, "UiFont");
        window.SetResource(TemplatedControl.ForegroundProperty, "TextFillColorPrimaryBrush");

        var controls = new StackPanel { Width = 280, Margin = new Thickness(20, 0, 0, 0) };
        controls.Children.Add(Row(Button(ImageStrings.Image_Editor_RotateLeft, () => Change(_edit with { QuarterTurns = _edit.QuarterTurns + 3 })),
            Button(ImageStrings.Image_Editor_RotateRight, () => Change(_edit with { QuarterTurns = _edit.QuarterTurns + 1 }))));
        controls.Children.Add(Row(Button(ImageStrings.Image_Editor_FlipHorizontal, () => Change(_edit with { FlipHorizontal = !_edit.FlipHorizontal })),
            Button(ImageStrings.Image_Editor_FlipVertical, () => Change(_edit with { FlipVertical = !_edit.FlipVertical }))));
        controls.Children.Add(Slider(ImageStrings.Image_Editor_CropLeft, 0, 95, v => Change(_edit with { CropLeft = v })));
        controls.Children.Add(Slider(ImageStrings.Image_Editor_CropTop, 0, 95, v => Change(_edit with { CropTop = v })));
        controls.Children.Add(Slider(ImageStrings.Image_Editor_CropRight, 0, 95, v => Change(_edit with { CropRight = v })));
        controls.Children.Add(Slider(ImageStrings.Image_Editor_CropBottom, 0, 95, v => Change(_edit with { CropBottom = v })));
        controls.Children.Add(Slider(ImageStrings.Image_Editor_Brightness, -100, 100, v => Change(_edit with { Brightness = (int)Math.Round(v) })));
        controls.Children.Add(Slider(ImageStrings.Image_Editor_Contrast, -100, 100, v => Change(_edit with { Contrast = (int)Math.Round(v) })));
        controls.Children.Add(Check(ImageStrings.Image_Editor_Grayscale, v => Change(_edit with { Grayscale = v })));
        controls.Children.Add(Check(ImageStrings.Image_Editor_Invert, v => Change(_edit with { Invert = v })));
        controls.Children.Add(_error);

        bool accepted = false;
        var ok = new Button { Content = ImageStrings.Image_Editor_Apply, MinWidth = 96, IsDefault = true };
        ok.Classes.Add("accent");
        ok.Click += (_, _) =>
        {
            accepted = true;
            window.Close();
        };
        var cancel = new Button { Content = Strings.App_Unsaved_Cancel, MinWidth = 96, Margin = new Thickness(8, 0, 0, 0), IsCancel = true };
        cancel.Click += (_, _) => window.Close();
        window.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) window.Close();
        };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 20, 0, 0) };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);

        var frame = new Border { Child = _preview, Padding = new Thickness(8) };
        frame.Classes.Add("card");
        var body = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto") };
        body.Children.Add(frame);
        Grid.SetColumn(controls, 1);
        body.Children.Add(controls);
        var root = new StackPanel { Margin = new Thickness(24, 20, 24, 20) };
        root.Children.Add(body);
        root.Children.Add(buttons);
        window.Content = root;
        UpdatePreview();

        result = () =>
        {
            if (!accepted || _edit.IsEmpty) return null;
            try
            {
                return ImageEditing.Apply(_data, _fileName, _page, _edit);
            }
            catch (ImageDecodeException)
            {
                return null;
            }
        };
        return window;
    }

    private void Change(ImageEdit edit)
    {
        _edit = edit;
        UpdatePreview();
    }

    /// <summary>Vorschau verkleinert neu berechnen; ein Lesefehler steht rot unter den Reglern.</summary>
    private void UpdatePreview()
    {
        try
        {
            var png = ImageEditing.Apply(_data, _fileName, _page, _edit, PreviewSide);
            using var stream = new MemoryStream(png);
            var old = _preview.Source as IDisposable;
            _preview.Source = new Bitmap(stream);
            old?.Dispose();
            _error.IsVisible = false;
        }
        catch (ImageDecodeException ex)
        {
            _error.Text = ex.Message;
            _error.IsVisible = true;
        }
    }

    private static StackPanel Row(params Control[] children)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 0, 0, 8) };
        foreach (var child in children) row.Children.Add(child);
        return row;
    }

    private static Button Button(string label, Action click)
    {
        var button = new Button { Content = label, MinWidth = 132 };
        Avalonia.Automation.AutomationProperties.SetName(button, label);
        button.Click += (_, _) => click();
        return button;
    }

    private static StackPanel Slider(string label, double min, double max, Action<double> changed)
    {
        var slider = new Slider { Minimum = min, Maximum = max, Value = 0, TickFrequency = 1, IsSnapToTickEnabled = true };
        Avalonia.Automation.AutomationProperties.SetName(slider, label);
        slider.PropertyChanged += (_, e) =>
        {
            if (e.Property == RangeBase.ValueProperty) changed(slider.Value);
        };
        var panel = new StackPanel { Margin = new Thickness(0, 0, 0, 4) };
        panel.Children.Add(new TextBlock { Text = label });
        panel.Children.Add(slider);
        return panel;
    }

    private static CheckBox Check(string label, Action<bool> changed)
    {
        var box = new CheckBox { Content = label, Margin = new Thickness(0, 0, 0, 4) };
        Avalonia.Automation.AutomationProperties.SetName(box, label);
        box.IsCheckedChanged += (_, _) => changed(box.IsChecked == true);
        return box;
    }
}
