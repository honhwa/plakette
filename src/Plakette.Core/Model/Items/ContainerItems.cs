// SPDX-License-Identifier: MIT
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Plakette.Core.Model;

/// <summary>
/// Gruppe: Objekte, die zusammen verschoben, gedreht und ein- oder ausgeblendet werden; verschachtelbar. Die Kinder liegen in
/// den Koordinaten der Gruppe: ihr Ursprung ist der Punkt, an dem der Rahmen <see cref="WidthMm"/> × <see cref="HeightMm"/>
/// mit seinem <see cref="LabelItem.Anchor"/> bei <see cref="LabelItem.X"/>, <see cref="LabelItem.Y"/> liegt (mit dem Standard
/// oben links also X, Y selbst). Das umschließende Rechteck der Gruppe ist das ihrer sichtbaren Kinder. Unsichtbar, nicht
/// druckbar, gesperrt, Bedingung und Ebene der Gruppe gelten für alle Kinder.
/// </summary>
public sealed class GroupItem : LabelItem
{
    /// <summary>Breite des Rahmens in mm (beim Gruppieren das umschließende Rechteck der Kinder).</summary>
    public double WidthMm { get; set; }

    /// <summary>Höhe des Rahmens in mm.</summary>
    public double HeightMm { get; set; }

    /// <summary>Kinder in Zeichenreihenfolge (das erste liegt unten).</summary>
    public List<LabelItem> Items { get; set; } = [];
}

/// <summary>Tabelle aus Zeilen und Spalten; jede Zelle kann ein Objekt (Text, Barcode …) enthalten.</summary>
public sealed class TableItem : LabelItem
{
    /// <summary>Spalten von links nach rechts.</summary>
    public List<TableColumn> Columns { get; set; } = [];

    /// <summary>Zeilen von oben nach unten.</summary>
    public List<TableRow> Rows { get; set; } = [];

    /// <summary>Strichstärke der Linien in mm (0 = keine Linien).</summary>
    public double BorderThicknessMm { get; set; } = 0.3;

    /// <summary>Strichart der Linien.</summary>
    public LineStyle BorderStyle { get; set; } = LineStyle.Solid;

    /// <summary>Linien auch zwischen den Zellen (sonst nur außen).</summary>
    public bool InnerBorders { get; set; } = true;

    /// <summary>Innenabstand jeder Zelle in mm.</summary>
    public double CellPaddingMm { get; set; } = 0.5;
}

/// <summary>Eine Spalte einer <see cref="TableItem"/>.</summary>
public sealed class TableColumn
{
    /// <summary>Breite in mm.</summary>
    public double WidthMm { get; set; } = 20;

    /// <summary>Unbekannte Felder; bleiben beim Speichern erhalten.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; set; }
}

/// <summary>Eine Zeile einer <see cref="TableItem"/>.</summary>
public sealed class TableRow
{
    /// <summary>Höhe in mm.</summary>
    public double HeightMm { get; set; } = 8;

    /// <summary>Zellen von links nach rechts (eine je Spalte, verbundene Zellen zählen einmal).</summary>
    public List<TableCell> Cells { get; set; } = [];

    /// <summary>Unbekannte Felder; bleiben beim Speichern erhalten.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; set; }
}

/// <summary>Eine Zelle; ihr Objekt liegt in den Koordinaten der Zelle (oben links innerhalb des Innenabstands).</summary>
public sealed class TableCell
{
    /// <summary>Anzahl Spalten, über die die Zelle reicht (≥ 1).</summary>
    public int ColumnSpan { get; set; } = 1;

    /// <summary>Anzahl Zeilen, über die die Zelle reicht (≥ 1).</summary>
    public int RowSpan { get; set; } = 1;

    /// <summary>Inhalt der Zelle; null = leer.</summary>
    public LabelItem? Item { get; set; }

    /// <summary>Unbekannte Felder; bleiben beim Speichern erhalten.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; set; }
}
