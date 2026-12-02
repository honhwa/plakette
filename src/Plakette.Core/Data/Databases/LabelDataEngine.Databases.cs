// SPDX-License-Identifier: MIT
using System.Globalization;
using Plakette.Core.Data.Databases;
using Plakette.Core.Model;
using Plakette.Core.Resources;

namespace Plakette.Core.Data;

/// <summary>
/// Datenbankfelder <c>{Datenbank.Feld}</c> in der Daten-Engine (B9): je Feld ein Knoten des Abhängigkeitsgraphen (B8),
/// der seinen Wert je Etikett aus dem <see cref="DatabaseJob"/> des Auftrags liest (<see cref="DataContext.Databases"/>).
/// </summary>
public sealed partial class LabelDataEngine
{
    private DatabaseJob? _databases;

    /// <summary>
    /// Wie der einfache Konstruktor, mit dem Plan der Datenbanken (B9); die übrige Umgebung ist <see cref="DataContext.Empty"/>.
    /// </summary>
    /// <param name="document">Das Etikett mit seinen Variablen.</param>
    /// <param name="promptValues">Eingaben (Name → Wert) aus dem Druckdialog bzw. <c>--var</c>.</param>
    /// <param name="counterStarts">Abgefragte Startwerte der Zähler mit <see cref="CounterVariable.PromptForStart"/>.</param>
    /// <param name="clock">Die Uhr für Datum/Uhrzeit.</param>
    /// <param name="databases">Der Plan der Datenbanken; null = nicht geöffnet.</param>
    public LabelDataEngine(LabelDocument document, IReadOnlyDictionary<string, string> promptValues,
        IReadOnlyDictionary<string, long> counterStarts, IClock clock, DatabaseJob? databases)
        : this(document, promptValues, counterStarts, clock, DataContext.Empty with { Databases = databases })
    {
    }

    /// <summary>Der Plan der Datenbanken dieses Auftrags; null = nicht geöffnet.</summary>
    public DatabaseJob? Databases => _databases;

    /// <summary>
    /// Bestimmen die Datenbanken die Zahl der Etiketten? Dann ist <see cref="DatabaseLabelCount"/> die Menge des Auftrags.
    /// </summary>
    public bool DatabasesDriveQuantity => _databases?.DrivesQuantity ?? false;

    /// <summary>Zahl der Etiketten aus den Datenbanken (0, wenn sie die Menge nicht bestimmen).</summary>
    public int DatabaseLabelCount => _databases?.LabelCount ?? 0;

    /// <summary>
    /// Nimmt die Felder aller Datenbanken in den Namensraum auf. Ohne Plan meldet <see cref="Validate()"/> ein verwendetes
    /// Feld als „Datenbank nicht geöffnet“, ein ausgeschlossenes Feld als „wird nicht eingelesen“.
    /// </summary>
    private void AddDatabaseSources(LabelDefinition label)
    {
        _databases = _context.Databases;
        bool varies = _databases is { VariesByIndex: true };
        foreach (var database in label.Databases ?? [])
        {
            if (database is null) continue;
            var databaseName = database.Name ?? "";
            foreach (var field in (database.Tables ?? []).Where(t => t is not null).SelectMany(t => t.Fields ?? []))
            {
                if (field is null) continue;
                string name = databaseName + "." + (field.Name ?? "");
                Func<string>? error = null;
                if (_databases is null)
                    error = () => string.Format(CultureInfo.CurrentCulture, DatabaseStrings.Database_Error_NotOpened, databaseName);
                else if (!field.Include)
                    error = () => string.Format(CultureInfo.CurrentCulture, DatabaseStrings.Database_Error_FieldExcluded, name);
                _nodes.Add(new DatabaseFieldNode(name, databaseName, error, varies));
            }
        }
    }

    /// <summary>Fehler der Datenbanken (Plan) und eine Menge, die über die Etiketten aus den Datenbanken hinausgeht.</summary>
    private void ValidateDatabases(Int128 labelCount, List<DataError> errors)
    {
        if (_databases is not { } job) return;
        foreach (var error in job.Errors)
            if (!errors.Contains(error)) errors.Add(error);
        if (job.Errors.Count == 0 && job.DrivesQuantity && labelCount > job.LabelCount && labelCount <= int.MaxValue)
            errors.Add(new DataError(null, null, string.Format(CultureInfo.CurrentCulture, DatabaseStrings.Database_Error_QuantityExceeds, (long)labelCount, job.LabelCount)));
    }

    /// <summary>Ein Datenbankfeld: Wert des Etiketts aus dem Plan der Datenbanken.</summary>
    private sealed class DatabaseFieldNode(string name, string database, Func<string>? error, bool varies) : Node(name)
    {
        /// <summary>Mehrere Etiketten aus den Datenbanken: der Wert hängt vom Etikett ab.</summary>
        public override bool Intrinsic => varies;

        public override Outcome Compute(Evaluation evaluation)
        {
            if (error is not null) return Outcome.Fail(Name, error);
            if (evaluation.Engine._databases?.Label(evaluation.Index) is not { } label)
            {
                // Hinter dem letzten Etikett der Datenbanken: leer; die zu große Menge meldet ValidateDatabases
                return Outcome.Of("");
            }
            return label.Values.TryGetValue(Name, out var value)
                ? Outcome.Of(value)
                : Outcome.Fail(Name, () => string.Format(CultureInfo.CurrentCulture, DatabaseStrings.Database_Error_NoRecords, database));
        }
    }
}
