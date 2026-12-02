// SPDX-License-Identifier: MIT
namespace Plakette.Import.NiceLabel.Xml;

/// <summary>Merkmale einer Eigenschaft im Schema.</summary>
[Flags]
internal enum PropFlags
{
    None = 0,
    /// <summary>Bewusst ignoriert (Bearbeitungszustand, Merge-Name, Cache).</summary>
    Ignored = 1,
    /// <summary>Verschlüsselt; Wert wird nie übernommen.</summary>
    Encrypted = 2,
    /// <summary>Veraltet.</summary>
    Obsolete = 4,
    /// <summary>Standardwert nur angenommen.</summary>
    Assumed = 8,
    /// <summary>Vertraulich; Wert wird nicht übernommen.</summary>
    Sensitive = 16,
}

/// <summary>Eine bekannte Eigenschaft.</summary>
internal sealed record PropSpec(string Type, string Name, string? Default, PropFlags Flags);

/// <summary>Eine bekannte Klasse.</summary>
internal sealed class TypeSpec(string name, string? baseName)
{
    public string Name { get; } = name;
    public string? BaseName { get; } = baseName;
    public Dictionary<string, PropSpec> Props { get; } = new(StringComparer.Ordinal);
}

/// <summary>Schema aller bekannten Klassen und Standardwerte (aus <see cref="SchemaData"/>).</summary>
internal static class Schema
{
    private static readonly Dictionary<string, TypeSpec> Types = Parse(SchemaData.Text);

    /// <summary>Alle Eigenschaften (für Tests und Dokumentation).</summary>
    internal static IEnumerable<PropSpec> AllProps => Types.Values.SelectMany(t => t.Props.Values);

    /// <summary>Alle Klassennamen.</summary>
    internal static IEnumerable<string> TypeNames => Types.Keys;

    /// <summary>True, wenn die Klasse bekannt ist.</summary>
    internal static bool HasType(string type) => Types.ContainsKey(type);

    /// <summary>Sucht eine Eigenschaft entlang der Basisklassen.</summary>
    internal static PropSpec? Find(string type, string prop)
    {
        var t = Types.GetValueOrDefault(type);
        var guard = 0;
        while (t is not null && guard++ < 32)
        {
            if (t.Props.TryGetValue(prop, out var p)) return p;
            t = t.BaseName is null ? null : Types.GetValueOrDefault(t.BaseName);
        }
        return null;
    }

    private static Dictionary<string, TypeSpec> Parse(string text)
    {
        var types = new Dictionary<string, TypeSpec>(StringComparer.Ordinal);
        TypeSpec? current = null;
        foreach (var rawLine in text.Split('\n'))
        {
            var line = rawLine.TrimEnd('\r');
            if (line.Trim().Length == 0 || line.TrimStart().StartsWith('#')) continue;
            if (!char.IsWhiteSpace(line[0]))
            {
                var parts = line.Split(':', 2, StringSplitOptions.TrimEntries);
                current = new TypeSpec(parts[0], parts.Length > 1 ? parts[1] : null);
                if (!types.TryAdd(current.Name, current))
                    throw new InvalidOperationException($"Schema: Klasse doppelt: {current.Name}");
                continue;
            }
            if (current is null) throw new InvalidOperationException("Schema: Eigenschaft ohne Klasse");
            var tokens = line.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            var name = tokens[0];
            var def = tokens.Length > 1 ? tokens[1] : "-";
            var flags = PropFlags.None;
            foreach (var tok in tokens.Skip(2))
            {
                switch (tok)
                {
                    case "ign": flags |= PropFlags.Ignored; break;
                    case "enc": flags |= PropFlags.Encrypted; break;
                    case "obs": flags |= PropFlags.Obsolete; break;
                    case "asm": flags |= PropFlags.Assumed; break;
                    case "sens": flags |= PropFlags.Sensitive; break;
                    default:
                        throw new InvalidOperationException($"Schema: unbekanntes Merkmal '{tok}' bei {current.Name}.{name}");
                }
            }
            string? defaultValue = def switch { "-" => null, "\"\"" => "", _ => def };
            if (!current.Props.TryAdd(name, new PropSpec(current.Name, name, defaultValue, flags)))
                throw new InvalidOperationException($"Schema: Eigenschaft doppelt: {current.Name}.{name}");
        }
        foreach (var t in types.Values)
        {
            if (t.BaseName is not null && !types.ContainsKey(t.BaseName))
                throw new InvalidOperationException($"Schema: Basis {t.BaseName} von {t.Name} fehlt");
        }
        return types;
    }
}
