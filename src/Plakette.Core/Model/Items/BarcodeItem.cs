// SPDX-License-Identifier: MIT
namespace Plakette.Core.Model;

/// <summary>Wo die Klarschriftzeile eines 1D-Barcodes steht.</summary>
public enum HumanReadablePosition
{
    /// <summary>Unter dem Barcode.</summary>
    Below,
    /// <summary>Über dem Barcode (wo die Symbologie das kennt).</summary>
    Above,
    /// <summary>Keine Klarschrift.</summary>
    None,
    /// <summary>Schwebend über dem Barcode (eigenes Feld, nicht Teil der Symbolhöhe).</summary>
    FloatingAbove,
    /// <summary>Schwebend unter dem Barcode.</summary>
    FloatingBelow,
}

/// <summary>Ausrichtung der Klarschriftzeile.</summary>
public enum HumanReadableAlign
{
    /// <summary>Zentriert.</summary>
    Center,
    /// <summary>Links.</summary>
    Left,
    /// <summary>Rechts.</summary>
    Right,
}

/// <summary>
/// Barcode-Typ: die 15 Typen von Plakette 0.1, die übrigen Symbologien anderer Etikettenprogramme (Kapitel 14, OB-427 … OB-472;
/// GS1 DataBar Expanded Stacked als eigener Typ), GS1 Digital Link und weitere, die Zebra-Drucker kennen. Neue Werte immer
/// hinten anfügen (der Zahlenwert ist nicht Teil des Dateiformats, der Name schon).
/// </summary>
public enum Symbology
{
    /// <summary>Code 128, Codesatz automatisch (<c>^BC</c>).</summary>
    Code128,
    /// <summary>GS1-128: Code 128 mit FNC1, Datenbezeichner in Klammern (<c>^BC</c>, Modus D).</summary>
    Gs1_128,
    /// <summary>Code 39 (<c>^B3</c>).</summary>
    Code39,
    /// <summary>Code 93 (<c>^BA</c>).</summary>
    Code93,
    /// <summary>EAN-13 (<c>^BE</c>).</summary>
    Ean13,
    /// <summary>EAN-8 (<c>^B8</c>).</summary>
    Ean8,
    /// <summary>UPC-A (<c>^BU</c>).</summary>
    UpcA,
    /// <summary>UPC-E (<c>^B9</c>).</summary>
    UpcE,
    /// <summary>Interleaved 2 of 5 (<c>^B2</c>).</summary>
    Interleaved2of5,
    /// <summary>Codabar (<c>^BK</c>).</summary>
    Codabar,
    /// <summary>QR-Code (<c>^BQ</c>).</summary>
    QrCode,
    /// <summary>Data Matrix (<c>^BX</c>, ECC 200).</summary>
    DataMatrix,
    /// <summary>GS1 Data Matrix (<c>^BX</c> mit FNC1).</summary>
    Gs1DataMatrix,
    /// <summary>PDF417 (<c>^B7</c>).</summary>
    Pdf417,
    /// <summary>Aztec (<c>^BO</c>).</summary>
    Aztec,
    /// <summary>Code 128, fest Codesatz A.</summary>
    Code128A,
    /// <summary>Code 128, fest Codesatz B.</summary>
    Code128B,
    /// <summary>Code 128, fest Codesatz C (Ziffernpaare).</summary>
    Code128C,
    /// <summary>Code 32 (italienischer Pharmacode auf Code-39-Basis).</summary>
    Code32,
    /// <summary>Code 39 Full ASCII.</summary>
    Code39FullAscii,
    /// <summary>Code 39 Tri-Optic.</summary>
    Code39TriOptic,
    /// <summary>DUN-14 (Code-128-Basis).</summary>
    Dun14,
    /// <summary>EAN-14 (Code-128-Basis).</summary>
    Ean14,
    /// <summary>ITF-14 mit Trägerbalken.</summary>
    Itf14,
    /// <summary>ITF-16.</summary>
    Itf16,
    /// <summary>SSCC (GS1-128-Basis).</summary>
    Sscc,
    /// <summary>SSCC-18 (Code-128-Basis).</summary>
    Sscc18,
    /// <summary>UPC Case Code (EAN-14-Basis).</summary>
    UpcCaseCode,
    /// <summary>Bookland (EAN-13 mit Zusatz).</summary>
    Bookland,
    /// <summary>EAN-13 mit Zusatz 2.</summary>
    Ean13Plus2,
    /// <summary>EAN-13 mit Zusatz 5.</summary>
    Ean13Plus5,
    /// <summary>EAN-8 mit Zusatz 2.</summary>
    Ean8Plus2,
    /// <summary>EAN-8 mit Zusatz 5.</summary>
    Ean8Plus5,
    /// <summary>UPC-A mit Zusatz 2.</summary>
    UpcAPlus2,
    /// <summary>UPC-A mit Zusatz 5.</summary>
    UpcAPlus5,
    /// <summary>UPC-E mit Zusatz 2.</summary>
    UpcEPlus2,
    /// <summary>UPC-E mit Zusatz 5.</summary>
    UpcEPlus5,
    /// <summary>MSI.</summary>
    Msi,
    /// <summary>Plessey.</summary>
    Plessey,
    /// <summary>Anker (Plessey-Ableitung).</summary>
    Anker,
    /// <summary>USPS Intelligent Mail Barcode.</summary>
    IntelligentMail,
    /// <summary>GS1 DataBar; die Variante steht in <see cref="BarcodeItem.DataBarType"/>.</summary>
    Gs1DataBar,
    /// <summary>GS1 DataBar Expanded Stacked.</summary>
    Gs1DataBarExpandedStacked,
    /// <summary>GS1 QR-Code (QR mit FNC1).</summary>
    Gs1QrCode,
    /// <summary>Micro QR.</summary>
    MicroQrCode,
    /// <summary>MicroPDF417.</summary>
    MicroPdf417,
    /// <summary>MaxiCode.</summary>
    MaxiCode,
    /// <summary>GS1 Digital Link als QR-Code (URI nach GS1 Digital Link).</summary>
    Gs1DigitalLinkQr,
    /// <summary>GS1 Digital Link als Data Matrix.</summary>
    Gs1DigitalLinkDataMatrix,
    /// <summary>POSTNET.</summary>
    Postnet,
    /// <summary>PLANET.</summary>
    Planet,
    /// <summary>Royal Mail 4-State (RM4SCC).</summary>
    RoyalMail4State,
    /// <summary>KIX (niederländische Post).</summary>
    Kix,
    /// <summary>Pharmacode.</summary>
    Pharmacode,
    /// <summary>BC412.</summary>
    Bc412,
    /// <summary>Codablock F.</summary>
    CodablockF,
    /// <summary>Grid Matrix.</summary>
    GridMatrix,
    /// <summary>UPC-E1.</summary>
    UpcE1,
}

/// <summary>Fehlerkorrektur eines QR-Codes.</summary>
public enum QrErrorCorrection
{
    /// <summary>Etwa 7 %.</summary>
    L,
    /// <summary>Etwa 15 %.</summary>
    M,
    /// <summary>Etwa 25 %.</summary>
    Q,
    /// <summary>Etwa 30 %.</summary>
    H,
}

/// <summary>Kodierung der Daten eines QR- oder Micro-QR-Codes.</summary>
public enum QrEncoding
{
    /// <summary>Automatisch.</summary>
    Auto,
    /// <summary>Numerisch.</summary>
    Numeric,
    /// <summary>Alphanumerisch.</summary>
    Alphanumeric,
    /// <summary>Kanji.</summary>
    Kanji,
    /// <summary>Byte.</summary>
    Byte,
}

/// <summary>Kodiermodus von Code 128.</summary>
public enum Code128Mode
{
    /// <summary>Codesatz automatisch (dynamisch).</summary>
    Auto,
    /// <summary>Codesatz A.</summary>
    A,
    /// <summary>Codesatz B.</summary>
    B,
    /// <summary>Codesatz C.</summary>
    C,
    /// <summary>Manuell mit Steuer- und FNC-Zeichen im Inhalt.</summary>
    Manual,
}

/// <summary>Kodierung einer Data Matrix.</summary>
public enum DataMatrixEncoding
{
    /// <summary>Automatisch.</summary>
    Auto,
    /// <summary>ASCII.</summary>
    Ascii,
    /// <summary>C40.</summary>
    C40,
    /// <summary>Text.</summary>
    Text,
    /// <summary>Base 256.</summary>
    Base256,
}

/// <summary>Form einer Data Matrix.</summary>
public enum DataMatrixShape
{
    /// <summary>Quadratisch, Größe automatisch.</summary>
    Square,
    /// <summary>Rechteckig (8×18 … 16×48).</summary>
    Rectangle,
    /// <summary>Rechteckig erweitert (DMRE, 8×48 … 26×64).</summary>
    Dmre,
}

/// <summary>Kompaktierung von PDF417 und MicroPDF417.</summary>
public enum PdfCompaction
{
    /// <summary>Automatisch.</summary>
    Auto,
    /// <summary>Binär.</summary>
    Binary,
    /// <summary>Text.</summary>
    Text,
    /// <summary>Numerisch.</summary>
    Numeric,
}

/// <summary>Format eines Aztec-Codes.</summary>
public enum AztecFormat
{
    /// <summary>Automatisch.</summary>
    Auto,
    /// <summary>Kompakt (15×15 … 27×27).</summary>
    Compact,
    /// <summary>Voll (bis 151×151).</summary>
    Full,
    /// <summary>Aztec Rune (11×11).</summary>
    Rune,
}

/// <summary>Variante von GS1 DataBar.</summary>
public enum DataBarType
{
    /// <summary>GS1 DataBar Omnidirectional (14).</summary>
    Omnidirectional,
    /// <summary>GS1 DataBar Truncated.</summary>
    Truncated,
    /// <summary>GS1 DataBar Stacked.</summary>
    Stacked,
    /// <summary>GS1 DataBar Stacked Omnidirectional.</summary>
    StackedOmnidirectional,
    /// <summary>GS1 DataBar Limited.</summary>
    Limited,
    /// <summary>GS1 DataBar Expanded.</summary>
    Expanded,
    /// <summary>GS1 DataBar Expanded Stacked.</summary>
    ExpandedStacked,
    /// <summary>UPC-A (Composite).</summary>
    UpcAComposite,
    /// <summary>UPC-E (Composite).</summary>
    UpcEComposite,
    /// <summary>EAN-13 (Composite).</summary>
    Ean13Composite,
    /// <summary>EAN-8 (Composite).</summary>
    Ean8Composite,
    /// <summary>GS1-128 mit CC-A/B.</summary>
    Gs1_128CompositeA,
    /// <summary>GS1-128 mit CC-C.</summary>
    Gs1_128CompositeC,
}

/// <summary>2D-Anteil (Composite) eines GS1-Barcodes.</summary>
public enum CompositeComponent
{
    /// <summary>Ohne.</summary>
    None,
    /// <summary>CC-A.</summary>
    CcA,
    /// <summary>CC-B.</summary>
    CcB,
    /// <summary>CC-C.</summary>
    CcC,
}

/// <summary>Trägerbalken eines 1D-Barcodes (ITF-14 u. a.).</summary>
public enum BearerBar
{
    /// <summary>Ohne.</summary>
    None,
    /// <summary>Oben und unten.</summary>
    Horizontal,
    /// <summary>Rahmen rundum.</summary>
    Frame,
}

/// <summary>Länge des Zusatzcodes (Bookland, EAN/UPC mit Zusatz).</summary>
public enum AddOnLength
{
    /// <summary>Zwei oder fünf Stellen, aus dem Inhalt.</summary>
    Auto,
    /// <summary>Zwei Stellen.</summary>
    Two,
    /// <summary>Fünf Stellen.</summary>
    Five,
}

/// <summary>Schrift der Klarschriftzeile (eigene Schrift statt der des Druckers).</summary>
public sealed class BarcodeFont
{
    /// <summary>Schriftfamilie; null = „Inter“.</summary>
    public string? Family { get; set; }

    /// <summary>Schrifthöhe in mm.</summary>
    public double HeightMm { get; set; } = 2.5;

    /// <summary>Fett.</summary>
    public bool Bold { get; set; }

    /// <summary>Kursiv.</summary>
    public bool Italic { get; set; }

    /// <summary>Unbekannte Felder; bleiben beim Speichern erhalten.</summary>
    [System.Text.Json.Serialization.JsonExtensionData]
    public Dictionary<string, System.Text.Json.JsonElement>? Extra { get; set; }
}

/// <summary>Barcode; Breite (und bei 2D auch Höhe) ergeben sich aus dem Inhalt. Inhalt mit Platzhaltern <c>{Name}</c>.</summary>
public sealed class BarcodeItem : LabelItem
{
    /// <summary>Kleinste Modulbreite in Punkten.</summary>
    public const int MinModuleDots = 1;
    /// <summary>Größte Modulbreite in Punkten.</summary>
    public const int MaxModuleDots = 10;
    /// <summary>Kleinstes Verhältnis breit zu schmal.</summary>
    public const double MinRatio = 2.0;
    /// <summary>Größtes Verhältnis breit zu schmal.</summary>
    public const double MaxRatio = 3.0;

    /// <summary>Barcode-Typ.</summary>
    public Symbology Symbology { get; set; } = Symbology.Code128;

    /// <summary>Inhalt mit Platzhaltern <c>{Name}</c>.</summary>
    public string Content { get; set; } = "12345678";

    /// <summary>Breite des schmalsten Moduls in Punkten (1 … 10); bei 2D die Modulgröße (X-Dimension auf dem Druckerraster).</summary>
    public int ModuleWidthDots { get; set; } = 2;

    /// <summary>Balkenhöhe eines 1D-Barcodes in mm (ohne Klarschrift).</summary>
    public double HeightMm { get; set; } = 15;

    /// <summary>Verhältnis breit zu schmal (2,0 … 3,0; Code 39, Interleaved 2 of 5, Codabar u. a.).</summary>
    public double Ratio { get; set; } = 3.0;

    /// <summary>Zusätzliche weiße Punkte zwischen den Strichen (Leerraumkorrektur, 0 … 4).</summary>
    public int SpaceCorrectionDots { get; set; }

    /// <summary>Ruhezonen einbeziehen; null = Standard der Symbologie.</summary>
    public bool? QuietZones { get; set; }

    /// <summary>Verlängerte Begrenzungsstriche (EAN/UPC); null = Standard der Symbologie.</summary>
    public bool? DescenderBars { get; set; }

    /// <summary>Klarschriftzeile.</summary>
    public HumanReadablePosition HumanReadable { get; set; } = HumanReadablePosition.Below;

    /// <summary>Ausrichtung der Klarschrift.</summary>
    public HumanReadableAlign HumanReadableAlignment { get; set; } = HumanReadableAlign.Center;

    /// <summary>Eigene Schrift der Klarschrift (erzwingt Grafikdruck); null = Schrift des Druckers bzw. der Vorschau.</summary>
    public BarcodeFont? HumanReadableFont { get; set; }

    /// <summary>Eigene Klarschrift mit dem Barcode skalieren.</summary>
    public bool HumanReadableAutoScale { get; set; } = true;

    /// <summary>Prüfziffer ergänzen (wo die Symbologie eine optionale Prüfziffer hat, z. B. Code 39, Interleaved 2 of 5).</summary>
    public bool CheckDigit { get; set; }

    /// <summary>Der Inhalt enthält die Prüfziffer schon; sie wird geprüft statt berechnet.</summary>
    public bool CheckDigitProvided { get; set; }

    /// <summary>Prüfziffer in der Klarschrift zeigen.</summary>
    public bool CheckDigitInText { get; set; } = true;

    /// <summary>Anderer Prüfziffer-Algorithmus (z. B. „mod10“, „mod11“, „mod43“); null = Standard der Symbologie.</summary>
    public string? CheckDigitAlgorithm { get; set; }

    /// <summary>Waagerecht spiegeln.</summary>
    public bool MirrorHorizontal { get; set; }

    /// <summary>Senkrecht spiegeln.</summary>
    public bool MirrorVertical { get; set; }

    /// <summary>Codepage der Daten bei 2D-Codes; null = UTF-8 (mit ECI, wo nötig).</summary>
    public int? CodePage { get; set; }

    /// <summary>Trägerbalken.</summary>
    public BearerBar BearerBar { get; set; } = BearerBar.None;

    /// <summary>Dicke des Trägerbalkens als Vielfaches der Modulbreite (1 … 10).</summary>
    public int BearerBarThickness { get; set; } = 2;

    /// <summary>Zeichenzwischenraum bei Code 39 als Vielfaches der Modulbreite (1 … 5).</summary>
    public int InterCharacterGap { get; set; } = 1;

    /// <summary>Start-/Stoppzeichen (Sternchen) in der Klarschrift von Code 39 zeigen.</summary>
    public bool ShowStartStop { get; set; } = true;

    /// <summary>EAN-Leerraumzeichen „&lt;“/„&gt;“ in der Klarschrift.</summary>
    public bool QuietZoneMarkers { get; set; }

    /// <summary>Zahlensystem bei UPC-E (0 oder 1); null = aus dem Inhalt.</summary>
    public int? UpcENumberSystem { get; set; }

    /// <summary>Kodiermodus von Code 128.</summary>
    public Code128Mode Code128Mode { get; set; } = Code128Mode.Auto;

    /// <summary>Länge des Zusatzcodes.</summary>
    public AddOnLength AddOn { get; set; } = AddOnLength.Auto;

    /// <summary>Fehlerkorrektur des QR-Codes (auch Micro QR).</summary>
    public QrErrorCorrection QrErrorCorrection { get; set; } = QrErrorCorrection.M;

    /// <summary>QR-Version 1 … 40 (Micro QR 1 … 4 = M1 … M4); 0 = automatisch.</summary>
    public int QrVersion { get; set; }

    /// <summary>Kodierung des QR-Codes.</summary>
    public QrEncoding QrEncoding { get; set; } = QrEncoding.Auto;

    /// <summary>Kodierung der Data Matrix (GS1 Data Matrix immer ASCII).</summary>
    public DataMatrixEncoding DataMatrixEncoding { get; set; } = DataMatrixEncoding.Auto;

    /// <summary>Form der Data Matrix.</summary>
    public DataMatrixShape DataMatrixShape { get; set; } = DataMatrixShape.Square;

    /// <summary>Zeilen der Data Matrix; 0 = automatisch.</summary>
    public int DataMatrixRows { get; set; }

    /// <summary>Spalten der Data Matrix; 0 = automatisch.</summary>
    public int DataMatrixColumns { get; set; }

    /// <summary>Sicherheitsstufe von PDF417 (0 … 8); null = automatisch.</summary>
    public int? Pdf417Security { get; set; }

    /// <summary>Spalten (Codewörter je Zeile) von PDF417 (1 … 30); 0 = automatisch.</summary>
    public int Pdf417Columns { get; set; }

    /// <summary>Zeilen von PDF417 (3 … 90); 0 = automatisch.</summary>
    public int Pdf417Rows { get; set; }

    /// <summary>PDF417 verkürzt (Truncated).</summary>
    public bool Pdf417Truncated { get; set; }

    /// <summary>Zeilenhöhe von PDF417 als Vielfaches der Modulbreite (≥ 1,5); null = Plakette-Standard.</summary>
    public double? Pdf417RowHeightFactor { get; set; }

    /// <summary>Kompaktierung von PDF417 und MicroPDF417.</summary>
    public PdfCompaction PdfCompaction { get; set; } = PdfCompaction.Auto;

    /// <summary>MicroPDF417-Version als „Spalten×Zeilen“ (z. B. „2x11“); null = automatisch.</summary>
    public string? MicroPdfVersion { get; set; }

    /// <summary>MicroPDF417 mit Code-128-Emulation.</summary>
    public bool MicroPdfEmulation { get; set; }

    /// <summary>MicroPDF417: Makrozeichen ersetzen.</summary>
    public bool MicroPdfMacroCharacters { get; set; }

    /// <summary>MicroPDF417: Leser-Initialisierung.</summary>
    public bool MicroPdfReaderInit { get; set; }

    /// <summary>Fehlerkorrektur von Aztec in % (5 … 95); null = automatisch.</summary>
    public int? AztecErrorCorrectionPercent { get; set; }

    /// <summary>Format von Aztec.</summary>
    public AztecFormat AztecFormat { get; set; } = AztecFormat.Auto;

    /// <summary>Datenschichten von Aztec; 0 = automatisch.</summary>
    public int AztecLayers { get; set; }

    /// <summary>Aztec-Menüsymbol.</summary>
    public bool AztecMenu { get; set; }

    /// <summary>Aztec strukturierter Anhang: Anzahl Symbole (0 = keiner).</summary>
    public int AztecStructuredAppendCount { get; set; }

    /// <summary>Aztec strukturierter Anhang: Kennung.</summary>
    public string? AztecStructuredAppendId { get; set; }

    /// <summary>MaxiCode-Modus (2 … 6).</summary>
    public int MaxiCodeMode { get; set; } = 4;

    /// <summary>Variante von GS1 DataBar.</summary>
    public DataBarType DataBarType { get; set; } = DataBarType.Omnidirectional;

    /// <summary>2D-Anteil (Composite).</summary>
    public CompositeComponent Composite { get; set; } = CompositeComponent.None;

    /// <summary>Inhalt des 2D-Anteils mit Platzhaltern (immer strukturiert, GS1).</summary>
    public string? CompositeContent { get; set; }

    /// <summary>Segmente je Zeile bei DataBar Expanded Stacked (2 … 22, gerade).</summary>
    public int DataBarSegmentsPerRow { get; set; } = 22;

    /// <summary>Inhalt aus einem RFID-Tag lesen und drucken (Read &amp; Print); null = aus <see cref="Content"/>.</summary>
    public RfidReadSource? ReadFromTag { get; set; }

    /// <summary>
    /// Tilde-Folgen in 2D-Codes auswerten (B6): <c>~dNNN</c> Byte dezimal, <c>~xHH</c> Byte hexadezimal (auch zwei für
    /// ein Kanji-Doppelbyte), <c>~eNNNNNN</c> ECI am Anfang, <c>~~</c> eine Tilde.
    /// </summary>
    public bool TildeEscapes { get; set; }
}
