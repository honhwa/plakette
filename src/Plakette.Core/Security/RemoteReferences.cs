// SPDX-License-Identifier: MIT
using System.Text.Json.Nodes;
using Plakette.Core.Format;
using Plakette.Core.Model;

namespace Plakette.Core.Security;

/// <summary>
/// Findet die anderen Rechner, die ein Dokument in Pfaden nennt (Bilder, Hintergründe, „Mit Datei verknüpfen“,
/// Datenquellen, Formularaktionen …), für die Rückfrage beim Öffnen (SEC-001). Durchsucht jeden Text der Datei, nicht nur
/// bekannte Felder – auch Pfade in Platzhaltern und Formeln. Pfade, die erst beim Druck aus Daten entstehen, findet die
/// Suche nicht; für sie bleibt die Sperre des Pfad-Wächters mit Meldung am Objekt.
/// </summary>
public static class RemoteReferences
{
    /// <summary>Die Rechner („\server“, kleingeschrieben) in der Reihenfolge ihres ersten Auftretens.</summary>
    public static IReadOnlyList<string> Find(LabelDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        var result = new List<string>();
        var root = JsonNode.Parse(LabelFile.Serialize(document));
        var pending = new Stack<JsonNode?>();
        pending.Push(root);
        while (pending.Count > 0)
        {
            switch (pending.Pop())
            {
                case JsonObject o:
                    // Rückwärts, damit die Reihenfolge der Datei erhalten bleibt
                    foreach (var child in o.Select(p => p.Value).Reverse()) pending.Push(child);
                    break;
                case JsonArray a:
                    for (int i = a.Count - 1; i >= 0; i--) pending.Push(a[i]);
                    break;
                case JsonValue v when v.TryGetValue<string>(out var text) && !IsEmbeddedData(text):
                    foreach (var target in PathGuard.RemoteTargetsIn(text))
                        if (!result.Contains(target, StringComparer.OrdinalIgnoreCase)) result.Add(target);
                    break;
            }
        }
        return result;
    }

    // Eingebettete Bilder (Base64, „data:“) sind keine Pfade; „//“ kommt in Base64 zufällig vor
    private static bool IsEmbeddedData(string text) =>
        text.StartsWith("data:", StringComparison.OrdinalIgnoreCase)
        || (text.Length > 256 && text.All(c => char.IsAsciiLetterOrDigit(c) || c is '+' or '/' or '=' or '\r' or '\n'));

    /// <summary>Die Rechner aus <see cref="Find"/>, die weder bestätigt noch vertrauenswürdig sind – für sie fragt die Oberfläche.</summary>
    public static IReadOnlyList<string> Unconfirmed(LabelDocument document) =>
        PathGuard.Mode == RemoteFileAccess.Ask ? Find(document).Where(t => !PathGuard.IsConfirmed(t)).ToList() : [];
}
