// SPDX-License-Identifier: MIT
using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Plakette.Core.Devices;
using Plakette.Core.Model;
using Plakette.Core.Printing.Languages;
using Plakette.Core.Resources;
using Plakette.Core.Settings;
using Plakette.UI.Designer;

namespace Plakette.UI.PrinterUx;

/// <summary>
/// Der Chip oben auf der Arbeitsfläche (Spezifikation 0.3 §7 C15 Nr. 2): Symbol und Name der Druckerfamilie, Material und
/// Größe; ein Klick öffnet die Einstellungen des Mediums – bei P-touch Bandbreite (6–24 mm), Länge und Bandfarbe der
/// Ansicht, bei Brother QL das Medium und die Länge, bei Endlosmaterial die Länge – und den Weg zu den Etiketteigenschaften.
/// Bandbreite und Länge ändern das Etikett (ein Schritt zum Rückgängigmachen); die Bandfarbe ist nur Ansicht.
/// </summary>
internal sealed class DesignerPrinterChip
{
    private readonly AppState _state;
    private readonly DesignerSession _session;
    private readonly LabelCanvas _canvas;
    private readonly Action _openProperties;
    private readonly Button _chip = new() { Padding = new Thickness(10, 5, 8, 5), CornerRadius = new CornerRadius(16), MaxWidth = 340 };
    private readonly ContentControl _icon = new() { Width = 18, Height = 18, Focusable = false };
    private readonly ContentControl _mediaIcon = new() { Width = 15, Height = 15, Focusable = false, Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _name = new() { FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock _detail = new() { VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(6, 0, 0, 0) };
    private readonly StackPanel _panel = new() { Width = 360, Spacing = 2 };
    private readonly Flyout _flyout = new() { Placement = PlacementMode.BottomEdgeAlignedLeft };
    private readonly Dictionary<string, ToggleButton> _formatChips = new(StringComparer.Ordinal);
    private readonly Dictionary<TapeColor, ToggleButton> _colorChips = [];
    private NumericUpDown? _length;
    private TextBlock? _lengthNote;
    private bool _syncing;

    /// <summary>Hängt den Chip in <paramref name="host"/> ein.</summary>
    public DesignerPrinterChip(AppState state, DesignerSession session, LabelCanvas canvas, ContentControl host, Action openProperties)
    {
        _state = state;
        _session = session;
        _canvas = canvas;
        _openProperties = openProperties;
        var chevron = DeviceIcons.Outline("M7 9.5 L12 14.5 L17 9.5", 12, "TextFillColorSecondaryBrush", 2);
        chevron.Margin = new Thickness(6, 0, 0, 0);
        chevron.VerticalAlignment = VerticalAlignment.Center;
        _detail.SetResource(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
        _detail.FontSize = 12;
        _name.FontSize = 12;
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,Auto,*,Auto") };
        row.Children.Add(_icon);
        _name.Margin = new Thickness(8, 0, 0, 0);
        Grid.SetColumn(_name, 1);
        row.Children.Add(_name);
        Grid.SetColumn(_mediaIcon, 2);
        row.Children.Add(_mediaIcon);
        Grid.SetColumn(_detail, 3);
        row.Children.Add(_detail);
        Grid.SetColumn(chevron, 4);
        row.Children.Add(chevron);
        _chip.Content = row;
        _chip.SetResource(TemplatedControl.BackgroundProperty, "FlyoutBackground");
        _chip.SetResource(TemplatedControl.BorderBrushProperty, "CardStrokeColorDefaultBrush");
        _chip.Classes.Add("mediaChip");
        _flyout.Content = new Border { Padding = new Thickness(4), Child = _panel };
        _flyout.Opening += (_, _) => BuildPanel();
        _chip.Flyout = _flyout;
        host.Content = _chip;
        host.WhileAttached(() =>
        {
            state.SettingsChanged += OnSettings;
            state.TapeColorChanged += OnTapeColor;
            Refresh();
        }, () =>
        {
            state.SettingsChanged -= OnSettings;
            state.TapeColorChanged -= OnTapeColor;
        });
        session.Edited += Refresh;
        session.Replaced += Refresh;
        session.Switched += Refresh;
        Refresh();
    }

    /// <summary>Der Chip (Tests).</summary>
    internal Button Button => _chip;

    /// <summary>Der Name im Chip (Tests).</summary>
    internal string NameText => _name.Text ?? "";

    /// <summary>Die Angaben neben dem Namen (Tests).</summary>
    internal string DetailText => _detail.Text ?? "";

    /// <summary>Die Knöpfe der Bänder bzw. Medien im Klappfeld nach Schlüssel (Tests; nach <see cref="BuildPanel"/>).</summary>
    internal IReadOnlyDictionary<string, ToggleButton> FormatChips => _formatChips;

    /// <summary>Die Knöpfe der Bandfarben (Tests).</summary>
    internal IReadOnlyDictionary<TapeColor, ToggleButton> ColorChips => _colorChips;

    /// <summary>Das Feld der Länge im Klappfeld; null = keins (Tests).</summary>
    internal NumericUpDown? LengthBox => _length;

    /// <summary>Der Hinweis unter dem Feld der Länge, wenn die Länge des Etiketts außerhalb der Grenzen liegt (Tests).</summary>
    internal TextBlock? LengthNote => _lengthNote;

    /// <summary>Die aktuelle Ansicht des Mediums.</summary>
    internal MediaView View => MediaView.For(_state, _session.Setup);

    private void OnSettings(PlaketteSettings old, PlaketteSettings now)
    {
        Refresh();
        _canvas.InvalidateVisual();
    }

    private void OnTapeColor()
    {
        _canvas.InvalidateVisual();
        SyncColors();
    }

    /// <summary>Zeigt Familie, Material und Größe des bearbeiteten Etiketts.</summary>
    public void Refresh()
    {
        var view = View;
        var setup = _session.Setup;
        _icon.Content = view.Family is { } family ? DeviceIcons.Create(family.Type, 18) : DeviceIcons.Create(DeviceIcons.GenericLabel, 18);
        _name.Text = view.Family?.DisplayName ?? PrinterUxStrings.PrinterUx_Chip_Unknown;
        // C16c: das Material des Etiketts als Symbol vor den Angaben (Band, Rolle, Trägerband, Bogen)
        MediaShown = MediaOf(view);
        _mediaIcon.Content = DeviceIcons.Create(MediaShown, 15);
        _detail.Text = Detail(view, setup);
        string media = view.Look == MediaLook.Sheet ? PrinterFamilies.MediaName(MediaKind.Paper) : Catalog.StockPicker.Media(setup.Media);
        var tip = PrinterUxUi.Join(_name.Text, view.Printer?.Name, PrinterLanguages.DisplayName(view.Language), media, _detail.Text);
        ToolTip.SetTip(_chip, tip + "\n" + PrinterUxStrings.PrinterUx_Chip_Tip);
        AutomationProperties.SetName(_chip, tip);
        if (_flyout.IsOpen) SyncPanel();
    }

    /// <summary>Das Material, dessen Symbol der Chip zeigt (Tests).</summary>
    internal MediaKind MediaShown { get; private set; }

    /// <summary>Das Material einer Ansicht: Band, Rolle, Bogen bzw. – ohne eigene Ansicht – das der Familie, sonst Trägerband.</summary>
    internal static MediaKind MediaOf(MediaView view) => view.Look switch
    {
        MediaLook.Tape => MediaKind.LaminatedTape,
        MediaLook.RollContinuous or MediaLook.RollDieCut => MediaKind.RollMedia,
        MediaLook.Sheet => MediaKind.Paper,
        MediaLook.Plain => view.Family?.Media ?? MediaKind.LinerLabels,
        _ => MediaKind.LinerLabels,
    };

    /// <summary>„12-mm-Band · 50 mm“, „Endlosmaterial 62 mm · 100 mm“ bzw. „Etiketten auf Trägerband · 100 × 50 mm“.</summary>
    internal static string Detail(MediaView view, LabelSetup setup)
    {
        string size = string.Format(CultureInfo.CurrentCulture, PrinterUxStrings.PrinterUx_Chip_Size, Mm(setup.WidthMm), Mm(setup.HeightMm));
        switch (view.Look)
        {
            case MediaLook.Tape:
                return BrotherPtMedia.Find(setup) is { } tape
                    ? PrinterUxUi.Join(tape.DisplayName, string.Format(CultureInfo.CurrentCulture, PrinterUxStrings.PrinterUx_Chip_Length, Mm(setup.WidthMm)))
                    : PrinterUxUi.Join(PrinterUxStrings.PrinterUx_Chip_NoTape, size);
            case MediaLook.RollContinuous:
            case MediaLook.RollDieCut:
                return BrotherQlMedia.Find(setup) is { } medium
                    ? PrinterUxUi.Join(medium.DisplayName, medium.DieCut ? null : string.Format(CultureInfo.CurrentCulture, PrinterUxStrings.PrinterUx_Chip_Length, Mm(setup.HeightMm)))
                    : PrinterUxUi.Join(PrinterUxStrings.PrinterUx_Chip_NoMedium, size);
            default:
                return size;
        }
    }

    private static string Mm(double value) => value.ToString("0.#", CultureInfo.CurrentCulture);

    // ================= Klappfeld =================

    /// <summary>Nur <c>--screenshots</c>: das Klappfeld als eigenes Element (es erscheint in Bildern des Hauptfensters nicht).</summary>
    internal Control DetachPanelForScreenshot()
    {
        var border = (Border)_flyout.Content!;
        _flyout.Content = null;
        return border;
    }

    /// <summary>Baut das Klappfeld für das aktuelle Medium (beim Öffnen; Tests rufen es direkt).</summary>
    internal void BuildPanel()
    {
        _panel.Children.Clear();
        _formatChips.Clear();
        _colorChips.Clear();
        _length = null;
        _lengthNote = null;
        var view = View;
        if (view.Family is { } family) _panel.Children.Add(PrinterUxUi.FamilyHeader(family, view.Printer?.Name));
        else _panel.Children.Add(PrinterUxUi.Text(PrinterUxStrings.PrinterUx_Chip_Unknown, "bodyStrong"));

        var formats = view.Family is { } f && f.Type is DeviceType.TapeLabeler or DeviceType.LabelRoll
            ? PrinterFamilies.Formats(f, _state.Stocks.Entries)
            : [];
        if (view.Look == MediaLook.Tape)
        {
            AddChips(PrinterUxStrings.PrinterUx_Start_Tapes, formats);
            AddLength(PrinterUxStrings.PrinterUx_Start_Length, LengthAxis.Width, view.Look);
            _panel.Children.Add(PrinterUxUi.Heading(PrinterUxStrings.PrinterUx_Chip_TapeColor));
            var colors = new WrapPanel();
            foreach (var color in Enum.GetValues<TapeColor>())
            {
                var swatch = new Border { Width = 18, Height = 18, CornerRadius = new CornerRadius(9), BorderThickness = new Thickness(1), Background = new ImmutableSolidColorBrush(MediaView.TapeFill(color)) };
                swatch.SetResource(Border.BorderBrushProperty, "TextFillColorTertiaryBrush");
                var name = PrinterFamilies.Text("TapeColor", color.ToString());
                var chip = PrinterUxUi.Chip(swatch, name);
                chip.Padding = new Thickness(6);
                chip.MinHeight = 0;
                ToolTip.SetTip(chip, name);
                chip.Click += (_, _) => _state.SetTapeColor(color);
                _colorChips[color] = chip;
                colors.Children.Add(chip);
            }
            _panel.Children.Add(colors);
            _panel.Children.Add(PrinterUxUi.Text(PrinterUxStrings.PrinterUx_Chip_TapeColorNote, "caption"));
        }
        else if (view.Look is MediaLook.RollContinuous or MediaLook.RollDieCut)
        {
            AddChips(PrinterUxStrings.PrinterUx_Start_Continuous, [.. formats.Where(x => x.Length != LengthAxis.None)]);
            AddChips(PrinterUxStrings.PrinterUx_Start_DieCut, [.. formats.Where(x => x.Length == LengthAxis.None)]);
            if (view.Look == MediaLook.RollContinuous) AddLength(PrinterUxStrings.PrinterUx_Start_Length, LengthAxis.Height, view.Look);
        }
        else if (view.Look == MediaLook.Continuous)
        {
            AddLength(PrinterUxStrings.PrinterUx_Start_Length, LengthAxis.Height, view.Look);
        }
        var properties = PrinterUxUi.Link(PrinterUxStrings.PrinterUx_Chip_Properties, back: false);
        properties.Margin = new Thickness(-6, 10, 0, 0);
        properties.Click += (_, _) =>
        {
            _flyout.Hide();
            _openProperties();
        };
        _panel.Children.Add(properties);
        SyncPanel();
    }

    private void AddChips(string heading, IReadOnlyList<FamilyFormat> formats)
    {
        if (formats.Count == 0) return;
        _panel.Children.Add(PrinterUxUi.Heading(heading));
        var row = new WrapPanel();
        foreach (var format in formats)
        {
            var chip = PrinterUxUi.Chip(ShortName(format), format.Name);
            chip.Padding = new Thickness(10, 5);
            chip.MinHeight = 0;
            ToolTip.SetTip(chip, format.Name);
            chip.Click += (_, _) => ApplyFormat(format);
            _formatChips[format.Key] = chip;
            row.Children.Add(chip);
        }
        _panel.Children.Add(row);
    }

    /// <summary>Kurzer Name für das Klappfeld: Bandbreite bzw. Rollenbreite („12 mm“), gestanzt „62 × 29“.</summary>
    private static string ShortName(FamilyFormat format) => format.Length switch
    {
        LengthAxis.Width => string.Format(CultureInfo.CurrentCulture, PrinterUxStrings.PrinterUx_Chip_Mm, Mm(format.HeightMm)),
        LengthAxis.Height => string.Format(CultureInfo.CurrentCulture, PrinterUxStrings.PrinterUx_Chip_Mm, Mm(format.WidthMm)),
        _ => string.Format(CultureInfo.CurrentCulture, PrinterUxStrings.PrinterUx_Chip_Size, Mm(format.WidthMm), Mm(format.HeightMm)),
    };

    /// <summary>
    /// Die erlaubte Länge entlang des Materials in mm: beim P-touch-Band die Grenzen der Bandtabelle, bei Brother-QL-Endlosband
    /// die der Medientabelle (wie „Neues Etikett“), sonst die des Etikettmodells.
    /// </summary>
    internal static (double Min, double Max) LengthRange(LengthAxis axis, MediaLook look)
    {
        if (axis == LengthAxis.Width) return (BrotherPtMedia.MinLengthMm, BrotherPtMedia.MaxLengthMm);
        if (look == MediaLook.RollContinuous) return (BrotherQlMedia.MinContinuousMm, Math.Min(BrotherQlMedia.MaxContinuousMm, LabelSetup.MaxHeightMm));
        return (LabelSetup.MinHeightMm, LabelSetup.MaxHeightMm);
    }

    private void AddLength(string label, LengthAxis axis, MediaLook look)
    {
        var box = new NumericUpDown { Width = 140, Increment = 1, FormatString = "0.#", ParsingNumberStyle = NumberStyles.Float, HorizontalAlignment = HorizontalAlignment.Left };
        var (min, max) = LengthRange(axis, look);
        box.Minimum = (decimal)min;
        box.Maximum = (decimal)max;
        AutomationProperties.SetName(box, label);
        box.ValueChanged += (_, _) =>
        {
            if (_syncing || box.Value is not { } value) return;
            SetLength(axis, (double)value);
            // Das Feld zeigt die übernommene, ggf. auf die Grenzen gesetzte Länge (auch ohne geöffnetes Klappfeld)
            SyncPanel();
        };
        box.Tag = axis;
        _length = box;
        var unit = PrinterUxUi.Text(Strings.App_Unit_Mm, "caption");
        unit.VerticalAlignment = VerticalAlignment.Center;
        unit.Margin = new Thickness(8, 0, 0, 0);
        _panel.Children.Add(PrinterUxUi.Heading(label));
        _panel.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Children = { box, unit } });
        _lengthNote = PrinterUxUi.Text("", "caption");
        _lengthNote.SetResource(TextBlock.ForegroundProperty, "SystemFillColorCautionBrush");
        _lengthNote.Margin = new Thickness(0, 4, 0, 0);
        _lengthNote.IsVisible = false;
        _panel.Children.Add(_lengthNote);
    }

    /// <summary>
    /// Der Hinweis zu einer Länge außerhalb der Grenzen <paramref name="min"/> … <paramref name="max"/> von
    /// <see cref="LengthRange"/>, mit denselben Texten wie die Prüfung beim Druck: P-touch-Band bzw. Endlosmaterial.
    /// </summary>
    internal static string LengthNoteText(LengthAxis axis, double min, double max, double mm) =>
        string.Format(CultureInfo.CurrentCulture, axis == LengthAxis.Width ? PtRasterStrings.PtRaster_Reason_Length : QlRasterStrings.QlRaster_Reason_Length,
            Mm(min), Mm(max), Mm(mm));

    /// <summary>Gleicht Knöpfe und Felder dem Etikett an.</summary>
    private void SyncPanel()
    {
        _syncing = true;
        try
        {
            var setup = _session.Setup;
            var view = View;
            string? key = view.Family is { } family ? PrinterFamilies.FormatKey(family, setup) : null;
            foreach (var (k, chip) in _formatChips) chip.IsChecked = k == key;
            if (_length is { Tag: LengthAxis axis } box)
            {
                // Eine Länge außerhalb der Grenzen (z. B. 10 mm Endlosband aus den Etiketteigenschaften oder einer älteren
                // Datei) zeigt das Feld so, wie sie ist, mit Hinweis – sonst kürzte es sie still auf die Grenze, ohne dass
                // das Etikett sich ändert. Eine neue Eingabe setzt die Länge wieder in die Grenzen (SetLength).
                double mm = axis == LengthAxis.Width ? setup.WidthMm : setup.HeightMm;
                var (min, max) = LengthRange(axis, view.Look);
                bool outside = double.IsFinite(mm) && (mm < min - 1e-9 || mm > max + 1e-9);
                decimal shown = double.IsFinite(mm) ? (decimal)Math.Round(mm, 1) : (decimal)min;
                box.Minimum = Math.Min((decimal)min, shown);
                box.Maximum = Math.Max((decimal)max, shown);
                box.Value = shown;
                if (_lengthNote is { } note)
                {
                    note.Text = outside ? LengthNoteText(axis, min, max, mm) : "";
                    note.IsVisible = outside;
                }
            }
        }
        finally
        {
            _syncing = false;
        }
        SyncColors();
    }

    private void SyncColors()
    {
        foreach (var (color, chip) in _colorChips) chip.IsChecked = color == _state.TapeColor;
    }

    /// <summary>
    /// Übernimmt ein Band bzw. Medium (Breite quer zum Material; die Länge bleibt beim Band bzw. Endlosband). Die Bindung an
    /// die Etikettenvorlage folgt: an das Format, wenn die Maße dazu passen, sonst bleibt die bisherige nur, wenn sie noch
    /// passt (<see cref="PrinterFamilies.KeepMatchingStock"/>).
    /// </summary>
    internal void ApplyFormat(FamilyFormat format)
    {
        var look = View.Look;
        _session.Edit(_ =>
        {
            var label = _session.CurrentLabel;
            var setup = label.Setup ??= new LabelSetup();
            switch (format.Length)
            {
                case LengthAxis.Width:
                    setup.HeightMm = format.HeightMm;
                    break;
                case LengthAxis.Height:
                    setup.WidthMm = format.WidthMm;
                    break;
                default:
                    setup.WidthMm = format.WidthMm;
                    setup.HeightMm = format.HeightMm;
                    break;
            }
            setup.Media = format.Media;
            PrinterFamilies.KeepMatchingStock(label, format.Stock, _state.Stocks.Find(label.StockId));
        }, description: string.Format(CultureInfo.CurrentCulture, PrinterUxStrings.PrinterUx_Chip_HistoryMedium, format.Name));
        Refresh();
        // Endlosband ↔ gestanzt: das Feld der Länge kommt bzw. geht
        if (View.Look != look) BuildPanel();
        else SyncPanel();
    }

    /// <summary>
    /// Setzt die Länge entlang des Materials (Band: Etikettenbreite, Rolle: Etikettenhöhe) in den Grenzen von
    /// <see cref="LengthRange"/>; ein Schritt je Feld. Passt die Etikettenvorlage danach nicht mehr, wird die Bindung gelöst.
    /// </summary>
    internal void SetLength(LengthAxis axis, double mm)
    {
        var (min, max) = LengthRange(axis, View.Look);
        _session.Edit(_ =>
        {
            var label = _session.CurrentLabel;
            var setup = label.Setup ??= new LabelSetup();
            if (axis == LengthAxis.Width) setup.WidthMm = Math.Clamp(mm, min, max);
            else setup.HeightMm = Math.Clamp(mm, min, max);
            PrinterFamilies.KeepMatchingStock(label, _state.Stocks.Find(label.StockId));
        }, mergeKey: "c15:length", description: PrinterUxStrings.PrinterUx_Chip_HistoryLength);
        Refresh();
    }
}
