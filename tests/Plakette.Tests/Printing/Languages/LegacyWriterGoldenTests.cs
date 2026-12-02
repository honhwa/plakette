// SPDX-License-Identifier: MIT
using Plakette.Tests.TestSupport;

namespace Plakette.Tests.Printing.Languages;

/// <summary>
/// Golden Files der Korrekturen von C7b (Spezifikation 0.3 §7 C7b, §8.4): die geänderten Ausgaben der Erzeuger aus 0.2, die
/// kein Golden File aus 0.2 festhält (EPL2 Schwarzmarke, CPCL Ränder und Endlos, TSPL <c>SIZE</c> bei 203 und 300 dpi,
/// DPL verschoben und gedreht, SBPL <c>&lt;CS&gt;</c> an den Grenzen). Die Punkte prüfen die Querprüfungen
/// (<c>Independent/LegacyCrossCheckTests</c>); hier werden die Bytes festgehalten.
/// </summary>
public sealed class LegacyWriterGoldenTests
{
    /// <summary>Die Fälle aus <see cref="C7bDocuments.Names"/>.</summary>
    public static TheoryData<string> Cases()
    {
        var data = new TheoryData<string>();
        foreach (var name in C7bDocuments.Names) data.Add(name);
        return data;
    }

    // Rasterbild mit Text: bitgenau nur unter Windows (TextRaster, docs/development.md „Golden files“)
    [TextRasterGoldenTheory]
    [MemberData(nameof(Cases))]
    public void Ausgabe_gleich_Golden_File(string name) =>
        LanguageGolden.AssertMatches("c7b_" + name, C7aDocuments.Write(C7bDocuments.Get(name), 1, 1));
}
