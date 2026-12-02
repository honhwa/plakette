// SPDX-License-Identifier: MIT
namespace Plakette.Core.Library;

/// <summary>
/// Betriebsart für Bediener (B14, Kapitel 14 UI-015, IC-586), als Einstellung oder per Richtlinie erzwungen
/// (<c>operator.mode</c>).
/// </summary>
public enum OperatorMode
{
    /// <summary>Alles erlaubt (Standard).</summary>
    Full,
    /// <summary>Ändern und Drucken erlaubt, Speichern gesperrt (IC-586).</summary>
    NoSave,
    /// <summary>
    /// Nur lesen: Etiketten ansehen, Vorschau, als ZPL/PDF speichern; Designer und Speichern gesperrt, nichts geht an einen
    /// Drucker (Zusammenführung B14/B19: derselbe Modus wie <c>--nur-lesen</c>, Kapitel 14 IC-583). Drucken ohne Designer:
    /// <see cref="PrintOnly"/>.
    /// </summary>
    ReadOnly,
    /// <summary>Nur drucken: kein Designer, nur Öffnen und Drucken (Druckstation).</summary>
    PrintOnly,
}

/// <summary>Was eine <see cref="OperatorMode"/> erlaubt.</summary>
public static class OperatorRules
{
    /// <summary>Darf im Designer bearbeitet werden?</summary>
    public static bool CanEdit(OperatorMode mode) => mode is OperatorMode.Full or OperatorMode.NoSave;

    /// <summary>Darf gespeichert werden (Etiketten, Bibliothek)?</summary>
    public static bool CanSave(OperatorMode mode) => mode == OperatorMode.Full;

    /// <summary>Ist der Designer zu sehen?</summary>
    public static bool ShowsDesigner(OperatorMode mode) => mode != OperatorMode.PrintOnly;
}
