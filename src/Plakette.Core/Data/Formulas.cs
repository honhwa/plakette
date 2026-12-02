// SPDX-License-Identifier: MIT
namespace Plakette.Core.Data;

/// <summary>Ergebnis der Prüfung einer Formel.</summary>
/// <param name="Error">Syntaxfehler oder unbekannter Name in der Sprache der Oberfläche; null = gültig.</param>
/// <param name="ReferencedNames">Verwendete Datenquellen (für Abhängigkeitsgraph und Zyklenprüfung).</param>
public sealed record FormulaCheck(string? Error, IReadOnlyList<string> ReferencedNames)
{
    /// <summary>Keine Fehler.</summary>
    public bool IsValid => Error is null;
}

/// <summary>Ergebnis der Auswertung einer Formel.</summary>
/// <param name="Value">Wert als Text; null bei einem Fehler.</param>
/// <param name="Error">Fehler in der Sprache der Oberfläche; null = gelungen.</param>
public sealed record FormulaResult(string? Value, string? Error);

/// <summary>
/// Formeln (E10) wie in einer Tabellenkalkulation, ohne Ausführung von Code und mit Zeitlimit: Einstieg für
/// <see cref="FormulaFunction"/>, Bedingungen (<see cref="Model.LabelCondition.Formula"/>) und Aktionsbedingungen.
/// B8 baut die Engine und setzt sie mit <see cref="FormulaEngines.Use"/>.
/// </summary>
public interface IFormulaEngine
{
    /// <summary>Prüft eine Formel gegen die bekannten Namen der Datenquellen.</summary>
    FormulaCheck Check(string expression, IReadOnlyCollection<string> knownNames);

    /// <summary>Wertet eine Formel mit den Werten eines Etiketts aus; bricht bei <paramref name="cancellationToken"/> bzw. dem Zeitlimit ab.</summary>
    FormulaResult Evaluate(string expression, IReadOnlyDictionary<string, string> values, CancellationToken cancellationToken);
}

/// <summary>Skriptsprache einer fremden Vorlage.</summary>
public enum ScriptLanguage
{
    /// <summary>VBScript.</summary>
    VbScript,
    /// <summary>Python.</summary>
    Python,
    /// <summary>Andere.</summary>
    Other,
}

/// <summary>Ergebnis einer Übersetzung eines Skripts in eine Formel.</summary>
/// <param name="Formula">Die Formel; null, wenn sich das Skript nicht übersetzen lässt.</param>
/// <param name="ReasonCode">Warum nicht (fester Code für den Import-Bericht, z. B. „script.loop“); null bei Erfolg.</param>
public sealed record ScriptTranslation(string? Formula, string? ReasonCode)
{
    /// <summary>Übersetzt.</summary>
    public bool Success => Formula is not null;
}

/// <summary>
/// Übersetzt einfache Ausdrücke fremder Skriptsprachen in Formeln (für Import-Module, E12). Skripte werden nie ausgeführt.
/// B8 liefert die Übersetzung zusammen mit der Engine.
/// </summary>
public interface IScriptTranslator
{
    /// <summary>Übersetzt <paramref name="script"/>; Datenquellen bleiben beim Namen.</summary>
    ScriptTranslation Translate(string script, ScriptLanguage language);
}

/// <summary>
/// Die Formel-Engine des Programms: standardmäßig die eingebaute <see cref="FormulaEngine"/> mit
/// <see cref="ScriptTranslator"/>; mit <c>Use(null, null)</c> keine (dann gelten Formeln als „noch nicht ausgewertet“).
/// </summary>
public static class FormulaEngines
{
    private static IFormulaEngine? s_engine = FormulaEngine.Instance;
    private static IScriptTranslator? s_translator = ScriptTranslator.Instance;

    /// <summary>Die Engine; null = keine.</summary>
    public static IFormulaEngine? Current => Volatile.Read(ref s_engine);

    /// <summary>Die Übersetzung von Skripten; null = keine (Import meldet Skripte als nicht übernommen).</summary>
    public static IScriptTranslator? Translator => Volatile.Read(ref s_translator);

    /// <summary>Setzt Engine und Übersetzung (App-Start, Tests).</summary>
    public static void Use(IFormulaEngine? engine, IScriptTranslator? translator)
    {
        Volatile.Write(ref s_engine, engine);
        Volatile.Write(ref s_translator, translator);
    }
}
