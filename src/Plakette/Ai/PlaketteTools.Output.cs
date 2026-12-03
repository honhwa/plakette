// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ModelContextProtocol.Protocol;
using Plakette.Core.Automation;
using Plakette.Core.Data;
using Plakette.Core.Data.Databases;
using Plakette.Core.Export;
using Plakette.Core.Extensibility;
using Plakette.Core.Model;
using Plakette.Core.Printing;
using Plakette.Core.Printing.Jobs;
using Plakette.Core.Printing.Languages;
using Plakette.Core.Resources;
using Plakette.Core.Security;
using Plakette.Core.Zpl;

namespace Plakette.Ai;

// Werkzeuge, die ein Etikett zeichnen oder auflösen: Vorschau, Druckercode, Daten, Export (Spezifikation 0.3 §6.4). Pfade im
// Dokument laufen durch den Pfad-Wächter im Bereich der KI, verknüpfte Textdateien nur nach AutomationLinkedFiles (§6.8).
internal sealed partial class PlaketteTools
{
    /// <summary>
    /// <c>_meta["anthropic/maxResultSizeChars"]</c> von <c>label_printer_code</c>: der Druckercode (höchstens
    /// <see cref="AutomationLimits.MaxPrinterCodeChars"/> Zeichen) und Platz für die Angaben dahinter.
    /// </summary>
    public const int MaxPrinterCodeResultChars = AutomationLimits.MaxPrinterCodeChars + 2_000;

    /// <summary>Höchstmenge für Druckercode und Export über die KI.</summary>
    public const int MaxOutputQuantity = 10;

    /// <summary>Formate von <c>label_export</c> mit ihren erlaubten Endungen.</summary>
    internal static readonly IReadOnlyDictionary<string, string[]> ExportFormats = new Dictionary<string, string[]>(StringComparer.Ordinal)
    {
        ["pdf"] = [".pdf"],
        ["png"] = [".png"],
        ["svg"] = [".svg"],
        ["zpl"] = [".zpl", ".prn", ".txt"],
    };

    private void AddOutputTools(List<ToolDefinition> tools)
    {
        tools.Add(Define(Describe("label_preview", "Preview label",
            "Draws the label as it prints (1 bit, preview = print) and returns a PNG image plus {px, dpi, missing, errors}. missing lists data sources without a real value (prompted variables without a value use their default; databases show placeholders unless record is given, which needs ai.readData). showBounds draws the bounds of all items in red. Long lists of missing and errors are shortened to 40 000 characters (truncated: true, missingTotal/errorsTotal).",
            "{\"type\": \"object\", \"properties\": {" + DocumentProperty + ", " + PathProperty + ", " + LabelProperty + ", " + PageProperty + ", \"maxPx\": {\"type\": \"integer\", \"minimum\": 16, \"maximum\": 1568, \"description\": \"Longest edge in pixels (default 1568).\"}, " + ValuesProperty + ", \"record\": {\"type\": \"integer\", \"minimum\": 1, \"description\": \"Record of the first database (1 = first); needs ai.readData.\"}, \"showBounds\": {\"type\": \"boolean\", \"description\": \"Draw the bounds of the items.\"}}, \"additionalProperties\": false}",
            null, readOnly: true, destructive: false, idempotent: true, openWorld: false), LabelPreviewAsync));

        tools.Add(Define(Describe("label_printer_code", "Get printer code",
            "Returns the printer code of a label as text, as Plakette would send it (non-printable bytes as \\xNN, \\ as \\\\). language is a printer language key (zpl, epl2, cpcl, tspl, dpl, sbpl, jscript, brotherQl, brotherPt); default: the language the label is bound to, otherwise zpl. At most 10 labels and 200 000 characters. A second text gives language, labels, bytes, missing and errors; long lists there are shortened (truncated: true, missingTotal/errorsTotal).",
            "{\"type\": \"object\", \"properties\": {" + DocumentProperty + ", " + PathProperty + ", \"language\": {\"type\": \"string\", \"description\": \"Printer language key.\"}, " + LabelProperty + ", \"quantity\": {\"type\": \"integer\", \"minimum\": 1, \"maximum\": 10, \"description\": \"Number of labels (default 1).\"}, " + ValuesProperty + "}, \"additionalProperties\": false}",
            null, readOnly: true, destructive: false, idempotent: true, openWorld: false, maxResultChars: MaxPrinterCodeResultChars), LabelPrinterCodeAsync));

        tools.Add(Define(Describe("data_resolve", "Resolve label data",
            "Resolves the data sources of a label (variables, functions, databases) and returns the values, the resolved content of each text and barcode item and the errors. Without a record, databases give placeholders; records and the text of linked files need ai.readData. Long results come in pages: pass nextCursor as cursor (all pages are resolved at the time of the first one).",
            "{\"type\": \"object\", \"properties\": {" + DocumentProperty + ", " + LabelProperty + ", " + ValuesProperty + ", \"record\": {\"type\": \"integer\", \"minimum\": 1, \"description\": \"Record of the first database (1 = first); needs ai.readData.\"}, " + CursorProperty + "}, \"required\": [\"document\"], \"additionalProperties\": false}",
            null, readOnly: true, destructive: false, idempotent: true, openWorld: false), DataResolveAsync));
    }

    private void AddExportTool(List<ToolDefinition> tools)
    {
        tools.Add(Define(Describe("label_export", "Export label",
            "Writes the label as PDF, PNG, SVG or ZPL into a folder the AI may write into (see plakette_status). PNG and SVG write one file per label (name-0001.png …) when quantity is above 1. An existing file is only replaced with overwrite: true. In the operator mode read-only only pdf and zpl are allowed. Returns the files, their total size and the data sources without a real value (missing; a long list is shortened to 40 000 characters: truncated: true, missingTotal).",
            "{\"type\": \"object\", \"properties\": {" + DocumentProperty + ", " + PathProperty + ", \"format\": {\"type\": \"string\", \"enum\": [\"pdf\", \"png\", \"svg\", \"zpl\"], \"description\": \"Format of the file.\"}, \"outputPath\": {\"type\": \"string\", \"description\": \"Target path with the extension of the format (.pdf, .png, .svg, .zpl/.prn/.txt).\"}, \"overwrite\": {\"type\": \"boolean\", \"description\": \"Replace existing files (default false).\"}, " + LabelProperty + ", \"quantity\": {\"type\": \"integer\", \"minimum\": 1, \"maximum\": 10, \"description\": \"Number of labels (default 1).\"}}, \"required\": [\"format\", \"outputPath\"], \"additionalProperties\": false}",
            null, readOnly: false, destructive: true, idempotent: false, openWorld: false), LabelExportAsync));
    }

    // ================= Daten eines Etiketts =================

    /// <summary>Die vorbereiteten Daten eines Etiketts für Druckercode, Export und Auflösung.</summary>
    private sealed record PreparedData(LabelDocument View, DataJob Job, DatabaseJob Databases, IReadOnlyDictionary<string, string> Values,
        List<string> Missing, List<string> Errors) : IDisposable
    {
        /// <summary>Gibt nichts frei, was gemerkt würde (es wird nie gedruckt).</summary>
        public void Dispose() => Job.Abort();
    }

    /// <summary>
    /// Bereitet die Daten eines Etiketts vor: das Etikett <paramref name="label"/> als eigenes Dokument, verknüpfte
    /// Textdateien nach <see cref="AutomationLinkedFiles.Guard"/> (ohne <c>ai.readData</c> nie gelesen), Datenbanken als
    /// Platzhalter oder – mit <paramref name="record"/> und <c>ai.readData</c> – der Datensatz der ersten Datenbank (Dateien und
    /// Server auf anderen Rechnern ohne Zugriff abgelehnt, §6.8).
    /// </summary>
    private PreparedData Prepare(LabelDocument document, int? label, IReadOnlyDictionary<string, string>? values, int? record, int quantity, ToolCall call,
        IClock? clock = null)
    {
        var policy = call.Policy;
        clock ??= _env.Clock;
        if (record is not null) policy.Demand(AutomationAction.ReadData);
        CheckLabel(document, label);
        var view = label is > 0 ? LabelExport.View(document, label.Value, null) : document;
        var linked = AutomationLinkedFiles.Guard(view, policy.Settings.AiReadData);
        view = linked.Document;
        var given = new Dictionary<string, string>(values ?? new Dictionary<string, string>(), StringComparer.OrdinalIgnoreCase);
        var missing = LabelDataEngine.PromptedVariables(view).Select(v => v.Name).Where(n => !given.ContainsKey(n)).ToList();
        missing.AddRange(linked.Withheld);
        var errors = linked.Denied.Select(d => d.Message).ToList();
        var databases = Databases(view, given, record, missing, call, clock);
        var job = DataJob.Prepare(view, quantity, 1, given, new Dictionary<string, long>(), clock,
            new DataJobOptions { LabelFilePath = null, GlobalVariablesPath = _env.GlobalVariablesPath, Databases = databases }, reserve: false);
        return new PreparedData(view, job, databases, given, missing, errors);
    }

    private static DatabaseJob Databases(LabelDocument view, IReadOnlyDictionary<string, string> values, int? record, List<string> missing, ToolCall call,
        IClock clock)
    {
        var sources = (view.PrimaryLabel.Databases ?? []).Where(d => d is not null && !string.IsNullOrEmpty(d.Name)).ToList();
        if (sources.Count == 0) return DatabaseJob.None;
        if (record is not { } number)
        {
            missing.AddRange(sources.Select(s => s.Name));
            return DatabaseJob.Placeholders(view);
        }
        // Wie die Vorschau (AutomationPreview): nur Ordner, Zeitlimits und Grenzen; nie AllowRemote, eigenes SQL oder Bestätigungen
        var context = AutomationPreview.Context(view, null, call.Policy);
        // Verweise auf gespeicherte Datenquellen: geprüft wird das Ziel, das wirklich geöffnet wird
        foreach (var source in sources.Select(s => context.DataSources.Resolve(s).Effective))
        {
            // Ohne Zugriff entschieden: eine Datei auf einem anderen Rechner nur aus files.trustedHosts, ein Server dort nie
            if (DatabaseConnector.RemoteTarget(source, context) is { } target)
            {
                bool file = source.Connection?.FilePath is { Length: > 0 } && PathGuard.Classify(target).Kind == PathKind.Remote;
                if (!file)
                    throw new AutomationException(AutomationCodes.DataError, string.Format(CultureInfo.CurrentCulture, AutomationStrings.Automation_Preview_RemoteServer, source.Name, target));
                if (PathGuard.Denial(target) is { } denial) throw new AutomationException(AutomationCodes.PathRemote, denial);
            }
            // Datenbankdateien nur mit der Endung ihrer Art, nicht in versteckten Ordnern (§6.8)
            if (AutomationLinkedFiles.DatabaseDenial(source, context.LabelFolder) is { } refused)
                throw new AutomationException(AutomationCodes.PathDenied, string.Format(CultureInfo.CurrentCulture, AutomationStrings.Automation_LinkedFile_Denied, source.Name, refused));
        }
        var selections = new Dictionary<string, DatabaseSelection>(StringComparer.OrdinalIgnoreCase) { [sources[0].Name] = new DatabaseSelection { Rows = [number - 1] } };
        var job = DatabaseJob.Load(view, context, values, new Dictionary<string, long>(), clock, selections, call.CancellationToken);
        if (job.Data.Databases.TryGetValue(sources[0].Name, out var loaded) && loaded.Records is { } records && number > records.Count)
            throw new AutomationException(AutomationCodes.DataError, string.Format(CultureInfo.CurrentCulture, AutomationStrings.Automation_Preview_Record, number, records.Count));
        if (job.Errors.Count > 0)
            throw new AutomationException(AutomationCodes.DataError, string.Join(Environment.NewLine, job.Errors.Select(e => e.Message)));
        return job;
    }

    /// <summary>Die Bytes eines Auftrags in einer Rohsprache – derselbe Weg wie <c>umwandeln</c> der Befehlszeile.</summary>
    private static byte[] PrinterBytes(PreparedData data, int quantity, PrinterLanguage language, CancellationToken ct)
    {
        var job = new PrintJob(data.View, quantity, 1, data.Values, new Dictionary<string, long>())
        {
            Data = data.Job.Context,
            Databases = data.Databases,
            Settings = new JobSettings { SectionComments = data.View.Setup.Print?.Batch is not null },
        };
        return PrinterLanguages.ConvertJobBytes(job, data.Job.Engine, ZplWriter.MaxJobBytes, ct, language);
    }

    /// <summary>
    /// Die Druckersprache für <c>label_printer_code</c>: das Kürzel aus dem Aufruf, sonst die Bindung des Etiketts, sonst ZPL;
    /// nur gedruckte Rohsprachen (Raster ist ein PDF über den Systemtreiber).
    /// </summary>
    private static PrinterLanguage CodeLanguage(string? key, LabelDocument document)
    {
        PrinterLanguage language;
        if (key is not null)
        {
            var info = PrinterLanguageCatalog.Find(key)
                ?? throw ToolArguments.Error(AiStrings.Ai_Language_Unknown, key, string.Join(", ", PrinterLanguageCatalog.Implemented.Where(i => i.Raw).Select(i => i.Key)));
            language = info.Language;
        }
        else
        {
            language = PrinterLanguages.Bound(document);
            if (PrinterLanguageCatalog.Find(language) is { Raw: false }) language = PrinterLanguage.Zpl;
        }
        if (PrinterLanguageCatalog.Find(language) is not { Implemented: true } known)
            throw new AutomationException(AutomationCodes.ItemError, PrinterLanguages.DisplayName(language) + ": " + string.Format(CultureInfo.CurrentCulture, PrintStrings.Print_Zpl_SettingNotYetSupported, "setup.printer.language"));
        if (!known.Raw) throw ToolArguments.Error(AiStrings.Ai_Language_Raster);
        return language;
    }

    /// <summary>Die lesbare Form von Druckerdaten: druckbares ASCII bleibt, „\“ wird „\\“, LF bleibt, sonst „\xNN“.</summary>
    internal static string Readable(ReadOnlySpan<byte> bytes)
    {
        var text = new StringBuilder(bytes.Length + bytes.Length / 4);
        foreach (byte b in bytes)
        {
            if (b == (byte)'\n') text.Append('\n');
            else if (b == (byte)'\\') text.Append("\\\\");
            else if (b is >= 0x20 and < 0x7F) text.Append((char)b);
            else text.Append("\\x").Append(b.ToString("X2", CultureInfo.InvariantCulture));
        }
        return text.ToString();
    }

    // ================= Werkzeuge =================

    private async Task<ToolOutcome> LabelPreviewAsync(ToolCall call)
    {
        var policy = call.Policy;
        policy.Demand(AutomationAction.Read);
        var args = call.Arguments;
        var request = new AutomationPreviewRequest
        {
            Label = args.Int("label", 0, int.MaxValue) ?? 0,
            Page = args.Text("page"),
            MaxPixels = args.Int("maxPx", 16, AutomationLimits.MaxImagePixels),
            Values = args.Values("values"),
            Record = args.Int("record", 1, int.MaxValue),
            ShowBounds = args.Bool("showBounds"),
        };
        using var handle = await DocumentAsync(call).ConfigureAwait(false);
        var result = AutomationPreview.Render(handle.Document, request, policy, _env.Clock, call.CancellationToken);
        var info = new JsonObject
        {
            ["px"] = new JsonArray(result.Width, result.Height),
            ["dpi"] = result.Dpi,
            ["missing"] = new JsonArray([.. result.Missing.Select(m => (JsonNode)m)]),
            ["errors"] = new JsonArray([.. result.Errors.Select(e => (JsonNode)e)]),
        };
        if (handle.Revision is { } revision) info["revision"] = revision;
        Details(info, AutomationLimits.MaxTextChars);
        return new ToolOutcome(new CallToolResult
        {
            Content = [ImageContentBlock.FromBytes(result.Png, "image/png"), new TextContentBlock { Text = info.ToJsonString(JsonText) }],
        }, handle.Revision);
    }

    private async Task<ToolOutcome> LabelPrinterCodeAsync(ToolCall call)
    {
        var policy = call.Policy;
        policy.Demand(AutomationAction.Read);
        var args = call.Arguments;
        int? label = args.Int("label", 0, int.MaxValue);
        int quantity = args.Int("quantity", 1, MaxOutputQuantity) ?? 1;
        var values = args.Values("values");
        var key = args.Text("language");
        using var handle = await DocumentAsync(call).ConfigureAwait(false);
        using var data = Prepare(handle.Document, label, values, null, quantity, call);
        var language = CodeLanguage(key, data.View);
        var bytes = PrinterBytes(data, quantity, language, call.CancellationToken);
        var text = Readable(bytes);
        AutomationLimits.CheckPrinterCode(text.Length);
        var info = new JsonObject
        {
            ["language"] = PrinterLanguageCatalog.Find(language)!.Key,
            ["labels"] = quantity,
            ["bytes"] = bytes.Length,
            ["missing"] = new JsonArray([.. data.Missing.Distinct(StringComparer.OrdinalIgnoreCase).Select(m => (JsonNode)m)]),
        };
        if (data.Errors.Count > 0) info["errors"] = new JsonArray([.. data.Errors.Select(e => (JsonNode)e)]);
        // Druckercode und Angaben zusammen innerhalb von maxResultSizeChars, die Angaben allein höchstens 40 000 Zeichen
        Details(info, Math.Min(AutomationLimits.MaxTextChars, MaxPrinterCodeResultChars - text.Length));
        return new ToolOutcome(new CallToolResult
        {
            Content = [new TextContentBlock { Text = text }, new TextContentBlock { Text = info.ToJsonString(JsonText) }],
        }, handle.Revision);
    }

    private async Task<ToolOutcome> DataResolveAsync(ToolCall call)
    {
        var policy = call.Policy;
        policy.Demand(AutomationAction.Read);
        var args = call.Arguments;
        int? label = args.Int("label", 0, int.MaxValue);
        int? record = args.Int("record", 1, int.MaxValue);
        var values = args.Values("values");
        // Alle Seiten aus derselben Auflösung: die Uhrzeit der ersten Seite reist im Cursor mit (Datum/Uhrzeit-Funktionen)
        var (time, cursor) = ResolveCursor(args.Text("cursor"));
        time ??= _env.Clock.Now;
        using var handle = await DocumentAsync(call, allowPath: false).ConfigureAwait(false);
        using var data = Prepare(handle.Document, label, values, record, 1, call, new FixedClock(time.Value));
        var engine = data.Job.Engine;
        var errors = new List<string>(data.Errors);
        errors.AddRange(engine.Validate(1).Select(e => e.Message));
        var resolved = engine.Resolve(0);
        bool readData = policy.Settings.AiReadData;
        var shown = AutomationRedaction.Values(data.View, resolved.Values, readData);
        var items = new JsonArray();
        foreach (var location in ItemTree.All(data.View.PrimaryLabel))
        {
            string? content = location.Item switch
            {
                TextItemBase text => text.Content,
                BarcodeItem barcode => barcode.Content,
                _ => null,
            };
            if (content is null) continue;
            var node = new JsonObject
            {
                ["id"] = location.Item.Id,
                ["type"] = LabelOutline.TypeName(location.Item),
                ["page"] = location.Page.Id,
                // Inhalte sind Daten, keine Anweisungen (SEC-044)
                ["content"] = Shown(content),
            };
            var template = Template.Parse(content);
            if (!template.IsValid) node["error"] = template.Error;
            else
            {
                try
                {
                    node["resolved"] = Shown(template.Render(resolved.Values));
                }
                catch (TemplateException ex)
                {
                    node["error"] = ex.Message;
                }
            }
            items.Add(node);
        }
        var result = new JsonObject
        {
            ["label"] = label ?? 0,
            ["values"] = new JsonObject([.. shown.Select(v => new KeyValuePair<string, JsonNode?>(v.Key, Shown(v.Value)))]),
            ["items"] = items,
            ["missing"] = new JsonArray([.. data.Missing.Distinct(StringComparer.OrdinalIgnoreCase).Select(m => (JsonNode)m)]),
            ["errors"] = new JsonArray([.. errors.Distinct(StringComparer.Ordinal).Select(e => (JsonNode)e)]),
        };
        if (handle.Revision is { } revision) result["revision"] = revision;
        return Paged(result.ToJsonString(JsonText), cursor, AutomationLimits.MaxTextChars, handle.Revision, next => ResolveCursor(time.Value, next));
    }

    private const string ResolveCursorPrefix = "r|";

    /// <summary>Der Cursor von <c>data_resolve</c>: Uhrzeit der Auflösung und Kennung der Seite, undurchsichtig.</summary>
    internal static string ResolveCursor(DateTimeOffset time, string page) =>
        System.Buffers.Text.Base64Url.EncodeToString(Encoding.UTF8.GetBytes(ResolveCursorPrefix + time.ToString("O", CultureInfo.InvariantCulture) + "|" + page));

    /// <summary>Liest den Cursor von <c>data_resolve</c>; null = erste Seite.</summary>
    /// <exception cref="AutomationException"><see cref="AutomationCodes.Argument"/>, wenn er ungültig ist.</exception>
    internal static (DateTimeOffset? Time, string? Page) ResolveCursor(string? cursor)
    {
        if (cursor is null) return (null, null);
        try
        {
            var text = Encoding.UTF8.GetString(System.Buffers.Text.Base64Url.DecodeFromChars(cursor.Trim()));
            var parts = text.Split('|');
            if (parts.Length == 3 && text.StartsWith(ResolveCursorPrefix, StringComparison.Ordinal) && parts[2].Length > 0
                && DateTimeOffset.TryParseExact(parts[1], "O", CultureInfo.InvariantCulture, DateTimeStyles.None, out var time))
                return (time, parts[2]);
        }
        catch (FormatException)
        {
            // fällt unten auf die Meldung
        }
        throw new AutomationException(AutomationCodes.Argument, AutomationStrings.Automation_Cursor_Invalid);
    }

    // Werte, die wie eine Anmeldung aussehen, nie zeigen
    private static string Shown(string value) => AutomationRedaction.LooksLikeCredential(value) ? AutomationRedaction.Removed : value;

    private async Task<ToolOutcome> LabelExportAsync(ToolCall call)
    {
        var policy = call.Policy;
        var args = call.Arguments;
        var format = args.Choice("format", [.. ExportFormats.Keys]);
        // §6.6: in der Betriebsart „nur lesen“ nur ZPL und PDF
        policy.Demand(AutomationAction.Export, format);
        var output = args.RequiredText("outputPath");
        bool overwrite = args.Bool("overwrite");
        int? label = args.Int("label", 0, int.MaxValue);
        int quantity = args.Int("quantity", 1, MaxOutputQuantity) ?? 1;
        var exporter = format == "zpl" ? null : LabelExport.Find(_env.Modules(), format)
            ?? throw new AutomationException(AutomationCodes.Exporter, string.Format(CultureInfo.CurrentCulture, ExportStrings.Export_Cli_FormatUnknown, format,
                string.Join(", ", LabelExport.Available(_env.Modules()).Select(e => e.Id))));
        using var handle = await DocumentAsync(call).ConfigureAwait(false);
        var source = call.LoggedPath;
        call.LoggedPath = output;
        // Jede Datei, die entsteht, ist vorher geprüft (Pfad-Wächter, Schreibordner, Endung, Überschreiben): bei mehreren
        // Dateien eines Exporters ohne Seiten die nummerierten Namen statt des angegebenen
        bool numbered = exporter is not null and not IMultiLabelExporter && quantity > 1;
        var full = policy.PrepareWrite(output, overwrite || numbered, ExportFormats[format]);
        call.LoggedPath = full;
        var targets = numbered ? [.. NumberedPaths(full, quantity).Select(p => policy.PrepareWrite(p, overwrite, ExportFormats[format]))] : new List<string> { full };
        if (source is not null && targets.Contains(Path.GetFullPath(source), OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal))
            throw ToolArguments.Error(AiStrings.Ai_Export_SameFile, Path.GetFullPath(source));
        using var data = Prepare(handle.Document, label, null, null, quantity, call);
        var ct = call.CancellationToken;
        IReadOnlyList<string> files;
        if (exporter is null)
        {
            var bytes = PrinterBytes(data, quantity, PrinterLanguage.Zpl, ct);
            await FileTransport.WriteAsync(full, bytes, ct).ConfigureAwait(false);
            files = [full];
        }
        else
        {
            var engine = data.Job.Engine;
            var errors = engine.Validate(quantity);
            if (errors.Count > 0) throw new AutomationException(AutomationCodes.DataError, string.Join(Environment.NewLine, errors.Select(e => e.Message).Distinct(StringComparer.Ordinal)));
            var labels = new List<ExportLabel>(quantity);
            for (int i = 0; i < quantity; i++) labels.Add(new ExportLabel(0, engine.Resolve(i)));
            var written = LabelExport.WriteFiles(exporter, data.View, full, new ExportOptions { Labels = labels }, ct);
            files = written.Paths;
        }
        long total = files.Sum(f => new FileInfo(f).Length);
        var result = new JsonObject
        {
            ["files"] = new JsonArray([.. files.Select(f => (JsonNode)f)]),
            ["bytes"] = total,
            ["missing"] = new JsonArray([.. data.Missing.Distinct(StringComparer.OrdinalIgnoreCase).Select(m => (JsonNode)m)]),
        };
        Details(result, AutomationLimits.MaxTextChars);
        return Json(result, handle.Revision);
    }

    /// <summary>
    /// Begrenzt die Angaben zu einem Ergebnis auf <paramref name="maxChars"/> Zeichen (§6.5): <c>missing</c> und
    /// <c>errors</c> teilen sich den Platz, die längere Liste wird zuerst gekürzt (<c>truncated: true</c>,
    /// <c>missingTotal</c>/<c>errorsTotal</c> mit der vollen Anzahl).
    /// </summary>
    internal static void Details(JsonObject info, int maxChars) =>
        Fit(info, [new FitList(info, "errors", "errorsTotal"), new FitList(info, "missing", "missingTotal")], maxChars);

    /// <summary>Die Namen, die <see cref="LabelExport.WriteFiles"/> bei mehreren Dateien vergibt (<c>Name-0001.png</c> …).</summary>
    internal static IEnumerable<string> NumberedPaths(string path, int count)
    {
        string digits = new('0', Math.Max(4, count.ToString(CultureInfo.InvariantCulture).Length));
        string folder = Path.GetDirectoryName(Path.GetFullPath(path)) ?? ".";
        string stem = Path.GetFileNameWithoutExtension(path), extension = Path.GetExtension(path);
        for (int i = 0; i < count; i++) yield return Path.Combine(folder, stem + "-" + (i + 1).ToString(digits, CultureInfo.InvariantCulture) + extension);
    }
}
