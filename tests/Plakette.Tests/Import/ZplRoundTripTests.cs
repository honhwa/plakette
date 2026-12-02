// SPDX-License-Identifier: MIT
using System.Globalization;
using Plakette.Core.Extensibility;
using Plakette.Core.Import.Zpl;
using Plakette.Core.Model;
using Xunit.Abstractions;
using static Plakette.Tests.Import.ZplImportSupport;

namespace Plakette.Tests.Import;

/// <summary>
/// Abnahme von B12 (Kapitel 13 §4): ZPL → Plakette → ZPL ergibt dasselbe 1-Bit-Raster des eigenen Renderers – für jede
/// selbst geschriebene Datei in <c>Import/Zpl</c> und jedes ihrer Etiketten.
/// </summary>
public sealed class ZplRoundTripTests(ITestOutputHelper output)
{
    /// <summary>Die Dateien der Sammlung.</summary>
    public static TheoryData<string> Files()
    {
        var data = new TheoryData<string>();
        foreach (var file in Directory.EnumerateFiles(Path.Combine(AppContext.BaseDirectory, "Import", "Zpl"), "*.zpl").Order(StringComparer.Ordinal))
            data.Add(Path.GetFileName(file));
        return data;
    }

    /// <summary>
    /// ^LT, ^LS und ^MM übernimmt der Import in die Einrichtung; drucken kann Plakette sie erst mit B10 (bis dahin „noch
    /// nicht gedruckt“). Für den Vergleich des Rasters spielen sie keine Rolle.
    /// </summary>
    private static void WithoutB10Settings(LabelDocument document)
    {
        document.Setup.TopShiftMm = null;
        document.Setup.LeftShiftMm = null;
        document.Setup.PrintMode = null;
    }

    [Theory]
    [MemberData(nameof(Files))]
    public void Rundreise_ergibt_dasselbe_Raster(string file)
    {
        var bytes = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Import", "Zpl", file));
        var first = ImportZpl(bytes);
        foreach (var entry in first.Report.Entries)
            output.WriteLine(ImportReport.Describe(entry, new ZplImporter(), CultureInfo.InvariantCulture));
        Assert.NotEmpty(first.Document.Labels);
        for (int index = 0; index < first.Document.Labels.Count; index++)
        {
            // Jedes Etikett der Datei für sich (der Druck nimmt das erste)
            var one = ImportZpl(bytes, label: (index + 1).ToString(CultureInfo.InvariantCulture)).Document;
            WithoutB10Settings(one);
            Assert.Empty(Errors(one));
            var raster = Raster(one);
            Assert.True(Black(raster) > 0, file + " Etikett " + (index + 1));
            string zpl = ToZpl(one);
            output.WriteLine(zpl.Length > 4000 ? zpl[..4000] : zpl);
            var again = ImportZpl(zpl).Document;
            WithoutB10Settings(again);
            Assert.Empty(Errors(again));
            Assert.Equal(one.Setup.WidthMm, again.Setup.WidthMm, 6);
            Assert.Equal(one.Setup.HeightMm, again.Setup.HeightMm, 6);
            int difference = Difference(raster, Raster(again));
            Assert.True(difference == 0, $"{file} Etikett {index + 1}: {difference} Punkte verschieden");
        }
    }
}
