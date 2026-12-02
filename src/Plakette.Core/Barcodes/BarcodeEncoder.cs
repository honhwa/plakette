// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Plakette.Core.Model;
using Plakette.Core.Resources;
using Zx = ZXingCpp;

namespace Plakette.Core.Barcodes;

/// <summary>Einstellungen zum Kodieren eines Barcodes (aus <see cref="BarcodeItem"/>; Bedeutung dort).</summary>
public sealed record BarcodeOptions
{
    /// <summary>Prüfziffer einbeziehen (wo die Symbologie eine optionale hat); bei GS1 die Prüfziffern der Schlüssel ergänzen.</summary>
    public bool CheckDigit { get; init; }

    /// <summary>Der Inhalt enthält die Prüfziffer schon; sie wird geprüft statt berechnet.</summary>
    public bool CheckDigitProvided { get; init; }

    /// <summary>Prüfziffer in der Klarschrift zeigen.</summary>
    public bool CheckDigitInText { get; init; } = true;

    /// <summary>Anderes Prüfziffer-Verfahren (z. B. „mod11“); null = Standard der Symbologie.</summary>
    public string? CheckDigitAlgorithm { get; init; }

    /// <summary>Start-/Stoppzeichen von Code 39 in der Klarschrift.</summary>
    public bool ShowStartStop { get; init; } = true;

    /// <summary>EAN-Leerraumzeichen in der Klarschrift.</summary>
    public bool QuietZoneMarkers { get; init; }

    /// <summary>Zahlensystem bei UPC-E (0/1); null = aus dem Inhalt.</summary>
    public int? UpcENumberSystem { get; init; }

    /// <summary>Kodiermodus von Code 128.</summary>
    public Code128Mode Code128Mode { get; init; } = Code128Mode.Auto;

    /// <summary>Länge des Zusatzcodes (Bookland).</summary>
    public AddOnLength AddOn { get; init; } = AddOnLength.Auto;

    /// <summary>Fehlerkorrektur des QR-Codes (auch Micro QR).</summary>
    public QrErrorCorrection QrErrorCorrection { get; init; } = QrErrorCorrection.M;

    /// <summary>QR-Version (Micro QR: M1 … M4 = 1 … 4); 0 = automatisch.</summary>
    public int QrVersion { get; init; }

    /// <summary>Kodierung des QR-Codes (prüft den Inhalt; die Segmente wählt der Kodierer).</summary>
    public QrEncoding QrEncoding { get; init; } = QrEncoding.Auto;

    /// <summary>Form der Data Matrix.</summary>
    public DataMatrixShape DataMatrixShape { get; init; } = DataMatrixShape.Square;

    /// <summary>Zeilen der Data Matrix; 0 = automatisch.</summary>
    public int DataMatrixRows { get; init; }

    /// <summary>Spalten der Data Matrix; 0 = automatisch.</summary>
    public int DataMatrixColumns { get; init; }

    /// <summary>Sicherheitsstufe von PDF417; null = automatisch.</summary>
    public int? Pdf417Security { get; init; }

    /// <summary>Spalten von PDF417; 0 = automatisch.</summary>
    public int Pdf417Columns { get; init; }

    /// <summary>Zeilen von PDF417; 0 = automatisch.</summary>
    public int Pdf417Rows { get; init; }

    /// <summary>PDF417 verkürzt.</summary>
    public bool Pdf417Truncated { get; init; }

    /// <summary>Zeilenhöhe von PDF417/MicroPDF417 als Vielfaches der Modulbreite; null = Standard.</summary>
    public double? Pdf417RowHeightFactor { get; init; }

    /// <summary>MicroPDF417-Version „Spalten×Zeilen“; null = automatisch.</summary>
    public string? MicroPdfVersion { get; init; }

    /// <summary>MicroPDF417 mit Leser-Initialisierung.</summary>
    public bool MicroPdfReaderInit { get; init; }

    /// <summary>Fehlerkorrektur von Aztec in %; null = automatisch.</summary>
    public int? AztecErrorCorrectionPercent { get; init; }

    /// <summary>Format von Aztec.</summary>
    public AztecFormat AztecFormat { get; init; } = AztecFormat.Auto;

    /// <summary>Datenschichten von Aztec; 0 = automatisch.</summary>
    public int AztecLayers { get; init; }

    /// <summary>MaxiCode-Modus.</summary>
    public int MaxiCodeMode { get; init; } = 4;

    /// <summary>Variante von GS1 DataBar.</summary>
    public DataBarType DataBarType { get; init; } = DataBarType.Omnidirectional;

    /// <summary>Segmente je Zeile bei DataBar Expanded Stacked.</summary>
    public int DataBarSegmentsPerRow { get; init; } = 22;

    /// <summary>Codepage der Daten bei 2D-Codes; null = UTF-8 (mit ECI, wo nötig).</summary>
    public int? CodePage { get; init; }

    /// <summary>Tilde-Folgen in 2D-Codes auswerten (<c>~dNNN</c>, <c>~xHH</c>, <c>~eNNNNNN</c>, <c>~~</c>).</summary>
    public bool TildeEscapes { get; init; }

    /// <summary>Die Einstellungen eines Barcode-Objekts.</summary>
    public static BarcodeOptions FromItem(BarcodeItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return new BarcodeOptions
        {
            CheckDigit = item.CheckDigit,
            CheckDigitProvided = item.CheckDigitProvided,
            CheckDigitInText = item.CheckDigitInText,
            CheckDigitAlgorithm = item.CheckDigitAlgorithm,
            ShowStartStop = item.ShowStartStop,
            QuietZoneMarkers = item.QuietZoneMarkers,
            UpcENumberSystem = item.UpcENumberSystem,
            Code128Mode = item.Code128Mode,
            AddOn = item.AddOn,
            QrErrorCorrection = item.QrErrorCorrection,
            QrVersion = item.QrVersion,
            QrEncoding = item.QrEncoding,
            DataMatrixShape = item.DataMatrixShape,
            DataMatrixRows = item.DataMatrixRows,
            DataMatrixColumns = item.DataMatrixColumns,
            Pdf417Security = item.Pdf417Security,
            Pdf417Columns = item.Pdf417Columns,
            Pdf417Rows = item.Pdf417Rows,
            Pdf417Truncated = item.Pdf417Truncated,
            Pdf417RowHeightFactor = item.Pdf417RowHeightFactor,
            MicroPdfVersion = item.MicroPdfVersion,
            MicroPdfReaderInit = item.MicroPdfReaderInit,
            AztecErrorCorrectionPercent = item.AztecErrorCorrectionPercent,
            AztecFormat = item.AztecFormat,
            AztecLayers = item.AztecLayers,
            MaxiCodeMode = item.MaxiCodeMode,
            DataBarType = item.DataBarType,
            DataBarSegmentsPerRow = item.DataBarSegmentsPerRow,
            CodePage = item.CodePage,
            TildeEscapes = item.TildeEscapes,
        };
    }
}

/// <summary>
/// Ergebnis der Kodierung: die Modulmatrix (Zeile, Spalte; bei 1D genau eine Zeile; true = schwarz) oder ein Fehler.
/// Ein Fehler wird nie stillschweigend gedruckt – der Druck bricht mit der Meldung ab.
/// </summary>
public sealed class BarcodeResult
{
    private BarcodeResult(bool[,]? modules, string? error, bool twoDimensional, string? humanReadable)
    {
        Modules = modules;
        Error = error;
        IsTwoDimensional = twoDimensional;
        HumanReadableText = humanReadable;
    }

    /// <summary>Module (true = schwarz), ohne Ruhezone; null bei einem Fehler.</summary>
    public bool[,]? Modules { get; }

    /// <summary>Warum sich der Inhalt nicht kodieren ließ (in der Sprache der Oberfläche), sonst null.</summary>
    public string? Error { get; }

    /// <summary>2D-Code (Module quadratisch) statt Strichcode.</summary>
    public bool IsTwoDimensional { get; }

    /// <summary>
    /// Text der Klarschriftzeile eines Strichcodes, z. B. EAN-13 mit ergänzter Prüfziffer; null bei 2D-Codes und Fehlern.
    /// </summary>
    public string? HumanReadableText { get; }

    /// <summary>Kodierung gelungen.</summary>
    public bool Success => Modules is not null;

    /// <summary>Zahl der Modulzeilen (1D: 1), 0 bei einem Fehler.</summary>
    public int Rows => Modules?.GetLength(0) ?? 0;

    /// <summary>Zahl der Modulspalten, 0 bei einem Fehler.</summary>
    public int Columns => Modules?.GetLength(1) ?? 0;

    /// <summary>Gelungene Kodierung.</summary>
    public static BarcodeResult Ok(bool[,] modules, bool twoDimensional) => Ok(modules, twoDimensional, null);

    /// <summary>Gelungene Kodierung mit dem Text der Klarschriftzeile.</summary>
    public static BarcodeResult Ok(bool[,] modules, bool twoDimensional, string? humanReadableText)
    {
        ArgumentNullException.ThrowIfNull(modules);
        return new BarcodeResult(modules, null, twoDimensional, twoDimensional ? null : humanReadableText);
    }

    /// <summary>Das kodierte Symbol mit Klarschrift-Layout, Zusatzcode und Daten des Druckerbefehls (B6); null bei Fehlern.</summary>
    internal Symbologies.EncodedSymbol? Symbol { get; private init; }

    /// <summary>Gelungene Kodierung aus einem Symbol.</summary>
    internal static BarcodeResult FromSymbol(Symbologies.EncodedSymbol symbol, bool twoDimensional) =>
        new(symbol.Modules, null, twoDimensional, twoDimensional ? null : symbol.Text) { Symbol = symbol };

    /// <summary>Gescheiterte Kodierung mit übersetzter Meldung.</summary>
    public static BarcodeResult Fail(string error, bool twoDimensional)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(error);
        return new BarcodeResult(null, error, twoDimensional, null);
    }
}

/// <summary>
/// Kodiert Barcodes über <c>ZXingCpp.BarcodeCreator</c> (<c>WriterOptions { Scale = 1, AddQuietZones = false,
/// AddHRT = false }</c>): Prüfziffern, Ziffernlängen und GS1-Klammersyntax (→ FNC1) nach Spezifikation §4.3 und §6.3.
/// </summary>
public static partial class BarcodeEncoder
{
    // UX-002: zuletzt kodierte Barcodes (Typ, Inhalt, Optionen, Sprache der Meldungen) – Designer, Vorschau und Prüfung
    // ordnen bei jeder Änderung alle Objekte an; ein unveränderter Barcode wird so nicht jedes Mal neu kodiert
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<(Symbology, string, BarcodeOptions, string), BarcodeResult> s_recent = new();
    private const int RecentLimit = 4096;

    /// <summary>Kodiert <paramref name="content"/> (Platzhalter schon ersetzt). Wirft nicht wegen des Inhalts.</summary>
    /// <remarks>Das Ergebnis ist unveränderlich und wird für gleiche Eingaben wiederverwendet.</remarks>
    public static BarcodeResult Encode(Symbology symbology, string content, BarcodeOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        var key = (symbology, content ?? "", options, CultureInfo.CurrentUICulture.Name);
        if (s_recent.TryGetValue(key, out var known)) return known;
        var result = EncodeUncached(symbology, content ?? "", options);
        if (s_recent.Count >= RecentLimit) s_recent.Clear();
        s_recent[key] = result;
        return result;
    }

    private static BarcodeResult EncodeUncached(Symbology symbology, string content, BarcodeOptions options)
    {
        bool twoD = IsTwoDimensional(symbology);
        // Ein undefinierter Typ (im Speicher erzeugt, nicht über LabelFile geladen) wird gemeldet statt geworfen
        if (!Enum.IsDefined(symbology)) return BarcodeResult.Fail(DesignerStrings.Barcode_UnknownType, twoD);
        // Typen aus Formatversion 2, die B6 kodiert: bis dahin ein klarer Fehler statt eines falschen Barcodes
        if (!IsSupported(symbology))
            return BarcodeResult.Fail(string.Format(CultureInfo.CurrentCulture, DesignerStrings.Render_SymbologyNotYetSupported, SymbologyNames.DisplayName(symbology)), twoD);
        content ??= "";
        if (content.Length == 0) return BarcodeResult.Fail(DesignerStrings.Barcode_Empty, twoD);
        // Ein einzelnes Surrogat würde beim Umwandeln in UTF-8 still zu „�“ – lieber melden
        if (BrokenSurrogate(content) is { } broken)
            return BarcodeResult.Fail(string.Format(CultureInfo.CurrentCulture, DesignerStrings.Barcode_InvalidText, broken + 1), twoD);

        try
        {
            var symbol = Symbologies.SymbolEncoder.Encode(symbology, content, options);
            if (symbol.Shape == Symbologies.SymbolShape.Postal) return BarcodeResult.FromSymbol(symbol, twoD);
            if (symbol.Rows == 0 || symbol.Columns == 0)
                return BarcodeResult.Fail(string.Format(CultureInfo.CurrentCulture, DesignerStrings.Barcode_EncodeFailed, "-"), twoD);
            return BarcodeResult.FromSymbol(symbol, twoD);
        }
        catch (Symbologies.BarcodeEncodeException ex)
        {
            return BarcodeResult.Fail(ex.Message, twoD);
        }
    }

    /// <summary>
    /// 2D-Code (Matrix- oder Stapelcode mit quadratischen Modulen, z. B. QR, Data Matrix, PDF417, Aztec, MaxiCode): ohne
    /// Klarschrift, Größe aus der Modulgröße.
    /// </summary>
    public static bool IsTwoDimensional(Symbology symbology) => symbology switch
    {
        Symbology.QrCode or Symbology.DataMatrix or Symbology.Gs1DataMatrix or Symbology.Pdf417 or Symbology.Aztec => true,
        Symbology.Gs1QrCode or Symbology.MicroQrCode or Symbology.MicroPdf417 or Symbology.MaxiCode or Symbology.Gs1DigitalLinkQr
            or Symbology.Gs1DigitalLinkDataMatrix or Symbology.CodablockF or Symbology.GridMatrix => true,
        _ => false,
    };

    /// <summary>
    /// Kodiert Plakette diesen Typ? Alle Typen aus §4.7 außer denen ohne öffentlich verfügbare oder prüfbare Kodierung
    /// (USPS Intelligent Mail, BC412, Codablock F, Grid Matrix, Anker); sie bleiben ein Fehler am Objekt („wird in
    /// dieser Version noch nicht dargestellt“, docs/limitations.md).
    /// </summary>
    public static bool IsSupported(Symbology symbology) => Enum.IsDefined(symbology) && symbology is not (Symbology.IntelligentMail
        or Symbology.Bc412 or Symbology.CodablockF or Symbology.GridMatrix or Symbology.Anker);

    /// <summary>
    /// Verhältnis breit zu schmal wirkt bei diesem Typ (Code 39 und seine Ableitungen, Interleaved 2 of 5, ITF-14/16,
    /// Codabar, MSI, Plessey): Die Module bestehen dann nur aus schmalen und breiten Elementen.
    /// </summary>
    public static bool UsesRatio(Symbology symbology) => symbology is Symbology.Code39 or Symbology.Code39FullAscii or Symbology.Code39TriOptic
        or Symbology.Code32 or Symbology.Interleaved2of5 or Symbology.Itf14 or Symbology.Itf16 or Symbology.Codabar or Symbology.Msi
        or Symbology.Plessey;

    /// <summary>Stelle (ab 0) des ersten Surrogats ohne Partner, sonst null.</summary>
    internal static int? BrokenSurrogate(string text)
    {
        for (int i = 0; i < text.Length; i++)
        {
            if (char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
            {
                i++;
                continue;
            }
            if (char.IsSurrogate(text[i])) return i;
        }
        return null;
    }

    /// <summary>
    /// Meldung von zxing-cpp in der Sprache der Oberfläche: bekannte Fälle (zu lang, zu kurz, GS1-Datenbezeichner) mit
    /// eigenem Text, sonst der englische Text der Bibliothek in <c>Barcode_EncodeFailed</c>.
    /// </summary>
    internal static string TranslateLibraryMessage(string? message)
    {
        string text = CleanLibraryMessage(message);
        Match match;
        if ((match = TooLongLength().Match(text)).Success) return Format(DesignerStrings.Barcode_TooLong, match.Groups[1].Value);
        if ((match = TooShortLength().Match(text)).Success) return Format(DesignerStrings.Barcode_TooShort, match.Groups[1].Value);
        if (TooLongCapacity().IsMatch(text)) return DesignerStrings.Barcode_TooLongCapacity;
        if ((match = Gs1AiLength().Match(text)).Success) return Format(DesignerStrings.Barcode_Gs1_AiLength, match.Groups[1].Value);
        if ((match = Gs1UnknownAi().Match(text)).Success) return Format(DesignerStrings.Barcode_Gs1_UnknownAi, match.Groups[1].Value);
        if (Gs1Control().IsMatch(text)) return DesignerStrings.Barcode_Gs1_Control;
        if (Gs1Syntax().IsMatch(text)) return DesignerStrings.Barcode_Gs1_Syntax;
        return Format(DesignerStrings.Barcode_EncodeFailed, text);
    }

    private static string Format(string pattern, params object[] args) => string.Format(CultureInfo.CurrentCulture, pattern, args);



    /// <summary>„Error 259: Invalid data length for AI (01) (retval: 6)“ → „Invalid data length for AI (01)“.</summary>
    internal static string CleanLibraryMessage(string? message)
    {
        var text = (message ?? "").Trim();
        text = ErrorPrefix().Replace(text, "");
        text = RetvalSuffix().Replace(text, "");
        return text.Length == 0 ? "-" : text;
    }

    [GeneratedRegex(@"^Error\s+\d+:\s*", RegexOptions.CultureInvariant)]
    private static partial Regex ErrorPrefix();

    [GeneratedRegex(@"\s*\(retval:\s*\d+\)\s*$", RegexOptions.CultureInvariant)]
    private static partial Regex RetvalSuffix();

    [GeneratedRegex(@"^Input length \d+ too long \(maximum (\d+)\)", RegexOptions.CultureInvariant)]
    private static partial Regex TooLongLength();

    [GeneratedRegex(@"^Input length \d+ too short \(minimum (\d+)\)", RegexOptions.CultureInvariant)]
    private static partial Regex TooShortLength();

    [GeneratedRegex(@"^Input too long\b", RegexOptions.CultureInvariant)]
    private static partial Regex TooLongCapacity();

    [GeneratedRegex(@"^Invalid data length for AI \((\d+)\)", RegexOptions.CultureInvariant)]
    private static partial Regex Gs1AiLength();

    [GeneratedRegex(@"^Invalid AI \((\d+)\)", RegexOptions.CultureInvariant)]
    private static partial Regex Gs1UnknownAi();

    [GeneratedRegex(@"^Control characters are not supported by GS1", RegexOptions.CultureInvariant)]
    private static partial Regex Gs1Control();

    [GeneratedRegex(@"^(Invalid AI at position|Malformed AI|Empty data field)", RegexOptions.CultureInvariant)]
    private static partial Regex Gs1Syntax();
}

/// <summary>
/// Prüft einmal, ob sich die native zxing-cpp-Bibliothek laden lässt – bevor das erste Objekt von ZXingCpp entsteht.
/// Ohne Bibliothek würfe schon der Konstruktor, und das halb angelegte Objekt bräche später im Finalizer ab.
/// </summary>
internal static class ZXingNative
{
    private static readonly Lazy<string?> s_problem = new(Probe, LazyThreadSafetyMode.ExecutionAndPublication);

    /// <summary>Null, wenn die Bibliothek lädt; sonst der Grund des Systems.</summary>
    public static string? Problem => s_problem.Value;

    private static string? Probe()
    {
        try
        {
            // Die Bibliothek bleibt geladen: Die DllImport-Aufrufe von ZXingCpp verwenden dieselbe
            NativeLibrary.Load("ZXing", typeof(Zx.Barcode).Assembly, DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.System32);
            return null;
        }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException or ArgumentException or EntryPointNotFoundException)
        {
            return ex.Message.Trim();
        }
    }
}
