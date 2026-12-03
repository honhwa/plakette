// SPDX-License-Identifier: MIT
using System.Globalization;
using Plakette.Core.Library;
using Plakette.Core.Resources;
using Plakette.Core.Settings;
using Plakette.Core.Settings.Policies;

namespace Plakette.Cli.Batch;

/// <summary>
/// Die Befehle von B14 (Bibliothek und Betrieb): Stapel-Umwandlung, Import, Migration, Prüfen, Bild, Druckerstatus,
/// Bibliothek, Vergleich, Verknüpfung zum Drucken, Kennwortschutz. Jeder Befehl kennt <c>--json</c> und endet mit einem
/// festen Exitcode (0 erfolgreich, 1 teilweise, 2 gefunden, 3 Fehler, 4 verweigert).
/// </summary>
internal static class B14Commands
{
    /// <summary>Befehlswörter (deutsch und englisch), die hierher gehören.</summary>
    internal static readonly string[] Words =
    [
        "importieren", "import", "migrieren", "migrate", "pruefen", "prüfen", "check", "validate", "bild", "render",
        "status", "zustand", "bibliothek", "library", "vergleichen", "compare", "verknuepfung", "verknüpfung", "shortcut",
        "schuetzen", "schützen", "protect",
        // Zusammenführung B10/B14: Format im Drucker ablegen (IC-563/564)
        "ablegen", "store",
        // Gespeicherte Datenquellen auflisten
        "datenquellen", "data-sources", "datasources",
    ];

    /// <summary>Optionen, mit denen <c>umwandeln</c> zur Stapel-Umwandlung wird.</summary>
    internal static readonly string[] BatchSwitches = ["--stapel", "--batch"];

    /// <summary>Ist <paramref name="command"/> ein Befehl von B14 (bzw. <c>umwandeln --stapel</c>)?</summary>
    public static bool Handles(string command, IReadOnlyList<string> args)
    {
        var lower = command.Trim().ToLowerInvariant();
        if (Words.Contains(lower)) return true;
        return lower is "umwandeln" or "convert" && args.Any(a => BatchSwitches.Contains(a.Trim().Split('=')[0], StringComparer.OrdinalIgnoreCase));
    }

    /// <summary>Führt den Befehl aus; ein falscher Aufruf mit <c>--json</c> antwortet als JSON (Exitcode 3).</summary>
    public static int Run(string command, IReadOnlyList<string> args, CliContext context)
    {
        var lower = command.Trim().ToLowerInvariant();
        bool json = args.Any(a => a.Trim().Equals("--json", StringComparison.OrdinalIgnoreCase));
        try
        {
            if (args.Any(a => CommandLine.IsHelpWord(a)))
            {
                context.Output.WriteLine(CommandLine.HelpText());
                return CommandLine.ExitOk;
            }
            return lower switch
            {
                "umwandeln" or "convert" or "importieren" or "import" => BatchCommand.Run(lower is "umwandeln" or "convert", args, context),
                "migrieren" or "migrate" => BatchCommand.Migrate(args, context),
                "pruefen" or "prüfen" or "check" or "validate" => CheckCommand.Run(args, context),
                "bild" or "render" => CheckCommand.Render(args, context),
                "status" or "zustand" => StatusCommand.Run(args, context),
                "bibliothek" or "library" => LibraryCommand.Run(args, context),
                "vergleichen" or "compare" => CompareCommand.Run(args, context),
                "verknuepfung" or "verknüpfung" or "shortcut" => ShortcutCommand.Run(args, context),
                "ablegen" or "store" => StoreCommand.Run(args, context),
                "datenquellen" or "data-sources" or "datasources" => DataSourcesCommand.Run(args, context),
                _ => ProtectCommand.Run(args, context),
            };
        }
        catch (UsageException ex) when (json)
        {
            var response = new CliResponse(lower, json: true, context);
            response.Error(CliCodes.Usage, ex.Message + (ex.Usage is null ? "" : Environment.NewLine + ex.Usage));
            return response.Finish(CommandLine.ExitError);
        }
    }

    /// <summary>
    /// Die geltenden Einstellungen für die Befehlszeile: die Datei des Benutzers (nur gelesen) mit den Richtlinien des
    /// Rechners darüber (Betriebsart, Bibliotheken).
    /// </summary>
    public static PlaketteSettings Settings(CliContext context)
    {
        var user = SettingsStore.Load(context.SettingsPath, out _);
        var layers = context.Layers ?? Services.Options.SystemSettings.Layers;
        return layers.ApplyPolicies(user);
    }

    /// <summary>
    /// Darf die Befehlszeile Etiketten schreiben? In den Betriebsarten ohne Speichern nicht (Exitcode 4 mit Meldung).
    /// </summary>
    public static bool RefuseSave(CliContext context, CliResponse response)
    {
        var mode = Settings(context).OperatorMode;
        if (OperatorRules.CanSave(mode)) return false;
        response.Error(CliCodes.Refused, string.Format(CultureInfo.CurrentCulture, LibraryStrings.Library_Cli_SaveRefused, Modes.Name(mode)));
        return true;
    }
}

/// <summary>Namen der Betriebsarten in der Sprache der Oberfläche.</summary>
internal static class Modes
{
    /// <summary>„Alles erlaubt“, „Ohne Speichern“ …</summary>
    public static string Name(OperatorMode mode) =>
        LibraryStrings.ResourceManager.GetString("Library_Mode_" + mode, LibraryStrings.Culture) ?? mode.ToString();
}
