// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Text.Json.Nodes;
using Plakette.Core.Resources;

namespace Plakette.Cli.Batch;

/// <summary>
/// <c>drucken … --json</c> und <c>umwandeln … --json</c> (Kapitel 14 IC-557): derselbe Befehl wie ohne <c>--json</c>, seine
/// Meldungen kommen aber als ein JSON-Objekt auf stdout (Fehler und Hinweise als Meldungen, Erfolgsmeldungen als
/// <c>result.output</c>, Warnungen zum Druck nach Spezifikation 0.3 §4.4 dazu als <c>result.warnings</c> mit <c>code</c>,
/// <c>message</c> und <c>path</c>). <c>umwandeln … -</c> mit <c>--json</c> geht nicht – stdout gehört dort dem ZPL.
/// </summary>
internal static class JsonWrap
{
    /// <summary>Kommt <c>--json</c> vor?</summary>
    public static bool Wants(IReadOnlyList<string> args) => args.Any(a => a.Trim().Equals("--json", StringComparison.OrdinalIgnoreCase));

    public static int Run(string command, string[] args, CliContext context)
    {
        var rest = args.Where(a => !a.Trim().Equals("--json", StringComparison.OrdinalIgnoreCase)).ToArray();
        var name = command is "drucken" or "print" ? "print" : "convert";
        var response = new CliResponse(name, json: true, context);
        if (name == "convert" && rest.Skip(1).Any(a => a.Trim() == "-"))
        {
            response.Error(CliCodes.Usage, LibraryStrings.Library_Cli_JsonStdout);
            return response.Finish(CommandLine.ExitError);
        }
        using var output = new StringWriter();
        using var error = new StringWriter();
        var inner = new CliContext(output, error)
        {
            SettingsPath = context.SettingsPath,
            Clock = context.Clock,
            Platform = context.Platform,
            OpenStandardOutput = context.OpenStandardOutput,
            StandardOutputIsConsole = context.StandardOutputIsConsole,
            CancellationToken = context.CancellationToken,
            Input = context.Input,
            Layers = context.Layers,
            Modules = context.Modules,
            DesktopFolder = context.DesktopFolder,
            ExecutablePath = context.ExecutablePath,
            Production = context.Production,
            // Spezifikation 0.3 §4.4: Warnungen zum Druck zusätzlich als Feld „warnings“
            PrintWarnings = [],
        };
        int code = CommandLine.Run(rest, inner);
        var errorPrefix = string.Format(CultureInfo.CurrentCulture, CliStrings.Cli_Error, "");
        var notePrefix = string.Format(CultureInfo.CurrentCulture, CliStrings.Cli_Note, "");
        string? level = null;
        var text = new List<string>();
        void Flush()
        {
            if (level is null) return;
            var joined = string.Join(Environment.NewLine, text);
            if (level == "error") response.Error(code == CommandLine.ExitError ? name + ".failed" : name + ".error", joined);
            else response.Note(name + ".note", joined);
            text.Clear();
            level = null;
        }
        foreach (var line in Lines(error.ToString()))
        {
            if (line.StartsWith(errorPrefix, StringComparison.Ordinal)) { Flush(); level = "error"; text.Add(line[errorPrefix.Length..]); }
            else if (line.StartsWith(notePrefix, StringComparison.Ordinal)) { Flush(); level = "note"; text.Add(line[notePrefix.Length..]); }
            else if (level is not null) text.Add(line.Trim());
            else { level = "note"; text.Add(line.Trim()); }
        }
        Flush();
        response.Result["output"] = new JsonArray(Lines(output.ToString()).Select(l => (JsonNode?)l).ToArray());
        if (inner.PrintWarnings is { Count: > 0 } warnings)
            response.Result["warnings"] = new JsonArray(warnings.Select(w => (JsonNode?)new JsonObject
            {
                ["code"] = w.Code,
                ["message"] = w.Message,
                ["path"] = w.Path,
            }).ToArray());
        return response.Finish(code);
    }

    private static IEnumerable<string> Lines(string text) =>
        text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n').Where(l => l.Trim().Length > 0);
}
