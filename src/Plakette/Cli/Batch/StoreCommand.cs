// SPDX-License-Identifier: MIT
using System.Globalization;
using Plakette.Core.Devices;
using Plakette.Core.Printing;
using Plakette.Core.Resources;

namespace Plakette.Cli.Batch;

/// <summary>
/// <c>ablegen</c>/<c>store</c> (Kapitel 14 IC-563, IC-564; Zusammenführung B10/B14/B17): legt ein Etikett als Format im
/// Drucker ab – genau wie <c>drucken … --speichern NAME</c> (Store von B10: <c>^DF</c> mit <c>^FN</c>), mit allen Optionen
/// von <c>drucken</c> und <c>--json</c>. Mit <c>--pruefen</c>/<c>--verify</c> fragt Plakette danach das Verzeichnis des
/// Netzwerkdruckers ab (<c>^HW</c>, B17) und meldet, ob das Format dort liegt (Exitcode 2, wenn nicht).
/// </summary>
internal static class StoreCommand
{
    /// <summary>Die Befehlswörter.</summary>
    internal static readonly string[] Words = ["ablegen", "store"];

    private static readonly string[] NameOptions = ["--name"];
    private static readonly string[] VerifyOptions = ["--pruefen", "--prüfen", "--verify"];

    /// <summary>Führt den Befehl aus.</summary>
    /// <exception cref="UsageException">Falscher Aufruf.</exception>
    public static int Run(IReadOnlyList<string> args, CliContext context)
    {
        var usage = string.Format(CultureInfo.CurrentCulture, LibraryStrings.Library_Cli_UsageStore, CommandLine.CommandName);
        bool json = args.Any(a => a.Trim().Equals("--json", StringComparison.OrdinalIgnoreCase));
        bool verify = args.Any(a => VerifyOptions.Contains(a.Trim(), StringComparer.OrdinalIgnoreCase));
        var rest = new List<string>();
        string? name = null;
        for (int i = 0; i < args.Count; i++)
        {
            var arg = args[i].Trim();
            if (VerifyOptions.Contains(arg, StringComparer.OrdinalIgnoreCase) || arg.Equals("--json", StringComparison.OrdinalIgnoreCase)) continue;
            if (NameOptions.Contains(arg, StringComparer.OrdinalIgnoreCase))
            {
                if (i + 1 >= args.Count) throw new UsageException(string.Format(CultureInfo.CurrentCulture, CliStrings.Cli_MissingValue, arg), usage);
                name = args[++i].Trim();
                continue;
            }
            rest.Add(args[i]);
        }
        if (name is null) throw new UsageException(string.Format(CultureInfo.CurrentCulture, CliStrings.Cli_MissingValue, "--name"), usage);
        // Store von B10 über den Druckbefehl (Ziele, Werte, Speicherort, Druckprotokoll wie beim Drucken)
        string[] print = ["drucken", .. rest, "--speichern", name, .. json ? ["--json"] : Array.Empty<string>()];
        int code = CommandLine.Run(print, context);
        if (code != CommandLine.ExitOk || !verify) return code;

        // Prüfen: liegt das Format im Verzeichnis des Druckers?
        var response = new CliResponse("store.verify", json: false, context);
        var printer = NetworkTarget(rest, context);
        if (printer is null)
        {
            response.Error(CliCodes.PrinterUnreachable, LibraryStrings.Library_Cli_StoreVerifyNetworkOnly);
            return response.Finish(CommandLine.ExitError);
        }
        string drive = Storage(rest);
        string file = string.Create(CultureInfo.InvariantCulture, $"{drive}:{name.ToUpperInvariant()}.ZPL");
        bool found;
        try
        {
            found = Task.Run(() => PrinterQuery.HasFileAsync(printer, file, context.CancellationToken), context.CancellationToken).GetAwaiter().GetResult();
        }
        catch (IOException ex)
        {
            response.Error(CliCodes.PrinterUnreachable, ex.Message);
            return response.Finish(CommandLine.ExitError);
        }
        if (!found)
        {
            response.Error(CliCodes.PrinterProblem, string.Format(CultureInfo.CurrentCulture, LibraryStrings.Library_Cli_StoreMissing, file, printer.Name));
            return response.Finish(CommandLine.ExitFound);
        }
        response.Line(string.Format(CultureInfo.CurrentCulture, LibraryStrings.Library_Cli_StoreVerified, file, printer.Name));
        return response.Finish(CommandLine.ExitOk);
    }

    /// <summary>Der Netzwerkdrucker des Aufrufs (<c>--netzwerk</c>/<c>--ip</c> bzw. <c>--drucker</c> mit Netzwerkadresse); null = keiner.</summary>
    private static PrinterDefinition? NetworkTarget(IReadOnlyList<string> args, CliContext context)
    {
        for (int i = 0; i + 1 < args.Count; i++)
        {
            var arg = args[i].Trim().ToLowerInvariant();
            if (arg is "--netzwerk" or "--network" or "--ip") return new PrinterDefinition("cli", args[i + 1].Trim(), PrinterKind.Network, args[i + 1].Trim());
            if (arg is "--drucker" or "--printer")
            {
                var settings = Core.Settings.SettingsStore.Load(context.SettingsPath, out _);
                string wanted = args[i + 1].Trim();
                var printer = settings.Printers.FirstOrDefault(p => p.Id.Equals(wanted, StringComparison.OrdinalIgnoreCase) || p.Name.Trim().Equals(wanted, StringComparison.OrdinalIgnoreCase));
                return printer is { Kind: PrinterKind.Network } ? printer : null;
            }
        }
        return null;
    }

    /// <summary>Laufwerk aus <c>--speicherort</c>, sonst aus dem Etikett, sonst R: (wie der Store von B10).</summary>
    private static string Storage(IReadOnlyList<string> args)
    {
        string fallback = "R";
        if (args.FirstOrDefault(a => a.Trim().Length > 0 && !a.Trim().StartsWith('-')) is { } label)
        {
            try
            {
                fallback = Core.Format.LabelFile.Load(label.Trim()).Setup.Print?.Recall?.Storage switch
                {
                    Core.Model.PrinterStorage.Flash => "E",
                    Core.Model.PrinterStorage.Card => "B",
                    _ => "R",
                };
            }
            catch (Core.Format.LabelFileException)
            {
                // Das Etikett hat der Druck schon gelesen; hier bleibt es bei R:
            }
        }
        for (int i = 0; i + 1 < args.Count; i++)
        {
            if (args[i].Trim().ToLowerInvariant() is not ("--speicherort" or "--storage")) continue;
            return args[i + 1].Trim().TrimEnd(':').ToUpperInvariant() switch
            {
                "R" or "RAM" => "R",
                "B" or "KARTE" or "CARD" => "B",
                _ => "E",
            };
        }
        return fallback;
    }
}
