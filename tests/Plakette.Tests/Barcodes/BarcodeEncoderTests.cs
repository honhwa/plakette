// SPDX-License-Identifier: MIT
using System.Globalization;
using Plakette.Core.Barcodes;
using Plakette.Core.Model;
using Plakette.Core.Resources;

namespace Plakette.Tests.Barcodes;

/// <summary>Kodierung je Barcode-Typ (Spezifikation §4.3, §6.3): gültige und ungültige Inhalte, Prüfziffern, Module.</summary>
public sealed class BarcodeEncoderTests
{
    private static readonly BarcodeOptions s_default = new();

    public static TheoryData<Symbology, string> ValidContents() => new()
    {
        { Symbology.Code128, "12345678" },
        { Symbology.Code128, "Hello World! ~{}" },
        { Symbology.Code128, "Tab\there" },
        { Symbology.Gs1_128, "(01)09521234543213(10)ABC" },
        { Symbology.Code39, "ABC-123 . $/+%" },
        { Symbology.Code93, "Hello 93 lower" },
        { Symbology.Ean13, "590123412345" },
        { Symbology.Ean13, "5901234123457" },
        { Symbology.Ean8, "9638507" },
        { Symbology.Ean8, "96385074" },
        { Symbology.UpcA, "03600029145" },
        { Symbology.UpcA, "036000291452" },
        { Symbology.UpcE, "123456" },
        { Symbology.UpcE, "0123456" },
        { Symbology.UpcE, "01234565" },
        { Symbology.UpcE, "1123456" },
        { Symbology.Interleaved2of5, "12345678" },
        { Symbology.Interleaved2of5, "00" },
        { Symbology.Codabar, "A12345B" },
        { Symbology.Codabar, "C0123456789-$:/.+D" },
        { Symbology.QrCode, "https://example.com/?a=1" },
        { Symbology.QrCode, "Grüße 你好" },
        { Symbology.DataMatrix, "Data Matrix ÄÖÜ" },
        { Symbology.Gs1DataMatrix, "(01)09521234543213(17)261231" },
        { Symbology.Pdf417, "PDF417 beliebig" },
        { Symbology.Aztec, "Aztec beliebig €" },
    };

    public static TheoryData<Symbology, string, string> InvalidContents() => new()
    {
        { Symbology.Code128, "", nameof(DesignerStrings.Barcode_Empty) },
        { Symbology.Code128, "Grüße", nameof(DesignerStrings.Barcode_AsciiOnly) },
        { Symbology.Gs1_128, "0109521234543213", nameof(DesignerStrings.Barcode_Gs1_Syntax) },
        { Symbology.Gs1_128, "[01]09521234543213", nameof(DesignerStrings.Barcode_Gs1_Syntax) },
        { Symbology.Gs1_128, "(01)123", nameof(DesignerStrings.Barcode_Gs1_FixedLength) },
        { Symbology.Gs1_128, "(01)1234567890123A", nameof(DesignerStrings.Barcode_Gs1_Digits) },
        { Symbology.Gs1_128, "(01)", nameof(DesignerStrings.Barcode_Gs1_EmptyData) },
        { Symbology.Gs1_128, "(1)123", nameof(DesignerStrings.Barcode_Gs1_AiFormat) },
        { Symbology.Gs1_128, "(01234)1", nameof(DesignerStrings.Barcode_Gs1_AiFormat) },
        { Symbology.Gs1_128, "(0A)1", nameof(DesignerStrings.Barcode_Gs1_AiFormat) },
        { Symbology.Gs1_128, "(01)09521234543213(", nameof(DesignerStrings.Barcode_Gs1_Syntax) },
        { Symbology.Gs1_128, "(01)09521234543213(10", nameof(DesignerStrings.Barcode_Gs1_Syntax) },
        { Symbology.Gs1_128, "(10)AB\u0001", nameof(DesignerStrings.Barcode_Gs1_Control) },
        { Symbology.Gs1_128, "(17)2501", nameof(DesignerStrings.Barcode_Gs1_FixedLength) },
        { Symbology.Gs1_128, "(3103)12", nameof(DesignerStrings.Barcode_Gs1_FixedLength) },
        { Symbology.Gs1_128, "(10)" + new string('A', 21), nameof(DesignerStrings.Barcode_Gs1_AiLength) },
        { Symbology.Gs1_128, "(4101)1234567890128", nameof(DesignerStrings.Barcode_Gs1_UnknownAi) },
        { Symbology.Gs1_128, "(01)09521234543214", nameof(DesignerStrings.Barcode_Gs1_CheckDigit) },
        { Symbology.Gs1_128, "(00)123456789012345670", nameof(DesignerStrings.Barcode_Gs1_CheckDigit) },
        { Symbology.Gs1_128, "(414)1234567890127", nameof(DesignerStrings.Barcode_Gs1_CheckDigit) },
        { Symbology.Gs1_128, "(253)1234567890127ABC", nameof(DesignerStrings.Barcode_Gs1_CheckDigit) },
        { Symbology.Gs1_128, "(253)12345678901X", nameof(DesignerStrings.Barcode_Gs1_Digits) },
        { Symbology.Gs1_128, "(8003)0123456789", nameof(DesignerStrings.Barcode_Gs1_AiLength) },
        { Symbology.Gs1_128, "(17)261399", nameof(DesignerStrings.Barcode_Gs1_Date) },
        { Symbology.Gs1_128, "(15)260230", nameof(DesignerStrings.Barcode_Gs1_Date) },
        { Symbology.Gs1_128, "(11)250229", nameof(DesignerStrings.Barcode_Gs1_Date) },
        { Symbology.Gs1_128, "(11)260431", nameof(DesignerStrings.Barcode_Gs1_Date) },
        { Symbology.Gs1_128, "(7006)261200", nameof(DesignerStrings.Barcode_Gs1_Date) },
        { Symbology.Gs1_128, "(7003)2612312460", nameof(DesignerStrings.Barcode_Gs1_DateTime) },
        { Symbology.Gs1_128, "(21)AB CD", nameof(DesignerStrings.Barcode_Gs1_Character) },
        { Symbology.Gs1_128, "(10)AB#CD", nameof(DesignerStrings.Barcode_Gs1_Character) },
        { Symbology.Gs1DataMatrix, "(01)09521234543214(10)ABC", nameof(DesignerStrings.Barcode_Gs1_CheckDigit) },
        { Symbology.Gs1DataMatrix, "(01)09521234543213(17)261301", nameof(DesignerStrings.Barcode_Gs1_Date) },
        { Symbology.Gs1DataMatrix, "(01)09521234543213(21)A B", nameof(DesignerStrings.Barcode_Gs1_Character) },
        { Symbology.Gs1_128, "(10)AB)CD", nameof(DesignerStrings.Barcode_Gs1_Parenthesis) },
        { Symbology.Gs1_128, "(01)09521234543213(21)X)", nameof(DesignerStrings.Barcode_Gs1_Parenthesis) },
        { Symbology.Gs1DataMatrix, "(10))", nameof(DesignerStrings.Barcode_Gs1_Parenthesis) },
        { Symbology.Gs1DataMatrix, "(10)A(B", nameof(DesignerStrings.Barcode_Gs1_Syntax) },
        { Symbology.Code128, new string('A', 3000), nameof(DesignerStrings.Barcode_TooLong) },
        { Symbology.Code128, new string('A', 102), nameof(DesignerStrings.Barcode_TooLongCapacity) },
        { Symbology.Code39, new string('A', 100), nameof(DesignerStrings.Barcode_TooLong) },
        { Symbology.Interleaved2of5, new string('1', 200), nameof(DesignerStrings.Barcode_TooLong) },
        { Symbology.Codabar, "AB", nameof(DesignerStrings.Barcode_Codabar_NoData) },
        { Symbology.Codabar, "A" + new string('1', 200) + "B", nameof(DesignerStrings.Barcode_TooLong) },
        { Symbology.DataMatrix, new string('A', 8000), nameof(DesignerStrings.Barcode_TooLong) },
        { Symbology.Pdf417, new string('A', 8000), nameof(DesignerStrings.Barcode_TooLong) },
        { Symbology.Aztec, new string('A', 8000), nameof(DesignerStrings.Barcode_TooLongCapacity) },
        { Symbology.Gs1_128, "(01)0952123454321ä", nameof(DesignerStrings.Barcode_AsciiOnly) },
        { Symbology.Code39, "abc", nameof(DesignerStrings.Barcode_Code39_Character) },
        { Symbology.Code39, "A*B", nameof(DesignerStrings.Barcode_Code39_Character) },
        { Symbology.Code93, "Größe", nameof(DesignerStrings.Barcode_AsciiOnly) },
        { Symbology.Ean13, "59012341234", nameof(DesignerStrings.Barcode_Ean13_Length) },
        { Symbology.Ean13, "59012341234578", nameof(DesignerStrings.Barcode_Ean13_Length) },
        { Symbology.Ean13, "5901234123458", nameof(DesignerStrings.Barcode_CheckDigitWrong) },
        { Symbology.Ean13, "59012341234A", nameof(DesignerStrings.Barcode_DigitsOnly) },
        { Symbology.Ean8, "963850", nameof(DesignerStrings.Barcode_Ean8_Length) },
        { Symbology.Ean8, "96385075", nameof(DesignerStrings.Barcode_CheckDigitWrong) },
        { Symbology.UpcA, "0360002914", nameof(DesignerStrings.Barcode_UpcA_Length) },
        { Symbology.UpcA, "036000291453", nameof(DesignerStrings.Barcode_CheckDigitWrong) },
        { Symbology.UpcE, "12345", nameof(DesignerStrings.Barcode_UpcE_Length) },
        { Symbology.UpcE, "012345678", nameof(DesignerStrings.Barcode_UpcE_Length) },
        { Symbology.UpcE, "2123456", nameof(DesignerStrings.Barcode_UpcE_NumberSystem) },
        { Symbology.UpcE, "01234566", nameof(DesignerStrings.Barcode_CheckDigitWrong) },
        // Nullunterdrückung: letzte Ziffer 3 → dritte nicht 0–2, 4 → vierte nicht 0, 5–9 → fünfte nicht 0
        { Symbology.UpcE, "0000005", nameof(DesignerStrings.Barcode_UpcE_ZeroSuppression) },
        { Symbology.UpcE, "1000005", nameof(DesignerStrings.Barcode_UpcE_ZeroSuppression) },
        { Symbology.UpcE, "0003507", nameof(DesignerStrings.Barcode_UpcE_ZeroSuppression) },
        { Symbology.UpcE, "0102094", nameof(DesignerStrings.Barcode_UpcE_ZeroSuppression) },
        { Symbology.UpcE, "0250093", nameof(DesignerStrings.Barcode_UpcE_ZeroSuppression) },
        { Symbology.UpcE, "120453", nameof(DesignerStrings.Barcode_UpcE_ZeroSuppression) },
        { Symbology.UpcE, "0121453", nameof(DesignerStrings.Barcode_UpcE_ZeroSuppression) },
        { Symbology.UpcE, "0122453", nameof(DesignerStrings.Barcode_UpcE_ZeroSuppression) },
        { Symbology.UpcE, "01230540", nameof(DesignerStrings.Barcode_UpcE_ZeroSuppression) },
        { Symbology.Interleaved2of5, "1234567", nameof(DesignerStrings.Barcode_Itf_Even) },
        { Symbology.Interleaved2of5, "12 34", nameof(DesignerStrings.Barcode_DigitsOnly) },
        { Symbology.Codabar, "12345", nameof(DesignerStrings.Barcode_Codabar_StartStop) },
        { Symbology.Codabar, "a12345b", nameof(DesignerStrings.Barcode_Codabar_StartStop) },
        { Symbology.Codabar, "A12X45B", nameof(DesignerStrings.Barcode_Codabar_Character) },
        { Symbology.QrCode, "", nameof(DesignerStrings.Barcode_Empty) },
        { Symbology.QrCode, new string('9', 8000), nameof(DesignerStrings.Barcode_TooLongCapacity) },
        { Symbology.Gs1DataMatrix, "ABC", nameof(DesignerStrings.Barcode_Gs1_Syntax) },
        { Symbology.Aztec, "", nameof(DesignerStrings.Barcode_Empty) },
    };

    [Theory]
    [MemberData(nameof(ValidContents))]
    public void Gueltiger_Inhalt_ergibt_Module(Symbology symbology, string content)
    {
        var result = BarcodeEncoder.Encode(symbology, content, s_default);
        Assert.True(result.Success, result.Error);
        Assert.Null(result.Error);
        Assert.Equal(BarcodeEncoder.IsTwoDimensional(symbology), result.IsTwoDimensional);
        Assert.True(result.Columns > 0);
        if (result.IsTwoDimensional)
        {
            Assert.True(result.Rows > 1);
            Assert.Null(result.HumanReadableText);
        }
        else
        {
            // 1D: eine Zeile, beginnt und endet mit einem Strich (keine Ruhezone)
            Assert.Equal(1, result.Rows);
            Assert.True(result.Modules![0, 0]);
            Assert.True(result.Modules![0, result.Columns - 1]);
            Assert.False(string.IsNullOrEmpty(result.HumanReadableText));
        }
    }

    [Theory]
    [MemberData(nameof(InvalidContents))]
    public void Ungueltiger_Inhalt_ergibt_uebersetzten_Fehler_statt_Ausnahme(Symbology symbology, string content, string messageKey)
    {
        var result = BarcodeEncoder.Encode(symbology, content, s_default);
        Assert.False(result.Success);
        Assert.Null(result.Modules);
        Assert.Equal(0, result.Rows);
        Assert.Equal(0, result.Columns);
        Assert.False(string.IsNullOrWhiteSpace(result.Error));
        Assert.Equal(BarcodeEncoder.IsTwoDimensional(symbology), result.IsTwoDimensional);

        // Die Meldung stammt aus der deutschen Sprachdatei (Tests laufen auf Deutsch)
        var pattern = DesignerStrings.ResourceManager.GetString(messageKey, CultureInfo.GetCultureInfo("de"))!;
        var fixedPart = pattern.Split('{')[0];
        Assert.StartsWith(fixedPart, result.Error, StringComparison.Ordinal);
    }

    [Fact]
    public void Undefinierter_Typ_ergibt_Fehler_statt_Ausnahme()
    {
        var unknown = (Symbology)99;
        var result = BarcodeEncoder.Encode(unknown, "12345", s_default);
        Assert.False(result.Success);
        Assert.Equal(DesignerStrings.Barcode_UnknownType, result.Error);

        // Auch Layout und Renderer werfen nicht, sondern melden bzw. markieren das Objekt
        var item = new BarcodeItem { Symbology = unknown, Content = "12345" };
        Assert.NotNull(Plakette.Core.Rendering.LabelLayout.Measure(item, "12345", 203).Error);
        using var bitmap = Plakette.Tests.Rendering.RenderTestSupport.Render(203, item);
        Assert.NotNull(bitmap);
    }

    [Fact]
    public void Fehlermeldung_folgt_der_Sprache_der_Oberflaeche()
    {
        var previous = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
            Assert.Equal("The barcode has no content.", BarcodeEncoder.Encode(Symbology.Ean13, "", s_default).Error);
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("de");
            Assert.Equal("Der Barcode hat keinen Inhalt.", BarcodeEncoder.Encode(Symbology.Ean13, "", s_default).Error);
            Assert.Equal("Die Prüfziffer ist falsch: erwartet 7, gefunden 8.", BarcodeEncoder.Encode(Symbology.Ean13, "5901234123458", s_default).Error);
            Assert.Equal("Die Prüfziffer des Datenbezeichners (01) ist falsch: erwartet 3, gefunden 4.", BarcodeEncoder.Encode(Symbology.Gs1_128, "(01)09521234543214", s_default).Error);
            Assert.Equal("Der Datenbezeichner (17) braucht ein gültiges Datum als JJMMTT; „261399“ ist keines.", BarcodeEncoder.Encode(Symbology.Gs1_128, "(17)261399", s_default).Error);
            Assert.StartsWith("Die Daten des Datenbezeichners (21) enthalten das Zeichen U+0020, das GS1 nicht erlaubt", BarcodeEncoder.Encode(Symbology.Gs1DataMatrix, "(21)AB CD", s_default).Error, StringComparison.Ordinal);
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
            Assert.Equal("The check digit of the application identifier (01) is wrong: expected 3, found 4.", BarcodeEncoder.Encode(Symbology.Gs1_128, "(01)09521234543214", s_default).Error);
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }

    [Fact]
    public void Bibliotheksfehler_werden_uebersetzt()
    {
        Assert.Equal("Die Daten des Datenbezeichners (01) brauchen genau 14 Ziffern; der Inhalt hat 3.", BarcodeEncoder.Encode(Symbology.Gs1_128, "(01)123", s_default).Error);
        Assert.Equal("Der Inhalt ist für diesen Barcode-Typ zu lang (höchstens 256 Zeichen).", BarcodeEncoder.Encode(Symbology.Code128, new string('A', 3000), s_default).Error);
        Assert.Equal("Die Daten des Datenbezeichners (10) haben eine ungültige Länge.", BarcodeEncoder.Encode(Symbology.Gs1DataMatrix, "(10)" + new string('A', 21), s_default).Error);
        Assert.Equal("Der Inhalt enthält an Stelle 3 ein kaputtes Zeichen (unvollständiges Unicode-Surrogatpaar).", BarcodeEncoder.Encode(Symbology.QrCode, "ab\uD83D", s_default).Error);

        Assert.Equal("Der Inhalt ist für diesen Barcode-Typ zu kurz (mindestens 3 Zeichen).", BarcodeEncoder.TranslateLibraryMessage("Error 362: Input length 2 too short (minimum 3) (retval: 5)"));
        Assert.Equal("Der Inhalt ist für diesen Barcode-Typ zu lang.", BarcodeEncoder.TranslateLibraryMessage("Error 561: Input too long for ECC level H, requires 1309 codewords (maximum 1276) (retval: 5)"));
        Assert.Equal("(4101) ist kein bekannter GS1-Datenbezeichner.", BarcodeEncoder.TranslateLibraryMessage("Error 260: Invalid AI (4101) (retval: 6)"));
        Assert.Equal(DesignerStrings.Barcode_Gs1_Syntax, BarcodeEncoder.TranslateLibraryMessage("Error 253: Malformed AI in input (brackets don't match) (retval: 6)"));
        Assert.Equal(DesignerStrings.Barcode_Gs1_Control, BarcodeEncoder.TranslateLibraryMessage("Error 251: Control characters are not supported by GS1 (retval: 6)"));
        // Unbekannte Meldung: englischer Text der Bibliothek ohne Fehlernummer
        Assert.Equal("Der Inhalt lässt sich nicht als Barcode kodieren: Something new", BarcodeEncoder.TranslateLibraryMessage("Error 999: Something new (retval: 9)"));
        Assert.Equal("Invalid data length for AI (01)", BarcodeEncoder.CleanLibraryMessage("Error 259: Invalid data length for AI (01) (retval: 6)"));
        Assert.Equal("-", BarcodeEncoder.CleanLibraryMessage(null));
    }

    [Fact]
    public void Einzelnes_Surrogat_ist_ein_Fehler()
    {
        // nicht als Theoriedaten: xunit ersetzt einzelne Surrogate beim Übertragen der Testfälle durch U+FFFD
        foreach (var symbology in Enum.GetValues<Symbology>().Where(BarcodeEncoder.IsSupported))
            foreach (var content in new[] { "\uD83D", "ok\uDE00", "\uDE00\uD83D", "12\uD83D34" })
            {
                var result = BarcodeEncoder.Encode(symbology, content, s_default);
                Assert.False(result.Success, $"{symbology}: {result.Error}");
                Assert.StartsWith("Der Inhalt enthält an Stelle ", result.Error, StringComparison.Ordinal);
            }
    }

    [Fact]
    public void Gueltige_Surrogatpaare_und_GS1_Datenbezeichner()
    {
        Assert.True(BarcodeEncoder.Encode(Symbology.QrCode, "Smile \uD83D\uDE00", s_default).Success);
        Assert.Null(BarcodeEncoder.BrokenSurrogate("a\uD83D\uDE00b"));
        Assert.Equal(0, BarcodeEncoder.BrokenSurrogate("\uDE00"));
        Assert.Equal(1, BarcodeEncoder.BrokenSurrogate("a\uD83D"));
        foreach (var gs1 in new[] { "(00)123456789012345675", "(17)261231", "(3103)000123", "(410)1234567890128", "(99)ABC", "(01)09521234543213(10)ABC(21)12345",
            "(17)261200", "(11)240229", "(7006)261231", "(7003)2612312359", "(253)1234567890128ABC", "(8003)01234567890128X",
            "(21)AB!\"%&'*+,-./:;", "(10)<=>?_z", "(02)09521234543213(37)12(400)A-1/2" })
        {
            var result = BarcodeEncoder.Encode(Symbology.Gs1_128, gs1, s_default);
            Assert.True(result.Success, gs1 + ": " + result.Error);
        }
        Assert.Equal(14, BarcodeRules.Gs1FixedLength("01"));
        Assert.Equal(6, BarcodeRules.Gs1FixedLength("3103"));
        Assert.Null(BarcodeRules.Gs1FixedLength("3922"));
        Assert.Null(BarcodeRules.Gs1FixedLength("10"));
        Assert.Equal(13, BarcodeRules.Gs1FixedLength("414"));
        Assert.Null(BarcodeRules.Gs1FixedLength("418"));
    }

    [Theory]
    [InlineData("0000000")]
    [InlineData("0000001")]
    [InlineData("0000002")]
    [InlineData("0123453")]
    [InlineData("0129453")]
    [InlineData("0123154")]
    [InlineData("0123415")]
    [InlineData("1999999")]
    public void UpcE_gueltige_Nullunterdrueckung(string content) =>
        Assert.True(BarcodeEncoder.Encode(Symbology.UpcE, content, s_default).Success, content);

    [Fact]
    public void UpcE_Nullunterdrueckung_meldet_die_Stelle()
    {
        var previous = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("de");
            Assert.Equal("Die sechs UPC-E-Ziffern 000005 sind keine gültige Nullunterdrückung: Ist die letzte Ziffer 5, muss Ziffer 5 zwischen 1 und 9 liegen.",
                BarcodeEncoder.Encode(Symbology.UpcE, "0000005", s_default).Error);
            Assert.Equal("Die sechs UPC-E-Ziffern 250093 sind keine gültige Nullunterdrückung: Ist die letzte Ziffer 3, muss Ziffer 3 zwischen 3 und 9 liegen.",
                BarcodeEncoder.Encode(Symbology.UpcE, "0250093", s_default).Error);
            Assert.Equal("Die Daten des Datenbezeichners (10) enthalten eine Klammer. Klammern umschließen nur Datenbezeichner und können nicht Teil der Daten sein.",
                BarcodeEncoder.Encode(Symbology.Gs1_128, "(10)AB)CD", s_default).Error);
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
            Assert.Equal("The six UPC-E digits 102094 are not a valid zero suppression: if the last digit is 4, digit 4 must be between 1 and 9.",
                BarcodeEncoder.Encode(Symbology.UpcE, "0102094", s_default).Error);
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }

    [Fact]
    public void Itf_mit_Pruefziffer_braucht_ungerade_Laenge()
    {
        var withCheck = new BarcodeOptions { CheckDigit = true };
        Assert.True(BarcodeEncoder.Encode(Symbology.Interleaved2of5, "1234567", withCheck).Success);
        var error = BarcodeEncoder.Encode(Symbology.Interleaved2of5, "12345678", withCheck);
        Assert.False(error.Success);
        Assert.Contains("ungerade", error.Error, StringComparison.Ordinal);
        Assert.Equal("12345670", BarcodeEncoder.Encode(Symbology.Interleaved2of5, "1234567", withCheck).HumanReadableText);
    }

    [Fact]
    public void Pruefziffern_werden_ergaenzt()
    {
        Assert.Equal("5901234123457", BarcodeEncoder.Encode(Symbology.Ean13, "590123412345", s_default).HumanReadableText);
        Assert.Equal("96385074", BarcodeEncoder.Encode(Symbology.Ean8, "9638507", s_default).HumanReadableText);
        Assert.Equal("036000291452", BarcodeEncoder.Encode(Symbology.UpcA, "03600029145", s_default).HumanReadableText);
        Assert.Equal("01234565", BarcodeEncoder.Encode(Symbology.UpcE, "123456", s_default).HumanReadableText);
        Assert.Equal("01234565", BarcodeEncoder.Encode(Symbology.UpcE, "0123456", s_default).HumanReadableText);
        // Code 39 zeigt Start-/Stoppzeichen (Standard an, wie ^B3); ohne sie wie 0.1
        Assert.Equal("*CODE 39R*", BarcodeEncoder.Encode(Symbology.Code39, "CODE 39", new BarcodeOptions { CheckDigit = true }).HumanReadableText);
        Assert.Equal("CODE 39R", BarcodeEncoder.Encode(Symbology.Code39, "CODE 39", new BarcodeOptions { CheckDigit = true, ShowStartStop = false }).HumanReadableText);
        Assert.Equal("CODE 39", BarcodeEncoder.Encode(Symbology.Code39, "CODE 39", s_default with { ShowStartStop = false }).HumanReadableText);
        Assert.Equal("(01)09521234543213", BarcodeEncoder.Encode(Symbology.Gs1_128, "(01)09521234543213", s_default).HumanReadableText);
    }

    [Theory]
    [InlineData("590123412345", 7)]
    [InlineData("400638133393", 1)]
    [InlineData("03600029145", 2)]
    [InlineData("9638507", 4)]
    [InlineData("1234567", 0)]
    public void Pruefziffer_Modulo_10(string digits, int expected) => Assert.Equal(expected, BarcodeRules.Mod10CheckDigit(digits));

    [Theory]
    [InlineData("CODE 39", 'R')]
    [InlineData("A", 'A')]
    [InlineData("%%", '+')]
    public void Pruefzeichen_Code39_Modulo_43(string content, char expected) => Assert.Equal(expected, BarcodeRules.Code39CheckCharacter(content));

    [Theory]
    [InlineData('0', "123450", "01200000345")]
    [InlineData('0', "123451", "01210000345")]
    [InlineData('0', "123452", "01220000345")]
    [InlineData('0', "123453", "01230000045")]
    [InlineData('0', "123454", "01234000005")]
    [InlineData('1', "123456", "11234500006")]
    [InlineData('0', "123459", "01234500009")]
    public void UpcE_wird_zu_UpcA_erweitert(char numberSystem, string six, string expected) =>
        Assert.Equal(expected, BarcodeRules.ExpandUpcE(numberSystem, six));

    [Fact]
    public void Qr_Fehlerkorrektur_veraendert_die_Groesse()
    {
        var low = BarcodeEncoder.Encode(Symbology.QrCode, "Plakette QR Fehlerkorrektur", new BarcodeOptions { QrErrorCorrection = QrErrorCorrection.L });
        var high = BarcodeEncoder.Encode(Symbology.QrCode, "Plakette QR Fehlerkorrektur", new BarcodeOptions { QrErrorCorrection = QrErrorCorrection.H });
        Assert.True(high.Columns > low.Columns);
        Assert.Equal(high.Rows, high.Columns);
    }

    [Fact]
    public void Data_Matrix_ist_quadratisch()
    {
        var result = BarcodeEncoder.Encode(Symbology.Gs1DataMatrix, "(01)09521234543213(10)ABC", s_default);
        Assert.True(result.Success, result.Error);
        Assert.Equal(result.Rows, result.Columns);
    }

    [Fact]
    public void Kodierung_ist_deterministisch()
    {
        foreach (var symbology in Enum.GetValues<Symbology>().Where(BarcodeEncoder.IsSupported))
        {
            var content = symbology switch
            {
                Symbology.Gs1_128 or Symbology.Gs1DataMatrix => "(01)09521234543213",
                Symbology.Ean13 => "590123412345",
                Symbology.Ean8 => "9638507",
                Symbology.UpcA => "03600029145",
                Symbology.UpcE => "0123456",
                Symbology.Codabar => "A123B",
                _ when B6.SymbologyRoundTripTests.Samples.TryGetValue(symbology, out var sample) => sample.Content,
                _ => "123456",
            };
            var a = BarcodeEncoder.Encode(symbology, content, s_default);
            var b = BarcodeEncoder.Encode(symbology, content, s_default);
            Assert.True(a.Success, $"{symbology}: {a.Error}");
            Assert.Equal(a.Modules!.Cast<bool>(), b.Modules!.Cast<bool>());
        }
    }

    [Fact]
    public void Optionen_aus_dem_Objekt()
    {
        var item = new BarcodeItem { CheckDigit = true, QrErrorCorrection = QrErrorCorrection.Q };
        var options = BarcodeOptions.FromItem(item);
        Assert.True(options.CheckDigit);
        Assert.Equal(QrErrorCorrection.Q, options.QrErrorCorrection);
        Assert.Equal(new BarcodeOptions(), BarcodeOptions.FromItem(new BarcodeItem()));
        Assert.Throws<ArgumentNullException>(() => BarcodeOptions.FromItem(null!));
    }

    [Fact]
    public void Zweidimensionale_Typen()
    {
        var twoD = Enum.GetValues<Symbology>().Where(BarcodeEncoder.IsSupported).Where(BarcodeEncoder.IsTwoDimensional).ToHashSet();
        Assert.Equal([Symbology.QrCode, Symbology.DataMatrix, Symbology.Gs1DataMatrix, Symbology.Pdf417, Symbology.Aztec, Symbology.Gs1QrCode,
            Symbology.MicroQrCode, Symbology.MicroPdf417, Symbology.MaxiCode, Symbology.Gs1DigitalLinkQr, Symbology.Gs1DigitalLinkDataMatrix], twoD.Order());
        Assert.True(BarcodeEncoder.IsTwoDimensional(Symbology.MaxiCode));
        Assert.False(BarcodeEncoder.IsTwoDimensional(Symbology.Itf14));
        Assert.True(BarcodeEncoder.UsesRatio(Symbology.Codabar));
        Assert.False(BarcodeEncoder.UsesRatio(Symbology.Code128));
    }

    [Fact]
    public void Typen_ohne_Kodierung_sind_noch_nicht_dargestellt()
    {
        // Ohne öffentliche oder prüfbare Kodierung (B6, docs/limitations.md): ein klarer Fehler statt eines falschen Barcodes
        var unsupported = Enum.GetValues<Symbology>().Where(s => !BarcodeEncoder.IsSupported(s)).ToList();
        Assert.Equal([Symbology.Anker, Symbology.IntelligentMail, Symbology.Bc412, Symbology.CodablockF, Symbology.GridMatrix], unsupported);
        foreach (var symbology in unsupported)
        {
            var result = BarcodeEncoder.Encode(symbology, "123456", s_default);
            Assert.False(result.Success);
            Assert.Equal($"Der Barcode-Typ „{SymbologyNames.DisplayName(symbology)}“ wird in dieser Version noch nicht dargestellt.", result.Error);
        }
        Assert.Equal("EAN-13 + 2", SymbologyNames.DisplayName(Symbology.Ean13Plus2));
    }

    [Fact]
    public void Null_als_Inhalt_ist_leer()
    {
        var result = BarcodeEncoder.Encode(Symbology.Code128, null!, s_default);
        Assert.Equal("Der Barcode hat keinen Inhalt.", result.Error);
    }

    [Fact]
    public void Ergebnis_Ok_und_Fail()
    {
        var ok = BarcodeResult.Ok(new bool[1, 3], false);
        Assert.True(ok.Success);
        Assert.Equal(3, ok.Columns);
        Assert.Null(BarcodeResult.Ok(new bool[2, 2], true, "x").HumanReadableText);
        Assert.Throws<ArgumentException>(() => BarcodeResult.Fail(" ", false));
        Assert.Throws<ArgumentNullException>(() => BarcodeResult.Ok(null!, false));
    }
}
