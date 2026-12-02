// SPDX-License-Identifier: MIT
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Plakette.Core.Format;
using Plakette.Core.Model;
using Plakette.Core.Resources;

namespace Plakette.UI.Designer;

/// <summary>Karten der Arbeitsfläche (B3): Position mit freiem Drehwinkel und Ankerpunkt, gemeinsame Eigenschaften der Mehrfachauswahl.</summary>
internal sealed partial class PropertyPanel
{
    /// <summary>Die Ankerpunkte mit ihren Namen.</summary>
    internal static IReadOnlyList<(string Label, AnchorPoint Value)> AnchorChoices =>
    [
        (CanvasStrings.Canvas_Anchor_TopLeft, AnchorPoint.TopLeft), (CanvasStrings.Canvas_Anchor_TopCenter, AnchorPoint.TopCenter),
        (CanvasStrings.Canvas_Anchor_TopRight, AnchorPoint.TopRight), (CanvasStrings.Canvas_Anchor_MiddleLeft, AnchorPoint.MiddleLeft),
        (CanvasStrings.Canvas_Anchor_Center, AnchorPoint.Center), (CanvasStrings.Canvas_Anchor_MiddleRight, AnchorPoint.MiddleRight),
        (CanvasStrings.Canvas_Anchor_BottomLeft, AnchorPoint.BottomLeft), (CanvasStrings.Canvas_Anchor_BottomCenter, AnchorPoint.BottomCenter),
        (CanvasStrings.Canvas_Anchor_BottomRight, AnchorPoint.BottomRight),
    ];

    /// <summary>
    /// Position eines Objekts (UI-332 ff.): X/Y des Ankerpunkts (bei relativer Position die berechnete Lage; eine Eingabe
    /// verschiebt den Abstand zum Bezug), Drehwinkel als Zahl und Schieberegler (um den Ankerpunkt), Ankerpunkt, Seitenverhältnis,
    /// gesperrt, sichtbar, druckbar und die Ebene.
    /// </summary>
    private void BuildPosition(LabelItem item)
    {
        var x = Add(new NumberField(_context, DesignerStrings.Designer_Props_X, NumberKind.Length, -LabelValidator.MaxPositionMm, LabelValidator.MaxPositionMm,
            () => _session.AnchorPositionMm(item).X, v => DesignerSession.MoveBy(item, v!.Value - _session.AnchorPositionMm(item).X, 0)));
        var y = Add(new NumberField(_context, DesignerStrings.Designer_Props_Y, NumberKind.Length, -LabelValidator.MaxPositionMm, LabelValidator.MaxPositionMm,
            () => _session.AnchorPositionMm(item).Y, v => DesignerSession.MoveBy(item, 0, v!.Value - _session.AnchorPositionMm(item).Y)));
        var angle = Add(new NumberField(_context, CanvasStrings.Canvas_Props_Angle, NumberKind.Decimal, 0, 359.99,
            () => item.Angle, v => item.Angle = ItemGeometry.NormalizeAngle(v!.Value), suffix: "°"));
        var slider = Add(new SliderField(_session, item));
        var anchor = Add(new ChoiceField<AnchorPoint>(_context, CanvasStrings.Canvas_Props_Anchor, AnchorChoices, () => item.Anchor, v =>
        {
            // Der Ankerpunkt wechselt, das Objekt bleibt stehen
            var bounds = _session.ModelBoundsOf(item);
            var (ox, oy) = ItemGeometry.AnchorFraction(item.Anchor);
            var (nx, ny) = ItemGeometry.AnchorFraction(v);
            item.Anchor = v;
            double width = item is GroupItem g ? g.WidthMm : bounds.Width, height = item is GroupItem h ? h.HeightMm : bounds.Height;
            DesignerSession.MoveBy(item, (nx - ox) * width, (ny - oy) * height);
        }));
        var rows = new List<Control> { FieldLayout.Pair(x.View, y.View), FieldLayout.Pair(angle.View, anchor.View), slider.View };
        if (item.RelativeX is not null || item.RelativeY is not null) rows.Insert(1, FieldLayout.Caption(CanvasStrings.Canvas_Props_RelativeHint));
        if (ItemSizes.Width(item) is not null && item is not (LineItem or TextItem))
            rows.Add(Add(new CheckField(_context, CanvasStrings.Canvas_Props_KeepAspect, () => item.KeepAspectRatio, v => item.KeepAspectRatio = v)).View);
        rows.Add(Add(new CheckField(_context, DesignerStrings.Designer_Props_Locked, () => item.Locked, v => item.Locked = v)).View);
        rows.Add(Add(new CheckField(_context, CanvasStrings.Canvas_Props_Visible, () => item.Visible, v => item.Visible = v)).View);
        rows.Add(Add(new CheckField(_context, CanvasStrings.Canvas_Props_Printable, () => item.Printable, v => item.Printable = v)).View);
        if (_session.Layers.Count > 0 && _session.Find(item)?.Parent is null)
        {
            var layers = _session.Layers.Select(l => (_session.LayerName(l), l)).ToList();
            rows.Add(Add(new ChoiceField<Layer>(_context, ArrangeStrings.Arrange_Props_Layer, layers, () => _session.LayerOf(item)!, v =>
            {
                // Auf die neue Ebene, oben auf ihr
                _session.Items.Remove(item);
                item.LayerId = v.Id;
                _session.Items.Add(item);
            })).View);
        }
        AddCard(DesignerStrings.Designer_Props_Position, rows.ToArray());
    }

    /// <summary>
    /// Gemeinsame Eigenschaften der Mehrfachauswahl (IC-427, UI-303): Lage, Drehwinkel, Sperre, Sichtbarkeit, Druck,
    /// Invertieren und bei gleicher Objektart auch deren Schrift. Gleiche Werte stehen im Feld, verschiedene lassen es leer;
    /// eine Eingabe gilt für alle.
    /// </summary>
    private void BuildShared()
    {
        var items = _session.TopmostOfSelection().ToList();
        AddCard(Text(DesignerStrings.Designer_Props_Multiple, _session.Selection.Count), FieldLayout.Caption(DesignerStrings.Designer_Props_MultipleHint));
        if (items.Count == 0)
        {
            Children.Add(FieldLayout.Caption(CanvasStrings.Canvas_Props_NoShared));
            return;
        }
        double? Common(Func<LabelItem, double> get)
        {
            var values = items.Select(get).Distinct().ToList();
            return values.Count == 1 ? values[0] : null;
        }
        string placeholder = CanvasStrings.Canvas_Props_Mixed;
        var x = Add(new NumberField(_context, DesignerStrings.Designer_Props_X, NumberKind.Length, -LabelValidator.MaxPositionMm, LabelValidator.MaxPositionMm,
            () => Common(i => _session.AnchorPositionMm(i).X), v =>
            {
                if (v is { } value) foreach (var i in items) DesignerSession.MoveBy(i, value - _session.AnchorPositionMm(i).X, 0);
            }, optional: true, placeholder: placeholder));
        var y = Add(new NumberField(_context, DesignerStrings.Designer_Props_Y, NumberKind.Length, -LabelValidator.MaxPositionMm, LabelValidator.MaxPositionMm,
            () => Common(i => _session.AnchorPositionMm(i).Y), v =>
            {
                if (v is { } value) foreach (var i in items) DesignerSession.MoveBy(i, 0, value - _session.AnchorPositionMm(i).Y);
            }, optional: true, placeholder: placeholder));
        var angle = Add(new NumberField(_context, CanvasStrings.Canvas_Props_Angle, NumberKind.Decimal, 0, 359.99,
            () => Common(i => i.Angle), v =>
            {
                if (v is { } value) foreach (var i in items) i.Angle = ItemGeometry.NormalizeAngle(value);
            }, optional: true, placeholder: placeholder, suffix: "°"));
        CheckField Flag(string label, Func<LabelItem, bool> get, Action<LabelItem, bool> set) =>
            Add(new CheckField(_context, label, () => items.All(get), v => { foreach (var i in items) set(i, v); }));
        var rows = new List<Control>
        {
            FieldLayout.Pair(x.View, y.View), angle.View,
            Flag(DesignerStrings.Designer_Props_Locked, i => i.Locked, (i, v) => i.Locked = v).View,
            Flag(CanvasStrings.Canvas_Props_Visible, i => i.Visible, (i, v) => i.Visible = v).View,
            Flag(CanvasStrings.Canvas_Props_Printable, i => i.Printable, (i, v) => i.Printable = v).View,
            Flag(DesignerStrings.Designer_Props_Inverted, i => i.Inverted, (i, v) => i.Inverted = v).View,
        };
        AddCard(CanvasStrings.Canvas_Props_Shared, rows.ToArray());

        // Bei gleicher Objektart: deren gemeinsame Eigenschaften (Schrift der Texte, Maße der Flächen)
        if (items.All(i => i is TextItemBase))
        {
            var texts = items.Cast<TextItemBase>().ToList();
            var height = Add(new NumberField(_context, DesignerStrings.Designer_Props_FontHeight, NumberKind.Length, TextItem.MinFontMm, TextItem.MaxFontMm,
                () => texts.Select(t => t.FontHeightMm).Distinct().Count() == 1 ? texts[0].FontHeightMm : null,
                v => { if (v is { } value) foreach (var t in texts) t.FontHeightMm = value; }, optional: true, placeholder: placeholder));
            var font = Add(new ChoiceField<TextFont>(_context, DesignerStrings.Designer_Props_Font,
            [
                (DesignerStrings.Designer_Font_Printer, TextFont.Printer),
                (DesignerStrings.Designer_Font_Graphic, TextFont.Graphic),
            ], () => texts.Select(t => t.Font).Distinct().Count() == 1 ? texts[0].Font : (TextFont)(-1), v => { foreach (var t in texts) t.Font = v; }));
            AddCard(DesignerStrings.Designer_Props_Font, font.View, height.View);
        }
        else if (items.All(i => ItemSizes.Width(i) is not null && i is not (LineItem or TextItem or GroupItem)))
        {
            var width = Add(new NumberField(_context, DesignerStrings.Designer_Props_Width, NumberKind.Length, LabelValidator.MinSizeMm, LabelValidator.MaxSizeMm,
                () => items.Select(i => ItemSizes.Width(i)!.Value).Distinct().Count() == 1 ? ItemSizes.Width(items[0]) : null,
                v => { if (v is { } value) foreach (var i in items) ItemSizes.Set(i, value, null); }, optional: true, placeholder: placeholder));
            var height = Add(new NumberField(_context, DesignerStrings.Designer_Props_Height, NumberKind.Length, LabelValidator.MinSizeMm, LabelValidator.MaxSizeMm,
                () => items.Select(i => ItemSizes.Height(i)!.Value).Distinct().Count() == 1 ? ItemSizes.Height(items[0]) : null,
                v => { if (v is { } value) foreach (var i in items) ItemSizes.Set(i, null, value); }, optional: true, placeholder: placeholder));
            AddCard(DesignerStrings.Designer_Props_Size, FieldLayout.Pair(width.View, height.View));
        }
        else Children.Add(FieldLayout.Caption(CanvasStrings.Canvas_Props_NoShared));
    }

    /// <summary>Schieberegler für den Drehwinkel (0 … 359°): Ziehen ergibt einen Schritt (UI-344).</summary>
    private sealed class SliderField : IPropertyField
    {
        private readonly DesignerSession _session;
        private readonly LabelItem _item;
        private readonly Slider _slider;
        private bool _refreshing;

        public SliderField(DesignerSession session, LabelItem item)
        {
            _session = session;
            _item = item;
            _slider = new Slider { Minimum = 0, Maximum = 359, SmallChange = 1, LargeChange = 15, TickFrequency = 15, Margin = new Thickness(0, -6, 0, 4) };
            Avalonia.Automation.AutomationProperties.SetName(_slider, CanvasStrings.Canvas_Props_AngleSlider);
            ToolTip.SetTip(_slider, CanvasStrings.Canvas_Props_AngleSlider);
            _slider.ValueChanged += (_, e) =>
            {
                if (_refreshing) return;
                _session.SetAngle(_item, Math.Round(e.NewValue));
            };
            _slider.LostFocus += (_, _) => _session.EndMerge();
            View = _slider;
            Refresh();
        }

        /// <inheritdoc/>
        public Control View { get; }

        /// <summary>Der Schieberegler (Tests).</summary>
        public Slider Slider => _slider;

        /// <inheritdoc/>
        public void Refresh()
        {
            _refreshing = true;
            try { _slider.Value = _item.Angle; }
            finally { _refreshing = false; }
        }
    }

    /// <summary>Der Schieberegler des Drehwinkels (Tests).</summary>
    internal Slider? AngleSlider => _fields.OfType<SliderField>().FirstOrDefault()?.Slider;
}
