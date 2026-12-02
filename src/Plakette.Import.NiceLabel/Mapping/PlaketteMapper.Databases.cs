// SPDX-License-Identifier: MIT
using Plakette.Core.Data;
using N = Plakette.Import.NiceLabel.Model;

namespace Plakette.Import.NiceLabel.Mapping;

internal static partial class PlaketteMapper
{
    /// <summary>Eine Datenbank der Quelle, aufgeteilt in eine Plakette-Datenbank je Tabelle (Datensatzauswahl je Tabelle).</summary>
    private sealed record DatabasePlan(N.Database Source, List<(N.DataSet? Set, string Name, Dictionary<Guid, string> Fields)> Parts);

    /// <summary>Vergibt Namen für Datenbank(en) und Felder und meldet die Felder als Datenquellen <c>{Datenbank.Feld}</c> an.</summary>
    private static DatabasePlan PlanDatabase(LabelScope scope, N.Database db)
    {
        var parts = new List<(N.DataSet?, string, Dictionary<Guid, string>)>();
        var at = scope.At(db.Name);
        var sets = db.DataSets.Count == 0 ? [null] : db.DataSets.Cast<N.DataSet?>().ToList();
        foreach (var set in sets)
        {
            var baseName = sets.Count > 1 ? db.Name + "_" + (set!.TableName ?? set.Name) : db.Name;
            var name = scope.ClaimName(baseName, "Database", at);
            var fieldNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var fields = new Dictionary<Guid, string>();
            foreach (var f in set?.Fields ?? [])
            {
                var original = f.FieldName ?? f.Name;
                var candidate = LabelScope.Sanitize(original, "Field");
                var unique = candidate;
                for (var n = 2; !fieldNames.Add(unique); n++) unique = candidate + "_" + n.ToString(System.Globalization.CultureInfo.InvariantCulture);
                if (unique != original) scope.Context.Approx("name.sanitized", scope.At(db.Name + "." + original), null, original, unique);
                fields[f.Id] = unique;
                scope.Register(f.Id, name + "." + unique);
            }
            if (set is not null) scope.Register(set.Id, name);
            parts.Add((set, name, fields));
        }
        if (db.Id != Guid.Empty && parts.Count > 0) scope.Register(db.Id, parts[0].Item2);
        if (parts.Count > 1) scope.Context.Approx("database.split", at, null, db.Name, MapContext.Num(parts.Count));
        return new DatabasePlan(db, parts);
    }

    private static void MapDatabase(LabelScope scope, DatabasePlan plan)
    {
        var ctx = scope.Context;
        var db = plan.Source;
        var at = scope.At(db.Name);
        var kind = db.DatabaseType switch
        {
            N.DatabaseType.Csv => DatabaseKind.Csv,
            N.DatabaseType.Excel => DatabaseKind.Excel,
            N.DatabaseType.Access => DatabaseKind.Access,
            N.DatabaseType.MSSql => DatabaseKind.SqlServer,
            N.DatabaseType.Oracle => DatabaseKind.Oracle,
            N.DatabaseType.MySql => DatabaseKind.MySql,
            N.DatabaseType.Odbc => DatabaseKind.Odbc,
            _ => db.TypeName switch
            {
                "CSV" => DatabaseKind.Csv,
                "MSSql" => DatabaseKind.SqlServer,
                "MySql" => DatabaseKind.MySql,
                "Oracle" => DatabaseKind.Oracle,
                "Odbc" => DatabaseKind.Odbc,
                _ => (DatabaseKind?)null,
            },
        };
        if (kind is null)
        {
            // Generisches OLE DB (oder unbekannt): als ODBC mit Hinweis
            kind = DatabaseKind.Odbc;
            ctx.Approx(db.DatabaseType == N.DatabaseType.OleDB ? "database.kind.oledb" : "database.kind.unknown", at, null, db.Name, db.TypeName);
        }
        var reconnect = db.HadEncryptedConnectionString || db.HadEncryptedPassword || db.HadLegacyConnectionString;

        foreach (var (set, name, fields) in plan.Parts)
        {
            var target = new DatabaseSource { Name = name, Description = db.Description ?? "", Kind = kind.Value };
            var c = target.Connection;
            var file = db.FileName ?? db.ServerName;
            switch (kind.Value)
            {
                case DatabaseKind.Csv or DatabaseKind.Excel or DatabaseKind.Access:
                    c.FilePath = string.IsNullOrEmpty(file) ? null : LinkedPath(file);
                    break;
                case DatabaseKind.Odbc:
                    c.Dsn = string.IsNullOrEmpty(db.ServerName) ? null : db.ServerName;
                    break;
                default:
                    c.Server = string.IsNullOrEmpty(db.ServerName) ? null : db.ServerName;
                    c.Database = string.IsNullOrEmpty(db.DatabaseName) ? null : db.DatabaseName;
                    break;
            }
            c.UserName = string.IsNullOrEmpty(db.Username) ? null : db.Username;
            if (db.HadEncryptedPassword || !string.IsNullOrEmpty(db.Username)) c.Authentication = DatabaseAuthentication.Prompt;
            if (!string.IsNullOrEmpty(db.Driver)) c.Parameters["provider"] = db.Driver;

            if (reconnect)
            {
                target.NeedsReconnect = true;
                var tables = set is not null ? set.TableName ?? set.Name : string.Join(", ", db.Reconnect?.Tables ?? []);
                target.ReconnectHint = Messages.Text("database.reconnect.hint", ctx.Culture, db.Reconnect?.Type ?? db.TypeName, db.Reconnect?.FileName ?? file ?? "", tables);
                ctx.Missing("database.reconnect", at, null, name, db.Reconnect?.Type ?? db.TypeName, db.Reconnect?.FileName ?? file ?? "");
            }

            if (kind == DatabaseKind.Csv && set is not null)
            {
                target.TextFile = new TextFileSettings
                {
                    Encoding = db.FileEncoding switch
                    {
                        N.FileEncoding.Ascii => FileEncoding.Ascii,
                        N.FileEncoding.Utf8 => FileEncoding.Utf8,
                        N.FileEncoding.Utf16 => FileEncoding.Utf16,
                        N.FileEncoding.Utf16BE => FileEncoding.Utf16BigEndian,
                        _ => FileEncoding.Auto,
                    },
                    Structure = set.Delimited == false ? TextFileStructure.FixedWidth : TextFileStructure.Delimited,
                    Delimiter = set.Separator ?? ",",
                    Qualifier = set.TextQualifier ?? "\"",
                    HeaderRow = set.HasHeaderRow ?? true,
                    StartRow = Math.Max(1, set.RowIndex ?? 1),
                };
            }

            var table = new DatabaseTable { Name = kind == DatabaseKind.Csv ? "" : set?.TableName ?? set?.Name ?? "" };
            foreach (var f in set?.Fields ?? [])
            {
                var field = new DatabaseField
                {
                    Name = fields[f.Id],
                    Column = (f.FieldName ?? f.Name) == fields[f.Id] ? null : f.FieldName ?? f.Name,
                    Type = FieldType(f.FieldType),
                    Length = f.Constraints is { Length: > 0 } fc ? fc.Length : null,
                    DateFormat = f.FormattingContents is N.DateTimeContentsBase dt ? dt.InputFormat ?? dt.OutputFormat : null,
                    NativeType = string.IsNullOrEmpty(f.FieldNativeType) ? null : f.FieldNativeType,
                };
                MapContext.SetRaw(() => field.Extra, x => field.Extra = x, new RawBag()
                    .Add("id", f.Id == Guid.Empty ? null : f.Id.ToString())

                    .AddIf("order", f.FieldOrder, 0)
                    .AddIf("truncation", f.TruncationLength, 0)
                    .AddIf("codePage", f.CodePage, 0)
                    .AddIf("readOnly", f.IsReadOnly, false)
                    .Add("sampleValue", f.IsSampleValueAutoGenerated ? null : LabelScope.ContentsText(f.SampleValue)));
                table.Fields.Add(field);
            }
            target.Tables.Add(table);

            var raw = new RawBag()
                .Add("id", db.Id == Guid.Empty ? null : db.Id.ToString())
                .Add("name", db.Name == name ? null : db.Name)
                .Add("type", db.TypeName)
                .Add("databaseType", db.DatabaseType?.ToString())
                .Unknown(db.Unknown);
            if (set is not null)
            {
                if (set.IsCustomSql)
                {
                    target.Query = set.CustomSql;
                    ctx.Approx("database.query", at, null, name);
                }
                if (set.UseFieldForSearching && set.SearchField is { Length: > 0 } search)
                    target.SearchField = set.Fields.FirstOrDefault(x => x.FieldName == search || x.Name == search) is { } sf ? fields[sf.Id] : LabelScope.Sanitize(search, "Field");
                var byColumn = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var f in set.Fields) byColumn.TryAdd(f.FieldName ?? f.Name, fields[f.Id]);
                if (set.Filters.Count > 0)
                {
                    var filter = set.IsFilterEnabled ? Filter(scope, set.Filters, byColumn) : null;
                    if (filter is not null)
                    {
                        target.Filter = filter;
                        ctx.Approx("database.filter", at, null, name, MapContext.Num(set.Filters.Count));
                    }
                    else
                    {
                        raw.Add("filters", set.Filters).AddIf("filterEnabled", set.IsFilterEnabled, false);
                        ctx.Missing(set.IsFilterEnabled ? "database.filter.raw" : "database.filter.disabled", at, null, name, MapContext.Num(set.Filters.Count));
                    }
                }
                if (set.Sorting.Count > 0)
                {
                    var sort = Sorting(set.Sorting, byColumn);
                    if (sort is not null)
                    {
                        target.Sort = sort;
                        ctx.Taken("database.sort", at, null, name, MapContext.Num(sort.Count));
                    }
                    else
                    {
                        raw.Add("sorting", set.Sorting);
                        ctx.Missing("database.sort.raw", at, null, name);
                    }
                }
                if (set.Usage is { } u)
                {
                    var records = target.Records;
                    records.Mode = u.RecordRetrieving switch
                    {
                        N.RecordRetrieving.FirstOnly => RecordSelectionMode.First,
                        N.RecordRetrieving.LastOnly => RecordSelectionMode.Last,
                        N.RecordRetrieving.Selected => RecordSelectionMode.Selected,
                        N.RecordRetrieving.OnlyOneSelected => RecordSelectionMode.SingleSelected,
                        _ => RecordSelectionMode.All,
                    };
                    records.ShowAtPrint = u.AllowRecordSelection;
                    records.Skip = Math.Max(0, u.SkipFirstRecords);
                    records.CopiesPerRecord = scope.Content(u.LabelsPerRecord, at) is { Length: > 0 } copies ? copies : "1";
                    records.CopiesChangeableAtPrint = u.CanUpdateLabelsPerRecord;
                    records.SameRecordForJob = u.SingleRecord;
                    if (u.CollectRecords is not null)
                    {
                        raw.Add("collectRecords", u.CollectRecords);
                        ctx.Missing("database.collect", at, null, name);
                    }
                }
                raw.Add("dataSet", new { set.Name, set.TypeName, set.SchemaName, readOnly = set.IsReadOnly })
                    .Add("dataSetUnknown", set.Unknown?.Select(x => new { x.Element, x.Type, x.Xml }).ToList());
            }
            MapContext.SetRaw(() => target.Extra, x => target.Extra = x, raw);
            scope.Target.Databases.Add(target);
            ctx.Taken("database.taken", at, null, name, target.Kind.ToString(), MapContext.Num(target.Tables.Sum(t => t.Fields.Count)));
        }
    }

    private static DatabaseFieldType FieldType(string? dotnetType)
    {
        var t = dotnetType?.Split(',')[0].Trim() ?? "";
        return t switch
        {
            "System.DateTime" or "System.DateTimeOffset" => DatabaseFieldType.Date,
            "System.Boolean" => DatabaseFieldType.Boolean,
            "System.Byte[]" => DatabaseFieldType.Binary,
            "System.Int16" or "System.Int32" or "System.Int64" or "System.Byte" or "System.Decimal" or "System.Double" or "System.Single"
                or "System.UInt16" or "System.UInt32" or "System.UInt64" => DatabaseFieldType.Number,
            _ => DatabaseFieldType.Text,
        };
    }

    // ------------------------------------------------------------ Filter und Sortierung

    /// <summary>Wert eines Blatts unter einem der Namen.</summary>
    private static string? Leaf(N.StructureNode n, params string[] names)
    {
        foreach (var name in names)
        {
            var child = n.Child(name);
            if (child?.Value is { } v) return v;
            if (child?.Child("FixedValue") is { } fv) return fv.Children?.FirstOrDefault(c => c.Value is not null)?.Value ?? fv.Value;
        }
        return null;
    }

    /// <summary>
    /// Filter der Tabelle als Baum (Einträge „Ausdruck“, „logischer Operator“, „Klammer“; Vergleiche
    /// = &lt;&gt; &gt; &gt;= &lt; &lt;= LIKE IS NULL IS NOT NULL; Operatoren And, Nand, Or, Nor, Xor, Xnor, Not). Die
    /// Elementnamen der Datei sind nicht beschrieben; erkannt werden die Namen aus 04. Unbekanntes → null (Rohdaten).
    /// </summary>
    private static FilterGroup? Filter(LabelScope scope, List<N.StructureNode> items, Dictionary<string, string> fields)
    {
        var stack = new Stack<(FilterGroup Group, List<object> Terms, List<string> Ops, bool Negate)>();
        stack.Push((new FilterGroup(), [], [], false));
        var negateNext = false;
        foreach (var item in items)
        {
            var kind = Leaf(item, "ItemType", "FilterItemType", "Type");
            var op = Leaf(item, "LogicalOperator", "LogicalOperatorType", "Operator");
            var bracket = Leaf(item, "Bracket", "BracketType");
            var field = Leaf(item, "FieldName", "Field");
            if (kind is "2" or "Bracket" || (kind is null && bracket is not null && field is null))
            {
                if (bracket is "(" or "0" or "Open" or "Left")
                {
                    stack.Push((new FilterGroup(), [], [], negateNext));
                    negateNext = false;
                }
                else if (bracket is ")" or "1" or "Close" or "Right" && stack.Count > 1)
                {
                    var closed = Close(stack.Pop());
                    if (closed is null) return null;
                    stack.Peek().Terms.Add(closed);
                }
                else return null;
            }
            else if (kind is "1" or "LogicalOperator" || (kind is null && op is not null && field is null))
            {
                switch (op)
                {
                    case "0" or "And": stack.Peek().Ops.Add("and"); break;
                    case "1" or "Nand": stack.Peek().Ops.Add("and"); negateNext = !negateNext; break;
                    case "2" or "Or": stack.Peek().Ops.Add("or"); break;
                    case "3" or "Nor": stack.Peek().Ops.Add("or"); negateNext = !negateNext; break;
                    case "4" or "Xor": stack.Peek().Ops.Add("xor"); break;
                    case "5" or "Xnor": stack.Peek().Ops.Add("xor"); negateNext = !negateNext; break;
                    case "6" or "Not": negateNext = !negateNext; break;
                    default: return null;
                }
            }
            else
            {
                if (field is null || !fields.TryGetValue(field, out var mapped)) return null;
                var relation = Leaf(item, "Relation", "FieldRelation", "RelationType", "FieldRelationType");
                FilterOperator? oper = relation switch
                {
                    null or "0" or "=" or "Equal" => FilterOperator.Equal,
                    "1" or "<>" or "NotEqual" => FilterOperator.NotEqual,
                    "2" or ">" or "Greater" => FilterOperator.Greater,
                    "3" or ">=" or "GreaterOrEqual" => FilterOperator.GreaterOrEqual,
                    "4" or "<" or "Less" => FilterOperator.Less,
                    "5" or "<=" or "LessOrEqual" => FilterOperator.LessOrEqual,
                    "6" or "LIKE" or "Like" => FilterOperator.Like,
                    "7" or "IS NULL" or "IsNull" => FilterOperator.IsEmpty,
                    "8" or "IS NOT NULL" or "IsNotNull" => FilterOperator.IsNotEmpty,
                    _ => null,
                };
                if (oper is null) return null;
                var value = item.Child("FilterDataSource") is { } ds && Guid.TryParse(ds.Child("Id")?.Value ?? ds.Value, out var sid) && scope.SourceName(new N.Ref { Id = sid }) is { } source
                    ? "{" + source + "}"
                    : Template.Escape(Leaf(item, "FilterValue", "Value") ?? "");
                var condition = new FilterCondition { Field = mapped, Operator = oper.Value, Value = value };
                if (negateNext)
                {
                    stack.Peek().Terms.Add(new FilterGroup { Negate = true, Conditions = [condition] });
                    negateNext = false;
                }
                else stack.Peek().Terms.Add(condition);
            }
        }
        return stack.Count == 1 ? Close(stack.Pop()) : null;
    }

    /// <summary>Schließt eine Gruppe: UND bindet stärker als ODER/ENTWEDER-ODER.</summary>
    private static FilterGroup? Close((FilterGroup Group, List<object> Terms, List<string> Ops, bool Negate) g)
    {
        if (g.Terms.Count == 0 || g.Ops.Count != g.Terms.Count - 1) return g.Terms.Count == 0 ? null : g.Ops.Count == 0 ? Wrap(g.Terms, FilterLogic.And, g.Negate) : null;
        var chunks = new List<List<object>> { new() { g.Terms[0] } };
        var outer = new List<string>();
        for (var i = 0; i < g.Ops.Count; i++)
        {
            if (g.Ops[i] == "and") chunks[^1].Add(g.Terms[i + 1]);
            else
            {
                outer.Add(g.Ops[i]);
                chunks.Add([g.Terms[i + 1]]);
            }
        }
        if (outer.Distinct().Count() > 1) return null;
        if (chunks.Count == 1) return Wrap(chunks[0], FilterLogic.And, g.Negate);
        var logic = outer[0] == "xor" ? FilterLogic.Xor : FilterLogic.Or;
        return Wrap(chunks.Select(c => c.Count == 1 ? c[0] : Wrap(c, FilterLogic.And, false)).ToList(), logic, g.Negate);
    }

    private static FilterGroup Wrap(List<object> terms, FilterLogic logic, bool negate)
    {
        var group = new FilterGroup { Logic = logic, Negate = negate };
        foreach (var t in terms)
        {
            if (t is FilterCondition c) group.Conditions.Add(c);
            else group.Groups.Add((FilterGroup)t);
        }
        return group;
    }

    /// <summary>Sortierung (Liste aus FieldName und SortDirection).</summary>
    private static List<SortField>? Sorting(List<N.StructureNode> items, Dictionary<string, string> fields)
    {
        var list = new List<SortField>();
        foreach (var item in items)
        {
            var field = Leaf(item, "FieldName", "Field");
            if (field is null || !fields.TryGetValue(field, out var mapped)) return null;
            var direction = Leaf(item, "SortDirection", "Direction");
            if (direction is not (null or "0" or "1" or "Ascending" or "Descending")) return null;
            list.Add(new SortField { Field = mapped, Descending = direction is "1" or "Descending" });
        }
        return list;
    }
}