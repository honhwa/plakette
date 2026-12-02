// SPDX-License-Identifier: MIT
using System.Globalization;
using Plakette.Core.Model;
using Plakette.Core.Resources;

namespace Plakette.Core.Printing.Languages;

/// <summary>
/// Ein Medium der Brother QL-800/810W/820NWB (Spezifikation 0.3 §7 C4) mit Maßen und Druckbereich aus der öffentlichen
/// „Raster Command Reference QL-800/810W/820NWB“, Version 1.01, §2.3.2 (Page size), §2.3.3 (Feed amount) und §2.3.5
/// (Raster line, Randnadeln). Alle Punktzahlen gelten für 300 dpi.
/// </summary>
/// <param name="DieCut">Gestanzte Etiketten (sonst Endlosband).</param>
/// <param name="Round">Runde Etiketten (Durchmesser = Breite = Länge).</param>
/// <param name="NominalWidthMm">Nennbreite in mm (Bezeichnung; <c>ESC i z</c> n3).</param>
/// <param name="NominalLengthMm">Nennlänge in mm (Bezeichnung; <c>ESC i z</c> n4); 0 beim Endlosband.</param>
/// <param name="WidthMm">Breite laut Tabelle (Spalte 1), z. B. 53,8 mm beim 54-mm-Band.</param>
/// <param name="LengthMm">Länge laut Tabelle (Spalte 2), z. B. 89,8 mm beim Etikett 29 × 90; 0 beim Endlosband.</param>
/// <param name="WidthDots">Breite in Punkten (Spalte 1).</param>
/// <param name="LengthDots">Länge in Punkten (Spalte 2); 0 beim Endlosband (Länge des Etiketts).</param>
/// <param name="PrintWidthDots">Breite des Druckbereichs in Punkten (Spalte 3).</param>
/// <param name="PrintLengthDots">Länge des Druckbereichs in Punkten (Spalte 4); 0 beim Endlosband (Länge minus Ränder).</param>
/// <param name="WidthOffsetDots">Breitenversatz: nicht druckbarer Rand links und rechts in Punkten (Spalte 5).</param>
/// <param name="LengthOffsetDots">
/// Längenversatz: nicht druckbarer Rand oben in Punkten (Spalte 6); beim Endlosband der Vorschub aus §2.3.3 (3 mm, 35 Punkte)
/// am Anfang und am Ende.
/// </param>
/// <param name="LeftPins">Randnadeln links (Tabelle in §2.3.5, „Number of Pins for Left Margin“).</param>
/// <param name="RightPins">Randnadeln rechts (Tabelle in §2.3.5, „Number of Pins for Right Margin“).</param>
internal sealed record QlMedium(
    bool DieCut,
    bool Round,
    int NominalWidthMm,
    int NominalLengthMm,
    double WidthMm,
    double LengthMm,
    int WidthDots,
    int LengthDots,
    int PrintWidthDots,
    int PrintLengthDots,
    int WidthOffsetDots,
    int LengthOffsetDots,
    int LeftPins,
    int RightPins)
{
    /// <summary>Name des Mediums in der Sprache der Oberfläche (z. B. „62-mm-Endlosband“).</summary>
    public string DisplayName => Round
        ? Format(QlRasterStrings.QlRaster_Media_Round, NominalWidthMm)
        : DieCut
            ? Format(QlRasterStrings.QlRaster_Media_DieCut, NominalWidthMm, NominalLengthMm)
            : Format(QlRasterStrings.QlRaster_Media_Continuous, NominalWidthMm);

    /// <summary>
    /// Zahl der Rasterzeilen einer Seite: beim gestanzten Etikett die Länge des Druckbereichs laut Tabelle, beim Endlosband
    /// die Länge des Etiketts (<paramref name="labelDots"/>) minus Vorschub am Anfang und am Ende (§2.3.2 (a): Länge =
    /// Druckbereichslänge + zweimal Längenversatz).
    /// </summary>
    public int RasterLines(int labelDots) => DieCut ? PrintLengthDots : Math.Max(0, labelDots - 2 * LengthOffsetDots);

    /// <summary>
    /// Der Druckbereich in Koordinaten des Etiketts, wie Designer und Vorschau sie zeigen (vor Verschiebung und
    /// 180°-Drehung, die der Erzeuger einrechnet), in Punkten: links, oben, rechts und unten (rechts/unten ausschließlich).
    /// Kann über das Etikett hinausreichen, wenn eine Verschiebung den Bereich verlegt.
    /// </summary>
    /// <param name="labelWidth">Breite des Etiketts in Punkten.</param>
    /// <param name="labelHeight">Länge des Etiketts in Punkten.</param>
    /// <param name="offsetX">Verschiebung nach rechts in Punkten (<c>offsetXMm</c>).</param>
    /// <param name="offsetY">Verschiebung nach unten in Punkten (<c>offsetYMm</c>).</param>
    /// <param name="rotate180">Das Etikett wird um 180° gedreht gedruckt (<c>rotate180</c>).</param>
    public (int Left, int Top, int Right, int Bottom) DesignWindow(int labelWidth, int labelHeight, int offsetX, int offsetY, bool rotate180)
    {
        // Im Druckbild (nach Verschiebung und Drehung) liegt der Druckbereich fest an den Versätzen der Tabelle
        int left = WidthOffsetDots, top = LengthOffsetDots, right = left + PrintWidthDots, bottom = top + RasterLines(labelHeight);
        // Zurück ins Etikett: erst die Drehung um die Mitte des Etiketts, dann die Verschiebung abziehen
        if (rotate180) (left, top, right, bottom) = (labelWidth - right, labelHeight - bottom, labelWidth - left, labelHeight - top);
        return (left - offsetX, top - offsetY, right - offsetX, bottom - offsetY);
    }

    private static string Format(string pattern, params object[] args) => string.Format(CultureInfo.CurrentCulture, pattern, args);
}

/// <summary>
/// Die Medientabelle der Brother QL-800/810W/820NWB (Spezifikation 0.3 §7 C4) und die Prüfung eines Etiketts dagegen. Quelle:
/// Brother, „Software Developer's Manual – Raster Command Reference QL-800/810W/820NWB“, Version 1.01, §2.3.1–§2.3.5.
/// </summary>
/// <remarks>
/// <para>
/// Ein Etikett wird nach seiner Nennbezeichnung mit einer Toleranz von ±0,3 mm zugeordnet (29 × 90 mm passt zum Etikett mit
/// 89,8 mm Länge). Zusätzlich passt die Größe laut Tabelle mit derselben Toleranz – so passen auch die Etiketten, deren echte
/// Länge mehr als 0,3 mm von der Bezeichnung abweicht (62 × 60: 60,6 mm; 62 × 75: 75,4 mm; 60 × 86: 86,8 mm).
/// </para>
/// <para>
/// Nicht in der Tabelle: das runde Etikett mit 58 mm (ID 273) – es hat einen ausgesparten Bereich in der Mitte, dessen Maße
/// in Version 1.01 der Referenz nicht schlüssig angegeben sind (die Zeile wiederholt die Werte des Etiketts 17 × 54). Die
/// Etiketten 62 × 60 und 62 × 75 stehen nicht in der Nadeltabelle von §2.3.5; sie bekommen die Randnadeln der übrigen
/// 62-mm-Medien (12 / 696 / 12), weil Breite, Druckbreite und Breitenversatz gleich sind.
/// </para>
/// </remarks>
internal static class BrotherQlMedia
{
    /// <summary>Die einzige Auflösung (§2.3.1: 300 × 300 dpi; die Hochauflösung 300 × 600 dpi wird nicht verwendet).</summary>
    public const int Dpi = 300;

    /// <summary>Nadeln des Druckkopfs (§2.3.5: „Total number of pins: 720 pins“).</summary>
    public const int Pins = 720;

    /// <summary>Bytes je Rasterzeile ohne Kompression (§4 „Raster graphics transfer“: n = 90).</summary>
    public const int BytesPerLine = Pins / 8;

    /// <summary>Vorschub (Rand) beim Endlosband in Punkten: das Minimum aus §2.3.3, 3 mm (35 Punkte).</summary>
    public const int ContinuousFeedDots = 35;

    /// <summary>Kürzestes Endlosband in mm (§2.3.4: 12,7 mm, 150 Punkte).</summary>
    public const double MinContinuousMm = 12.7;

    /// <summary>Längstes Endlosband in mm (§2.3.4: 1 000 mm, 11 811 Punkte).</summary>
    public const double MaxContinuousMm = 1000;

    /// <summary>Höchstzahl bei „Schnitt alle n Etiketten“ (§4 <c>ESC i A</c>: 1 … 255).</summary>
    public const int MaxCutEvery = 255;

    /// <summary>Toleranz der Zuordnung nach Bezeichnung bzw. Tabellengröße in mm.</summary>
    public const double ToleranceMm = 0.3;

    /// <summary>
    /// Die Medien: Endlosbänder aus §2.3.2 (a), gestanzte und runde Etiketten aus §2.3.2 (b), Randnadeln aus §2.3.5. Spalten:
    /// gestanzt, rund, Nennbreite, Nennlänge, Breite und Länge in mm, Breite und Länge in Punkten, Druckbreite und
    /// Drucklänge in Punkten, Breiten- und Längenversatz in Punkten, Randnadeln links und rechts.
    /// </summary>
    public static IReadOnlyList<QlMedium> All { get; } =
    [
        // (a) Endlosband (Continuous length tape): Länge frei (§2.3.4), Längenversatz = Vorschub (§2.3.3)
        new(false, false, 12, 0, 12.0, 0, 142, 0, 106, 0, 18, ContinuousFeedDots, 585, 29),
        new(false, false, 29, 0, 29.0, 0, 342, 0, 306, 0, 18, ContinuousFeedDots, 408, 6),
        new(false, false, 38, 0, 38.0, 0, 449, 0, 413, 0, 18, ContinuousFeedDots, 295, 12),
        new(false, false, 50, 0, 50.0, 0, 590, 0, 554, 0, 18, ContinuousFeedDots, 154, 12),
        new(false, false, 54, 0, 53.8, 0, 636, 0, 590, 0, 23, ContinuousFeedDots, 130, 0),
        new(false, false, 62, 0, 62.0, 0, 732, 0, 696, 0, 18, ContinuousFeedDots, 12, 12),
        // (b) gestanzte Etiketten (Die-cut labels)
        new(true, false, 17, 54, 17.0, 53.9, 201, 636, 165, 566, 18, 35, 555, 0),
        new(true, false, 17, 87, 17.0, 86.9, 201, 1026, 165, 956, 18, 35, 555, 0),
        new(true, false, 23, 23, 23.0, 23.0, 272, 272, 236, 202, 18, 35, 442, 42),
        new(true, false, 29, 42, 29.0, 41.9, 342, 495, 306, 425, 18, 35, 408, 6),
        new(true, false, 29, 90, 29.0, 89.8, 342, 1061, 306, 991, 18, 35, 408, 6),
        new(true, false, 38, 90, 38.0, 89.8, 449, 1061, 413, 991, 18, 35, 295, 12),
        new(true, false, 39, 48, 39.0, 47.8, 461, 565, 425, 495, 18, 35, 289, 6),
        new(true, false, 52, 29, 52.0, 28.9, 614, 341, 578, 271, 18, 35, 142, 0),
        new(true, false, 54, 29, 54.0, 28.9, 638, 341, 602, 271, 18, 35, 59, 59),
        new(true, false, 60, 86, 60.0, 86.8, 708, 1024, 672, 954, 18, 35, 24, 24),
        new(true, false, 62, 29, 62.0, 28.9, 732, 341, 696, 271, 18, 35, 12, 12),
        new(true, false, 62, 60, 62.0, 60.6, 732, 716, 696, 645, 18, 35, 12, 12),
        new(true, false, 62, 75, 62.0, 75.4, 732, 891, 696, 820, 18, 35, 12, 12),
        new(true, false, 62, 100, 62.0, 99.8, 732, 1179, 696, 1109, 18, 35, 12, 12),
        // runde Etiketten (Dia): Druckbereich ist das Quadrat im Kreis laut Tabelle
        new(true, true, 12, 12, 12.0, 12.0, 142, 142, 94, 94, 24, 24, 513, 113),
        new(true, true, 24, 24, 24.0, 24.0, 284, 284, 236, 236, 24, 24, 442, 42),
    ];

    /// <summary>
    /// Das Medium, zu dem die Einrichtung passt (Art, Breite, bei gestanzten Etiketten auch Länge); null = keins, auch bei
    /// Schwarzmarke und bei einer Materialart, die es nicht gibt (nur über Code möglich).
    /// </summary>
    public static QlMedium? Find(LabelSetup setup)
    {
        ArgumentNullException.ThrowIfNull(setup);
        if (setup.Media is not (MediaType.Continuous or MediaType.Gap)) return null;
        bool dieCut = setup.Media == MediaType.Gap;
        foreach (var medium in All)
        {
            if (medium.DieCut != dieCut || !Fits(setup.WidthMm, medium.NominalWidthMm, medium.WidthMm)) continue;
            if (!dieCut || Fits(setup.HeightMm, medium.NominalLengthMm, medium.LengthMm)) return medium;
        }
        return null;
    }

    /// <summary>
    /// Spezifikation 0.3 §7 C4 (<c>LanguageSupport.CheckValue</c>): der Eigenschaftspfad des ersten Werts, den Brother QL nicht
    /// druckt (Auflösung, Schwarzmarke, Schwärzung, Geschwindigkeit, Format, Länge des Endlosbands, Schneiden); null = alles gut.
    /// </summary>
    public static string? CheckValue(LabelSetup setup) => Problems(setup).FirstOrDefault().Path;

    /// <summary>
    /// Alle Werte der Einrichtung, die Brother QL nicht druckt, je mit Eigenschaftspfad und Meldung (übersetzt, aus
    /// <see cref="QlRasterStrings"/>); leer = alles gut.
    /// </summary>
    public static IReadOnlyList<(string Path, string Message)> Problems(LabelSetup setup)
    {
        ArgumentNullException.ThrowIfNull(setup);
        var result = new List<(string, string)>();
        void Add(string path, string reason) => result.Add((path, Format(QlRasterStrings.QlRaster_Error_Setting, path, reason)));

        // §2.3.1: nur 300 dpi (die Hochauflösung 300 × 600 nutzt Plakette nicht)
        if (setup.Dpi != Dpi) Add("setup.dpi", Format(QlRasterStrings.QlRaster_Reason_Dpi, Dpi, setup.Dpi));
        // §2.3.2: Endlosband und gestanzte Etiketten, keine Schwarzmarke
        if (setup.Media == MediaType.BlackMark) Add("setup.media", QlRasterStrings.QlRaster_Reason_BlackMark);
        // Eine Materialart, die es nicht gibt (nur über Code, an der Normalisierung vorbei): dieselbe Meldung wie bei ZPL
        else if (!Enum.IsDefined(setup.Media)) Add("setup.media", PrintStrings.Print_Zpl_MediaInvalid);
        // §3/§4: Die Raster-Befehle kennen weder Schwärzung noch Geschwindigkeit
        if (setup.Darkness is not null) Add("setup.darkness", QlRasterStrings.QlRaster_Reason_Darkness);
        if (setup.SpeedIps is not null) Add("setup.speedIps", QlRasterStrings.QlRaster_Reason_Speed);
        if (setup.Media is MediaType.Gap or MediaType.Continuous)
        {
            bool dieCut = setup.Media == MediaType.Gap;
            if (Find(setup) is not { } medium)
            {
                // Vorgeschlagen werden nur Medien derselben Art, bei passender Breite nur die Längen dieser Breite
                var offered = Offered(setup.WidthMm, dieCut, out bool widthKnown);
                Add(widthKnown ? "setup.heightMm" : "setup.widthMm", Format(QlRasterStrings.QlRaster_Reason_Format,
                    Mm(setup.WidthMm), Mm(setup.HeightMm), dieCut ? QlRasterStrings.QlRaster_Kind_DieCut : QlRasterStrings.QlRaster_Kind_Continuous,
                    string.Join(", ", offered.Select(m => m.DisplayName))));
            }
            else if (!medium.DieCut && (!double.IsFinite(setup.HeightMm) || setup.HeightMm < MinContinuousMm - 1e-9 || setup.HeightMm > MaxContinuousMm + 1e-9))
            {
                // §2.3.4: Endlosband 12,7 … 1 000 mm
                Add("setup.heightMm", Format(QlRasterStrings.QlRaster_Reason_Length, Mm(MinContinuousMm), Mm(MaxContinuousMm), Mm(setup.HeightMm)));
            }
        }
        if (setup.Cutter is { } cutter)
        {
            // §4 ESC i M (Auto-Schnitt), ESC i A (alle n, 1 … 255), ESC i K (Schnitt am Ende); nichts sonst
            if (cutter.Mode is not (CutMode.EveryN or CutMode.EndOfJob)) Add("setup.cutter.mode", QlRasterStrings.QlRaster_Reason_CutMode);
            if (cutter.Condition is not null) Add("setup.cutter.condition", QlRasterStrings.QlRaster_Reason_CutCondition);
            if (cutter.Mode == CutMode.EveryN && cutter.Count is < 1 or > MaxCutEvery)
                Add("setup.cutter.count", Format(QlRasterStrings.QlRaster_Reason_CutCount, MaxCutEvery, cutter.Count));
        }
        return result;
    }

    /// <summary>
    /// Die Medien, die die Meldung „Dieses Etikettenformat gibt es für Brother QL nicht“ nennt: die der Art
    /// <paramref name="dieCut"/> (gestanzt mit den runden Etiketten bzw. Endlosband); passt die Breite zu einem davon
    /// (<paramref name="widthKnown"/>), nur die mit dieser Breite.
    /// </summary>
    internal static IReadOnlyList<QlMedium> Offered(double widthMm, bool dieCut, out bool widthKnown)
    {
        var kind = All.Where(m => m.DieCut == dieCut).ToList();
        var sameWidth = kind.Where(m => Fits(widthMm, m.NominalWidthMm, m.WidthMm)).ToList();
        widthKnown = sameWidth.Count > 0;
        return widthKnown ? sameWidth : kind;
    }

    /// <summary>
    /// Einrichtung des Testetiketts der Seite Drucker für Brother QL (Spezifikation §9.3, Spezifikation 0.3 §7 C4): 62-mm-Endlosband
    /// (das Medium des 62-mm-Kopfs aus dem Profil <c>brotherql-62mm</c>), 300 dpi, so lang, dass das Testetikett (50 × 25 mm)
    /// mit <see cref="TestLabelShiftX"/>/<see cref="TestLabelShiftY"/> ganz im Druckbereich liegt (seitlich 1,5 mm, am Anfang
    /// und Ende je 3 mm Rand, §2.3.2 (a), §2.3.3).
    /// </summary>
    public static LabelSetup TestLabelSetup() => new() { WidthMm = 62, HeightMm = 31, Dpi = Dpi, Media = MediaType.Continuous };

    /// <summary>Verschiebung des Testetiketts nach rechts in mm: mittig auf dem 62-mm-Band.</summary>
    public const double TestLabelShiftX = 6;

    /// <summary>Verschiebung des Testetiketts nach unten in mm: mittig zwischen den Rändern am Anfang und Ende.</summary>
    public const double TestLabelShiftY = 3;

    /// <summary>Passt <paramref name="value"/> zur Bezeichnung oder zur Tabellengröße (je ±0,3 mm)?</summary>
    private static bool Fits(double value, double nominal, double table) =>
        double.IsFinite(value) && (Math.Abs(value - nominal) <= ToleranceMm + 1e-9 || Math.Abs(value - table) <= ToleranceMm + 1e-9);

    /// <summary>Millimeter für Meldungen (höchstens eine Nachkommastelle).</summary>
    internal static string Mm(double value) => value.ToString("0.#", CultureInfo.CurrentCulture);

    private static string Format(string pattern, params object[] args) => string.Format(CultureInfo.CurrentCulture, pattern, args);
}
