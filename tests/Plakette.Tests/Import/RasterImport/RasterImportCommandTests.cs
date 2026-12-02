// SPDX-License-Identifier: MIT
using Plakette.Cli;
using Plakette.Core.Data;
using Plakette.Core.Extensibility;
using Plakette.Core.Format;
using Plakette.Core.Import.Raster;
using Plakette.Core.Model;
using Plakette.Core.Platform;
using Plakette.Core.Printing;
using Plakette.Core.Printing.Languages;
using Plakette.Tests.TestSupport;

namespace Plakette.Tests.Import.RasterImport;

/// <summary>Spezifikation §7 C18c: <c>import</c> von Brother-Rasterdaten und Bildern über die Befehlszeile.</summary>
public sealed class RasterImportCommandTests : IDisposable
{
    private readonly TempFolder _temp = new();

    private static readonly ModuleCatalog s_modules = Modules();

    private static ModuleCatalog Modules()
    {
        // Die eingebauten Importer wie nach dem Start (Program.cs), ohne den Katalog des Prozesses zu ändern
        var catalog = new ModuleCatalog();
        Core.Import.Zpl.ZplImporter.Register(catalog);
        BrotherRasterImporter.Register(catalog);
        ImageFileImporter.Register(catalog);
        return catalog;
    }

    public void Dispose() => _temp.Dispose();

    private (int Code, string Out, string Err) Run(params string[] args)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        var context = new CliContext(output, error)
        {
            SettingsPath = _temp.File("einstellungen.json"),
            Platform = () => new UnsupportedPlatform(),
            Clock = new FixedClock(new DateTimeOffset(2026, 12, 2, 9, 0, 0, TimeSpan.Zero)),
            Modules = () => s_modules,
        };
        var code = CommandLine.Run(args, context);
        return (code, output.ToString(), error.ToString());
    }

    [Fact]
    public void Import_von_QL_Rasterdaten_schreibt_ein_Etikett_mit_Bindung_und_Medium()
    {
        var item = LanguageCases.Get("brotherQl", "diecut29x90");
        var bytes = PrinterLanguages.WriteJob(item.Job(), new FixedClock(new DateTimeOffset(2026, 12, 2, 9, 0, 0, TimeSpan.Zero)), PrinterLanguage.BrotherQl);
        File.WriteAllBytes(_temp.File("versand.bin"), bytes);
        var (code, _, error) = Run("importieren", _temp.File("versand.bin"));
        Assert.Equal(CommandLine.ExitOk, code);
        Assert.Equal("", error);
        var doc = LabelFile.Load(_temp.File("versand.plakette"));
        Assert.Equal(PrinterLanguage.BrotherQl, doc.Setup.Printer!.Language);
        Assert.Equal((29.0, 90.0), (doc.Setup.WidthMm, doc.Setup.HeightMm));
        // Gespeichert und wieder geladen druckt das Etikett dieselben Bytes
        Assert.Equal(bytes, PrinterLanguages.WriteJob(new PrintJob(doc, 1, 1, new Dictionary<string, string>(), new Dictionary<string, long>()),
            new FixedClock(new DateTimeOffset(2026, 12, 2, 9, 0, 0, TimeSpan.Zero)), PrinterLanguage.BrotherQl));
    }

    [Fact]
    public void Import_eines_Bildes_mit_Aufloesung_aus_der_Option()
    {
        using var bitmap = new SkiaSharp.SKBitmap(406, 203);
        bitmap.Erase(SkiaSharp.SKColors.White);
        using var image = SkiaSharp.SKImage.FromBitmap(bitmap);
        File.WriteAllBytes(_temp.File("logo.png"), image.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100).ToArray());
        var (code, _, error) = Run("import", _temp.File("logo.png"), "--dpi", "203");
        Assert.Equal(CommandLine.ExitOk, code);
        Assert.Equal("", error);
        var doc = LabelFile.Load(_temp.File("logo.plakette"));
        Assert.Equal((50.8, 25.4, 203), (doc.Setup.WidthMm, doc.Setup.HeightMm, doc.Setup.Dpi));
        Assert.Single(doc.Items.OfType<ImageItem>());
    }
}
