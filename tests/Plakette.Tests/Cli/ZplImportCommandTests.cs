// SPDX-License-Identifier: MIT
using System.Net;
using System.Net.Sockets;
using Plakette.Cli;
using Plakette.Core.Data;
using Plakette.Core.Format;
using Plakette.Core.Import.Zpl;
using Plakette.Core.Model;
using Plakette.Core.Platform;
using Plakette.Tests.TestSupport;

namespace Plakette.Tests.Cli;

/// <summary>B12: Befehle <c>importieren</c>/<c>import</c> und <c>mitschneiden</c>/<c>capture</c>.</summary>
public sealed class ZplImportCommandTests : IDisposable
{
    private readonly TempFolder _temp = new();

    private static readonly Core.Extensibility.ModuleCatalog s_modules = Modules();

    private static Core.Extensibility.ModuleCatalog Modules()
    {
        var catalog = new Core.Extensibility.ModuleCatalog();
        ZplImporter.Register(catalog);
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
            Clock = new FixedClock(new DateTimeOffset(2026, 11, 28, 9, 0, 0, TimeSpan.Zero)),
            // Der eingebaute Import wie nach dem Start (Program.cs), ohne den Katalog des Prozesses zu ändern
            Modules = () => s_modules,
        };
        var code = CommandLine.Run(args, context);
        return (code, output.ToString(), error.ToString());
    }

    [Fact]
    public void Import_schreibt_ein_Etikett_neben_die_Datei_und_meldet_den_Bericht()
    {
        var source = _temp.File("versand.zpl");
        File.WriteAllText(source, "^XA^PW400^LL200^FO10,10^A0N,30,30^FDVersand^FS^JUS^QQ1^XZ^XA^FO1,1^A0N,30,30^FDzwei^FS^XZ");
        var (code, output, error) = Run("importieren", source, "--dpi", "300");
        Assert.Equal(CommandLine.ExitOk, code);
        Assert.Equal("", error);
        var target = _temp.File("versand.plakette");
        Assert.True(File.Exists(target));
        var doc = LabelFile.Load(target);
        Assert.Equal(2, doc.Labels.Count);
        Assert.Equal(300, doc.Setup.Dpi);
        Assert.Contains("^JU", output, StringComparison.Ordinal);
        Assert.Contains("^QQ1", output, StringComparison.Ordinal);
        Assert.DoesNotContain("Versand“", output, StringComparison.Ordinal);
        Assert.Contains("2 Etikett(en)", output, StringComparison.Ordinal);

        // Ziel vorhanden: nur mit --ueberschreiben; --bericht zeigt auch Übernommenes; --etikett wählt eins
        Assert.Equal(CommandLine.ExitError, Run("import", source).Code);
        var (again, all, _) = Run("import", source, "--overwrite", "--report", "--label", "2", "-o", _temp.File("zwei"));
        Assert.Equal(CommandLine.ExitOk, again);
        Assert.Contains("„zwei“", all, StringComparison.Ordinal);
        Assert.Single(LabelFile.Load(_temp.File("zwei.plakette")).Labels);
    }

    [Fact]
    public void Import_mit_falschen_Angaben_endet_mit_Fehler()
    {
        var source = _temp.File("a.zpl");
        File.WriteAllText(source, "^XA^FO1,1^A0N,30,30^FDx^FS^XZ");
        Assert.Equal(CommandLine.ExitError, Run("importieren").Code);
        Assert.Equal(CommandLine.ExitError, Run("importieren", source, "a.plakette", "b.plakette").Code);
        Assert.Equal(CommandLine.ExitError, Run("importieren", source, "--zauber").Code);
        Assert.Equal(CommandLine.ExitError, Run("importieren", source, "--dpi").Code);
        var (code, _, error) = Run("importieren", source, "--dpi", "150");
        Assert.Equal(CommandLine.ExitError, code);
        Assert.Contains("150", error, StringComparison.Ordinal);
        Assert.Equal(CommandLine.ExitError, Run("importieren", _temp.File("fehlt.zpl")).Code);
        var leer = _temp.File("leer.zpl");
        File.WriteAllText(leer, "keine Befehle");
        Assert.Equal(CommandLine.ExitError, Run("importieren", leer).Code);
    }

    [Fact]
    public void Hilfe_nennt_beide_Befehle()
    {
        var (code, output, _) = Run("importieren", "--hilfe");
        Assert.Equal(CommandLine.ExitOk, code);
        Assert.Contains("mitschneiden", output, StringComparison.Ordinal);
        Assert.Contains("importieren", Run("--hilfe").Out, StringComparison.Ordinal);
        Assert.Equal(CommandLine.ExitError, Run("mitschneiden", "--port", "abc").Code);
        Assert.Equal(CommandLine.ExitError, Run("mitschneiden", "--weiterleiten", "drucker:99999").Code);
        Assert.Equal(CommandLine.ExitError, Run("mitschneiden", "--anzahl", "0").Code);
        // SEC-016: Brücke im Netz nur mit erlaubten Absendern
        Assert.Equal(CommandLine.ExitError, Run("mitschneiden", "--netz", "--weiterleiten", "127.0.0.1:9", "--port", "0").Code);
        Assert.Equal(CommandLine.ExitError, Run("mitschneiden", "--absender", "drucker").Code);
    }

    [Fact]
    public async Task Mitschnitt_schreibt_die_Druckdaten_und_importiert_sie()
    {
        var file = _temp.File("mitschnitt.zpl");
        var listening = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        ZplImportCommand.Listening = port => listening.TrySetResult(port);
        try
        {
            var run = Task.Run(() => Run("mitschneiden", "--port", "0", "--ausgabe", file, "--importieren"));
            int port = await listening.Task.WaitAsync(TimeSpan.FromSeconds(20));
            using (var client = new TcpClient())
            {
                await client.ConnectAsync(IPAddress.Loopback, port);
                await client.GetStream().WriteAsync("^XA^PW400^LL200^FO10,10^A0N,30,30^FDAlt^FS^XZ"u8.ToArray());
            }
            var (code, output, error) = await run.WaitAsync(TimeSpan.FromSeconds(30));
            Assert.Equal(CommandLine.ExitOk, code);
            Assert.Equal("", error);
            Assert.Contains("127.0.0.1", output, StringComparison.Ordinal);
            Assert.True(File.Exists(file));
            var doc = LabelFile.Load(_temp.File("mitschnitt.plakette"));
            Assert.Equal("Alt", ((TextItem)doc.Items[0]).Content);
        }
        finally
        {
            ZplImportCommand.Listening = null;
        }
    }
}
