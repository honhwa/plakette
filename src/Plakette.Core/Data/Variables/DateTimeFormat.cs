// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Text;

namespace Plakette.Core.Data;

/// <summary>
/// Formatmuster für Datum und Uhrzeit (Kapitel 14 DA-112 … DA-166): die Schreibweise von .NET (<c>d</c>, <c>dd</c>,
/// <c>ddd</c>, <c>dddd</c>, <c>M</c> … <c>MMMM</c>, <c>yy</c>, <c>yyyy</c>, <c>h</c>, <c>hh</c>, <c>H</c>, <c>HH</c>,
/// <c>mm</c>, <c>ss</c>, <c>tt</c>, <c>f</c>, <c>z</c>; Text in Anführungszeichen, <c>\</c> vor einem Zeichen),
/// erweitert um <c>J</c>/<c>JJJ</c> (Tag im Jahr), <c>W</c>/<c>WW</c> (Kalenderwoche nach ISO 8601: Woche mit
/// dem ersten Donnerstag, Beginn Montag), <c>N</c> (Wochentag 1 = Montag … 7 = Sonntag) und frei gewählte
/// AM/PM-Bezeichner in geschweiften Klammern (<c>{AM,PM}</c> oder <c>{AM/PM}</c>).
/// </summary>
/// <remarks>
/// „/“ und „:“ stehen für sich selbst (nicht für die Trennzeichen der Kultur, DA-128); jeder andere Text erscheint
/// unverändert (DA-127). Besteht das Muster aus genau einem Zeichen, ist es wie in Plakette 0.1 ein Standardformat von
/// .NET (<c>d</c> = kurzes Datum, <c>T</c> = lange Uhrzeit), außer <c>J</c>, <c>W</c> und <c>N</c>. Die Zeichen <c>g</c> (Ära)
/// und <c>K</c> (Zeitzone) von .NET sind fester Text; Text mit Buchstaben des Musters (z. B. „KW“) steht in Anführungszeichen.
/// </remarks>
public static class DateTimeFormat
{
    /// <summary>Vorgegebene Datumsformate (DA-143 … DA-165); <c>yyJJJ</c> ist das julianische Datum (yyddd).</summary>
    public static IReadOnlyList<string> DateFormats { get; } =
    [
        "dd.MM.yy", "dd.MM.yyyy", "MM.dd.yy", "MM.dd.yyyy", "dd/MM/yy", "dd/MM/yyyy", "MM/dd/yy", "MM/dd/yyyy",
        "yyyyMMdd", "yyyy-MM-dd", "ddMMyyyy", "JJJyyyy", "JJJWWyyyy", "ddd, dd.MMMM yyyy", "dd. MMMM yyyy",
        "dddd, dd. MMM yy", "yyJJJ", "MMyy", "MMddyy", "yyMMdd", "WW", "N", "J",
    ];

    /// <summary>Vorgegebene Uhrzeitformate (DA-134 … DA-142).</summary>
    public static IReadOnlyList<string> TimeFormats { get; } =
    [
        "HH:mm:ss", "HH:mm:ss {AM,PM}", "hh:mm:ss", "hh:mm:ss {AM,PM}", "H:mm:ss", "h:mm:ss", "hh:mm", "hh:mm {AM,PM}", "H:mm", "h:mm",
    ];

    /// <summary>Formatiert <paramref name="value"/> nach <paramref name="pattern"/>.</summary>
    /// <exception cref="FormatException">Das Muster ist ungültig (offenes Anführungszeichen, „%“ ohne Zeichen …).</exception>
    /// <exception cref="ArgumentOutOfRangeException">Der Kalender der Kultur kann das Datum nicht darstellen.</exception>
    public static string Format(DateTimeOffset value, string pattern, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(pattern);
        ArgumentNullException.ThrowIfNull(culture);
        if (IsStandard(pattern)) return value.ToString(pattern, culture);
        var sb = new StringBuilder();
        foreach (var token in Tokenize(pattern))
        {
            switch (token.Kind)
            {
                case TokenKind.Literal:
                    sb.Append(token.Text);
                    break;
                case TokenKind.Net:
                    sb.Append(value.ToString(token.Text, culture));
                    break;
                case TokenKind.DayOfYear:
                    sb.Append(value.DayOfYear.ToString(token.Count > 1 ? "D" + token.Count.ToString(CultureInfo.InvariantCulture) : "D", CultureInfo.InvariantCulture));
                    break;
                case TokenKind.Week:
                    sb.Append(ISOWeek.GetWeekOfYear(value.DateTime).ToString(token.Count > 1 ? "D2" : "D", CultureInfo.InvariantCulture));
                    break;
                case TokenKind.WeekdayNumber:
                    sb.Append(WeekdayNumber(value.DayOfWeek).ToString(CultureInfo.InvariantCulture));
                    break;
                case TokenKind.AmPm:
                    sb.Append(value.Hour < 12 ? token.Text : token.Second);
                    break;
            }
        }
        return sb.ToString();
    }

    /// <summary>Ist das Muster gültig? Ein leeres Muster ist es nicht.</summary>
    public static bool IsValid(string? pattern)
    {
        if (string.IsNullOrEmpty(pattern)) return false;
        try
        {
            _ = Format(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero), pattern, CultureInfo.InvariantCulture);
            return true;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    /// <summary>Wochentagsnummer 1 = Montag … 7 = Sonntag (DA-126).</summary>
    public static int WeekdayNumber(DayOfWeek day) => day == DayOfWeek.Sunday ? 7 : (int)day;

    /// <summary>
    /// Liest eine Eingabe nach <paramref name="pattern"/> (dieselbe Schreibweise wie die Ausgabe, DA-098); null = nach der
    /// Kultur (Datum, Uhrzeit oder beides). <c>J</c>, <c>W</c> und <c>N</c> lassen sich nicht lesen.
    /// </summary>
    public static bool TryParse(string? text, string? pattern, CultureInfo culture, out DateTime value)
    {
        ArgumentNullException.ThrowIfNull(culture);
        value = default;
        if (string.IsNullOrWhiteSpace(text)) return false;
        text = text.Trim();
        if (string.IsNullOrEmpty(pattern))
            return DateTime.TryParse(text, culture, DateTimeStyles.AllowWhiteSpaces | DateTimeStyles.NoCurrentDateDefault, out value)
                || DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out value);
        if (IsStandard(pattern))
            return DateTime.TryParseExact(text, pattern, culture, DateTimeStyles.AllowWhiteSpaces, out value);
        List<Token> tokens;
        try
        {
            tokens = Tokenize(pattern);
        }
        catch (FormatException)
        {
            return false;
        }
        var exact = new StringBuilder();
        var parseCulture = (CultureInfo)culture.Clone();
        foreach (var token in tokens)
        {
            switch (token.Kind)
            {
                case TokenKind.Literal:
                    // Leerraum unmaskiert: ein maskiertes Leerzeichen liest .NET mit AllowWhiteSpaces nicht
                    foreach (char c in token.Text)
                    {
                        if (!char.IsWhiteSpace(c)) exact.Append('\\');
                        exact.Append(c);
                    }
                    break;
                case TokenKind.Net:
                    exact.Append(token.Text.StartsWith('%') ? token.Text[1..] : token.Text);
                    break;
                case TokenKind.AmPm:
                    parseCulture.DateTimeFormat.AMDesignator = token.Text;
                    parseCulture.DateTimeFormat.PMDesignator = token.Second;
                    exact.Append("tt");
                    break;
                default:
                    return false;
            }
        }
        var format = exact.Length == 1 ? "%" + exact : exact.ToString();
        return DateTime.TryParseExact(text, format, parseCulture, DateTimeStyles.AllowWhiteSpaces, out value);
    }

    /// <summary>
    /// Das Muster als Feldinhalt für die Druckeruhr (<c>^FC</c>, DA-166): <paramref name="indicator"/> vor den Kennbuchstaben
    /// (<c>%d</c>, <c>%m</c>, <c>%Y</c>, <c>%H</c>, <c>%M</c>, <c>%S</c>, <c>%j</c>, <c>%p</c> …). Null, wenn die Druckeruhr das
    /// Muster nicht kann: einstellige Felder (<c>d</c>, <c>M</c>, <c>H</c>, <c>J</c>), Kalenderwoche nach ISO, Wochentagsnummer,
    /// Bruchteile, Zeitzone, Standardformate, eigene AM/PM-Bezeichner außer „AM“/„PM“ und Namen von Tagen und Monaten in
    /// einer anderen Sprache als Englisch (der Drucker kennt nur die englischen).
    /// </summary>
    public static string? ToPrinterClock(string pattern, CultureInfo culture, char indicator)
    {
        ArgumentNullException.ThrowIfNull(pattern);
        ArgumentNullException.ThrowIfNull(culture);
        if (pattern.Length == 0 || IsStandard(pattern)) return null;
        List<Token> tokens;
        try
        {
            tokens = Tokenize(pattern);
        }
        catch (FormatException)
        {
            return null;
        }
        bool english = culture.TwoLetterISOLanguageName == "en" || culture.Equals(CultureInfo.InvariantCulture);
        var sb = new StringBuilder();
        foreach (var token in tokens)
        {
            string? code = token.Kind switch
            {
                TokenKind.Literal => token.Text.Contains(indicator, StringComparison.Ordinal) ? null : token.Text,
                TokenKind.Net => NetToClock(token.Text, english),
                TokenKind.DayOfYear when token.Count == 3 => "j",
                TokenKind.AmPm when token.Text == "AM" && token.Second == "PM" => "p",
                _ => null,
            };
            if (code is null) return null;
            if (token.Kind == TokenKind.Literal) sb.Append(code);
            else sb.Append(indicator).Append(code);
        }
        return sb.ToString();
    }

    private static string? NetToClock(string net, bool english)
    {
        string token = net.StartsWith('%') ? net[1..] : net;
        return token switch
        {
            "dd" => "d",
            "ddd" when english => "a",
            "dddd" when english => "A",
            "MM" => "m",
            "MMM" when english => "b",
            "MMMM" when english => "B",
            "yy" => "y",
            "yyyy" => "Y",
            "HH" => "H",
            "hh" => "I",
            "mm" => "M",
            "ss" => "S",
            "tt" when english => "p",
            _ => null,
        };
    }

    private static bool IsStandard(string pattern) => pattern.Length == 1 && pattern[0] is not ('J' or 'W' or 'N');

    private enum TokenKind
    {
        Literal,
        Net,
        DayOfYear,
        Week,
        WeekdayNumber,
        AmPm,
    }

    private readonly record struct Token(TokenKind Kind, string Text, int Count = 1, string Second = "");

    private const string NetLetters = "dMyhHmsfFtz";

    /// <summary>Zerlegt ein Muster; wirft <see cref="FormatException"/> bei offenen Anführungszeichen und Ähnlichem.</summary>
    private static List<Token> Tokenize(string pattern)
    {
        var tokens = new List<Token>();
        var literal = new StringBuilder();
        void Flush()
        {
            if (literal.Length == 0) return;
            tokens.Add(new Token(TokenKind.Literal, literal.ToString()));
            literal.Clear();
        }
        int i = 0;
        while (i < pattern.Length)
        {
            char c = pattern[i];
            if (c is '\'' or '"')
            {
                int end = i + 1;
                var quoted = new StringBuilder();
                while (end < pattern.Length && pattern[end] != c)
                {
                    if (pattern[end] == '\\' && end + 1 < pattern.Length) end++;
                    quoted.Append(pattern[end]);
                    end++;
                }
                if (end >= pattern.Length) throw new FormatException();
                literal.Append(quoted);
                i = end + 1;
                continue;
            }
            if (c == '\\')
            {
                if (i + 1 >= pattern.Length) throw new FormatException();
                literal.Append(pattern[i + 1]);
                i += 2;
                continue;
            }
            bool single = false;
            if (c == '%')
            {
                if (i + 1 >= pattern.Length || (NetLetters.IndexOf(pattern[i + 1], StringComparison.Ordinal) < 0 && pattern[i + 1] is not ('J' or 'W' or 'N')))
                    throw new FormatException();
                single = true;
                i++;
                c = pattern[i];
            }
            if (NetLetters.IndexOf(c, StringComparison.Ordinal) >= 0 || c is 'J' or 'W' or 'N')
            {
                int count = 1;
                if (!single)
                    while (i + count < pattern.Length && pattern[i + count] == c) count++;
                Flush();
                switch (c)
                {
                    case 'J':
                        tokens.Add(new Token(TokenKind.DayOfYear, "", count));
                        break;
                    case 'W':
                        tokens.Add(new Token(TokenKind.Week, "", count));
                        break;
                    case 'N':
                        tokens.Add(new Token(TokenKind.WeekdayNumber, "", count));
                        break;
                    default:
                        if (c is 'f' or 'F' && count > 7) throw new FormatException();
                        tokens.Add(new Token(TokenKind.Net, count == 1 ? "%" + c : new string(c, count), count));
                        break;
                }
                i += count;
                continue;
            }
            if (c == '{')
            {
                int close = pattern.IndexOf('}', i + 1);
                if (close > i)
                {
                    var inner = pattern[(i + 1)..close];
                    int separator = inner.IndexOfAny([',', '/']);
                    if (separator >= 0 && inner.IndexOfAny([',', '/'], separator + 1) < 0)
                    {
                        Flush();
                        tokens.Add(new Token(TokenKind.AmPm, inner[..separator].Trim(), 1, inner[(separator + 1)..].Trim()));
                        i = close + 1;
                        continue;
                    }
                }
            }
            literal.Append(c);
            i++;
        }
        Flush();
        return tokens;
    }
}
