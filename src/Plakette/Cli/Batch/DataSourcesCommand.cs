// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Text.Json.Nodes;
using Plakette.Core.Data;
using Plakette.Core.Data.Databases;
using Plakette.Core.Resources;

namespace Plakette.Cli.Batch;

/// <summary>
/// <c>datenquellen</c>/<c>data-sources</c>: listet die gespeicherten Datenquellen (eigene, Firmenvorgaben, Bibliotheken)
/// mit Kennung, Herkunft, Art, Ziel und Feldern – ohne Passwörter. Etiketten verweisen per Name darauf; beim Drucken
/// verbindet <c>--datenquelle [&lt;datenbank&gt;=]&lt;name&gt;</c> eine Datenbank des Etiketts für diesen Lauf.
/// </summary>
internal static class DataSourcesCommand
{
    /// <summary>Befehlswörter.</summary>
    internal static readonly string[] Words = ["datenquellen", "data-sources", "datasources"];

    /// <summary>Die gespeicherten Datenquellen nach den Einstellungen der Befehlszeile (Datei neben den Einstellungen, Richtlinien).</summary>
    internal static SavedDataSources Catalog(CliContext context) => SavedDataSources.ForSettings(context.SettingsPath, B14Commands.Settings(context));

    /// <summary>Führt den Befehl aus.</summary>
    /// <exception cref="UsageException">Falscher Aufruf.</exception>
    public static int Run(IReadOnlyList<string> args, CliContext context)
    {
        var usage = string.Format(CultureInfo.CurrentCulture, DatabaseStrings.Database_Cli_UsageList, CommandLine.CommandName);
        var parsed = CliArgs.Parse(args, [], usage);
        var response = new CliResponse("datasources.list", parsed.Json, context);
        parsed.Expect(0, 1, usage);
        var catalog = Catalog(context);
        foreach (var problem in catalog.Problems) response.Warning(CliCodes.Io, problem);
        var entries = catalog.Entries;
        if (parsed.Positional.Count == 1)
        {
            var wanted = parsed.Positional[0];
            entries = catalog.Find(wanted) is { } found ? [found] : [];
            if (entries.Count == 0)
            {
                response.Error(CliCodes.FileMissing, Unknown(wanted, catalog));
                return response.Finish(CommandLine.ExitError);
            }
        }
        var list = new JsonArray();
        foreach (var entry in entries)
        {
            var d = entry.Source.Definition ?? new DatabaseSource();
            var c = d.Connection ?? new DatabaseConnection();
            var fields = new JsonArray();
            foreach (var field in SqlQueryBuilder.AllFields(d).Where(f => f.Include)) fields.Add(field.Name);
            list.Add(new JsonObject
            {
                ["id"] = entry.Source.Id,
                ["name"] = entry.Source.Name,
                ["description"] = entry.Source.Description,
                ["origin"] = System.Text.Json.JsonNamingPolicy.CamelCase.ConvertName(entry.Origin.ToString()),
                ["location"] = entry.Location,
                ["kind"] = System.Text.Json.JsonNamingPolicy.CamelCase.ConvertName(d.Kind.ToString()),
                ["target"] = DatabaseConnector.DescribeTarget(d),
                ["authentication"] = System.Text.Json.JsonNamingPolicy.CamelCase.ConvertName(c.Authentication.ToString()),
                ["fieldPrefix"] = d.Name,
                ["fields"] = fields,
                ["searchField"] = d.SearchField,
            });
            string target = DatabaseConnector.DescribeTarget(d);
            response.Line(string.Format(CultureInfo.CurrentCulture, DatabaseStrings.Database_Cli_ListLine, entry.Source.Name, d.Kind.ToString(),
                target.Length == 0 ? "–" : target, OriginName(entry)));
        }
        if (entries.Count == 0) response.Line(DatabaseStrings.Database_Cli_ListEmpty);
        response.Result["dataSources"] = list;
        return response.Finish(CommandLine.ExitOk);
    }

    /// <summary>„Gibt es nicht“ mit den vorhandenen Namen.</summary>
    internal static string Unknown(string name, SavedDataSources catalog) =>
        string.Format(CultureInfo.CurrentCulture, DatabaseStrings.Database_Cli_UnknownSource, name,
            catalog.Entries.Count == 0 ? "–" : string.Join(CliStrings.Cli_ListSeparator, catalog.Entries.Select(e => e.Source.Name)));

    private static string OriginName(SavedDataSourceEntry entry) => entry.Origin switch
    {
        SavedDataSourceOrigin.Company => DatabaseStrings.Database_Saved_OriginCompany,
        SavedDataSourceOrigin.Library => string.Format(CultureInfo.CurrentCulture, DatabaseStrings.Database_Saved_OriginLibrary, Path.GetFileName(Path.GetDirectoryName(entry.Location) ?? entry.Location)),
        _ => DatabaseStrings.Database_Saved_OriginUser,
    };
}
