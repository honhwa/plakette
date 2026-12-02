// SPDX-License-Identifier: MIT
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Plakette.Core.Catalog;
using Plakette.Core.Data;
using Plakette.Core.Model;
using Plakette.Core.Resources;

namespace Plakette.UI.Catalog;

/// <summary>
/// Etikett-Prüfung vor dem Druck (E9, IC-440): findet sie etwas, zeigt ein Dialog die Befunde mit „Beheben“ (als Schritt
/// im Designer, rückgängig zu machen), „Trotzdem drucken“ und „Abbrechen“. Ausschalten in den Einstellungen
/// (<c>CheckBeforePrint</c>).
/// </summary>
internal static class PrintCheck
{
    /// <summary>Antwort des Dialogs (Tests: ohne Fenster; die Liste kann Behebungen anwenden).</summary>
    internal static Func<Visual, CheckList, Task<bool>>? Confirm { get; set; }

    /// <summary>Prüft das offene Etikett mit den Werten des Drucks; true = drucken.</summary>
    public static async Task<bool> AllowAsync(Visual owner, AppState state, DataContext? context, IClock clock, IReadOnlyDictionary<string, string> prompts)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (!state.Settings.CheckBeforePrint) return true;
        IReadOnlyList<LabelCheckIssue> Run() => LabelCheck.Run(state.Document, new LabelCheckOptions
        {
            Catalog = state.Stocks,
            Printers = state.Settings.Printers,
            Clock = clock,
            Context = context,
            PromptValues = prompts,
            CheckRecords = true,
            IncludeValidation = false,
        });
        var issues = Run();
        if (issues.Count == 0) return true;
        var list = new CheckList(null, issue => Fix(owner, state, issue));
        list.Show(issues);
        list.Fixed += () => list.Show(Run());
        return await (Confirm ?? ShowAsync)(owner, list);
    }

    /// <summary>Behebt im Designer (ein Schritt für Rückgängig); ohne Designer direkt am Etikett.</summary>
    private static bool Fix(Visual owner, AppState state, LabelCheckIssue issue)
    {
        if (TopLevel.GetTopLevel(owner) is MainWindow window && window.PageFor("designer") is Pages.DesignerPage designer)
            return designer.Session.Edit(_ => LabelCheck.Apply(new LabelDocument { Labels = [state.Document.PrimaryLabel] }, issue),
                description: issue.FixText ?? CatalogStrings.Catalog_Check_Fix);
        bool changed = LabelCheck.Apply(state.Document, issue);
        if (changed) state.MarkEdited();
        return changed;
    }

    private static async Task<bool> ShowAsync(Visual owner, CheckList list)
    {
        var window = CatalogUi.NewWindow(CatalogStrings.Catalog_PrintCheck_Title, 640, 460);
        bool print = false;
        var go = CatalogUi.Button(CatalogStrings.Catalog_PrintCheck_Print, "", accent: true);
        var cancel = CatalogUi.Button(CatalogStrings.Catalog_Dialog_Cancel);
        go.Click += (_, _) => { print = true; window.Close(); };
        cancel.Click += (_, _) => window.Close();
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        buttons.Children.Add(go);
        buttons.Children.Add(cancel);
        var root = new DockPanel { Margin = new Thickness(20) };
        var text = CatalogUi.Text(CatalogStrings.Catalog_PrintCheck_Text);
        text.Margin = new Thickness(0, 0, 0, 10);
        DockPanel.SetDock(text, Dock.Top);
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(text);
        root.Children.Add(buttons);
        root.Children.Add(new ScrollViewer { Content = list });
        window.Content = root;
        window.Opened += (_, _) => cancel.Focus();
        await CatalogUi.ShowAsync(window, owner);
        return print;
    }
}
