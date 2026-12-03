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
                    m.DieCut ? m.NominalLengthMm : ContinuousLength(m.NominalWidthMm), m.DieCut ? MediaType.Gap : MediaType.Continuous))];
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

    /// <summary>
    /// Das Format mit der Kennung <paramref name="key"/> für <paramref name="printer"/> (<see cref="LoadedKey"/> = die gemerkte
    /// geladene Rolle, <see cref="Loaded"/>); ohne passendes das <see cref="Default"/>.
    /// </summary>
    public static TestLabelFormat Resolve(PrinterDefinition printer, string? key)
    {
        if (string.Equals(key, LoadedKey, StringComparison.OrdinalIgnoreCase) && Loaded(printer) is { } loaded) return loaded;
        return For(printer).FirstOrDefault(f => f.Key.Equals(key, StringComparison.OrdinalIgnoreCase)) ?? Default(printer);
    }

    /// <summary>Kennung für das Format der gemerkten geladenen Rolle des Druckers (<see cref="Loaded"/>).</summary>
    public const string LoadedKey = "loaded";

    /// <summary>
    /// Das Format, mit dem das Testetikett ohne andere Wahl gedruckt wird: die gemerkte geladene Rolle (<see cref="Loaded"/>),
    /// sonst das <see cref="Default"/>. Die Druckerkarte und der KI-Assistent nehmen beide dieses Format.
    /// </summary>
    public static TestLabelFormat Preferred(PrinterDefinition printer) => Loaded(printer) ?? Default(printer);

    /// <summary>
    /// Das Format der gemerkten geladenen Rolle von <paramref name="printer"/> (<see cref="PrinterDefinition.LoadedMedia"/>,
    /// siehe <see cref="ForSize"/>): bei Brother P-touch das Band dieser Breite, bei Endlosmaterial das Endlosformat dieser
    /// Breite, sonst Breite × Länge mit der Materialart der Rolle. null, wenn keine Rolle gemerkt ist oder ihre Maße nicht
    /// reichen (ohne Breite; Einzeletiketten ohne Länge).
    /// </summary>
    public static TestLabelFormat? Loaded(PrinterDefinition printer)
    {
        ArgumentNullException.ThrowIfNull(printer);
        if (printer.LoadedMedia is not { WidthMm: { } width } loaded) return null;
        if (printer.Language == PrinterLanguage.BrotherPt) return ForSize(printer, width, width);
        if (loaded.Media == MediaType.Continuous) return ForSize(printer, width, null, MediaType.Continuous);
        return loaded.LengthMm is { } length ? ForSize(printer, width, length, loaded.Media ?? MediaType.Gap) : null;
    }

    /// <summary>
    /// Das Format für Material von <paramref name="widthMm"/> × <paramref name="heightMm"/> mm der Art
    /// <paramref name="media"/>: das passende aus der Liste (<see cref="For"/>) mit dieser Materialart (bei Brother QL das
    /// Medium der Tabelle), sonst ein eigenes (<see cref="Custom"/>). Endlosmaterial ohne Länge (<paramref name="heightMm"/>
    /// null): das Endlosformat dieser Breite aus der Liste (Brother-QL-Endlosband, Belegrolle), sonst Endlos dieser Breite mit
    /// fester Länge für das Testetikett. Brother P-touch: das Band der Breite <paramref name="heightMm"/> (ohne Höhe
    /// <paramref name="widthMm"/>).
    /// </summary>
    public static TestLabelFormat ForSize(PrinterDefinition printer, double widthMm, double? heightMm, MediaType media = MediaType.Gap)
    {
        ArgumentNullException.ThrowIfNull(printer);
        if (printer.Language == PrinterLanguage.BrotherPt) return Resolve(printer, TapeKey(heightMm ?? widthMm));
        var all = For(printer);
        bool continuous = media == MediaType.Continuous || heightMm is null;
        if (heightMm is null)
            return all.FirstOrDefault(f => f.Media == MediaType.Continuous && Math.Abs(f.WidthMm - widthMm) < 0.5)
                ?? ContinuousFormat(widthMm, ContinuousLength(widthMm));
        if (all.FirstOrDefault(f => (f.Media == MediaType.Continuous) == continuous && Math.Abs(f.WidthMm - widthMm) < 0.5 && Math.Abs(f.HeightMm - heightMm.Value) < 0.5) is { } match)
            return printer.Language == PrinterLanguage.BrotherQl ? match : match with { Media = media };
        return continuous ? ContinuousFormat(widthMm, heightMm.Value) : Custom(widthMm, heightMm.Value, media);
    }

    /// <summary>Ein eigenes Endlosformat der Breite <paramref name="widthMm"/> mit der Länge <paramref name="lengthMm"/> für das Testetikett.</summary>
    private static TestLabelFormat ContinuousFormat(double widthMm, double lengthMm) =>
        new("custom", string.Format(CultureInfo.CurrentCulture, PrinterUxStrings.PrinterUx_Format_Continuous, TestLabelComposer.Mm(widthMm) + " mm"),
            widthMm, lengthMm, MediaType.Continuous);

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
    /// des Mediums und wird im Raster des Kopfs (180 bzw. 300 dpi) gemessen. <paramref name="branded"/> = false (Einstellung
    /// <c>TestLabelBranding</c> aus) setzt die neutrale Fassung ohne Logo, Werbetext und QR-Code.
    /// </summary>
    public static LabelDocument Create(PrinterDefinition printer, DateTimeOffset now, TestLabelFormat? format = null, bool branded = true)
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
                return TestLabelDesigner.Create(setup, area, pitch, new TestLabelInfo(printer.Name, language, BrotherPtMedia.Dpi, now) { Branded = branded });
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
                return TestLabelDesigner.Create(setup, area, pitch, new TestLabelInfo(printer.Name, language, BrotherQlMedia.Dpi, now) { Branded = branded });
            }
            default:
            {
                int dpi = LabelValidator.NearestDpi(printer.Dpi);
                var setup = new LabelSetup { WidthMm = format.WidthMm, HeightMm = format.HeightMm, Dpi = dpi, Media = format.Media };
                var area = new TestLabelArea(0, 0, setup.WidthMm, setup.HeightMm);
                // Bogen über den Treiber: der Rand, den Bürodrucker gewöhnlich nicht bedrucken
                if (TestLabelDesigner.Choose(area.Width, area.Height) == TestLabelDesign.Sheet) area = area.Inset(SheetMarginMm);
                var pitch = PrinterLanguageCatalog.Pitch(language, dpi);
                return TestLabelDesigner.Create(setup, area, pitch, new TestLabelInfo(printer.Name, language, dpi, now) { Branded = branded });
            }
        }
    }

    /// <summary>Rand eines Bogens in mm, den der Rahmen des Testetiketts frei lässt (übliche Druckränder von Bürodruckern).</summary>
    public const double SheetMarginMm = 5;

    /// <summary>Länge eines Testetiketts auf Endlosmaterial dieser Breite in mm (Brother QL und eigene Endlosrollen).</summary>
    private static double ContinuousLength(double width) => width >= 50 ? 50 : width >= 25 ? 90 : 40;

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
