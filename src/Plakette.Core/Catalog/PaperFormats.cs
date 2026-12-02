// SPDX-License-Identifier: MIT
namespace Plakette.Core.Catalog;

/// <summary>Ein Papierformat im Hochformat (Breite ≤ Höhe) in mm.</summary>
/// <param name="Name">Name des Formats, z. B. „A4“, „Letter“ (Normbezeichnung, nicht übersetzt).</param>
/// <param name="WidthMm">Breite in mm.</param>
/// <param name="HeightMm">Höhe in mm.</param>
public sealed record PaperFormat(string Name, double WidthMm, double HeightMm);

/// <summary>
/// Die festen Papierformate für Bögen (Kapitel 14 OB-059): ISO 216 (A, B), ISO 269 (C, DL), JIS B, nordamerikanische
/// Formate und Briefumschläge sowie Endlospapier. Werte aus den Normen; dazu ein benutzerdefiniertes Format (OB-060).
/// </summary>
public static class PaperFormats
{
    private const double In = 25.4;

    /// <summary>Alle festen Formate in der Reihenfolge der Auswahlliste.</summary>
    public static IReadOnlyList<PaperFormat> All { get; } =
    [
        new("A3", 297, 420),
        new("A4", 210, 297),
        new("A5", 148, 210),
        new("A6", 105, 148),
        new("A7", 74, 105),
        new("A8", 52, 74),
        new("A2", 420, 594),
        new("A1", 594, 841),
        new("B4 (ISO)", 250, 353),
        new("B5 (ISO)", 176, 250),
        new("B6 (ISO)", 125, 176),
        new("B4 (JIS)", 257, 364),
        new("B5 (JIS)", 182, 257),
        new("B6 (JIS)", 128, 182),
        new("C4", 229, 324),
        new("C5", 162, 229),
        new("C6", 114, 162),
        new("C6/5", 114, 229),
        new("DL", 110, 220),
        new("Letter", 8.5 * In, 11 * In),
        new("Legal", 8.5 * In, 14 * In),
        new("Executive", 7.25 * In, 10.5 * In),
        new("Statement", 5.5 * In, 8.5 * In),
        new("Folio", 8.5 * In, 13 * In),
        new("Tabloid", 11 * In, 17 * In),
        new("Ledger", 17 * In, 11 * In),
        new("Quarto", 215, 275),
        new("10 × 14 in", 10 * In, 14 * In),
        new("11 × 17 in", 11 * In, 17 * In),
        new("Envelope #9", 3.875 * In, 8.875 * In),
        new("Envelope #10", 4.125 * In, 9.5 * In),
        new("Envelope #11", 4.5 * In, 10.375 * In),
        new("Envelope #12", 4.75 * In, 11 * In),
        new("Envelope #14", 5 * In, 11.5 * In),
        new("Envelope Monarch", 3.875 * In, 7.5 * In),
        new("Envelope 6 3/4", 3.625 * In, 6.5 * In),
        new("Postcard (JIS)", 100, 148),
        new("Double Postcard (JIS)", 148, 200),
        new("US Std Fanfold", 14.875 * In, 11 * In),
        new("German Std Fanfold", 8.5 * In, 12 * In),
        new("German Legal Fanfold", 8.5 * In, 13 * In),
    ];

    /// <summary>Das Format mit dem Namen (ohne Groß-/Kleinschreibung); null = keins bzw. benutzerdefiniert.</summary>
    public static PaperFormat? Find(string? name) =>
        string.IsNullOrWhiteSpace(name) ? null : All.FirstOrDefault(f => string.Equals(f.Name, name.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>Das Format mit diesen Maßen (in beiden Ausrichtungen, ±0,5 mm); null = benutzerdefiniert.</summary>
    public static PaperFormat? Match(double widthMm, double heightMm)
    {
        double small = Math.Min(widthMm, heightMm), large = Math.Max(widthMm, heightMm);
        return All.FirstOrDefault(f => Math.Abs(Math.Min(f.WidthMm, f.HeightMm) - small) <= 0.5 && Math.Abs(Math.Max(f.WidthMm, f.HeightMm) - large) <= 0.5);
    }
}
