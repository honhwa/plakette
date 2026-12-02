// SPDX-License-Identifier: MIT
using System.Text;
using System.Text.Json.Nodes;
using ICSharpCode.SharpZipLib.Zip;
using Plakette.Core.Extensibility;
using Plakette.Core.Format;
using Plakette.Core.Model;
using Plakette.Import.NiceLabel.Mapping;
using Plakette.Tests.Import.NiceLabel;
using Plakette.Tests.TestSupport;

namespace Plakette.Tests.Printers.Discovery;

/// <summary>
/// Spezifikation 0.3 §7 C6 Abnahme 6: Der Import von ZebraDesigner-3-/NiceLabel-Dateien bestimmt die Sprache der
/// Druckerbindung über <c>LanguageSuggestion</c> – ein cab-Treibername wird zu cab JScript. Treibernamen erfunden.
/// </summary>
public sealed class ImportLanguageTests
{
    [Theory]
    // Hersteller cab → JScript (angenähert, nicht im Namen genannt)
    [InlineData("cab Beispiel 4/300", PrinterLanguage.Jscript, false)]
    // Jeder Hersteller mit Hauptsprache aus der Herstellertabelle (vor C6: Raster), angenähert
    [InlineData("Datamax Muster-4", PrinterLanguage.Dpl, false)]
    [InlineData("TSC Muster-2", PrinterLanguage.Tspl, false)]
    [InlineData("SATO Muster 3", PrinterLanguage.Sbpl, false)]
    [InlineData("Brother QL-999X", PrinterLanguage.BrotherQl, false)]
    // Hersteller ohne Sprache, die Plakette baut: wie bisher Raster
    [InlineData("Brother Büro Muster", PrinterLanguage.Raster, true)]
    [InlineData("Bixolon Muster", PrinterLanguage.Raster, true)]
    // Sprachname im Treibernamen
    [InlineData("cab Beispiel 4/300 ZPL", PrinterLanguage.Zpl, true)]
    [InlineData("Muster Etikett (EPL)", PrinterLanguage.Epl2, true)]
    // Wie bisher: Zebra-Treiber ohne Sprache → ZPL angenähert; fremde Treiber → Raster; kein Treiber → ZPL angenähert
    [InlineData("ZDesigner Muster-300dpi", PrinterLanguage.Zpl, false)]
    [InlineData("Büro Laser", PrinterLanguage.Raster, true)]
    [InlineData("Generic / Text Only", PrinterLanguage.Zpl, true)]
    [InlineData(null, PrinterLanguage.Zpl, false)]
    public void Sprache_aus_dem_Treibernamen(string? driver, PrinterLanguage expected, bool named)
    {
        var language = PlaketteMapper.LanguageOf(driver, out var isNamed);
        Assert.Equal((expected, named), (language, isNamed));
    }

    [Fact]
    public void Etikett_mit_cab_Treibername_wird_beim_Import_zu_jscript()
    {
        using var temp = new TempFolder();
        var path = Container(temp.File("Versand.nlbl"), "cab Beispiel 4/300");
        var result = LabelImport.ImportFile(NiceLabelTestFiles.Catalog(), path, new ImportOptions { Secrets = NiceLabelTestFiles.SecretsWithPassword() }, CancellationToken.None);

        // Bindung im Ergebnis: Sprache aus der Herstellertabelle (cab → JScript), Treibername übernommen
        var printer = result.Document.Setup.Printer;
        Assert.NotNull(printer);
        Assert.Equal((PrinterLanguage.Jscript, "cab Beispiel 4/300"), (printer.Language, printer.DriverName));
        // Die Sprache steht nicht im Treibernamen: Bericht meldet sie als angenähert
        Assert.Contains(result.Report.Entries, e => e.Code == "printer.language" && e.Outcome == ImportOutcome.Approximated);

        // Gespeichertes Etikett: setup.printer.language = „jscript“, und es liest sich wieder so
        var saved = temp.File("Versand.plakette");
        LabelFile.Save(result.Document, saved);
        var json = JsonNode.Parse(File.ReadAllText(saved))!;
        Assert.Equal("jscript", (string?)json["labels"]![0]!["setup"]!["printer"]!["language"]);
        Assert.Equal(PrinterLanguage.Jscript, LabelFile.Load(saved).Setup.Printer!.Language);
    }

    /// <summary>
    /// Selbst gebauter Container (<c>.nlbl</c>, eigenes Testpasswort) mit einem Etikett und einem Druckszenario, dessen
    /// Drucker den Treiber <paramref name="driver"/> hat (Namen erfunden).
    /// </summary>
    private static string Container(string path, string driver)
    {
        var entries = NiceLabelTestFiles.Entries();
        entries["Formats/Versand"] = [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes($"""
            <?xml version="1.0" encoding="utf-8"?>
            <EuroPlus.NiceLabel Type="Format">
              <Id>11111111-1111-1111-1111-111111111111</Id>
              <Name>{NiceLabelTestFiles.LabelName}</Name>
              <PrintScenarioCollection>
                <PrintScenarioCollection Type="PrintScenario">
                  <Id>33333333-3333-3333-3333-333333333333</Id>
                  <Name>Druck</Name>
                  <Printer Type="Printer"><Name>Halle 1</Name><DriverName>{driver}</DriverName></Printer>
                </PrintScenarioCollection>
              </PrintScenarioCollection>
            </EuroPlus.NiceLabel>
            """)];
        using var file = File.Create(path);
        using var zip = new ZipOutputStream(file) { Password = NiceLabelTestFiles.TestPassword };
        foreach (var (name, data) in entries)
        {
            zip.PutNextEntry(new ZipEntry(name) { DateTime = new DateTime(2026, 1, 1), AESKeySize = 256 });
            zip.Write(data, 0, data.Length);
            zip.CloseEntry();
        }
        return path;
    }
}
