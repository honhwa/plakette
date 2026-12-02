// SPDX-License-Identifier: MIT
using Plakette.Core.Model;
using Plakette.Tests.TestSupport;

namespace Plakette.Tests.Printing.Languages.Independent;

/// <summary>
/// Querprüfung der Sprachen aus 0.2 (Spezifikation 0.3 §4.7 Nr. 4, §7 C7a): Der Erzeuger hat geschrieben (die vorhandenen
/// Golden Files bzw. weitere Ausgaben als schwarzer Kasten), der unabhängige Leser zeichnet, und das Ergebnis muss Punkt für
/// Punkt der Vorschau (Ziel Druck) entsprechen, ohne Probleme. Die Kopfwerte stehen von Hand aus dem Handbuch gerechnet als
/// Zahlen im Test; wo das Handbuch keine Zuordnung zu den Werten von Plakette nennt (Schwärzung außer CPCL, CPCL SPEED),
/// halten sie die von Plakette gewählte Abbildung fest – so steht es im Kommentar über den Tests. Die gefundenen
/// Unterschiede sind behoben; kein Fall ist mehr übersprungen.
/// </summary>
/// <remarks>
/// Lesarten (Spezifikation 0.3 §7 C7b „die Querprüfung hält die Lesart fest“): Für DPL und SBPL gibt es keine frei verfügbare
/// Referenz des Herstellers; die Leser stützen sich auf Fremdkopien. Plakette ändert deren
/// Ausgabe nur, wo eine freie Herstellerquelle den Befund trägt, und liest sonst mit der Lesart der Ausgabe von Plakette:
/// DPL ohne <c>&lt;SOH&gt;D</c> (<see cref="LegacyReaderOptions.DplSohRequired"/> = false), SBPL mit Position 0 als
/// Startpunkt und Linienbreite 01 (<see cref="LegacyReaderOptions.SbplStartPointZero"/>,
/// <see cref="LegacyReaderOptions.SbplLineWidthOne"/>) und mit den Geschwindigkeiten des CL4NX Plus
/// (<see cref="LegacySbplModel.Cl4nxPlus"/>). Alle vier Punkte stehen im Hardware-Prüfplan §14.
/// </remarks>
public sealed class LegacyCrossCheckTests
{
    /// <summary>Kennzeichen für „Kopfwert wird nicht gesendet“.</summary>
    private const int NotSent = -1;

    /// <summary>
    /// Die erwarteten Kopfwerte (von Hand aus dem Handbuch); null = nicht verglichen, <see cref="NotSent"/> = darf nicht
    /// gesendet sein. <paramref name="MediaOneOf"/> und <paramref name="DarknessOneOf"/> lassen mehrere gleichwertige Werte zu,
    /// wo das Handbuch selbst zwei Wege nennt (z. B. CPCL <c>CONTRAST</c> 2 und 3, 9.4). <paramref name="FeedToMark"/>:
    /// Vorschub bis zur Marke nach dem Druck (CPCL <c>FORM</c>, 9.6); null = nicht verglichen.
    /// </summary>
    private sealed record Head(int Width, int Height, int Quantity, LegacyMedia? Media = null, int? Gap = null, int? Darkness = null, int? Speed = null, int? ContinuousLength = null,
        IReadOnlyList<LegacyMedia>? MediaOneOf = null, IReadOnlyList<int>? DarknessOneOf = null, bool? FeedToMark = null);

    private static LegacyReferenceJob Read(PrinterLanguage language, byte[] bytes, LabelDocument document, bool[,] preview)
    {
        // Lesarten von DPL und SBPL siehe <remarks> der Klasse
        var options = new LegacyReaderOptions(document.Setup.Dpi, preview.GetLength(1), preview.GetLength(0),
            SbplModel: LegacySbplModel.Cl4nxPlus, DplSohRequired: false, SbplStartPointZero: true, SbplLineWidthOne: true);
        return language switch
        {
            PrinterLanguage.Epl2 => Epl2ReferenceReader.Read(bytes, options),
            PrinterLanguage.Cpcl => CpclReferenceReader.Read(bytes, options),
            PrinterLanguage.Tspl => TsplReferenceReader.Read(bytes, options),
            PrinterLanguage.Dpl => DplReferenceReader.Read(bytes, options),
            PrinterLanguage.Sbpl => SbplReferenceReader.Read(bytes, options),
            _ => throw new ArgumentOutOfRangeException(nameof(language)),
        };
    }

    /// <summary>
    /// Liest <paramref name="bytes"/>, verlangt null Probleme und für jedes Format Punkt für Punkt die Vorschau und die
    /// Kopfwerte <paramref name="head"/>; <paramref name="labels"/> Formate (verschiedene Etiketten).
    /// </summary>
    private static void Check(byte[] bytes, LabelDocument document, int quantity, int copies, int labels, Head head)
    {
        var language = document.Setup.Printer!.Language;
        var previews = Enumerable.Range(0, labels).Select(i => C7aDocuments.Preview(document, quantity, copies, i)).ToList();
        var job = Read(language, bytes, document, previews[0]);
        // Alle Unterschiede sammeln, damit die Meldung den ganzen Befund zeigt
        var findings = job.Problems.Select(p => "Problem: " + p).ToList();
        if (job.Labels.Count != labels) findings.Add($"{job.Labels.Count} Formate statt {labels}");
        for (int i = 0; i < Math.Min(labels, job.Labels.Count); i++)
        {
            var label = job.Labels[i];
            string prefix = $"Etikett {i + 1}: ";
            if ((label.Width, label.Height) != (head.Width, head.Height)) findings.Add(prefix + $"Größe {label.Width}×{label.Height} statt {head.Width}×{head.Height}");
            if (label.Quantity != head.Quantity) findings.Add(prefix + $"Menge {label.Quantity} statt {head.Quantity}");
            if (head.Media is { } media && label.Media != media) findings.Add(prefix + $"Material {label.Media} statt {media}");
            if (head.MediaOneOf is { } medias && !medias.Contains(label.Media)) findings.Add(prefix + $"Material {label.Media} statt {string.Join(" oder ", medias)}");
            if (head.FeedToMark is { } feed && label.FeedToMark != feed) findings.Add(prefix + (feed ? "kein Vorschub bis zur Marke (FORM)" : "Vorschub bis zur Marke (FORM), obwohl das Material keine Marke hat"));
            if (head.DarknessOneOf is { } darknesses && (label.Darkness is not { } darkness || !darknesses.Contains(darkness)))
                findings.Add(prefix + $"Schwärzung {label.Darkness?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "nicht gesendet"} statt {string.Join(" oder ", darknesses)}");
            Compare(head.Gap, label.GapDots, prefix + "Lücke", findings);
            Compare(head.Darkness, label.Darkness, prefix + "Schwärzung", findings);
            if (SpeedDifference(head.Speed, label.Speed, label.SpeedIps) is { } speed) findings.Add(prefix + speed);
            Compare(head.ContinuousLength, label.ContinuousLength, prefix + "Endlos-Länge", findings);
            if (DotDifference(Widened(previews[i], head.Width), label.Dots) is { } dots) findings.Add(prefix + dots);
        }
        Assert.True(findings.Count == 0, $"{language}: " + string.Join(" | ", findings));
    }

    /// <summary>
    /// Die Vorschau, rechts mit weißen Spalten auf <paramref name="width"/> verbreitert, wenn die Sprache eine breitere
    /// Seite braucht als das Etikett (CPCL <c>PAGE-WIDTH</c> nur in Vielfachen von 8, 6.20); sonst unverändert.
    /// </summary>
    private static bool[,] Widened(bool[,] preview, int width)
    {
        int height = preview.GetLength(0), old = preview.GetLength(1);
        if (width <= old) return preview;
        var result = new bool[height, width];
        for (int y = 0; y < height; y++)
            for (int x = 0; x < old; x++) result[y, x] = preview[y, x];
        return result;
    }

    private static void Compare(int? expected, int? actual, string what, List<string> findings)
    {
        if (expected is null) return;
        if (expected == NotSent ? actual is null : actual == expected) return;
        findings.Add($"{what} {actual?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "nicht gesendet"} statt {(expected == NotSent ? "nicht gesendet" : expected)}");
    }

    /// <summary>
    /// Vergleicht die Geschwindigkeit (erwartet: null = nicht prüfen, <see cref="NotSent"/> = nicht gesendet); null = gleich.
    /// TSPL liest halbe Stufen (SPEED 1.5 …) nur in <paramref name="ips"/>, <paramref name="speed"/> bleibt dann null – auch
    /// das ist gesendet, und die Meldung nennt den halben Wert statt „nicht gesendet“.
    /// </summary>
    internal static string? SpeedDifference(int? expected, int? speed, decimal? ips)
    {
        if (expected is not { } value) return null;
        if (speed is null && ips is { } half)
            return $"Geschwindigkeit {half.ToString(System.Globalization.CultureInfo.InvariantCulture)} statt {(value == NotSent ? "nicht gesendet" : value.ToString(System.Globalization.CultureInfo.InvariantCulture))}";
        var findings = new List<string>();
        Compare(expected, speed, "Geschwindigkeit", findings);
        return findings.Count == 0 ? null : findings[0];
    }

    /// <summary>Unterschied zweier Punktbilder (Größe bzw. Zahl und erste Stellen anderer Punkte); null = gleich.</summary>
    internal static string? DotDifference(bool[,] expected, bool[,] actual)
    {
        if (expected.GetLength(0) != actual.GetLength(0) || expected.GetLength(1) != actual.GetLength(1))
            return $"Bild {actual.GetLength(1)}×{actual.GetLength(0)} statt {expected.GetLength(1)}×{expected.GetLength(0)} der Vorschau";
        var diffs = new List<string>();
        int count = 0;
        for (int y = 0; y < expected.GetLength(0); y++)
            for (int x = 0; x < expected.GetLength(1); x++)
                if (expected[y, x] != actual[y, x])
                {
                    count++;
                    if (diffs.Count < 8) diffs.Add($"({x},{y}) {(expected[y, x] ? "fehlt" : "zu viel")}");
                }
        return count == 0 ? null : $"{count} Punkte anders als die Vorschau: {string.Join(", ", diffs)}";
    }

    private static void Golden(string name, LabelDocument document, int copies, Head head)
    {
        // Das Dokument muss genau das Golden File ergeben (sonst prüfte der Test ein anderes Etikett) – bitgenau nur unter
        // Windows: Das Rasterbild enthält Text, dessen Kantenpunkte die Schrift-Rasterung des Systems setzt; unter Linux und
        // macOS prüft der unabhängige Leser die Ausgabe des Erzeugers auf diesem System gegen dessen Vorschau (TextRaster)
        var bytes = LanguageGolden.TextRasterReference(name, () => C7aDocuments.Write(document, 1, copies));
        Check(bytes, document, 1, copies, 1, head);
    }

    // ================= Golden Files b17 (203 dpi, 40 × 20 mm, DPL 20 × 10 mm, 2 Kopien) =================
    // Hand: 8 Punkte je mm bei 203 dpi → 40 mm = 320, 20 mm = 160; Lücke 3 mm (Annahme von Plakette) = 24 Punkte.
    // Schwärzung 20 von 0 … 30 (Skala von ZPL ~SD): Aus dem Handbuch stammt nur die Tabelle von CPCL CONTRAST (9.4:
    // ~SD 20 = CONTRAST 1). Alle übrigen Schwärzungen sind die von Plakette gewählte Abbildung, kein Wert aus einem
    // Handbuch, denn EPL2 D 0 … 15 (S. 88), TSPL DENSITY 0 … 15 (S. 16), DPL H 00 … 30 (S. 45) und SBPL #E 1 … 5 (S. 331)
    // nennen keine Beziehung zu ~SD: EPL2/TSPL anteilig 20/30 · 15 = 10; DPL H = 20; SBPL 1 + 4 · 20/30 = 3,67 → 4 (am
    // Gerät zu prüfen, C7b → hardware-test-plan.md §14). Geschwindigkeit 4 Zoll/s: EPL2 S4 (GK420/GX420, S. 144), TSPL
    // SPEED 4, SBPL CS 4 (Zoll/s, S. 327); CPCL SPEED ist eine Stufe 0 … 5 ohne Zuordnung zu Zoll/s (9.23) – festgehalten
    // wird die bisherige 3 (Wahl von Plakette, kein Handbuchwert).

    [Fact]
    public void B17_EPL2() =>
        Golden("b17_epl2", C7aDocuments.B17(PrinterLanguage.Epl2), 2, new Head(320, 160, 2, LegacyMedia.Gap, 24, 10, 4));

    [Fact]
    public void B17_CPCL() =>
        Golden("b17_cpcl", C7aDocuments.B17(PrinterLanguage.Cpcl), 2, new Head(320, 160, 2, LegacyMedia.Gap, null, 1, 3));

    [Fact]
    public void B17_TSPL() =>
        Golden("b17_tspl", C7aDocuments.B17(PrinterLanguage.Tspl), 2, new Head(320, 160, 2, LegacyMedia.Gap, 24, 10, 4));

    [Fact]
    public void B17_DPL() =>
        Golden("b17_dpl", C7aDocuments.B17(PrinterLanguage.Dpl), 2, new Head(160, 80, 2, LegacyMedia.Gap, null, 20, NotSent));

    [Fact]
    public void B17_SBPL() =>
        Golden("b17_sbpl", C7aDocuments.B17(PrinterLanguage.Sbpl), 2, new Head(320, 160, 2, LegacyMedia.NotSent, null, 4, 4));

    // ================= Golden Files c1 (20 × 10 mm bei 300 und 600 dpi, 2 Kopien) =================
    // Hand: 12 bzw. 24 Punkte je mm (TSPL-Handbuch, Spezifikation §4.6) → 240 × 120 bzw. 480 × 240; Lücke 3 mm = 36 bzw. 72.

    [Fact]
    public void C1_EPL2_300() =>
        Golden("c1_epl2_300", C7aDocuments.C1(PrinterLanguage.Epl2, 300), 2, new Head(240, 120, 2, LegacyMedia.Gap, 36, 10, 4));

    [Fact]
    public void C1_EPL2_600() =>
        Golden("c1_epl2_600", C7aDocuments.C1(PrinterLanguage.Epl2, 600), 2, new Head(480, 240, 2, LegacyMedia.Gap, 72, 10, 4));

    [Fact]
    public void C1_CPCL_300() =>
        Golden("c1_cpcl_300", C7aDocuments.C1(PrinterLanguage.Cpcl, 300), 2, new Head(240, 120, 2, LegacyMedia.Gap, null, 1, 3));

    [Fact]
    public void C1_CPCL_600() =>
        Golden("c1_cpcl_600", C7aDocuments.C1(PrinterLanguage.Cpcl, 600), 2, new Head(480, 240, 2, LegacyMedia.Gap, null, 1, 3));

    [Fact]
    public void C1_TSPL_300() =>
        Golden("c1_tspl_300", C7aDocuments.C1(PrinterLanguage.Tspl, 300), 2, new Head(240, 120, 2, LegacyMedia.Gap, 36, 10, 4));

    [Fact]
    public void C1_TSPL_600() =>
        Golden("c1_tspl_600", C7aDocuments.C1(PrinterLanguage.Tspl, 600), 2, new Head(480, 240, 2, LegacyMedia.Gap, 72, 10, 4));

    [Fact]
    public void C1_DPL_300() =>
        Golden("c1_dpl_300", C7aDocuments.C1(PrinterLanguage.Dpl, 300), 2, new Head(240, 120, 2, LegacyMedia.Gap, null, 20, NotSent));

    [Fact]
    public void C1_DPL_600() =>
        Golden("c1_dpl_600", C7aDocuments.C1(PrinterLanguage.Dpl, 600), 2, new Head(480, 240, 2, LegacyMedia.Gap, null, 20, NotSent));

    [Fact]
    public void C1_SBPL_300() =>
        Golden("c1_sbpl_300", C7aDocuments.C1(PrinterLanguage.Sbpl, 300), 2, new Head(240, 120, 2, LegacyMedia.NotSent, null, 4, 4));

    [Fact]
    public void C1_SBPL_600() =>
        Golden("c1_sbpl_600", C7aDocuments.C1(PrinterLanguage.Sbpl, 600), 2, new Head(480, 240, 2, LegacyMedia.NotSent, null, 4, 4));

    // ================= Weitere Fälle (Ausgabe des Erzeugers als schwarzer Kasten) =================

    // Ränder: 20,3 × 10,1 mm bei 8 Punkten je mm = 162,4 × 80,8 → die Vorschau rundet auf 162 × 81
    [Fact]
    public void Raender_EPL2() => Edge(PrinterLanguage.Epl2, new Head(162, 81, 1, LegacyMedia.Gap, 24, 10, 4));

    // CPCL: PAGE-WIDTH nur in Vielfachen von 8 (6.20) – 162 aufgerundet auf 168, die Spalten 162 … 167 liegen jenseits des
    // Etiketts und bleiben weiß (die Vorschau wird dafür rechts weiß verbreitert). Der Balken an 0/0 erreicht Zeile 0 nur
    // über EG (6.1, 6.11).
    [Fact]
    public void Raender_CPCL() => Edge(PrinterLanguage.Cpcl, new Head(168, 81, 1, LegacyMedia.Gap, null, 1, 3));

    [Fact]
    public void Raender_TSPL() => Edge(PrinterLanguage.Tspl, new Head(162, 81, 1, LegacyMedia.Gap, 24, 10, 4));

    [Fact]
    public void Raender_DPL() => Edge(PrinterLanguage.Dpl, new Head(162, 81, 1, LegacyMedia.Gap, null, 20, NotSent));

    [Fact]
    public void Raender_SBPL() => Edge(PrinterLanguage.Sbpl, new Head(162, 81, 1, LegacyMedia.NotSent, null, 4, 4));

    private static void Edge(PrinterLanguage language, Head head)
    {
        var doc = C7aDocuments.Edge(language);
        Check(C7aDocuments.Write(doc, 1, 1), doc, 1, 1, 1, head);
    }

    // Material 20 × 10 mm: Endlos – EPL2 Q p2 = 0, TSPL GAP 0,0, DPL <STX>c mit 10 mm = 0,3937 Zoll → 0039 (1/100 Zoll);
    // Schwarzmarke 3 mm = 24 Punkte – EPL2 Q p2 = B24 mit Versatz p3 = 0, TSPL BLINE, DPL <STX>r, CPCL BAR-SENSE; CPCL
    // Endlos JOURNAL ohne FORM. SBPL sendet keine Sensorart
    // (bekannte Lücke aus 0.2, Spezifikation §7 C7b „SBPL“).

    [Fact]
    public void Endlos_EPL2() => Simple(PrinterLanguage.Epl2, MediaType.Continuous, new Head(160, 80, 1, LegacyMedia.Continuous, 0));

    // CPCL Endlos: BAR-SENSE ist „the recommended setting … for continuous media“ (9.3); JOURNAL druckt über Marken und
    // Lücken hinweg bis zur Länge der Sitzung (9.9). Beide sind laut Handbuch zulässig; ohne beides (oder mit GAP-SENSE)
    // gilt die gespeicherte Sensorart des Druckers, die vom vorherigen Auftrag stammen kann. FORM darf nicht kommen: Es
    // lässt den Drucker nach dem Etikett „synchronize to a mark or gap“ und bis zur Strecke aus SETFF suchen (9.6), im
    // JOURNAL-Betrieb ebenso („the only way to synchronize to a mark or gap is to use the FORM command“, 9.9) – Endlos hat
    // keine Marke, der Drucker schöbe nach jedem Etikett leer vor. Bei Lücke und Marke vergleichen die Tests FORM nicht
    // (dort zulässig, 9.6; im LABEL-Betrieb endet das Material ohnehin an der Marke, 9.9).
    [Fact]
    public void Endlos_CPCL() => Simple(PrinterLanguage.Cpcl, MediaType.Continuous,
        new Head(160, 80, 1, MediaOneOf: [LegacyMedia.BlackMark, LegacyMedia.Continuous], FeedToMark: false));

    [Fact]
    public void Endlos_TSPL() => Simple(PrinterLanguage.Tspl, MediaType.Continuous, new Head(160, 80, 1, LegacyMedia.Continuous, 0));

    [Fact]
    public void Endlos_DPL() => Simple(PrinterLanguage.Dpl, MediaType.Continuous, new Head(160, 80, 1, LegacyMedia.Continuous, ContinuousLength: 39));

    [Fact]
    public void Endlos_SBPL() => Simple(PrinterLanguage.Sbpl, MediaType.Continuous, new Head(160, 80, 1, LegacyMedia.NotSent));

    [Fact]
    public void Schwarzmarke_EPL2() => Simple(PrinterLanguage.Epl2, MediaType.BlackMark, new Head(160, 80, 1, LegacyMedia.BlackMark, 24));

    [Fact]
    public void Schwarzmarke_CPCL() => Simple(PrinterLanguage.Cpcl, MediaType.BlackMark, new Head(160, 80, 1, LegacyMedia.BlackMark));

    [Fact]
    public void Schwarzmarke_TSPL() => Simple(PrinterLanguage.Tspl, MediaType.BlackMark, new Head(160, 80, 1, LegacyMedia.BlackMark, 24));

    [Fact]
    public void Schwarzmarke_DPL() => Simple(PrinterLanguage.Dpl, MediaType.BlackMark, new Head(160, 80, 1, LegacyMedia.BlackMark));

    [Fact]
    public void Schwarzmarke_SBPL() => Simple(PrinterLanguage.Sbpl, MediaType.BlackMark, new Head(160, 80, 1, LegacyMedia.NotSent));

    private static void Simple(PrinterLanguage language, MediaType media, Head head)
    {
        var doc = C7aDocuments.Simple(language, s => s.Media = media);
        Check(C7aDocuments.Write(doc, 1, 1), doc, 1, 1, 1, head);
    }

    // Lage: 180° gedreht und um 1 × 0,5 mm verschoben – der Erzeuger dreht das Bild selbst, die Vorschau wird wie ZPL
    // ^LH/^POI gedreht (C7aDocuments.Preview)

    [Fact]
    public void Gedreht_EPL2() => Rotated(PrinterLanguage.Epl2);

    [Fact]
    public void Gedreht_CPCL() => Rotated(PrinterLanguage.Cpcl);

    [Fact]
    public void Gedreht_TSPL() => Rotated(PrinterLanguage.Tspl);

    [Fact]
    public void Gedreht_DPL() => Rotated(PrinterLanguage.Dpl);

    [Fact]
    public void Gedreht_SBPL() => Rotated(PrinterLanguage.Sbpl);

    private static void Rotated(PrinterLanguage language)
    {
        var doc = C7aDocuments.Simple(language, s =>
        {
            s.Rotate180 = true;
            s.OffsetXMm = 1;
            s.OffsetYMm = 0.5;
        });
        Check(C7aDocuments.Write(doc, 1, 1), doc, 1, 1, 1, new Head(160, 80, 1));
    }

    // Nur verschoben (1 × 0,5 mm, ohne Drehung): Das Bild bzw. die Elemente liegen um 8 × 4 Punkte versetzt; bei DPL muss
    // die beschnittene Grafik an ihrer Lage im Bild des ganzen Etiketts stehen (C7b: bis 0.2 ging sie an 0,0)
    [Theory]
    [InlineData(PrinterLanguage.Epl2)]
    [InlineData(PrinterLanguage.Cpcl)]
    [InlineData(PrinterLanguage.Tspl)]
    [InlineData(PrinterLanguage.Dpl)]
    [InlineData(PrinterLanguage.Sbpl)]
    public void Verschoben(PrinterLanguage language)
    {
        var doc = C7aDocuments.Simple(language, s =>
        {
            s.OffsetXMm = 1;
            s.OffsetYMm = 0.5;
        });
        Check(C7aDocuments.Write(doc, 1, 1), doc, 1, 1, 1, new Head(160, 80, 1));
    }

    // SBPL bei 600 dpi: 2 … 6 Zoll/s bei beiden Modellen (Bedienungsanleitungen, Seite [Speed]) – 14 Zoll/s wird CS6;
    // 20 × 10 mm bei 24 Punkten je mm = 480 × 240
    [Fact]
    public void Geschwindigkeit_SBPL_bei_600_dpi()
    {
        var doc = C7aDocuments.Simple(PrinterLanguage.Sbpl, s =>
        {
            s.Dpi = 600;
            s.SpeedIps = 14;
        });
        Check(C7aDocuments.Write(doc, 1, 1), doc, 1, 1, 1, new Head(480, 240, 1, null, null, 4, 6));
    }

    // Zähler: 2 Etiketten zu je 3 Kopien → zwei Formate mit Menge 3, jedes gleich seiner Vorschau

    [Fact]
    public void Zaehler_EPL2() => Counter(PrinterLanguage.Epl2);

    [Fact]
    public void Zaehler_CPCL() => Counter(PrinterLanguage.Cpcl);

    [Fact]
    public void Zaehler_TSPL() => Counter(PrinterLanguage.Tspl);

    [Fact]
    public void Zaehler_DPL() => Counter(PrinterLanguage.Dpl);

    [Fact]
    public void Zaehler_SBPL() => Counter(PrinterLanguage.Sbpl);

    private static void Counter(PrinterLanguage language)
    {
        var doc = C7aDocuments.Counter(language);
        Check(C7aDocuments.Write(doc, 2, 3), doc, 2, 3, 2, new Head(160, 80, 3));
    }

    // Grenzen der Kopfwerte: Schwärzung 0 bzw. 30 und 2 bzw. 14 Zoll/s. Aus dem Handbuch: nur CPCL Tabelle 9.4 (~SD 10 =
    // CONTRAST 0, nächster Wert zu 0; ~SD 30 = CONTRAST 2 oder 3, „values 2 and 3 are identical“ – beide gelten). Wahl von
    // Plakette, kein Handbuchwert (siehe oben): EPL2/TSPL 0 bzw. 15; DPL 0 bzw. 30; SBPL 1 + 4 · d/30 = 1 bzw. 5.
    // Geschwindigkeit: EPL2 S2, bei 14 Zoll/s die höchste Stufe der Tabelle S6 (GX420, S. 144); TSPL SPEED in Zoll/s;
    // SBPL CS in Zoll/s, beim CL4NX mit 203 dpi 2 … 10, beim CL4NX Plus 2 … 14 (frei: Bedienungsanleitungen beider
    // Modelle, Seite [Speed]) – festgehalten wird die Lesart CL4NX Plus (siehe <remarks>): 14 Zoll/s bleibt CS14; 1 Zoll/s
    // wird CS2, der kleinste Wert beider Modelle.
    // Schnitt (§4.7 Nr. 4) und Spenden vergleichen diese Tests nicht: Die Erzeuger der fünf Sprachen aus 0.2 lehnen
    // setup.printMode außer Abreißen und setup.cutter ab (als schwarzer Kasten beobachtet), es gibt also keinen
    // Schnittwert zu prüfen. Schnitt_und_Spenden_druckt_noch_keine_Sprache_aus_0_2 hält das fest: Druckt ein Erzeuger
    // später schneiden oder spenden, schlägt der Fall fehl, und der Kopfwert Schnitt kommt dazu.

    [Theory]
    [InlineData(PrinterLanguage.Epl2, 0, 2, 0, 2)]
    [InlineData(PrinterLanguage.Epl2, 30, 14, 15, 6)]
    [InlineData(PrinterLanguage.Tspl, 0, 2, 0, 2)]
    [InlineData(PrinterLanguage.Tspl, 30, 14, 15, 14)]
    [InlineData(PrinterLanguage.Sbpl, 0, 2, 1, 2)]
    [InlineData(PrinterLanguage.Sbpl, 30, 10, 5, 10)]
    [InlineData(PrinterLanguage.Sbpl, 30, 14, 5, 14)]
    [InlineData(PrinterLanguage.Sbpl, 0, 1, 1, 2)]
    public void Kopfwerte_an_den_Grenzen(PrinterLanguage language, int darkness, int speed, int expectedDarkness, int expectedSpeed)
    {
        var doc = C7aDocuments.Simple(language, s =>
        {
            s.Darkness = darkness;
            s.SpeedIps = speed;
        });
        Check(C7aDocuments.Write(doc, 1, 1), doc, 1, 1, 1, new Head(160, 80, 1, null, null, expectedDarkness, expectedSpeed));
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(30, 2, 3)]
    public void Kopfwerte_an_den_Grenzen_CPCL(int darkness, params int[] expectedContrast)
    {
        var doc = C7aDocuments.Simple(PrinterLanguage.Cpcl, s => s.Darkness = darkness);
        Check(C7aDocuments.Write(doc, 1, 1), doc, 1, 1, 1, new Head(160, 80, 1, DarknessOneOf: expectedContrast));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(30)]
    public void Kopfwerte_an_den_Grenzen_DPL(int darkness)
    {
        var doc = C7aDocuments.Simple(PrinterLanguage.Dpl, s => s.Darkness = darkness);
        Check(C7aDocuments.Write(doc, 1, 1), doc, 1, 1, 1, new Head(160, 80, 1, null, null, darkness));
    }

    [Fact]
    public void Ohne_Schwaerzung_und_Geschwindigkeit_wird_nichts_gesendet()
    {
        foreach (var language in new[] { PrinterLanguage.Epl2, PrinterLanguage.Tspl, PrinterLanguage.Sbpl })
            NoHeadValues(language);
    }

    // CPCL: weder CONTRAST (9.4) noch SPEED (9.23); DPL: kein H (S. 45), eine Geschwindigkeit sendet DPL nie
    [Fact]
    public void Ohne_Schwaerzung_und_Geschwindigkeit_wird_nichts_gesendet_CPCL() => NoHeadValues(PrinterLanguage.Cpcl);

    [Fact]
    public void Ohne_Schwaerzung_und_Geschwindigkeit_wird_nichts_gesendet_DPL() => NoHeadValues(PrinterLanguage.Dpl);

    // Halbe TSPL-Stufe (SPEED 2.5): Speed bleibt null, SpeedIps = 2.5 – die Meldung nennt 2.5, nie „nicht gesendet“
    [Theory]
    [InlineData(2, null, null, "Geschwindigkeit nicht gesendet statt 2")]
    [InlineData(2, null, "2.5", "Geschwindigkeit 2.5 statt 2")]
    [InlineData(NotSent, null, "2.5", "Geschwindigkeit 2.5 statt nicht gesendet")]
    [InlineData(NotSent, 3, "3", "Geschwindigkeit 3 statt nicht gesendet")]
    [InlineData(2, 3, "3", "Geschwindigkeit 3 statt 2")]
    [InlineData(2, 2, "2", null)]
    [InlineData(NotSent, null, null, null)]
    public void Geschwindigkeit_meldet_den_gesendeten_Wert(int expected, int? speed, string? ips, string? message)
    {
        decimal? half = ips is null ? null : decimal.Parse(ips, System.Globalization.CultureInfo.InvariantCulture);
        Assert.Equal(message, SpeedDifference(expected, speed, half));
    }

    [Fact]
    public void Schnitt_und_Spenden_druckt_noch_keine_Sprache_aus_0_2()
    {
        var modes = Enum.GetValues<PrintMode>().Where(m => m != PrintMode.TearOff).ToList();
        foreach (var language in C7aDocuments.Languages)
        {
            foreach (var mode in modes)
                Rejected(C7aDocuments.Simple(language, s => s.PrintMode = mode), "setup.printMode", $"{language} {mode}");
            Rejected(C7aDocuments.Simple(language, s => s.Cutter = new CutterSettings()), "setup.cutter", $"{language} Schneidwerk");
        }
    }

    private static void Rejected(LabelDocument document, string path, string what)
    {
        var error = Record.Exception(() => C7aDocuments.Write(document, 1, 1));
        Assert.True(error is not null && error.Message.Contains(path, StringComparison.Ordinal),
            $"{what}: erwartet Ablehnung mit „{path}“, erhalten: {error?.Message ?? "Ausgabe ohne Fehler"}");
    }

    private static void NoHeadValues(PrinterLanguage language)
    {
        var doc = C7aDocuments.Simple(language, s =>
        {
            s.Darkness = null;
            s.SpeedIps = null;
        });
        Check(C7aDocuments.Write(doc, 1, 1), doc, 1, 1, 1, new Head(160, 80, 1, null, null, NotSent, NotSent));
    }
}
