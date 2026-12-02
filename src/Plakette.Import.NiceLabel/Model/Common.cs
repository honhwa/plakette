// SPDX-License-Identifier: MIT
using System.Security.Cryptography;
using System.Text.Json.Serialization;

namespace Plakette.Import.NiceLabel.Model;

/// <summary>Art des Ziels eines Verweises (nach der Auflösung im zweiten Durchlauf).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<RefTargetKind>))]
public enum RefTargetKind
{
    /// <summary>Nicht aufgelöst.</summary>
    Unresolved,
    /// <summary>Variable.</summary>
    Variable,
    /// <summary>Funktion.</summary>
    Function,
    /// <summary>Datenbank.</summary>
    Database,
    /// <summary>Tabelle/Datensatzmenge einer Datenbank.</summary>
    DataSet,
    /// <summary>Datenbankfeld.</summary>
    DatabaseField,
    /// <summary>Etikettenobjekt (z. B. „mit anderem Objekt verknüpfen“, relative Position).</summary>
    DocumentItem,
    /// <summary>Gruppe.</summary>
    Group,
    /// <summary>Ebene.</summary>
    Layer,
    /// <summary>Etikett (Format).</summary>
    Label,
    /// <summary>Formular.</summary>
    Form,
    /// <summary>Externe oder Spezial-Datenquelle.</summary>
    SpecialDataSource,
    /// <summary>Sonstiges Element mit Id.</summary>
    Other,
}

/// <summary>Verweis per GUID; Ziel wird im zweiten Durchlauf eingetragen.</summary>
public sealed class Ref
{
    /// <summary>Id des Ziels.</summary>
    public Guid Id { get; set; }

    /// <summary>Art des Ziels nach Auflösung.</summary>
    public RefTargetKind Kind { get; set; } = RefTargetKind.Unresolved;

    /// <summary>Name des Ziels nach Auflösung.</summary>
    public string? Name { get; set; }

    /// <summary>True, wenn das Ziel gefunden wurde.</summary>
    [JsonIgnore]
    public bool IsResolved => Kind != RefTargetKind.Unresolved;
}

/// <summary>Binärdaten (eingebettetes Bild, DEVMODE). In JSON standardmäßig nur Länge und Prüfsumme.</summary>
public sealed class BinaryBlob
{
    /// <summary>Erzeugt einen Blob.</summary>
    public BinaryBlob(byte[] data)
    {
        Data = data;
        Sha256 = Convert.ToHexStringLower(SHA256.HashData(data));
    }

    /// <summary>Inhalt.</summary>
    public byte[] Data { get; }

    /// <summary>Länge in Byte.</summary>
    public int Length => Data.Length;

    /// <summary>SHA-256 (hex).</summary>
    public string Sha256 { get; }

    /// <summary>Erkanntes Dateiformat (png, jpeg, wmf, emf, bmp, gif, tiff, pdf, svg …) oder null.</summary>
    public string? DetectedFormat { get; set; }
}

/// <summary>Unbekanntes oder nicht übernommenes Element, unverändert als XML mitgeführt.</summary>
public sealed class RawElement
{
    /// <summary>Elementname.</summary>
    public string Element { get; set; } = "";

    /// <summary>Wert des Attributs <c>Type</c>, falls vorhanden.</summary>
    public string? Type { get; set; }

    /// <summary>Ort in der Datei.</summary>
    public string Location { get; set; } = "";

    /// <summary>Originales XML des Elements.</summary>
    public string Xml { get; set; } = "";
}

/// <summary>Generischer Strukturknoten (Formulare, Filter, Funktionsparameter, unbekannte Objekte).</summary>
public sealed class StructureNode
{
    /// <summary>Elementname.</summary>
    public string Element { get; set; } = "";

    /// <summary>Attribut <c>Type</c>.</summary>
    public string? Type { get; set; }

    /// <summary>Textwert bei Blattknoten (dekodiert bei <c>Base64Encoded</c>; Binärwerte nur als Länge).</summary>
    public string? Value { get; set; }

    /// <summary>Kindknoten.</summary>
    public List<StructureNode>? Children { get; set; }

    /// <summary>Verweis per Id (Knoten mit Kind <c>Id</c>, z. B. <c>DataSourceReference</c>), im zweiten Durchlauf aufgelöst; nur bei Formularen und Aktionen.</summary>
    public Ref? Reference { get; set; }

    /// <summary>Eingebettete Binärdaten (<c>Base64StringValue</c>, z. B. Bild einer Schaltfläche); nur bei Formularen.</summary>
    [JsonIgnore]
    public BinaryBlob? Binary { get; set; }

    /// <summary>Erstes Kind mit dem Elementnamen oder null.</summary>
    public StructureNode? Child(string element) => Children?.FirstOrDefault(c => c.Element == element);
}
