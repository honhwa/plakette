// SPDX-License-Identifier: MIT
using Avalonia.Controls;
using Plakette.Core.Model;
using Plakette.Core.Resources;

namespace Plakette.UI.Designer;

/// <summary>
/// B1-Nachtrag (UI-192, UI-194, UI-335, UI-349, OB-170, OB-181 … OB-184, SE-074, NL-022, IC-434): Karte „Bedingung“ für jedes
/// Objekt (zeigen und drucken nur, wenn der Vergleich bzw. die Formel zutrifft) und das Feld „Beschreibung“. Modell, Datei und
/// Auswertung (<see cref="Core.Data.ConditionEvaluator"/>, <c>LabelArrangement</c>) gab es schon; hier die Oberfläche.
/// </summary>
internal sealed partial class PropertyPanel
{
    /// <summary>Beschreibung des Objekts (freier Text, wird nicht gedruckt).</summary>
    private Control ItemDescription(LabelItem item) =>
        Add(new TextField(_context, DesignerStrings.Designer_Props_Description, "description:" + item.Id, () => item.Description,
            v => { item.Description = v; return null; }, multiline: true)).View;

    /// <summary>Die Karte „Bedingung“: an/aus, dann Wert, Vergleich, Vergleichswert, Groß-/Kleinschreibung oder eine Formel.</summary>
    private void BuildItemCondition(LabelItem item)
    {
        var conditional = Add(new CheckField(_context, DesignerStrings.Designer_Props_Condition, () => item.Condition is not null,
            v => item.Condition = v ? item.Condition ?? new LabelCondition() : null, rebuild: true));
        var rows = new List<Control> { conditional.View };
        if (item.Condition is { } condition)
        {
            rows.Add(Add(new TextField(_context, DesignerStrings.Designer_Props_ConditionFormula, "condition-formula:" + item.Id, () => condition.Formula ?? "",
                v => { condition.Formula = string.IsNullOrWhiteSpace(v) ? null : v.Trim(); return null; })).View);
            // Eine Formel geht vor dem Vergleich (ConditionEvaluator); beide bleiben sichtbar
            {
                rows.Add(Add(new TextField(_context, ArrangeStrings.Arrange_Condition_Left, "condition-left:" + item.Id, () => condition.Left,
                    v => { condition.Left = v; return null; }, placeholder: Core.Data.Template.Placeholder(DesignerStrings.Designer_Props_Name))).View);
                rows.Add(Add(new ChoiceField<ConditionOperator>(_context, ArrangeStrings.Arrange_Condition_Operator,
                [
                    (ArrangeStrings.Arrange_Op_Equal, ConditionOperator.Equal), (ArrangeStrings.Arrange_Op_NotEqual, ConditionOperator.NotEqual),
                    (ArrangeStrings.Arrange_Op_Empty, ConditionOperator.Empty), (ArrangeStrings.Arrange_Op_NotEmpty, ConditionOperator.NotEmpty),
                    (ArrangeStrings.Arrange_Op_Contains, ConditionOperator.Contains), (ArrangeStrings.Arrange_Op_NotContains, ConditionOperator.NotContains),
                ], () => condition.Operator, v => condition.Operator = v, rebuild: true)).View);
                if (condition.Operator is not (ConditionOperator.Empty or ConditionOperator.NotEmpty))
                    rows.Add(Add(new TextField(_context, ArrangeStrings.Arrange_Condition_Right, "condition-right:" + item.Id, () => condition.Right,
                        v => { condition.Right = v; return null; })).View);
                rows.Add(Add(new CheckField(_context, ArrangeStrings.Arrange_Condition_IgnoreCase, () => condition.IgnoreCase, v => condition.IgnoreCase = v)).View);
            }
        }
        rows.Add(FieldLayout.Caption(DesignerStrings.Designer_Props_ConditionHint));
        AddCard(DesignerStrings.Designer_Props_ConditionCard, rows.ToArray());
    }
}
