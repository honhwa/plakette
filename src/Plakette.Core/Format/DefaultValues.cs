// SPDX-License-Identifier: MIT
using System.Collections;
using System.Collections.Concurrent;
using System.Text.Json.Serialization.Metadata;

namespace Plakette.Core.Format;

/// <summary>
/// Lässt beim Schreiben Eigenschaften weg, die ihren Standardwert haben (wie ein neu angelegtes Objekt derselben Klasse):
/// gleiche Zahlen, Texte und Aufzählungen, leere Listen, deren Standard auch leer ist, und Unterobjekte, deren Eigenschaften
/// alle Standard sind. Die Standardwerte gehören damit zur Formatversion: Wer einen ändert, braucht eine neue Formatversion
/// mit Migration. Gilt für die Klassen von Plakette.Core, nicht für Strukturen (z. B. Punkte).
/// </summary>
internal static class DefaultValues
{
    private static readonly ConcurrentDictionary<Type, object?> s_defaults = new();

    /// <summary>Modifier für <see cref="DefaultJsonTypeInfoResolver"/>.</summary>
    public static void Modify(JsonTypeInfo info)
    {
        if (info.Kind != JsonTypeInfoKind.Object || !IsModelClass(info.Type)) return;
        var instance = DefaultOf(info.Type);
        if (instance is null) return;
        foreach (var property in info.Properties)
        {
            if (property.Get is not { } get || property.IsExtensionData || IsIgnored(property)) continue;
            // Die Formatversion steht immer in der Datei
            if (info.Type == typeof(Model.LabelDocument) && property.Name == "formatVersion") continue;
            object? standard = get(instance);
            var previous = property.ShouldSerialize;
            property.ShouldSerialize = (owner, value) => (previous is null || previous(owner, value)) && !IsDefault(value, standard, info.Options);
        }
    }

    /// <summary>
    /// Modifier: Eigenschaften der Basisklasse zuerst (Kennung, Name, Lage vor den Eigenschaften der Objektart), sonst in der
    /// Reihenfolge der Deklaration – gleiche Reihenfolge in jeder Datei, gut lesbar.
    /// </summary>
    public static void Order(JsonTypeInfo info)
    {
        if (info.Kind != JsonTypeInfoKind.Object || info.Type.Namespace?.StartsWith("Plakette.Core.", StringComparison.Ordinal) != true) return;
        var declared = new Dictionary<string, int>(StringComparer.Ordinal);
        var chain = new List<Type>();
        for (var type = info.Type; type is not null && type != typeof(object); type = type.BaseType) chain.Insert(0, type);
        int position = 0;
        foreach (var type in chain)
            foreach (var member in type.GetProperties(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.DeclaredOnly))
                declared.TryAdd(member.Name, position++);
        foreach (var property in info.Properties)
            if (property.AttributeProvider is System.Reflection.PropertyInfo member && declared.TryGetValue(member.Name, out var order))
                property.Order = order;
    }

    /// <summary>Hat <paramref name="value"/> den Standardwert <paramref name="standard"/>?</summary>
    internal static bool IsDefault(object? value, object? standard, System.Text.Json.JsonSerializerOptions options)
    {
        if (value is null || standard is null) return value is null && standard is null;
        if (value is string || value.GetType().IsValueType) return Equals(value, standard);
        if (value is ICollection collection)
            return collection.Count == 0 && standard is ICollection empty && empty.Count == 0;
        if (value.GetType() != standard.GetType() || !IsModelClass(value.GetType())) return false;
        // Unterobjekt: Standard, wenn alle Eigenschaften Standard sind und es keine unbekannten Felder hat
        var info = options.GetTypeInfo(value.GetType());
        foreach (var property in info.Properties)
        {
            if (property.Get is not { } get || IsIgnored(property)) continue;
            var current = get(value);
            if (property.IsExtensionData)
            {
                if (current is ICollection { Count: > 0 }) return false;
                continue;
            }
            if (!IsDefault(current, get(standard), options)) return false;
        }
        return true;
    }

    /// <summary>Wird die Eigenschaft nie gespeichert (<see cref="System.Text.Json.Serialization.JsonIgnoreAttribute"/>, z. B. Sichten für Plakette 0.1)?</summary>
    /// <remarks>UX-002: je Eigenschaft gemerkt – die Prüfung über Reflexion kostete bei 2.000 Objekten je Anordnung Sekunden.</remarks>
    internal static bool IsIgnored(JsonPropertyInfo property) => s_ignored.GetOrAdd(property, static p =>
        p.AttributeProvider?.IsDefined(typeof(System.Text.Json.Serialization.JsonIgnoreAttribute), false) == true);

    private static readonly ConcurrentDictionary<JsonPropertyInfo, bool> s_ignored = new(ReferenceEqualityComparer.Instance);

    private static bool IsModelClass(Type type) =>
        type.IsClass && !type.IsAbstract && type.Namespace is { } ns && ns.StartsWith("Plakette.Core.", StringComparison.Ordinal)
        && type.GetConstructor(Type.EmptyTypes) is not null;

    /// <summary>Ein neu angelegtes Objekt der Klasse (zwischengespeichert, nicht verändern); null, wenn es keins gibt.</summary>
    internal static object? DefaultOf(Type type) => s_defaults.GetOrAdd(type, static t =>
    {
        try
        {
            return Activator.CreateInstance(t);
        }
        catch (Exception ex) when (ex is MissingMethodException or MemberAccessException or System.Reflection.TargetInvocationException)
        {
            return null;
        }
    });
}
