// SPDX-License-Identifier: MIT
using System.Globalization;
using Plakette.Core.Data;
using Plakette.Core.Data.Databases;
using Plakette.Core.Model;
using Plakette.Core.Resources;

namespace Plakette.Cli;

/// <summary>
/// Datenbanken für <c>drucken</c>/<c>umwandeln</c> (B9): laden mit relativen Pfaden ab dem Ordner des Etiketts, Auswahl
/// mit <c>--datensaetze</c> und <c>--suche</c>. Ziele auf anderen Rechnern und eigenes SQL der Datei nur mit
/// <c>--netz-erlauben</c> bzw. <c>--sql-erlauben</c> (SEC-029, SEC-005) – die Befehlszeile kann nicht nachfragen, und gerade
/// fremde Dateien werden hier gedruckt und geprüft.
/// </summary>
internal static class CliDatabases
{
    /// <summary>
    /// Der Plan der Datenbanken; null, wenn das Etikett keine hat. Falsche Angaben (Datenbank unbekannt, Auswahl ohne
    /// Datenbank) kommen nach <paramref name="problems"/>, Fehler der Datenbanken stehen im Plan.
    /// </summary>
    public static DatabaseJob? Load(LabelDocument document, LabelCommandOptions options, IReadOnlyDictionary<string, string> prompts,
        IReadOnlyDictionary<string, long> starts, CliContext context, List<string> problems)
    {
        var sources = (document.PrimaryLabel.Databases ?? []).Where(d => d is not null).ToList();
        bool chosen = options.Records.Count > 0 || options.Searches.Count > 0 || options.DataSources.Count > 0;
        if (sources.Count == 0)
        {
            if (chosen) problems.Add(DatabaseStrings.Database_Cli_NoDatabases);
            return null;
        }

        var details = new HashSet<string>((document.PrimaryLabel.DatabaseLinks ?? []).Where(l => l is not null).Select(l => l.Detail), StringComparer.OrdinalIgnoreCase);
        var roots = sources.Where(s => !details.Contains(s.Name)).ToList();
        // Gespeicherte Datenquellen: Verweise im Etikett lösen sich auf, --datenquelle verbindet für diesen Lauf
        var catalog = Batch.DataSourcesCommand.Catalog(context);
        Bind(options.DataSources, roots, sources, catalog, problems);
        var rows = new Dictionary<string, IReadOnlyList<int>>(StringComparer.OrdinalIgnoreCase);
        var searches = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (database, list) in options.Records)
            foreach (var source in Targets(database, roots, sources, problems)) rows[source.Name] = list;
        foreach (var (database, key) in options.Searches)
            foreach (var source in Targets(database, roots.Where(r => !string.IsNullOrEmpty(r.SearchField)).ToList(), sources, problems)) searches[source.Name] = key;
        if (problems.Count > 0) return null;

        var selections = new Dictionary<string, DatabaseSelection>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in rows.Keys.Concat(searches.Keys).Distinct(StringComparer.OrdinalIgnoreCase))
            selections[name] = new DatabaseSelection { Rows = rows.GetValueOrDefault(name), Search = searches.GetValueOrDefault(name) };

        var databaseContext = new DatabaseContext
        {
            LabelFolder = Path.GetDirectoryName(options.LabelPath),
            AllowRemote = options.AllowRemote,
            AllowCustomQueries = options.AllowSql,
            AllowUnencrypted = Core.Settings.SettingsStore.Load(context.SettingsPath, out _).AllowUnencryptedDatabases,
            Logins = DatabaseLogins.Current,
            DataSources = catalog,
        };
        return DatabaseJob.Load(document, databaseContext, prompts, starts, context.Clock, selections, context.CancellationToken);
    }

    /// <summary>
    /// <c>--datenquelle [&lt;datenbank&gt;=]&lt;name&gt;</c>: die Datenbank (ohne Namen: die einzige führende) verweist für diesen
    /// Lauf auf die gespeicherte Datenquelle (die Datei bleibt unverändert). Unbekannte Datenquelle bzw. Datenbank und
    /// mehrere führende ohne Namen sind Fehler.
    /// </summary>
    private static void Bind(IReadOnlyList<KeyValuePair<string?, string>> bindings, List<DatabaseSource> roots, List<DatabaseSource> all, SavedDataSources catalog, List<string> problems)
    {
        foreach (var (database, name) in bindings)
        {
            if (catalog.Find(name) is not { } entry)
            {
                problems.Add(Batch.DataSourcesCommand.Unknown(name, catalog));
                continue;
            }
            List<DatabaseSource> targets;
            if (database is null && roots.Count > 1)
            {
                problems.Add(string.Format(CultureInfo.CurrentCulture, DatabaseStrings.Database_Cli_SourceWhich, name, string.Join(CliStrings.Cli_ListSeparator, roots.Select(r => r.Name))));
                continue;
            }
            targets = Targets(database, roots, all, problems).ToList();
            foreach (var target in targets) target.SavedSource = new DataSourceReference { Id = entry.Source.Id, Name = entry.Source.Name };
        }
    }

    /// <summary>Die genannte Datenbank bzw. – ohne Namen – die Kandidaten; ein unbekannter Name ist ein Fehler.</summary>
    private static IEnumerable<DatabaseSource> Targets(string? name, List<DatabaseSource> candidates, List<DatabaseSource> all, List<string> problems)
    {
        if (name is null) return candidates;
        var match = all.FirstOrDefault(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase));
        if (match is null)
        {
            problems.Add(string.Format(CultureInfo.CurrentCulture, DatabaseStrings.Database_Cli_UnknownDatabase, name,
                string.Join(CliStrings.Cli_ListSeparator, all.Select(s => s.Name))));
            return [];
        }
        return [match];
    }
}
