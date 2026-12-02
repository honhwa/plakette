// SPDX-License-Identifier: MIT
using Plakette.Core.Data;
using Plakette.Core.Model;

namespace Plakette.Tests.TestSupport;

/// <summary>
/// Die Fälle für Brother P-touch-Raster (Spezifikation 0.3 §7 C14 Abnahme 1), beschrieben nur mit dem Modell: 12- und
/// 24-mm-Band, schmales 6-mm-Band (Randnadeln), mehrere Etiketten (ohne und mit Zähler), Schneiden, Drehung, Verschiebung.
/// Golden Files <c>c14_brotherpt_&lt;Name&gt;</c>; die gemeinsamen Prüfungen aller Sprachen nehmen den ersten Fall als
/// Muster (<see cref="LanguageCases.For"/>). Jeder Aufruf liefert neue Dokumente.
/// </summary>
public static class C14Documents
{
    /// <summary>Die Fälle.</summary>
    public static IReadOnlyList<LanguageCase> All() =>
    [
        new("tape12", "12-mm-Band, 50 mm lang", Pt(50, 12), 1, 1),
        new("tape24", "24-mm-Band, 60 mm lang (Breitenversatz 21 Punkte, keine Randnadeln)", Pt(60, 24), 1, 1),
        new("tape6", "schmales 6-mm-Band, 30 mm lang (48 Randnadeln je Seite)", Pt(30, 6), 1, 1),
        new("several", "mehrere Etiketten (3, ohne Zähler) auf 12-mm-Band", Pt(30, 12), 3, 1),
        new("severalcounter", "mehrere Etiketten mit Zähler (3, ein Block je Etikett)", PtCounter(30, 12), 3, 1),
        new("cuteach", "Schnitt nach jedem Etikett (alle 1, 3 Etiketten)",
            With(Pt(30, 12), s => s.Cutter = new CutterSettings { Mode = CutMode.EveryN, Count = 1 }), 3, 1),
        new("cutendofjob", "Schnitt am Ende des Auftrags (2 Etiketten)",
            With(Pt(30, 12), s => s.Cutter = new CutterSettings { Mode = CutMode.EndOfJob }), 2, 1),
        new("chain", "Schnitt nach jedem Etikett ohne Schnitt nach dem letzten (Kettendruck, 2 Etiketten)",
            With(Pt(30, 12), s => s.Cutter = new CutterSettings { Mode = CutMode.EveryN, Count = 1, CutAfterLast = false }), 2, 1),
        new("rotate180", "180° gedreht, 18-mm-Band", With(Pt(40, 18), s => s.Rotate180 = true), 1, 1),
        new("offset", "Verschiebung 1 mm nach rechts und 0,2 mm nach unten, 12-mm-Band", With(Pt(40, 12), s =>
        {
            s.OffsetXMm = 1;
            s.OffsetYMm = 0.2;
        }), 1, 1),
    ];

    /// <summary>Der Fall mit diesem Namen.</summary>
    public static LanguageCase Get(string name) => All().Single(c => c.Name == name);

    /// <summary>Die Namen aller Fälle für <c>[MemberData]</c>.</summary>
    public static TheoryData<string> Names()
    {
        var data = new TheoryData<string>();
        foreach (var item in All()) data.Add(item.Name);
        return data;
    }

    /// <summary>
    /// Ein P-touch-Etikett (Länge <paramref name="length"/> = Etikettenbreite, Band <paramref name="tape"/> = Etikettenhöhe,
    /// Endlosmaterial, 203 dpi) mit Rahmen, Text und Linie: entlang des Bandes 3 mm vom Rand (Vorschub 2 mm), quer außerhalb
    /// des Breitenversatzes des Bandes (Raster Command Reference PT-E550W/P750W/P710BT 1.02, §2.3.2 (a), §2.3.3).
    /// </summary>
    public static LabelDocument Pt(double length, double tape, int dpi = 203)
    {
        double insetX = 3, insetY = tape switch { <= 6.5 => 1.0, <= 12.5 => 1.5, <= 18.5 => 1.6, _ => 3.5 };
        double inner = tape - 2 * insetY;
        var doc = new LabelDocument { Setup = { Dpi = dpi, WidthMm = length, HeightMm = tape, Media = MediaType.Continuous } };
        doc.Setup.Printer = new PrinterBinding { Language = PrinterLanguage.BrotherPt };
        doc.Items.AddRange(
        [
            new RectangleItem { Id = "r1", X = insetX, Y = insetY, WidthMm = length - 2 * insetX, HeightMm = inner, ThicknessMm = 0.3 },
            new TextItem { Id = "t1", X = insetX + 1, Y = insetY + 0.6, Content = "PT", FontHeightMm = Math.Min(4, inner - 1.6) },
            new LineItem { Id = "l1", X = insetX + 1, Y = tape - insetY - 0.9, LengthMm = length - 2 * insetX - 2, ThicknessMm = 0.3 },
        ]);
        return doc;
    }

    /// <summary>Wie <see cref="Pt"/>, der Text mit Zähler <c>{N}</c> ab 1 (ein Block je Etikett).</summary>
    public static LabelDocument PtCounter(double length, double tape)
    {
        var doc = Pt(length, tape);
        doc.Variables.Add(new CounterVariable { Name = "N", Start = 1 });
        doc.Items.OfType<TextItem>().Single().Content = "PT {N}";
        return doc;
    }

    private static LabelDocument With(LabelDocument document, Action<LabelSetup> change)
    {
        change(document.Setup);
        return document;
    }
}
