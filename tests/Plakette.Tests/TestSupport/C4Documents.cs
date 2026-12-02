// SPDX-License-Identifier: MIT
using Plakette.Core.Model;

namespace Plakette.Tests.TestSupport;

/// <summary>
/// Weitere Fälle für Brother QL-Raster (Spezifikation 0.3 §4.7 Nr. 8, §7 C4) zusätzlich zu <see cref="LanguageCases.BrotherQl"/>:
/// Medien mit besonderen Rändern, runde Etiketten, die echte Größe laut Tabelle, Kopien ohne Zähler und Schneiden ohne
/// Schnitt nach dem letzten Etikett. Golden Files <c>c4_brotherql_&lt;Name&gt;</c>.
/// </summary>
public static class C4Documents
{
    /// <summary>Die Fälle; jeder Aufruf liefert neue Dokumente.</summary>
    public static IReadOnlyList<LanguageCase> All() =>
    [
        new("continuous54", "54 mm Endlosband: Breitenversatz 23 Punkte, keine rechten Randnadeln", Ql(54, 20, MediaType.Continuous), 1, 1),
        new("continuous29min", "29 mm Endlosband in der kürzesten Länge (12,7 mm)", Ql(29, 12.7, MediaType.Continuous, 3.5), 1, 1),
        new("diecut62x100", "gestanztes Etikett 62 × 100 mm (echte Länge 99,8 mm)", Ql(62, 100, MediaType.Gap), 1, 1),
        new("diecut62x60real", "gestanztes Etikett 62 × 60 mit der echten Länge 60,6 mm laut Tabelle", Ql(62, 60.6, MediaType.Gap), 1, 1),
        new("diecut17x54", "gestanztes Etikett 17 × 54 mm: 555 linke Randnadeln, keine rechten", Ql(17, 54, MediaType.Gap, 3.5), 1, 1),
        new("round24", "rundes Etikett 24 mm (Druckbereich 20 × 20 mm)", Ql(24, 24, MediaType.Gap, 4.5), 1, 1),
        new("copies", "ein Etikett, 3 Kopien ohne Zähler (3 Seiten), 29 × 13 mm Endlosband", Ql(29, 13, MediaType.Continuous, 3.5), 1, 3),
        new("cuteverynnolast", "Schneiden alle 3 Etiketten ohne Schnitt nach dem letzten (5 Etiketten)",
            With(Ql(29, 13, MediaType.Continuous, 3.5), s => s.Cutter = new CutterSettings { Mode = CutMode.EveryN, Count = 3, CutAfterLast = false }), 5, 1),
        new("cutevery255", "Schneiden alle 255 Etiketten (Höchstwert von ESC i A)",
            With(Ql(29, 13, MediaType.Continuous, 3.5), s => s.Cutter = new CutterSettings { Mode = CutMode.EveryN, Count = 255 }), 1, 1),
        new("offset", "Verschiebung 1 mm nach rechts und 0,5 mm nach unten", With(Ql(62, 29, MediaType.Gap), s =>
        {
            s.OffsetXMm = 1;
            s.OffsetYMm = 0.5;
        }), 1, 1),
    ];

    /// <summary>Der Fall mit diesem Namen.</summary>
    public static LanguageCase Get(string name) => All().Single(c => c.Name == name);

    /// <summary>
    /// Fälle mit langen Medien (viele Rasterzeilen, je Zeile 93 Bytes) ohne Golden File: Sie prüft der Vergleich mit der
    /// Vorschau Punkt für Punkt, ein Golden File wäre mehrere Hundert KB groß.
    /// </summary>
    private static readonly HashSet<string> s_withoutGolden = ["diecut62x100", "diecut62x60real", "diecut17x54"];

    /// <summary>Die Namen aller Fälle für <c>[MemberData]</c>.</summary>
    public static TheoryData<string> Names()
    {
        var data = new TheoryData<string>();
        foreach (var item in All()) data.Add(item.Name);
        return data;
    }

    /// <summary>Die Namen der Fälle mit Golden File für <c>[MemberData]</c>.</summary>
    public static TheoryData<string> GoldenNames()
    {
        var data = new TheoryData<string>();
        foreach (var item in All().Where(c => !s_withoutGolden.Contains(c.Name))) data.Add(item.Name);
        return data;
    }

    /// <summary>
    /// Ein Brother-QL-Etikett (300 dpi) mit Rahmen, Text und Linie im Abstand <paramref name="inset"/> zum Rand (Standard 4 mm,
    /// außerhalb des nicht druckbaren Rands).
    /// </summary>
    public static LabelDocument Ql(double width, double height, MediaType media, double inset = 4)
    {
        var doc = new LabelDocument { Setup = { Dpi = 300, WidthMm = width, HeightMm = height, Media = media } };
        doc.Setup.Printer = new PrinterBinding { Language = PrinterLanguage.BrotherQl };
        doc.Items.AddRange(
        [
            new RectangleItem { Id = "r1", X = inset, Y = inset, WidthMm = width - 2 * inset, HeightMm = height - 2 * inset, ThicknessMm = 0.5 },
            new TextItem { Id = "t1", X = inset + 1, Y = inset + 1, Content = "QL", FontHeightMm = Math.Min(5, (Math.Min(width, height) - 2 * inset) / 3) },
            new LineItem { Id = "l1", X = inset + 1, Y = height - inset - 1.5, LengthMm = width - 2 * inset - 2, ThicknessMm = 0.3 },
        ]);
        return doc;
    }

    private static LabelDocument With(LabelDocument document, Action<LabelSetup> change)
    {
        change(document.Setup);
        return document;
    }
}
