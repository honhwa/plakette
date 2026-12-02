// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Text;
using Plakette.Core.Extensibility;
using Plakette.Core.Format;
using Plakette.Core.Import.PrinterCode;
using Plakette.Core.Model;
using Plakette.Core.Printing.Languages;
using Plakette.Tests.TestSupport;
using static Plakette.Tests.Import.PrinterCode.PrinterCodeImportSupport;

namespace Plakette.Tests.Import.PrinterCode;

/// <summary>
/// Spezifikation §7 C18 (Grundsatz): Erkennung über den Inhalt (nicht nur die Endung), ZPL bleibt Standard für <c>^XA</c>,
/// Import überall über den Katalog (Öffnen, Stapel-Umwandlung), Druck in Datei auf <c>.prn</c> weiter erlaubt, Berichtstexte in
/// allen Sprachen, kaputte und bösartige Dateien ohne Absturz.
/// </summary>
public sealed class PrinterCodeDetectionTests
{
    private static readonly byte[] s_dpl = Bytes("{STX}n{CR}{STX}L{CR}D11{CR}1911A1000100010Text{CR}E{CR}");
    private static readonly byte[] s_sbpl = Bytes("{ESC}A{ESC}H0010{ESC}V0010{ESC}XMText{ESC}Q1{ESC}Z");
    private static readonly byte[] s_jscript = Encoding.ASCII.GetBytes("m m\r\nJ\r\nS l1;0,0,30,33,50\r\nT 5,10,0,3,3;Text\r\nA 1\r\n");
    private static readonly byte[] s_zpl = Encoding.ASCII.GetBytes("^XA^FO10,10^A0N,30,30^FDText^FS^XZ");
    private static readonly byte[] s_epl = Encoding.ASCII.GetBytes("\nN\nq320\nQ160,24\nA10,10,0,2,1,1,N,\"x\"\nB10,40,0,1,2,6,50,B,\"123\"\nP1\n");

    public static TheoryData<string, string?> Contents() => new()
    {
        { "dpl", "dpl" }, { "sbpl", "sbpl" }, { "jscript", "jscript" }, { "zpl", "zpl" }, { "epl", null },
    };

    private static byte[] Content(string name) => name switch
    {
        "dpl" => s_dpl,
        "sbpl" => s_sbpl,
        "jscript" => s_jscript,
        "zpl" => s_zpl,
        _ => s_epl,
    };

    [Theory]
    [MemberData(nameof(Contents))]
    public void Gemeinsame_Endungen_waehlen_den_Importer_nach_dem_Inhalt(string content, string? expected)
    {
        var catalog = AllImporters();
        foreach (var file in new[] { "auftrag.prn", "auftrag.txt" })
            Assert.Equal(expected, catalog.FindImporter(file, Content(content))?.Id);
        foreach (var language in Languages)
            Assert.Equal(expected == For(language).Id, For(language).CanImport("x.prn", Content(content)));
    }

    [Fact]
    public void Eigene_Endungen_und_ZPL_mit_XA_bleibt_ZPL()
    {
        var catalog = AllImporters();
        Assert.Equal("dpl", catalog.FindImporter("a.dpl", s_dpl)?.Id);
        Assert.Equal("sbpl", catalog.FindImporter("a.sbpl", s_sbpl)?.Id);
        Assert.Equal("jscript", catalog.FindImporter("a.jscript", s_jscript)?.Id);
        Assert.Null(catalog.FindImporter("a.dpl", s_zpl));
        // Eine JScript-Datei mit ^XA im Text bleibt ZPL (Spezifikation: ZPL bleibt Standard für ^XA)
        var mixed = Encoding.ASCII.GetBytes("m m\r\nJ\r\nS l1;0,0,30,33,50\r\nT 5,10,0,3,3;^XA\r\nA 1\r\n");
        Assert.Equal("zpl", catalog.FindImporter("a.prn", mixed)?.Id);
        // SBPL im STX/ETX-Rahmen
        Assert.True(For(PrinterLanguage.Sbpl).CanImport("a.prn", Bytes("\u0002{ESC}A{ESC}Z\u0003")));
    }

    [Fact]
    public void Oeffnen_und_Stapel_Umwandlung_laufen_ueber_den_Katalog()
    {
        using var temp = new TempFolder();
        var input = Directory.CreateDirectory(temp.File("ein")).FullName;
        File.WriteAllBytes(Path.Combine(input, "a.dpl"), s_dpl);
        File.WriteAllBytes(Path.Combine(input, "b.prn"), s_sbpl);
        File.WriteAllBytes(Path.Combine(input, "c.jscript"), s_jscript);
        var catalog = AllImporters();
        var opened = LabelImport.ImportFile(catalog, Path.Combine(input, "c.jscript"), new ImportOptions(), CancellationToken.None);
        Assert.Equal("jscript", opened.Report.ImporterId);
        Assert.Equal(3, LabelFile.RequiredVersion(opened.Document));
        var results = LabelImport.ConvertFolder(catalog, input, temp.File("aus"), new ImportOptions(), recursive: false, overwrite: false, CancellationToken.None);
        Assert.Equal(3, results.Count);
        Assert.All(results, r => Assert.Null(r.Error));
        Assert.Equal(PrinterLanguage.Sbpl, LabelFile.Load(temp.File(Path.Combine("aus", "b.plakette"))).Setup.Printer!.Language);
    }

    [Fact]
    public void Druck_in_Datei_darf_weiter_auf_prn_und_die_Endungen_der_Sprachen_schreiben()
    {
        var catalog = AllImporters();
        foreach (var name in new[] { "a.prn", "a.txt", "a.dpl", "a.sbpl", "a.jscript" })
            Assert.False(PrintToFile.IsLabelTarget(name, catalog), name);
        Assert.True(PrintToFile.IsLabelTarget("a.plakette", catalog));
    }

    [Fact]
    public void Jeder_Berichtscode_hat_einen_Text_in_jeder_Sprache()
    {
        foreach (var language in Languages)
        {
            var importer = For(language);
            foreach (var culture in new[] { "en", "de", "es", "fr", "zh-Hans" })
            {
                foreach (var code in PrinterCodeImporter.Codes)
                {
                    string? text = importer.Format(code, ["1", "2", "3"], CultureInfo.GetCultureInfo(culture));
                    Assert.False(string.IsNullOrWhiteSpace(text), $"{importer.Id} {culture} {code}");
                    Assert.DoesNotContain("{", text, StringComparison.Ordinal);
                }
            }
            Assert.Null(importer.Format("gibt.es.nicht", [], CultureInfo.InvariantCulture));
        }
    }

    [Theory]
    [InlineData(PrinterLanguage.Dpl)]
    [InlineData(PrinterLanguage.Sbpl)]
    [InlineData(PrinterLanguage.Jscript)]
    public void Berichtscodes_stammen_aus_der_Liste(PrinterLanguage language)
    {
        var data = language switch { PrinterLanguage.Dpl => s_dpl, PrinterLanguage.Sbpl => s_sbpl, _ => s_jscript };
        var result = Read(language, data);
        Assert.All(result.Report.Entries, e => Assert.Contains(e.Code, PrinterCodeImporter.Codes));
        Assert.Contains(result.Report.Entries, e => e.Code == "setup.dpi");
    }

    [Theory]
    [InlineData(PrinterLanguage.Dpl)]
    [InlineData(PrinterLanguage.Sbpl)]
    [InlineData(PrinterLanguage.Jscript)]
    public void Datei_ohne_Etikett_zu_gross_oder_falsche_Aufloesung_gibt_eine_Meldung(PrinterLanguage language)
    {
        var importer = For(language);
        Assert.Throws<LabelImportException>(() => Read(language, Bytes("{STX}n{CR}{ESC}A{ESC}Z\r\nm m\r\n")));
        Assert.Throws<LabelImportException>(() => Read(language, [], 203));
        Assert.Throws<LabelImportException>(() => importer.Import(new MemoryStream(new byte[2048]), "x", new ImportOptions { MaxInputBytes = 1024 }, CancellationToken.None));
        Assert.Throws<LabelImportException>(() => Read(language, s_dpl, 150));
        Assert.Throws<LabelImportException>(() => Read(language, language == PrinterLanguage.Dpl ? s_dpl : language == PrinterLanguage.Sbpl ? s_sbpl : s_jscript, label: "2"));
    }

    [Fact]
    public void Kaputte_und_riesige_Bilder_stuerzen_nicht_ab()
    {
        // DPL: BMP-Kopf mit riesigen Maßen und zu kurzen Daten
        var bmp = new byte[62];
        bmp[0] = (byte)'B';
        bmp[1] = (byte)'M';
        BitConverter.TryWriteBytes(bmp.AsSpan(2), 62);
        BitConverter.TryWriteBytes(bmp.AsSpan(14), 40);
        BitConverter.TryWriteBytes(bmp.AsSpan(18), 1_000_000);
        BitConverter.TryWriteBytes(bmp.AsSpan(22), 1_000_000);
        var dpl = new List<byte>(Bytes("{STX}IDBBOMB{CR}"));
        dpl.AddRange(bmp);
        dpl.AddRange(s_dpl);
        var result = Read(PrinterLanguage.Dpl, [.. dpl]);
        Assert.Contains(result.Report.Entries, e => e.Code is "graphic.invalid" or "graphic.tooLarge");

        // SBPL: Grafik mit 999 × 999 Blöcken, aber kaum Daten
        var sbpl = Read(PrinterLanguage.Sbpl, Bytes("{ESC}A{ESC}H0001{ESC}V0001{ESC}GH999999FF{ESC}XMx{ESC}Z"));
        Assert.Contains(sbpl.Report.Entries, e => e.Code is "graphic.tooLarge" or "graphic.invalid");

        // JScript: Bild ohne schließendes ESC .
        var jscript = Read(PrinterLanguage.Jscript, Encoding.ASCII.GetBytes("d BMP;X\r\n\u001B.BMkaputt\u001B.\r\nm m\r\nJ\r\nS l1;0,0,10,13,10\r\nT 1,5,0,3,3;x\r\nA 1\r\n"));
        Assert.Contains(jscript.Report.Entries, e => e.Code == "graphic.invalid");
        // Ohne schließendes ESC . gehört der Rest zum Bild: kein Etikett, eine Meldung statt eines Absturzes
        Assert.Throws<LabelImportException>(() => Read(PrinterLanguage.Jscript, Encoding.ASCII.GetBytes("d BMP;X\r\n\u001B.BMkaputt")));
    }

    [Theory]
    [InlineData(PrinterLanguage.Dpl)]
    [InlineData(PrinterLanguage.Sbpl)]
    [InlineData(PrinterLanguage.Jscript)]
    public void Zufallsdaten_ergeben_ein_Ergebnis_oder_eine_Meldung(PrinterLanguage language)
    {
        var random = new Random(4711);
        var seed = language switch { PrinterLanguage.Dpl => s_dpl, PrinterLanguage.Sbpl => s_sbpl, _ => s_jscript };
        for (int round = 0; round < 200; round++)
        {
            var data = seed.ToArray();
            for (int k = 0; k < 1 + round % 6; k++) data[random.Next(data.Length)] = (byte)random.Next(256);
            if (round % 3 == 0) data = data[..random.Next(data.Length)];
            try
            {
                var result = Read(language, data);
                Assert.NotEmpty(result.Document.Labels);
            }
            catch (LabelImportException)
            {
            }
        }
    }
}
