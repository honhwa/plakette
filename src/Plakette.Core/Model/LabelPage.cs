// SPDX-License-Identifier: MIT
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Plakette.Core.Model;

/// <summary>Rolle einer Seite (Fläche) eines Etiketts.</summary>
public enum PageRole
{
    /// <summary>Das Etikett selbst (Rumpf).</summary>
    Body,
    /// <summary>Kopf: Kopfetikett eines Stapels bzw. oberer Teil eines Belegs.</summary>
    Header,
    /// <summary>Fuß: Fußetikett eines Stapels bzw. unterer Teil eines Belegs.</summary>
    Footer,
}

/// <summary>Seite des Materials.</summary>
public enum PageSide
{
    /// <summary>Vorderseite.</summary>
    Front,
    /// <summary>Rückseite (doppelseitiger Druck).</summary>
    Back,
}

/// <summary>Senkrechte Lage des Inhalts bei variabler Länge.</summary>
public enum ContentAlignment
{
    /// <summary>Keine (Objekte bleiben, wo sie sind).</summary>
    None,
    /// <summary>Oben.</summary>
    Top,
    /// <summary>Mitte.</summary>
    Center,
    /// <summary>Unten.</summary>
    Bottom,
}

/// <summary>
/// Eine Fläche eines Etiketts: Vorder- oder Rückseite des Rumpfs, Kopf oder Fuß. Jede Kombination aus
/// <see cref="Role"/> und <see cref="Side"/> gibt es höchstens einmal. Die Zeichenreihenfolge ist: Ebenen in Listenreihenfolge
/// (die erste unten), darin die Objekte in Listenreihenfolge.
/// </summary>
public sealed class LabelPage
{
    /// <summary>Kennung, eindeutig im Etikett.</summary>
    public string Id { get; set; } = "page-1";

    /// <summary>Anzeigename; leer = aus Rolle und Seite.</summary>
    public string Name { get; set; } = "";

    /// <summary>Rolle.</summary>
    public PageRole Role { get; set; } = PageRole.Body;

    /// <summary>Seite.</summary>
    public PageSide Side { get; set; } = PageSide.Front;

    /// <summary>Höhe in mm (Kopf und Fuß eines Belegs); null = Höhe des Etiketts.</summary>
    public double? HeightMm { get; set; }

    /// <summary>Senkrechte Lage des Inhalts bei variabler Länge.</summary>
    public ContentAlignment VerticalAlignment { get; set; } = ContentAlignment.None;

    /// <summary>Ebenen von unten nach oben; leer = eine Standardebene (sichtbar, ungesperrt, gedruckt).</summary>
    public List<Layer> Layers { get; set; } = [];

    /// <summary>Objekte; die Ebene steht in <see cref="LabelItem.LayerId"/>.</summary>
    public List<LabelItem> Items { get; set; } = [];

    /// <summary>Unbekannte Felder; bleiben beim Speichern erhalten.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; set; }
}

/// <summary>
/// Ebene (E1): ordnet Objekte und hat Bedeutung beim Druck – „nur Entwurf“ wird nie gedruckt, eine Druckbedingung
/// entscheidet je Etikett.
/// </summary>
public sealed class Layer
{
    /// <summary>Kennung, eindeutig auf der Seite.</summary>
    public string Id { get; set; } = "";

    /// <summary>Anzeigename.</summary>
    public string Name { get; set; } = "";

    /// <summary>Farbe im Designer (Markierung) als <c>#RRGGBB</c>; null = keine.</summary>
    public string? Color { get; set; }

    /// <summary>Im Designer sichtbar (Auge); wirkt nicht auf den Druck.</summary>
    public bool VisibleInDesigner { get; set; } = true;

    /// <summary>Gesperrt: Objekte der Ebene sind im Designer nicht wählbar.</summary>
    public bool Locked { get; set; }

    /// <summary>Nur Entwurf: im Designer sichtbar, nie gedruckt, nie exportiert.</summary>
    public bool DesignOnly { get; set; }

    /// <summary>Die Ebene wird nur gedruckt, wenn die Bedingung erfüllt ist; null = immer.</summary>
    public LabelCondition? PrintCondition { get; set; }

    /// <summary>Unbekannte Felder; bleiben beim Speichern erhalten.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; set; }
}
