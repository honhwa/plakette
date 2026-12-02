// SPDX-License-Identifier: MIT
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Plakette.Core.Data;

/// <summary>
/// Eine Funktion: eine Datenquelle, deren Wert aus anderen Datenquellen berechnet wird. Eingänge sind Inhalte mit
/// Platzhaltern <c>{Name}</c> (fester Text, eine Datenquelle oder beides gemischt); Verweise auf Objekte über deren Kennung.
/// Der Name gehört zum gemeinsamen Namensraum der Datenquellen des Etiketts.
/// </summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(ConcatenateFunction), "concatenate")]
[JsonDerivedType(typeof(SubstringFunction), "substring")]
[JsonDerivedType(typeof(LinearFunction), "linear")]
[JsonDerivedType(typeof(DateOffsetFunction), "dateOffset")]
[JsonDerivedType(typeof(Gs1Function), "gs1")]
[JsonDerivedType(typeof(HibcFunction), "hibc")]
[JsonDerivedType(typeof(Mh10Function), "mh10")]
[JsonDerivedType(typeof(TransferSyntaxFunction), "transferSyntax")]
[JsonDerivedType(typeof(NfcFunction), "nfc")]
[JsonDerivedType(typeof(FormulaFunction), "formula")]
[JsonDerivedType(typeof(FileLinkFunction), "fileLink")]
[JsonDerivedType(typeof(ObjectLinkFunction), "objectLink")]
[JsonDerivedType(typeof(MaxiCodeFunction), "maxiCode")]
[JsonDerivedType(typeof(IntelligentMailFunction), "intelligentMail")]
[JsonDerivedType(typeof(EpcFunction), "epc")]
public abstract class DataFunction
{
    /// <summary>Name (Regeln wie <see cref="Variable.IsValidName"/>), eindeutig im Namensraum des Etiketts.</summary>
    public string Name { get; set; } = "";

    /// <summary>Freie Beschreibung.</summary>
    public string Description { get; set; } = "";

    /// <summary>Intern: nicht in der Liste der Datenquellen angeboten (nur Eingang anderer Funktionen).</summary>
    public bool IsPrivate { get; set; }

    /// <summary>Unbekannte Felder; bleiben beim Speichern erhalten.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; set; }
}

/// <summary>Verketten: die Teile mit Trennzeichen aneinander.</summary>
public sealed class ConcatenateFunction : DataFunction
{
    /// <summary>Teile in Reihenfolge (fester Text und/oder Platzhalter).</summary>
    public List<string> Parts { get; set; } = [];

    /// <summary>Trennzeichen zwischen den Teilen (auch Sonderzeichen-Syntax wie <c>&lt;CR&gt;&lt;LF&gt;</c>).</summary>
    public string Separator { get; set; } = "";

    /// <summary>Leere Teile auslassen (keine doppelten Trenner).</summary>
    public bool IgnoreEmpty { get; set; }
}

/// <summary>Art eines Teilstrings.</summary>
public enum SubstringMode
{
    /// <summary>Feste Position: <see cref="SubstringFunction.Offset"/> Zeichen überspringen, <see cref="SubstringFunction.Length"/> nehmen.</summary>
    FixedPosition,
    /// <summary>Getrennt: das n-te Feld zwischen Trennzeichen.</summary>
    Delimited,
}

/// <summary>Teilstring eines Eingangs.</summary>
public sealed class SubstringFunction : DataFunction
{
    /// <summary>Eingang.</summary>
    public string Input { get; set; } = "";

    /// <summary>Art.</summary>
    public SubstringMode Mode { get; set; } = SubstringMode.FixedPosition;

    /// <summary>Zu überspringende Zeichen (≥ 0).</summary>
    public int Offset { get; set; }

    /// <summary>Länge (0 = bis zum Ende).</summary>
    public int Length { get; set; }

    /// <summary>Feldtrenner.</summary>
    public string Delimiter { get; set; } = ",";

    /// <summary>Textqualifizierer; leer = keiner.</summary>
    public string Qualifier { get; set; } = "\"";

    /// <summary>Feldnummer (1-basiert).</summary>
    public int FieldNumber { get; set; } = 1;
}

/// <summary>Rechenart der linearen Funktion.</summary>
public enum LinearOperation
{
    /// <summary>x · a + b.</summary>
    MultiplyAdd,
    /// <summary>x / a + b.</summary>
    DivideAdd,
    /// <summary>x · a − b.</summary>
    MultiplySubtract,
    /// <summary>x / a − b.</summary>
    DivideSubtract,
}

/// <summary>Lineare Funktion einer Zahl.</summary>
public sealed class LinearFunction : DataFunction
{
    /// <summary>Eingang (Zahl).</summary>
    public string Input { get; set; } = "";

    /// <summary>Rechenart.</summary>
    public LinearOperation Operation { get; set; } = LinearOperation.MultiplyAdd;

    /// <summary>Faktor bzw. Divisor a.</summary>
    public decimal Factor { get; set; } = 1;

    /// <summary>Summand b.</summary>
    public decimal Addend { get; set; }

    /// <summary>Zahlenformat der Ausgabe; null = Kultur.</summary>
    public NumberFormatSettings? OutputFormat { get; set; }
}

/// <summary>Datum um Tage, Monate und Jahre versetzen.</summary>
public sealed class DateOffsetFunction : DataFunction
{
    /// <summary>Eingang (Datum).</summary>
    public string Input { get; set; } = "";

    /// <summary>Format des Eingangs; null = Kultur.</summary>
    public string? InputFormat { get; set; }

    /// <summary>Tage (Zahl oder Platzhalter).</summary>
    public string Days { get; set; } = "0";

    /// <summary>Monate (Zahl oder Platzhalter).</summary>
    public string Months { get; set; } = "0";

    /// <summary>Jahre (Zahl oder Platzhalter).</summary>
    public string Years { get; set; } = "0";

    /// <summary>Format der Ausgabe.</summary>
    public string OutputFormat { get; set; } = DateTimeVariable.DefaultFormat;
}

/// <summary>Ausgabe der GS1-Funktion.</summary>
public enum Gs1Output
{
    /// <summary>Datenbezeichner in Klammern, z. B. „(01)04012345678901(10)A1“ (für GS1-128, GS1 DataMatrix, GS1 QR).</summary>
    Bracketed,
    /// <summary>Ohne Klammern, FNC1 als Gruppentrenner (unformatiert).</summary>
    Raw,
    /// <summary>GS1 Digital Link als URI.</summary>
    DigitalLink,
}

/// <summary>Ein Datenbezeichner (AI) mit Wert.</summary>
public sealed class Gs1Element
{
    /// <summary>Datenbezeichner, z. B. „01“, „10“, „3103“.</summary>
    public string Ai { get; set; } = "";

    /// <summary>Wert mit Platzhaltern.</summary>
    public string Value { get; set; } = "";

    /// <summary>Prüfziffer berechnen und anhängen (GTIN, SSCC …).</summary>
    public bool AutoCheckDigit { get; set; }

    /// <summary>Multiplikator für Mengen-AIs (z. B. Gewicht); null = keiner.</summary>
    public decimal? Multiplier { get; set; }

    /// <summary>Unbekannte Felder; bleiben beim Speichern erhalten.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; set; }
}

/// <summary>GS1-Daten aus Datenbezeichnern (GS1-Assistent), auch GS1 DataBar und Digital Link.</summary>
public sealed class Gs1Function : DataFunction
{
    /// <summary>Datenbezeichner in Reihenfolge.</summary>
    public List<Gs1Element> Elements { get; set; } = [];

    /// <summary>Linke Klammer der Klarschrift.</summary>
    public string LeftBracket { get; set; } = "(";

    /// <summary>Rechte Klammer der Klarschrift.</summary>
    public string RightBracket { get; set; } = ")";

    /// <summary>Ausgabe.</summary>
    public Gs1Output Output { get; set; } = Gs1Output.Bracketed;

    /// <summary>Basis-URI für GS1 Digital Link.</summary>
    public string DigitalLinkBase { get; set; } = "https://id.gs1.org";
}

/// <summary>HIBC-Version.</summary>
public enum HibcVersion
{
    /// <summary>Ohne Versionsregeln.</summary>
    None,
    /// <summary>HIBC 2.5.</summary>
    V25,
    /// <summary>HIBC 2.6.</summary>
    V26,
}

/// <summary>HIBC-Modus.</summary>
public enum HibcMode
{
    /// <summary>Primärteil (Hersteller, Produkt, Einheit).</summary>
    Primary,
    /// <summary>Sekundärteil (Menge, Datum, Charge, Seriennummer).</summary>
    Secondary,
    /// <summary>Primär- und Sekundärteil verkettet.</summary>
    Concatenated,
}

/// <summary>Präfix des HIBC-Sekundärteils.</summary>
public enum HibcSecondaryFormat
{
    /// <summary>„+“ (nur Datum).</summary>
    Plus,
    /// <summary>„+$“ (Charge).</summary>
    PlusDollar,
    /// <summary>„+$$“ (Datum und Charge).</summary>
    PlusDollarDollar,
    /// <summary>„+$+“ (Seriennummer).</summary>
    PlusDollarPlus,
    /// <summary>„+$$+“ (Datum und Seriennummer).</summary>
    PlusDollarDollarPlus,
}

/// <summary>Datumsformat im HIBC-Sekundärteil.</summary>
public enum HibcDateFormat
{
    /// <summary>MMYY.</summary>
    Mmyy,
    /// <summary>MMDDYY.</summary>
    Mmddyy,
    /// <summary>YYMMDD.</summary>
    Yymmdd,
    /// <summary>YYMMDDHH.</summary>
    Yymmddhh,
    /// <summary>YYJJJ (julianisch).</summary>
    Yyjjj,
    /// <summary>YYJJJHH.</summary>
    Yyjjjhh,
    /// <summary>YYYYMMDD.</summary>
    Yyyymmdd,
}

/// <summary>HIBC (Health Industry Bar Code).</summary>
public sealed class HibcFunction : DataFunction
{
    /// <summary>Version.</summary>
    public HibcVersion Version { get; set; } = HibcVersion.V25;

    /// <summary>Modus.</summary>
    public HibcMode Mode { get; set; } = HibcMode.Concatenated;

    /// <summary>Präfix des Sekundärteils.</summary>
    public HibcSecondaryFormat SecondaryFormat { get; set; } = HibcSecondaryFormat.PlusDollarDollar;

    /// <summary>Datumsformat.</summary>
    public HibcDateFormat DateFormat { get; set; } = HibcDateFormat.Yyjjj;

    /// <summary>Hersteller-Kennung (Labeler ID Code).</summary>
    public string LabelerId { get; set; } = "";

    /// <summary>Produkt-/Katalognummer.</summary>
    public string Product { get; set; } = "";

    /// <summary>Mengeneinheit-Kennung.</summary>
    public string UnitOfMeasure { get; set; } = "";

    /// <summary>Menge.</summary>
    public string Quantity { get; set; } = "";

    /// <summary>Datum (z. B. Verfall).</summary>
    public string Date { get; set; } = "";

    /// <summary>Charge/Los.</summary>
    public string Lot { get; set; } = "";

    /// <summary>Seriennummer.</summary>
    public string Serial { get; set; } = "";

    /// <summary>Produktionsdatum.</summary>
    public string ProductionDate { get; set; } = "";

    /// <summary>Name der Primärfunktion (für einen getrennten Sekundärcode); null = keine.</summary>
    public string? PrimaryFunction { get; set; }
}

/// <summary>Ein Datenbezeichner nach ANSI MH10.8.2 mit Wert.</summary>
public sealed class Mh10Element
{
    /// <summary>Datenbezeichner (z. B. „1P“, „S“, „Q“).</summary>
    public string Identifier { get; set; } = "";

    /// <summary>Wert mit Platzhaltern.</summary>
    public string Value { get; set; } = "";

    /// <summary>Unbekannte Felder; bleiben beim Speichern erhalten.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; set; }
}

/// <summary>Daten nach ANSI MH10.8.2 (ASC Data Identifier).</summary>
public sealed class Mh10Function : DataFunction
{
    /// <summary>Datenbezeichner in Reihenfolge.</summary>
    public List<Mh10Element> Elements { get; set; } = [];

    /// <summary>Kurztitel statt Langtitel in der Anzeige.</summary>
    public bool UseShortTitles { get; set; }
}

/// <summary>Format eines Blocks nach ISO/IEC 15434 (Formatkennung in Klammern).</summary>
public enum TransferSyntaxFormat
{
    /// <summary>01 – Transport.</summary>
    Transportation,
    /// <summary>02 – vollständige EDI-Nachricht.</summary>
    CompleteEdi,
    /// <summary>03 – ASC X12.</summary>
    X12,
    /// <summary>04 – UN/EDIFACT.</summary>
    Edifact,
    /// <summary>05 – GS1 Application Identifiers.</summary>
    Gs1,
    /// <summary>06 – ASC MH10 Data Identifiers.</summary>
    Mh10,
    /// <summary>07 – Freitext.</summary>
    FreeText,
    /// <summary>08 – CII-Syntax.</summary>
    Cii,
    /// <summary>09 – Binärdaten.</summary>
    Binary,
    /// <summary>10/11 – reserviert.</summary>
    Reserved,
    /// <summary>ASN.</summary>
    Asn,
    /// <summary>12 – Text Element Identifiers.</summary>
    TextElementIdentifiers,
}

/// <summary>Ein Formatblock nach ISO/IEC 15434.</summary>
public sealed class TransferSyntaxBlock
{
    /// <summary>Format.</summary>
    public TransferSyntaxFormat Format { get; set; } = TransferSyntaxFormat.Mh10;

    /// <summary>Version (X12, EDIFACT); null = keine.</summary>
    public string? Version { get; set; }

    /// <summary>Release; null = keins.</summary>
    public string? Release { get; set; }

    /// <summary>Edition; null = keine.</summary>
    public string? Edition { get; set; }

    /// <summary>Anzahl Bytes (Binärformat); null = aus den Daten.</summary>
    public string? Bytes { get; set; }

    /// <summary>Datentyp (Binärformat); null = keiner.</summary>
    public string? DataType { get; set; }

    /// <summary>Kompression (Binärformat); null = keine.</summary>
    public string? Compression { get; set; }

    /// <summary>Datenelemente in Reihenfolge (mit Platzhaltern), getrennt durch GS.</summary>
    public List<string> Elements { get; set; } = [];

    /// <summary>Unbekannte Felder; bleiben beim Speichern erhalten.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; set; }
}

/// <summary>Transfer Data Syntax nach ISO/IEC 15434: Umschlag „[)&gt;“ RS, Formatblöcke, RS EOT.</summary>
public sealed class TransferSyntaxFunction : DataFunction
{
    /// <summary>Formatblöcke.</summary>
    public List<TransferSyntaxBlock> Blocks { get; set; } = [];
}

/// <summary>Art eines NDEF-Datensatzes.</summary>
public enum NdefRecordKind
{
    /// <summary>URI.</summary>
    Uri,
    /// <summary>Text mit Sprachcode.</summary>
    Text,
    /// <summary>Smart Poster.</summary>
    SmartPoster,
    /// <summary>Eigener Typ (Typnamenformat, Typname, Nutzdaten).</summary>
    Custom,
    /// <summary>Bluetooth-Kopplung.</summary>
    BluetoothHandover,
    /// <summary>Leer.</summary>
    Empty,
}

/// <summary>Typnamenformat (TNF) eines eigenen NDEF-Datensatzes.</summary>
public enum NdefTypeNameFormat
{
    /// <summary>Leer.</summary>
    Empty,
    /// <summary>NFC Forum well-known type.</summary>
    WellKnown,
    /// <summary>MIME-Typ.</summary>
    Mime,
    /// <summary>Absolute URI.</summary>
    AbsoluteUri,
    /// <summary>Externer Typ.</summary>
    External,
    /// <summary>Unbekannt.</summary>
    Unknown,
    /// <summary>Unverändert.</summary>
    Unchanged,
}

/// <summary>Empfohlene Aktion eines Smart Posters.</summary>
public enum SmartPosterAction
{
    /// <summary>Keine.</summary>
    None,
    /// <summary>Ausführen.</summary>
    Execute,
    /// <summary>Speichern.</summary>
    Save,
    /// <summary>Zum Bearbeiten öffnen.</summary>
    Open,
}

/// <summary>Titel eines Smart Posters in einer Sprache.</summary>
public sealed class NdefTitle
{
    /// <summary>Sprachcode (z. B. „de“), eindeutig je Datensatz.</summary>
    public string Language { get; set; } = "";

    /// <summary>Titel mit Platzhaltern.</summary>
    public string Text { get; set; } = "";

    /// <summary>Unbekannte Felder; bleiben beim Speichern erhalten.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; set; }
}

/// <summary>Ein NDEF-Datensatz; welche Felder gelten, hängt von <see cref="Kind"/> ab. Texte mit Platzhaltern.</summary>
public sealed class NdefRecord
{
    /// <summary>Art.</summary>
    public NdefRecordKind Kind { get; set; } = NdefRecordKind.Uri;

    /// <summary>URI (URI, Smart Poster).</summary>
    public string? Uri { get; set; }

    /// <summary>Text (Text).</summary>
    public string? Text { get; set; }

    /// <summary>Sprachcode (Text).</summary>
    public string? Language { get; set; }

    /// <summary>Als UTF-16 statt UTF-8 kodieren (Text, eigener Typ).</summary>
    public bool Utf16 { get; set; }

    /// <summary>Titel je Sprache (Smart Poster).</summary>
    public List<NdefTitle> Titles { get; set; } = [];

    /// <summary>Empfohlene Aktion (Smart Poster).</summary>
    public SmartPosterAction Action { get; set; } = SmartPosterAction.None;

    /// <summary>Typ (Smart Poster: MIME-Typ des Ziels; eigener Typ: Typname, z. B. „yourdomain.com:custom“).</summary>
    public string? TypeName { get; set; }

    /// <summary>Größe des Ziels in Bytes (Smart Poster); null = keine.</summary>
    public int? Size { get; set; }

    /// <summary>Typnamenformat (eigener Typ).</summary>
    public NdefTypeNameFormat TypeNameFormat { get; set; } = NdefTypeNameFormat.External;

    /// <summary>Nutzdaten (eigener Typ).</summary>
    public string? Payload { get; set; }

    /// <summary>Nutzdaten sind Hex statt Text.</summary>
    public bool PayloadIsHex { get; set; }

    /// <summary>Geräteadresse HH:HH:HH:HH:HH:HH (Bluetooth).</summary>
    public string? DeviceAddress { get; set; }

    /// <summary>Lokaler Name (Bluetooth).</summary>
    public string? LocalName { get; set; }

    /// <summary>Geräteklasse als drei Hex-Bytes (Bluetooth).</summary>
    public string? DeviceClass { get; set; }

    /// <summary>Dienstklassen als Hex-Paare (Bluetooth).</summary>
    public string? ServiceClasses { get; set; }

    /// <summary>Hauptversion (Bluetooth).</summary>
    public int MajorVersion { get; set; } = 1;

    /// <summary>Nebenversion (Bluetooth).</summary>
    public int MinorVersion { get; set; } = 2;

    /// <summary>Sichere Kopplung (Secure Simple Pairing).</summary>
    public bool SecurePairing { get; set; }

    /// <summary>Unbekannte Felder; bleiben beim Speichern erhalten.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; set; }
}

/// <summary>NFC: NDEF-Nachricht als Hex-Daten (für <see cref="Model.NfcTagItem"/> oder HF-RFID-Blöcke).</summary>
public sealed class NfcFunction : DataFunction
{
    /// <summary>Datensätze in Reihenfolge.</summary>
    public List<NdefRecord> Records { get; set; } = [];

    /// <summary>Capability Container einschließen.</summary>
    public bool IncludeCapabilityContainer { get; set; }
}

/// <summary>Formel (E10): Ausdruck wie in einer Tabellenkalkulation, ohne Ausführung von Code.</summary>
public sealed class FormulaFunction : DataFunction
{
    /// <summary>Der Ausdruck; Datenquellen als <c>[Name]</c> bzw. Name.</summary>
    public string Expression { get; set; } = "";
}

/// <summary>Kodierung einer verknüpften Textdatei.</summary>
public enum FileEncoding
{
    /// <summary>Automatisch (BOM, sonst UTF-8).</summary>
    Auto,
    /// <summary>ASCII.</summary>
    Ascii,
    /// <summary>UTF-8.</summary>
    Utf8,
    /// <summary>UTF-16 Little Endian.</summary>
    Utf16,
    /// <summary>UTF-16 Big Endian.</summary>
    Utf16BigEndian,
    /// <summary>Windows-1252.</summary>
    Windows1252,
}

/// <summary>Was „Mit Datei verknüpfen“ liefert.</summary>
public enum FileLinkContent
{
    /// <summary>Den Text der Datei.</summary>
    Text,
    /// <summary>Die Datei als Grafik (für Bildobjekte).</summary>
    Graphic,
}

/// <summary>Mit Datei verknüpfen: der Inhalt einer Datei als Wert.</summary>
public sealed class FileLinkFunction : DataFunction
{
    /// <summary>Dateiname (absolut oder relativ zum Etikett) mit Platzhaltern.</summary>
    public string FileName { get; set; } = "";

    /// <summary>Kodierung.</summary>
    public FileEncoding Encoding { get; set; } = FileEncoding.Auto;

    /// <summary>Text oder Grafik.</summary>
    public FileLinkContent Content { get; set; } = FileLinkContent.Text;
}

/// <summary>Mit Objekt verknüpfen: der (aufgelöste) Inhalt eines anderen Objekts des Etiketts.</summary>
public sealed class ObjectLinkFunction : DataFunction
{
    /// <summary>Kennung des Objekts (<see cref="Model.LabelItem.Id"/>).</summary>
    public string ObjectId { get; set; } = "";
}

/// <summary>Art der Postleitzahl bei MaxiCode.</summary>
public enum MaxiCodePostalCode
{
    /// <summary>Fünf Ziffern.</summary>
    Five,
    /// <summary>Neun Ziffern.</summary>
    Nine,
    /// <summary>Fünf oder neun Ziffern.</summary>
    FiveOrNine,
    /// <summary>Fünf plus vier Ziffern.</summary>
    FivePlusFour,
    /// <summary>Sechs Zeichen alphanumerisch.</summary>
    SixAlphanumeric,
}

/// <summary>MaxiCode-Inhalt (strukturiert nach UPS-Feldern oder unstrukturiert).</summary>
public sealed class MaxiCodeFunction : DataFunction
{
    /// <summary>Modus (2 … 6).</summary>
    public int Mode { get; set; } = 2;

    /// <summary>Strukturierte Felder (sonst <see cref="UnstructuredData"/>).</summary>
    public bool Structured { get; set; } = true;

    /// <summary>Art der Postleitzahl.</summary>
    public MaxiCodePostalCode PostalCodeType { get; set; } = MaxiCodePostalCode.FiveOrNine;

    /// <summary>Postleitzahl des Empfängers.</summary>
    public string PostalCode { get; set; } = "";

    /// <summary>Vierstellige Erweiterung der Postleitzahl.</summary>
    public string PostalCodeExtension { get; set; } = "";

    /// <summary>ISO-Ländercode des Empfängers.</summary>
    public string CountryCode { get; set; } = "";

    /// <summary>Serviceklasse.</summary>
    public string ServiceClass { get; set; } = "";

    /// <summary>Formatkopf der Transportdaten.</summary>
    public string TransportHeader { get; set; } = "";

    /// <summary>Sendungsverfolgungsnummer.</summary>
    public string TrackingNumber { get; set; } = "";

    /// <summary>UPS SCAC.</summary>
    public string Scac { get; set; } = "";

    /// <summary>UPS-Kontonummer.</summary>
    public string AccountNumber { get; set; } = "";

    /// <summary>Julianischer Abholtag.</summary>
    public string PickupDay { get; set; } = "";

    /// <summary>Sendungs-Id.</summary>
    public string ShipmentId { get; set; } = "";

    /// <summary>Paket x von y.</summary>
    public string PackageOf { get; set; } = "";

    /// <summary>Paketgewicht.</summary>
    public string Weight { get; set; } = "";

    /// <summary>Adressprüfung.</summary>
    public string AddressValidation { get; set; } = "";

    /// <summary>Empfängeradresse.</summary>
    public string Address { get; set; } = "";

    /// <summary>Empfängerstadt.</summary>
    public string City { get; set; } = "";

    /// <summary>Empfänger-Bundesstaat.</summary>
    public string State { get; set; } = "";

    /// <summary>Unstrukturierte Daten.</summary>
    public string UnstructuredData { get; set; } = "";
}

/// <summary>USPS Intelligent Mail Barcode (strukturiert oder unstrukturiert).</summary>
public sealed class IntelligentMailFunction : DataFunction
{
    /// <summary>Strukturierte Felder (sonst <see cref="UnstructuredData"/>).</summary>
    public bool Structured { get; set; } = true;

    /// <summary>Barcode-Kennung (2 Stellen).</summary>
    public string BarcodeId { get; set; } = "";

    /// <summary>Service-Typ (3 Stellen).</summary>
    public string ServiceType { get; set; } = "";

    /// <summary>Mailer-Kennung (6 oder 9 Stellen).</summary>
    public string MailerId { get; set; } = "";

    /// <summary>Seriennummer (5 … 10 Stellen).</summary>
    public string SerialNumber { get; set; } = "";

    /// <summary>Postleitzahl (0, 5, 9 oder 11 Stellen).</summary>
    public string RoutingCode { get; set; } = "";

    /// <summary>Unstrukturierte Daten.</summary>
    public string UnstructuredData { get; set; } = "";
}

/// <summary>EPC-Kodierschema (RFID).</summary>
public enum EpcScheme
{
    /// <summary>SGTIN-64.</summary>
    Sgtin64,
    /// <summary>SGTIN-96.</summary>
    Sgtin96,
    /// <summary>SGTIN-96 aus EAN-13.</summary>
    Sgtin96Ean13,
    /// <summary>SGTIN-96 MCS.</summary>
    Sgtin96Mcs,
    /// <summary>SGTIN-198.</summary>
    Sgtin198,
    /// <summary>SSCC-64.</summary>
    Sscc64,
    /// <summary>SSCC-96.</summary>
    Sscc96,
    /// <summary>SSCC-96 aus EAN-128.</summary>
    Sscc96Ean128,
    /// <summary>SGLN-64.</summary>
    Sgln64,
    /// <summary>SGLN-96.</summary>
    Sgln96,
    /// <summary>SGLN-195.</summary>
    Sgln195,
    /// <summary>GRAI-64.</summary>
    Grai64,
    /// <summary>GRAI-96.</summary>
    Grai96,
    /// <summary>GRAI-170.</summary>
    Grai170,
    /// <summary>GIAI-64.</summary>
    Giai64,
    /// <summary>GIAI-96.</summary>
    Giai96,
    /// <summary>GIAI-202.</summary>
    Giai202,
    /// <summary>GSRN-96.</summary>
    Gsrn96,
    /// <summary>GDTI-96.</summary>
    Gdti96,
    /// <summary>GDTI-113.</summary>
    Gdti113,
    /// <summary>GID-96.</summary>
    Gid96,
    /// <summary>ADI-var.</summary>
    AdiVar,
    /// <summary>DoD-64.</summary>
    Dod64,
    /// <summary>DoD-96.</summary>
    Dod96,
}

/// <summary>EPC-Kodierung: aus den Feldern des Schemas die EPC als Hex (für RFID-Datenfelder).</summary>
public sealed class EpcFunction : DataFunction
{
    /// <summary>Schema.</summary>
    public EpcScheme Scheme { get; set; } = EpcScheme.Sgtin96;

    /// <summary>Filterwert (0 … 7).</summary>
    public int Filter { get; set; }

    /// <summary>Felder des Schemas (z. B. „companyPrefix“, „itemReference“, „serial“) mit Platzhaltern; die Namen legt B10 fest.</summary>
    public SortedDictionary<string, string> Fields { get; set; } = new(StringComparer.Ordinal);
}
