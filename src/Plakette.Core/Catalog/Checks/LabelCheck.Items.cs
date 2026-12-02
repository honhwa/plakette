// SPDX-License-Identifier: MIT
using Plakette.Core.Barcodes;
using Plakette.Core.Barcodes.Symbologies;
using Plakette.Core.Data;
using Plakette.Core.Format;
using Plakette.Core.Model;
using Plakette.Core.Rendering;
using Plakette.Core.Resources;

namespace Plakette.Core.Catalog;

// Prüfungen je Objekt: Druckbereich, Schrift, Modul, Ruhezone, Überdeckung, Kontrast, Datensätze
public static partial class LabelCheck
{
    private sealed partial class CheckRun
    {
        private void CheckItems(LabelSetup setup, IReadOnlyList<PlacedItem> placed)
        {
            var area = new DotRect(0, 0, Units.ToDots(setup.WidthMm, _dpi), Units.ToDots(setup.HeightMm, _dpi));
            var printed = placed.Where(p => p.Printed).ToList();
            for (int index = 0; index < printed.Count; index++)
            {
                ct.ThrowIfCancellationRequested();
                var p = printed[index];
                var item = p.Item;
                if (p.Error is { } error)
                {
                    if (_failed.Add(item.Id)) Add(new LabelCheckIssue(IssueSeverity.Error, "check.item.error", Format(Strings.Data_Item_ContentError, Name(item), error), item.Id));
                    continue;
                }
                if (_failed.Contains(item.Id)) continue;
                CheckOutside(item, p.Bounds, area);
                CheckFont(item);
                CheckColor(item);
                if (item is BarcodeItem barcode)
                {
                    CheckModule(barcode);
                    CheckQuietZone(barcode, p, printed, area);
                    CheckContrast(barcode, p, printed, index);
                }
            }
            CheckOverlaps(printed);
        }

        // ---------------- Druckbereich ----------------

        private void CheckOutside(LabelItem item, DotRect bounds, DotRect area)
        {
            if (bounds.IsEmpty) return;
            bool inside = bounds.X >= area.X && bounds.Y >= area.Y && bounds.Right <= area.Right && bounds.Bottom <= area.Bottom;
            if (inside) return;
            bool none = bounds.Right <= area.X || bounds.Bottom <= area.Y || bounds.X >= area.Right || bounds.Y >= area.Bottom;
            var message = Format(none ? CatalogStrings.Catalog_Check_OutsideAll : CatalogStrings.Catalog_Check_OutsidePart, Name(item));
            var issue = new LabelCheckIssue(none ? IssueSeverity.Error : IssueSeverity.Warning, "check.item.outside", message, item.Id);
            // Verschieben, wenn das Objekt hineinpasst, frei liegt (keine relative Position) und nicht in einer Gruppe steckt
            if (bounds.Width <= area.Width && bounds.Height <= area.Height && Movable(item))
            {
                int dx = bounds.X < area.X ? area.X - bounds.X : bounds.Right > area.Right ? area.Right - bounds.Right : 0;
                int dy = bounds.Y < area.Y ? area.Y - bounds.Y : bounds.Bottom > area.Bottom ? area.Bottom - bounds.Bottom : 0;
                issue = issue with { FixText = CatalogStrings.Catalog_Check_FixMoveInside, Fix = MoveFix(item.Id, dx, dy) };
            }
            Add(issue);
        }

        private bool Movable(LabelItem item) =>
            item.RelativeX is null && item.RelativeY is null && document.PrimaryLabel.MainPage.Items.Any(i => ReferenceEquals(i, item));

        private Func<LabelDocument, bool> MoveFix(string id, int dx, int dy)
        {
            double mx = Units.ToMm(dx, _dpi), my = Units.ToMm(dy, _dpi);
            return doc =>
            {
                if (FindItem(doc, id) is not { } target || (dx == 0 && dy == 0)) return false;
                target.X = Math.Round(target.X + mx, 3);
                target.Y = Math.Round(target.Y + my, 3);
                return true;
            };
        }

        // ---------------- Schrift ----------------

        private void CheckFont(LabelItem item)
        {
            double heightMm = item switch
            {
                TextItemBase text => text.FontHeightMm,
                RichTextItem rich => Runs(rich).Select(r => r.FontHeightMm).DefaultIfEmpty(double.NaN).Min(),
                _ => double.NaN,
            };
            if (!double.IsFinite(heightMm)) return;
            int dots = Units.ToDots(heightMm, _dpi);
            if (dots >= MinReadableFontDots) return;
            double minimum = Math.Ceiling(Units.ToMm(MinReadableFontDots, _dpi) * 10 - 1e-9) / 10;
            var id = item.Id;
            Add(new LabelCheckIssue(IssueSeverity.Warning, "check.font.tooSmall",
                Format(CatalogStrings.Catalog_Check_FontTooSmall, Name(item), Mm(heightMm), dots, _dpi, MinReadableFontDots, Mm(minimum)), id)
            {
                FixText = Format(CatalogStrings.Catalog_Check_FixFont, Mm(minimum)),
                Fix = doc =>
                {
                    switch (FindItem(doc, id))
                    {
                        case TextItemBase text when text.FontHeightMm < minimum:
                            text.FontHeightMm = minimum;
                            return true;
                        case RichTextItem rich when Runs(rich).Any(r => r.FontHeightMm < minimum):
                            foreach (var run in Runs(rich).Where(r => r.FontHeightMm < minimum)) run.FontHeightMm = minimum;
                            return true;
                        default:
                            return false;
                    }
                },
            });
        }

        private static IEnumerable<RichTextRun> Runs(RichTextItem rich) =>
            (rich.Paragraphs ?? []).Where(p => p is not null).SelectMany(p => p.Runs ?? []).Where(r => r is not null && r.Text.Length > 0);

        // ---------------- Farbe ----------------

        private void CheckColor(LabelItem item)
        {
            if (item.Color is null || !ShapeStyles.IsLight(item.Color) || item is InverseItem) return;
            var id = item.Id;
            Add(new LabelCheckIssue(IssueSeverity.Warning, "check.contrast.lightColor", Format(CatalogStrings.Catalog_Check_LightColor, Name(item), item.Color), id)
            {
                FixText = CatalogStrings.Catalog_Check_FixBlack,
                Fix = doc =>
                {
                    if (FindItem(doc, id) is not { Color: not null } target) return false;
                    target.Color = null;
                    return true;
                },
            });
        }

        // ---------------- Barcode: Modul ----------------

        private void CheckModule(BarcodeItem barcode)
        {
            double moduleMm = Units.ToMm(barcode.ModuleWidthDots, _dpi);
            if (moduleMm >= MinModuleMm - 1e-9) return;
            int needed = (int)Math.Ceiling(MinModuleMm * Units.DotsPerMm(_dpi) - 1e-9);
            if (needed > BarcodeItem.MaxModuleDots) return;
            var id = barcode.Id;
            Add(new LabelCheckIssue(IssueSeverity.Warning, "check.barcode.module",
                Format(CatalogStrings.Catalog_Check_ModuleTooSmall, Name(barcode), Mm(moduleMm), barcode.ModuleWidthDots, _dpi, Mm(MinModuleMm)), id)
            {
                FixText = Format(CatalogStrings.Catalog_Check_FixModule, needed, Mm(Units.ToMm(needed, _dpi))),
                Fix = doc =>
                {
                    if (FindItem(doc, id) is not BarcodeItem target || target.ModuleWidthDots >= needed) return false;
                    target.ModuleWidthDots = needed;
                    return true;
                },
            });
        }

        // ---------------- Barcode: Ruhezone ----------------

        /// <summary>Die nötige Ruhezone in Punkten je Seite (links, oben, rechts, unten) nach der Drehung; null = keine bekannt.</summary>
        private static (int Left, int Top, int Right, int Bottom)? QuietZone(BarcodeItem barcode, PlacedItem placed)
        {
            if (placed.Drawing is not BarcodeDrawing { Result.Symbol: { } symbol, Layout: { } layout }) return null;
            // Ruhezonen schon im Objekt: dann liegt die Zone innerhalb des Rechtecks
            if (barcode.QuietZones == true) return (0, 0, 0, 0);
            int m = layout.Module;
            int left, right, top, bottom;
            if ((symbol.Shape is SymbolShape.Matrix or SymbolShape.Hexagonal) && BarcodeEncoder.IsTwoDimensional(barcode.Symbology))
            {
                left = right = top = bottom = symbol.QuietAround * m;
            }
            else
            {
                left = symbol.QuietLeft * m;
                right = symbol.QuietRight * m;
                top = bottom = 0;
            }
            if (left + right + top + bottom == 0) return null;
            double angle = barcode.Angle;
            if (Math.Abs(angle - 90) < 1e-6) return (bottom, left, top, right);
            if (Math.Abs(angle - 180) < 1e-6) return (right, bottom, left, top);
            if (Math.Abs(angle - 270) < 1e-6) return (top, right, bottom, left);
            if (angle != 0)
            {
                int all = Math.Max(Math.Max(left, right), Math.Max(top, bottom));
                return (all, all, all, all);
            }
            return (left, top, right, bottom);
        }

        private void CheckQuietZone(BarcodeItem barcode, PlacedItem placed, List<PlacedItem> printed, DotRect area)
        {
            if (QuietZone(barcode, placed) is not { } q) return;
            var b = placed.Bounds;
            var zone = new DotRect(b.X - q.Left, b.Y - q.Top, b.Width + q.Left + q.Right, b.Height + q.Top + q.Bottom);
            string zoneMm = Mm(Units.ToMm(Math.Max(Math.Max(q.Left, q.Right), Math.Max(q.Top, q.Bottom)), _dpi));
            bool outside = zone.X < area.X || zone.Y < area.Y || zone.Right > area.Right || zone.Bottom > area.Bottom;
            if (outside)
            {
                var issue = new LabelCheckIssue(IssueSeverity.Warning, "check.barcode.quietZone", Format(CatalogStrings.Catalog_Check_QuietZoneEdge, Name(barcode), zoneMm), barcode.Id);
                if (zone.Width <= area.Width && zone.Height <= area.Height && Movable(barcode))
                {
                    int dx = zone.X < area.X ? area.X - zone.X : zone.Right > area.Right ? area.Right - zone.Right : 0;
                    int dy = zone.Y < area.Y ? area.Y - zone.Y : zone.Bottom > area.Bottom ? area.Bottom - zone.Bottom : 0;
                    issue = issue with { FixText = CatalogStrings.Catalog_Check_FixQuietZone, Fix = MoveFix(barcode.Id, dx, dy) };
                }
                Add(issue);
            }
            foreach (var other in printed)
            {
                if (ReferenceEquals(other, placed) || other.Item is InverseItem or BarcodeItem || other.Bounds.IsEmpty) continue;
                if (!Intersects(zone, other.Bounds)) continue;
                // UX-021: ein ungefüllter Rahmen um den Barcode (z. B. um das ganze Etikett) liegt mit seinem Strich außerhalb der Ruhezone
                if (InsideFrame(other, zone)) continue;
                Add(new LabelCheckIssue(IssueSeverity.Warning, "check.barcode.quietZone",
                    Format(CatalogStrings.Catalog_Check_QuietZoneObject, Name(barcode), Name(other.Item), zoneMm), barcode.Id));
            }
        }

        /// <summary>Ist <paramref name="other"/> ein ungefüllter, ungedrehter Rahmen, dessen Innenfläche die ganze Zone umschließt?</summary>
        private bool InsideFrame(PlacedItem other, DotRect zone)
        {
            if (other.Item is not RectangleItem { FillStyle: FillStyle.None } frame || !ItemGeometry.IsQuarterTurn(frame.Angle) || frame.Angle % 180 != 0) return false;
            int stroke = Units.ToDots(double.IsFinite(frame.ThicknessMm) ? Math.Max(0, frame.ThicknessMm) : 0, _dpi);
            var inner = new DotRect(other.Bounds.X + stroke, other.Bounds.Y + stroke, other.Bounds.Width - 2 * stroke, other.Bounds.Height - 2 * stroke);
            return zone.X >= inner.X && zone.Y >= inner.Y && zone.Right <= inner.Right && zone.Bottom <= inner.Bottom;
        }

        // ---------------- Barcode: Kontrast ----------------

        private void CheckContrast(BarcodeItem barcode, PlacedItem placed, List<PlacedItem> printed, int index)
        {
            var id = barcode.Id;
            if (barcode.Inverted)
            {
                Add(new LabelCheckIssue(IssueSeverity.Warning, "check.contrast.inverted", Format(CatalogStrings.Catalog_Check_BarcodeInverted, Name(barcode)), id)
                {
                    FixText = CatalogStrings.Catalog_Check_FixNotInverted,
                    Fix = doc =>
                    {
                        if (FindItem(doc, id) is not { Inverted: true } target) return false;
                        target.Inverted = false;
                        return true;
                    },
                });
            }
            for (int i = 0; i < printed.Count; i++)
            {
                if (i == index) continue;
                var other = printed[i];
                if (!Intersects(placed.Bounds, other.Bounds)) continue;
                // Danach gezeichnet und invertierend: schwarz wird weiß über dem Barcode
                if (i > index && (other.Item is InverseItem || other.Item.Inverted))
                    Add(new LabelCheckIssue(IssueSeverity.Warning, "check.contrast.inverse", Format(CatalogStrings.Catalog_Check_InverseOver, Name(barcode), Name(other.Item)), id));
                // Davor gezeichnet und schwarz gefüllt: schwarze Striche auf schwarzem Grund
                else if (i < index && !barcode.Inverted && DarkFill(other.Item))
                    Add(new LabelCheckIssue(IssueSeverity.Warning, "check.contrast.dark", Format(CatalogStrings.Catalog_Check_DarkBackground, Name(barcode), Name(other.Item)), id));
            }
        }

        private static bool DarkFill(LabelItem item) => item switch
        {
            RectangleItem r => r.FillStyle == FillStyle.Solid && !ShapeStyles.IsLight(r.FillColor ?? r.Color),
            EllipseItem e => e.FillStyle == FillStyle.Solid && !ShapeStyles.IsLight(e.FillColor ?? e.Color),
            _ => false,
        };

        // ---------------- Barcodes überdecken sich ----------------

        private void CheckOverlaps(List<PlacedItem> printed)
        {
            var barcodes = printed.Where(p => p.Item is BarcodeItem && p.Error is null && !p.Bounds.IsEmpty).ToList();
            for (int i = 1; i < barcodes.Count; i++)
                for (int j = 0; j < i; j++)
                {
                    if (!Intersects(barcodes[i].Bounds, barcodes[j].Bounds)) continue;
                    Add(new LabelCheckIssue(IssueSeverity.Warning, "check.barcode.overlap",
                        Format(CatalogStrings.Catalog_Check_BarcodeOverlap, Name(barcodes[i].Item), Name(barcodes[j].Item)), barcodes[i].Item.Id));
                }
        }

        private static bool Intersects(DotRect a, DotRect b) =>
            !a.IsEmpty && !b.IsEmpty && a.X < b.Right && b.X < a.Right && a.Y < b.Bottom && b.Y < a.Bottom;

        // ---------------- Alle Datensätze ----------------

        /// <summary>
        /// Prüft jedes Etikett der Datenbanken (höchstens <see cref="LabelCheckOptions.MaxRecords"/>): Ein Inhalt, der für
        /// einzelne Datensätze ungültig ist (Barcode, Platzhalter, Bild), wird einmal je Objekt mit Anzahl und erstem
        /// Datensatz gemeldet.
        /// </summary>
        private void CheckRecords(LabelDataEngine engine)
        {
            if (options.Context?.Databases is not { DrivesQuantity: true } job) return;
            int count = Math.Min(job.LabelCount, Math.Max(1, options.MaxRecords));
            if (count <= 1) return;
            var failures = new Dictionary<string, (int Count, int First, string Message, LabelItem Item)>(StringComparer.Ordinal);
            for (int index = 0; index < count; index++)
            {
                ct.ThrowIfCancellationRequested();
                ResolvedLabel data;
                try { data = engine.Resolve(index); }
                catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { continue; }
                using var arrangement = LabelArrangement.Arrange(document, data, RenderTarget.Print);
                foreach (var p in arrangement.Items)
                {
                    if (!p.Printed || p.Error is not { } error || _failed.Contains(p.Item.Id)) continue;
                    if (failures.TryGetValue(p.Item.Id, out var known)) failures[p.Item.Id] = known with { Count = known.Count + 1 };
                    else failures[p.Item.Id] = (1, index, error, p.Item);
                }
            }
            foreach (var (id, failure) in failures)
                Add(new LabelCheckIssue(IssueSeverity.Error, "check.records.invalid",
                    Format(CatalogStrings.Catalog_Check_RecordsInvalid, Name(failure.Item), failure.Count, count, failure.First + 1, failure.Message), id));
            if (job.LabelCount > count)
                Add(new LabelCheckIssue(IssueSeverity.Warning, "check.records.limit", Format(CatalogStrings.Catalog_Check_RecordsLimit, count, job.LabelCount)));
        }
    }
}
