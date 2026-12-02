// SPDX-License-Identifier: MIT
using System.Net;
using System.Net.Sockets;
using System.Text;
using Plakette.Cli;
using Plakette.Core.Data;
using Plakette.Core.Devices;
using Plakette.Core.Format;
using Plakette.Core.Model;
using Plakette.Core.Platform;
using Plakette.Tests.TestSupport;

namespace Plakette.Tests.Cli;

/// <summary>
/// Zusammenführung B10/B14/B17/B19: <c>ablegen</c>/<c>store</c> mit <c>--pruefen</c>, <c>drucken --gespeichert</c> und
/// <c>nachdrucken</c>/<c>reprint</c> (Kapitel 14 IC-563, IC-564, IC-565, IC-571).
/// </summary>
public sealed class StoreCommandTests : IDisposable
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
            Platform = () => new UnsupportedPlatform(),
            Clock = new FixedClock(new DateTimeOffset(2026, 11, 28, 9, 0, 0, TimeSpan.Zero)),
        };
        int code = CommandLine.Run(args, context);
        return (code, output.ToString(), error.ToString());
    }

    private string Label()
    {
        var document = new LabelDocument { Setup = new LabelSetup { WidthMm = 50, HeightMm = 20 } };
        document.Variables.Add(new PromptVariable { Name = "Artikel", Prompt = "Artikel", DefaultValue = "4711" });
        document.Items.Add(new TextItem { Id = "t", X = 2, Y = 2, Content = "{Artikel}", FontHeightMm = 3 });
        var path = _temp.File("artikel.plakette");
        LabelFile.Save(LabelValidator.Normalize(document), path);
        return path;
    }

    [Fact]
    public async Task Ablegen_mit_Pruefen_legt_das_Format_ab_und_findet_es_im_Verzeichnis()
    {
        var label = Label();
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var received = new StringBuilder();
        var server = Task.Run(async () =>
        {
            // 1. Verbindung: der Auftrag (^DF); 2. Verbindung: die Verzeichnisabfrage (^HW)
            using (var job = await listener.AcceptTcpClientAsync())
            {
                var buffer = new byte[65536];
                int read;
                while ((read = await job.GetStream().ReadAsync(buffer)) > 0) received.Append(Encoding.UTF8.GetString(buffer, 0, read));
            }
            using var query = await listener.AcceptTcpClientAsync();
            var stream = query.GetStream();
            var request = new byte[256];
            Assert.True(await stream.ReadAsync(request) > 0);
            await stream.WriteAsync(Encoding.ASCII.GetBytes("\u0002\r\n- DIR R:*.*\r\n*R:ARTIKEL.ZPL      312\r\n  1048576 bytes free R:RAM\r\n\u0003"));
            await Task.Delay(200);
        });

        var (code, output, error) = Run("ablegen", label, "--name", "ARTIKEL", "--speicherort", "R", "--netzwerk", "127.0.0.1:" + port, "--pruefen", "--ohne-status");
        await server.WaitAsync(TimeSpan.FromSeconds(30));

        Assert.True(code == CommandLine.ExitOk, output + error);
        Assert.Contains("^DFR:ARTIKEL.ZPL", received.ToString(), StringComparison.Ordinal);
        Assert.Contains("R:ARTIKEL.ZPL", output, StringComparison.Ordinal);
    }

    [Fact]
    public void Verzeichnis_ohne_das_Format_und_ohne_Namen()
    {
        Assert.True(PrinterQuery.ListsFile("*E:VERSAND.ZPL  100\r\n", "E:VERSAND.ZPL"));
        Assert.False(PrinterQuery.ListsFile("*E:ANDERS.ZPL  100\r\n", "E:VERSAND.ZPL"));
        Assert.Equal(CommandLine.ExitError, Run("ablegen", Label()).Code);
        // --pruefen braucht einen Netzwerkdrucker
        var (code, _, error) = Run("store", Label(), "--name", "A", "--file", _temp.File("a.zpl"), "--verify");
        Assert.Equal(CommandLine.ExitError, code);
        Assert.NotEqual("", error);
        Assert.Contains("^DFR:A.ZPL", File.ReadAllText(_temp.File("a.zpl")), StringComparison.Ordinal);
    }

    [Fact]
    public void Store_und_Recall_nur_mit_erlaubtem_Speichern_im_Drucker()
    {
        // Einstellung bzw. Richtlinie devices.allowStore gilt auch auf der Befehlszeile
        var label = Label();
        Core.Settings.SettingsStore.Save(new Core.Settings.PlaketteSettings { AllowStoreInPrinter = false }, _temp.File("einstellungen.json"));
        Assert.Equal(CommandLine.ExitError, Run("ablegen", label, "--name", "A", "--file", _temp.File("s.zpl")).Code);
        Assert.False(File.Exists(_temp.File("s.zpl")));
        Assert.Equal(CommandLine.ExitError, Run("umwandeln", label, _temp.File("r.zpl"), "--stored", "A").Code);
        Assert.Equal(CommandLine.ExitOk, Run("umwandeln", label, _temp.File("n.zpl")).Code);
    }

    [Fact]
    public void Drucken_gespeichert_ruft_das_Format_ab_und_reprint_ist_protokoll_nachdrucken()
    {
        var label = Label();
        var target = _temp.File("abruf.zpl");
        Assert.Equal(CommandLine.ExitOk, Run("umwandeln", label, target, "--stored", "ARTIKEL").Code);
        Assert.Contains("^XFR:ARTIKEL.ZPL", File.ReadAllText(target), StringComparison.Ordinal);
        var (code, output, _) = Run("reprint", "--hilfe");
        Assert.Equal(CommandLine.ExitOk, code);
        Assert.Contains("reprint", output, StringComparison.Ordinal);
        // Ein unbekannter Eintrag ist ein Fehler wie bei protokoll nachdrucken
        Assert.NotEqual(CommandLine.ExitOk, Run("nachdrucken", "unbekannt").Code);
    }
}

/// <summary>Zusammenführung B14/B19: ein Nur-lesen-Modus (setzt für den Lauf den Monitor des Prozesses, darum nicht parallel).</summary>
[Collection(Production.ProductionCollection.Name)]
public sealed class ReadOnlyModeTests : IDisposable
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
            Platform = () => new UnsupportedPlatform(),
            Clock = new FixedClock(new DateTimeOffset(2026, 11, 28, 9, 0, 0, TimeSpan.Zero)),
        };
        int code = CommandLine.Run(args, context);
        return (code, output.ToString(), error.ToString());
    }

    private string Label()
    {
        var document = new LabelDocument { Setup = new LabelSetup { WidthMm = 50, HeightMm = 20 } };
        document.Items.Add(new TextItem { Id = "t", X = 2, Y = 2, Content = "Text", FontHeightMm = 3 });
        var path = _temp.File("nur.plakette");
        LabelFile.Save(LabelValidator.Normalize(document), path);
        return path;
    }

    [Fact]
    public void Betriebsart_nur_lesen_ist_derselbe_Modus_wie_nur_lesen_beim_Druck()
    {
        // Zusammenführung B14/B19: ein Nur-lesen-Modus – nichts geht an einen Drucker, „umwandeln“ bleibt
        var label = Label();
        Core.Settings.SettingsStore.Save(new Core.Settings.PlaketteSettings { OperatorMode = Core.Library.OperatorMode.ReadOnly }, _temp.File("einstellungen.json"));
        var target = _temp.File("gedruckt.zpl");
        var (code, _, error) = Run("drucken", label, "--datei", target);
        Assert.NotEqual(CommandLine.ExitOk, code);
        Assert.False(File.Exists(target));
        Assert.NotEqual("", error);
        Assert.Equal(CommandLine.ExitOk, Run("umwandeln", label, _temp.File("nur.zpl")).Code);
    }
}
