// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Text;
using Plakette.Core.Resources;

namespace Plakette.Core.Data;

/// <summary>
/// HIBC (Health Industry Bar Code, ANSI/HIBC 2.x Supplier Labeling Standard): Primärteil „+“ Hersteller-Kennung
/// (4 Zeichen, erstes ein Buchstabe), Produktnummer (1 … 18), Mengeneinheit (eine Ziffer); Sekundärteil mit den
/// Präfixen „+“, „+$“, „+$$“, „+$+“, „+$$+“, Menge („8“ + 2 bzw. „9“ + 5 Stellen), Datum mit Formatkennziffer, Charge
/// bzw. Seriennummer; verkettet „Primär/Sekundär“. Am Ende steht das Prüfzeichen Modulo 43. Ab Version 2.6 kommen
/// Produktionsdatum (<c>/16D</c>) und ein Verfallsdatum mit vierstelligem Jahr (<c>/14D</c>) als Zusatzdaten dazu. Ein
/// getrennter Sekundärcode trägt das Prüfzeichen seiner Primärfunktion als Verbindungszeichen. Die einzige Auswertung von
/// HIBC: die Vorschau im Barcode-Editor (B6, <c>StructuredContent.Hibc</c>) ruft sie über <see cref="FunctionAdapters"/>.
/// </summary>
internal static class HibcData
{
    public static FunctionResult Evaluate(HibcFunction function, IFunctionContext context)
    {
        var fields = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (key, source) in new[]
        {
            ("lic", function.LabelerId), ("pcn", function.Product), ("uom", function.UnitOfMeasure), ("qty", function.Quantity),
            ("date", function.Date), ("lot", function.Lot), ("serial", function.Serial), ("production", function.ProductionDate),
        })
        {
            var value = context.Render(source);
            if (value.Error is not null) return value;
            fields[key] = value.Value!.Trim().ToUpperInvariant();
        }
        bool strict = function.Version != HibcVersion.None;

        string primary = "";
        if (function.Mode != HibcMode.Secondary)
        {
            string lic = fields["lic"], pcn = fields["pcn"], uom = fields["uom"];
            if (strict && (lic.Length != 4 || !char.IsAsciiLetterUpper(lic[0]) || !lic.All(char.IsAsciiLetterOrDigit)))
                return FunctionResult.Fail(Format(DataStrings.Data_Hibc_LabelerInvalid, lic));
            if (strict && (pcn.Length is < 1 or > 18 || !pcn.All(char.IsAsciiLetterOrDigit)))
                return FunctionResult.Fail(Format(DataStrings.Data_Hibc_ProductInvalid, pcn));
            if (strict && (uom.Length != 1 || !char.IsAsciiDigit(uom[0])))
                return FunctionResult.Fail(Format(DataStrings.Data_Hibc_UnitInvalid, uom));
            primary = "+" + lic + pcn + uom;
            if (function.Mode == HibcMode.Primary) return WithCheck(primary);
        }

        var secondary = new StringBuilder();
        var format = function.SecondaryFormat;
        string date = "", supplemental = "";
        if (format is HibcSecondaryFormat.Plus or HibcSecondaryFormat.PlusDollarDollar or HibcSecondaryFormat.PlusDollarDollarPlus)
        {
            if (format != HibcSecondaryFormat.Plus && function.DateFormat == HibcDateFormat.Yyyymmdd && fields["date"].Length > 0)
            {
                // Vierstelliges Jahr nur als Zusatzdatum der Version 2.6 (/14D), im Sekundärteil dann „7“ (ohne Datum)
                if (function.Version != HibcVersion.V26) return FunctionResult.Fail(DataStrings.Data_Hibc_DateNeeds26);
                if (!TryDate(fields["date"], context.Culture, out var expiry)) return FunctionResult.Fail(Format(DataStrings.Data_Function_NotADate, fields["date"], ""));
                date = "7";
                supplemental = "/14D" + expiry.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
            }
            else
            {
                var formatted = FormatDate(fields["date"], function.DateFormat, context.Culture, format == HibcSecondaryFormat.Plus);
                if (formatted.Error is not null) return formatted;
                date = formatted.Value!;
            }
        }
        string quantity = "";
        if (fields["qty"].Length > 0 && format is HibcSecondaryFormat.PlusDollarDollar or HibcSecondaryFormat.PlusDollarDollarPlus)
        {
            string qty = fields["qty"];
            if (!qty.All(char.IsAsciiDigit) || qty.Length > 5) return FunctionResult.Fail(Format(DataStrings.Data_Hibc_QuantityInvalid, qty));
            quantity = qty.Length <= 2 ? "8" + qty.PadLeft(2, '0') : "9" + qty.PadLeft(5, '0');
        }
        switch (format)
        {
            case HibcSecondaryFormat.Plus:
                // Älteste Form: julianisches Datum YYJJJ, dann die Charge
                secondary.Append('+').Append(date).Append(fields["lot"]);
                break;
            case HibcSecondaryFormat.PlusDollar:
                secondary.Append("+$").Append(fields["lot"]);
                break;
            case HibcSecondaryFormat.PlusDollarPlus:
                secondary.Append("+$+").Append(fields["serial"]);
                break;
            case HibcSecondaryFormat.PlusDollarDollarPlus:
                secondary.Append("+$$+").Append(quantity).Append(date).Append(fields["serial"]);
                break;
            default:
                secondary.Append("+$$").Append(quantity).Append(date).Append(fields["lot"]);
                break;
        }
        secondary.Append(supplemental);
        if (function.Version == HibcVersion.V26 && fields["production"].Length > 0)
        {
            if (!TryDate(fields["production"], context.Culture, out var production))
                return FunctionResult.Fail(Format(DataStrings.Data_Function_NotADate, fields["production"], ""));
            secondary.Append("/16D").Append(production.ToString("yyyyMMdd", CultureInfo.InvariantCulture));
        }
        foreach (char c in secondary.ToString())
            if (!IsCode39(c)) return FunctionResult.Fail(Format(DataStrings.Data_Hibc_CharacterInvalid, c));

        // Getrennter Sekundärcode: das Prüfzeichen des Primärcodes (Primärfunktion) als Verbindungszeichen vor dem eigenen
        // Prüfzeichen (HIBC LIC, übernommen von B6)
        if (function.Mode == HibcMode.Secondary && function.PrimaryFunction is { Length: > 0 } primaryName)
        {
            var link = context.Render(Template.Placeholder(primaryName));
            if (link.Error is not null) return link;
            if (link.Value is { Length: > 0 } primaryValue) secondary.Append(primaryValue[^1]);
        }

        // Verkettet: Primärteil ohne Prüfzeichen, „/“, Sekundärteil ohne führendes „+“, ein Prüfzeichen am Ende
        return function.Mode == HibcMode.Concatenated ? WithCheck(primary + "/" + secondary.ToString()[1..]) : WithCheck(secondary.ToString());
    }

    private static FunctionResult WithCheck(string data)
    {
        foreach (char c in data)
            if (!IsCode39(c)) return FunctionResult.Fail(Format(DataStrings.Data_Hibc_CharacterInvalid, c));
        return FunctionResult.Ok(data + CheckDigits.Mod43(data));
    }

    private static bool IsCode39(char c) => char.IsAsciiDigit(c) || char.IsAsciiLetterUpper(c) || "-. $/+%".Contains(c, StringComparison.Ordinal);

    /// <summary>
    /// Datum mit Formatkennziffer: MMYY ohne Kennziffer, MMDDYY „2“, YYMMDD „3“, YYMMDDHH „4“, YYJJJ „5“, YYJJJHH „6“,
    /// YYYYMMDD nur als Zusatzdatum (Version 2.6, siehe oben). Leer = kein Datum („7“ vor der Charge). Bei „+“ nur YYJJJ ohne Kennziffer.
    /// </summary>
    private static FunctionResult FormatDate(string text, HibcDateFormat format, CultureInfo culture, bool julianOnly)
    {
        if (text.Length == 0) return FunctionResult.Ok(julianOnly ? "" : "7");
        // Schon im gewählten Format (nur Ziffern in dessen Länge, wie im Barcode-Editor von B6): unverändert übernehmen
        if (text.All(char.IsAsciiDigit))
        {
            if (julianOnly)
            {
                if (text.Length == 5) return FunctionResult.Ok(text);
            }
            else if (DigitFormat(format) is { } digits && text.Length == digits.Length)
            {
                return FunctionResult.Ok(digits.Code + text);
            }
        }
        if (!TryDate(text, culture, out var date)) return FunctionResult.Fail(Format(DataStrings.Data_Function_NotADate, text, ""));
        var inv = CultureInfo.InvariantCulture;
        if (julianOnly) return FunctionResult.Ok(date.ToString("yy", inv) + date.DayOfYear.ToString("D3", inv));
        return FunctionResult.Ok(format switch
        {
            HibcDateFormat.Mmyy => date.ToString("MMyy", inv),
            HibcDateFormat.Mmddyy => "2" + date.ToString("MMddyy", inv),
            HibcDateFormat.Yymmdd => "3" + date.ToString("yyMMdd", inv),
            HibcDateFormat.Yymmddhh => "4" + date.ToString("yyMMddHH", inv),
            HibcDateFormat.Yyjjj => "5" + date.ToString("yy", inv) + date.DayOfYear.ToString("D3", inv),
            HibcDateFormat.Yyjjjhh => "6" + date.ToString("yy", inv) + date.DayOfYear.ToString("D3", inv) + date.ToString("HH", inv),
            _ => "7",
        });
    }

    /// <summary>Kennziffer und Länge eines Datumsformats, wenn das Datum schon als Ziffern vorliegt; null = nur als Datum.</summary>
    private static (string Code, int Length)? DigitFormat(HibcDateFormat format) => format switch
    {
        HibcDateFormat.Mmyy => ("", 4),
        HibcDateFormat.Mmddyy => ("2", 6),
        HibcDateFormat.Yymmdd => ("3", 6),
        HibcDateFormat.Yymmddhh => ("4", 8),
        HibcDateFormat.Yyjjj => ("5", 5),
        HibcDateFormat.Yyjjjhh => ("6", 7),
        _ => null,
    };

    /// <summary>Ein Datum in der Kultur, als ISO 8601 (yyyy-MM-dd) oder als JJJJMMTT (Produktionsdatum im Barcode-Editor).</summary>
    private static bool TryDate(string text, CultureInfo culture, out DateTime date) =>
        DateTimeFormat.TryParse(text, "yyyy-MM-dd", culture, out date) || DateTimeFormat.TryParse(text, "yyyyMMdd", culture, out date)
        || DateTimeFormat.TryParse(text, null, culture, out date);

    private static string Format(string pattern, params object[] args) => string.Format(CultureInfo.CurrentCulture, pattern, args);
}
