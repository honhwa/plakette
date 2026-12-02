// SPDX-License-Identifier: MIT
namespace Plakette.Core.Format;

/// <summary>Wie schwer ein Befund wiegt.</summary>
public enum IssueSeverity
{
    /// <summary>Fehler: so wird nicht gedruckt.</summary>
    Error,
    /// <summary>Warnung: druckbar, aber vermutlich nicht gemeint.</summary>
    Warning,
}

/// <summary>Ein Befund von <see cref="LabelValidator.Validate"/>, mit dem Ort, an dem er steht.</summary>
/// <param name="Severity">Schwere.</param>
/// <param name="Code">Feste Kennung der Regel (z. B. „item.layer.unknown“), unabhängig von der Sprache.</param>
/// <param name="Message">Meldung in der Sprache der Oberfläche.</param>
/// <param name="LabelId">Etikett; null = Datei.</param>
/// <param name="ItemId">Objekt; null = kein Objekt.</param>
/// <param name="DataSource">Name der Variablen, Funktion oder Datenbank; null = keine.</param>
public sealed record ValidationIssue(IssueSeverity Severity, string Code, string Message, string? LabelId = null, string? ItemId = null, string? DataSource = null);
