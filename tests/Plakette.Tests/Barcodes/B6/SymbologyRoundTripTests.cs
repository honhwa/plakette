// SPDX-License-Identifier: MIT
using Plakette.Core.Barcodes;
using Plakette.Core.Barcodes.Symbologies;
using Plakette.Core.Model;
using SkiaSharp;

namespace Plakette.Tests.Barcodes.B6;

/// <summary>
/// Rundlauf aller Typen ab Formatversion 2 (B6): rendern → lesen → gleicher Inhalt. Gelesen wird mit zxing-cpp; die
/// Typen, die zxing-cpp nicht liest (MSI, Plessey, Pharmacode, POSTNET, PLANET, RM4SCC, KIX), mit dem Prüfleser
/// <see cref="OwnBarcodeReader"/>.
/// </summary>
public sealed class SymbologyRoundTripTests
{
    /// <summary>Inhalt je Typ und was der Leser daraus liest (zxing in HRI-Schreibweise, Ziffern ohne Leerzeichen).</summary>
    internal static readonly Dictionary<Symbology, (string Content, string Expected)> Samples = new()
    {
        [Symbology.Code128A] = ("PLAKETTE-128A", "PLAKETTE-128A"),
        [Symbology.Code128B] = ("Plakette-128b", "Plakette-128b"),
        [Symbology.Code128C] = ("12345678", "12345678"),
        [Symbology.Code32] = ("12345678", "A123456788"),
        [Symbology.Code39FullAscii] = ("Plakette 39 ext!", "Plakette 39 ext!"),
        [Symbology.Code39TriOptic] = ("ABC123", "ABC123"),
        [Symbology.Dun14] = ("0401234567890", "(01)04012345678901"),
        [Symbology.Ean14] = ("0401234567890", "(01)04012345678901"),
        [Symbology.UpcCaseCode] = ("1001234567890", "(01)10012345678902"),
        [Symbology.Itf14] = ("1234567890123", "12345678901231"),
        [Symbology.Itf16] = ("123456789012345", "1234567890123452"),
        [Symbology.Sscc] = ("00401234560000001", "(00)004012345600000016"),
        [Symbology.Sscc18] = ("00401234560000001", "(00)004012345600000016"),
        [Symbology.Bookland] = ("978030640615 90000", "978030640615790000"),
        [Symbology.Ean13Plus2] = ("590123412345712", "590123412345712"),
        [Symbology.Ean13Plus5] = ("590123412345752495", "590123412345752495"),
        [Symbology.Ean8Plus2] = ("9638507412", "9638507412"),
        [Symbology.Ean8Plus5] = ("9638507412345", "9638507412345"),
        [Symbology.UpcAPlus2] = ("03600029145212", "003600029145212"),
        [Symbology.UpcAPlus5] = ("03600029145252495", "003600029145252495"),
        [Symbology.UpcEPlus2] = ("0123456512", "001234500006512"),
        [Symbology.UpcEPlus5] = ("0123456512345", "001234500006512345"),
        [Symbology.UpcE1] = ("123456", "0112345000062"),
        [Symbology.Msi] = ("1234567", "1234567"),
        [Symbology.Plessey] = ("12345ABCDEF", "12345ABCDEF"),
        [Symbology.Pharmacode] = ("1234", "1234"),
        [Symbology.Postnet] = ("12345", "12345"),
        [Symbology.Planet] = ("12345678901", "12345678901"),
        [Symbology.RoyalMail4State] = ("SN34RD1A", "SN34RD1A"),
        [Symbology.Kix] = ("1231FZ13XHS", "1231FZ13XHS"),
        [Symbology.Gs1DataBar] = ("0952123454321", "(01)09521234543213"),
        [Symbology.Gs1DataBarExpandedStacked] = ("(01)09521234543213(10)ABCDEF(21)12345", "(01)09521234543213(10)ABCDEF(21)12345"),
        [Symbology.Gs1QrCode] = ("(01)09521234543213(10)ABC123", "(01)09521234543213(10)ABC123"),
        [Symbology.MicroQrCode] = ("PLAKETTE 123", "PLAKETTE 123"),
        [Symbology.MicroPdf417] = ("Plakette MicroPDF", "Plakette MicroPDF"),
        [Symbology.MaxiCode] = ("PLAKETTE MAXICODE 1234", "PLAKETTE MAXICODE 1234"),
        [Symbology.Gs1DigitalLinkQr] = ("(01)09521234543213(10)ABC(17)261231", "https://id.gs1.org/01/09521234543213/10/ABC?17=261231"),
        [Symbology.Gs1DigitalLinkDataMatrix] = ("https://id.gs1.org/01/09521234543213/21/XYZ", "https://id.gs1.org/01/09521234543213/21/XYZ"),
    };

    public static TheoryData<Symbology, int, Rotation> Cases()
    {
        var data = new TheoryData<Symbology, int, Rotation>();
        foreach (var symbology in Samples.Keys)
        {
            foreach (var rotation in Enum.GetValues<Rotation>()) data.Add(symbology, 203, rotation);
            data.Add(symbology, 300, Rotation.R0);
        }
        return data;
    }

    [Fact]
    public void Jeder_kodierte_Typ_hat_einen_Rundlauf()
    {
        // Die 15 Typen von 0.1 prüft BarcodeRoundTripTests; hier alle übrigen, die Plakette kodiert
        var legacy = new[]
        {
            Symbology.Code128, Symbology.Gs1_128, Symbology.Code39, Symbology.Code93, Symbology.Ean13, Symbology.Ean8, Symbology.UpcA, Symbology.UpcE,
            Symbology.Interleaved2of5, Symbology.Codabar, Symbology.QrCode, Symbology.DataMatrix, Symbology.Gs1DataMatrix, Symbology.Pdf417, Symbology.Aztec,
        };
        foreach (var symbology in Enum.GetValues<Symbology>().Where(BarcodeEncoder.IsSupported).Except(legacy))
            Assert.True(Samples.ContainsKey(symbology), symbology.ToString());
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void Gerenderter_Barcode_wird_zurueckgelesen(Symbology symbology, int dpi, Rotation rotation)
    {
        var (content, expected) = Samples[symbology];
        var item = new BarcodeItem
        {
            Symbology = symbology,
            Content = content,
            ModuleWidthDots = dpi >= 300 ? 3 : 2,
            HeightMm = 12,
            Rotation = rotation,
            DataBarSegmentsPerRow = 4,
        };
        if (symbology is Symbology.Postnet or Symbology.Planet or Symbology.RoyalMail4State or Symbology.Kix) item.ModuleWidthDots = dpi >= 300 ? 5 : 4;
        // Der Prüfleser sucht Striche im ganzen Bild: ohne Klarschrift
        if (OwnBarcodeReader.Handles(symbology)) item.HumanReadable = HumanReadablePosition.None;
        // MicroPDF417 mit Zeilenhöhe 2 Module liest zxing-cpp erst ab 3 Punkten je Modul sicher
        if (symbology == Symbology.MicroPdf417) item.ModuleWidthDots = 3;
        Assert.Equal(expected, Read(item, dpi, rotation));
    }

    /// <summary>Rendert den Barcode allein und liest ihn (zxing-cpp oder Prüfleser); Ziffernfolgen ohne Leerzeichen.</summary>
    internal static string? Read(BarcodeItem item, int dpi, Rotation rotation)
    {
        using var bitmap = BarcodeRoundTripTests.RenderAlone(item, dpi);
        if (OwnBarcodeReader.Handles(item.Symbology)) return OwnBarcodeReader.Read(bitmap, item.Symbology, rotation);
        // Der MaxiCode-Leser von zxing-cpp findet nur ungedrehte Symbole
        using var upright = item.Symbology == Symbology.MaxiCode ? OwnBarcodeReader.Unrotate(bitmap, rotation) : bitmap.Copy();
        var read = BarcodeTestReader.Read(upright, item.Symbology);
        // EAN/UPC mit Zusatzcode: zxing-cpp liefert das Hauptsymbol zusätzlich allein
        if (read.Count > 1 && item.Symbology.ToString().Contains("Plus", StringComparison.Ordinal) || item.Symbology == Symbology.Bookland)
            read = [.. read.OrderByDescending(r => r.Text.Length).Take(1)];
        Assert.True(read.Count == 1, $"{item.Symbology} @ {dpi} dpi, {rotation}: {read.Count} Codes gelesen");
        string text = read[0].Text;
        return text.All(c => char.IsAsciiDigit(c) || c == ' ') ? text.Replace(" ", "", StringComparison.Ordinal) : text;
    }

    public static TheoryData<DataBarType, string, string> DataBarCases() => new()
    {
        { DataBarType.Omnidirectional, "09521234543213", "(01)09521234543213" },
        { DataBarType.Truncated, "0952123454321", "(01)09521234543213" },
        { DataBarType.Stacked, "0952123454321", "(01)09521234543213" },
        { DataBarType.StackedOmnidirectional, "0952123454321", "(01)09521234543213" },
        { DataBarType.Limited, "1501234567890", "(01)15012345678907" },
        { DataBarType.Expanded, "(01)09521234543213(3103)000123", "(01)09521234543213(3103)000123" },
        { DataBarType.ExpandedStacked, "(01)09521234543213(3103)000123(10)ABC", "(01)09521234543213(3103)000123(10)ABC" },
    };

    [Theory]
    [MemberData(nameof(DataBarCases))]
    public void GS1_DataBar_alle_Varianten_werden_zurueckgelesen(DataBarType type, string content, string expected)
    {
        var item = new BarcodeItem { Symbology = Symbology.Gs1DataBar, DataBarType = type, Content = content, ModuleWidthDots = 2, HeightMm = 10, DataBarSegmentsPerRow = 4 };
        Assert.Equal(expected, Read(item, 203, Rotation.R0));
    }

    [Theory]
    [InlineData(Code128Mode.A, "CODE-128 A")]
    [InlineData(Code128Mode.B, "Code-128 b")]
    [InlineData(Code128Mode.C, "0123456789")]
    public void Code128_Modi_werden_zurueckgelesen(Code128Mode mode, string content)
    {
        var item = new BarcodeItem { Symbology = Symbology.Code128, Code128Mode = mode, Content = content, ModuleWidthDots = 2 };
        Assert.Equal(content, Read(item, 203, Rotation.R0));
    }

    [Fact]
    public void Code128_manuell_mit_Codesatzwechsel_und_FNC1()
    {
        // Start B, „AB“, Code C, „1234“, Code B, „>“ (>0 wie ZPL ^BC; >< ist „^“)
        var item = new BarcodeItem { Symbology = Symbology.Code128, Code128Mode = Code128Mode.Manual, Content = ">:AB>51234>6>0", ModuleWidthDots = 2 };
        Assert.Equal("AB1234>", Read(item, 203, Rotation.R0));
        var symbols = Code128.EncodeManual(">:AB>51234>6>0").Values!;
        Assert.Equal([Code128.StartB, 33, 34, Code128.CodeC, 12, 34, Code128.CodeB, 30], symbols);
    }

    public static TheoryData<AztecFormat, int, string> AztecCases() => new()
    {
        { AztecFormat.Compact, 0, "Plakette" },
        { AztecFormat.Compact, 3, "Plakette" },
        { AztecFormat.Full, 0, "Plakette" },
        { AztecFormat.Full, 5, "Plakette" },
        { AztecFormat.Auto, 2, "Plakette" },
        { AztecFormat.Rune, 0, "123" },
    };

    [Theory]
    [MemberData(nameof(AztecCases))]
    public void Aztec_Formate_und_Schichten(AztecFormat format, int layers, string content)
    {
        var item = new BarcodeItem { Symbology = Symbology.Aztec, AztecFormat = format, AztecLayers = layers, Content = content, ModuleWidthDots = 3 };
        Assert.Equal(content, Read(item, 203, Rotation.R0));
        var symbol = BarcodeEncoder.Encode(Symbology.Aztec, content, BarcodeOptions.FromItem(item)).Symbol!;
        var (compact, actualLayers) = symbol.AztecSize!.Value;
        if (format == AztecFormat.Rune) Assert.Equal(0, actualLayers);
        if (format == AztecFormat.Compact) Assert.True(compact);
        if (format == AztecFormat.Full) Assert.False(compact);
        if (layers > 0) Assert.Equal(layers, actualLayers);
    }

    public static TheoryData<DataMatrixShape, int, int> DataMatrixCases() => new()
    {
        { DataMatrixShape.Square, 0, 0 },
        { DataMatrixShape.Square, 24, 24 },
        { DataMatrixShape.Rectangle, 0, 0 },
        { DataMatrixShape.Rectangle, 16, 48 },
        { DataMatrixShape.Dmre, 0, 0 },
        { DataMatrixShape.Dmre, 8, 64 },
        { DataMatrixShape.Dmre, 26, 40 },
    };

    [Theory]
    [MemberData(nameof(DataMatrixCases))]
    public void Data_Matrix_Formate_quadratisch_rechteckig_DMRE(DataMatrixShape shape, int rows, int columns)
    {
        var item = new BarcodeItem { Symbology = Symbology.DataMatrix, DataMatrixShape = shape, DataMatrixRows = rows, DataMatrixColumns = columns, Content = "PLAKETTE 2026", ModuleWidthDots = 3 };
        Assert.Equal("PLAKETTE 2026", Read(item, 203, Rotation.R0));
        var symbol = BarcodeEncoder.Encode(Symbology.DataMatrix, item.Content, BarcodeOptions.FromItem(item)).Symbol!;
        if (rows > 0) Assert.Equal((rows, columns), (symbol.Rows, symbol.Columns));
        if (shape == DataMatrixShape.Square) Assert.Equal(symbol.Rows, symbol.Columns);
        if (shape == DataMatrixShape.Rectangle) Assert.True(symbol.Columns > symbol.Rows);
    }

    [Theory]
    [InlineData(0, 0, 0, false)]
    [InlineData(5, 4, 0, false)]
    [InlineData(2, 3, 10, false)]
    [InlineData(1, 6, 0, true)]
    public void PDF417_Sicherheit_Spalten_Zeilen_verkuerzt(int security, int columns, int rows, bool truncated)
    {
        var item = new BarcodeItem
        {
            Symbology = Symbology.Pdf417, Content = "Plakette PDF417 Details", Pdf417Security = security, Pdf417Columns = columns, Pdf417Rows = rows,
            Pdf417Truncated = truncated, ModuleWidthDots = 2, Pdf417RowHeightFactor = 3,
        };
        Assert.Equal("Plakette PDF417 Details", Read(item, 203, Rotation.R0));
        var symbol = BarcodeEncoder.Encode(Symbology.Pdf417, item.Content, BarcodeOptions.FromItem(item)).Symbol!;
        if (rows > 0) Assert.Equal(rows, symbol.Rows);
        if (columns > 0) Assert.Equal(17 * columns + (truncated ? 35 : 69), symbol.Columns);
    }

    [Theory]
    [InlineData(1, QrErrorCorrection.L)]
    [InlineData(2, QrErrorCorrection.M)]
    [InlineData(4, QrErrorCorrection.Q)]
    public void Micro_QR_Versionen_und_Fehlerkorrektur(int version, QrErrorCorrection ec)
    {
        var item = new BarcodeItem { Symbology = Symbology.MicroQrCode, Content = "123", QrVersion = version, QrErrorCorrection = ec, ModuleWidthDots = 4 };
        Assert.Equal("123", Read(item, 203, Rotation.R0));
        var symbol = BarcodeEncoder.Encode(Symbology.MicroQrCode, "123", BarcodeOptions.FromItem(item)).Symbol!;
        Assert.Equal(9 + 2 * version, symbol.Rows);
    }

    [Theory]
    [InlineData(5, QrErrorCorrection.H)]
    [InlineData(10, QrErrorCorrection.L)]
    public void QR_feste_Version(int version, QrErrorCorrection ec)
    {
        var item = new BarcodeItem { Symbology = Symbology.QrCode, Content = "Plakette", QrVersion = version, QrErrorCorrection = ec, ModuleWidthDots = 2 };
        Assert.Equal("Plakette", Read(item, 203, Rotation.R0));
        Assert.Equal(17 + 4 * version, BarcodeEncoder.Encode(Symbology.QrCode, "Plakette", BarcodeOptions.FromItem(item)).Rows);
    }

    [Theory]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    public void MaxiCode_Modi_4_bis_6(int mode)
    {
        var item = new BarcodeItem { Symbology = Symbology.MaxiCode, MaxiCodeMode = mode, Content = "PLAKETTE " + mode };
        Assert.Equal("PLAKETTE " + mode, Read(item, 203, Rotation.R0));
    }

    [Theory]
    [InlineData(2, "152382802", "840", "001")]
    [InlineData(2, "12345", "840", "066")]
    [InlineData(3, "B1A2C3", "826", "001")]
    [InlineData(3, "W1T1JY", "826", "007")]
    public void MaxiCode_Modi_2_und_3_mit_strukturierter_Traegernachricht(int mode, string postal, string country, string service)
    {
        // UPS-Nachricht: Postleitzahl, Land und Service gehen in die Primärnachricht, der Leser setzt sie wieder ein
        const string RS = "\u001E", GS = "\u001D";
        string content = "[)>" + RS + "01" + GS + "96" + postal + GS + country + GS + service + GS + "1Z00004951" + GS + "UPSN" + GS + "06X610" + GS + "159"
            + GS + "1234567" + GS + "1/1" + GS + GS + "Y" + GS + "634 ALPHA DR" + GS + "PITTSBURGH" + GS + "PA" + RS + "\u0004";
        var item = new BarcodeItem { Symbology = Symbology.MaxiCode, MaxiCodeMode = mode, Content = content };
        // zxing-cpp zeigt Steuerzeichen in der HRI-Schreibweise als Bildzeichen ␞ ␝ ␄
        static string Controls(string? text) => (text ?? "").Replace('␞', '\u001E').Replace('␝', '\u001D').Replace('␄', '\u0004').Replace('␠', ' ')
            .Replace("<GS>", "\u001D", StringComparison.Ordinal);
        Assert.Equal(content, Controls(Read(item, 300, Rotation.R0)));
        var zpl = Plakette.Core.Zpl.ZplWriter.Write(new LabelDocument { Setup = { Dpi = 300 }, Items = [item] }, Plakette.Core.Data.ResolvedLabel.Empty, 1);
        // ^BD verlangt feste Längen (ZPL-004): Modus 2 neun Ziffern (sonst Grafik), Modus 3 sechs Zeichen (aufgefüllt)
        if (mode == 2 && postal.Length != 9)
        {
            Assert.DoesNotContain("^BD", zpl, StringComparison.Ordinal);
            Assert.Contains("^GFA", zpl, StringComparison.Ordinal);
        }
        else
        {
            Assert.Contains("^BD" + mode + ",1,1", zpl, StringComparison.Ordinal);
            Assert.Contains("^FD" + service + country + (mode == 3 ? postal.PadRight(6) : postal) + "[)>", zpl, StringComparison.Ordinal);
        }
        // Ohne Kopf: Postleitzahl GS Land GS Service GS Rest
        var plain = new BarcodeItem { Symbology = Symbology.MaxiCode, MaxiCodeMode = mode, Content = postal + GS + country + GS + service + GS + "HELLO" };
        Assert.Equal(plain.Content, Controls(Read(plain, 300, Rotation.R0)));
        var wrong = BarcodeEncoder.Encode(Symbology.MaxiCode, "HELLO", new BarcodeOptions { MaxiCodeMode = mode });
        Assert.NotNull(wrong.Error);
    }

    [Theory]
    [InlineData("2x11")]
    [InlineData("3x6")]
    [InlineData("4x4")]
    public void MicroPDF417_Version(string version)
    {
        var item = new BarcodeItem { Symbology = Symbology.MicroPdf417, Content = "AB12", MicroPdfVersion = version, ModuleWidthDots = 4 };
        var encoded = BarcodeEncoder.Encode(Symbology.MicroPdf417, "AB12", BarcodeOptions.FromItem(item));
        if (encoded.Error is not null) return;
        Assert.Equal("AB12", Read(item, 203, Rotation.R0));
    }

    [Theory]
    [InlineData(Symbology.Code39, "CODE39", "CODE39")]
    [InlineData(Symbology.Interleaved2of5, "12345670", "12345670")]
    [InlineData(Symbology.Codabar, "A1234B", "A1234B")]
    [InlineData(Symbology.Msi, "1234567", "12345674")]
    public void Leerraumkorrektur_Zeichenabstand_und_Ruhezonen_bleiben_lesbar(Symbology symbology, string content, string expected)
    {
        var item = new BarcodeItem
        {
            Symbology = symbology, Content = content, ModuleWidthDots = 3, SpaceCorrectionDots = 1, InterCharacterGap = 2, QuietZones = true,
            CheckDigit = symbology == Symbology.Msi,
        };
        Assert.Equal(expected, Read(item, 203, Rotation.R0));
    }

    [Theory]
    [InlineData(BearerBar.Horizontal)]
    [InlineData(BearerBar.Frame)]
    public void ITF14_mit_Traegerbalken_lesbar(BearerBar bearer)
    {
        var item = new BarcodeItem { Symbology = Symbology.Itf14, Content = "1234567890123", BearerBar = bearer, BearerBarThickness = 3, QuietZones = true, ModuleWidthDots = 2 };
        Assert.Equal("12345678901231", Read(item, 203, Rotation.R0));
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void Gespiegelte_Barcodes_liest_zxing_gespiegelt(bool horizontal, bool vertical)
    {
        var item = new BarcodeItem { Symbology = Symbology.QrCode, Content = "gespiegelt", MirrorHorizontal = horizontal, MirrorVertical = vertical, ModuleWidthDots = 3 };
        using var bitmap = BarcodeRoundTripTests.RenderAlone(item, 203);
        // Waagerecht gespiegelt = senkrecht gespiegelt und um 180° gedreht; zxing-cpp liest gespiegelte QR-Codes
        var read = BarcodeTestReader.Read(bitmap, Symbology.QrCode);
        Assert.Single(read);
        Assert.Equal("gespiegelt", read[0].Text);
    }
}
