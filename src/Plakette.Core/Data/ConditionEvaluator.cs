// SPDX-License-Identifier: MIT
using Plakette.Core.Model;
using Plakette.Core.Resources;

namespace Plakette.Core.Data;

/// <summary>Wertet eine <see cref="LabelCondition"/> mit den Werten eines Etiketts aus.</summary>
public static class ConditionEvaluator
{
    /// <summary>
    /// Ist die Bedingung erfüllt? Beide Seiten werden mit <paramref name="data"/> eingesetzt und als Text verglichen (ordinal,
    /// mit <see cref="LabelCondition.IgnoreCase"/> ohne Groß-/Kleinschreibung); eine Formel (<see cref="LabelCondition.Formula"/>)
    /// wertet die Formel-Engine aus. Fehler (Platzhalter, Formel) stehen in
    /// <paramref name="error"/>; das Ergebnis ist dann true, damit nichts still wegfällt – der Aufrufer meldet den Fehler.
    /// </summary>
    public static bool Evaluate(LabelCondition? condition, ResolvedLabel data, out string? error)
    {
        ArgumentNullException.ThrowIfNull(data);
        error = null;
        if (condition is null) return true;
        if (condition.Formula is not null)
        {
            // Formel (E10): wahr bei „TRUE“/„WAHR“ oder einer Zahl ungleich 0; ohne Engine „noch nicht ausgewertet“
            if (FormulaEngines.Current is not { } engine)
            {
                error = Strings.Data_Condition_FormulaNotYetSupported;
                return true;
            }
            using var timeout = new CancellationTokenSource(DataEngineOptions.Default.FormulaTimeout);
            var result = engine.Evaluate(condition.Formula, data.Values, timeout.Token);
            if (result.Error is not null)
            {
                error = result.Error;
                return true;
            }
            return FormulaEngine.IsTrue(result.Value);
        }
        string left, right;
        try
        {
            left = Template.Parse(condition.Left).Render(data.Values);
            right = Template.Parse(condition.Right).Render(data.Values);
        }
        catch (TemplateException ex)
        {
            error = ex.Message;
            return true;
        }
        var comparison = condition.IgnoreCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        return condition.Operator switch
        {
            ConditionOperator.Equal => string.Equals(left, right, comparison),
            ConditionOperator.NotEqual => !string.Equals(left, right, comparison),
            ConditionOperator.Empty => left.Length == 0,
            ConditionOperator.NotEmpty => left.Length > 0,
            ConditionOperator.Contains => left.Contains(right, comparison),
            ConditionOperator.NotContains => !left.Contains(right, comparison),
            _ => Unknown(out error),
        };
    }

    private static bool Unknown(out string error)
    {
        error = Strings.Data_Condition_OperatorUnknown;
        return true;
    }
}
