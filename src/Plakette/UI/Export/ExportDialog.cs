// SPDX-License-Identifier: MIT
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Plakette.Core.Export;
using Plakette.Core.Extensibility;
using Plakette.Core.Model;
using Plakette.Core.Resources;

namespace Plakette.UI.Export;

/// <summary>Was exportiert werden soll: Exporter, Auflösung, Einstellungen, alle Etiketten der Datei.</summary>
/// <param name="Exporter">Der Exporter (PDF, PNG, SVG oder eines Moduls).</param>
/// <param name="Dpi">Auflösung; null = die des Etiketts.</param>
/// <param name="Settings">Einstellungen (<see cref="ExportKeys"/>).</param>
/// <param name="AllLabels">Alle Etiketten der Datei statt nur des aktuellen.</param>
internal sealed record ExportRequest(ILabelExporter Exporter, int? Dpi, IReadOnlyDictionary<string, string> Settings, bool AllLabels = false);

/// <summary>
/// Dialog „Exportieren“ (B13, E6): Format, Darstellung (Vektor oder wie gedruckt), Auflösung, Farben, Bogen mit
/// Spalten, Zeilen, Rändern und Abständen, Umriss, Proof, PDF/A und welche Etiketten. Was ein Format nicht verwendet,
/// ist ausgegraut. Die letzte Wahl bleibt für die Sitzung.
/// </summary>
internal sealed class ExportDialog
{
    private static ExportRequest? s_last;

    private readonly IReadOnlyList<ILabelExporter> _exporters;
    private readonly bool _canAllLabels;

    /// <summary>Formatwahl.</summary>
    internal ComboBox Format { get; } = new() { MinWidth = 220 };
    /// <summary>Vektor / wie gedruckt.</summary>
    internal ComboBox Mode { get; } = new() { MinWidth = 220 };
    /// <summary>Auflösung.</summary>
    internal ComboBox Dpi { get; } = new() { MinWidth = 220 };
    /// <summary>Farben setzen.</summary>
    internal CheckBox Colors { get; } = new() { Content = ExportStrings.Export_Ui_Colors };
    /// <summary>Druckfarbe.</summary>
    internal TextBox Foreground { get; } = new() { Text = "#000000", Width = 100 };
    /// <summary>Hintergrund.</summary>
    internal TextBox Background { get; } = new() { Text = "#FFFFFF", Width = 100 };
    /// <summary>Bogen.</summary>
    internal ComboBox Sheet { get; } = new() { MinWidth = 220 };
    /// <summary>Querformat.</summary>
    internal CheckBox Landscape { get; } = new() { Content = ExportStrings.Export_Ui_Landscape };
    /// <summary>Spalten (leer = so viele, wie passen).</summary>
    internal TextBox Columns { get; } = new() { Width = 70 };
    /// <summary>Zeilen (leer = so viele, wie passen).</summary>
    internal TextBox Rows { get; } = new() { Width = 70 };
    /// <summary>Ränder links/oben und Abstände in mm (leer = Einrichtung des Etiketts).</summary>
    internal TextBox MarginLeft { get; } = new() { Width = 70 };
    internal TextBox MarginTop { get; } = new() { Width = 70 };
    internal TextBox GapX { get; } = new() { Width = 70 };
    internal TextBox GapY { get; } = new() { Width = 70 };
    /// <summary>Umriss.</summary>
    internal CheckBox Outline { get; } = new() { Content = ExportStrings.Export_Ui_Outline };
    /// <summary>Proof-Zeile.</summary>
    internal CheckBox Proof { get; } = new() { Content = ExportStrings.Export_Ui_Proof };
    /// <summary>PDF/A.</summary>
    internal CheckBox PdfA { get; } = new() { Content = ExportStrings.Export_Ui_PdfA };
    /// <summary>Alle Etiketten der Datei.</summary>
    internal CheckBox AllLabels { get; } = new() { Content = ExportStrings.Export_Ui_AllLabels };
    /// <summary>Fehler der Eingaben.</summary>
    internal TextBlock Error { get; } = new() { TextWrapping = TextWrapping.Wrap, IsVisible = false };

    /// <summary>Der Inhalt des Dialogs.</summary>
    internal Control Content { get; }

    /// <summary>Der zuletzt geöffnete Dialog (Tests ohne Bildschirm).</summary>
    internal static ExportDialog? Current { get; private set; }

    /// <summary>Baut den Dialog; <paramref name="preferred"/> wählt das Format vor (Kennung).</summary>
    internal ExportDialog(IReadOnlyList<ILabelExporter> exporters, string? preferred, bool canAllLabels)
    {
        _exporters = exporters;
        _canAllLabels = canAllLabels;
        foreach (var exporter in exporters)
            Format.Items.Add(new ComboBoxItem { Content = exporter.DisplayName + "  (" + string.Join(", ", exporter.Extensions) + ")", Tag = exporter });
        Mode.Items.Add(new ComboBoxItem { Content = ExportStrings.Export_Ui_ModeVector, Tag = "vector" });
        Mode.Items.Add(new ComboBoxItem { Content = ExportStrings.Export_Ui_ModePrinted, Tag = "printed" });
        Dpi.Items.Add(new ComboBoxItem { Content = ExportStrings.Export_Ui_DpiLabel, Tag = 0 });
        foreach (var dpi in Units.SupportedDpi) Dpi.Items.Add(new ComboBoxItem { Content = dpi.ToString(CultureInfo.CurrentCulture) + " dpi", Tag = dpi });
        Sheet.Items.Add(new ComboBoxItem { Content = ExportStrings.Export_Ui_SheetLabel, Tag = "label" });
        Sheet.Items.Add(new ComboBoxItem { Content = ExportStrings.Export_Ui_SheetSingle, Tag = "single" });
        foreach (var name in new[] { "A4", "A5", "A3", "A6", "Letter", "Legal" }) Sheet.Items.Add(new ComboBoxItem { Content = name, Tag = name.ToLowerInvariant() });
        Error.SetResource(TextBlock.ForegroundProperty, "SystemFillColorCriticalBrush");
        AllLabels.IsVisible = canAllLabels;

        var last = s_last;
        int format = Math.Max(0, IndexOf(e => string.Equals(e.Id, preferred ?? last?.Exporter.Id, StringComparison.OrdinalIgnoreCase)));
        Format.SelectedIndex = exporters.Count == 0 ? -1 : format;
        Mode.SelectedIndex = last?.Settings.TryGetValue(ExportKeys.Mode, out var m) == true && m == "printed" ? 1 : 0;
        Dpi.SelectedIndex = last?.Dpi is { } d ? Math.Max(0, Units.SupportedDpi.ToList().IndexOf(d) + 1) : 0;
        Sheet.SelectedIndex = 0;
        if (last is not null) Restore(last);
        Format.SelectionChanged += (_, _) => UpdateEnabled();
        Colors.IsCheckedChanged += (_, _) => UpdateEnabled();
        Sheet.SelectionChanged += (_, _) => UpdateEnabled();

        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), RowSpacing = 8, ColumnSpacing = 12 };
        int row = 0;
        void Add(string label, Control control)
        {
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var text = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetRow(text, row);
            Grid.SetRow(control, row);
            Grid.SetColumn(control, 1);
            grid.Children.Add(text);
            grid.Children.Add(control);
            row++;
        }
        StackPanel Row(params Control[] controls)
        {
            var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            foreach (var c in controls) panel.Children.Add(c);
            return panel;
        }
        TextBlock Caption(string text) => new() { Text = text, VerticalAlignment = VerticalAlignment.Center };
        Add(ExportStrings.Export_Ui_Format, Format);
        Add(ExportStrings.Export_Ui_Mode, Mode);
        Add(ExportStrings.Export_Ui_Dpi, Dpi);
        Add(ExportStrings.Export_Ui_ColorRow, Row(Colors, Caption(ExportStrings.Export_Ui_Foreground), Foreground, Caption(ExportStrings.Export_Ui_Background), Background));
        Add(ExportStrings.Export_Ui_Sheet, Row(Sheet, Landscape));
        Add(ExportStrings.Export_Ui_Grid, Row(Caption(ExportStrings.Export_Ui_Columns), Columns, Caption(ExportStrings.Export_Ui_Rows), Rows));
        Add(ExportStrings.Export_Ui_Margins, Row(Caption(ExportStrings.Export_Ui_MarginLeft), MarginLeft, Caption(ExportStrings.Export_Ui_MarginTop), MarginTop));
        Add(ExportStrings.Export_Ui_Gaps, Row(Caption(ExportStrings.Export_Ui_GapX), GapX, Caption(ExportStrings.Export_Ui_GapY), GapY));
        Add("", new StackPanel { Spacing = 4, Children = { Outline, Proof, PdfA, AllLabels } });
        var hint = new TextBlock { Text = ExportStrings.Export_Ui_Hint, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) };
        hint.Classes.Add("caption");
        Content = new StackPanel { Spacing = 8, Children = { grid, hint, Error } };
        UpdateEnabled();
    }

    private int IndexOf(Func<ILabelExporter, bool> match)
    {
        for (int i = 0; i < _exporters.Count; i++)
            if (match(_exporters[i])) return i;
        return -1;
    }

    private void Restore(ExportRequest last)
    {
        string Get(string key) => last.Settings.TryGetValue(key, out var v) ? v : "";
        if (Get(ExportKeys.Foreground).Length > 0 || Get(ExportKeys.Background).Length > 0)
        {
            Colors.IsChecked = true;
            if (Get(ExportKeys.Foreground).Length > 0) Foreground.Text = Get(ExportKeys.Foreground);
            if (Get(ExportKeys.Background).Length > 0) Background.Text = Get(ExportKeys.Background);
        }
        string sheet = Get(ExportKeys.Sheet);
        for (int i = 0; i < Sheet.Items.Count; i++)
            if (Sheet.Items[i] is ComboBoxItem { Tag: string tag } && tag == sheet) Sheet.SelectedIndex = i;
        Landscape.IsChecked = Get(ExportKeys.Orientation) == "landscape";
        Columns.Text = Get(ExportKeys.Columns);
        Rows.Text = Get(ExportKeys.Rows);
        MarginLeft.Text = Get(ExportKeys.MarginLeft);
        MarginTop.Text = Get(ExportKeys.MarginTop);
        GapX.Text = Get(ExportKeys.GapX);
        GapY.Text = Get(ExportKeys.GapY);
        Outline.IsChecked = Get(ExportKeys.Outline) == "true";
        Proof.IsChecked = Get(ExportKeys.Proof) == "true";
        PdfA.IsChecked = Get(ExportKeys.PdfA) == "true";
        AllLabels.IsChecked = _canAllLabels && last.AllLabels;
    }

    /// <summary>Der gewählte Exporter.</summary>
    internal ILabelExporter? SelectedExporter => (Format.SelectedItem as ComboBoxItem)?.Tag as ILabelExporter;

    private void UpdateEnabled()
    {
        bool pdf = SelectedExporter is PdfExporter;
        bool builtIn = SelectedExporter is PdfExporter or PngExporter or SvgExporter;
        bool png = SelectedExporter is PngExporter;
        Mode.IsEnabled = builtIn && !png;
        Colors.IsEnabled = pdf || png;
        Foreground.IsEnabled = Background.IsEnabled = Colors.IsEnabled && Colors.IsChecked == true;
        Sheet.IsEnabled = pdf;
        bool custom = pdf && Sheet.SelectedIndex >= 2;
        Landscape.IsEnabled = custom;
        Columns.IsEnabled = Rows.IsEnabled = MarginLeft.IsEnabled = MarginTop.IsEnabled = GapX.IsEnabled = GapY.IsEnabled = pdf && Sheet.SelectedIndex != 1;
        Outline.IsEnabled = Proof.IsEnabled = PdfA.IsEnabled = pdf;
    }

    /// <summary>Liest die Wahl; null mit Meldung in <see cref="Error"/>, wenn eine Eingabe ungültig ist.</summary>
    internal ExportRequest? Read()
    {
        if (SelectedExporter is not { } exporter) return null;
        var settings = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        bool builtIn = exporter is PdfExporter or PngExporter or SvgExporter;
        if (builtIn && Mode.IsEnabled && Mode.SelectedIndex == 1) settings[ExportKeys.Mode] = "printed";
        if (Colors.IsEnabled && Colors.IsChecked == true)
        {
            settings[ExportKeys.Foreground] = (Foreground.Text ?? "").Trim();
            settings[ExportKeys.Background] = (Background.Text ?? "").Trim();
        }
        if (Sheet.IsEnabled && Sheet.SelectedItem is ComboBoxItem { Tag: string sheet } && sheet != "label") settings[ExportKeys.Sheet] = sheet;
        if (Landscape.IsEnabled && Landscape.IsChecked == true) settings[ExportKeys.Orientation] = "landscape";
        void Number(TextBox box, string key)
        {
            if (!box.IsEnabled) return;
            string text = (box.Text ?? "").Trim().Replace(',', '.');
            if (text.Length > 0) settings[key] = text;
        }
        Number(Columns, ExportKeys.Columns);
        Number(Rows, ExportKeys.Rows);
        Number(MarginLeft, ExportKeys.MarginLeft);
        Number(MarginTop, ExportKeys.MarginTop);
        Number(GapX, ExportKeys.GapX);
        Number(GapY, ExportKeys.GapY);
        if (Outline.IsEnabled && Outline.IsChecked == true) settings[ExportKeys.Outline] = "true";
        if (Proof.IsEnabled && Proof.IsChecked == true)
        {
            settings[ExportKeys.Proof] = "true";
            settings[ExportKeys.ProofDate] = DateTime.Now.ToString("g", CultureInfo.CurrentCulture);
        }
        if (PdfA.IsEnabled && PdfA.IsChecked == true) settings[ExportKeys.PdfA] = "true";
        int? dpi = Dpi.SelectedItem is ComboBoxItem { Tag: int d } && d > 0 ? d : null;
        if (builtIn)
        {
            try
            {
                ExportSettings.Parse(settings);
            }
            catch (LabelExportException ex)
            {
                Error.Text = ex.Message;
                Error.IsVisible = true;
                return null;
            }
        }
        Error.IsVisible = false;
        var request = new ExportRequest(exporter, dpi, settings, _canAllLabels && AllLabels.IsChecked == true);
        // Das Datum gehört zum Export, nicht zur gemerkten Wahl
        s_last = request with { Settings = settings.Where(s => s.Key != ExportKeys.ProofDate).ToDictionary(StringComparer.OrdinalIgnoreCase) };
        return request;
    }

    /// <summary>Zeigt den Dialog; die Wahl oder null bei Abbruch.</summary>
    internal static async Task<ExportRequest?> ShowAsync(Visual owner, IReadOnlyList<ILabelExporter> exporters, string? preferred, bool canAllLabels)
    {
        var content = new ExportDialog(exporters, preferred, canAllLabels);
        var dialog = new Window
        {
            Title = ExportStrings.Export_Ui_Title,
            Width = 640,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            CanMinimize = false,
            CanMaximize = false,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
        };
        dialog.SetResource(TemplatedControl.BackgroundProperty, "ApplicationBackgroundBrush");
        dialog.SetResource(TemplatedControl.FontFamilyProperty, "UiFont");
        dialog.SetResource(TemplatedControl.ForegroundProperty, "TextFillColorPrimaryBrush");
        ExportRequest? result = null;
        var accept = new Button { Content = ExportStrings.Export_Ui_Export, MinWidth = 96, IsDefault = true };
        accept.Classes.Add("accent");
        var cancel = new Button { Content = ExportStrings.Export_Ui_Cancel, MinWidth = 96, Margin = new Thickness(8, 0, 0, 0), IsCancel = true };
        accept.Click += (_, _) =>
        {
            result = content.Read();
            if (result is not null) dialog.Close();
        };
        cancel.Click += (_, _) => dialog.Close();
        dialog.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) dialog.Close();
        };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0), Children = { accept, cancel } };
        dialog.Content = new StackPanel { Margin = new Thickness(24, 20, 24, 20), Children = { content.Content, buttons } };
        Current = content;
        try
        {
            if (TopLevel.GetTopLevel(owner) is Window window && window.IsVisible)
            {
                await dialog.ShowDialog(window);
                return result;
            }
            var done = new TaskCompletionSource<ExportRequest?>();
            dialog.Closed += (_, _) => done.TrySetResult(result);
            dialog.Show();
            return await done.Task;
        }
        finally
        {
            Current = null;
        }
    }

    /// <summary>Vergisst die letzte Wahl (Tests).</summary>
    internal static void Forget() => s_last = null;
}
