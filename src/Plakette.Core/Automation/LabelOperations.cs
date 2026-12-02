// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Plakette.Core.Data;
using Plakette.Core.Export;
using Plakette.Core.Extensibility;
using Plakette.Core.Format;
using Plakette.Core.Model;
using Plakette.Core.Printing;
using Plakette.Core.Rendering;
using Plakette.Core.Rendering.Images;
using Plakette.Core.Resources;
using Plakette.Core.Security;
using Plakette.Core.Settings;
using Plakette.Core.Settings.Policies;

namespace Plakette.Core.Automation;

/// <summary>Ergebnis von <see cref="LabelOperations"/> (Spezifikation 0.3 §6.3).</summary>
/// <param name="Revision">Revision danach (bei <c>dryRun</c> unverändert).</param>
/// <param name="Created">
/// Neue Objekte (Kennungen, auch die Kinder) und Datenquellen (<c>variable:Name</c>, <c>function:Name</c>, <c>database:Name</c>).
/// Fehlt einem neuen Objekt die Kennung, wird sie aus Dokument und Lauf abgeleitet: Probelauf und echter Lauf liefern dieselbe.
/// </param>
/// <param name="Changed">Geänderte Objekte, Einrichtungen (<c>setup:&lt;Etikett&gt;</c>) und Datenquellen.</param>
/// <param name="Deleted">Entfernte Objekte (auch die Kinder) und Datenquellen.</param>
/// <param name="Issues">Neue und behobene Befunde der Prüfregeln, Zahl der übrigen.</param>
/// <param name="DryRun">Nur geprüft, nichts übernommen.</param>
public sealed record OperationResult(int Revision, IReadOnlyList<string> Created, IReadOnlyList<string> Changed, IReadOnlyList<string> Deleted,
    IssueDiff Issues, bool DryRun)
{
    /// <summary>Als JSON <c>{revision, created[], changed[], deleted[], issues:{new[], resolved[], remaining}, dryRun}</c>.</summary>
    public JsonObject ToJson() => new()
    {
        ["revision"] = Revision,
        ["created"] = new JsonArray([.. Created.Select(c => (JsonNode)c)]),
        ["changed"] = new JsonArray([.. Changed.Select(c => (JsonNode)c)]),
        ["deleted"] = new JsonArray([.. Deleted.Select(c => (JsonNode)c)]),
        ["issues"] = Issues.ToJson(),
        ["dryRun"] = DryRun,
    };
}

/// <summary>
/// Operationen der KI auf einem Etikett (Spezifikation 0.3 §6.3, <c>label_edit</c>): <c>add</c>, <c>update</c>, <c>delete</c>,
/// <c>order</c>, <c>setup</c>, <c>addVariable</c>/<c>updateVariable</c>/<c>deleteVariable</c>, dasselbe für Funktionen und
/// Datenbanken, <c>group</c>, <c>ungroup</c>. Höchstens <see cref="AutomationLimits.MaxOperations"/> je Aufruf, <b>alles oder
/// nichts</b>: Die Operationen laufen auf einer Kopie, danach <see cref="LabelValidator.Normalize"/> und
/// <see cref="LabelValidator.Validate"/>; übernommen wird nur, wenn keine Operation scheitert. Befunde der Prüfregeln
/// verhindern nichts, sie stehen im Ergebnis.
/// </summary>
/// <remarks>
/// <c>set</c> ist ein JSON Merge Patch (<see cref="MergePatch"/>) auf das Objekt im Dateiformat; <c>null</c> setzt auf den
/// Standard zurück. Eine unbekannte Eigenschaft oder ein falscher Typ lehnt ab (<see cref="AutomationCodes.OperationProperty"/>
/// mit JSON-Pfad und Schema-Ausschnitt), ebenso abgeschaltete Arten (<see cref="AutomationCodes.OperationFeatureDisabled"/>),
/// eigene Druckerbefehle und dauerhafte RFID-Sperren (<see cref="AutomationCodes.OperationExcluded"/>, §1.2). Ein geschütztes
/// oder schreibgeschützt geöffnetes Dokument ist nur lesbar (<see cref="AutomationCodes.OperationProtected"/>). Der Aufrufer
/// hält beim Ändern eines Dokuments des Arbeitsbereichs dessen Sperre (<see cref="WorkspaceDocument.Gate"/>).
/// </remarks>
public static class LabelOperations
{
    /// <summary>Die Arten von Operationen in fester Reihenfolge.</summary>
    public static IReadOnlyList<string> Kinds { get; } =
    [
        "add", "update", "delete", "order", "setup",
        "addVariable", "updateVariable", "deleteVariable",
        "addFunction", "updateFunction", "deleteFunction",
        "addDatabase", "updateDatabase", "deleteDatabase",
        "group", "ungroup",
    ];

    /// <summary>
    /// Wendet die Operationen auf ein Dokument des Arbeitsbereichs an (oder prüft sie nur, <paramref name="dryRun"/>): Betriebsart,
    /// Schutz und Revision zuerst, dann alles oder nichts.
    /// </summary>
    /// <exception cref="AutomationException">Abgelehnt (Code und übersetzte Meldung; bei einer Operation mit <c>index</c>, <c>path</c>, <c>schema</c>).</exception>
    public static OperationResult Apply(WorkspaceDocument target, JsonNode? operations, AutomationPolicy policy, int? expectedRevision = null,
        string? description = null, bool dryRun = false, IClock? clock = null)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(policy);
        policy.Demand(AutomationAction.Edit);
        if (target.ReadOnly) throw new AutomationException(AutomationCodes.OperationProtected, AutomationStrings.Automation_Op_ReadOnly);
        if (expectedRevision is { } expected && expected != target.Revision)
            throw new AutomationException(AutomationCodes.OperationRevision,
                string.Format(CultureInfo.CurrentCulture, AutomationStrings.Automation_Op_Revision, target.Revision, expected))
            { Details = new JsonObject { ["revision"] = target.Revision } };
        var (document, result) = Run(target.Document, operations, policy.Settings, clock ?? SystemClock.Instance);
        if (dryRun) return result with { Revision = target.Revision, DryRun = true };
        int count = operations is JsonArray list ? list.Count : 0;
        var text = Describe(description, count);
        return result with { Revision = target.Replace(document, text) };
    }

    /// <summary>
    /// Nimmt bis zu <paramref name="steps"/> Änderungen eines Dokuments des Arbeitsbereichs zurück (<c>label_undo</c>): wie
    /// <see cref="Apply"/> erst Richtlinie und Betriebsart (<see cref="AutomationAction.Edit"/>), dann Schreibschutz und
    /// Kennwortschutz. Der Aufrufer hält die Sperre des Dokuments (<see cref="WorkspaceDocument.Gate"/>).
    /// </summary>
    /// <returns>Die zurückgenommenen Schritte, neueste zuerst (leer, wenn es keine gibt).</returns>
    /// <exception cref="AutomationException">Abgelehnt (<see cref="AutomationCodes.Disabled"/>, <see cref="AutomationCodes.Mode"/>, <see cref="AutomationCodes.OperationProtected"/>).</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="steps"/> kleiner als 1.</exception>
    public static IReadOnlyList<UndoneStep> Undo(WorkspaceDocument target, int steps, AutomationPolicy policy)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(policy);
        ArgumentOutOfRangeException.ThrowIfLessThan(steps, 1);
        policy.Demand(AutomationAction.Edit);
        if (target.ReadOnly) throw new AutomationException(AutomationCodes.OperationProtected, AutomationStrings.Automation_Op_ReadOnly);
        if (target.Protected) throw new AutomationException(AutomationCodes.OperationProtected, AutomationStrings.Automation_Op_Protected);
        return target.Undo(steps);
    }

    /// <summary>
    /// Wendet die Operationen auf eine Kopie von <paramref name="document"/> an und gibt die Kopie zurück; das Dokument selbst
    /// bleibt unverändert (auch bei einem Fehler).
    /// </summary>
    /// <exception cref="AutomationException">Abgelehnt.</exception>
    public static (LabelDocument Document, OperationResult Result) Run(LabelDocument document, JsonNode? operations, PlaketteSettings settings, IClock? clock = null)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(settings);
        if (document.Protection is not null) throw new AutomationException(AutomationCodes.OperationProtected, AutomationStrings.Automation_Op_Protected);
        if (operations is not JsonArray list)
            throw new AutomationException(AutomationCodes.OperationInvalid, AutomationStrings.Automation_Op_NotList);
        AutomationLimits.CheckOperations(list.Count);

        var before = AutomationIssues.Validate(document);
        var serialized = LabelFile.Serialize(document);
        var copy = LabelFile.DeserializeExact(serialized);
        LabelImages.SetBaseDirectory(copy, LabelImages.BaseDirectory(document));
        // Vorher bereinigen: danach darf Normalize keine Kennung mehr ändern (Prüfung unten)
        LabelValidator.Normalize(copy);
        var seed = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(serialized)));
        var run = new OperationRun(copy, settings, clock ?? SystemClock.Instance, seed);
        for (int i = 0; i < list.Count; i++) run.Apply(i, list[i]);
        // Kennungen vor dem Bereinigen merken: Normalize benennt doppelte still um – das darf nie ein Objekt treffen
        var ids = ItemTree.All(copy).Select(l => (l.Item, l.Item.Id)).ToList();
        LabelValidator.Normalize(copy);
        foreach (var (item, id) in ids)
            if (!string.Equals(item.Id, id, StringComparison.Ordinal))
                throw new AutomationException(AutomationCodes.OperationConflict, string.Format(CultureInfo.CurrentCulture, AutomationStrings.Automation_Op_IdTaken, id));
        var after = AutomationIssues.Validate(copy);
        return (copy, new OperationResult(0, run.Created, run.Changed, run.Deleted, AutomationIssues.Diff(before, after), false));
    }

    /// <summary>Höchstlänge der Beschreibung eines Schritts in Zeichen.</summary>
    internal const int MaxDescriptionChars = 120;

    /// <summary>
    /// Beschreibung eines Schritts: die der KI (einzeilig – Steuerzeichen und Zeilen-/Absatztrenner werden Leerzeichen –,
    /// gekürzt, ohne ein Ersatzpaar zu teilen), sonst „n Operationen“.
    /// </summary>
    internal static string Describe(string? description, int count)
    {
        var text = new string((description ?? "").Select(c => char.IsControl(c)
            || CharUnicodeInfo.GetUnicodeCategory(c) is UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator ? ' ' : c).ToArray()).Trim();
        if (text.Length > MaxDescriptionChars)
        {
            int length = char.IsHighSurrogate(text[MaxDescriptionChars - 1]) ? MaxDescriptionChars - 1 : MaxDescriptionChars;
            text = text[..length].TrimEnd();
        }
        return text.Length > 0 ? text : string.Format(CultureInfo.CurrentCulture, AutomationStrings.Automation_History_Edit, count);
    }

    /// <summary>Ein Lauf über alle Operationen eines Aufrufs auf der Kopie.</summary>
    private sealed class OperationRun(LabelDocument document, PlaketteSettings settings, IClock clock, string seed)
    {
        private int _index;
        private int _nextId;
        private Dictionary<string, int> _features = FeatureCounts(document);
        private HashSet<string> _risks = RiskKeys(document);
        private HashSet<string> _links = Links(document).Select(l => l.Key).ToHashSet(StringComparer.Ordinal);

        public List<string> Created { get; } = [];
        public List<string> Changed { get; } = [];
        public List<string> Deleted { get; } = [];

        private string Path(string name) => "operations[" + _index.ToString(CultureInfo.InvariantCulture) + "]" + (name.Length > 0 ? "." + name : "");

        public void Apply(int index, JsonNode? node)
        {
            _index = index;
            if (node is not JsonObject op) throw Fail(AutomationCodes.OperationInvalid, AutomationStrings.Automation_Op_NotObject);
            var kind = Text(op, "op") ?? throw Fail(AutomationCodes.OperationInvalid, Format(AutomationStrings.Automation_Op_Missing, "op"), Path("op"));
            switch (kind)
            {
                case "add": Add(op); break;
                case "update": Update(op); break;
                case "delete": Delete(op); break;
                case "order": Order(op); break;
                case "setup": Setup(op); break;
                case "addVariable": AddSource(op, SourceKind.Variable); break;
                case "updateVariable": UpdateSource(op, SourceKind.Variable); break;
                case "deleteVariable": DeleteSource(op, SourceKind.Variable); break;
                case "addFunction": AddSource(op, SourceKind.Function); break;
                case "updateFunction": UpdateSource(op, SourceKind.Function); break;
                case "deleteFunction": DeleteSource(op, SourceKind.Function); break;
                case "addDatabase": AddSource(op, SourceKind.Database); break;
                case "updateDatabase": UpdateSource(op, SourceKind.Database); break;
                case "deleteDatabase": DeleteSource(op, SourceKind.Database); break;
                case "group": Group(op); break;
                case "ungroup": Ungroup(op); break;
                default:
                    throw Fail(AutomationCodes.OperationInvalid, Format(AutomationStrings.Automation_Op_Unknown, kind, string.Join(", ", Kinds)), Path("op"));
            }
            CheckGuards();
        }

        // ================= Objekte =================

        private void Add(JsonObject op)
        {
            var itemNode = op["item"] as JsonObject ?? throw Missing("item");
            Validate(itemNode, SchemaSections.Reference(typeof(LabelItem)), "item");
            var (labelIndex, label) = LabelOf(op);
            // Auf einer Kopie: die Eingabe des Aufrufers bleibt unverändert (Probelauf und echter Lauf mit demselben Knoten)
            itemNode = (JsonObject)itemNode.DeepClone();
            ClaimIds(itemNode, "item", LabelIds(label), null);
            var item = Read<LabelItem>(itemNode, "item");

            var page = FindPage(label, Text(op, "page"));
            var after = Text(op, "after");
            var layer = Text(op, "layer");
            if (after is not null)
            {
                var place = Locate(after, labelIndex, "after");
                if (place.Container is null) throw Fail(AutomationCodes.OperationInvalid, Format(AutomationStrings.Automation_Op_InCell, after), Path("after"));
                place.Container.Insert(place.Container.IndexOf(place.Item) + 1, item);
                item.LayerId = place.Parent is null ? layer ?? place.Item.LayerId : null;
                if (place.Parent is null && layer is not null) CheckLayer(place.Page, layer);
            }
            else
            {
                if (layer is not null)
                {
                    CheckLayer(page, layer);
                    item.LayerId = layer;
                }
                (page.Items ??= []).Add(item);
            }
            Created.AddRange(ItemTree.SelfAndDescendants(item).Select(i => i.Id));
        }

        private void Update(JsonObject op)
        {
            var id = Text(op, "id") ?? throw Missing("id");
            var set = op["set"] as JsonObject ?? throw Missing("set");
            var place = Locate(id, LabelIndexOrNull(op), "id");
            var node = JsonSerializer.SerializeToNode(place.Item, LabelFile.JsonOptions)!.AsObject();
            CheckFixed(set, node, "type", "id");
            Validate(set, node, SchemaSections.Reference(place.Item.GetType()), "set");
            var merged = MergePatch.Apply(node, set)!.AsObject();
            // Kennungen der Kinder (z. B. set.items einer Gruppe): frei im Etikett, außer denen des bisherigen Teilbaums
            var old = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var child in ItemTree.SelfAndDescendants(place.Item).Skip(1)) old.TryAdd(child.Id, Snapshot(child));
            var taken = LabelIds(place.Label);
            taken.ExceptWith(old.Keys);
            ClaimIds(merged, "set", taken, place.Item.Id);
            var item = Read<LabelItem>(merged, "set");
            item.Id = place.Item.Id;
            if (place.Cell is { } cell) cell.Item = item;
            else place.Container![place.Container.IndexOf(place.Item)] = item;
            Changed.Add(item.Id);
            var children = ItemTree.SelfAndDescendants(item).Skip(1).ToList();
            foreach (var child in children)
            {
                if (!old.TryGetValue(child.Id, out var before)) Created.Add(child.Id);
                else if (!string.Equals(before, Snapshot(child), StringComparison.Ordinal)) Changed.Add(child.Id);
            }
            var kept = children.Select(c => c.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
            Deleted.AddRange(old.Keys.Where(k => !kept.Contains(k)));
        }

        // Ein Objekt im Dateiformat samt Kindern (Vergleich vorher/nachher; ein geändertes Kind ändert auch seine Gruppe)
        private static string Snapshot(LabelItem item) => JsonSerializer.Serialize(item, LabelFile.JsonOptions);

        private void Delete(JsonObject op)
        {
            var ids = op["ids"] as JsonArray ?? throw Missing("ids");
            if (ids.Count == 0) throw Missing("ids");
            int? labelIndex = LabelIndexOrNull(op);
            // Erst alle Kennungen im unveränderten Dokument auflösen (ohne „label“ wie bei update/order der erste Treffer), dann
            // löschen: dieselbe Kennung doppelt und Kinder einer zuvor genannten Gruppe werden wie im Designer übergangen, und
            // eine gleiche Kennung in einem weiteren Etikett bleibt unberührt
            var places = new List<Place>();
            for (int k = 0; k < ids.Count; k++)
            {
                var at = "ids[" + k.ToString(CultureInfo.InvariantCulture) + "]";
                var id = ids[k] is JsonValue v && v.GetValueKind() == JsonValueKind.String ? v.GetValue<string>() : null;
                if (string.IsNullOrWhiteSpace(id)) throw Fail(AutomationCodes.OperationInvalid, Format(AutomationStrings.Automation_Op_Missing, "ids"), Path(at));
                var place = Locate(id, labelIndex, at);
                if (!places.Any(p => ReferenceEquals(p.Item, place.Item))) places.Add(place);
            }
            foreach (var place in places)
            {
                if (places.Any(other => !ReferenceEquals(other.Item, place.Item) && ItemTree.SelfAndDescendants(other.Item).Any(i => ReferenceEquals(i, place.Item))))
                    continue;
                Deleted.AddRange(ItemTree.SelfAndDescendants(place.Item).Select(i => i.Id));
                if (place.Cell is { } cell) cell.Item = null;
                else place.Container!.Remove(place.Item);
            }
        }

        private void Order(JsonObject op)
        {
            var id = Text(op, "id") ?? throw Missing("id");
            var to = Text(op, "to") ?? throw Missing("to");
            var place = Locate(id, LabelIndexOrNull(op), "id");
            var list = place.Container ?? throw Fail(AutomationCodes.OperationInvalid, Format(AutomationStrings.Automation_Op_InCell, id), Path("id"));
            int index = list.IndexOf(place.Item);
            int target = to switch
            {
                "front" => list.Count - 1,
                "back" => 0,
                "forward" => Math.Min(list.Count - 1, index + 1),
                "backward" => Math.Max(0, index - 1),
                _ => throw Fail(AutomationCodes.OperationInvalid, Format(AutomationStrings.Automation_Op_Value, "to", "front, back, forward, backward"), Path("to")),
            };
            list.RemoveAt(index);
            list.Insert(target, place.Item);
            Changed.Add(place.Item.Id);
        }

        private void Setup(JsonObject op)
        {
            var set = op["set"] as JsonObject ?? throw Missing("set");
            var (_, label) = LabelOf(op);
            var node = JsonSerializer.SerializeToNode(label.Setup ?? new LabelSetup(), LabelFile.JsonOptions)!.AsObject();
            Validate(set, node, SchemaSections.Reference(typeof(LabelSetup)), "set");
            label.Setup = Read<LabelSetup>(MergePatch.Apply(node, set)!, "set");
            Changed.Add("setup:" + label.Id);
        }

        // ================= Datenquellen =================

        private enum SourceKind { Variable, Function, Database }

        private static string KeyOf(SourceKind kind) => kind switch
        {
            SourceKind.Variable => "variable",
            SourceKind.Function => "function",
            _ => "database",
        };

        private void AddSource(JsonObject op, SourceKind kind)
        {
            var key = KeyOf(kind);
            var node = op[key] as JsonObject ?? throw Missing(key);
            var (_, label) = LabelOf(op);
            object source;
            string name;
            switch (kind)
            {
                case SourceKind.Variable:
                    Validate(node, SchemaSections.Reference(typeof(Variable)), key);
                    var variable = Read<Variable>(node, key);
                    name = CheckName(label, variable.Name, null, key + ".name");
                    (label.Variables ??= []).Add(variable);
                    source = variable;
                    break;
                case SourceKind.Function:
                    Validate(node, SchemaSections.Reference(typeof(DataFunction)), key);
                    var function = Read<DataFunction>(node, key);
                    name = CheckName(label, function.Name, null, key + ".name");
                    (label.Functions ??= []).Add(function);
                    source = function;
                    break;
                default:
                    Validate(node, SchemaSections.Reference(typeof(DatabaseSource)), key);
                    var database = Read<DatabaseSource>(node, key);
                    name = CheckName(label, database.Name, null, key + ".name");
                    (label.Databases ??= []).Add(database);
                    source = database;
                    break;
            }
            _ = source;
            Created.Add(key + ":" + name);
        }

        private void UpdateSource(JsonObject op, SourceKind kind)
        {
            var key = KeyOf(kind);
            var name = Text(op, "name") ?? throw Missing("name");
            var set = op["set"] as JsonObject ?? throw Missing("set");
            var (_, label) = LabelOf(op);
            var (list, index, current) = FindSource(label, kind, name);
            // Als Basistyp schreiben: nur so steht die Typkennung („type“) im Knoten
            var declared = kind switch { SourceKind.Variable => typeof(Variable), SourceKind.Function => typeof(DataFunction), _ => typeof(DatabaseSource) };
            var node = JsonSerializer.SerializeToNode(current, declared, LabelFile.JsonOptions)!.AsObject();
            CheckFixed(set, node, "type");
            var schemaType = kind == SourceKind.Database ? typeof(DatabaseSource) : current.GetType();
            Validate(set, node, SchemaSections.Reference(schemaType), "set");
            var merged = MergePatch.Apply(node, set)!;
            object changed = kind switch
            {
                SourceKind.Variable => Read<Variable>(merged, "set"),
                SourceKind.Function => Read<DataFunction>(merged, "set"),
                _ => Read<DatabaseSource>(merged, "set"),
            };
            var newName = CheckName(label, NameOf(changed), current, "set.name");
            list[index] = changed;
            Changed.Add(key + ":" + newName);
        }

        private void DeleteSource(JsonObject op, SourceKind kind)
        {
            var name = Text(op, "name") ?? throw Missing("name");
            var (_, label) = LabelOf(op);
            var (list, index, current) = FindSource(label, kind, name);
            list.RemoveAt(index);
            Deleted.Add(KeyOf(kind) + ":" + NameOf(current));
        }

        private (System.Collections.IList List, int Index, object Source) FindSource(LabelDefinition label, SourceKind kind, string name)
        {
            System.Collections.IList list = kind switch
            {
                SourceKind.Variable => label.Variables ??= [],
                SourceKind.Function => label.Functions ??= [],
                _ => label.Databases ??= [],
            };
            for (int i = 0; i < list.Count; i++)
                if (list[i] is { } source && string.Equals(NameOf(source), name, StringComparison.OrdinalIgnoreCase)) return (list, i, source);
            throw Fail(AutomationCodes.OperationNotFound, Format(AutomationStrings.Automation_Op_SourceNotFound, name), Path("name"));
        }

        private static string NameOf(object source) => source switch
        {
            Variable v => v.Name ?? "",
            DataFunction f => f.Name ?? "",
            DatabaseSource d => d.Name ?? "",
            _ => "",
        };

        /// <summary>Gültiger und freier Name im Namensraum des Etiketts (Variablen, Funktionen, Datenbanken).</summary>
        private string CheckName(LabelDefinition label, string? name, object? self, string path)
        {
            if (!Variable.IsValidName(name)) throw Fail(AutomationCodes.OperationInvalid, Format(AutomationStrings.Automation_Op_NameInvalid, name ?? ""), Path(path));
            var others = (label.Variables ?? []).Cast<object?>().Concat(label.Functions ?? []).Concat(label.Databases ?? [])
                .Where(o => o is not null && !ReferenceEquals(o, self));
            if (others.Any(o => string.Equals(NameOf(o!), name, StringComparison.OrdinalIgnoreCase)))
                throw Fail(AutomationCodes.OperationConflict, Format(AutomationStrings.Automation_Op_NameTaken, name!), Path(path));
            return name!;
        }

        // ================= Gruppen =================

        private void Group(JsonObject op)
        {
            var ids = (op["ids"] as JsonArray ?? throw Missing("ids"))
                .Select(e => e is JsonValue v && v.GetValueKind() == JsonValueKind.String ? v.GetValue<string>() : null).ToList();
            if (ids.Count < 2 || ids.Any(string.IsNullOrWhiteSpace))
                throw Fail(AutomationCodes.OperationInvalid, AutomationStrings.Automation_Op_GroupTwo, Path("ids"));
            int? labelIndex = LabelIndexOrNull(op);
            var places = new List<Place>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int k = 0; k < ids.Count; k++)
                if (seen.Add(ids[k]!)) places.Add(Locate(ids[k]!, labelIndex, "ids[" + k.ToString(CultureInfo.InvariantCulture) + "]"));
            var first = places[0];
            if (places.Count < 2 || places.Any(p => p.Container is null || !ReferenceEquals(p.Container, first.Container) || p.LabelIndex != first.LabelIndex))
                throw Fail(AutomationCodes.OperationInvalid, AutomationStrings.Automation_Op_GroupTwo, Path("ids"));

            var container = first.Container!;
            var items = places.Select(p => p.Item).OrderBy(container.IndexOf).ToList();
            var ids2 = items.Select(i => i.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var geometry = new Geometry(document, first.LabelIndex, first.Label, first.Page, clock);
            var (ox, oy) = geometry.ContainerOrigin(items[0]);
            var bounds = items.Select(geometry.PageBounds).Aggregate(Union);

            // Bezüge über die Grenze (auch der Rand des Etiketts – in der Gruppe wäre es ihr Rahmen) werden absolut
            foreach (var item in items)
            {
                var (ax, ay) = geometry.AnchorPosition(item);
                if (item.RelativeX is { } rx && (rx.Reference == PositionReference.Label || !ids2.Contains(rx.ObjectId ?? "")))
                {
                    item.X = Clean(ax);
                    item.RelativeX = null;
                }
                if (item.RelativeY is { } ry && (ry.Reference == PositionReference.Label || !ids2.Contains(ry.ObjectId ?? "")))
                {
                    item.Y = Clean(ay);
                    item.RelativeY = null;
                }
            }
            foreach (var other in container.Where(i => i is not null && !ids2.Contains(i.Id)))
                geometry.Detach(other, ids2);

            var group = new GroupItem
            {
                Name = Text(op, "name") ?? "",
                X = Clean(bounds.X - ox),
                Y = Clean(bounds.Y - oy),
                WidthMm = Clean(Math.Max(bounds.W, LabelValidator.MinSizeMm)),
                HeightMm = Clean(Math.Max(bounds.H, LabelValidator.MinSizeMm)),
            };
            group.Id = NextId(LabelIds(first.Label));
            // Ebene: die des obersten Objekts (alle kommen auf sie)
            group.LayerId = first.Parent is null ? items.OrderBy(i => LayerIndex(first.Page, i.LayerId)).Last().LayerId : null;
            int index = items.Max(container.IndexOf);
            container.Insert(index + 1, group);
            foreach (var item in items)
            {
                container.Remove(item);
                item.X = Clean(item.X - group.X);
                item.Y = Clean(item.Y - group.Y);
                item.LayerId = null;
                group.Items.Add(item);
            }
            Created.Add(group.Id);
            Changed.AddRange(items.Select(i => i.Id));
        }

        private void Ungroup(JsonObject op)
        {
            var id = Text(op, "id") ?? throw Missing("id");
            var place = Locate(id, LabelIndexOrNull(op), "id");
            if (place.Item is not GroupItem group) throw Fail(AutomationCodes.OperationInvalid, Format(AutomationStrings.Automation_Op_NotGroup, id), Path("id"));
            var container = place.Container ?? throw Fail(AutomationCodes.OperationInvalid, Format(AutomationStrings.Automation_Op_InCell, id), Path("id"));
            var geometry = new Geometry(document, place.LabelIndex, place.Label, place.Page, clock);
            var (ox, oy) = geometry.ContainerOrigin(group);
            var (cx, cy) = geometry.ChildOrigin(group);
            var children = (group.Items ?? []).Where(c => c is not null).ToList();
            // Bezug „Etikett“ meinte in der Gruppe ihren Rahmen: absolut an der berechneten Lage
            foreach (var child in children)
            {
                var (ax, ay) = geometry.AnchorPosition(child);
                if (child.RelativeX is { Reference: PositionReference.Label })
                {
                    child.X = Clean(ax);
                    child.RelativeX = null;
                }
                if (child.RelativeY is { Reference: PositionReference.Label })
                {
                    child.Y = Clean(ay);
                    child.RelativeY = null;
                }
            }
            // Die Gruppe verlässt ihren Platz: ihr eigener Bezug und Bezüge anderer auf sie werden absolut
            geometry.MakeAbsolute(group);
            foreach (var other in container.Where(i => i is not null && !ReferenceEquals(i, group)))
                geometry.Detach(other, new HashSet<string>([group.Id], StringComparer.OrdinalIgnoreCase));
            int index = container.IndexOf(group);
            container.RemoveAt(index);
            foreach (var child in children)
            {
                // Nur X/Y: ein Bezug auf ein Geschwister bleibt mit seinem Abstand gültig (beide wandern gleich)
                child.X = Clean(child.X + cx - ox);
                child.Y = Clean(child.Y + cy - oy);
                child.LayerId = place.Parent is null ? group.LayerId : null;
                child.Visible &= group.Visible;
                child.Printable &= group.Printable;
                child.Locked |= group.Locked;
                child.Condition ??= group.Condition;
                container.Insert(index++, child);
            }
            Deleted.Add(group.Id);
            Changed.AddRange(children.Select(c => c.Id));
        }

        private static int LayerIndex(LabelPage page, string? layerId)
        {
            var layers = page.Layers ?? [];
            int index = layers.FindIndex(l => l is not null && string.Equals(l.Id, layerId, StringComparison.Ordinal));
            return Math.Max(0, index);
        }

        private static (double X, double Y, double W, double H) Union((double X, double Y, double W, double H) a, (double X, double Y, double W, double H) b)
        {
            double left = Math.Min(a.X, b.X), top = Math.Min(a.Y, b.Y);
            double right = Math.Max(a.X + a.W, b.X + b.W), bottom = Math.Max(a.Y + a.H, b.Y + b.H);
            return (left, top, right - left, bottom - top);
        }

        // ================= Wächter =================

        /// <summary>Nach jeder Operation: keine abgeschaltete Art dazu, keine eigenen Befehle oder RFID-Sperren dazu.</summary>
        private void CheckGuards()
        {
            var features = FeatureCounts(document);
            foreach (var (id, count) in features)
            {
                if (count <= _features.GetValueOrDefault(id) || FeatureSwitches.IsEnabled(settings, id)) continue;
                throw Fail(AutomationCodes.OperationFeatureDisabled, Format(AutomationStrings.Automation_Op_FeatureDisabled, FeatureSwitches.DisplayName(id)));
            }
            var risks = RiskKeys(document);
            if (risks.Except(_risks).Any()) throw Fail(AutomationCodes.OperationExcluded, AutomationStrings.Automation_Op_Excluded);
            // Neue oder geänderte Verweise auf Dateien (Text verknüpfter Dateien, Datenbankdateien) wie lesende Pfade (§6.8, SEC-039)
            var links = Links(document);
            var folder = LabelImages.BaseDirectory(document);
            foreach (var link in links)
            {
                if (_links.Contains(link.Key) || AutomationLinkedFiles.Denial(link.File, folder, link.Extensions) is not { } reason) continue;
                throw Fail(AutomationCodes.PathDenied, Format(AutomationStrings.Automation_LinkedFile_Denied, link.Name, reason));
            }
            _features = features;
            _risks = risks;
            _links = links.Select(l => l.Key).ToHashSet(StringComparer.Ordinal);
        }

        // ================= Hilfen =================

        private void Validate(JsonObject value, JsonNode schema, string path)
        {
            var problems = new List<SchemaProblem>();
            SchemaSections.ValidateValue(value, schema, Path(path), problems);
            ThrowProblems(problems);
        }

        private void Validate(JsonObject patch, JsonObject target, JsonNode schema, string path)
        {
            var problems = new List<SchemaProblem>();
            SchemaSections.ValidatePatch(patch, target, schema, Path(path), problems);
            ThrowProblems(problems);
        }

        private void ThrowProblems(List<SchemaProblem> problems)
        {
            if (problems.Count == 0) return;
            var p = problems[0];
            var message = p.Kind switch
            {
                SchemaSections.UnknownProperty => AutomationStrings.Automation_Op_PropertyUnknown,
                SchemaSections.Missing => AutomationStrings.Automation_Op_PropertyMissing,
                _ => AutomationStrings.Automation_Op_PropertyType,
            };
            throw Fail(AutomationCodes.OperationProperty, Format(message, p.Path), p.Path, p.Schema);
        }

        private void CheckFixed(JsonObject set, JsonObject current, params string[] names)
        {
            foreach (var name in names)
                if (set.TryGetPropertyValue(name, out var value) && !JsonNode.DeepEquals(value, current[name]))
                    throw Fail(AutomationCodes.OperationProperty, Format(AutomationStrings.Automation_Op_PropertyFixed, Path("set." + name)), Path("set." + name));
        }

        private T Read<T>(JsonNode node, string path) where T : class
        {
            try
            {
                return JsonSerializer.Deserialize<T>(node, LabelFile.JsonOptions) ?? throw new JsonException();
            }
            catch (Exception ex) when (ex is JsonException or NotSupportedException or InvalidOperationException or FormatException or ArgumentException)
            {
                var where = ex is JsonException { Path: { Length: > 1 } jsonPath } ? Path(path) + jsonPath[1..] : Path(path);
                throw Fail(AutomationCodes.OperationProperty, Format(AutomationStrings.Automation_Op_PropertyType, where), where);
            }
        }

        private (int Index, LabelDefinition Label) LabelOf(JsonObject op)
        {
            int index = LabelIndexOrNull(op) ?? 0;
            var labels = document.Labels ?? [];
            if (index < 0 || index >= labels.Count || labels[index] is null)
                throw Fail(AutomationCodes.OperationNotFound, Format(AutomationStrings.Automation_Label_NotFound, index, labels.Count), Path("label"));
            return (index, labels[index]);
        }

        private int? LabelIndexOrNull(JsonObject op)
        {
            if (!op.TryGetPropertyValue("label", out var value) || value is null) return null;
            if (value is JsonValue v && v.TryGetValue(out int index)) return index;
            throw Fail(AutomationCodes.OperationInvalid, Format(AutomationStrings.Automation_Op_Value, "label", "0, 1, …"), Path("label"));
        }

        private LabelPage FindPage(LabelDefinition label, string? page)
        {
            try
            {
                return LabelOutline.FindPage(label, page);
            }
            catch (AutomationException ex)
            {
                throw Fail(ex.Code, ex.Message, Path("page"));
            }
        }

        private void CheckLayer(LabelPage page, string layer)
        {
            if ((page.Layers ?? []).Any(l => l is not null && string.Equals(l.Id, layer, StringComparison.Ordinal))) return;
            throw Fail(AutomationCodes.OperationNotFound, Format(AutomationStrings.Automation_Op_LayerNotFound, layer), Path("layer"));
        }

        /// <summary>
        /// Das Objekt mit der Kennung (im Etikett <paramref name="labelIndex"/>, sonst im ersten Etikett, das es hat);
        /// <paramref name="path"/> ist der Ort der Kennung in der Operation (für die Meldung).
        /// </summary>
        private Place Locate(string id, int? labelIndex, string path)
        {
            var labels = document.Labels ?? [];
            if (labelIndex is { } wanted && (wanted < 0 || wanted >= labels.Count))
                throw Fail(AutomationCodes.OperationNotFound, Format(AutomationStrings.Automation_Label_NotFound, wanted, labels.Count), Path("label"));
            for (int i = 0; i < labels.Count; i++)
            {
                if (labelIndex is not null && labelIndex != i || labels[i] is not { } label) continue;
                foreach (var page in label.Pages ?? [])
                {
                    if (page is null) continue;
                    if (Find(i, label, page, page.Items ??= [], null, id) is { } found) return found;
                }
            }
            throw Fail(AutomationCodes.OperationNotFound, Format(AutomationStrings.Automation_Op_ItemNotFound, id), Path(path));
        }

        private static Place? Find(int labelIndex, LabelDefinition label, LabelPage page, List<LabelItem> list, LabelItem? parent, string id)
        {
            foreach (var item in list)
            {
                if (item is null) continue;
                if (string.Equals(item.Id, id, StringComparison.OrdinalIgnoreCase)) return new Place(labelIndex, label, page, list, parent, item, null);
                if (item is GroupItem group && Find(labelIndex, label, page, group.Items ??= [], group, id) is { } inGroup) return inGroup;
                if (item is TableItem table)
                    foreach (var row in table.Rows ?? [])
                        foreach (var cell in row?.Cells ?? [])
                        {
                            if (cell?.Item is not { } content) continue;
                            if (string.Equals(content.Id, id, StringComparison.OrdinalIgnoreCase)) return new Place(labelIndex, label, page, null, table, content, cell);
                            if (content is GroupItem cellGroup && Find(labelIndex, label, page, cellGroup.Items ??= [], cellGroup, id) is { } inCell) return inCell;
                        }
            }
            return null;
        }

        // ================= Kennungen =================

        /// <summary>Die Kennungen der Objekte eines Etiketts (ohne Groß-/Kleinschreibung).</summary>
        private static HashSet<string> LabelIds(LabelDefinition label) =>
            ItemTree.All(label).Select(l => l.Item.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// Prüft und vergibt die Kennungen eines neuen Teilbaums im Dateiformat (Objekt, Kinder einer Gruppe, Inhalte von
        /// Tabellenzellen): Eine genannte Kennung muss frei sein (<paramref name="taken"/>) und darf im Teilbaum nur einmal
        /// vorkommen, sonst <see cref="AutomationCodes.OperationConflict"/> mit ihrem Pfad; fehlende werden vergeben
        /// (<see cref="NextId"/>). <paramref name="rootId"/> ist die feste Kennung der Wurzel (bei <c>update</c>). So muss
        /// <see cref="LabelValidator.Normalize"/> nie ein Objekt umbenennen.
        /// </summary>
        private void ClaimIds(JsonObject root, string path, HashSet<string> taken, string? rootId)
        {
            var nodes = new List<(JsonObject Node, string Path)>();
            Collect(root, path, nodes);
            var missing = new List<JsonObject>();
            for (int i = 0; i < nodes.Count; i++)
            {
                var (node, at) = nodes[i];
                if (i == 0 && rootId is not null)
                {
                    node["id"] = rootId;
                    taken.Add(rootId);
                    continue;
                }
                var id = node["id"] is JsonValue v && v.GetValueKind() == JsonValueKind.String ? v.GetValue<string>().Trim() : "";
                if (id.Length == 0)
                {
                    missing.Add(node);
                    continue;
                }
                if (!taken.Add(id)) throw Fail(AutomationCodes.OperationConflict, Format(AutomationStrings.Automation_Op_IdTaken, id), Path(at + ".id"));
                node["id"] = id;
            }
            // Erst nach allen genannten: eine vergebene Kennung kommt keiner genannten im selben Teilbaum zuvor
            foreach (var node in missing) node["id"] = NextId(taken);
        }

        private static void Collect(JsonObject node, string path, List<(JsonObject Node, string Path)> nodes)
        {
            nodes.Add((node, path));
            if (node["items"] is JsonArray items)
                for (int i = 0; i < items.Count; i++)
                    if (items[i] is JsonObject child) Collect(child, path + ".items[" + i.ToString(CultureInfo.InvariantCulture) + "]", nodes);
            if (node["rows"] is not JsonArray rows) return;
            for (int r = 0; r < rows.Count; r++)
            {
                if (rows[r] is not JsonObject row || row["cells"] is not JsonArray cells) continue;
                for (int c = 0; c < cells.Count; c++)
                    if (cells[c] is JsonObject cell && cell["item"] is JsonObject content)
                        Collect(content, path + ".rows[" + r.ToString(CultureInfo.InvariantCulture) + "].cells[" + c.ToString(CultureInfo.InvariantCulture) + "].item", nodes);
            }
        }

        /// <summary>
        /// Eine neue Kennung (8 Hex-Zeichen wie <see cref="LabelItem.NewId"/>), abgeleitet aus dem Stand des Dokuments vor dem
        /// Aufruf und einem Zähler des Laufs: Probelauf und echter Lauf derselben Operationen vergeben dieselben Kennungen.
        /// Frei in <paramref name="taken"/> und im ganzen Dokument; wird in <paramref name="taken"/> eingetragen.
        /// </summary>
        private string NextId(HashSet<string> taken)
        {
            var all = ItemTree.All(document).Select(l => l.Item.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
            while (true)
            {
                var hash = SHA256.HashData(Encoding.UTF8.GetBytes(seed + ":" + (_nextId++).ToString(CultureInfo.InvariantCulture)));
                var id = Convert.ToHexStringLower(hash, 0, 4);
                if (!all.Contains(id) && taken.Add(id)) return id;
            }
        }

        private static string? Text(JsonObject op, string name) =>
            op.TryGetPropertyValue(name, out var value) && value is JsonValue v && v.GetValueKind() == JsonValueKind.String ? v.GetValue<string>() : null;

        private AutomationException Missing(string name) =>
            Fail(AutomationCodes.OperationInvalid, Format(AutomationStrings.Automation_Op_Missing, name), Path(name));

        private AutomationException Fail(string code, string message, string? path = null, JsonNode? schema = null)
        {
            var details = new JsonObject { ["index"] = _index };
            if (path is not null) details["path"] = path;
            if (schema is not null) details["schema"] = schema.DeepClone();
            return new AutomationException(code, Format(AutomationStrings.Automation_Op_Prefix, _index, message)) { Details = details };
        }

        private static string Format(string pattern, params object[] args) => string.Format(CultureInfo.CurrentCulture, pattern, args);
    }

    /// <summary>Ort eines Objekts: Liste, in der es steht (null = Tabellenzelle), Gruppe bzw. Tabelle darüber, Zelle.</summary>
    private sealed record Place(int LabelIndex, LabelDefinition Label, LabelPage Page, List<LabelItem>? Container, LabelItem? Parent, LabelItem Item, TableCell? Cell);

    /// <summary>
    /// Lage der Objekte einer Seite aus der Anordnung des Designers (Gruppen, relative Positionen, Ankerpunkte) – für Gruppieren
    /// und Auflösen wie im Designer (Spezifikation 0.2 §3): die Kinder bleiben auf dem Etikett, wo sie sind.
    /// </summary>
    private sealed class Geometry
    {
        private readonly Dictionary<LabelItem, ArrangedNode> _nodes = new(ReferenceEqualityComparer.Instance);
        private readonly LabelPage _page;
        private readonly int _dpi;

        public Geometry(LabelDocument document, int labelIndex, LabelDefinition label, LabelPage page, IClock clock)
        {
            _page = page;
            _dpi = Units.SupportedDpi.Contains(label.Setup?.Dpi ?? 0) ? label.Setup!.Dpi : 203;
            // Daten auflösen und anordnen liest Bilder und verknüpfte Dateien: nur von vertrauenswürdigen Rechnern (SEC-044)
            using var scope = PathGuard.TrustedHostsOnly();
            ResolvedLabel data;
            try
            {
                // Lage braucht nie den Text verknüpfter Dateien: Platzhalter statt Lesen (§6.8, SEC-039)
                data = LabelExport.PreviewData(AutomationLinkedFiles.Guard(document, readData: false).Document, labelIndex, clock);
            }
            catch (Exception ex) when (ex is LabelExportException or GlobalVariableException or InvalidOperationException or ArgumentException)
            {
                data = ResolvedLabel.Empty;
            }
            using var arrangement = LabelArrangement.Arrange(label, page, data, RenderTarget.Designer, document);
            foreach (var node in arrangement.Nodes) _nodes.TryAdd(node.Item, node);
        }

        private double Mm(int dots) => Units.ToMm(dots, _dpi);

        /// <summary>Lage des Ankerpunkts im Behälter: bei relativer Position die berechnete, sonst X/Y.</summary>
        public (double X, double Y) AnchorPosition(LabelItem item)
        {
            _nodes.TryGetValue(item, out var node);
            double x = item.RelativeX is not null && node is not null ? Mm(node.AnchorX) : Finite(item.X);
            double y = item.RelativeY is not null && node is not null ? Mm(node.AnchorY) : Finite(item.Y);
            return (x, y);
        }

        /// <summary>Ursprung der Koordinaten, in denen das Objekt liegt (Seite = 0, in Gruppen aufaddiert).</summary>
        public (double X, double Y) ContainerOrigin(LabelItem item)
        {
            double x = 0, y = 0;
            foreach (var group in Ancestors(item))
            {
                var (cx, cy) = ChildOriginRelative(group);
                x += cx;
                y += cy;
            }
            return (x, y);
        }

        /// <summary>Ursprung der Kinder einer Gruppe auf der Seite.</summary>
        public (double X, double Y) ChildOrigin(GroupItem group)
        {
            var (ox, oy) = ContainerOrigin(group);
            var (cx, cy) = ChildOriginRelative(group);
            return (ox + cx, oy + cy);
        }

        private (double X, double Y) ChildOriginRelative(GroupItem group)
        {
            var (ax, ay) = AnchorPosition(group);
            var (fx, fy) = ItemGeometry.AnchorFraction(group.Anchor);
            return (ax - fx * Finite(group.WidthMm), ay - fy * Finite(group.HeightMm));
        }

        /// <summary>Umschließendes Rechteck auf der Seite in mm (aus der Anordnung; ohne Knoten der Ankerpunkt ohne Fläche).</summary>
        public (double X, double Y, double W, double H) PageBounds(LabelItem item)
        {
            if (_nodes.TryGetValue(item, out var node)) return (Mm(node.Bounds.X), Mm(node.Bounds.Y), Mm(node.Bounds.Width), Mm(node.Bounds.Height));
            var (ox, oy) = ContainerOrigin(item);
            var (ax, ay) = AnchorPosition(item);
            return (ox + ax, oy + ay, 0, 0);
        }

        /// <summary>Eigene relative Lage des Objekts wird absolut an der berechneten Stelle.</summary>
        public void MakeAbsolute(LabelItem item)
        {
            var (ax, ay) = AnchorPosition(item);
            if (item.RelativeX is not null)
            {
                item.X = Clean(ax);
                item.RelativeX = null;
            }
            if (item.RelativeY is not null)
            {
                item.Y = Clean(ay);
                item.RelativeY = null;
            }
        }

        /// <summary>Bezieht sich <paramref name="other"/> auf eines der Objekte <paramref name="ids"/>, wird es dort absolut.</summary>
        public void Detach(LabelItem other, IReadOnlySet<string> ids)
        {
            var (ox, oy) = AnchorPosition(other);
            if (other.RelativeX is { Reference: PositionReference.Object } rx && ids.Contains(rx.ObjectId ?? ""))
            {
                other.X = Clean(ox);
                other.RelativeX = null;
            }
            if (other.RelativeY is { Reference: PositionReference.Object } ry && ids.Contains(ry.ObjectId ?? ""))
            {
                other.Y = Clean(oy);
                other.RelativeY = null;
            }
        }

        private List<GroupItem> Ancestors(LabelItem item)
        {
            var path = new List<GroupItem>();
            return Walk(_page.Items ?? [], item, path) ? path : [];
        }

        private static bool Walk(List<LabelItem> list, LabelItem target, List<GroupItem> path)
        {
            foreach (var item in list)
            {
                if (item is null) continue;
                if (ReferenceEquals(item, target)) return true;
                if (item is GroupItem group)
                {
                    path.Add(group);
                    if (Walk(group.Items ?? [], target, path)) return true;
                    path.RemoveAt(path.Count - 1);
                }
            }
            return false;
        }

        private static double Finite(double value) => double.IsFinite(value) ? value : 0;
    }

    /// <summary>Auf 1/10 000 mm gerundet, wie im Designer.</summary>
    private static double Clean(double mm) => Math.Round(mm, 4, MidpointRounding.AwayFromZero);

    /// <summary>Wie oft jede Funktion (Objektart, Variablenart, Funktionsart, Datenbankart, eigene Befehle, Store) vorkommt.</summary>
    private static Dictionary<string, int> FeatureCounts(LabelDocument document)
    {
        var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        void Count(string id) => counts[id] = counts.GetValueOrDefault(id) + 1;
        foreach (var location in ItemTree.All(document)) Count(FeatureSwitches.ForItem(location.Item));
        foreach (var label in document.Labels ?? [])
        {
            if (label is null) continue;
            foreach (var variable in label.Variables ?? []) if (variable is not null) Count(FeatureSwitches.ForVariable(variable));
            foreach (var function in label.Functions ?? []) if (function is not null) Count(FeatureSwitches.ForFunction(function));
            foreach (var database in label.Databases ?? []) if (database is not null) Count(FeatureSwitches.ForDatabase(database.Kind));
            if (label.Setup?.Print?.Recall is not null) Count(FeatureSwitches.PrintStore);
        }
        return counts;
    }

    /// <summary>
    /// Verweise des Dokuments auf Dateien, deren Inhalt als Daten gelesen wird: Funktionen „Mit Datei verknüpfen“ mit Inhalt Text
    /// und Datenbanken mit Datei. Der Schlüssel enthält Art und Dateinamen (nicht den Namen der Quelle): Umbenennen prüft nicht neu.
    /// </summary>
    private static List<(string Key, string Name, string File, IReadOnlyCollection<string> Extensions)> Links(LabelDocument document)
    {
        var result = new List<(string, string, string, IReadOnlyCollection<string>)>();
        foreach (var label in document.Labels ?? [])
        {
            if (label is null) continue;
            foreach (var function in label.Functions ?? [])
                if (function is FileLinkFunction { Content: FileLinkContent.Text } link)
                    result.Add(("text\0" + link.FileName, link.Name ?? "", link.FileName ?? "", AutomationLinkedFiles.TextExtensions));
            foreach (var database in label.Databases ?? [])
            {
                if (database?.Connection?.FilePath is not { Length: > 0 } file) continue;
                var extensions = Data.Databases.DatabasePaths.Extensions.TryGetValue(database.Kind, out var known) ? known : [];
                result.Add(("database\0" + database.Kind + "\0" + file, database.Name ?? "", file, extensions));
            }
        }
        return result;
    }

    /// <summary>Kennungen der Rückfragen, die das Dokument beim Druck bräuchte (eigene Befehle mit Fingerabdruck, RFID-Sperre).</summary>
    private static HashSet<string> RiskKeys(LabelDocument document) =>
        PrintGate.Risks(document, null).Select(r => r.Key).ToHashSet(StringComparer.Ordinal);
}
