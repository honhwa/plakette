// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Plakette.Core.Data;
using Plakette.Core.Format;
using Plakette.Core.Model;
using Plakette.Core.Rendering.Images;
using Plakette.Core.Resources;

namespace Plakette.Core.Automation;

/// <summary>Woher ein Dokument im Arbeitsbereich stammt.</summary>
public enum WorkspaceOrigin
{
    /// <summary>Neu angelegt (<c>label_new</c>).</summary>
    New,
    /// <summary>Aus einer Datei <c>.plakette</c> (<c>label_open</c>).</summary>
    File,
    /// <summary>Importiert (ZPL, ZebraDesigner-3-/NiceLabel-Datei; <c>label_import</c>).</summary>
    Import,
    /// <summary>Vorlage der Bibliothek, schreibgeschützt (<c>library_open</c>).</summary>
    Library,
}

/// <summary>Ein Schritt, der rückgängig gemacht wurde.</summary>
/// <param name="Revision">Die Revision, deren Änderung zurückgenommen wurde.</param>
/// <param name="Description">Beschreibung der Änderung.</param>
public sealed record UndoneStep(int Revision, string Description);

/// <summary>
/// Rückgängig-Liste eines Dokuments im Arbeitsbereich: vor jeder Änderung ein JSON-Schnappschuss im Dateiformat (gleiche
/// Bytes wie <see cref="LabelFile.Serialize"/>), höchstens <see cref="MaxSteps"/> Schritte bzw. <see cref="MaxChars"/>
/// Zeichen (die ältesten fallen weg). Unabhängig von der Rückgängig-Liste der Oberfläche.
/// </summary>
public sealed class DocumentHistory
{
    /// <summary>Höchstzahl der Schritte.</summary>
    public const int MaxSteps = 50;

    /// <summary>Höchstzahl der Zeichen aller Schnappschüsse zusammen (Etiketten mit Bildern sind groß).</summary>
    public const long MaxChars = 64L * 1024 * 1024;

    private readonly LinkedList<(string Snapshot, int Revision, string Description)> _steps = new();
    private long _chars;

    /// <summary>Zahl der Schritte, die rückgängig gemacht werden können.</summary>
    public int Count => _steps.Count;

    /// <summary>Merkt den Stand vor der Änderung zur Revision <paramref name="revision"/>.</summary>
    internal void Push(string snapshot, int revision, string description)
    {
        _steps.AddLast((snapshot, revision, description));
        _chars += snapshot.Length;
        while (_steps.Count > MaxSteps || (_chars > MaxChars && _steps.Count > 1))
        {
            _chars -= _steps.First!.Value.Snapshot.Length;
            _steps.RemoveFirst();
        }
    }

    /// <summary>Nimmt den letzten Schritt; null, wenn es keinen gibt.</summary>
    internal (string Snapshot, int Revision, string Description)? Pop()
    {
        if (_steps.Last is not { } last) return null;
        _steps.RemoveLast();
        _chars -= last.Value.Snapshot.Length;
        return last.Value;
    }
}

/// <summary>
/// Ein Dokument im Arbeitsbereich der KI: das Etikett, seine Revision (+1 je Änderung, auch je Rückgängig), die eigene
/// Rückgängig-Liste und ob es ungespeicherte Änderungen hat. Lesende Zugriffe und Änderungen sperren über
/// <see cref="Gate"/> je Dokument.
/// </summary>
public sealed class WorkspaceDocument
{
    private LabelDocument _document;
    private string _savedSnapshot;
    // Weicht der Inhalt vom gespeicherten Stand ab? Bei jeder Änderung berechnet (unter der Sperre des Dokuments), damit der
    // Arbeitsbereich beim Verdrängen unter seiner globalen Sperre nichts serialisieren muss
    private volatile bool _unsaved;

    internal WorkspaceDocument(string id, LabelDocument document, WorkspaceOrigin origin, string? path, bool readOnly, DateTimeOffset now)
    {
        Id = id;
        _document = document;
        Origin = origin;
        Path = path;
        ReadOnly = readOnly;
        LastUsed = now;
        // Neu angelegte Dokumente gelten als ungespeichert erst ab der ersten Änderung (nichts geht verloren)
        _savedSnapshot = LabelFile.Serialize(document);
    }

    /// <summary>Die Kennung (<c>doc_</c> + 26 Zeichen Base32).</summary>
    public string Id { get; }

    /// <summary>Das Etikett (nach jeder Änderung ein neues Objekt; nie an Ort und Stelle ändern).</summary>
    public LabelDocument Document => _document;

    /// <summary>Herkunft.</summary>
    public WorkspaceOrigin Origin { get; }

    /// <summary>Pfad der Datei, aus der es kommt bzw. in die zuletzt gespeichert wurde; null = keine.</summary>
    public string? Path { get; private set; }

    /// <summary>Schreibgeschützt geöffnet (Vorlage der Bibliothek): Änderungen werden abgelehnt.</summary>
    public bool ReadOnly { get; }

    /// <summary>Kennwortschutz gegen Bearbeiten (<see cref="LabelDocument.Protection"/>): die KI liest nur.</summary>
    public bool Protected => _document.Protection is not null;

    /// <summary>Revision: 0 beim Öffnen, +1 je Änderung und je Rückgängig.</summary>
    public int Revision { get; private set; }

    /// <summary>Die Rückgängig-Liste.</summary>
    public DocumentHistory History { get; } = new();

    /// <summary>Zuletzt benutzt (Ablauf nach <see cref="AutomationWorkspace.Expiry"/>).</summary>
    public DateTimeOffset LastUsed { get; internal set; }

    /// <summary>Sperre je Dokument: lesende Werkzeuge und Änderungen laufen nacheinander.</summary>
    public SemaphoreSlim Gate { get; } = new(1, 1);

    /// <summary>
    /// Weicht der Inhalt vom zuletzt geöffneten bzw. gespeicherten Stand ab? Bei jeder Änderung und jedem Rückgängig neu
    /// bestimmt (Rückgängig kann den gespeicherten Stand wiederherstellen); das Lesen kostet nichts.
    /// </summary>
    public bool HasUnsavedChanges => _unsaved;

    /// <summary>Übernimmt eine Änderung: merkt den alten Stand und zählt die Revision hoch.</summary>
    internal int Replace(LabelDocument changed, string description)
    {
        ArgumentNullException.ThrowIfNull(changed);
        History.Push(LabelFile.Serialize(_document), Revision + 1, description);
        LabelImages.SetBaseDirectory(changed, LabelImages.BaseDirectory(_document));
        _document = changed;
        _unsaved = !string.Equals(_savedSnapshot, LabelFile.Serialize(changed), StringComparison.Ordinal);
        return ++Revision;
    }

    /// <summary>
    /// Nimmt bis zu <paramref name="steps"/> Änderungen zurück; die zurückgenommenen Schritte, neueste zuerst. Ohne Prüfung von
    /// Richtlinie und Betriebsart – Werkzeuge rufen <see cref="LabelOperations.Undo"/>.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="steps"/> kleiner als 1.</exception>
    internal IReadOnlyList<UndoneStep> Undo(int steps = 1)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(steps, 1);
        var undone = new List<UndoneStep>();
        string? snapshot = null;
        for (int i = 0; i < steps && History.Pop() is { } step; i++)
        {
            snapshot = step.Snapshot;
            undone.Add(new UndoneStep(step.Revision, step.Description));
        }
        if (snapshot is null) return undone;
        var directory = LabelImages.BaseDirectory(_document);
        var restored = LabelFile.DeserializeExact(snapshot);
        LabelImages.SetBaseDirectory(restored, directory);
        _document = restored;
        _unsaved = !string.Equals(_savedSnapshot, snapshot, StringComparison.Ordinal);
        Revision++;
        return undone;
    }

    /// <summary>Das Dokument wurde unter <paramref name="path"/> gespeichert: gilt danach als unverändert.</summary>
    public void MarkSaved(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        Path = path;
        _savedSnapshot = LabelFile.Serialize(_document);
        _unsaved = false;
    }
}

/// <summary>
/// Arbeitsbereich der KI (Spezifikation 0.3 §6.2): höchstens <see cref="AutomationLimits.MaxDocuments"/> offene Dokumente mit
/// undurchsichtiger Kennung <c>doc_</c> + 16 Zufallsbytes in Base32 (Kleinbuchstaben), nur im Speicher des Prozesses. Nach
/// <see cref="Expiry"/> ohne Nutzung verfällt ein Dokument. Beim Öffnen eines weiteren verdrängt der Arbeitsbereich das am
/// längsten unbenutzte Dokument ohne ungespeicherte Änderungen; haben alle Änderungen, kommt
/// <see cref="AutomationCodes.DocumentLimit"/>. Sicher bei gleichzeitigen Aufrufen.
/// </summary>
public sealed class AutomationWorkspace
{
    /// <summary>Vorsilbe der Kennungen.</summary>
    public const string IdPrefix = "doc_";

    /// <summary>Ablauf ohne Nutzung.</summary>
    public static readonly TimeSpan Expiry = TimeSpan.FromHours(2);

    private const string Base32Alphabet = "abcdefghijklmnopqrstuvwxyz234567";

    private readonly Dictionary<string, WorkspaceDocument> _documents = new(StringComparer.Ordinal);
    private readonly Lock _gate = new();
    private readonly IClock _clock;
    private readonly Func<int, byte[]> _random;

    /// <summary>Mit Uhr und Zufall (Tests schleusen beides ein); null = Systemuhr bzw. kryptographischer Zufall.</summary>
    public AutomationWorkspace(IClock? clock = null, Func<int, byte[]>? random = null)
    {
        _clock = clock ?? SystemClock.Instance;
        _random = random ?? RandomNumberGenerator.GetBytes;
    }

    /// <summary>Die offenen Dokumente (abgelaufene entfernt), zuletzt benutzte zuerst.</summary>
    public IReadOnlyList<WorkspaceDocument> Documents
    {
        get
        {
            lock (_gate)
            {
                RemoveExpired();
                return _documents.Values.OrderByDescending(d => d.LastUsed).ToList();
            }
        }
    }

    /// <summary>Sieht <paramref name="text"/> wie eine Kennung des Arbeitsbereichs aus?</summary>
    public static bool IsDocumentId(string? text) =>
        text is { Length: 30 } && text.StartsWith(IdPrefix, StringComparison.Ordinal) && text.AsSpan(4).IndexOfAnyExcept(Base32Alphabet) < 0;

    /// <summary>Nimmt ein Dokument auf und gibt es mit neuer Kennung zurück.</summary>
    /// <exception cref="AutomationException"><see cref="AutomationCodes.DocumentLimit"/>, wenn alle Plätze Dokumente mit Änderungen belegen.</exception>
    public WorkspaceDocument Open(LabelDocument document, WorkspaceOrigin origin, string? path = null, bool readOnly = false)
    {
        ArgumentNullException.ThrowIfNull(document);
        lock (_gate)
        {
            RemoveExpired();
            if (_documents.Count >= AutomationLimits.MaxDocuments)
            {
                var victim = _documents.Values.OrderBy(d => d.LastUsed).FirstOrDefault(d => !d.HasUnsavedChanges)
                    ?? throw new AutomationException(AutomationCodes.DocumentLimit,
                        string.Format(CultureInfo.CurrentCulture, AutomationStrings.Automation_Document_Limit, AutomationLimits.MaxDocuments));
                _documents.Remove(victim.Id);
            }
            string id;
            do id = NewId();
            while (_documents.ContainsKey(id));
            var entry = new WorkspaceDocument(id, document, origin, path, readOnly, _clock.Now);
            _documents[id] = entry;
            return entry;
        }
    }

    /// <summary>Das Dokument zur Kennung (gilt danach als benutzt).</summary>
    /// <exception cref="AutomationException"><see cref="AutomationCodes.DocumentUnknown"/> mit dem Hinweis „neu öffnen“.</exception>
    public WorkspaceDocument Get(string id)
    {
        if (TryGet(id, out var document)) return document;
        throw new AutomationException(AutomationCodes.DocumentUnknown,
            string.Format(CultureInfo.CurrentCulture, AutomationStrings.Automation_Document_Unknown, Shorten(id)));
    }

    /// <summary>Wie <see cref="Get"/>, ohne Ausnahme.</summary>
    public bool TryGet(string? id, out WorkspaceDocument document)
    {
        lock (_gate)
        {
            RemoveExpired();
            if (id is not null && _documents.TryGetValue(id.Trim(), out var found))
            {
                found.LastUsed = _clock.Now;
                document = found;
                return true;
            }
        }
        document = null!;
        return false;
    }

    /// <summary>Schließt ein Dokument (ungespeicherte Änderungen gehen verloren); false, wenn es die Kennung nicht gibt.</summary>
    public bool Close(string? id)
    {
        if (id is null) return false;
        lock (_gate)
        {
            return _documents.Remove(id.Trim());
        }
    }

    private void RemoveExpired()
    {
        var now = _clock.Now;
        foreach (var expired in _documents.Values.Where(d => now - d.LastUsed >= Expiry).ToList())
            _documents.Remove(expired.Id);
    }

    private string NewId()
    {
        var bytes = _random(16);
        ArgumentOutOfRangeException.ThrowIfNotEqual(bytes.Length, 16);
        // RFC 4648 Base32 ohne Auffüllung: 128 Bit → 26 Zeichen
        var text = new StringBuilder(IdPrefix, 30);
        int buffer = 0, bits = 0;
        foreach (var b in bytes)
        {
            buffer = (buffer << 8) | b;
            bits += 8;
            while (bits >= 5)
            {
                text.Append(Base32Alphabet[(buffer >> (bits - 5)) & 31]);
                bits -= 5;
            }
        }
        if (bits > 0) text.Append(Base32Alphabet[(buffer << (5 - bits)) & 31]);
        return text.ToString();
    }

    // Kennungen sind kurz; ein langer Text der KI wird für die Meldung gekürzt
    private static string Shorten(string? id)
    {
        var text = (id ?? "").Trim();
        return text.Length <= 40 ? text : text[..40] + "…";
    }
}
