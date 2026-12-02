// SPDX-License-Identifier: MIT
using Plakette.Core.Data;
using Plakette.Core.Model;

namespace Plakette.Tests.TestSupport;

/// <summary>Ein gemeinsamer Fall der Druckersprachen: Quelldokument, Menge und Kopien (Spezifikation 0.3 §4.7 Nr. 8).</summary>
/// <param name="Name">Kurzname, zugleich Teil des Namens der Golden Files (<c>c2_jscript_&lt;Name&gt;</c>, <c>c4_brotherql_&lt;Name&gt;</c>).</param>
/// <param name="Description">Was der Fall abdeckt (Pflichtfall aus der Spezifikation).</param>
/// <param name="Document">Das Etikett; die Sprache ist gebunden (<see cref="LabelSetup.Printer"/>).</param>
/// <param name="Quantity">Menge (verschiedene Etiketten).</param>
/// <param name="Copies">Kopien je Etikett.</param>
public sealed record LanguageCase(string Name, string Description, LabelDocument Document, int Quantity, int Copies)
{
    /// <summary>Der Fall als Druckauftrag (ohne Eingaben).</summary>
    public Plakette.Core.Printing.PrintJob Job() =>
        new(Document, Quantity, Copies, new Dictionary<string, string>(), new Dictionary<string, long>());

    /// <inheritdoc/>
    public override string ToString() => Name;
}

/// <summary>
/// Die gemeinsamen Fälle der neuen Druckersprachen (Spezifikation 0.3 §4.7 Nr. 8): je Pflichtfall aus §7 C2 Abnahme 2 (cab
/// JScript) und §7 C4 Abnahme 1 (Brother QL raster) ein Quelldokument mit Menge und Kopien. Beschrieben nur mit dem Modell,
/// ohne Wissen über die Erzeuger: C2 und C4 erzeugen ihre Golden Files daraus, C3 prüft die Ausgabe daraus mit seinen
/// unabhängigen Lesern. Jeder Aufruf liefert neue Dokumente (Tests dürfen sie ändern).
/// </summary>
public static class LanguageCases
{
    /// <summary>Die Fälle für cab JScript (§7 C2 Abnahme 2).</summary>
    public static IReadOnlyList<LanguageCase> Jscript() =>
    [
        new("sample", "Muster-Etikett (Rahmen, Linie, Balken, Text, Barcode) wie PrinterLanguageTests, 203 dpi, 2 Kopien",
            Sample(PrinterLanguage.Jscript, 203, 40, 20), 1, 2),
        new("continuous", "Endlosmaterial", With(Sample(PrinterLanguage.Jscript, 300, 40, 20), s => s.Media = MediaType.Continuous), 1, 1),
        new("blackmark", "Schwarzmarke", With(Sample(PrinterLanguage.Jscript, 300, 40, 20), s => s.Media = MediaType.BlackMark), 1, 1),
        new("dpi300", "300 dpi", Sample(PrinterLanguage.Jscript, 300, 40, 20), 1, 1),
        new("dpi600", "600 dpi", Sample(PrinterLanguage.Jscript, 600, 30, 15), 1, 1),
        new("rotate180", "180° gedreht mit Verschiebung", With(Sample(PrinterLanguage.Jscript, 300, 40, 20), s =>
        {
            s.Rotate180 = true;
            s.OffsetXMm = 1.5;
            s.OffsetYMm = 0.5;
        }), 1, 1),
        new("manycopies", "Kopien über 9 999 in einem Auftrag (11 × 999 = 10 989, mehrere Blöcke), Schnitt am Ende",
            With(Sample(PrinterLanguage.Jscript, 203, 30, 15), s => s.Cutter = new CutterSettings { Mode = CutMode.EndOfJob }), 11, 999),
        new("cuteveryn", "Schneiden alle 2 Etiketten, ein Block (6 Etiketten)",
            With(Sample(PrinterLanguage.Jscript, 203, 30, 15), s => s.Cutter = new CutterSettings { Mode = CutMode.EveryN, Count = 2 }), 3, 2),
        new("cuteverynrest", "Schneiden alle 4 Etiketten mit Rest (5 Etiketten) und Schnitt nach dem letzten",
            With(Sample(PrinterLanguage.Jscript, 203, 30, 15), s => s.Cutter = new CutterSettings { Mode = CutMode.EveryN, Count = 4, CutAfterLast = true }), 5, 1),
        new("cutendcounter", "Schnitt am Ende des Auftrags mit Zähler (ein Block je Etikett, 3 Blöcke)",
            With(Counter(PrinterLanguage.Jscript, 203), s => s.Cutter = new CutterSettings { Mode = CutMode.EndOfJob }), 3, 1),
        new("peeloff", "Spenden (Druckmodus Abziehen)", With(Sample(PrinterLanguage.Jscript, 300, 40, 20), s => s.PrintMode = PrintMode.PeelOff), 1, 1),
        new("escbytes", "Bild mit 1Bh-Bytes: 283 Punkte breit bei 300 dpi (dpi/25,4) – die Breite 0x011B steht im BMP-Kopf",
            Sample(PrinterLanguage.Jscript, 300, 283 * 25.4 / 300, 12), 1, 1),
        new("speed", "nur Geschwindigkeit (4 Zoll/s)", With(Sample(PrinterLanguage.Jscript, 300, 40, 20), s => s.Darkness = null), 1, 1),
        new("speeddarkness", "Geschwindigkeit 3 Zoll/s und Schwärzung 21", With(Sample(PrinterLanguage.Jscript, 300, 40, 20), s =>
        {
            s.SpeedIps = 3;
            s.Darkness = 21;
        }), 1, 1),
        new("graphicmode", "ganzes Etikett als Grafik auf Wunsch", With(Sample(PrinterLanguage.Jscript, 300, 40, 20), s => s.Printer!.WholeLabelAsGraphic = true), 1, 1),
    ];

    /// <summary>Die Fälle für Brother QL raster (§7 C4 Abnahme 1); alle 300 dpi, Inhalt mit Abstand zum Rand.</summary>
    public static IReadOnlyList<LanguageCase> BrotherQl() =>
    [
        new("continuous62", "62 mm Endlosband, 40 mm lang", Ql(62, 40, MediaType.Continuous), 1, 1),
        new("diecut29x90", "gestanztes Etikett 29 × 90 mm", Ql(29, 90, MediaType.Gap), 1, 1),
        new("narrow12", "schmales Medium mit großem linken Rand: 12 mm Endlosband, 30 mm lang", Ql(12, 30, MediaType.Continuous), 1, 1),
        new("several", "mehrere Etiketten (3, ohne Zähler)", Ql(62, 29, MediaType.Continuous), 3, 1),
        new("severalcounter", "mehrere Etiketten mit Zähler (3, ein Block je Etikett)", QlCounter(62, 29, MediaType.Continuous), 3, 1),
        new("cuteveryn", "Schneiden alle 2 Etiketten (4 Etiketten)",
            With(Ql(62, 29, MediaType.Continuous), s => s.Cutter = new CutterSettings { Mode = CutMode.EveryN, Count = 2 }), 4, 1),
        new("cutendofjob", "Schnitt am Ende des Auftrags (2 Etiketten)",
            With(Ql(62, 29, MediaType.Continuous), s => s.Cutter = new CutterSettings { Mode = CutMode.EndOfJob }), 2, 1),
        new("rotate180", "180° gedreht", With(Ql(29, 90, MediaType.Gap), s => s.Rotate180 = true), 1, 1),
    ];

    /// <summary>Alle Fälle einer Sprache nach ihrem Kürzel („jscript“, „brotherQl“).</summary>
    public static IReadOnlyList<LanguageCase> For(string language) => language.ToLowerInvariant() switch
    {
        "jscript" => Jscript(),
        "brotherql" => BrotherQl(),
        // Nachtrag 0.3 (§7 C14): Brother P-touch-Raster, Fälle in C14Documents
        "brotherpt" => C14Documents.All(),
        _ => throw new ArgumentOutOfRangeException(nameof(language), language, null),
    };

    /// <summary>Die Namen der Fälle einer Sprache für <c>[MemberData]</c>.</summary>
    public static TheoryData<string> Names(string language)
    {
        var data = new TheoryData<string>();
        foreach (var item in For(language)) data.Add(item.Name);
        return data;
    }

    /// <summary>Der Fall mit diesem Namen.</summary>
    public static LanguageCase Get(string language, string name) => For(language).Single(c => c.Name == name);

    /// <summary>
    /// Das Muster-Etikett von <c>PrinterLanguageTests.Sample</c> (Rahmen, Linie, Balken, Text, Barcode), Schwärzung 20,
    /// Geschwindigkeit 4 Zoll/s, Lücke.
    /// </summary>
    private static LabelDocument Sample(PrinterLanguage language, int dpi, double width, double height)
    {
        var doc = new LabelDocument { Setup = { Dpi = dpi, WidthMm = width, HeightMm = height, Darkness = 20, SpeedIps = 4 } };
        doc.Setup.Printer = new PrinterBinding { Language = language };
        doc.Items.AddRange(
        [
            new RectangleItem { Id = "r1", X = 1, Y = 1, WidthMm = width - 2, HeightMm = height - 2, ThicknessMm = 0.5 },
            new LineItem { Id = "l1", X = 3, Y = 9, LengthMm = Math.Min(20, width - 6), ThicknessMm = 0.5 },
            new RectangleItem { Id = "f1", X = Math.Min(30, width - 6), Y = 3, WidthMm = 4, HeightMm = 4, OutlineStyle = LineStyle.None, FillStyle = FillStyle.Solid },
            new TextItem { Id = "t1", X = 3, Y = 3, Content = "AB12", FontHeightMm = 3 },
            new BarcodeItem { Id = "b1", X = 3, Y = Math.Min(11, height - 7), Symbology = Symbology.Code128, Content = "42", HeightMm = 4, HumanReadable = HumanReadablePosition.None },
        ]);
        return doc;
    }

    /// <summary>Ein Etikett mit Zähler <c>{N}</c> ab 1 (ein Block je Etikett).</summary>
    private static LabelDocument Counter(PrinterLanguage language, int dpi, double width = 30, double height = 15, MediaType media = MediaType.Gap)
    {
        var doc = new LabelDocument { Setup = { Dpi = dpi, WidthMm = width, HeightMm = height, Media = media } };
        doc.Setup.Printer = new PrinterBinding { Language = language };
        doc.Variables.Add(new CounterVariable { Name = "N", Start = 1 });
        doc.Items.Add(new TextItem { Id = "t1", X = 3, Y = 3, Content = "Nr. {N}", FontHeightMm = 4 });
        doc.Items.Add(new RectangleItem { Id = "r1", X = 2, Y = 2, WidthMm = width - 4, HeightMm = height - 4, ThicknessMm = 0.5 });
        return doc;
    }

    /// <summary>
    /// Ein Brother-QL-Etikett (300 dpi, ohne Schwärzung und Geschwindigkeit) mit Rahmen und Text, 4 mm Abstand zum Rand –
    /// außerhalb des nicht druckbaren Rands der Medien (Breitenversatz 1,5 mm, Längenversatz bzw. Vorschub 3 mm, Raster
    /// Command Reference QL-800/810W/820NWB 1.01 §2.3.2/§2.3.3); die Schrift passt auch auf das 12-mm-Band.
    /// </summary>
    private static LabelDocument Ql(double width, double height, MediaType media)
    {
        var doc = new LabelDocument { Setup = { Dpi = 300, WidthMm = width, HeightMm = height, Media = media } };
        doc.Setup.Printer = new PrinterBinding { Language = PrinterLanguage.BrotherQl };
        doc.Items.AddRange(
        [
            new RectangleItem { Id = "r1", X = 4, Y = 4, WidthMm = width - 8, HeightMm = height - 8, ThicknessMm = 0.5 },
            new TextItem { Id = "t1", X = 5, Y = 5, Content = "QL", FontHeightMm = Math.Min(5, Math.Min(width, height) / 4) },
            new LineItem { Id = "l1", X = 5, Y = height - 6, LengthMm = width - 10, ThicknessMm = 0.3 },
        ]);
        return doc;
    }

    /// <summary>Wie <see cref="Ql"/>, der Text mit Zähler <c>{N}</c> ab 1 (ein Block je Etikett).</summary>
    private static LabelDocument QlCounter(double width, double height, MediaType media)
    {
        var doc = Ql(width, height, media);
        doc.Variables.Add(new CounterVariable { Name = "N", Start = 1 });
        doc.Items.OfType<TextItem>().Single().Content = "QL {N}";
        return doc;
    }

    private static LabelDocument With(LabelDocument document, Action<LabelSetup> change)
    {
        change(document.Setup);
        return document;
    }

    /// <summary>Daten ohne Werte (für Tests, die einzelne Etiketten zeichnen).</summary>
    public static ResolvedLabel NoValues => ResolvedLabel.Empty;
}
