// SPDX-License-Identifier: MIT
using Plakette.Cli;
using Plakette.Core.Platform;
using Plakette.Core.Rendering;
using Plakette.Tests.Rendering;
using Plakette.Tests.TestSupport;

namespace Plakette.Tests.Cli;

/// <summary>B5: Befehle <c>schriften</c>/<c>fonts</c> und <c>schrift-laden</c>/<c>load-font</c>.</summary>
[Collection("Schriften")]
public sealed class FontCommandTests
{
    private static (int Code, string Out, string Err) Run(TempFolder temp, params string[] args)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        var context = new CliContext(output, error)
        {
            SettingsPath = temp.File("einstellungen.json"),
            Platform = () => new UnsupportedPlatform(),
        };
        var code = CommandLine.Run(args, context);
        return (code, output.ToString(), error.ToString());
    }

    [Fact]
    public void Schriften_listet_Druckerschriften_und_Systemschriften()
    {
        using var temp = new TempFolder();
        var (code, output, error) = Run(temp, "schriften");
        Assert.Equal(CommandLine.ExitOk, code);
        Assert.Equal("", error);
        Assert.Contains("Druckerschriften:", output, StringComparison.Ordinal);
        Assert.Contains("A – Druckerschrift 9 × 5 (U-L-D)", output, StringComparison.Ordinal);
        Assert.Contains("Systemschriften (", output, StringComparison.Ordinal);
        Assert.Contains("  Inter", output, StringComparison.Ordinal);

        var (onlyCode, only, _) = Run(temp, "fonts", "--printer-only", "--dpi", "300");
        Assert.Equal(0, onlyCode);
        Assert.Contains("E – Druckerschrift 42 × 20 (OCR-B)", only, StringComparison.Ordinal);
        Assert.DoesNotContain("Systemschriften", only, StringComparison.Ordinal);

        Assert.Equal(CommandLine.ExitError, Run(temp, "schriften", "--dpi", "100").Code);
        Assert.Equal(CommandLine.ExitError, Run(temp, "schriften", "--zauber").Code);
        var (helpCode, help, _) = Run(temp, "schriften", "--hilfe");
        Assert.Equal(0, helpCode);
        Assert.Contains("schrift-laden", help, StringComparison.Ordinal);
        Assert.Contains("schrift-laden", Run(temp, "--hilfe").Out, StringComparison.Ordinal);
    }

    [Fact]
    public void Schrift_laden_schreibt_das_ZPL_in_eine_Datei()
    {
        using var temp = new TempFolder();
        string before = PrinterFontStore.Directory;
        try
        {
            PrinterFontStore.Directory = temp.File("store");
            File.WriteAllBytes(temp.File("hausschrift.ttf"), TextFontsB5Tests.InterBytes());
            var (code, output, error) = Run(temp, "schrift-laden", temp.File("hausschrift.ttf"), "--datei", temp.File("out.zpl"), "--kennung", "h");
            Assert.True(code == CommandLine.ExitOk, error);
            Assert.Contains("E:HAUSSCHRIFT.TTF", output, StringComparison.Ordinal);
            var zpl = File.ReadAllText(temp.File("out.zpl"));
            Assert.StartsWith("~DYE:HAUSSCHRIFT,A,T,", zpl, StringComparison.Ordinal);
            Assert.EndsWith("^XA\n^CWH,E:HAUSSCHRIFT.TTF\n^XZ\n", zpl, StringComparison.Ordinal);
            Assert.True(File.Exists(Path.Combine(temp.File("store"), "HAUSSCHRIFT.TTF")));

            var (duCode, _, duError) = Run(temp, "load-font", temp.File("hausschrift.ttf"), "--file", temp.File("du.zpl"), "--command", "du", "--name", "r:haus.ttf");
            Assert.True(duCode == 0, duError);
            Assert.StartsWith("~DUR:HAUS.TTF,", File.ReadAllText(temp.File("du.zpl")), StringComparison.Ordinal);
        }
        finally
        {
            PrinterFontStore.Directory = before;
        }
    }

    [Theory]
    [InlineData(new[] { "schrift-laden" }, "Schriftdatei")]
    [InlineData(new[] { "schrift-laden", "x.ttf" }, "genau ein Ziel")]
    [InlineData(new[] { "schrift-laden", "x.ttf", "--datei", "a", "--netzwerk", "b" }, "genau ein Ziel")]
    [InlineData(new[] { "schrift-laden", "x.ttf", "--befehl", "zz", "--datei", "a" }, "kein Befehl")]
    [InlineData(new[] { "schrift-laden", "x.ttf", "y.ttf" }, "zu viel")]
    [InlineData(new[] { "schrift-laden", "x.ttf", "--drucker", "Gibtsnicht" }, "Gibtsnicht")]
    [InlineData(new[] { "schrift-laden", "fehlt.ttf", "--datei", "a.zpl" }, "fehlt.ttf")]
    public void Schrift_laden_meldet_falsche_Aufrufe(string[] args, string expected)
    {
        using var temp = new TempFolder();
        var (code, _, error) = Run(temp, args);
        Assert.Equal(CommandLine.ExitError, code);
        Assert.Contains(expected, error, StringComparison.Ordinal);
    }

    [Fact]
    public void Schrift_laden_lehnt_Dateien_ab_die_keine_Schrift_sind()
    {
        using var temp = new TempFolder();
        File.WriteAllText(temp.File("text.ttf"), "kein Font");
        var (code, _, error) = Run(temp, "schrift-laden", temp.File("text.ttf"), "--datei", temp.File("out.zpl"));
        Assert.Equal(CommandLine.ExitError, code);
        Assert.Contains("TrueType", error, StringComparison.Ordinal);
        Assert.False(File.Exists(temp.File("out.zpl")));
    }
}
