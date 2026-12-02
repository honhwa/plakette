// SPDX-License-Identifier: MIT
using Plakette.Core.Model;
using Plakette.Core.Settings;

namespace Plakette.UI.Options;

/// <summary>
/// Vorgaben für neue Objekte und Etiketten aus den Einstellungen (Kapitel 14 UI-1110 … UI-1128, DF-602 … DF-607) und
/// das Merken der zuletzt benutzten Stilwerte (UI-1128). Standardwerte der Einstellungen = Standardwerte des Modells,
/// ohne Änderung in den Einstellungen entsteht also dasselbe Objekt wie in 0.1.
/// </summary>
internal static class NewObjectDefaults
{
    /// <summary>
    /// Die Einrichtung eines neuen Etiketts: <paramref name="setup"/> (Seite Start) bzw. Größe und Auflösung aus den
    /// Einstellungen, dazu der Drucker für neue Etiketten und die Quelle der Druckereinstellungen.
    /// </summary>
    public static LabelSetup Setup(PlaketteSettings settings, LabelSetup? setup)
    {
        ArgumentNullException.ThrowIfNull(settings);
        setup ??= new LabelSetup { WidthMm = settings.NewLabelWidthMm, HeightMm = settings.NewLabelHeightMm, Dpi = settings.NewLabelDpi };
        var printer = settings.Printers.FirstOrDefault(p => p.Id == settings.NewLabelPrinterId);
        bool fromPrinter = settings.PrinterSettingsSource == PrinterSettingsSource.Printer;
        if (setup.Printer is null && (printer is not null || fromPrinter))
        {
            setup.Printer = new PrinterBinding
            {
                PrinterId = printer?.Id,
                PrinterName = printer?.Name,
                IgnoreStoredSettings = fromPrinter,
            };
        }
        return setup;
    }

    /// <summary>Setzt die Vorgaben der Einstellungen in ein neues Objekt (Text, Linie, Rechteck, Ellipse; andere bleiben).</summary>
    public static LabelItem Apply(LabelItem item, PlaketteSettings settings)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(settings);
        switch (item)
        {
            case TextItemBase text:
                text.Font = settings.NewTextFont;
                text.FontFamily = Empty(settings.NewTextFontFamily);
                text.FontHeightMm = settings.NewTextHeightMm;
                text.Bold = settings.NewTextBold;
                text.Italic = settings.NewTextItalic;
                break;
            case LineItem line:
                line.ThicknessMm = settings.NewLineThicknessMm;
                line.Style = settings.NewLineStyle;
                line.Color = Empty(settings.NewLineColor);
                break;
            case RectangleItem rectangle:
                rectangle.ThicknessMm = settings.NewRectangleThicknessMm;
                rectangle.OutlineStyle = settings.NewRectangleOutlineStyle;
                rectangle.FillStyle = settings.NewRectangleFillStyle;
                rectangle.Color = Empty(settings.NewRectangleLineColor);
                rectangle.FillColor = Empty(settings.NewRectangleFillColor);
                rectangle.Rounding = settings.NewRectangleRounding;
                break;
            case EllipseItem ellipse:
                ellipse.ThicknessMm = settings.NewEllipseThicknessMm;
                ellipse.OutlineStyle = settings.NewEllipseOutlineStyle;
                ellipse.FillStyle = settings.NewEllipseFillStyle;
                ellipse.Color = Empty(settings.NewEllipseLineColor);
                ellipse.FillColor = Empty(settings.NewEllipseFillColor);
                break;
        }
        return item;
    }

    /// <summary>
    /// UI-1128: die Stilwerte von <paramref name="item"/> als Vorgabe für neue Objekte seiner Art (nur, wenn
    /// <see cref="PlaketteSettings.RememberLastStyle"/> an ist); unverändert, wenn die Werte schon gelten oder die Art
    /// keine Vorgaben hat.
    /// </summary>
    public static PlaketteSettings Remember(PlaketteSettings settings, LabelItem item)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(item);
        if (!settings.RememberLastStyle) return settings;
        return item switch
        {
            TextItemBase text => settings with
            {
                NewTextFont = text.Font,
                NewTextFontFamily = text.FontFamily ?? "",
                NewTextHeightMm = text.FontHeightMm,
                NewTextBold = text.Bold,
                NewTextItalic = text.Italic,
            },
            LineItem line => settings with
            {
                NewLineThicknessMm = line.ThicknessMm,
                NewLineStyle = line.Style,
                NewLineColor = line.Color ?? "",
            },
            RectangleItem rectangle => settings with
            {
                NewRectangleThicknessMm = rectangle.ThicknessMm,
                NewRectangleOutlineStyle = rectangle.OutlineStyle,
                NewRectangleFillStyle = rectangle.FillStyle,
                NewRectangleLineColor = rectangle.Color ?? "",
                NewRectangleFillColor = rectangle.FillColor ?? "",
                NewRectangleRounding = rectangle.Rounding,
            },
            EllipseItem ellipse => settings with
            {
                NewEllipseThicknessMm = ellipse.ThicknessMm,
                NewEllipseOutlineStyle = ellipse.OutlineStyle,
                NewEllipseFillStyle = ellipse.FillStyle,
                NewEllipseLineColor = ellipse.Color ?? "",
                NewEllipseFillColor = ellipse.FillColor ?? "",
            },
            _ => settings,
        };
    }

    /// <summary>Name einer neuen Variablen: das Präfix aus den Einstellungen, sonst der Name nach Art.</summary>
    public static string VariableBaseName(PlaketteSettings settings, string byKind) =>
        settings.VariablePrefix.Length > 0 ? settings.VariablePrefix : byKind;

    private static string? Empty(string value) => value.Length == 0 ? null : value;
}
