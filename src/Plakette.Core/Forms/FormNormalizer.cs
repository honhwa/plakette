// SPDX-License-Identifier: MIT
using Plakette.Core.Model;

namespace Plakette.Core.Forms;

/// <summary>
/// Normalisieren der Formulare nach dem Laden (Spezifikation 0.2 §5.4): null-Listen und -Texte ersetzt, Einstellungen und
/// Parameter mit dem Standard des Katalogs entfernt (Kapitel 14 FO-098), Kennungen der Objekte und Aktionen eindeutig im
/// Formular (deterministisch <c>object-N</c>, <c>action-N</c>), „Versuchen“ mit genau seinen zwei festen Zweigen.
/// Unbekannte Arten und Einträge bleiben unverändert stehen; die Prüfung (<see cref="FormValidator"/>) meldet sie.
/// </summary>
public static class FormNormalizer
{
    /// <summary>Normalisiert ein Formular an Ort und Stelle.</summary>
    public static void Normalize(FormDefinition form)
    {
        ArgumentNullException.ThrowIfNull(form);
        form.Id ??= "";
        form.Name ??= "";
        form.Description ??= "";
        if (string.IsNullOrWhiteSpace(form.ScriptLanguage)) form.ScriptLanguage = null;
        else form.ScriptLanguage = form.ScriptLanguage.Trim();
        form.Properties = Clean(form.Properties, key => FormCatalog.FindFormProperty(key)?.Default);
        form.Objects = (form.Objects ?? []).Where(o => o is not null).ToList();
        foreach (var obj in form.Objects) NormalizeObject(obj);
        form.Events = NormalizeEvents(form.Events);
        form.Databases = (form.Databases ?? []).Where(d => d is not null).ToList();
        form.SerialPorts = (form.SerialPorts ?? []).Where(p => p is not null).ToList();
        foreach (var port in form.SerialPorts)
        {
            port.Port ??= "";
            port.Variable ??= "";
            port.InitData ??= "";
            port.FilterStart ??= "";
            port.FilterEnd ??= "";
            port.Parity = Pick(port.Parity, "none", "odd", "even", "mark", "space");
            port.StopBits = Pick(port.StopBits, "one", "onePointFive", "two");
            port.Handshake = Pick(port.Handshake, "none", "xOnXOff", "requestToSend");
            port.BaudRate = Math.Clamp(port.BaudRate, 50, 4_000_000);
            port.DataBits = Math.Clamp(port.DataBits, 5, 8);
        }

        // Kennungen eindeutig im Formular: Objekte (auch in Gruppen) und Aktionen
        var objectIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var objects = form.AllObjects().ToList();
        foreach (var obj in objects)
        {
            if (obj.Id.Length == 0 || !objectIds.Add(obj.Id)) obj.Id = "";
        }
        foreach (var obj in objects.Where(o => o.Id.Length == 0))
        {
            obj.Id = FormAccess.NewId("object-", objectIds);
            objectIds.Add(obj.Id);
        }
        var actionIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var actions = form.AllBindings().SelectMany(b => FormAccess.AllActions(b.Binding.Actions)).Select(a => a.Action).ToList();
        foreach (var action in actions)
            if (action.Id.Length == 0 || !actionIds.Add(action.Id)) action.Id = "";
        foreach (var action in actions.Where(a => a.Id.Length == 0))
        {
            action.Id = FormAccess.NewId("action-", actionIds);
            actionIds.Add(action.Id);
        }
    }

    /// <summary>Normalisiert Aktionen außerhalb eines Formulars (an Variablen, <see cref="Data.Variable.OnChange"/>).</summary>
    public static List<FormAction> NormalizeActions(List<FormAction>? actions)
    {
        var list = (actions ?? []).Where(a => a is not null).ToList();
        foreach (var action in list) NormalizeAction(action);
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var all = FormAccess.AllActions(list).Select(a => a.Action).ToList();
        foreach (var action in all) if (action.Id.Length == 0 || !ids.Add(action.Id)) action.Id = "";
        foreach (var action in all.Where(a => a.Id.Length == 0))
        {
            action.Id = FormAccess.NewId("action-", ids);
            ids.Add(action.Id);
        }
        return list;
    }

    private static void NormalizeObject(FormObject obj)
    {
        obj.Type ??= "";
        obj.Id ??= "";
        obj.Name ??= "";
        var descriptor = FormCatalog.Object(obj.Type);
        obj.Properties = Clean(obj.Properties, key => descriptor?.Find(key)?.Default);
        obj.Events = NormalizeEvents(obj.Events);
        obj.Items = (obj.Items ?? []).Where(o => o is not null).ToList();
        foreach (var child in obj.Items) NormalizeObject(child);
        obj.Columns = (obj.Columns ?? []).Where(c => c is not null).ToList();
        foreach (var column in obj.Columns)
        {
            column.Field ??= "";
            column.Title ??= "";
            if (string.IsNullOrWhiteSpace(column.Alias)) column.Alias = null;
            if (string.IsNullOrWhiteSpace(column.Variable)) column.Variable = null;
            if (string.IsNullOrWhiteSpace(column.Style)) column.Style = null;
            if (column.Width is { } w && (!double.IsFinite(w) || w <= 0)) column.Width = null;
        }
    }

    private static List<FormEventBinding> NormalizeEvents(List<FormEventBinding>? events)
    {
        var list = (events ?? []).Where(e => e is not null).ToList();
        foreach (var binding in list)
        {
            binding.Event ??= "";
            binding.Actions = (binding.Actions ?? []).Where(a => a is not null).ToList();
            foreach (var action in binding.Actions) NormalizeAction(action);
        }
        return list;
    }

    private static void NormalizeAction(FormAction action)
    {
        action.Type ??= "";
        action.Id ??= "";
        action.Name ??= "";
        action.Description ??= "";
        if (string.IsNullOrWhiteSpace(action.Condition)) action.Condition = null;
        if (string.IsNullOrWhiteSpace(action.ErrorVariable)) action.ErrorVariable = null;
        else action.ErrorVariable = action.ErrorVariable.Trim();
        if (action.EditorHeight is { } h && (!double.IsFinite(h) || h <= 0)) action.EditorHeight = null;
        var descriptor = FormCatalog.Action(action.Type);
        action.Parameters = Clean(action.Parameters, key => descriptor?.Find(key)?.Default);
        action.Actions = (action.Actions ?? []).Where(a => a is not null).ToList();
        if (action.Type == FormActionTypes.Try)
        {
            // Genau die zwei festen Zweige in fester Reihenfolge (FO-274); fremde Kinder kommen in „Ausführen“
            var tryDo = action.Actions.FirstOrDefault(a => a.Type == FormActionTypes.TryDo) ?? new FormAction { Type = FormActionTypes.TryDo };
            var onError = action.Actions.FirstOrDefault(a => a.Type == FormActionTypes.TryOnError) ?? new FormAction { Type = FormActionTypes.TryOnError };
            var strays = action.Actions.Where(a => a.Type is not (FormActionTypes.TryDo or FormActionTypes.TryOnError)).ToList();
            tryDo.Actions = [.. tryDo.Actions ?? [], .. strays];
            action.Actions = [tryDo, onError];
        }
        foreach (var child in action.Actions) NormalizeAction(child);
    }

    private static SortedDictionary<string, string> Clean(SortedDictionary<string, string>? values, Func<string, string?> defaultOf)
    {
        var result = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var (key, value) in values ?? [])
        {
            if (string.IsNullOrEmpty(key) || value is null) continue;
            if (defaultOf(key) is { } def && def == value) continue;
            result[key] = value;
        }
        return result;
    }

    private static string Pick(string? value, params string[] allowed) =>
        allowed.FirstOrDefault(a => string.Equals(a, value?.Trim(), StringComparison.OrdinalIgnoreCase)) ?? allowed[0];
}
