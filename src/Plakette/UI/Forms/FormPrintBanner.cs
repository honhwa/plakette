// SPDX-License-Identifier: MIT
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Plakette.Core.Forms;
using Plakette.Core.Resources;

namespace Plakette.UI.Forms;

/// <summary>
/// Hinweis auf der Seite Drucken, wenn das Etikett ein eigenes Druck- bzw. Store-Formular hat (Kapitel 14 OB-082, OB-083,
/// FO-039, NL-018): Knopf öffnet das Formular statt des eingebauten Druckdialogs, mit dem Etikett vorbelegt (FO-321).
/// </summary>
internal sealed class FormPrintBanner : Border
{
    private readonly AppState _state;
    private readonly TextBlock _text = FormUi.Text("", "body");
    private readonly Button _print = FormUi.Button(FormStrings.Form_Ui_OpenPrintForm, "", accent: true);
    private readonly Button _store = FormUi.Button(FormStrings.Form_Ui_OpenStoreForm);

    private FormPrintBanner(AppState state)
    {
        _state = state;
        Classes.Add("card");
        Padding = new Thickness(16, 10);
        Margin = new Thickness(0, 0, 0, 12);
        _print.Name = "OpenPrintForm";
        _store.Name = "OpenStoreForm";
        _print.Click += (_, _) => _ = OpenAsync(store: false);
        _store.Click += (_, _) => _ = OpenAsync(store: true);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 8, 0, 0) };
        buttons.Children.Add(_print);
        buttons.Children.Add(_store);
        var panel = new StackPanel();
        panel.Children.Add(_text);
        panel.Children.Add(buttons);
        Child = panel;
        this.WhileAttached(() => { state.DocumentChanged += Update; Update(); }, () => state.DocumentChanged -= Update);
    }

    /// <summary>Setzt den Hinweis oben in die Seite.</summary>
    public static FormPrintBanner Attach(AppState state, Panel page)
    {
        var banner = new FormPrintBanner(state);
        page.Children.Insert(0, banner);
        return banner;
    }

    /// <summary>Zeigt bzw. verbirgt den Hinweis nach dem offenen Etikett.</summary>
    internal void Update()
    {
        var label = _state.Document.PrimaryLabel;
        var print = _state.Document.Forms.FirstOrDefault(f => string.Equals(f.Id, label.PrintFormId, StringComparison.OrdinalIgnoreCase));
        var store = _state.Document.Forms.FirstOrDefault(f => string.Equals(f.Id, label.StoreFormId, StringComparison.OrdinalIgnoreCase));
        IsVisible = print is not null || store is not null;
        _print.IsVisible = print is not null;
        _store.IsVisible = store is not null;
        _text.Text = print is not null ? string.Format(CultureInfo.CurrentCulture, FormStrings.Form_Ui_OwnPrintForm, print.Name.Length > 0 ? print.Name : print.Id) : "";
    }

    /// <summary>Öffnet das Druck- bzw. Store-Formular des Etiketts in eigenem Fenster.</summary>
    internal async Task<FormRunnerWindow?> OpenAsync(bool store)
    {
        var label = _state.Document.PrimaryLabel;
        var id = store ? label.StoreFormId : label.PrintFormId;
        if (id is null) return null;
        var presets = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [BuiltInForms.LabelVariable] = label.Id };
        if (_state.ActivePrinter is { } printer) presets[BuiltInForms.PrinterVariable] = printer.Name;
        try
        {
            return await FormRunnerWindow.OpenAsync(TopLevel.GetTopLevel(this) as Window, _state, _state.Document, _state.DocumentPath, id, presets, debug: false);
        }
        catch (FormActionException ex)
        {
            _state.Report(NoticeKind.Error, ex.Message);
            return null;
        }
    }
}
