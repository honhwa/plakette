// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Text;
using Plakette.Core.Data.Formulas;
using Plakette.Core.Resources;

namespace Plakette.Core.Data;

// Die Funktionen der Formel-Engine (englische und deutsche Namen wie in Tabellenkalkulationen)
public sealed partial class FormulaEngine
{
    private delegate FormulaValue Impl(Evaluation e, IReadOnlyList<FormulaNode> a);

    private sealed record Function(string Name, string GermanName, string Category, int Min, int Max, string Syntax, Impl Impl);

    private static readonly Dictionary<string, Function> s_functions = CreateFunctions();

    private static Dictionary<string, Function> CreateFunctions()
    {
        var map = new Dictionary<string, Function>(StringComparer.OrdinalIgnoreCase);
        void Add(string en, string de, string category, int min, int max, string syntax, Impl impl, params string[] aliases)
        {
            var f = new Function(en, de, category, min, max, syntax, impl);
            map[en] = f;
            map[de] = f;
            foreach (var alias in aliases) map[alias] = f;
        }
        static FormulaValue N(decimal value) => FormulaValue.FromNumber(value);
        static FormulaValue B(bool value) => FormulaValue.FromBool(value);
        static FormulaValue T(string value) => Evaluation.Text(value);
        const int Many = 255;

        // ---- Logik ----
        Add("IF", "WENN", "logical", 2, 3, "IF(test; then; [else])", (e, a) => e.Bool(a[0]) ? e.Eval(a[1]) : a.Count > 2 ? e.Eval(a[2]) : B(false));
        Add("IFS", "WENNS", "logical", 2, Many, "IFS(test1; value1; …)", (e, a) =>
        {
            for (int i = 0; i + 1 < a.Count; i += 2)
                if (e.Bool(a[i])) return e.Eval(a[i + 1]);
            throw Evaluation.Invalid("IFS");
        });
        Add("AND", "UND", "logical", 1, Many, "AND(a; b; …)", (e, a) => B(a.All(e.Bool)));
        Add("OR", "ODER", "logical", 1, Many, "OR(a; b; …)", (e, a) => B(a.Any(e.Bool)));
        Add("XOR", "XODER", "logical", 1, Many, "XOR(a; b; …)", (e, a) => B(a.Count(e.Bool) % 2 == 1));
        Add("NOT", "NICHT", "logical", 1, 1, "NOT(a)", (e, a) => B(!e.Bool(a[0])));
        Add("TRUE", "WAHR", "logical", 0, 0, "TRUE()", (_, _) => B(true));
        Add("FALSE", "FALSCH", "logical", 0, 0, "FALSE()", (_, _) => B(false));
        Add("IFERROR", "WENNFEHLER", "logical", 2, 2, "IFERROR(value; fallback)", (e, a) => e.TryEval(a[0]) is { IsError: false } v ? v : e.Eval(a[1]));
        Add("ISERROR", "ISTFEHLER", "logical", 1, 1, "ISERROR(value)", (e, a) => B(e.TryEval(a[0]).IsError));
        Add("ISBLANK", "ISTLEER", "logical", 1, 1, "ISBLANK(value)", (e, a) => B(e.Text(a[0]).Length == 0));
        Add("ISNUMBER", "ISTZAHL", "logical", 1, 1, "ISNUMBER(value)", (e, a) =>
        {
            var v = e.Eval(a[0]);
            return B(v.Kind == FormulaKind.Number || (v.Kind == FormulaKind.Text && v.Text.Trim().Length > 0 && v.TryNumber(e.Culture, out _)));
        });
        Add("ISTEXT", "ISTTEXT", "logical", 1, 1, "ISTEXT(value)", (e, a) =>
        {
            var v = e.Eval(a[0]);
            return B(v.Kind == FormulaKind.Text && !(v.Text.Trim().Length > 0 && v.TryNumber(e.Culture, out _)));
        });
        Add("ISEVEN", "ISTGERADE", "logical", 1, 1, "ISEVEN(number)", (e, a) => B(Math.Truncate(e.Number(a[0])) % 2 == 0));
        Add("ISODD", "ISTUNGERADE", "logical", 1, 1, "ISODD(number)", (e, a) => B(Math.Truncate(e.Number(a[0])) % 2 != 0));
        Add("SWITCH", "ERSTERWERT", "logical", 3, Many, "SWITCH(value; match1; result1; …; [default])", (e, a) =>
        {
            var value = e.Eval(a[0]);
            int i = 1;
            for (; i + 1 < a.Count; i += 2)
                if (e.Compare(value, e.Eval(a[i])) == 0) return e.Eval(a[i + 1]);
            return i < a.Count ? e.Eval(a[i]) : throw Evaluation.Invalid("SWITCH");
        });

        // ---- Text ----
        Add("LEFT", "LINKS", "text", 1, 2, "LEFT(text; [count])", (e, a) =>
        {
            var s = e.Text(a[0]);
            int n = a.Count > 1 ? e.Integer(a[1]) : 1;
            if (n < 0) throw Evaluation.Invalid("LEFT");
            return T(s[..Math.Min(n, s.Length)]);
        });
        Add("RIGHT", "RECHTS", "text", 1, 2, "RIGHT(text; [count])", (e, a) =>
        {
            var s = e.Text(a[0]);
            int n = a.Count > 1 ? e.Integer(a[1]) : 1;
            if (n < 0) throw Evaluation.Invalid("RIGHT");
            return T(s[(s.Length - Math.Min(n, s.Length))..]);
        });
        Add("MID", "TEIL", "text", 3, 3, "MID(text; start; count)", (e, a) =>
        {
            var s = e.Text(a[0]);
            int start = e.Integer(a[1]), n = e.Integer(a[2]);
            if (start < 1 || n < 0) throw Evaluation.Invalid("MID");
            if (start > s.Length) return T("");
            return T(s.Substring(start - 1, Math.Min(n, s.Length - start + 1)));
        });
        Add("LEN", "LÄNGE", "text", 1, 1, "LEN(text)", (e, a) => N(e.Text(a[0]).Length), "LAENGE");
        Add("TRIM", "GLÄTTEN", "text", 1, 1, "TRIM(text)", (e, a) => T(string.Join(' ', e.Text(a[0]).Split(' ', StringSplitOptions.RemoveEmptyEntries))), "GLAETTEN");
        Add("UPPER", "GROSS", "text", 1, 1, "UPPER(text)", (e, a) => T(e.Text(a[0]).ToUpper(e.Culture)));
        Add("LOWER", "KLEIN", "text", 1, 1, "LOWER(text)", (e, a) => T(e.Text(a[0]).ToLower(e.Culture)));
        Add("PROPER", "GROSS2", "text", 1, 1, "PROPER(text)", (e, a) => T(e.Culture.TextInfo.ToTitleCase(e.Text(a[0]).ToLower(e.Culture))));
        Add("SUBSTITUTE", "WECHSELN", "text", 3, 4, "SUBSTITUTE(text; old; new; [instance])", (e, a) =>
        {
            var s = e.Text(a[0]);
            var old = e.Text(a[1]);
            var replacement = e.Text(a[2]);
            if (old.Length == 0) return T(s);
            if (a.Count < 4)
            {
                long count = (s.Length - s.Replace(old, "", StringComparison.Ordinal).Length) / old.Length;
                if (s.Length + count * (replacement.Length - old.Length) > MaxTextLength) throw Evaluation.Invalid("SUBSTITUTE");
                return T(s.Replace(old, replacement, StringComparison.Ordinal));
            }
            int instance = e.Integer(a[3]);
            if (instance < 1) throw Evaluation.Invalid("SUBSTITUTE");
            int index = -1;
            for (int i = 0; i < instance; i++)
            {
                index = s.IndexOf(old, index + 1, StringComparison.Ordinal);
                if (index < 0) return T(s);
            }
            return T(s[..index] + replacement + s[(index + old.Length)..]);
        });
        Add("REPLACE", "ERSETZEN", "text", 4, 4, "REPLACE(text; start; count; new)", (e, a) =>
        {
            var s = e.Text(a[0]);
            int start = e.Integer(a[1]), n = e.Integer(a[2]);
            if (start < 1 || n < 0) throw Evaluation.Invalid("REPLACE");
            int from = Math.Min(start - 1, s.Length);
            int to = Math.Min(from + n, s.Length);
            return T(Evaluation.Concat(s[..from] + e.Text(a[3]), s[to..]));
        });
        Add("FIND", "FINDEN", "text", 2, 3, "FIND(search; text; [start])", (e, a) => N(Find(e, a, StringComparison.Ordinal, "FIND")));
        Add("SEARCH", "SUCHEN", "text", 2, 3, "SEARCH(search; text; [start])", (e, a) => N(Find(e, a, StringComparison.OrdinalIgnoreCase, "SEARCH")));
        Add("CONCAT", "TEXTKETTE", "text", 1, Many, "CONCAT(text1; text2; …)", (e, a) => T(Join(e, "", a, false)));
        Add("CONCATENATE", "VERKETTEN", "text", 1, Many, "CONCATENATE(text1; text2; …)", (e, a) => T(Join(e, "", a, false)));
        Add("TEXTJOIN", "TEXTVERKETTEN", "text", 3, Many, "TEXTJOIN(separator; ignore_empty; text1; …)", (e, a) =>
            T(Join(e, SpecialCharacters.Decode(e.Text(a[0])), a.Skip(2).ToList(), e.Bool(a[1]))));
        Add("REPT", "WIEDERHOLEN", "text", 2, 2, "REPT(text; count)", (e, a) =>
        {
            var s = e.Text(a[0]);
            int n = e.Integer(a[1]);
            if (n < 0) throw Evaluation.Invalid("REPT");
            if ((long)s.Length * n > MaxTextLength) throw new FormulaAbort(Format(DataStrings.Data_Formula_TextTooLong, MaxTextLength));
            return T(string.Concat(Enumerable.Repeat(s, n)));
        });
        Add("TEXT", "TEXT", "text", 2, 2, "TEXT(value; format)", (e, a) => T(FormatText(e, e.Eval(a[0]), e.Text(a[1]))));
        Add("VALUE", "WERT", "text", 1, 1, "VALUE(text)", (e, a) => N(e.Number(a[0])));
        Add("EXACT", "IDENTISCH", "text", 2, 2, "EXACT(text1; text2)", (e, a) => B(string.Equals(e.Text(a[0]), e.Text(a[1]), StringComparison.Ordinal)));
        Add("CHAR", "ZEICHEN", "text", 1, 1, "CHAR(code)", (e, a) =>
        {
            int code = e.Integer(a[0]);
            if (code is < 1 or > 255) throw Evaluation.Invalid("CHAR");
            return T(((char)code).ToString());
        });
        Add("CODE", "CODE", "text", 1, 1, "CODE(text)", (e, a) =>
        {
            var s = e.Text(a[0]);
            return s.Length == 0 ? throw Evaluation.Invalid("CODE") : N(s[0]);
        });
        Add("UNICHAR", "UNIZEICHEN", "text", 1, 1, "UNICHAR(code)", (e, a) =>
        {
            int code = e.Integer(a[0]);
            if (code < 1 || code > 0x10FFFF || code is >= 0xD800 and <= 0xDFFF) throw Evaluation.Invalid("UNICHAR");
            return T(char.ConvertFromUtf32(code));
        });
        Add("UNICODE", "UNICODE", "text", 1, 1, "UNICODE(text)", (e, a) =>
        {
            var s = e.Text(a[0]);
            return s.Length == 0 ? throw Evaluation.Invalid("UNICODE") : N(char.ConvertToUtf32(s, 0));
        });
        Add("CLEAN", "SÄUBERN", "text", 1, 1, "CLEAN(text)", (e, a) => T(new string(e.Text(a[0]).Where(c => c >= ' ').ToArray())), "SAEUBERN");
        Add("PADLEFT", "LINKSAUFFÜLLEN", "text", 2, 3, "PADLEFT(text; length; [character])", (e, a) => T(Pad(e, a, left: true)), "LINKSAUFFUELLEN");
        Add("PADRIGHT", "RECHTSAUFFÜLLEN", "text", 2, 3, "PADRIGHT(text; length; [character])", (e, a) => T(Pad(e, a, left: false)), "RECHTSAUFFUELLEN");
        Add("SPECIALCHARS", "SONDERZEICHEN", "text", 1, 1, "SPECIALCHARS(text)", (e, a) => T(SpecialCharacters.Decode(e.Text(a[0]))));

        // ---- Mathematik ----
        Add("ABS", "ABS", "math", 1, 1, "ABS(number)", (e, a) => N(Math.Abs(e.Number(a[0]))));
        Add("ROUND", "RUNDEN", "math", 1, 2, "ROUND(number; [digits])", (e, a) => N(Round(e.Number(a[0]), a.Count > 1 ? e.Integer(a[1]) : 0, MidpointRounding.AwayFromZero)));
        Add("ROUNDUP", "AUFRUNDEN", "math", 1, 2, "ROUNDUP(number; [digits])", (e, a) => N(Round(e.Number(a[0]), a.Count > 1 ? e.Integer(a[1]) : 0, MidpointRounding.AwayFromZero, up: true)));
        Add("ROUNDDOWN", "ABRUNDEN", "math", 1, 2, "ROUNDDOWN(number; [digits])", (e, a) => N(Round(e.Number(a[0]), a.Count > 1 ? e.Integer(a[1]) : 0, MidpointRounding.ToZero)));
        Add("INT", "GANZZAHL", "math", 1, 1, "INT(number)", (e, a) => N(Math.Floor(e.Number(a[0]))));
        Add("TRUNC", "KÜRZEN", "math", 1, 2, "TRUNC(number; [digits])", (e, a) => N(Round(e.Number(a[0]), a.Count > 1 ? e.Integer(a[1]) : 0, MidpointRounding.ToZero)), "KUERZEN");
        Add("MOD", "REST", "math", 2, 2, "MOD(number; divisor)", (e, a) =>
        {
            decimal x = e.Number(a[0]), y = e.Number(a[1]);
            if (y == 0) throw new FormulaError(DataStrings.Data_Formula_DivideByZero);
            decimal r = x % y;
            return N(r != 0 && Math.Sign(r) != Math.Sign(y) ? r + y : r);
        });
        Add("QUOTIENT", "QUOTIENT", "math", 2, 2, "QUOTIENT(number; divisor)", (e, a) =>
        {
            decimal y = e.Number(a[1]);
            return y == 0 ? throw new FormulaError(DataStrings.Data_Formula_DivideByZero) : N(Math.Truncate(e.Number(a[0]) / y));
        });
        Add("MIN", "MIN", "math", 1, Many, "MIN(number1; …)", (e, a) => N(a.Select(e.Number).Min()));
        Add("MAX", "MAX", "math", 1, Many, "MAX(number1; …)", (e, a) => N(a.Select(e.Number).Max()));
        Add("SUM", "SUMME", "math", 1, Many, "SUM(number1; …)", (e, a) => N(Checked(() => a.Select(e.Number).Sum())));
        Add("PRODUCT", "PRODUKT", "math", 1, Many, "PRODUCT(number1; …)", (e, a) => N(Checked(() => a.Select(e.Number).Aggregate(1m, (x, y) => x * y))));
        Add("AVERAGE", "MITTELWERT", "math", 1, Many, "AVERAGE(number1; …)", (e, a) => N(Checked(() => a.Select(e.Number).Average())));
        Add("POWER", "POTENZ", "math", 2, 2, "POWER(number; exponent)", (e, a) => N(PowerOf(e.Number(a[0]), e.Number(a[1]))));
        Add("SQRT", "WURZEL", "math", 1, 1, "SQRT(number)", (e, a) =>
        {
            decimal x = e.Number(a[0]);
            return x < 0 ? throw Evaluation.Invalid("SQRT") : N((decimal)Math.Sqrt((double)x));
        });
        Add("SIGN", "VORZEICHEN", "math", 1, 1, "SIGN(number)", (e, a) => N(Math.Sign(e.Number(a[0]))));
        Add("CEILING", "OBERGRENZE", "math", 1, 2, "CEILING(number; [step])", (e, a) => N(Multiple(e.Number(a[0]), a.Count > 1 ? e.Number(a[1]) : 1, up: true)));
        Add("FLOOR", "UNTERGRENZE", "math", 1, 2, "FLOOR(number; [step])", (e, a) => N(Multiple(e.Number(a[0]), a.Count > 1 ? e.Number(a[1]) : 1, up: false)));
        Add("PI", "PI", "math", 0, 0, "PI()", (_, _) => N((decimal)Math.PI));
        Add("DEC2HEX", "DEZINHEX", "math", 1, 2, "DEC2HEX(number; [digits])", (e, a) =>
        {
            decimal x = Math.Truncate(e.Number(a[0]));
            if (x < 0 || x > long.MaxValue) throw Evaluation.Invalid("DEC2HEX");
            var hex = ((long)x).ToString("X", CultureInfo.InvariantCulture);
            return T(a.Count > 1 ? hex.PadLeft(Math.Clamp(e.Integer(a[1]), 0, 64), '0') : hex);
        });
        Add("HEX2DEC", "HEXINDEZ", "math", 1, 1, "HEX2DEC(hex)", (e, a) =>
            long.TryParse(e.Text(a[0]).Trim(), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var v) ? N(v) : throw Evaluation.Invalid("HEX2DEC"));

        // ---- Datum und Uhrzeit ----
        Add("TODAY", "HEUTE", "date", 0, 0, "TODAY()", (e, _) => FormulaValue.FromDate(e.Now.Date));
        Add("NOW", "JETZT", "date", 0, 0, "NOW()", (e, _) => FormulaValue.FromDate(e.Now));
        Add("DATE", "DATUM", "date", 3, 3, "DATE(year; month; day)", (e, a) =>
        {
            try
            {
                return FormulaValue.FromDate(new DateTime(e.Integer(a[0]), 1, 1).AddMonths(e.Integer(a[1]) - 1).AddDays(e.Integer(a[2]) - 1));
            }
            catch (ArgumentOutOfRangeException)
            {
                throw new FormulaError(DataStrings.Data_Formula_DateOutOfRange);
            }
        });
        Add("TIME", "ZEIT", "date", 3, 3, "TIME(hour; minute; second)", (e, a) =>
            N((decimal)new TimeSpan(e.Integer(a[0]), e.Integer(a[1]), e.Integer(a[2])).TotalDays % 1));
        Add("YEAR", "JAHR", "date", 1, 1, "YEAR(date)", (e, a) => N(e.Date(a[0]).Year));
        Add("MONTH", "MONAT", "date", 1, 1, "MONTH(date)", (e, a) => N(e.Date(a[0]).Month));
        Add("DAY", "TAG", "date", 1, 1, "DAY(date)", (e, a) => N(e.Date(a[0]).Day));
        Add("HOUR", "STUNDE", "date", 1, 1, "HOUR(date)", (e, a) => N(e.Date(a[0]).Hour));
        Add("MINUTE", "MINUTE", "date", 1, 1, "MINUTE(date)", (e, a) => N(e.Date(a[0]).Minute));
        Add("SECOND", "SEKUNDE", "date", 1, 1, "SECOND(date)", (e, a) => N(e.Date(a[0]).Second));
        Add("WEEKDAY", "WOCHENTAG", "date", 1, 2, "WEEKDAY(date; [type])", (e, a) =>
        {
            var day = e.Date(a[0]).DayOfWeek;
            int type = a.Count > 1 ? e.Integer(a[1]) : 1;
            return N(type switch
            {
                1 => (int)day + 1,
                2 => DateTimeFormat.WeekdayNumber(day),
                3 => DateTimeFormat.WeekdayNumber(day) - 1,
                _ => throw Evaluation.Invalid("WEEKDAY"),
            });
        });
        Add("ISOWEEKNUM", "ISOKALENDERWOCHE", "date", 1, 1, "ISOWEEKNUM(date)", (e, a) => N(ISOWeek.GetWeekOfYear(e.Date(a[0]))));
        Add("WEEKNUM", "KALENDERWOCHE", "date", 1, 2, "WEEKNUM(date; [type])", (e, a) =>
        {
            var date = e.Date(a[0]);
            int type = a.Count > 1 ? e.Integer(a[1]) : 1;
            if (type == 21) return N(ISOWeek.GetWeekOfYear(date));
            var first = type == 2 ? DayOfWeek.Monday : DayOfWeek.Sunday;
            return N(CultureInfo.InvariantCulture.Calendar.GetWeekOfYear(date, CalendarWeekRule.FirstDay, first));
        });
        Add("DAYOFYEAR", "TAGIMJAHR", "date", 1, 1, "DAYOFYEAR(date)", (e, a) => N(e.Date(a[0]).DayOfYear));
        Add("EDATE", "EDATUM", "date", 2, 2, "EDATE(date; months)", (e, a) => FormulaValue.FromDate(AddMonths(e.Date(a[0]), e.Integer(a[1]))));
        Add("EOMONTH", "MONATSENDE", "date", 2, 2, "EOMONTH(date; months)", (e, a) =>
        {
            var d = AddMonths(e.Date(a[0]), e.Integer(a[1]));
            return FormulaValue.FromDate(new DateTime(d.Year, d.Month, DateTime.DaysInMonth(d.Year, d.Month)));
        });
        Add("DAYS", "TAGE", "date", 2, 2, "DAYS(end; start)", (e, a) => N((decimal)(e.Date(a[0]).Date - e.Date(a[1]).Date).TotalDays));
        Add("DATEVALUE", "DATWERT", "date", 1, 1, "DATEVALUE(text)", (e, a) => FormulaValue.FromDate(e.Date(a[0])));
        Add("ADDDAYS", "TAGEADDIEREN", "date", 2, 2, "ADDDAYS(date; days)", (e, a) =>
        {
            try
            {
                return FormulaValue.FromDate(e.Date(a[0]).AddDays((double)e.Number(a[1])));
            }
            catch (ArgumentOutOfRangeException)
            {
                throw new FormulaError(DataStrings.Data_Formula_DateOutOfRange);
            }
        });

        // ---- Codes und Prüfziffern ----
        Add("CHECKDIGIT", "PRÜFZIFFER", "code", 1, 2, "CHECKDIGIT(digits; [\"gs1\"|\"luhn\"|\"mod11\"|\"mod23\"|\"mod43\"|\"mod103\"|\"iso7064\"])", (e, a) =>
        {
            var s = e.Text(a[0]);
            var method = a.Count > 1 ? e.Text(a[1]).Trim().ToLowerInvariant() : "gs1";
            try
            {
                return T(method switch
                {
                    "gs1" or "mod10" or "ean" or "upc" => CheckDigits.Gs1Mod10(s).ToString(CultureInfo.InvariantCulture),
                    "luhn" => CheckDigits.LuhnMod10(s).ToString(CultureInfo.InvariantCulture),
                    "mod11" => CheckDigits.Mod11(s),
                    "mod23" => CheckDigits.Mod23(s).ToString(),
                    "mod43" or "code39" => CheckDigits.Mod43(s).ToString(),
                    "mod103" or "code128" => CheckDigits.Mod103(s).ToString(CultureInfo.InvariantCulture),
                    "iso7064" or "mod37_2" => CheckDigits.Iso7064Mod37_2(s).ToString(),
                    _ => throw Evaluation.Invalid("CHECKDIGIT"),
                });
            }
            catch (ArgumentException)
            {
                throw Evaluation.Invalid("CHECKDIGIT");
            }
        }, "PRUEFZIFFER");
        Add("ISVALIDCODE", "CODEGÜLTIG", "code", 2, 2, "ISVALIDCODE(\"ean13\"|\"ean8\"|\"upca\"|\"upce\"|\"gtin\"|\"sscc\"|\"itf\"|\"code39\"; code)", (e, a) =>
            CheckDigits.IsValid(e.Text(a[0]), e.Text(a[1])) is { } ok ? B(ok) : throw Evaluation.Invalid("ISVALIDCODE"), "CODEGUELTIG");
        Add("TEXTTOHEX", "TEXTINHEX", "code", 1, 1, "TEXTTOHEX(text)", (e, a) => T(Convert.ToHexString(Encoding.UTF8.GetBytes(e.Text(a[0])))));

        return map;
    }

    private static decimal Checked(Func<decimal> compute)
    {
        try
        {
            return compute();
        }
        catch (OverflowException)
        {
            throw new FormulaError(DataStrings.Data_Formula_Overflow);
        }
    }

    private static decimal PowerOf(decimal x, decimal y)
    {
        double result = Math.Pow((double)x, (double)y);
        if (double.IsNaN(result) || double.IsInfinity(result) || Math.Abs(result) > (double)decimal.MaxValue) throw new FormulaError(DataStrings.Data_Formula_Overflow);
        return (decimal)result;
    }

    private static decimal Round(decimal value, int digits, MidpointRounding mode, bool up = false)
    {
        if (digits is < -28 or > 28) throw Evaluation.Invalid("ROUND");
        if (digits >= 0)
        {
            if (!up) return Math.Round(value, Math.Min(digits, 28), mode);
            decimal factor = Pow10(digits);
            return Math.Sign(value) * Math.Ceiling(Math.Abs(value) * factor) / factor;
        }
        decimal scale = Pow10(-digits);
        decimal scaled = value / scale;
        decimal rounded = up ? Math.Sign(scaled) * Math.Ceiling(Math.Abs(scaled)) : Math.Round(scaled, 0, mode);
        return rounded * scale;
    }

    private static decimal Pow10(int n)
    {
        decimal result = 1;
        for (int i = 0; i < n; i++) result *= 10;
        return result;
    }

    private static decimal Multiple(decimal value, decimal step, bool up)
    {
        if (step == 0) return 0;
        decimal q = value / step;
        return (up ? Math.Ceiling(q) : Math.Floor(q)) * step;
    }

    private static DateTime AddMonths(DateTime date, int months)
    {
        try
        {
            return date.AddMonths(months);
        }
        catch (ArgumentOutOfRangeException)
        {
            throw new FormulaError(DataStrings.Data_Formula_DateOutOfRange);
        }
    }

    private static int Find(Evaluation e, IReadOnlyList<FormulaNode> a, StringComparison comparison, string name)
    {
        var search = e.Text(a[0]);
        var text = e.Text(a[1]);
        int start = a.Count > 2 ? e.Integer(a[2]) : 1;
        if (start < 1 || start > text.Length + 1) throw Evaluation.Invalid(name);
        int index = text.IndexOf(search, start - 1, comparison);
        return index < 0 ? throw Evaluation.Invalid(name) : index + 1;
    }

    private static string Join(Evaluation e, string separator, IReadOnlyList<FormulaNode> parts, bool ignoreEmpty)
    {
        var sb = new StringBuilder();
        bool first = true;
        foreach (var part in parts)
        {
            var text = e.Text(part);
            if (ignoreEmpty && text.Length == 0) continue;
            if (!first) sb.Append(separator);
            sb.Append(text);
            first = false;
            if (sb.Length > MaxTextLength) throw new FormulaAbort(Format(DataStrings.Data_Formula_TextTooLong, MaxTextLength));
        }
        return sb.ToString();
    }

    private static string Pad(Evaluation e, IReadOnlyList<FormulaNode> a, bool left)
    {
        var s = e.Text(a[0]);
        int length = e.Integer(a[1]);
        if (length < 0 || length > MaxTextLength) throw Evaluation.Invalid(left ? "PADLEFT" : "PADRIGHT");
        var pad = a.Count > 2 ? e.Text(a[2]) : " ";
        if (pad.Length != 1) throw Evaluation.Invalid(left ? "PADLEFT" : "PADRIGHT");
        return left ? s.PadLeft(length, pad[0]) : s.PadRight(length, pad[0]);
    }

    /// <summary>
    /// TEXT: ein Datum (oder ein Text, der wie ein Datum aussieht, mit einem Datumsmuster) nach dem Muster von
    /// <see cref="DateTimeFormat"/>, eine Zahl nach einem Zahlenmuster von .NET („0.00“, „#,##0“, „000000“).
    /// </summary>
    private static string FormatText(Evaluation e, FormulaValue value, string format)
    {
        bool dateFormat = format.Any(c => "dMyHhmsJWNt".Contains(c, StringComparison.Ordinal)) && !format.All(c => "0#.,%; ".Contains(c, StringComparison.Ordinal));
        if (value.Kind == FormulaKind.Date || (dateFormat && value.Kind == FormulaKind.Text && value.TryDate(e.Culture, out _)))
        {
            value.TryDate(e.Culture, out var date);
            try
            {
                return DateTimeFormat.Format(new DateTimeOffset(DateTime.SpecifyKind(date, DateTimeKind.Unspecified), TimeSpan.Zero), format, e.Culture);
            }
            catch (FormatException)
            {
                throw Evaluation.Invalid("TEXT");
            }
        }
        if (value.TryNumber(e.Culture, out var number) && !(value.Kind == FormulaKind.Text && value.Text.Trim().Length == 0))
        {
            try
            {
                return number.ToString(format, e.Culture);
            }
            catch (FormatException)
            {
                throw Evaluation.Invalid("TEXT");
            }
        }
        return value.ToText(e.Culture);
    }
}
