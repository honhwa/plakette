// SPDX-License-Identifier: MIT
using System.Text;
using System.Text.Json.Nodes;
using Plakette.Cli;
using Plakette.Core.Data;
using Plakette.Core.Format;
using Plakette.Core.Model;
using Plakette.Core.Platform;
using Plakette.Tests.Ai;
using Plakette.Tests.TestSupport;
using static Plakette.Tests.Import.PrinterCode.PrinterCodeImportSupport;

namespace Plakette.Tests.Import.PrinterCode;

/// <summary>
/// Spezifikation §7 C18 (Grundsatz): Der Import steht überall bereit, wo heute ZPL importiert wird – hier die Befehlszeile
/// (<c>import</c>, <c>convert --batch</c>) und das MCP-Werkzeug <c>label_import</c> mit <c>format</c>.
/// </summary>
public sealed class PrinterCodeEverywhereTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose() => _temp.Dispose();

    private (int Code, string Out, string Err) Run(params string[] args)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        var catalog = AllImporters();
        var context = new CliContext(output, error)
        {
            SettingsPath = _temp.File("einstellungen.json"),
            Platform = () => new UnsupportedPlatform(),
            Clock = new FixedClock(new DateTimeOffset(2026, 12, 2, 9, 0, 0, TimeSpan.Zero)),
            Modules = () => catalog,
        };
        var code = CommandLine.Run(args, context);
        return (code, output.ToString(), error.ToString());
    }

    [Fact]
    public void Befehlszeile_importiert_und_wandelt_im_Stapel()
    {
        var source = _temp.File("versand.dpl");
        File.WriteAllBytes(source, Bytes("{STX}L{CR}1911A1000200010Versand{CR}E{CR}"));
        var (code, _, error) = Run("import", source, "--dpi", "300");
        Assert.Equal(CommandLine.ExitOk, code);
        Assert.Equal("", error);
        var doc = LabelFile.Load(_temp.File("versand.plakette"));
        Assert.Equal((300, PrinterLanguage.Dpl), (doc.Setup.Dpi, doc.Setup.Printer!.Language));

        var input = Directory.CreateDirectory(_temp.File("ein")).FullName;
        File.WriteAllBytes(Path.Combine(input, "a.prn"), Bytes("{ESC}A{ESC}H0010{ESC}V0010{ESC}XMA{ESC}Q1{ESC}Z"));
        File.WriteAllText(Path.Combine(input, "b.txt"), "m m\r\nJ\r\nS l1;0,0,20,23,40\r\nT 2,10,0,3,4;B\r\nA 1\r\n", Encoding.ASCII);
        var (batch, _, batchError) = Run("convert", "--batch", input, "-o", _temp.File("aus"));
        Assert.Equal(CommandLine.ExitOk, batch);
        Assert.Equal("", batchError);
        Assert.Equal(PrinterLanguage.Sbpl, LabelFile.Load(_temp.File(Path.Combine("aus", "a.plakette"))).Setup.Printer!.Language);
        Assert.Equal(PrinterLanguage.Jscript, LabelFile.Load(_temp.File(Path.Combine("aus", "b.plakette"))).Setup.Printer!.Language);
    }

    [Fact]
    public async Task MCP_label_import_mit_Format()
    {
        await using var host = await McpTestHost.StartAsync(modules: AllImporters());
        var file = Path.Combine(host.Output, "etikett.sbpl");
        File.WriteAllBytes(file, Bytes("{ESC}A{ESC}H0010{ESC}V0010{ESC}XMHallo{ESC}Q1{ESC}Z"));
        var result = await host.CallAsync("label_import", new { path = file, format = "sbpl" });
        Assert.True(result.IsError != true, McpTestHost.Text(result));
        Assert.Equal("sbpl", (string?)JsonNode.Parse(McpTestHost.Text(result))!["importer"]);
        var wrong = await host.CallAsync("label_import", new { path = file, format = "jscript" });
        Assert.True(wrong.IsError);
    }
}
