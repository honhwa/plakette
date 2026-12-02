// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Text;
using Plakette.Core.Barcodes;
using Plakette.Core.Barcodes.Symbologies;
using Plakette.Core.Model;
using Plakette.Core.Rendering;
using Plakette.Core.Resources;
using SkiaSharp;

namespace Plakette.Core.Zpl;

// Barcodes (B6): Druckerbefehle je Symbologie, Klarschrift als ^A0-Felder, Begrenzungsstriche und Trägerbalken als
// ^GB – alles an der Stelle der Vorschau (BarcodeLayout). Was der Drucker anders druckte, geht als ^GFA.
public static partial class ZplWriter
{
    /// <summary>Höhe in <c>^BY</c> vor <c>^BQ</c> (kleinster Wert laut ZPL); um sie setzt der Drucker den QR-Code tiefer.</summary>
    internal const int QrOriginOffset = 10;

    /// <summary>Ob ein Text Zeichen außerhalb von ASCII (über U+007F) enthält – BarcodeEncoder kodiert sie dann mit ECI.</summary>
    private static bool HasNonAscii(string text)
    {
        foreach (char c in text)
        {
            if (c > 0x7F) return true;
        }
        return false;
    }

    /// <summary>
    /// Form eines PDF417 aus der Modulmatrix: Datenspalten (Breite = 17 × Spalten + 69 Module), Zeilenhöhe in Modulen
    /// (gleiche aufeinanderfolgende Modulzeilen), Zahl der Symbolzeilen und die Sicherheitsstufe.
    /// </summary>
    /// <remarks>
    /// Die Sicherheitsstufe steht nicht in der Matrix. Gewählt wird die kleinste Stufe 2 … 6, die zu Spalten × Zeilen
    /// passt, wenn die Bibliothek die Stufe nach der Empfehlung aus ISO/IEC 15438 aus der Zahl der Datenwörter wählt
    /// (bis 40 → 2, bis 160 → 3, bis 320 → 4, bis 863 → 5, sonst 6) und höchstens eine Zeile auffüllt. Die kleinste
    /// passende Stufe lässt dem Drucker sicher genug Platz für die Daten; passt keine, gilt 2.
    /// </remarks>
    internal static (int Columns, int RowModules, int Rows, int Security) Pdf417Shape(bool[,] modules)
    {
        int height = modules.GetLength(0), width = modules.GetLength(1);
        int rows = height == 0 ? 0 : 1;
        for (int y = 1; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                if (modules[y, x] != modules[y - 1, x])
                {
                    rows++;
                    break;
                }
            }
        }
        int rowModules = rows > 0 && height % rows == 0 ? height / rows : 3;
        int columns = Math.Clamp((width - 69) / 17, 1, 30);
        return (columns, rowModules, rows, Pdf417Security(columns, rows));
    }

    /// <summary>Sicherheitsstufe 2 … 6, die zu Spalten × Zeilen passt (siehe <see cref="Pdf417Shape"/>).</summary>
    private static int Pdf417Security(int columns, int rows)
    {
        int total = columns * Math.Max(rows, 1);
        for (int s = 2; s <= 6; s++)
        {
            int ecc = 1 << (s + 1);
            int most = total - 1 - ecc;
            if (most < 0) break;
            int least = Math.Max(0, most - (columns - 1));
            for (int n = least; n <= most; n++)
                if (RecommendedSecurity(n) == s) return s;
        }
        return 2;
    }

    /// <summary>Empfohlene Sicherheitsstufe eines PDF417 nach der Zahl der Datenwörter (ISO/IEC 15438).</summary>
    private static int RecommendedSecurity(int dataCodewords) => dataCodewords switch
    {
        <= 40 => 2,
        <= 160 => 3,
        <= 320 => 4,
        <= 863 => 5,
        _ => 6,
    };

    /// <summary>
    /// GS1-Inhalt in Klammerschreibweise für <c>^BX</c> mit Escape-Zeichen <c>_</c>: <c>_1</c> (FNC1) am Anfang und als
    /// Trenner nach jedem Datenbezeichner, dessen Länge nicht vorbestimmt ist. Erwartet geprüften Inhalt (BarcodeRules).
    /// </summary>
    internal static string Gs1ForDataMatrix(string content)
    {
        var sb = new StringBuilder("_1");
        int position = 0;
        while (position < content.Length)
        {
            int close = content.IndexOf(')', position);
            string ai = content[(position + 1)..close];
            int end = content.IndexOf('(', close + 1);
            if (end < 0) end = content.Length;
            sb.Append(ai).Append(content, close + 1, end - close - 1);
            if (end < content.Length && !Gs1PredefinedLength(ai)) sb.Append("_1");
            position = end;
        }
        return sb.ToString();
    }

    /// <summary>
    /// GS1-Inhalt in Klammerschreibweise für <c>^BC</c> Modus D: Die Klammern bleiben (der Drucker zeigt sie in der
    /// Klarschrift und kodiert sie nicht), vor jedem weiteren Datenbezeichner nach einem ohne vorbestimmte Länge steht
    /// <c>&gt;8</c> (FNC1 als Trenner). Erwartet geprüften Inhalt (BarcodeRules) ohne <c>&gt;</c>.
    /// </summary>
    internal static string Gs1For128(string content)
    {
        var sb = new StringBuilder(content.Length + 8);
        int position = 0;
        while (position < content.Length)
        {
            int close = content.IndexOf(')', position);
            string ai = content[(position + 1)..close];
            int end = content.IndexOf('(', close + 1);
            if (end < 0) end = content.Length;
            sb.Append(content, position, end - position);
            if (end < content.Length && !Gs1PredefinedLength(ai)) sb.Append(">8");
            position = end;
        }
        return sb.ToString();
    }

    /// <summary>Ob <c>^BA</c> den Inhalt direkt kodiert: nur die 47 Zeichen von Code 93 ohne Umschaltung (0–9, A–Z, - . Leerzeichen $ / + %).</summary>
    internal static bool IsCode93Native(string content)
    {
        foreach (char c in content)
        {
            if (c is not ((>= '0' and <= '9') or (>= 'A' and <= 'Z') or '-' or '.' or ' ' or '$' or '/' or '+' or '%')) return false;
        }
        return true;
    }

    /// <summary>
    /// Datenbezeichner mit vorbestimmter Länge (GS1 General Specifications, Tabelle der Element-Strings mit
    /// vorbestimmter Länge): die ersten zwei Ziffern 00–04, 11–20, 31–36 oder 41. Nach ihnen braucht es keinen Trenner.
    /// </summary>
    internal static bool Gs1PredefinedLength(string ai)
    {
        if (ai.Length < 2) return false;
        int prefix = (ai[0] - '0') * 10 + (ai[1] - '0');
        return prefix is >= 0 and <= 4 or >= 11 and <= 20 or >= 31 and <= 36 or 41;
    }

    /// <summary>MicroPDF417: Modus von <c>^BF</c> (0 … 33) zu Spalten × Zeilen; null, wenn es keinen gibt.</summary>
    internal static int? MicroPdfMode(int columns, int rows)
    {
        int index = Array.IndexOf(SymbolEncoder.MicroPdfSizes, (columns, rows));
        if (index < 0) return null;
        // Die Tafel von ^BF zählt 4 × 4 als letzten Modus (33), die übrigen 4-spaltigen davor
        if ((columns, rows) == (4, 4)) return 33;
        return index > 23 ? index - 1 : index;
    }

    /// <summary>
    /// Was ein Barcode-Objekt nicht als Druckerelement drucken kann (dann Grafik); null = Druckerelement. Die Gründe sind
    /// JSON-Namen bzw. Kurzbeschreibungen für die Oberfläche (<see cref="NativeSupport"/>).
    /// </summary>
    internal static string? NativeBlocker(BarcodeItem item, BarcodeDrawing drawing, int y)
    {
        if (drawing.Result.Symbol is not { } symbol || drawing.Layout is null) return "error";
        if (item.MirrorHorizontal || item.MirrorVertical) return "mirror";
        if (item.SpaceCorrectionDots > 0) return "spaceCorrection";
        if (item.HumanReadableFont is not null) return "humanReadableFont";
        if (item.CodePage is > 0 and not 65001 || item.TildeEscapes) return "codePage";
        string content = drawing.Content;
        // ^FB liest jeden Backslash als Steuerfolge (ZPL-012): solche Klarschrift ginge verloren
        if (drawing.Layout.Texts.Any(t => HasBoxControlSequence(t.Text))) return "content";
        bool element = item.PrintMode == PrintElementMode.AlwaysElement;
        bool quarter = true;
        char o = Orientation(item.Rotation);
        switch (item.Symbology)
        {
            case Symbology.Code128:
            case Symbology.Code128A:
            case Symbology.Code128B:
            case Symbology.Code128C:
            case Symbology.Gs1_128:
            case Symbology.Ean14:
            case Symbology.Dun14:
            case Symbology.UpcCaseCode:
            case Symbology.Sscc:
            case Symbology.Sscc18:
                return symbol.Code128Symbols is { } symbols && Code128.ZplData(symbols) is not null ? null : "symbology";
            case Symbology.Code39:
            case Symbology.Code39FullAscii:
            case Symbology.Code39TriOptic:
            case Symbology.Code32:
                return item.InterCharacterGap > 1 ? "interCharacterGap" : null;
            case Symbology.Code93:
                return IsCode93Native(content) ? null : "symbology";
            case Symbology.UpcE:
            case Symbology.UpcEPlus2:
            case Symbology.UpcEPlus5:
                return symbol.NativeData is { Length: 8 } upce && upce[0] == '0' ? null : "upcENumberSystem";
            case Symbology.UpcE1:
                return "symbology";
            case Symbology.Ean13 or Symbology.Ean8 or Symbology.UpcA or Symbology.Bookland or Symbology.Ean13Plus2 or Symbology.Ean13Plus5
                or Symbology.Ean8Plus2 or Symbology.Ean8Plus5 or Symbology.UpcAPlus2 or Symbology.UpcAPlus5:
            case Symbology.Interleaved2of5 or Symbology.Itf14 or Symbology.Itf16 or Symbology.Codabar or Symbology.Plessey:
                return null;
            case Symbology.Msi:
                return MsiCheckMode(item) is null ? "checkDigitAlgorithm" : null;
            case Symbology.QrCode:
            case Symbology.Gs1DigitalLinkQr:
                if (o != 'N') return "angle";
                if (y < QrOriginOffset) return "y";
                if (item.QrVersion > 0) return "qrVersion";
                // GS1 aus FNC1 am Anfang: ^BQ hat keinen GS1-Modus
                if (symbol.Gs1FromFnc1 is not null) return "content";
                return HasNonAscii(symbol.NativeData ?? content) ? "content" : null;
            case Symbology.DataMatrix:
            case Symbology.Gs1DigitalLinkDataMatrix:
                if (SymbolEncoder.IsDmre(symbol.Rows, symbol.Columns)) return "dataMatrixShape";
                if (symbol.Gs1FromFnc1 is { } dmGs1) return dmGs1.Contains('_', StringComparison.Ordinal) ? "content" : null;
                string dmData = symbol.NativeData ?? content;
                return HasNonAscii(dmData) || dmData.Contains('~', StringComparison.Ordinal) ? "content" : null;
            case Symbology.Gs1DataMatrix:
                if (SymbolEncoder.IsDmre(symbol.Rows, symbol.Columns)) return "dataMatrixShape";
                return (symbol.Gs1FromFnc1 ?? content).Contains('_', StringComparison.Ordinal) ? "content" : null;
            case Symbology.Pdf417:
                return HasNonAscii(content) ? "content" : null;
            case Symbology.MicroPdf417:
                if (HasNonAscii(content)) return "content";
                return MicroPdfMode(MicroPdfColumns(symbol.Columns), symbol.Rows) is null ? "microPdfVersion" : null;
            case Symbology.Aztec:
                // GS1 aus FNC1 am Anfang: ^BO hat keinen GS1-Modus
                if (symbol.Gs1FromFnc1 is not null) return "content";
                return HasNonAscii(symbol.NativeData ?? content) ? "content" : null;
            case Symbology.MaxiCode:
                quarter = o == 'N';
                if (!quarter || HasNonAscii(content)) return "angle";
                // ^BD Modus 2 verlangt genau neun Ziffern (fünf plus vier, „0000“ ohne Erweiterung); die Vorschau
                // kodiert die Postleitzahl mit ihrer Länge – eine kürzere ginge am Drucker anders oder gar nicht (ZPL-004)
                return symbol.MaxiCodeMode == 2 && MaxiCodePostal(2, content)?.Length != 9 ? "content" : null;
            case Symbology.Postnet:
            case Symbology.Planet:
                // Strichabstand und halbe Höhe legt der Drucker selbst fest: nur auf ausdrücklichen Wunsch als Druckerelement
                return element ? null : "symbology";
            case Symbology.Gs1DataBar:
            case Symbology.Gs1DataBarExpandedStacked:
                // Zeilenhöhen gestapelter Varianten und Trenner legt der Drucker selbst fest: nur auf ausdrücklichen Wunsch
                return element && DataBarType(item) is not null ? null : "symbology";
            default:
                return "symbology";
        }
    }

    /// <summary>MSI-Prüfziffer für <c>^BM</c>: A keine, B Mod 10, C Mod 10/10, D Mod 11/10; null = nicht als Druckerbefehl.</summary>
    private static char? MsiCheckMode(BarcodeItem item)
    {
        if (!item.CheckDigit) return 'A';
        return (item.CheckDigitAlgorithm ?? CheckDigits.Luhn) switch
        {
            CheckDigits.Luhn or CheckDigits.Mod10 => 'B',
            CheckDigits.Mod1010 => 'C',
            CheckDigits.Mod1110 => 'D',
            _ => null,
        };
    }

    /// <summary>Postleitzahl eines MaxiCode im Modus 2/3; null, wenn der Inhalt nicht zerlegt werden kann.</summary>
    private static string? MaxiCodePostal(int mode, string content)
    {
        try
        {
            return MaxiCodeStructured.Parse(mode, content).Postal;
        }
        catch (BarcodeEncodeException)
        {
            return null;
        }
    }

    /// <summary>Spalten eines MicroPDF417 aus seiner Breite in Modulen (38, 55, 82, 99).</summary>
    private static int MicroPdfColumns(int width) => width switch
    {
        <= 38 => 1,
        <= 55 => 2,
        <= 82 => 3,
        _ => 4,
    };

    /// <summary>Typ von <c>^BR</c> (1 … 6) zur DataBar-Variante; null = keiner.</summary>
    private static int? DataBarType(BarcodeItem item)
    {
        var type = item.Symbology == Symbology.Gs1DataBarExpandedStacked ? Model.DataBarType.ExpandedStacked : item.DataBarType;
        return type switch
        {
            Model.DataBarType.Omnidirectional => 1,
            Model.DataBarType.Truncated => 2,
            Model.DataBarType.Stacked => 3,
            Model.DataBarType.StackedOmnidirectional => 4,
            Model.DataBarType.Limited => 5,
            Model.DataBarType.Expanded or Model.DataBarType.ExpandedStacked => 6,
            _ => null,
        };
    }

    /// <summary>
    /// Wie ein Barcode gedruckt wird: null = als Druckerelement, sonst der Grund für die Grafik (JSON-Name der
    /// Eigenschaft bzw. „symbology“). Für Hinweise in der Oberfläche (OB-548).
    /// </summary>
    public static string? NativeSupport(BarcodeItem item, string resolvedContent, int dpi)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (item.PrintMode == PrintElementMode.AlwaysGraphic) return "printMode";
        using var drawing = BarcodeDrawing.Create(item, resolvedContent ?? "", dpi);
        var bounds = LabelLayout.BoundsOf(item, drawing.Width, drawing.Height, dpi);
        return NativeBlocker(item, drawing, bounds.Y + (drawing.Layout?.BarsY ?? 0));
    }

    private sealed partial class BlockWriter
    {
        /// <summary>
        /// Ein Barcode: als Druckerelement (Striche über den Befehl der Symbologie ohne eigene Klarschrift, Klarschrift als
        /// <c>^A0</c> mit <c>^FB</c>, verlängerte Begrenzungsstriche und Trägerbalken als <c>^GB</c>) oder als Grafik, wenn
        /// der Drucker es anders druckte, mit <see cref="PrintElementMode.AlwaysGraphic"/> immer; mit
        /// <see cref="PrintElementMode.AlwaysElement"/> ist Grafik ein Fehler.
        /// </summary>
        private string BarcodeField(BarcodeItem item, PlacedItem placed, BarcodeDrawing drawing)
        {
            var bounds = placed.Bounds;
            var layout = drawing.Layout!;
            if (item.PrintMode != PrintElementMode.AlwaysGraphic)
            {
                var barsRect = Rotate(item.Rotation, layout.Width, layout.Height, bounds, new Box(layout.BarsX, layout.BarsY, layout.BarsWidth, layout.BarHeight));
                string? blocker = NativeBlocker(item, drawing, barsRect.Y);
                if (blocker is null) return NativeBarcode(item, placed, drawing, layout);
                if (item.PrintMode == PrintElementMode.AlwaysElement) throw ItemError(item, PrintStrings.Print_Zpl_ElementImpossible);
            }
            return GraphicBarcode(item, bounds, drawing, layout);
        }

        /// <summary>Barcode als Grafik: Objekt samt schwebender Klarschrift, gedreht gezeichnet, als ein <c>^GFA</c>.</summary>
        private static string GraphicBarcode(BarcodeItem item, DotRect bounds, BarcodeDrawing drawing, BarcodeLayout layout)
        {
            int top = Math.Min(0, layout.Texts.Count == 0 ? 0 : layout.Texts.Min(t => t.Area.Y));
            int bottom = Math.Max(layout.Height, layout.Texts.Count == 0 ? 0 : layout.Texts.Max(t => t.Area.Bottom));
            var region = Rotate(item.Rotation, layout.Width, layout.Height, bounds, new Box(0, top, layout.Width, bottom - top));
            CheckOrigin(item, region.X, region.Y);
            using var bitmap = new SKBitmap(new SKImageInfo(Math.Max(1, region.Width), Math.Max(1, region.Height), SKColorType.Bgra8888, SKAlphaType.Premul));
            using (var canvas = new SKCanvas(bitmap))
            {
                canvas.Clear(SKColors.White);
                canvas.Translate(-region.X, -region.Y);
                Transform(canvas, item.Rotation, layout.Width, layout.Height, bounds);
                drawing.Draw(canvas, SKColors.Black);
            }
            var bits = MonochromeImage.FromBitmap(bitmap, GraphicThreshold, false);
            var sb = new StringBuilder();
            sb.Append(Invariant($"^FO{region.X},{region.Y}\n"));
            if (item.Inverted) sb.Append("^FR\n");
            int total = bits.Bytes.Length;
            sb.Append(Invariant($"^GFA,{total},{total},{bits.WidthBytes},"));
            sb.Append(Convert.ToHexString(bits.Bytes));
            sb.Append("^FS\n");
            return sb.ToString();
        }

        /// <summary>Wie LabelRenderer: das ungedrehte Objekt so drehen, dass sein umschließendes Rechteck bei <paramref name="bounds"/> liegt.</summary>
        private static void Transform(SKCanvas canvas, Rotation rotation, int w, int h, DotRect bounds)
        {
            switch (rotation)
            {
                case Rotation.R90:
                    canvas.Translate(bounds.X + h, bounds.Y);
                    canvas.RotateDegrees(90);
                    break;
                case Rotation.R180:
                    canvas.Translate(bounds.X + w, bounds.Y + h);
                    canvas.RotateDegrees(180);
                    break;
                case Rotation.R270:
                    canvas.Translate(bounds.X, bounds.Y + w);
                    canvas.RotateDegrees(270);
                    break;
                default:
                    canvas.Translate(bounds.X, bounds.Y);
                    break;
            }
        }

        /// <summary>Rechteck im ungedrehten Objekt (Breite <paramref name="w"/>, Höhe <paramref name="h"/>) → Rechteck auf dem Etikett.</summary>
        internal static DotRect Rotate(Rotation rotation, int w, int h, DotRect bounds, Box box) => rotation switch
        {
            Rotation.R90 => new DotRect(bounds.X + h - box.Bottom, bounds.Y + box.X, box.Height, box.Width),
            Rotation.R180 => new DotRect(bounds.X + w - box.Right, bounds.Y + h - box.Bottom, box.Width, box.Height),
            Rotation.R270 => new DotRect(bounds.X + box.Y, bounds.Y + w - box.Right, box.Height, box.Width),
            _ => new DotRect(bounds.X + box.X, bounds.Y + box.Y, box.Width, box.Height),
        };

        private string NativeBarcode(BarcodeItem item, PlacedItem placed, BarcodeDrawing drawing, BarcodeLayout layout)
        {
            var bounds = placed.Bounds;
            var symbol = drawing.Result.Symbol!;
            int w = layout.Width, h = layout.Height;
            char o = Orientation(item.Rotation);
            int module = layout.Module;
            double ratio = double.IsFinite(item.Ratio) ? Math.Clamp(item.Ratio, BarcodeItem.MinRatio, BarcodeItem.MaxRatio) : BarcodeItem.MaxRatio;
            // Verhältnis, mit dem der Drucker dieselbe Breite der breiten Elemente nimmt wie die Vorschau (ZPL-008)
            string ratioText = (BarcodeLayout.ZplRatioTenths(module, ratio) / 10.0).ToString("0.0", CultureInfo.InvariantCulture);
            var sb = new StringBuilder();

            var bars = Rotate(item.Rotation, w, h, bounds, new Box(layout.BarsX, layout.BarsY, layout.BarsWidth, layout.BarHeight));
            int barHeight = layout.BarHeight;
            int dx = 0, dy = 0;
            string data = symbol.NativeData ?? drawing.Content;
            string command;
            switch (item.Symbology)
            {
                case Symbology.Code128 or Symbology.Code128A or Symbology.Code128B or Symbology.Code128C or Symbology.Gs1_128
                    or Symbology.Ean14 or Symbology.Dun14 or Symbology.UpcCaseCode or Symbology.Sscc or Symbology.Sscc18:
                    // Modus N mit den Zeichen der Vorschau: gleiche Codesätze, gleiche Breite (IC-554); der Drucker rechnet die Prüfziffer
                    data = Code128.ZplData(symbol.Code128Symbols!)!;
                    command = Invariant($"^BC{o},{barHeight},N,N,N,N");
                    break;
                case Symbology.Code39 or Symbology.Code39FullAscii or Symbology.Code39TriOptic or Symbology.Code32:
                    command = Invariant($"^B3{o},N,{barHeight},N,N");
                    break;
                case Symbology.Code93:
                    data = drawing.Content;
                    command = Invariant($"^BA{o},{barHeight},N,N,N");
                    break;
                case Symbology.Ean13 or Symbology.Bookland or Symbology.Ean13Plus2 or Symbology.Ean13Plus5:
                    command = Invariant($"^BE{o},{barHeight},N,N");
                    break;
                case Symbology.Ean8 or Symbology.Ean8Plus2 or Symbology.Ean8Plus5:
                    command = Invariant($"^B8{o},{barHeight},N,N");
                    break;
                case Symbology.UpcA or Symbology.UpcAPlus2 or Symbology.UpcAPlus5:
                    command = Invariant($"^BU{o},{barHeight},N,N,N");
                    break;
                case Symbology.UpcE or Symbology.UpcEPlus2 or Symbology.UpcEPlus5:
                    // Die zehn Ziffern von Hersteller- und Artikelnummer des UPC-A; der Drucker unterdrückt die Nullen
                    data = BarcodeRules.ExpandUpcE(data[0], data.Substring(1, 6))[1..];
                    command = Invariant($"^B9{o},{barHeight},N,N,N");
                    break;
                case Symbology.Interleaved2of5 or Symbology.Itf14 or Symbology.Itf16:
                    command = Invariant($"^B2{o},{barHeight},N,N,N");
                    break;
                case Symbology.Codabar:
                    // Start- und Stoppzeichen sind Parameter von ^BK, nicht Teil der Daten
                    command = Invariant($"^BK{o},N,{barHeight},N,N,{data[0]},{data[^1]}");
                    data = data[1..^1];
                    break;
                case Symbology.Msi:
                    data = item.CheckDigit && item.CheckDigitProvided
                        ? data[..^((item.CheckDigitAlgorithm is CheckDigits.Mod1010 or CheckDigits.Mod1110) ? 2 : 1)]
                        : data;
                    command = Invariant($"^BM{o},{MsiCheckMode(item)},{barHeight},N,N,N");
                    break;
                case Symbology.Plessey:
                    command = Invariant($"^BP{o},N,{barHeight},N,N");
                    break;
                case Symbology.Postnet or Symbology.Planet:
                    command = Invariant($"^BZ{o},{barHeight},N,N,{(item.Symbology == Symbology.Planet ? 1 : 0)}");
                    break;
                case Symbology.Gs1DataBar or Symbology.Gs1DataBarExpandedStacked:
                    command = Invariant($"^BR{o},{DataBarType(item)},{module},1,{barHeight},{Math.Clamp(item.DataBarSegmentsPerRow, 2, 22)}");
                    break;
                case Symbology.QrCode or Symbology.Gs1DigitalLinkQr:
                    char ec = item.QrErrorCorrection switch { QrErrorCorrection.L => 'L', QrErrorCorrection.Q => 'Q', QrErrorCorrection.H => 'H', _ => 'M' };
                    data = ec + "A," + (symbol.NativeData ?? drawing.Content);
                    // Nur Orientierung N; der Drucker setzt das Symbol um die ^BY-Höhe tiefer
                    barHeight = QrOriginOffset;
                    dy = -QrOriginOffset;
                    command = Invariant($"^BQN,2,{module}");
                    break;
                case Symbology.DataMatrix or Symbology.Gs1DigitalLinkDataMatrix:
                {
                    int aspect = symbol.Rows == symbol.Columns ? 1 : 2;
                    if (symbol.Gs1FromFnc1 is { } gs1)
                    {
                        // FNC1 am Anfang: GS1 Data Matrix mit Escape-Zeichen „_“ wie der Typ GS1 Data Matrix
                        data = Gs1ForDataMatrix(gs1);
                        command = Invariant($"^BX{o},{module},200,{symbol.Columns},{symbol.Rows},,_,{aspect}");
                        break;
                    }
                    data = item.Symbology == Symbology.Gs1DigitalLinkDataMatrix ? DigitalLinkData(drawing) : symbol.NativeData ?? drawing.Content;
                    command = Invariant($"^BX{o},{module},200,{symbol.Columns},{symbol.Rows},,,{aspect}");
                    break;
                }
                case Symbology.Gs1DataMatrix:
                {
                    data = Gs1ForDataMatrix(symbol.Gs1FromFnc1 ?? drawing.Content);
                    int aspect = symbol.Rows == symbol.Columns ? 1 : 2;
                    command = Invariant($"^BX{o},{module},200,{symbol.Columns},{symbol.Rows},,_,{aspect}");
                    break;
                }
                case Symbology.Pdf417:
                {
                    int columns = Math.Clamp((symbol.Columns - (item.Pdf417Truncated ? 35 : 69)) / 17, 1, 30);
                    int security = item.Pdf417Security ?? Pdf417Security(columns, symbol.Rows);
                    data = drawing.Content;
                    command = Invariant($"^B7{o},{layout.RowHeight},{security},{columns},{symbol.Rows},{(item.Pdf417Truncated ? 'Y' : 'N')}");
                    break;
                }
                case Symbology.MicroPdf417:
                    data = drawing.Content;
                    command = Invariant($"^BF{o},{layout.RowHeight},{MicroPdfMode(MicroPdfColumns(symbol.Columns), symbol.Rows)}");
                    break;
                case Symbology.Aztec:
                {
                    var (compact, layers) = symbol.AztecSize ?? (true, 0);
                    int size = layers == 0 ? 300 : (compact ? 100 : 200) + layers;
                    data = symbol.NativeData ?? drawing.Content;
                    command = Invariant($"^BO{o},{module},N,{size},{(item.AztecMenu ? 'Y' : 'N')}");
                    break;
                }
                case Symbology.MaxiCode:
                    data = drawing.Content;
                    if (symbol.MaxiCodeMode is 2 or 3)
                    {
                        // Modus 2/3: zuerst die Primärnachricht (Service, Land, Postleitzahl), dann die übrige Nachricht
                        // hpm von ^BD: Modus 2 aaabbbcccccdddd (neun Ziffern, NativeBlocker), Modus 3 aaabbbcccccc – die
                        // Postleitzahl mit Leerzeichen auf sechs Zeichen, wie die Vorschau sie kodiert (ZPL-004)
                        var parts = MaxiCodeStructured.Parse(symbol.MaxiCodeMode, drawing.Content);
                        string postal = symbol.MaxiCodeMode == 3 ? parts.Postal.PadRight(6) : parts.Postal;
                        data = parts.Service.ToString("000", CultureInfo.InvariantCulture) + parts.Country.ToString("000", CultureInfo.InvariantCulture)
                            + postal + parts.Message;
                    }
                    command = Invariant($"^BD{symbol.MaxiCodeMode},1,1");
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(item));
            }
            CheckOrigin(item, bars.X + dx, bars.Y + dy);
            sb.Append(Invariant($"^FO{bars.X + dx},{bars.Y + dy}\n"));
            if (item.Inverted) sb.Append("^FR\n");
            sb.Append(Invariant($"^BY{module},{ratioText},{barHeight}\n"));
            sb.Append(command).Append('\n');
            sb.Append("^FH\\\n");
            sb.Append("^FD");
            AppendEscaped(sb, data);
            sb.Append("^FS\n");

            // Zusatzcode (EAN/UPC + 2/5) als eigenes Feld rechts daneben
            if (layout.AddOnRuns is not null && symbol.AddOnText is { } addOn)
            {
                var addOnRect = Rotate(item.Rotation, w, h, bounds, new Box(layout.AddOnX, layout.AddOnY, layout.AddOnRuns.Sum(), layout.AddOnHeight));
                sb.Append(Invariant($"^FO{addOnRect.X},{addOnRect.Y}\n"));
                if (item.Inverted) sb.Append("^FR\n");
                sb.Append(Invariant($"^BY{module},{ratioText},{layout.AddOnHeight}\n"));
                sb.Append(Invariant($"^BS{o},{layout.AddOnHeight},N,N\n"));
                sb.Append("^FD").Append(addOn).Append("^FS\n");
            }

            // Verlängerte Begrenzungsstriche und Trägerbalken
            foreach (var box in layout.Extras)
            {
                var r = Rotate(item.Rotation, w, h, bounds, box);
                if (r.Width <= 0 || r.Height <= 0) continue;
                sb.Append(Invariant($"^FO{r.X},{r.Y}\n"));
                if (item.Inverted) sb.Append("^FR\n");
                sb.Append(Invariant($"^GB{r.Width},{r.Height},{Math.Min(r.Width, r.Height)},B,0\n^FS\n"));
            }

            // Klarschrift mit der skalierbaren Druckerschrift, in einer Box über die Breite der Fläche ausgerichtet
            foreach (var text in layout.Texts) AppendHumanReadable(sb, item, o, w, h, bounds, text);
            return sb.ToString();
        }

        /// <summary>Daten eines GS1-Digital-Link-Data-Matrix: die URI (aus der Klammerschreibweise umgewandelt).</summary>
        private static string DigitalLinkData(BarcodeDrawing drawing)
        {
            string content = drawing.Content.Trim();
            return content.StartsWith('(') && Gs1.Parse(content) is { } elements ? Gs1.ToDigitalLink(elements) : content;
        }

        private static void AppendHumanReadable(StringBuilder sb, BarcodeItem item, char o, int w, int h, DotRect bounds, HriText text)
        {
            var r = Rotate(item.Rotation, w, h, bounds, text.Area);
            CheckOrigin(item, r.X, r.Y);
            int height = Math.Max(MinScalableFontDots, text.Area.Height);
            int boxWidth = Math.Max(1, text.Area.Width);
            char align = text.Align switch
            {
                HumanReadableAlign.Left => 'L',
                HumanReadableAlign.Right => 'R',
                _ => 'C',
            };
            sb.Append(Invariant($"^FO{r.X},{r.Y}\n"));
            if (item.Inverted) sb.Append("^FR\n");
            sb.Append(Invariant($"^A0{o},{height},{height}\n"));
            sb.Append(Invariant($"^FB{boxWidth},1,0,{align},0\n"));
            // Feldblock: Kennzeichen „_“ (ZPL-003); ein Backslash geht hier nie hinaus (NativeBlocker)
            sb.Append("^FH").Append(BoxHexIndicator).Append('\n');
            sb.Append("^FD");
            string line = text.Text.Replace('\n', ' ').Replace('\r', ' ');
            AppendEscaped(sb, line, BoxHexIndicator);
            sb.Append("^FS\n");
        }
    }
}
