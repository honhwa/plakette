// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Text.RegularExpressions;
using Plakette.Core.Data;
using Plakette.Core.Model;
using Plakette.Core.Resources;

namespace Plakette.Core.Format;

// Prüfregeln (Validate): Verweise, Zyklen, Pflichtangaben, Namen, Geheimnisse
public static partial class LabelValidator
{
    /// <summary>
    /// Prüft das Dokument gegen die Regeln des Formats (Spezifikation 0.2 §5.5): Verweise auf Ebenen, Objekte, Formulare,
    /// Datenquellen und Dateien, Zyklen (relative Position, Funktionen, Verknüpfungen mit Objekten), Pflichtangaben, Namen
    /// und Geheimnisse in Datenbankverbindungen. Verändert nichts; die Meldungen sind in der Sprache der Oberfläche, die
    /// <see cref="ValidationIssue.Code"/> ist fest. Erwartet ein normalisiertes Dokument (wie nach dem Laden).
    /// </summary>
    public static IReadOnlyList<ValidationIssue> Validate(LabelDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        var issues = new List<ValidationIssue>();
        var forms = new HashSet<string>((document.Forms ?? []).Where(f => f is not null).Select(f => f.Id ?? ""), StringComparer.OrdinalIgnoreCase);
        if (document.StartFormId is { } start && !forms.Contains(start))
            issues.Add(Error("doc.startForm", Format(Strings.Core_Validate_ReferenceUnknown, "startFormId", start)));

        foreach (var asset in document.Assets ?? [])
        {
            if (asset is null) continue;
            if (TryBase64(asset.Data) is { } bytes && !string.Equals(LabelAssets.IdOf(bytes), asset.Id, StringComparison.OrdinalIgnoreCase))
                issues.Add(new ValidationIssue(IssueSeverity.Warning, "doc.asset.id", Format(Strings.Core_Validate_AssetMismatch, asset.FileName ?? asset.Id)));
        }
        var assets = new HashSet<string>((document.Assets ?? []).Where(a => a is not null).Select(a => a.Id), StringComparer.OrdinalIgnoreCase);

        foreach (var label in document.Labels ?? [])
        {
            if (label is null) continue;
            new LabelRules(label, issues, forms, assets).Run();
            // Spezifikation 0.3 §5.1: eine unbekannte Druckersprache (Zahl oder Text) bleibt stehen und wird gemeldet, nicht still ZPL
            var languages = new[] { label.Setup?.Printer?.Language }.Concat((label.Setup?.AlternativePrinters ?? []).Select(p => p?.Language));
            if (languages.Any(l => l is { } language && !Enum.IsDefined(language)))
                issues.Add(Error("setup.printer.language", Resources.DeviceStrings.Device_Language_Unknown, label.Id));
        }
        // B16: Designzeit-Prüfung der Formulare und der Aktionen an Variablen
        issues.AddRange(Forms.FormValidator.Validate(document).Select(i => i.ToValidationIssue()));
        return issues;
    }

    private static ValidationIssue Error(string code, string message, string? labelId = null, string? itemId = null, string? dataSource = null) =>
        new(IssueSeverity.Error, code, message, labelId, itemId, dataSource);

    private static string Format(string pattern, params object[] args) => string.Format(CultureInfo.CurrentCulture, pattern, args);

    private static byte[]? TryBase64(string? text)
    {
        if (string.IsNullOrEmpty(text)) return null;
        try
        {
            return Convert.FromBase64String(text);
        }
        catch (FormatException)
        {
            return null;
        }
    }

    /// <summary>
    /// Die Eingänge einer Funktion (Inhalte mit Platzhaltern) – für Verweise und Zyklen. Wer eine Funktionsart oder ein
    /// Eingangsfeld hinzufügt, trägt es hier ein (B8).
    /// </summary>
    internal static IEnumerable<string> FunctionInputs(DataFunction function) => function switch
    {
        ConcatenateFunction f => f.Parts ?? [],
        SubstringFunction f => [f.Input],
        LinearFunction f => [f.Input],
        DateOffsetFunction f => [f.Input, f.Days, f.Months, f.Years],
        Gs1Function f => (f.Elements ?? []).Where(e => e is not null).Select(e => e.Value),
        HibcFunction f => [f.LabelerId, f.Product, f.UnitOfMeasure, f.Quantity, f.Date, f.Lot, f.Serial, f.ProductionDate],
        Mh10Function f => (f.Elements ?? []).Where(e => e is not null).Select(e => e.Value),
        TransferSyntaxFunction f => (f.Blocks ?? []).Where(b => b is not null).SelectMany(b => b.Elements ?? []),
        NfcFunction f => (f.Records ?? []).Where(r => r is not null).SelectMany(r => new[] { r.Uri, r.Text, r.Payload }.Concat((r.Titles ?? []).Select(t => t?.Text))).OfType<string>(),
        FileLinkFunction f => [f.FileName],
        MaxiCodeFunction f =>
        [
            f.PostalCode, f.PostalCodeExtension, f.CountryCode, f.ServiceClass, f.TransportHeader, f.TrackingNumber, f.Scac, f.AccountNumber, f.PickupDay,
            f.ShipmentId, f.PackageOf, f.Weight, f.AddressValidation, f.Address, f.City, f.State, f.UnstructuredData,
        ],
        IntelligentMailFunction f => [f.BarcodeId, f.ServiceType, f.MailerId, f.SerialNumber, f.RoutingCode, f.UnstructuredData],
        EpcFunction f => (f.Fields ?? []).Values,
        _ => [],
    };

    /// <summary>Die Inhalte eines Objekts mit Platzhaltern (ohne Kinder).</summary>
    internal static IEnumerable<string> ItemContents(LabelItem item)
    {
        switch (item)
        {
            case TextItemBase text:
                yield return text.Content;
                break;
            case BarcodeItem barcode:
                yield return barcode.Content;
                if (barcode.CompositeContent is { } composite) yield return composite;
                break;
            case ImageItem { Path: { } path }:
                yield return path;
                break;
            case RichTextItem rich:
                foreach (var run in (rich.Paragraphs ?? []).Where(p => p is not null).SelectMany(p => p.Runs ?? []))
                    if (run?.Text is { } text) yield return text;
                break;
            case RfidTagItem rfid:
                foreach (var field in rfid.Fields ?? [])
                    if (field?.Data is { } data) yield return data;
                if (rfid.AccessPassword is { } access) yield return access;
                if (rfid.KillPassword is { } kill) yield return kill;
                break;
            case NfcTagItem nfc:
                yield return nfc.Data;
                break;
        }
        if (item.Condition is { Formula: null } condition)
        {
            yield return condition.Left;
            yield return condition.Right;
        }
    }

    /// <summary>Namen von Verbindungsparametern, die nach einem Geheimnis aussehen.</summary>
    [GeneratedRegex("pass|pwd|secret|token|api.?key|credential", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SecretName();

    /// <summary>Die Regeln für ein Etikett.</summary>
    private sealed class LabelRules(LabelDefinition label, List<ValidationIssue> issues, HashSet<string> forms, HashSet<string> assets)
    {
        private readonly Dictionary<string, string> _sources = new(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _known = new(StringComparer.OrdinalIgnoreCase);

        public void Run()
        {
            if (label.PrintFormId is { } print && !forms.Contains(print))
                Add("label.printForm", Format(Strings.Core_Validate_ReferenceUnknown, "printFormId", print));
            if (label.StoreFormId is { } store && !forms.Contains(store))
                Add("label.storeForm", Format(Strings.Core_Validate_ReferenceUnknown, "storeFormId", store));
            foreach (var group in (label.Pages ?? []).Where(p => p is not null).GroupBy(p => (p.Role, p.Side)).Where(g => g.Count() > 1))
                Add("label.page.duplicate", Format(Strings.Core_Validate_PageDuplicate, group.Skip(1).First().Id));

            Names();
            Variables();
            Functions();
            Databases();
            Setup();
            Items();
            ItemNames();
            CatalogRules();
        }

        /// <summary>
        /// Objektnamen (Kapitel 14 UI-348): eindeutig ist die Kennung <c>id</c>; ein Name, den mehrere Objekte des Etiketts
        /// tragen (ohne Groß-/Kleinschreibung, alle Seiten, auch in Gruppen), ist eine Warnung an jedem weiteren Objekt –
        /// Befehle, die ein Objekt über den Namen suchen, finden sonst nur das erste. Leere Namen zählen nicht.
        /// </summary>
        private void ItemNames()
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var location in ItemTree.All(label))
            {
                var name = location.Item.Name?.Trim();
                if (string.IsNullOrEmpty(name) || seen.Add(name)) continue;
                issues.Add(new ValidationIssue(IssueSeverity.Warning, "item.name.duplicate", Format(Strings.Core_Validate_ItemNameDuplicate, name), label.Id, location.Item.Id));
            }
        }

        private void Add(string code, string message, string? itemId = null, string? dataSource = null) =>
            issues.Add(Error(code, message, label.Id, itemId, dataSource));

        /// <summary>Ein Namensraum für Variablen, Funktionen und Datenbanken; Felder heißen „Datenbank.Feld“.</summary>
        private void Names()
        {
            void Claim(string? name, string kind)
            {
                name ??= "";
                if (!Variable.IsValidName(name))
                    Add("data.name.invalid", Format(Strings.Data_Variable_NameInvalid, name, Variable.MaxNameLength), dataSource: name);
                else if (!_sources.TryAdd(name, kind))
                    Add("data.name.duplicate", Format(Strings.Core_Validate_NameDuplicate, name), dataSource: name);
            }
            foreach (var variable in label.Variables ?? []) if (variable is not null) Claim(variable.Name, "variable");
            foreach (var function in label.Functions ?? []) if (function is not null) Claim(function.Name, "function");
            foreach (var database in label.Databases ?? [])
            {
                if (database is null) continue;
                Claim(database.Name, "database");
                var fields = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var field in (database.Tables ?? []).Where(t => t is not null).SelectMany(t => t.Fields ?? []))
                {
                    if (field is null) continue;
                    if (!Variable.IsValidName(field.Name))
                        Add("data.name.invalid", Format(Strings.Data_Variable_NameInvalid, field.Name, Variable.MaxNameLength), dataSource: database.Name);
                    else if (!fields.Add(field.Name))
                        Add("data.name.duplicate", Format(Strings.Core_Validate_NameDuplicate, database.Name + "." + field.Name), dataSource: database.Name);
                    else
                        _known.Add(database.Name + "." + field.Name);
                }
            }
            foreach (var name in _sources.Keys) if (_sources[name] != "database") _known.Add(name);
        }

        /// <summary>Verweise in einem Inhalt: Syntaxfehler und unbekannte Namen.</summary>
        private void References(string? content, string owner, string? itemId, string? dataSource)
        {
            if (string.IsNullOrEmpty(content)) return;
            var template = Template.Parse(content);
            if (template.Error is { } syntax)
            {
                Add(itemId is null ? "data.reference.syntax" : "item.placeholder", Format(Strings.Data_Item_ContentError, owner, syntax), itemId, dataSource);
                return;
            }
            foreach (var name in template.ReferencedNames)
                if (!_known.Contains(name))
                    Add(itemId is null ? "data.reference.unknown" : "item.placeholder", Format(Strings.Data_Item_ContentError, owner, Format(Strings.Core_Template_UnknownName, name)), itemId, dataSource);
        }

        private void KnownSource(string? name, string property, string owner, string? dataSource)
        {
            if (name is not null && !_known.Contains(name))
                Add("data.reference.unknown", Format(Strings.Core_Validate_ReferenceUnknown, owner + "." + property, name), dataSource: dataSource);
        }

        private void Required(string? value, string property, string owner, string? itemId = null, string? dataSource = null)
        {
            if (string.IsNullOrWhiteSpace(value))
                Add(itemId is null ? "data.required" : "item.required", Format(Strings.Core_Validate_Required, owner, property), itemId, dataSource);
        }

        private void Variables()
        {
            foreach (var variable in label.Variables ?? [])
            {
                if (variable is null) continue;
                if (variable is CounterVariable counter) KnownSource(counter.ResetOnChangeOf, "resetOnChangeOf", counter.Name, counter.Name);
                KnownSource(variable.ValueFrom, "valueFrom", variable.Name, variable.Name);
            }
        }

        private void Functions()
        {
            var items = ItemTree.All(label).ToDictionary(l => l.Item.Id, l => l.Item, StringComparer.OrdinalIgnoreCase);
            foreach (var function in label.Functions ?? [])
            {
                if (function is null) continue;
                string name = function.Name;
                foreach (var input in FunctionInputs(function)) References(input, name, null, name);
                switch (function)
                {
                    case ConcatenateFunction { Parts.Count: 0 }:
                        Required(null, "parts", name, dataSource: name);
                        break;
                    case SubstringFunction f:
                        Required(f.Input, "input", name, dataSource: name);
                        break;
                    case LinearFunction f:
                        Required(f.Input, "input", name, dataSource: name);
                        if (f.Factor == 0 && f.Operation is LinearOperation.DivideAdd or LinearOperation.DivideSubtract)
                            Add("data.linear.divideByZero", Format(Strings.Core_Validate_DivideByZero, name), dataSource: name);
                        break;
                    case DateOffsetFunction f:
                        Required(f.Input, "input", name, dataSource: name);
                        break;
                    case Gs1Function f:
                        if (f.Elements.Count == 0) Required(null, "elements", name, dataSource: name);
                        foreach (var element in f.Elements)
                            if (string.IsNullOrWhiteSpace(element.Ai) || !element.Ai.All(char.IsAsciiDigit)) Required(null, "elements.ai", name, dataSource: name);
                        break;
                    case HibcFunction f when f.Mode != HibcMode.Secondary:
                        Required(f.LabelerId, "labelerId", name, dataSource: name);
                        break;
                    case HibcFunction f:
                        KnownSource(f.PrimaryFunction, "primaryFunction", name, name);
                        break;
                    case Mh10Function { Elements.Count: 0 }:
                        Required(null, "elements", name, dataSource: name);
                        break;
                    case TransferSyntaxFunction { Blocks.Count: 0 }:
                        Required(null, "blocks", name, dataSource: name);
                        break;
                    case NfcFunction { Records.Count: 0 }:
                        Required(null, "records", name, dataSource: name);
                        break;
                    case FormulaFunction f:
                        Required(f.Expression, "expression", name, dataSource: name);
                        if (!string.IsNullOrWhiteSpace(f.Expression) && FormulaEngines.Current?.Check(f.Expression, _known) is { Error: { } error })
                            Add("data.formula", Format(Strings.Data_Item_ContentError, name, error), dataSource: name);
                        break;
                    case FileLinkFunction f:
                        Required(f.FileName, "fileName", name, dataSource: name);
                        break;
                    case ObjectLinkFunction f:
                        if (string.IsNullOrEmpty(f.ObjectId)) Required(null, "objectId", name, dataSource: name);
                        else if (!items.ContainsKey(f.ObjectId)) Add("data.reference.unknown", Format(Strings.Core_Validate_ReferenceUnknown, name + ".objectId", f.ObjectId), dataSource: name);
                        break;
                }
            }
            Cycles(items);
        }

        /// <summary>
        /// Zyklen über Funktionen und Verknüpfungen mit Objekten: Funktion → Datenquellen ihrer Eingänge, „Mit Objekt
        /// verknüpfen“ → Objekt, Objekt → Datenquellen seines Inhalts. Jede Funktion und jedes Objekt im Kreis bekommt den Fehler.
        /// </summary>
        private void Cycles(Dictionary<string, LabelItem> items)
        {
            var functions = (label.Functions ?? []).Where(f => f is not null && Variable.IsValidName(f.Name))
                .GroupBy(f => f.Name, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
            IEnumerable<string> Edges(string node)
            {
                if (node.StartsWith('#'))
                {
                    if (items.TryGetValue(node[1..], out var item))
                        foreach (var content in ItemContents(item))
                            foreach (var name in Template.Parse(content).ReferencedNames) yield return name;
                    yield break;
                }
                if (!functions.TryGetValue(node, out var function)) yield break;
                if (function is ObjectLinkFunction link) yield return "#" + link.ObjectId;
                foreach (var input in FunctionInputs(function))
                    foreach (var name in Template.Parse(input).ReferencedNames) yield return name;
                if (function is FormulaFunction formula && FormulaEngines.Current?.Check(formula.Expression ?? "", _known) is { } check)
                    foreach (var name in check.ReferencedNames) yield return name;
            }

            var state = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var stack = new List<string>();
            var inCycle = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            void Visit(string node)
            {
                state[node] = 1;
                stack.Add(node);
                foreach (var next in Edges(node))
                {
                    int s = state.GetValueOrDefault(next);
                    if (s == 1)
                    {
                        for (int i = stack.FindIndex(n => string.Equals(n, next, StringComparison.OrdinalIgnoreCase)); i >= 0 && i < stack.Count; i++) inCycle.Add(stack[i]);
                    }
                    else if (s == 0 && (next.StartsWith('#') || functions.ContainsKey(next)))
                    {
                        Visit(next);
                    }
                }
                stack.RemoveAt(stack.Count - 1);
                state[node] = 2;
            }
            foreach (var name in functions.Keys) if (state.GetValueOrDefault(name) == 0) Visit(name);

            string path = string.Join(" → ", inCycle.Select(n => n.StartsWith('#') && items.TryGetValue(n[1..], out var i) ? ItemKinds.MessageName(i) : n));
            foreach (var node in inCycle)
            {
                if (node.StartsWith('#'))
                {
                    if (items.TryGetValue(node[1..], out var item))
                        Add("data.cycle", Format(Strings.Core_Validate_Cycle, ItemKinds.MessageName(item), path), item.Id);
                }
                else
                {
                    Add("data.cycle", Format(Strings.Core_Validate_Cycle, node, path), dataSource: node);
                }
            }
        }

        private void Databases()
        {
            var byName = (label.Databases ?? []).Where(d => d is not null).GroupBy(d => d.Name, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
            foreach (var database in label.Databases ?? [])
            {
                if (database is null) continue;
                string name = database.Name;
                var connection = database.Connection ?? new DatabaseConnection();
                foreach (var (key, value) in connection.Parameters ?? [])
                    if (SecretName().IsMatch(key) && !string.IsNullOrEmpty(value))
                        Add("database.secret", Format(Strings.Core_Validate_Secret, name, key), dataSource: name);
                if (database.NeedsReconnect)
                {
                    issues.Add(new ValidationIssue(IssueSeverity.Warning, "database.reconnect", Format(Strings.Core_Validate_Reconnect, name), label.Id, null, name));
                }
                else
                {
                    switch (database.Kind)
                    {
                        case DatabaseKind.Csv or DatabaseKind.Excel or DatabaseKind.Access or DatabaseKind.Sqlite or DatabaseKind.Dbase:
                            Required(connection.FilePath, "connection.filePath", name, dataSource: name);
                            break;
                        case DatabaseKind.Odbc:
                            Required(connection.Dsn, "connection.dsn", name, dataSource: name);
                            break;
                        default:
                            Required(connection.Server, "connection.server", name, dataSource: name);
                            break;
                    }
                }
                if (connection.Authentication == DatabaseAuthentication.CredentialStore)
                    Required(connection.CredentialKey, "connection.credentialKey", name, dataSource: name);

                var fields = new HashSet<string>((database.Tables ?? []).Where(t => t is not null).SelectMany(t => t.Fields ?? []).Where(f => f is not null).Select(f => f.Name), StringComparer.OrdinalIgnoreCase);
                void Field(string? field, string property)
                {
                    if (string.IsNullOrEmpty(field) || fields.Count == 0 && database.Query is not null) return;
                    if (!fields.Contains(field))
                        Add("database.field.unknown", Format(Strings.Core_Validate_ReferenceUnknown, name + "." + property, field), dataSource: name);
                }
                void Filter(FilterGroup? group)
                {
                    if (group is null) return;
                    foreach (var condition in group.Conditions ?? [])
                    {
                        Field(condition.Field, "filter.field");
                        References(condition.Value, name, null, name);
                    }
                    foreach (var child in group.Groups ?? []) Filter(child);
                }
                Filter(database.Filter);
                foreach (var sort in database.Sort ?? []) Field(sort.Field, "sort.field");
                Field(database.SearchField, "searchField");
                foreach (var parameter in database.QueryParameters ?? []) References(parameter.Value, name, null, name);
                References(database.Records?.CopiesPerRecord, name, null, name);
            }
            foreach (var link in label.DatabaseLinks ?? [])
            {
                if (link is null) continue;
                foreach (var (db, field, property) in new[] { (link.Master, link.MasterField, "master"), (link.Detail, link.DetailField, "detail") })
                {
                    if (!byName.TryGetValue(db ?? "", out var source))
                        Add("database.link", Format(Strings.Core_Validate_ReferenceUnknown, "databaseLinks." + property, db ?? ""));
                    else if (!(source.Tables ?? []).SelectMany(t => t.Fields ?? []).Any(f => string.Equals(f.Name, field, StringComparison.OrdinalIgnoreCase)))
                        Add("database.link", Format(Strings.Core_Validate_ReferenceUnknown, "databaseLinks." + property + "Field", field ?? ""), dataSource: db);
                }
            }
        }

        private void Setup()
        {
            var setup = label.Setup ?? new LabelSetup();
            if (setup.Cutter is { } cutter)
            {
                if (cutter.Mode is CutMode.OnVariableChange or CutMode.VariableQuantity) Required(cutter.VariableName, "setup.cutter.variableName", label.Name);
                KnownSource(cutter.VariableName, "setup.cutter.variableName", label.Name, null);
            }
            if (setup.Print?.Batch is { } batch)
            {
                if (batch.Mode is BatchMode.OnVariableChange or BatchMode.VariableQuantity) Required(batch.VariableName, "setup.print.batch.variableName", label.Name);
                KnownSource(batch.VariableName, "setup.print.batch.variableName", label.Name, null);
            }
            if (setup.Background?.AssetId is { } asset && !assets.Contains(asset))
                Add("item.asset.unknown", Format(Strings.Core_Validate_ReferenceUnknown, "setup.background.assetId", asset));
        }

        private void Items()
        {
            foreach (var page in label.Pages ?? [])
            {
                if (page is null) continue;
                var layers = new HashSet<string>((page.Layers ?? []).Where(l => l is not null).Select(l => l.Id), StringComparer.OrdinalIgnoreCase);
                foreach (var item in page.Items ?? [])
                {
                    if (item is null) continue;
                    if (item.LayerId is { } layer && !layers.Contains(layer))
                        Add("item.layer.unknown", Format(Strings.Data_Item_ContentError, ItemKinds.MessageName(item), Format(DesignerStrings.Render_LayerUnknown, layer)), item.Id);
                }
                foreach (var layer in page.Layers ?? [])
                    if (layer?.PrintCondition is { Formula: null } condition)
                    {
                        References(condition.Left, layer.Name, null, null);
                        References(condition.Right, layer.Name, null, null);
                    }
                Container(page.Items ?? []);
            }
        }

        /// <summary>Objekte eines Behälters: Inhalte, Pflichtangaben und relative Positionen (Bezug im selben Behälter, keine Kreise).</summary>
        private void Container(List<LabelItem> items)
        {
            var siblings = new Dictionary<string, LabelItem>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in items) if (item is not null) siblings.TryAdd(item.Id, item);
            foreach (var item in items)
            {
                if (item is null) continue;
                Item(item);
                foreach (var horizontal in new[] { true, false })
                {
                    var (reference, objectId) = Placement(item, horizontal);
                    if (reference != PositionReference.Object) continue;
                    if (string.IsNullOrEmpty(objectId))
                        Required(null, horizontal ? "relativeX.objectId" : "relativeY.objectId", ItemKinds.MessageName(item), item.Id);
                    else if (!siblings.ContainsKey(objectId))
                        Add("item.reference.unknown", Format(Strings.Data_Item_ContentError, ItemKinds.MessageName(item), Format(DesignerStrings.Render_ReferenceMissing, objectId)), item.Id);
                }
                switch (item)
                {
                    case GroupItem group:
                        Container(group.Items ?? []);
                        break;
                    case TableItem table:
                        foreach (var cell in (table.Rows ?? []).SelectMany(r => r?.Cells ?? []))
                            if (cell?.Item is { } content) Container([content]);
                        break;
                }
            }
            // Kreise je Achse
            foreach (var horizontal in new[] { true, false })
            {
                var reported = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var start in siblings.Values)
                {
                    var seen = new List<LabelItem>();
                    var current = start;
                    while (true)
                    {
                        var (reference, objectId) = Placement(current, horizontal);
                        if (reference != PositionReference.Object || objectId is null || !siblings.TryGetValue(objectId, out var next)) break;
                        seen.Add(current);
                        int index = seen.IndexOf(next);
                        if (index >= 0)
                        {
                            foreach (var member in seen.Skip(index))
                                if (reported.Add(member.Id))
                                    Add("item.reference.cycle", Format(Strings.Data_Item_ContentError, ItemKinds.MessageName(member), Format(DesignerStrings.Render_ReferenceCycle, ItemKinds.MessageName(next))), member.Id);
                            break;
                        }
                        current = next;
                    }
                }
            }
        }

        private static (PositionReference? Reference, string? ObjectId) Placement(LabelItem item, bool horizontal) =>
            horizontal ? (item.RelativeX?.Reference, item.RelativeX?.ObjectId) : (item.RelativeY?.Reference, item.RelativeY?.ObjectId);

        private void Item(LabelItem item)
        {
            string owner = ItemKinds.MessageName(item);
            foreach (var content in ItemContents(item)) References(content, owner, item.Id, null);
            switch (item)
            {
                case ImageItem image:
                    if (string.IsNullOrEmpty(image.ImageBase64) && image.Path is null && image.AssetId is null)
                        Required(null, "imageBase64", owner, item.Id);
                    if (image.AssetId is { } asset && !assets.Contains(asset))
                        Add("item.asset.unknown", Format(Strings.Data_Item_ContentError, owner, Format(Strings.Core_Validate_ReferenceUnknown, "assetId", asset)), item.Id);
                    break;
                case TracingImageItem { AssetId: { } tracing } when !assets.Contains(tracing):
                    Add("item.asset.unknown", Format(Strings.Data_Item_ContentError, owner, Format(Strings.Core_Validate_ReferenceUnknown, "assetId", tracing)), item.Id);
                    break;
                case SymbolItem symbol:
                    Required(symbol.Library, "library", owner, item.Id);
                    Required(symbol.SymbolId, "symbolId", owner, item.Id);
                    break;
                case PolygonItem polygon when polygon.Points.Count < (polygon.Closed ? 3 : 2):
                    Required(null, "points", owner, item.Id);
                    break;
                case TableItem table when table.Columns.Count == 0 || table.Rows.Count == 0:
                    Required(null, table.Columns.Count == 0 ? "columns" : "rows", owner, item.Id);
                    break;
                case RfidTagItem { WriteEnabled: true, Fields.Count: 0 }:
                    Required(null, "fields", owner, item.Id);
                    break;
            }
            var (outline, fill) = item switch
            {
                RectangleItem r => (r.OutlineStyle, r.FillStyle),
                EllipseItem e => (e.OutlineStyle, e.FillStyle),
                PolygonItem p => (p.OutlineStyle, p.FillStyle),
                _ => (LineStyle.Solid, FillStyle.None),
            };
            if (outline == LineStyle.None && fill == FillStyle.None)
                Add("item.noStyle", Format(Strings.Core_Validate_NoStyle, owner), item.Id);
        }

        // ===== B11: Seitenlayout und Papier (neue Regeln am Ende) =====

        /// <summary>Eckenradius höchstens halbe Etikettgröße, Layout passt aufs Blatt (Warnungen).</summary>
        private void CatalogRules()
        {
            var setup = label.Setup;
            if (setup is null) return;
            var layout = setup.Layout ?? new PageLayoutSettings();
            if (layout.CornerRadiusXMm > setup.WidthMm / 2 + 1e-9 || layout.CornerRadiusYMm > setup.HeightMm / 2 + 1e-9)
                issues.Add(new ValidationIssue(IssueSeverity.Warning, "label.layout.cornerRadius",
                    Format(CatalogStrings.Catalog_Validate_CornerRadius, Math.Max(layout.CornerRadiusXMm, layout.CornerRadiusYMm)), label.Id));
            if (!Catalog.StockLayout.FitsPaper(setup) && Catalog.StockLayout.PaperSize(setup) is { } paper)
                issues.Add(new ValidationIssue(IssueSeverity.Warning, "label.paper.tooSmall",
                    Format(CatalogStrings.Catalog_Validate_PaperTooSmall, Math.Max(1, layout.Columns), Math.Max(1, layout.Rows),
                        Math.Round(paper.Width, 1), Math.Round(paper.Height, 1)), label.Id));
        }
    }
}
