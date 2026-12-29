// SPDX-License-Identifier: MIT
using System.Collections.Concurrent;
using System.Globalization;
using System.Runtime.CompilerServices;
using Plakette.Core.Data.Formulas;
using Plakette.Core.Resources;

namespace Plakette.Core.Data;

/// <summary>Eine Funktion der Formel-Engine für die Liste im Formeleditor.</summary>
/// <param name="Name">Englischer Name, z. B. „LEFT“.</param>
/// <param name="GermanName">Deutscher Name, z. B. „LINKS“ (beide gelten in jeder Formel).</param>
/// <param name="Category">Gruppe: <c>logical</c>, <c>text</c>, <c>math</c>, <c>date</c>, <c>code</c>.</param>
/// <param name="Syntax">Aufruf mit Argumenten, z. B. „LEFT(text; [count])“.</param>
public sealed record FormulaFunctionInfo(string Name, string GermanName, string Category, string Syntax);

/// <summary>
/// Die Formel-Engine von Plakette (E10, Kapitel 14 W2³): Ausdrücke wie in einer Tabellenkalkulation, englische und
/// deutsche Funktionsnamen, ohne Ausführung von Code, ohne Zugriff auf Dateien, Netz oder Programme. Grenzen: Länge der
/// Formel, Verschachtelungstiefe, Rechenschritte, Länge von Texten und ein Zeitlimit (Standard 1 s, über den Abbruch des
/// Aufrufers).
/// </summary>
/// <remarks>
/// Datenquellen stehen als <c>[Name]</c> oder Name in der Formel; ihre Werte sind Texte und werden bei Bedarf zu
/// Zahlen, Wahrheitswerten oder Datumsangaben. Vergleiche sind numerisch, wenn beide Seiten Zahlen sind, sonst Text ohne
/// Groß-/Kleinschreibung. Ergebnis ist ein Text: Zahlen in der aktuellen Kultur, Wahrheitswerte „TRUE“/„FALSE“, Datum
/// als ISO 8601 (mit <c>TEXT</c> beliebig formatiert). <c>HEUTE()</c>/<c>JETZT()</c> liefern den Zeitpunkt des Auftrags
/// (Wert <c>$jobTime</c> der Daten-Engine).
/// </remarks>
public sealed partial class FormulaEngine : IFormulaEngine
{
    /// <summary>Größte Zahl der Rechenschritte einer Auswertung.</summary>
    public const int MaxSteps = 100_000;

    /// <summary>Größte Länge eines Texts in einer Formel.</summary>
    public const int MaxTextLength = 1_000_000;

    /// <summary>Schlüssel des Auftragszeitpunkts in den Werten (ISO 8601, „o“).</summary>
    public const string JobTimeKey = "$jobTime";

    /// <summary>Die eine Engine.</summary>
    public static FormulaEngine Instance { get; } = new();

    private static readonly ConcurrentDictionary<string, object> s_cache = new(StringComparer.Ordinal);

    /// <summary>Alle Funktionen (für den Formeleditor).</summary>
    public static IReadOnlyList<FormulaFunctionInfo> Functions => s_catalog.Value;

    private static readonly Lazy<IReadOnlyList<FormulaFunctionInfo>> s_catalog = new(() => s_functions!.Values.Distinct()
        .Select(f => new FormulaFunctionInfo(f.Name, f.GermanName, f.Category, f.Syntax))
        .OrderBy(f => f.Category, StringComparer.Ordinal).ThenBy(f => f.Name, StringComparer.Ordinal).ToList());

    /// <summary>Ist ein Formelergebnis „wahr“ (für Bedingungen)? „TRUE“, „WAHR“, eine Zahl ≠ 0; sonst falsch.</summary>
    public static bool IsTrue(string? value) =>
        FormulaValue.FromText(value ?? "").TryBool(CultureInfo.InvariantCulture, out var result) && result;

    /// <inheritdoc/>
    public FormulaCheck Check(string expression, IReadOnlyCollection<string> knownNames)
    {
        ArgumentNullException.ThrowIfNull(knownNames);
        FormulaNode node;
        try
        {
            node = Parse(expression);
        }
        catch (FormulaSyntaxException ex)
        {
            return new FormulaCheck(ex.Message, []);
        }
        var names = new List<string>();
        string? error = null;
        // Ohne Rekursion, in der Reihenfolge der Formel: Lange Ketten sind tiefe Bäume und brächten den Stapel zum Überlaufen
        var pending = new Stack<FormulaNode>();
        pending.Push(node);
        while (pending.TryPop(out var n))
        {
            switch (n)
            {
                case ReferenceNode r:
                    if (!names.Contains(r.Name, StringComparer.OrdinalIgnoreCase)) names.Add(r.Name);
                    if (error is null && !knownNames.Contains(r.Name, StringComparer.OrdinalIgnoreCase))
                        error = Format(DataStrings.Data_Formula_UnknownName, r.Name);
                    break;
                case UnaryNode u:
                    pending.Push(u.Operand);
                    break;
                case BinaryNode b:
                    pending.Push(b.Right);
                    pending.Push(b.Left);
                    break;
                case CallNode c:
                    if (error is null && !s_functions.TryGetValue(c.Name, out var function)) error = Format(DataStrings.Data_Formula_UnknownFunction, c.Name);
                    else if (error is null && s_functions.TryGetValue(c.Name, out function) && (c.Arguments.Count < function.Min || c.Arguments.Count > function.Max))
                        error = Format(DataStrings.Data_Formula_ArgumentCount, c.Name, function.Syntax);
                    for (int i = c.Arguments.Count - 1; i >= 0; i--) pending.Push(c.Arguments[i]);
                    break;
            }
        }
        return new FormulaCheck(error, names);
    }

    /// <inheritdoc/>
    public FormulaResult Evaluate(string expression, IReadOnlyDictionary<string, string> values, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(values);
        FormulaNode node;
        try
        {
            node = Parse(expression);
        }
        catch (FormulaSyntaxException ex)
        {
            return new FormulaResult(null, ex.Message);
        }
        var context = new Evaluation(values, CultureInfo.CurrentCulture, cancellationToken);
        try
        {
            var value = context.Eval(node);
            var text = value.ToText(context.Culture);
            if (text.Length > MaxTextLength) return new FormulaResult(null, Format(DataStrings.Data_Formula_TextTooLong, MaxTextLength));
            return new FormulaResult(text, null);
        }
        catch (FormulaError ex)
        {
            return new FormulaResult(null, ex.Message);
        }
        catch (FormulaAbort ex)
        {
            return new FormulaResult(null, ex.Message);
        }
        catch (OperationCanceledException)
        {
            return new FormulaResult(null, DataStrings.Data_Formula_Timeout);
        }
    }

    private static FormulaNode Parse(string expression)
    {
        var key = expression ?? "";
        if (s_cache.TryGetValue(key, out var cached)) return (FormulaNode)cached;
        var node = FormulaParser.Parse(key);
        if (s_cache.Count < 4096) s_cache[key] = node;
        return node;
    }

    private static string Format(string pattern, params object[] args) => string.Format(CultureInfo.CurrentCulture, pattern, args);

    /// <summary>Fehler bei der Auswertung (fängt <c>WENNFEHLER</c>).</summary>
    private sealed class FormulaError(string message) : Exception(message);

    /// <summary>Abbruch (Zeitlimit, Rechenschritte) – fängt keine Formel.</summary>
    private sealed class FormulaAbort(string message) : Exception(message);

    /// <summary>Eine Auswertung: Werte, Kultur, Abbruch, gezählte Schritte.</summary>
    private sealed class Evaluation(IReadOnlyDictionary<string, string> values, CultureInfo culture, CancellationToken ct)
    {
        private int _steps;

        public CultureInfo Culture { get; } = culture;

        public DateTime Now
        {
            get
            {
                if (values.TryGetValue(JobTimeKey, out var text) && DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var time))
                    return time.DateTime;
                return DateTime.Now;
            }
        }

        private void Step()
        {
            if (++_steps > MaxSteps) throw new FormulaAbort(Format(DataStrings.Data_Formula_TooComplex, MaxSteps));
            if ((_steps & 63) == 0) ct.ThrowIfCancellationRequested();
        }

        public FormulaValue Eval(FormulaNode node)
        {
            // Formeln lesen Datenquellen, die wieder Formeln sind: Die Grenzen je Formel genügen dann nicht. Ein Stapelüberlauf
            // beendet den Prozess, deshalb vorher als Fehler melden (keine Formel fängt ihn ab).
            if (!RuntimeHelpers.TryEnsureSufficientExecutionStack()) throw new FormulaAbort(DataStrings.Data_NestingTooDeep);
            Step();
            switch (node)
            {
                case LiteralNode l:
                    return l.Value;
                case ReferenceNode r:
                    if (values.TryGetValue(r.Name, out var value)) return FormulaValue.FromText(value);
                    throw new FormulaError(Format(DataStrings.Data_Formula_UnknownName, r.Name));
                case UnaryNode u:
                    return Unary(u);
                case BinaryNode b:
                    return Binary(b);
                case CallNode c:
                    if (!s_functions.TryGetValue(c.Name, out var function)) throw new FormulaError(Format(DataStrings.Data_Formula_UnknownFunction, c.Name));
                    if (c.Arguments.Count < function.Min || c.Arguments.Count > function.Max)
                        throw new FormulaError(Format(DataStrings.Data_Formula_ArgumentCount, c.Name, function.Syntax));
                    return function.Impl(this, c.Arguments);
                default:
                    throw new FormulaError(DataStrings.Data_Formula_Empty);
            }
        }

        /// <summary>Vorzeichen und Prozent; mehrere hintereinander in einer Schleife von innen nach außen.</summary>
        private FormulaValue Unary(UnaryNode u)
        {
            var operators = new Stack<char>();
            operators.Push(u.Operator);
            while (u.Operand is UnaryNode inner)
            {
                Step();
                operators.Push(inner.Operator);
                u = inner;
            }
            var value = Number(u.Operand);
            foreach (char op in operators) value = op switch { '-' => -value, '%' => value / 100, _ => value };
            return FormulaValue.FromNumber(value);
        }

        /// <summary>
        /// Eine Kette von Operatoren: 1 &amp; 2 &amp; 3 … liegt als ((1 &amp; 2) &amp; 3) … im Baum. Die linke Seite läuft deshalb in einer
        /// Schleife; Reihenfolge, Zahl der Schritte und Ergebnis sind dieselben wie bei der Rekursion.
        /// </summary>
        private FormulaValue Binary(BinaryNode b)
        {
            var chain = new Stack<BinaryNode>();
            chain.Push(b);
            while (b.Left is BinaryNode inner)
            {
                Step();
                chain.Push(inner);
                b = inner;
            }
            var value = Eval(b.Left);
            foreach (var next in chain) value = Apply(next, value);
            return value;
        }

        /// <summary>Wendet den Operator auf den Wert der linken Seite an und wertet die rechte aus.</summary>
        private FormulaValue Apply(BinaryNode b, FormulaValue left)
        {
            switch (b.Operator)
            {
                case "&":
                    return Text(Concat(AsText(left), Text(b.Right)));
                case "=" or "<>" or "<" or ">" or "<=" or ">=":
                    int cmp = Compare(left, Eval(b.Right));
                    return FormulaValue.FromBool(b.Operator switch
                    {
                        "=" => cmp == 0,
                        "<>" => cmp != 0,
                        "<" => cmp < 0,
                        ">" => cmp > 0,
                        "<=" => cmp <= 0,
                        _ => cmp >= 0,
                    });
            }
            var right = Eval(b.Right);
            // Datum ± Tage, Datum − Datum = Tage
            if (left.Kind == FormulaKind.Date && b.Operator is "+" or "-" && right.Kind != FormulaKind.Date)
                return FormulaValue.FromDate(AddDays(left.Date, b.Operator == "+" ? ToNumber(right) : -ToNumber(right)));
            if (left.Kind == FormulaKind.Date && right.Kind == FormulaKind.Date && b.Operator == "-")
                return FormulaValue.FromNumber((decimal)(left.Date - right.Date).TotalDays);
            decimal x = ToNumber(left), y = ToNumber(right);
            try
            {
                return FormulaValue.FromNumber(b.Operator switch
                {
                    "+" => x + y,
                    "-" => x - y,
                    "*" => x * y,
                    "/" => y == 0 ? throw new FormulaError(DataStrings.Data_Formula_DivideByZero) : x / y,
                    _ => Power(x, y),
                });
            }
            catch (OverflowException)
            {
                throw new FormulaError(DataStrings.Data_Formula_Overflow);
            }
        }

        private static DateTime AddDays(DateTime date, decimal days)
        {
            try
            {
                return date.AddDays((double)days);
            }
            catch (ArgumentOutOfRangeException)
            {
                throw new FormulaError(DataStrings.Data_Formula_DateOutOfRange);
            }
        }

        private static decimal Power(decimal x, decimal y)
        {
            double result = Math.Pow((double)x, (double)y);
            if (double.IsNaN(result) || double.IsInfinity(result) || Math.Abs(result) > (double)decimal.MaxValue) throw new FormulaError(DataStrings.Data_Formula_Overflow);
            return (decimal)result;
        }

        /// <summary>Vergleich: numerisch, wenn beide Seiten Zahlen sind; Datum mit Datum; sonst Text ohne Groß-/Kleinschreibung.</summary>
        public int Compare(FormulaValue a, FormulaValue b)
        {
            if (a.IsError) throw new FormulaError(a.Text);
            if (b.IsError) throw new FormulaError(b.Text);
            if (a.Kind == FormulaKind.Date && b.TryDate(Culture, out var bd)) return a.Date.CompareTo(bd);
            if (b.Kind == FormulaKind.Date && a.TryDate(Culture, out var ad)) return ad.CompareTo(b.Date);
            bool aNumeric = a.Kind is FormulaKind.Number or FormulaKind.Bool || (a.Kind == FormulaKind.Text && a.Text.Trim().Length > 0);
            bool bNumeric = b.Kind is FormulaKind.Number or FormulaKind.Bool || (b.Kind == FormulaKind.Text && b.Text.Trim().Length > 0);
            if (aNumeric && bNumeric && a.TryNumber(Culture, out var x) && b.TryNumber(Culture, out var y)) return x.CompareTo(y);
            return string.Compare(a.ToText(Culture), b.ToText(Culture), StringComparison.OrdinalIgnoreCase);
        }

        public decimal ToNumber(FormulaValue value)
        {
            if (value.IsError) throw new FormulaError(value.Text);
            if (value.TryNumber(Culture, out var number)) return number;
            throw new FormulaError(Format(DataStrings.Data_Formula_NotANumber, value.ToText(Culture)));
        }

        public decimal Number(FormulaNode node) => ToNumber(Eval(node));

        public int Integer(FormulaNode node)
        {
            var n = Math.Truncate(Number(node));
            if (n is < int.MinValue or > int.MaxValue) throw new FormulaError(DataStrings.Data_Formula_Overflow);
            return (int)n;
        }

        public string Text(FormulaNode node) => AsText(Eval(node));

        private string AsText(FormulaValue value)
        {
            if (value.IsError) throw new FormulaError(value.Text);
            return value.ToText(Culture);
        }

        public bool Bool(FormulaNode node)
        {
            var value = Eval(node);
            if (value.IsError) throw new FormulaError(value.Text);
            if (value.TryBool(Culture, out var result)) return result;
            throw new FormulaError(Format(DataStrings.Data_Formula_NotABoolean, value.ToText(Culture)));
        }

        public DateTime Date(FormulaNode node)
        {
            var value = Eval(node);
            if (value.IsError) throw new FormulaError(value.Text);
            if (value.TryDate(Culture, out var date)) return date;
            throw new FormulaError(Format(DataStrings.Data_Formula_NotADate, value.ToText(Culture)));
        }

        public static FormulaValue Text(string text) =>
            text.Length > MaxTextLength ? throw new FormulaAbort(Format(DataStrings.Data_Formula_TextTooLong, MaxTextLength)) : FormulaValue.FromText(text);

        public static string Concat(string a, string b) =>
            (long)a.Length + b.Length > MaxTextLength ? throw new FormulaAbort(Format(DataStrings.Data_Formula_TextTooLong, MaxTextLength)) : a + b;

        /// <summary>Wertet aus und fängt einen Fehler der Formel (nicht den Abbruch).</summary>
        public FormulaValue TryEval(FormulaNode node)
        {
            try
            {
                var value = Eval(node);
                return value;
            }
            catch (FormulaError ex)
            {
                return FormulaValue.Fail(ex.Message);
            }
        }

        public static FormulaError Invalid(string function) => new(Format(DataStrings.Data_Formula_ArgumentInvalid, function));
    }
}
