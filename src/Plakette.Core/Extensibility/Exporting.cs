// SPDX-License-Identifier: MIT
using Plakette.Core.Data;
using Plakette.Core.Model;

namespace Plakette.Core.Extensibility;

/// <summary>Schreibt ein Etikett in ein anderes Format (PDF, PNG, SVG, andere Druckersprachen …).</summary>
public interface ILabelExporter
{
    /// <summary>Feste Kennung (z. B. „pdf“).</summary>
    string Id { get; }

    /// <summary>Name für die Oberfläche in der aktuellen Sprache.</summary>
    string DisplayName { get; }

    /// <summary>Endungen mit Punkt in Kleinbuchstaben.</summary>
    IReadOnlyList<string> Extensions { get; }

    /// <summary>Schreibt <paramref name="document"/> nach <paramref name="output"/>; Fehler als <see cref="LabelExportException"/>.</summary>
    ExportResult Export(LabelDocument document, Stream output, ExportOptions options, CancellationToken cancellationToken);
}

/// <summary>Optionen eines Exports.</summary>
public sealed class ExportOptions
{
    /// <summary>Welches Etikett der Datei (0 = das erste).</summary>
    public int LabelIndex { get; init; }

    /// <summary>Werte der Datenquellen; null = Beispielwerte bzw. Standardwerte.</summary>
    public ResolvedLabel? Data { get; init; }

    /// <summary>Auflösung für Rasterformate; null = die des Etiketts.</summary>
    public int? Dpi { get; init; }

    /// <summary>Weitere Einstellungen je Exporter.</summary>
    public IReadOnlyDictionary<string, string> Settings { get; init; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// B13: mehrere Etiketten auf einmal (Datensätze, Zähler, Kopien, mehrere Etiketten der Datei) – je Eintrag Etikett und
    /// Werte; null = ein Etikett aus <see cref="LabelIndex"/> und <see cref="Data"/>. Exporter mit Seiten (PDF) schreiben je
    /// Eintrag eine Seite bzw. ein Feld des Bogens; Exporter für ein Bild lehnen mehr als einen Eintrag ab
    /// (<see cref="Export.LabelExport.WriteFiles"/> schreibt dann je Eintrag eine Datei).
    /// </summary>
    public IReadOnlyList<ExportLabel>? Labels { get; init; }
}

/// <summary>B13: ein Etikett eines Exports.</summary>
/// <param name="LabelIndex">Welches Etikett der Datei (0 = das erste).</param>
/// <param name="Data">Die Werte der Datenquellen.</param>
public sealed record ExportLabel(int LabelIndex, ResolvedLabel Data);

/// <summary>Ergebnis eines Exports.</summary>
/// <param name="BytesWritten">Geschriebene Bytes.</param>
/// <param name="Warnings">Hinweise in der Sprache der Oberfläche (z. B. „Schrift ersetzt“).</param>
public sealed record ExportResult(long BytesWritten, IReadOnlyList<string> Warnings);

/// <summary>Ein Export ist gescheitert; die Meldung ist übersetzt.</summary>
public sealed class LabelExportException : Exception
{
    /// <summary>Mit Meldung.</summary>
    public LabelExportException(string message) : base(message) { }

    /// <summary>Mit Meldung und Ursache.</summary>
    public LabelExportException(string message, Exception inner) : base(message, inner) { }
}
