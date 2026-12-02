// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Text;
using Plakette.Core.Resources;

namespace Plakette.Core.Barcodes.Symbologies;

/// <summary>Ein Datenbezeichner mit seinen Daten aus einem Element-String.</summary>
/// <param name="Ai">Datenbezeichner, z. B. „01“.</param>
/// <param name="Data">Die Daten ohne Klammern.</param>
public readonly record struct Gs1ElementValue(string Ai, string Data);

/// <summary>
/// GS1-Element-Strings (GS1 General Specifications): zerlegen, prüfen (Länge, Zeichensatz 82/39/64, Prüfziffer, Datum
/// nach dem Katalog), Prüfziffern ergänzen und GS1 Digital Link (URI-Syntax) erzeugen und prüfen. Öffentlich, damit die
/// Datenfunktion „GS1“ (B8) dieselben Regeln verwendet.
/// </summary>
public static class Gs1
{
    /// <summary>GS1-Zeichensatz 39 (Y).</summary>
    internal const string Charset39 = "#-/0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ";

    /// <summary>GS1-Zeichensatz 64 (Z, Base64url).</summary>
    internal const string Charset64 = "-0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ_abcdefghijklmnopqrstuvwxyz=";

    /// <summary>Standard-Basis für GS1 Digital Link.</summary>
    public const string DefaultDigitalLinkBase = "https://id.gs1.org";

    /// <summary>
    /// Zerlegt die Klammerschreibweise „(01)…(10)…“; null, wenn sie nicht stimmt (Fehler meldet <see cref="Validate"/>).
    /// </summary>
    public static IReadOnlyList<Gs1ElementValue>? Parse(string content)
    {
        ArgumentNullException.ThrowIfNull(content);
        var result = new List<Gs1ElementValue>();
        int position = 0;
        while (position < content.Length)
        {
            if (content[position] != '(') return null;
            int close = content.IndexOf(')', position + 1);
            if (close < 0) return null;
            string ai = content[(position + 1)..close];
            int end = content.IndexOf('(', close + 1);
            if (end < 0) end = content.Length;
            result.Add(new Gs1ElementValue(ai, content[(close + 1)..end]));
            position = end;
        }
        return result.Count == 0 ? null : result;
    }

    /// <summary>
    /// Zerlegt unformatierte GS1-Daten „01…10…“ (ohne Klammern, Trenner FNC1 bzw. U+001D nach Datenbezeichnern ohne feste
    /// Länge): Jeder Datenbezeichner ist der kürzeste Anfang mit 2 bis 4 Ziffern, den der Katalog kennt (Datenbezeichner
    /// sind präfixfrei); Daten fester Länge nach dem Katalog, sonst bis zum Trenner. Null, wenn es nicht aufgeht.
    /// </summary>
    public static IReadOnlyList<Gs1ElementValue>? ParseRaw(string raw)
    {
        ArgumentNullException.ThrowIfNull(raw);
        static bool Separator(char c) => c is '\u001D' or Data.SpecialCharacters.Fnc1;
        var result = new List<Gs1ElementValue>();
        int position = 0;
        while (position < raw.Length)
        {
            if (Separator(raw[position]))
            {
                position++;
                continue;
            }
            Gs1Ai? entry = null;
            int aiLength = 0;
            for (int length = 2; length <= 4 && position + length <= raw.Length && entry is null; length++)
            {
                string candidate = raw.Substring(position, length);
                if (!candidate.All(char.IsAsciiDigit)) return null;
                entry = Gs1Catalog.Find(candidate);
                aiLength = length;
            }
            if (entry is null) return null;
            int start = position + aiLength, end;
            if (entry.FixedLength) end = Math.Min(raw.Length, start + entry.MaxLength);
            else
            {
                end = start;
                while (end < raw.Length && !Separator(raw[end])) end++;
            }
            if (end == start) return null;
            string data = raw[start..end];
            if (data.Any(Separator)) return null;
            result.Add(new Gs1ElementValue(entry.Ai, data));
            position = end;
        }
        return result.Count == 0 ? null : result;
    }

    /// <summary>Klammerschreibweise aus Datenbezeichnern und Daten, mit eigenen Klammern (Klarschrift) oder „(“ „)“.</summary>
    public static string Format(IEnumerable<Gs1ElementValue> elements, string leftBracket = "(", string rightBracket = ")")
    {
        ArgumentNullException.ThrowIfNull(elements);
        var sb = new StringBuilder();
        foreach (var e in elements) sb.Append(leftBracket).Append(e.Ai).Append(rightBracket).Append(e.Data);
        return sb.ToString();
    }

    /// <summary>
    /// Unformatierte Ausgabe: Datenbezeichner und Daten ohne Klammern, Gruppentrenner (U+001D, FNC1) nach jedem Element,
    /// dessen Länge nicht vorbestimmt ist (außer am Ende).
    /// </summary>
    public static string FormatRaw(IReadOnlyList<Gs1ElementValue> elements)
    {
        ArgumentNullException.ThrowIfNull(elements);
        var sb = new StringBuilder();
        for (int i = 0; i < elements.Count; i++)
        {
            sb.Append(elements[i].Ai).Append(elements[i].Data);
            if (i < elements.Count - 1 && !Zpl.ZplWriter.Gs1PredefinedLength(elements[i].Ai)) sb.Append('\u001D');
        }
        return sb.ToString();
    }

    /// <summary>
    /// Prüft die Daten eines Datenbezeichners nach dem Katalog (Länge, Zeichensatz, Prüfziffer, Datum); null = in Ordnung
    /// oder nicht im Katalog. Meldung in der Sprache der Oberfläche.
    /// </summary>
    public static string? ValidateElement(string ai, string data)
    {
        ArgumentNullException.ThrowIfNull(ai);
        ArgumentNullException.ThrowIfNull(data);
        if (Gs1Catalog.Find(ai) is not { } entry) return null;
        if (data.Length < entry.MinLength || data.Length > entry.MaxLength)
            return entry.FixedLength
                ? Fmt(DesignerStrings.Barcode_Gs1_FixedLength, ai, entry.MaxLength, data.Length)
                : Fmt(DesignerStrings.Barcode_Gs1_AiLength, ai);
        int position = 0;
        foreach (var part in entry.Parts)
        {
            int take = part.Min == part.Max ? part.Max : Math.Min(part.Max, data.Length - position - RestMin(entry, part));
            if (take < 0 || position + take > data.Length) break;
            string piece = data.Substring(position, take);
            foreach (char c in piece)
            {
                bool ok = part.Set switch
                {
                    Gs1CharacterSet.Numeric => char.IsAsciiDigit(c),
                    Gs1CharacterSet.Set39 => Charset39.Contains(c, StringComparison.Ordinal),
                    Gs1CharacterSet.Set64 => Charset64.Contains(c, StringComparison.Ordinal),
                    _ => BarcodeRules.Gs1Charset82.Contains(c, StringComparison.Ordinal),
                };
                if (!ok)
                    return part.Set == Gs1CharacterSet.Numeric ? Fmt(DesignerStrings.Barcode_Gs1_Digits, ai, data)
                        : Fmt(DesignerStrings.Barcode_Gs1_Character, ai, Symbologies.Code128.Show(c));
            }
            position += take;
        }
        if (entry.Checks.HasFlag(Gs1Check.CheckDigit))
        {
            int length = entry.Parts[0].Max;
            string key = data[..Math.Min(length, data.Length)];
            if (key.Length == length && key.All(char.IsAsciiDigit))
            {
                char expected = (char)('0' + CheckDigits.Gs1(key[..^1]));
                if (key[^1] != expected) return Fmt(DesignerStrings.Barcode_Gs1_CheckDigit, ai, expected, key[^1]);
            }
        }
        return null;
    }

    private static int RestMin(Gs1Ai entry, Gs1Part current)
    {
        int index = Array.IndexOf(entry.Parts, current);
        int sum = 0;
        for (int i = index + 1; i < entry.Parts.Length; i++) sum += entry.Parts[i].Min;
        return sum;
    }

    /// <summary>Prüft einen Element-String in Klammerschreibweise vollständig; null = in Ordnung.</summary>
    public static string? Validate(string content)
    {
        ArgumentNullException.ThrowIfNull(content);
        return BarcodeRules.Gs1(content);
    }

    /// <summary>
    /// Ergänzt fehlende Prüfziffern der Schlüssel (GTIN, SSCC, GLN …), wenn <paramref name="enabled"/>: Daten, die genau
    /// eine Ziffer kürzer sind als der Schlüssel, bekommen die Prüfziffer. Andere Inhalte bleiben unverändert.
    /// </summary>
    public static string CompleteCheckDigits(string content, bool enabled)
    {
        ArgumentNullException.ThrowIfNull(content);
        if (!enabled || Parse(content) is not { } elements) return content;
        var completed = new List<Gs1ElementValue>(elements.Count);
        foreach (var e in elements)
        {
            string data = e.Data;
            if (Gs1Catalog.Find(e.Ai) is { } entry && entry.Checks.HasFlag(Gs1Check.CheckDigit))
            {
                int length = entry.Parts[0].Max;
                // Bei Schlüsseln mit Zusatz (GDTI, GCN, GRAI, ITIP) nur, wenn der Zusatz fehlt – sonst wäre es mehrdeutig
                if (data.Length == length - 1 && data.All(char.IsAsciiDigit))
                    data += (char)('0' + CheckDigits.Gs1(data));
            }
            completed.Add(new Gs1ElementValue(e.Ai, data));
        }
        return Format(completed);
    }

    // ---------------- GS1 Digital Link ----------------

    /// <summary>
    /// GS1 Digital Link URI aus Datenbezeichnern: Basis + „/“ + Primärschlüssel + Schlüsselqualifikatoren in der
    /// vorgeschriebenen Reihenfolge als Pfad, alle übrigen Datenbezeichner als Abfrage „?17=…&amp;3103=…“. Werte werden
    /// prozentkodiert. Ohne Primärschlüssel ein Fehler.
    /// </summary>
    /// <exception cref="FormatException">Kein Primärschlüssel oder zwei (übersetzte Meldung).</exception>
    public static string ToDigitalLink(IReadOnlyList<Gs1ElementValue> elements, string? baseUri = null)
    {
        ArgumentNullException.ThrowIfNull(elements);
        string root = string.IsNullOrWhiteSpace(baseUri) ? DefaultDigitalLinkBase : baseUri.Trim().TrimEnd('/');
        var keys = elements.Where(e => Gs1Catalog.DigitalLinkKeys.ContainsKey(e.Ai)).ToList();
        if (keys.Count != 1) throw new FormatException(BarcodeStrings.Barcode_DigitalLink_PrimaryKey);
        var key = keys[0];
        var sb = new StringBuilder(root);
        sb.Append('/').Append(key.Ai).Append('/').Append(Uri.EscapeDataString(key.Data));
        var qualifiers = Gs1Catalog.DigitalLinkKeys[key.Ai];
        var used = new HashSet<Gs1ElementValue> { key };
        foreach (var q in qualifiers)
        {
            foreach (var e in elements.Where(e => e.Ai == q))
            {
                sb.Append('/').Append(e.Ai).Append('/').Append(Uri.EscapeDataString(e.Data));
                used.Add(e);
            }
        }
        var rest = elements.Where(e => !used.Contains(e)).ToList();
        for (int i = 0; i < rest.Count; i++)
            sb.Append(i == 0 ? '?' : '&').Append(rest[i].Ai).Append('=').Append(Uri.EscapeDataString(rest[i].Data));
        return sb.ToString();
    }

    /// <summary>
    /// Prüft eine GS1 Digital Link URI (http/https, Pfad mit genau einem Primärschlüssel und erlaubten Qualifikatoren,
    /// numerische Abfrageschlüssel als Datenbezeichner) samt allen Werten nach dem Katalog; null = in Ordnung.
    /// </summary>
    public static string? ValidateDigitalLink(string uri)
    {
        ArgumentNullException.ThrowIfNull(uri);
        if (!Uri.TryCreate(uri, UriKind.Absolute, out var parsed) || (parsed.Scheme != Uri.UriSchemeHttps && parsed.Scheme != Uri.UriSchemeHttp))
            return BarcodeStrings.Barcode_DigitalLink_Uri;
        var segments = parsed.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        // Der Primärschlüssel ist das erste Paar aus Datenbezeichner und Wert, vor dem nur ein Pfad-Präfix stehen darf
        int start = -1;
        for (int i = 0; i + 1 < segments.Length; i++)
        {
            if (Gs1Catalog.DigitalLinkKeys.ContainsKey(segments[i]))
            {
                start = i;
                break;
            }
        }
        if (start < 0) return BarcodeStrings.Barcode_DigitalLink_PrimaryKey;
        if ((segments.Length - start) % 2 != 0) return BarcodeStrings.Barcode_DigitalLink_Uri;
        string keyAi = segments[start];
        var allowed = Gs1Catalog.DigitalLinkKeys[keyAi];
        int lastQualifier = -1;
        for (int i = start; i < segments.Length; i += 2)
        {
            string ai = segments[i];
            string value = Uri.UnescapeDataString(segments[i + 1]);
            if (i > start)
            {
                int order = Array.IndexOf(allowed, ai);
                if (order < 0 || order <= lastQualifier) return Fmt(BarcodeStrings.Barcode_DigitalLink_Qualifier, ai, keyAi);
                lastQualifier = order;
            }
            if (ValidateElement(ai, value) is { } error) return error;
            if (BarcodeRules.Gs1("(" + ai + ")" + value) is { } full) return full;
        }
        string query = parsed.Query.TrimStart('?');
        if (query.Length > 0)
        {
            foreach (var pair in query.Split('&', StringSplitOptions.RemoveEmptyEntries))
            {
                int eq = pair.IndexOf('=', StringComparison.Ordinal);
                string name = eq < 0 ? pair : pair[..eq];
                if (name.Length is < 2 or > 4 || !name.All(char.IsAsciiDigit)) continue;
                if (Gs1Catalog.Find(name) is null) return Fmt(DesignerStrings.Barcode_Gs1_UnknownAi, name);
                string value = eq < 0 ? "" : Uri.UnescapeDataString(pair[(eq + 1)..]);
                if (ValidateElement(name, value) is { } error) return error;
                if (BarcodeRules.Gs1("(" + name + ")" + value) is { } full) return full;
            }
        }
        return null;
    }

    private static string Fmt(string pattern, params object[] args) => string.Format(CultureInfo.CurrentCulture, pattern, args);
}
