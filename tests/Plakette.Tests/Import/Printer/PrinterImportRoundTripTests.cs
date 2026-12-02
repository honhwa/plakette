// SPDX-License-Identifier: MIT
using System.Globalization;
using Plakette.Core.Extensibility;
using Plakette.Core.Model;
using Plakette.Core.Printing;
using Plakette.Core.Printing.Languages;
using Plakette.Tests.Printing.Languages;
using Plakette.Tests.TestSupport;
using Xunit.Abstractions;
using static Plakette.Tests.Import.Printer.PrinterImportSupport;
using static Plakette.Tests.Import.ZplImportSupport;

namespace Plakette.Tests.Import.Printer;

/// <summary>
/// Spezifikation §7 C18 (Round-Trip): Etikett → Erzeuger der Sprache → Importer ergibt dasselbe 1-Bit-Raster, dieselbe
/// Größe und Einrichtung; dazu die Golden Files von EPL2, CPCL und TSPL als Eingabe (ohne „nicht übernommen“).
/// </summary>
public sealed class PrinterImportRoundTripTests(ITestOutputHelper output)
{
    public static TheoryData<PrinterLanguage, int, MediaType> Cases()
    {
        var data = new TheoryData<PrinterLanguage, int, MediaType>();
        foreach (var language in new[] { PrinterLanguage.Epl2, PrinterLanguage.Cpcl, PrinterLanguage.Tspl })
        {
            foreach (int dpi in new[] { 203, 300, 600 }) data.Add(language, dpi, MediaType.Gap);
            data.Add(language, 203, MediaType.Continuous);
            data.Add(language, 203, MediaType.BlackMark);
        }
        return data;
    }

    private static byte[] Bytes(LabelDocument doc, int copies) =>
        PrinterLanguages.WriteJob(new PrintJob(doc, 1, copies, new Dictionary<string, string>(), new Dictionary<string, long>()), new C2Documents.FixedClock(),
            doc.Setup.Printer!.Language);

    [Theory]
    [MemberData(nameof(Cases))]
    public void Erzeuger_dann_Import_ergibt_dasselbe_Raster(PrinterLanguage language, int dpi, MediaType media)
    {
        var doc = PrinterLanguageTests.Sample(language);
        doc.Setup.Dpi = dpi;
        doc.Setup.Media = media;
        var bytes = Bytes(doc, copies: 3);
        var result = ImportAs(language, bytes, dpi);
        foreach (var entry in result.Report.Entries) output.WriteLine(ImportReport.Describe(entry, For(language), CultureInfo.InvariantCulture));
        Assert.Empty(Entries(result.Report, ImportOutcome.Missing));
        var imported = result.Document;
        Assert.Single(imported.Labels);
        Assert.Empty(Errors(imported));
        var setup = imported.Setup;
        Assert.Equal(language, setup.Printer!.Language);
        Assert.Equal(dpi, setup.Dpi);
        Assert.Equal(media, setup.Media);
        Assert.Equal(doc.Setup.Darkness, setup.Darkness);
        Assert.Equal(doc.Setup.SpeedIps, setup.SpeedIps);
        Assert.Equal(Units.ToDots(doc.Setup.WidthMm, dpi), Units.ToDots(setup.WidthMm, dpi));
        Assert.Equal(Units.ToDots(doc.Setup.HeightMm, dpi), Units.ToDots(setup.HeightMm, dpi));
        Assert.NotNull(imported.PrimaryLabel.Extra);
        Assert.Contains(result.Report.Entries, e => e.Code == "quantity" && e.Arguments[0] == "3");
        // Balken als Linien bzw. gefüllte Rechtecke, Text und Barcode als Bilder
        Assert.Contains(imported.Items, i => i is LineItem or RectangleItem);
        Assert.Contains(imported.Items, i => i is ImageItem);
        int difference = Difference(Raster(doc), Raster(imported));
        Assert.True(difference == 0, $"{language} {dpi} dpi {media}: {difference} Punkte verschieden");
        Assert.All(result.Report.Entries, e => Assert.Contains(e.Code, KnownCodes(For(language))));
    }

    public static TheoryData<string, PrinterLanguage, int> GoldenFiles() => new()
    {
        { "b17_epl2", PrinterLanguage.Epl2, 203 },
        { "c1_epl2_300", PrinterLanguage.Epl2, 300 },
        { "c1_epl2_600", PrinterLanguage.Epl2, 600 },
        { "c7b_epl2_blackmark", PrinterLanguage.Epl2, 203 },
        { "b17_cpcl", PrinterLanguage.Cpcl, 203 },
        { "c1_cpcl_300", PrinterLanguage.Cpcl, 300 },
        { "c1_cpcl_600", PrinterLanguage.Cpcl, 600 },
        { "c7b_cpcl_edge", PrinterLanguage.Cpcl, 203 },
        { "c7b_cpcl_edge_continuous", PrinterLanguage.Cpcl, 203 },
        { "b17_tspl", PrinterLanguage.Tspl, 203 },
        { "c1_tspl_300", PrinterLanguage.Tspl, 300 },
        { "c1_tspl_600", PrinterLanguage.Tspl, 600 },
        { "c7b_tspl_edge", PrinterLanguage.Tspl, 203 },
        { "c7b_tspl_edge_300", PrinterLanguage.Tspl, 300 },
    };

    [Theory]
    [MemberData(nameof(GoldenFiles))]
    public void Golden_Files_lassen_sich_importieren(string name, PrinterLanguage language, int dpi)
    {
        var bytes = Golden(name);
        var importer = For(language);
        Assert.True(importer.CanImport("x.prn", bytes.AsSpan(0, Math.Min(bytes.Length, LabelImport.HeaderBytes))), name);
        var result = ImportAs(language, bytes, dpi);
        Assert.Empty(Entries(result.Report, ImportOutcome.Missing));
        Assert.NotEmpty(result.Document.Labels);
        foreach (var label in result.Document.Labels)
        {
            var one = new LabelDocument { Labels = [label], Assets = result.Document.Assets };
            Assert.Empty(Errors(one));
            Assert.True(Black(Raster(one)) > 0, name);
            Assert.Equal(language, label.Setup.Printer!.Language);
        }
        Assert.All(result.Report.Entries, e => Assert.Contains(e.Code, KnownCodes(importer)));
    }

    [Fact]
    public void Kein_anderer_Importer_erkennt_die_Golden_Files()
    {
        foreach (var (name, language, _) in GoldenFiles().Select(row => ((string)row[0], (PrinterLanguage)row[1], (int)row[2])))
        {
            var bytes = Golden(name);
            var header = bytes.AsSpan(0, Math.Min(bytes.Length, LabelImport.HeaderBytes));
            foreach (var other in new[] { PrinterLanguage.Epl2, PrinterLanguage.Cpcl, PrinterLanguage.Tspl }.Where(l => l != language))
                Assert.False(For(other).CanImport("x.prn", header), name + " → " + other);
            Assert.False(new Core.Import.Zpl.ZplImporter().CanImport("x.prn", header), name + " → ZPL");
        }
    }
}
