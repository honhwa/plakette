// SPDX-License-Identifier: MIT
using System.Globalization;
using Plakette.Core.Devices.Profiles;
using Plakette.Core.Format;
using Plakette.Core.Model;
using Plakette.Core.Printing.Languages;
using Plakette.Core.Rendering;
using Plakette.Core.Resources;

namespace Plakette.Core.Printing.TestLabels;

/// <summary>Ein Format, auf dem das Testetikett gedruckt werden kann.</summary>
/// <param name="Key">Kennung (z. B. „50x25“, „a4“, „ql-62“, „tape-12“).</param>
/// <param name="Name">Name in der Sprache der Oberfläche.</param>
/// <param name="WidthMm">Breite des Etiketts in mm (bei Band: Länge entlang des Bandes).</param>
/// <param name="HeightMm">Höhe des Etiketts in mm (bei Band: Bandbreite).</param>
/// <param name="Media">Material (Lücke bzw. Endlos).</param>
public sealed record TestLabelFormat(string Key, string Name, double WidthMm, double HeightMm, MediaType Media);

/// <summary>
/// Die Formate des Testetiketts je Drucker und das fertige Testetikett für Drucker und Format. Brother P-touch: die
/// wählbaren Bänder (Länge 64 mm, ab 18 mm Band 100 mm); Brother QL: die Medien der Medientabelle (300 dpi, Druckbereich
/// laut Tabelle); Rasterdruck über den Treiber: A4 und Letter vor den Etiketten; sonst gängige Etikettengrößen bis zur
/// Druckbreite des Profils, bei Mobildruckern dazu Belegrollen.
/// </summary>
public static class TestLabelFormats
{
    /// <summary>Das Format ohne andere Wahl bei Etikettendruckern (passt auf Rollen ab 2 Zoll).</summary>
    public const string DefaultKey = "50x25";

    /// <summary>Gängige Etikettengrößen (Breite × Höhe in mm), klein bis Versand.</summary>
    private static readonly (double Width, double Height)[] s_labels =
    [
        (25, 25), (38, 25), (40, 30), (50, 25), (57, 32), (60, 40), (76, 51), (100, 50), (100, 100), (100, 150), (102, 152), (105, 148),
    ];

    /// <summary>Die Formate für <paramref name="printer"/> in der Reihenfolge der Auswahl.</summary>
    public static IReadOnlyList<TestLabelFormat> For(PrinterDefinition printer)
    {
        ArgumentNullException.ThrowIfNull(printer);
        switch (printer.Language)
        {
            case PrinterLanguage.BrotherPt:
                // Etikettenhöhe = Bandbreite, Etikettenbreite = Länge entlang des Bandes (Spezifikation 0.3 §7 C14)
                return [.. BrotherPtMedia.Offered.Select(tape => new TestLabelFormat(TapeKey(tape.NominalMm), tape.DisplayName,
                    BrotherPtMedia.TestLabelLength(tape), tape.NominalMm, MediaType.Continuous))];
            case PrinterLanguage.BrotherQl:
                // Runde Etiketten und das 12-mm-Band nicht: zu schmal für einen lesbaren Kurznamen
                return [.. BrotherQlMedia.All.Where(m => !m.Round && m.NominalWidthMm >= 15).Select(m => new TestLabelFormat(QlKey(m), m.DisplayName, m.NominalWidthMm,
                    m.DieCut ? m.NominalLengthMm : QlContinuousLength(m.NominalWidthMm), m.DieCut ? MediaType.Gap : MediaType.Continuous))];
        }
        var list = new List<TestLabelFormat>();
        if (printer.Language == PrinterLanguage.Raster)
        {
            list.Add(new TestLabelFormat("a4", "A4 (" + Size(210, 297) + ")", 210, 297, MediaType.Gap));
            list.Add(new TestLabelFormat("letter", "Letter (" + Size(215.9, 279.4) + ")", 215.9, 279.4, MediaType.Gap));
        }
        double? max = printer.Language == PrinterLanguage.Raster ? null : PrinterProfiles.For(printer).MaxPrintWidthMm;
        foreach (var (width, height) in s_labels.Where(s => max is not { } m || s.Width <= m + 1))
        {
            string key = string.Create(CultureInfo.InvariantCulture, $"{width}x{height}");
            string size = Size(width, height);
            list.Add(new TestLabelFormat(key, (width, height) == (105, 148) ? "A6 (" + size + ")" : size, width, height, MediaType.Gap));
        }
        // Belegrollen der Mobildrucker (Endlos, Länge fest für das Testetikett)
        if (printer.Language == PrinterLanguage.Cpcl || PrinterProfiles.For(printer).Id.Contains("mobile", StringComparison.OrdinalIgnoreCase))
            foreach (var (width, length) in new[] { (58.0, 80.0), (80.0, 100.0) })
                if (max is not { } m || width <= m + 1)
                    list.Add(new TestLabelFormat(string.Create(CultureInfo.InvariantCulture, $"c{width}"),
                        string.Format(CultureInfo.CurrentCulture, PrinterUxStrings.PrinterUx_Format_Continuous, TestLabelComposer.Mm(width) + " mm"),
                        width, length, MediaType.Continuous));
        return list;
    }

    /// <summary>
    /// Das Format ohne Wahl: bei P-touch das 12-mm-Band, bei QL das 62-mm-Endlosband, beim Rasterdruck A4 (Letter, wo das
    /// Land nicht metrisch misst), sonst 50 × 25 mm.
    /// </summary>
    public static TestLabelFormat Default(PrinterDefinition printer)
    {
        var all = For(printer);
        string key = printer.Language switch
        {
            PrinterLanguage.BrotherPt => TapeKey(BrotherPtMedia.TestLabelTapeMm),
            PrinterLanguage.BrotherQl => "ql-62",
            PrinterLanguage.Raster => RegionInfo.CurrentRegion.IsMetric ? "a4" : "letter",
            _ => DefaultKey,
        };
        return all.FirstOrDefault(f => f.Key == key) ?? all[0];
    }

    /// <summary>Das Format mit der Kennung <paramref name="key"/> für <paramref name="printer"/>; ohne passendes das <see cref="Default"/>.</summary>
    public static TestLabelFormat Resolve(PrinterDefinition printer, string? key) =>
        For(printer).FirstOrDefault(f => f.Key.Equals(key, StringComparison.OrdinalIgnoreCase)) ?? Default(printer);

    /// <summary>Das Format für ein Band von <paramref name="tapeMm"/> mm (Brother P-touch; ohne passendes das 12-mm-Band).</summary>
    public static string TapeKey(double tapeMm) => "tape-" + BrotherPtMedia.TestLabelTape(tapeMm).NominalMm.ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// Ein Format in der Größe <paramref name="widthMm"/> × <paramref name="heightMm"/> mm, das nicht in der Liste steht
    /// (z. B. aus der KI): gestaltet wird es mit der nächstpassenden Gestaltung.
    /// </summary>
    public static TestLabelFormat Custom(double widthMm, double heightMm, MediaType media = MediaType.Gap) =>
        new("custom", Size(widthMm, heightMm), widthMm, heightMm, media);

    /// <summary>„B × H mm“ in der Sprache der Oberfläche.</summary>
    private static string Size(double width, double height) =>
        string.Format(CultureInfo.CurrentCulture, PrinterStrings.Printers_TestFormat_Size, TestLabelComposer.Mm(width), TestLabelComposer.Mm(height));

    /// <summary>
    /// Das Testetikett für <paramref name="printer"/> zum Zeitpunkt <paramref name="now"/> im Format
    /// <paramref name="format"/> (null = <see cref="Default"/>). Bei Brother P-touch und QL liegt der Inhalt im Druckbereich
    /// des Mediums und wird im Raster des Kopfs (180 bzw. 300 dpi) gemessen.
    /// </summary>
    public static LabelDocument Create(PrinterDefinition printer, DateTimeOffset now, TestLabelFormat? format = null)
    {
        ArgumentNullException.ThrowIfNull(printer);
        format ??= Default(printer);
        var language = printer.Language;
        switch (language)
        {
            case PrinterLanguage.BrotherPt:
            {
                // Spezifikation 0.3 §7 C14: gedruckt wird mit 180 dpi; die Auflösung des Etiketts ist die des Druckers
                int dpi = LabelValidator.NearestDpi(printer.Dpi);
                var tape = BrotherPtMedia.TestLabelTape(format.HeightMm);
                var setup = BrotherPtMedia.TestLabelSetup(dpi, tape);
                var pitch = BrotherPtLanguage.Info.Pitch(dpi);
                var (left, top, right, bottom) = tape.DesignWindow(LabelLayout.Dots(setup.WidthMm, pitch), LabelLayout.Dots(setup.HeightMm, pitch), 0, 0, false);
                var area = Clip(new TestLabelArea(left / pitch.DotsPerMm, top / pitch.DotsPerMm, (right - left) / pitch.DotsPerMm, (bottom - top) / pitch.DotsPerMm), setup);
                return TestLabelDesigner.Create(setup, area, pitch, new TestLabelInfo(printer.Name, language, BrotherPtMedia.Dpi, now));
            }
            case PrinterLanguage.BrotherQl:
            {
                // Spezifikation 0.3 §7 C4: nur Medien der Tabelle, 300 dpi, Rand ringsum
                var setup = new LabelSetup { WidthMm = format.WidthMm, HeightMm = format.HeightMm, Dpi = BrotherQlMedia.Dpi, Media = format.Media };
                var pitch = PrinterLanguageCatalog.Pitch(language, BrotherQlMedia.Dpi);
                var area = new TestLabelArea(0, 0, setup.WidthMm, setup.HeightMm);
                if (BrotherQlMedia.Find(setup) is { } medium)
                {
                    var (left, top, right, bottom) = medium.DesignWindow(LabelLayout.Dots(setup.WidthMm, pitch), LabelLayout.Dots(setup.HeightMm, pitch), 0, 0, false);
                    area = Clip(new TestLabelArea(left / pitch.DotsPerMm, top / pitch.DotsPerMm, (right - left) / pitch.DotsPerMm, (bottom - top) / pitch.DotsPerMm), setup);
                }
                return TestLabelDesigner.Create(setup, area, pitch, new TestLabelInfo(printer.Name, language, BrotherQlMedia.Dpi, now));
            }
            default:
            {
                int dpi = LabelValidator.NearestDpi(printer.Dpi);
                var setup = new LabelSetup { WidthMm = format.WidthMm, HeightMm = format.HeightMm, Dpi = dpi, Media = format.Media };
                var area = new TestLabelArea(0, 0, setup.WidthMm, setup.HeightMm);
                // Bogen über den Treiber: der Rand, den Bürodrucker gewöhnlich nicht bedrucken
                if (TestLabelDesigner.Choose(area.Width, area.Height) == TestLabelDesign.Sheet) area = area.Inset(SheetMarginMm);
                var pitch = PrinterLanguageCatalog.Pitch(language, dpi);
                return TestLabelDesigner.Create(setup, area, pitch, new TestLabelInfo(printer.Name, language, dpi, now));
            }
        }
    }

    /// <summary>Rand eines Bogens in mm, den der Rahmen des Testetiketts frei lässt (übliche Druckränder von Bürodruckern).</summary>
    public const double SheetMarginMm = 5;

    /// <summary>Länge eines Testetiketts auf Brother-QL-Endlosband dieser Breite in mm.</summary>
    private static double QlContinuousLength(double width) => width >= 50 ? 50 : width >= 25 ? 90 : 40;

    private static string QlKey(QlMedium medium) => medium.DieCut
        ? string.Create(CultureInfo.InvariantCulture, $"ql-{medium.NominalWidthMm}x{medium.NominalLengthMm}")
        : string.Create(CultureInfo.InvariantCulture, $"ql-{medium.NominalWidthMm}");

    /// <summary>Der Druckbereich, begrenzt auf das Etikett.</summary>
    private static TestLabelArea Clip(TestLabelArea area, LabelSetup setup)
    {
        double x = Math.Max(0, area.X), y = Math.Max(0, area.Y);
        double right = Math.Min(setup.WidthMm, area.Right), bottom = Math.Min(setup.HeightMm, area.Bottom);
        return new TestLabelArea(x, y, Math.Max(0, right - x), Math.Max(0, bottom - y));
    }
}
