// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Plakette.Core.Data;
using Plakette.Core.Format;
using Plakette.Core.Model;
using Plakette.Core.Printing;
using Plakette.Core.Printing.Jobs;
using Plakette.Core.Rendering;
using Plakette.Core.Resources;

namespace Plakette.Core.Zpl;

// B10: Auftrag – Planung der Formate, Kopf des Formats (Druckmodus, Schneidwerk, Korrekturen), eigene ZPL, mehrere
// Etiketten je Format, Rückseite, Kopf/Fuß, variable Länge, Store/Recall
public static partial class ZplWriter
{
    /// <summary>Größte Länge eines Formatnamens im Drucker (ohne Laufwerk und Endung).</summary>
    public const int MaxFormatNameLength = 16;

    /// <summary>Größte Nummer eines Felds (<c>^FN</c>).</summary>
    private const int MaxFieldNumber = 9999;

    /// <summary>Erste Feldnummer für gelesene RFID-Daten (Read &amp; Print).</summary>
    private const int ReadFieldBase = 9000;

    /// <summary>Kleinster und größter Wert von <c>^LT</c> in Punkten.</summary>
    private const int MaxLabelTopDots = 120;

    /// <summary>Kleinster und größter Wert von <c>^LS</c> in Punkten.</summary>
    private const int MaxLabelShiftDots = 9999;

    /// <summary>
    /// Der Auftrag nach Plan: ein Format je Gruppe gleicher Etiketten (bzw. das gespeicherte Format bei Store). Mit
    /// <paramref name="profile"/> (Spezifikation 0.3 §4.2, §4.4) kommen danach die Profilwarnungen nach
    /// <paramref name="warnings"/>; ohne Profil bleibt alles wie in 0.2.
    /// </summary>
    private static byte[] WritePlannedJob(PrintJob job, LabelDataEngine engine, long maxBytes, CancellationToken ct, Action<int>? beforeBlock,
        Devices.Profiles.PrinterProfile? profile = null, ICollection<Devices.Profiles.PrintWarning>? warnings = null)
    {
        if (profile is null) return WritePlannedJobCore(job, engine, maxBytes, ct, beforeBlock);
        // C5 (§4.4): ausgelassene Einstellungen nicht senden, komprimierte Grafik nur, wenn das Profil sie kann; das Etikett
        // des Benutzers bleibt unverändert (Kopie). Mit Befehlsprüfung merkt der Erzeuger, welches Objekt welche Bytes schrieb.
        // Die Warnung zur Kompression kommt nur, wenn der Auftrag wirklich eine Grafik eines Objekts enthält – im Feld (^GF)
        // oder beim Store mit „Grafiken ablegen“ als eigene Datei (~DG) vor dem Format.
        var original = job.Document;
        var prepared = Devices.Profiles.EmulationCommandCheck.Prepare(original, profile, graphics: true, out var compression);
        if (!ReferenceEquals(prepared, original)) job = job with { Document = prepared };
        var spans = warnings is not null && profile.Notes is not null ? new List<(string Id, long Start, int Length)>() : null;
        var bytes = WritePlannedJobCore(job, engine, maxBytes, ct, beforeBlock, spans, out bool storedGraphic);
        CheckProfile(original, bytes, profile, warnings, spans, compression, storedGraphic);
        return bytes;
    }

    /// <summary>
    /// Spezifikation 0.3 §4.4: Warnungen zum Profil eines Auftrags – ausgelassene Einstellungen (<c>print.profileOmitted</c>),
    /// dann je nach Befehlsliste des Herstellers die Prüfung der erzeugten Bytes (<see cref="CheckProfileCommands"/>) bzw.
    /// eine Warnung <c>print.profileUnchecked</c> (Profil mit Hinweisen, aber ohne vollständige Befehlsliste).
    /// </summary>
    /// <param name="storedGraphic">Eine Grafik eines Objekts liegt als eigene Datei vor dem gespeicherten Format (Store mit „Grafiken ablegen“).</param>
    private static void CheckProfile(LabelDocument document, byte[] bytes, Devices.Profiles.PrinterProfile profile, ICollection<Devices.Profiles.PrintWarning>? warnings,
        IReadOnlyList<(string Id, long Start, int Length)>? spans = null, Devices.Profiles.PrintWarning? compression = null, bool storedGraphic = false)
    {
        if (warnings is null) return;
        foreach (var warning in Devices.Profiles.ProfileWarnings.Omitted(document, profile)) warnings.Add(warning);
        if (profile.Notes is not { } notes) return;
        if (notes.SupportedZplCommands is null) warnings.Add(Devices.Profiles.ProfileWarnings.UncheckedWarning());
        // Mit Befehlsliste gegen die Liste; ohne nur die Befehle abgeschalteter Fähigkeiten (RFID, Druckerzähler)
        CheckProfileCommands(document, bytes, profile, warnings, spans, compression, storedGraphic);
    }

    /// <summary>
    /// Spezifikation 0.3 §4.4: prüft die erzeugten Bytes gegen die öffentliche Befehlsliste einer ZPL-Emulation
    /// (<see cref="Devices.Profiles.ProfileNotes.SupportedZplCommands"/>); jeder Befehl außerhalb der Liste wird eine Warnung
    /// <c>print.profileOmitted</c> mit Befehl und betroffener Einstellung bzw. betroffenem Objekt (C5,
    /// <see cref="Devices.Profiles.EmulationCommandCheck"/>), ebenso Befehle abgeschalteter Fähigkeiten und bekannte
    /// Einschränkungen einzelner Befehle; <paramref name="compression"/> (abgeschaltete Kompression) nur, wenn der Auftrag
    /// eine Grafik eines Objekts enthält (im Feld oder nach <paramref name="storedGraphic"/> abgelegt). Jede Warnung kommt einmal.
    /// </summary>
    private static void CheckProfileCommands(LabelDocument document, byte[] bytes, Devices.Profiles.PrinterProfile profile,
        ICollection<Devices.Profiles.PrintWarning> warnings, IReadOnlyList<(string Id, long Start, int Length)>? spans,
        Devices.Profiles.PrintWarning? compression, bool storedGraphic)
    {
        foreach (var warning in Devices.Profiles.EmulationCommandCheck.Check(document, bytes, profile, spans, compression, storedGraphic))
            if (!warnings.Contains(warning)) warnings.Add(warning);
    }

    /// <summary>Der Auftrag nach Plan wie in 0.2 (ohne Profil).</summary>
    private static byte[] WritePlannedJobCore(PrintJob job, LabelDataEngine engine, long maxBytes, CancellationToken ct, Action<int>? beforeBlock) =>
        WritePlannedJobCore(job, engine, maxBytes, ct, beforeBlock, spans: null, out _);

    /// <summary>
    /// Der Auftrag nach Plan wie in 0.2. Mit <paramref name="spans"/> merkt der Erzeuger die Lage der Felder je Objekt (wie
    /// die Live-ZPL-Ansicht) – die Bytes bleiben gleich.
    /// </summary>
    /// <param name="storedGraphic">
    /// Nur mit <paramref name="spans"/>: der Store hat eine Grafik (<c>^GFA</c>) aus dem Feld eines Objekts als eigene Datei
    /// (<c>~DG</c>) vor das Format gelegt – im Format steht dann nur ihr Abruf <c>^XG</c>.
    /// </param>
    private static byte[] WritePlannedJobCore(PrintJob job, LabelDataEngine engine, long maxBytes, CancellationToken ct, Action<int>? beforeBlock,
        List<(string Id, long Start, int Length)>? spans, out bool storedGraphic)
    {
        storedGraphic = false;
        var settings = job.Settings ?? JobSettings.Default;
        var writer = new BlockWriter(job.Document, settings) { Spans = spans };
        CheckPages(job.Document);
        var output = new ZplOutput(maxBytes);
        if (writer.Storing)
        {
            beforeBlock?.Invoke(0);
            ct.ThrowIfCancellationRequested();
            writer.WriteStore(engine.Resolve(0), output);
            storedGraphic = writer.StoredObjectGraphic;
            return output.ToArray();
        }
        long? unlimited = settings.Mode == QuantityMode.Unlimited && !engine.DependsOnIndex && job.Databases is not { DrivesQuantity: true }
            ? MaxPrintQuantity : null;
        var plan = JobPlanner.Plan(job.Document, engine, job.Quantity, job.Copies, settings, unlimited);
        var cache = new JobPlanner.ValueCache(engine);
        int block = 0;
        foreach (var run in plan.Formats)
        {
            beforeBlock?.Invoke(block++);
            ct.ThrowIfCancellationRequested();
            writer.WriteFormat(run, plan, cache, job.Copies, output);
        }
        ct.ThrowIfCancellationRequested();
        return output.ToArray();
    }

    /// <summary>
    /// Seiten, die der Auftrag braucht: Rückseite bei Duplex, Kopf oder Fuß bei Stapeldruck (nur für den ganzen Auftrag –
    /// die Prüfung einzelner Objekte schreibt sie mit derselben Einrichtung ohne Seiten).
    /// </summary>
    private static void CheckPages(LabelDocument document)
    {
        var label = document.PrimaryLabel;
        var print = label.Setup.Print ?? new PrintOptions();
        var errors = new List<DataError>();
        if (label.FindPage(PageRole.Body, PageSide.Back) is null && print.Duplex != DuplexMode.None)
            errors.Add(new DataError(null, null, JobStrings.Job_Check_NoBackPage));
        if (print.Batch is not null && label.FindPage(PageRole.Header, PageSide.Front) is null && label.FindPage(PageRole.Footer, PageSide.Front) is null)
            errors.Add(new DataError(null, null, JobStrings.Job_Check_NoBatchPages));
        if (errors.Count > 0) throw new ZplException(errors);
    }

    /// <summary>Gültiger Name eines Formats im Drucker: A–Z, 0–9, _ und -, 1 … 16 Zeichen.</summary>
    public static bool IsValidFormatName(string? name) =>
        name is { Length: > 0 and <= MaxFormatNameLength } && name.All(c => c is (>= 'A' and <= 'Z') or (>= '0' and <= '9') or '_' or '-');

    /// <summary>Ein Formatname aus einem beliebigen Text (Großbuchstaben, erlaubte Zeichen, höchstens 16); leer = „LABEL“.</summary>
    public static string SuggestFormatName(string? text)
    {
        var sb = new StringBuilder();
        foreach (char c in (text ?? "").ToUpperInvariant())
        {
            if (sb.Length == MaxFormatNameLength) break;
            if (c is (>= 'A' and <= 'Z') or (>= '0' and <= '9') or '_' or '-') sb.Append(c);
            else if (c is ' ' or '.') sb.Append('_');
        }
        return sb.Length == 0 ? "LABEL" : sb.ToString();
    }

    /// <summary>Laufwerksbuchstabe eines Speicherorts (<c>R:</c>, <c>E:</c>, <c>B:</c>).</summary>
    public static char Drive(PrinterStorage storage) => storage switch
    {
        PrinterStorage.Flash => 'E',
        PrinterStorage.Card => 'B',
        _ => 'R',
    };

    /// <summary>Buchstabe von <c>^MM</c> zum Druckmodus.</summary>
    internal static char PrintModeLetter(PrintMode mode) => mode switch
    {
        PrintMode.PeelOff => 'P',
        PrintMode.Cutter => 'C',
        PrintMode.DelayedCut => 'D',
        PrintMode.Rewind => 'R',
        PrintMode.Applicator => 'A',
        PrintMode.Kiosk => 'K',
        _ => 'T',
    };

    /// <summary>Felddaten <c>^FD…^FS</c> samt vorangehendem <c>^FH</c> (mit seinem Kennzeichen, auch in der Zeile davor).</summary>
    [GeneratedRegex(@"(\^FH(?<ind>[^\^\n])\n?)?\^FD(?<data>[^\^]*)\^FS", RegexOptions.CultureInvariant)]
    private static partial Regex FieldData();

    private sealed partial class BlockWriter
    {
        private readonly JobSettings _settings = JobSettings.Default;
        private JobGeometry _geometry = null!;
        private StoreMode _store;
        private string _formatPath = "";
        private string _recallPath = "";
        private RecallSettings _recall = new();

        /// <summary>Feldnummern der variablen Objekte (Store/Recall): Kennung → erste Nummer.</summary>
        private readonly Dictionary<string, int> _fieldNumbers = new(StringComparer.Ordinal);

        /// <summary>Werte der variablen Felder des Formats, das gerade geschrieben wird (Recall).</summary>
        private readonly List<(int Number, char Indicator, string Data)> _recallValues = [];

        /// <summary>Speichert der Auftrag das Format im Drucker (Store), statt zu drucken?</summary>
        public bool Storing => _store == StoreMode.Store;

        /// <summary>Prüft, was der Auftrag zusammen nicht kann, und legt Store/Recall fest.</summary>
        private void PrepareJob()
        {
            var label = _document.PrimaryLabel;
            var setup = label.Setup;
            var print = setup.Print ?? new PrintOptions();
            _geometry = JobGeometry.For(setup);
            _geometry.Check();
            var errors = new List<DataError>();
            void Add(string message) => errors.Add(new DataError(null, null, message));

            if (setup.VariableLength is not null && _geometry.IsLayout) Add(JobStrings.Job_Check_VariableLengthLayout);
            if (setup.VariableLength is not null && print.Batch is not null) Add(JobStrings.Job_Check_VariableLengthBatch);
            if (print.Batch is not null && _geometry.IsLayout) Add(JobStrings.Job_Check_BatchLayout);
            if (setup.Cutter is not null && setup.PrintMode is { } mode && mode is not (PrintMode.Cutter or PrintMode.DelayedCut or PrintMode.Kiosk))
                Add(string.Format(CultureInfo.CurrentCulture, JobStrings.Job_Check_CutterMode, mode));
            if (setup.Cutter is { Mode: CutMode.OnVariableChange or CutMode.VariableQuantity, VariableName: null or "" })
                Add(JobStrings.Job_Check_CutterVariable);
            if (print.Batch is { Mode: BatchMode.OnVariableChange or BatchMode.VariableQuantity, VariableName: null or "" })
                Add(JobStrings.Job_Check_BatchVariable);
            if (setup.TopShiftMm is { } top && Math.Abs(Units.ToDots(top, _dpi)) > MaxLabelTopDots)
                Add(string.Format(CultureInfo.CurrentCulture, JobStrings.Job_Check_TopShift, top, MaxLabelTopDots));
            if (setup.LeftShiftMm is { } left && Math.Abs(Units.ToDots(left, _dpi)) > MaxLabelShiftDots)
                Add(string.Format(CultureInfo.CurrentCulture, JobStrings.Job_Check_LeftShift, left));

            // Store/Recall: aus dem Auftrag, sonst Recall aus dem Etikett
            _recall = print.Recall ?? new RecallSettings();
            _store = _settings.Store != StoreMode.None ? _settings.Store : print.Recall is not null ? StoreMode.Recall : StoreMode.None;
            if (_store != StoreMode.None)
            {
                var storage = _settings.Storage ?? _recall.Storage;
                string name = _settings.FormatName ?? (_recall.Name.Length > 0 ? _recall.Name : SuggestFormatName(label.Name));
                name = name.Trim().ToUpperInvariant();
                if (name.EndsWith(".ZPL", StringComparison.Ordinal)) name = name[..^4];
                if (!IsValidFormatName(name)) Add(string.Format(CultureInfo.CurrentCulture, JobStrings.Job_Store_NameInvalid, name, MaxFormatNameLength));
                _formatPath = Invariant($"{Drive(storage)}:{name}.ZPL");
                _recallPath = Invariant($"{Drive(_settings.Storage ?? _recall.RecallStorage ?? storage)}:{name}.ZPL");
                if (_geometry.IsLayout || setup.VariableLength is not null || print.Batch is not null || print.Duplex != DuplexMode.None)
                    Add(JobStrings.Job_Store_NotWithLayout);
                NumberFields(label, errors);
            }
            if (errors.Count > 0) throw new ZplException(errors);
        }

        /// <summary>Vergibt die Feldnummern der variablen Objekte in der Reihenfolge des Objektbaums (gleich bei Store und Recall).</summary>
        private void NumberFields(LabelDefinition label, List<DataError> errors)
        {
            int next = 1;
            foreach (var item in ItemTree.Flatten(label.MainPage.Items))
            {
                if (!IsVariable(item)) continue;
                if (item.Condition is not null)
                {
                    errors.Add(new DataError(null, item.Id, string.Format(CultureInfo.CurrentCulture, JobStrings.Job_Store_Condition, DisplayName(item))));
                    continue;
                }
                _fieldNumbers[item.Id ?? ""] = next;
                next += 10;
                if (next > ReadFieldBase)
                {
                    errors.Add(new DataError(null, null, JobStrings.Job_Store_TooManyFields));
                    return;
                }
            }
            if ((label.MainPage.Layers ?? []).Any(l => l?.PrintCondition is not null))
                errors.Add(new DataError(null, null, JobStrings.Job_Store_LayerCondition));
        }

        /// <summary>Verwendet ein Objekt Datenquellen (Inhalt mit Platzhaltern)?</summary>
        private static bool IsVariable(LabelItem item) =>
            LabelValidator.ItemContents(item).Any(c => Template.Parse(c).HasPlaceholders);

        private static string DisplayName(LabelItem item) => string.IsNullOrWhiteSpace(item.Name) ? item.Id ?? "" : item.Name;

        // ================= Kopf des Formats =================

        /// <summary>
        /// Der Kopf eines Formats: <c>~SD</c>, <c>^XA</c>, <c>^CI28</c>, <c>^PW</c>, <c>^LL</c>, <c>^LH</c>, <c>^MN</c>,
        /// <c>^PO</c>, <c>^PR</c> (wie Plakette 0.1), dann Druckmodus bzw. Schneidwerk <c>^MM</c>, Druckkorrektur
        /// <c>^LT</c>/<c>^LS</c> und die eigenen Befehle vor dem Etikett. <paramref name="back"/>: Rückseite (mit
        /// „Rückseite drehen“ um 180° gedreht).
        /// </summary>
        private string Header(int widthDots, int lengthDots, bool back)
        {
            var setup = _document.Setup;
            var sb = new StringBuilder();
            if (setup.Darkness is { } darkness) sb.Append(Invariant($"~SD{darkness:00}\n"));
            sb.Append("^XA\n");
            sb.Append(HeaderBody(widthDots, lengthDots, back));
            return sb.ToString();
        }

        /// <summary>Der Kopf ohne <c>~SD</c> und <c>^XA</c> (für gespeicherte Formate).</summary>
        private string HeaderBody(int widthDots, int lengthDots, bool back)
        {
            var setup = _document.Setup;
            var sb = new StringBuilder();
            sb.Append("^CI28\n");
            sb.Append(Invariant($"^PW{widthDots}\n"));
            sb.Append(Invariant($"^LL{lengthDots}\n"));
            sb.Append(Invariant($"^LH{Units.ToDots(setup.OffsetXMm, _dpi)},{Units.ToDots(setup.OffsetYMm, _dpi)}\n"));
            sb.Append(setup.Media switch
            {
                MediaType.Continuous => "^MNN\n",
                MediaType.BlackMark => "^MNM\n",
                _ => "^MNY\n",
            });
            bool rotate = setup.Rotate180 ^ (back && setup.Print?.RotateBack == true);
            sb.Append(rotate ? "^POI\n" : "^PON\n");
            if (setup.SpeedIps is { } speed) sb.Append(Invariant($"^PR{speed}\n"));
            // Schneidwerk: Schneiden (bzw. verzögert/Kiosk, wenn so gewählt); sonst der gewählte Druckmodus
            if (setup.Cutter is not null)
                sb.Append(Invariant($"^MM{(setup.PrintMode is PrintMode.DelayedCut or PrintMode.Kiosk ? PrintModeLetter(setup.PrintMode.Value) : 'C')}\n"));
            else if (setup.PrintMode is { } mode) sb.Append(Invariant($"^MM{PrintModeLetter(mode)}\n"));
            if (setup.TopShiftMm is { } top) sb.Append(Invariant($"^LT{Units.ToDots(top, _dpi)}\n"));
            if (setup.LeftShiftMm is { } left) sb.Append(Invariant($"^LS{Units.ToDots(left, _dpi)}\n"));
            AppendCustom(sb, setup.ZplBefore);
            return sb.ToString();
        }

        /// <summary>Eigene Befehle unverändert (Zeilenenden als <c>\n</c>, eine Zeile am Ende); ausgeschaltet bzw. leer = nichts.</summary>
        private static void AppendCustom(StringBuilder sb, CustomCode? code)
        {
            if (code is not { Enabled: true } || string.IsNullOrWhiteSpace(code.Code)) return;
            string text = code.Code.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
            sb.Append(text);
            if (!text.EndsWith('\n')) sb.Append('\n');
        }

        private static string Custom(CustomCode? code)
        {
            var sb = new StringBuilder();
            AppendCustom(sb, code);
            return sb.ToString();
        }

        // ================= Formate =================

        /// <summary>Ein Etikett allein (<see cref="ZplWriter.Write(LabelDocument, ResolvedLabel, int)"/>).</summary>
        public void WriteSingle(ResolvedLabel data, int copies, ZplOutput output)
        {
            var breaks = JobPlanner.BreakKindOf(_document.Setup, _document.Setup.Print ?? new PrintOptions());
            // Schneiden nach dem letzten Etikett
            var run = new FormatRun(FormatPart.Body, [new PlannedCell(0, 0, 0)], copies, breaks == BreakKind.Cut ? copies : 0);
            var plan = new JobPlan([run], breaks, 1);
            WriteFormat(run, plan, _ => data, copies, output);
        }

        /// <summary>Schreibt ein geplantes Format mit Menge, Schnitt bzw. Pause.</summary>
        public void WriteFormat(FormatRun run, JobPlan plan, JobPlanner.ValueCache cache, int copies, ZplOutput output) =>
            WriteFormat(run, plan, cache.Get, copies, output);

        private void WriteFormat(FormatRun run, JobPlan plan, Func<int, ResolvedLabel> values, int copies, ZplOutput output)
        {
            var setup = _document.Setup;
            var label = _document.PrimaryLabel;
            bool layout = _geometry.IsLayout && run.Part is FormatPart.Body or FormatPart.Back;
            int width = layout ? _geometry.PageWidthDots(_dpi) : Units.ToDots(setup.WidthMm, _dpi);
            int length = layout ? Units.ToDots(_geometry.PageHeightMm, _dpi) : Units.ToDots(setup.HeightMm, _dpi);
            int baseX = Units.ToDots(setup.OffsetXMm, _dpi), baseY = Units.ToDots(setup.OffsetYMm, _dpi);

            var body = new List<byte[]>();
            _recallValues.Clear();
            ResolvedLabel? lastData = null;
            foreach (var cell in run.Cells)
            {
                if (cell.Index < 0) continue;
                var data = values(cell.Index);
                _data = data;
                lastData = data;
                if (_settings.SectionComments) body.Add(Utf8NoBom.GetBytes(Invariant($"^FX{SectionName(run.Part)}^FS\n")));
                if (run.Part == FormatPart.Body && setup.VariableLength is { } variable)
                {
                    length = Receipt(label, variable, data, baseX, baseY, body);
                    continue;
                }
                var page = PageFor(label, run.Part);
                if (page is null) continue;
                // Ein eigener Ursprung je Platz (mehrere Etiketten je Format); allein wie Plakette 0.1 ohne ^LH im Rumpf
                if (layout)
                {
                    var (ox, oy) = _geometry.CellOrigin(cell.Column, cell.Row);
                    body.Add(Utf8NoBom.GetBytes(Invariant($"^LH{baseX + Units.ToDots(ox, _dpi)},{baseY + Units.ToDots(oy, _dpi)}\n")));
                }
                if (run.Part == FormatPart.Body) body.Add(BackgroundBytes());
                body.AddRange(Fields(label, page, data, out _));
            }
            if (lastData is not null) _data = lastData;

            if (_store == StoreMode.Recall)
            {
                WriteRecall(run, plan, copies, output);
                return;
            }
            AppendDownloads(output);
            bool back = run.Part == FormatPart.Back;
            bool standard = width == Units.ToDots(setup.WidthMm, _dpi) && length == Units.ToDots(setup.HeightMm, _dpi) && !back;
            output.Append(standard ? _blockStart : Utf8NoBom.GetBytes(Header(width, length, back)));
            if (plan.Breaks == BreakKind.Cut && run.BreakEvery == 0) output.Append("^XB\n"u8);
            foreach (var part in body)
            {
                // B11: Lage jedes Felds für die Live-ZPL-Ansicht (ZplWriter.Map.cs)
                if (Spans is not null && _fieldOwners.TryGetValue(part, out var owner)) Spans.Add((owner, output.Length, part.Length));
                output.Append(part);
            }
            output.Append(Utf8NoBom.GetBytes(Custom(setup.ZplAfter)));
            output.Append(Utf8NoBom.GetBytes(Quantity(run, plan, copies)));
        }

        /// <summary><c>^PQ</c> und <c>^XZ</c>: Menge, Gruppe bis zur Aktion, Wiederholung der Druckerzähler, Pause ja/nein.</summary>
        private string Quantity(FormatRun run, JobPlan plan, int copies)
        {
            long group = plan.Breaks == BreakKind.None ? 0 : run.BreakEvery;
            char overridePause = plan.Breaks == BreakKind.Pause ? 'N' : 'Y';
            // B19: Aktion am Ende des Stapels (^PP anhalten, ^PH leeres Etikett vorschieben) vor ^XZ
            return Invariant($"^PQ{run.Count},{group},{Replicates(copies)},{overridePause}\n{(run.EndOfBatch ? BatchEnd(_document.Setup.Print?.Batch?.Action) : "")}^XZ\n");
        }

        /// <summary>B19: Die ZPL-Befehle der Aktion am Ende eines Stapels.</summary>
        private static string BatchEnd(BatchAction? action) => action switch
        {
            BatchAction.Pause => "^PP\n",
            BatchAction.FeedBlank => "^PH\n",
            _ => "",
        };

        private static string SectionName(FormatPart part) => part switch
        {
            FormatPart.Header => "HEADER",
            FormatPart.Footer => "FOOTER",
            FormatPart.Back => "BACK",
            _ => "BODY",
        };

        private static LabelPage? PageFor(LabelDefinition label, FormatPart part) => part switch
        {
            FormatPart.Back => label.FindPage(PageRole.Body, PageSide.Back),
            FormatPart.Header => label.FindPage(PageRole.Header, PageSide.Front),
            FormatPart.Footer => label.FindPage(PageRole.Footer, PageSide.Front),
            _ => label.MainPage,
        };

        private byte[] BackgroundBytes()
        {
            var probe = new ZplOutput(MaxJobBytes);
            AppendBackground(probe);
            return probe.ToArray();
        }

        /// <summary>
        /// Beleg mit variabler Länge (DR-290, Spezifikation §4.3): Kopf (Seite mit Rolle Kopf), Rumpf mit der Länge seines
        /// Inhalts (unterstes Objekt plus Abstand) und Fuß untereinander, dazu Kopf- und Endversatz; die Länge in Punkten.
        /// </summary>
        private int Receipt(LabelDefinition label, VariableLengthSettings variable, ResolvedLabel data, int baseX, int baseY, List<byte[]> body)
        {
            var setup = label.Setup;
            int y = Units.ToDots(variable.HeadOffsetMm, _dpi);
            void Part(LabelPage page, int partLength)
            {
                body.Add(Utf8NoBom.GetBytes(Invariant($"^LH{baseX},{baseY + y}\n")));
                body.AddRange(Fields(label, page, data, out _));
                y += partLength;
            }
            if (label.FindPage(PageRole.Header, PageSide.Front) is { } header)
                Part(header, Units.ToDots(header.HeightMm ?? setup.HeightMm, _dpi));
            var main = label.MainPage;
            var fields = Fields(label, main, data, out int bottom);
            body.Add(Utf8NoBom.GetBytes(Invariant($"^LH{baseX},{baseY + y}\n")));
            body.Add(BackgroundBytes());
            body.AddRange(fields);
            y += bottom + Units.ToDots(variable.BottomGapMm, _dpi);
            if (label.FindPage(PageRole.Footer, PageSide.Front) is { } footer)
                Part(footer, Units.ToDots(footer.HeightMm ?? setup.HeightMm, _dpi));
            y += Units.ToDots(variable.TailOffsetMm, _dpi);
            if (variable.MinHeightMm is { } min) y = Math.Max(y, Units.ToDots(min, _dpi));
            int max = variable.MaxHeightMm is { } maxMm ? Units.ToDots(maxMm, _dpi) : MaxFieldOrigin;
            if (y > max)
                throw ZplException.General(string.Format(CultureInfo.CurrentCulture, JobStrings.Job_VariableLength_TooLong,
                    Math.Round(Units.ToMm(y, _dpi), 1), Math.Round(Units.ToMm(max, _dpi), 1)));
            // Das nächste Format beginnt wieder am Ursprung des Etiketts
            body.Add(Utf8NoBom.GetBytes(Invariant($"^LH{baseX},{baseY}\n")));
            return Math.Max(1, y);
        }

        /// <summary>Die Felder einer Seite in Zeichenreihenfolge; <paramref name="bottom"/> = Unterkante des untersten gedruckten Objekts in Punkten.</summary>
        private List<byte[]> Fields(LabelDefinition label, LabelPage page, ResolvedLabel data, out int bottom)
        {
            using var arrangement = LabelArrangement.Arrange(label, page, data, RenderTarget.Print, _document);
            var fields = new List<byte[]>(arrangement.Items.Count);
            _mergeItems.Clear();
            bottom = 0;
            bool feedOnly = arrangement.Items.Any(p => p.Item is RfidTagItem { FeedWithoutPrint: true });
            for (int index = 0; index < arrangement.Items.Count; index++)
            {
                var placed = arrangement.Items[index];
                var item = placed.Item;
                if (placed.Error is { } error) throw ItemError(item, error);
                // RFID: Vorschub ohne Druck – nur der Tag wird beschrieben
                if (feedOnly && item is not RfidTagItem) continue;
                if (item is not (RfidTagItem or NfcTagItem)) bottom = Math.Max(bottom, placed.Bounds.Y + placed.Bounds.Height);
                byte[] field;
                string key = item.Id ?? "";
                // Weiße Schrift hängt vom Darunterliegenden ab, ein Bild aus Teilen von deren Werten (ZplWriter.Colors.cs): nie aus dem Speicher
                if (IsWhiteInk(item) || IsComposite(placed))
                {
                    fields.Add(Owned(Utf8NoBom.GetBytes(Decorate(placed, IsWhiteInk(item) ? WhiteInkField(placed, arrangement, index) : Field(placed))), item));
                    _mergeItems.Add(item);
                    continue;
                }
                if (_last.TryGetValue(key, out var last) && last.Bounds == placed.Bounds && string.Equals(last.Content, placed.Content, StringComparison.Ordinal)
                    && _store != StoreMode.Recall && !UsesItemData(item))
                {
                    field = last.Field;
                }
                else
                {
                    field = Utf8NoBom.GetBytes(Decorate(placed, Field(placed)));
                    _last[key] = (placed.Content, placed.Bounds, field);
                }
                fields.Add(Owned(field, item));
                _mergeItems.Add(item);
            }
            MergeGraphics(fields);
            return fields;
        }

        /// <summary>Hängt das Feld von Werten ab, die nicht im Inhalt stehen (RFID-Daten, eigene ZPL der Variablen)?</summary>
        private static bool UsesItemData(LabelItem item) => item is RfidTagItem;

        /// <summary>
        /// Ergänzt ein Feld: eigene ZPL des Felds direkt nach <c>^FO</c> (und <c>^FR</c>), eigene ZPL der verwendeten
        /// Variablen davor und danach, Prüfung „nur Druckerelemente“ und – bei Store/Recall – die Feldnummern; dazu die
        /// Kompression der Grafik.
        /// </summary>
        private string Decorate(PlacedItem placed, string field)
        {
            var item = placed.Item;
            var setup = _document.Setup;
            var print = setup.Print ?? new PrintOptions();
            bool variable = IsVariable(item);
            bool graphic = field.Contains("^GFA", StringComparison.Ordinal) || field.Contains("^XG", StringComparison.Ordinal);
            if (variable && graphic && item is not (RfidTagItem or NfcTagItem))
            {
                if (print.VariablesRequireElements)
                    throw ItemError(item, JobStrings.Job_Field_VariableNeedsElement);
                // 1.5: in der Vorlage kein Feld, sondern die Grafik mit dem Vorschauwert – wird vorher als Hinweis gemeldet
                if (TemplateMode) RecordTemplateGraphic(item);
                else if (_store == StoreMode.Store && _recall.InternalElementsOnly)
                    throw ItemError(item, JobStrings.Job_Store_GraphicVariable);
            }
            if (item.FieldZpl is { Enabled: true } fieldZpl && !string.IsNullOrWhiteSpace(fieldZpl.Code)) field = InsertAfterOrigin(field, Custom(fieldZpl));

            // Read & Print: gelesene Tag-Daten statt des Inhalts (^RFR … ^FN, dann ^FN im Feld)
            if (ReadSource(item) is { } read) field = ReadAndPrint(item, read, field, graphic);

            if (_store != StoreMode.None && variable && !graphic && _fieldNumbers.TryGetValue(item.Id ?? "", out int number)
                && !field.Contains("^SN", StringComparison.Ordinal) && !field.Contains("^SF", StringComparison.Ordinal) && !field.Contains("^FC", StringComparison.Ordinal))
            {
                field = NumberData(item, field, number);
            }

            var names = LabelValidator.ItemContents(item).SelectMany(c => Template.Parse(c).ReferencedNames).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (names.Count > 0)
            {
                var before = new StringBuilder();
                var after = new StringBuilder();
                foreach (var v in _document.Variables ?? [])
                {
                    if (v is null || !names.Contains(v.Name ?? "", StringComparer.OrdinalIgnoreCase)) continue;
                    AppendCustom(before, v.ZplBefore);
                    AppendCustom(after, v.ZplAfter);
                }
                if (before.Length > 0 || after.Length > 0) field = before + field + after;
            }
            // Beim Zusammenfassen der Grafiken komprimiert erst MergeGraphics
            return print.MergeGraphics == GraphicMerge.None ? Compress(field, print.GraphicCompression) : field;
        }

        /// <summary>Setzt <paramref name="code"/> nach dem ersten <c>^FO</c> (und einem <c>^FR</c> direkt danach) ein.</summary>
        private static string InsertAfterOrigin(string field, string code)
        {
            int at = field.IndexOf("^FO", StringComparison.Ordinal);
            if (at < 0) return code + field;
            int end = field.IndexOf('\n', at);
            if (end < 0) return field + "\n" + code;
            end++;
            if (string.CompareOrdinal(field, end, "^FR\n", 0, 4) == 0) end += 4;
            return field[..end] + code + field[end..];
        }

        /// <summary>
        /// Store: jedes <c>^FD…^FS</c> des Felds wird <c>^FN{n}^FS</c>; Recall: die Daten werden als
        /// <c>^FN{n}^FH{Kennzeichen}^FD…^FS</c> gemerkt; das <c>^FH</c> vor den Daten bleibt nicht im gespeicherten Format (ZPL-019).
        /// </summary>
        private string NumberData(LabelItem item, string field, int number)
        {
            int segment = 0;
            var comment = _recall.Comments && _store == StoreMode.Store
                ? Invariant($"^FX{string.Join(",", LabelValidator.ItemContents(item).SelectMany(c => Template.Parse(c).ReferencedNames).Distinct(StringComparer.OrdinalIgnoreCase))}^FS\n")
                : "";
            string result = FieldData().Replace(field, match =>
            {
                int n = number + segment++;
                if (_store == StoreMode.Recall) _recallValues.Add((n, match.Groups["ind"].Success ? match.Groups["ind"].Value[0] : '\\', match.Groups["data"].Value));
                // 1.5: Vorlage – Zuordnung Feldnummer → Variable und Beispielwert merken
                if (TemplateMode && _store == StoreMode.Store) RecordTemplateField(item, n, match);
                return Invariant($"^FN{n}^FS");
            });
            return comment + result;
        }

        // ================= Store/Recall =================

        /// <summary>
        /// Store (DR-226 … DR-228, DR-497): das Format mit <c>^DF</c> im Drucker ablegen – variable Druckerelemente als
        /// nummerierte Felder (<c>^FN</c>), alles andere mit den Werten beim Speichern fest; vorher auf Wunsch die
        /// geladenen Schriften und Grafiken.
        /// </summary>
        public void WriteStore(ResolvedLabel data, ZplOutput output)
        {
            _data = data;
            var label = _document.PrimaryLabel;
            var setup = label.Setup;
            if (_recall.StoreFonts) output.Append(Utf8NoBom.GetBytes(FontDownloads(label)));
            var fields = new List<byte[]>();
            fields.Add(BackgroundBytes());
            fields.AddRange(Fields(label, label.MainPage, data, out _));
            if (_recall.StoreGraphics) fields = fields.Select(f => KeepOwner(f, Utf8NoBom.GetBytes(StoreGraphic(Utf8NoBom.GetString(f))))).ToList();
            AppendDownloads(output);
            if (setup.Darkness is { } darkness) output.Append(Utf8NoBom.GetBytes(Invariant($"~SD{darkness:00}\n")));
            output.Append(Utf8NoBom.GetBytes(Invariant($"^XA\n^DF{_formatPath}^FS\n")));
            string header = HeaderBody(Units.ToDots(setup.WidthMm, _dpi), Units.ToDots(setup.HeightMm, _dpi), back: false);
            // 1.5: Vorlage – der Kopf mit der Zuordnung gleich nach ^CI28 (Namen mit Umlauten schon in UTF-8)
            const string utf8 = "^CI28\n";
            if (TemplateMode && header.StartsWith(utf8, StringComparison.Ordinal)) header = utf8 + TemplateHeader() + header[utf8.Length..];
            output.Append(Utf8NoBom.GetBytes(header));
            foreach (var field in fields)
            {
                // C5: Lage jedes Felds auch im gespeicherten Format (Zuordnung der Profilwarnungen zum Objekt)
                if (Spans is not null && _fieldOwners.TryGetValue(field, out var owner)) Spans.Add((owner, output.Length, field.Length));
                output.Append(field);
            }
            output.Append(Utf8NoBom.GetBytes(Custom(setup.ZplAfter)));
            output.Append("^XZ\n"u8);
        }

        /// <summary>
        /// C5: Hat der Store mit „Grafiken ablegen“ eine Grafik aus dem Feld eines Objekts als eigene Datei (<c>~DG</c>) vor das
        /// Format gelegt? Nur mit <see cref="Spans"/> gemerkt. Bilder mit „im Drucker speichern“ zählen nicht – sie schreiben
        /// schon selbst <c>~DG</c>/<c>^XG</c> und waren nie komprimiert.
        /// </summary>
        public bool StoredObjectGraphic { get; private set; }

        /// <summary>
        /// Gibt <paramref name="replacement"/> zurück und ordnet es demselben Objekt zu wie <paramref name="field"/> (nur mit
        /// <see cref="Spans"/>); verschwindet dabei eine <c>^GFA</c>-Grafik des Objekts aus dem Feld, merkt es
        /// <see cref="StoredObjectGraphic"/>.
        /// </summary>
        private byte[] KeepOwner(byte[] field, byte[] replacement)
        {
            if (Spans is null || !_fieldOwners.TryGetValue(field, out var owner)) return replacement;
            _fieldOwners[replacement] = owner;
            if (field.AsSpan().IndexOf("^GFA"u8) >= 0 && replacement.AsSpan().IndexOf("^GFA"u8) < 0) StoredObjectGraphic = true;
            return replacement;
        }

        /// <summary>Recall (DR-498): das gespeicherte Format abrufen und nur die Werte der Felder und die Menge senden.</summary>
        private void WriteRecall(FormatRun run, JobPlan plan, int copies, ZplOutput output)
        {
            var sb = new StringBuilder();
            sb.Append(Invariant($"^XA\n^XF{_recallPath}^FS\n"));
            if (plan.Breaks == BreakKind.Cut && run.BreakEvery == 0) sb.Append("^XB\n");
            foreach (var (number, indicator, data) in _recallValues.OrderBy(v => v.Number))
                sb.Append(Invariant($"^FN{number}^FH{indicator}^FD{data}^FS\n"));
            sb.Append(Quantity(run, plan, copies));
            output.Append(Utf8NoBom.GetBytes(sb.ToString()));
        }

        /// <summary>Die geladenen Schriften der Texte (<c>E:NAME.TTF</c>) als <c>~DY</c>/<c>~DU</c> aus der Ablage der Vorschau.</summary>
        private static string FontDownloads(LabelDefinition label)
        {
            var sb = new StringBuilder();
            var names = (label.Pages ?? []).Where(p => p is not null).SelectMany(p => ItemTree.Flatten(p.Items))
                .OfType<TextItemBase>().Select(t => t.PrinterFont).OfType<string>()
                .Select(Rendering.PrinterFonts.Normalize).Where(Rendering.PrinterFonts.IsLoadedName)
                .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal);
            foreach (var name in names)
            {
                var file = Rendering.PrinterFontStore.FileFor(name);
                if (file is null) throw ZplException.General(string.Format(CultureInfo.CurrentCulture, JobStrings.Job_Store_FontMissing, name));
                byte[] bytes;
                try
                {
                    bytes = File.ReadAllBytes(file);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    throw ZplException.General(string.Format(CultureInfo.CurrentCulture, JobStrings.Job_Store_FontMissing, name));
                }
                try
                {
                    sb.Append(Rendering.PrinterFontDownload.Create(bytes, name, Rendering.FontDownloadCommand.Unbounded));
                }
                catch (ArgumentException ex)
                {
                    throw ZplException.General(ex.Message);
                }
            }
            return sb.ToString();
        }
    }
}
