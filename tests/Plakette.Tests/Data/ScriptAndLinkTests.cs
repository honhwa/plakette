// SPDX-License-Identifier: MIT
using Plakette.Core.Data;
using Plakette.Core.Model;
using static Plakette.Tests.Data.DataTestSupport;

namespace Plakette.Tests.Data;

/// <summary>
/// Übersetzung fremder Skripte in Formeln (IScriptTranslator, für den Import B15) und die Variablenfelder für den Import:
/// Maske, aktiv, Wert aus anderer Datenquelle, ZPL je Variable, Aktionen bei Änderung.
/// </summary>
public sealed class ScriptAndLinkTests
{
    private static string Translate(string script, ScriptLanguage language = ScriptLanguage.VbScript)
    {
        var translation = ScriptTranslator.Instance.Translate(script, language);
        Assert.True(translation.Success, translation.ReasonCode);
        return translation.Formula!;
    }

    /// <summary>Übersetzt und wertet die Formel mit Werten aus.</summary>
    private static string Run(string script, ScriptLanguage language = ScriptLanguage.VbScript, params (string Name, string Value)[] values)
    {
        var formula = Translate(script, language);
        var dictionary = values.ToDictionary(v => v.Name, v => v.Value, StringComparer.OrdinalIgnoreCase);
        dictionary[FormulaEngine.JobTimeKey] = Now.ToString("o", System.Globalization.CultureInfo.InvariantCulture);
        var result = FormulaEngine.Instance.Evaluate(formula, dictionary, CancellationToken.None);
        Assert.True(result.Error is null, formula + ": " + result.Error);
        return result.Value!;
    }

    [Fact]
    public void Der_Uebersetzer_ist_eingebaut() => Assert.Same(ScriptTranslator.Instance, FormulaEngines.Translator);

    [Theory]
    [InlineData("Left(Artikel, 2) & \"-\" & Right(Artikel.Value, 2)", "47-11")]
    [InlineData("Result = UCase(Mid(Artikel, 2, 2)) & LCase(\"AB\")", "71ab")]
    [InlineData("Len(Trim(\"  ab  \"))", "2")]
    [InlineData("CStr(CInt(\"7\") + 1)", "8")]
    [InlineData("IIf(Artikel = \"4711\", \"ja\", \"nein\")", "ja")]
    [InlineData("Replace(Artikel, \"1\", \"X\")", "47XX")]
    [InlineData("InStr(Artikel, \"7\")", "2")]
    [InlineData("10 Mod 4 + 7 \\ 2", "5")]
    [InlineData("Format(Date, \"dd.mm.yyyy\")", "28.11.2026")]
    [InlineData("Format(DateAdd(\"d\", 3, Date), \"yyyy-mm-dd\")", "2026-12-01")]
    [InlineData("Format(DateAdd(\"m\", 1, Date), \"mm/yyyy\")", "12/2026")]
    [InlineData("Year(Now) & \"/\" & Month(Date)", "2026/11")]
    [InlineData("\"A\" & vbCrLf & \"B\"", "A\r\nB")]
    public void VBScript_Ausdruecke(string script, string expected) => Assert.Equal(expected, Run(script, ScriptLanguage.VbScript, ("Artikel", "4711")));

    [Fact]
    public void VBScript_If_Then_Else()
    {
        const string block = "If Menge > 10 Then\n  Result = \"groß\"\nElseIf Menge > 5 Then\n  Result = \"mittel\"\nElse\n  Result = \"klein\"\nEnd If";
        Assert.Equal("groß", Run(block, ScriptLanguage.VbScript, ("Menge", "12")));
        Assert.Equal("mittel", Run(block, ScriptLanguage.VbScript, ("Menge", "7")));
        Assert.Equal("klein", Run(block, ScriptLanguage.VbScript, ("Menge", "1")));
        Assert.Equal("x", Run("If A = \"1\" Then Result = \"x\" Else Result = \"y\" ' Kommentar", ScriptLanguage.VbScript, ("A", "1")));
    }

    [Theory]
    [InlineData("Result.Value = Artikel.Value[0:2] + \"-\"", "47-")]
    [InlineData("Result.Value = str(int(Menge.Value) * 2)", "24")]
    [InlineData("Result.Value = \"viel\" if int(Menge.Value) > 10 else \"wenig\"", "viel")]
    [InlineData("Result.Value = Artikel.Value.zfill(6)", "004711")]
    [InlineData("Result.Value = len(Artikel.Value)  # Länge", "4")]
    public void Python_Ausdruecke(string script, string expected) => Assert.Equal(expected, Run(script, ScriptLanguage.Python, ("Artikel", "4711"), ("Menge", "12")));

    [Theory]
    [InlineData("", ScriptLanguage.VbScript, "script.empty")]
    [InlineData("For i = 1 To 3\nNext", ScriptLanguage.VbScript, "script.statement")]
    [InlineData("Set fso = CreateObject(\"Scripting.FileSystemObject\")", ScriptLanguage.VbScript, "script.object")]
    [InlineData("MsgBox(\"x\")", ScriptLanguage.VbScript, "script.object")]
    [InlineData("Result = Geheim(1)", ScriptLanguage.VbScript, "script.function")]
    [InlineData("Result = (1 +", ScriptLanguage.VbScript, "script.syntax")]
    [InlineData("import os", ScriptLanguage.Python, "script.object")]
    [InlineData("x = 1", ScriptLanguage.Other, "script.language")]
    [InlineData("Result = 1\nResult = 2", ScriptLanguage.VbScript, "script.statement")]
    public void Nicht_Uebersetzbares_hat_einen_Grund(string script, ScriptLanguage language, string reason)
    {
        var translation = ScriptTranslator.Instance.Translate(script, language);
        Assert.False(translation.Success);
        Assert.Equal(reason, translation.ReasonCode);
    }

    // ---- Felder der Variablen für den Import ----

    [Fact]
    public void Inhaltsmaske_nach_dem_Auffuellen_vor_dem_Praefix()
    {
        var doc = Doc(new PromptVariable { Name = "Tel", DefaultValue = "0721123", Mask = "(####) ###-###", MaskCharacter = "#", Prefix = "Tel. " });
        Assert.Equal("Tel. (0721) 123", Value(Engine(doc), "Tel"));
        Assert.Equal("AB-CDEF", VariableRules.ApplyMask("ABCDEF", "**-**", '*'));
        doc.Variables[0].MaskCharacter = "##";
        Assert.Contains("Variable „Tel“: Das Maskenzeichen muss genau ein Zeichen sein (ist „##“).", Messages(Engine(doc).Validate()));
    }

    [Fact]
    public void Ausgeschaltete_Variable_ist_leer_und_wird_nicht_abgefragt()
    {
        var doc = Doc(new PromptVariable { Name = "A", Required = true, Enabled = false, DefaultValue = "x" }, new CounterVariable { Name = "N", Enabled = false });
        var engine = Engine(doc);
        Assert.Equal("", Value(engine, "A"));
        Assert.Equal("", Value(engine, "N"));
        Assert.Empty(engine.Validate());
        Assert.Empty(LabelDataEngine.PromptedVariables(doc));
    }

    [Fact]
    public void Wert_aus_anderer_Datenquelle()
    {
        var doc = Doc("{Kopie}", [new PromptVariable { Name = "Artikel", DefaultValue = "4711" }, new PromptVariable { Name = "Kopie", ValueFrom = "Artikel", Prefix = "#", MaxLength = 3 }]);
        var engine = Engine(doc);
        Assert.Equal("#4711", Value(engine, "Kopie"));
        // Regeln gelten für den übernommenen Wert; abgefragt wird nur die Quelle
        Assert.Equal(["Die Eingabe für „Kopie“ hat 4 Zeichen, erlaubt sind höchstens 3."], Messages(engine.Validate()));
        Assert.Equal(["Artikel"], LabelDataEngine.PromptedVariables(doc).Select(v => v.Name));
    }

    [Fact]
    public void Kreis_ueber_verknuepfte_Variablen_ist_ein_Fehler()
    {
        var doc = Doc("{A}", [new PromptVariable { Name = "A", ValueFrom = "B" }, new PromptVariable { Name = "B", ValueFrom = "A" }]);
        var errors = Messages(Engine(doc).Validate());
        Assert.Contains(errors, e => e is "Die Datenquellen hängen im Kreis voneinander ab: A → B → A." or "Die Datenquellen hängen im Kreis voneinander ab: B → A → B.");
    }

    [Fact]
    public void ZPL_je_Variable_gibt_der_Druck_aus_Aktionen_stoeren_nicht()
    {
        // B10: zplBefore/zplAfter schreibt der Druck vor bzw. nach jedes Feld mit der Variablen (ZplWriter.Job.cs)
        var doc = Doc(new PromptVariable { Name = "A", ZplBefore = new CustomCode { Code = "^FX" }, OnChange = [new FormAction { Type = "x" }] });
        Assert.Empty(Engine(doc).Validate());
    }
}
