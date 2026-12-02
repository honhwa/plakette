// SPDX-License-Identifier: MIT
using Plakette.Cli;
using Plakette.Core.Format;
using Plakette.Core.Model;
using Plakette.Core.Printing;
using Plakette.Core.Printing.Languages;
using Plakette.Core.Settings;
using Plakette.Core.Settings.Policies;
using Plakette.Tests.TestSupport;

namespace Plakette.Tests.Printing.Languages.Jscript;

/// <summary>
/// Spezifikation 0.3 §7 C2: cab JScript auf der Befehlszeile (<c>umwandeln</c> mit und ohne <c>--druckersprache</c>,
/// <c>drucken --datei</c>) und in den Einstellungen (Sprache 7 ist ab C2 gedruckt).
/// </summary>
public sealed class JscriptCliTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose() => _temp.Dispose();

    private (int Code, string Out, string Err) Run(params string[] args)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        var context = new CliContext(output, error)
        {
            SettingsPath = _temp.File("einstellungen.json"),
            Clock = new C2Documents.FixedClock(),
            Input = new StringReader(""),
            Layers = SettingsLayers.Empty,
            DesktopFolder = _temp.Path,
        };
        int code = CommandLine.Run(args, context);
        return (code, output.ToString(), error.ToString());
    }

    private static byte[] Expected(LabelDocument document, PrinterLanguage language = PrinterLanguage.Jscript) =>
        PrinterLanguages.WriteJob(C2Documents.Job(document, 1, 1), new C2Documents.FixedClock(), language);

    [Fact]
    public void Umwandeln_eines_JScript_Etiketts_schreibt_JScript()
    {
        var path = _temp.File("cab.plakette");
        LabelFile.Save(LanguageCases.Get("jscript", "dpi300").Document, path);
        var document = LabelFile.Load(path);
        var (code, _, error) = Run("umwandeln", path, _temp.File("cab.jscript"));
        Assert.True(code == CommandLine.ExitOk, error);
        Assert.Equal(Expected(document), File.ReadAllBytes(_temp.File("cab.jscript")));
        // Bitgenau gegen das Golden File nur unter Windows (Rasterbild mit Text, TestSupport.TextRaster); der Vergleich mit
        // dem Erzeuger oben gilt überall
        LanguageGolden.AssertMatchesTextRaster("c2_jscript_dpi300", File.ReadAllBytes(_temp.File("cab.jscript")));

        Assert.Equal(CommandLine.ExitOk, Run("drucken", path, "--datei", _temp.File("druck.jscript")).Code);
        Assert.Equal(Expected(document), File.ReadAllBytes(_temp.File("druck.jscript")));
    }

    [Theory]
    [InlineData("--druckersprache", "jscript")]
    [InlineData("--printer-language", "JScript")]
    public void Umwandeln_mit_Druckersprache_JScript_aus_einem_ZPL_Etikett(string option, string value)
    {
        var doc = new LabelDocument { Setup = { Dpi = 300, WidthMm = 40, HeightMm = 20, Darkness = 20, SpeedIps = 4 } };
        doc.Items.Add(new RectangleItem { Id = "r1", X = 1, Y = 1, WidthMm = 38, HeightMm = 18, ThicknessMm = 0.5 });
        doc.Items.Add(new TextItem { Id = "t1", X = 3, Y = 3, Content = "AB12", FontHeightMm = 3 });
        var path = _temp.File("zpl.plakette");
        LabelFile.Save(doc, path);
        var document = LabelFile.Load(path);
        var target = _temp.File("aus.jscript");

        var (code, _, error) = Run("umwandeln", path, target, option, value);

        Assert.True(code == CommandLine.ExitOk, error);
        Assert.Equal(Expected(document), File.ReadAllBytes(target));
        Assert.StartsWith("d BMP;PLK00000\r\n\u001B.BM", System.Text.Encoding.Latin1.GetString(File.ReadAllBytes(target)), StringComparison.Ordinal);
    }

    [Fact]
    public void Schwaerzung_ohne_Geschwindigkeit_ist_ein_Fehler_mit_Erklaerung()
    {
        var path = _temp.File("hell.plakette");
        LabelFile.Save(C2Documents.DarknessWithoutSpeed(), path);
        var (code, _, error) = Run("umwandeln", path, _temp.File("hell.jscript"));
        Assert.NotEqual(CommandLine.ExitOk, code);
        Assert.Contains("setup.darkness", error, StringComparison.Ordinal);
        Assert.Contains(Plakette.Core.Resources.JscriptStrings.Jscript_DarknessNeedsSpeed, error, StringComparison.Ordinal);
        Assert.False(File.Exists(_temp.File("hell.jscript")));
    }

    [Fact]
    public void Einstellung_mit_Sprache_7_ist_cab_JScript_und_druckt()
    {
        var path = _temp.File("einstellungen.json");
        var file = _temp.File("aus.jscript").Replace("\\", "\\\\", StringComparison.Ordinal);
        File.WriteAllText(path, "{ \"Printers\": [ { \"Id\": \"cab\", \"Name\": \"cab\", \"Kind\": \"File\", \"Address\": \"" + file + "\", \"Language\": 7 } ] }");
        var settings = SettingsStore.Load(path, out var problem, out var state);
        Assert.Null(problem);
        Assert.Equal(SettingsFileState.Loaded, state);
        var printer = Assert.Single(settings.Printers);
        Assert.Equal(PrinterLanguage.Jscript, printer.Language);
        Assert.False(printer.FromNewerVersion);
        Assert.Null(PrinterLanguages.SendRefusal(printer));
        Assert.Equal("jscript-4in", Plakette.Core.Devices.Profiles.PrinterProfiles.For(printer).Id);
    }
}
