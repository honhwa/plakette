// SPDX-License-Identifier: MIT
using Plakette.Cli;
using Plakette.Core.Data;
using Plakette.Core.Format;
using Plakette.Core.Model;
using Plakette.Core.Printing;
using Plakette.Core.Printing.Languages;
using Plakette.Core.Resources;
using Plakette.Core.Settings.Policies;
using Plakette.Tests.TestSupport;

namespace Plakette.Tests.Cli;

/// <summary>
/// Spezifikation 0.3 §7 C1 Nr. 8, Abnahme 5: <c>umwandeln --druckersprache &lt;kürzel&gt;</c> bzw. <c>convert
/// --printer-language &lt;key&gt;</c> (Kürzel = JSON-Name, ohne Groß-/Kleinschreibung) schreibt die Ausgabe in dieser Sprache;
/// ein unbekanntes oder noch nicht gedrucktes Kürzel ist ein Bedienfehler mit der Liste der Kürzel.
/// </summary>
public sealed class PrinterLanguageOverrideTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 11, 28, 8, 0, 0, TimeSpan.Zero);
    private readonly TempFolder _temp = new();

    public void Dispose() => _temp.Dispose();

    /// <summary>Das Muster-Etikett der Sprachtests (Rahmen, Linie, Balken, Text, Barcode), gebunden an ZPL.</summary>
    private string ZplLabel(out LabelDocument document)
    {
        document = new LabelDocument { Setup = { Dpi = 203, WidthMm = 40, HeightMm = 20, Darkness = 20, SpeedIps = 4 } };
        document.Items.AddRange(
        [
            new RectangleItem { Id = "r1", X = 1, Y = 1, WidthMm = 38, HeightMm = 18, ThicknessMm = 0.5 },
            new LineItem { Id = "l1", X = 3, Y = 9, LengthMm = 20, ThicknessMm = 0.5 },
            new TextItem { Id = "t1", X = 3, Y = 3, Content = "AB12", FontHeightMm = 3 },
        ]);
        var path = _temp.File("etikett.plakette");
        LabelFile.Save(document, path);
        document = LabelFile.Load(path);
        return path;
    }

    private (int Code, string Out, string Err) Run(params string[] args)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        var context = new CliContext(output, error)
        {
            SettingsPath = _temp.File("einstellungen.json"),
            Clock = new FixedClock(Now),
            Input = new StringReader(""),
            Layers = SettingsLayers.Empty,
            DesktopFolder = _temp.Path,
        };
        int code = CommandLine.Run(args, context);
        return (code, output.ToString(), error.ToString());
    }

    [Theory]
    [InlineData("--druckersprache", "epl2")]
    [InlineData("--printer-language", "EPL2")]
    [InlineData("--druckersprache=epl2", null)]
    public void Umwandeln_in_EPL2_aus_einem_ZPL_Etikett(string option, string? value)
    {
        var label = ZplLabel(out var document);
        var target = _temp.File("ausgabe.epl");
        string[] args = value is null ? ["umwandeln", label, target, option] : ["convert", label, target, option, value];

        var (code, _, error) = Run(args);

        Assert.True(code == CommandLine.ExitOk, error);
        var expected = PrinterLanguages.WriteJob(new PrintJob(document, 1, 1, new Dictionary<string, string>(), new Dictionary<string, long>()), new FixedClock(Now), PrinterLanguage.Epl2);
        Assert.Equal(expected, File.ReadAllBytes(target));
        Assert.StartsWith("\nN\n", System.Text.Encoding.Latin1.GetString(File.ReadAllBytes(target)), StringComparison.Ordinal);
    }

    /// <summary>
    /// §7 C1 Abnahme 5 „Bytes = Golden File“: das Muster-Etikett der Sprachtests, an ZPL gebunden, mit
    /// <c>--druckersprache epl2</c> umgewandelt, ergibt genau das Golden File <c>b17_epl2</c> aus 0.2 – auch als CSV-Stapel
    /// mit einer Zeile. Die Erfolgsmeldung nennt die Sprache, in der geschrieben wurde.
    /// </summary>
    // Bitgenau gegen das Golden File unter Windows; auf jedem System genau die Ausgabe des Erzeugers für das Muster-Etikett
    // (das Rasterbild enthält Text, siehe TestSupport.TextRaster und docs/development.md „Golden files“)
    private static void MatchesGolden(byte[] bytes) =>
        Plakette.Tests.Printing.Languages.LanguageGolden.AssertMatchesTextRaster("b17_epl2", bytes,
            () => Plakette.Tests.Printing.Languages.PrinterLanguageTests.GoldenBytes(PrinterLanguage.Epl2));

    [Fact]
    public void Umwandeln_in_EPL2_gleich_dem_Golden_File()
    {
        var path = _temp.File("muster.plakette");
        LabelFile.Save(Plakette.Tests.Printing.Languages.PrinterLanguageTests.Sample(PrinterLanguage.Zpl), path);
        var target = _temp.File("muster.epl");

        var (code, output, error) = Run("umwandeln", path, target, "--druckersprache", "epl2", "--kopien", "2");

        Assert.True(code == CommandLine.ExitOk, error);
        MatchesGolden(File.ReadAllBytes(target));
        Assert.Contains(LabelCommand.ConvertedMessage(2, target, PrinterLanguage.Epl2), output, StringComparison.Ordinal);
        Assert.Contains(PrinterLanguages.DisplayName(PrinterLanguage.Epl2), output, StringComparison.Ordinal);

        File.WriteAllText(_temp.File("eine.csv"), "Spalte\na\n");
        var csvTarget = _temp.File("csv.epl");
        var csv = Run("umwandeln", path, csvTarget, "--csv", _temp.File("eine.csv"), "--druckersprache", "epl2", "--kopien", "2");
        Assert.True(csv.Code == CommandLine.ExitOk, csv.Err);
        MatchesGolden(File.ReadAllBytes(csvTarget));
        Assert.Contains(PrinterLanguages.DisplayName(PrinterLanguage.Epl2), csv.Out, StringComparison.Ordinal);
    }

    /// <summary>Raster schreibt PDF – PDF-Dateien je CSV-Zeile lassen sich nicht aneinanderhängen: übersetzter Bedienfehler.</summary>
    [Fact]
    public void Raster_mit_Csv_ist_ein_Bedienfehler()
    {
        var label = ZplLabel(out _);
        File.WriteAllText(_temp.File("daten.csv"), "Spalte\na\nb\n");
        var (code, _, error) = Run("umwandeln", label, _temp.File("f.pdf"), "--csv", _temp.File("daten.csv"), "--druckersprache", "raster");

        Assert.Equal(CommandLine.ExitError, code);
        Assert.Contains(DeviceStrings.Device_Cli_RasterWithCsv, error, StringComparison.Ordinal);
        Assert.DoesNotContain("Parameter", error, StringComparison.Ordinal);
        Assert.False(File.Exists(_temp.File("f.pdf")));

        // Ohne --csv bleibt Raster als PDF möglich
        Assert.Equal(CommandLine.ExitOk, Run("umwandeln", label, _temp.File("g.pdf"), "--druckersprache", "raster").Code);
        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(File.ReadAllBytes(_temp.File("g.pdf")), 0, 4));
    }

    /// <summary>
    /// Eine ausdrücklich gewählte Druckersprache gilt auch bei einem Ziel <c>.pdf</c>/<c>.png</c>: <c>convert a.plakette
    /// a.pdf --printer-language raster</c> schreibt das PDF des Auftrags (nicht die Bildausgabe von <c>render</c>, kein
    /// „unbekannte Option“), mit <c>epl2</c> EPL2.
    /// </summary>
    [Theory]
    [InlineData("--printer-language", "raster")]
    [InlineData("--druckersprache=RASTER", null)]
    public void Ausdrueckliche_Sprache_mit_Ziel_pdf_schreibt_die_Druckdaten(string option, string? value)
    {
        var label = ZplLabel(out var document);
        var target = _temp.File("auftrag.pdf");
        string[] args = value is null ? ["convert", label, target, option] : ["convert", label, target, option, value];

        var (code, output, error) = Run(args);

        Assert.True(code == CommandLine.ExitOk, error);
        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(File.ReadAllBytes(target), 0, 4));
        Assert.Contains(LabelCommand.ConvertedMessage(1, target, PrinterLanguage.Raster), output, StringComparison.Ordinal);
        Assert.Contains(PrinterLanguages.DataName(PrinterLanguage.Raster), output, StringComparison.Ordinal);

        var png = _temp.File("auftrag.png");
        Assert.Equal(CommandLine.ExitOk, Run("convert", label, png, "--printer-language", "epl2").Code);
        var expected = PrinterLanguages.WriteJob(new PrintJob(document, 1, 1, new Dictionary<string, string>(), new Dictionary<string, long>()), new FixedClock(Now), PrinterLanguage.Epl2);
        Assert.Equal(expected, File.ReadAllBytes(png));
        // Ohne Option bleibt .pdf die Bildausgabe
        Assert.True(Plakette.Cli.Batch.CheckCommand.IsImageConvert([label, target]));
        Assert.False(Plakette.Cli.Batch.CheckCommand.IsImageConvert([label, target, "--Printer-Language", "raster"]));
    }

    /// <summary>Ein PDF lässt sich nicht an ein anderes anhängen: Raster mit <c>--anhaengen</c> ist ein Fehler, die Datei bleibt.</summary>
    [Fact]
    public void Raster_mit_Anhaengen_haengt_kein_PDF_an()
    {
        var label = ZplLabel(out _);
        var target = _temp.File("auftrag.pdf");
        Assert.Equal(CommandLine.ExitOk, Run("umwandeln", label, target, "--druckersprache", "raster").Code);
        var first = File.ReadAllBytes(target);

        var (code, _, error) = Run("umwandeln", label, target, "--druckersprache", "raster", "--anhaengen");

        Assert.Equal(CommandLine.ExitError, code);
        Assert.Contains(DeviceStrings.Device_File_PdfNotAppended, error, StringComparison.Ordinal);
        Assert.Equal(first, File.ReadAllBytes(target));
        // Rohsprachen hängen weiter an
        var epl = _temp.File("auftrag.epl");
        Assert.Equal(CommandLine.ExitOk, Run("umwandeln", label, epl, "--druckersprache", "epl2").Code);
        var one = File.ReadAllBytes(epl);
        Assert.Equal(CommandLine.ExitOk, Run("umwandeln", label, epl, "--druckersprache", "epl2", "--anhaengen").Code);
        Assert.Equal([.. one, .. one], File.ReadAllBytes(epl));
    }

    /// <summary>Ziele, die Plakette als Etikett öffnet, bekommen eine Meldung ohne „ZPL“ (für jede Sprache gültig).</summary>
    [Theory]
    [InlineData("ziel.plakette")]
    [InlineData("ZIEL.Plakette")]
    public void Etikettendatei_als_Ziel_mit_sprachneutraler_Meldung(string name)
    {
        var label = ZplLabel(out _);
        var (code, _, error) = Run("umwandeln", label, _temp.File(name), "--druckersprache", "epl2");
        Assert.Equal(CommandLine.ExitError, code);
        Assert.Contains(string.Format(System.Globalization.CultureInfo.CurrentCulture, DeviceStrings.Device_File_TargetIsLabelFile, _temp.File(name)), error, StringComparison.Ordinal);
    }

    [Fact]
    public void Ohne_Option_bleibt_es_bei_der_Sprache_des_Etiketts()
    {
        var label = ZplLabel(out _);
        Assert.Equal(CommandLine.ExitOk, Run("umwandeln", label, _temp.File("a.zpl")).Code);
        Assert.Contains("^XA", File.ReadAllText(_temp.File("a.zpl")), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("jscript")]
    [InlineData("brotherQl")]
    [InlineData("escpos")]
    [InlineData("")]
    public void Unbekannt_oder_noch_nicht_gedruckt_ist_ein_Bedienfehler_mit_den_Kuerzeln(string key)
    {
        // Seit C2/C4 druckt Plakette jede bekannte Sprache; „noch nicht gedruckt“ über den Test-Haken des Katalogs
        using var notPrinted = PrinterLanguageCatalog.TreatAsNotPrintedForTests(PrinterLanguage.Jscript, PrinterLanguage.BrotherQl);
        var label = ZplLabel(out _);
        var (code, _, error) = Run("umwandeln", label, _temp.File("b.out"), "--druckersprache", key);

        Assert.Equal(CommandLine.ExitError, code);
        Assert.False(File.Exists(_temp.File("b.out")));
        foreach (var info in PrinterLanguageCatalog.Implemented) Assert.Contains(info.Key, error, StringComparison.Ordinal);
        if (key.Length > 0) Assert.Contains(key, error, StringComparison.Ordinal);
    }

    [Fact]
    public void Option_nur_bei_umwandeln_und_nur_einmal()
    {
        var label = ZplLabel(out _);
        Assert.Equal(CommandLine.ExitError, Run("drucken", label, "--datei", _temp.File("c.zpl"), "--druckersprache", "epl2").Code);
        Assert.Equal(CommandLine.ExitError, Run("umwandeln", label, _temp.File("d.out"), "--druckersprache", "epl2", "--printer-language", "tspl").Code);
        Assert.Contains("--druckersprache", LabelCommandOptions.Usage(LabelCommandKind.Convert), StringComparison.Ordinal);
    }

    [Fact]
    public void Csv_Stapel_mit_Sprache()
    {
        var label = ZplLabel(out var document);
        File.WriteAllText(_temp.File("daten.csv"), "Spalte\na\nb\n");
        Assert.Equal(CommandLine.ExitOk, Run("umwandeln", label, _temp.File("e.tspl"), "--csv", _temp.File("daten.csv"), "--druckersprache", "tspl").Code);
        var one = PrinterLanguages.WriteJob(new PrintJob(document, 1, 1, new Dictionary<string, string>(), new Dictionary<string, long>()), new FixedClock(Now), PrinterLanguage.Tspl);
        Assert.Equal([.. one, .. one], File.ReadAllBytes(_temp.File("e.tspl")));
    }

    /// <summary>
    /// Die Überschrift der Fehlerliste nennt die Sprache nur bei ZPL („Es wurde kein ZPL geschrieben“); in jeder anderen
    /// Sprache heißt sie „Es wurden keine Druckdaten geschrieben“ – auch beim CSV-Stapel.
    /// </summary>
    [Fact]
    public void Fehlerliste_von_umwandeln_nennt_ZPL_nur_bei_ZPL()
    {
        ZplLabel(out var document);
        document.Items.Add(new BarcodeItem { Id = "b1", Symbology = Symbology.Ean13, Content = "abc", X = 2, Y = 2 });
        var label = _temp.File("schlecht.plakette");
        LabelFile.Save(document, label);
        File.WriteAllText(_temp.File("eine.csv"), "Spalte\na\n");

        var (eplCode, _, eplError) = Run("convert", label, _temp.File("aus.epl"), "--printer-language", "epl2");
        Assert.Equal(CommandLine.ExitError, eplCode);
        Assert.Contains(DeviceStrings.Device_Cli_NotConverted, eplError, StringComparison.Ordinal);
        Assert.DoesNotContain(CliStrings.Cli_NotConverted, eplError, StringComparison.Ordinal);
        Assert.False(File.Exists(_temp.File("aus.epl")));

        var (csvCode, _, csvError) = Run("convert", label, _temp.File("stapel.epl"), "--printer-language", "epl2", "--csv", _temp.File("eine.csv"));
        Assert.Equal(CommandLine.ExitError, csvCode);
        Assert.Contains(DeviceStrings.Device_Cli_NotConverted, csvError, StringComparison.Ordinal);

        var (zplCode, _, zplError) = Run("convert", label, _temp.File("aus.zpl"));
        Assert.Equal(CommandLine.ExitError, zplCode);
        Assert.Contains(CliStrings.Cli_NotConverted, zplError, StringComparison.Ordinal);
    }
}
