// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Text;
using Plakette.Core.Data;
using Plakette.Core.Format;
using Plakette.Core.Model;
using Plakette.Core.Rendering;
using Plakette.Core.Resources;
using Plakette.Core.Settings;

namespace Plakette.UI.Designer;

/// <summary>Art eines neuen Objekts (Befehl „Einfügen“, Werkzeugkasten).</summary>
internal enum ItemKind
{
    Text, Barcode, Line, Rectangle, Ellipse, Image,
    // Objektarten ab Formatversion 2 (Werkzeugkasten, B3); dargestellt werden sie mit ihrem Baustein (B4–B7)
    TextBox, RichText, ArcText, Inverse, Polygon, Symbol, TracingImage, Table, Rfid, Nfc,
    // Einfügen von B4 (Menü): Pfeil, formatierter Text aus der Zwischenablage
    Arrow, RichTextFromClipboard,
}

/// <summary>Art einer neuen Variablen.</summary>
internal enum VariableKind { Prompt, Counter, DateTime }

/// <summary>Wo ein Objekt liegt: die Liste, die es enthält (Seite oder Gruppe), und die Gruppe (null = direkt auf der Seite).</summary>
/// <param name="Item">Das Objekt.</param>
/// <param name="Container">Die Liste mit dem Objekt (<see cref="LabelPage.Items"/> bzw. <see cref="GroupItem.Items"/>).</param>
/// <param name="Parent">Die Gruppe; null = direkt auf der Seite.</param>
internal sealed record ItemPlace(LabelItem Item, List<LabelItem> Container, GroupItem? Parent)
{
    /// <summary>Vermutete Stelle in der Liste (aus dem Verzeichnis der Sitzung); wird vor Gebrauch geprüft.</summary>
    internal int IndexHint { get; init; } = -1;

    /// <summary>Stelle in der Liste.</summary>
    public int Index => IndexHint >= 0 && IndexHint < Container.Count && ReferenceEquals(Container[IndexHint], Item) ? IndexHint : Container.IndexOf(Item);
}

/// <summary>
/// Der Arbeitsstand des Designers ohne Oberfläche: Auswahl, Änderungen am offenen Etikett mit Rückgängig/Wiederholen
/// (Schnappschuss vor jeder Änderung, Spezifikation §9.3), Befehle (Einfügen, Ausrichten, Reihenfolge, Drehen, Löschen,
/// Duplizieren, Variablen) und die Analyse (Lage und Fehler der Objekte). Bearbeitet wird eine Seite
/// (<see cref="CurrentPage"/>) eines Etiketts (<see cref="CurrentLabel"/>) der Datei; Objekte können in Gruppen liegen.
/// Jede Änderung meldet <see cref="AppState.MarkEdited"/>. Ebenen und Anordnung (B2) stehen in
/// <c>Arrange/DesignerSession.Arrange.cs</c>, Arbeitsfläche (B3) in <c>Canvas/DesignerSession.Canvas.cs</c>.
/// </summary>
internal sealed partial class DesignerSession
{
    private readonly AppState _state;
    private readonly IClock _clock;
    // Zeitpunkt der letzten Pfeiltaste (Zeitgeber von Time): nach einer Pause beginnt ein neuer Schritt
    private long? _lastNudge;
    private readonly IdSelection _selection = new();
    // UX-002: Verzeichnis Kennung → Ort (für Find in konstanter Zeit); wird bei jedem Treffer geprüft und bei Bedarf neu gebaut
    private Dictionary<string, ItemPlace>? _places;
    private List<LabelItem>? _placesRoot;
    private LabelDocument _document;
    private DesignerAnalysis? _analysis;
    private DocumentSnapshot? _gestureBefore;
    private string? _gestureDescription;
    // Stand nach der letzten eigenen Änderung: Meldet der Zustand danach nur „gespeichert“, bleibt alles stehen
    private DocumentSnapshot? _known;
    private bool _gestureChanged;
    private bool _busy;
    // Hört auf den Zustand erst nach Attach (die Seite hängt im Baum): eine nie gezeigte Seite hält nichts fest
    private bool _attached;
    private int _variableIndex = -1;
    // Bearbeitete Seite: Etikett (Stelle in der Datei) und Kennung der Seite; null = Hauptseite
    private int _labelIndex;
    private string? _pageId;

    /// <summary>
    /// Arbeitsstand für das offene Etikett von <paramref name="state"/>; <paramref name="clock"/> für Datum/Uhrzeit der
    /// Vorschau, <paramref name="time"/> für die Pause zwischen Pfeiltasten (Tests: eigene Zeit). Auf
    /// <see cref="AppState.DocumentChanged"/> hört er erst nach <see cref="Attach"/>.
    /// </summary>
    public DesignerSession(AppState state, IClock? clock = null, TimeProvider? time = null)
    {
        _state = state;
        _clock = clock ?? SystemClock.Instance;
        Time = time ?? TimeProvider.System;
        _document = state.Document;
        _tab = state.ActiveTab;
        // B18: Ansicht (Fangen, Marker, Rahmenauswahl, Werkzeugkasten, Rasterversatz) aus den Einstellungen
        Options.DesignerViewSettings.Attach(state);
    }

    /// <summary>
    /// Hört (wieder) auf <see cref="AppState.DocumentChanged"/> (die Seite hängt im Baum) und holt nach, was sie
    /// verpasst hat: Ist inzwischen ein anderes Etikett offen, gilt das wie Neu/Öffnen (Rückgängig leer, neu aufbauen).
    /// </summary>
    public void Attach()
    {
        if (_attached) return;
        _attached = true;
        _state.DocumentChanged += OnDocumentChanged;
        if (!ReferenceEquals(_document, _state.Document) || !ReferenceEquals(_tab, _state.ActiveTab)) OnDocumentChanged();
    }

    /// <summary>Hört nicht mehr auf <see cref="AppState.DocumentChanged"/> (die Seite ist aus dem Baum gelöst).</summary>
    public void Detach()
    {
        if (!_attached) return;
        _attached = false;
        _state.DocumentChanged -= OnDocumentChanged;
        History.EndMerge();
    }

    /// <summary>Die Zeit für die Pause zwischen Pfeiltasten (Tests: eigene Zeit, auch nachträglich).</summary>
    internal TimeProvider Time { get; set; }

    /// <summary>Die offene Datei.</summary>
    public LabelDocument Document => _state.Document;

    /// <summary>Rückgängig/Wiederholen (je Reiter eigene Liste).</summary>
    public UndoHistory History { get; private set; } = new();

    // ================= Bearbeitete Seite =================

    /// <summary>Stelle des bearbeiteten Etiketts in <see cref="LabelDocument.Labels"/>.</summary>
    public int LabelIndex => Math.Clamp(_labelIndex, 0, Math.Max(0, (Document.Labels?.Count ?? 1) - 1));

    /// <summary>Das bearbeitete Etikett der Datei (meist das erste).</summary>
    public LabelDefinition CurrentLabel
    {
        get
        {
            var labels = Document.Labels;
            if (labels is { Count: > 0 } && labels[LabelIndex] is { } label) return label;
            return Document.PrimaryLabel;
        }
    }

    /// <summary>Die bearbeitete Seite (Vorder-/Rückseite, Kopf, Rumpf, Fuß); ohne Wahl die Hauptseite.</summary>
    public LabelPage CurrentPage
    {
        get
        {
            var label = CurrentLabel;
            if (_pageId is { } id && (label.Pages ?? []).FirstOrDefault(p => p is not null && string.Equals(p.Id, id, StringComparison.Ordinal)) is { } page)
                return page;
            return label.MainPage;
        }
    }

    /// <summary>Wird die Hauptseite des ersten Etiketts bearbeitet (die Seite, die Plakette druckt)?</summary>
    public bool IsMainPage => ReferenceEquals(CurrentLabel, Document.PrimaryLabel) && ReferenceEquals(CurrentPage, Document.PrimaryLabel.MainPage);

    /// <summary>Die Objekte der bearbeiteten Seite (oberste Ebene) in Zeichenreihenfolge.</summary>
    public List<LabelItem> Items => CurrentPage.Items;

    /// <summary>Die Variablen des bearbeiteten Etiketts.</summary>
    public List<Variable> Variables => CurrentLabel.Variables;

    /// <summary>Einrichtung (Größe, dpi) des bearbeiteten Etiketts.</summary>
    public LabelSetup Setup => CurrentLabel.Setup;

    /// <summary>Breite und Höhe der bearbeiteten Seite in mm (Kopf und Fuß eines Belegs haben eine eigene Höhe).</summary>
    public (double Width, double Height) PageSizeMm => (Setup.WidthMm, CurrentPage.HeightMm ?? Setup.HeightMm);

    /// <summary>
    /// Die Datei so, wie Vorschau und Daten-Engine sie für die bearbeitete Seite brauchen: die Datei selbst, wenn die
    /// Hauptseite des ersten Etiketts bearbeitet wird, sonst eine Sicht, deren erstes Etikett die bearbeitete Seite zeigt
    /// (dieselben Objekte, Variablen und Datenquellen; nur zum Lesen).
    /// </summary>
    public LabelDocument View
    {
        get
        {
            if (IsMainPage) return Document;
            var label = CurrentLabel;
            var page = CurrentPage;
            var setup = label.Setup;
            if (page.HeightMm is { } height && height != setup.HeightMm)
            {
                setup = LabelFile.Deserialize(LabelFile.Serialize(new LabelDocument { Setup = setup })).Setup;
                setup.HeightMm = height;
            }
            return new LabelDocument
            {
                Labels =
                [
                    new LabelDefinition
                    {
                        Id = label.Id, Setup = setup, Variables = label.Variables, Functions = label.Functions,
                        Databases = label.Databases, DatabaseLinks = label.DatabaseLinks, Pages = [page],
                    },
                ],
                Assets = Document.Assets, Forms = Document.Forms, SolutionVariables = Document.SolutionVariables,
            };
        }
    }

    /// <summary>Eine andere Seite bzw. ein anderes Etikett der Datei wurde zum Bearbeiten gewählt.</summary>
    public event Action? PageChanged;

    /// <summary>Wählt das Etikett (Stelle in der Datei) und darin die Seite (null = Hauptseite) zum Bearbeiten.</summary>
    public void SelectPage(int labelIndex, LabelPage? page)
    {
        int count = Math.Max(1, Document.Labels?.Count ?? 1);
        labelIndex = Math.Clamp(labelIndex, 0, count - 1);
        string? id = page is null || ReferenceEquals(page, Document.Labels![labelIndex].MainPage) ? null : page.Id;
        if (labelIndex == _labelIndex && id == _pageId) return;
        if (_gestureBefore is not null) EndGesture();
        History.EndMerge();
        _labelIndex = labelIndex;
        _pageId = id;
        _selection.Clear();
        _variableIndex = -1;
        _functionIndex = -1;
        _layerId = null;
        _enteredGroupId = null;
        _analysis = null;
        PageChanged?.Invoke();
        Replaced?.Invoke();
        SelectionChanged?.Invoke();
    }

    // ================= Objekte im Baum =================

    /// <summary>Alle Objekte der bearbeiteten Seite samt Kindern von Gruppen (Tiefensuche, Gruppe vor ihren Kindern).</summary>
    public IEnumerable<LabelItem> AllItems => Walk(Items);

    private static IEnumerable<LabelItem> Walk(List<LabelItem>? items)
    {
        foreach (var item in items ?? [])
        {
            if (item is null) continue;
            yield return item;
            if (item is GroupItem group)
                foreach (var child in Walk(group.Items)) yield return child;
        }
    }

    /// <summary>Wo das Objekt mit der Kennung liegt (auch in Gruppen); null, wenn es auf der Seite fehlt.</summary>
    /// <remarks>
    /// UX-002: über ein Verzeichnis aller Orte. Ein Treffer gilt nur, wenn das Objekt noch an seiner Stelle in seiner Liste
    /// liegt und seine Gruppen ebenso; sonst (Objekt verschoben, gelöscht, neu) wird das Verzeichnis neu gebaut.
    /// </remarks>
    public ItemPlace? Find(string? id)
    {
        if (string.IsNullOrEmpty(id)) return null;
        var root = Items;
        if (_places is not null && ReferenceEquals(_placesRoot, root) && _places.TryGetValue(id, out var hit) && IsCurrent(hit, root, 0)) return hit;
        BuildPlaces(root);
        return _places!.GetValueOrDefault(id);
    }

    /// <summary>Liegt der gemerkte Ort noch so im Dokument (Stelle in der Liste, Gruppe auf ihrem Ort)?</summary>
    private bool IsCurrent(ItemPlace place, List<LabelItem> root, int depth)
    {
        int index = place.IndexHint;
        if (index < 0 || index >= place.Container.Count || !ReferenceEquals(place.Container[index], place.Item)) return false;
        if (place.Parent is not { } parent) return ReferenceEquals(place.Container, root);
        if (!ReferenceEquals(parent.Items, place.Container) || depth > 64) return false;
        return _places!.TryGetValue(parent.Id ?? "", out var up) && ReferenceEquals(up.Item, parent) && IsCurrent(up, root, depth + 1);
    }

    private void BuildPlaces(List<LabelItem> root)
    {
        var places = new Dictionary<string, ItemPlace>(StringComparer.Ordinal);
        void Walk(List<LabelItem> container, GroupItem? parent)
        {
            for (int i = 0; i < container.Count; i++)
            {
                var item = container[i];
                if (item is null) continue;
                if (!string.IsNullOrEmpty(item.Id)) places.TryAdd(item.Id, new ItemPlace(item, container, parent) { IndexHint = i });
                if (item is GroupItem group) Walk(group.Items ??= [], group);
            }
        }
        Walk(root, null);
        _places = places;
        _placesRoot = root;
    }

    /// <summary>Wo das Objekt liegt; null, wenn es nicht (mehr) auf der Seite ist.</summary>
    public ItemPlace? Find(LabelItem item) => Find(item.Id) is { } place && ReferenceEquals(place.Item, item) ? place : null;

    /// <summary>Das Objekt auf der obersten Ebene der Seite, in dem <paramref name="item"/> liegt (sich selbst, wenn es oben liegt).</summary>
    public LabelItem TopLevelOf(LabelItem item)
    {
        var current = item;
        while (Find(current) is { Parent: { } parent }) current = parent;
        return current;
    }

    /// <summary>Die Gruppen von außen nach innen, in denen das Objekt liegt.</summary>
    public IReadOnlyList<GroupItem> AncestorsOf(LabelItem item)
    {
        var result = new List<GroupItem>();
        var current = item;
        while (Find(current) is { Parent: { } parent })
        {
            result.Insert(0, parent);
            current = parent;
        }
        return result;
    }

    // ================= Auswahl (Teil 1) =================

    /// <summary>Kennungen der gewählten Objekte (in der Reihenfolge der Auswahl).</summary>
    public IReadOnlyList<string> Selection => _selection;

    /// <summary>Die gewählten Objekte in Zeichenreihenfolge (auch in Gruppen).</summary>
    public IReadOnlyList<LabelItem> SelectedItems => AllItems.Where(i => _selection.Contains(i.Id)).ToList();

    /// <summary>Die gewählten Objekte in der Reihenfolge, in der sie gewählt wurden (das erste ist der Bezug beim Ausrichten).</summary>
    public IReadOnlyList<LabelItem> SelectedInOrder => _selection.Select(id => Find(id)?.Item).OfType<LabelItem>().ToList();

    /// <summary>Das eine gewählte Objekt, sonst null.</summary>
    public LabelItem? SingleItem => _selection.Count == 1 ? Find(_selection[0])?.Item : null;

    /// <summary>Die gewählte Variable (dann ist kein Objekt gewählt), sonst null.</summary>
    public Variable? SelectedVariable =>
        _variableIndex >= 0 && _variableIndex < Variables.Count ? Variables[_variableIndex] : null;

    /// <summary>Rastergröße in mm (Einstellung).</summary>
    public double GridMm => _state.Settings.GridMm;

    /// <summary>Senkrechte Rastergröße in mm (Einstellung, ohne eigene wie <see cref="GridMm"/>).</summary>
    public double GridYMm => _state.Settings.GridYMm ?? _state.Settings.GridMm;

    /// <summary>Versatz des Rasters waagerecht in mm (Ansicht, aus den Einstellungen B18, <see cref="Options.DesignerViewSettings"/>).</summary>
    public double GridOffsetXMm => _state.View.GridOffsetXMm;

    /// <summary>Versatz des Rasters senkrecht in mm (Ansicht, aus den Einstellungen B18).</summary>
    public double GridOffsetYMm => _state.View.GridOffsetYMm;

    /// <summary>
    /// Fang am Raster: im Fangmodus „Am Raster“ immer, im Modus „An Objekten“ nach der Einstellung (wo kein Objekt fängt),
    /// im Modus „Nicht ausrichten“ nie.
    /// </summary>
    public bool SnapToGrid => _state.View.Snap switch
    {
        SnapMode.Grid => true,
        SnapMode.Objects => _state.Settings.SnapToGrid,
        _ => false,
    };

    /// <summary>Anzeigeeinheit: die des Etiketts (<see cref="LabelSetup.DisplayUnit"/>), sonst die der Einstellungen.</summary>
    public MeasureUnit Unit
    {
        get
        {
            // B11: Anzeigeeinheit des Etiketts vor der Einstellung; Druckerpunkte mit der Auflösung des Etiketts
            DesignerUnits.Dpi = Setup.Dpi > 0 ? Setup.Dpi : 203;
            return Core.Catalog.DisplayUnits.ToSetting(Core.Catalog.DisplayUnits.Effective(Setup, _state.Settings.Unit));
        }
    }

    /// <summary>Der gemeinsame Zustand (Meldungen, Einstellungen).</summary>
    public AppState State => _state;

    /// <summary>Lage und Fehler aller Objekte der bearbeiteten Seite (einmal je Änderung berechnet).</summary>
    public DesignerAnalysis Analysis => _analysis ??= DesignerAnalysis.Create(View, CurrentPage, _clock,
        DataJob.PreviewContext(View, new DataJobOptions { LabelFilePath = _state.DocumentPath, GlobalVariablesPath = _state.Settings.GlobalVariablesPath })
            with { Databases = _state.Databases.DesignerJob(View, _clock) });

    /// <summary>Die Uhr für Datum/Uhrzeit in der Vorschau.</summary>
    public IClock Clock => _clock;

    /// <summary>B9: Datenbanken neu geladen bzw. anderer Vorschau-Datensatz – Werte neu berechnen und Fläche neu zeichnen (kein Schritt).</summary>
    public void RefreshData()
    {
        _analysis = null;
        DataRefreshed?.Invoke();
    }

    /// <summary>B9: Die Werte der Datenbanken haben sich geändert (<see cref="RefreshData"/>).</summary>
    public event Action? DataRefreshed;

    /// <summary>Das Etikett wurde geändert (vom Designer selbst oder während eines Ziehvorgangs).</summary>
    public event Action? Edited;

    /// <summary>Das Etikett wurde ersetzt (Neu, Öffnen, Rückgängig, Wiederholen, andere Seite): alles neu aufbauen.</summary>
    public event Action? Replaced;

    /// <summary>Ein anderes Etikett ist offen (Neu, Öffnen, anderer Reiter) – kommt vor <see cref="Replaced"/>.</summary>
    public event Action? Switched;

    /// <summary>Die Auswahl hat sich geändert.</summary>
    public event Action? SelectionChanged;

    /// <summary>Rückgängig oder Wiederholen ist (nicht mehr) möglich.</summary>
    public event Action? HistoryChanged;

    // ================= Etikett von außen =================

    private void OnDocumentChanged()
    {
        if (_busy) return;
        // Gespeichert, ersetzt oder anderes Etikett: der zusammengefasste Schritt (Pfeiltasten, Eingabe) endet hier
        History.EndMerge();
        bool otherTab = !ReferenceEquals(_tab, _state.ActiveTab);
        if (otherTab || !ReferenceEquals(_document, _state.Document))
        {
            if (otherTab) SwitchTabState();
            else
            {
                // Anderes Etikett im selben Reiter (Neu, Öffnen): Rückgängig gilt nicht über Dokumentgrenzen hinaus
                History.Clear();
                ResetView();
                // Hilfslinien der geöffneten Datei (in den Einstellungen gemerkt)
                Guides = StoredGuides();
            }
            _document = _state.Document;
            _gestureBefore = null;
            HistoryChanged?.Invoke();
            _analysis = null;
            _known = null;
            Switched?.Invoke();
        }
        else if (_known is { } known && _gestureBefore is null && DocumentSnapshot.Capture(_document).SameAs(known))
        {
            // Nur gespeichert (oder „ungespeichert“ gesetzt): Inhalt unverändert, Eingabefelder behalten den Fokus
            return;
        }
        _known = null;
        _analysis = null;
        Replaced?.Invoke();
        SelectionChanged?.Invoke();
    }

    /// <summary>Auswahl, Seite und Ansicht zurück auf den Anfang (anderes Etikett).</summary>
    private void ResetView()
    {
        _selection.Clear();
        _variableIndex = -1;
        _labelIndex = 0;
        _pageId = null;
        _layerId = null;
        _enteredGroupId = null;
        _activeLayerId = null;
        Guides.Clear();
    }

    // ================= Änderungen =================

    /// <summary>
    /// Ändert das Etikett als ein Schritt: Schnappschuss vorher, Änderung, „ungespeichert“. Ändert sich nichts, entsteht
    /// kein Schritt (false). Gleicher <paramref name="mergeKey"/> wie die letzte Änderung → derselbe Schritt; führt er
    /// zurück zum Zustand vor dem Schritt, fällt der Schritt weg. <paramref name="description"/> erscheint in der Liste am
    /// Knopf Rückgängig (ohne: „Eigenschaft ändern“). Innerhalb von <see cref="BeginTransaction"/> wird kein eigener Schritt
    /// angelegt.
    /// </summary>
    public bool Edit(Action<LabelDocument> change, string? mergeKey = null, string? description = null)
    {
        ArgumentNullException.ThrowIfNull(change);
        if (_transactionDepth > 0)
        {
            change(Document);
            SyncRelativePositions();
            ItemNames.Register(Items);
            _transactionChanged = true;
            _known = null;
            Changed();
            return true;
        }
        if (_gestureBefore is not null) EndGesture();
        var document = Document;
        var before = DocumentSnapshot.Capture(document);
        change(document);
        SyncRelativePositions();
        // UX-003: Objekte ohne Namen (Einfügen aus Daten, Zwischenablage …) bekommen gleich ihren lesbaren Namen – nur im
        // Speicher, damit Fingerabdruck und Änderungsprotokoll nicht jedes unbenannte Objekt als geändert führen
        ItemNames.Register(Items);
        var after = DocumentSnapshot.Capture(document);
        if (after.SameAs(before)) return false;
        History.Record(before, mergeKey, description ?? CanvasStrings.Canvas_History_Change);
        // Zurück zum Anfang des zusammengefassten Schritts (Esc, getippt und wieder gelöscht): kein leerer Schritt
        if (mergeKey is not null) History.DropIfReverted(after);
        _known = after;
        Changed();
        HistoryChanged?.Invoke();
        return true;
    }

    /// <summary>Schließt einen zusammengefassten Schritt ab (z. B. das Eingabefeld verliert den Fokus).</summary>
    public void EndMerge() => History.EndMerge();

    /// <summary>Beginnt einen Ziehvorgang: alle Änderungen bis <see cref="EndGesture"/> sind ein Schritt.</summary>
    public void BeginGesture(string? description = null)
    {
        History.EndMerge();
        _gestureBefore = DocumentSnapshot.Capture(Document);
        _gestureDescription = description;
        _gestureChanged = false;
    }

    /// <summary>Beschreibung des laufenden Ziehvorgangs nachträglich setzen (z. B. erst beim Ziehen klar: Verschieben).</summary>
    public void DescribeGesture(string description) => _gestureDescription = description;

    /// <summary>Während des Ziehens wurde das Etikett direkt geändert: neu zeichnen, ohne Schritt.</summary>
    public void GestureChanged()
    {
        _gestureChanged = true;
        _known = null;
        Changed();
    }

    /// <summary>Beendet den Ziehvorgang; hat er etwas geändert, wird er ein Schritt.</summary>
    public void EndGesture()
    {
        var before = _gestureBefore;
        _gestureBefore = null;
        if (before is null || !_gestureChanged) return;
        _gestureChanged = false;
        SyncRelativePositions();
        var after = DocumentSnapshot.Capture(Document);
        if (after.SameAs(before)) return;
        _known = after;
        History.Record(before, null, _gestureDescription ?? CanvasStrings.Canvas_History_Change);
        History.EndMerge();
        HistoryChanged?.Invoke();
    }

    /// <summary>Ein Ziehvorgang läuft.</summary>
    public bool InGesture => _gestureBefore is not null;

    private void Changed()
    {
        _analysis = null;
        _busy = true;
        try { _state.MarkEdited(); }
        finally { _busy = false; }
        Edited?.Invoke();
    }

    /// <summary>Einen Schritt zurück; false, wenn es keinen gibt.</summary>
    public bool Undo() => Undo(1);

    /// <summary>Einen Schritt vor; false, wenn es keinen gibt.</summary>
    public bool Redo() => Redo(1);

    /// <summary>
    /// <paramref name="steps"/> Schritte zurück (Liste am Knopf Rückgängig: der n-te Eintrag macht n Schritte rückgängig);
    /// false, wenn es keinen gab.
    /// </summary>
    public bool Undo(int steps)
    {
        if (_gestureBefore is not null) EndGesture();
        DocumentSnapshot? target = null;
        var current = DocumentSnapshot.Capture(Document);
        for (int i = 0; i < Math.Max(1, steps); i++)
        {
            if (History.Undo(current) is not { } snapshot) break;
            target = current = snapshot;
        }
        return target is not null && Apply(target);
    }

    /// <summary><paramref name="steps"/> Schritte vor; false, wenn es keinen gab.</summary>
    public bool Redo(int steps)
    {
        if (_gestureBefore is not null) EndGesture();
        DocumentSnapshot? target = null;
        var current = DocumentSnapshot.Capture(Document);
        for (int i = 0; i < Math.Max(1, steps); i++)
        {
            if (History.Redo(current) is not { } snapshot) break;
            target = current = snapshot;
        }
        return target is not null && Apply(target);
    }

    private bool Apply(DocumentSnapshot snapshot)
    {
        LabelDocument document;
        try { document = snapshot.Restore(); }
        catch (LabelFileException ex)
        {
            _state.Report(NoticeKind.Error, ex.Message);
            return false;
        }
        _busy = true;
        try
        {
            _state.ReplaceDocument(document);
            _document = document;
        }
        finally { _busy = false; }
        _known = snapshot;
        _analysis = null;
        var all = AllItems.Select(i => i.Id).ToHashSet(StringComparer.Ordinal);
        _selection.RemoveAll(id => !all.Contains(id));
        if (_variableIndex >= Variables.Count) _variableIndex = -1;
        if (_functionIndex >= Functions.Count) _functionIndex = -1;
        if (_layerId is not null && FindLayer(_layerId) is null) _layerId = null;
        HistoryChanged?.Invoke();
        Replaced?.Invoke();
        SelectionChanged?.Invoke();
        return true;
    }

    // ================= Auswahl (Teil 2) =================

    /// <summary>
    /// Wählt genau diese Objekte (unbekannte Kennungen und Objekte auf gesperrten Ebenen fallen weg); die Variablen- und
    /// Ebenenauswahl endet.
    /// </summary>
    public void Select(IEnumerable<string> ids)
    {
        var next = ids.Distinct(StringComparer.Ordinal).Where(id => Find(id) is { } place && !IsOnLockedLayer(place.Item)).ToList();
        if (next.SequenceEqual(_selection) && _variableIndex < 0 && _functionIndex < 0 && _layerId is null) return;
        _selection.Clear();
        _selection.AddRange(next);
        _variableIndex = -1;
        _functionIndex = -1;
        _layerId = null;
        History.EndMerge();
        SelectionChanged?.Invoke();
    }

    /// <summary>Nimmt ein Objekt in die Auswahl auf oder heraus (Umschalt/Strg-Klick).</summary>
    public void Toggle(string id)
    {
        var next = _selection.ToList();
        if (!next.Remove(id)) next.Add(id);
        Select(next);
    }

    /// <summary>Wählt alle Objekte der obersten Ebene, die auf sichtbaren, ungesperrten Ebenen liegen.</summary>
    public void SelectAll() => Select(Items.Where(i => i is not null && i.Visible && IsLayerShown(i)).Select(i => i.Id));

    /// <summary>Wählt eine Variable zum Bearbeiten (die Objektauswahl endet); null = keine.</summary>
    public void SelectVariable(Variable? variable)
    {
        int index = variable is null ? -1 : Variables.IndexOf(variable);
        if (index == _variableIndex && (index < 0 || _selection.Count == 0)) return;
        _variableIndex = index;
        if (index >= 0)
        {
            _selection.Clear();
            _functionIndex = -1;
            _layerId = null;
        }
        History.EndMerge();
        SelectionChanged?.Invoke();
    }

    /// <summary>Ist das Objekt gewählt?</summary>
    public bool IsSelected(LabelItem item) => _selection.Contains(item.Id);

    // ================= Namen =================

    /// <summary>Bezeichnung der Objektart („Text“, „Barcode“ …).</summary>
    public static string TypeLabel(LabelItem item) => item switch
    {
        TextItem => DesignerStrings.Designer_Type_Text,
        BarcodeItem => DesignerStrings.Designer_Type_Barcode,
        LineItem => DesignerStrings.Designer_Type_Line,
        RectangleItem => DesignerStrings.Designer_Type_Rectangle,
        EllipseItem => DesignerStrings.Designer_Type_Ellipse,
        ImageItem => DesignerStrings.Designer_Type_Image,
        // Objektarten ab Formatversion 2 (Designer-Unterstützung mit B2–B7)
        _ => ItemKinds.DisplayName(item),
    };

    /// <summary>Anzeigename: der Name, sonst Art und laufende Nummer unter den Objekten dieser Art („Text 2“).</summary>
    public string DisplayName(LabelItem item)
    {
        // UX-003: derselbe Name wie in den Meldungen (gemerkt beim Öffnen bzw. bei der Änderung)
        if (ItemNames.NameOf(item) is { } known) return known;
        int number = AllItems.Where(i => i.GetType() == item.GetType()).ToList().IndexOf(item) + 1;
        return string.Format(CultureInfo.CurrentCulture, DesignerStrings.Designer_ItemName, TypeLabel(item), Math.Max(1, number));
    }

    /// <summary>Freier Name „Art n“ für ein neues Objekt.</summary>
    private string NextName(LabelItem item, IEnumerable<string>? taken = null)
    {
        var type = TypeLabel(item);
        var names = new HashSet<string>(AllItems.Select(DisplayName), StringComparer.CurrentCultureIgnoreCase);
        foreach (var name in taken ?? []) names.Add(name);
        for (int n = 1; ; n++)
        {
            var name = string.Format(CultureInfo.CurrentCulture, DesignerStrings.Designer_ItemName, type, n);
            if (!names.Contains(name)) return name;
        }
    }

    /// <summary>Benennt ein Objekt um (leer = Anzeigename aus Art und Nummer).</summary>
    public bool Rename(LabelItem item, string name) => Edit(_ => item.Name = (name ?? "").Trim(), "name:" + item.Id, Describe(CanvasStrings.Canvas_History_Rename, item));

    /// <summary>Beschreibung eines Schritts für ein Objekt („Rechteck 1 verschieben“).</summary>
    public string Describe(string pattern, LabelItem item) => string.Format(CultureInfo.CurrentCulture, pattern, DisplayName(item));

    /// <summary>Beschreibung eines Schritts für die Auswahl: ein Objekt mit Namen, mehrere mit Anzahl.</summary>
    public string DescribeSelection(string single, string multiple)
    {
        var items = SelectedItems;
        return items.Count == 1
            ? string.Format(CultureInfo.CurrentCulture, single, DisplayName(items[0]))
            : string.Format(CultureInfo.CurrentCulture, multiple, items.Count);
    }

    // ================= Einfügen, Löschen, Duplizieren =================

    /// <summary>Neues Objekt mit den Standardwerten der Spezifikation (Bild: ohne Daten).</summary>
    public static LabelItem Create(ItemKind kind) => kind switch
    {
        ItemKind.Text => new TextItem { Content = Template.Escape(DesignerStrings.Designer_Type_Text) },
        ItemKind.Barcode => new BarcodeItem(),
        ItemKind.Line => new LineItem(),
        ItemKind.Rectangle => new RectangleItem(),
        ItemKind.Ellipse => new EllipseItem(),
        ItemKind.Image => new ImageItem(),
        // Objektarten von B4 mit ihren Vorgaben (Objects/ObjectKinds.cs)
        _ => ObjectKinds.Create(kind) ?? new ImageItem(),
    };

    /// <summary>Fügt ein Objekt mit freiem Namen mitten auf der Seite ein (am Raster, auf der aktiven Ebene) und wählt es.</summary>
    public LabelItem Insert(LabelItem item) => Insert(item, null);

    /// <summary>Wie <see cref="Insert(LabelItem)"/>; <paramref name="alsoChange"/> ändert das Etikett im selben Schritt (B7: eingebettete Datei).</summary>
    public LabelItem Insert(LabelItem item, Action<LabelDocument>? alsoChange)
    {
        ArgumentNullException.ThrowIfNull(item);
        var (width, height) = PageSizeMm;
        var size = Measure(item);
        return InsertAt(item, (width - size.Width) / 2, (height - size.Height) / 2, alsoChange: alsoChange);
    }

    /// <summary>
    /// Fügt ein Objekt mit freiem Namen ein: die obere linke Ecke seines Rechtecks bei (<paramref name="left"/>,
    /// <paramref name="top"/>) mm (am Raster, nicht links/oberhalb des Etiketts), auf der aktiven Ebene; wählt es.
    /// </summary>
    public LabelItem InsertAt(LabelItem item, double left, double top, string? description = null, Action<LabelDocument>? alsoChange = null)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (string.IsNullOrWhiteSpace(item.Name)) item.Name = NextName(item);
        var ids = ItemTree.All(CurrentLabel).Select(l => l.Item.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var nested in ItemTree.SelfAndDescendants(item))
        {
            while (string.IsNullOrEmpty(nested.Id) || ids.Contains(nested.Id)) nested.Id = LabelItem.NewId();
            ids.Add(nested.Id);
        }
        var size = Measure(item);
        var (fx, fy) = ItemGeometry.AnchorFraction(item.Anchor);
        item.X = Math.Max(0, Place(left, GridMm, GridOffsetXMm)) + fx * size.Width;
        item.Y = Math.Max(0, Place(top, GridYMm, GridOffsetYMm)) + fy * size.Height;
        item.X = DesignerGeometry.Clean(item.X);
        item.Y = DesignerGeometry.Clean(item.Y);
        item.LayerId = InsertLayerId;
        Edit(d =>
        {
            alsoChange?.Invoke(d);
            Items.Add(item);
        }, description: description ?? string.Format(CultureInfo.CurrentCulture, CanvasStrings.Canvas_History_Add, TypeLabel(item)));
        Select([item.Id]);
        return item;
    }

    /// <summary>Größe eines (noch nicht eingefügten) Objekts in mm nach der Drehung.</summary>
    private RectMm Measure(LabelItem item)
    {
        int dpi = Setup.Dpi;
        try
        {
            var content = LabelRenderer.ResolveContent(item, Analysis.Data, out _);
            // B7: Bilder finden eingebettete Dateien und relative Pfade über das Dokument
            using var images = Plakette.Core.Rendering.Images.ImageContext.Enter(Document);
            var bounds = LabelLayout.Measure(item, content, dpi).Bounds;
            return new RectMm(0, 0, Units.ToMm(bounds.Width, dpi), Units.ToMm(bounds.Height, dpi));
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or InsufficientMemoryException)
        {
            return new RectMm(0, 0, 10, 10);
        }
    }

    /// <summary>Position am Raster, wenn der Fang an ist.</summary>
    private double Place(double mm, double grid, double offset) => SnapToGrid ? DesignerGeometry.Snap(mm, grid, offset) : DesignerGeometry.Clean(mm);

    /// <summary>Löscht die gewählten Objekte (auch aus Gruppen; ohne Ablage in der Zwischenablage).</summary>
    public bool DeleteSelection() => DeleteSelection(null);

    private bool DeleteSelection(string? description)
    {
        if (_selection.Count == 0) return false;
        var items = SelectedItems;
        description ??= DescribeSelection(CanvasStrings.Canvas_History_Delete, CanvasStrings.Canvas_History_DeleteMany);
        bool changed = Edit(_ =>
        {
            foreach (var item in items)
                if (Find(item) is { } place) place.Container.Remove(item);
        }, description: description);
        Select([]);
        return changed;
    }

    /// <summary>Kopiert die gewählten Objekte (versetzt um einen Rasterschritt, mindestens 1 mm) und wählt die Kopien.</summary>
    public bool DuplicateSelection()
    {
        var items = TopmostOfSelection();
        if (items.Count == 0) return false;
        double offset = Math.Max(GridMm, 1);
        var copies = new List<LabelItem>();
        var taken = new List<string>();
        Edit(_ =>
        {
            foreach (var item in items)
            {
                if (Find(item) is not { } place) continue;
                var copy = item.Clone();
                copy.Name = "";
                copy.Name = NextName(copy, taken);
                taken.Add(copy.Name);
                copy.X = DesignerGeometry.Clean(item.X + offset);
                copy.Y = DesignerGeometry.Clean(item.Y + offset);
                if (copy.RelativeX is { } rx) rx.OffsetMm = DesignerGeometry.Clean(rx.OffsetMm + offset);
                if (copy.RelativeY is { } ry) ry.OffsetMm = DesignerGeometry.Clean(ry.OffsetMm + offset);
                copy.Locked = false;
                place.Container.Add(copy);
                copies.Add(copy);
            }
        }, description: DescribeSelection(CanvasStrings.Canvas_History_Duplicate, CanvasStrings.Canvas_History_DuplicateMany));
        Select(copies.Select(c => c.Id));
        return copies.Count > 0;
    }

    /// <summary>Die gewählten Objekte ohne die, deren Gruppe auch gewählt ist (in Zeichenreihenfolge).</summary>
    public IReadOnlyList<LabelItem> TopmostOfSelection()
    {
        var selected = SelectedItems;
        var ids = selected.Select(i => i.Id).ToHashSet(StringComparer.Ordinal);
        return selected.Where(i => !AncestorsOf(i).Any(g => ids.Contains(g.Id))).ToList();
    }

    // ================= Lage =================

    /// <summary>Die gewählten Objekte, die verschoben werden dürfen (nicht gesperrt, auch keine gesperrte Gruppe darüber).</summary>
    public IReadOnlyList<LabelItem> MovableSelection => TopmostOfSelection().Where(i => !IsLocked(i)).ToList();

    /// <summary>Ist das Objekt gesperrt – selbst, durch eine Gruppe darüber oder durch seine Ebene?</summary>
    public bool IsLocked(LabelItem item) => item.Locked || AncestorsOf(item).Any(g => g.Locked) || IsOnLockedLayer(item);

    /// <summary>Umschließendes Rechteck eines Objekts in mm (aus der Anordnung, auf der Seite).</summary>
    public RectMm BoundsOf(LabelItem item) => Analysis.For(item)?.BoundsMm ?? new RectMm(item.X, item.Y, 0, 0);

    /// <summary>
    /// Ursprung der Koordinaten, in denen ein Objekt liegt (mm auf der Seite): für Objekte direkt auf der Seite (0, 0), in
    /// einer Gruppe deren Ursprung (Rahmen mit dem Ankerpunkt bei X, Y), verschachtelt aufaddiert.
    /// </summary>
    public (double X, double Y) ContainerOrigin(LabelItem item)
    {
        double x = 0, y = 0;
        foreach (var group in AncestorsOf(item))
        {
            var (ax, ay) = AnchorPositionMm(group);
            var (fx, fy) = ItemGeometry.AnchorFraction(group.Anchor);
            x += ax - fx * Finite(group.WidthMm, 0);
            y += ay - fy * Finite(group.HeightMm, 0);
        }
        return (x, y);
    }

    /// <summary>Lage des Ankerpunkts im Behälter in mm: bei relativer Position die berechnete, sonst X/Y.</summary>
    public (double X, double Y) AnchorPositionMm(LabelItem item)
    {
        var info = Analysis.For(item);
        double x = item.RelativeX is not null && info is not null ? info.AnchorMm.X : Finite(item.X, 0);
        double y = item.RelativeY is not null && info is not null ? info.AnchorMm.Y : Finite(item.Y, 0);
        return (x, y);
    }

    /// <summary>Breite und Höhe vor der Drehung in mm: die eigenen Maße, sonst aus dem Layout (Barcode, Text).</summary>
    public (double Width, double Height) UnrotatedSizeOf(LabelItem item)
    {
        var info = Analysis.For(item);
        double measuredW = info?.SizeMm.Width ?? 0, measuredH = info?.SizeMm.Height ?? 0;
        if (info is null)
        {
            var m = Measure(item);
            bool q = ItemGeometry.QuarterTurnOf(item.Angle) is Rotation.R90 or Rotation.R270;
            (measuredW, measuredH) = q ? (m.Height, m.Width) : (m.Width, m.Height);
        }
        double width = Finite(ItemSizes.Width(item) ?? measuredW, measuredW);
        double height = item is LineItem line ? Finite(line.ThicknessMm, measuredH) : Finite(ItemSizes.Height(item) ?? measuredH, measuredH);
        return (width, height);
    }

    /// <summary>Breite und Höhe des umschließenden Rechtecks eines Rechtecks <paramref name="width"/> × <paramref name="height"/> nach der Drehung.</summary>
    public static (double Width, double Height) RotatedSize(double width, double height, double angle)
    {
        angle = ItemGeometry.NormalizeAngle(angle);
        if (angle == 0 || angle == 180) return (width, height);
        if (angle == 90 || angle == 270) return (height, width);
        double rad = angle * Math.PI / 180, c = Math.Abs(Math.Cos(rad)), s = Math.Abs(Math.Sin(rad));
        return (width * c + height * s, width * s + height * c);
    }

    /// <summary>
    /// Umschließendes Rechteck eines Objekts in mm auf der Seite aus den Modellwerten: Lage (Ankerpunkt bei X, Y bzw. der
    /// berechneten relativen Lage, im Ursprung seiner Gruppe) und die eingestellten Maße (Rechteck, Ellipse, Bild,
    /// Linienlänge und -stärke, Textbox-Breite …), nur was kein Maß hat (Barcode, Texthöhe), kommt aus dem Layout. Nach
    /// der Drehung. Damit rechnen Ausrichten, Drehen und Griffe, damit die Ergebnisse nicht um die Rundung auf
    /// Druckerpunkte abweichen.
    /// </summary>
    public RectMm ModelBoundsOf(LabelItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (item is GroupItem && Analysis.For(item) is { } group) return group.BoundsMm;
        var (w, h) = UnrotatedSizeOf(item);
        var (width, height) = RotatedSize(w, h, item.Angle);
        var (ax, ay) = AnchorPositionMm(item);
        var (ox, oy) = ContainerOrigin(item);
        var (fx, fy) = ItemGeometry.AnchorFraction(item.Anchor);
        return new RectMm(ox + ax - fx * width, oy + ay - fy * height, width, height);
    }

    private static double Finite(double value, double fallback) => double.IsFinite(value) ? value : fallback;

    /// <summary>
    /// Verschiebt ein Objekt um (<paramref name="dx"/>, <paramref name="dy"/>) mm im Modell: X/Y bzw. bei relativer Position
    /// den Abstand zum Bezug (Teil einer Änderung, ohne eigenen Schritt).
    /// </summary>
    public static void MoveBy(LabelItem item, double dx, double dy)
    {
        if (dx != 0)
        {
            if (item.RelativeX is { } rx) rx.OffsetMm = DesignerGeometry.Clean(rx.OffsetMm + dx);
            item.X = DesignerGeometry.Clean(item.X + dx);
        }
        if (dy != 0)
        {
            if (item.RelativeY is { } ry) ry.OffsetMm = DesignerGeometry.Clean(ry.OffsetMm + dy);
            item.Y = DesignerGeometry.Clean(item.Y + dy);
        }
    }

    /// <summary>Pause zwischen zwei Pfeiltasten, nach der ein neuer Rückgängig-Schritt beginnt.</summary>
    public static readonly TimeSpan NudgePause = TimeSpan.FromSeconds(1);

    /// <summary>
    /// Pfeiltasten: verschiebt die Auswahl um einen Rasterschritt bzw. (<paramref name="fine"/>, Strg) 0,1 mm. Folgende
    /// Tastendrücke ergeben zusammen einen Schritt – bis zu einer Pause von <see cref="NudgePause"/>, einem Mausklick auf
    /// die Fläche, einer anderen Taste (<see cref="EndMerge"/>), dem Speichern oder einer anderen Änderung.
    /// </summary>
    public bool Nudge(int directionX, int directionY, bool fine)
    {
        long now = Time.GetTimestamp();
        if (_lastNudge is { } last && Time.GetElapsedTime(last, now) >= NudgePause) History.EndMerge();
        _lastNudge = now;
        var items = MovableSelection;
        if (items.Count == 0) return false;
        double step = DesignerGeometry.NudgeStep(GridMm, fine), stepY = DesignerGeometry.NudgeStep(GridYMm, fine);
        return Edit(_ =>
        {
            foreach (var item in items) MoveBy(item, directionX * step, directionY * stepY);
        }, "nudge", DescribeSelection(CanvasStrings.Canvas_History_Move, CanvasStrings.Canvas_History_MoveMany));
    }

    /// <summary>
    /// Dreht die gewählten (nicht gesperrten) Objekte um 90° im Uhrzeigersinn um ihre Mitte (auch frei gedrehte: der Winkel
    /// wächst um 90°).
    /// </summary>
    public bool RotateSelection()
    {
        var items = MovableSelection;
        if (items.Count == 0) return false;
        var bounds = items.Select(ModelBoundsOf).ToList();
        return Edit(_ =>
        {
            for (int i = 0; i < items.Count; i++) SetAngleAboutCenter(items[i], ItemGeometry.NormalizeAngle(items[i].Angle + 90), bounds[i]);
        }, description: DescribeSelection(CanvasStrings.Canvas_History_Rotate, CanvasStrings.Canvas_History_RotateMany));
    }

    /// <summary>
    /// Setzt den Winkel so, dass die Mitte des umschließenden Rechtecks <paramref name="before"/> (mm auf der Seite) bleibt
    /// (Teil einer Änderung).
    /// </summary>
    public void SetAngleAboutCenter(LabelItem item, double angle, RectMm before)
    {
        var (w, h) = UnrotatedSizeOf(item);
        item.Angle = ItemGeometry.NormalizeAngle(angle);
        var (width, height) = RotatedSize(w, h, item.Angle);
        var (fx, fy) = ItemGeometry.AnchorFraction(item.Anchor);
        var (ox, oy) = ContainerOrigin(item);
        double x = before.CenterX - width / 2 + fx * width - ox, y = before.CenterY - height / 2 + fy * height - oy;
        var (ax, ay) = AnchorPositionMm(item);
        MoveBy(item, x - ax, y - ay);
    }

    /// <summary>Lässt sich die Größe des Objekts mit Griffen ändern, und an welchen?</summary>
    public static ResizeHandle HandlesFor(LabelItem item)
    {
        if (item.Locked || !ItemGeometry.IsQuarterTurn(item.Angle)) return ResizeHandle.None;
        bool quarter = item.Rotation is Rotation.R90 or Rotation.R270;
        // B6: Barcodes ändern Modulbreite (Breite) und Strichhöhe (Höhe) in ganzen Punkten (BarcodeResize)
        bool width = ItemSizes.CanResizeWidth(item) || item is BarcodeItem, height = ItemSizes.CanResizeHeight(item) || item is BarcodeItem;
        var result = ResizeHandle.None;
        if (width) result |= quarter ? ResizeHandle.Top | ResizeHandle.Bottom : ResizeHandle.Left | ResizeHandle.Right;
        if (height) result |= quarter ? ResizeHandle.Left | ResizeHandle.Right : ResizeHandle.Top | ResizeHandle.Bottom;
        return result;
    }

    /// <summary>
    /// Setzt Lage und Größe aus dem neuen umschließenden Rechteck (mm, nach der Drehung) – bei R90/R270 sind Breite und
    /// Höhe des Objekts vertauscht. <paramref name="original"/> ist das Rechteck aus den Modellwerten
    /// (<see cref="ModelBoundsOf"/>) vor dieser Änderung. Der Ankerpunkt wandert mit seiner Kante. Ohne Schritt (Teil
    /// eines Ziehvorgangs).
    /// </summary>
    public static void ApplyBounds(LabelItem item, RectMm bounds, RectMm original)
    {
        bool quarter = item.Rotation is Rotation.R90 or Rotation.R270;
        // Nur die Maße übernehmen, die sich geändert haben – die anderen behalten ihren Wert (ohne Rundung auf Punkte)
        bool visualWidth = Math.Abs(bounds.Width - original.Width) > 1e-6, visualHeight = Math.Abs(bounds.Height - original.Height) > 1e-6;
        bool widthChanged = quarter ? visualHeight : visualWidth;
        bool heightChanged = quarter ? visualWidth : visualHeight;
        double width = quarter ? bounds.Height : bounds.Width;
        double height = quarter ? bounds.Width : bounds.Height;
        switch (item)
        {
            case BarcodeItem barcode:
                // B6: in Modulschritten
                BarcodeResize.Apply(barcode, widthChanged, width, heightChanged, height, quarter ? original.Height : original.Width, quarter ? original.Width : original.Height);
                break;
            case ImageItem image:
                // B7: Seitenverhältnis und Einpassen
                ResizeImage(image, widthChanged ? ItemSizes.Clamp(image, width) : null, heightChanged ? ItemSizes.Clamp(image, height) : null);
                break;
            default:
                ItemSizes.Set(item, widthChanged ? width : null, heightChanged && item is not LineItem ? height : null);
                break;
        }
        // Der Ankerpunkt liegt beim Anteil fx/fy des Rechtecks: er bewegt sich mit der gezogenen Kante und der Größe
        var (fx, fy) = ItemGeometry.AnchorFraction(item.Anchor);
        double dx = bounds.X - original.X + fx * (bounds.Width - original.Width);
        double dy = bounds.Y - original.Y + fy * (bounds.Height - original.Height);
        MoveBy(item, Math.Abs(dx) > 1e-6 ? dx : 0, Math.Abs(dy) > 1e-6 ? dy : 0);
    }

    // ================= Bilder: DesignerSession.Images.cs (B7) =================

    // ================= Variablen =================

    /// <summary>Legt eine Variable mit freiem Namen an und wählt sie.</summary>
    public Variable AddVariable(VariableKind kind)
    {
        Variable variable = kind switch
        {
            VariableKind.Prompt => new PromptVariable(),
            VariableKind.Counter => new CounterVariable(),
            _ => new DateTimeVariable(),
        };
        var baseName = kind switch
        {
            VariableKind.Prompt => DesignerStrings.Designer_NewVariable_Prompt,
            VariableKind.Counter => DesignerStrings.Designer_NewVariable_Counter,
            _ => DesignerStrings.Designer_NewVariable_DateTime,
        };
        baseName = Options.NewObjectDefaults.VariableBaseName(_state.Settings, baseName);
        // Der übersetzte Grundname taugt immer als Name; sicherheitshalber sonst „Var“
        if (!Variable.IsValidName(baseName + "1")) baseName = "Var";
        for (int n = 1; ; n++)
        {
            var name = baseName + n.ToString(CultureInfo.InvariantCulture);
            if (!NameTaken(name, null))
            {
                variable.Name = name;
                break;
            }
        }
        Edit(_ => Variables.Add(variable));
        SelectVariable(variable);
        return variable;
    }

    /// <summary>Löscht eine Variable (Platzhalter darauf werden zu Fehlern am Objekt).</summary>
    public bool DeleteVariable(Variable variable)
    {
        bool changed = Edit(_ => Variables.Remove(variable));
        _variableIndex = -1;
        SelectionChanged?.Invoke();
        return changed;
    }

    /// <summary>Gibt es den Namen schon (ohne Groß-/Kleinschreibung, außer bei <paramref name="except"/>)?</summary>
    public bool NameTaken(string name, Variable? except) =>
        Variables.Any(v => !ReferenceEquals(v, except) && string.Equals(v.Name, name, StringComparison.OrdinalIgnoreCase))
        || OtherSourceNamed(name, except);

    /// <summary>Prüft einen Variablennamen; null = gültig, sonst die Meldung.</summary>
    public string? CheckName(string name, Variable? except)
    {
        if (!Variable.IsValidName(name)) return DesignerStrings.Designer_Error_NameInvalid;
        if (NameTaken(name, except)) return string.Format(CultureInfo.CurrentCulture, DesignerStrings.Designer_Error_NameTaken, name);
        return null;
    }

    /// <summary>
    /// Benennt eine Variable um und passt die Platzhalter in allen Inhalten an. Ungültige oder doppelte Namen werden
    /// abgelehnt (Meldung in <paramref name="error"/>).
    /// </summary>
    public bool RenameVariable(Variable variable, string name, out string? error)
    {
        string? problem = null;
        Edit(_ => problem = RenameVariableInEdit(variable, name));
        error = problem;
        return problem is null;
    }

    /// <summary>
    /// Wie <see cref="RenameVariable"/>, aber innerhalb einer laufenden <see cref="Edit"/>-Änderung (ohne eigenen
    /// Schritt); liefert null oder die Fehlermeldung. Angepasst werden die Inhalte aller Seiten des Etiketts.
    /// </summary>
    public string? RenameVariableInEdit(Variable variable, string name)
    {
        name = (name ?? "").Trim();
        if (CheckName(name, variable) is { } error) return error;
        var old = variable.Name;
        if (old == name) return null;
        variable.Name = name;
        // Alle Verweise im bearbeiteten Etikett (B8: Inhalte aller Seiten und Gruppen, Eingänge, Formeln, Namensfelder)
        RenameReferencesInEdit(old, name);
        return null;
    }

    /// <summary>Ersetzt <c>{alt}</c> durch <c>{neu}</c> (ohne Groß-/Kleinschreibung); Inhalte mit Syntaxfehler bleiben unverändert.</summary>
    internal static string RenamePlaceholder(string content, string oldName, string newName)
    {
        var template = Template.Parse(content);
        if (!template.IsValid || !template.ReferencedNames.Contains(oldName, StringComparer.OrdinalIgnoreCase)) return content;
        var result = new StringBuilder();
        foreach (var part in template.Parts)
        {
            if (!part.IsPlaceholder) result.Append(Template.Escape(part.Text));
            else result.Append(Template.Placeholder(string.Equals(part.Text, oldName, StringComparison.OrdinalIgnoreCase) ? newName : part.Text));
        }
        return result.ToString();
    }
}
