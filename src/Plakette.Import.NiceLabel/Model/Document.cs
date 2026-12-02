// SPDX-License-Identifier: MIT
namespace Plakette.Import.NiceLabel.Model;

/// <summary>Aktion eines Formularereignisses (nur Struktur; nie ausgeführt).</summary>
public sealed class FormAction
{
    /// <summary>Originaltyp, z. B. <c>PrintFormatAction</c>.</summary>
    public string TypeName { get; set; } = "";
    /// <summary>Name.</summary>
    public string? Name { get; set; }
    /// <summary>Skripttext bei Skriptaktionen (nie ausgeführt).</summary>
    public string? Script { get; set; }
    /// <summary>Skriptsprache.</summary>
    public ScriptType? ScriptType { get; set; }
    /// <summary>Untergeordnete Aktionen.</summary>
    public List<FormAction> Actions { get; set; } = [];
    /// <summary>Alle Parameter als Struktur.</summary>
    public StructureNode? Parameters { get; set; }
}

/// <summary>Ereignis mit Aktionen.</summary>
public sealed class FormEvent
{
    /// <summary>Ereignis (Rohwert bzw. Name).</summary>
    public string EventType { get; set; } = "";
    /// <summary>Intervall in Millisekunden (Zeitgeber, Inaktivität).</summary>
    public int? IntervalMs { get; set; }
    /// <summary>Aktionen.</summary>
    public List<FormAction> Actions { get; set; } = [];
}

/// <summary>Formularobjekt (nur Struktur).</summary>
public sealed class FormObject
{
    /// <summary>Originaltyp (<c>Button</c>, <c>EditField</c> …).</summary>
    public string TypeName { get; set; } = "";
    /// <summary>Id.</summary>
    public Guid? Id { get; set; }
    /// <summary>Name.</summary>
    public string? Name { get; set; }
    /// <summary>Rahmen in geräteunabhängigen Pixeln.</summary>
    public RectGeometry? Geometry { get; set; }
    /// <summary>Beschriftung.</summary>
    public string? Caption { get; set; }
    /// <summary>Tabulatorreihenfolge.</summary>
    public int? TabOrder { get; set; }
    /// <summary>Ereignisse.</summary>
    public List<FormEvent> Events { get; set; } = [];
    /// <summary>Alle Eigenschaften als Struktur (ohne Ereignisse).</summary>
    public StructureNode? Properties { get; set; }
}

/// <summary>Formular aus <c>.nsln</c> bzw. <c>.xff</c> (nur Struktur, Vorlage für B16).</summary>
public sealed class Form
{
    /// <summary>Id.</summary>
    public Guid? Id { get; set; }
    /// <summary>Name.</summary>
    public string Name { get; set; } = "";
    /// <summary>Container-Eintrag.</summary>
    public string EntryName { get; set; } = "";
    /// <summary>Breite (DIP bzw. Pixel).</summary>
    public double Width { get; set; }
    /// <summary>Höhe.</summary>
    public double Height { get; set; }
    /// <summary>Skriptsprache.</summary>
    public ScriptType ScriptType { get; set; }
    /// <summary>Allgemeine Eigenschaften (Struktur).</summary>
    public StructureNode? General { get; set; }
    /// <summary>Fenster (Struktur).</summary>
    public StructureNode? Window { get; set; }
    /// <summary>Formularereignisse.</summary>
    public List<FormEvent> Events { get; set; } = [];
    /// <summary>Objekte.</summary>
    public List<FormObject> Objects { get; set; } = [];
    /// <summary>Datenquellen des Formulars.</summary>
    public DataSourceCatalog DataSources { get; set; } = new();
    /// <summary>Weitere Elemente des Formulars (Datenbanknutzung, serielle Schnittstellen …) als Struktur.</summary>
    public List<StructureNode> Other { get; set; } = [];
}

/// <summary>Kopf der Lösung (Manifest <c>.slnx</c>).</summary>
public sealed class SolutionInfo
{
    /// <summary>Id.</summary>
    public Guid Id { get; set; }
    /// <summary>Name.</summary>
    public string Name { get; set; } = "";
    /// <summary>Beschreibung.</summary>
    public string? Description { get; set; }
    /// <summary>Modellversion (fehlt → 1).</summary>
    public int FileVersion { get; set; } = 1;
    /// <summary>Dokument-Revision.</summary>
    public int? Revision { get; set; }
    /// <summary>Etikett oder Lösung.</summary>
    public SolutionType SolutionType { get; set; }
    /// <summary>Startformular.</summary>
    public Ref? DefaultItem { get; set; }
    /// <summary>Anzahl Lizenzeinträge (Inhalt bewusst nicht übernommen).</summary>
    public int LicenseInfoCount { get; set; }
    /// <summary>Kurzinfo: Anzahl Etiketten.</summary>
    public int? SummaryFormatCount { get; set; }
    /// <summary>Kurzinfo: Anzahl Formulare.</summary>
    public int? SummaryFormCount { get; set; }
    /// <summary>Kurzinfo: Fehler beim Speichern.</summary>
    public bool? SummaryHasErrors { get; set; }
    /// <summary>Kassenbondruck.</summary>
    public bool IsReceiptPrinting { get; set; }
    /// <summary>Unbekannte Elemente.</summary>
    public List<RawElement>? Unknown { get; set; }
}

/// <summary>Ein Stream eines Compound Files bzw. ein nicht ausgewerteter Container-Eintrag.</summary>
public sealed class SourceEntry
{
    /// <summary>Name.</summary>
    public string Name { get; set; } = "";
    /// <summary>Größe in Byte.</summary>
    public long Size { get; set; }
    /// <summary>Ausgewertet.</summary>
    public bool Evaluated { get; set; }
}

/// <summary>Informationen speziell aus <c>.lbl</c>.</summary>
public sealed class LblInfo
{
    /// <summary>Kopf („NicePower“ oder „NiceLabel“).</summary>
    public string Header { get; set; } = "";
    /// <summary>Formatversion (≤ 29).</summary>
    public int Version { get; set; }
    /// <summary>Version aus Stream <c>V2R5 Data</c>.</summary>
    public int? V2R5Version { get; set; }
    /// <summary>Etikett war passwortgeschützt (Passwort geprüft).</summary>
    public bool WasPasswordProtected { get; set; }
    /// <summary>Verwendete Codepage für ANSI-Texte.</summary>
    public int CodePage { get; set; }
    /// <summary>Alle Streams.</summary>
    public List<SourceEntry> Streams { get; set; } = [];
}

/// <summary>Wurzel des Zwischenmodells einer importierten Datei.</summary>
public sealed class ImportedDocument
{
    /// <summary>Formatversion dieses Zwischenmodells.</summary>
    public string ModelVersion { get; set; } = "0.1";
    /// <summary>Quellformat.</summary>
    public SourceFormat SourceFormat { get; set; }
    /// <summary>Dateiname.</summary>
    public string FileName { get; set; } = "";
    /// <summary>Lösung (Manifest).</summary>
    public SolutionInfo Solution { get; set; } = new();
    /// <summary>Datenquellen der Lösung (bei .nlbl die des Etiketts).</summary>
    public DataSourceCatalog DataSources { get; set; } = new();
    /// <summary>Etiketten.</summary>
    public List<Label> Labels { get; set; } = [];
    /// <summary>Formulare (nur Struktur).</summary>
    public List<Form> Forms { get; set; } = [];
    /// <summary>Weitere, nicht ausgewertete Container-Einträge (Triggers, Translations, Thumbnails …).</summary>
    public List<SourceEntry> OtherEntries { get; set; } = [];
    /// <summary>Nur bei .lbl.</summary>
    public LblInfo? Lbl { get; set; }
}
