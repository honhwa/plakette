// SPDX-License-Identifier: MIT
using Plakette.Core.Extensibility;
using Plakette.Core.Model;
using Plakette.Tests.Printing.Languages;
using Xunit.Abstractions;
using static Plakette.Tests.Import.PrinterCode.PrinterCodeImportSupport;

namespace Plakette.Tests.Import.PrinterCode;

/// <summary>
/// Spezifikation §7 C18 (Grundsatz): Etikett → Erzeuger der Sprache → Importer → dieselbe Vorschau (Punkt für Punkt), und
/// die Golden Files von DPL, SBPL und cab JScript als Eingabe.
/// </summary>
public sealed class PrinterCodeRoundTripTests(ITestOutputHelper output)
{
    public static TheoryData<PrinterLanguage, int> Samples()
    {
        var data = new TheoryData<PrinterLanguage, int>();
        foreach (var language in Languages)
            foreach (int dpi in new[] { 203, 300, 600 })
                data.Add(language, dpi);
        return data;
    }

    /// <summary>Das Muster-Etikett der Sprachtests in einer Auflösung (JScript: der gemeinsame Fall mit Sprache und Punktraster).</summary>
    private static LabelDocument Sample(PrinterLanguage language, int dpi)
    {
        var doc = PrinterLanguageTests.Sample(language, 40, 20);
        doc.Setup.Dpi = dpi;
        return doc;
    }

    [Theory]
    [MemberData(nameof(Samples))]
    public void Rundreise_ergibt_dieselbe_Vorschau(PrinterLanguage language, int dpi)
    {
        var original = Sample(language, dpi);
        var bytes = Write(original);
        // DPL und SBPL nennen die Auflösung nicht: wie beim ZPL-Import aus der Einstellung; JScript liest sie aus dem Bild
        var result = Read(language, bytes, language == PrinterLanguage.Jscript ? null : dpi);
        foreach (var entry in result.Report.Entries) output.WriteLine(ImportReport.Describe(entry, For(language)));
        var imported = result.Document;
        Assert.Single(imported.Labels);
        Assert.Equal(language, imported.Setup.Printer!.Language);
        Assert.Equal(dpi, imported.Setup.Dpi);
        // Nur Druckerbefehle ohne Inhalt (z. B. JScript „e IMG“: Bild im Drucker löschen) fehlen
        Assert.All(result.Report.Entries.Where(e => e.Outcome == ImportOutcome.Missing), e => Assert.Equal("printer", e.Code));
        var expected = Raster(original);
        var actual = Raster(imported);
        Assert.True(expected.BlackCount() > 0);
        Assert.Null(actual.Difference(expected));
    }

    [Theory]
    [InlineData(PrinterLanguage.Dpl, MediaType.Continuous)]
    [InlineData(PrinterLanguage.Dpl, MediaType.BlackMark)]
    [InlineData(PrinterLanguage.Jscript, MediaType.Continuous)]
    [InlineData(PrinterLanguage.Jscript, MediaType.BlackMark)]
    public void Material_kommt_zurueck(PrinterLanguage language, MediaType media)
    {
        var original = Sample(language, 203);
        original.Setup.Media = media;
        var imported = Read(language, Write(original), 203).Document;
        Assert.Equal(media, imported.Setup.Media);
        Assert.Null(Raster(imported).Difference(Raster(original)));
    }

    [Fact]
    public void Menge_Schwaerzung_und_Geschwindigkeit_kommen_angenaehert_zurueck()
    {
        var jscript = Sample(PrinterLanguage.Jscript, 300);
        jscript.Setup.SpeedIps = 3;
        jscript.Setup.Darkness = 21;
        var result = Read(PrinterLanguage.Jscript, Write(jscript, copies: 5));
        Assert.Equal(3, result.Document.Setup.SpeedIps);
        Assert.Equal(21, result.Document.Setup.Darkness);
        Assert.Contains(result.Report.Entries, e => e.Code == "quantity" && e.Arguments[0] == "5");

        var sbpl = Sample(PrinterLanguage.Sbpl, 203);
        var back = Read(PrinterLanguage.Sbpl, Write(sbpl, copies: 2), 203).Document;
        Assert.Equal(4, back.Setup.SpeedIps);
        Assert.NotNull(back.Setup.Darkness);
    }

    public static TheoryData<string> GoldenFiles()
    {
        var data = new TheoryData<string>();
        foreach (var file in Directory.EnumerateFiles(Path.Combine(AppContext.BaseDirectory, "Printing", "Languages", "Golden"), "*.golden").Order(StringComparer.Ordinal))
        {
            string name = Path.GetFileNameWithoutExtension(file);
            if (name.Contains("_dpl", StringComparison.Ordinal) || name.Contains("_sbpl", StringComparison.Ordinal) || name.Contains("_jscript", StringComparison.Ordinal))
                data.Add(name);
        }
        return data;
    }

    [Theory]
    [MemberData(nameof(GoldenFiles))]
    public void Golden_Files_aller_drei_Sprachen_lassen_sich_importieren(string name)
    {
        var language = name.Contains("_dpl", StringComparison.Ordinal) ? PrinterLanguage.Dpl
            : name.Contains("_sbpl", StringComparison.Ordinal) ? PrinterLanguage.Sbpl : PrinterLanguage.Jscript;
        int? dpi = language == PrinterLanguage.Jscript ? null : name.Contains("300", StringComparison.Ordinal) ? 300 : name.Contains("600", StringComparison.Ordinal) ? 600 : 203;
        var bytes = Golden(name);
        Assert.True(For(language).CanImport("x.prn", bytes.AsSpan(0, Math.Min(bytes.Length, LabelImport.HeaderBytes))));
        var result = Read(language, bytes, dpi);
        foreach (var entry in result.Report.Entries) output.WriteLine(ImportReport.Describe(entry, For(language)));
        Assert.NotEmpty(result.Document.Labels);
        Assert.All(result.Document.Labels, l => Assert.Equal(language, l.Setup.Printer!.Language));
        Assert.DoesNotContain(result.Report.Entries, e => e.Code is "unknown" or "stray" or "format.unterminated" || e.Code.StartsWith("graphic.", StringComparison.Ordinal) && e.Code != "graphic.stored");
        Assert.True(Raster(result.Document).BlackCount() > 0);
    }

    public static TheoryData<string> JscriptCases()
    {
        // Ohne Drehung und Verschiebung (die stecken beim Erzeuger im Bild) und ohne Zähler
        var data = new TheoryData<string>();
        foreach (var name in new[] { "sample", "continuous", "blackmark", "dpi300", "dpi600", "escbytes", "speed", "speeddarkness", "peeloff", "graphicmode", "cuteveryn", "cuteverynrest" })
            data.Add(name);
        return data;
    }

    [Theory]
    [MemberData(nameof(JscriptCases))]
    public void JScript_Golden_File_ergibt_die_Vorschau_des_gemeinsamen_Falls(string name)
    {
        var source = TestSupport.LanguageCases.Get("jscript", name);
        // Unter Windows das Golden File; unter Linux und macOS die Ausgabe des Erzeugers auf diesem System, passend zu seiner
        // Vorschau (das Rasterbild enthält Text, dessen Kantenpunkte die Schrift-Rasterung des Systems setzt, TextRaster)
        var bytes = LanguageGolden.TextRasterReference("c2_jscript_" + name, () => Plakette.Tests.Printing.Languages.Jscript.JscriptWriterTests.Bytes(source));
        var result = Read(PrinterLanguage.Jscript, bytes, label: "1");
        Assert.Equal(source.Document.Setup.Dpi, result.Document.Setup.Dpi);
        Assert.Equal(source.Document.Setup.Media, result.Document.Setup.Media);
        Assert.Null(Raster(result.Document).Difference(Raster(source.Document)));
        if (source.Document.Setup.Cutter is { } cutter)
        {
            Assert.Equal(cutter.Mode, result.Document.Setup.Cutter!.Mode);
            if (cutter.Mode == CutMode.EveryN) Assert.Equal(cutter.Count, result.Document.Setup.Cutter.Count);
        }
    }
}
