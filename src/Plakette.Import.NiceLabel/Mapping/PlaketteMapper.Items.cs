// SPDX-License-Identifier: MIT
using Plakette.Core.Data;
using N = Plakette.Import.NiceLabel.Model;
using P = Plakette.Core.Model;

namespace Plakette.Import.NiceLabel.Mapping;

internal static partial class PlaketteMapper
{
    /// <summary>Rechteck in mm (oben links, Breite, Höhe).</summary>
    private readonly record struct Box(double Left, double Top, double Width, double Height)
    {
        internal double Right => Left + Width;
        internal double Bottom => Top + Height;

        internal static Box Union(IEnumerable<Box> boxes)
        {
            var list = boxes.ToList();
            if (list.Count == 0) return new Box(0, 0, 0, 0);
            var l = list.Min(b => b.Left);
            var t = list.Min(b => b.Top);
            return new Box(l, t, list.Max(b => b.Right) - l, list.Max(b => b.Bottom) - t);
        }
    }

    /// <summary>Ein abgebildetes Objekt mit seinem (geschätzten) umschließenden Rechteck in Etikett-Koordinaten.</summary>
    private sealed record Placed(P.LabelItem Item, Box Bounds, N.LabelItem? Source, double Key);

    // ------------------------------------------------------------ Seite

    /// <summary>Objekte einer Seite: Gruppen als Baum, Zeichenreihenfolge nach Z-Reihenfolge der Quelle.</summary>
    private static void MapItems(LabelScope scope, N.DocumentDesign design, P.LabelPage page, List<N.LabelItem> items)
    {
        var onPage = items.Where(i => i.Id != Guid.Empty).Select(i => i.Id).ToHashSet();
        var groups = scope.Source.Groups.Where(g => g.Id != Guid.Empty).GroupBy(g => g.Id).ToDictionary(g => g.Key, g => g.First());
        var parent = new Dictionary<Guid, Guid>();
        foreach (var g in groups.Values)
            foreach (var m in g.Members)
                parent.TryAdd(m.Id, g.Id);

        bool HasMembersHere(N.GroupItem g, int depth) => depth < 64 && g.Members.Any(m =>
            onPage.Contains(m.Id) || groups.TryGetValue(m.Id, out var sub) && HasMembersHere(sub, depth + 1));

        // Oben liegt, was keine Gruppe hat – oder dessen Gruppe schon auf einer anderen Seite abgebildet wurde
        var mappedBefore = scope.MappedGroups.ToHashSet();
        bool TopLevel(Guid id) => !parent.TryGetValue(id, out var p) || !groups.ContainsKey(p) || mappedBefore.Contains(p);
        var top = new List<(N.LabelItem Node, int Index)>();
        for (var i = 0; i < items.Count; i++)
            if (items[i].Id == Guid.Empty || TopLevel(items[i].Id))
                top.Add((items[i], i));
        var index = items.Count;
        foreach (var g in groups.Values)
            if (TopLevel(g.Id) && HasMembersHere(g, 0) && !mappedBefore.Contains(g.Id))
                top.Add((g, index++));

        var placed = new List<Placed>();
        foreach (var (node, _) in top)
        {
            var result = node is N.GroupItem grp ? MapGroup(scope, grp, groups, onPage, items, 0) : MapItem(scope, node, page);
            if (result is null) continue;
            result.Item.LayerId = LayerOf(scope, node, groups);
            placed.Add(result);
        }
        var ordered = placed.Select((p, i) => (p, i)).OrderBy(x => x.p.Key).ThenBy(x => x.i).Select(x => x.p).ToList();
        FixRelative(scope, ordered.Select(p => p.Item).ToList(), null);
        page.Items.AddRange(ordered.Select(p => p.Item));
    }

    private static string? LayerOf(LabelScope scope, N.LabelItem node, Dictionary<Guid, N.GroupItem> groups)
    {
        if (node is N.GroupItem g)
        {
            foreach (var m in g.Members)
            {
                if (scope.SourceItems.TryGetValue(m.Id, out var child) && child is not N.GroupItem && LayerOf(scope, child, groups) is { } l) return l;
                if (groups.TryGetValue(m.Id, out var sub) && sub != g && LayerOf(scope, sub, groups) is { } l2) return l2;
            }
            return null;
        }
        return node.Layer is { } layer && scope.LayerIds.TryGetValue(layer.Id, out var id) ? id : null;
    }

    /// <summary>
    /// Gruppe: Rahmen = umschließendes Rechteck der Kinder (bei Text und Barcode nur ihr Ankerpunkt, die Größe ergibt sich
    /// erst aus dem Inhalt); Kinder relativ zum Ursprung des Rahmens (Spezifikation 0.2 §3).
    /// </summary>
    private static Placed? MapGroup(LabelScope scope, N.GroupItem g, Dictionary<Guid, N.GroupItem> groups, HashSet<Guid> onPage,
        List<N.LabelItem> pageItems, int depth)
    {
        var ctx = scope.Context;
        var at = scope.At(g.Name);
        scope.MappedGroups.Add(g.Id);
        var children = new List<Placed>();
        foreach (var m in g.Members)
        {
            if (groups.TryGetValue(m.Id, out var sub))
            {
                if (depth < 64 && !scope.MappedGroups.Contains(sub.Id) && MapGroup(scope, sub, groups, onPage, pageItems, depth + 1) is { } nested) children.Add(nested);
            }
            else if (onPage.Contains(m.Id))
            {
                var item = pageItems.First(i => i.Id == m.Id);
                if (MapItem(scope, item, null) is { } child) children.Add(child);
            }
            else if (!scope.SourceItems.ContainsKey(m.Id))
            {
                ctx.Missing("group.member.missing", at, null, g.Name, m.Name ?? m.Id.ToString());
            }
            else
            {
                ctx.Approx("group.member.otherPage", at, null, g.Name, m.Name ?? m.Id.ToString());
            }
        }
        if (children.Count == 0) return null;
        children = children.Select((p, i) => (p, i)).OrderBy(x => x.p.Key).ThenBy(x => x.i).Select(x => x.p).ToList();

        var box = Box.Union(children.Select(c => c.Bounds));
        var frame = new Box(box.Left, box.Top, Math.Max(box.Width, P.TextItemBase.MinFontMm / 10), Math.Max(box.Height, P.TextItemBase.MinFontMm / 10));
        var anchor = Anchor(g.AnchoringPoint);
        var (fx, fy) = P.ItemGeometry.AnchorFraction(anchor);
        var target = new P.GroupItem
        {
            WidthMm = Math.Round(frame.Width, 6),
            HeightMm = Math.Round(frame.Height, 6),
            Anchor = anchor,
            X = Math.Round(frame.Left + fx * frame.Width, 6),
            Y = Math.Round(frame.Top + fy * frame.Height, 6),
        };
        Common(scope, g, target, at);
        var labelWidth = scope.Target.Setup.WidthMm;
        var labelHeight = scope.Target.Setup.HeightMm;
        foreach (var c in children)
        {
            c.Item.X = Math.Round(c.Item.X - frame.Left, 6);
            c.Item.Y = Math.Round(c.Item.Y - frame.Top, 6);
            c.Item.LayerId = null;
            // Bezug „Etikett“ ist in einer Gruppe der Rahmen der Gruppe
            if (c.Item.RelativeX is { Reference: P.PositionReference.Label } rx)
                rx.OffsetMm = Math.Round(rx.Edge == P.HorizontalEdge.Left ? rx.OffsetMm - frame.Left : rx.OffsetMm + labelWidth - frame.Right, 6);
            if (c.Item.RelativeY is { Reference: P.PositionReference.Label } ry)
                ry.OffsetMm = Math.Round(ry.Edge == P.VerticalEdge.Top ? ry.OffsetMm - frame.Top : ry.OffsetMm + labelHeight - frame.Bottom, 6);
            target.Items.Add(c.Item);
        }
        FixRelative(scope, target.Items, g.Name);
        Relative(scope, g.Positioning ?? g.Geometry?.Positioning, target, at);
        ctx.Taken("group.taken", at, target.Id, g.Name, MapContext.Num(target.Items.Count));
        if (anchor != P.AnchorPoint.TopLeft) ctx.Approx("group.frame", at, target.Id, g.Name);
        return new Placed(target, box, g, children.Min(c => c.Key));
    }

    /// <summary>Relative Positionen nur im selben Behälter (Spezifikation 0.2 §3): andere Bezüge werden absolut.</summary>
    private static void FixRelative(LabelScope scope, List<P.LabelItem> siblings, string? container)
    {
        var ids = siblings.Select(s => s.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        // Kreise je Achse: bleiben stehen (die Prüfung meldet sie am Objekt), hier mit Kennung berichtet
        var byId = siblings.GroupBy(s => s.Id, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        foreach (var horizontal in new[] { true, false })
        {
            foreach (var start in siblings)
            {
                var seen = new List<string>();
                for (var current = start; current is not null && seen.Count <= siblings.Count;)
                {
                    var next = horizontal ? current.RelativeX is { Reference: P.PositionReference.Object } x ? x.ObjectId : null
                        : current.RelativeY is { Reference: P.PositionReference.Object } y ? y.ObjectId : null;
                    if (next is null || !byId.TryGetValue(next, out var target)) break;
                    if (string.Equals(next, start.Id, StringComparison.OrdinalIgnoreCase))
                    {
                        scope.Context.Missing("item.relative.cycle", scope.At(start.Name), start.Id, start.Name);
                        break;
                    }
                    if (seen.Contains(next, StringComparer.OrdinalIgnoreCase)) break;
                    seen.Add(next);
                    current = target;
                }
            }
        }
        foreach (var item in siblings)
        {
            if (item.RelativeX is { Reference: P.PositionReference.Object } rx && (rx.ObjectId is null || !ids.Contains(rx.ObjectId)))
            {
                item.RelativeX = null;
                scope.Context.Approx("item.relative.outside", scope.At(item.Name), item.Id, item.Name, container ?? "");
            }
            if (item.RelativeY is { Reference: P.PositionReference.Object } ry && (ry.ObjectId is null || !ids.Contains(ry.ObjectId)))
            {
                item.RelativeY = null;
                scope.Context.Approx("item.relative.outside", scope.At(item.Name), item.Id, item.Name, container ?? "");
            }
        }
    }

    // ------------------------------------------------------------ Objekt

    private static Placed? MapItem(LabelScope scope, N.LabelItem item, P.LabelPage? page)
    {
        var ctx = scope.Context;
        var at = scope.At(item.Name);
        P.LabelItem? target;
        switch (item)
        {
            case N.TextItem t: target = MapText(scope, t, at); break;
            case N.BarcodeItem b: target = MapBarcode(scope, b, at); break;
            case N.RectangleItem r: target = MapRectangle(scope, r, at); break;
            case N.LineItem l: target = MapLine(scope, l, at); break;
            case N.EllipseItem e: target = MapEllipse(scope, e, at); break;
            case N.InverseItem inv: target = MapInverse(scope, inv, at); break;
            case N.GraphicItem g: target = MapImage(scope, g, at); break;
            case N.UnknownItem u:
                scope.UnknownItems.Add(new { u.TypeName, u.Name, xml = u.Raw?.Xml });
                ctx.Missing("item.unknown", at, null, u.TypeName, u.Name);
                return null;
            default:
                ctx.Missing("item.unknown", at, null, item.TypeName, item.Name);
                return null;
        }
        if (target is null) return null;
        Common(scope, item, target, at);
        var bounds = Place(scope, item, target, at);
        Relative(scope, item.Geometry?.Positioning, target, at);
        ctx.Taken("item.taken", at, target.Id, TypeKey(target), item.Name);
        _ = page;
        return new Placed(target, bounds, item, item.ZOrder);
    }

    /// <summary>Gemeinsame Eigenschaften (Spezifikation 0.2 §4.4).</summary>
    private static void Common(LabelScope scope, N.LabelItem src, P.LabelItem target, string at)
    {
        var ctx = scope.Context;
        target.Id = scope.ItemId(src.Id);
        target.Name = src.Name;
        target.Description = src.Description ?? "";
        target.Visible = src.Visible;
        target.Printable = src.IsPrintable;
        target.Locked = src.PositionLocked;
        target.KeepAspectRatio = src.KeepAspectRatio;
        target.PrintMode = src.UsageType switch
        {
            N.DeviceObjectsUsageType.AlwaysUseDeviceObject => P.PrintElementMode.AlwaysElement,
            N.DeviceObjectsUsageType.DoNotUseDeviceObject => P.PrintElementMode.AlwaysGraphic,
            _ => P.PrintElementMode.Auto,
        };
        if (src.PrintAsGraphics == true && src.UsageType == N.DeviceObjectsUsageType.DoNotUseDeviceObject)
            ctx.Approx("item.printAsGraphics", at, target.Id, src.Name);
        target.Color ??= MapContext.Color(src.Color);
        target.Condition = Condition(scope, src.VisibilityCondition, at, target.Id);
        if (src.Mask is { HasMaskedContents: true, ContentsMask: { Length: > 0 } mask })
        {
            target.Rules ??= new P.ContentRules();
            target.Rules.Mask = mask;
            target.Rules.MaskCharacter = string.IsNullOrEmpty(src.Mask.MaskValue) ? "*" : src.Mask.MaskValue[..1];
            ctx.Taken("item.mask", at, target.Id, src.Name);
        }
        if (src.Constraints is { } c && (c.Length > 0 || c.MinLength > 0))
        {
            target.Rules ??= new P.ContentRules();
            target.Rules.MaxLength = c.Length > 0 ? c.Length : null;
            target.Rules.MinLength = c.MinLength > 0 ? c.MinLength : null;
            target.Rules.FixedLength = c.FixedLength && c.Length > 0;
        }
        if (src.FormatId is not null && target is not P.GroupItem)
        {
            var (allowed, custom) = Allowed(scope, src, at);
            if (allowed != AllowedCharacters.Any)
            {
                target.Rules ??= new P.ContentRules();
                target.Rules.Allowed = allowed;
                target.Rules.CustomCharacters = custom;
            }
        }
        if (src.Visible && !src.IsPrintable) ctx.Taken("item.notPrintable", at, target.Id, src.Name);
        if (!src.Visible) ctx.Taken("item.invisible", at, target.Id, src.Name);

        var raw = new RawBag()
            .Add("id", src.Id == Guid.Empty ? null : src.Id.ToString())
            .Add("type", src.TypeName)
            .Add("zOrder", src.ZOrder)
            .Add("legacyRect", src.Geometry?.LegacyInfo is { } li ? new { li.Left, li.Top, li.Width, li.Height } : null)
            .Add("clippings", target is not P.ImageItem && src.Geometry?.Clippings is { Count: > 1 } clips ? clips.Skip(1).ToList() : null)
            .AddIf("overloaded", src.IsOverloaded, false)
            .Add("actions", src.Actions)
            .Unknown(src.Unknown);
        if (src.Geometry?.LegacyInfo is not null) ctx.Missing("item.legacyRect", at, target.Id, src.Name);
        if (src.Geometry?.Clippings is { Count: > 0 } clippings)
        {
            if (target is P.ImageItem image)
            {
                // Bilder: alle Beschnittkonturen (B7, Regel „nonzero“)
                image.ClipContours = clippings.Select(c => c.Select(p => new P.PointMm(MapContext.Mm(p.X), MapContext.Mm(p.Y))).ToList()).ToList();
                ctx.Taken("image.clipContours", at, target.Id, src.Name, MapContext.Num(clippings.Count));
            }
            else
            {
                target.Clip = clippings[0].Select(p => new P.PointMm(MapContext.Mm(p.X), MapContext.Mm(p.Y))).ToList();
                if (clippings.Count > 1) ctx.Approx("item.clip", at, target.Id, src.Name, MapContext.Num(clippings.Count));
                else ctx.Taken("item.clip.single", at, target.Id, src.Name);
            }
        }
        if (src.Actions is { Count: > 0 }) ctx.Missing("item.actions", at, target.Id, src.Name, MapContext.Num(src.Actions.Count));
        MapContext.SetRaw(() => target.Extra, x => target.Extra = x, raw);
    }

    /// <summary>Sichtbarkeitsbedingung (Vergleich gleich/ungleich) → <see cref="P.LabelCondition"/>.</summary>
    private static P.LabelCondition? Condition(LabelScope scope, N.VisibilityCondition? c, string at, string? itemId)
    {
        if (c is null) return null;
        var condition = new P.LabelCondition
        {
            Left = scope.Content(c.Left, at, itemId) ?? "",
            Right = scope.Content(c.Right, at, itemId) ?? "",
            Operator = c.Operator == N.ComparisonOperator.Unequals ? P.ConditionOperator.NotEqual : P.ConditionOperator.Equal,
        };
        scope.Context.Taken("item.condition", at, itemId, condition.Operator.ToString());
        return condition;
    }

    /// <summary>Relative Position → <see cref="P.HorizontalPlacement"/>/<see cref="P.VerticalPlacement"/>.</summary>
    private static void Relative(LabelScope scope, N.ItemPositioning? p, P.LabelItem target, string at)
    {
        if (p is null || !p.IsRelative) return;
        if (p.HorizontalPositioningKind != N.PositioningKind.Fixed)
        {
            target.RelativeX = new P.HorizontalPlacement
            {
                Reference = p.HorizontalPositioningKind == N.PositioningKind.RelativeToDocumentItem ? P.PositionReference.Object : P.PositionReference.Label,
                Edge = p.HorizontalBorderKind == N.BorderKind.Right ? P.HorizontalEdge.Right : P.HorizontalEdge.Left,
                OffsetMm = MapContext.Mm(p.HorizontalOffset),
                ObjectId = p.HorizontalPositioningKind == N.PositioningKind.RelativeToDocumentItem && p.HorizontalRelativeItem is { } h ? scope.KnownItemId(h.Id) : null,
            };
        }
        if (p.VerticalPositioningKind != N.PositioningKind.Fixed)
        {
            target.RelativeY = new P.VerticalPlacement
            {
                Reference = p.VerticalPositioningKind == N.PositioningKind.RelativeToDocumentItem ? P.PositionReference.Object : P.PositionReference.Label,
                Edge = p.VerticalBorderKind == N.BorderKind.Bottom ? P.VerticalEdge.Bottom : P.VerticalEdge.Top,
                OffsetMm = MapContext.Mm(p.VerticalOffset),
                ObjectId = p.VerticalPositioningKind == N.PositioningKind.RelativeToDocumentItem && p.VerticalRelativeItem is { } v ? scope.KnownItemId(v.Id) : null,
            };
        }
        scope.Context.Taken("item.relative", at, target.Id, target.Name);
    }

    /// <summary>Art eines Objekts wie im Dateiformat (<c>type</c>), sprachunabhängig für den Bericht.</summary>
    internal static string TypeKey(P.LabelItem item) =>
        typeof(P.LabelItem).GetCustomAttributes(typeof(System.Text.Json.Serialization.JsonDerivedTypeAttribute), false)
            .Cast<System.Text.Json.Serialization.JsonDerivedTypeAttribute>()
            .FirstOrDefault(a => a.DerivedType == item.GetType())?.TypeDiscriminator?.ToString() ?? item.GetType().Name;

    // ------------------------------------------------------------ Lage

    private static P.AnchorPoint Anchor(N.AnchoringPoint a) => a switch
    {
        N.AnchoringPoint.CenterTop => P.AnchorPoint.TopCenter,
        N.AnchoringPoint.RightTop => P.AnchorPoint.TopRight,
        N.AnchoringPoint.LeftMiddle => P.AnchorPoint.MiddleLeft,
        N.AnchoringPoint.CenterMiddle => P.AnchorPoint.Center,
        N.AnchoringPoint.RightMiddle => P.AnchorPoint.MiddleRight,
        N.AnchoringPoint.LeftBottom => P.AnchorPoint.BottomLeft,
        N.AnchoringPoint.CenterBottom => P.AnchorPoint.BottomCenter,
        N.AnchoringPoint.RightBottom => P.AnchorPoint.BottomRight,
        _ => P.AnchorPoint.TopLeft,
    };

    private static P.AnchorPoint FromFraction(double fx, double fy) => (fx, fy) switch
    {
        (0.5, 0) => P.AnchorPoint.TopCenter,
        (1, 0) => P.AnchorPoint.TopRight,
        (0, 0.5) => P.AnchorPoint.MiddleLeft,
        (0.5, 0.5) => P.AnchorPoint.Center,
        (1, 0.5) => P.AnchorPoint.MiddleRight,
        (0, 1) => P.AnchorPoint.BottomLeft,
        (0.5, 1) => P.AnchorPoint.BottomCenter,
        (1, 1) => P.AnchorPoint.BottomRight,
        _ => P.AnchorPoint.TopLeft,
    };

    /// <summary>
    /// Lage: Die Quelle dreht um den Ankerpunkt, Plakette legt den Ankerpunkt des gedrehten umschließenden
    /// Rechtecks fest (Spezifikation 0.2 §3). Bei Vierteldrehungen bleibt der Punkt derselbe, nur seine Lage im gedrehten
    /// Rechteck ändert sich – das ist exakt. Freie Winkel sind bei bekannter Größe exakt, sonst angenähert.
    /// </summary>
    private static Box Place(LabelScope scope, N.LabelItem src, P.LabelItem target, string at)
    {
        var g = src.Geometry;
        if (g is null)
        {
            scope.Context.Approx("item.geometry.missing", at, target.Id, src.Name);
            return new Box(0, 0, 0, 0);
        }
        var angle = P.ItemGeometry.NormalizeAngle(g.Rotation);
        if (g.AnchoringPoint == N.AnchoringPoint.None) scope.Context.Approx("item.anchor.none", at, target.Id, src.Name);
        var anchor = Anchor(g.AnchoringPoint);
        var (fx, fy) = P.ItemGeometry.AnchorFraction(anchor);

        if (target is P.LineItem line && g is N.PointGeometry pg)
        {
            P.ItemGeometry.SetLineEndpoints(line, new P.PointMm(MapContext.Mm(pg.StartPointX), MapContext.Mm(pg.StartPointY)),
                new P.PointMm(MapContext.Mm(pg.EndPointX), MapContext.Mm(pg.EndPointY)));
            line.X = Math.Round(line.X, 6);
            line.Y = Math.Round(line.Y, 6);
            line.LengthMm = Math.Round(line.LengthMm, 6);
            line.Angle = Math.Round(line.Angle, 6);
            if (angle != 0) scope.Context.Approx("item.rotation.line", at, target.Id, src.Name, MapContext.Num(angle));
            var x0 = MapContext.Mm(Math.Min(pg.StartPointX, pg.EndPointX));
            var y0 = MapContext.Mm(Math.Min(pg.StartPointY, pg.EndPointY));
            return new Box(x0, y0, MapContext.Mm(Math.Abs(pg.EndPointX - pg.StartPointX)), MapContext.Mm(Math.Abs(pg.EndPointY - pg.StartPointY)));
        }

        Box? rect = g switch
        {
            N.RectGeometry r => new Box(MapContext.Mm(r.Left), MapContext.Mm(r.Top), MapContext.Mm(r.Width), MapContext.Mm(r.Height)),
            N.EllipseGeometry e => new Box(MapContext.Mm(e.CenterPointX - e.RadiusX), MapContext.Mm(e.CenterPointY - e.RadiusY), MapContext.Mm(2 * e.RadiusX), MapContext.Mm(2 * e.RadiusY)),
            _ => null,
        };
        // Ankerpunkt der Quelle in Etikett-Koordinaten
        var (px, py) = g switch
        {
            N.PositionGeometry p => (MapContext.Mm(p.X), MapContext.Mm(p.Y)),
            _ when rect is { } b => (b.Left + fx * b.Width, b.Top + fy * b.Height),
            _ => (0.0, 0.0),
        };
        target.Angle = angle;
        if (angle % 90 == 0)
        {
            // Lage des Punkts im gedrehten Rechteck: Viertel im Uhrzeigersinn (fx, fy) → (1 − fy, fx)
            var (rx, ry) = (fx, fy);
            for (var q = 0; q < (int)(angle / 90); q++) (rx, ry) = (1 - ry, rx);
            target.Anchor = FromFraction(rx, ry);
            target.X = Math.Round(px, 6);
            target.Y = Math.Round(py, 6);
            if (rect is { } b)
            {
                var rotated = (int)(angle / 90) % 2 == 1 ? new Box(0, 0, b.Height, b.Width) : new Box(0, 0, b.Width, b.Height);
                return new Box(px - rx * rotated.Width, py - ry * rotated.Height, rotated.Width, rotated.Height);
            }
            return new Box(px, py, 0, 0);
        }

        if (rect is { } box)
        {
            // Freier Winkel, Größe bekannt: Ecken um den Ankerpunkt drehen, Plakette-Anker oben links an das Ergebnis
            var rad = angle * Math.PI / 180;
            var (cos, sin) = (Math.Cos(rad), Math.Sin(rad));
            var corners = new[] { (box.Left, box.Top), (box.Right, box.Top), (box.Left, box.Bottom), (box.Right, box.Bottom) }
                .Select(c => (px + (c.Item1 - px) * cos - (c.Item2 - py) * sin, py + (c.Item1 - px) * sin + (c.Item2 - py) * cos)).ToList();
            var bb = new Box(corners.Min(c => c.Item1), corners.Min(c => c.Item2), corners.Max(c => c.Item1) - corners.Min(c => c.Item1), corners.Max(c => c.Item2) - corners.Min(c => c.Item2));
            target.Anchor = P.AnchorPoint.TopLeft;
            target.X = Math.Round(bb.Left, 6);
            target.Y = Math.Round(bb.Top, 6);
            scope.Context.Taken("item.rotation.free", at, target.Id, src.Name, MapContext.Num(angle));
            return bb;
        }
        // Freier Winkel, Größe erst aus dem Inhalt: Ankerpunkt bleibt, Drehpunkt nach Plakette-Regel
        target.Anchor = anchor;
        target.X = Math.Round(px, 6);
        target.Y = Math.Round(py, 6);
        scope.Context.Approx("item.rotation.approx", at, target.Id, src.Name, MapContext.Num(angle));
        return new Box(px, py, 0, 0);
    }
}
