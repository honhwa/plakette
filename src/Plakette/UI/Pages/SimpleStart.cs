// SPDX-License-Identifier: MIT
using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Plakette.Core.Devices;
using Plakette.Core.Model;
using Plakette.Core.Printing;
using Plakette.Core.Printing.Languages;
using Plakette.Core.Resources;
using Plakette.Core.Settings;
using Plakette.UI.PrinterUx;

namespace Plakette.UI.Pages;

/// <summary>
/// Die Seite Start in der einfachen Ansicht: „Drucker einrichten“, solange kein echter Drucker eingerichtet ist, und
/// „Neues Etikett“ für den aktuellen Drucker mit einem Klick – im Format der geladenen Rolle des Druckers, wenn sie
/// bekannt ist, sonst mit einer kleinen Formatauswahl nur für diesen Drucker. „Anderer Drucker oder anderes Format“ führt
/// zur vollständigen Auswahl „Für welchen Drucker?“ (<see cref="OtherRequested"/>). Öffnen, Import und „Zuletzt verwendet“
/// stellt die Seite selbst.
/// </summary>
internal sealed class SimpleStart
{
    /// <summary>Höchstzahl der Formate als Knopf in der einfachen Ansicht.</summary>
    internal const int MaxFormatChips = 6;

    /// <summary>Symbol „Drucker“ der Symbolschrift (wie „Drucker einrichten“ auf der Seite Drucken).</summary>
    private const string PrinterGlyph = "";

    /// <summary>Symbol „Hinzufügen“ der Symbolschrift (wie „Etikett anlegen“).</summary>
    private const string AddGlyph = "";

    private readonly AppState _state;
    private readonly StackPanel _setupHost;
    private readonly StackPanel _newHost;
    private readonly Dictionary<string, ToggleButton> _chips = new(StringComparer.Ordinal);
    private TextBlock _formatText = null!;

    /// <summary>Baut die Karten in <paramref name="setupHost"/> („Drucker einrichten“) und <paramref name="newHost"/> („Neues Etikett“).</summary>
    public SimpleStart(AppState state, StackPanel setupHost, StackPanel newHost)
    {
        _state = state;
        _setupHost = setupHost;
        _newHost = newHost;

        SetupButton = new Button { Classes = { "accent" }, VerticalAlignment = VerticalAlignment.Center };
        SetupButton.Content = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Children = { new TextBlock { Text = PrinterGlyph, Classes = { "glyph" } }, new TextBlock { Text = PrinterStrings.Printers_SetUp, VerticalAlignment = VerticalAlignment.Center } },
        };
        AutomationProperties.SetName(SetupButton, PrinterStrings.Printers_SetUp);
        SetupButton.Click += (_, _) => _state.RequestPage("drucker");
        SetupCard = new SettingCard
        {
            Glyph = PrinterGlyph,
            Header = PageStrings.Page_Start_Simple_SetupTitle,
            Description = PageStrings.Page_Start_Simple_SetupText,
            Content = SetupButton,
        };
        _setupHost.Children.Add(SetupCard);

        CreateButton = new Button { Classes = { "accent" }, Padding = new Thickness(20, 10), FontSize = 15, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 16, 0, 0) };
        CreateButton.Content = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Children = { new TextBlock { Text = AddGlyph, Classes = { "glyph" } }, new TextBlock { Text = PageStrings.Page_Start_Simple_Create, VerticalAlignment = VerticalAlignment.Center } },
        };
        AutomationProperties.SetName(CreateButton, PageStrings.Page_Start_Simple_Create);
        CreateButton.Click += (_, _) => Ui.Run(_state, async () =>
        {
            if (await CreateAsync()) _state.RequestPage("designer");
        }, Strings.App_Command_New);
        OtherLink = PrinterUxUi.Link(PageStrings.Page_Start_Simple_Other, back: false);
        OtherLink.Margin = new Thickness(-6, 8, 0, 0);
        OtherLink.HorizontalAlignment = HorizontalAlignment.Left;
        OtherLink.Click += (_, _) => OtherRequested?.Invoke();
        Refresh();
    }

    // ================= Zustand (auch für Tests) =================

    /// <summary>„Anderer Drucker oder anderes Format“ wurde gewählt.</summary>
    public event Action? OtherRequested;

    /// <summary>Karte „Drucker einrichten“.</summary>
    internal SettingCard SetupCard { get; }

    /// <summary>Knopf „Drucker einrichten“.</summary>
    internal Button SetupButton { get; }

    /// <summary>Die Karte „Neues Etikett“.</summary>
    internal Border NewCard { get; private set; } = null!;

    /// <summary>„Neues Etikett anlegen“.</summary>
    internal Button CreateButton { get; }

    /// <summary>„Anderer Drucker oder anderes Format“.</summary>
    internal Button OtherLink { get; }

    /// <summary>Der Drucker, für den das neue Etikett gedacht ist; null = keiner eingerichtet.</summary>
    public PrinterDefinition? Printer { get; private set; }

    /// <summary>Die Familie des Druckers; null ohne Drucker.</summary>
    public PrinterFamily? Family { get; private set; }

    /// <summary>Das gewählte Format; null = Größe wie zuletzt angelegt.</summary>
    public FamilyFormat? Format { get; private set; }

    /// <summary>Ist <see cref="Format"/> die geladene Rolle des Druckers (dann gibt es keine Formatauswahl)?</summary>
    public bool FromLoadedMedia { get; private set; }

    /// <summary>Die Knöpfe der Formate nach Schlüssel (leer bei geladener Rolle oder ohne Drucker).</summary>
    internal IReadOnlyDictionary<string, ToggleButton> FormatChips => _chips;

    /// <summary>Die Zeile mit Format bzw. Größe unter dem Druckernamen.</summary>
    internal string FormatText => _formatText.Text ?? "";

    // ================= Auswahl =================

    /// <summary>Ist ein echter Drucker eingerichtet (keine Datei und keine Gruppe)?</summary>
    internal static bool HasRealPrinter(PlaketteSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return settings.Printers.Any(p => p.Kind is not (PrinterKind.File or PrinterKind.Group));
    }

    /// <summary>
    /// Der Drucker für ein neues Etikett: der unter „Neue Etiketten“ eingestellte, sonst der Standarddrucker, sonst der erste
    /// eingerichtete – jeweils nur einer mit bekannter Familie (keine Gruppe); null = keiner.
    /// </summary>
    internal static PrinterDefinition? CurrentPrinter(PlaketteSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var usable = settings.Printers.Where(p => PrinterFamilies.ForPrinter(p) is not null).ToList();
        PrinterDefinition? ById(string? id) => id is null ? null : usable.FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase));
        return ById(settings.NewLabelPrinterId) ?? ById(settings.DefaultPrinterId) ?? usable.FirstOrDefault();
    }

    /// <summary>
    /// Das vorgewählte Format eines Druckers aus seiner gemerkten geladenen Rolle (<see cref="PrinterDefinition.LoadedMedia"/>):
    /// bei Brother P-touch das Band dieser Breite, bei Brother QL das Endlosband bzw. gestanzte Etikett dieser Maße, sonst das
    /// passende Format aus <paramref name="formats"/> mit der Materialart der Rolle oder ein eigenes in ihren Maßen
    /// (Endlosmaterial mit der Länge <paramref name="continuousLengthMm"/>). null = keine Rolle gemerkt, Maße reichen nicht
    /// oder das Gerät kennt das Material nicht.
    /// </summary>
    internal static FamilyFormat? LoadedFormat(PrinterDefinition printer, PrinterFamily family, IReadOnlyList<FamilyFormat> formats, double continuousLengthMm)
    {
        ArgumentNullException.ThrowIfNull(printer);
        ArgumentNullException.ThrowIfNull(family);
        ArgumentNullException.ThrowIfNull(formats);
        if (printer.LoadedMedia is not { WidthMm: { } width } loaded) return null;
        static bool Near(double a, double b) => Math.Abs(a - b) < 0.5;
        bool continuous = loaded.Media == MediaType.Continuous;
        switch (family.Type)
        {
            case DeviceType.TapeLabeler:
                return BrotherPtMedia.Find(width) is { } tape ? formats.FirstOrDefault(f => Math.Abs(f.HeightMm - tape.NominalMm) < 0.05) : null;
            case DeviceType.LabelRoll:
                if (continuous || loaded.LengthMm is null)
                    return formats.FirstOrDefault(f => f.Length != LengthAxis.None && Near(f.WidthMm, width));
                return formats.FirstOrDefault(f => f.Length == LengthAxis.None && Near(f.WidthMm, width) && Near(f.HeightMm, loaded.LengthMm.Value));
        }
        if (continuous)
        {
            return formats.FirstOrDefault(f => f.Media == MediaType.Continuous && Near(f.WidthMm, width))
                ?? Own(width, continuousLengthMm, MediaType.Continuous);
        }
        if (loaded.LengthMm is not { } length) return null;
        var media = loaded.Media ?? MediaType.Gap;
        return formats.FirstOrDefault(f => f.Media == media && Near(f.WidthMm, width) && Near(f.HeightMm, length) && (f.Stock?.Columns ?? 1) <= 1 && (f.Stock?.Rows ?? 1) <= 1)
            ?? Own(width, length, media);
    }

    /// <summary>Ein eigenes Format in den Maßen der Rolle (in den Grenzen eines Etiketts).</summary>
    private static FamilyFormat Own(double widthMm, double heightMm, MediaType media)
    {
        double width = Math.Clamp(widthMm, LabelSetup.MinWidthMm, LabelSetup.MaxWidthMm);
        double height = Math.Clamp(heightMm, LabelSetup.MinHeightMm, LabelSetup.MaxHeightMm);
        var name = string.Format(CultureInfo.CurrentCulture, PageStrings.Page_Start_SizeMm, Mm(width), Mm(height));
        return new FamilyFormat("loaded", name, width, height, media, LengthAxis.None, null);
    }

    private static string Mm(double value) => value.ToString("0.##", CultureInfo.CurrentCulture);

    // ================= Aufbau =================

    /// <summary>Baut beide Karten nach den Einstellungen neu (eingerichtete Drucker, geladene Rolle).</summary>
    public void Refresh()
    {
        var settings = _state.Settings;
        SetupCard.IsVisible = !HasRealPrinter(settings);
        Printer = CurrentPrinter(settings);
        Family = Printer is null ? null : PrinterFamilies.ForPrinter(Printer);
        _chips.Clear();
        Format = null;
        FromLoadedMedia = false;

        var stack = new StackPanel();
        stack.Children.Add(PrinterUxUi.Text(PageStrings.Page_Start_NewTitle, "subtitle"));

        var icon = DeviceIcons.Circle(Family?.Type, 44, connection: Printer is null ? ConnectionKinds.None : DeviceIcons.ConnectionOf(Printer.Kind));
        icon.VerticalAlignment = VerticalAlignment.Center;
        var name = PrinterUxUi.Text(Printer is null ? PageStrings.Page_Start_Simple_General
            : string.Format(CultureInfo.CurrentCulture, PageStrings.Page_Start_Simple_For, Printer.Name), "bodyStrong");
        _formatText = PrinterUxUi.Text("", "caption");
        _formatText.Margin = new Thickness(0, 2, 0, 0);
        var texts = new StackPanel { Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Children = { name, _formatText } };
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), Margin = new Thickness(0, 12, 0, 0) };
        row.Children.Add(icon);
        Grid.SetColumn(texts, 1);
        row.Children.Add(texts);
        stack.Children.Add(row);

        if (Printer is { } printer && Family is { } family)
        {
            var formats = NewLabelChooser.FormatsFor(family, _state);
            // Vorgewählt: die geladene Rolle des Druckers (später die gemeinsame Vorwahl je Drucker)
            if (LoadedFormat(printer, family, formats, settings.NewLabelHeightMm) is { } loaded)
            {
                Format = loaded;
                FromLoadedMedia = true;
            }
            else if (formats.Count > 0)
            {
                var preferred = NewLabelChooser.DefaultFormat(family, formats);
                var shown = formats.Take(MaxFormatChips).ToList();
                if (preferred is not null && !shown.Contains(preferred)) shown = [preferred, .. formats.Where(f => f != preferred).Take(MaxFormatChips - 1)];
                stack.Children.Add(PrinterUxUi.Heading(PageStrings.Page_Start_Simple_Format));
                var chips = new WrapPanel();
                foreach (var format in shown)
                {
                    var chip = PrinterUxUi.Chip(format.Name, format.Name);
                    chip.Click += (_, _) => Select(format);
                    _chips[format.Key] = chip;
                    chips.Children.Add(chip);
                }
                stack.Children.Add(chips);
                Format = preferred;
            }
        }

        foreach (var reused in new Control[] { CreateButton, OtherLink })
            if (reused.Parent is Panel panel) panel.Children.Remove(reused);
        stack.Children.Add(CreateButton);
        stack.Children.Add(OtherLink);
        NewCard = new Border { Child = stack };
        NewCard.Classes.Add("hero");
        _newHost.Children.Clear();
        _newHost.Children.Add(NewCard);
        Select(Format);
    }

    /// <summary>Wählt ein Format (null = Größe wie zuletzt angelegt) und zeigt es an.</summary>
    public void Select(FamilyFormat? format)
    {
        Format = format;
        foreach (var (key, chip) in _chips) chip.IsChecked = format is not null && key == format.Key;
        if (format is null)
        {
            var settings = _state.Settings;
            _formatText.Text = string.Format(CultureInfo.CurrentCulture, PageStrings.Page_Start_SizeMm, Mm(settings.NewLabelWidthMm), Mm(settings.NewLabelHeightMm));
        }
        else
        {
            _formatText.Text = FromLoadedMedia ? string.Format(CultureInfo.CurrentCulture, PageStrings.Page_Start_Simple_Loaded, format.Name) : format.Name;
        }
    }

    // ================= Anlegen =================

    /// <summary>Legt das Etikett an (nach Rückfrage bei ungespeicherten Änderungen); false, wenn nichts angelegt wurde.</summary>
    public Task<bool> CreateAsync()
    {
        var settings = _state.Settings;
        if (Printer is not { } printer || Family is not { } family)
            return _state.NewAsync(new LabelSetup { WidthMm = settings.NewLabelWidthMm, HeightMm = settings.NewLabelHeightMm, Dpi = settings.NewLabelDpi });
        double width = Format?.WidthMm ?? settings.NewLabelWidthMm, height = Format?.HeightMm ?? settings.NewLabelHeightMm;
        width = Math.Clamp(width, LabelSetup.MinWidthMm, LabelSetup.MaxWidthMm);
        height = Math.Clamp(height, LabelSetup.MinHeightMm, LabelSetup.MaxHeightMm);
        return _state.NewForPrinterAsync(NewLabelChooser.Properties(_state, printer, family, Format, width, height, NewLabelChooser.PreferredDpi(family, printer)));
    }
}
