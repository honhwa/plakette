// SPDX-License-Identifier: MIT
using System.Globalization;

namespace Plakette.Core.Data.Formulas;

/// <summary>Art eines Formelwerts.</summary>
internal enum FormulaKind
{
    Text,
    Number,
    Bool,
    Date,
    Error,
}

/// <summary>
/// Ein Wert einer Formel: Text, Zahl (<see cref="decimal"/>), Wahrheitswert, Datum/Uhrzeit oder Fehler. Werte der
/// Datenquellen sind Texte und werden bei Bedarf umgewandelt (Zahl invariant oder in der Kultur, „WAHR“/„TRUE“, Datum).
/// </summary>
internal readonly record struct FormulaValue(FormulaKind Kind, string Text, decimal Number, bool Bool, DateTime Date)
{
    public static readonly FormulaValue Empty = FromText("");

    public static FormulaValue FromText(string text) => new(FormulaKind.Text, text, 0, false, default);

    public static FormulaValue FromNumber(decimal number) => new(FormulaKind.Number, "", number, false, default);

    public static FormulaValue FromBool(bool value) => new(FormulaKind.Bool, "", 0, value, default);

    public static FormulaValue FromDate(DateTime date) => new(FormulaKind.Date, "", 0, false, date);

    public static FormulaValue Fail(string message) => new(FormulaKind.Error, message, 0, false, default);

    public bool IsError => Kind == FormulaKind.Error;

    /// <summary>Als Zahl; ein Datum als Tage seit dem 30.12.1899 (wie Tabellenkalkulationen).</summary>
    public bool TryNumber(CultureInfo culture, out decimal number)
    {
        switch (Kind)
        {
            case FormulaKind.Number:
                number = Number;
                return true;
            case FormulaKind.Bool:
                number = Bool ? 1 : 0;
                return true;
            case FormulaKind.Date:
                number = (decimal)Date.ToOADate();
                return true;
            case FormulaKind.Text:
                var t = Text.Trim();
                if (t.Length == 0)
                {
                    number = 0;
                    return true;
                }
                return decimal.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out number)
                    || NumberFormatting.TryParse(t, null, culture, currency: false, out number);
            default:
                number = 0;
                return false;
        }
    }

    /// <summary>Als Wahrheitswert: Zahl ≠ 0, „WAHR“/„TRUE“/„FALSCH“/„FALSE“, leer = falsch.</summary>
    public bool TryBool(CultureInfo culture, out bool value)
    {
        switch (Kind)
        {
            case FormulaKind.Bool:
                value = Bool;
                return true;
            case FormulaKind.Number:
                value = Number != 0;
                return true;
            case FormulaKind.Text:
                var t = Text.Trim();
                if (t.Length == 0 || t.Equals("FALSE", StringComparison.OrdinalIgnoreCase) || t.Equals("FALSCH", StringComparison.OrdinalIgnoreCase))
                {
                    value = false;
                    return true;
                }
                if (t.Equals("TRUE", StringComparison.OrdinalIgnoreCase) || t.Equals("WAHR", StringComparison.OrdinalIgnoreCase))
                {
                    value = true;
                    return true;
                }
                if (TryNumber(culture, out var n))
                {
                    value = n != 0;
                    return true;
                }
                value = false;
                return false;
            default:
                value = false;
                return false;
        }
    }

    /// <summary>Als Datum: Datum, Zahl (Tage seit 30.12.1899) oder Text (ISO 8601 bzw. Kultur).</summary>
    public bool TryDate(CultureInfo culture, out DateTime date)
    {
        switch (Kind)
        {
            case FormulaKind.Date:
                date = Date;
                return true;
            case FormulaKind.Number when Number is > -657435 and < 2958466:
                date = DateTime.FromOADate((double)Number);
                return true;
            case FormulaKind.Text:
                return DateTimeFormat.TryParse(Text, "yyyy-MM-dd HH:mm:ss", culture, out date)
                    || DateTimeFormat.TryParse(Text, "yyyy-MM-dd", culture, out date)
                    || DateTimeFormat.TryParse(Text, null, culture, out date);
            default:
                date = default;
                return false;
        }
    }

    /// <summary>Als Text: Zahlen in der Kultur ohne Tausendertrenner und ohne überflüssige Nullen, Wahrheitswerte „TRUE“/„FALSE“, Datum ISO 8601.</summary>
    public string ToText(CultureInfo culture) => Kind switch
    {
        FormulaKind.Text => Text,
        FormulaKind.Number => Number.ToString("0.############################", culture),
        FormulaKind.Bool => Bool ? "TRUE" : "FALSE",
        FormulaKind.Date => Date.TimeOfDay == TimeSpan.Zero
            ? Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
            : Date.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
        _ => Text,
    };
}
