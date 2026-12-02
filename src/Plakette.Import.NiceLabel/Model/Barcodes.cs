// SPDX-License-Identifier: MIT
namespace Plakette.Import.NiceLabel.Model;

/// <summary>Barcode-Parameter. Längen in µm.</summary>
public sealed class BarcodeData
{
    /// <summary>Originaler Typname, z. B. <c>Code128BarcodeData</c>.</summary>
    public string TypeName { get; set; } = "Code128BarcodeData";
    /// <summary>Plugin-Id der Symbologie (z. B. <c>Code128</c>, <c>Plessy</c>, <c>Mqr</c>); null bei unbekanntem Typ.</summary>
    public string? SymbologyId { get; set; }
    /// <summary>2D-Code.</summary>
    public bool Is2D { get; set; }
    /// <summary>X-Dimension (effektiv, auf Dots gerundet).</summary>
    public double BaseBarWidth { get; set; }
    /// <summary>X-Dimension laut Benutzer (NaN = nicht gesetzt).</summary>
    public double UserBarWidth { get; set; } = double.NaN;
    /// <summary>Höhe ohne Klarschrift (0 bei 2D).</summary>
    public double ModuleHeight { get; set; }
    /// <summary>Verhältnis breit:schmal (effektiv).</summary>
    public double Ratio { get; set; }
    /// <summary>Verhältnis laut Benutzer (NaN = nicht gesetzt).</summary>
    public double UserRatio { get; set; } = double.NaN;
    /// <summary>Strichkorrektur.</summary>
    public double SpaceCorrection { get; set; }
    /// <summary>Ruhezonen.</summary>
    public bool HasQuietZones { get; set; }
    /// <summary>Verlängerte Begrenzungsstriche.</summary>
    public bool HasDescenderBars { get; set; }
    /// <summary>Klarschrift-Position.</summary>
    public HumanInterpretationPosition HumanInterpretationPosition { get; set; }
    /// <summary>Klarschrift-Ausrichtung.</summary>
    public HumanInterpretationAlignment HumanInterpretationAlignment { get; set; }
    /// <summary>Eigene Klarschrift-Schrift.</summary>
    public bool IsCustomHumanReadableFont { get; set; }
    /// <summary>Klarschrift-Schrift.</summary>
    public FontSpec? HumanInterpretationFont { get; set; }
    /// <summary>Klarschrift skaliert mit.</summary>
    public bool AutoFontScaling { get; set; } = true;
    /// <summary>Klarschriftbereich an Schrift anpassen.</summary>
    public bool AdjustHumanInterpretationSpaceToFont { get; set; }
    /// <summary>Prüfziffer.</summary>
    public bool HasCheckDigit { get; set; }
    /// <summary>Prüfziffer automatisch berechnen.</summary>
    public bool AutomaticCheckDigit { get; set; } = true;
    /// <summary>Prüfziffer in Klarschrift.</summary>
    public bool DisplayCheckDigit { get; set; } = true;
    /// <summary>Eigener Prüfziffer-Algorithmus.</summary>
    public bool HasCustomCheckDigit { get; set; }
    /// <summary>Name des Algorithmus.</summary>
    public string? CustomCheckDigitName { get; set; }
    /// <summary>Horizontal spiegeln.</summary>
    public bool HasHorizontalMirror { get; set; }
    /// <summary>Vertikal spiegeln.</summary>
    public bool HasVerticalMirror { get; set; }
    /// <summary>Codepage (2D; 0 = System).</summary>
    public int CodePage { get; set; }

    /// <summary>Code 39 und Ableitungen.</summary>
    public Code39Options? Code39 { get; set; }
    /// <summary>Code 128 und Ableitungen.</summary>
    public Code128Options? Code128 { get; set; }
    /// <summary>EAN/UPC.</summary>
    public EanUpcOptions? EanUpc { get; set; }
    /// <summary>ITF 14/16.</summary>
    public BearerBarOptions? BearerBar { get; set; }
    /// <summary>QR, GS1 QR, Micro QR.</summary>
    public QrOptions? Qr { get; set; }
    /// <summary>Data Matrix, GS1 Data Matrix.</summary>
    public DatamatrixOptions? Datamatrix { get; set; }
    /// <summary>PDF417.</summary>
    public Pdf417Options? Pdf417 { get; set; }
    /// <summary>MicroPDF.</summary>
    public MicroPdfOptions? MicroPdf { get; set; }
    /// <summary>Aztec.</summary>
    public AztecOptions? Aztec { get; set; }
    /// <summary>MaxiCode.</summary>
    public MaxiCodeOptions? MaxiCode { get; set; }
    /// <summary>GS1 DataBar.</summary>
    public DataBarOptions? DataBar { get; set; }
    /// <summary>Unbekannte Elemente.</summary>
    public List<RawElement>? Unknown { get; set; }
}

/// <summary>Code 39.</summary>
public sealed class Code39Options
{
    /// <summary>Sternchen in Klarschrift.</summary>
    public bool DisplayAsterisk { get; set; } = true;
    /// <summary>Zeichenabstand.</summary>
    public int InterCharacterGap { get; set; } = 1;
}

/// <summary>Code 128.</summary>
public sealed class Code128Options
{
    /// <summary>Manuelle Kodierung.</summary>
    public bool HasManualEncoding { get; set; }
    /// <summary>Kodiermodus (Rohwert).</summary>
    public Code128CodingMode? CodingMode { get; set; }
}

/// <summary>EAN/UPC und Bookland.</summary>
public sealed class EanUpcOptions
{
    /// <summary>EAN-Leerraumzeichen &lt; &gt;.</summary>
    public bool HasEanWhiteSpaceEnabled { get; set; }
    /// <summary>UPC-E Zahlensystem 1.</summary>
    public bool NumberSystemOneEncoding { get; set; }
    /// <summary>Bookland-Zusatz.</summary>
    public BooklandLimitationType? LimitationType { get; set; }
}

/// <summary>Bearer Bar (ITF).</summary>
public sealed class BearerBarOptions
{
    /// <summary>Feste Dicke.</summary>
    public bool BearerBarHasFixedThickness { get; set; } = true;
    /// <summary>Senkrechte Balken.</summary>
    public bool BearerBarHasVerticalBars { get; set; } = true;
    /// <summary>Dickenfaktor.</summary>
    public int BearerBarThicknessMultiplier { get; set; } = 2;
}

/// <summary>QR.</summary>
public sealed class QrOptions
{
    /// <summary>Version (0 = Auto, 1–40 bzw. Micro QR M1–M4 als 1–4).</summary>
    public int Version { get; set; }
    /// <summary>Kodierung.</summary>
    public QrEncoding Encoding { get; set; }
    /// <summary>Fehlerkorrektur.</summary>
    public QrErrorCorrectionLevel ErrorCorrectionLevel { get; set; }
}

/// <summary>Data Matrix.</summary>
public sealed class DatamatrixOptions
{
    /// <summary>Kodierung.</summary>
    public DatamatrixEncoding Encoding { get; set; }
    /// <summary>Format (Rohwert, 0 = Auto; quadratisch, rechteckig, DMRE).</summary>
    public int Format { get; set; }
}

/// <summary>PDF417.</summary>
public sealed class Pdf417Options
{
    /// <summary>Sicherheitsstufe 0–8.</summary>
    public int SecurityLevel { get; set; } = 2;
    /// <summary>Spalten.</summary>
    public int CodeWordsPerRow { get; set; }
    /// <summary>Zeilen.</summary>
    public int Rows { get; set; }
    /// <summary>Verkürzt.</summary>
    public bool TruncatedBarcode { get; set; }
    /// <summary>Kompaktierung.</summary>
    public PdfCompactionMode CompactionMode { get; set; }
    /// <summary>Elementbreite.</summary>
    public double ElementWidth { get; set; }
    /// <summary>Elementhöhe (Zeilenhöhe).</summary>
    public double ElementHeight { get; set; }
}

/// <summary>MicroPDF.</summary>
public sealed class MicroPdfOptions
{
    /// <summary>Version (Rohwert, 0 = Auto).</summary>
    public int Version { get; set; }
    /// <summary>Kompaktierung.</summary>
    public PdfCompactionMode CompactionMode { get; set; }
    /// <summary>Emulation.</summary>
    public bool Emulation { get; set; }
    /// <summary>Makrozeichen ersetzen.</summary>
    public bool EnableMacroCharSubstitution { get; set; }
    /// <summary>Leser-Initialisierung.</summary>
    public bool EnableReaderInitialization { get; set; }
}

/// <summary>Aztec.</summary>
public sealed class AztecOptions
{
    /// <summary>Fehlerkorrektur in %.</summary>
    public int ErrorCorrection { get; set; }
    /// <summary>Format (Rohwert, 0 = Auto).</summary>
    public int Format { get; set; }
    /// <summary>Menüsymbol.</summary>
    public bool IsMenuSymbol { get; set; }
    /// <summary>Anzahl Symbole (strukturierter Anhang).</summary>
    public int NumberOfSymbols { get; set; }
    /// <summary>Kennung des Anhangs.</summary>
    public string? AppendingId { get; set; }
    /// <summary>Aztec Rune.</summary>
    public bool IsSimpleAztecRune { get; set; }
}

/// <summary>MaxiCode.</summary>
public sealed class MaxiCodeOptions
{
    /// <summary>Strukturiert (Modus 2/3).</summary>
    public bool IsStructured { get; set; } = true;
    /// <summary>Modus (Rohwert).</summary>
    public int? MaxiCodeMode { get; set; }
}

/// <summary>GS1 DataBar.</summary>
public sealed class DataBarOptions
{
    /// <summary>Untertyp.</summary>
    public GS1DataBarSubtype BarcodeSubtype { get; set; }
    /// <summary>Composite.</summary>
    public bool IsComposite { get; set; }
    /// <summary>Segmente je Zeile (Expanded Stacked).</summary>
    public int SegmentsPerRow { get; set; } = 22;
}
