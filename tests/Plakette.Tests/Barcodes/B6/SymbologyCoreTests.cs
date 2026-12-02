// SPDX-License-Identifier: MIT
using System.Globalization;
using Plakette.Core.Barcodes;
using Plakette.Core.Barcodes.Symbologies;
using CheckDigits = Plakette.Core.Barcodes.Symbologies.CheckDigits;
using Plakette.Core.Data;
using Plakette.Core.Model;
using Plakette.Core.Rendering;
using Plakette.Core.Resources;
using Zx = ZXingCpp;

namespace Plakette.Tests.Barcodes.B6;

/// <summary>Bausteine der Kodierung (B6): Code-128-Tafel, Prüfziffern, GS1, Digital Link, Inhaltsmaske, strukturierter Inhalt.</summary>
public sealed class SymbologyCoreTests
{
    // ---------------- Code 128 ----------------

    [Fact]
    public void Code128_Tafel_stimmt_mit_der_Bibliothek_ueberein()
    {
        // Jeder Wert 0 … 102 kommt in einem der Inhalte vor (Codesatz A/B über Steuer- und Kleinbuchstaben, C über Ziffern)
        var contents = new List<string>();
        for (int c = 32; c < 127; c++) contents.Add("A" + (char)c + "B");
        for (int c = 1; c < 32; c++) contents.Add("A\u0001" + (char)c + "Z");
        for (int n = 0; n < 100; n++) contents.Add(n.ToString("00", CultureInfo.InvariantCulture) + "1234");
        var seen = new HashSet<int>();
        foreach (var content in contents)
        {
            var modules = ZxingCreator.Create(Zx.BarcodeFormat.Code128, null, content, ZxingCreator.Read.Linear);
            var row = new bool[modules.GetLength(1)];
            for (int x = 0; x < row.Length; x++) row[x] = modules[0, x];
            var symbols = Code128.Decode(row);
            Assert.NotNull(symbols);
            Assert.Equal(row, Code128.Modules(symbols));
            foreach (var s in symbols) seen.Add(s);
        }
        Assert.True(seen.Count >= 100, $"nur {seen.Count} Werte geprüft");
    }

    [Theory]
    [InlineData('A', "AB\u0009C", new[] { Code128.StartA, 33, 34, 73, 35 })]
    [InlineData('B', "Ab", new[] { Code128.StartB, 33, 66 })]
    [InlineData('C', "1234", new[] { Code128.StartC, 12, 34 })]
    public void Code128_feste_Codesaetze(char set, string content, int[] expected) => Assert.Equal(expected, Code128.EncodeFixed(set, content).Values);

    [Theory]
    [InlineData('A', "ab", nameof(BarcodeStrings.Barcode_Code128A_Character))]
    [InlineData('B', "\u0009", nameof(BarcodeStrings.Barcode_Code128B_Character))]
    [InlineData('C', "123", nameof(BarcodeStrings.Barcode_Code128C_Even))]
    [InlineData('C', "12A4", nameof(BarcodeStrings.Barcode_Code128C_Digits))]
    public void Code128_feste_Codesaetze_melden_falsche_Zeichen(char set, string content, string key)
    {
        string? message = Code128.EncodeFixed(set, content).Error;
        Assert.NotNull(message);
        Assert.Equal(KeyText(key, message!), message);
    }

    [Theory]
    [InlineData(">", nameof(BarcodeStrings.Barcode_Code128Manual_Incomplete))]
    [InlineData(">;12>5", nameof(BarcodeStrings.Barcode_Code128Manual_Invalid))]
    [InlineData(">X", nameof(BarcodeStrings.Barcode_Code128Manual_Invalid))]
    [InlineData(">9AB", nameof(BarcodeStrings.Barcode_Code128Manual_PairsA))]
    [InlineData(">996", nameof(BarcodeStrings.Barcode_Code128Manual_PairsA))]
    [InlineData(">:A>4", nameof(BarcodeStrings.Barcode_Code128Manual_Incomplete))]
    [InlineData(">;12>0", nameof(BarcodeStrings.Barcode_Code128Manual_Invalid))]
    public void Code128_manuell_meldet_ungueltige_Folgen(string content, string key)
    {
        string? message = Code128.EncodeManual(content).Error;
        Assert.NotNull(message);
        Assert.Equal(KeyText(key, message!), message);
    }

    [Fact]
    public void Code128_Daten_fuer_BC_im_Modus_N()
    {
        // ZPL-001/002: Codesatz A als Ziffernpaare, „>“ als >0, „^“ als ><
        Assert.Equal(">:AB>512>6x>0", Code128.ZplData([Code128.StartB, 33, 34, Code128.CodeC, 12, Code128.CodeB, 'x' - 32, '>' - 32]));
        Assert.Equal(">;>810>6AB", Code128.ZplData([Code128.StartC, Code128.Fnc1, 10, Code128.CodeB, 33, 34]));
        Assert.Equal(">93373", Code128.ZplData([Code128.StartA, 33, 73]));
        Assert.Equal(">:a><b>=c>1", Code128.ZplData([Code128.StartB, 'a' - 32, 62, 'b' - 32, 94, 'c' - 32, 95]));
        Assert.Equal(">:AB>473CD", Code128.ZplData([Code128.StartB, 33, 34, Code128.Shift, 73, 35, 36]));
        Assert.Equal(">93334>4x89", Code128.ZplData([Code128.StartA, 33, 34, Code128.Shift, 'x' - 32, 89]));
    }

    // ---------------- Prüfziffern ----------------

    [Theory]
    [InlineData("7992739871", 3)]
    [InlineData("1234567", 4)]
    public void Luhn(string digits, int expected) => Assert.Equal(expected, CheckDigits.LuhnDigit(digits));

    [Theory]
    [InlineData("1234567", 4)]
    [InlineData("0", 0)]
    public void Modulo_11(string digits, int expected) => Assert.Equal(expected, CheckDigits.Mod11Digit(digits));

    [Fact]
    public void Codabar_Modulo_16_und_Code32()
    {
        // Summe der Werte A(16) 1 2 3 4 B(17) = 43 → 43 mod 16 = 11 → Ergänzung 5
        Assert.Equal('5', CheckDigits.Codabar16("A1234B"));
        Assert.Equal(8, CheckDigits.Code32("12345678"));
    }

    [Fact]
    public void MSI_Pruefziffern_je_Verfahren()
    {
        Assert.Equal("4", OwnEncoders.MsiCheck("1234567", CheckDigits.Luhn));
        Assert.Equal("41", OwnEncoders.MsiCheck("1234567", CheckDigits.Mod1010));
        Assert.Equal("4", OwnEncoders.MsiCheck("1234567", CheckDigits.Mod11));
        Assert.StartsWith("4", OwnEncoders.MsiCheck("1234567", CheckDigits.Mod1110), StringComparison.Ordinal);
        var withCheck = BarcodeEncoder.Encode(Symbology.Msi, "12345674", new BarcodeOptions { CheckDigit = true, CheckDigitProvided = true });
        Assert.True(withCheck.Success, withCheck.Error);
        var wrong = BarcodeEncoder.Encode(Symbology.Msi, "12345675", new BarcodeOptions { CheckDigit = true, CheckDigitProvided = true });
        Assert.False(wrong.Success);
    }

    [Fact]
    public void Plessey_CRC_ist_zwei_Hex_Zeichen_im_Klartext()
    {
        var result = BarcodeEncoder.Encode(Symbology.Plessey, "12AB", new BarcodeOptions());
        Assert.True(result.Success, result.Error);
        Assert.Equal(6, result.HumanReadableText!.Length);
        Assert.StartsWith("12AB", result.HumanReadableText, StringComparison.Ordinal);
        Assert.Equal("12AB", BarcodeEncoder.Encode(Symbology.Plessey, "12AB", new BarcodeOptions { CheckDigitInText = false }).HumanReadableText);
    }

    [Theory]
    [InlineData(Symbology.Code39, "CODE", CheckDigits.Mod11)]
    [InlineData(Symbology.Codabar, "A1B", CheckDigits.Mod43)]
    public void Unbekanntes_Verfahren_ist_ein_Fehler(Symbology symbology, string content, string algorithm)
    {
        var result = BarcodeEncoder.Encode(symbology, content, new BarcodeOptions { CheckDigit = true, CheckDigitAlgorithm = algorithm });
        Assert.Equal(Text(BarcodeStrings.Barcode_Algorithm_Unknown, algorithm), result.Error);
    }

    // ---------------- GS1 ----------------

    [Theory]
    [InlineData("(253)1234567890128ABC", null)]
    [InlineData("(8010)ABC-12/#", null)]
    [InlineData("(8010)abc", "8010")]
    [InlineData("(4307)DEU", "4307")]
    [InlineData("(3922)123", null)]
    [InlineData("(421)276ABC", null)]
    [InlineData("(7007)2601012601", null)]
    public void GS1_Katalog_prueft_Laenge_und_Zeichensatz(string content, string? failingAi)
    {
        string? error = Gs1.Validate(content);
        if (failingAi is null) Assert.Null(error);
        else Assert.Contains(failingAi, error!, StringComparison.Ordinal);
    }

    [Fact]
    public void GS1_Pruefziffern_werden_ergaenzt_wenn_gewuenscht()
    {
        Assert.Equal("(01)09521234543213(10)A1", Gs1.CompleteCheckDigits("(01)0952123454321(10)A1", true));
        Assert.Equal("(01)0952123454321(10)A1", Gs1.CompleteCheckDigits("(01)0952123454321(10)A1", false));
        Assert.Equal("(00)004012345600000016", Gs1.CompleteCheckDigits("(00)00401234560000001", true));
        var item = new BarcodeItem { Symbology = Symbology.Gs1_128, Content = "(01)0952123454321", CheckDigit = true };
        Assert.Equal("(01)09521234543213", BarcodeEncoder.Encode(item.Symbology, item.Content, BarcodeOptions.FromItem(item)).HumanReadableText);
    }

    [Fact]
    public void GS1_Ausgaben_Klammern_unformatiert_Digital_Link()
    {
        var elements = Gs1.Parse("(01)09521234543213(10)AB/1(17)261231(3103)000123")!;
        Assert.Equal("[01]09521234543213[10]AB/1[17]261231[3103]000123", Gs1.Format(elements, "[", "]"));
        Assert.Equal("0109521234543213" + "10AB/1\u001D" + "17261231" + "3103000123", Gs1.FormatRaw(elements));
        Assert.Equal("https://id.gs1.org/01/09521234543213/10/AB%2F1?17=261231&3103=000123", Gs1.ToDigitalLink(elements));
        Assert.Equal("https://example.com/x/01/09521234543213/10/AB%2F1?17=261231&3103=000123", Gs1.ToDigitalLink(elements, "https://example.com/x/"));
        Assert.Throws<FormatException>(() => Gs1.ToDigitalLink(Gs1.Parse("(10)ABC")!));
    }

    [Theory]
    [InlineData("https://id.gs1.org/01/09521234543213", true)]
    [InlineData("https://id.gs1.org/01/09521234543213/22/A/10/B/21/C?17=261231", true)]
    [InlineData("https://shop.example/produkte/01/09521234543213/21/7", true)]
    [InlineData("https://id.gs1.org/01/09521234543214", false)]
    [InlineData("https://id.gs1.org/01/09521234543213/21/A/10/B", false)]
    [InlineData("https://id.gs1.org/10/ABC", false)]
    [InlineData("ftp://id.gs1.org/01/09521234543213", false)]
    [InlineData("https://id.gs1.org/01/09521234543213?17=261399", false)]
    public void GS1_Digital_Link_wird_geprueft(string uri, bool valid) => Assert.Equal(valid, Gs1.ValidateDigitalLink(uri) is null);

    // ---------------- Inhaltsmaske und Regeln ----------------

    [Theory]
    [InlineData("AD951", "**C - **/*/", '*', "ADC - 95/1/")]
    [InlineData("AD9", "**C - **/*/", '*', "ADC - 9")]
    [InlineData("AD951XY", "**-***", '*', "AD-951XY")]
    [InlineData("12\n34", "#-#-#-#", '#', "1-2\n-3-4")]
    [InlineData("ABC", "", '*', "ABC")]
    public void Inhaltsmaske(string data, string mask, char character, string expected) => Assert.Equal(expected, ContentMask.Apply(mask, character.ToString(), data));

    [Fact]
    public void Inhaltsregeln_pruefen_Zeichen_und_Laenge_vor_der_Maske()
    {
        var rules = new ContentRules { Allowed = AllowedCharacters.Digits, MinLength = 3, MaxLength = 5, Mask = "##.##", MaskCharacter = "#" };
        Assert.Equal("12.34", ContentMask.ApplyRules(rules, "1234", out var error));
        Assert.Null(error);
        ContentMask.ApplyRules(rules, "12A4", out error);
        Assert.Equal(Text(BarcodeStrings.Barcode_Rules_Character, "A"), error);
        ContentMask.ApplyRules(rules, "12", out error);
        Assert.Equal(Text(BarcodeStrings.Barcode_Rules_MinLength, 3, 2), error);
        ContentMask.ApplyRules(rules, "123456", out error);
        Assert.Equal(Text(BarcodeStrings.Barcode_Rules_MaxLength, 5, 6), error);
        ContentMask.ApplyRules(new ContentRules { MaxLength = 4, FixedLength = true }, "123", out error);
        Assert.Equal(Text(BarcodeStrings.Barcode_Rules_FixedLength, 4, 3), error);
    }

    [Theory]
    [InlineData(AllowedCharacters.Hexadecimal, "0F", "0G")]
    [InlineData(AllowedCharacters.Code39, "AB-1", "ab")]
    [InlineData(AllowedCharacters.Code128C, "12", "1A")]
    [InlineData(AllowedCharacters.Codabar, "A12B", "A1E")]
    [InlineData(AllowedCharacters.Custom, "xyx", "xz")]
    public void Zeichenvorraete_der_Regeln(AllowedCharacters allowed, string ok, string bad)
    {
        var rules = new ContentRules { Allowed = allowed, CustomCharacters = "xy" };
        Assert.Null(ContentMask.Disallowed(rules, ok));
        Assert.NotNull(ContentMask.Disallowed(rules, bad));
    }

    // ---------------- Strukturierter Inhalt ----------------

    [Fact]
    public void HIBC_primaer_sekundaer_verkettet_mit_Pruefzeichen()
    {
        var f = new HibcFunction
        {
            LabelerId = "A123", Product = "BJC5D6E71", UnitOfMeasure = "1", Mode = HibcMode.Primary,
        };
        string primary = StructuredContent.Hibc(f, s => s);
        Assert.Equal("+A123BJC5D6E711" + CheckDigits.Code39("+A123BJC5D6E711"), primary);

        f.Mode = HibcMode.Concatenated;
        f.SecondaryFormat = HibcSecondaryFormat.PlusDollarDollar;
        f.DateFormat = HibcDateFormat.Yyjjj;
        f.Date = "26045";
        f.Lot = "LOT7";
        string concatenated = StructuredContent.Hibc(f, s => s);
        Assert.Equal("+A123BJC5D6E711/$$526045LOT7" + CheckDigits.Code39("+A123BJC5D6E711/$$526045LOT7"), concatenated);

        f.Mode = HibcMode.Secondary;
        f.SecondaryFormat = HibcSecondaryFormat.PlusDollarPlus;
        f.Serial = "SN1";
        Assert.Equal("+$+SN1" + CheckDigits.Code39("+$+SN1"), StructuredContent.Hibc(f, s => s));

        // Als Code 39 lesbar
        var item = new BarcodeItem { Symbology = Symbology.Code39, Content = concatenated, ModuleWidthDots = 2 };
        Assert.Equal(concatenated, SymbologyRoundTripTests.Read(item, 203, Rotation.R0));
    }

    [Fact]
    public void HIBC_getrennter_Sekundaercode_traegt_das_Verbindungszeichen()
    {
        var f = new HibcFunction { Mode = HibcMode.Secondary, SecondaryFormat = HibcSecondaryFormat.PlusDollar, Lot = "L1", PrimaryFunction = "Primär" };
        string Resolve(string s) => s == "{Primär}" ? "+A123BJC51H" : s;
        string secondary = StructuredContent.Hibc(f, Resolve);
        Assert.Equal("+$L1H" + CheckDigits.Code39("+$L1H"), secondary);
    }

    [Theory]
    [InlineData("1234", "BJC", "1")]
    [InlineData("A123", "", "1")]
    [InlineData("A123", "BJC", "X")]
    public void HIBC_meldet_falsche_Felder(string lic, string product, string unit)
    {
        var f = new HibcFunction { LabelerId = lic, Product = product, UnitOfMeasure = unit, Mode = HibcMode.Primary };
        Assert.Throws<FormatException>(() => StructuredContent.Hibc(f, s => s));
    }

    [Fact]
    public void MH10_und_Transfer_Syntax_ISO_15434()
    {
        string mh10 = StructuredContent.Mh10([("1P", "ABC123"), ("Q", "10"), ("1T", "L5")]);
        Assert.Equal("1PABC123\u001DQ10\u001D1TL5", mh10);
        Assert.Throws<FormatException>(() => StructuredContent.Mh10([("Q", "1O")]));
        Assert.Throws<FormatException>(() => StructuredContent.Mh10([("P1", "x")]));

        string message = StructuredContent.TransferSyntax(
        [
            new TransferSyntaxBlock { Format = TransferSyntaxFormat.Mh10, Elements = ["1PABC123", "Q10"] },
            new TransferSyntaxBlock { Format = TransferSyntaxFormat.Gs1, Elements = ["0109521234543213"] },
        ], s => s);
        Assert.Equal("[)>\u001E06\u001D1PABC123\u001DQ10\u001E05\u001D0109521234543213\u001E\u0004", message);
        Assert.Null(StructuredContent.ValidateTransferSyntax(message));
        Assert.NotNull(StructuredContent.ValidateTransferSyntax("[)>06\u001D1P"));

        // Data Matrix liest den Umschlag als ISO/IEC 15434
        var item = new BarcodeItem { Symbology = Symbology.DataMatrix, Content = message, ModuleWidthDots = 3 };
        using var bitmap = BarcodeRoundTripTests.RenderAlone(item, 203);
        var read = BarcodeTestReader.Read(bitmap, Symbology.DataMatrix);
        Assert.Equal(Zx.ContentType.ISO15434, Assert.Single(read).ContentType);
        var broken = BarcodeEncoder.Encode(Symbology.DataMatrix, "[)>\u001E06\u001D1PX", new BarcodeOptions());
        Assert.Equal(BarcodeStrings.Barcode_Tds_Envelope, broken.Error);
    }

    [Fact]
    public void MaxiCode_Nachricht_und_Intelligent_Mail()
    {
        var maxi = new MaxiCodeFunction
        {
            PostalCode = "15238", PostalCodeExtension = "2802", CountryCode = "840", ServiceClass = "001", TrackingNumber = "1Z00004951",
            Scac = "UPSN", AccountNumber = "06X610", PickupDay = "159", ShipmentId = "1234567", PackageOf = "1/1", Weight = "10",
            AddressValidation = "Y", Address = "634 ALPHA DR", City = "PITTSBURGH", State = "PA",
        };
        string message = StructuredContent.MaxiCode(maxi, s => s);
        Assert.StartsWith("[)>\u001E01\u001D96152382802\u001D840\u001D001\u001D1Z00004951\u001DUPSN", message, StringComparison.Ordinal);
        Assert.EndsWith("PA\u001E\u0004", message, StringComparison.Ordinal);
        maxi.CountryCode = "DE";
        Assert.Throws<FormatException>(() => StructuredContent.MaxiCode(maxi, s => s));

        var imb = new IntelligentMailFunction { BarcodeId = "00", ServiceType = "270", MailerId = "103502", SerialNumber = "017632894", RoutingCode = "52000" };
        Assert.Equal("0027010350201763289452000", StructuredContent.IntelligentMail(imb, s => s));
        imb.BarcodeId = "09";
        Assert.Throws<FormatException>(() => StructuredContent.IntelligentMail(imb, s => s));
    }

    // ---------------- Fähigkeiten ----------------

    [Fact]
    public void Faehigkeiten_je_Symbologie()
    {
        var ean = SymbologyCapabilities.Of(Symbology.Ean13);
        Assert.True(ean.DescenderBars && ean.QuietZoneMarkers && !ean.Mask && ean.CheckDigit == CheckDigitSupport.Mandatory);
        var code39 = SymbologyCapabilities.Of(Symbology.Code39);
        Assert.True(code39.Ratio && code39.InterCharacterGap && code39.StartStop && code39.CheckDigit == CheckDigitSupport.Optional);
        Assert.Equal([CheckDigits.Luhn, CheckDigits.Mod1010, CheckDigits.Mod11, CheckDigits.Mod1110], SymbologyCapabilities.Of(Symbology.Msi).Algorithms);
        Assert.False(SymbologyCapabilities.Of(Symbology.Sscc).HumanReadable);
        Assert.False(SymbologyCapabilities.Of(Symbology.Itf14).QuietZones);
        Assert.False(SymbologyCapabilities.Of(Symbology.Gs1_128).CustomFont);
        Assert.True(SymbologyCapabilities.Of(Symbology.QrCode).TwoDimensional);
        Assert.True(SymbologyCapabilities.Of(Symbology.CodablockF).Hidden);
        Assert.False(SymbologyCapabilities.Of(Symbology.Dun14).HumanReadableAbove);
    }

    private static string KeyText(string key, string message)
    {
        // Die Meldung beginnt wie der übersetzte Text bis zum ersten Platzhalter
        string pattern = BarcodeStrings.ResourceManager.GetString(key, CultureInfo.CurrentUICulture) ?? key;
        int brace = pattern.IndexOf('{', StringComparison.Ordinal);
        return brace > 0 && message.StartsWith(pattern[..brace], StringComparison.Ordinal) ? message : pattern;
    }

    private static string Text(string pattern, params object[] args) => string.Format(CultureInfo.CurrentCulture, pattern, args);
}
