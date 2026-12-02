// SPDX-License-Identifier: MIT
using System.Globalization;
using Plakette.Core.Data.Databases;
using Plakette.Core.Model;
using Plakette.Core.Resources;

namespace Plakette.Core.Forms;

// Ablaufsteuerung (Schleifen, Versuchen) und Formularaktionen (Tabellen, Fokus, anderes Formular, Übersetzung, Eigenschaften)
internal sealed partial class FormRun
{
    /// <summary>Größte Zahl der Runden einer Zählschleife.</summary>
    internal const long MaxLoopRounds = 1_000_000;

    private async Task ForLoopAsync(FormAction action, int depth, CancellationToken ct)
    {
        long start = Number(action, "start"), end = Number(action, "end"), step = Number(action, "step");
        if (step == 0) throw new FormActionException(FormStrings.Form_Run_StepZero);
        long rounds = (end - start) / step + 1;
        if (rounds > MaxLoopRounds) throw new FormActionException(Format(FormStrings.Form_Run_TooManyRounds, rounds, MaxLoopRounds));
        string variable = Raw(action, "variable");
        int index = 0;
        for (long value = start; step > 0 ? value <= end : value >= end; value += step)
        {
            ct.ThrowIfCancellationRequested();
            long current = value;
            await LoopRoundAsync(action, depth, index++, async () =>
            {
                if (variable.Length > 0) await SetAsync(variable, current.ToString(CultureInfo.InvariantCulture), ct).ConfigureAwait(false);
                await ChildrenAsync(action, depth, ct).ConfigureAwait(false);
            }).ConfigureAwait(false);
        }
    }

    private async Task ForEachRecordAsync(FormAction action, int depth, CancellationToken ct)
    {
        string name = Raw(action, "database");
        var state = session.Database(name) ?? throw new FormActionException(Format(FormStrings.Form_Run_DatabaseUnknown, name));
        if (!state.Loaded) session.LoadDatabase(name, ct);
        if (state.Error is { } error) throw new FormActionException(error);
        var mapping = Pairs(Raw(action, "mapping"));
        string indexVariable = Raw(action, "indexVariable");
        int previous = state.Current;
        try
        {
            for (int row = 0; row < state.Records.Count; row++)
            {
                ct.ThrowIfCancellationRequested();
                int current = row;
                await LoopRoundAsync(action, depth, row, async () =>
                {
                    state.Current = current;
                    await AssignRecordAsync(state, current, mapping, ct).ConfigureAwait(false);
                    if (indexVariable.Length > 0) await SetAsync(indexVariable, (current + 1).ToString(CultureInfo.InvariantCulture), ct).ConfigureAwait(false);
                    await ChildrenAsync(action, depth, ct).ConfigureAwait(false);
                }).ConfigureAwait(false);
            }
        }
        finally
        {
            state.Current = previous;
        }
    }

    /// <summary>Werte eines Datensatzes in Variablen: Zuordnung „Feld=Variable“; ohne Zuordnung die Variablen mit dem Namen der Felder.</summary>
    private async Task AssignRecordAsync(FormDatabaseState state, int row, List<(string Key, string Value)> mapping, CancellationToken ct)
    {
        var records = state.Records;
        if (mapping.Count == 0)
        {
            for (int c = 0; c < records.Columns.Count; c++)
                if (session.Values.Contains(records.Columns[c]) && !session.Values.IsSystem(records.Columns[c]))
                    await SetAsync(records.Columns[c], records.Value(row, c) ?? "", ct).ConfigureAwait(false);
            return;
        }
        foreach (var (field, variable) in mapping)
        {
            int column = records.IndexOf(field);
            if (column < 0) throw new FormActionException(Format(FormStrings.Form_Run_FieldUnknown, field, state.Source.Name));
            await SetAsync(variable, records.Value(row, column) ?? "", ct).ConfigureAwait(false);
        }
    }

    /// <summary>Versuchen (FO-274): Zweig „Ausführen“; bei einem Fehler Fehlertext in die Variable und Zweig „Bei Fehler“.</summary>
    private async Task TryAsync(FormAction action, int depth, CancellationToken ct)
    {
        var branches = action.Actions ?? [];
        var tryDo = branches.FirstOrDefault(a => a.Type == FormActionTypes.TryDo);
        var onError = branches.FirstOrDefault(a => a.Type == FormActionTypes.TryOnError);
        try
        {
            if (tryDo is not null) await ExecuteListAsync(tryDo.Actions ?? [], depth + 1, ct).ConfigureAwait(false);
        }
        catch (FormRunException ex)
        {
            string message = ex.InnerException?.Message ?? ex.Message;
            if (action.ErrorVariable is { } variable) session.Values.Set(variable, message);
            session.Log(FormTraceKind.Warning, Format(FormStrings.Form_Trace_Caught, NameOf(action), message), action.Id, depth);
            if (onError is not null) await ExecuteListAsync(onError.Actions ?? [], depth + 1, ct).ConfigureAwait(false);
        }
    }

    // ================= Tabellen =================

    private (FormObject Table, FormDatabaseState State) Table(FormAction action, CancellationToken ct)
    {
        string id = Raw(action, "table");
        var form = session.Current ?? throw new FormActionException(FormStrings.Form_Run_NoForm);
        var table = form.FindObject(id);
        if (table is null || table.Type != FormObjectTypes.DatabaseTable) throw new FormActionException(Format(FormStrings.Form_Run_TableUnknown, id));
        string database = table.Get("database");
        var state = session.Database(database) ?? throw new FormActionException(Format(FormStrings.Form_Run_DatabaseUnknown, database));
        if (!state.Loaded) session.LoadDatabase(database, ct);
        if (state.Error is { } error) throw new FormActionException(error);
        return (table, state);
    }

    private async Task GetSelectedTableRowAsync(FormAction action, CancellationToken ct)
    {
        var (_, state) = Table(action, ct);
        if (state.Current < 0 || state.Current >= state.Records.Count) throw new FormActionException(FormStrings.Form_Run_NoRowSelected);
        string value;
        if (Raw(action, "mode") == "field")
        {
            string field = Raw(action, "field");
            value = state.Value(field) ?? throw new FormActionException(Format(FormStrings.Form_Run_FieldUnknown, field, state.Source.Name));
        }
        else value = (state.Current + 1).ToString(CultureInfo.InvariantCulture);
        await SetAsync(Raw(action, "variable"), value, ct).ConfigureAwait(false);
    }

    private Task SelectTableRow(FormAction action)
    {
        var (table, state) = Table(action, CancellationToken.None);
        List<int> rows;
        if (Raw(action, "field") is { Length: > 0 } field)
        {
            int column = state.Records.IndexOf(field);
            if (column < 0) throw new FormActionException(Format(FormStrings.Form_Run_FieldUnknown, field, state.Source.Name));
            string value = Text(action, "value");
            rows = Enumerable.Range(0, state.Records.Count).Where(r => string.Equals(state.Records.Value(r, column), value, StringComparison.OrdinalIgnoreCase)).ToList();
        }
        else
        {
            long number = Number(action, "rowNumber");
            rows = number >= 1 && number <= state.Records.Count ? [(int)number - 1] : [];
        }
        if (rows.Count == 0) throw new FormActionException(FormStrings.Form_Run_RowNotFound);
        if (Raw(action, "selection") != "add") state.Selected.Clear();
        foreach (var row in rows) if (!state.Selected.Contains(row)) state.Selected.Add(row);
        state.Current = rows[0];
        session.Host.ObjectChanged(table.Id);
        return Task.CompletedTask;
    }

    private async Task ForEveryTableRecordAsync(FormAction action, int depth, CancellationToken ct)
    {
        var (table, state) = Table(action, ct);
        var rows = Flag(action, "selectedOnly")
            ? (state.Selected.Count > 0 ? state.Selected.ToList() : state.Current >= 0 ? [state.Current] : [])
            : Enumerable.Range(0, state.Records.Count).ToList();
        int previous = state.Current;
        try
        {
            for (int i = 0; i < rows.Count; i++)
            {
                int row = rows[i];
                await LoopRoundAsync(action, depth, i, async () =>
                {
                    state.Current = row;
                    foreach (var column in table.Columns ?? [])
                    {
                        if (column.Variable is not { Length: > 0 } variable) continue;
                        int c = state.Records.IndexOf(column.Field);
                        if (c >= 0) await SetAsync(variable, state.Records.Value(row, c) ?? "", ct).ConfigureAwait(false);
                    }
                    await ChildrenAsync(action, depth, ct).ConfigureAwait(false);
                }).ConfigureAwait(false);
            }
        }
        finally
        {
            state.Current = previous;
        }
    }

    private Task RefreshTable(FormAction action, CancellationToken ct)
    {
        var (table, _) = Table(action, ct);
        var state = session.LoadDatabase(table.Get("database"), ct)!;
        if (state.Error is { } error) throw new FormActionException(error);
        session.Host.ObjectChanged(table.Id);
        return Task.CompletedTask;
    }

    private Task ImportIntoTable(FormAction action)
    {
        string id = Raw(action, "table");
        var form = session.Current ?? throw new FormActionException(FormStrings.Form_Run_NoForm);
        var table = form.FindObject(id);
        if (table is null || table.Type != FormObjectTypes.DatabaseTable) throw new FormActionException(Format(FormStrings.Form_Run_TableUnknown, id));
        string path = PathOf(Text(action, "file"));
        var info = new FileInfo(path);
        if (!info.Exists) throw new FormActionException(Format(FormStrings.Form_Run_FileNotFound, path));
        if (info.Length > MaxReadBytes) throw new FormActionException(Format(FormStrings.Form_Run_FileTooLarge, path, MaxReadBytes / (1024 * 1024)));
        var rows = VariableData.Rows(File.ReadAllText(path, EncodingOf(Raw(action, "encoding"))), SeparatorOf(Raw(action, "separator")));
        if (rows.Count == 0) throw new FormActionException(FormStrings.Form_Run_NoRecords);
        bool header = Flag(action, "hasHeader");
        int width = rows.Max(r => r.Count);
        var columns = header ? rows[0].Select(c => c.Trim()).ToList() : [];
        for (int i = columns.Count; i < width; i++) columns.Add("Field" + (i + 1).ToString(CultureInfo.InvariantCulture));
        var data = rows.Skip(header ? 1 : 0).Select(r => Enumerable.Range(0, width).Select(i => i < r.Count ? r[i] : (string?)null).ToArray()).ToList();
        session.SetRecords(table.Get("database"), new RecordSet(columns, data));
        session.Host.ObjectChanged(table.Id);
        return Task.CompletedTask;
    }

    // ================= Formular =================

    private Task MoveFocus(FormAction action)
    {
        if (Raw(action, "target") == "first")
        {
            session.Host.MoveFocus(null);
            return Task.CompletedTask;
        }
        string id = Raw(action, "object");
        if (session.Current?.FindObject(id) is null) throw new FormActionException(Format(FormStrings.Form_Run_ObjectUnknown, id));
        session.Host.MoveFocus(id);
        return Task.CompletedTask;
    }

    private async Task OpenFormAsync(FormAction action, CancellationToken ct)
    {
        string id = Raw(action, "form");
        if (session.FindForm(id) is null || string.IsNullOrEmpty(id)) throw new FormActionException(Format(FormStrings.Form_Run_FormUnknown, id));
        if (Flag(action, "resetValues"))
            foreach (var name in session.Values.Names) if (!session.Values.IsSystem(name)) session.Values.Reset(name);
        await session.OpenAsync(id, Flag(action, "returnToPrevious"), ct).ConfigureAwait(false);
    }

    /// <summary>Texte, die eine Übersetzung ersetzt.</summary>
    private static readonly string[] TranslatedProperties = ["caption", "tooltip", "values"];

    private Task TranslateForm(FormAction action)
    {
        var form = session.Current ?? throw new FormActionException(FormStrings.Form_Run_NoForm);
        string language = Text(action, "language").Trim();
        if (language.Length == 0) throw new FormActionException(FormStrings.Form_Run_LanguageMissing);
        // Übersetzungen der Aktion, sonst die des Formulars: Zeilen „Sprache|Text=Übersetzung“ bzw. „Text=Übersetzung“
        var table = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var line in Lines(Raw(action, "translations")).Concat(Lines(form.Get("translations"))))
        {
            string entry = line;
            int bar = entry.IndexOf('|');
            if (bar > 0)
            {
                if (!string.Equals(entry[..bar].Trim(), language, StringComparison.OrdinalIgnoreCase)) continue;
                entry = entry[(bar + 1)..];
            }
            int eq = entry.IndexOf('=');
            if (eq <= 0) continue;
            table.TryAdd(entry[..eq].Trim(), entry[(eq + 1)..].Trim());
        }
        foreach (var obj in form.AllObjects())
        {
            bool changed = false;
            foreach (var key in TranslatedProperties)
            {
                if (!obj.Properties.TryGetValue(key, out var text) && FormCatalog.Object(obj.Type)?.Find(key) is not { } p) continue;
                text = obj.Get(key);
                string translated = key == "values"
                    ? string.Join('\n', Lines(text).Select(l => table.GetValueOrDefault(l, l)))
                    : table.GetValueOrDefault(text, text);
                if (translated == text) continue;
                obj.Set(key, translated);
                changed = true;
            }
            if (changed) session.Host.ObjectChanged(obj.Id);
        }
        if (table.TryGetValue(form.Get("title"), out var title)) form.Set("title", title);
        session.Language = language;
        session.Host.FormChanged();
        return Task.CompletedTask;
    }

    private Task SetObjectProperty(FormAction action)
    {
        var form = session.Current ?? throw new FormActionException(FormStrings.Form_Run_NoForm);
        string id = Raw(action, "object");
        var obj = form.FindObject(id) ?? throw new FormActionException(Format(FormStrings.Form_Run_ObjectUnknown, id));
        string key = Raw(action, "property").Trim();
        var descriptor = FormCatalog.Object(obj.Type);
        var property = descriptor?.Find(key) ?? throw new FormActionException(Format(FormStrings.Form_Run_PropertyUnknown, key, obj.Name));
        string value = Text(action, "value");
        if (property.Kind == FormValueKind.Boolean) value = FormAccess.Text(FormAccess.IsTrue(value));
        else if (property.Kind == FormValueKind.Choice && property.Choices is { } choices && !choices.Contains(value, StringComparer.Ordinal))
            throw new FormActionException(Format(FormStrings.Form_Run_ChoiceInvalid, value, FormCatalog.PropertyName(key)));
        obj.Set(key, value);
        session.Host.ObjectChanged(obj.Id);
        return Task.CompletedTask;
    }
}
