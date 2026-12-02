// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Text;
using Plakette.Core.Model;
using Plakette.Core.Resources;
using Zx = ZXingCpp;

namespace Plakette.Core.Barcodes.Symbologies;

// 2D-Codes: QR (auch GS1, Digital Link), Micro QR, Data Matrix (Formate, GS1, Digital Link), PDF417, MicroPDF417,
// Aztec (Formate, Schichten, Rune), MaxiCode (Modus 2–6); Codepage und Tilde-Folgen
internal static partial class SymbolEncoder
{
    /// <summary>Data-Matrix-Größen (Zeilen × Spalten) in der Reihenfolge der Größennummern der Bibliothek (1 …).</summary>
    internal static readonly (int Rows, int Columns)[] DataMatrixSizes =
    [
        (10, 10), (12, 12), (14, 14), (16, 16), (18, 18), (20, 20), (22, 22), (24, 24), (26, 26), (32, 32), (36, 36), (40, 40),
        (44, 44), (48, 48), (52, 52), (64, 64), (72, 72), (80, 80), (88, 88), (96, 96), (104, 104), (120, 120), (132, 132),
        (144, 144),
        (8, 18), (8, 32), (12, 26), (12, 36), (16, 36), (16, 48),
        (8, 48), (8, 64), (8, 80), (8, 96), (8, 120), (8, 144), (12, 64), (12, 88), (16, 64), (20, 36), (20, 44), (20, 64),
        (22, 48), (24, 48), (24, 64), (26, 40), (26, 48), (26, 64),
    ];

    /// <summary>Erste Größennummer der rechteckigen Formate bzw. der DMRE-Formate.</summary>
    private const int DataMatrixFirstRectangle = 25, DataMatrixFirstDmre = 31;

    /// <summary>MicroPDF417: erlaubte Spalten × Zeilen (ISO/IEC 24728).</summary>
    internal static readonly (int Columns, int Rows)[] MicroPdfSizes =
    [
        (1, 11), (1, 14), (1, 17), (1, 20), (1, 24), (1, 28),
        (2, 8), (2, 11), (2, 14), (2, 17), (2, 20), (2, 23), (2, 26),
        (3, 6), (3, 8), (3, 10), (3, 12), (3, 15), (3, 20), (3, 26), (3, 32), (3, 38), (3, 44),
        (4, 4), (4, 6), (4, 8), (4, 10), (4, 12), (4, 15), (4, 20), (4, 26), (4, 32), (4, 38), (4, 44),
    ];

    /// <summary>Kantenlängen voller Aztec-Codes je Schichtzahl 1 … 32 (mit Referenzgitter).</summary>
    internal static readonly int[] AztecFullSizes =
    [
        19, 23, 27, 31, 37, 41, 45, 49, 53, 57, 61, 67, 71, 75, 79, 83, 87, 91, 95, 101, 105, 109, 113, 117, 121, 125, 131, 135, 139, 143, 147, 151,
    ];

    private static EncodedSymbol EncodeMatrix(Symbology symbology, string content, BarcodeOptions o)
    {
        // Transfer Data Syntax (ISO/IEC 15434): Umschlag und Blöcke prüfen, bevor ein unlesbares Format gedruckt wird
        if (symbology is Symbology.QrCode or Symbology.DataMatrix or Symbology.Pdf417 or Symbology.MicroPdf417 or Symbology.Aztec or Symbology.MaxiCode
            && StructuredContent.ValidateTransferSyntax(content) is { } envelope)
            throw new BarcodeEncodeException(envelope);
        if (FunctionCharacters.Contains(content)) return EncodeWithFnc1(symbology, content, o);
        return EncodeMatrixCore(symbology, content, o);
    }

    /// <summary>
    /// 2D-Code mit FNC1 (andere Funktionszeichen meldet <see cref="FunctionCharacters.Prepare"/>): am Anfang bzw. bei den
    /// GS1-Typen sind es GS1-Daten (Klammerschreibweise, Trenner setzt der Kodierer als FNC1), sonst ein Gruppentrenner
    /// U+001D – so überträgt ihn ein Leser.
    /// </summary>
    private static EncodedSymbol EncodeWithFnc1(Symbology symbology, string content, BarcodeOptions o)
    {
        if (symbology is Symbology.Gs1QrCode or Symbology.Gs1DataMatrix || content[0] == Data.SpecialCharacters.Fnc1)
        {
            string brackets = FunctionCharacters.Gs1Brackets(content);
            var symbol = symbology switch
            {
                Symbology.QrCode or Symbology.Gs1QrCode => Qr(brackets, o, gs1: true),
                Symbology.DataMatrix or Symbology.Gs1DataMatrix => DataMatrix(brackets, o, gs1: true),
                _ => Aztec(brackets, o, gs1: true),
            };
            return symbol with { Gs1FromFnc1 = brackets, NativeData = null };
        }
        string data = FunctionCharacters.Fnc1AsSeparator(content);
        return EncodeMatrixCore(symbology, data, o) with { NativeData = data };
    }

    private static EncodedSymbol EncodeMatrixCore(Symbology symbology, string content, BarcodeOptions o) => symbology switch
    {
        Symbology.QrCode => Qr(content, o, gs1: false),
        Symbology.Gs1QrCode => Qr(content, o, gs1: true),
        Symbology.Gs1DigitalLinkQr => Qr(DigitalLink(content), o with { CodePage = null, TildeEscapes = false }, gs1: false),
        Symbology.MicroQrCode => MicroQr(content, o),
        Symbology.DataMatrix => DataMatrix(content, o, gs1: false),
        Symbology.Gs1DataMatrix => DataMatrix(content, o, gs1: true),
        Symbology.Gs1DigitalLinkDataMatrix => DataMatrix(DigitalLink(content), o with { CodePage = null, TildeEscapes = false }, gs1: false),
        Symbology.Pdf417 => Pdf417(content, o),
        Symbology.MicroPdf417 => MicroPdf417(content, o),
        Symbology.Aztec => Aztec(content, o),
        Symbology.MaxiCode => MaxiCode(content, o),
        _ => throw new BarcodeEncodeException(Format(DesignerStrings.Render_SymbologyNotYetSupported, SymbologyNames.DisplayName(symbology))),
    };

    // ---------------- QR ----------------

    private static EncodedSymbol Qr(string content, BarcodeOptions o, bool gs1)
    {
        var options = new List<string> { "ecLevel=" + EcLetter(o.QrErrorCorrection) };
        if (o.QrVersion > 0) options.Add("version=" + Math.Clamp(o.QrVersion, 1, 40).ToString(CultureInfo.InvariantCulture));
        string data = content;
        byte[]? bytes = null;
        if (gs1)
        {
            if (BarcodeRules.Gs1(content) is { } error) throw new BarcodeEncodeException(error);
            options.Add("gs1");
        }
        else
        {
            CheckQrEncoding(content, o.QrEncoding);
            (bytes, var eci) = Bytes(content, o);
            if (eci is not null) options.Add(eci);
        }
        var modules = ZxingCreator.Create(Zx.BarcodeFormat.QRCode, string.Join(",", options), data, ZxingCreator.Read.Matrix, bytes);
        return new EncodedSymbol { Shape = SymbolShape.Matrix, Modules = modules, QuietAround = 4, NativeData = data };
    }

    private static EncodedSymbol MicroQr(string content, BarcodeOptions o)
    {
        var options = new List<string> { "ecLevel=" + EcLetter(o.QrErrorCorrection) };
        if (o.QrVersion > 0)
        {
            if (o.QrVersion > 4) throw new BarcodeEncodeException(Format(BarcodeStrings.Barcode_MicroQr_Version, o.QrVersion));
            options.Add("version=" + o.QrVersion.ToString(CultureInfo.InvariantCulture));
        }
        CheckQrEncoding(content, o.QrEncoding);
        var (bytes, eci) = Bytes(content, o);
        if (eci is not null) options.Add(eci);
        var modules = ZxingCreator.Create(Zx.BarcodeFormat.MicroQRCode, string.Join(",", options), content, ZxingCreator.Read.Matrix, bytes);
        return new EncodedSymbol { Shape = SymbolShape.Matrix, Modules = modules, QuietAround = 2 };
    }

    private static string EcLetter(QrErrorCorrection level) => level switch
    {
        QrErrorCorrection.L => "L",
        QrErrorCorrection.Q => "Q",
        QrErrorCorrection.H => "H",
        _ => "M",
    };

    /// <summary>Zeichen des alphanumerischen QR-Modus.</summary>
    private const string QrAlphanumeric = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ $%*+-./:";

    /// <summary>Die gewählte QR-Kodierung muss zum Inhalt passen (die Segmente wählt der Kodierer selbst, optimal).</summary>
    private static void CheckQrEncoding(string content, QrEncoding encoding)
    {
        foreach (char c in content)
        {
            bool ok = encoding switch
            {
                QrEncoding.Numeric => char.IsAsciiDigit(c),
                QrEncoding.Alphanumeric => QrAlphanumeric.Contains(c, StringComparison.Ordinal),
                QrEncoding.Kanji => !char.IsAscii(c) && ShiftJis.Value.GetByteCount(c.ToString()) == 2,
                _ => true,
            };
            if (!ok) throw new BarcodeEncodeException(Format(BarcodeStrings.Barcode_Qr_EncodingCharacter, Code128.Show(c)));
        }
    }

    private static readonly Lazy<Encoding> ShiftJis = new(() => CodePagesEncodingProvider.Instance.GetEncoding(932,
        EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback) ?? Encoding.UTF8);

    // ---------------- GS1 Digital Link ----------------

    /// <summary>Inhalt als GS1 Digital Link: Klammerschreibweise wird umgewandelt, eine URI geprüft.</summary>
    private static string DigitalLink(string content)
    {
        string trimmed = content.Trim();
        if (trimmed.StartsWith('('))
        {
            if (BarcodeRules.Gs1(trimmed) is { } error) throw new BarcodeEncodeException(error);
            try
            {
                return Gs1.ToDigitalLink(Gs1.Parse(trimmed)!);
            }
            catch (FormatException ex)
            {
                throw new BarcodeEncodeException(ex.Message);
            }
        }
        if (Gs1.ValidateDigitalLink(trimmed) is { } invalid) throw new BarcodeEncodeException(invalid);
        return trimmed;
    }

    // ---------------- Data Matrix ----------------

    private static EncodedSymbol DataMatrix(string content, BarcodeOptions o, bool gs1)
    {
        var options = new List<string>();
        byte[]? bytes = null;
        if (gs1)
        {
            if (BarcodeRules.Gs1(content) is { } error) throw new BarcodeEncodeException(error);
            options.Add("gs1");
        }
        else
        {
            (bytes, var eci) = Bytes(content, o);
            if (eci is not null) options.Add(eci);
        }

        int first, last;
        switch (o.DataMatrixShape)
        {
            case DataMatrixShape.Rectangle:
                (first, last) = (DataMatrixFirstRectangle, DataMatrixFirstDmre - 1);
                break;
            case DataMatrixShape.Dmre:
                (first, last) = (DataMatrixFirstRectangle, DataMatrixSizes.Length);
                break;
            default:
                (first, last) = (1, DataMatrixFirstRectangle - 1);
                break;
        }
        if (o.DataMatrixRows > 0 || o.DataMatrixColumns > 0)
        {
            int index = Array.IndexOf(DataMatrixSizes, (o.DataMatrixRows, o.DataMatrixColumns)) + 1;
            if (index < first || index > last)
                throw new BarcodeEncodeException(Format(BarcodeStrings.Barcode_DataMatrix_Size, o.DataMatrixRows, o.DataMatrixColumns));
            options.Add("version=" + index.ToString(CultureInfo.InvariantCulture));
            return DataMatrixSymbol(ZxingCreator.Create(Zx.BarcodeFormat.DataMatrix, string.Join(",", options), content, ZxingCreator.Read.Matrix, bytes));
        }
        if (o.DataMatrixShape == DataMatrixShape.Square)
        {
            options.Add("forceSquare");
            return DataMatrixSymbol(ZxingCreator.Create(Zx.BarcodeFormat.DataMatrix, string.Join(",", options), content, ZxingCreator.Read.Matrix, bytes));
        }
        // Rechteckig bzw. DMRE automatisch: die kleinste passende Größe (nach Fläche) der Form
        BarcodeEncodeException? lastError = null;
        foreach (int index in Enumerable.Range(first, last - first + 1).OrderBy(i => DataMatrixSizes[i - 1].Rows * DataMatrixSizes[i - 1].Columns).ThenBy(i => i))
        {
            try
            {
                var sized = new List<string>(options) { "version=" + index.ToString(CultureInfo.InvariantCulture) };
                return DataMatrixSymbol(ZxingCreator.Create(Zx.BarcodeFormat.DataMatrix, string.Join(",", sized), content, ZxingCreator.Read.Matrix, bytes));
            }
            catch (BarcodeEncodeException ex)
            {
                lastError = ex;
            }
        }
        throw lastError ?? new BarcodeEncodeException(DesignerStrings.Barcode_TooLongCapacity);
    }

    private static EncodedSymbol DataMatrixSymbol(bool[,] modules) => new() { Shape = SymbolShape.Matrix, Modules = modules, QuietAround = 1 };

    /// <summary>Ist die Größe (Zeilen × Spalten) ein DMRE-Format (ohne Druckerbefehl)?</summary>
    internal static bool IsDmre(int rows, int columns) => Array.IndexOf(DataMatrixSizes, (rows, columns)) + 1 >= DataMatrixFirstDmre;

    // ---------------- PDF417, MicroPDF417 ----------------

    private static EncodedSymbol Pdf417(string content, BarcodeOptions o)
    {
        var options = new List<string>();
        if (o.Pdf417Security is { } security) options.Add("ecLevel=" + Math.Clamp(security, 0, 8).ToString(CultureInfo.InvariantCulture));
        if (o.Pdf417Columns > 0) options.Add("columns=" + Math.Clamp(o.Pdf417Columns, 1, 30).ToString(CultureInfo.InvariantCulture));
        if (o.Pdf417Rows > 0) options.Add("rows=" + Math.Clamp(o.Pdf417Rows, 3, 90).ToString(CultureInfo.InvariantCulture));
        var (bytes, eci) = Bytes(content, o);
        if (eci is not null) options.Add(eci);
        var modules = ZxingCreator.Create(o.Pdf417Truncated ? Zx.BarcodeFormat.CompactPDF417 : Zx.BarcodeFormat.PDF417, string.Join(",", options), content,
            ZxingCreator.Read.Matrix, bytes);
        var (distinct, rowModules) = DistinctRows(modules);
        if (o.Pdf417Rows > 0 && distinct.GetLength(0) != o.Pdf417Rows)
            throw new BarcodeEncodeException(Format(BarcodeStrings.Barcode_Pdf417_Rows, o.Pdf417Rows, distinct.GetLength(0)));
        return new EncodedSymbol
        {
            Shape = SymbolShape.Matrix,
            Modules = distinct,
            RowHeight = o.Pdf417RowHeightFactor is { } factor && double.IsFinite(factor) ? Math.Max(1.5, factor) : rowModules,
            QuietAround = 2,
        };
    }

    private static EncodedSymbol MicroPdf417(string content, BarcodeOptions o)
    {
        var options = new List<string>();
        (int Columns, int Rows)? requested = null;
        if (o.MicroPdfVersion is { Length: > 0 } version)
        {
            requested = ParseMicroPdfVersion(version) ?? throw new BarcodeEncodeException(Format(BarcodeStrings.Barcode_MicroPdf_Version, version));
            options.Add("columns=" + requested.Value.Columns.ToString(CultureInfo.InvariantCulture));
        }
        if (o.MicroPdfReaderInit) options.Add("readerInit");
        var (bytes, eci) = Bytes(content, o);
        if (eci is not null) options.Add(eci);
        var modules = ZxingCreator.Create(Zx.BarcodeFormat.MicroPDF417, string.Join(",", options), content, ZxingCreator.Read.Matrix, bytes);
        var (distinct, rowModules) = DistinctRows(modules);
        if (requested is { } size && distinct.GetLength(0) != size.Rows)
            throw new BarcodeEncodeException(Format(BarcodeStrings.Barcode_MicroPdf_Rows, size.Columns, size.Rows, distinct.GetLength(0)));
        return new EncodedSymbol
        {
            Shape = SymbolShape.Matrix,
            Modules = distinct,
            RowHeight = o.Pdf417RowHeightFactor is { } factor && double.IsFinite(factor) ? Math.Max(1.5, factor) : rowModules,
            QuietAround = 1,
        };
    }

    /// <summary>„2x11“ bzw. „2×11“ → (2, 11), wenn es eine Größe von MicroPDF417 ist.</summary>
    internal static (int Columns, int Rows)? ParseMicroPdfVersion(string text)
    {
        var parts = text.Trim().Split(['x', 'X', '×', '*'], StringSplitOptions.TrimEntries);
        if (parts.Length != 2 || !int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out int c)
            || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out int r)) return null;
        return Array.IndexOf(MicroPdfSizes, (c, r)) >= 0 ? (c, r) : null;
    }

    /// <summary>Fasst gleiche aufeinanderfolgende Bildzeilen zu einer Symbolzeile zusammen; Ergebnis mit Zeilenhöhe in Modulen.</summary>
    private static (bool[,] Rows, int RowModules) DistinctRows(bool[,] modules)
    {
        int height = modules.GetLength(0), width = modules.GetLength(1);
        var starts = new List<int> { 0 };
        for (int y = 1; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                if (modules[y, x] != modules[y - 1, x])
                {
                    starts.Add(y);
                    break;
                }
            }
        }
        var result = new bool[starts.Count, width];
        for (int r = 0; r < starts.Count; r++)
            for (int x = 0; x < width; x++) result[r, x] = modules[starts[r], x];
        int rowModules = starts.Count > 0 && height % starts.Count == 0 ? height / starts.Count : 2;
        return (result, rowModules);
    }

    // ---------------- Aztec ----------------

    private static EncodedSymbol Aztec(string content, BarcodeOptions o, bool gs1 = false)
    {
        if (o.AztecFormat == AztecFormat.Rune)
        {
            if (!int.TryParse(content, NumberStyles.None, CultureInfo.InvariantCulture, out int rune) || rune is < 0 or > 255)
                throw new BarcodeEncodeException(BarcodeStrings.Barcode_AztecRune_Range);
            var runeModules = ZxingCreator.Create(Zx.BarcodeFormat.AztecRune, null, rune.ToString(CultureInfo.InvariantCulture), ZxingCreator.Read.Matrix);
            return new EncodedSymbol { Shape = SymbolShape.Matrix, Modules = runeModules, AztecSize = (true, 0) };
        }
        var options = new List<string>();
        if (o.AztecErrorCorrectionPercent is { } percent)
            options.Add("ecLevel=" + (percent <= 10 ? 1 : percent <= 23 ? 2 : percent <= 36 ? 3 : 4).ToString(CultureInfo.InvariantCulture));
        byte[]? bytes = null;
        if (gs1)
        {
            if (BarcodeRules.Gs1(content) is { } error) throw new BarcodeEncodeException(error);
            options.Add("gs1");
        }
        else
        {
            (bytes, var eci) = Bytes(content, o);
            if (eci is not null) options.Add(eci);
        }

        IEnumerable<int> versions = (o.AztecFormat, o.AztecLayers) switch
        {
            (AztecFormat.Compact, > 0) => [Math.Clamp(o.AztecLayers, 1, 4)],
            (AztecFormat.Full, > 0) => [4 + Math.Clamp(o.AztecLayers, 1, 32)],
            (AztecFormat.Compact, _) => Enumerable.Range(1, 4),
            (AztecFormat.Full, _) => Enumerable.Range(5, 32),
            (_, > 0) => [4 + Math.Clamp(o.AztecLayers, 1, 32)],
            _ => [0],
        };
        BarcodeEncodeException? lastError = null;
        foreach (int version in versions)
        {
            try
            {
                var sized = new List<string>(options);
                if (version > 0) sized.Add("version=" + version.ToString(CultureInfo.InvariantCulture));
                var modules = ZxingCreator.Create(Zx.BarcodeFormat.Aztec, string.Join(",", sized), content, ZxingCreator.Read.Matrix, bytes);
                return new EncodedSymbol { Shape = SymbolShape.Matrix, Modules = modules, AztecSize = AztecSizeOf(modules) };
            }
            catch (BarcodeEncodeException ex)
            {
                lastError = ex;
            }
        }
        throw lastError ?? new BarcodeEncodeException(DesignerStrings.Barcode_TooLongCapacity);
    }

    /// <summary>
    /// Format und Schichten eines Aztec-Codes aus der Matrix: voll, wenn der Ring im Abstand 6 vom Mittelpunkt ganz
    /// schwarz ist (Zielmuster mit drei Ringen), sonst kompakt.
    /// </summary>
    internal static (bool Compact, int Layers) AztecSizeOf(bool[,] modules)
    {
        int size = modules.GetLength(0), c = size / 2;
        bool full = size >= 19;
        for (int i = -6; i <= 6 && full; i++)
            full = modules[c - 6, c + i] && modules[c + 6, c + i] && modules[c + i, c - 6] && modules[c + i, c + 6];
        if (full) return (false, Array.IndexOf(AztecFullSizes, size) + 1);
        return (true, (size - 11) / 4);
    }

    // ---------------- MaxiCode ----------------

    private static EncodedSymbol MaxiCode(string content, BarcodeOptions o)
    {
        bool[,] grid;
        if (o.MaxiCodeMode is 2 or 3)
        {
            // Strukturierte Trägernachricht: Postleitzahl, Land und Service in der Primärnachricht
            if (o.TildeEscapes || o.CodePage is > 0 and not 65001)
                throw new BarcodeEncodeException(Format(DesignerStrings.Render_PropertyNotYetSupported, o.TildeEscapes ? "tildeEscapes" : "codePage"));
            grid = MaxiCodeStructured.Create(o.MaxiCodeMode, content);
        }
        else
        {
            var (bytes, _) = Bytes(content, o);
            grid = ZxingCreator.MaxiCode(Math.Clamp(o.MaxiCodeMode, 4, 6), content, bytes);
        }
        return new EncodedSymbol { Shape = SymbolShape.Hexagonal, Modules = grid, MaxiCodeMode = o.MaxiCodeMode, QuietAround = 1 };
    }

    // ---------------- Codepage und Tilde-Folgen ----------------

    /// <summary>ECI-Nummern zu Codepages (AIM ECI).</summary>
    internal static readonly Dictionary<int, int> EciOfCodePage = new()
    {
        [437] = 2, [28591] = 3, [28592] = 4, [28593] = 5, [28594] = 6, [28595] = 7, [28596] = 8, [28597] = 9, [28598] = 10,
        [28599] = 11, [28603] = 15, [28605] = 17, [932] = 20, [1250] = 21, [1251] = 22, [1252] = 23, [1256] = 24, [1201] = 25,
        [65001] = 26, [20127] = 27, [950] = 28, [20936] = 29, [949] = 30, [936] = 31, [54936] = 32, [1200] = 33,
    };

    /// <summary>
    /// Die Daten als Bytes, wenn eine Codepage gewählt ist oder Tilde-Folgen gelten, mit der ECI-Option; sonst (null, null)
    /// und die Bibliothek kodiert den Text (Nicht-ASCII als UTF-8 mit ECI).
    /// </summary>
    private static (byte[]? Bytes, string? Eci) Bytes(string content, BarcodeOptions o)
    {
        int codePage = o.CodePage is { } cp and > 0 ? cp : 65001;
        bool utf8 = codePage == 65001;
        if (!o.TildeEscapes)
        {
            if (utf8) return (null, ZxingCreator.IsAscii(content) ? null : "eci=26");
            return (Encode(content, codePage), "eci=" + Eci(codePage).ToString(CultureInfo.InvariantCulture));
        }
        var bytes = new List<byte>();
        int? eci = null;
        var pending = new StringBuilder();
        void Flush()
        {
            if (pending.Length == 0) return;
            bytes.AddRange(Encode(pending.ToString(), codePage));
            pending.Clear();
        }
        for (int i = 0; i < content.Length; i++)
        {
            char c = content[i];
            if (c != '~' || i + 1 >= content.Length)
            {
                pending.Append(c);
                continue;
            }
            char code = content[i + 1];
            switch (code)
            {
                case '~':
                    pending.Append('~');
                    i++;
                    break;
                case 'd' when Number(content, i + 2, 3, 10) is { } dec and <= 255:
                    Flush();
                    bytes.Add((byte)dec);
                    i += 4;
                    break;
                case 'x' when Number(content, i + 2, 2, 16) is { } hex:
                    Flush();
                    bytes.Add((byte)hex);
                    i += 3;
                    break;
                case 'e' when Number(content, i + 2, 6, 10) is { } number:
                    if (bytes.Count > 0 || pending.Length > 0) throw new BarcodeEncodeException(BarcodeStrings.Barcode_Tilde_EciPosition);
                    eci = number;
                    i += 7;
                    break;
                default:
                    throw new BarcodeEncodeException(Format(BarcodeStrings.Barcode_Tilde_Invalid, "~" + code));
            }
        }
        Flush();
        int chosen = eci ?? (utf8 && bytes.All(b => b < 0x80) ? 0 : Eci(codePage));
        return ([.. bytes], chosen > 0 ? "eci=" + chosen.ToString(CultureInfo.InvariantCulture) : null);
    }

    private static int? Number(string text, int start, int length, int radix)
    {
        if (start + length > text.Length) return null;
        int value = 0;
        for (int i = start; i < start + length; i++)
        {
            int d = text[i] switch
            {
                >= '0' and <= '9' => text[i] - '0',
                >= 'A' and <= 'F' when radix == 16 => text[i] - 'A' + 10,
                >= 'a' and <= 'f' when radix == 16 => text[i] - 'a' + 10,
                _ => -1,
            };
            if (d < 0) return null;
            value = value * radix + d;
        }
        return value;
    }

    private static int Eci(int codePage) => EciOfCodePage.TryGetValue(codePage, out int eci)
        ? eci
        : throw new BarcodeEncodeException(Format(BarcodeStrings.Barcode_CodePage_Unknown, codePage));

    private static byte[] Encode(string text, int codePage)
    {
        Encoding encoding;
        try
        {
            encoding = codePage switch
            {
                65001 => new UTF8Encoding(false, true),
                1200 => new UnicodeEncoding(false, false, true),
                1201 => new UnicodeEncoding(true, false, true),
                _ => (CodePagesEncodingProvider.Instance.GetEncoding(codePage, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback)
                    ?? Encoding.GetEncoding(codePage, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback)),
            };
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException)
        {
            throw new BarcodeEncodeException(Format(BarcodeStrings.Barcode_CodePage_Unknown, codePage));
        }
        try
        {
            return encoding.GetBytes(text);
        }
        catch (EncoderFallbackException ex)
        {
            throw new BarcodeEncodeException(Format(BarcodeStrings.Barcode_CodePage_Character, Code128.Show(ex.CharUnknown != '\0' ? ex.CharUnknown : ex.CharUnknownHigh), codePage));
        }
    }
}
