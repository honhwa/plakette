// SPDX-License-Identifier: MIT
using System.Text.Json;
using System.Text.Json.Nodes;
using Plakette.Core.Format;
using Plakette.Core.Model;

namespace Plakette.Core.Forms;

/// <summary>
/// Eigene Zwischenablageformate für Formularobjekte und Aktionen (Kapitel 14 UI-542, UI-543): JSON mit der Kennung
/// <c>"plakette": "formObjects"</c> bzw. <c>"formActions"</c> und den Einträgen im Dateiformat. Beim Einfügen bekommen alle
/// Teile neue Kennungen.
/// </summary>
public static class FormClipboard
{
    /// <summary>Kennung der Formularobjekte in der Zwischenablage.</summary>
    public const string ObjectsKind = "formObjects";

    /// <summary>Kennung der Aktionen in der Zwischenablage.</summary>
    public const string ActionsKind = "formActions";

    /// <summary>Tiefe Kopie eines Formulars über das Dateiformat.</summary>
    public static FormDefinition CopyForm(FormDefinition form)
    {
        ArgumentNullException.ThrowIfNull(form);
        return LabelFile.Deserialize(LabelFile.Serialize(new LabelDocument { Forms = [form] })).Forms[0];
    }

    /// <summary>Formularobjekte als Text für die Zwischenablage.</summary>
    public static string CopyObjects(IEnumerable<FormObject> objects) => Write(ObjectsKind, new FormDefinition { Objects = objects.ToList() });

    /// <summary>Aktionen als Text für die Zwischenablage.</summary>
    public static string CopyActions(IEnumerable<FormAction> actions) =>
        Write(ActionsKind, new FormDefinition { Events = [new FormEventBinding { Event = "clipboard", Actions = actions.ToList() }] });

    private static string Write(string kind, FormDefinition carrier)
    {
        var node = JsonNode.Parse(LabelFile.Serialize(new LabelDocument { Forms = [carrier] }))!.AsObject();
        var form = node["forms"]![0]!.AsObject();
        var result = new JsonObject { ["plakette"] = kind };
        if (kind == ObjectsKind) result["objects"] = form["objects"]?.DeepClone() ?? new JsonArray();
        else result["actions"] = form["events"]?[0]?["actions"]?.DeepClone() ?? new JsonArray();
        return result.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
    }

    /// <summary>Formularobjekte aus der Zwischenablage mit neuen, im Formular eindeutigen Kennungen; null, wenn der Text keine enthält.</summary>
    public static List<FormObject>? PasteObjects(string? text, FormDefinition target)
    {
        ArgumentNullException.ThrowIfNull(target);
        var carrier = Read(text, ObjectsKind, "objects");
        if (carrier is null) return null;
        var taken = target.AllObjects().Select(o => o.Id).ToList();
        foreach (var obj in carrier.AllObjects())
        {
            obj.Id = FormAccess.NewId(obj.Type.Length > 0 ? obj.Type : "object", taken);
            taken.Add(obj.Id);
        }
        Renumber(carrier.AllBindings().SelectMany(b => b.Binding.Actions), target);
        return carrier.Objects;
    }

    /// <summary>Aktionen aus der Zwischenablage mit neuen Kennungen; null, wenn der Text keine enthält.</summary>
    public static List<FormAction>? PasteActions(string? text, FormDefinition? target)
    {
        var carrier = Read(text, ActionsKind, "actions");
        if (carrier is null) return null;
        var actions = carrier.Events.FirstOrDefault()?.Actions ?? [];
        Renumber(actions, target);
        return actions;
    }

    private static void Renumber(IEnumerable<FormAction> actions, FormDefinition? target)
    {
        var taken = target?.ActionIds().ToList() ?? [];
        foreach (var (action, _) in FormAccess.AllActions(actions.ToList()))
        {
            action.Id = FormAccess.NewId("action", taken);
            taken.Add(action.Id);
        }
    }

    private static FormDefinition? Read(string? text, string kind, string property)
    {
        try
        {
            return CarrierDocument(text, kind, property) is { } document ? LabelFile.Deserialize(document).Forms.FirstOrDefault() : null;
        }
        catch (Exception ex) when (ex is JsonException or LabelFileException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>
    /// Die Datei, als die der Text der Zwischenablage gelesen wird (ein Formular mit den Einträgen); null, wenn der Text keine
    /// Einträge dieser Art enthält. Spezifikation 0.3 E1: Formulare binden keine Druckersprache – Version 2 wie jede Datei ohne
    /// Sprache aus 0.3.
    /// </summary>
    /// <exception cref="JsonException">Kein JSON.</exception>
    internal static string? CarrierDocument(string? text, string kind, string property)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        if (JsonNode.Parse(text) is not JsonObject node || (string?)node["plakette"] != kind || node[property] is not JsonArray items) return null;
        var form = new JsonObject { ["id"] = "clipboard" };
        if (kind == ObjectsKind) form["objects"] = items.DeepClone();
        else form["events"] = new JsonArray(new JsonObject { ["event"] = "clipboard", ["actions"] = items.DeepClone() });
        var document = new JsonObject { ["formatVersion"] = LabelDocument.BaseFormatVersion, ["forms"] = new JsonArray(form) };
        return document.ToJsonString();
    }
}
