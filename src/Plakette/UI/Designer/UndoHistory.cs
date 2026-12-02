// SPDX-License-Identifier: MIT
namespace Plakette.UI.Designer;

/// <summary>
/// Rückgängig/Wiederholen mit Schnappschüssen (Spezifikation §9.3): Vor jeder Änderung wird der Zustand als
/// <see cref="DocumentSnapshot"/> (Text von <c>LabelFile.Serialize</c>, Bilddaten als geteilte Verweise) abgelegt,
/// höchstens <see cref="Limit"/> Schritte und höchstens <see cref="MaxBytes"/> Speicher. Zusammenhängende Änderungen
/// (eine Texteingabe, mehrere Pfeiltasten) tragen denselben Schlüssel und ergeben einen Schritt, bis
/// <see cref="EndMerge"/> den Schritt abschließt. Jeder Schritt hat eine Beschreibung („Rechteck 1 verschieben“) für die
/// Listen an den Knöpfen Rückgängig und Wiederholen.
/// </summary>
internal sealed class UndoHistory
{
    /// <summary>Höchstzahl der Schritte, die sich rückgängig machen lassen (praktisch unbegrenzt; es zählt der Speicher).</summary>
    public const int Limit = 1000;

    /// <summary>
    /// Höchster Speicher aller Schritte (JSON-Texte und verschiedene Bilddaten, je einmal gezählt). Darüber fallen die
    /// ältesten Schritte weg; der jüngste bleibt immer.
    /// </summary>
    public const long MaxBytes = 128L * 1024 * 1024;

    private readonly LinkedList<DocumentSnapshot> _undo = new();
    private readonly Stack<DocumentSnapshot> _redo = new();
    // Beschreibung je Schritt (gleiche Reihenfolge wie _undo bzw. _redo)
    private readonly LinkedList<string> _undoText = new();
    private readonly Stack<string> _redoText = new();
    // Wie oft jede Bild-Zeichenkette (nach Verweis) in den Schritten vorkommt: gezählt wird jede nur einmal
    private readonly Dictionary<string, int> _images = new(ReferenceEqualityComparer.Instance);
    private string? _mergeKey;
    private long _jsonBytes, _imageBytes;

    /// <summary>Es gibt einen Schritt zum Rückgängigmachen.</summary>
    public bool CanUndo => _undo.Count > 0;

    /// <summary>Es gibt einen Schritt zum Wiederholen.</summary>
    public bool CanRedo => _redo.Count > 0;

    /// <summary>Anzahl der Schritte zum Rückgängigmachen.</summary>
    public int UndoCount => _undo.Count;

    /// <summary>Anzahl der Schritte zum Wiederholen.</summary>
    public int RedoCount => _redo.Count;

    /// <summary>Beschreibungen der Schritte zum Rückgängigmachen, der jüngste zuerst.</summary>
    public IReadOnlyList<string> UndoDescriptions => _undoText.Reverse().ToList();

    /// <summary>Beschreibungen der Schritte zum Wiederholen, der nächste zuerst.</summary>
    public IReadOnlyList<string> RedoDescriptions => _redoText.ToList();

    /// <summary>Speicher aller abgelegten Schritte in Byte (Bilddaten je Zeichenkette einmal).</summary>
    public long TotalBytes => _jsonBytes + _imageBytes;

    /// <summary>
    /// Legt den Zustand <paramref name="before"/> vor einer Änderung ab. Mit demselben <paramref name="mergeKey"/> wie
    /// beim letzten Aufruf (und ohne <see cref="EndMerge"/> dazwischen) gehört die Änderung zum selben Schritt; es bleibt
    /// der erste Zustand. Jede neue Änderung verwirft, was sich wiederholen ließe.
    /// </summary>
    public void Record(DocumentSnapshot before, string? mergeKey = null, string? description = null)
    {
        ArgumentNullException.ThrowIfNull(before);
        while (_redo.TryPop(out var dropped)) Forget(dropped);
        _redoText.Clear();
        if (mergeKey is not null && mergeKey == _mergeKey && _undo.Count > 0) return;
        PushUndo(before, description ?? "");
        _mergeKey = mergeKey;
    }

    /// <summary>Schließt den laufenden zusammengefassten Schritt ab; die nächste Änderung beginnt einen neuen.</summary>
    public void EndMerge() => _mergeKey = null;

    /// <summary>
    /// Führt der laufende zusammengefasste Schritt zurück zu seinem Anfang (<paramref name="current"/> gleicht dem
    /// abgelegten Zustand, z. B. Esc in einem Eingabefeld), fällt er weg: kein leerer Schritt. Liefert true, wenn er wegfiel.
    /// </summary>
    public bool DropIfReverted(DocumentSnapshot current)
    {
        ArgumentNullException.ThrowIfNull(current);
        if (_mergeKey is null || _undo.Last is not { } last || !last.Value.SameAs(current)) return false;
        _undo.RemoveLast();
        _undoText.RemoveLast();
        Forget(last.Value);
        _mergeKey = null;
        return true;
    }

    /// <summary>
    /// Ein Schritt zurück: liefert den abgelegten Zustand und merkt <paramref name="current"/> zum Wiederholen; null,
    /// wenn es nichts rückgängig zu machen gibt.
    /// </summary>
    public DocumentSnapshot? Undo(DocumentSnapshot current)
    {
        ArgumentNullException.ThrowIfNull(current);
        _mergeKey = null;
        if (_undo.Last is not { } last) return null;
        _undo.RemoveLast();
        var text = _undoText.Last?.Value ?? "";
        _undoText.RemoveLast();
        Forget(last.Value);
        _redo.Push(current);
        _redoText.Push(text);
        Remember(current);
        return last.Value;
    }

    /// <summary>Ein Schritt vor: liefert den Zustand zum Wiederholen und merkt <paramref name="current"/> zum Rückgängigmachen; null ohne.</summary>
    public DocumentSnapshot? Redo(DocumentSnapshot current)
    {
        ArgumentNullException.ThrowIfNull(current);
        _mergeKey = null;
        if (!_redo.TryPop(out var next)) return null;
        var text = _redoText.TryPop(out var popped) ? popped : "";
        Forget(next);
        PushUndo(current, text);
        return next;
    }

    /// <summary>Alles vergessen (anderes Etikett).</summary>
    public void Clear()
    {
        _undo.Clear();
        _redo.Clear();
        _undoText.Clear();
        _redoText.Clear();
        _images.Clear();
        _jsonBytes = _imageBytes = 0;
        _mergeKey = null;
    }

    private void PushUndo(DocumentSnapshot snapshot, string description)
    {
        _undo.AddLast(snapshot);
        _undoText.AddLast(description);
        Remember(snapshot);
        // Älteste Schritte verwerfen: nach Anzahl und nach Speicher (der jüngste Schritt bleibt immer)
        while (_undo.Count > Limit || (TotalBytes > MaxBytes && _undo.Count > 1))
        {
            var oldest = _undo.First!.Value;
            _undo.RemoveFirst();
            _undoText.RemoveFirst();
            Forget(oldest);
        }
    }

    private void Remember(DocumentSnapshot snapshot)
    {
        _jsonBytes += snapshot.JsonBytes;
        foreach (var image in snapshot.Images)
        {
            if (_images.TryGetValue(image, out var count)) _images[image] = count + 1;
            else
            {
                _images[image] = 1;
                _imageBytes += (long)image.Length * sizeof(char);
            }
        }
    }

    private void Forget(DocumentSnapshot snapshot)
    {
        _jsonBytes -= snapshot.JsonBytes;
        foreach (var image in snapshot.Images)
        {
            if (!_images.TryGetValue(image, out var count)) continue;
            if (count > 1) _images[image] = count - 1;
            else
            {
                _images.Remove(image);
                _imageBytes -= (long)image.Length * sizeof(char);
            }
        }
    }
}
