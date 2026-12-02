// SPDX-License-Identifier: MIT
using System.Collections.Concurrent;
using System.Globalization;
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
        void Walk(FormulaNode n)
        {
            switch (n)
            {
                case ReferenceNode r:
                    if (!names.Contains(r.Name, StringComparer.OrdinalIgnoreCase)) names.Add(r.Name);
                    if (error is null && !knownNames.Contains(r.Name, StringComparer.OrdinalIgnoreCase))
                        error = Format(DataStrings.Data_Formula_UnknownName, r.Name);
                    break;
                case UnaryNode u:
                    Walk(u.Operand);
                    break;
                case BinaryNode b:
                    Walk(b.Left);
                    Walk(b.Right);
                    break;
                case CallNode c:
                    if (error is null && !s_functions.TryGetValue(c.Name, out var function)) error = Format(DataStrings.Data_Formula_UnknownFunction, c.Name);
                    else if (error is null && s_functions.TryGetValue(c.Name, out function) && (c.Arguments.Count < function.Min || c.Arguments.Count > function.Max))
                        error = Format(DataStrings.Data_Formula_ArgumentCount, c.Name, function.Syntax);
                    foreach (var a in c.Arguments) Walk(a);
                    break;
            }
        }
        Walk(node);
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

        public FormulaValue Eval(FormulaNode node)
        {
            if (++_steps > MaxSteps) throw new FormulaAbort(Format(DataStrings.Data_Formula_TooComplex, MaxSteps));
            if ((_steps & 63) == 0) ct.ThrowIfCancellationRequested();
            switch (node)
            {
                case LiteralNode l:
                    return l.Value;
                case ReferenceNode r:
                    if (values.TryGetValue(r.Name, out var value)) return FormulaValue.FromText(value);
                    throw new FormulaError(Format(DataStrings.Data_Formula_UnknownName, r.Name));
                case UnaryNode u:
                    var operand = Number(u.Operand);
                    return FormulaValue.FromNumber(u.Operator switch { '-' => -operand, '%' => operand / 100, _ => operand });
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

        private FormulaValue Binary(BinaryNode b)
        {
            switch (b.Operator)
            {
                case "&":
                    return Text(Concat(Text(b.Left), Text(b.Right)));
                case "=" or "<>" or "<" or ">" or "<=" or ">=":
                    int cmp = Compare(Eval(b.Left), Eval(b.Right));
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
            var left = Eval(b.Left);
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

        public string Text(FormulaNode node)
        {
            var value = Eval(node);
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
