// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;
using Plakette.Core.Data;
using Plakette.Core.Data.Databases;
using Plakette.Core.Resources;

namespace Plakette.Core.Production;

/// <summary>Auftragsdatei bzw. Auftrag ungültig (übersetzte Meldung mit Stelle).</summary>
public sealed class CommandFileException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// Ein Druckauftrag aus einer Auftragsdatei, der Druck-API oder der Befehlszeile: Vorlage, Drucker, Menge, Kopien und die
/// Werte der Variablen. Fehlt eine Angabe, gilt die Vorgabe des Auslösers.
/// </summary>
public sealed record ProductionJob
{
    /// <summary>Vorlage (Name relativ zum Vorlagenordner, mit oder ohne Endung); null = Vorgabe.</summary>
    public string? Template { get; init; }

    /// <summary>Drucker (Kennung oder Name eines eingerichteten Druckers); null = Vorgabe.</summary>
    public string? Printer { get; init; }

    /// <summary>Menge; null = 1 bzw. die Datenbanken der Vorlage.</summary>
    public int? Quantity { get; init; }

    /// <summary>Kopien je Etikett; null = 1.</summary>
    public int? Copies { get; init; }

    /// <summary>Werte (Name → Wert) in der Reihenfolge der Datei.</summary>
    public IReadOnlyList<KeyValuePair<string, string>> Variables { get; init; } = [];

    /// <summary>Name des Auftrags.</summary>
    public string? JobName { get; init; }

    /// <summary>Druck in Datei: Dateiname im Ausgabeordner des Auslösers (nie ein anderer Ort).</summary>
    public string? PrintToFile { get; init; }

    /// <summary>Unbekannte Namen sind Fehler (sonst übergangen, z. B. weitere Spalten einer CSV-Datei).</summary>
    public bool Strict { get; init; } = true;

    /// <summary>Stelle in der Datei für Meldungen (z. B. „Zeile 3“).</summary>
    public string Location { get; init; } = "";
}

/// <summary>
/// Liest Auftragsdateien (Kapitel 14 FO-227, FO-228, FO-265 … FO-267, DA-316, DA-319, DA-320, DA-629 … DA-633, DF-624):
/// Text mit Trennzeichen oder fester Breite, JSON, eigene XML-Befehlsdatei, Zeilenbefehle (<c>LABEL</c>, <c>SET</c>,
/// <c>PRINT</c> …), das offene Etiketten-XML von Oracle WMS (SAP AII analog), beliebiges XML als Datensätze und
/// „Name=Wert“-Blöcke. Keine fremden Programme, kein Nachladen (XML ohne DTD und externe Verweise).
/// </summary>
/// <remarks>
/// Einheitliche Steuerfelder (ohne Groß-/Kleinschreibung): <c>_FORMAT</c> bzw. <c>_LABEL</c> (Vorlage), <c>_PRINTERNAME</c>
/// bzw. <c>_PRINTER</c>, <c>_QUANTITY</c>, <c>_COPIES</c>, <c>_JOBNAME</c>, <c>_PRINTTOFILE</c>; alle übrigen Felder sind
/// Werte von Variablen. In JSON und XML-Befehlsdateien gehen auch die Namen ohne „_“.
/// </remarks>
public static class CommandFiles
{
    /// <summary>Größte Auftragsdatei (16 MiB).</summary>
    public const long MaxBytes = 16L * 1024 * 1024;

    /// <summary>Höchstzahl der Aufträge je Datei.</summary>
    public const int MaxJobs = 100_000;

    /// <summary>Höchstzahl der Werte aller Aufträge einer Datei zusammen: Wenige KB (viele Spalten, kurze Zeilen) ergäben sonst Milliarden.</summary>
    public const int MaxValues = 5_000_000;

    // Text aus XML-Elementen mit Kindern: Ineinander stehende Elemente lieferten denselben Text auf jeder Ebene noch einmal
    private const long MaxXmlText = 2 * MaxBytes;

    private static readonly string[] TemplateKeys = ["_FORMAT", "_LABEL"];
    private static readonly string[] PrinterKeys = ["_PRINTERNAME", "_PRINTER"];
    private static readonly string[] QuantityKeys = ["_QUANTITY"];
    private static readonly string[] CopiesKeys = ["_COPIES"];
    private static readonly string[] JobNameKeys = ["_JOBNAME"];
    private static readonly string[] FileKeys = ["_PRINTTOFILE"];

    /// <summary>Erkennt das Format an Endung und Inhalt.</summary>
    public static CommandFileFormat Detect(string fileName, string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        string extension = Path.GetExtension(fileName ?? "").ToLowerInvariant();
        string start = text.TrimStart('﻿', ' ', '\t', '\r', '\n');
        if (extension == ".json" || start.StartsWith('{') || start.StartsWith('[')) return CommandFileFormat.Json;
        if (extension == ".xml" || start.StartsWith('<'))
        {
            try
            {
                var root = LoadXml(text).Root;
                if (root is null) return CommandFileFormat.Xml;
                string name = root.Name.LocalName;
                if (name.Equals("labels", StringComparison.OrdinalIgnoreCase)) return CommandFileFormat.OracleXml;
                if (root.Descendants().Any(e => e.Name.LocalName.Equals("print_job", StringComparison.OrdinalIgnoreCase))) return CommandFileFormat.Xml;
                return CommandFileFormat.XmlRecords;
            }
            catch (CommandFileException)
            {
                return CommandFileFormat.Xml;
            }
        }
        if (extension is ".job" or ".cmd") return CommandFileFormat.Job;
        var first = start.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0 && !l.StartsWith(';') && !l.StartsWith('#')) ?? "";
        var word = first.Split([' ', '\t'], 2)[0].ToUpperInvariant();
        if (JobWords.Contains(word)) return CommandFileFormat.Job;
        if (first.Length > 0 && (first.Contains('=') || first.Contains(':')) && !Delimiters.Any(first.Contains)) return CommandFileFormat.KeyValue;
        return CommandFileFormat.Csv;
    }

    private static readonly string[] Delimiters = ["\t", ";", ",", "|"];
    private static readonly HashSet<string> JobWords = ["LABEL", "PRINTER", "SET", "PRINT", "QUANTITY", "COPIES", "JOBNAME", "PORT", "CLEAR", "COMMENT"];

    /// <summary>Liest die Aufträge einer Datei.</summary>
    /// <param name="text">Inhalt.</param>
    /// <param name="fileName">Dateiname (Endung für <see cref="CommandFileFormat.Auto"/>).</param>
    /// <param name="format">Format; <see cref="CommandFileFormat.Auto"/> = erkennen.</param>
    /// <param name="options">Textfilter des Hotfolders (Trennzeichen, feste Breite, Kopfzeile); null = erkennen.</param>
    /// <param name="ct">Abbruch.</param>
    /// <exception cref="CommandFileException">Datei ungültig (übersetzt, mit Stelle).</exception>
    public static IReadOnlyList<ProductionJob> Parse(string text, string fileName, CommandFileFormat format, HotfolderDefinition? options = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(text);
        text = text.TrimStart('﻿');
        if (format == CommandFileFormat.Auto) format = Detect(fileName, text);
        var jobs = format switch
        {
            CommandFileFormat.Json => ParseJson(text, ct),
            CommandFileFormat.Xml => ParseXmlCommands(text, ct),
            CommandFileFormat.OracleXml or CommandFileFormat.SapXml => ParseOracle(text, ct),
            CommandFileFormat.XmlRecords => ParseXmlRecords(text, ct),
            CommandFileFormat.Job => ParseJob(text, ct),
            CommandFileFormat.KeyValue => ParseKeyValue(text, ct),
            _ => ParseCsv(text, options, ct),
        };
        return jobs;
    }

    /// <summary>
    /// Die Namen der Variablen, die eine Auftragsdatei setzt (Datenquellen aus Oracle-WMS-XML und anderen Auftragsdateien
    /// übernehmen, DA-316, DF-018), in Reihenfolge, ohne Doppelte.
    /// </summary>
    /// <exception cref="CommandFileException">Datei ungültig.</exception>
    public static IReadOnlyList<string> VariableNames(string text, string fileName, CommandFileFormat format = CommandFileFormat.Auto)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var names = new List<string>();
        foreach (var job in Parse(text, fileName, format))
            foreach (var (name, _) in job.Variables)
                if (seen.Add(name)) names.Add(name);
        return names;
    }

    // ================= JSON =================

    /// <summary>
    /// JSON: ein Auftrag (<c>{"label":…, "printer":…, "quantity":…, "copies":…, "jobName":…, "printToFile":…,
    /// "variables":{…}}</c>), eine Liste davon, <c>{"jobs":[…]}</c> oder <c>{"label":…, "records":[{…}, …]}</c> (je
    /// Datensatz ein Auftrag). Ohne <c>variables</c> sind alle übrigen einfachen Felder Werte (JSON-Analysefilter, DA-631).
    /// </summary>
    /// <exception cref="CommandFileException">Kein gültiges JSON bzw. falsche Werte.</exception>
    public static IReadOnlyList<ProductionJob> ParseJson(string text, CancellationToken ct = default)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(text, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip, MaxDepth = 32 });
        }
        catch (JsonException ex)
        {
            throw new CommandFileException(Format(ProductionStrings.Production_Command_JsonInvalid, ex.Message), ex);
        }
        using (document)
        {
            var root = document.RootElement;
            var jobs = new JobList(ct);
            if (root.ValueKind == JsonValueKind.Array) AddArray(root, null);
            else if (root.ValueKind == JsonValueKind.Object)
            {
                if (Property(root, "jobs") is { ValueKind: JsonValueKind.Array } list) AddArray(list, Defaults(root));
                else if (Property(root, "records") is { ValueKind: JsonValueKind.Array } records) AddArray(records, Defaults(root));
                else jobs.Add(JsonJob(root, null, Location(1)));
            }
            else throw new CommandFileException(Format(ProductionStrings.Production_Command_JsonInvalid, root.ValueKind));
            return jobs.Items;

            void AddArray(JsonElement array, ProductionJob? defaults)
            {
                int index = 0;
                foreach (var element in array.EnumerateArray())
                {
                    index++;
                    if (element.ValueKind != JsonValueKind.Object)
                        throw new CommandFileException(Format(ProductionStrings.Production_Command_At, Location(index), ProductionStrings.Production_Command_JsonNotObject));
                    jobs.Add(JsonJob(element, defaults, Location(index)));
                }
            }
        }

        static string Location(int index) => Format(ProductionStrings.Production_Command_Job, index);
    }

    private static readonly string[] JsonReserved = ["label", "template", "printer", "quantity", "copies", "jobName", "printToFile", "variables", "jobs", "records"];

    private static ProductionJob Defaults(JsonElement root) => JsonJob(root, null, "", withValues: false);

    private static ProductionJob JsonJob(JsonElement element, ProductionJob? defaults, string location, bool withValues = true)
    {
        var values = new ValueList();
        string? template = defaults?.Template, printer = defaults?.Printer, jobName = defaults?.JobName, file = defaults?.PrintToFile;
        int? quantity = defaults?.Quantity, copies = defaults?.Copies;
        foreach (var property in element.EnumerateObject())
        {
            string key = property.Name;
            string bare = key.TrimStart('_');
            if (Is(bare, "label", "template", "format")) template = Scalar(property.Value, key, location);
            else if (Is(bare, "printer", "printername")) printer = Scalar(property.Value, key, location);
            else if (Is(bare, "quantity")) quantity = Count(Scalar(property.Value, key, location), key, location);
            else if (Is(bare, "copies")) copies = Count(Scalar(property.Value, key, location), key, location);
            else if (Is(bare, "jobName", "jobname")) jobName = Scalar(property.Value, key, location);
            else if (Is(bare, "printToFile", "printtofile")) file = Scalar(property.Value, key, location);
            else if (Is(key, "jobs", "records")) continue;
            else if (Is(key, "variables"))
            {
                if (!withValues) continue;
                if (property.Value.ValueKind != JsonValueKind.Object)
                    throw new CommandFileException(Format(ProductionStrings.Production_Command_At, location, ProductionStrings.Production_Command_JsonVariables));
                foreach (var variable in property.Value.EnumerateObject()) values.Set(variable.Name, Scalar(variable.Value, variable.Name, location) ?? "");
            }
            else if (withValues && property.Value.ValueKind is not (JsonValueKind.Object or JsonValueKind.Array))
                values.Set(key, Scalar(property.Value, key, location) ?? "");
        }
        return new ProductionJob
        {
            Template = template, Printer = printer, Quantity = quantity, Copies = copies, JobName = jobName, PrintToFile = file,
            Variables = values.Items, Location = location,
        };
    }

    private static JsonElement? Property(JsonElement element, string name)
    {
        foreach (var property in element.EnumerateObject())
            if (property.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) return property.Value;
        return null;
    }

    private static string? Scalar(JsonElement value, string key, string location) => value.ValueKind switch
    {
        JsonValueKind.String => value.GetString(),
        JsonValueKind.Number => value.GetRawText(),
        JsonValueKind.True => "true",
        JsonValueKind.False => "false",
        JsonValueKind.Null => null,
        _ => throw new CommandFileException(Format(ProductionStrings.Production_Command_At, location, Format(ProductionStrings.Production_Command_NotText, key))),
    };

    // ================= XML =================

    /// <summary>Eigene XML-Befehlsdatei (FO-228): <c>label</c>, <c>printer</c>, <c>print_job</c> mit <c>variable</c> und <c>print_to_file</c>.</summary>
    private static List<ProductionJob> ParseXmlCommands(string text, CancellationToken ct)
    {
        var root = LoadXml(text).Root ?? throw new CommandFileException(ProductionStrings.Production_Command_XmlEmpty);
        var jobs = new JobList(ct);
        string? template = null, printer = null;
        int index = 0;
        foreach (var element in root.Descendants())
        {
            string name = element.Name.LocalName.ToLowerInvariant();
            if (name == "label" && element.Parent == root) template = Attribute(element, "name") ?? jobs.TextOf(element).Trim();
            else if (name == "printer" && element.Parent == root) printer = Attribute(element, "name") ?? jobs.TextOf(element).Trim();
            else if (name == "print_job")
            {
                index++;
                string location = Format(ProductionStrings.Production_Command_Job, index);
                var values = new ValueList();
                foreach (var variable in element.Elements().Where(e => e.Name.LocalName.Equals("variable", StringComparison.OrdinalIgnoreCase)))
                {
                    string variableName = Attribute(variable, "name")
                        ?? throw new CommandFileException(Format(ProductionStrings.Production_Command_At, location, ProductionStrings.Production_Command_VariableName));
                    values.Set(variableName, jobs.TextOf(variable));
                }
                string? file = Attribute(element, "print_to_file")
                    ?? Child(element, "print_to_file");
                jobs.Add(new ProductionJob
                {
                    Template = Attribute(element, "label") ?? Child(element, "label") ?? template,
                    Printer = Attribute(element, "printer") ?? printer,
                    Quantity = Attribute(element, "quantity") is { } q ? Count(q, "quantity", location) : null,
                    Copies = Attribute(element, "copies") is { } c ? Count(c, "copies", location) : null,
                    JobName = Attribute(element, "job_name") ?? Attribute(element, "jobname"),
                    PrintToFile = file,
                    Variables = values.Items,
                    Location = location,
                });
            }
        }
        return jobs.Items;

        string? Child(XElement element, string name) =>
            element.Elements().FirstOrDefault(e => e.Name.LocalName.Equals(name, StringComparison.OrdinalIgnoreCase)) is { } child ? jobs.TextOf(child).Trim() : null;
    }

    /// <summary>
    /// Oracle-WMS-XML (DA-319) bzw. SAP-AII-XML analog (DA-320): <c>labels</c> mit <c>label</c>-Elementen und deren
    /// <c>variable name="…"</c>. <c>_FORMAT</c>, <c>_PRINTERNAME</c>, <c>_QUANTITY</c>, <c>_JOBNAME</c> (auch ohne „_“) gelten
    /// am Etikett oder werden vom Element darüber geerbt; Menge ohne Angabe 1.
    /// </summary>
    private static List<ProductionJob> ParseOracle(string text, CancellationToken ct)
    {
        var root = LoadXml(text).Root ?? throw new CommandFileException(ProductionStrings.Production_Command_XmlEmpty);
        var jobs = new JobList(ct);
        var known = new Dictionary<XElement, string?[]>();
        int index = 0;
        foreach (var label in root.DescendantsAndSelf().Where(e => e.Name.LocalName.Equals("label", StringComparison.OrdinalIgnoreCase)))
        {
            index++;
            string location = Format(ProductionStrings.Production_Command_Job, index);
            var values = new ValueList();
            foreach (var variable in label.Elements().Where(e => e.Name.LocalName.Equals("variable", StringComparison.OrdinalIgnoreCase)))
            {
                string name = Attribute(variable, "name")
                    ?? throw new CommandFileException(Format(ProductionStrings.Production_Command_At, location, ProductionStrings.Production_Command_VariableName));
                values.Set(name, jobs.TextOf(variable));
            }
            var controls = Controls(label);
            jobs.Add(new ProductionJob
            {
                Template = controls[0],
                Printer = controls[1],
                Quantity = controls[2] is { } q ? Count(q, "_QUANTITY", location) : 1,
                Copies = controls[3] is { } c ? Count(c, "_COPIES", location) : null,
                JobName = controls[4],
                Variables = values.Items,
                Location = location,
            });
        }
        return jobs.Items;

        // Je Element nur einmal bestimmt: Sonst durchsuchte jedes Etikett wieder alle Attribute aller Elemente darüber
        string?[] Controls(XElement element)
        {
            if (known.TryGetValue(element, out var values)) return values;
            var above = element.Parent is { } parent ? Controls(parent) : null;
            values = new string?[OracleControls.Length];
            for (int i = 0; i < values.Length; i++)
                values[i] = Attribute(element, "_" + OracleControls[i]) ?? Attribute(element, OracleControls[i]) ?? above?[i];
            return known[element] = values;
        }
    }

    /// <summary>Steuerattribute am Etikett oder geerbt vom nächsten Element darüber, das sie hat (mit oder ohne „_“).</summary>
    private static readonly string[] OracleControls = ["FORMAT", "PRINTERNAME", "QUANTITY", "COPIES", "JOBNAME"];

    /// <summary>XML-Analysefilter (DA-630): jedes Kindelement der Wurzel ist ein Auftrag, seine Attribute und einfachen Kindelemente sind Werte.</summary>
    private static List<ProductionJob> ParseXmlRecords(string text, CancellationToken ct)
    {
        var root = LoadXml(text).Root ?? throw new CommandFileException(ProductionStrings.Production_Command_XmlEmpty);
        var jobs = new JobList(ct);
        int index = 0;
        foreach (var record in root.Elements())
        {
            index++;
            var fields = new List<KeyValuePair<string, string>>();
            foreach (var attribute in record.Attributes().Where(a => !a.IsNamespaceDeclaration)) fields.Add(new(attribute.Name.LocalName, attribute.Value));
            foreach (var child in record.Elements().Where(e => !e.HasElements)) fields.Add(new(child.Name.LocalName, child.Value));
            jobs.Add(FromFields(fields, Format(ProductionStrings.Production_Command_Job, index), strict: false));
        }
        return jobs.Items;
    }

    internal static XDocument LoadXml(string text)
    {
        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Ignore,
            XmlResolver = null,
            MaxCharactersFromEntities = 0,
            MaxCharactersInDocument = MaxBytes,
            IgnoreComments = true,
            IgnoreProcessingInstructions = true,
        };
        try
        {
            return SafeXml.Load(text, settings);
        }
        catch (XmlException ex)
        {
            throw new CommandFileException(Format(ProductionStrings.Production_Command_XmlInvalid, ex.LineNumber, ex.Message), ex);
        }
    }

    private static string? Attribute(XElement element, string name) =>
        element.Attributes().FirstOrDefault(a => a.Name.LocalName.Equals(name, StringComparison.OrdinalIgnoreCase))?.Value;

    // ================= Zeilenbefehle =================

    /// <summary>
    /// Befehlsdatei mit Zeilenbefehlen (FO-227): <c>LABEL "datei"</c>, <c>PRINTER "name"</c>, <c>SET name=wert</c>,
    /// <c>QUANTITY n</c>, <c>COPIES n</c>, <c>JOBNAME "name"</c>, <c>PORT "datei"</c> (Druck in Datei, leer = Drucker),
    /// <c>CLEAR</c> (Werte leeren), <c>PRINT [menge [kopien]]</c>; Kommentare mit „;“, „#“ oder <c>COMMENT</c>.
    /// </summary>
    private static List<ProductionJob> ParseJob(string text, CancellationToken ct)
    {
        var jobs = new JobList(ct);
        var values = new ValueList();
        string? template = null, printer = null, jobName = null, port = null;
        int? quantity = null, copies = null;
        int lineNumber = 0;
        foreach (var raw in text.Split('\n'))
        {
            lineNumber++;
            string line = raw.Trim();
            if (line.Length == 0 || line.StartsWith(';') || line.StartsWith('#')) continue;
            string location = Format(ProductionStrings.Production_Command_Line, lineNumber);
            var parts = line.Split([' ', '\t'], 2, StringSplitOptions.RemoveEmptyEntries);
            string word = parts[0].ToUpperInvariant();
            string argument = parts.Length > 1 ? parts[1].Trim() : "";
            switch (word)
            {
                case "COMMENT": break;
                case "LABEL": template = Unquote(argument, location); break;
                case "PRINTER": printer = Unquote(argument, location); break;
                case "JOBNAME": jobName = Unquote(argument, location); break;
                case "PORT":
                {
                    var target = Unquote(argument, location);
                    port = target.Length == 0 ? null : target;
                    break;
                }
                case "QUANTITY": quantity = Count(argument, word, location); break;
                case "COPIES": copies = Count(argument, word, location); break;
                case "CLEAR": values.Clear(); break;
                case "SET":
                {
                    int eq = argument.IndexOf('=', StringComparison.Ordinal);
                    if (eq <= 0) throw new CommandFileException(Format(ProductionStrings.Production_Command_At, location, ProductionStrings.Production_Command_SetSyntax));
                    values.Set(Unquote(argument[..eq].Trim(), location), Unquote(argument[(eq + 1)..].Trim(), location));
                    break;
                }
                case "PRINT":
                {
                    var numbers = argument.Split([' ', '\t', ','], StringSplitOptions.RemoveEmptyEntries);
                    int? q = numbers.Length > 0 ? Count(numbers[0], word, location) : quantity;
                    int? c = numbers.Length > 1 ? Count(numbers[1], word, location) : copies;
                    jobs.Add(new ProductionJob
                    {
                        Template = template, Printer = printer, Quantity = q, Copies = c, JobName = jobName, PrintToFile = port,
                        Variables = jobs.Copy(values), Location = location,
                    });
                    break;
                }
                default:
                    throw new CommandFileException(Format(ProductionStrings.Production_Command_At, location, Format(ProductionStrings.Production_Command_UnknownCommand, parts[0])));
            }
        }
        return jobs.Items;
    }

    /// <summary>Ein Wert in doppelten Anführungszeichen („""“ für ein Zeichen „"“) oder ohne.</summary>
    private static string Unquote(string text, string location)
    {
        text = text.Trim();
        if (!text.StartsWith('"')) return text;
        if (text.Length < 2 || !text.EndsWith('"'))
            throw new CommandFileException(Format(ProductionStrings.Production_Command_At, location, ProductionStrings.Production_Command_Quote));
        return text[1..^1].Replace("\"\"", "\"", StringComparison.Ordinal);
    }

    // ================= Name=Wert-Blöcke =================

    /// <summary>Dokumentfilter (DA-632, vereinfacht): Zeilen „Name=Wert“ bzw. „Name: Wert“, Leerzeilen trennen die Blöcke (je Block ein Auftrag).</summary>
    private static List<ProductionJob> ParseKeyValue(string text, CancellationToken ct)
    {
        var jobs = new JobList(ct);
        var fields = new List<KeyValuePair<string, string>>();
        int lineNumber = 0, blockStart = 1;
        foreach (var raw in text.Split('\n').Append(""))
        {
            lineNumber++;
            string line = raw.TrimEnd('\r');
            if (line.Trim().Length == 0)
            {
                if (fields.Count > 0) jobs.Add(FromFields(fields, Format(ProductionStrings.Production_Command_Line, blockStart), strict: false));
                fields = [];
                blockStart = lineNumber + 1;
                continue;
            }
            if (line.TrimStart().StartsWith('#') || line.TrimStart().StartsWith(';')) continue;
            int eq = line.IndexOf('=', StringComparison.Ordinal);
            int colon = line.IndexOf(':', StringComparison.Ordinal);
            int at = eq >= 0 && (colon < 0 || eq < colon) ? eq : colon;
            if (at <= 0)
                throw new CommandFileException(Format(ProductionStrings.Production_Command_At, Format(ProductionStrings.Production_Command_Line, lineNumber), ProductionStrings.Production_Command_KeyValueSyntax));
            fields.Add(new(line[..at].Trim(), line[(at + 1)..].Trim()));
        }
        return jobs.Items;
    }

    // ================= Text (CSV, feste Breite) =================

    /// <summary>Textfilter (DA-629): Trennzeichen, Qualifizierer, getrennt oder feste Breite, Startzeile, Kopfzeile; je Zeile ein Auftrag.</summary>
    private static List<ProductionJob> ParseCsv(string text, HotfolderDefinition? options, CancellationToken ct)
    {
        var settings = options?.Text ?? TextFileReader.Suggest(text);
        var fields = options?.FixedFields ?? [];
        RecordSet records;
        try
        {
            records = TextFileReader.Parse(text, settings, fields, MaxJobs, null, ct);
        }
        catch (DatabaseException ex)
        {
            throw new CommandFileException(ex.Message, ex);
        }
        // Kurze Zeilen bekommen alle Spalten: vorher rechnen, nicht erst beim Aufbau merken
        if ((long)records.Count * records.Columns.Count > MaxValues) throw TooManyValues();
        var jobs = new JobList(ct);
        int headerRows = settings.HeaderRow ? 1 : 0;
        for (int r = 0; r < records.Count; r++)
        {
            var row = records.Rows[r];
            var values = new List<KeyValuePair<string, string>>();
            for (int c = 0; c < records.Columns.Count; c++) values.Add(new(records.Columns[c], c < row.Length ? row[c] ?? "" : ""));
            string location = Format(ProductionStrings.Production_Command_Record, r + 1, Math.Max(1, settings.StartRow) + headerRows + r);
            jobs.Add(FromFields(values, location, options?.StrictColumns ?? false));
        }
        return jobs.Items;
    }

    // ================= gemeinsam =================

    /// <summary>Felder eines Datensatzes: Steuerfelder (mit „_“) heraus, der Rest sind Werte.</summary>
    private static ProductionJob FromFields(IReadOnlyList<KeyValuePair<string, string>> fields, string location, bool strict)
    {
        string? template = null, printer = null, jobName = null, file = null;
        int? quantity = null, copies = null;
        var values = new ValueList();
        foreach (var (key, value) in fields)
        {
            string name = key.Trim();
            if (Is(name, TemplateKeys)) template = Empty(value);
            else if (Is(name, PrinterKeys)) printer = Empty(value);
            else if (Is(name, QuantityKeys)) quantity = value.Trim().Length == 0 ? null : Count(value, name, location);
            else if (Is(name, CopiesKeys)) copies = value.Trim().Length == 0 ? null : Count(value, name, location);
            else if (Is(name, JobNameKeys)) jobName = Empty(value);
            else if (Is(name, FileKeys)) file = Empty(value);
            else values.Set(name, value);
        }
        return new ProductionJob
        {
            Template = template, Printer = printer, Quantity = quantity, Copies = copies, JobName = jobName, PrintToFile = file,
            Variables = values.Items, Strict = strict, Location = location,
        };

        static string? Empty(string value) => value.Trim().Length == 0 ? null : value.Trim();
    }

    /// <summary>Werte in der Reihenfolge der Datei; ein Name, der wieder kommt, ersetzt den Wert an seiner Stelle.</summary>
    private sealed class ValueList
    {
        private readonly Dictionary<string, int> _index = new(StringComparer.OrdinalIgnoreCase);

        public List<KeyValuePair<string, string>> Items { get; } = [];

        public void Set(string name, string value)
        {
            if (_index.TryGetValue(name, out int index))
            {
                Items[index] = new(name, value);
                return;
            }
            _index.Add(name, Items.Count);
            Items.Add(new(name, value));
        }

        public void Clear()
        {
            _index.Clear();
            Items.Clear();
        }
    }

    /// <summary>Die Aufträge einer Datei; hält die Grenzen ein, während sie entstehen.</summary>
    private sealed class JobList(CancellationToken ct)
    {
        private long _values;
        private long _text;

        public List<ProductionJob> Items { get; } = [];

        public void Add(ProductionJob job)
        {
            ct.ThrowIfCancellationRequested();
            if (Items.Count >= MaxJobs) throw new CommandFileException(Format(ProductionStrings.Production_Command_TooManyJobs, MaxJobs));
            if ((_values += job.Variables.Count) > MaxValues) throw TooManyValues();
            Items.Add(job);
        }

        /// <summary>Die Werte für einen weiteren Auftrag; prüft vor dem Kopieren.</summary>
        public List<KeyValuePair<string, string>> Copy(ValueList values) =>
            _values + values.Items.Count > MaxValues ? throw TooManyValues() : [.. values.Items];

        /// <summary>Der Text eines Elements samt seinen Kindern.</summary>
        public string TextOf(XElement element)
        {
            ct.ThrowIfCancellationRequested();
            string text = element.Value;
            if (element.HasElements && (_text += text.Length) > MaxXmlText) throw TooManyValues();
            return text;
        }
    }

    private static CommandFileException TooManyValues() => new(Format(ProductionStrings.Production_Command_TooManyValues, MaxValues));

    private static int Count(string? text, string key, string location)
    {
        if (int.TryParse(text?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) && n >= 1 && n <= Zpl.ZplWriter.MaxQuantity) return n;
        throw new CommandFileException(Format(ProductionStrings.Production_Command_At, location,
            Format(ProductionStrings.Production_Command_CountInvalid, key, text ?? "", Zpl.ZplWriter.MaxQuantity)));
    }

    private static bool Is(string name, params string[] candidates) => candidates.Any(c => c.Equals(name, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Text aus Bytes, erkannt wie bei Textdateien als Datenbank (<see cref="TextFileReader.EncodingFor"/>): UTF-8 und UTF-16
    /// mit BOM, gültiges UTF-8, sonst Windows-1252 (mit €, „ “ und –, die es in Latin-1 nicht gibt).
    /// </summary>
    public static string Decode(byte[] bytes)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        var encoding = TextFileReader.EncodingFor(new TextFileSettings(), bytes, out int preamble);
        return encoding.GetString(bytes, preamble, bytes.Length - preamble).TrimStart('\uFEFF');
    }

    private static string Format(string pattern, params object?[] args) => string.Format(CultureInfo.CurrentCulture, pattern, args);
}
