// SPDX-License-Identifier: MIT
using System.Globalization;
using Plakette.Core.Model;

namespace Plakette.Core.Forms;

/// <summary>
/// Lesen und Schreiben der Einstellungen von Formularen, Objekten und Aktionen mit den Standardwerten des Katalogs: Ein
/// fehlender Eintrag hat den Standard, ein Eintrag mit dem Standard wird entfernt (Standardwerte werden nicht gespeichert,
/// Kapitel 14 FO-098).
/// </summary>
public static class FormAccess
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>Wert einer Einstellung des Objekts (sonst der Standard der Art, sonst "").</summary>
    public static string Get(this FormObject obj, string key)
    {
        ArgumentNullException.ThrowIfNull(obj);
        if (obj.Properties is { } p && p.TryGetValue(key, out var value)) return value;
        return FormCatalog.Object(obj.Type)?.Find(key)?.Default ?? "";
    }

    /// <summary>Setzt eine Einstellung des Objekts; der Standard (bzw. null) entfernt den Eintrag.</summary>
    public static void Set(this FormObject obj, string key, string? value)
    {
        ArgumentNullException.ThrowIfNull(obj);
        obj.Properties ??= new SortedDictionary<string, string>(StringComparer.Ordinal);
        string def = FormCatalog.Object(obj.Type)?.Find(key)?.Default ?? "";
        if (value is null || value == def) obj.Properties.Remove(key);
        else obj.Properties[key] = value;
    }

    /// <summary>Wert einer Einstellung des Formulars (sonst der Standard).</summary>
    public static string Get(this FormDefinition form, string key)
    {
        ArgumentNullException.ThrowIfNull(form);
        if (form.Properties is { } p && p.TryGetValue(key, out var value)) return value;
        return FormCatalog.FindFormProperty(key)?.Default ?? "";
    }

    /// <summary>Setzt eine Einstellung des Formulars; der Standard (bzw. null) entfernt den Eintrag.</summary>
    public static void Set(this FormDefinition form, string key, string? value)
    {
        ArgumentNullException.ThrowIfNull(form);
        form.Properties ??= new SortedDictionary<string, string>(StringComparer.Ordinal);
        string def = FormCatalog.FindFormProperty(key)?.Default ?? "";
        if (value is null || value == def) form.Properties.Remove(key);
        else form.Properties[key] = value;
    }

    /// <summary>Wert eines Parameters der Aktion (sonst der Standard der Art).</summary>
    public static string Get(this FormAction action, string key)
    {
        ArgumentNullException.ThrowIfNull(action);
        if (action.Parameters is { } p && p.TryGetValue(key, out var value)) return value;
        return FormCatalog.Action(action.Type)?.Find(key)?.Default ?? "";
    }

    /// <summary>Setzt einen Parameter der Aktion; der Standard (bzw. null) entfernt den Eintrag.</summary>
    public static void Set(this FormAction action, string key, string? value)
    {
        ArgumentNullException.ThrowIfNull(action);
        action.Parameters ??= new SortedDictionary<string, string>(StringComparer.Ordinal);
        string def = FormCatalog.Action(action.Type)?.Find(key)?.Default ?? "";
        if (value is null || value == def) action.Parameters.Remove(key);
        else action.Parameters[key] = value;
    }

    /// <summary>Ja/nein aus einem Text (<c>true</c>, <c>1</c>, <c>yes</c>, <c>ja</c> ohne Groß-/Kleinschreibung).</summary>
    public static bool IsTrue(string? value) => value?.Trim().ToLowerInvariant() is "true" or "1" or "yes" or "ja" or "on" or "-1";

    /// <summary>Ganze Zahl aus einem Text (invariant); sonst <paramref name="fallback"/>.</summary>
    public static int ToInt(string? value, int fallback = 0) =>
        int.TryParse(value?.Trim(), NumberStyles.Integer, Inv, out var n) ? n : fallback;

    /// <summary>Zahl aus einem Text (invariant, auch mit Komma); sonst <paramref name="fallback"/>.</summary>
    public static double ToDouble(string? value, double fallback = 0) =>
        double.TryParse(value?.Trim().Replace(',', '.'), NumberStyles.Float, Inv, out var n) && double.IsFinite(n) ? n : fallback;

    /// <summary>Ja/nein als gespeicherter Text.</summary>
    public static string Text(bool value) => value ? "true" : "false";

    /// <summary>Zahl als gespeicherter Text (invariant).</summary>
    public static string Text(double value) => value.ToString(Inv);

    /// <summary>Alle Objekte eines Formulars, auch die Kinder von Gruppen (Tiefe zuerst, in Z-Reihenfolge).</summary>
    public static IEnumerable<FormObject> AllObjects(this FormDefinition form)
    {
        ArgumentNullException.ThrowIfNull(form);
        return Walk(form.Objects ?? []);
        static IEnumerable<FormObject> Walk(IEnumerable<FormObject> objects)
        {
            foreach (var obj in objects)
            {
                if (obj is null) continue;
                yield return obj;
                foreach (var child in Walk(obj.Items ?? [])) yield return child;
            }
        }
    }

    /// <summary>Das Objekt mit der Kennung (auch in Gruppen) oder null.</summary>
    public static FormObject? FindObject(this FormDefinition form, string? id) =>
        id is null ? null : form.AllObjects().FirstOrDefault(o => string.Equals(o.Id, id, StringComparison.OrdinalIgnoreCase));

    /// <summary>Alle Aktionen eines Baums (Tiefe zuerst) mit ihrer Tiefe.</summary>
    public static IEnumerable<(FormAction Action, IReadOnlyList<FormAction> Parents)> AllActions(IEnumerable<FormAction> actions)
    {
        var parents = new List<FormAction>();
        return Walk(actions, parents);
        static IEnumerable<(FormAction, IReadOnlyList<FormAction>)> Walk(IEnumerable<FormAction> list, List<FormAction> parents)
        {
            foreach (var action in list)
            {
                if (action is null) continue;
                yield return (action, parents.ToArray());
                parents.Add(action);
                foreach (var child in Walk(action.Actions ?? [], parents)) yield return child;
                parents.RemoveAt(parents.Count - 1);
            }
        }
    }

    /// <summary>Alle Ereignisse des Formulars und seiner Objekte (mit dem Objekt bzw. null für das Formular).</summary>
    public static IEnumerable<(FormObject? Owner, FormEventBinding Binding)> AllBindings(this FormDefinition form)
    {
        foreach (var binding in form.Events ?? []) if (binding is not null) yield return (null, binding);
        foreach (var obj in form.AllObjects())
            foreach (var binding in obj.Events ?? []) if (binding is not null) yield return (obj, binding);
    }

    /// <summary>Die Aktionen eines Ereignisses (leer, wenn es keine gibt).</summary>
    public static IReadOnlyList<FormAction> ActionsFor(IEnumerable<FormEventBinding>? events, string @event) =>
        (events ?? []).Where(b => b is not null && b.Event == @event).SelectMany(b => b.Actions ?? []).ToList();

    /// <summary>Hat das Objekt Aktionen an einem Ereignis (Ereignis-Marker im Designer)?</summary>
    public static bool HasEvents(this FormObject obj) => (obj.Events ?? []).Any(b => b is not null && (b.Actions?.Count ?? 0) > 0);

    /// <summary>Neue Kennung „Präfix + Nummer“, die es in <paramref name="taken"/> noch nicht gibt.</summary>
    public static string NewId(string prefix, IEnumerable<string> taken)
    {
        var set = new HashSet<string>(taken, StringComparer.OrdinalIgnoreCase);
        for (int i = 1; ; i++)
        {
            var id = prefix + i.ToString(Inv);
            if (!set.Contains(id)) return id;
        }
    }

    /// <summary>Ein neues Objekt der Art mit Standardgröße, Kennung und Namen (Name = Anzeigename der Art + Nummer).</summary>
    public static FormObject NewObject(FormDefinition form, string type, int left, int top)
    {
        ArgumentNullException.ThrowIfNull(form);
        var descriptor = FormCatalog.Object(type) ?? throw new ArgumentException(type, nameof(type));
        var all = form.AllObjects().ToList();
        var obj = new FormObject { Type = type, Id = NewId(type, all.Select(o => o.Id)) };
        obj.Name = obj.Id;
        obj.Set("left", left.ToString(Inv));
        obj.Set("top", top.ToString(Inv));
        obj.Set("width", descriptor.Width.ToString(Inv));
        obj.Set("height", descriptor.Height.ToString(Inv));
        return obj;
    }

    /// <summary>Eine neue Aktion der Art (Kennung eindeutig im Formular); „Versuchen“ bekommt seine beiden festen Zweige.</summary>
    public static FormAction NewAction(string type, IEnumerable<string> takenIds)
    {
        ArgumentNullException.ThrowIfNull(takenIds);
        var taken = takenIds.ToList();
        var action = new FormAction { Type = type, Id = NewId("action", taken) };
        taken.Add(action.Id);
        if (type == FormActionTypes.Try)
        {
            var tryDo = new FormAction { Type = FormActionTypes.TryDo, Id = NewId("action", taken) };
            taken.Add(tryDo.Id);
            var onError = new FormAction { Type = FormActionTypes.TryOnError, Id = NewId("action", taken) };
            action.Actions = [tryDo, onError];
        }
        return action;
    }

    /// <summary>Alle Kennungen von Aktionen eines Formulars (für neue, eindeutige Kennungen).</summary>
    public static IEnumerable<string> ActionIds(this FormDefinition form) =>
        form.AllBindings().SelectMany(b => AllActions(b.Binding.Actions ?? [])).Select(a => a.Action.Id ?? "");
}
