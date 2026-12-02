// SPDX-License-Identifier: MIT
using System.Globalization;
using Avalonia.Controls;
using Plakette.Core.Data;
using Plakette.Core.Format;
using Plakette.Core.Model;
using Plakette.Core.Printing;
using Plakette.Core.Printing.Jobs;
using Plakette.Core.Resources;

namespace Plakette.UI.Designer;

// B10: Druckeinstellungen des Etiketts (Druckmodus, Schneidwerk, Seitenlayout, Material, variable Länge, eigene ZPL,
// Auftrag, Store/Recall, Drucker) sowie je Objekt Druckoptimierung, eigene ZPL, Read & Print und RFID-Einrichtung
internal sealed partial class PropertyPanel
{
    private static string T(string format, params object[] args) => string.Format(CultureInfo.CurrentCulture, format, args);

    /// <summary>Eine Auswahl mit „Druckereinstellung“ (null) vorn.</summary>
    private static List<(string Label, T? Value)> WithPrinterDefault<T>(IEnumerable<(string Label, T Value)> choices) where T : struct =>
        [(DesignerStrings.Designer_Props_PrinterDefault, null), .. choices.Select(c => (c.Label, (T?)c.Value))];

    internal static IReadOnlyList<(string Label, PrintMode Value)> PrintModeChoices =>
    [
        (JobStrings.Job_Ui_Mode_TearOff, PrintMode.TearOff),
        (JobStrings.Job_Ui_Mode_PeelOff, PrintMode.PeelOff),
        (JobStrings.Job_Ui_Mode_Cutter, PrintMode.Cutter),
        (JobStrings.Job_Ui_Mode_DelayedCut, PrintMode.DelayedCut),
        (JobStrings.Job_Ui_Mode_Rewind, PrintMode.Rewind),
        (JobStrings.Job_Ui_Mode_Applicator, PrintMode.Applicator),
        (JobStrings.Job_Ui_Mode_Kiosk, PrintMode.Kiosk),
    ];

    private static IReadOnlyList<(string Label, PrinterStorage Value)> StorageChoices =>
    [
        (JobStrings.Job_Ui_Storage_Ram, PrinterStorage.Ram),
        (JobStrings.Job_Ui_Storage_Flash, PrinterStorage.Flash),
        (JobStrings.Job_Ui_Storage_Card, PrinterStorage.Card),
    ];

    /// <summary>Eigene Befehle, die jemand hier eingibt, gelten als bestätigt (keine Rückfrage beim Druck, IC-596).</summary>
    private void TrustCustomCode() => _session.State.TrustCustomCode(JobPreparation.CustomCodeFingerprint(_session.Document));

    // ================= Etikett =================

    private void BuildPrintSetup(LabelSetup setup)
    {
        // Druckmodus und Korrektur
        var mode = Add(new ChoiceField<PrintMode?>(_context, JobStrings.Job_Ui_PrintMode, WithPrinterDefault(PrintModeChoices), () => setup.PrintMode, v => setup.PrintMode = v));
        var top = Add(new NumberField(_context, JobStrings.Job_Ui_TopShift, NumberKind.Length, -LabelValidator.MaxShiftMm, LabelValidator.MaxShiftMm,
            () => setup.TopShiftMm, v => setup.TopShiftMm = v, optional: true, placeholder: DesignerStrings.Designer_Props_PrinterDefault));
        var left = Add(new NumberField(_context, JobStrings.Job_Ui_LeftShift, NumberKind.Length, -LabelValidator.MaxShiftMm, LabelValidator.MaxShiftMm,
            () => setup.LeftShiftMm, v => setup.LeftShiftMm = v, optional: true, placeholder: DesignerStrings.Designer_Props_PrinterDefault));
        AddCard(JobStrings.Job_Ui_ModeCard, mode.View, FieldLayout.Pair(top.View, left.View));

        BuildCutter(setup);
        BuildLayout(setup);
        BuildVariableLength(setup);
        BuildCustomCode(setup);
        BuildJobOptions(setup);
        BuildStore(setup);
        BuildPrinterBinding(setup);
    }

    private void BuildCutter(LabelSetup setup)
    {
        var enabled = Add(new CheckField(_context, JobStrings.Job_Ui_CutterEnabled, () => setup.Cutter is not null,
            v => setup.Cutter = v ? setup.Cutter ?? new CutterSettings() : null, rebuild: true));
        var rows = new List<Control> { enabled.View };
        if (setup.Cutter is { } cutter)
        {
            rows.Add(Add(new ChoiceField<CutMode>(_context, JobStrings.Job_Ui_CutMode,
            [
                (JobStrings.Job_Ui_Cut_EndOfJob, CutMode.EndOfJob),
                (JobStrings.Job_Ui_Cut_EveryN, CutMode.EveryN),
                (JobStrings.Job_Ui_Cut_OnChange, CutMode.OnVariableChange),
                (JobStrings.Job_Ui_Cut_Quantity, CutMode.VariableQuantity),
            ], () => cutter.Mode, v => cutter.Mode = v, rebuild: true)).View);
            if (cutter.Mode == CutMode.EveryN)
                rows.Add(Add(new IntegerField(_context, JobStrings.Job_Ui_CutCount, 1, 99_999, () => cutter.Count, v => { cutter.Count = (int)v!.Value; return null; })).View);
            if (cutter.Mode is CutMode.OnVariableChange or CutMode.VariableQuantity)
                rows.Add(VariableChoice(JobStrings.Job_Ui_CutVariable, () => cutter.VariableName, v => cutter.VariableName = v).View);
            rows.Add(Add(new CheckField(_context, JobStrings.Job_Ui_CutAfterLast, () => cutter.CutAfterLast, v => cutter.CutAfterLast = v)).View);
            rows.AddRange(ConditionRows("cut", () => cutter.Condition, c => cutter.Condition = c));
        }
        AddCard(JobStrings.Job_Ui_CutterCard, rows.ToArray());
    }

    /// <summary>Auswahl einer Variablen des Etiketts (für Schnitt und Stapel).</summary>
    private ChoiceField<string?> VariableChoice(string label, Func<string?> get, Action<string?> set)
    {
        var choices = new List<(string, string?)> { (JobStrings.Job_Ui_NoVariable, null) };
        choices.AddRange(_session.Variables.Select(v => (v.Name, (string?)v.Name)));
        return Add(new ChoiceField<string?>(_context, label, choices, get, set));
    }

    /// <summary>Eine einfache Bedingung (Vergleich) mit Ein/Aus.</summary>
    private IEnumerable<Control> ConditionRows(string key, Func<LabelCondition?> get, Action<LabelCondition?> set)
    {
        var on = Add(new CheckField(_context, JobStrings.Job_Ui_Condition, () => get() is not null, v => set(v ? get() ?? new LabelCondition() : null), rebuild: true));
        yield return on.View;
        if (get() is not { } condition) yield break;
        var leftSide = Add(new TextField(_context, JobStrings.Job_Ui_ConditionLeft, key + ":left", () => condition.Left, v => { condition.Left = v; return null; }, placeholder: "{Variable}"));
        var op = Add(new ChoiceField<ConditionOperator>(_context, JobStrings.Job_Ui_ConditionOperator,
        [
            (JobStrings.Job_Ui_Op_Equal, ConditionOperator.Equal),
            (JobStrings.Job_Ui_Op_NotEqual, ConditionOperator.NotEqual),
            (JobStrings.Job_Ui_Op_Empty, ConditionOperator.Empty),
            (JobStrings.Job_Ui_Op_NotEmpty, ConditionOperator.NotEmpty),
            (JobStrings.Job_Ui_Op_Contains, ConditionOperator.Contains),
            (JobStrings.Job_Ui_Op_NotContains, ConditionOperator.NotContains),
        ], () => condition.Operator, v => condition.Operator = v));
        var rightSide = Add(new TextField(_context, JobStrings.Job_Ui_ConditionRight, key + ":right", () => condition.Right, v => { condition.Right = v; return null; }));
        yield return leftSide.View;
        yield return op.View;
        yield return rightSide.View;
    }

    private void BuildLayout(LabelSetup setup)
    {
        var layout = setup.Layout ??= new PageLayoutSettings();
        var paper = setup.Paper ??= new PaperSettings();
        var columns = Add(new IntegerField(_context, JobStrings.Job_Ui_Columns, 1, 100, () => layout.Columns, v => { layout.Columns = (int)v!.Value; return null; }));
        var rowsField = Add(new IntegerField(_context, JobStrings.Job_Ui_Rows, 1, 100, () => layout.Rows, v => { layout.Rows = (int)v!.Value; return null; }));
        NumberField Length(string label, Func<double> get, Action<double> set) =>
            Add(new NumberField(_context, label, NumberKind.Length, 0, LabelValidator.MaxSizeMm, () => get(), v => set(v!.Value)));
        var hgap = Length(JobStrings.Job_Ui_HorizontalGap, () => layout.HorizontalGapMm, v => layout.HorizontalGapMm = v);
        var vgap = Length(JobStrings.Job_Ui_VerticalGap, () => layout.VerticalGapMm, v => layout.VerticalGapMm = v);
        var ml = Length(JobStrings.Job_Ui_MarginLeft, () => layout.MarginLeftMm, v => layout.MarginLeftMm = v);
        var mt = Length(JobStrings.Job_Ui_MarginTop, () => layout.MarginTopMm, v => layout.MarginTopMm = v);
        var mr = Length(JobStrings.Job_Ui_MarginRight, () => layout.MarginRightMm, v => layout.MarginRightMm = v);
        var mb = Length(JobStrings.Job_Ui_MarginBottom, () => layout.MarginBottomMm, v => layout.MarginBottomMm = v);
        var order = Add(new ChoiceField<LayoutOrder>(_context, JobStrings.Job_Ui_Order,
            [(JobStrings.Job_Ui_Order_Horizontal, LayoutOrder.Horizontal), (JobStrings.Job_Ui_Order_Vertical, LayoutOrder.Vertical)], () => layout.Order, v => layout.Order = v));
        var corner = Add(new ChoiceField<LayoutCorner>(_context, JobStrings.Job_Ui_StartCorner,
        [
            (JobStrings.Job_Ui_Corner_TopLeft, LayoutCorner.TopLeft),
            (JobStrings.Job_Ui_Corner_TopRight, LayoutCorner.TopRight),
            (JobStrings.Job_Ui_Corner_BottomLeft, LayoutCorner.BottomLeft),
            (JobStrings.Job_Ui_Corner_BottomRight, LayoutCorner.BottomRight),
        ], () => layout.StartCorner, v => layout.StartCorner = v));
        var rx = Length(JobStrings.Job_Ui_RadiusX, () => layout.CornerRadiusXMm, v => layout.CornerRadiusXMm = v);
        var ry = Length(JobStrings.Job_Ui_RadiusY, () => layout.CornerRadiusYMm, v => layout.CornerRadiusYMm = v);
        var kind = Add(new ChoiceField<PaperKind>(_context, JobStrings.Job_Ui_PaperKind,
            [(JobStrings.Job_Ui_Paper_Roll, PaperKind.Roll), (JobStrings.Job_Ui_Paper_Sheet, PaperKind.Sheet)], () => paper.Kind, v => paper.Kind = v, rebuild: true));
        var perPage = Add(new InfoField(() =>
        {
            var geometry = JobGeometry.For(setup);
            return geometry.FitsPaper
                ? T(JobStrings.Job_Ui_PerPage, geometry.CellsPerPage, Math.Round(geometry.PageWidthMm, 1), Math.Round(geometry.PreviewHeightMm, 1))
                : T(JobStrings.Job_Layout_DoesNotFit, Math.Round(geometry.PageWidthMm, 1), Math.Round(geometry.PageHeightMm, 1));
        }));
        var rows = new List<Control> { FieldLayout.Pair(columns.View, rowsField.View), FieldLayout.Pair(hgap.View, vgap.View), FieldLayout.Pair(ml.View, mt.View),
            FieldLayout.Pair(mr.View, mb.View), order.View, corner.View, FieldLayout.Pair(rx.View, ry.View), kind.View };
        if (paper.Kind == PaperKind.Sheet)
        {
            var format = Add(new TextField(_context, JobStrings.Job_Ui_PaperFormat, "paper-format", () => paper.FormatName ?? "",
                v => { paper.FormatName = string.IsNullOrWhiteSpace(v) ? null : v.Trim(); return null; }, live: false, placeholder: "A4"));
            var pw = Add(new NumberField(_context, JobStrings.Job_Ui_PaperWidth, NumberKind.Length, LabelValidator.MinSizeMm, LabelValidator.MaxSizeMm,
                () => paper.WidthMm, v => paper.WidthMm = v, optional: true, placeholder: JobStrings.Job_Ui_FromLayout));
            var ph = Add(new NumberField(_context, JobStrings.Job_Ui_PaperHeight, NumberKind.Length, LabelValidator.MinSizeMm, LabelValidator.MaxSizeMm,
                () => paper.HeightMm, v => paper.HeightMm = v, optional: true, placeholder: JobStrings.Job_Ui_FromLayout));
            var orientation = Add(new ChoiceField<PaperOrientation>(_context, JobStrings.Job_Ui_Orientation,
                [(JobStrings.Job_Ui_Portrait, PaperOrientation.Portrait), (JobStrings.Job_Ui_Landscape, PaperOrientation.Landscape)], () => paper.Orientation, v => paper.Orientation = v));
            rows.AddRange([format.View, FieldLayout.Pair(pw.View, ph.View), orientation.View]);
        }
        rows.Add(perPage.View);
        AddCard(JobStrings.Job_Ui_LayoutCard, rows.ToArray());
    }

    private void BuildVariableLength(LabelSetup setup)
    {
        var enabled = Add(new CheckField(_context, JobStrings.Job_Ui_VariableLength, () => setup.VariableLength is not null,
            v => setup.VariableLength = v ? setup.VariableLength ?? new VariableLengthSettings() : null, rebuild: true));
        var rows = new List<Control> { enabled.View };
        if (setup.VariableLength is { } length)
        {
            NumberField Length(string label, Func<double> get, Action<double> set) =>
                Add(new NumberField(_context, label, NumberKind.Length, 0, LabelValidator.MaxSizeMm, () => get(), v => set(v!.Value)));
            NumberField Optional(string label, Func<double?> get, Action<double?> set) =>
                Add(new NumberField(_context, label, NumberKind.Length, LabelValidator.MinSizeMm, LabelValidator.MaxSizeMm, get, set, optional: true, placeholder: JobStrings.Job_Ui_None));
            var gap = Length(JobStrings.Job_Ui_BottomGap, () => length.BottomGapMm, v => length.BottomGapMm = v);
            var head = Length(JobStrings.Job_Ui_HeadOffset, () => length.HeadOffsetMm, v => length.HeadOffsetMm = v);
            var tail = Length(JobStrings.Job_Ui_TailOffset, () => length.TailOffsetMm, v => length.TailOffsetMm = v);
            var min = Optional(JobStrings.Job_Ui_MinLength, () => length.MinHeightMm, v => length.MinHeightMm = v);
            var max = Optional(JobStrings.Job_Ui_MaxLength, () => length.MaxHeightMm, v => length.MaxHeightMm = v);
            rows.AddRange([gap.View, FieldLayout.Pair(head.View, tail.View), FieldLayout.Pair(min.View, max.View), FieldLayout.Caption(JobStrings.Job_Ui_VariableLengthHint)]);
        }
        AddCard(JobStrings.Job_Ui_VariableLengthCard, rows.ToArray());
    }

    /// <summary>Eigene Befehle mit Ein/Aus und Text (bleibt beim Ausschalten erhalten).</summary>
    private IEnumerable<Control> CodeRows(string label, string key, Func<CustomCode?> get, Action<CustomCode?> set)
    {
        var enabled = Add(new CheckField(_context, label, () => get() is { Enabled: true }, v =>
        {
            var code = get() ?? new CustomCode();
            code.Enabled = v;
            set(v || code.Code.Length > 0 ? code : null);
            if (v) TrustCustomCode();
        }, rebuild: true));
        yield return enabled.View;
        if (get() is not { Enabled: true } current) yield break;
        var text = Add(new TextField(_context, label, key, () => current.Code, v =>
        {
            current.Code = v;
            TrustCustomCode();
            return null;
        }, live: false, multiline: true, showLabel: false, placeholder: "^FX"));
        yield return text.View;
    }

    private void BuildCustomCode(LabelSetup setup)
    {
        var rows = new List<Control>();
        rows.AddRange(CodeRows(JobStrings.Job_Ui_ZplBefore, "zpl-before", () => setup.ZplBefore, c => setup.ZplBefore = c));
        rows.AddRange(CodeRows(JobStrings.Job_Ui_ZplAfter, "zpl-after", () => setup.ZplAfter, c => setup.ZplAfter = c));
        rows.Add(FieldLayout.Caption(JobStrings.Job_Ui_ZplHint));
        AddCard(JobStrings.Job_Ui_ZplCard, rows.ToArray());
    }

    private void BuildJobOptions(LabelSetup setup)
    {
        var print = setup.Print ??= new PrintOptions();
        var copies = Add(new CheckField(_context, JobStrings.Job_Ui_IdenticalAsCopies, () => print.SendIdenticalAsCopies, v => print.SendIdenticalAsCopies = v));
        var merge = Add(new ChoiceField<GraphicMerge>(_context, JobStrings.Job_Ui_MergeGraphics,
        [
            (JobStrings.Job_Ui_Merge_None, GraphicMerge.None),
            (JobStrings.Job_Ui_Merge_All, GraphicMerge.All),
            (JobStrings.Job_Ui_Merge_ExceptCounters, GraphicMerge.AllExceptCounters),
            (JobStrings.Job_Ui_Merge_FixedOnly, GraphicMerge.FixedOnly),
        ], () => print.MergeGraphics, v => print.MergeGraphics = v));
        var compression = Add(new ChoiceField<GraphicCompression>(_context, JobStrings.Job_Ui_Compression,
            [(JobStrings.Job_Ui_Compression_None, GraphicCompression.None), (JobStrings.Job_Ui_Compression_Acs, GraphicCompression.Acs), (JobStrings.Job_Ui_Compression_Z64, GraphicCompression.Z64)],
            () => print.GraphicCompression, v => print.GraphicCompression = v));
        var elements = Add(new CheckField(_context, JobStrings.Job_Ui_VariablesRequireElements, () => print.VariablesRequireElements, v => print.VariablesRequireElements = v));
        var reverse = Add(new CheckField(_context, JobStrings.Job_Ui_ReverseOrder, () => print.ReverseOrder, v => print.ReverseOrder = v));
        var abortFont = Add(new CheckField(_context, JobStrings.Job_Ui_AbortOnFont, () => print.AbortOnFontSubstitution, v => print.AbortOnFontSubstitution = v));
        var pause = Add(new IntegerField(_context, JobStrings.Job_Ui_PauseEvery, 1, 99_999_999, () => print.PauseEvery,
            v => { print.PauseEvery = (int?)v; return null; }, optional: true, placeholder: JobStrings.Job_Ui_Never));
        var jobName = Add(new TextField(_context, JobStrings.Job_Ui_JobName, "job-name", () => print.JobName ?? "",
            v => { print.JobName = string.IsNullOrWhiteSpace(v) ? null : v.Trim(); return null; }, live: false, placeholder: PrintStrings.Print_Service_JobName));
        var duplex = Add(new ChoiceField<DuplexMode>(_context, JobStrings.Job_Ui_Duplex,
            [(JobStrings.Job_Ui_Duplex_None, DuplexMode.None), (JobStrings.Job_Ui_Duplex_Both, DuplexMode.Duplex), (JobStrings.Job_Ui_Duplex_BackOnly, DuplexMode.BackOnly)],
            () => print.Duplex, v => print.Duplex = v, rebuild: true));
        var rows = new List<Control> { copies.View, merge.View, compression.View, elements.View, reverse.View, abortFont.View, pause.View, jobName.View, duplex.View };
        if (print.Duplex != DuplexMode.None)
        {
            rows.Add(Add(new CheckField(_context, JobStrings.Job_Ui_RotateBack, () => print.RotateBack, v => print.RotateBack = v)).View);
            if (_session.CurrentLabel.FindPage(PageRole.Body, PageSide.Back) is null) rows.Add(FieldLayout.Caption(JobStrings.Job_Check_NoBackPage));
        }
        var batch = Add(new CheckField(_context, JobStrings.Job_Ui_Batch, () => print.Batch is not null, v => print.Batch = v ? print.Batch ?? new BatchSettings() : null, rebuild: true));
        rows.Add(batch.View);
        if (print.Batch is { } settings)
        {
            rows.Add(Add(new ChoiceField<BatchMode>(_context, JobStrings.Job_Ui_BatchMode,
            [
                (JobStrings.Job_Ui_Batch_Whole, BatchMode.WholeJob),
                (JobStrings.Job_Ui_Batch_Fixed, BatchMode.FixedCount),
                (JobStrings.Job_Ui_Batch_Quantity, BatchMode.VariableQuantity),
                (JobStrings.Job_Ui_Batch_Change, BatchMode.OnVariableChange),
            ], () => settings.Mode, v => settings.Mode = v, rebuild: true)).View);
            if (settings.Mode == BatchMode.FixedCount)
                rows.Add(Add(new IntegerField(_context, JobStrings.Job_Ui_BatchCount, 1, 99_999, () => settings.Count, v => { settings.Count = (int)v!.Value; return null; })).View);
            if (settings.Mode is BatchMode.VariableQuantity or BatchMode.OnVariableChange)
                rows.Add(VariableChoice(JobStrings.Job_Ui_BatchVariable, () => settings.VariableName, v => settings.VariableName = v).View);
            rows.AddRange(ConditionRows("batch", () => settings.Condition, c => settings.Condition = c));
            rows.Add(FieldLayout.Caption(JobStrings.Job_Ui_BatchHint));
        }
        AddCard(JobStrings.Job_Ui_JobCard, rows.ToArray());
    }

    private void BuildStore(LabelSetup setup)
    {
        var print = setup.Print ??= new PrintOptions();
        var label = _session.CurrentLabel;
        var form = Add(new CheckField(_context, JobStrings.Job_Ui_UseStoreForm, () => label.UseStoreForm, v => label.UseStoreForm = v));
        var recall = Add(new CheckField(_context, JobStrings.Job_Ui_Recall, () => print.Recall is not null,
            v => print.Recall = v ? print.Recall ?? new RecallSettings { Name = Core.Zpl.ZplWriter.SuggestFormatName(label.Name) } : null, rebuild: true));
        var rows = new List<Control> { form.View, recall.View };
        if (print.Recall is { } settings)
        {
            var storage = Add(new ChoiceField<PrinterStorage>(_context, JobStrings.Job_Ui_Storage, StorageChoices, () => settings.Storage, v => settings.Storage = v));
            var name = Add(new TextField(_context, JobStrings.Job_Ui_FormatName, "format-name", () => settings.Name, v =>
            {
                string value = (v ?? "").Trim().ToUpperInvariant();
                if (value.Length > 0 && !Core.Zpl.ZplWriter.IsValidFormatName(value))
                    return T(JobStrings.Job_Store_NameInvalid, value, Core.Zpl.ZplWriter.MaxFormatNameLength);
                settings.Name = value;
                return null;
            }, live: false, placeholder: Core.Zpl.ZplWriter.SuggestFormatName(label.Name)));
            var recallStorage = Add(new ChoiceField<PrinterStorage?>(_context, JobStrings.Job_Ui_RecallStorage,
                [(JobStrings.Job_Ui_SameStorage, null), .. StorageChoices.Select(c => (c.Label, (PrinterStorage?)c.Value))], () => settings.RecallStorage, v => settings.RecallStorage = v));
            var internalOnly = Add(new CheckField(_context, JobStrings.Job_Ui_InternalOnly, () => settings.InternalElementsOnly, v => settings.InternalElementsOnly = v));
            var graphics = Add(new CheckField(_context, JobStrings.Job_Ui_StoreGraphics, () => settings.StoreGraphics, v => settings.StoreGraphics = v));
            var fonts = Add(new CheckField(_context, JobStrings.Job_Ui_StoreFonts, () => settings.StoreFonts, v => settings.StoreFonts = v));
            var comments = Add(new CheckField(_context, JobStrings.Job_Ui_Comments, () => settings.Comments, v => settings.Comments = v));
            rows.AddRange([storage.View, name.View, recallStorage.View, internalOnly.View, graphics.View, fonts.View, comments.View, FieldLayout.Caption(JobStrings.Job_Ui_RecallHint)]);
        }
        AddCard(JobStrings.Job_Ui_StoreCard, rows.ToArray());
    }

    private void BuildPrinterBinding(LabelSetup setup)
    {
        var printers = _session.State.Settings.Printers;
        var choices = new List<(string, string?)> { (JobStrings.Job_Ui_NoBinding, null) };
        choices.AddRange(printers.Select(p => (p.Name, (string?)p.Id)));
        // Eine Bindung an einen Drucker, den es hier nicht gibt, bleibt sichtbar (Name beim Speichern)
        if (setup.Printer is { PrinterId: { } id } && printers.All(p => p.Id != id))
            choices.Add((T(JobStrings.Job_Ui_UnknownPrinter, setup.Printer.PrinterName ?? id), id));
        var bound = Add(new ChoiceField<string?>(_context, JobStrings.Job_Ui_BoundPrinter, choices, () => setup.Printer?.PrinterId, v =>
        {
            if (v is null)
            {
                if (setup.Printer is { } binding)
                {
                    binding.PrinterId = null;
                    binding.PrinterName = null;
                    if (binding.Language == PrinterLanguage.Zpl && !binding.UseDefaultPrinter && !binding.IgnoreStoredSettings && binding.DriverData is null) setup.Printer = null;
                }
                return;
            }
            if (printers.FirstOrDefault(p => p.Id == v) is { } printer)
            {
                setup.Printer = PrinterBindings.Bind(setup.Printer, printer);
                // Die Auflösung kommt vom gewählten Drucker (OB-681, DR-069)
                if (Units.SupportedDpi.Contains(printer.Dpi)) setup.Dpi = printer.Dpi;
            }
        }, rebuild: true));
        var useDefault = Add(new CheckField(_context, JobStrings.Job_Ui_UseDefaultPrinter, () => setup.Printer?.UseDefaultPrinter == true,
            v => (setup.Printer ??= new PrinterBinding()).UseDefaultPrinter = v));
        var ignore = Add(new CheckField(_context, JobStrings.Job_Ui_IgnoreStored, () => setup.Printer?.IgnoreStoredSettings == true,
            v => (setup.Printer ??= new PrinterBinding()).IgnoreStoredSettings = v));
        var alternativeChoices = new List<(string, string?)> { (JobStrings.Job_Ui_NoBinding, null) };
        alternativeChoices.AddRange(printers.Select(p => (p.Name, (string?)p.Id)));
        var alternative = Add(new ChoiceField<string?>(_context, JobStrings.Job_Ui_AlternativePrinter, alternativeChoices,
            () => setup.AlternativePrinters.FirstOrDefault()?.PrinterId, v =>
            {
                setup.AlternativePrinters.Clear();
                if (printers.FirstOrDefault(p => p.Id == v) is { } printer) setup.AlternativePrinters.Add(PrinterBindings.Bind(null, printer));
            }));
        var rows = new List<Control> { bound.View, useDefault.View, ignore.View, alternative.View };
        if (setup.Printer is { DriverData: not null }) rows.Add(FieldLayout.Caption(JobStrings.Job_Ui_DriverDataKept));
        AddCard(JobStrings.Job_Ui_PrinterCard, rows.ToArray());
    }

    // ================= Objekt =================

    private void BuildPrintItem(LabelItem item)
    {
        var rows = new List<Control>();
        if (item is not (RfidTagItem or NfcTagItem or TracingImageItem))
        {
            rows.Add(Add(new ChoiceField<PrintElementMode>(_context, JobStrings.Job_Ui_PrintOptimization,
            [
                (JobStrings.Job_Ui_Element_Auto, PrintElementMode.Auto),
                (JobStrings.Job_Ui_Element_Always, PrintElementMode.AlwaysElement),
                (JobStrings.Job_Ui_Element_Graphic, PrintElementMode.AlwaysGraphic),
            ], () => item.PrintMode, v => item.PrintMode = v)).View);
            rows.Add(FieldLayout.Caption(JobStrings.Job_Ui_PrintOptimizationHint));
        }
        rows.AddRange(CodeRows(JobStrings.Job_Ui_FieldZpl, "field-zpl:" + item.Id, () => item.FieldZpl, c => item.FieldZpl = c));
        AddCard(JobStrings.Job_Ui_PrintItemCard, rows.ToArray());

        switch (item)
        {
            case TextItem text: BuildReadAndPrint(item, () => text.ReadFromTag, r => text.ReadFromTag = r); break;
            case BarcodeItem barcode: BuildReadAndPrint(item, () => barcode.ReadFromTag, r => barcode.ReadFromTag = r); break;
            case RfidTagItem rfid: BuildRfidPrint(rfid); break;
        }
    }

    private void BuildReadAndPrint(LabelItem item, Func<RfidReadSource?> get, Action<RfidReadSource?> set)
    {
        var enabled = Add(new CheckField(_context, JobStrings.Job_Ui_ReadAndPrint, () => get() is not null, v => set(v ? get() ?? new RfidReadSource() : null), rebuild: true));
        var rows = new List<Control> { enabled.View };
        if (get() is { } read)
        {
            rows.Add(Add(new ChoiceField<RfidReadSourceKind>(_context, JobStrings.Job_Ui_ReadSource,
                [(JobStrings.Job_Ui_Read_TagId, RfidReadSourceKind.TagId), (JobStrings.Job_Ui_Read_Epc, RfidReadSourceKind.Epc), (JobStrings.Job_Ui_Read_User, RfidReadSourceKind.User)],
                () => read.Source, v => read.Source = v)).View);
            rows.Add(Add(new ChoiceField<RfidReadFormat>(_context, JobStrings.Job_Ui_ReadFormat,
                [(JobStrings.Job_Ui_Format_Hex, RfidReadFormat.Hex), (JobStrings.Job_Ui_Format_Ascii, RfidReadFormat.Ascii), (JobStrings.Job_Ui_Format_Numeric, RfidReadFormat.Numeric)],
                () => read.Format, v => read.Format = v)).View);
            var start = Add(new IntegerField(_context, JobStrings.Job_Ui_ReadStart, 0, 65_535, () => read.Start, v => { read.Start = (int)v!.Value; return null; }));
            var length = Add(new IntegerField(_context, JobStrings.Job_Ui_ReadLength, 0, 65_535, () => read.Length, v => { read.Length = (int)v!.Value; return null; }));
            rows.Add(FieldLayout.Pair(start.View, length.View));
            rows.Add(Add(new ChoiceField<RfidReadUnit>(_context, JobStrings.Job_Ui_ReadUnit,
                [(JobStrings.Job_Ui_Unit_Bytes, RfidReadUnit.Bytes), (JobStrings.Job_Ui_Unit_Blocks, RfidReadUnit.Blocks)], () => read.Unit, v => read.Unit = v)).View);
            rows.Add(Add(new TextField(_context, JobStrings.Job_Ui_ReadPreview, "read-preview:" + item.Id, () => read.Preview ?? "",
                v => { read.Preview = string.IsNullOrEmpty(v) ? null : v; return null; }, placeholder: Core.Rendering.LabelRenderer.ReadPreview(read))).View);
            rows.Add(FieldLayout.Caption(JobStrings.Job_Ui_ReadHint));
        }
        AddCard(JobStrings.Job_Ui_ReadCard, rows.ToArray());
    }

    private void BuildRfidPrint(RfidTagItem rfid)
    {
        if (rfid.Fields.Count == 0) rfid.Fields.Add(new RfidDataField());
        var field = rfid.Fields[0];
        var type = Add(new ChoiceField<RfidDataType>(_context, JobStrings.Job_Ui_RfidDataType,
        [
            (JobStrings.Job_Ui_Rfid_Hex, RfidDataType.Hex), (JobStrings.Job_Ui_Rfid_Ascii, RfidDataType.Ascii), (JobStrings.Job_Ui_Rfid_Numeric, RfidDataType.Numeric),
            (JobStrings.Job_Ui_Rfid_Epc, RfidDataType.Epc), (JobStrings.Job_Ui_Rfid_Block, RfidDataType.Block),
            (JobStrings.Job_Ui_Rfid_BinaryLe, RfidDataType.BinaryLittleEndian), (JobStrings.Job_Ui_Rfid_BinaryBe, RfidDataType.BinaryBigEndian),
            (JobStrings.Job_Ui_Rfid_StringLeft, RfidDataType.StringLeft), (JobStrings.Job_Ui_Rfid_StringRight, RfidDataType.StringRight),
            (JobStrings.Job_Ui_Rfid_WideLeft, RfidDataType.WideStringLeft), (JobStrings.Job_Ui_Rfid_WideRight, RfidDataType.WideStringRight),
        ], () => field.DataType, v => field.DataType = v));
        var start = Add(new IntegerField(_context, JobStrings.Job_Ui_RfidStartBlock, 0, 65_535, () => field.StartBlock, v => { field.StartBlock = (int)v!.Value; return null; }));
        var header = Add(new TextField(_context, JobStrings.Job_Ui_RfidEpcHeader, "epc-header:" + rfid.Id, () => field.EpcHeader ?? "",
            v => { field.EpcHeader = string.IsNullOrWhiteSpace(v) ? null : v.Trim(); return null; }, live: false, placeholder: "30"));
        var lockAction = Add(new ChoiceField<RfidLockAction>(_context, JobStrings.Job_Ui_RfidLock,
        [
            (JobStrings.Job_Ui_Lock_Preserve, RfidLockAction.Preserve), (JobStrings.Job_Ui_Lock_Lock, RfidLockAction.Lock), (JobStrings.Job_Ui_Lock_Unlock, RfidLockAction.Unlock),
            (JobStrings.Job_Ui_Lock_Relock, RfidLockAction.Relock), (JobStrings.Job_Ui_Lock_PermanentLock, RfidLockAction.PermanentLock),
            (JobStrings.Job_Ui_Lock_PermanentUnlock, RfidLockAction.PermanentUnlock), (JobStrings.Job_Ui_Lock_PermanentRelock, RfidLockAction.PermanentRelock),
        ], () => field.Lock, v => field.Lock = v));
        var blocks = Add(new TextField(_context, JobStrings.Job_Ui_RfidLockBlocks, "lock-blocks:" + rfid.Id, () => field.LockBlocks ?? "",
            v =>
            {
                if (!string.IsNullOrWhiteSpace(v) && Core.Zpl.ZplWriter.BlockRanges(v) is null) return T(JobStrings.Job_Rfid_BlockList, v);
                field.LockBlocks = string.IsNullOrWhiteSpace(v) ? null : v.Trim();
                return null;
            }, live: false, placeholder: JobStrings.Job_Ui_WholeBank));
        var access = Add(new TextField(_context, JobStrings.Job_Ui_AccessPassword, "access:" + rfid.Id, () => rfid.AccessPassword ?? "",
            v => { rfid.AccessPassword = string.IsNullOrEmpty(v) ? null : v; return null; }, live: false, placeholder: "{Pin}"));
        var kill = Add(new TextField(_context, JobStrings.Job_Ui_KillPassword, "kill:" + rfid.Id, () => rfid.KillPassword ?? "",
            v => { rfid.KillPassword = string.IsNullOrEmpty(v) ? null : v; return null; }, live: false));
        IntegerField Optional(string label, long min, long max, Func<int?> get, Action<int?> set) =>
            Add(new IntegerField(_context, label, min, max, () => get(), v => { set((int?)v); return null; }, optional: true, placeholder: DesignerStrings.Designer_Props_PrinterDefault));
        var readPower = Optional(JobStrings.Job_Ui_ReadPower, 0, 30, () => rfid.ReadPower, v => rfid.ReadPower = v);
        var writePower = Optional(JobStrings.Job_Ui_WritePower, 0, 30, () => rfid.WritePower, v => rfid.WritePower = v);
        var antenna = Add(new TextField(_context, JobStrings.Job_Ui_Antenna, "antenna:" + rfid.Id, () => rfid.Antenna ?? "",
            v => { rfid.Antenna = string.IsNullOrWhiteSpace(v) ? null : v.Trim().ToUpperInvariant(); return null; }, live: false, placeholder: DesignerStrings.Designer_Props_PrinterDefault));
        var position = Add(new NumberField(_context, JobStrings.Job_Ui_ProgramPosition, NumberKind.Length, -LabelValidator.MaxSizeMm, LabelValidator.MaxSizeMm,
            () => rfid.ProgramPositionMm, v => rfid.ProgramPositionMm = v, optional: true, placeholder: DesignerStrings.Designer_Props_PrinterDefault));
        var retries = Optional(JobStrings.Job_Ui_Retries, 0, 10, () => rfid.Retries, v => rfid.Retries = v);
        var bad = Optional(JobStrings.Job_Ui_MaxBadTags, 1, 10, () => rfid.MaxBadTags, v => rfid.MaxBadTags = v);
        var voidLength = Add(new NumberField(_context, JobStrings.Job_Ui_VoidLength, NumberKind.Length, 0, LabelValidator.MaxSizeMm,
            () => rfid.VoidLengthMm, v => rfid.VoidLengthMm = v, optional: true, placeholder: DesignerStrings.Designer_Props_PrinterDefault));
        var handling = Add(new ChoiceField<RfidErrorHandling?>(_context, JobStrings.Job_Ui_ErrorHandling, WithPrinterDefault<RfidErrorHandling>(
            [(JobStrings.Job_Ui_Error_None, RfidErrorHandling.None), (JobStrings.Job_Ui_Error_Pause, RfidErrorHandling.Pause), (JobStrings.Job_Ui_Error_Error, RfidErrorHandling.Error)]),
            () => rfid.ErrorHandling, v => rfid.ErrorHandling = v));
        var feed = Add(new CheckField(_context, JobStrings.Job_Ui_FeedWithoutPrint, () => rfid.FeedWithoutPrint, v => rfid.FeedWithoutPrint = v));
        AddCard(JobStrings.Job_Ui_RfidCard, type.View, start.View, header.View, lockAction.View, blocks.View, FieldLayout.Caption(JobStrings.Job_Ui_LockHint),
            FieldLayout.Pair(access.View, kill.View), FieldLayout.Pair(readPower.View, writePower.View), FieldLayout.Pair(antenna.View, position.View),
            FieldLayout.Pair(retries.View, bad.View), voidLength.View, handling.View, feed.View, FieldLayout.Caption(JobStrings.Job_Ui_RfidHint));
    }

    // ================= Variable =================

    private void BuildVariableZpl(Variable variable)
    {
        var rows = new List<Control>();
        rows.AddRange(CodeRows(JobStrings.Job_Ui_VariableZplBefore, "var-zpl-before:" + variable.Name, () => variable.ZplBefore, c => variable.ZplBefore = c));
        rows.AddRange(CodeRows(JobStrings.Job_Ui_VariableZplAfter, "var-zpl-after:" + variable.Name, () => variable.ZplAfter, c => variable.ZplAfter = c));
        rows.Add(FieldLayout.Caption(JobStrings.Job_Ui_VariableZplHint));
        AddCard(JobStrings.Job_Ui_ZplCard, rows.ToArray());
    }
}
