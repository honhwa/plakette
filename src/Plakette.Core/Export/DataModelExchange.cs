// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Plakette.Core.Data;
using Plakette.Core.Extensibility;
using Plakette.Core.Format;
using Plakette.Core.Model;
using Plakette.Core.Resources;

namespace Plakette.Core.Export;

/// <summary>Was ein Export des Datenmodells mit einer Datenquelle gemacht hat.</summary>
/// <param name="Name">Name der Datenquelle.</param>
/// <param name="Exported">Mit exportiert.</param>
/// <param name="References">Datenquellen, auf die sie verweist (Grund, wenn sie nicht exportiert wurde).</param>
public sealed record DataModelReportEntry(string Name, bool Exported, IReadOnlyList<string> References);

/// <summary>Ergebnis eines Exports des Datenmodells.</summary>
/// <param name="Json">Die Datei (<c>.plakette-data</c>, Kennung <c>plaketteDataSources</c>).</param>
/// <param name="Report">Je Datenquelle: exportiert oder nicht, mit Grund.</param>
public sealed record DataModelExport(string Json, IReadOnlyList<DataModelReportEntry> Report)
{
    /// <summary>Zahl der exportierten Datenquellen.</summary>
    public int ExportedCount => Report.Count(r => r.Exported);
}

/// <summary>Wie gleichnamige Datenquellen beim Import zusammengeführt werden.</summary>
public enum DataMergeMode
{
    /// <summary>Gleicher Name und gleiche Art: die importierte Definition ersetzt die vorhandene (Kapitel 14 DA-317); sonst ein neuer Name.</summary>
    Replace,
    /// <summary>Jede vorhandene Datenquelle bleibt; importierte mit vergebenem Namen bekommen „_2“, „_3“ …</summary>
    Rename,
}

/// <summary>Ergebnis eines Imports in ein Etikett.</summary>
/// <param name="Added">Neu angelegt (Namen nach dem Import).</param>
/// <param name="Replaced">Vorhandene, die ersetzt wurden.</param>
/// <param name="Renamed">Umbenannte (alter Name → neuer Name).</param>
public sealed record DataMergeResult(IReadOnlyList<string> Added, IReadOnlyList<string> Replaced, IReadOnlyList<KeyValuePair<string, string>> Renamed)
{
    /// <summary>Zahl der übernommenen Datenquellen.</summary>
    public int Count => Added.Count + Replaced.Count;
}

/// <summary>Eine Datei mit Datenquellen hat eine ungültige Struktur; die Meldung ist übersetzt (Kapitel 14 DA-318).</summary>
public sealed class DataModelException : Exception
{
    /// <summary>Mit Meldung.</summary>
    public DataModelException(string message) : base(message) { }

    /// <summary>Mit Meldung und Ursache.</summary>
    public DataModelException(string message, Exception inner) : base(message, inner) { }
}

/// <summary>
/// Datenmodell austauschen (E6, Kapitel 14 DA-301 ff., DF-019, DF-625 ff., IC-635): Variablen und Funktionen als offenes
/// JSON (<c>.plakette-data</c>, gleiche Schreibweise wie <c>.plakette</c>, Schema
/// <c>docs/schema/plakette-data-1.schema.json</c>), wahlweise nur Datenquellen ohne Verweise auf andere, mit Bericht;
/// dazu die Variablen als CSV-Liste. Import aus diesem Format, aus <c>.plakette</c> und aus jeder Datei, die ein
/// installiertes Importmodul liest; die Struktur wird vor dem Import geprüft.
/// </summary>
public static class DataModelExchange
{
    /// <summary>Endung der CSV-Liste.</summary>
    public const string CsvExtension = ".csv";

    /// <summary>Größte Datei für den Import (16 MiB).</summary>
    public const long MaxBytes = 16L * 1024 * 1024;

    /// <summary>
    /// Exportiert die Datenquellen des Etiketts. <paramref name="independentOnly"/>: nur Variablen und Funktionen, die auf
    /// keine andere Datenquelle des Etiketts verweisen (Kapitel 14 DA-303); <paramref name="names"/>: nur diese.
    /// </summary>
    public static DataModelExport Export(LabelDefinition label, bool independentOnly, IReadOnlyCollection<string>? names = null)
    {
        ArgumentNullException.ThrowIfNull(label);
        var variables = new List<Variable>();
        var functions = new List<DataFunction>();
        var report = new List<DataModelReportEntry>();
        foreach (var variable in (label.Variables ?? []).Where(v => v is not null && Wanted(v.Name, names)))
        {
            var references = References(label, variable);
            bool take = !independentOnly || references.Count == 0;
            if (take) variables.Add(variable);
            report.Add(new DataModelReportEntry(variable.Name, take, references));
        }
        foreach (var function in (label.Functions ?? []).Where(f => f is not null && Wanted(f.Name, names)))
        {
            var references = References(label, function);
            bool take = !independentOnly || references.Count == 0;
            if (take) functions.Add(function);
            report.Add(new DataModelReportEntry(function.Name, take, references));
        }
        return new DataModelExport(DataSourceTransfer.Export(variables, functions), report);
    }

    private static bool Wanted(string name, IReadOnlyCollection<string>? names) => names is null || names.Contains(name, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Die anderen Datenquellen des Etiketts (Variablen, Funktionen, Datenbanken), auf die <paramref name="source"/>
    /// verweist – über Platzhalter, Formeln und Namensfelder, genau wie beim Umbenennen.
    /// </summary>
    public static IReadOnlyList<string> References(LabelDefinition label, object source)
    {
        ArgumentNullException.ThrowIfNull(label);
        ArgumentNullException.ThrowIfNull(source);
        string own = source switch { Variable v => v.Name, DataFunction f => f.Name, _ => "" };
        string before = Serialize(source);
        var found = new List<string>();
        foreach (var name in DataSourceTransfer.Names(label).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (string.Equals(name, own, StringComparison.OrdinalIgnoreCase)) continue;
            // Umbenennen an einer Kopie: ändert sich etwas, verweist die Datenquelle auf diesen Namen
            var copy = new LabelDefinition();
            switch (Copy(source))
            {
                case Variable v: copy.Variables.Add(v); break;
                case DataFunction f: copy.Functions.Add(f); break;
            }
            DataSourceTransfer.RenameReferences(copy, name, "x_" + Guid.NewGuid().ToString("N"));
            object renamed = source is Variable ? copy.Variables[0] : copy.Functions[0];
            if (!string.Equals(Serialize(renamed), before, StringComparison.Ordinal)) found.Add(name);
        }
        return found;
    }

    private static string Serialize(object source) => source switch
    {
        Variable v => JsonSerializer.Serialize(v, LabelFile.JsonOptions),
        DataFunction f => JsonSerializer.Serialize(f, LabelFile.JsonOptions),
        _ => "",
    };

    private static object Copy(object source) => source switch
    {
        Variable v => JsonSerializer.Deserialize<Variable>(JsonSerializer.Serialize(v, LabelFile.JsonOptions), LabelFile.JsonOptions)!,
        DataFunction f => JsonSerializer.Deserialize<DataFunction>(JsonSerializer.Serialize(f, LabelFile.JsonOptions), LabelFile.JsonOptions)!,
        _ => source,
    };

    /// <summary>Spalten der CSV-Liste (feste Namen wie im Dateiformat).</summary>
    public static IReadOnlyList<string> CsvColumns { get; } =
    [
        "name", "type", "description", "dataType", "value", "prompt", "required", "minLength", "maxLength", "fixedLength",
        "minimum", "maximum", "allowed", "prefix", "suffix", "padding", "padCharacter", "format", "step", "repeatEach", "choices", "references",
    ];

    /// <summary>
    /// Die Variablen als CSV-Liste (UTF-8 mit BOM, Trennzeichen Semikolon, Felder in Anführungszeichen, Zeilenende CRLF):
    /// eine Zeile je Variable mit den wichtigsten Eigenschaften und ihren Verweisen; die vollständige Definition steht im
    /// JSON.
    /// </summary>
    public static byte[] ExportCsv(LabelDefinition label)
    {
        ArgumentNullException.ThrowIfNull(label);
        var sb = new StringBuilder();
        sb.Append(string.Join(';', CsvColumns.Select(Quote))).Append("\r\n");
        foreach (var variable in (label.Variables ?? []).Where(v => v is not null))
        {
            var json = JsonSerializer.SerializeToNode(variable, LabelFile.JsonOptions) as JsonObject ?? [];
            string Get(string key) => json[key] switch
            {
                null => "",
                JsonValue v when v.TryGetValue<string>(out var s) => s,
                JsonArray a => string.Join("|", a.Select(e => e?.ToString() ?? "")),
                var other => other.ToJsonString(),
            };
            string value = variable switch
            {
                PromptVariable p => p.DefaultValue,
                CounterVariable c => c.StartText ?? c.Start.ToString(CultureInfo.InvariantCulture),
                DateTimeVariable d => d.Format,
                ConstantVariable k => k.Value,
                GlobalVariableReference g => g.GlobalName,
                SpecialVariable => Get("value"),
                _ => "",
            };
            string format = variable switch
            {
                PromptVariable p => p.OutputFormat ?? p.InputFormat ?? "",
                DateTimeVariable d => d.Format,
                _ => "",
            };
            var row = new[]
            {
                variable.Name, Get("type"), variable.Description, variable is PromptVariable ? Get("dataType") is { Length: > 0 } t ? t : "text" : "",
                value, variable is PromptVariable pp ? pp.Prompt : "", variable is PromptVariable { Required: true } ? "true" : "false",
                Get("minLength"), Get("maxLength"), variable.FixedLength ? "true" : "false", variable.Minimum ?? "", variable.Maximum ?? "",
                Get("allowed"), variable.Prefix ?? "", variable.Suffix ?? "", Get("padding"), variable.Padding == PaddingMode.None ? "" : variable.PadCharacter,
                format, variable is CounterVariable cs ? cs.Step.ToString(CultureInfo.InvariantCulture) : "",
                variable is CounterVariable cr ? cr.RepeatEach.ToString(CultureInfo.InvariantCulture) : "",
                variable is PromptVariable pc ? string.Join("|", pc.Choices) : "",
                string.Join("|", References(label, variable)),
            };
            sb.Append(string.Join(';', row.Select(Quote))).Append("\r\n");
        }
        return [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(sb.ToString())];
    }

    private static string Quote(string value) => "\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";

    /// <summary>
    /// Liest Datenquellen aus einer Datei: <c>.plakette-data</c>, <c>.plakette</c> (das erste Etikett) oder jede Datei,
    /// die ein Importmodul aus <paramref name="catalog"/> liest (z. B. Variablendateien anderer Programme, wenn ein Modul
    /// sie kennt).
    /// </summary>
    /// <exception cref="DataModelException">Datei fehlt, zu groß, ungültige Struktur oder kein passendes Modul.</exception>
    public static DataSourceSet Load(string path, ModuleCatalog? catalog = null, CancellationToken cancellationToken = default) =>
        Load(path, catalog, null, cancellationToken);

    /// <summary>
    /// Wie <see cref="Load(string, ModuleCatalog?, CancellationToken)"/>, mit geheimen Werten für das Importmodul (z. B. dem
    /// Passwort einer Datei aus ZebraDesigner 3/NiceLabel). Scheitert der Import an einem fehlenden oder falschen Passwort, ist
    /// <see cref="Exception.InnerException"/> die <see cref="LabelImportException"/> mit <see cref="LabelImportException.Problem"/>,
    /// damit die Oberfläche danach fragen kann.
    /// </summary>
    /// <exception cref="DataModelException">Datei fehlt, zu groß, ungültige Struktur oder kein passendes Modul.</exception>
    public static DataSourceSet Load(string path, ModuleCatalog? catalog, ISecretSource? secrets, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        string extension = Path.GetExtension(path);
        bool own = extension.Equals(DataSourceTransfer.Extension, StringComparison.OrdinalIgnoreCase) || LabelFile.IsLabelPath(path) || extension.Equals(".json", StringComparison.OrdinalIgnoreCase);
        if (!own && catalog is not null && LabelImport.HasImporterFor(catalog, path))
        {
            // C18c: Bilder und Rasterdaten werden Etiketten mit einem Bild, nie Datenquellen – klar ablehnen statt still leer
            if (Import.Raster.PictureImports.OnlyPictureImporters(catalog, path)) throw NoDataSources(path);
            try
            {
                var imported = LabelImport.ImportFile(catalog, path, new ImportOptions { SourcePath = path, Secrets = secrets }, cancellationToken);
                if (Import.Raster.PictureImports.IsPictureImporter(imported.Report.ImporterId)) throw NoDataSources(path);
                var label = imported.Document.PrimaryLabel;
                return new DataSourceSet(label.Variables ?? [], label.Functions ?? []);
            }
            catch (LabelImportException ex)
            {
                throw new DataModelException(ex.Message, ex);
            }
        }
        string text;
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists) throw new DataModelException(string.Format(CultureInfo.CurrentCulture, ExportStrings.Export_Data_Missing, path));
            if (info.Length > MaxBytes) throw new DataModelException(string.Format(CultureInfo.CurrentCulture, ExportStrings.Export_Data_TooLarge, path, MaxBytes / (1024 * 1024)));
            text = File.ReadAllText(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new DataModelException(string.Format(CultureInfo.CurrentCulture, ExportStrings.Export_Data_Unreadable, path, ex.Message), ex);
        }
        return Parse(text, path);
    }

    /// <summary>Fehler: <paramref name="path"/> ist ein Bild bzw. Rasterdaten und hat keine Datenquellen (C18c).</summary>
    private static DataModelException NoDataSources(string path) =>
        new(string.Format(CultureInfo.CurrentCulture, PrinterImportStrings.PrinterImport_Image_Error_NoDataSources, Path.GetFileName(path)));

    /// <summary>
    /// Prüft die Struktur und liest die Datenquellen (eigenes Format oder <c>.plakette</c>). Geprüft werden Kennung und
    /// Version, Listen, die Art (<c>type</c>) und gültige, eindeutige Namen jeder Datenquelle.
    /// </summary>
    /// <exception cref="DataModelException">Ungültige Struktur (übersetzte Meldung mit Stelle).</exception>
    public static DataSourceSet Parse(string json, string sourceName)
    {
        ArgumentNullException.ThrowIfNull(json);
        JsonNode? node;
        try
        {
            node = JsonNode.Parse(json, documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true, MaxDepth = 64 });
        }
        catch (JsonException ex)
        {
            throw Invalid(sourceName, ex.Message, ex);
        }
        if (node is not JsonObject root) throw Invalid(sourceName, ExportStrings.Export_Data_NotObject, null);
        if (!root.ContainsKey(DataSourceTransfer.Marker))
        {
            if (!root.ContainsKey("labels") && !root.ContainsKey("formatVersion") && !root.ContainsKey("items"))
                throw Invalid(sourceName, string.Format(CultureInfo.CurrentCulture, ExportStrings.Export_Data_NoMarker, DataSourceTransfer.Marker), null);
            try
            {
                var label = LabelFile.Deserialize(json).PrimaryLabel;
                return new DataSourceSet(label.Variables ?? [], label.Functions ?? []);
            }
            catch (LabelFileException ex)
            {
                throw Invalid(sourceName, ex.Message, ex);
            }
        }
        if (root[DataSourceTransfer.Marker] is not JsonValue version || !version.TryGetValue<int>(out int v) || v != 1)
            throw Invalid(sourceName, string.Format(CultureInfo.CurrentCulture, ExportStrings.Export_Data_Version, DataSourceTransfer.Marker), null);
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        CheckList(root, "variables", sourceName, names);
        CheckList(root, "functions", sourceName, names);
        try
        {
            var variables = root["variables"]?.Deserialize<List<Variable>>(LabelFile.JsonOptions) ?? [];
            var functions = root["functions"]?.Deserialize<List<DataFunction>>(LabelFile.JsonOptions) ?? [];
            return new DataSourceSet(variables.Where(x => x is not null).ToList(), functions.Where(x => x is not null).ToList());
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException or InvalidOperationException)
        {
            throw Invalid(sourceName, ex.Message, ex);
        }
    }

    private static void CheckList(JsonObject root, string key, string sourceName, HashSet<string> names)
    {
        if (root[key] is null) return;
        if (root[key] is not JsonArray list) throw Invalid(sourceName, string.Format(CultureInfo.CurrentCulture, ExportStrings.Export_Data_NotList, "$." + key), null);
        for (int i = 0; i < list.Count; i++)
        {
            string at = string.Create(CultureInfo.InvariantCulture, $"$.{key}[{i}]");
            if (list[i] is not JsonObject entry) throw Invalid(sourceName, string.Format(CultureInfo.CurrentCulture, ExportStrings.Export_Data_NotObjectAt, at), null);
            if (entry["type"] is not JsonValue type || !type.TryGetValue<string>(out var t) || t.Length == 0)
                throw Invalid(sourceName, string.Format(CultureInfo.CurrentCulture, ExportStrings.Export_Data_NoType, at), null);
            if (entry["name"] is not JsonValue nameNode || !nameNode.TryGetValue<string>(out var name) || !Variable.IsValidName(name))
                throw Invalid(sourceName, string.Format(CultureInfo.CurrentCulture, ExportStrings.Export_Data_BadName, at), null);
            if (!names.Add(name)) throw Invalid(sourceName, string.Format(CultureInfo.CurrentCulture, ExportStrings.Export_Data_DuplicateName, at, name), null);
        }
    }

    /// <summary>
    /// Fügt importierte Datenquellen in ein Etikett ein (<see cref="DataMergeMode"/>). Verweise der importierten
    /// Datenquellen untereinander folgen einer Umbenennung.
    /// </summary>
    public static DataMergeResult Merge(LabelDefinition label, DataSourceSet set, DataMergeMode mode)
    {
        ArgumentNullException.ThrowIfNull(label);
        ArgumentNullException.ThrowIfNull(set);
        if (mode == DataMergeMode.Rename)
        {
            var before = set.Variables.Select(v => v.Name).Concat(set.Functions.Select(f => f.Name)).ToList();
            var after = DataSourceTransfer.Merge(label, set);
            var renamed = before.Zip(after).Where(p => !string.Equals(p.First, p.Second, StringComparison.Ordinal)).Select(p => new KeyValuePair<string, string>(p.First, p.Second)).ToList();
            return new DataMergeResult(after, [], renamed);
        }

        var replaced = new List<string>();
        var rest = new DataSourceSet(
            set.Variables.Where(v => !TryReplace(label.Variables, v, v.Name, replaced)).ToList(),
            set.Functions.Where(f => !TryReplace(label.Functions, f, f.Name, replaced)).ToList());
        var restNames = rest.Variables.Select(v => v.Name).Concat(rest.Functions.Select(f => f.Name)).ToList();
        var added = DataSourceTransfer.Merge(label, rest);
        var renamedRest = restNames.Zip(added).Where(p => !string.Equals(p.First, p.Second, StringComparison.Ordinal)).Select(p => new KeyValuePair<string, string>(p.First, p.Second)).ToList();
        return new DataMergeResult(added, replaced, renamedRest);
    }

    /// <summary>Ersetzt eine gleichnamige Datenquelle derselben Art an ihrer Stelle (tiefe Kopie); true = ersetzt.</summary>
    private static bool TryReplace<T>(List<T> list, T imported, string name, List<string> replaced) where T : class
    {
        int index = list.FindIndex(x => x is not null && x.GetType() == imported.GetType() && string.Equals(NameOf(x), name, StringComparison.OrdinalIgnoreCase));
        if (index < 0) return false;
        var copy = (T)Copy(imported);
        // Schreibweise des vorhandenen Namens bleibt (Platzhalter im Etikett passen weiter)
        switch (copy)
        {
            case Variable v: v.Name = NameOf(list[index]); break;
            case DataFunction f: f.Name = NameOf(list[index]); break;
        }
        list[index] = copy;
        replaced.Add(NameOf(list[index]));
        return true;
    }

    private static string NameOf(object source) => source switch { Variable v => v.Name, DataFunction f => f.Name, _ => "" };

    private static DataModelException Invalid(string sourceName, string detail, Exception? inner)
    {
        string message = string.Format(CultureInfo.CurrentCulture, ExportStrings.Export_Data_Invalid, sourceName, detail);
        return inner is null ? new DataModelException(message) : new DataModelException(message, inner);
    }
}
