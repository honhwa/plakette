// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Runtime.ExceptionServices;
using Plakette.Core.Data;
using Plakette.Core.Forms;
using Plakette.Core.Model;
using Plakette.Core.Production;
using Plakette.Core.Rendering.Images;
using static Plakette.Tests.Data.DataTestSupport;

namespace Plakette.Tests.Data;

/// <summary>
/// Extrem lange oder verschachtelte Formeln, Datenquellen und Skripte aus fremden Dateien: ein Fehler statt eines
/// Stapelüberlaufs. Ohne die Grenzen endet hier der ganze Testprozess – ein Stapelüberlauf lässt sich nicht abfangen.
/// </summary>
public sealed class NestingTests
{
    /// <summary>Übliche Größe eines Threads unter Windows.</summary>
    private const int Usual = 1024;

    /// <summary>Ein kleiner Stapel: .NET hält davon 128 KB für sich zurück.</summary>
    private const int Small = 256;

    private const string TooDeep64 = "Die Formel ist tiefer als 64 Ebenen verschachtelt.";
    private const string TooDeep = "Formeln oder Datenquellen sind zu tief ineinander verschachtelt.";

    private static T OnThread<T>(int kilobytes, Func<T> action)
    {
        T result = default!;
        ExceptionDispatchInfo? error = null;
        var (culture, uiCulture) = (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture);
        var thread = new Thread(() =>
        {
            (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture) = (culture, uiCulture);
            try
            {
                result = action();
            }
            catch (Exception ex)
            {
                error = ExceptionDispatchInfo.Capture(ex);
            }
        }, kilobytes * 1024);
        thread.Start();
        thread.Join();
        error?.Throw();
        return result;
    }

    private static string Chain(string op, int count) => string.Join(op, Enumerable.Repeat("1", count));

    private static string Repeat(string text, int count) => string.Concat(Enumerable.Repeat(text, count));

    private static FormulaResult Evaluate(string expression) =>
        FormulaEngine.Instance.Evaluate(expression, new Dictionary<string, string>(), CancellationToken.None);

    private static LabelDataEngine Formulas(int count, Func<int, string> expression) =>
        Engine(Doc("{f0}", [], [.. Enumerable.Range(0, count).Select(k => new FormulaFunction { Name = "f" + k, Expression = expression(k) })]));

    [Theory]
    [InlineData(Usual)]
    [InlineData(Small)]
    public void Lange_Potenzen_und_Prozente_sind_ein_Fehler(int stack)
    {
        foreach (var expression in new[] { Chain("^", 4900), "1" + new string('%', 9900) })
        {
            var (result, check) = OnThread(stack, () => (Evaluate(expression), FormulaEngine.Instance.Check(expression, [])));
            Assert.Equal(TooDeep64, result.Error);
            Assert.Equal(TooDeep64, check.Error);
        }
    }

    [Theory]
    [InlineData(Usual)]
    [InlineData(Small)]
    public void Lange_Ketten_gelten_weiter(int stack)
    {
        foreach (var (expression, expected) in new[]
        {
            (Chain("&", 4900), new string('1', 4900)),
            (Chain("+", 4900), "4900"),
            (Chain("-", 4900), "-4898"),
            (Chain("*", 4900), "1"),
            (Chain("/", 4900), "1"),
            (Chain("=", 4900), "TRUE"),
        })
        {
            var (result, check) = OnThread(stack, () => (Evaluate(expression), FormulaEngine.Instance.Check(expression, [])));
            Assert.Null(check.Error);
            Assert.Null(result.Error);
            Assert.Equal(expected, result.Value);
        }
    }

    [Theory]
    [InlineData("2 ^ 3 ^ 2", "512")]
    [InlineData("(2 ^ 3) ^ 2", "64")]
    [InlineData("10 - 3 - 2", "5")]
    [InlineData("100 / 10 / 5 * 3", "6")]
    [InlineData("1 + 2 & 3 + 4 = \"37\"", "TRUE")]
    [InlineData("5 > 3 = TRUE", "TRUE")]
    [InlineData("--2", "2")]
    [InlineData("-+-2%", "0,02")]
    [InlineData("200%%", "0,02")]
    [InlineData("-(50%)%", "-0,005")]
    [InlineData("1/3 + 1/3 + 1/3", "0,9999999999999999999999999999")]
    public void Reihenfolge_und_Rundung_bleiben(string expression, string expected) => Assert.Equal(expected, Evaluate(expression).Value);

    [Fact]
    public void Von_mehreren_Fehlern_meldet_die_Formel_weiter_den_ersten()
    {
        Assert.Equal("Division durch null.", Evaluate("1 & 1/0 & \"x\" + 1").Error);
        Assert.Equal("„x“ ist keine Zahl.", Evaluate("1 & \"x\" + 1 & 1/0").Error);
        Assert.Equal(["C", "A", "B"], FormulaEngine.Instance.Check("[C] & MAX([A]; [B]) & [C]", ["A", "B", "C"]).ReferencedNames);
    }

    [Fact]
    public void Erlaubte_Tiefe_wird_auf_einem_ueblichen_Stapel_berechnet()
    {
        Assert.Equal("1", OnThread(Usual, () => Evaluate(Chain("^", 65))).Value);
        Assert.Equal("1", OnThread(Usual, () => Evaluate(new string('(', 64) + "1" + new string(')', 64))).Value);
        // Klammern, Prozente und Ketten in jeder Ebene zusammen: der tiefste Baum, den die Grenzen zulassen
        var mixed = new string('(', 60) + "1" + Repeat(")" + new string('%', 60) + "&1", 60);
        Assert.Null(OnThread(Usual, () => Evaluate(mixed)).Error);
    }

    [Theory]
    [InlineData(Usual)]
    [InlineData(Small)]
    public void Lange_Formeln_die_einander_lesen_beenden_das_Programm_nicht(int stack)
    {
        // 200 Formeln mit je 500 Gliedern: Je nach Rechner reicht die Sekunde Rechenzeit oder nicht – beides ist erlaubt
        var (value, error) = OnThread(stack, () =>
        {
            var engine = Formulas(200, k => (k < 199 ? $"[f{k + 1}]" : "1") + Repeat("&1", 500));
            engine.Validate();
            return (engine.Preview("f0", 0, out var problem), problem);
        });
        if (error is null) Assert.Equal(200 * 500 + 1, value!.Length);
        else Assert.True(error.Contains(TooDeep, StringComparison.Ordinal) || error.Contains("zu lange gedauert", StringComparison.Ordinal), error);
    }

    [Theory]
    [InlineData(Usual)]
    [InlineData(Small)]
    public void Tiefe_Formeln_die_einander_lesen_sind_ein_Fehler(int stack)
    {
        var (error, messages) = OnThread(stack, () =>
        {
            var engine = Formulas(250, k => Repeat("(1&", 60) + (k < 249 ? $"[f{k + 1}]" : "1") + new string(')', 60));
            engine.Preview("f0", 0, out var problem);
            return (problem, Messages(engine.Validate()));
        });
        Assert.Contains(TooDeep, error, StringComparison.Ordinal);
        Assert.Contains(messages, m => m.Contains(TooDeep, StringComparison.Ordinal));
    }

    [Fact]
    public void Kette_von_Datenquellen_nennt_die_Verschachtelung_als_Grund()
    {
        string? error = OnThread(Usual, () =>
        {
            Formulas(300, k => k < 299 ? $"[f{k + 1}]" : "1").Preview("f0", 0, out var problem);
            return problem;
        });
        Assert.Contains("Die Datenquellen sind zu tief verschachtelt (mehr als 256 Ebenen).", error, StringComparison.Ordinal);
        Assert.Equal("1", OnThread(Usual, () => Formulas(200, k => k < 199 ? $"[f{k + 1}]" : "1").Preview("f0", 0, out _)));
    }

    [Theory]
    [InlineData(Usual)]
    [InlineData(Small)]
    public void Tief_verschachtelte_Skripte_sind_ein_Syntaxfehler(int stack)
    {
        foreach (var script in new[]
        {
            new string('(', 20_000) + "1" + new string(')', 20_000),
            Repeat("Not ", 50_000) + "1",
            new string('-', 100_000) + "1",
            Chain("^", 50_000),
            Repeat("If a Then\n", 50_000) + "Result = 1\n" + Repeat("End If\n", 50_000),
        })
        {
            Assert.Equal(ScriptTranslator.Reasons.Syntax, OnThread(stack, () => ScriptTranslator.Instance.Translate(script, ScriptLanguage.VbScript)).ReasonCode);
        }
        // Bedingte Ausdrücke in Python; die Summe verdreifacht sich mit jedem Glied und füllte ohne Grenze den Speicher
        foreach (var script in new[] { Repeat("a if b else ", 30_000) + "1", string.Join("+", Enumerable.Repeat("a", 60)) })
            Assert.Equal(ScriptTranslator.Reasons.Syntax, OnThread(stack, () => ScriptTranslator.Instance.Translate("Result.Value = " + script, ScriptLanguage.Python)).ReasonCode);
    }

    [Fact]
    public void Tief_verschachteltes_XML_aus_Dateien_ist_sofort_ein_Fehler()
    {
        // Der Aufwand für den Baum wuchs mit dem Quadrat der Tiefe: Für diese 1,4 MB rechnete Plakette minutenlang
        string deep = Repeat("<a>", 200_000) + "x" + Repeat("</a>", 200_000);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        Assert.Equal(CommandFileFormat.Xml, CommandFiles.Detect("", deep));
        foreach (var format in new[] { CommandFileFormat.Auto, CommandFileFormat.Xml, CommandFileFormat.OracleXml, CommandFileFormat.XmlRecords })
            Assert.Throws<CommandFileException>(() => CommandFiles.Parse(deep, "x.xml", format));
        Assert.Throws<ImageDecodeException>(() => SvgDecoder.Sanitize(System.Text.Encoding.UTF8.GetBytes("<svg xmlns=\"http://www.w3.org/2000/svg\">" + deep + "</svg>")));
        Assert.Equal(deep, FormRun.SoapResult(deep, "M"));
        Assert.InRange(watch.Elapsed.TotalSeconds, 0, 15);
        Assert.Equal(CommandFileFormat.XmlRecords, CommandFiles.Detect("", Repeat("<a>", 400) + "x" + Repeat("</a>", 400)));
    }
}
