// SPDX-License-Identifier: MIT
using Plakette.Core.Data;

namespace Plakette.Core.Zpl;

/// <summary>
/// Das ZPL ließ sich nicht erzeugen: ungültige Etiketteneinrichtung, ungültige Daten (siehe
/// <see cref="LabelDataEngine.Validate(int)"/>), ein Objekt mit Fehler (z. B. ungültiger Barcode-Inhalt) oder eine
/// unzulässige Menge. Es wird nie stillschweigend etwas anderes gedruckt; die Meldungen sind übersetzt.
/// </summary>
public sealed class ZplException : Exception
{
    /// <summary>Mit einzelnen Fehlern; die Meldung der Ausnahme ist ihre Liste, eine Meldung je Zeile.</summary>
    /// <param name="errors">Mindestens ein Fehler.</param>
    public ZplException(IReadOnlyList<DataError> errors)
        : base(string.Join("\n", Check(errors).Select(e => e.Message)))
    {
        Errors = errors;
    }

    /// <summary>Alle Fehler in Prüfreihenfolge: Variable bzw. Objekt (Kennung), sonst beides null (Einrichtung, Menge).</summary>
    public IReadOnlyList<DataError> Errors { get; }

    /// <summary>Ein Fehler ohne Bezug zu einer Variablen oder einem Objekt (Einrichtung, Menge, Kopien).</summary>
    internal static ZplException General(string message) => new([new DataError(null, null, message)]);

    /// <summary>Ein Fehler eines Objekts.</summary>
    internal static ZplException ForItem(string itemId, string message) => new([new DataError(null, itemId, message)]);

    private static IReadOnlyList<DataError> Check(IReadOnlyList<DataError> errors)
    {
        ArgumentNullException.ThrowIfNull(errors);
        if (errors.Count == 0) throw new ArgumentException(null, nameof(errors));
        return errors;
    }
}
