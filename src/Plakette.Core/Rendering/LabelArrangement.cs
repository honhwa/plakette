// SPDX-License-Identifier: MIT
using System.Globalization;
using Plakette.Core.Data;
using Plakette.Core.Model;
using Plakette.Core.Resources;

namespace Plakette.Core.Rendering;

/// <summary>Wofür ein Etikett angeordnet wird.</summary>
public enum RenderTarget
{
    /// <summary>Druck und Druckvorschau („Vorschau = Druck“): nur, was gedruckt wird.</summary>
    Print,
    /// <summary>Designer: auch nicht druckbare Objekte, Entwurfsebenen und Vorlagenbilder; ausgeblendete Ebenen fehlen.</summary>
    Designer,
}

/// <summary>Ein Objekt an seinem Platz auf dem Etikett, bereit zum Zeichnen bzw. für das ZPL.</summary>
public sealed class PlacedItem
{
    internal PlacedItem(LabelItem item, DotRect bounds, string content, string? error, bool printed, int depth, ItemDrawing? drawing)
    {
        Item = item;
        Bounds = bounds;
        Content = content;
        Error = error;
        Printed = printed;
        Depth = depth;
        Drawing = drawing;
    }

    /// <summary>Das Objekt (nie eine Gruppe ohne Fehler – deren Kinder stehen einzeln in der Liste).</summary>
    public LabelItem Item { get; }

    /// <summary>Umschließendes Rechteck nach der Drehung in Punkten des Etiketts (relative Position, Anker und Gruppen eingerechnet).</summary>
    public DotRect Bounds { get; }

    /// <summary>Inhalt mit eingesetzten Werten (Text, Barcode), sonst leer.</summary>
    public string Content { get; }

    /// <summary>Fehler am Objekt in der Sprache der Oberfläche; dann wird es nicht gezeichnet und nicht gedruckt.</summary>
    public string? Error { get; }

    /// <summary>Wird gedruckt (im Designer: false für nicht druckbare Objekte und Entwurfsebenen).</summary>
    public bool Printed { get; }

    /// <summary>0 = direkt auf der Seite, 1 = in einer Gruppe usw.</summary>
    public int Depth { get; }

    /// <summary>Die Vorbereitung zum Zeichnen (gehört der <see cref="LabelArrangement"/>); null bei Fehlern ohne Größe.</summary>
    internal ItemDrawing? Drawing { get; }
}

/// <summary>
/// Ein Objekt oder eine Gruppe mit der berechneten Lage, für den Designer (Auswahl, Griffe, Objektbaum): anders als
/// <see cref="PlacedItem"/> stehen hier auch die Gruppen selbst, vor ihren Kindern.
/// </summary>
public sealed class ArrangedNode
{
    internal ArrangedNode(LabelItem item, LabelItem? parent, int depth, DotRect bounds, int anchorX, int anchorY, bool printed, string? error,
        int width, int height)
    {
        Width = width;
        Height = height;
        Item = item;
        Parent = parent;
        Depth = depth;
        Bounds = bounds;
        AnchorX = anchorX;
        AnchorY = anchorY;
        Printed = printed;
        Error = error;
    }

    /// <summary>Das Objekt (auch eine Gruppe).</summary>
    public LabelItem Item { get; }

    /// <summary>Die Gruppe, in der es liegt; null = direkt auf der Seite.</summary>
    public LabelItem? Parent { get; }

    /// <summary>0 = direkt auf der Seite, 1 = in einer Gruppe usw.</summary>
    public int Depth { get; }

    /// <summary>Umschließendes Rechteck nach der Drehung in Punkten des Etiketts (bei Gruppen das der sichtbaren Kinder).</summary>
    public DotRect Bounds { get; }

    /// <summary>
    /// Waagerechte Lage des Ankerpunkts in Punkten im Behälter (Seite bzw. Gruppe) – bei relativer Position die berechnete
    /// Lage, die der Designer in <see cref="LabelItem.X"/> schreibt.
    /// </summary>
    public int AnchorX { get; }

    /// <summary>Senkrechte Lage des Ankerpunkts in Punkten im Behälter (siehe <see cref="AnchorX"/>).</summary>
    public int AnchorY { get; }

    /// <summary>Breite vor der Drehung in Punkten (bei Gruppen die des Rahmens).</summary>
    public int Width { get; }

    /// <summary>Höhe vor der Drehung in Punkten (bei Gruppen die des Rahmens).</summary>
    public int Height { get; }

    /// <summary>Wird gedruckt (false: nicht druckbar, Entwurfsebene, Vorlagenbild).</summary>
    public bool Printed { get; }

    /// <summary>Fehler am Objekt (Lage, Bezug, Bedingung, „noch nicht dargestellt“ …), sonst null.</summary>
    public string? Error { get; }
}

/// <summary>
/// Ordnet die Hauptseite des ersten Etiketts für ein Etikett eines Auftrags an (Spezifikation 0.2 §4.6): Ebenen in Reihenfolge
/// (nur Entwurf, Druckbedingung), Objekte in Z-Reihenfolge, Gruppen aufgelöst, unsichtbare und durch ihre Bedingung
/// ausgeblendete Objekte entfernt, nicht druckbare nur im Designer, Ankerpunkt und relative Position berechnet. Was die Kette
/// noch nicht darstellt, ist ein Fehler am Objekt. Renderer und ZPL-Erzeuger zeichnen genau diese Liste.
/// </summary>
public sealed partial class LabelArrangement : IDisposable
{
    private readonly List<ItemDrawing> _drawings;

    private LabelArrangement(IReadOnlyList<PlacedItem> items, List<ItemDrawing> drawings, DotRect union, IReadOnlyList<ArrangedNode> nodes)
    {
        Items = items;
        _drawings = drawings;
        Union = union;
        Nodes = nodes;
    }

    /// <summary>Die Objekte in Zeichenreihenfolge (das erste liegt unten).</summary>
    public IReadOnlyList<PlacedItem> Items { get; }

    /// <summary>
    /// Alle angeordneten Objekte samt Gruppen in Zeichenreihenfolge (eine Gruppe vor ihren Kindern) mit berechneter Lage –
    /// für Auswahl, Griffe und Objektbaum im Designer.
    /// </summary>
    public IReadOnlyList<ArrangedNode> Nodes { get; }

    /// <summary>Das Rechteck um alle angeordneten Objekte (bei einer Gruppe in ihren Koordinaten).</summary>
    internal DotRect Union { get; }

    /// <summary>Ordnet die Hauptseite des ersten Etiketts von <paramref name="document"/> mit den Werten <paramref name="data"/> an.</summary>
    public static LabelArrangement Arrange(LabelDocument document, ResolvedLabel data, RenderTarget target)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(data);
        var label = document.PrimaryLabel;
        return Arrange(label, label.MainPage, data, target, document);
    }

    /// <summary>
    /// Wie <see cref="Arrange(LabelDocument, ResolvedLabel, RenderTarget)"/> mit einem Punktraster (Spezifikation 0.3 §4.6):
    /// Erzeuger einer Sprache mit echtem dpi (cab JScript, Brother QL) ordnen mit demselben Raster an wie ihre Vorschau.
    /// </summary>
    internal static LabelArrangement Arrange(LabelDocument document, ResolvedLabel data, RenderTarget target, DotPitch pitch)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(data);
        var label = document.PrimaryLabel;
        return Arrange(label, label.MainPage, data, target, document, pitch);
    }

    /// <summary>
    /// Ordnet eine beliebige Seite <paramref name="page"/> des Etiketts <paramref name="label"/> an (Designer: Rückseite, Kopf,
    /// Fuß und weitere Etiketten der Datei). Die Seite hat die Breite des Etiketts und ihre eigene Höhe (sonst die des Etiketts).
    /// <paramref name="document"/> ist die Datei, in der Bilder ihre eingebetteten Dateien und relativen Pfade finden (B7).
    /// </summary>
    public static LabelArrangement Arrange(LabelDefinition label, LabelPage page, ResolvedLabel data, RenderTarget target, LabelDocument? document = null) =>
        Arrange(label, page, data, target, document, null);

    /// <summary>
    /// Wie <see cref="Arrange(LabelDefinition, LabelPage, ResolvedLabel, RenderTarget, LabelDocument?)"/> mit einem
    /// Punktraster (Spezifikation 0.3 §4.6); null = das der ZPL-Drucker (<see cref="DotPitch.Zebra"/>).
    /// </summary>
    internal static LabelArrangement Arrange(LabelDefinition label, LabelPage page, ResolvedLabel data, RenderTarget target, LabelDocument? document, DotPitch? pitch)
    {
        ArgumentNullException.ThrowIfNull(label);
        ArgumentNullException.ThrowIfNull(page);
        ArgumentNullException.ThrowIfNull(data);
        var setup = label.Setup ?? new LabelSetup();
        DotPitch dpi = pitch ?? (setup.Dpi > 0 ? setup.Dpi : 203);
        // B7: Bilder finden eingebettete Dateien und den Ordner für relative Pfade über das Dokument
        using var images = document is null ? null : Images.ImageContext.Enter(document);
        // Größengruppen der Textfelder (B5): vor dem Messen, mit den Werten dieses Etiketts
        var context = new Context(data, dpi, TextSizeGroups.Compute(page.Items ?? [], data, dpi));
        int frameWidth = LabelLayout.Dots(setup.WidthMm, dpi), frameHeight = LabelLayout.Dots(page.HeightMm ?? setup.HeightMm, dpi);
        var nodes = context.ArrangeContainer(page.Items ?? [], frameWidth, frameHeight);

        // Ebenen: leer = eine Standardebene; ohne Kennung = die unterste
        var layers = (page.Layers ?? []).Where(l => l is not null).ToList();
        var placed = new List<PlacedItem>();
        int layerCount = Math.Max(1, layers.Count);
        for (int index = 0; index < layerCount; index++)
        {
            var layer = index < layers.Count ? layers[index] : null;
            bool printed = layer is not { DesignOnly: true };
            string? layerError = null;
            if (target == RenderTarget.Designer && layer is { VisibleInDesigner: false }) continue;
            if (target == RenderTarget.Print)
            {
                if (!printed) continue;
                if (!ConditionEvaluator.Evaluate(layer?.PrintCondition, data, out layerError)) continue;
            }
            foreach (var node in nodes)
            {
                int nodeLayer = LayerIndex(layers, node.Item.LayerId, out bool unknown);
                if (nodeLayer != index) continue;
                string? error = unknown ? Format(DesignerStrings.Render_LayerUnknown, node.Item.LayerId!) : layerError;
                context.Flatten(node, 0, 0, 0, printed, error, target, placed, null);
            }
        }
        return new LabelArrangement(placed, context.Drawings, Bounds(nodes), context.Arranged);
    }

    /// <summary>Ordnet die Kinder einer Gruppe in ihren Koordinaten an (Designer, für das Messen der Gruppe).</summary>
    internal static LabelArrangement ArrangeGroup(GroupItem group, ResolvedLabel data, DotPitch dpi)
    {
        var context = new Context(data, dpi);
        int width = Units.ToDots(double.IsFinite(group.WidthMm) ? group.WidthMm : 0, dpi);
        int height = Units.ToDots(double.IsFinite(group.HeightMm) ? group.HeightMm : 0, dpi);
        var nodes = context.ArrangeContainer(group.Items ?? [], width, height);
        var placed = new List<PlacedItem>();
        foreach (var node in nodes) context.Flatten(node, 0, 0, 0, true, null, RenderTarget.Designer, placed, null);
        return new LabelArrangement(placed, context.Drawings, Bounds(nodes), context.Arranged);
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        foreach (var drawing in _drawings) drawing.Dispose();
        _drawings.Clear();
    }

    /// <summary>Stelle der Ebene (unterste = 0); eine unbekannte Kennung zählt zur untersten.</summary>
    private static int LayerIndex(List<Layer> layers, string? layerId, out bool unknown)
    {
        unknown = false;
        if (string.IsNullOrEmpty(layerId)) return 0;
        for (int i = 0; i < layers.Count; i++)
            if (string.Equals(layers[i].Id, layerId, StringComparison.OrdinalIgnoreCase)) return i;
        unknown = true;
        return 0;
    }

    private static DotRect Bounds(List<Node> nodes)
    {
        var union = default(DotRect);
        foreach (var node in nodes)
            if (node.Visible) union = union.Union(node.Local);
        return union;
    }

    private static string Format(string pattern, params object[] args) => string.Format(CultureInfo.CurrentCulture, pattern, args);

    /// <summary>Ein Objekt beim Anordnen in seinem Behälter (Seite oder Gruppe).</summary>
    private sealed partial class Node(LabelItem item)
    {
        public LabelItem Item { get; } = item;
        public bool Visible { get; set; }
        public string? Error { get; set; }
        public string Content { get; set; } = "";
        public ItemDrawing? Drawing { get; set; }
        /// <summary>Größe nach der Drehung (bei Gruppen die der Kinder).</summary>
        public int Width { get; set; }
        public int Height { get; set; }
        /// <summary>Rahmen einer Gruppe (für den Ankerpunkt).</summary>
        public int FrameWidth { get; set; }
        public int FrameHeight { get; set; }
        public List<Node>? Children { get; set; }
        public DotRect ChildUnion { get; set; }
        /// <summary>Ursprung der Kinder einer Gruppe im Behälter.</summary>
        public int OriginX { get; set; }
        public int OriginY { get; set; }
        /// <summary>Rechteck im Behälter.</summary>
        public DotRect Local { get; set; }
        public int StateX { get; set; }
        public int StateY { get; set; }
        /// <summary>Berechnete Lage des Ankerpunkts im Behälter.</summary>
        public int AnchorX { get; set; }
        public int AnchorY { get; set; }
    }

    private sealed partial class Context(ResolvedLabel data, DotPitch dpi, TextSizeGroups? sizeGroups = null)
    {
        public List<ItemDrawing> Drawings { get; } = [];

        /// <summary>Alle angeordneten Objekte samt Gruppen (für den Designer).</summary>
        public List<ArrangedNode> Arranged { get; } = [];

        /// <summary>Misst die Objekte eines Behälters und berechnet ihre Lage darin.</summary>
        public List<Node> ArrangeContainer(IEnumerable<LabelItem?> items, int frameWidth, int frameHeight)
        {
            var nodes = new List<Node>();
            foreach (var item in items)
            {
                if (item is null) continue;
                var node = new Node(item);
                string? conditionError = null;
                node.Visible = item.Visible && ConditionEvaluator.Evaluate(item.Condition, data, out conditionError);
                node.Error = conditionError;
                nodes.Add(node);
                if (node.Visible) Measure(node);
            }
            var byId = new Dictionary<string, Node>(StringComparer.OrdinalIgnoreCase);
            foreach (var node in nodes)
                if (!string.IsNullOrEmpty(node.Item.Id)) byId.TryAdd(node.Item.Id, node);
            var positioner = new Positioner(byId, frameWidth, frameHeight, dpi);
            foreach (var node in nodes)
            {
                if (!node.Visible) continue;
                positioner.Resolve(node, horizontal: true);
                positioner.Resolve(node, horizontal: false);
            }
            return nodes;
        }

        private void Measure(Node node)
        {
            var item = node.Item;
            if (item is GroupItem group)
            {
                node.FrameWidth = Units.ToDots(double.IsFinite(group.WidthMm) ? group.WidthMm : 0, dpi);
                node.FrameHeight = Units.ToDots(double.IsFinite(group.HeightMm) ? group.HeightMm : 0, dpi);
                node.Children = ArrangeContainer(group.Items ?? [], node.FrameWidth, node.FrameHeight);
                node.ChildUnion = LabelArrangement.Bounds(node.Children);
                node.Width = node.ChildUnion.Width;
                node.Height = node.ChildUnion.Height;
                node.Error ??= RenderSupport.Check(group);
                // Gedreht oder beschnitten: die Kinder als ein Bild (LabelArrangement.Composite.cs)
                MakeComposite(node);
                return;
            }
            node.Content = LabelRenderer.ResolveContent(item, data, out var contentError);
            var drawing = LabelLayout.Prepare(item, node.Content, dpi, sizeGroups);
            Drawings.Add(drawing);
            node.Drawing = drawing;
            (node.Width, node.Height) = LabelLayout.RotatedSize(item, drawing);
            node.Error ??= contentError ?? drawing.Error;
            MeasureCells(node, drawing);
            MakeComposite(node);
        }

        /// <summary>Hängt ein Objekt (eine Gruppe: ihre Kinder) mit absolutem Rechteck an die Liste.</summary>
        public void Flatten(Node node, int offsetX, int offsetY, int depth, bool printed, string? inheritedError, RenderTarget target, List<PlacedItem> placed,
            LabelItem? parent)
        {
            if (!node.Visible) return;
            var item = node.Item;
            printed &= item.Printable;
            string? error = inheritedError ?? node.Error;
            // Ein Vorlagenbild wird nie gedruckt; RFID und NFC sind unsichtbar – im Druck melden sie sich, solange sie fehlen
            if (item is TracingImageItem)
            {
                if (target == RenderTarget.Print) return;
                printed = false;
            }
            if (target == RenderTarget.Print && !printed) return;

            var bounds = node.Local.Offset(offsetX, offsetY);
            var (width, height) = node.Drawing is { } drawing ? (drawing.Width, drawing.Height) : (node.FrameWidth, node.FrameHeight);
            Arranged.Add(new ArrangedNode(item, parent, depth, bounds, node.AnchorX, node.AnchorY, printed, error, width, height));
            // Gedrehte bzw. beschnittene Gruppe oder Tabelle: ein Objekt, dessen Bild die Teile zeichnet
            if (FlattenComposite(node, bounds, depth, printed, error, target, placed)) return;
            if (node.Children is { } children && error is null)
            {
                foreach (var child in children)
                    Flatten(child, offsetX + node.OriginX, offsetY + node.OriginY, depth + 1, printed, null, target, placed, item);
                return;
            }
            placed.Add(new PlacedItem(item, bounds, node.Content, error, printed, depth, node.Drawing));
            FlattenCells(node, bounds, depth, printed, error, target, placed);
        }
    }

    /// <summary>Berechnet Ankerpunkt und relative Position je Achse; Kreise und fehlende Bezüge sind Fehler am Objekt.</summary>
    private sealed class Positioner(Dictionary<string, Node> byId, int frameWidth, int frameHeight, DotPitch dpi)
    {
        private readonly List<Node> _stack = [];

        public void Resolve(Node node, bool horizontal)
        {
            if ((horizontal ? node.StateX : node.StateY) == 2) return;
            Set(node, horizontal, 1);
            _stack.Add(node);
            int anchor = AnchorPosition(node, horizontal);
            _stack.RemoveAt(_stack.Count - 1);
            if (horizontal) node.AnchorX = anchor;
            else node.AnchorY = anchor;

            // Lage des Rechtecks: Ankerpunkt minus Abstand des Ankers (bei Gruppen am Rahmen)
            bool group = node.Item is GroupItem;
            int size = horizontal ? (group ? node.FrameWidth : node.Width) : (group ? node.FrameHeight : node.Height);
            var (ax, ay) = LabelLayout.AnchorOffset(node.Item.Anchor, horizontal ? size : 0, horizontal ? 0 : size);
            int start = anchor - (horizontal ? ax : ay);
            var local = node.Local;
            if (group)
            {
                // Gedrehte Gruppe: das gedrehte Rechteck um die Mitte des ungedrehten Bildes (LabelArrangement.Composite.cs)
                var (union, extent) = node.Composite is not null ? (node.CompositeRect, horizontal ? node.Width : node.Height) : (node.ChildUnion, 0);
                if (horizontal)
                {
                    node.OriginX = start;
                    local = node.Composite is not null
                        ? local with { X = CenteredStart(start + union.X, union.Width, extent), Width = extent }
                        : local with { X = start + union.X, Width = union.Width };
                }
                else
                {
                    node.OriginY = start;
                    local = node.Composite is not null
                        ? local with { Y = CenteredStart(start + union.Y, union.Height, extent), Height = extent }
                        : local with { Y = start + union.Y, Height = union.Height };
                }
            }
            else
            {
                local = horizontal ? local with { X = start, Width = node.Width } : local with { Y = start, Height = node.Height };
            }
            node.Local = local;
            Set(node, horizontal, 2);
        }

        /// <summary>Wo der Ankerpunkt liegt: absolut, am Etikettrand bzw. Rahmen der Gruppe oder an einem anderen Objekt.</summary>
        private int AnchorPosition(Node node, bool horizontal)
        {
            var source = node.Item;
            var seen = new HashSet<LabelItem>(ReferenceEqualityComparer.Instance) { source };
            while (true)
            {
                var (reference, objectId, far, offset) = Spec(source, horizontal);
                if (reference is null) return Units.ToDots(Coordinate(source, horizontal), dpi);
                int offsetDots = Units.ToDots(double.IsFinite(offset) ? offset : 0, dpi);
                if (reference == PositionReference.Label)
                    return (far ? (horizontal ? frameWidth : frameHeight) : 0) + offsetDots;

                if (objectId is null || !byId.TryGetValue(objectId, out var target))
                {
                    node.Error ??= string.Format(CultureInfo.CurrentCulture, DesignerStrings.Render_ReferenceMissing, objectId ?? "");
                    return Units.ToDots(Coordinate(node.Item, horizontal), dpi);
                }
                if (!target.Visible)
                {
                    // Ein unsichtbares Bezugsobjekt fällt aus der Kette: dessen Bezug, Kante und Abstand gelten
                    if (!seen.Add(target.Item))
                    {
                        node.Error ??= Cycle(target);
                        return Units.ToDots(Coordinate(node.Item, horizontal), dpi);
                    }
                    source = target.Item;
                    continue;
                }
                if ((horizontal ? target.StateX : target.StateY) == 1)
                {
                    // Kreis: alle Objekte vom Bezug bis hierher bekommen den Fehler und bleiben an ihrem gespeicherten Platz
                    int from = _stack.IndexOf(target);
                    for (int i = Math.Max(0, from); i < _stack.Count; i++) _stack[i].Error ??= Cycle(target);
                    return Units.ToDots(Coordinate(node.Item, horizontal), dpi);
                }
                Resolve(target, horizontal);
                int edge = horizontal ? (far ? target.Local.Right : target.Local.X) : (far ? target.Local.Bottom : target.Local.Y);
                return edge + offsetDots;
            }
        }

        private static string Cycle(Node target) =>
            string.Format(CultureInfo.CurrentCulture, DesignerStrings.Render_ReferenceCycle, ItemKinds.MessageName(target.Item));

        private static (PositionReference? Reference, string? ObjectId, bool Far, double Offset) Spec(LabelItem item, bool horizontal)
        {
            if (horizontal)
                return item.RelativeX is { } x ? (x.Reference, x.ObjectId, x.Edge == HorizontalEdge.Right, x.OffsetMm) : (null, null, false, 0);
            return item.RelativeY is { } y ? (y.Reference, y.ObjectId, y.Edge == VerticalEdge.Bottom, y.OffsetMm) : (null, null, false, 0);
        }

        private static double Coordinate(LabelItem item, bool horizontal)
        {
            double value = horizontal ? item.X : item.Y;
            return double.IsFinite(value) ? value : 0;
        }

        private static void Set(Node node, bool horizontal, int state)
        {
            if (horizontal) node.StateX = state;
            else node.StateY = state;
        }
    }
}
