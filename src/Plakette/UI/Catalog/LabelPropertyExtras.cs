// SPDX-License-Identifier: MIT
using System.Globalization;
using Avalonia.Controls;
using Avalonia.Layout;
using Plakette.Core.Model;
using Plakette.Core.Resources;

namespace Plakette.UI.Catalog;

// Zusammenführung B11 mit B10 und B19: kleine Reiter der Etiketteigenschaften für Einstellungen, die im Designer schon
// eigene Karten haben (Schneidwerk und eigene Befehle von B10, Stapeldruck von B19). Die Felder bearbeiten die Kopie des
// Dialogs (LabelProperties.Change), OK übernimmt sie mit einem Rückgängig-Schritt.

/// <summary>Reiter „Schneidwerk“ (B10): ein/aus, Art des Schnitts, Anzahl, nach dem letzten Etikett.</summary>
internal sealed class CutterPropertyPage(LabelProperties model) : PropertyPage(model)
{
    private CheckBox? _enabled, _afterLast;
    private ComboBox? _mode;
    private TextBox? _count;

    public override string Key => "cutter";
    public override string Title => JobStrings.Job_Ui_CutterCard;

    protected override Control Build()
    {
        var stack = Stack();
        _enabled = new CheckBox { Content = JobStrings.Job_Ui_CutterEnabled, IsChecked = Model.Setup.Cutter is not null };
        _enabled.IsCheckedChanged += (_, _) =>
        {
            bool on = _enabled.IsChecked == true;
            Model.Change(l => l.Setup.Cutter = on ? l.Setup.Cutter ?? new CutterSettings() : null);
            Refresh();
        };
        stack.Children.Add(_enabled);
        _mode = CatalogUi.Choice(
        [
            (JobStrings.Job_Ui_Cut_EndOfJob, CutMode.EndOfJob),
            (JobStrings.Job_Ui_Cut_EveryN, CutMode.EveryN),
            (JobStrings.Job_Ui_Cut_OnChange, CutMode.OnVariableChange),
            (JobStrings.Job_Ui_Cut_Quantity, CutMode.VariableQuantity),
        ], Model.Setup.Cutter?.Mode ?? CutMode.EndOfJob, mode => Model.Change(l => { if (l.Setup.Cutter is { } c) c.Mode = mode; }));
        stack.Children.Add(CatalogUi.Labeled(JobStrings.Job_Ui_CutMode, _mode));
        _count = new TextBox { MaxWidth = 120, HorizontalAlignment = HorizontalAlignment.Left, Text = (Model.Setup.Cutter?.Count ?? 1).ToString(CultureInfo.CurrentCulture) };
        _count.TextChanged += (_, _) => Commit();
        stack.Children.Add(CatalogUi.Labeled(JobStrings.Job_Ui_CutCount, _count));
        _afterLast = new CheckBox { Content = JobStrings.Job_Ui_CutAfterLast, IsChecked = Model.Setup.Cutter?.CutAfterLast ?? true };
        _afterLast.IsCheckedChanged += (_, _) => Model.Change(l => { if (l.Setup.Cutter is { } c) c.CutAfterLast = _afterLast.IsChecked == true; });
        stack.Children.Add(_afterLast);
        Refresh();
        return stack;
    }

    public override void Refresh()
    {
        bool on = Model.Setup.Cutter is not null;
        if (_mode is not null) _mode.IsEnabled = on;
        if (_count is not null) _count.IsEnabled = on;
        if (_afterLast is not null) _afterLast.IsEnabled = on;
    }

    public override string? Commit()
    {
        if (Model.Setup.Cutter is not { } cutter || _count is null) return null;
        if (!int.TryParse(_count.Text?.Trim(), NumberStyles.Integer, CultureInfo.CurrentCulture, out int count) || count is < 1 or > 99_999)
            return string.Format(CultureInfo.CurrentCulture, CliStrings.Cli_NumberOutOfRange, JobStrings.Job_Ui_CutCount, _count.Text, 1, 99_999);
        if (cutter.Count != count) Model.Change(l => l.Setup.Cutter!.Count = count);
        return null;
    }
}

/// <summary>Reiter „Eigene Befehle“ (B10): ZPL vor und nach dem Etikett.</summary>
internal sealed class CustomCodePropertyPage(LabelProperties model) : PropertyPage(model)
{
    private TextBox? _before, _after;

    public override string Key => "customCode";
    public override string Title => JobStrings.Job_Ui_ZplCard;

    protected override Control Build()
    {
        var stack = Stack();
        _before = Code(Model.Setup.ZplBefore);
        _after = Code(Model.Setup.ZplAfter);
        // Jede Eingabe gleich in die Kopie (der Dialog prüft beim OK nur den sichtbaren Reiter)
        _before.TextChanged += (_, _) => Commit();
        _after.TextChanged += (_, _) => Commit();
        stack.Children.Add(CatalogUi.Labeled(JobStrings.Job_Ui_ZplBefore, _before));
        stack.Children.Add(CatalogUi.Labeled(JobStrings.Job_Ui_ZplAfter, _after));
        stack.Children.Add(CatalogUi.Text(JobStrings.Job_Ui_ZplHint, "caption"));
        return stack;
    }

    private static TextBox Code(CustomCode? code) => new()
    {
        AcceptsReturn = true,
        MinHeight = 64,
        FontFamily = new Avalonia.Media.FontFamily("Consolas, Menlo, monospace"),
        Text = code is { Enabled: true } ? code.Code : "",
    };

    public override string? Commit()
    {
        if (_before is null || _after is null) return null;
        static CustomCode? Of(string? text) => string.IsNullOrWhiteSpace(text) ? null : new CustomCode { Code = text.Trim() };
        string? before = _before.Text, after = _after.Text;
        if (!Same(Model.Setup.ZplBefore, before) || !Same(Model.Setup.ZplAfter, after))
            Model.Change(l => { l.Setup.ZplBefore = Of(before); l.Setup.ZplAfter = Of(after); });
        return null;
    }

    private static bool Same(CustomCode? code, string? text) =>
        string.Equals(code is { Enabled: true } ? code.Code : "", (text ?? "").Trim(), StringComparison.Ordinal);
}

/// <summary>Reiter „Stapeldruck“ (B19): ein/aus, Art, Anzahl, Aktion am Ende des Stapels.</summary>
internal sealed class BatchPropertyPage(LabelProperties model) : PropertyPage(model)
{
    private CheckBox? _enabled;
    private ComboBox? _mode, _action;
    private TextBox? _count;

    public override string Key => "batch";
    public override string Title => ProductionStrings.Production_Batch_Enable;

    protected override Control Build()
    {
        var stack = Stack();
        _enabled = new CheckBox { Content = ProductionStrings.Production_Batch_Enable, IsChecked = Model.Setup.Print?.Batch is not null };
        _enabled.IsCheckedChanged += (_, _) =>
        {
            bool on = _enabled.IsChecked == true;
            Model.Change(l =>
            {
                l.Setup.Print ??= new PrintOptions();
                l.Setup.Print.Batch = on ? l.Setup.Print.Batch ?? new BatchSettings() : null;
            });
            Refresh();
        };
        stack.Children.Add(_enabled);
        _mode = CatalogUi.Choice(
        [
            (ProductionStrings.Production_Batch_ModeWholeJob, BatchMode.WholeJob),
            (ProductionStrings.Production_Batch_ModeFixedCount, BatchMode.FixedCount),
            (ProductionStrings.Production_Batch_ModeVariableQuantity, BatchMode.VariableQuantity),
            (ProductionStrings.Production_Batch_ModeOnVariableChange, BatchMode.OnVariableChange),
        ], Model.Setup.Print?.Batch?.Mode ?? BatchMode.WholeJob, mode => Model.Change(l => { if (l.Setup.Print?.Batch is { } b) b.Mode = mode; }));
        stack.Children.Add(CatalogUi.Labeled(ProductionStrings.Production_Batch_Mode, _mode));
        _count = new TextBox { MaxWidth = 120, HorizontalAlignment = HorizontalAlignment.Left, Text = (Model.Setup.Print?.Batch?.Count ?? 1).ToString(CultureInfo.CurrentCulture) };
        _count.TextChanged += (_, _) => Commit();
        stack.Children.Add(CatalogUi.Labeled(ProductionStrings.Production_Batch_Count, _count));
        _action = CatalogUi.Choice(
        [
            (ProductionStrings.Production_Batch_ActionNone, BatchAction.None),
            (ProductionStrings.Production_Batch_ActionPause, BatchAction.Pause),
            (ProductionStrings.Production_Batch_ActionFeed, BatchAction.FeedBlank),
        ], Model.Setup.Print?.Batch?.Action ?? BatchAction.None, action => Model.Change(l => { if (l.Setup.Print?.Batch is { } b) b.Action = action; }));
        stack.Children.Add(CatalogUi.Labeled(ProductionStrings.Production_Batch_Action, _action));
        Refresh();
        return stack;
    }

    public override void Refresh()
    {
        bool on = Model.Setup.Print?.Batch is not null;
        if (_mode is not null) _mode.IsEnabled = on;
        if (_count is not null) _count.IsEnabled = on;
        if (_action is not null) _action.IsEnabled = on;
    }

    public override string? Commit()
    {
        if (Model.Setup.Print?.Batch is not { } batch || _count is null) return null;
        if (!int.TryParse(_count.Text?.Trim(), NumberStyles.Integer, CultureInfo.CurrentCulture, out int count) || count is < 1 or > 99_999)
            return string.Format(CultureInfo.CurrentCulture, CliStrings.Cli_NumberOutOfRange, ProductionStrings.Production_Batch_Count, _count.Text, 1, 99_999);
        if (batch.Count != count) Model.Change(l => l.Setup.Print!.Batch!.Count = count);
        return null;
    }
}
