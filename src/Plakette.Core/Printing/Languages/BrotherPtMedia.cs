// SPDX-License-Identifier: MIT
using System.Globalization;
using Plakette.Core.Model;
using Plakette.Core.Resources;

namespace Plakette.Core.Printing.Languages;

/// <summary>
/// Ein TZe-Band des Brother PT-P710BT (Spezifikation 0.3 §7 C14) mit Maßen und Druckbereich aus der öffentlichen „Software
/// Developer's Manual – Raster Command Reference PT-E550W/P750W/P710BT“, Version 1.02: §2.3.2 (a) „Continuous length
/// tape“ (Breite, Druckbreite, Breitenversatz) und §2.3.5 „Raster line“ (Nadeln für den linken und rechten Rand, Nadeln
/// des Druckbereichs). Alle Punktzahlen gelten für 180 dpi.
/// </summary>
/// <param name="NominalMm">Bandbreite laut Bezeichnung in mm (z. B. 12; 3,5).</param>
/// <param name="WidthCode">
/// Bandbreite in ganzen mm für <c>ESC i z</c> n3 – wie die Statusantwort sie nennt (§4 „Status information request“,
/// Tabelle (3) „Media width“: 3,5 mm → 4, sonst die Bezeichnung).
/// </param>
/// <param name="WidthMm">Breite laut Tabelle (Spalte 1), z. B. 11,9 mm beim 12-mm-Band.</param>
/// <param name="WidthDots">Breite in Punkten (Spalte 1).</param>
/// <param name="PrintDots">Druckbreite in Punkten (Spalte 3) = Nadeln des Druckbereichs (§2.3.5).</param>
/// <param name="OffsetDots">Breitenversatz: nicht druckbarer Rand oben und unten in Punkten (Spalte 5).</param>
/// <param name="LeftPins">Nadeln für den linken Rand (§2.3.5, „Number of pins for left margin“).</param>
/// <param name="RightPins">Nadeln für den rechten Rand (§2.3.5, „Number of pins for right margin“).</param>
internal sealed record PtTape(double NominalMm, int WidthCode, double WidthMm, int WidthDots, int PrintDots, int OffsetDots, int LeftPins, int RightPins)
{
    /// <summary>Name des Bandes in der Sprache der Oberfläche (z. B. „12-mm-Band“).</summary>
    public string DisplayName => string.Format(CultureInfo.CurrentCulture, PtRasterStrings.PtRaster_Tape, BrotherPtMedia.Mm(NominalMm));

    /// <summary>
    /// Zahl der Rasterzeilen einer Seite: die Länge des Etiketts (<paramref name="labelDots"/>) ohne den Vorschub am Anfang
    /// und am Ende (§2.3.2 (a): Länge = Drucklänge + zweimal Längenversatz, der Längenversatz ist der Vorschub aus §2.3.3).
    /// </summary>
    public static int RasterLines(int labelDots) => Math.Max(0, labelDots - 2 * BrotherPtMedia.FeedDots);

    /// <summary>
    /// Der Druckbereich in Koordinaten des Etiketts, wie Designer und Vorschau sie zeigen (vor Verschiebung und
    /// 180°-Drehung, die der Erzeuger einrechnet), in Punkten: links, oben, rechts und unten (rechts/unten ausschließlich).
    /// Entlang des Bandes (x) fehlt der Vorschub am Anfang und Ende, quer (y) der Breitenversatz oben und unten. Kann über
    /// das Etikett hinausreichen, wenn eine Verschiebung den Bereich verlegt.
    /// </summary>
    /// <param name="labelWidth">Länge des Etiketts entlang des Bandes in Punkten (Etikettenbreite).</param>
    /// <param name="labelHeight">Höhe des Etiketts quer zum Band in Punkten.</param>
    /// <param name="offsetX">Verschiebung nach rechts in Punkten (<c>offsetXMm</c>).</param>
    /// <param name="offsetY">Verschiebung nach unten in Punkten (<c>offsetYMm</c>).</param>
    /// <param name="rotate180">Das Etikett wird um 180° gedreht gedruckt (<c>rotate180</c>).</param>
    public (int Left, int Top, int Right, int Bottom) DesignWindow(int labelWidth, int labelHeight, int offsetX, int offsetY, bool rotate180)
    {
        // Im Druckbild (nach Verschiebung und Drehung) liegt der Druckbereich fest: nach dem Vorschub und am Breitenversatz
        int left = BrotherPtMedia.FeedDots, top = OffsetDots;
        int right = left + RasterLines(labelWidth), bottom = top + PrintDots;
        // Zurück ins Etikett: erst die Drehung um die Mitte des Etiketts, dann die Verschiebung abziehen
        if (rotate180) (left, top, right, bottom) = (labelWidth - right, labelHeight - bottom, labelWidth - left, labelHeight - top);
        return (left - offsetX, top - offsetY, right - offsetX, bottom - offsetY);
    }
}

/// <summary>
/// Die Bandtabelle des Brother PT-P710BT (Spezifikation 0.3 §7 C14) und die Prüfung eines Etiketts dagegen. Quelle: Brother,
/// „Software Developer's Manual – Raster Command Reference PT-E550W/P750W/P710BT“, Version 1.02, §2.3.1–§2.3.5.
/// </summary>
/// <remarks>
/// <para>
/// Lage des Etiketts: Das Band läuft quer („Landscape“, §2.3.2 (a)); die Etikettenbreite ist die Länge entlang des Bandes,
/// die Etikettenhöhe die Bandbreite. Ein Etikett passt zu einem Band, wenn seine Höhe auf ±0,3 mm der Bezeichnung oder
/// der Breite laut Tabelle entspricht (wie bei Brother QL). Gedruckt wird immer mit 180 dpi (§2.3.1); die Auflösung des
/// Etiketts (203/300/600 dpi, die einzigen des Etikettmodells) zählt nur für Druckerschriften und Füllmuster.
/// </para>
/// <para>
/// Länge: das Handbuch erlaubt 4,4 bis 1 000 mm (§2.3.4, Rand von je 2 mm eingeschlossen); Etiketten von Plakette sind
/// 5 bis 400 mm breit (<see cref="LabelSetup.MinWidthMm"/>, <see cref="LabelSetup.MaxWidthMm"/>). Es gilt der engere
/// Bereich. Kürzere Abschnitte als 24,5 mm schiebt der Drucker laut §2.3.4 auf 24,5 mm (Lage des Inhalts darauf ist an
/// Hardware zu prüfen). Das 3,5-mm-Band steht in der Tabelle, ist aber nicht wählbar: Etiketten sind mindestens 5 mm hoch
/// (<see cref="LabelSetup.MinHeightMm"/>). Schrumpfschläuche (HS) bietet Plakette nicht an.
/// </para>
/// </remarks>
internal static class BrotherPtMedia
{
    /// <summary>Die Auflösung des Kopfs (§2.3.1: 180 × 180 dpi; 180 × 360 dpi „high resolution“ wird nicht verwendet).</summary>
    public const int Dpi = 180;

    /// <summary>Nadeln des Druckkopfs (§2.3.5: „Total number of pins: 128pin“).</summary>
    public const int Pins = 128;

    /// <summary>Bytes je entpackter Rasterzeile (§4 „G“: n = 16 ohne Kompression).</summary>
    public const int BytesPerLine = Pins / 8;

    /// <summary>Vorschub (Rand) am Anfang und Ende jedes Etiketts in Punkten: das Minimum aus §2.3.3, 2 mm (14 Punkte).</summary>
    public const int FeedDots = 14;

    /// <summary>Kürzestes Etikett in mm: 4,4 mm laut §2.3.4, Etiketten von Plakette ab 5 mm.</summary>
    public static double MinLengthMm => Math.Max(4.4, LabelSetup.MinWidthMm);

    /// <summary>Längstes Etikett in mm: 1 000 mm laut §2.3.4, Etiketten von Plakette bis 400 mm.</summary>
    public static double MaxLengthMm => Math.Min(1000, LabelSetup.MaxWidthMm);

    /// <summary>Kürzester Abschnitt, den der Drucker ausgibt (§2.3.4: 24,5 mm); kürzere Etiketten kommen auf 24,5 mm.</summary>
    public const double MinPieceMm = 24.5;

    /// <summary>Toleranz der Zuordnung nach Bezeichnung bzw. Tabellenbreite in mm (wie Brother QL).</summary>
    public const double ToleranceMm = 0.3;

    /// <summary>
    /// Die TZe-Bänder aus §2.3.2 (a) mit den Randnadeln aus §2.3.5. Spalten: Bezeichnung, n3, Breite in mm, Breite,
    /// Druckbreite und Breitenversatz in Punkten, Randnadeln links und rechts.
    /// </summary>
    public static IReadOnlyList<PtTape> All { get; } =
    [
        new(3.5, 4, 3.40, 24, 24, 0, 52, 52),
        new(6, 6, 5.90, 42, 32, 5, 48, 48),
        new(9, 9, 9.00, 64, 50, 7, 39, 39),
        new(12, 12, 11.9, 84, 70, 7, 29, 29),
        new(18, 18, 18.1, 128, 112, 8, 8, 8),
        new(24, 24, 24.0, 170, 128, 21, 0, 0),
    ];

    /// <summary>Die Bänder, zu denen ein Etikett passen kann (Höhe mindestens <see cref="LabelSetup.MinHeightMm"/>).</summary>
    public static IReadOnlyList<PtTape> Offered => [.. All.Where(t => t.NominalMm >= LabelSetup.MinHeightMm)];

    /// <summary>Das Band, zu dem die Etikettenhöhe passt; null = keins.</summary>
    public static PtTape? Find(LabelSetup setup)
    {
        ArgumentNullException.ThrowIfNull(setup);
        return Find(setup.HeightMm);
    }

    /// <summary>Das Band zu einer Etikettenhöhe in mm (Bezeichnung oder Tabellenbreite, je ±0,3 mm); null = keins.</summary>
    public static PtTape? Find(double heightMm) =>
        double.IsFinite(heightMm) ? All.FirstOrDefault(t => Fits(heightMm, t.NominalMm) || Fits(heightMm, t.WidthMm)) : null;

    /// <summary>
    /// Spezifikation 0.3 §7 C14 (<c>LanguageSupport.CheckValue</c>): der Eigenschaftspfad des ersten Werts, den Brother
    /// P-touch nicht druckt; null = alles gut.
    /// </summary>
    public static string? CheckValue(LabelSetup setup) => Problems(setup).FirstOrDefault().Path;

    /// <summary>
    /// Alle Werte der Einrichtung, die Brother P-touch nicht druckt, je mit Eigenschaftspfad und Meldung (übersetzt, aus
    /// <see cref="PtRasterStrings"/>); leer = alles gut.
    /// </summary>
    public static IReadOnlyList<(string Path, string Message)> Problems(LabelSetup setup)
    {
        ArgumentNullException.ThrowIfNull(setup);
        var result = new List<(string, string)>();
        void Add(string path, string reason) => result.Add((path, Format(PtRasterStrings.PtRaster_Error_Setting, path, reason)));

        // §2.3.1: gedruckt wird immer mit 180 dpi; das Etikett braucht trotzdem eine Auflösung des Modells (Schriften, Muster)
        if (!Units.SupportedDpi.Contains(setup.Dpi))
            Add("setup.dpi", Format(PtRasterStrings.PtRaster_Reason_Dpi, Dpi, setup.Dpi, string.Join(", ", Units.SupportedDpi)));
        // §2.3.2: Bänder sind Endlosmaterial (keine Lücke, keine Schwarzmarke)
        if (setup.Media != MediaType.Continuous) Add("setup.media", PtRasterStrings.PtRaster_Reason_Media);
        // §3/§4: Die Raster-Befehle kennen weder Schwärzung noch Geschwindigkeit
        if (setup.Darkness is not null) Add("setup.darkness", PtRasterStrings.PtRaster_Reason_Darkness);
        if (setup.SpeedIps is not null) Add("setup.speedIps", PtRasterStrings.PtRaster_Reason_Speed);
        // §2.3.2 (a): die Etikettenhöhe ist die Bandbreite
        if (Find(setup) is null)
            Add("setup.heightMm", Format(PtRasterStrings.PtRaster_Reason_Tape, Mm(setup.HeightMm), string.Join(", ", Offered.Select(t => t.DisplayName))));
        // §2.3.4: Länge (Etikettenbreite) im engeren Bereich aus Handbuch und Etikettmodell
        if (!double.IsFinite(setup.WidthMm) || setup.WidthMm < MinLengthMm - 1e-9 || setup.WidthMm > MaxLengthMm + 1e-9)
            Add("setup.widthMm", Format(PtRasterStrings.PtRaster_Reason_Length, Mm(MinLengthMm), Mm(MaxLengthMm), Mm(setup.WidthMm)));
        if (setup.Cutter is { } cutter)
        {
            // §4 ESC i M (Auto-Schnitt je Etikett), ESC i K (kein Kettendruck = Schnitt nach dem letzten); ESC i A „cut each
            // * labels“ hat der PT-P710BT nicht (§2.1, §3) – also nur nach jedem Etikett
            if (cutter.Mode is not (CutMode.EveryN or CutMode.EndOfJob)) Add("setup.cutter.mode", PtRasterStrings.PtRaster_Reason_CutMode);
            if (cutter.Condition is not null) Add("setup.cutter.condition", PtRasterStrings.PtRaster_Reason_CutCondition);
            if (cutter.Mode == CutMode.EveryN && cutter.Count != 1)
                Add("setup.cutter.count", Format(PtRasterStrings.PtRaster_Reason_CutCount, cutter.Count));
        }
        return result;
    }

    /// <summary>
    /// Bandbreite des Testetiketts in mm, solange auf der Druckerkarte kein anderes Band gewählt ist: 12 mm (das häufigste
    /// TZe-Band).
    /// </summary>
    public const double TestLabelTapeMm = 12;

    /// <summary>Länge des Testetiketts entlang des Bandes in mm (schmale Bänder bis 12 mm).</summary>
    public const double TestLabelLengthMm = 64;

    /// <summary>Länge des Testetiketts auf breitem Band (ab 18 mm: Logo, Zeilen, Code 128 und QR-Code nebeneinander) in mm.</summary>
    public const double WideTestLabelLengthMm = 100;

    /// <summary>Länge des Testetiketts entlang des Bandes <paramref name="tape"/> in mm.</summary>
    public static double TestLabelLength(PtTape tape)
    {
        ArgumentNullException.ThrowIfNull(tape);
        return tape.NominalMm >= 18 ? WideTestLabelLengthMm : TestLabelLengthMm;
    }

    /// <summary>
    /// Das Band für das Testetikett der Seite Drucker: das wählbare Band (<see cref="Offered"/>) mit der Bezeichnung
    /// <paramref name="tapeMm"/> (±0,3 mm); ohne Angabe oder ohne passendes Band das 12-mm-Band.
    /// </summary>
    public static PtTape TestLabelTape(double? tapeMm) =>
        (tapeMm is { } mm ? Offered.FirstOrDefault(t => Fits(mm, t.NominalMm)) : null) ?? Offered.First(t => t.NominalMm == TestLabelTapeMm);

    /// <summary>
    /// Einrichtung des Testetiketts der Seite Drucker für Brother P-touch (Spezifikation §9.3, Spezifikation 0.3 §7 C14): ein
    /// <see cref="TestLabelLength"/> langes Stück von <paramref name="tape"/> (Etikettenhöhe = Bandbreite, §2.3.2 (a)) bei <paramref name="dpi"/>
    /// (Auflösung des Etiketts).
    /// </summary>
    public static LabelSetup TestLabelSetup(int dpi, PtTape tape)
    {
        ArgumentNullException.ThrowIfNull(tape);
        return new() { WidthMm = TestLabelLength(tape), HeightMm = tape.NominalMm, Dpi = dpi, Media = MediaType.Continuous };
    }

    /// <summary>Passt <paramref name="value"/> zu <paramref name="size"/> (±0,3 mm)?</summary>
    private static bool Fits(double value, double size) => Math.Abs(value - size) <= ToleranceMm + 1e-9;

    /// <summary>Millimeter für Meldungen (höchstens eine Nachkommastelle).</summary>
    internal static string Mm(double value) => value.ToString("0.#", CultureInfo.CurrentCulture);

    private static string Format(string pattern, params object[] args) => string.Format(CultureInfo.CurrentCulture, pattern, args);
}
