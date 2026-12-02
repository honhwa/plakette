// SPDX-License-Identifier: MIT
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Plakette.Core.Model;

/// <summary>
/// Kennwortschutz gegen Bearbeiten (B14, Kapitel 14 IC-443, UI-862 ff.): Plakette öffnet ein geschütztes Etikett nur zum
/// Ansehen und Drucken; bearbeiten lässt es sich erst nach Eingabe des Kennworts. Gespeichert wird nie das Kennwort,
/// sondern ein Prüfwert (PBKDF2 mit Salz, siehe <see cref="Library.DocumentProtector"/>). Das ist ein Bearbeitungsschutz,
/// keine Verschlüsselung: Wer die Datei mit einem Texteditor ändert, kann den Schutz entfernen.
/// </summary>
public sealed class DocumentProtection
{
    /// <summary>Verfahren des Prüfwerts.</summary>
    public string Method { get; set; } = Library.DocumentProtector.Method;

    /// <summary>Wiederholungen von PBKDF2.</summary>
    public int Iterations { get; set; } = StoredDefaultIterations;

    /// <summary>
    /// Standardwert im Dateiformat (100 000, wie in 0.2 – nicht gespeichert, wenn gleich); neue Kennwörter setzen
    /// <see cref="Library.DocumentProtector.DefaultIterations"/> und speichern die Zahl damit ausdrücklich (SEC-034).
    /// </summary>
    public const int StoredDefaultIterations = 100_000;

    /// <summary>Zufälliges Salz (Base64).</summary>
    public string Salt { get; set; } = "";

    /// <summary>Prüfwert des Kennworts (Base64).</summary>
    public string Hash { get; set; } = "";

    /// <summary>Unbekannte Felder; bleiben beim Speichern erhalten.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; set; }
}
