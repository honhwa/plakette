// SPDX-License-Identifier: MIT
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Plakette.Core.Format;
using Plakette.Core.Model;
using Plakette.Core.Resources;

namespace Plakette.UI.Designer;

/// <summary>Karten von Ebenen und Anordnung (B2): relative Position, Gruppe, Ebene (E1).</summary>
internal sealed partial class PropertyPanel
{
    /// <summary>Bezug einer Achse in der Karte „Relative Position“.</summary>
    private enum RelativeChoice { Absolute, Label, Object }

    /// <summary>
    /// Relative Position je Achse (UI-492, OB-…): absolut, am Rand des Etiketts (in einer Gruppe: ihres Rahmens) oder an einem
    /// anderen Objekt desselben Behälters, Bezugskante und Abstand. Beim Umstellen bleibt das Objekt, wo es ist.
    /// </summary>
    private void BuildRelative(LabelItem item)
    {
        var place = _session.Find(item);
        if (place is null) return;
        var siblings = place.Container.Where(i => i is not null && !ReferenceEquals(i, item)).Select(i => (_session.DisplayName(i), i.Id)).ToList();
        var rows = new List<Control>();
        foreach (bool horizontal in new[] { true, false })
        {
            RelativeChoice Current()
            {
                var reference = horizontal ? item.RelativeX?.Reference : item.RelativeY?.Reference;
                return reference switch { PositionReference.Label => RelativeChoice.Label, PositionReference.Object => RelativeChoice.Object, _ => RelativeChoice.Absolute };
            }
            bool Far() => horizontal ? item.RelativeX?.Edge == HorizontalEdge.Right : item.RelativeY?.Edge == VerticalEdge.Bottom;
            string? ObjectId() => horizontal ? item.RelativeX?.ObjectId : item.RelativeY?.ObjectId;
            var choices = new List<(string, RelativeChoice)>
            {
                (ArrangeStrings.Arrange_Relative_Absolute, RelativeChoice.Absolute),
                (place.Parent is null ? ArrangeStrings.Arrange_Relative_Label : ArrangeStrings.Arrange_Relative_Group, RelativeChoice.Label),
            };
            if (siblings.Count > 0) choices.Add((ArrangeStrings.Arrange_Relative_Object, RelativeChoice.Object));
            var reference = Add(new ReferenceChoice(_context, horizontal ? ArrangeStrings.Arrange_Relative_Horizontal : ArrangeStrings.Arrange_Relative_Vertical,
                choices, Current, v =>
                {
                    var target = v switch { RelativeChoice.Label => PositionReference.Label, RelativeChoice.Object => PositionReference.Object, _ => (PositionReference?)null };
                    _session.SetRelative(item, horizontal, target, target == PositionReference.Object ? (ObjectId() ?? siblings[0].Id) : null, Far());
                    RequestRebuild();
                }));
            rows.Add(reference.View);
            if (Current() == RelativeChoice.Absolute) continue;
            if (Current() == RelativeChoice.Object)
            {
                var target = Add(new ChoiceField<string>(_context, ArrangeStrings.Arrange_Relative_Target, siblings, () => ObjectId() ?? "", v =>
                {
                    if (horizontal && item.RelativeX is { } rx) rx.ObjectId = v;
                    if (!horizontal && item.RelativeY is { } ry) ry.ObjectId = v;
                }));
                rows.Add(target.View);
            }
            var edges = horizontal
                ? new List<(string, bool)> { (ArrangeStrings.Arrange_Edge_Left, false), (ArrangeStrings.Arrange_Edge_Right, true) }
                : [(ArrangeStrings.Arrange_Edge_Top, false), (ArrangeStrings.Arrange_Edge_Bottom, true)];
            var edge = Add(new ChoiceField<bool>(_context, ArrangeStrings.Arrange_Relative_Edge, edges, Far, v =>
            {
                if (horizontal && item.RelativeX is { } rx) rx.Edge = v ? HorizontalEdge.Right : HorizontalEdge.Left;
                if (!horizontal && item.RelativeY is { } ry) ry.Edge = v ? VerticalEdge.Bottom : VerticalEdge.Top;
            }));
            var offset = Add(new NumberField(_context, ArrangeStrings.Arrange_Relative_Offset, NumberKind.Length, -LabelValidator.MaxPositionMm, LabelValidator.MaxPositionMm,
                () => horizontal ? item.RelativeX?.OffsetMm : item.RelativeY?.OffsetMm, v =>
                {
                    if (horizontal && item.RelativeX is { } rx) rx.OffsetMm = v!.Value;
                    if (!horizontal && item.RelativeY is { } ry) ry.OffsetMm = v!.Value;
                }));
            rows.Add(FieldLayout.Pair(edge.View, offset.View));
        }
        rows.Add(FieldLayout.Caption(ArrangeStrings.Arrange_Relative_Hint));
        AddCard(ArrangeStrings.Arrange_Relative_Card, rows.ToArray());
    }

    /// <summary>Gruppe (IC-418/IC-419): Rahmen (Größe ändern skaliert die Kinder), Anzahl der Kinder, Gruppe betreten und auflösen.</summary>
    private void BuildGroup(GroupItem group)
    {
        var width = Add(new NumberField(_context, DesignerStrings.Designer_Props_Width, NumberKind.Length, LabelValidator.MinSizeMm, LabelValidator.MaxSizeMm,
            () => group.WidthMm, v => ItemSizes.Set(group, v!.Value, null)));
        var height = Add(new NumberField(_context, DesignerStrings.Designer_Props_Height, NumberKind.Length, LabelValidator.MinSizeMm, LabelValidator.MaxSizeMm,
            () => group.HeightMm, v => ItemSizes.Set(group, null, v!.Value)));
        var count = FieldLayout.Caption(string.Format(CultureInfo.CurrentCulture, ArrangeStrings.Arrange_Group_Count, group.Items.Count));
        var enter = new Button { Content = ArrangeStrings.Arrange_Group_Enter, Margin = new Thickness(0, 0, 6, 8) };
        enter.Click += (_, _) =>
        {
            _session.EnterGroup(group);
            if (group.Items.LastOrDefault() is { } top) _session.Select([top.Id]);
        };
        var ungroup = new Button { Content = ArrangeStrings.Arrange_Command_Ungroup, Margin = new Thickness(0, 0, 0, 8) };
        ungroup.Click += (_, _) => _session.UngroupSelection();
        var buttons = new WrapPanel { Orientation = Orientation.Horizontal };
        buttons.Children.Add(enter);
        buttons.Children.Add(ungroup);
        AddCard(DesignerStrings.Designer_Type_Group, FieldLayout.Pair(width.View, height.View), FieldLayout.Caption(ArrangeStrings.Arrange_Group_ScaleHint), count, buttons);
    }

    /// <summary>Farben für Ebenen zur Auswahl (Markierung im Baum und auf der Fläche).</summary>
    private static readonly (string Key, string? Color)[] s_layerColors =
    [
        ("Arrange_Color_None", null), ("Arrange_Color_Red", "#D13438"), ("Arrange_Color_Orange", "#F7630C"), ("Arrange_Color_Yellow", "#FFB900"),
        ("Arrange_Color_Green", "#107C10"), ("Arrange_Color_Blue", "#0078D4"), ("Arrange_Color_Purple", "#8764B8"), ("Arrange_Color_Gray", "#7A7574"),
    ];

    /// <summary>
    /// Eigenschaften einer Ebene (UI-292, E1): Name, Farbe, im Designer sichtbar, gesperrt, nur Entwurf (nie gedruckt) und eine
    /// Druckbedingung (Vergleich mit Platzhaltern).
    /// </summary>
    private void BuildLayer(Layer layer)
    {
        var name = Add(new TextField(_context, DesignerStrings.Designer_Props_Name, "layer-name:" + layer.Id, () => layer.Name,
            v => { layer.Name = v.Trim(); return null; }, placeholder: _session.LayerName(layer)));
        var colors = s_layerColors.Select(c => (ArrangeStrings.ResourceManager.GetString(c.Key, CultureInfo.CurrentUICulture) ?? c.Key, c.Color)).ToList();
        if (layer.Color is { } own && colors.All(c => !string.Equals(c.Color, own, StringComparison.OrdinalIgnoreCase))) colors.Add((own, own));
        var color = Add(new ChoiceField<string?>(_context, ArrangeStrings.Arrange_Props_Color, colors,
            () => colors.FirstOrDefault(c => string.Equals(c.Color, layer.Color, StringComparison.OrdinalIgnoreCase)).Color, v => layer.Color = v, rebuild: true));
        var visible = Add(new CheckField(_context, ArrangeStrings.Arrange_Props_VisibleInDesigner, () => layer.VisibleInDesigner, v => layer.VisibleInDesigner = v));
        var locked = Add(new CheckField(_context, ArrangeStrings.Arrange_Props_LayerLocked, () => layer.Locked, v => layer.Locked = v));
        var design = Add(new CheckField(_context, ArrangeStrings.Arrange_Props_DesignOnly, () => layer.DesignOnly, v => layer.DesignOnly = v));
        int count = _session.Items.Count(i => i is not null && ReferenceEquals(_session.LayerOf(i), layer));
        AddCard(ArrangeStrings.Arrange_Tree_Layer, name.View, color.View, visible.View, locked.View, design.View,
            FieldLayout.Caption(string.Format(CultureInfo.CurrentCulture, ArrangeStrings.Arrange_Layer_Count, count)));

        var conditional = Add(new CheckField(_context, ArrangeStrings.Arrange_Props_Condition, () => layer.PrintCondition is not null,
            v => layer.PrintCondition = v ? layer.PrintCondition ?? new LabelCondition() : null, rebuild: true));
        var rows = new List<Control> { conditional.View };
        if (layer.PrintCondition is { } condition)
        {
            var left = Add(new TextField(_context, ArrangeStrings.Arrange_Condition_Left, "layer-left:" + layer.Id, () => condition.Left,
                v => { condition.Left = v; return null; }, placeholder: Core.Data.Template.Placeholder(DesignerStrings.Designer_Props_Name)));
            var op = Add(new ChoiceField<ConditionOperator>(_context, ArrangeStrings.Arrange_Condition_Operator,
            [
                (ArrangeStrings.Arrange_Op_Equal, ConditionOperator.Equal), (ArrangeStrings.Arrange_Op_NotEqual, ConditionOperator.NotEqual),
                (ArrangeStrings.Arrange_Op_Empty, ConditionOperator.Empty), (ArrangeStrings.Arrange_Op_NotEmpty, ConditionOperator.NotEmpty),
                (ArrangeStrings.Arrange_Op_Contains, ConditionOperator.Contains), (ArrangeStrings.Arrange_Op_NotContains, ConditionOperator.NotContains),
            ], () => condition.Operator, v => condition.Operator = v, rebuild: true));
            rows.Add(left.View);
            rows.Add(op.View);
            if (condition.Operator is not (ConditionOperator.Empty or ConditionOperator.NotEmpty))
                rows.Add(Add(new TextField(_context, ArrangeStrings.Arrange_Condition_Right, "layer-right:" + layer.Id, () => condition.Right,
                    v => { condition.Right = v; return null; })).View);
            rows.Add(Add(new CheckField(_context, ArrangeStrings.Arrange_Condition_IgnoreCase, () => condition.IgnoreCase, v => condition.IgnoreCase = v)).View);
        }
        rows.Add(FieldLayout.Caption(ArrangeStrings.Arrange_Props_ConditionHint));
        AddCard(ArrangeStrings.Arrange_Props_ConditionCard, rows.ToArray());

        var add = new Button { Content = ArrangeStrings.Arrange_Command_NewLayer, Margin = new Thickness(0, 0, 6, 8) };
        add.Click += (_, _) => _session.AddLayer();
        var delete = new Button { Content = ArrangeStrings.Arrange_Command_DeleteLayer, Margin = new Thickness(0, 0, 0, 8), IsEnabled = _session.Layers.Count > 1 };
        delete.Click += (_, _) => _session.DeleteLayer(layer);
        var buttons = new WrapPanel { Orientation = Orientation.Horizontal };
        buttons.Children.Add(add);
        buttons.Children.Add(delete);
        Children.Add(buttons);
    }

    /// <summary>Auswahl des Bezugs; die Änderung macht <c>SetRelative</c> selbst zum Schritt (das Objekt bleibt stehen).</summary>
    private sealed class ReferenceChoice : IPropertyField
    {
        private readonly ComboBox _box;
        private readonly IReadOnlyList<(string Label, RelativeChoice Value)> _choices;
        private readonly Func<RelativeChoice> _get;
        private bool _refreshing;

        public ReferenceChoice(FieldContext context, string label, IReadOnlyList<(string, RelativeChoice)> choices, Func<RelativeChoice> get, Action<RelativeChoice> set)
        {
            _choices = choices;
            _get = get;
            _box = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
            foreach (var (text, _) in choices) _box.Items.Add(new ComboBoxItem { Content = text });
            _box.SelectionChanged += (_, _) =>
            {
                if (_refreshing || _box.SelectedIndex < 0 || _choices[_box.SelectedIndex].Value == _get()) return;
                set(_choices[_box.SelectedIndex].Value);
            };
            Avalonia.Automation.AutomationProperties.SetName(_box, label);
            View = FieldLayout.Labeled(label, _box, null);
            _ = context;
            Refresh();
        }

        /// <inheritdoc/>
        public Control View { get; }

        /// <summary>Die Klappliste (Tests).</summary>
        public ComboBox ComboBox => _box;

        /// <inheritdoc/>
        public void Refresh()
        {
            _refreshing = true;
            try
            {
                var current = _get();
                _box.SelectedIndex = _choices.Select((c, i) => (c, i)).FirstOrDefault(e => e.c.Value == current, (default, -1)).Item2;
            }
            finally { _refreshing = false; }
        }
    }
}
