// SPDX-License-Identifier: MIT
using System.Globalization;
using Plakette.Core.Data;

namespace Plakette.Tests.Data;

/// <summary>Sonderzeichen-Syntax, Datumsformate, Zahlenformate, Zeichensätze und Zählen über Text (B8).</summary>
public sealed class FormatTests
{
    private static readonly CultureInfo De = CultureInfo.GetCultureInfo("de-DE");
    private static readonly CultureInfo En = CultureInfo.GetCultureInfo("en-US");

    // ---- Sonderzeichen (DA-611 … DA-625) ----

    [Theory]
    [InlineData("<CR><LF>", "\r\n")]
    [InlineData("a<HT>b", "a\tb")]
    [InlineData("<soh><STX><ETX><EOT><ENQ><ACK><BEL><BS>", "\u0001\u0002\u0003\u0004\u0005\u0006\u0007\u0008")]
    [InlineData("<VT><FF><SO><SI><DLE><DC1><DC2><DC3><DC4><NAK><SYN><ETB><CAN><EM><SUB><ESC><FS><GS><RS><US>",
        "\u000B\u000C\u000E\u000F\u0010\u0011\u0012\u0013\u0014\u0015\u0016\u0017\u0018\u0019\u001A\u001B\u001C\u001D\u001E\u001F")]
    [InlineData("<#41><#0d>", "A\r")]
    [InlineData("<<CR>", "<CR>")]
    [InlineData("a<b", "a<b")]
    [InlineData("<NUL>", "<NUL>")]
    [InlineData("<#XY>", "<#XY>")]
    [InlineData("<#BC>", "¼")]
    [InlineData("", "")]
    public void Sonderzeichen_werden_umgesetzt(string text, string expected) => Assert.Equal(expected, SpecialCharacters.Decode(text));

    [Fact]
    public void Funktionszeichen_sind_eigene_Zeichen()
    {
        Assert.Equal(new string([SpecialCharacters.Fnc1, SpecialCharacters.Fnc2, SpecialCharacters.Fnc3, SpecialCharacters.Fnc4]),
            SpecialCharacters.Decode("<FNC1><FNC2><FNC3><FNC4>"));
        Assert.True(SpecialCharacters.IsFunctionCharacter(SpecialCharacters.Fnc1));
        Assert.False(SpecialCharacters.IsFunctionCharacter('¼'));
        // Alt+0188 … 0191 (alte Vorlagen) auf Wunsch als Funktionszeichen
        Assert.Equal(SpecialCharacters.Decode("<FNC1>01<FNC4>"), SpecialCharacters.MapLegacyFnc("¼01¿"));
    }

    [Theory]
    [InlineData("a\r\nb", "a<CR><LF>b")]
    [InlineData("x\u001Dy", "x<GS>y")]
    [InlineData("\u0000\u007F\u0085", "<#00><#7F><#85>")]
    [InlineData("<CR>", "<<CR>")]
    [InlineData("a<b", "a<b")]
    public void Anzeige_als_Kuerzel_und_Rundlauf(string text, string shown)
    {
        Assert.Equal(shown, SpecialCharacters.Encode(text));
        Assert.Equal(text, SpecialCharacters.Decode(SpecialCharacters.Encode(text)));
        Assert.Equal(text, SpecialCharacters.Decode(SpecialCharacters.EscapeLiteral(text)));
    }

    [Fact]
    public void Mehrzeilige_Anzeige_behaelt_Zeilenumbrueche()
    {
        Assert.Equal("a\nb<HT>", SpecialCharacters.Encode("a\nb\t", keepLineBreaks: true));
        Assert.Equal(35, SpecialCharacters.Catalog.Count);
        Assert.Contains(SpecialCharacters.Catalog, c => c.Token == "<FNC1>" && c.Code == 188);
    }

    // ---- Datum und Uhrzeit (DA-112 … DA-166) ----

    private static readonly DateTimeOffset Moment = new(2026, 1, 5, 7, 4, 9, TimeSpan.FromHours(1));

    [Theory]
    [InlineData("d.M.yy", "5.1.26")]
    [InlineData("dd.MM.yyyy", "05.01.2026")]
    [InlineData("ddd, dddd", "Mo, Montag")]
    [InlineData("MMM MMMM", "Jan Januar")]
    [InlineData("J", "5")]
    [InlineData("JJJ", "005")]
    [InlineData("W", "2")]
    [InlineData("WW", "02")]
    [InlineData("N", "1")]
    [InlineData("JJJyyyy", "0052026")]
    [InlineData("JJJWWyyyy", "005022026")]
    [InlineData("yyJJJ", "26005")]
    [InlineData("dd/MM/yyyy HH:mm:ss", "05/01/2026 07:04:09")]
    [InlineData("h:mm {AM,PM}", "7:04 AM")]
    [InlineData("hh:mm {vorm./nachm.}", "07:04 vorm.")]
    [InlineData("'KW' WW", "KW 02")]
    [InlineData("'J' J", "J 5")]
    [InlineData("'Charge'-yyyy", "Charge-2026")]
    [InlineData("d", "05.01.2026")]
    public void Datumsformat_mit_Erweiterungen(string pattern, string expected) => Assert.Equal(expected, DateTimeFormat.Format(Moment, pattern, De));

    [Fact]
    public void Kalenderwoche_nach_ISO_und_Nachmittag()
    {
        // 1.1.2027 ist ein Freitag: Woche 53 von 2026
        Assert.Equal("53 5", DateTimeFormat.Format(new DateTimeOffset(2027, 1, 1, 15, 0, 0, TimeSpan.Zero), "W N", De));
        Assert.Equal("03:00 PM", DateTimeFormat.Format(new DateTimeOffset(2027, 1, 1, 15, 0, 0, TimeSpan.Zero), "hh:mm {AM/PM}", De));
        Assert.Equal("Fri", DateTimeFormat.Format(new DateTimeOffset(2027, 1, 1, 15, 0, 0, TimeSpan.Zero), "ddd", En));
    }

    [Theory]
    [InlineData("'offen")]
    [InlineData("%")]
    [InlineData("x")]
    [InlineData("ffffffff")]
    [InlineData("a\\")]
    public void Ungueltige_Formate(string pattern)
    {
        Assert.Throws<FormatException>(() => DateTimeFormat.Format(Moment, pattern, De));
        Assert.False(DateTimeFormat.IsValid(pattern));
    }

    [Fact]
    public void Vorgegebene_Formate_sind_gueltig()
    {
        Assert.All(DateTimeFormat.DateFormats.Concat(DateTimeFormat.TimeFormats), f => Assert.True(DateTimeFormat.IsValid(f), f));
        Assert.Contains("yyJJJ", DateTimeFormat.DateFormats);
        Assert.Contains("hh:mm:ss {AM,PM}", DateTimeFormat.TimeFormats);
    }

    [Theory]
    [InlineData("05.01.2026", "dd.MM.yyyy", 2026, 1, 5)]
    [InlineData("2026-01-05", "yyyy-MM-dd", 2026, 1, 5)]
    [InlineData("5.1.2026", null, 2026, 1, 5)]
    [InlineData("07:04 PM", "hh:mm {AM,PM}", 1, 1, 1)]
    public void Eingabe_wird_nach_dem_Format_gelesen(string text, string? pattern, int y, int m, int d)
    {
        Assert.True(DateTimeFormat.TryParse(text, pattern, De, out var value));
        if (pattern?.Contains('{') == true) Assert.Equal(19, value.Hour);
        else Assert.Equal(new DateTime(y, m, d), value.Date);
    }

    [Theory]
    [InlineData("dd.MM.yyyy", "%d.%m.%Y")]
    [InlineData("yyyy-MM-dd HH:mm:ss", "%Y-%m-%d %H:%M:%S")]
    [InlineData("JJJ yy", "%j %y")]
    [InlineData("hh:mm {AM,PM}", "%I:%M %p")]
    public void Muster_fuer_die_Druckeruhr(string pattern, string expected) =>
        Assert.Equal(expected, DateTimeFormat.ToPrinterClock(pattern, De, '%'));

    [Theory]
    [InlineData("d.M.yy")]
    [InlineData("WW")]
    [InlineData("N")]
    [InlineData("J")]
    [InlineData("dddd")]
    [InlineData("HH:mm:ss.fff")]
    [InlineData("d")]
    public void Druckeruhr_kann_nicht_jedes_Muster(string pattern) => Assert.Null(DateTimeFormat.ToPrinterClock(pattern, De, '%'));

    [Fact]
    public void Namen_nur_auf_Englisch_fuer_die_Druckeruhr() =>
        Assert.Equal("%A, %d %B", DateTimeFormat.ToPrinterClock("dddd, dd MMMM", En, '%'));

    // ---- Zahlen und Währung (DA-184 … DA-193) ----

    [Theory]
    [InlineData("1234.5", 2, true, null, null, "1.234,50")]
    [InlineData("1234.5", 0, false, null, null, "1235")]
    [InlineData("-3.25", 1, false, null, null, "-3,3")]
    [InlineData("1234.5", 2, true, "€", "n $", "1.234,50 €")]
    [InlineData("-1234.5", 2, false, "EUR", "-n $", "-1234,50 EUR")]
    public void Zahlenformat(string value, int decimals, bool thousands, string? symbol, string? pattern, string expected)
    {
        decimal number = decimal.Parse(value, CultureInfo.InvariantCulture);
        var format = new NumberFormatSettings
        {
            Decimals = decimals,
            UseThousandsSeparator = thousands,
            CurrencySymbol = symbol,
            PositivePattern = number >= 0 ? pattern : null,
            NegativePattern = number < 0 ? pattern : null,
        };
        Assert.Equal(expected, NumberFormatting.Format(number, format, De, currency: false));
    }

    [Fact]
    public void Waehrung_und_eigene_Trenner()
    {
        Assert.Equal("1.234,50 €", NumberFormatting.Format(1234.5m, null, De, currency: true));
        Assert.Equal("$1,234.50", NumberFormatting.Format(1234.5m, null, En, currency: true));
        var swiss = new NumberFormatSettings { DecimalSeparator = ".", ThousandsSeparator = "'", UseThousandsSeparator = true, Decimals = 2 };
        Assert.Equal("1'234'567.89", NumberFormatting.Format(1234567.891m, swiss, De, currency: false));
        // Nachkommastellen „automatisch“ = Kultur (DA-186), ohne Format so viele wie nötig
        Assert.Equal(2.5m.ToString("F" + De.NumberFormat.NumberDecimalDigits, De), NumberFormatting.Format(2.5m, new NumberFormatSettings(), De, currency: false));
        Assert.Equal("2,5", NumberFormatting.Format(2.5m, null, De, currency: false));
    }

    [Theory]
    [InlineData("1.234,50 €", null, true, 1234.50)]
    [InlineData("1234,5", null, false, 1234.5)]
    [InlineData("(12,00)", null, false, -12)]
    [InlineData("12-", null, false, -12)]
    [InlineData("1'234.5", "'", false, 1234.5)]
    public void Zahlen_lesen(string text, string? thousands, bool currency, double expected)
    {
        var format = thousands is null ? null : new NumberFormatSettings { ThousandsSeparator = thousands, DecimalSeparator = "." };
        Assert.True(NumberFormatting.TryParse(text, format, De, currency, out var value));
        Assert.Equal((decimal)expected, value);
        Assert.False(NumberFormatting.TryParse("12a", null, De, false, out _));
    }

    // ---- Zeichensätze (DA-075 … DA-093) ----

    [Theory]
    [InlineData(AllowedCharacters.Digits, "0123", "12a")]
    [InlineData(AllowedCharacters.Letters, "AbC", "Ä")]
    [InlineData(AllowedCharacters.Ascii7, "a~\u007F", "é")]
    [InlineData(AllowedCharacters.Hexadecimal, "09AF", "0a")]
    [InlineData(AllowedCharacters.DigitsAndUppercase, "A9Z", "a")]
    [InlineData(AllowedCharacters.Code39, "AB-. $/+%9", "a")]
    [InlineData(AllowedCharacters.Code128A, "AB\u0001_", "a")]
    [InlineData(AllowedCharacters.Code128B, "Ab~ ", "\u0001")]
    [InlineData(AllowedCharacters.Code128C, "1234", "123")]
    [InlineData(AllowedCharacters.Code128, "Ab\u0001", "é")]
    [InlineData(AllowedCharacters.Codabar, "12-$:/.+", "A")]
    [InlineData(AllowedCharacters.Interleaved2of5, "12", "1a")]
    [InlineData(AllowedCharacters.NumericField, "-12", "1,2")]
    [InlineData(AllowedCharacters.Smart, "aäÿ", "€")]
    [InlineData(AllowedCharacters.Alphanumeric, "Äb9", "a-b")]
    public void Zeichensaetze_pruefen(AllowedCharacters allowed, string ok, string bad)
    {
        Assert.True(CharacterSets.IsValid(ok, allowed, null), ok);
        Assert.False(CharacterSets.IsValid(bad, allowed, null), bad);
        Assert.True(CharacterSets.IsValid("", allowed, null));
    }

    [Fact]
    public void Eigener_Zeichenvorrat()
    {
        Assert.True(CharacterSets.IsValid("ABBA", AllowedCharacters.Custom, "AB"));
        Assert.False(CharacterSets.IsValid("ABC", AllowedCharacters.Custom, "AB"));
        Assert.Equal("AB", CharacterSets.Alphabet(AllowedCharacters.Custom, "ABBA"));
        Assert.Null(CharacterSets.Alphabet(AllowedCharacters.Any, null));
        Assert.Equal("0123456789ABCDEF", CharacterSets.Alphabet(AllowedCharacters.Hexadecimal, null));
    }

    [Theory]
    [InlineData("A12", 1, "A13")]
    [InlineData("AZ9", 1, "BA0")]
    [InlineData("Z9", 1, "BA0")]
    [InlineData("99", 1, "100")]
    [InlineData("a-9", 1, "b-0")]
    [InlineData("B00", -1, "A99")]
    [InlineData("A12", 10, "A22")]
    public void Smart_zaehlen(string start, int step, string expected)
    {
        Assert.True(CounterArithmetic.TryAdd(start, step, CounterMode.Smart, null, out var result));
        Assert.Equal(expected, result);
    }

    [Theory]
    [InlineData("09", 1, "0A")]
    [InlineData("0F", 1, "10")]
    [InlineData("FF", 1, "100")]
    [InlineData("10", -1, "0F")]
    public void Zaehlen_ueber_den_Zeichenvorrat(string start, int step, string expected)
    {
        Assert.True(CounterArithmetic.TryAdd(start, step, CounterMode.CharacterSet, "0123456789ABCDEF", out var result));
        Assert.Equal(expected, result);
    }

    [Fact]
    public void Nicht_zaehlbar_und_unter_null()
    {
        Assert.False(CounterArithmetic.TryAdd("0G", 1, CounterMode.CharacterSet, "0123456789ABCDEF", out _));
        Assert.False(CounterArithmetic.TryAdd("A00", -1, CounterMode.Smart, null, out _));
        Assert.False(CounterArithmetic.TryAdd("--", 1, CounterMode.Smart, null, out _));
        Assert.Equal(-1, CounterArithmetic.Compare("A9", "B0", CounterMode.Smart, null));
        Assert.Equal("0007", CounterArithmetic.PadLeft("7", 4, CounterMode.CharacterSet, "0123456789"));
    }

    // ---- Prüfziffern ----

    [Fact]
    public void Pruefziffern()
    {
        Assert.Equal(1, CheckDigits.Gs1Mod10("400638133393"));
        Assert.Equal(3, CheckDigits.LuhnMod10("7992739871"));
        Assert.Equal('R', CheckDigits.Mod43("CODE 39"));
        Assert.Equal(true, CheckDigits.IsValid("ean13", "4006381333931"));
        Assert.Equal(false, CheckDigits.IsValid("ean13", "4006381333932"));
        Assert.Equal(true, CheckDigits.IsValid("upce", "04252614"));
        Assert.Null(CheckDigits.IsValid("unbekannt", "1"));
        Assert.Throws<ArgumentException>(() => CheckDigits.Gs1Mod10("12a"));
    }
}
