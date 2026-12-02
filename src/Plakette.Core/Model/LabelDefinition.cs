// SPDX-License-Identifier: MIT
using System.Text.Json;
using System.Text.Json.Serialization;
using Plakette.Core.Data;

namespace Plakette.Core.Model;

/// <summary>
/// Ein Etikett einer Datei: Einrichtung, Datenmodell (Variablen, Funktionen, Datenbanken) und Seiten mit Ebenen und
/// Objekten. Alle Datenquellen teilen sich einen Namensraum (Namen eindeutig ohne Groß-/Kleinschreibung); Platzhalter
/// <c>{Name}</c> bzw. <c>{Datenbank.Feld}</c> verweisen darauf.
/// </summary>
public sealed class LabelDefinition
{
    /// <summary>Kennung, eindeutig in der Datei.</summary>
    public string Id { get; set; } = "label-1";

    /// <summary>Name des Etiketts; leer = Dateiname.</summary>
    public string Name { get; set; } = "";

    /// <summary>Freie Beschreibung.</summary>
    public string Description { get; set; } = "";

    /// <summary>Autor.</summary>
    public string Author { get; set; } = "";

    /// <summary>Kommentare.</summary>
    public string Comments { get; set; } = "";

    /// <summary>Revision (vom Benutzer bzw. der Vorlagenbibliothek gezählt, ≥ 0).</summary>
    public int Revision { get; set; }

    /// <summary>Ursprünglicher Dateiname (Import); null = keiner.</summary>
    public string? OriginalFileName { get; set; }

    /// <summary>Zeitstempel der Originaldatei als ISO 8601 (Import); null = keiner. Plakette schreibt beim Speichern keine Zeit.</summary>
    public string? OriginalTimestamp { get; set; }

    /// <summary>Kennung der gewählten Etikettenvorlage im Katalog (E7); null = keine.</summary>
    public string? StockId { get; set; }

    /// <summary>Kennung des Formulars, das statt des Druckdialogs zum Drucken dient; null = Druckdialog.</summary>
    public string? PrintFormId { get; set; }

    /// <summary>Kennung des Formulars für „Im Drucker speichern“; null = Standard.</summary>
    public string? StoreFormId { get; set; }

    /// <summary>Größe, Auflösung, Material und Druckeinstellungen.</summary>
    public LabelSetup Setup { get; set; } = new();

    /// <summary>Variablen (Eingabe, Zähler, Datum/Uhrzeit, fester Wert, Sondervariable, Verweis auf globale Variable).</summary>
    public List<Variable> Variables { get; set; } = [];

    /// <summary>Funktionen (Verketten, Teilstring, Linear, GS1 …); jede ist selbst eine Datenquelle.</summary>
    public List<DataFunction> Functions { get; set; } = [];

    /// <summary>Datenbanken; ihre Felder sind Datenquellen <c>{Datenbank.Feld}</c>.</summary>
    public List<DatabaseSource> Databases { get; set; } = [];

    /// <summary>Verknüpfungen zwischen Datenbanken über Schlüsselfelder.</summary>
    public List<DatabaseLink> DatabaseLinks { get; set; } = [];

    /// <summary>Seiten: mindestens der Rumpf der Vorderseite.</summary>
    public List<LabelPage> Pages { get; set; } = [new LabelPage()];

    /// <summary>
    /// Name der gewählten Etikettenvorlage im Katalog (E7, B11), wie er beim Wählen hieß – damit das Etikett sie auch
    /// ohne den Katalog nennt (z. B. auf einem anderen Rechner); null = keine bzw. unbekannt.
    /// </summary>
    public string? StockName { get; set; }

    /// <summary>Unbekannte Felder; bleiben beim Speichern erhalten.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; set; }

    /// <summary>
    /// Das Etikett ist für das Speichern im Drucker gedacht (B10, Store-Formular ohne eigenes Formular): die Seite Drucken
    /// öffnet den Bereich „Im Drucker speichern“ statt des normalen Drucks.
    /// </summary>
    public bool UseStoreForm { get; set; }

    /// <summary>
    /// Skriptsprache des Etiketts als Text (B16: <c>formula</c>, <c>python</c>, <c>vbscript</c>, auch Werte fremder Vorlagen);
    /// null = Formeln. Nur ein Feld: Skripte werden nie ausgeführt.
    /// </summary>
    public string? ScriptLanguage { get; set; }

    /// <summary>
    /// Die Hauptseite (Rumpf, Vorderseite) – die Seite, die Plakette 0.1 kannte. Fehlt sie, die erste Seite; ohne Seiten
    /// wird eine angelegt.
    /// </summary>
    [JsonIgnore]
    public LabelPage MainPage
    {
        get
        {
            Pages ??= [];
            foreach (var page in Pages)
                if (page is { Role: PageRole.Body, Side: PageSide.Front }) return page;
            foreach (var page in Pages)
                if (page is not null) return page;
            var created = new LabelPage();
            Pages.Add(created);
            return created;
        }
    }

    /// <summary>Die Seite mit Rolle und Seite; null, wenn es sie nicht gibt.</summary>
    public LabelPage? FindPage(PageRole role, PageSide side) =>
        (Pages ?? []).FirstOrDefault(p => p is not null && p.Role == role && p.Side == side);
}
