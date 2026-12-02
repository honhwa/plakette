// SPDX-License-Identifier: MIT
using System.Net;
using System.Net.Sockets;
using System.Text;
using Plakette.Cli;
using Plakette.Core.Data;
using Plakette.Core.Devices.Serial;
using Plakette.Core.Format;
using Plakette.Core.Model;
using Plakette.Tests.TestSupport;

namespace Plakette.Tests.Cli;

/// <summary>B17: Befehle drucker-suchen und drucker-abfragen, serielle Eingabe vor „drucken“, Umwandeln in andere Sprachen.</summary>
public sealed class DeviceCommandTests
{
    private static (int Exit, string Output, string Error) Run(TempFolder temp, params string[] args)
    {
        var output = new StringWriter();
        var error = new StringWriter();
        int exit = CommandLine.Run(args, new CliContext(output, error) { SettingsPath = temp.File("einstellungen.json") });
        return (exit, output.ToString(), error.ToString());
    }

    [Fact]
    public void Hilfe_nennt_die_Befehle()
    {
        using var temp = new TempFolder();
        var (exit, output, _) = Run(temp, "drucker-suchen", "--hilfe");
        Assert.Equal(CommandLine.ExitOk, exit);
        Assert.Contains("drucker-abfragen", output, StringComparison.Ordinal);
        Assert.Contains("discover-printers", CommandLine.HelpText(), StringComparison.Ordinal);
    }

    [Fact]
    public void Allgemeine_Hilfe_nennt_mcp_und_mcp_anleitung()
    {
        // Spezifikation 0.3 §6.1 (C13): die Betriebsart mcp und mcp --anleitung stehen in --hilfe
        var help = CommandLine.HelpText().Replace("\r\n", "\n", StringComparison.Ordinal);
        Assert.Contains(CommandLine.CommandName + " mcp\n", help, StringComparison.Ordinal);
        Assert.Contains("mcp --", help, StringComparison.Ordinal);
        Assert.Contains("--anleitung", help, StringComparison.Ordinal);
    }

    [Fact]
    public void Abfrage_ohne_Ziel_ist_ein_Aufruffehler()
    {
        using var temp = new TempFolder();
        Assert.Equal(CommandLine.ExitError, Run(temp, "drucker-abfragen").Exit);
        Assert.Equal(CommandLine.ExitError, Run(temp, "drucker-suchen", "--unbekannt").Exit);
    }

    [Fact]
    public void Abfrage_eines_ZPL_Druckers()
    {
        using var temp = new TempFolder();
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        _ = Task.Run(async () =>
        {
            for (int i = 0; i < 3; i++)
            {
                using var client = await listener.AcceptTcpClientAsync();
                var stream = client.GetStream();
                var buffer = new byte[256];
                int n = await stream.ReadAsync(buffer);
                var request = Encoding.ASCII.GetString(buffer, 0, n);
                var answer = request == "~HI" ? "\u0002CLI-TEST,V2,12,2048KB\u0003" : request == "~HS" ? "" : "";
                await stream.WriteAsync(Encoding.ASCII.GetBytes(answer));
            }
        });
        var (exit, output, _) = Run(temp, "drucker-abfragen", $"127.0.0.1:{port}");
        Assert.Equal(CommandLine.ExitOk, exit);
        Assert.Contains("CLI-TEST", output, StringComparison.Ordinal);
        Assert.Contains("300", output, StringComparison.Ordinal);
    }

    [Fact]
    public void Abfrage_eines_JScript_Druckers_ist_Erfolg_und_zeigt_die_Detailanzeige()
    {
        // Spezifikation 0.3 §4.5, §7 C2: ESC s (Handbuch 2.19), danach ESC z (2.25); Simulator nur auf 127.0.0.1
        using var temp = new TempFolder();
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var requests = new List<string>();
        _ = Task.Run(async () =>
        {
            for (int i = 0; i < 2; i++)
            {
                using var client = await listener.AcceptTcpClientAsync();
                var stream = client.GetStream();
                var buffer = new byte[256];
                int n = await stream.ReadAsync(buffer);
                var request = Encoding.ASCII.GetString(buffer, 0, n);
                lock (requests) requests.Add(request);
                var answer = request == "\u001Bs" ? "Y-000000N" : request == "\u001Bz" ? "YNNNNNNNNNNNY\r" : "";
                await stream.WriteAsync(Encoding.ASCII.GetBytes(answer));
            }
        });
        var settings = new Plakette.Core.Settings.PlaketteSettings
        {
            Printers = [new Plakette.Core.Printing.PrinterDefinition("cab", "cab", Plakette.Core.Printing.PrinterKind.Network, $"127.0.0.1:{port}", 300)
            {
                Language = PrinterLanguage.Jscript,
            }],
        };
        Plakette.Core.Settings.SettingsStore.Save(settings, temp.File("einstellungen.json"));

        var (exit, output, _) = Run(temp, "drucker-abfragen", "cab");

        Assert.Equal(CommandLine.ExitOk, exit);
        lock (requests) Assert.Equal(["\u001Bs", "\u001Bz"], requests);
        Assert.Contains(string.Format(System.Globalization.CultureInfo.CurrentCulture, Plakette.Core.Resources.JscriptStrings.Jscript_Detail_Summary,
            Plakette.Core.Resources.JscriptStrings.Jscript_Detail_Paused + ", " + Plakette.Core.Resources.JscriptStrings.Jscript_Detail_CoverOpen), output, StringComparison.Ordinal);
    }

    [Fact]
    public void Unlesbare_Antwort_eines_JScript_Druckers_ist_ein_Fehler_ohne_Detailanzeige()
    {
        // Wie bei ZPL zählt eine unlesbare Antwort nicht als Antwort: Exitcode 3, kein ESC z; Simulator nur auf 127.0.0.1
        using var temp = new TempFolder();
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var requests = new List<string>();
        _ = Task.Run(async () =>
        {
            for (int i = 0; i < 2; i++)
            {
                using var client = await listener.AcceptTcpClientAsync();
                var stream = client.GetStream();
                var buffer = new byte[256];
                int n = await stream.ReadAsync(buffer);
                lock (requests) requests.Add(Encoding.ASCII.GetString(buffer, 0, n));
                await stream.WriteAsync(Encoding.ASCII.GetBytes("XXXXXXXXX"));
            }
        });
        SaveJscriptPrinter(temp, port);

        var (exit, _, _) = Run(temp, "drucker-abfragen", "cab");

        Assert.Equal(CommandLine.ExitError, exit);
        lock (requests) Assert.Equal(["\u001Bs"], requests);
    }

    [Fact]
    public void Abgebrochene_Detailanzeige_behaelt_den_gelesenen_Zustand()
    {
        // ESC z ist nur Zusatz: ist die zweite Verbindung nicht möglich, bleibt die lesbare Antwort auf ESC s (Exitcode 0)
        using var temp = new TempFolder();
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        _ = Task.Run(async () =>
        {
            using (var client = await listener.AcceptTcpClientAsync())
            {
                var stream = client.GetStream();
                var buffer = new byte[256];
                _ = await stream.ReadAsync(buffer);
                await stream.WriteAsync(Encoding.ASCII.GetBytes("Y-000000N"));
            }
            // danach keine Verbindung mehr: ESC z scheitert
            listener.Stop();
        });
        SaveJscriptPrinter(temp, port);

        var (exit, _, _) = Run(temp, "drucker-abfragen", "cab");

        listener.Stop();
        Assert.Equal(CommandLine.ExitOk, exit);
    }

    /// <summary>Legt einen cab-JScript-Netzwerkdrucker „cab“ auf 127.0.0.1:<paramref name="port"/> in den Einstellungen an.</summary>
    private static void SaveJscriptPrinter(TempFolder temp, int port)
    {
        var settings = new Plakette.Core.Settings.PlaketteSettings
        {
            Printers = [new Plakette.Core.Printing.PrinterDefinition("cab", "cab", Plakette.Core.Printing.PrinterKind.Network, $"127.0.0.1:{port}", 300)
            {
                Language = PrinterLanguage.Jscript,
            }],
        };
        Plakette.Core.Settings.SettingsStore.Save(settings, temp.File("einstellungen.json"));
    }

    [Fact]
    public void Umwandeln_in_die_Sprache_des_Etiketts()
    {
        using var temp = new TempFolder();
        var doc = new LabelDocument { Setup = { WidthMm = 20, HeightMm = 10 } };
        doc.Setup.Printer = new PrinterBinding { Language = PrinterLanguage.Tspl };
        doc.Items.Add(new LineItem { Id = "l", X = 1, Y = 1, LengthMm = 5, ThicknessMm = 0.5 });
        var path = temp.File("e.plakette");
        LabelFile.Save(doc, path);
        var target = temp.File("e.tspl");
        Assert.Equal(CommandLine.ExitOk, Run(temp, "umwandeln", path, target).Exit);
        Assert.StartsWith("SIZE 20 mm,10 mm", File.ReadAllText(target), StringComparison.Ordinal);
        doc.Setup.Printer.Language = PrinterLanguage.Raster;
        LabelFile.Save(doc, path);
        var pdf = temp.File("e.pdf");
        Assert.Equal(CommandLine.ExitOk, Run(temp, "umwandeln", path, pdf).Exit);
        Assert.StartsWith("%PDF", File.ReadAllText(pdf), StringComparison.Ordinal);
    }

    [Fact]
    public void Serielle_Eingabe_wird_vor_dem_Druck_gelesen()
    {
        using var temp = new TempFolder();
        var doc = new LabelDocument { Setup = { WidthMm = 20, HeightMm = 10 } };
        doc.Variables.Add(new PromptVariable { Name = "Gewicht", SerialInput = new SerialInputSettings { Port = new SerialPortSettings { PortName = "SIM1" }, EndText = "<CR>" } });
        doc.Items.Add(new TextItem { Id = "t", Content = "{Gewicht}", FontHeightMm = 3 });
        var path = temp.File("w.plakette");
        LabelFile.Save(doc, path);
        var previous = DeviceCommand.SerialPorts;
        DeviceCommand.SerialPorts = new SerialSimulator(sent => sent.Length == 0 ? "4711\r" : null);
        try
        {
            var target = temp.File("w.zpl");
            Assert.Equal(CommandLine.ExitOk, Run(temp, "drucken", path, "--datei", target).Exit);
            Assert.Contains("4711", File.ReadAllText(target), StringComparison.Ordinal);
            DeviceCommand.SerialPorts = new SerialSimulator(_ => null, "ANDERS");
            Assert.Equal(CommandLine.ExitError, Run(temp, "drucken", path, "--datei", target).Exit);
            Assert.Equal(CommandLine.ExitOk, Run(temp, "drucken", path, "--datei", target, "--var", "Gewicht=5").Exit);
        }
        finally
        {
            DeviceCommand.SerialPorts = previous;
        }
    }
}
