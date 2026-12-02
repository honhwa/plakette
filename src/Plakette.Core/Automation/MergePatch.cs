// SPDX-License-Identifier: MIT
using System.Text.Json.Nodes;

namespace Plakette.Core.Automation;

/// <summary>
/// JSON Merge Patch nach RFC 7396 (§2, Pseudocode „MergePatch(Target, Patch)“): Ein Objekt im Patch wird Schlüssel für
/// Schlüssel eingemischt, <c>null</c> entfernt den Schlüssel, jeder andere Wert (auch eine Liste) ersetzt das Ziel ganz. Ist
/// der Patch kein Objekt, ersetzt er das Ziel. Weder Ziel noch Patch werden verändert.
/// </summary>
/// <remarks>
/// Im Dateiformat fehlen Standardwerte (<c>LabelFile</c>); „Schlüssel entfernt“ heißt deshalb „zurück auf den Standardwert“,
/// und die Eigenschaft steht danach nicht mehr in der Datei.
/// </remarks>
public static class MergePatch
{
    /// <summary>Das Ergebnis von <paramref name="patch"/> auf <paramref name="target"/> (beide dürfen null sein = JSON <c>null</c>).</summary>
    public static JsonNode? Apply(JsonNode? target, JsonNode? patch)
    {
        if (patch is not JsonObject patchObject) return patch?.DeepClone();
        var result = target is JsonObject targetObject ? (JsonObject)targetObject.DeepClone() : new JsonObject();
        foreach (var (name, value) in patchObject)
        {
            if (value is null)
            {
                result.Remove(name);
                continue;
            }
            result.TryGetPropertyValue(name, out var current);
            result[name] = Apply(current, value);
        }
        return result;
    }
}
