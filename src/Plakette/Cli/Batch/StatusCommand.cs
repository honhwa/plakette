// SPDX-License-Identifier: MIT
using System.Globalization;
using Plakette.Core.Printing;
using Plakette.Core.Printing.Jobs;
using Plakette.Core.Resources;

namespace Plakette.Cli.Batch;

/// <summary>
/// <c>status</c>/<c>zustand</c> (Kapitel 14 IC-526, IC-570, DR-271): fragt einen Netzwerkdrucker mit <c>~HS</c> und – wenn
/// er es kennt – <c>~HQES</c> nach seinem Zustand (<see cref="PrinterStatusQuery"/>, B10) und meldet ihn im Stil eines
/// Überwachungs-Plugins: „OK – bereit“, „WARNUNG – …“, „KRITISCH – …“ bzw. „UNBEKANNT – …“ mit den Exitcodes 0, 1, 2 und
/// 3; mit <c>--json</c> nach den Regeln der Befehle von B14. Ziel: Adresse als Argument, <c>--netzwerk</c>/<c>--ip</c>,
/// <c>--drucker</c> oder der Standarddrucker. Warteschlangen des Systems und Dateien liefern keinen Zustand. Spezifikation 0.3
/// §4.5: Ein Drucker aus den Einstellungen wird mit dem Statusprotokoll seiner Sprache abgefragt und gar nicht, wenn seine
/// Sprache bzw. sein Profil keine Abfrage kennt (<see cref="Core.Devices.PrinterQuery.StatusRefusal"/>); eine Adresse ohne
/// Eintrag mit ZPL wie in 0.2.
/// </summary>
/// <remarks>Zusammenführung B10/B14: eine Umsetzung statt zweier Befehle mit demselben Namen.</remarks>
internal static class StatusCommand
{
    /// <summary>Exitcodes wie bei Überwachungs-Plugins (0 bereit, 1 Warnung, 2 kritisch, 3 unbekannt).</summary>
    internal const int ExitWarning = 1, ExitCritical = 2, ExitUnknown = 3;

    private static readonly CliOption[] Options =
    [
        new("printer", true, false, "--drucker", "--printer"),
        new("network", true, false, "--netzwerk", "--network", "--ip"),
        new("timeout", true, false, "--zeitlimit", "--timeout"),
    ];

    /// <summary>Wartezeit auf die Antwort (Standard).</summary>
    public static TimeSpan DefaultTimeout => PrinterStatusQuery.Timeout;

    /// <summary>Führt den Befehl aus.</summary>
    /// <exception cref="UsageException">Falscher Aufruf.</exception>
    public static int Run(IReadOnlyList<string> args, CliContext context)
    {
        var usage = string.Format(CultureInfo.CurrentCulture, LibraryStrings.Library_Cli_UsageStatus, CommandLine.CommandName);
        var parsed = CliArgs.Parse(args, Options, usage);
        var response = new CliResponse("status", parsed.Json, context);
        parsed.Expect(0, 1, usage);
        string? given = parsed.Positional.Count > 0 ? parsed.Positional[0] : parsed.Value("network");
        if (given is not null && (parsed.Has("printer") || parsed.Positional.Count > 0 && parsed.Has("network")))
            throw new UsageException(CliStrings.Cli_OneTarget, usage);
        int seconds = parsed.Number("timeout", 1, 120, (int)Math.Ceiling(DefaultTimeout.TotalSeconds), usage);

        string? address = given?.Trim();
        string name = address ?? "";
        if (address is not null && NetworkTransport.ParseAddress(address) is null)
            throw new UsageException(string.Format(CultureInfo.CurrentCulture, CliStrings.Cli_InvalidNetworkAddress, address), usage);
        // Spezifikation 0.3 §4.5: ein Drucker aus den Einstellungen wird nach seiner Sprache bzw. seinem Profil abgefragt; eine
        // Adresse ohne Eintrag (Argument, --netzwerk) wie in 0.2 mit ZPL
        Core.Printing.PrinterDefinition? configured = null;
        if (address is null)
        {
            var settings = Core.Settings.SettingsStore.Load(context.SettingsPath, out _);
            var wanted = parsed.Value("printer");
            var printer = wanted is null
                ? settings.Printers.FirstOrDefault(p => p.Id == settings.DefaultPrinterId) ?? settings.Printers.FirstOrDefault()
                : settings.Printers.FirstOrDefault(p => p.Id.Equals(wanted, StringComparison.OrdinalIgnoreCase))
                  ?? settings.Printers.FirstOrDefault(p => p.Name.Trim().Equals(wanted, StringComparison.OrdinalIgnoreCase));
            if (printer is null)
            {
                response.Error(CliCodes.PrinterUnreachable, wanted is null ? CliStrings.Cli_NoPrinter : string.Format(CultureInfo.CurrentCulture, CliStrings.Cli_PrinterUnknownNoPrinters, wanted));
                return response.Finish(CommandLine.ExitError);
            }
            if (printer.Kind != PrinterKind.Network)
            {
                // Systemwarteschlangen und Dateien liefern keinen Zustand: unbekannt (wie ein Plugin ohne Messwert)
                response.Error(CliCodes.PrinterUnreachable, Line(JobStrings.Job_Cli_StateUnknown, JobStrings.Job_Status_NotNetwork));
                return response.Finish(ExitUnknown);
            }
            // Unbekannte bzw. noch nicht gedruckte Sprache, Sprache bzw. Profil ohne Abfrage: nichts senden, Zustand unbekannt
            if (Core.Devices.PrinterQuery.StatusRefusal(printer) is { } refusal)
            {
                response.Error(CliCodes.PrinterUnreachable, Line(JobStrings.Job_Cli_StateUnknown, refusal));
                return response.Finish(ExitUnknown);
            }
            configured = printer;
            address = printer.Address ?? "";
            name = printer.Name;
        }

        var timeout = TimeSpan.FromSeconds(seconds);
        PrinterStatus status;
        try
        {
            status = Task.Run(() => configured is null
                    ? PrinterStatusQuery.QueryAsync(address, timeout, context.CancellationToken)
                    : Core.Devices.PrinterQuery.QueryStatusAsync(configured, timeout, context.CancellationToken), context.CancellationToken)
                .GetAwaiter().GetResult();
        }
        catch (IOException ex)
        {
            // Ungültige Adresse im Eintrag bzw. über TLS nicht erreichbar: unbekannt mit der Meldung
            response.Error(CliCodes.PrinterUnreachable, Line(JobStrings.Job_Cli_StateUnknown, ex.Message));
            return response.Finish(ExitUnknown);
        }
        var (word, code) = status.State switch
        {
            PrinterState.Ready => (JobStrings.Job_Cli_StateOk, CommandLine.ExitOk),
            PrinterState.Warning => (JobStrings.Job_Cli_StateWarning, ExitWarning),
            PrinterState.Error => (JobStrings.Job_Cli_StateCritical, ExitCritical),
            _ => (JobStrings.Job_Cli_StateUnknown, ExitUnknown),
        };

        var result = response.Result;
        result["printer"] = name;
        result["address"] = address;
        result["state"] = status.State.ToString().ToLowerInvariant();
        result["ready"] = status.State == PrinterState.Ready;
        result["answered"] = status.Answered;
        if (status.Answered)
        {
            result["paperOut"] = status.PaperOut;
            result["paused"] = status.Paused;
            result["headOpen"] = status.HeadOpen;
            result["ribbonOut"] = status.RibbonOut;
            result["bufferFull"] = status.BufferFull;
            result["corruptRam"] = status.CorruptRam;
            result["underTemperature"] = status.UnderTemperature;
            result["overTemperature"] = status.OverTemperature;
            result["cutterFault"] = status.CutterFault;
            result["partialFormat"] = status.PartialFormat;
            result["labelLengthDots"] = status.LabelLengthDots;
            result["formatsInBuffer"] = status.FormatsInBuffer;
            result["labelsRemaining"] = status.LabelsRemaining;
            result["labelWaiting"] = status.LabelWaiting;
            if (status.PrintMode is { } mode) result["printMode"] = mode.ToString();
        }

        string line = Line(word, status.Summary);
        if (!status.Answered)
        {
            response.Error(CliCodes.PrinterUnreachable, line);
            return response.Finish(ExitUnknown);
        }
        response.Line(line);
        if (response.Json) foreach (var problem in status.Problems) response.Note(CliCodes.PrinterProblem, problem);
        return response.Finish(code);
    }

    private static string Line(string word, string summary) => string.Format(CultureInfo.CurrentCulture, JobStrings.Job_Cli_StatusLine, word, summary);
}
