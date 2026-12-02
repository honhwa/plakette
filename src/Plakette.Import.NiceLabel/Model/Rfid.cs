// SPDX-License-Identifier: MIT
namespace Plakette.Import.NiceLabel.Model;

/// <summary>RFID-Tag des Mediums.</summary>
public sealed class RfidTag
{
    /// <summary>Schreiben aktiv.</summary>
    public bool IsRfidWriteEnabled { get; set; }
    /// <summary>Read&amp;Print aktiv.</summary>
    public bool IsRfidReadAndPrintEnabled { get; set; }
    /// <summary>Taginformation vom Treiber (Struktur).</summary>
    public StructureNode? Information { get; set; }
    /// <summary>Einstellungen (Struktur: Leistung, Antenne, Wiederholungen …).</summary>
    public StructureNode? Settings { get; set; }
    /// <summary>Datenfelder.</summary>
    public List<RfidDataField> DataFields { get; set; } = [];
    /// <summary>Sicherheit.</summary>
    public RfidSecurity? Security { get; set; }
    /// <summary>Read&amp;Print-Datenquellen (Struktur).</summary>
    public List<StructureNode> ReadAndPrintDataSources { get; set; } = [];
    /// <summary>Unbekannte Elemente.</summary>
    public List<RawElement>? Unknown { get; set; }
}

/// <summary>RFID-Datenfeld (EPC, User, TID …).</summary>
public sealed class RfidDataField
{
    /// <summary>Feldtyp (Treiber).</summary>
    public int FieldTypeId { get; set; }
    /// <summary>Id.</summary>
    public Guid? Id { get; set; }
    /// <summary>Name.</summary>
    public string? Name { get; set; }
    /// <summary>EPC-Kodierung aktiv.</summary>
    public bool IsEpcEnabled { get; set; }
    /// <summary>EPC-Header.</summary>
    public int EpcHeader { get; set; }
    /// <summary>EPC-Kodierung.</summary>
    public int EpcEncodingId { get; set; }
    /// <summary>Startblock.</summary>
    public int BlockStart { get; set; }
    /// <summary>Sperre ab Block.</summary>
    public int BlockLockStart { get; set; }
    /// <summary>Anzahl gesperrter Blöcke.</summary>
    public int BlockLockNumber { get; set; }
    /// <summary>Einheitliche Blöcke.</summary>
    public bool HasUnifiedBlocks { get; set; }
    /// <summary>Read&amp;Store nötig.</summary>
    public bool IsReadAndStoreRequired { get; set; }
    /// <summary>Datenformat Read&amp;Store.</summary>
    public int ReadAndStoreDataFormat { get; set; }
    /// <summary>Sperrart (Rohwert).</summary>
    public string? Locking { get; set; }
    /// <summary>Datenblöcke.</summary>
    public List<RfidDataBlock> Blocks { get; set; } = [];
}

/// <summary>RFID-Datenblock.</summary>
public sealed class RfidDataBlock
{
    /// <summary>Blocknummer.</summary>
    public int BlockNumber { get; set; }
    /// <summary>Datentyp (Flags RfidDataTypes, Rohwert).</summary>
    public int DataType { get; set; }
    /// <summary>Fester Inhalt.</summary>
    public string? FixedData { get; set; }
    /// <summary>Datenquelle.</summary>
    public Ref? DataSourceReference { get; set; }
    /// <summary>Sperre.</summary>
    public RfidBlockLockType BlockLockType { get; set; }
}

/// <summary>RFID-Sicherheit.</summary>
public sealed class RfidSecurity
{
    /// <summary>Version.</summary>
    public int Version { get; set; }
    /// <summary>Zugangscode vorhanden (Struktur).</summary>
    public StructureNode? AccessCode { get; set; }
    /// <summary>Kill-Code vorhanden (Struktur).</summary>
    public StructureNode? KillCode { get; set; }
    /// <summary>Sperreinträge.</summary>
    public List<RfidLockItem> LockingItems { get; set; } = [];
}

/// <summary>Sperreintrag.</summary>
public sealed class RfidLockItem
{
    /// <summary>Originaltyp.</summary>
    public string TypeName { get; set; } = "";
    /// <summary>Name.</summary>
    public string? Name { get; set; }
    /// <summary>Gesperrt.</summary>
    public bool IsLocked { get; set; }
    /// <summary>Reserviert.</summary>
    public bool IsReserved { get; set; }
    /// <summary>Feldtyp.</summary>
    public int FieldTypeId { get; set; }
    /// <summary>Art.</summary>
    public int LockItemType { get; set; }
    /// <summary>Zugangscode Pflicht.</summary>
    public bool IsAccessCodeObligatory { get; set; }
    /// <summary>Verknüpfte Sperre.</summary>
    public bool IsLinkedLock { get; set; }
    /// <summary>Anzahl Blöcke.</summary>
    public int NumberOfBlocks { get; set; }
}
