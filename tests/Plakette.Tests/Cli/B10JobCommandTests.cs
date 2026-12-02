// SPDX-License-Identifier: MIT
using System.Net;
using System.Net.Sockets;
using System.Text;
using Plakette.Cli;
using Plakette.Core.Data;
using Plakette.Core.Format;
using Plakette.Core.Model;
using Plakette.Tests.TestSupport;

namespace Plakette.Tests.Cli;

/// <summary>B10: Optionen des Auftrags auf der Befehlszeile und der Befehl <c>status</c>.</summary>
public sealed class B10JobCommandTests : IDisposable
{
    private static readonly IClock Clock = new FixedClock(new DateTimeOffset(2026, 11, 28, 8, 0, 0, TimeSpan.Zero));

    private readonly TempFolder _temp = new();

    public void Dispose() => _temp.Dispose();

    private (int Code, string Out, string Err) Run(params string[] args)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        var context = new CliContext(output, error) { SettingsPath = _temp.File("einstellungen.json"), Clock = Clock };
        var code = CommandLine.Run(args, context);
        return (code, output.ToString(), error.ToString());
    }

    private string Label(Action<LabelDocument>? change = null)
    {
        var doc = new LabelDocument { Items = [new TextItem { Id = "t", Content = "{Kunde} {Nr}", X = 2, Y = 2, FontHeightMm = 3 }] };
        doc.Variables.Add(new PromptVariable { Name = "Kunde", DefaultValue = "Muster" });
        doc.Variables.Add(new CounterVariable { Name = "Nr", Start = 1, Maximum = "5" });
        change?.Invoke(doc);
        var path = _temp.File("etikett.plakette");
        LabelFile.Save(doc, path);
        return path;
    }

    [Fact]
    public void Saetze_Seiten_und_Druckmodus_nur_fuer_diesen_Auftrag()
    {
        var path = Label(d => d.Setup.Layout.Columns = 2);
        var output = _temp.File("a.zpl");
        var (code, _, err) = Run("umwandeln", path, output, "--seiten", "2", "--druckmodus", "abziehen", "--schwaerzung", "12");
        Assert.True(code == CommandLine.ExitOk, err);
        string zpl = File.ReadAllText(output);
        Assert.StartsWith("~SD12", zpl, StringComparison.Ordinal);
        Assert.Contains("^MMP", zpl, StringComparison.Ordinal);
        // Zwei Seiten zu je zwei Plätzen: vier Etiketten
        Assert.Contains("Muster 4", zpl, StringComparison.Ordinal);
        Assert.DoesNotContain("Muster 5", zpl, StringComparison.Ordinal);
        Assert.Contains("4", err, StringComparison.Ordinal);
    }

    [Fact]
    public void Unbegrenzt_bis_zur_Zaehlergrenze()
    {
        var output = _temp.File("u.zpl");
        var (code, _, err) = Run("convert", Label(), output, "--unlimited");
        Assert.True(code == CommandLine.ExitOk, err);
        string zpl = File.ReadAllText(output);
        Assert.Contains("Muster 5", zpl, StringComparison.Ordinal);
        Assert.Equal(5, zpl.Split("^XA").Length - 1);
    }

    [Fact]
    public void Store_und_Recall_auf_der_Befehlszeile()
    {
        var path = Label();
        var stored = _temp.File("s.zpl");
        Assert.Equal(CommandLine.ExitOk, Run("umwandeln", path, stored, "--speichern", "kunde", "--speicherort", "E").Code);
        Assert.Contains("^DFE:KUNDE.ZPL^FS", File.ReadAllText(stored), StringComparison.Ordinal);
        var recalled = _temp.File("r.zpl");
        Assert.Equal(CommandLine.ExitOk, Run("umwandeln", path, recalled, "--abrufen", "KUNDE", "--speicherort", "E", "--menge", "2").Code);
        Assert.Contains("^XFE:KUNDE.ZPL^FS", File.ReadAllText(recalled), StringComparison.Ordinal);
        var (code, _, err) = Run("umwandeln", path, recalled, "--speichern", "zu lang für einen namen");
        Assert.Equal(CommandLine.ExitError, code);
        Assert.Contains("Formatname", err, StringComparison.Ordinal);
    }

    [Fact]
    public void Werte_aus_Datei_Testdruck_und_Anhaengen()
    {
        var path = Label();
        var values = _temp.File("werte.values");
        File.WriteAllText(values, "Kunde=Meier\nUnbekannt=1\n");
        var output = _temp.File("w.zpl");
        var (code, _, err) = Run("umwandeln", path, output, "--werte", values, "--test");
        Assert.True(code == CommandLine.ExitOk, err);
        Assert.Contains("Meier 1", File.ReadAllText(output), StringComparison.Ordinal);
        Assert.Contains("Unbekannt", err, StringComparison.Ordinal);
        Assert.Equal(CommandLine.ExitOk, Run("umwandeln", path, output, "--var", "Kunde=Neu", "--werte", values, "--anhaengen").Code);
        string both = File.ReadAllText(output);
        Assert.Contains("Meier 1", both, StringComparison.Ordinal);
        Assert.Contains("Neu 1", both, StringComparison.Ordinal);
    }

    [Fact]
    public void Alle_Etiketten_der_Datei()
    {
        var path = Label(d =>
        {
            var second = new LabelDefinition { Id = "zwei" };
            second.MainPage.Items.Add(new TextItem { Id = "z", Content = "Zweites", FontHeightMm = 3 });
            d.Labels.Add(second);
        });
        var output = _temp.File("alle.zpl");
        Assert.Equal(CommandLine.ExitOk, Run("umwandeln", path, output, "--etikett", "alle").Code);
        string zpl = File.ReadAllText(output);
        Assert.Contains("Muster 1", zpl, StringComparison.Ordinal);
        Assert.Contains("Zweites", zpl, StringComparison.Ordinal);
        var only = _temp.File("zwei.zpl");
        Assert.Equal(CommandLine.ExitOk, Run("umwandeln", path, only, "--etikett", "2").Code);
        Assert.DoesNotContain("Muster", File.ReadAllText(only), StringComparison.Ordinal);
        Assert.Equal(CommandLine.ExitError, Run("umwandeln", path, only, "--etikett", "3").Code);
    }

    [Theory]
    [InlineData("--sets", "0")]
    [InlineData("--druckmodus", "bunt")]
    [InlineData("--speicherort", "X")]
    [InlineData("--schwaerzung", "31")]
    public void Falsche_Werte_sind_Aufruffehler(string option, string value)
    {
        var (code, _, err) = Run("umwandeln", Label(), _temp.File("x.zpl"), option, value);
        Assert.Equal(CommandLine.ExitError, code);
        Assert.Contains(option, err, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Status_im_Stil_eines_Ueberwachungs_Plugins()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var server = Task.Run(async () =>
        {
            using var client = await listener.AcceptTcpClientAsync();
            var stream = client.GetStream();
            var buffer = new byte[64];
            Assert.True(await stream.ReadAsync(buffer) > 0);
            await stream.WriteAsync(Encoding.ASCII.GetBytes("\u0002030,1,0,1245,000,0,0,0,000,0,0,0\u0003\r\n\u0002001,0,0,0,0,2,4,0,00000000,1,000\u0003\r\n\u00021234,0\u0003\r\n"));
            // ~HQES gleich beantworten: der Befehl wartet sonst bis zur Frist
            Assert.True(await stream.ReadAsync(buffer) > 0);
            await stream.WriteAsync(Encoding.ASCII.GetBytes("\u0002ERRORS: 0 00000000 00000000\r\nWARNINGS: 0 00000000 00000000\r\n\u0003"));
        });
        var (code, output, _) = Run("status", $"127.0.0.1:{port}");
        Assert.Equal(2, code);
        Assert.StartsWith("KRITISCH – Material aus", output, StringComparison.Ordinal);
        await server;
        Assert.Equal(CommandLine.ExitError, Run("status").Code);
    }
}
