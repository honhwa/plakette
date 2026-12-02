// SPDX-License-Identifier: MIT
using System.Globalization;
using Plakette.Core.Data;
using Plakette.Core.Model;
using Plakette.Core.Resources;
using Plakette.Core.Zpl;

namespace Plakette.Core.Printing.Jobs;

/// <summary>Welcher Teil eines Etiketts ein Format druckt.</summary>
internal enum FormatPart
{
    /// <summary>Rumpf (Vorderseite), bei variabler Länge mit Kopf und Fuß des Belegs.</summary>
    Body,
    /// <summary>Rückseite (Duplex).</summary>
    Back,
    /// <summary>Kopfetikett eines Stapels.</summary>
    Header,
    /// <summary>Fußetikett eines Stapels.</summary>
    Footer,
}

/// <summary>Was nach einer Gruppe von Etiketten geschieht: nichts, Schneiden oder Anhalten.</summary>
internal enum BreakKind
{
    /// <summary>Keine Druckeraktion.</summary>
    None,
    /// <summary>Schneiden (<c>^MMC</c>, <c>^PQ q,p,r,Y</c>; ohne Schnitt <c>^XB</c>).</summary>
    Cut,
    /// <summary>Anhalten (<c>^PQ q,p,r,N</c>).</summary>
    Pause,
}

/// <summary>Ein Platz eines Formats: Etikett <paramref name="Index"/> (−1 = leer) in Spalte und Reihe.</summary>
internal readonly record struct PlannedCell(int Index, int Column, int Row);

/// <summary>
/// Ein Format (ein <c>^XA … ^XZ</c>), <see cref="Count"/> Mal gedruckt (<c>^PQ</c>); nach je <see cref="BreakEvery"/>
/// Formaten folgt die Druckeraktion (Schnitt bzw. Pause), 0 = nie. Ist <see cref="BreakEvery"/> &gt; 0, teilt es
/// <see cref="Count"/> (die Aktion folgt also auch dem letzten). <see cref="EndOfBatch"/>: letztes Format eines Stapels
/// mit Kopf und Fuß – danach kommt die Aktion des Stapels (B19, <see cref="BatchSettings.Action"/>).
/// </summary>
internal sealed record FormatRun(FormatPart Part, PlannedCell[] Cells, long Count, long BreakEvery, bool EndOfBatch = false);

/// <summary>Das Ergebnis der Planung: die Formate in Reihenfolge und die Art der Druckeraktion.</summary>
internal sealed record JobPlan(IReadOnlyList<FormatRun> Formats, BreakKind Breaks, int CellsPerFormat);

/// <summary>
/// Plant die Formate eines Auftrags (Kapitel 14 DR-019, DR-022, DR-102 … DR-104, DR-127, DA-236, DR-496): Folge der
/// Etiketten mit Kopien und Sätzen, gleiche Etiketten hintereinander als Menge (<c>^PQ</c>), mehrere Etiketten je Format
/// (mehrbahnig, Bogen) mit Füllreihenfolge und übersprungenen Plätzen, Schnitte und Pausen, Kopf- und Fußetiketten von
/// Stapeln und Rückseiten.
/// </summary>
internal static class JobPlanner
{
    /// <summary>Höchstzahl gedruckter Plätze, wenn sie einzeln geplant werden müssen (mehrere je Format, Duplex, einzeln senden).</summary>
    internal const long MaxExpandedSlots = 1_000_000;

    private sealed record LabelRun(int Index, long Count);

    /// <summary>Plant den Auftrag. Fehler (Werte der Schneid- und Stapelvariablen, zu große Aufträge) als <see cref="ZplException"/>.</summary>
    /// <param name="document">Das Etikett (erstes Etikett der Datei).</param>
    /// <param name="engine">Die Daten des Auftrags.</param>
    /// <param name="quantity">Verschiedene Etiketten.</param>
    /// <param name="copies">Kopien je Etikett.</param>
    /// <param name="settings">Einstellungen des Auftrags.</param>
    /// <param name="unlimitedCount">Bei unbegrenztem Druck ohne Abhängigkeit vom Index: Zahl der Drucke des einen Etiketts; sonst null.</param>
    public static JobPlan Plan(LabelDocument document, LabelDataEngine engine, int quantity, int copies, JobSettings settings, long? unlimitedCount)
    {
        var label = document.PrimaryLabel;
        var setup = label.Setup;
        var print = setup.Print ?? new PrintOptions();
        var geometry = JobGeometry.For(setup);
        var cache = new ValueCache(engine);

        var breaks = BreakKindOf(setup, print);
        int sets = Math.Clamp(settings.Sets, 1, JobSettings.MaxSets);
        int skipped = Math.Clamp(settings.SkippedLabels, 0, JobSettings.MaxSkipped);
        bool printerFields = cache.Get(0).PrinterFields.Count > 0;
        bool identicalAsCopies = print.SendIdenticalAsCopies || printerFields;

        // Folge der Etiketten (verschiedene Etiketten mit Kopien, Sätze, umgekehrte Reihenfolge)
        var occurrences = new List<LabelRun>();
        if (unlimitedCount is { } unlimited)
        {
            occurrences.Add(new LabelRun(0, unlimited));
        }
        else if (!engine.DependsOnIndex && print.Batch is null && !NeedsPerLabelBreaks(setup))
        {
            // Alle Etiketten gleich: eine Menge (wie Plakette 0.1)
            occurrences.Add(new LabelRun(0, (long)quantity * copies * sets));
        }
        else
        {
            if ((long)quantity * sets > MaxExpandedSlots)
                throw ZplException.General(Format(JobStrings.Job_Plan_TooManyLabels, MaxExpandedSlots));
            // B19: Stapel ohne Zähler – alle Etiketten gleich, je Stapel ein Block mit der ganzen Menge
            bool same = !engine.DependsOnIndex && print.Batch is not null;
            for (int s = 0; s < sets; s++)
                for (int k = 0; k < quantity; k++)
                    occurrences.Add(new LabelRun(same ? 0 : print.ReverseOrder ? quantity - 1 - k : k, copies));
        }

        // Stapel: Kopf und Fuß um jede Gruppe von Etiketten
        var batches = Batches(setup, occurrences, cache);
        var formats = new List<FormatRun>();
        long position = 0;
        var breakState = new BreakState(setup, print, cache);
        for (int b = 0; b < batches.Count; b++)
        {
            var batch = batches[b];
            if (batch.Header is { } header) formats.Add(new FormatRun(FormatPart.Header, [new PlannedCell(header, 0, 0)], 1, 0));
            var runs = Merge(batch.Runs, cache, identicalAsCopies && !printerFields ? engine.DependsOnIndex : false);
            if (!identicalAsCopies && (engine.DependsOnIndex || print.Batch is null)) runs = Split(runs);
            if (b == 0 && skipped > 0) runs.Insert(0, new LabelRun(-1, skipped));
            var segments = breakState.Segments(runs, ref position);
            if (geometry.CellsPerFormat == 1) formats.AddRange(segments.Select(s => new FormatRun(FormatPart.Body, [new PlannedCell(s.Index, 0, 0)], s.Count, s.Period)));
            else formats.AddRange(Pack(segments, geometry));
            if (batch.Footer is { } footer) formats.Add(new FormatRun(FormatPart.Footer, [new PlannedCell(footer, 0, 0)], 1, 0));
            // B19: Druckeraktion am Ende jedes Stapels mit Kopf und Fuß (ohne Fußetikett nach dem letzten Etikett)
            if (batch.Header is not null && print.Batch?.Action is not (null or BatchAction.None) && formats.Count > 0)
                formats[^1] = formats[^1] with { EndOfBatch = true };
        }

        // Schnitt nach dem letzten Etikett (Ende des Auftrags)
        if (breaks == BreakKind.Cut && breakState.CutAfterLast && formats.Count > 0)
        {
            var last = formats[^1];
            // Eine Gruppe aus allen Formaten der letzten Menge: geschnitten wird nach dem letzten
            if (last.BreakEvery == 0) formats[^1] = last with { BreakEvery = last.Count };
        }

        formats = Sides(formats, print);
        return new JobPlan(formats, breaks, geometry.CellsPerFormat);
    }

    /// <summary>Welche Druckeraktion das Etikett verlangt; Schneiden und Pause zugleich sind ein Fehler.</summary>
    internal static BreakKind BreakKindOf(LabelSetup setup, PrintOptions print)
    {
        bool cut = setup.Cutter is not null;
        bool pause = print.PauseEvery is > 0;
        if (cut && pause) throw ZplException.General(JobStrings.Job_Plan_CutAndPause);
        return cut ? BreakKind.Cut : pause ? BreakKind.Pause : BreakKind.None;
    }

    /// <summary>Hängt ein Schnitt von den Werten einzelner Etiketten ab (Variable, Bedingung)?</summary>
    private static bool NeedsPerLabelBreaks(LabelSetup setup) => setup.Cutter is { } cutter
        && (cutter.Mode is CutMode.OnVariableChange or CutMode.VariableQuantity || cutter.Condition is not null);

    // ================= Gleiche Etiketten =================

    /// <summary>Aufeinanderfolgende gleiche Etiketten (gleiche Werte) zu einer Menge zusammenfassen (DA-236).</summary>
    private static List<LabelRun> Merge(List<LabelRun> runs, ValueCache cache, bool compareValues)
    {
        var result = new List<LabelRun>(runs.Count);
        foreach (var run in runs)
        {
            if (result.Count > 0)
            {
                var previous = result[^1];
                bool same = previous.Index == run.Index || (compareValues && previous.Index >= 0 && run.Index >= 0 && cache.SameValues(previous.Index, run.Index));
                if (same)
                {
                    result[^1] = previous with { Count = previous.Count + run.Count };
                    continue;
                }
            }
            result.Add(run);
        }
        return result;
    }

    /// <summary>Jedes Etikett einzeln senden (gleiche Etiketten nicht als Kopien, OB-096 aus).</summary>
    private static List<LabelRun> Split(List<LabelRun> runs)
    {
        long total = runs.Sum(r => r.Count);
        if (total > MaxExpandedSlots) throw ZplException.General(Format(JobStrings.Job_Plan_TooManySeparate, MaxExpandedSlots));
        var result = new List<LabelRun>((int)total);
        foreach (var run in runs)
            for (long i = 0; i < run.Count; i++) result.Add(run with { Count = 1 });
        return result;
    }

    // ================= Stapel =================

    private sealed record Batch(int? Header, List<LabelRun> Runs, int? Footer);

    private static List<Batch> Batches(LabelSetup setup, List<LabelRun> occurrences, ValueCache cache)
    {
        if (setup.Print?.Batch is not { } settings) return [new Batch(null, occurrences, null)];
        // B19: Anzahl aus einer Variablen und Wechsel einer Variablen brauchen ihren Namen
        if (settings.Mode is BatchMode.VariableQuantity or BatchMode.OnVariableChange && string.IsNullOrWhiteSpace(settings.VariableName))
            throw ZplException.General(ProductionStrings.Production_Batch_VariableMissing);
        var groups = new List<List<LabelRun>>();
        List<LabelRun>? current = null;
        int remaining = 0;
        string? lastValue = null;
        foreach (var run in occurrences)
        {
            bool start = current is null;
            switch (settings.Mode)
            {
                case BatchMode.FixedCount:
                    start |= remaining <= 0;
                    break;
                case BatchMode.VariableQuantity:
                    start |= remaining <= 0;
                    break;
                case BatchMode.OnVariableChange:
                    string value = cache.Value(run.Index, settings.VariableName);
                    start |= !string.Equals(value, lastValue, StringComparison.Ordinal);
                    lastValue = value;
                    break;
            }
            if (start)
            {
                current = [];
                groups.Add(current);
                remaining = settings.Mode switch
                {
                    BatchMode.FixedCount => Math.Max(1, settings.Count),
                    BatchMode.VariableQuantity => cache.Count(run.Index, settings.VariableName, JobStrings.Job_Plan_BatchQuantityInvalid),
                    _ => int.MaxValue,
                };
                if (settings.Mode == BatchMode.OnVariableChange) lastValue = cache.Value(run.Index, settings.VariableName);
            }
            current!.Add(run);
            remaining--;
        }
        var result = new List<Batch>(groups.Count);
        foreach (var group in groups)
        {
            int first = group[0].Index, last = group[^1].Index;
            bool framed = settings.Condition is null || cache.Condition(first, settings.Condition);
            result.Add(new Batch(framed ? first : null, group, framed ? last : null));
        }
        return result;
    }

    // ================= Schnitt und Pause =================

    /// <summary>Ein Abschnitt: <see cref="Count"/> gleiche Etiketten, nach je <see cref="Period"/> eine Aktion (0 = keine).</summary>
    private readonly record struct Segment(int Index, long Count, long Period);

    /// <summary>Verteilt die Druckeraktionen (Schnitt, Pause) auf die Etiketten; zählt gedruckte Etiketten fortlaufend.</summary>
    private sealed class BreakState(LabelSetup setup, PrintOptions print, ValueCache cache)
    {
        private readonly CutterSettings? _cutter = setup.Cutter;
        private readonly long _pause = print.PauseEvery ?? 0;
        private long _groupRemaining;

        public bool CutAfterLast => _cutter is { } cutter && (cutter.Mode == CutMode.EndOfJob || cutter.CutAfterLast);

        public List<Segment> Segments(List<LabelRun> runs, ref long position)
        {
            var result = new List<Segment>();
            for (int r = 0; r < runs.Count; r++)
            {
                var run = runs[r];
                long period = PeriodFor(run, position, out long first);
                if (run.Index >= 0 && _cutter?.Condition is { } condition && !cache.Condition(run.Index, condition)) period = 0;
                // Schnitt bei Wertwechsel: am Ende des Abschnitts, wenn das nächste Etikett einen anderen Wert hat
                if (_cutter is { Mode: CutMode.OnVariableChange } change && run.Index >= 0)
                {
                    string value = cache.Value(run.Index, change.VariableName);
                    int next = NextIndex(runs, r);
                    bool changes = next >= 0 && !string.Equals(cache.Value(next, change.VariableName), value, StringComparison.Ordinal);
                    bool allowed = change.Condition is null || cache.Condition(run.Index, change.Condition);
                    Add(result, run.Index, run.Count, changes && allowed ? run.Count : 0, run.Count);
                }
                else
                {
                    Add(result, run.Index, run.Count, period, first);
                }
                position += run.Count;
            }
            return result;
        }

        private static int NextIndex(List<LabelRun> runs, int r)
        {
            for (int i = r + 1; i < runs.Count; i++)
                if (runs[i].Index >= 0) return runs[i].Index;
            return -1;
        }

        /// <summary>Periode der Aktion in diesem Abschnitt und Abstand bis zur ersten Aktion (ab der Position vor dem Abschnitt).</summary>
        private long PeriodFor(LabelRun run, long position, out long first)
        {
            first = 0;
            long period;
            if (_pause > 0) period = _pause;
            else if (_cutter is { Mode: CutMode.EveryN } everyN) period = Math.Max(1, everyN.Count);
            else if (_cutter is { Mode: CutMode.VariableQuantity } variable && run.Index >= 0)
            {
                // Die Gruppe beginnt mit dem Wert des Etiketts, das sie eröffnet
                period = cache.Count(run.Index, variable.VariableName, JobStrings.Job_Plan_CutQuantityInvalid);
                if (_groupRemaining <= 0) _groupRemaining = period;
                first = _groupRemaining;
                if (first > run.Count) _groupRemaining = first - run.Count;
                else
                {
                    long rest = (run.Count - first) % period;
                    _groupRemaining = rest == 0 ? 0 : period - rest;
                }
                return period;
            }
            else return 0;
            long into = position % period;
            first = period - into;
            return period;
        }

        /// <summary>Zerlegt <paramref name="count"/> Etiketten mit Aktionen bei <paramref name="first"/>, +<paramref name="period"/>, … in Abschnitte.</summary>
        private static void Add(List<Segment> result, int index, long count, long period, long first)
        {
            if (period <= 0 || first > count)
            {
                result.Add(new Segment(index, count, 0));
                return;
            }
            if (first < period)
            {
                // Bis zur ersten Aktion: ein Abschnitt mit Aktion am Ende
                result.Add(new Segment(index, first, first));
                count -= first;
            }
            long groups = count / period;
            if (groups > 0) result.Add(new Segment(index, groups * period, period));
            long tail = count - groups * period;
            if (tail > 0) result.Add(new Segment(index, tail, 0));
        }
    }

    // ================= Mehrere Etiketten je Format =================

    /// <summary>Verteilt die Etiketten auf Formate mit mehreren Plätzen (Füllreihenfolge, Startecke) und fasst gleiche zusammen.</summary>
    private static IEnumerable<FormatRun> Pack(List<Segment> segments, JobGeometry geometry)
    {
        long total = segments.Sum(s => s.Count);
        if (total > MaxExpandedSlots) throw ZplException.General(Format(JobStrings.Job_Plan_TooManySlots, MaxExpandedSlots));
        var formats = new List<(PlannedCell[] Cells, bool Break)>();
        var page = new List<(int Index, bool Break)>(geometry.CellsPerPage);
        void FlushPage()
        {
            if (page.Count == 0) return;
            while (page.Count < geometry.CellsPerPage) page.Add((-1, false));
            foreach (var format in geometry.Formats(page)) formats.Add(format);
            page.Clear();
        }
        foreach (var segment in segments)
        {
            for (long i = 1; i <= segment.Count; i++)
            {
                page.Add((segment.Index, segment.Period > 0 && i % segment.Period == 0));
                if (page.Count == geometry.CellsPerPage) FlushPage();
            }
        }
        FlushPage();
        return Compress(formats);
    }

    /// <summary>Gleiche Formate hintereinander als Menge; Aktionen nach je gleich vielen Formaten als Periode.</summary>
    private static List<FormatRun> Compress(List<(PlannedCell[] Cells, bool Break)> formats)
    {
        var result = new List<FormatRun>();
        int i = 0;
        while (i < formats.Count)
        {
            var cells = formats[i].Cells;
            int j = i;
            // Bis zur nächsten Aktion bzw. bis sich die Plätze ändern
            while (j + 1 < formats.Count && !formats[j].Break && formats[j + 1].Cells.SequenceEqual(cells)) j++;
            long length = j - i + 1;
            bool hasBreak = formats[j].Break;
            var run = new FormatRun(FormatPart.Body, cells, length, hasBreak ? length : 0);
            if (result.Count > 0 && result[^1] is { } previous && previous.Cells.SequenceEqual(cells)
                && hasBreak && previous.BreakEvery == length)
                result[^1] = previous with { Count = previous.Count + length };
            else result.Add(run);
            i = j + 1;
        }
        return result;
    }

    // ================= Rückseite =================

    /// <summary>Duplex: nach jedem Format der Vorderseite die Rückseite mit denselben Werten; nur Rückseite: statt der Vorderseite.</summary>
    private static List<FormatRun> Sides(List<FormatRun> formats, PrintOptions print)
    {
        switch (print.Duplex)
        {
            case DuplexMode.BackOnly:
                return formats.Select(f => f.Part == FormatPart.Body ? f with { Part = FormatPart.Back } : f).ToList();
            case DuplexMode.Duplex:
                long total = formats.Sum(f => f.Count);
                if (total > MaxExpandedSlots) throw ZplException.General(Format(JobStrings.Job_Plan_TooManySlots, MaxExpandedSlots));
                var result = new List<FormatRun>();
                foreach (var format in formats)
                {
                    if (format.Part != FormatPart.Body)
                    {
                        result.Add(format);
                        continue;
                    }
                    for (long i = 1; i <= format.Count; i++)
                    {
                        bool breakHere = format.BreakEvery > 0 && i % format.BreakEvery == 0;
                        result.Add(format with { Count = 1, BreakEvery = 0, EndOfBatch = false });
                        result.Add(format with { Part = FormatPart.Back, Count = 1, BreakEvery = breakHere ? 1 : 0, EndOfBatch = format.EndOfBatch && i == format.Count });
                    }
                }
                return result;
            default:
                return formats;
        }
    }

    private static string Format(string pattern, params object[] args) => string.Format(CultureInfo.CurrentCulture, pattern, args);

    /// <summary>Werte je Etikett (zuletzt benutzte im Speicher) für Vergleiche, Variablen und Bedingungen.</summary>
    internal sealed class ValueCache(LabelDataEngine engine)
    {
        private readonly Dictionary<int, ResolvedLabel> _values = [];

        public ResolvedLabel Get(int index)
        {
            if (index < 0) return ResolvedLabel.Empty;
            if (_values.TryGetValue(index, out var data)) return data;
            if (_values.Count > 64) _values.Clear();
            return _values[index] = engine.Resolve(index);
        }

        public bool SameValues(int a, int b)
        {
            var x = Get(a).Values;
            var y = Get(b).Values;
            return x.Count == y.Count && x.All(p => y.TryGetValue(p.Key, out var v) && string.Equals(v, p.Value, StringComparison.Ordinal));
        }

        public string Value(int index, string? name) =>
            name is not null && Get(index).Values.TryGetValue(name, out var value) ? value : "";

        /// <summary>Eine Anzahl aus einer Variablen (≥ 1); sonst ein Fehler mit <paramref name="message"/>.</summary>
        public int Count(int index, string? name, string message)
        {
            string text = Value(index, name).Trim();
            if (int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int count) && count >= 1) return count;
            throw ZplException.General(string.Format(CultureInfo.CurrentCulture, message, name ?? "", text));
        }

        public bool Condition(int index, LabelCondition condition)
        {
            bool result = ConditionEvaluator.Evaluate(condition, Get(index), out var error);
            if (error is not null) throw ZplException.General(error);
            return result;
        }
    }
}
