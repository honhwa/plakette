// SPDX-License-Identifier: MIT
using Plakette.Core.Data;
using Plakette.Core.Model;
using Plakette.Core.Printing;
using Plakette.Core.Printing.Languages;
using Plakette.Tests.TestSupport;

namespace Plakette.Tests.Printing.Languages;

/// <summary>
/// Spezifikation 0.3 §7 C1 Abnahme 1: Die Erzeuger aus 0.2 bleiben mit Auftragsrahmen und Punktraster byte-gleich – auch bei
/// 300 und 600 dpi (DPL schreibt dort weiter fest 7992 Punkte je Meter in den BMP-Kopf, §4.6). Die Golden Files
/// <c>c1_&lt;sprache&gt;_&lt;dpi&gt;</c> wurden mit dem unveränderten Stand von Plakette 0.2 erzeugt (nur öffentliche
/// Schnittstellen, die es dort schon gab).
/// </summary>
public sealed class ResolutionGoldenTests
{
    public static TheoryData<PrinterLanguage, int> Cases()
    {
        var data = new TheoryData<PrinterLanguage, int>();
        foreach (var language in new[] { PrinterLanguage.Epl2, PrinterLanguage.Cpcl, PrinterLanguage.Tspl, PrinterLanguage.Dpl, PrinterLanguage.Sbpl })
            foreach (int dpi in new[] { 300, 600 })
                data.Add(language, dpi);
        return data;
    }

    // Rasterbild mit Text: bitgenau nur unter Windows (TextRaster, docs/development.md „Golden files“)
    [TextRasterGoldenTheory]
    [MemberData(nameof(Cases))]
    public void Ausgabe_wie_in_Plakette_0_2(PrinterLanguage language, int dpi)
    {
        var doc = Sample(language, dpi, 20, 10);
        var bytes = PrinterLanguages.WriteJob(new PrintJob(doc, 1, 2, new Dictionary<string, string>(), new Dictionary<string, long>()), new FixedClock(), language);
        LanguageGolden.AssertMatches("c1_" + language.ToString().ToLowerInvariant() + "_" + dpi.ToString(System.Globalization.CultureInfo.InvariantCulture), bytes);
    }

    /// <summary>Wie <c>PrinterLanguageTests.Sample</c>: Rahmen, Linie, Balken, Text und Barcode.</summary>
    private static LabelDocument Sample(PrinterLanguage language, int dpi, double width, double height)
    {
        var doc = new LabelDocument { Setup = { Dpi = dpi, WidthMm = width, HeightMm = height, Darkness = 20, SpeedIps = 4 } };
        doc.Setup.Printer = new PrinterBinding { Language = language };
        doc.Items.AddRange(
        [
            new RectangleItem { Id = "r1", X = 1, Y = 1, WidthMm = width - 2, HeightMm = height - 2, ThicknessMm = 0.5 },
            new LineItem { Id = "l1", X = 3, Y = 6, LengthMm = 12, ThicknessMm = 0.5 },
            new RectangleItem { Id = "f1", X = 15, Y = 2, WidthMm = 3, HeightMm = 3, OutlineStyle = LineStyle.None, FillStyle = FillStyle.Solid },
            new TextItem { Id = "t1", X = 2, Y = 2, Content = "AB", FontHeightMm = 2.5 },
        ]);
        return doc;
    }

    private sealed class FixedClock : IClock
    {
        public DateTimeOffset Now => new(2026, 11, 28, 12, 0, 0, TimeSpan.FromHours(1));
    }
}
