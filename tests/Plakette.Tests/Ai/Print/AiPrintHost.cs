// SPDX-License-Identifier: MIT
using Plakette.Cli;
using Plakette.Core.Format;
using Plakette.Core.Model;
using Plakette.Core.Platform;
using Plakette.Core.Printing;
using Plakette.Core.Production;
using Plakette.Core.Settings;
using Plakette.Tests.TestSupport;

namespace Plakette.Tests.Ai.Print;

/// <summary>
/// Hilfen der Tests von C11 (Drucken über die KI, Spezifikation 0.3 §7 C11): Drucker sind nur Dateien bzw. Simulatoren auf
/// 127.0.0.1, das Druckprotokoll liegt im Temp-Ordner des Tests – nie die Drucker, Einstellungen oder das Protokoll des
/// Benutzers.
/// </summary>
internal sealed class AiPrintHost : IDisposable
{
    private readonly ProductionMonitor? _previous = ProductionMonitor.Current;

    /// <summary>Der Temp-Ordner des Tests (lange Namen).</summary>
    public C8TempFolder Temp { get; } = new();

    /// <summary>Ordner des Druckprotokolls.</summary>
    public string LogFolder => Temp.File("protokoll");

    /// <summary>Ein Datei-Drucker im Temp-Ordner.</summary>
    public PrinterDefinition FilePrinter(string id = "datei", string file = "druck.zpl") =>
        new(id, "Datei " + id, PrinterKind.File, Temp.File(file));

    /// <summary>Einstellungen der Tests: Drucken über die KI an, Protokoll im Temp-Ordner, nur die genannten Drucker.</summary>
    public PlaketteSettings Settings(params PrinterDefinition[] printers) => new()
    {
        AiFolders = [Temp.File("ausgabe")],
        AiAllowPrint = true,
        Printers = printers.Length > 0 ? printers : [FilePrinter()],
        Production = new ProductionSettings { LogFolder = LogFolder },
    };

    /// <summary>Startet den MCP-Server im Prozess mit diesen Einstellungen.</summary>
    public async Task<McpTestHost> StartAsync(PlaketteSettings settings, string? protocolVersion = null)
    {
        Directory.CreateDirectory(Temp.File("ausgabe"));
        var host = await McpTestHost.StartAsync(settings, protocolVersion);
        // Systemdrucker gibt es in den Tests nicht
        host.Tools.PrintPlatform = () => new UnsupportedPlatform();
        return host;
    }

    /// <summary>Speichert ein Etikett im Temp-Ordner und gibt den Pfad zurück.</summary>
    public string Save(LabelDocument document, string name = "vorlage.plakette")
    {
        var path = Temp.File(name);
        LabelFile.Save(document, path);
        return path;
    }

    /// <summary>Ein Etikett 50 × 25 mm mit Abfrage „Charge“ und einem Text.</summary>
    public static LabelDocument Document() => Plakette.Tests.Production.ProductionMonitorTests.Document();

    /// <summary>Die Einträge des Druckprotokolls.</summary>
    public IReadOnlyList<ProductionEvent> Log() => new ProductionLog(LogFolder).Read();

    /// <summary>Die Befehlszeile mit den Einstellungen des Servers (ohne Druckprotokoll, ohne Systemdrucker).</summary>
    public static (int Code, string Error) RunCli(McpTestHost host, IReadOnlyDictionary<string, string>? environment, bool production, params string[] args)
    {
        var output = new StringWriter();
        var error = new StringWriter();
        var context = new CliContext(output, error)
        {
            SettingsPath = host.SettingsPath,
            Layers = Core.Settings.Policies.SettingsLayers.Empty,
            Clock = host.Environment.Clock,
            Modules = host.Environment.Modules,
            Platform = () => new UnsupportedPlatform(),
            Input = new StringReader(""),
            Environment = name => environment is not null && environment.TryGetValue(name, out var value) ? value : null,
            Production = production,
        };
        int code = CommandLine.Run(args, context);
        return (code, error.ToString());
    }

    /// <summary>Stellt den Monitor wieder her und löscht den Temp-Ordner.</summary>
    public void Dispose()
    {
        ProductionMonitor.Use(_previous);
        Temp.Dispose();
    }
}
