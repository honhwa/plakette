// SPDX-License-Identifier: MIT
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Plakette.Core.Model;

/// <summary>
/// Ein Formular der Datei (Druckstation, Bedienermaske, eigenes Druck- oder Store-Formular eines Etiketts). Die Objekte,
/// Ereignisse und Aktionen tragen ihre Art als Text (<see cref="Forms.FormObjectTypes"/>, <see cref="Forms.FormEvents"/>,
/// <see cref="Forms.FormActionTypes"/>); ihre Einstellungen stehen als Text in <see cref="Properties"/> bzw.
/// <see cref="FormAction.Parameters"/>, beschrieben im Katalog <see cref="Forms.FormCatalog"/> (Spezifikation 0.2 §4.6, B16).
/// </summary>
/// <remarks>
/// Lagen und Größen in geräteunabhängigen Pixeln (1/96 Zoll), Farben als <c>#AARRGGBB</c> bzw. <c>#RRGGBB</c>.
/// Standardwerte werden nicht geschrieben (auch nicht in <see cref="Properties"/>: <see cref="Forms.FormNormalizer"/>
/// entfernt Einträge mit dem Standard des Katalogs); unbekannte Felder und Einträge bleiben erhalten.
/// </remarks>
public sealed class FormDefinition
{
    /// <summary>Kennung, eindeutig in der Datei.</summary>
    public string Id { get; set; } = "";

    /// <summary>Name.</summary>
    public string Name { get; set; } = "";

    /// <summary>Beschreibung (Hilfe mit F1).</summary>
    public string Description { get; set; } = "";

    /// <summary>Objekte des Formulars in Z-Reihenfolge.</summary>
    public List<FormObject> Objects { get; set; } = [];

    /// <summary>Ereignisse des Formulars (geladen, schließen, Zeitgeber …) mit ihren Aktionen.</summary>
    public List<FormEventBinding> Events { get; set; } = [];

    /// <summary>Unbekannte Felder; bleiben beim Speichern erhalten.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; set; }

    /// <summary>
    /// Einstellungen des Formulars (Fenster, Hintergrund, Sperre, Zeitgeber, verteiltes Drucken …) als Name → Text; die
    /// Namen und Standardwerte stehen in <see cref="Forms.FormCatalog.FormProperties"/>. Fehlt ein Name, gilt der Standard.
    /// </summary>
    public SortedDictionary<string, string> Properties { get; set; } = new(StringComparer.Ordinal);

    /// <summary>
    /// Skriptsprache des Formulars als Text (<c>formula</c>, <c>python</c>, <c>vbscript</c>); null = Formeln. Nur ein Feld:
    /// Skripte werden nie ausgeführt, Bedingungen und Skriptaktionen laufen über die Formel-Engine (fremde Sprachen nach
    /// Übersetzung durch <see cref="Data.FormulaEngines.Translator"/>).
    /// </summary>
    public string? ScriptLanguage { get; set; }

    /// <summary>Datenbanken, die das Formular verwendet (Tabelle, Navigator, Suche, Schleifen, SQL-Aktionen).</summary>
    public List<Data.DatabaseSource> Databases { get; set; } = [];

    /// <summary>Serielle Schnittstellen, deren empfangene Daten in eine Variable gehen (Ereignis „serielle Daten“).</summary>
    public List<FormSerialPort> SerialPorts { get; set; } = [];
}

/// <summary>Ein Objekt eines Formulars (Eingabefeld, Schaltfläche …).</summary>
public sealed class FormObject
{
    /// <summary>Art des Objekts als Text (<see cref="Forms.FormObjectTypes"/>, z. B. „button“, „editField“).</summary>
    public string Type { get; set; } = "";

    /// <summary>Kennung, eindeutig im Formular.</summary>
    public string Id { get; set; } = "";

    /// <summary>Name.</summary>
    public string Name { get; set; } = "";

    /// <summary>Ereignisse des Objekts (Klick, Änderung …) mit ihren Aktionen.</summary>
    public List<FormEventBinding> Events { get; set; } = [];

    /// <summary>Unbekannte Felder; bleiben beim Speichern erhalten.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; set; }

    /// <summary>
    /// Einstellungen des Objekts (Lage, Bindung, Schrift, Beschriftung …) als Name → Text; Namen und Standardwerte je Art in
    /// <see cref="Forms.FormCatalog.Object"/>. Fehlt ein Name, gilt der Standard.
    /// </summary>
    public SortedDictionary<string, string> Properties { get; set; } = new(StringComparer.Ordinal);

    /// <summary>Kinder einer Gruppe (<c>group</c>) in Z-Reihenfolge; Lagen relativ zur Gruppe.</summary>
    public List<FormObject> Items { get; set; } = [];

    /// <summary>Spalten einer Datenbanktabelle (<c>databaseTable</c>) in Reihenfolge.</summary>
    public List<FormTableColumn> Columns { get; set; } = [];
}

/// <summary>Ein Ereignis mit der Liste der Aktionen, die es auslöst.</summary>
public sealed class FormEventBinding
{
    /// <summary>Ereignis als Text (<see cref="Forms.FormEvents"/>, z. B. „click“, „loaded“, „timer“).</summary>
    public string Event { get; set; } = "";

    /// <summary>Aktionen in Reihenfolge.</summary>
    public List<FormAction> Actions { get; set; } = [];

    /// <summary>Unbekannte Felder; bleiben beim Speichern erhalten.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; set; }
}

/// <summary>Eine Aktion (Etikett öffnen, drucken, Variable setzen …), mit Unteraktionen als Baum.</summary>
public sealed class FormAction
{
    /// <summary>Art der Aktion als Text (<see cref="Forms.FormActionTypes"/>, z. B. „openLabel“, „printLabel“).</summary>
    public string Type { get; set; } = "";

    /// <summary>Kennung (erscheint in Fehlermeldungen als „Name (Id)“).</summary>
    public string Id { get; set; } = "";

    /// <summary>Name.</summary>
    public string Name { get; set; } = "";

    /// <summary>Beschreibung.</summary>
    public string Description { get; set; } = "";

    /// <summary>Aktiv (inaktive Aktionen werden übersprungen).</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Ausführungsbedingung als Formel; null = immer.</summary>
    public string? Condition { get; set; }

    /// <summary>Fehler als Warnung behandeln und weitermachen.</summary>
    public bool IgnoreErrors { get; set; }

    /// <summary>Variable, die den Fehlertext bekommt; null = keine.</summary>
    public string? ErrorVariable { get; set; }

    /// <summary>Unteraktionen.</summary>
    public List<FormAction> Actions { get; set; } = [];

    /// <summary>Unbekannte Felder; bleiben beim Speichern erhalten.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; set; }

    /// <summary>
    /// Parameter der Aktion als Name → Inhalt mit Platzhaltern (<c>{Variable}</c>); Namen und Standardwerte je Art in
    /// <see cref="Forms.FormCatalog.Action"/>. Fehlt ein Name, gilt der Standard.
    /// </summary>
    public SortedDictionary<string, string> Parameters { get; set; } = new(StringComparer.Ordinal);

    /// <summary>Im Hintergrund: das Ereignis wartet nicht auf die Aktion, ihre Fehler werden nur protokolliert.</summary>
    public bool Background { get; set; }

    /// <summary>Im Aktions-Editor zugeklappt (Zustand des Editors).</summary>
    public bool Collapsed { get; set; }

    /// <summary>Höhe des Editors der Aktion in Pixeln (Zustand des Editors); null = automatisch.</summary>
    public double? EditorHeight { get; set; }
}

/// <summary>Eine Spalte einer Datenbanktabelle im Formular.</summary>
public sealed class FormTableColumn
{
    /// <summary>Feld der Datenbank (Name in der Tabelle).</summary>
    public string Field { get; set; } = "";

    /// <summary>Spaltentitel; leer = Feldname.</summary>
    public string Title { get; set; } = "";

    /// <summary>Breite in Pixeln; null = automatisch.</summary>
    public double? Width { get; set; }

    /// <summary>Anderer Name (Alias) der Spalte für Aktionen und Variablen; null = keiner.</summary>
    public string? Alias { get; set; }

    /// <summary>Sichtbar.</summary>
    public bool Visible { get; set; } = true;

    /// <summary>Variable, die den Wert der gewählten Zeile bekommt; null = keine.</summary>
    public string? Variable { get; set; }

    /// <summary>Stil der Spalte (Ausrichtung): <c>left</c>, <c>center</c>, <c>right</c>; null = links.</summary>
    public string? Style { get; set; }

    /// <summary>Unbekannte Felder; bleiben beim Speichern erhalten.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; set; }
}

/// <summary>Eine serielle Schnittstelle eines Formulars (Waage, Scanner): empfangene Daten gehen in eine Variable.</summary>
public sealed class FormSerialPort
{
    /// <summary>Name der Schnittstelle (z. B. „COM3“, „/dev/ttyUSB0“).</summary>
    public string Port { get; set; } = "";

    /// <summary>Baudrate.</summary>
    public int BaudRate { get; set; } = 9600;

    /// <summary>Datenbits (5 … 8).</summary>
    public int DataBits { get; set; } = 8;

    /// <summary>Parität: <c>none</c>, <c>odd</c>, <c>even</c>, <c>mark</c>, <c>space</c>.</summary>
    public string Parity { get; set; } = "none";

    /// <summary>Stoppbits: <c>one</c>, <c>onePointFive</c>, <c>two</c>.</summary>
    public string StopBits { get; set; } = "one";

    /// <summary>Flusssteuerung: <c>none</c>, <c>xOnXOff</c>, <c>requestToSend</c>.</summary>
    public string Handshake { get; set; } = "none";

    /// <summary>Variable, die die empfangenen Daten bekommt.</summary>
    public string Variable { get; set; } = "";

    /// <summary>Daten, die beim Öffnen gesendet werden (Sonderzeichen-Syntax, z. B. <c>&lt;CR&gt;</c>); leer = keine.</summary>
    public string InitData { get; set; } = "";

    /// <summary>Daten beginnen nach diesem Text (Filter); leer = sofort.</summary>
    public string FilterStart { get; set; } = "";

    /// <summary>Daten enden vor diesem Text (Filter); leer = am Ende eines Empfangs.</summary>
    public string FilterEnd { get; set; } = "";

    /// <summary>Unbekannte Felder; bleiben beim Speichern erhalten.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; set; }
}
