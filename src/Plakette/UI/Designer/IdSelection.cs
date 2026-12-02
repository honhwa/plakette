// SPDX-License-Identifier: MIT
using System.Collections;

namespace Plakette.UI.Designer;

/// <summary>
/// Kennungen der gewählten Objekte in der Reihenfolge der Auswahl, mit Nachschlagen in konstanter Zeit (UX-002: bei
/// 2.000 gewählten Objekten fragt die Fläche je Objekt „gewählt?“ – mit einer Liste wäre das quadratisch).
/// </summary>
internal sealed class IdSelection : IReadOnlyList<string>
{
    private readonly List<string> _order = [];
    private readonly HashSet<string> _set = new(StringComparer.Ordinal);

    /// <inheritdoc/>
    public int Count => _order.Count;

    /// <inheritdoc/>
    public string this[int index] => _order[index];

    /// <summary>Ist die Kennung gewählt?</summary>
    public bool Contains(string? id) => id is not null && _set.Contains(id);

    /// <summary>Leert die Auswahl.</summary>
    public void Clear()
    {
        _order.Clear();
        _set.Clear();
    }

    /// <summary>Hängt Kennungen an (doppelte bleiben einmal).</summary>
    public void AddRange(IEnumerable<string> ids)
    {
        foreach (var id in ids)
            if (_set.Add(id)) _order.Add(id);
    }

    /// <summary>Entfernt alle Kennungen, für die <paramref name="match"/> gilt; Anzahl der entfernten.</summary>
    public int RemoveAll(Predicate<string> match)
    {
        int removed = _order.RemoveAll(match);
        if (removed > 0)
        {
            _set.Clear();
            foreach (var id in _order) _set.Add(id);
        }
        return removed;
    }

    /// <inheritdoc/>
    public IEnumerator<string> GetEnumerator() => _order.GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
