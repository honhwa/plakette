// SPDX-License-Identifier: MIT
using System.Globalization;
using Plakette.Core.Printing;
using Plakette.Core.Rendering;
using Plakette.Core.Resources;
using Plakette.Core.Settings;

namespace Plakette.Cli;

/// <summary>
/// Befehle zu Schriften (B5): <c>schriften</c>/<c>fonts</c> listet Druckerschriften (mit Matrix) und Systemschriften,
/// <c>schrift-laden</c>/<c>load-font</c> lädt eine TrueType-/OpenType-Datei in einen Drucker (<c>~DY</c> bzw. <c>~DU</c>,
/// optional mit <c>^CW</c>). Exitcodes wie die übrigen Befehle: 0 = erfolgreich, 3 = Fehler.
/// </summary>
internal static class FontCommand
{
    /// <summary>Die Befehlswörter.</summary>
    internal static readonly string[] Words = ["schriften", "fonts", "schrift-laden", "load-font"];

    /// <summary>Führt den Befehl aus.</summary>
    /// <exception cref="UsageException">Falscher Aufruf.</exception>
    public static int Run(string command, IReadOnlyList<string> args, CliContext context)
    {
        if (args.Any(CommandLine.IsHelpWord))
        {
            context.Output.WriteLine(Help());
            return CommandLine.ExitOk;
        }
        bool list = command.Equals("schriften", StringComparison.OrdinalIgnoreCase) || command.Equals("fonts", StringComparison.OrdinalIgnoreCase);
        return list ? List(command, args, context) : Load(command, args, context);
    }

    /// <summary>Die Hilfe zu beiden Befehlen in der Sprache der Oberfläche.</summary>
    internal static string Help() => Format(TextStrings.Text_Cli_Help, CommandLine.CommandName);

    private static int List(string command, IReadOnlyList<string> args, CliContext context)
    {
        bool printerOnly = false;
        int dpi = 203;
        for (int i = 0; i < args.Count; i++)
        {
            var arg = args[i].Trim();
            if (arg.Length == 0) continue;
            if (arg is "--nur-drucker" or "--printer-only") printerOnly = true;
            else if (arg is "--dpi")
            {
                if (i + 1 >= args.Count || !int.TryParse(args[i + 1], NumberStyles.None, CultureInfo.InvariantCulture, out dpi) || !Core.Model.Units.SupportedDpi.Contains(dpi))
                    throw new UsageException(Format(TextStrings.Text_Cli_DpiInvalid, i + 1 < args.Count ? args[i + 1] : ""), Help());
                i++;
            }
            else throw new UsageException(Format(CliStrings.Cli_UnknownOption, arg, command), Help());
        }
        var entries = FontCatalog.Entries(printerOnly);
        context.Output.WriteLine(TextStrings.Text_Cli_PrinterFonts);
        foreach (var entry in entries.Where(e => e.IsPrinterFont))
            context.Output.WriteLine("  " + Format(TextStrings.Text_Cli_FontLine, entry.Name, UI.Designer.FontPickerField.Label(entry, dpi)));
        if (!printerOnly)
        {
            var system = entries.Where(e => !e.IsPrinterFont).ToList();
            context.Output.WriteLine(Format(TextStrings.Text_Cli_SystemFonts, system.Count));
            foreach (var entry in system) context.Output.WriteLine("  " + entry.Name);
        }
        return CommandLine.ExitOk;
    }

    private static int Load(string command, IReadOnlyList<string> args, CliContext context)
    {
        string? file = null, name = null, printerName = null, network = null, target = null;
        var download = FontDownloadCommand.DownloadObject;
        char? alias = null;
        var usage = Help();
        for (int i = 0; i < args.Count; i++)
        {
            var arg = args[i].Trim();
            if (arg.Length == 0) continue;
            if (arg[0] != '-')
            {
                if (file is not null) throw new UsageException(Format(TextStrings.Text_Cli_TooManyFiles, arg), usage);
                file = arg;
                continue;
            }
            if (i + 1 >= args.Count || args[i + 1].Trim().Length == 0) throw new UsageException(Format(CliStrings.Cli_MissingValue, arg), usage);
            string value = args[++i].Trim();
            switch (arg.ToLowerInvariant())
            {
                case "--name":
                    name = value;
                    break;
                case "--befehl" or "--command":
                    download = value.ToLowerInvariant() switch
                    {
                        "dy" or "~dy" => FontDownloadCommand.DownloadObject,
                        "du" or "~du" => FontDownloadCommand.Unbounded,
                        _ => throw new UsageException(Format(TextStrings.Text_Cli_CommandInvalid, value), usage),
                    };
                    break;
                case "--kennung" or "--alias":
                    if (value.Length != 1) throw new UsageException(Format(TextStrings.Text_Download_AliasInvalid, value), usage);
                    alias = char.ToUpperInvariant(value[0]);
                    break;
                case "--drucker" or "--printer":
                    printerName = value;
                    break;
                case "--netzwerk" or "--network":
                    network = value;
                    break;
                case "--datei" or "--file":
                    target = value;
                    break;
                default:
                    throw new UsageException(Format(CliStrings.Cli_UnknownOption, arg, command), usage);
            }
        }
        if (file is null) throw new UsageException(TextStrings.Text_Cli_MissingFile, usage);
        if (new[] { printerName, network, target }.Count(v => v is not null) != 1) throw new UsageException(TextStrings.Text_Cli_MissingTarget, usage);

        PrinterDefinition printer;
        if (network is not null) printer = new PrinterDefinition("cli-network", network, PrinterKind.Network, network);
        else if (target is not null) printer = new PrinterDefinition("cli-file", target, PrinterKind.File, Path.GetFullPath(target));
        else
        {
            var settings = SettingsStore.Load(context.SettingsPath, out _);
            var found = settings.Printers.FirstOrDefault(p => p.Id.Equals(printerName, StringComparison.OrdinalIgnoreCase))
                        ?? settings.Printers.FirstOrDefault(p => p.Name.Trim().Equals(printerName, StringComparison.OrdinalIgnoreCase));
            if (found is null)
            {
                context.Error.WriteLine(Format(CliStrings.Cli_Error, Format(TextStrings.Text_Cli_PrinterUnknown, printerName!)));
                return CommandLine.ExitError;
            }
            printer = found;
        }

        byte[] data;
        try
        {
            data = File.ReadAllBytes(Path.GetFullPath(file));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            context.Error.WriteLine(Format(CliStrings.Cli_Error, Format(TextStrings.Text_Download_ReadFailed, file, ex.Message)));
            return CommandLine.ExitError;
        }
        name ??= PrinterFontDownload.SuggestName(file);

        string zpl;
        try
        {
            zpl = PrinterFontDownload.Create(data, name, download, alias);
        }
        catch (ArgumentException ex)
        {
            context.Error.WriteLine(Format(CliStrings.Cli_Error, ex.Message));
            return CommandLine.ExitError;
        }
        var (ok, message) = PrinterFontDownload.SendAsync(printer, zpl, name, data, context.Platform, context.CancellationToken).GetAwaiter().GetResult();
        if (!ok)
        {
            context.Error.WriteLine(Format(CliStrings.Cli_Error, message));
            return CommandLine.ExitError;
        }
        context.Output.WriteLine(message);
        return CommandLine.ExitOk;
    }

    private static string Format(string format, params object?[] args) => string.Format(CultureInfo.CurrentCulture, format, args);
}
