// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Xml;
using System.Xml.Linq;
using Plakette.Core.Data;
using Plakette.Core.Model;
using Plakette.Core.Resources;

namespace Plakette.Core.Export;

/// <summary>Werte für den Druck aus einer Datei: Eingaben und Startwerte der Zähler in Dateireihenfolge.</summary>
/// <param name="Values">Name → Wert (Eingaben; bei Zählern der Startwert als Text).</param>
public sealed record PrintValueSet(IReadOnlyList<KeyValuePair<string, string>> Values);

/// <summary>Die Werte einer Datei, den Variablen eines Etiketts zugeordnet.</summary>
/// <param name="Prompts">Eingabe-Variable → Wert (Schreibweise wie im Etikett).</param>
/// <param name="Starts">Zähler, die ihren Startwert abfragen → Startwert.</param>
/// <param name="Unused">Namen aus der Datei ohne passende Eingabe bzw. abgefragten Zähler.</param>
/// <param name="Invalid">Zähler, deren Wert keine ganze Zahl ist (Name und Wert).</param>
public sealed record PrintValueMatch(
    IReadOnlyDictionary<string, string> Prompts,
    IReadOnlyDictionary<string, long> Starts,
    IReadOnlyList<string> Unused,
    IReadOnlyList<KeyValuePair<string, string>> Invalid);

/// <summary>Eine Wertedatei ist ungültig; die Meldung ist übersetzt.</summary>
public sealed class PrintValueException : Exception
{
    /// <summary>Mit Meldung.</summary>
    public PrintValueException(string message) : base(message) { }

    /// <summary>Mit Meldung und Ursache.</summary>
    public PrintValueException(string message, Exception inner) : base(message, inner) { }
}

/// <summary>
/// Druckwerte laden und speichern (Kapitel 14 DR-107/108, DA-244 … 246, DF-046 … 049, DF-649): Gelesen werden
/// <c>.values</c>/<c>.defaults</c> als XML (Elemente <c>variable</c> mit Attribut <c>name</c>, Wert als Text oder Attribut
/// <c>value</c>) oder als Zeilen <c>name=wert</c>, dazu das eigene JSON (<c>.plakette-values</c>); geschrieben wird immer
/// das eigene JSON. Namen ohne Groß-/Kleinschreibung; der letzte Wert eines Namens gilt.
/// </summary>
public static class PrintValues
{
    /// <summary>Kennung des eigenen Formats.</summary>
    public const string Marker = "plaketteValues";

    /// <summary>Endung des eigenen Formats.</summary>
    public const string Extension = ".plakette-values";

    /// <summary>Endungen, die gelesen werden.</summary>
    public static IReadOnlyList<string> ReadExtensions { get; } = [Extension, ".values", ".defaults", ".json", ".xml", ".txt"];

    /// <summary>Größte Datei (4 MiB).</summary>
    public const long MaxBytes = 4L * 1024 * 1024;

    /// <summary>Liest eine Wertedatei.</summary>
    /// <exception cref="PrintValueException">Datei fehlt, zu groß oder kein bekanntes Format (übersetzte Meldung).</exception>
    public static PrintValueSet Load(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        byte[] bytes;
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists) throw new PrintValueException(string.Format(CultureInfo.CurrentCulture, ExportStrings.Export_Values_Missing, path));
            if (info.Length > MaxBytes) throw new PrintValueException(string.Format(CultureInfo.CurrentCulture, ExportStrings.Export_Values_TooLarge, path, MaxBytes / (1024 * 1024)));
            bytes = File.ReadAllBytes(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new PrintValueException(string.Format(CultureInfo.CurrentCulture, ExportStrings.Export_Values_Unreadable, path, ex.Message), ex);
        }
        return Parse(bytes, path);
    }

    /// <summary>Liest Wertedaten; <paramref name="name"/> nennt die Quelle in Meldungen.</summary>
    /// <exception cref="PrintValueException">Kein bekanntes Format oder ungültige Struktur.</exception>
    public static PrintValueSet Parse(byte[] bytes, string name)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        string text = Decode(bytes);
        string trimmed = text.TrimStart();
        try
        {
            if (trimmed.StartsWith('<')) return FromXml(text, name);
            if (trimmed.StartsWith('{')) return FromJson(text, name);
            return FromLines(text, name);
        }
        catch (XmlException ex)
        {
            throw Invalid(name, ex.Message, ex);
        }
        catch (JsonException ex)
        {
            throw Invalid(name, ex.Message, ex);
        }
    }

    /// <summary>Das eigene Format: Eingaben und Startwerte als JSON (UTF-8, Zeilenende <c>\n</c>).</summary>
    public static string ToJson(IEnumerable<KeyValuePair<string, string>> values, IEnumerable<KeyValuePair<string, long>> starts, string? label = null)
    {
        var valueNode = new JsonObject();
        foreach (var (key, value) in values) valueNode[key] = value;
        var startNode = new JsonObject();
        foreach (var (key, value) in starts) startNode[key] = value;
        var root = new JsonObject { [Marker] = 1 };
        if (!string.IsNullOrEmpty(label)) root["label"] = label;
        root["values"] = valueNode;
        if (startNode.Count > 0) root["counterStarts"] = startNode;
        return root.ToJsonString(new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }).ReplaceLineEndings("\n") + "\n";
    }

    /// <summary>
    /// B10: Werte als Zeilen <c>name=wert</c> für <c>.values</c>/<c>.defaults</c> (Reihenfolge wie übergeben; Zeilenumbrüche
    /// im Wert als Leerzeichen, Zeilenende <c>\n</c>).
    /// </summary>
    public static string ToLines(IEnumerable<KeyValuePair<string, string>> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        var sb = new StringBuilder();
        foreach (var (key, value) in values)
            sb.Append(key).Append('=').Append((value ?? "").Replace("\r", " ", StringComparison.Ordinal).Replace("\n", " ", StringComparison.Ordinal)).Append('\n');
        return sb.ToString();
    }

    /// <summary>
    /// Ordnet die Werte den Variablen des Etiketts zu: Eingaben bekommen den Wert, Zähler mit „Startwert abfragen“ den
    /// Startwert; alles andere steht in <see cref="PrintValueMatch.Unused"/>.
    /// </summary>
    public static PrintValueMatch Match(LabelDocument document, PrintValueSet set)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(set);
        var prompts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var starts = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        var unused = new List<string>();
        var invalid = new List<KeyValuePair<string, string>>();
        foreach (var (name, value) in set.Values)
        {
            var variable = document.Variables.FirstOrDefault(v => v is not null && string.Equals(v.Name, name, StringComparison.OrdinalIgnoreCase));
            switch (variable)
            {
                case PromptVariable prompt:
                    prompts[prompt.Name] = value;
                    break;
                case CounterVariable { PromptForStart: true } counter:
                    if (long.TryParse(value.Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long start)) starts[counter.Name] = start;
                    else invalid.Add(new(counter.Name, value));
                    break;
                default:
                    if (!unused.Contains(name, StringComparer.OrdinalIgnoreCase)) unused.Add(name);
                    break;
            }
        }
        return new PrintValueMatch(prompts, starts, unused, invalid);
    }

    private static PrintValueSet FromXml(string text, string name)
    {
        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            MaxCharactersInDocument = MaxBytes,
            IgnoreComments = true,
        };
        XDocument document;
        using (var reader = XmlReader.Create(new StringReader(text), settings)) document = XDocument.Load(reader);
        var values = new List<KeyValuePair<string, string>>();
        foreach (var element in document.Descendants().Where(e => string.Equals(e.Name.LocalName, "variable", StringComparison.OrdinalIgnoreCase)))
        {
            // Name und Wert als Attribut oder als Kindelement; sonst ist der Text des Elements der Wert
            string? key = Part(element, "name");
            if (string.IsNullOrWhiteSpace(key)) throw Invalid(name, ExportStrings.Export_Values_XmlNoName, null);
            string value = Part(element, "value") ?? (element.HasElements ? "" : element.Value);
            values.Add(new(key.Trim(), value));
        }
        if (values.Count == 0) throw Invalid(name, ExportStrings.Export_Values_Empty, null);
        return new PrintValueSet(values);
    }

    private static string? Part(XElement element, string wanted) =>
        element.Attributes().FirstOrDefault(a => string.Equals(a.Name.LocalName, wanted, StringComparison.OrdinalIgnoreCase))?.Value
        ?? element.Elements().FirstOrDefault(e => string.Equals(e.Name.LocalName, wanted, StringComparison.OrdinalIgnoreCase))?.Value;

    private static PrintValueSet FromJson(string text, string name)
    {
        var node = JsonNode.Parse(text, documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true, MaxDepth = 16 });
        if (node is not JsonObject root) throw Invalid(name, ExportStrings.Export_Values_JsonShape, null);
        var values = new List<KeyValuePair<string, string>>();
        // Eigenes Format; sonst ein einfaches Objekt Name → Wert
        var source = root.ContainsKey(Marker) ? root["values"] as JsonObject ?? new JsonObject() : root;
        foreach (var (key, value) in source)
        {
            if (value is null) values.Add(new(key, ""));
            else if (value is JsonValue v && v.TryGetValue<string>(out var s)) values.Add(new(key, s));
            else if (value is JsonValue n && n.GetValueKind() is JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False) values.Add(new(key, n.ToJsonString()));
            else throw Invalid(name, string.Format(CultureInfo.CurrentCulture, ExportStrings.Export_Values_JsonValue, key), null);
        }
        if (root.ContainsKey(Marker) && root["counterStarts"] is JsonObject starts)
        {
            foreach (var (key, value) in starts)
            {
                if (value is JsonValue n && n.TryGetValue<long>(out long start)) values.Add(new(key, start.ToString(CultureInfo.InvariantCulture)));
                else throw Invalid(name, string.Format(CultureInfo.CurrentCulture, ExportStrings.Export_Values_JsonValue, key), null);
            }
        }
        return new PrintValueSet(values);
    }

    private static PrintValueSet FromLines(string text, string name)
    {
        var values = new List<KeyValuePair<string, string>>();
        int number = 0;
        foreach (var raw in text.Split('\n'))
        {
            number++;
            string line = raw.TrimEnd('\r');
            if (line.Trim().Length == 0 || line.TrimStart().StartsWith('#') || line.TrimStart().StartsWith(';')) continue;
            int eq = line.IndexOf('=', StringComparison.Ordinal);
            if (eq <= 0 || line[..eq].Trim().Length == 0)
                throw Invalid(name, string.Format(CultureInfo.CurrentCulture, ExportStrings.Export_Values_LineInvalid, number), null);
            values.Add(new(line[..eq].Trim(), line[(eq + 1)..]));
        }
        if (values.Count == 0) throw Invalid(name, ExportStrings.Export_Values_Empty, null);
        return new PrintValueSet(values);
    }

    /// <summary>UTF-8 (mit oder ohne BOM), UTF-16 mit BOM; ungültiges UTF-8 als Windows-1252 (ältere Dateien).</summary>
    private static string Decode(byte[] bytes)
    {
        if (bytes.Length >= 2 && (bytes[0] == 0xFF && bytes[1] == 0xFE || bytes[0] == 0xFE && bytes[1] == 0xFF))
        {
            using var reader = new StreamReader(new MemoryStream(bytes), Encoding.Unicode, detectEncodingFromByteOrderMarks: true);
            return reader.ReadToEnd();
        }
        int offset = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF ? 3 : 0;
        try
        {
            return new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(bytes, offset, bytes.Length - offset);
        }
        catch (DecoderFallbackException)
        {
            var ansi = CodePagesEncodingProvider.Instance.GetEncoding(1252) ?? Encoding.Latin1;
            return ansi.GetString(bytes, offset, bytes.Length - offset);
        }
    }

    private static PrintValueException Invalid(string name, string detail, Exception? inner)
    {
        string message = string.Format(CultureInfo.CurrentCulture, ExportStrings.Export_Values_Invalid, name, detail);
        return inner is null ? new PrintValueException(message) : new PrintValueException(message, inner);
    }
}
