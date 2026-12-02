// SPDX-License-Identifier: MIT
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Plakette.Core.Devices;
using Plakette.Core.Devices.Profiles;
using Plakette.Core.Model;
using Plakette.Core.Printing;
using Plakette.Core.Printing.Languages;
using Plakette.Core.Resources;

namespace Plakette.UI.Devices;

/// <summary>B17: Gemeinsames der Oberfläche für Druckwege und Geräte (Anzeige, Auswahl, kleine Dialoge).</summary>
internal static class DeviceUi
{
    /// <summary>
    /// Zweite Zeile der Statuskarte: Art des Druckers, dazu die Sprache (außer ZPL) und der Grafikmodus, wenn das ganze
    /// Etikett als Grafik geht (Ersatz für „Windows-Modus“, DR-446).
    /// </summary>
    public static string StatusDetail(string kind, PrinterDefinition printer, LabelDocument document)
    {
        var language = PrinterLanguages.Resolve(document, printer);
        var parts = new List<string> { kind };
        if (language != PrinterLanguage.Zpl) parts.Add(PrinterLanguages.DisplayName(language));
        if (!PrinterLanguages.IsRaw(language) || document.Setup?.Printer?.WholeLabelAsGraphic == true) parts.Add(DeviceStrings.Device_Ui_GraphicMode);
        return string.Join(" · ", parts);
    }

    /// <summary>Die Sprachen für eine Auswahl.</summary>
    public static IReadOnlyList<(string Label, PrinterLanguage Value)> LanguageChoices() =>
        PrinterLanguages.All.Select(l => (PrinterLanguages.DisplayName(l), l)).ToList();

    /// <summary>Die Fähigkeiten eines Profils in einer Zeile (DR-451 … DR-462).</summary>
    public static string Capabilities(PrinterProfile profile)
    {
        var parts = new List<string>
        {
            Format(DeviceStrings.Device_Cap_Resolutions, string.Join(", ", profile.Resolutions)),
            profile.MaxPrintWidthMm is { } width ? Format(DeviceStrings.Device_Cap_Width, width) : DeviceStrings.Device_Cap_WidthPaper,
            Format(DeviceStrings.Device_Cap_Quantity, profile.MaxQuantity.ToString("N0", CultureInfo.CurrentCulture)),
            Format(DeviceStrings.Device_Cap_Rotation, profile.RotationStep),
            profile.FullColor ? DeviceStrings.Device_Cap_Color : DeviceStrings.Device_Cap_Black,
        };
        if (profile.Duplex) parts.Add(DeviceStrings.Device_Cap_Duplex);
        if (profile.CompressedGraphics) parts.Add(DeviceStrings.Device_Cap_Compressed);
        if (profile.PrinterCounters) parts.Add(DeviceStrings.Device_Cap_Counters);
        if (profile.Rfid) parts.Add(DeviceStrings.Device_Cap_Rfid);
        if (profile.Fonts.Count > 0) parts.Add(Format(DeviceStrings.Device_Cap_Fonts, string.Join(", ", profile.Fonts.Select(f => f.HeightDots is { } h ? $"{f.Name} ({h}×{f.WidthDots})" : f.Name))));
        parts.Add(Format(DeviceStrings.Device_Cap_Version, PrinterProfiles.InterfaceVersion));
        return string.Join(" · ", parts);
    }

    /// <summary>
    /// Spezifikation 0.3 §4.4, §4.8: Hinweise eines Profils in einer Zeile – Hinweis auf der Druckerkarte und die öffentliche
    /// Quelle; leer = keine. Den Prüfstand an echten Druckern (<see cref="ProfileNotes.NotCheckedOnHardware"/>) nennt seit
    /// §7 C16c nur die Doku, nicht die Oberfläche.
    /// </summary>
    public static string Notes(PrinterProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        if (profile.Notes is not { } notes) return "";
        var parts = new List<string>();
        if (notes.Hint?.Invoke() is { Length: > 0 } hint) parts.Add(hint);
        if (!string.IsNullOrWhiteSpace(notes.Source)) parts.Add(Format(DeviceStrings.Device_Ui_ProfileSource, notes.Source.Trim()));
        return string.Join(" · ", parts);
    }

    /// <summary>Was die Abfrage eines Druckers ergab, als Text (ZPL: Kennung, Zustand, Schriften; andere Sprachen: Zustand und Details).</summary>
    public static string Report(PrinterReport report)
    {
        // Spezifikation 0.3 §4.5: andere Sprachen melden nur ihren Zustand (mit Befunden bzw. Rohtext)
        if (report.LanguageStatus is { } languageStatus)
        {
            // cab JScript: gesetzte Kennzeichen der Detailanzeige (ESC z) hinter dem Zustand
            return report.LanguageDetails is { Count: > 0 } details
                ? languageStatus.Summary + " · " + Format(JscriptStrings.Jscript_Detail_Summary, string.Join(", ", details))
                : languageStatus.Summary;
        }
        if (!report.IsZpl) return DeviceStrings.Device_Query_NoAnswer;
        var parts = new List<string>();
        if (report.Identity is { } id)
            parts.Add(Format(DeviceStrings.Device_Query_Identity, id.Model, id.Firmware, id.Dpi?.ToString(CultureInfo.CurrentCulture) ?? "?", id.Memory ?? "?"));
        if (report.Status is { } status)
        {
            var problems = new List<string>();
            if (status.PaperOut) problems.Add(DeviceStrings.Device_Status_PaperOut);
            if (status.Paused) problems.Add(DeviceStrings.Device_Status_Paused);
            if (status.HeadUp) problems.Add(DeviceStrings.Device_Status_HeadUp);
            if (status.RibbonOut) problems.Add(DeviceStrings.Device_Status_RibbonOut);
            parts.Add(problems.Count == 0 ? DeviceStrings.Device_Status_Ready : string.Join(", ", problems));
            parts.Add(Format(DeviceStrings.Device_Status_Length, status.LabelLengthDots));
        }
        parts.Add(report.Fonts.Count == 0 ? DeviceStrings.Device_Query_NoFonts : Format(DeviceStrings.Device_Query_Fonts, string.Join(", ", report.Fonts)));
        return string.Join(" · ", parts);
    }

    /// <summary>Fensterkennung (HWND) für Treiberdialoge; 0, wenn es keine gibt.</summary>
    public static nint OwnerHandle(Visual visual) => TopLevel.GetTopLevel(visual)?.TryGetPlatformHandle()?.Handle ?? 0;

    /// <summary>Ein kleiner Dialog mit eigenem Inhalt, OK und Abbrechen; true = OK.</summary>
    public static async Task<bool> ShowAsync(Visual owner, string title, Control content, string ok)
    {
        if (TopLevel.GetTopLevel(owner) is not Window window) return false;
        var dialog = new Window
        {
            Title = title,
            Width = 520,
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
        bool answer = false;
        var okButton = new Button { Content = ok, MinWidth = 96, IsDefault = true };
        okButton.Classes.Add("accent");
        var cancel = new Button { Content = DeviceStrings.Device_Ui_Cancel, MinWidth = 96, Margin = new Thickness(8, 0, 0, 0), IsCancel = true };
        okButton.Click += (_, _) => { answer = true; dialog.Close(); };
        cancel.Click += (_, _) => dialog.Close();
        dialog.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) dialog.Close();
        };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0), Children = { okButton, cancel } };
        dialog.Content = new StackPanel { Margin = new Thickness(24, 20), Children = { content, buttons } };
        await dialog.ShowDialog(window);
        return answer;
    }

    /// <summary>Beschriftung über einem Eingabefeld.</summary>
    public static TextBlock Caption(string text) => new() { Text = text, Classes = { "caption" }, Margin = new Thickness(0, 8, 0, 4), TextWrapping = Avalonia.Media.TextWrapping.Wrap };

    public static string Format(string pattern, params object[] args) => string.Format(CultureInfo.CurrentCulture, pattern, args);
}
