// SPDX-License-Identifier: MIT
using Plakette.Core.Data;
using Plakette.Core.Model;

namespace Plakette.Core.Zpl;

/// <summary>Die Zeilen des ZPL, die ein Objekt erzeugt hat (0-basiert, beide einschließlich).</summary>
/// <param name="ItemId">Kennung des Objekts.</param>
/// <param name="FirstLine">Erste Zeile.</param>
/// <param name="LastLine">Letzte Zeile.</param>
public sealed record ZplFieldLines(string ItemId, int FirstLine, int LastLine);

/// <summary>
/// ZPL eines Etiketts mit der Zuordnung Zeile ↔ Objekt für die Live-ZPL-Ansicht (E14): Objekt wählen markiert seine
/// Zeilen, eine Zeile wählen wählt ihr Objekt. Der Text ist genau das, was der Druck sendet (gleiche Bytes).
/// </summary>
public sealed class ZplPreview
{
    internal ZplPreview(string text, IReadOnlyList<ZplFieldLines> fields)
    {
        Text = text;
        Fields = fields;
        Lines = text.Split('\n');
        if (Lines.Length > 0 && Lines[^1].Length == 0) Lines = Lines[..^1];
    }

    /// <summary>Das ZPL (UTF-8-Text, Zeilenende <c>\n</c>).</summary>
    public string Text { get; }

    /// <summary>Die Zeilen ohne Zeilenende.</summary>
    public string[] Lines { get; }

    /// <summary>Die Felder in Zeichenreihenfolge.</summary>
    public IReadOnlyList<ZplFieldLines> Fields { get; }

    /// <summary>Die Zeilen der Objekte mit diesen Kennungen (eine Gruppe: die Kennungen ihrer Kinder übergeben).</summary>
    public IReadOnlyList<int> LinesOf(IEnumerable<string> itemIds)
    {
        ArgumentNullException.ThrowIfNull(itemIds);
        var ids = new HashSet<string>(itemIds, StringComparer.Ordinal);
        var result = new SortedSet<int>();
        foreach (var field in Fields.Where(f => ids.Contains(f.ItemId)))
            for (int line = field.FirstLine; line <= field.LastLine; line++) result.Add(line);
        return result.ToList();
    }

    /// <summary>Das Objekt, das Zeile <paramref name="line"/> erzeugt hat; null = Kopf, Ende oder keine Zeile.</summary>
    public string? ItemAt(int line) => Fields.FirstOrDefault(f => line >= f.FirstLine && line <= f.LastLine)?.ItemId;

    /// <summary>Eine Zeile zur Anzeige: sehr lange Zeilen (Grafikdaten) gekürzt mit „…“.</summary>
    public static string Shorten(string line, int maxChars)
    {
        ArgumentNullException.ThrowIfNull(line);
        return maxChars > 1 && line.Length > maxChars ? line[..(maxChars - 1)] + "…" : line;
    }
}

public static partial class ZplWriter
{
    /// <summary>
    /// ZPL für <b>ein</b> Etikett wie <see cref="Write(LabelDocument, ResolvedLabel, int)"/> mit einer Kopie, dazu die Zeilen
    /// je Objekt (Live-ZPL-Ansicht, E14).
    /// </summary>
    /// <exception cref="ZplException">Einrichtung ungültig oder ein Objekt hat einen Fehler (übersetzte Meldung).</exception>
    public static ZplPreview WritePreview(LabelDocument document, ResolvedLabel data)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(data);
        var output = new ZplOutput(MaxJobBytes);
        var writer = new BlockWriter(document, Printing.Jobs.JobSettings.Default) { Spans = [] };
        writer.WriteSingle(data, 1, output);
        var bytes = output.ToArray();
        // Zeilennummer je Byte-Stelle: Zahl der Zeilenenden davor
        var lineStarts = new List<long> { 0 };
        for (int i = 0; i < bytes.Length; i++)
            if (bytes[i] == (byte)'\n') lineStarts.Add(i + 1);
        int LineOf(long offset)
        {
            int index = lineStarts.BinarySearch(offset);
            return index >= 0 ? index : ~index - 1;
        }
        var fields = new List<ZplFieldLines>();
        foreach (var (id, start, length) in writer.Spans!)
        {
            if (length <= 0) continue;
            fields.Add(new ZplFieldLines(id, LineOf(start), LineOf(start + length - 1)));
        }
        return new ZplPreview(Utf8NoBom.GetString(bytes), fields);
    }

    private sealed partial class BlockWriter
    {
        /// <summary>Lage der Felder im Auftrag (Kennung, Byte-Anfang, Länge); null = nicht merken (Druck).</summary>
        public List<(string Id, long Start, int Length)>? Spans { get; init; }

        /// <summary>Zusammenführung B10/B11: Objekt je erzeugtem Feld (nur mit <see cref="Spans"/>), über die Planung von B10 hinweg.</summary>
        private readonly Dictionary<byte[], string> _fieldOwners = new(ReferenceEqualityComparer.Instance);

        /// <summary>Merkt das Objekt eines Felds für die Live-ZPL-Ansicht und gibt das Feld zurück.</summary>
        private byte[] Owned(byte[] field, LabelItem item)
        {
            if (Spans is not null) _fieldOwners[field] = item.Id ?? "";
            return field;
        }
    }
}
