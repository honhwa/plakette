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

namespace Plakette.Tests.Printing.Languages.BrotherQl;

/// <summary>
/// Spezifikation 0.3 §7 C4 mit §7 C1 Nr. 8: <c>umwandeln</c> schreibt ein an Brother QL gebundenes Etikett als QL-Raster, auch
/// mit <c>--druckersprache brotherQl</c>; was Brother QL nicht druckt, endet mit der Meldung aus <c>QlRasterStrings</c>.
/// </summary>
public sealed class BrotherQlCommandLineTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 8, 0, 0, TimeSpan.Zero);
    private readonly TempFolder _temp = new();

    public void Dispose() => _temp.Dispose();

    private string Save(LabelDocument document, out LabelDocument loaded)
    {
        var path = _temp.File("etikett.plakette");
        LabelFile.Save(document, path);
        loaded = LabelFile.Load(path);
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

    private static byte[] Expected(LabelDocument document) =>
        PrinterLanguages.WriteJob(new PrintJob(document, 1, 1, new Dictionary<string, string>(), new Dictionary<string, long>()), new FixedClock(Now), PrinterLanguage.BrotherQl);

    [Fact]
    public void Umwandeln_eines_QL_Etiketts_schreibt_QL_Raster()
    {
        var label = Save(C4Documents.Ql(62, 29, MediaType.Continuous), out var document);
        var target = _temp.File("etikett.bin");
        var (code, _, error) = Run("umwandeln", label, target);
        Assert.True(code == CommandLine.ExitOk, error);
        Assert.Equal(Expected(document), File.ReadAllBytes(target));
    }

    [Fact]
    public void Umwandeln_mit_Druckersprache_brotherQl()
    {
        // Ein ZPL-gebundenes Etikett in Größe und Auflösung eines QL-Mediums
        var source = C4Documents.Ql(29, 90, MediaType.Gap);
        source.Setup.Printer = null;
        var label = Save(source, out var document);
        var target = _temp.File("umgewandelt.bin");
        var (code, _, error) = Run("convert", label, target, "--printer-language", "brotherql");
        Assert.True(code == CommandLine.ExitOk, error);
        document.Setup.Printer = new PrinterBinding { Language = PrinterLanguage.BrotherQl };
        Assert.Equal(Expected(document), File.ReadAllBytes(target));
    }

    [Fact]
    public void Umwandeln_eines_Formats_das_es_nicht_gibt_endet_mit_der_Meldung()
    {
        var source = C4Documents.Ql(62, 29, MediaType.Continuous);
        source.Setup.Dpi = 203;
        var label = Save(source, out _);
        var target = _temp.File("nichts.bin");
        var (code, _, error) = Run("umwandeln", label, target);
        Assert.NotEqual(CommandLine.ExitOk, code);
        Assert.False(File.Exists(target));
        var reason = string.Format(System.Globalization.CultureInfo.CurrentCulture, QlRasterStrings.QlRaster_Reason_Dpi, 300, 203);
        Assert.Contains(reason, error, StringComparison.Ordinal);
    }
}
