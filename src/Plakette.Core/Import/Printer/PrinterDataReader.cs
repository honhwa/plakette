// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Text;

namespace Plakette.Core.Import.Printer;

/// <summary>
/// Liest Druckdaten zeilenweise (LF, CR LF oder CR beenden eine Zeile) und – für Grafikbefehle mit Binärdaten – eine
/// feste Zahl Bytes mitten in der Zeile. Zählt die Zeilen für den Bericht.
/// </summary>
internal sealed class PrinterDataReader(byte[] data)
{
    private readonly byte[] _data = data;

    /// <summary>Stelle im Datenstrom.</summary>
    public int Position { get; private set; }

    /// <summary>Nummer der zuletzt begonnenen Zeile (ab 1).</summary>
    public int Line { get; private set; }

    /// <summary>Bytes ab der aktuellen Stelle bis zum Ende.</summary>
    public long Remaining => _data.Length - Position;

    /// <summary>Sind noch Daten da?</summary>
    public bool More => Position < _data.Length;

    /// <summary>Die Bytes ab der aktuellen Stelle bis vor das Zeilenende, ohne sie zu verbrauchen.</summary>
    public ReadOnlySpan<byte> PeekLine()
    {
        int end = Position;
        while (end < _data.Length && _data[end] is not ((byte)'\n' or (byte)'\r')) end++;
        return _data.AsSpan(Position, end - Position);
    }

    /// <summary>Beginnt eine Zeile (für die Nummer im Bericht).</summary>
    public void BeginLine() => Line++;

    /// <summary>Liest den Rest der Zeile (Latin-1, ein Zeichen je Byte) und das Zeilenende.</summary>
    public string ReadLine()
    {
        var span = PeekLine();
        string text = Encoding.Latin1.GetString(span);
        Position += span.Length;
        SkipLineEnd();
        return text;
    }

    /// <summary>Liest bis vor das nächste Vorkommen von <paramref name="stop"/> in der Zeile (Latin-1); null = keins in der Zeile.</summary>
    public string? ReadUntil(byte stop, int count = 1)
    {
        var line = PeekLine();
        int seen = 0;
        for (int i = 0; i < line.Length; i++)
        {
            if (line[i] != stop || ++seen < count) continue;
            string text = Encoding.Latin1.GetString(line[..i]);
            Position += i + 1;
            return text;
        }
        return null;
    }

    /// <summary>Liest genau <paramref name="count"/> Bytes (weniger, wenn die Datei endet).</summary>
    public byte[] ReadBytes(long count)
    {
        int take = (int)Math.Min(Math.Max(0, count), _data.Length - Position);
        var result = _data.AsSpan(Position, take).ToArray();
        Position += take;
        return result;
    }

    /// <summary>Überspringt Zeichen bis zum Zeilenende und das Zeilenende selbst; gibt die übersprungenen Zeichen zurück.</summary>
    public string SkipRestOfLine() => ReadLine();

    private void SkipLineEnd()
    {
        if (Position < _data.Length && _data[Position] == '\r') Position++;
        if (Position < _data.Length && _data[Position] == '\n') Position++;
    }

    /// <summary>
    /// Zerlegt Parameter an Kommas; Kommas in Anführungszeichen zählen nicht. Anführungszeichen bleiben stehen (der Aufrufer
    /// entfernt sie mit seiner eigenen Maskierung).
    /// </summary>
    public static List<string> SplitParameters(string text, char separator = ',', char escape = '\\')
    {
        var result = new List<string>();
        var current = new StringBuilder();
        bool quoted = false;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (quoted && c == escape && escape != '\0' && i + 1 < text.Length)
            {
                current.Append(c).Append(text[++i]);
                continue;
            }
            if (c == '"') quoted = !quoted;
            if (c == separator && !quoted)
            {
                result.Add(current.ToString());
                current.Clear();
                continue;
            }
            current.Append(c);
        }
        result.Add(current.ToString());
        return result;
    }

    /// <summary>Ganze Zahl aus einem Parameter (Leerzeichen erlaubt, Vorzeichen erlaubt); null = keine.</summary>
    public static int? Int(IReadOnlyList<string> p, int index)
    {
        if (index >= p.Count) return null;
        string text = p[index].Trim();
        return int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int value) ? value : null;
    }

    /// <summary>Kommazahl aus einem Parameter (Dezimalpunkt); null = keine.</summary>
    public static double? Number(string text) =>
        double.TryParse(text.Trim(), NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double value)
        && double.IsFinite(value) ? value : null;
}
