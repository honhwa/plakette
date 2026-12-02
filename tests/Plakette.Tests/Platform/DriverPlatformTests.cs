// SPDX-License-Identifier: MIT
using System.Text;
using Plakette.Core.Devices;
using Plakette.Core.Printing.Languages.Raster;
using Plakette.Platform.Linux;
using SkiaSharp;

namespace Plakette.Tests.Platform;

/// <summary>B17: Rasterdruck und Treiberoptionen über CUPS, DEVMODE-Felder unter Windows (ohne echten Drucker).</summary>
public sealed class DriverPlatformTests
{
    private static RasterDocument Document(string? paper = null, bool duplex = false, string? driverData = null) => new()
    {
        JobName = "Etikett",
        PageWidthMm = 100,
        PageHeightMm = 50.5,
        Dpi = 203,
        PageCount = 1,
        Pages = Pages(),
        PaperName = paper,
        Duplex = duplex,
        DriverData = driverData,
        DriverDataFormat = driverData is null ? null : DriverDataFormats.CupsOptions,
    };

    private static IEnumerable<SKBitmap> Pages()
    {
        using var page = new SKBitmap(new SKImageInfo(20, 10, SKColorType.Bgra8888, SKAlphaType.Opaque));
        page.Erase(SKColors.White);
        yield return page;
    }

    [Fact]
    public void Rasterdruck_Argumente_fuer_lp()
    {
        var stored = CupsOutput.StoreOptions([new("InputSlot", "Tray2"), new("bad name", "x"), new("Resolution", "600dpi")]);
        var args = CupsOutput.RasterArguments("Laser", "Etikett 1", Document(driverData: stored), CupsOutput.StoredOptions(Document(driverData: stored)));
        Assert.Equal(["-d", "Laser", "-t", "Etikett 1", "-o", "media=Custom.100x50.5mm", "-o", "sides=one-sided", "-o", "print-scaling=none",
            "-o", "InputSlot=Tray2", "-o", "Resolution=600dpi"], args);
        var a4 = CupsOutput.RasterArguments("Laser", null, Document("A4", duplex: true), []);
        Assert.Contains("media=A4", a4);
        Assert.Contains("sides=two-sided-long-edge", a4);
    }

    [Fact]
    public void Treiberoptionen_aus_lpoptions()
    {
        var options = CupsOutput.ParseOptionList("PageSize/Media Size: Letter *A4 Legal\nResolution/Output Resolution: 150dpi *300dpi\nkaputt\n");
        Assert.Equal(2, options.Count);
        Assert.Equal(("PageSize", "Media Size", "A4", 3), (options[0].Key, options[0].Label, options[0].Current, options[0].Choices.Count));
        var values = CupsOutput.ParseOptionValues("copies=1 device-uri=socket://192.168.1.5:9100 printer-make-and-model='Generic ZPL Printer' x");
        Assert.Equal("socket://192.168.1.5:9100", values["device-uri"]);
        Assert.Equal("Generic ZPL Printer", values["printer-make-and-model"]);
        Assert.Equal([new KeyValuePair<string, string>("a", "1")], CupsOutput.ParseStored("a=1\nb c=2\n\nd"));
    }

    [Fact]
    public async Task Raster_geht_als_PDF_an_lp()
    {
        var runner = new Runner();
        var cups = new CupsPrinters("Linux", runner);
        await cups.PrintRasterAsync("Laser", Document(), CancellationToken.None);
        var call = Assert.Single(runner.Calls, c => c.File == "/usr/bin/lp");
        Assert.StartsWith("%PDF", Encoding.ASCII.GetString(call.Input!, 0, 4), StringComparison.Ordinal);
        Assert.Contains("print-scaling=none", call.Arguments);
        runner.Output = "printer-make-and-model='Office Laser' device-uri=ipp://x";
        var info = cups.DriverInfo("Laser");
        Assert.Equal("Office Laser", info!.DriverName);
        Assert.False(cups.HasDialog);
        await Assert.ThrowsAsync<IOException>(() => cups.PrintRasterAsync("-bad", Document(), CancellationToken.None));
    }

#if PLAKETTE_WINDOWS
    [Fact]
    public void DEVMODE_Papier_und_Duplex()
    {
        var devMode = new byte[220];
        BitConverter.TryWriteBytes(devMode.AsSpan(68, 2), (ushort)220);
        Plakette.Platform.Windows.DevModeFields.ApplyPaper(devMode, 100, 50, null);
        Assert.Equal(256, Plakette.Platform.Windows.DevModeFields.Get(devMode, 78));
        Assert.Equal(1000, Plakette.Platform.Windows.DevModeFields.Get(devMode, 82));
        Assert.Equal(500, Plakette.Platform.Windows.DevModeFields.Get(devMode, 80));
        Plakette.Platform.Windows.DevModeFields.ApplyPaper(devMode, 210, 297, "A4");
        Assert.Equal(9, Plakette.Platform.Windows.DevModeFields.Get(devMode, 78));
        Plakette.Platform.Windows.DevModeFields.ApplyDuplex(devMode, true);
        Assert.Equal(2, Plakette.Platform.Windows.DevModeFields.Get(devMode, 94));
        Assert.NotEqual(0u, BitConverter.ToUInt32(devMode, 72) & 0x1000);
    }

    [Fact]
    public void Windows_Treiberangaben_fuer_eine_fehlende_Warteschlange()
    {
        var printers = new Plakette.Platform.Windows.WindowsPrinters();
        Assert.Null(printers.DriverInfo("Plakette-gibt-es-nicht-" + Guid.NewGuid().ToString("N")));
        Assert.True(printers.HasDialog);
        Assert.Equal(DriverDataFormats.WindowsDevMode, printers.DriverDataFormat);
    }
#endif

    private sealed class Runner : ICommandRunner
    {
        public List<(string File, IReadOnlyList<string> Arguments, byte[]? Input)> Calls { get; } = [];

        public string Output { get; set; } = "";

        public string? FindExecutable(string name) => "/usr/bin/" + name;

        public Task<CommandResult> RunAsync(string fileName, IReadOnlyList<string> arguments, byte[]? standardInput, TimeSpan timeout, CancellationToken ct)
        {
            Calls.Add((fileName, arguments.ToArray(), standardInput));
            return Task.FromResult(new CommandResult(0, Output, ""));
        }
    }
}
