// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Text;

namespace Plakette.Core.Import.Zpl;

/// <summary>
/// Ein ZPL-Befehl aus der Datei: Präfix (<c>^</c> oder <c>~</c> bzw. die mit <c>^CC</c>/<c>^CT</c> gesetzten Zeichen),
/// Name in Großbuchstaben (zwei Zeichen, <c>^A</c> hat einen), Parameter als Bytes (ein Zeichen je Byte, ohne CR/LF) und die
/// Stelle in der Datei.
/// </summary>
/// <param name="Format">Formatbefehl (<c>^</c>), sonst Steuerbefehl (<c>~</c>).</param>
/// <param name="Name">Name, z. B. <c>FO</c>, <c>A</c>, <c>BC</c>.</param>
/// <param name="Parameters">Parameter bis zum nächsten Befehl, ein Zeichen je Byte (Latin-1-Sicht).</param>
/// <param name="Line">Zeile in der Datei (ab 1).</param>
/// <param name="Delimiter">Trennzeichen der Parameter beim Lesen (<c>^CD</c>).</param>
internal sealed record ZplCommand(bool Format, string Name, string Parameters, int Line, char Delimiter)
{
    /// <summary>Der Befehl, wie ihn der Bericht nennt (z. B. <c>^FO</c>, <c>~DG</c>).</summary>
    public string Display => (Format ? "^" : "~") + Name;

    /// <summary>Die Parameter, am Trennzeichen geteilt (leere Teile bleiben, wie ZPL sie als „Standard“ liest).</summary>
    public string[] Split(int maxParts = int.MaxValue) => Parameters.Split(Delimiter, maxParts);
}

/// <summary>
/// Zerlegt ZPL in Befehle, ohne irgendetwas auszuführen. Kennt die Umstellung der Präfixe und des Trennzeichens
/// (<c>^CC</c>/<c>~CC</c>, <c>^CT</c>/<c>~CT</c>, <c>^CD</c>/<c>~CD</c>), Felddaten (in <c>^FD</c>/<c>^FV</c> ist
/// <c>~</c> ein Zeichen) und Binärdaten fester Länge (<c>^GFB</c>/<c>^GFC</c>, <c>~DY</c> mit Format <c>B</c>).
/// Zeilenumbrüche zählen nicht (der Drucker überliest sie).
/// </summary>
internal sealed class ZplLexer
{
    private readonly string _text;
    private readonly List<int> _lineStarts = [0];
    private char _caret = '^', _tilde = '~', _delimiter = ',';

    /// <summary>Mit den Bytes der Datei.</summary>
    public ZplLexer(byte[] data)
    {
        _text = Encoding.Latin1.GetString(data);
        for (int i = 0; i < _text.Length; i++)
        {
            if (_text[i] == '\n') _lineStarts.Add(i + 1);
        }
    }

    /// <summary>Text ohne Befehl außerhalb der Befehle (z. B. Text eines anderen Formats); ignoriert, zählt für den Bericht.</summary>
    public int StrayCharacters { get; private set; }

    /// <summary>Zeile (ab 1) einer Stelle.</summary>
    public int LineOf(int offset)
    {
        int index = _lineStarts.BinarySearch(offset);
        return index >= 0 ? index + 1 : ~index;
    }

    /// <summary>Die Befehle in der Reihenfolge der Datei.</summary>
    public IEnumerable<ZplCommand> Read(CancellationToken cancellationToken)
    {
        string text = _text;
        int n = text.Length;
        int i = 0;
        int counter = 0;
        while (i < n)
        {
            if ((++counter & 0xFFF) == 0) cancellationToken.ThrowIfCancellationRequested();
            char c = text[i];
            if (c != _caret && c != _tilde)
            {
                if (!char.IsWhiteSpace(c)) StrayCharacters++;
                i++;
                continue;
            }
            bool format = c == _caret;
            int start = i++;
            // Befehlsname: ^A (Schrift) hat einen Buchstaben, alle anderen zwei
            string name;
            if (i >= n) break;
            if (format && (text[i] is 'A' or 'a'))
            {
                name = "A";
                i++;
            }
            else
            {
                var sb = new StringBuilder(2);
                while (sb.Length < 2 && i < n)
                {
                    char ch = text[i];
                    if (ch is '\r' or '\n')
                    {
                        i++;
                        continue;
                    }
                    if (ch == _caret || ch == _tilde) break;
                    sb.Append(char.ToUpperInvariant(ch));
                    i++;
                }
                name = sb.ToString();
            }

            if (name.Length == 0)
            {
                // Präfix ohne Befehl (z. B. „~~“ im Kopf mancher Druckdateien)
                StrayCharacters++;
                continue;
            }
            int end;
            bool raw = false;
            if (name is "CC" or "CT" or "CD")
            {
                // Das neue Zeichen ist genau das nächste Zeichen – auch wenn es ein Präfix ist (~CC^)
                end = Math.Min(n, i + 1);
                raw = true;
            }
            else if (format && name is "FD" or "FV" or "FX")
            {
                // In Felddaten ist „~“ ein Zeichen (z. B. Escape von ^BX); nur „^“ beendet sie
                end = Find(text, i, _caret, null);
            }
            else if (BinaryLength(format, name, text, i) is { } binary)
            {
                end = Math.Min(n, binary);
                raw = true;
            }
            else
            {
                end = Find(text, i, _caret, _tilde);
            }
            string parameters = raw ? text[i..end] : Clean(text, i, end);
            var command = new ZplCommand(format, name, parameters, LineOf(start), _delimiter);
            i = end;

            // Präfixe und Trennzeichen umstellen (wirkt ab dem nächsten Befehl)
            if (parameters.Length > 0 && !char.IsWhiteSpace(parameters[0]))
            {
                switch (name)
                {
                    case "CC":
                        _caret = parameters[0];
                        break;
                    case "CT":
                        _tilde = parameters[0];
                        break;
                    case "CD":
                        _delimiter = parameters[0];
                        break;
                }
            }
            yield return command;
        }
    }

    /// <summary>Nächste Stelle mit einem der Präfixe ab <paramref name="from"/>; sonst das Ende.</summary>
    private static int Find(string text, int from, char a, char? b)
    {
        int index = b is { } other ? text.IndexOfAny([a, other], from) : text.IndexOf(a, from);
        return index < 0 ? text.Length : index;
    }

    /// <summary>
    /// Ende der Parameter bei Binärdaten fester Länge: <c>^GFB</c>/<c>^GFC</c> (zweiter Parameter = Bytes nach dem vierten
    /// Komma) und <c>~DY</c> mit Format <c>B</c> (vierter Parameter = Bytes nach dem fünften Komma); null = ohne.
    /// </summary>
    private int? BinaryLength(bool format, string name, string text, int from)
    {
        int fields, lengthIndex;
        if (format && name == "GF")
        {
            fields = 4;
            lengthIndex = 1;
        }
        else if (!format && name == "DY")
        {
            fields = 5;
            lengthIndex = 3;
        }
        else return null;

        // Die ersten Parameter bis zum Komma vor den Daten
        var parts = new List<string>();
        int position = from;
        while (parts.Count < fields)
        {
            int comma = text.IndexOf(_delimiter, position);
            int stop = Find(text, position, _caret, _tilde);
            if (comma < 0 || comma > stop || comma - position > 64) return null;
            parts.Add(text[position..comma].Trim());
            position = comma + 1;
        }
        string kind = parts[0].ToUpperInvariant();
        bool binary = name == "GF" ? kind is "B" or "C" : parts[1].Trim().Equals("B", StringComparison.OrdinalIgnoreCase);
        if (!binary) return null;
        if (!long.TryParse(parts[lengthIndex], NumberStyles.None, CultureInfo.InvariantCulture, out long length) || length < 0) return null;
        long endPosition = position + length;
        return endPosition > text.Length ? text.Length : (int)endPosition;
    }

    /// <summary>Parameter ohne CR/LF (Binärdaten fester Länge liest <see cref="Read"/> unverändert).</summary>
    private static string Clean(string text, int from, int to)
    {
        if (to <= from) return "";
        var span = text.AsSpan(from, to - from);
        if (!span.ContainsAny('\r', '\n')) return span.ToString();
        var sb = new StringBuilder(span.Length);
        foreach (char c in span)
        {
            if (c is not ('\r' or '\n')) sb.Append(c);
        }
        return sb.ToString();
    }
}
