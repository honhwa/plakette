// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Text;
using Plakette.Core.Data;
using N = Plakette.Import.NiceLabel.Model;
using P = Plakette.Core.Model;

namespace Plakette.Import.NiceLabel.Mapping;

/// <summary>
/// Zustand eines Etiketts während der Abbildung: Namensraum der Datenquellen (ein Namensraum für Variablen, Funktionen
/// und Datenbanken, Spezifikation 0.2 §4.1), Objektkennungen alt → neu, Auflösung von Verweisen in Platzhalter.
/// </summary>
internal sealed class LabelScope
{
    private readonly HashSet<string> _names = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<Guid, string> _sources = [];
    private readonly Dictionary<Guid, string> _itemIds = [];
    private readonly HashSet<string> _usedItemIds = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<Guid, string> _objectLinks = [];
    private int _seed;

    internal LabelScope(MapContext context, N.Label source, P.LabelDefinition target, string location)
    {
        Context = context;
        Source = source;
        Target = target;
        Location = location;
    }

    internal MapContext Context { get; }
    internal N.Label Source { get; }
    internal P.LabelDefinition Target { get; }

    /// <summary>Ortsangabe des Etiketts (Container-Eintrag).</summary>
    internal string Location { get; }

    /// <summary>Auflösung für Punkte (Modulbreite, Rundung).</summary>
    internal int Dpi { get; set; } = 203;

    /// <summary>Funktionen der Quelle (für Funktionen, die auf andere verweisen).</summary>
    internal List<N.FunctionBase> SourceFunctions { get; } = [];

    /// <summary>Schon abgebildete Gruppen (jede Gruppe genau einmal).</summary>
    internal HashSet<Guid> MappedGroups { get; } = [];

    /// <summary>Objekte unbekannter Art der aktuellen Seite (Rohdaten der Seite).</summary>
    internal List<object> UnknownItems { get; } = [];

    /// <summary>Ebenenkennungen der Seiten nach Quell-Id.</summary>
    internal Dictionary<Guid, string> LayerIds { get; } = [];

    /// <summary>Objekte der Quelle nach Id (für Gruppen, relative Position, „mit Objekt verknüpfen“).</summary>
    internal Dictionary<Guid, N.LabelItem> SourceItems { get; } = [];

    /// <summary>Ortsangabe eines Elements.</summary>
    internal string At(string what) => string.IsNullOrEmpty(what) ? Location : Location + " › " + what;

    // ------------------------------------------------------------ Namen

    /// <summary>
    /// Vergibt einen gültigen, eindeutigen Namen (<c>^[\p{L}_][\p{L}\p{Nd}_]{0,49}$</c>) und meldet eine Änderung als angenähert.
    /// </summary>
    internal string ClaimName(string? original, string fallback, string location)
    {
        var name = Unique(Sanitize(original, fallback));
        if (!string.Equals(name, original, StringComparison.Ordinal))
            Context.Approx("name.sanitized", location, null, original ?? "", name);
        return name;
    }

    /// <summary>Merkt den Namen einer Datenquelle zur Quell-Id.</summary>
    internal void Register(Guid id, string placeholderName)
    {
        if (id == Guid.Empty) return;
        _sources.TryAdd(id, placeholderName);
        Context.DataSourceNames.TryAdd(id, placeholderName);
    }

    /// <summary>Ist der Name schon vergeben?</summary>
    internal bool IsTaken(string name) => _names.Contains(name);

    /// <summary>Gültiger Name einer Datenquelle (ohne Eindeutigkeit).</summary>
    internal static string Sanitize(string? original, string fallback)
    {
        var sb = new StringBuilder();
        var pendingUnderscore = false;
        foreach (var c in original ?? "")
        {
            var cat = CharUnicodeInfo.GetUnicodeCategory(c);
            var ok = c == '_' || char.IsLetter(c) || cat == UnicodeCategory.DecimalDigitNumber;
            if (!ok)
            {
                pendingUnderscore = sb.Length > 0;
                continue;
            }
            if (pendingUnderscore && c != '_') sb.Append('_');
            pendingUnderscore = false;
            sb.Append(c);
        }
        var name = sb.ToString();
        if (name.Length == 0) name = fallback;
        if (!(char.IsLetter(name[0]) || name[0] == '_')) name = "_" + name;
        if (name.Length > Variable.MaxNameLength) name = name[..Variable.MaxNameLength];
        return name;
    }

    private string Unique(string name)
    {
        var candidate = name;
        for (var n = 2; !_names.Add(candidate); n++)
        {
            var suffix = "_" + n.ToString(CultureInfo.InvariantCulture);
            candidate = (name.Length + suffix.Length > Variable.MaxNameLength ? name[..(Variable.MaxNameLength - suffix.Length)] : name) + suffix;
        }
        return candidate;
    }

    // ------------------------------------------------------------ Objekte

    /// <summary>Neue Kennung eines Objekts (deterministisch aus der Quell-Id).</summary>
    internal string ItemId(Guid source)
    {
        if (source != Guid.Empty && _itemIds.TryGetValue(source, out var known)) return known;
        var id = MapContext.ItemId(source, _usedItemIds, _seed++);
        if (source != Guid.Empty) _itemIds[source] = id;
        return id;
    }

    /// <summary>Kennung eines schon vergebenen Objekts; null, wenn es das Objekt nicht gibt.</summary>
    internal string? KnownItemId(Guid source) => _itemIds.GetValueOrDefault(source);

    // ------------------------------------------------------------ Verweise

    /// <summary>
    /// Platzhalter <c>{Name}</c> zu einem Verweis der Quelle; „mit Objekt verknüpfen“ wird zu einer Funktion
    /// <c>objectLink</c>. null, wenn das Ziel fehlt (gemeldet).
    /// </summary>
    internal string? Placeholder(N.Ref? r, string location, string? itemId = null)
    {
        if (r is null) return null;
        if (_sources.TryGetValue(r.Id, out var name)) return "{" + name + "}";
        if (r.Kind is N.RefTargetKind.DocumentItem or N.RefTargetKind.Group && KnownItemId(r.Id) is { } target)
            return "{" + ObjectLink(r, target) + "}";
        Context.Missing("reference.unresolved", location, itemId, r.Name ?? r.Id.ToString(), r.Kind.ToString());
        return null;
    }

    /// <summary>Name einer Datenquelle zu einem Verweis (ohne Klammern); null, wenn sie fehlt.</summary>
    internal string? SourceName(N.Ref? r) => r is not null && _sources.TryGetValue(r.Id, out var name) ? name : null;

    private string ObjectLink(N.Ref r, string targetId)
    {
        if (_objectLinks.TryGetValue(r.Id, out var existing)) return existing;
        var name = ClaimName("Link_" + (r.Name ?? targetId), "Link", At(r.Name ?? targetId));
        Target.Functions.Add(new ObjectLinkFunction { Name = name, ObjectId = targetId, IsPrivate = true });
        _objectLinks[r.Id] = name;
        Context.Taken("function.objectLink", At(r.Name ?? targetId), targetId, name, r.Name ?? "");
        return name;
    }

    /// <summary>Inhalt mit Platzhaltern aus einem Datenwert (fest oder Verweis).</summary>
    internal string? Content(N.DataValue? value, string location, string? itemId = null)
    {
        if (value is null) return null;
        if (value.Source is not null) return Placeholder(value.Source, location, itemId);
        return value.Fixed is null ? null : Literal(ContentsText(value.Fixed));
    }

    /// <summary>Fester Text als Inhalt (Klammern verdoppelt, Zeilenende <c>\n</c>).</summary>
    internal static string Literal(string? text) => Template.Escape((text ?? "").Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n'));

    /// <summary>Text eines festen Werts der Quelle.</summary>
    internal static string ContentsText(N.Contents? c) => c switch
    {
        null => "",
        N.StringContents s => s.StringValue,
        N.MaskedStringContents m => m.NonMaskedValue ?? m.UserValue ?? "",
        N.IntegerContents i => i.Int32Value.ToString(CultureInfo.InvariantCulture),
        N.DoubleContents d => c.UserValue ?? d.DoubleValue.ToString("R", CultureInfo.InvariantCulture),
        N.PickListContents p => p.SelectedValue ?? c.UserValue ?? "",
        N.DateTimeContents dt => c.UserValue ?? (dt.DateTimeValue is { } v ? v.ToString(dt.OutputFormat ?? "yyyy-MM-dd", CultureInfo.InvariantCulture) : ""),
        _ => c.UserValue ?? "",
    };
}
