// SPDX-License-Identifier: MIT
using Plakette.Core.Rendering;

namespace Plakette.Core.Data;

/// <summary>
/// Was die Daten-Engine schon auswertet. Wie bei <see cref="RenderSupport"/>: jede Eigenschaft einer Variablen, die hier
/// nicht eingetragen ist, muss ihren Standardwert haben, sonst meldet <see cref="LabelDataEngine.Validate()"/> „wird in dieser
/// Version noch nicht ausgewertet“, sobald ein Inhalt die Variable verwendet. Eigenschaften, die nur die Abfrage in der
/// Oberfläche betreffen (Reihenfolge, letzten Wert merken), ändern den gedruckten Wert nicht und gelten als ausgewertet.
/// Seit B8 wertet die Engine alle Variablenarten mit allen Eigenschaften aus; Funktionsarten stehen in
/// <see cref="FunctionEvaluators"/>, Datenbankfelder wertet B9 aus, <c>zplBefore</c>/<c>zplAfter</c> gibt der Druck (B10) aus. Eine neue Eigenschaft im Modell ist hier von selbst
/// „noch nicht ausgewertet“, bis ihr Baustein sie einträgt (ein Eintrag je Zeile).
/// </summary>
internal static class DataSupport
{
    private static readonly string[] s_common = [
        "name",
        "description",
        "sampleValue",
        "rememberLastValue",
        "allowed",
        "customCharacters",
        "maxLength",
        "minLength",
        "fixedLength",
        "minimum",
        "maximum",
        "prefix",
        "suffix",
        "padding",
        "padCharacter",
        "multiline",
        "culture",
        "mask",
        "maskCharacter",
        "enabled",
        "valueFrom",
        "onChange",
        // B10: eigene ZPL vor/nach jedem Feld, das die Variable verwendet (ZplWriter.Job.cs)
        "zplBefore",
        "zplAfter",
    ];

    private static readonly Dictionary<Type, string[]> s_variables = new()
    {
        [typeof(PromptVariable)] = [
            "prompt",
            "defaultValue",
            "required",
            "askAtPrint",
            "promptOrder",
            "dataType",
            "inputFormat",
            "outputFormat",
            "inputNumberFormat",
            "outputNumberFormat",
            "choices",
            "choicesOnly",
            // B17: der gelesene Wert kommt wie eine Eingabe (Seite Drucken, Befehlszeile)
            "serialInput",
        ],
        [typeof(CounterVariable)] = [
            "start",
            "startText",
            "step",
            "repeatEach",
            "digits",
            "promptForStart",
            "mode",
            "rolloverAtLimits",
            "resetOnChangeOf",
            "dateReset",
            "printerCounter",
        ],
        [typeof(DateTimeVariable)] = [
            "format",
            "kind",
            "offsetDays",
            "offsetMonths",
            "offsetYears",
            "offsetHours",
            "offsetMinutes",
            "offsetSeconds",
            "printerClock",
            "timeZone",
        ],
        [typeof(ConstantVariable)] = ["value"],
        [typeof(SpecialVariable)] = ["value"],
        [typeof(GlobalVariableReference)] = ["globalName"],
    };

    /// <summary>Wertet die Engine die Variablenart aus?</summary>
    public static bool IsSupported(Variable variable) => s_variables.ContainsKey(variable.GetType());

    /// <summary>Die erste Eigenschaft (JSON-Name), die die Engine noch nicht auswertet; null = alles.</summary>
    public static string? FirstUnsupported(Variable variable)
    {
        ArgumentNullException.ThrowIfNull(variable);
        if (!s_variables.TryGetValue(variable.GetType(), out var supported)) return null;
        return RenderSupport.FirstUnsupported(variable, s_common, supported);
    }
}
