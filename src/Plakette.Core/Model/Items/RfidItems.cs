// SPDX-License-Identifier: MIT
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Plakette.Core.Model;

/// <summary>Speicherbank bzw. Datenfeld eines RFID-Tags.</summary>
public enum RfidBank
{
    /// <summary>EPC.</summary>
    Epc,
    /// <summary>Nutzdaten (User).</summary>
    User,
    /// <summary>Tag-Kennung (TID).</summary>
    Tid,
    /// <summary>Reserviert (Passwörter).</summary>
    Reserved,
    /// <summary>GID.</summary>
    Gid,
    /// <summary>CID.</summary>
    Cid,
}

/// <summary>Datentyp eines RFID-Datenfelds.</summary>
public enum RfidDataType
{
    /// <summary>Hexadezimal.</summary>
    Hex,
    /// <summary>ASCII.</summary>
    Ascii,
    /// <summary>Numerisch.</summary>
    Numeric,
    /// <summary>EPC (aus einer EPC-Funktion).</summary>
    Epc,
    /// <summary>Speicherblock.</summary>
    Block,
    /// <summary>Binär, Little Endian.</summary>
    BinaryLittleEndian,
    /// <summary>Binär, Big Endian.</summary>
    BinaryBigEndian,
    /// <summary>Zeichenkette linksbündig.</summary>
    StringLeft,
    /// <summary>Zeichenkette rechtsbündig.</summary>
    StringRight,
    /// <summary>Breitzeichen-Zeichenkette linksbündig.</summary>
    WideStringLeft,
    /// <summary>Breitzeichen-Zeichenkette rechtsbündig.</summary>
    WideStringRight,
}

/// <summary>Sperren einer Speicherbank oder von Blöcken.</summary>
public enum RfidLockAction
{
    /// <summary>Beibehalten (nicht ändern).</summary>
    Preserve,
    /// <summary>Sperren.</summary>
    Lock,
    /// <summary>Entsperren.</summary>
    Unlock,
    /// <summary>Neu sperren.</summary>
    Relock,
    /// <summary>Dauerhaft sperren.</summary>
    PermanentLock,
    /// <summary>Dauerhaft entsperren.</summary>
    PermanentUnlock,
    /// <summary>Dauerhaft neu sperren.</summary>
    PermanentRelock,
}

/// <summary>Leistungsdämpfung beim Lesen/Schreiben.</summary>
public enum RfidPowerLevel
{
    /// <summary>Normal.</summary>
    Normal,
    /// <summary>Halb.</summary>
    Half,
    /// <summary>Viertel.</summary>
    Quarter,
    /// <summary>Achtel.</summary>
    Eighth,
}

/// <summary>Quelle für Read &amp; Print.</summary>
public enum RfidReadSourceKind
{
    /// <summary>Eindeutige Tag-Kennung (Seriennummer, TID).</summary>
    TagId,
    /// <summary>EPC.</summary>
    Epc,
    /// <summary>Nutzdaten.</summary>
    User,
}

/// <summary>Format gelesener RFID-Daten.</summary>
public enum RfidReadFormat
{
    /// <summary>Hexadezimal.</summary>
    Hex,
    /// <summary>ASCII.</summary>
    Ascii,
    /// <summary>Numerisch.</summary>
    Numeric,
}

/// <summary>Einheit von Start und Länge beim Lesen.</summary>
public enum RfidReadUnit
{
    /// <summary>Bytes.</summary>
    Bytes,
    /// <summary>Blöcke.</summary>
    Blocks,
}

/// <summary>Verhalten des Druckers, wenn ein Tag auch nach allen Versuchen nicht beschrieben werden kann (<c>^RS</c>, B10).</summary>
public enum RfidErrorHandling
{
    /// <summary>Kein besonderes Verhalten: Format verwerfen und weitermachen (<c>N</c>).</summary>
    None,
    /// <summary>Drucker anhalten (<c>P</c>).</summary>
    Pause,
    /// <summary>Fehlerzustand (<c>E</c>).</summary>
    Error,
}

/// <summary>Read &amp; Print: Daten vom Tag lesen und als Text oder Barcode drucken.</summary>
public sealed class RfidReadSource
{
    /// <summary>Quelle auf dem Tag.</summary>
    public RfidReadSourceKind Source { get; set; } = RfidReadSourceKind.Epc;

    /// <summary>Format der gelesenen Daten.</summary>
    public RfidReadFormat Format { get; set; } = RfidReadFormat.Hex;

    /// <summary>Beginn der zu lesenden Daten.</summary>
    public int Start { get; set; }

    /// <summary>Länge der zu lesenden Daten (0 = alles).</summary>
    public int Length { get; set; }

    /// <summary>Einheit von Start und Länge.</summary>
    public RfidReadUnit Unit { get; set; } = RfidReadUnit.Bytes;

    /// <summary>Vorschauwert im Designer; null = „?“ in der Länge.</summary>
    public string? Preview { get; set; }

    /// <summary>Unbekannte Felder; bleiben beim Speichern erhalten.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; set; }
}

/// <summary>Ein Datenfeld eines RFID-Tags.</summary>
public sealed class RfidDataField
{
    /// <summary>Speicherbank.</summary>
    public RfidBank Bank { get; set; } = RfidBank.Epc;

    /// <summary>Datentyp.</summary>
    public RfidDataType DataType { get; set; } = RfidDataType.Hex;

    /// <summary>Startblock.</summary>
    public int StartBlock { get; set; }

    /// <summary>Daten mit Platzhaltern (z. B. <c>{EPC}</c> aus einer EPC-Funktion).</summary>
    public string Data { get; set; } = "";

    /// <summary>Sperren nach dem Schreiben.</summary>
    public RfidLockAction Lock { get; set; } = RfidLockAction.Preserve;

    /// <summary>Gesperrte Blöcke als Liste, z. B. „1,3,5-7“; null = die ganze Bank.</summary>
    public string? LockBlocks { get; set; }

    /// <summary>Unbekannte Felder; bleiben beim Speichern erhalten.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; set; }

    /// <summary>
    /// Erwarteter EPC-Header als Hex (B10, z. B. „30“ für SGTIN-96): die EPC-Daten müssen damit beginnen, sonst ist es ein
    /// Fehler am Objekt; null = keine Prüfung.
    /// </summary>
    public string? EpcHeader { get; set; }

    /// <summary>Kennung der EPC-Kodierung (B10, z. B. „sgtin96“, aus einem Import; nur Information); null = keine.</summary>
    public string? EncodingId { get; set; }
}

/// <summary>
/// RFID-Tag (unsichtbares Objekt): was beim Druck auf den Tag des Etiketts geschrieben wird. Lage und Größe haben keine
/// Bedeutung. Zugangs- und Kill-Passwort sind Daten des Tags (meist aus einer Variablen), keine Zugangsdaten des Benutzers.
/// </summary>
public sealed class RfidTagItem : LabelItem
{
    /// <summary>Auf den Tag schreiben.</summary>
    public bool WriteEnabled { get; set; } = true;

    /// <summary>Tag-Typ aus der Tagliste des Druckers (z. B. „Gen2“); null = Druckereinstellung.</summary>
    public string? TagType { get; set; }

    /// <summary>Zu schreibende Datenfelder.</summary>
    public List<RfidDataField> Fields { get; set; } = [];

    /// <summary>Zugangspasswort (ASCII, Hex oder Zahl) mit Platzhaltern; null = keins.</summary>
    public string? AccessPassword { get; set; }

    /// <summary>Kill-Code mit Platzhaltern; null = keiner.</summary>
    public string? KillPassword { get; set; }

    /// <summary>Leseleistung (Druckerwert); null = Druckereinstellung.</summary>
    public int? ReadPower { get; set; }

    /// <summary>Schreibleistung (Druckerwert); null = Druckereinstellung.</summary>
    public int? WritePower { get; set; }

    /// <summary>Antennenelement (z. B. „A4“); null = Druckereinstellung.</summary>
    public string? Antenna { get; set; }

    /// <summary>Programmierposition (Antennenversatz) in mm; null = Druckereinstellung.</summary>
    public double? ProgramPositionMm { get; set; }

    /// <summary>Wiederholungen bei Schreibfehler; null = Druckereinstellung.</summary>
    public int? Retries { get; set; }

    /// <summary>Nach so vielen fehlerhaften Tags anhalten (fehlerhafte Etiketten werden als VOID gedruckt); null = Druckereinstellung.</summary>
    public int? MaxBadTags { get; set; }

    /// <summary>Schreiben prüfen.</summary>
    public bool VerifyWrite { get; set; }

    /// <summary>Nur gültige EPC-Tags beschreiben.</summary>
    public bool CheckValidEpc { get; set; }

    /// <summary>EAS-Bit (Diebstahlsicherung) setzen; null = nicht ändern.</summary>
    public bool? Eas { get; set; }

    /// <summary>Etikett nur vorschieben, nicht bedrucken.</summary>
    public bool FeedWithoutPrint { get; set; }

    /// <summary>Leistungsdämpfung.</summary>
    public RfidPowerLevel PowerLevel { get; set; } = RfidPowerLevel.Normal;

    /// <summary>Rand-Lesen.</summary>
    public bool MarginRead { get; set; }

    /// <summary>Länge des VOID-Aufdrucks bei einem fehlerhaften Tag in mm (B10, <c>^RS</c>); null = Druckereinstellung (ganzes Etikett).</summary>
    public double? VoidLengthMm { get; set; }

    /// <summary>Verhalten nach erfolglosen Versuchen (B10, <c>^RS</c>); null = Druckereinstellung.</summary>
    public RfidErrorHandling? ErrorHandling { get; set; }

    /// <summary>
    /// Weitere Einstellungen des Druckertreibers zum Tag (B10, Name → Wert, z. B. aus einem Import). Plakette druckt
    /// treiberlos, wertet sie nicht aus und gibt sie unverändert weiter.
    /// </summary>
    public SortedDictionary<string, string> PrinterSettings { get; set; } = new(StringComparer.Ordinal);
}

/// <summary>NFC-Tag (unsichtbares Objekt): NDEF-Daten für den HF-Tag des Etiketts, meist aus einer NFC-Funktion.</summary>
public sealed class NfcTagItem : LabelItem
{
    /// <summary>Daten als Hex mit Platzhaltern (z. B. <c>{Ndef}</c>).</summary>
    public string Data { get; set; } = "";

    /// <summary>Tag-Typ; null = Druckereinstellung.</summary>
    public string? TagType { get; set; }

    /// <summary>Tag nach dem Schreiben dauerhaft sperren.</summary>
    public bool Lock { get; set; }
}
