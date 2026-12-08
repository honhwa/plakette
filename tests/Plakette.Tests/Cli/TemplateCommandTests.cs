// SPDX-License-Identifier: MIT
using System.Text;
using Plakette.Cli;
using Plakette.Core.Data;
using Plakette.Core.Format;
using Plakette.Core.Model;
using Plakette.Core.Platform;
using Plakette.Core.Resources;
using Plakette.Tests.TestSupport;

namespace Plakette.Tests.Cli;

/// <summary>1.5: <c>umwandeln --vorlage</c>/<c>convert --template</c> – die ZPL-Vorlage mit Feldern an der Befehlszeile.</summary>
public sealed class TemplateCommandTests : IDisposable
{
    private readonly TempFolder _temp = new();
    private readonly MemoryStream _stdout = new();

    public void Dispose()
    {
        _stdout.Dispose();
        _temp.Dispose();
    }

    private (int Code, string Out, string Err) Run(params string[] args)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        var context = new CliContext(output, error)
        {
            SettingsPath = _temp.File("einstellungen.json"),
            Platform = () => new UnsupportedPlatform(),
            Clock = new FixedClock(new DateTimeOffset(2026, 12, 8, 9, 0, 0, TimeSpan.Zero)),
            OpenStandardOutput = () => _stdout,
        };
        int code = CommandLine.Run(args, context);
        return (code, output.ToString(), error.ToString());
    }

    private string Label(PrinterLanguage language = PrinterLanguage.Zpl)
    {
        var document = new LabelDocument { Setup = new LabelSetup { WidthMm = 50, HeightMm = 20 } };
        document.PrimaryLabel.Name = "Artikel";
        if (language != PrinterLanguage.Zpl) document.Setup.Printer = new PrinterBinding { Language = language };
        document.Variables.Add(new PromptVariable { Name = "Artikelnummer", Prompt = "Artikel", DefaultValue = "4711", Required = true });
        document.Variables.Add(new CounterVariable { Name = "Lfd", Start = 1, Digits = 3 });
        document.Items.Add(new TextItem { Id = "t", X = 2, Y = 2, Content = "{Artikelnummer}", FontHeightMm = 3 });
        document.Items.Add(new TextItem { Id = "n", Name = "Nummer", X = 2, Y = 8, Content = "Nr. {Lfd}", FontHeightMm = 3 });
        var path = _temp.File("artikel.plakette");
        LabelFile.Save(LabelValidator.Normalize(document), path);
        return path;
    }

    [Theory]
    [InlineData("umwandeln", "--vorlage")]
    [InlineData("convert", "--template")]
    public void Vorlage_mit_Zuordnung_und_Hinweisen(string command, string option)
    {
        var output = _temp.File("artikel.zpl");
        var (code, stdout, stderr) = Run(command, Label(), output, option);
        Assert.True(code == CommandLine.ExitOk, stdout + stderr);
        string zpl = Encoding.UTF8.GetString(File.ReadAllBytes(output));
        Assert.StartsWith("^XA\n^DFR:ARTIKEL.ZPL^FS\n^CI28\n^FX plakette-template 1^FS\n^FX FN1 = Artikelnummer^FS\n", zpl, StringComparison.Ordinal);
        Assert.Contains("^FX FN11 = Nummer (Nr. {Lfd})^FS", zpl, StringComparison.Ordinal);
        Assert.Contains(string.Format(ExportStrings.Export_Template_Saved, 2, output), stdout, StringComparison.Ordinal);
        // Hinweise auf stderr, der Lauf gelingt trotzdem
        Assert.Contains(string.Format(ExportStrings.Export_Template_NoteCalculated, "Lfd"), stderr, StringComparison.Ordinal);
    }

    [Fact]
    public void Name_und_Speicher_wie_bei_speichern_und_nach_stdout()
    {
        var (code, output, stderr) = Run("convert", Label(), "-", "--template", "--store", "ART", "--storage", "E");
        Assert.True(code == CommandLine.ExitOk, output + stderr);
        string stdout = Encoding.UTF8.GetString(_stdout.ToArray());
        Assert.StartsWith("^XA\n^DFE:ART.ZPL^FS\n", stdout, StringComparison.Ordinal);
        Assert.Contains("XFE:ART.ZPL", stdout, StringComparison.Ordinal);
    }

    [Fact]
    public void Vorlage_mit_Abruf_oder_doppelt_ist_ein_Bedienfehler()
    {
        var label = Label();
        var (code, _, stderr) = Run("convert", label, _temp.File("a.zpl"), "--template", "--recall", "ART");
        Assert.Equal(CommandLine.ExitError, code);
        Assert.Contains(ExportStrings.Export_Cli_TemplateRecall, stderr, StringComparison.Ordinal);

        (code, _, _) = Run("convert", label, _temp.File("b.zpl"), "--template", "--vorlage");
        Assert.Equal(CommandLine.ExitError, code);

        // Nur umwandeln kennt die Option
        (code, _, _) = Run("print", label, "--file", _temp.File("c.zpl"), "--template");
        Assert.Equal(CommandLine.ExitError, code);
        Assert.False(File.Exists(_temp.File("c.zpl")));
    }

    [Fact]
    public void Andere_Druckersprache_wird_klar_gemeldet()
    {
        var output = _temp.File("x.zpl");
        var (code, _, stderr) = Run("convert", Label(PrinterLanguage.Epl2), output, "--template");
        Assert.Equal(CommandLine.ExitError, code);
        Assert.Contains("EPL2", stderr, StringComparison.Ordinal);
        Assert.False(File.Exists(output));

        (code, _, stderr) = Run("convert", Label(), output, "--template", "--printer-language", "tspl");
        Assert.Equal(CommandLine.ExitError, code);
        Assert.Contains("TSPL", stderr, StringComparison.Ordinal);
    }

    [Fact]
    public void Hilfe_nennt_die_Option()
    {
        var (code, stdout, _) = Run("--help");
        Assert.Equal(CommandLine.ExitOk, code);
        Assert.Contains("--vorlage", stdout, StringComparison.Ordinal);
    }
}
