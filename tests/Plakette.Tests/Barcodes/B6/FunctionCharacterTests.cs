// SPDX-License-Identifier: MIT
using Plakette.Core.Barcodes;
using Plakette.Core.Barcodes.Symbologies;
using Plakette.Core.Data;
using Plakette.Core.Model;

namespace Plakette.Tests.Barcodes.B6;

/// <summary>
/// Funktionszeichen &lt;FNC1&gt; … &lt;FNC4&gt; in den Barcode-Kodierern (DA-615 … DA-618, DA-623/624): Code 128 mit
/// eigenen Symbolzeichen, GS1 aus FNC1 am Anfang, FNC1 als Gruppentrenner in 2D-Codes, Fehler in anderen Typen, ZPL.
/// </summary>
public sealed class FunctionCharacterTests
{
    private static readonly string F1 = SpecialCharacters.Fnc1.ToString(), F2 = SpecialCharacters.Fnc2.ToString(),
        F3 = SpecialCharacters.Fnc3.ToString(), F4 = SpecialCharacters.Fnc4.ToString();

    private static BarcodeResult Encode(Symbology symbology, string content) =>
        BarcodeEncoder.Encode(symbology, content, new BarcodeOptions());

    private static int[] Symbols(Symbology symbology, string content)
    {
        var result = Encode(symbology, content);
        Assert.True(result.Success, result.Error);
        return result.Symbol!.Code128Symbols!;
    }

    [Fact]
    public void Code_128_kodiert_alle_vier_Funktionszeichen_als_eigene_Symbolzeichen()
    {
        var symbols = Symbols(Symbology.Code128, "AB" + F1 + "C" + F2 + "D" + F3 + "E" + F4 + "x");
        Assert.Contains(Code128.Fnc1, symbols);
        Assert.Contains(Code128.Fnc2, symbols);
        Assert.Contains(Code128.Fnc3, symbols);
        // FNC4 im Codesatz B ist der Wert 100
        Assert.Equal(Code128.StartB, symbols[0]);
        Assert.Contains(Code128.CodeB, symbols);
        // Die Module ergeben wieder dieselben Zeichen
        var result = Encode(Symbology.Code128, "AB" + F1 + "C" + F2 + "D" + F3 + "E" + F4 + "x");
        Assert.Equal(symbols, Code128.Decode(result.Symbol!.Row));
        // Klarschrift ohne Funktionszeichen
        Assert.Equal("ABCDEx", result.HumanReadableText);
    }

    [Fact]
    public void Code_128_mit_FNC1_am_Anfang_wird_als_GS1_gelesen()
    {
        var item = new BarcodeItem { Symbology = Symbology.Code128, Content = F1 + "0109521234543213" + "10ABC" + F1 + "21XYZ", ModuleWidthDots = 2, HeightMm = 10 };
        using var bitmap = BarcodeRoundTripTests.RenderAlone(item, 203);
        var read = BarcodeTestReader.Read(bitmap, Symbology.Code128);
        Assert.Single(read);
        Assert.Equal("(01)09521234543213(10)ABC(21)XYZ", read[0].Text);
        // Start C mit FNC1, dann Ziffernpaare
        var symbols = Symbols(Symbology.Code128, item.Content);
        Assert.Equal([Code128.StartC, Code128.Fnc1, 1, 9], symbols[..4]);
    }

    [Fact]
    public void Feste_Codesaetze_kodieren_ihre_Funktionszeichen()
    {
        Assert.Equal([Code128.StartA, 33, Code128.Fnc1, 34, Code128.CodeA], Symbols(Symbology.Code128A, "A" + F1 + "B" + F4));
        Assert.Equal([Code128.StartB, 65, Code128.Fnc3, Code128.CodeB], Symbols(Symbology.Code128B, "a" + F3 + F4));
        Assert.Equal([Code128.StartC, Code128.Fnc1, 12, 34, Code128.Fnc1, 56], Symbols(Symbology.Code128C, F1 + "1234" + F1 + "56"));
        Assert.False(Encode(Symbology.Code128C, "12" + F2 + "34").Success);
        Assert.False(Encode(Symbology.Code128C, "123" + F1 + "4").Success);
    }

    [Fact]
    public void Manuelle_Kodierung_nimmt_Funktionszeichen_wie_die_Umschaltfolgen()
    {
        var options = new BarcodeOptions { Code128Mode = Code128Mode.Manual };
        var withChars = BarcodeEncoder.Encode(Symbology.Code128, ">:A" + F1 + "B" + F2, options);
        var withEscapes = BarcodeEncoder.Encode(Symbology.Code128, ">:A>8B>3", options);
        Assert.True(withChars.Success, withChars.Error);
        Assert.Equal(withEscapes.Symbol!.Code128Symbols, withChars.Symbol!.Code128Symbols);
    }

    [Fact]
    public void Zeichen_alter_Vorlagen_gelten_in_Code_128_als_Funktionszeichen()
    {
        // ¼ ½ ¾ ¿ (Alt+0188 … 0191, DA-623/624) sind in Code 128 nicht kodierbar und gelten als FNC1 … FNC4
        Assert.Equal(Symbols(Symbology.Code128, "AB" + F1 + "C"), Symbols(Symbology.Code128, "AB¼C"));
        Assert.Equal(Symbols(Symbology.Code128B, "x" + F4), Symbols(Symbology.Code128B, "x¿"));
        // In 2D-Codes bleibt ¼ ein Zeichen
        var qr = Encode(Symbology.QrCode, "¼");
        Assert.True(qr.Success, qr.Error);
        Assert.Null(qr.Symbol!.Gs1FromFnc1);
    }

    [Fact]
    public void GS1_128_nimmt_unformatierte_Daten_mit_FNC1()
    {
        var raw = Encode(Symbology.Gs1_128, F1 + "0109521234543213" + "10ABC" + F1 + "17261231");
        var brackets = Encode(Symbology.Gs1_128, "(01)09521234543213(10)ABC(17)261231");
        Assert.True(raw.Success, raw.Error);
        Assert.Equal(brackets.Symbol!.Code128Symbols, raw.Symbol!.Code128Symbols);
        Assert.Equal("(01)09521234543213(10)ABC(17)261231", raw.HumanReadableText);
        // Klammerschreibweise mit FNC1 dazwischen: die Trenner setzt der Kodierer
        var mixed = Encode(Symbology.Gs1_128, F1 + "(01)09521234543213(10)ABC" + F1 + "(17)261231");
        Assert.Equal(brackets.Symbol!.Code128Symbols, mixed.Symbol!.Code128Symbols);
        // Nicht zerlegbar: übersetzter Fehler
        var broken = Encode(Symbology.Gs1_128, F1 + "9");
        Assert.False(broken.Success);
        Assert.False(Encode(Symbology.Gs1_128, "(01)09521234543213" + F2).Success);
    }

    [Fact]
    public void Unformatierte_GS1_Daten_werden_nach_dem_Katalog_zerlegt()
    {
        var elements = Gs1.ParseRaw("0109521234543213" + "3103000123" + "10ABC\u001D21X");
        Assert.NotNull(elements);
        Assert.Equal(["01", "3103", "10", "21"], elements.Select(e => e.Ai));
        Assert.Equal("ABC", elements[2].Data);
        Assert.Null(Gs1.ParseRaw("99"));
        Assert.Null(Gs1.ParseRaw("x1"));
    }

    public static TheoryData<Symbology> Gs1MatrixTypes() => new() { Symbology.QrCode, Symbology.DataMatrix, Symbology.Aztec, Symbology.Gs1QrCode, Symbology.Gs1DataMatrix };

    [Theory]
    [MemberData(nameof(Gs1MatrixTypes))]
    public void FNC1_am_Anfang_macht_2D_Codes_zu_GS1(Symbology symbology)
    {
        var item = new BarcodeItem { Symbology = symbology, Content = F1 + "0109521234543213" + "10ABC" + F1 + "21XYZ", ModuleWidthDots = 4 };
        var result = Encode(symbology, item.Content);
        Assert.True(result.Success, result.Error);
        Assert.Equal("(01)09521234543213(10)ABC(21)XYZ", result.Symbol!.Gs1FromFnc1);
        using var bitmap = BarcodeRoundTripTests.RenderAlone(item, 203);
        var read = BarcodeTestReader.Read(bitmap, symbology);
        Assert.Single(read);
        Assert.Equal("(01)09521234543213(10)ABC(21)XYZ", read[0].Text);
    }

    [Theory]
    [InlineData(Symbology.QrCode)]
    [InlineData(Symbology.DataMatrix)]
    [InlineData(Symbology.Aztec)]
    public void FNC1_in_der_Mitte_ist_ein_Gruppentrenner(Symbology symbology)
    {
        var result = Encode(symbology, "AB" + F1 + "CD");
        Assert.True(result.Success, result.Error);
        Assert.Equal("AB\u001DCD", result.Symbol!.NativeData);
        Assert.Null(result.Symbol.Gs1FromFnc1);
        var same = Encode(symbology, "AB\u001DCD");
        Assert.Equal(Flatten(same.Modules!), Flatten(result.Modules!));
    }

    [Theory]
    [InlineData(Symbology.Pdf417, 1)]
    [InlineData(Symbology.MicroPdf417, 1)]
    [InlineData(Symbology.MaxiCode, 1)]
    [InlineData(Symbology.MicroQrCode, 1)]
    [InlineData(Symbology.Code39, 1)]
    [InlineData(Symbology.Ean13, 1)]
    [InlineData(Symbology.QrCode, 2)]
    [InlineData(Symbology.DataMatrix, 3)]
    [InlineData(Symbology.Aztec, 4)]
    [InlineData(Symbology.Gs1DigitalLinkQr, 1)]
    public void Typen_ohne_das_Funktionszeichen_melden_einen_Fehler(Symbology symbology, int number)
    {
        var result = Encode(symbology, "12" + (char)(SpecialCharacters.Fnc1 + number - 1) + "34");
        Assert.False(result.Success);
        Assert.Contains("FNC" + number, result.Error, StringComparison.Ordinal);
    }

    private static bool[] Flatten(bool[,] modules) => [.. modules.Cast<bool>()];
}
