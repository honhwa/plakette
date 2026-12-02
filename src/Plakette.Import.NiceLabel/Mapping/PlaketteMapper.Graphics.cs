// SPDX-License-Identifier: MIT
using N = Plakette.Import.NiceLabel.Model;
using P = Plakette.Core.Model;

namespace Plakette.Import.NiceLabel.Mapping;

internal static partial class PlaketteMapper
{
    // ------------------------------------------------------------ Formen

    private static P.LabelItem MapRectangle(LabelScope scope, N.RectangleItem r, string at)
    {
        var id = scope.ItemId(r.Id);
        var g = r.Geometry as N.RectGeometry;
        var target = new P.RectangleItem
        {
            WidthMm = Positive(g?.Width, 30),
            HeightMm = Positive(g?.Height, 20),
            ThicknessMm = Positive(r.Thickness, 0.5),
            OutlineStyle = Line(scope, r.LineStyle, at, id),
            FillStyle = Fill(scope, r.FillStyle, at, id),
        };
        target.FillColor = FillColor(r, target.FillStyle);
        if (r.Radius > 0)
        {
            // ZPL ^GB: Radius = Rundung/8 × halbe kleinere Kante (Spezifikation 0.2, Abweichung OB-277)
            var half = Math.Min(target.WidthMm, target.HeightMm) / 2;
            target.Rounding = half <= 0 ? 0 : (int)Math.Clamp(Math.Round(MapContext.Mm(r.Radius) / half * P.RectangleItem.MaxRounding), 0, P.RectangleItem.MaxRounding);
            scope.Context.Approx("shape.rounding", at, id, MapContext.Num(MapContext.Mm(r.Radius)), MapContext.Num(target.Rounding));
        }
        NoStyle(scope, target.OutlineStyle, target.FillStyle, at, id);
        return target;
    }

    private static P.LabelItem MapEllipse(LabelScope scope, N.EllipseItem e, string at)
    {
        var id = scope.ItemId(e.Id);
        var g = e.Geometry as N.EllipseGeometry;
        var target = new P.EllipseItem
        {
            WidthMm = Positive(g is null ? null : 2 * g.RadiusX, 20),
            HeightMm = Positive(g is null ? null : 2 * g.RadiusY, 20),
            ThicknessMm = Positive(e.Thickness, 0.5),
            OutlineStyle = Line(scope, e.LineStyle, at, id),
            FillStyle = Fill(scope, e.FillStyle, at, id),
        };
        target.FillColor = FillColor(e, target.FillStyle);
        NoStyle(scope, target.OutlineStyle, target.FillStyle, at, id);
        return target;
    }

    private static P.LabelItem MapLine(LabelScope scope, N.LineItem l, string at)
    {
        var id = scope.ItemId(l.Id);
        var style = Line(scope, l.LineStyle, at, id);
        if (style == P.LineStyle.None)
        {
            style = P.LineStyle.Solid;
            scope.Context.Approx("shape.line.none", at, id);
        }
        return new P.LineItem { ThicknessMm = Positive(l.Thickness, 0.5), Style = style };
    }

    private static P.LabelItem MapInverse(LabelScope scope, N.InverseItem inv, string at)
    {
        var g = inv.Geometry as N.RectGeometry;
        if (inv.ClearSurface)
        {
            // Veraltet: „Fläche löschen“ = Rechteck mit Löschen als Umriss und Füllung
            scope.Context.Approx("inverse.clearSurface", at, scope.ItemId(inv.Id));
            return new P.RectangleItem
            {
                WidthMm = Positive(g?.Width, 30),
                HeightMm = Positive(g?.Height, 10),
                OutlineStyle = P.LineStyle.Erase,
                FillStyle = P.FillStyle.Erase,
            };
        }
        return new P.InverseItem { WidthMm = Positive(g?.Width, 30), HeightMm = Positive(g?.Height, 10) };
    }

    private static P.LineStyle Line(LabelScope scope, N.LineStyles s, string at, string id)
    {
        var flags = Enum.GetValues<N.LineStyles>().Where(f => f != 0 && s.HasFlag(f)).ToList();
        if (flags.Count > 1) scope.Context.Approx("shape.style.combined", at, id, s.ToString());
        return flags.FirstOrDefault() switch
        {
            N.LineStyles.Solid => P.LineStyle.Solid,
            N.LineStyles.Dash => P.LineStyle.Dashed,
            N.LineStyles.Dot => P.LineStyle.Dotted,
            N.LineStyles.DashDot => P.LineStyle.DashDot,
            N.LineStyles.DashDotDot => P.LineStyle.DashDotDot,
            N.LineStyles.Clear => P.LineStyle.Erase,
            _ => P.LineStyle.None,
        };
    }

    private static P.FillStyle Fill(LabelScope scope, N.FillStyles s, string at, string id)
    {
        var flags = Enum.GetValues<N.FillStyles>().Where(f => f != 0 && s.HasFlag(f)).ToList();
        if (flags.Count > 1) scope.Context.Approx("shape.style.combined", at, id, s.ToString());
        return flags.FirstOrDefault() switch
        {
            N.FillStyles.Clear => P.FillStyle.Erase,
            N.FillStyles.Solid => P.FillStyle.Solid,
            N.FillStyles.RightDiagonal => P.FillStyle.HatchRightDiagonal,
            N.FillStyles.LeftDiagonal => P.FillStyle.HatchLeftDiagonal,
            N.FillStyles.Vertical => P.FillStyle.HatchVertical,
            N.FillStyles.Horizontal => P.FillStyle.HatchHorizontal,
            N.FillStyles.Cross => P.FillStyle.HatchCross,
            N.FillStyles.CrossDiagonal => P.FillStyle.HatchDiagonalCross,
            N.FillStyles.Gray25 => P.FillStyle.Gray25,
            N.FillStyles.Gray50 => P.FillStyle.Gray50,
            N.FillStyles.Gray75 => P.FillStyle.Gray75,
            _ => P.FillStyle.None,
        };
    }

    /// <summary>Füllfarbe nur, wenn sie von der Vordergrundfarbe abweicht und gefüllt wird.</summary>
    private static string? FillColor(N.ShapeItem s, P.FillStyle fill) =>
        fill is P.FillStyle.None or P.FillStyle.Erase || string.Equals(s.FillColor, s.Color, StringComparison.OrdinalIgnoreCase) ? null : MapContext.Color(s.FillColor) ?? (MapContext.Color(s.Color) is null ? null : "#000000");

    private static void NoStyle(LabelScope scope, P.LineStyle outline, P.FillStyle fill, string at, string id)
    {
        if (outline == P.LineStyle.None && fill == P.FillStyle.None) scope.Context.Missing("shape.noStyle", at, id);
    }

    // ------------------------------------------------------------ Bild

    private static P.LabelItem MapImage(LabelScope scope, N.GraphicItem g, string at)
    {
        var ctx = scope.Context;
        var id = scope.ItemId(g.Id);
        var rect = g.Geometry as N.RectGeometry;
        var target = new P.ImageItem
        {
            WidthMm = Positive(rect?.Width, 30),
            HeightMm = Positive(rect?.Height, 30),
            MirrorHorizontal = g.HorizontalMirror,
            MirrorVertical = g.VerticalMirror,
            Colorize = g.ForceColor,
            ClipToFrame = g.CropVariableGraphics,
            Fit = g.ResizeMode switch
            {
                N.GraphicResizeMode.None => P.ImageFit.KeepOriginal,
                N.GraphicResizeMode.Uniform => P.ImageFit.Proportional,
                N.GraphicResizeMode.UniformFill => P.ImageFit.ProportionalFill,
                N.GraphicResizeMode.Tile => P.ImageFit.Tile,
                _ => P.ImageFit.Stretch,
            },
        };
        (target.DitherMode, target.Threshold) = Dither(g, scope, at, id);
        if (g.Geometry?.LegacyInfo is { } legacy)
        {
            target.OriginalWidthMm = MapContext.Mm(legacy.Width);
            target.OriginalHeightMm = MapContext.Mm(legacy.Height);
        }
        if (g.DataSourceReference is { } source)
        {
            // Variables Bild: der Wert der Datenquelle ist der Dateiname
            target.Path = scope.Placeholder(source, at, id);
            ctx.Taken("image.variable", at, id, source.Name ?? "");
        }
        else if (g.Embedded is { } blob)
        {
            target.AssetId = P.LabelAssets.Add(ctx.Document, blob.Data, MediaTypeOf(blob.DetectedFormat), FileName(g.GraphicFileName));
            target.OriginalFileName = FileName(g.GraphicFileName);
            ctx.Taken("image.embedded", at, id, blob.DetectedFormat ?? "", MapContext.Num(blob.Length));
            if (blob.DetectedFormat is null) ctx.Approx("image.format.unknown", at, id);
        }
        else if (!string.IsNullOrEmpty(g.GraphicFileName))
        {
            target.Path = LinkedPath(g.GraphicFileName);
            ctx.Approx("image.linked", at, id, target.Path);
        }
        else
        {
            ctx.Missing("image.empty", at, id, g.Name);
        }
        MapContext.SetRaw(() => target.Extra, x => target.Extra = x, new RawBag()
            .Add("graphicFileName", g.Embedded is not null || g.DataSourceReference is not null ? g.GraphicFileName : null)
            .AddIf("ditheringValue", g.DitheringValue, 100));
        return target;
    }

    // ------------------------------------------------------------ RFID

    /// <summary>RFID-Tag des Mediums → unsichtbares Objekt <see cref="P.RfidTagItem"/> auf der Hauptseite.</summary>
    private static void MapRfidTag(LabelScope scope)
    {
        var tag = scope.Source.Media.Rfid;
        if (tag is null) return;
        var ctx = scope.Context;
        var at = scope.At("RFID");
        var fields = tag.DataFields.Where(f => f.Blocks.Count > 0 || f.IsEpcEnabled).ToList();
        if (!tag.IsRfidWriteEnabled && fields.Count == 0)
        {
            ctx.Taken("rfid.inactive", at);
            return;
        }
        var item = new P.RfidTagItem { Name = "RFID", WriteEnabled = tag.IsRfidWriteEnabled, Id = scope.ItemId(Guid.Empty) };
        foreach (var f in fields)
        {
            foreach (var b in f.Blocks.DefaultIfEmpty())
            {
                var field = new P.RfidDataField
                {
                    // Die Feldkennung stammt vom Treiber (nicht beschrieben): EPC, wenn EPC aktiv ist, sonst Nutzdaten
                    Bank = f.IsEpcEnabled ? P.RfidBank.Epc : P.RfidBank.User,
                    StartBlock = Math.Max(0, b?.BlockNumber ?? f.BlockStart),
                    Data = b is null ? "" : b.DataSourceReference is { } src ? scope.Placeholder(src, at, item.Id) ?? b.FixedData ?? "" : LabelScope.Literal(b.FixedData),
                    Lock = (b?.BlockLockType ?? N.RfidBlockLockType.None) switch
                    {
                        N.RfidBlockLockType.Lock => P.RfidLockAction.Lock,
                        N.RfidBlockLockType.Unlock => P.RfidLockAction.Unlock,
                        N.RfidBlockLockType.Relock => P.RfidLockAction.Relock,
                        N.RfidBlockLockType.PermanentLock => P.RfidLockAction.PermanentLock,
                        N.RfidBlockLockType.PermanentUnlock => P.RfidLockAction.PermanentUnlock,
                        N.RfidBlockLockType.PermanentRelock => P.RfidLockAction.PermanentRelock,
                        _ => P.RfidLockAction.Preserve,
                    },
                    // EPC-Header (z. B. 0x30 = SGTIN-96) als Prüfung, Kennung der Kodierung als Information (B10)
                    EpcHeader = f.IsEpcEnabled && f.EpcHeader > 0 ? f.EpcHeader.ToString("X2", System.Globalization.CultureInfo.InvariantCulture) : null,
                    EncodingId = f.IsEpcEnabled && f.EpcEncodingId > 0 ? "nicelabel:" + MapContext.Num(f.EpcEncodingId) : null,
                };
                MapContext.SetRaw(() => field.Extra, x => field.Extra = x, new RawBag()
                    .Add("fieldId", f.Id?.ToString())
                    .Add("fieldName", f.Name)
                    .Add("fieldTypeId", f.FieldTypeId)
                    .Add("dataType", b?.DataType)

                    .AddIf("blockLockStart", f.BlockLockStart, 0)
                    .AddIf("blockLockNumber", f.BlockLockNumber, 0)
                    .AddIf("unifiedBlocks", f.HasUnifiedBlocks, false)
                    .Add("locking", f.Locking));
                item.Fields.Add(field);
                ctx.Approx("rfid.field", at, item.Id, f.Name ?? "", field.Bank.ToString());
            }
            if (f.IsEpcEnabled) ctx.Missing("rfid.epc", at, item.Id, f.Name ?? "", MapContext.Num(f.EpcEncodingId));
            if (f.IsReadAndStoreRequired) ctx.Missing("rfid.readAndStore", at, item.Id, f.Name ?? "");
        }
        if (item.WriteEnabled && item.Fields.Count == 0) ctx.Missing("rfid.noFields", at, item.Id);
        // Tag-Typ und Treibereinstellungen: an Plakette weitergegeben, nicht ausgewertet (B10)
        foreach (var (key, value) in FlattenSettings(tag.Information, "information").Concat(FlattenSettings(tag.Settings, "settings")))
            item.PrinterSettings[key] = value;
        if (tag.Settings is not null || tag.Information is not null) ctx.Approx("rfid.settings", at, item.Id, MapContext.Num(item.PrinterSettings.Count));
        if (tag.Security is { } sec && (sec.AccessCode is not null || sec.KillCode is not null || sec.LockingItems.Count > 0)) ctx.Missing("rfid.security", at, item.Id);
        if (tag.IsRfidReadAndPrintEnabled) ctx.Taken("rfid.readAndPrint.enabled", at, item.Id);
        MapContext.SetRaw(() => item.Extra, x => item.Extra = x, new RawBag()
            .Add("security", tag.Security)
            .Add("readAndPrintDataSources", tag.ReadAndPrintDataSources)
            .Unknown(tag.Unknown));
        scope.Target.MainPage.Items.Add(item);
        ctx.Taken("rfid.tag", at, item.Id, MapContext.Num(item.Fields.Count));
    }

    /// <summary>Blätter einer Struktur als Name → Wert (Pfad mit „.“).</summary>
    private static IEnumerable<(string Key, string Value)> FlattenSettings(N.StructureNode? node, string prefix)
    {
        if (node is null) yield break;
        if (node.Children is null)
        {
            if (node.Value is not null) yield return (prefix, node.Value);
            yield break;
        }
        var counts = node.Children.GroupBy(c => c.Element).ToDictionary(g => g.Key, g => g.Count());
        var seen = new Dictionary<string, int>();
        foreach (var child in node.Children)
        {
            var name = child.Element;
            if (counts[name] > 1) name += "[" + (seen[name] = seen.GetValueOrDefault(name) + 1).ToString(System.Globalization.CultureInfo.InvariantCulture) + "]";
            foreach (var x in FlattenSettings(child, prefix + "." + name)) yield return x;
        }
    }
}