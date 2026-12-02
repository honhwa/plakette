// SPDX-License-Identifier: MIT
namespace Plakette;

// B19: Startangabe --nur-lesen/--read-only der Oberfläche (Kapitel 14 IC-583)
internal sealed partial record StartOptions
{
    /// <summary>Nur-lesen-Modus: Vorschau und „Als ZPL speichern“ gehen, an einen Drucker geht nichts.</summary>
    public bool ReadOnly { get; init; }
}
