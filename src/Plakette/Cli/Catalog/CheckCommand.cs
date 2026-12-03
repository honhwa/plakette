// SPDX-License-Identifier: MIT
using System.Globalization;
using Plakette.Core.Catalog;
using Plakette.Core.Data;
using Plakette.Core.Data.Databases;
using Plakette.Core.Format;
using Plakette.Core.Model;
using Plakette.Core.Resources;
using Plakette.Core.Settings;

namespace Plakette.Cli;

/// <summary>
/// Befehle des Etikettenkatalogs und der Etikett-Prüfung (B11): <c>katalog</c>/<c>catalog</c> listet, exportiert und
/// importiert Katalogeinträge (E7); <see cref="LabelIssues"/> liefert die Befunde der Etikett-Prüfung (E9) für den Befehl
/// <c>pruefen</c>/<c>check</c> (<see cref="Batch.CheckCommand"/>, Zusammenführung B11/B14). Exitcodes der Prüfung:
/// 0 = keine Fehler (auch mit Warnungen, Regel der Befehle von B14), 2 = Fehler, 3 = Aufruf- bzw. Dateifehler; <c>katalog</c> 0 bzw. 3.
/// </summary>
internal static class CatalogCommands
{
    /// <summary>Prüfung: Fehler gefunden.</summary>
    public const int ExitFindings = 2;

    /// <summary>Die Befehlswörter.</summary>
    internal static readonly string[] Words = ["katalog", "catalog"];

    /// <summary>Die Hilfe zu beiden Befehlen.</summary>
    internal static string Help() => string.Format(CultureInfo.CurrentCulture, CatalogStrings.Catalog_Cli_Help, CommandLine.CommandName);

    /// <summary>Führt den Befehl aus.</summary>
    /// <exception cref="UsageException">Falscher Aufruf.</exception>
    public static int Run(string command, IReadOnlyList<string> args, CliContext context)
    {
        if (args.Any(CommandLine.IsHelpWord))
        {
            context.Output.WriteLine(Help());
            return CommandLine.ExitOk;
        }
        return Catalog(command, args, context);
    }

    // ================= pruefen =================

    /// <summary>
    /// Die Befunde der Etikett-Prüfung (E9) für eine Datei wie im Designer: Katalog, eingerichtete Drucker, Datenbanken
    /// (Meldungen beim Laden als Hinweis, nur mit <paramref name="records"/>) und – mit <paramref name="allRecords"/> – alle
    /// Datensätze.
    /// </summary>
    /// <param name="allowRemote">SEC-029: Ziele auf anderen Rechnern ohne Rückfrage (<c>--netz-erlauben</c>).</param>
    /// <param name="allowSql">SEC-005: eigenes SQL der Datei ausführen (<c>--sql-erlauben</c>, nur lesend).</param>
    internal static IReadOnlyList<LabelCheckIssue> LabelIssues(LabelDocument document, string fullPath, bool records, bool allRecords, CliContext context,
        bool allowRemote = false, bool allowSql = false)
    {
        using var trustRemote = allowRemote ? Core.Security.PathGuard.TrustRemote() : null;
        var settings = SettingsStore.Load(context.SettingsPath, out _);
        var empty = new Dictionary<string, string>();
        DatabaseJob? databases = null;
        if (records && DatabaseJob.HasDatabases(document))
        {
            var databaseContext = new DatabaseContext
            {
                LabelFolder = Path.GetDirectoryName(fullPath), AllowRemote = allowRemote, AllowCustomQueries = allowSql,
                AllowUnencrypted = settings.AllowUnencryptedDatabases, Logins = DatabaseLogins.Current,
                DataSources = Batch.DataSourcesCommand.Catalog(context),
            };
            databases = DatabaseJob.Load(document, databaseContext, empty, new Dictionary<string, long>(), context.Clock, null, context.CancellationToken);
            foreach (var error in databases.Errors) context.Error.WriteLine(Format(CliStrings.Cli_Note, error.Message));
        }
        var dataContext = DataJob.PreviewContext(document, new DataJobOptions { LabelFilePath = fullPath, GlobalVariablesPath = settings.GlobalVariablesPath }) with { Databases = databases };
        return LabelCheck.Run(document, new LabelCheckOptions
        {
            Catalog = StockCatalog.Load(UserCatalog(settings), settings.CompanyStockCatalog),
            Printers = settings.Printers,
            Clock = context.Clock,
            Context = dataContext,
            CheckRecords = records && allRecords,
        }, context.CancellationToken);
    }

    // ================= katalog =================

    private static int Catalog(string command, IReadOnlyList<string> args, CliContext context)
    {
        var words = args.Select(a => a.Trim()).Where(a => a.Length > 0).ToList();
        if (words.Count == 0) throw new UsageException(CatalogStrings.Catalog_Cli_NoAction, Help());
        var settings = SettingsStore.Load(context.SettingsPath, out _);
        var catalog = StockCatalog.Load(UserCatalog(settings), settings.CompanyStockCatalog);
        foreach (var problem in catalog.Problems) context.Error.WriteLine(Format(CliStrings.Cli_Note, problem));
        var action = words[0].ToLowerInvariant();
        var rest = words.Skip(1).ToList();
        switch (action)
        {
            case "liste" or "list":
            {
                string search = string.Join(' ', rest);
                foreach (var stock in catalog.Search(search))
                    context.Output.WriteLine(Format(CatalogStrings.Catalog_Cli_Entry, stock.Id, stock.DisplayName, StockNames.Family(stock.Family), StockNames.Source(stock.Source, catalog.CompanyName)));
                return CommandLine.ExitOk;
            }
            case "export":
            {
                bool all = rest.Remove("--alle") | rest.Remove("--all");
                if (rest.Count != 1) throw new UsageException(CatalogStrings.Catalog_Cli_NoFile, Help());
                var stocks = all ? catalog.Entries : catalog.UserEntries;
                try
                {
                    StockCatalog.Export(rest[0], stocks);
                }
                catch (StockCatalogException ex)
                {
                    context.Error.WriteLine(Format(CliStrings.Cli_Error, ex.Message));
                    return CommandLine.ExitError;
                }
                context.Output.WriteLine(Format(CatalogStrings.Catalog_Manager_Exported, stocks.Count, Path.GetFullPath(rest[0])));
                return CommandLine.ExitOk;
            }
            case "import":
            {
                bool replace = rest.Remove("--ersetzen") | rest.Remove("--replace");
                if (rest.Count != 1) throw new UsageException(CatalogStrings.Catalog_Cli_NoFile, Help());
                try
                {
                    var result = catalog.Import(rest[0], replace);
                    foreach (var problem in result.Problems) context.Error.WriteLine(Format(CliStrings.Cli_Note, problem));
                    context.Output.WriteLine(Format(CatalogStrings.Catalog_Manager_Imported, result.Added, result.Replaced, result.Skipped));
                    return CommandLine.ExitOk;
                }
                catch (StockCatalogException ex)
                {
                    context.Error.WriteLine(Format(CliStrings.Cli_Error, ex.Message));
                    return CommandLine.ExitError;
                }
            }
            default:
                throw new UsageException(Format(CliStrings.Cli_UnknownOption, words[0], command), Help());
        }
    }

    /// <summary>Datei der eigenen Einträge: Einstellung oder Standard im Datenordner.</summary>
    private static string UserCatalog(PlaketteSettings settings) =>
        settings.UserStockCatalog.Length > 0 ? settings.UserStockCatalog : StockCatalog.DefaultUserPath;

    private static string Format(string pattern, params object?[] args) => string.Format(CultureInfo.CurrentCulture, pattern, args);
}
