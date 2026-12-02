// SPDX-License-Identifier: MIT
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using Plakette.Core.Data;
using Plakette.Core.Model;
using Plakette.Core.Production;
using Plakette.Core.Resources;

namespace Plakette.UI.Designer;

// B19: Stapeldruck mit Kopf- und Fußetikett (Kapitel 14 UI-830 … UI-834, DR-120 … DR-126, NL-021, OB-073) und Variablen aus
// einer Auftragsdatei übernehmen (DA-316, DF-018)
internal sealed partial class PropertyPanel
{
    /// <summary>Die Karte „Stapeldruck“ und „Variablen aus Auftragsdatei“ am Etikett.</summary>
    private void BuildBatch(LabelDocument document)
    {
        var setup = _session.Setup;
        var label = _session.CurrentLabel;
        BatchSettings? Batch() => setup.Print?.Batch;

        var enabled = Add(new CheckField(_context, ProductionStrings.Production_Batch_Enable, () => Batch() is not null, v =>
        {
            setup.Print ??= new PrintOptions();
            setup.Print.Batch = v ? new BatchSettings() : null;
        }, rebuild: true));
        var rows = new List<Control> { enabled.View };
        if (Batch() is { } batch)
        {
            var mode = Add(new ChoiceField<BatchMode>(_context, ProductionStrings.Production_Batch_Mode,
            [
                (ProductionStrings.Production_Batch_ModeWholeJob, BatchMode.WholeJob),
                (ProductionStrings.Production_Batch_ModeFixedCount, BatchMode.FixedCount),
                (ProductionStrings.Production_Batch_ModeVariableQuantity, BatchMode.VariableQuantity),
                (ProductionStrings.Production_Batch_ModeOnVariableChange, BatchMode.OnVariableChange),
            ], () => batch.Mode, v => batch.Mode = v, rebuild: true));
            rows.Add(mode.View);
            if (batch.Mode == BatchMode.FixedCount)
            {
                var count = Add(new IntegerField(_context, ProductionStrings.Production_Batch_Count, 1, Core.Zpl.ZplWriter.MaxQuantity,
                    () => batch.Count, v => { batch.Count = (int)(v ?? 1); return null; }));
                rows.Add(count.View);
            }
            if (batch.Mode is BatchMode.VariableQuantity or BatchMode.OnVariableChange)
            {
                var names = (label.Variables ?? []).Where(v => v is not null).Select(v => v.Name)
                    .Concat((label.Functions ?? []).Where(f => f is not null).Select(f => f.Name ?? "")).Where(n => n.Length > 0).ToList();
                var choices = new List<(string, string?)> { (ProductionStrings.Production_Batch_NoVariable, null) };
                choices.AddRange(names.Select(n => (n, (string?)n)));
                if (batch.VariableName is { Length: > 0 } current && !names.Contains(current, StringComparer.OrdinalIgnoreCase)) choices.Add((current, current));
                var variable = Add(new ChoiceField<string?>(_context, ProductionStrings.Production_Batch_Variable, choices,
                    () => batch.VariableName, v => batch.VariableName = v));
                rows.Add(variable.View);
            }
            var action = Add(new ChoiceField<BatchAction>(_context, ProductionStrings.Production_Batch_Action,
            [
                (ProductionStrings.Production_Batch_ActionNone, BatchAction.None),
                (ProductionStrings.Production_Batch_ActionPause, BatchAction.Pause),
                (ProductionStrings.Production_Batch_ActionFeed, BatchAction.FeedBlank),
            ], () => batch.Action, v => batch.Action = v));
            rows.Add(action.View);

            // Bedingung: Stapel (mit Kopf- und Fußetikett) nur, wenn … (Vergleich wie bei Objekten)
            var left = Add(new TextField(_context, ProductionStrings.Production_Batch_ConditionLeft, "batch.condition.left",
                () => batch.Condition?.Left ?? "", v => { SetCondition(batch, v, null); return null; }, placeholder: "{Name}"));
            var right = Add(new TextField(_context, ProductionStrings.Production_Batch_ConditionRight, "batch.condition.right",
                () => batch.Condition?.Right ?? "", v => { SetCondition(batch, null, v); return null; }));
            rows.Add(left.View);
            rows.Add(right.View);

            bool hasHeader = label.FindPage(PageRole.Header, PageSide.Front) is not null;
            bool hasFooter = label.FindPage(PageRole.Footer, PageSide.Front) is not null;
            rows.Add(new InfoField(() => hasHeader || hasFooter
                ? string.Format(System.Globalization.CultureInfo.CurrentCulture, ProductionStrings.Production_Batch_Pages,
                    hasHeader ? ProductionStrings.Production_Report_Success : ProductionStrings.Production_Report_NoSuccess,
                    hasFooter ? ProductionStrings.Production_Report_Success : ProductionStrings.Production_Report_NoSuccess)
                : ProductionStrings.Production_Batch_NoPages).View);
            if (!hasHeader) rows.Add(ActionButton(ProductionStrings.Production_Batch_AddHeader, "", () => _session.AddPage(PageRole.Header, PageSide.Front)));
            if (!hasFooter) rows.Add(ActionButton(ProductionStrings.Production_Batch_AddFooter, "", () => _session.AddPage(PageRole.Footer, PageSide.Front)));
        }
        AddCard(ProductionStrings.Production_Batch_Card, rows.ToArray());

        // Datenquellen aus einer Auftragsdatei (Oracle-WMS-XML, eigenes XML, JSON, CSV, Befehle) als Eingaben anlegen
        AddCard(ProductionStrings.Production_Import_Card,
            ActionButton(ProductionStrings.Production_Import_Button, "", () => Ui.Run(_session.State, ImportVariablesAsync, ProductionStrings.Production_Import_Button)));
    }

    private static void SetCondition(BatchSettings batch, string? left, string? right)
    {
        var condition = batch.Condition ?? new LabelCondition();
        if (left is not null) condition.Left = left;
        if (right is not null) condition.Right = right;
        batch.Condition = condition.Left.Length == 0 && condition.Right.Length == 0 && condition.Formula is null ? null : condition;
    }

    /// <summary>Wählt eine Auftragsdatei und legt für jeden ihrer Namen, den es noch nicht gibt, eine Eingabe-Variable an.</summary>
    private async Task ImportVariablesAsync()
    {
        if (TopLevel.GetTopLevel(this)?.StorageProvider is not { CanOpen: true } storage) return;
        var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = ProductionStrings.Production_Import_Button,
            AllowMultiple = false,
            FileTypeFilter =
            [
                new FilePickerFileType(ProductionStrings.Production_Import_FileType) { Patterns = ["*.xml", "*.json", "*.csv", "*.txt", "*.job"] },
                FilePickerFileTypes.All,
            ],
        });
        if (files.Count == 0 || files[0].TryGetLocalPath() is not { } path) return;
        ImportVariablesFrom(path);
    }

    /// <summary>Legt die Eingaben aus der Auftragsdatei an (Tests rufen es direkt); Meldung mit der Zahl der neuen Variablen.</summary>
    internal int ImportVariablesFrom(string path)
    {
        IReadOnlyList<string> names;
        try
        {
            var bytes = File.ReadAllBytes(path);
            if (bytes.Length > CommandFiles.MaxBytes) throw new CommandFileException(string.Format(System.Globalization.CultureInfo.CurrentCulture, ProductionStrings.Production_Command_TooLarge, CommandFiles.MaxBytes / (1024 * 1024)));
            names = CommandFiles.VariableNames(CommandFiles.Decode(bytes), path);
        }
        catch (Exception ex) when (ex is CommandFileException or IOException or UnauthorizedAccessException)
        {
            _session.State.Report(NoticeKind.Error, ex.Message);
            return 0;
        }
        var label = _session.CurrentLabel;
        var known = new HashSet<string>((label.Variables ?? []).Where(v => v is not null).Select(v => v.Name)
            .Concat((label.Functions ?? []).Where(f => f is not null).Select(f => f.Name ?? ""))
            .Concat((label.Databases ?? []).Where(d => d is not null).Select(d => d.Name ?? "")), StringComparer.OrdinalIgnoreCase);
        var added = names.Where(n => Variable.IsValidName(n) && known.Add(n)).ToList();
        if (added.Count > 0)
            _session.Edit(_ =>
            {
                foreach (var name in added) (label.Variables ??= []).Add(new PromptVariable { Name = name, Prompt = name });
            });
        _session.State.Report(added.Count > 0 ? NoticeKind.Success : NoticeKind.Info,
            string.Format(System.Globalization.CultureInfo.CurrentCulture, ProductionStrings.Production_Import_Done, added.Count, names.Count - added.Count));
        RequestRebuild();
        return added.Count;
    }
}
