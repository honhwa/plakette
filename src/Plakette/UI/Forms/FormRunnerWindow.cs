// SPDX-License-Identifier: MIT
using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Threading;
using Plakette.Core.Forms;
using Plakette.Core.Model;
using Plakette.Core.Resources;

namespace Plakette.UI.Forms;

/// <summary>
/// Ein Formular in eigenem Fenster (Formular ausführen, Kapitel 14 FO-319): Titel, Lage, Größe, Zustand und Rahmen nach den
/// Einstellungen des Formulars (FO-108 … FO-114), Schließen nur, wenn erlaubt. Mit Debugger (FO-301) zeigt rechts ein
/// Protokoll jedes Ereignis, jede Aktion, jede Schleifenrunde und jeden geänderten Wert.
/// </summary>
internal sealed class FormRunnerWindow : Window
{
    private readonly ObservableCollection<string> _trace = [];
    private bool _closingByForm;
    private bool _closeDone;
    private bool _shown;
    private bool _closedBeforeShow;

    private FormRunnerWindow(FormView view, bool debug)
    {
        View = view;
        this.SetResource(TemplatedControl.BackgroundProperty, "ApplicationBackgroundBrush");
        this.SetResource(TemplatedControl.FontFamilyProperty, "UiFont");
        this.SetResource(TemplatedControl.ForegroundProperty, "TextFillColorPrimaryBrush");
        if (debug)
        {
            var list = new ListBox { ItemsSource = _trace, Width = 360 };
            list.Classes.Add("table");
            Avalonia.Automation.AutomationProperties.SetName(list, FormStrings.Form_Ui_Debugger);
            var clear = FormUi.Button(FormStrings.Form_Ui_ClearTrace);
            clear.Click += (_, _) => _trace.Clear();
            var side = new DockPanel { Margin = new Thickness(8, 0, 0, 0) };
            var title = FormUi.Text(FormStrings.Form_Ui_Debugger, "bodyStrong");
            DockPanel.SetDock(title, Dock.Top);
            DockPanel.SetDock(clear, Dock.Bottom);
            side.Children.Add(title);
            side.Children.Add(clear);
            side.Children.Add(list);
            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
            grid.Children.Add(view);
            Grid.SetColumn(side, 1);
            grid.Children.Add(side);
            Content = grid;
        }
        else Content = view;
        view.CloseRequested += () =>
        {
            _closingByForm = true;
            // Schon beim Laden geschlossen (Aktion „Formular schließen“ im Ereignis „geladen“): das Fenster wird gar nicht
            // erst gezeigt – ein geschlossenes Fenster lässt sich nicht mehr zeigen (OpenAsync)
            if (!_shown)
            {
                _closedBeforeShow = true;
                return;
            }
            Close();
        };
        view.Rebuilt += ApplyForm;
        Closing += OnClosing;
    }

    /// <summary>Die Fläche des Formulars.</summary>
    public FormView View { get; }

    /// <summary>Die Einträge des Debuggers (Tests).</summary>
    internal IReadOnlyList<string> TraceLines => _trace;

    /// <summary>Das Formular hat sich schon beim Laden geschlossen; das Fenster wurde nie gezeigt.</summary>
    internal bool ClosedBeforeShow => _closedBeforeShow;

    /// <summary>
    /// Öffnet das Formular (null = Startformular) in einem eigenen Fenster; Werte von außen vorbelegt (FO-321). Schließt
    /// sich das Formular schon beim Laden, bleibt das Fenster ungezeigt (<see cref="ClosedBeforeShow"/>, nicht sichtbar).
    /// </summary>
    public static async Task<FormRunnerWindow> OpenAsync(Window? owner, AppState state, LabelDocument document, string? path, string? formId,
        IReadOnlyDictionary<string, string>? presets, bool debug)
    {
        var view = new FormView(state, FormAppServices.For(state), FormAppServices.Policy(state));
        var window = new FormRunnerWindow(view, debug);
        await view.OpenAsync(document, path, formId, presets, trace: debug);
        if (debug && view.Session is { } session)
        {
            foreach (var entry in session.Trace) window.Add(entry);
            session.Traced += entry => Dispatcher.UIThread.Post(() => window.Add(entry));
        }
        window.ApplyForm();
        if (window._closedBeforeShow)
        {
            await window.CloseUnshownAsync();
            return window;
        }
        window._shown = true;
        if (owner is not null && owner.IsVisible) window.Show(owner);
        else window.Show();
        return window;
    }

    /// <summary>Beendet das nie gezeigte Formular: Ereignis „schließen“, Zeitgeber und Schnittstellen (wie beim Schließen).</summary>
    private async Task CloseUnshownAsync()
    {
        try
        {
            await View.CloseAsync();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            System.Diagnostics.Trace.TraceWarning($"Plakette: Formular beim Schließen: {ex.GetType().Name}");
        }
        _closeDone = true;
    }

    private void Add(FormTraceEntry entry)
    {
        string kind = FormStrings.ResourceManager.GetString("Form_Ui_Trace_" + entry.Kind, FormStrings.Culture) ?? entry.Kind.ToString();
        _trace.Add(new string(' ', entry.Depth * 2) + kind + ": " + entry.Text);
        while (_trace.Count > FormSession.MaxTrace) _trace.RemoveAt(0);
    }

    /// <summary>Fenstereinstellungen des Formulars übernehmen.</summary>
    private void ApplyForm()
    {
        if (View.Session?.Current is not { } form) return;
        string title = form.Get("title") is { Length: > 0 } t ? View.Session.RenderOrRaw(t) : form.Name.Length > 0 ? form.Name : form.Id;
        Title = title;
        Width = Math.Max(100, FormAccess.ToDouble(form.Get("width"), 800));
        Height = Math.Max(100, FormAccess.ToDouble(form.Get("height"), 600));
        CanResize = FormAccess.IsTrue(form.Get("allowResize"));
        WindowDecorations = FormAccess.IsTrue(form.Get("showTitleBar")) ? Avalonia.Controls.WindowDecorations.Full : Avalonia.Controls.WindowDecorations.BorderOnly;
        WindowState = form.Get("windowState") == "maximized" ? WindowState.Maximized : WindowState.Normal;
        switch (form.Get("windowPosition"))
        {
            case "screenCenter" or "desktopCenter":
                WindowStartupLocation = WindowStartupLocation.CenterScreen;
                break;
            default:
                WindowStartupLocation = WindowStartupLocation.Manual;
                Position = new PixelPoint(FormAccess.ToInt(form.Get("left"), 10), FormAccess.ToInt(form.Get("top"), 10));
                break;
        }
    }

    private async void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        if (_closeDone) return;
        bool allowed = _closingByForm || View.Session?.Current is not { } form || FormAccess.IsTrue(form.Get("allowClose"));
        e.Cancel = true;
        if (!allowed) return;
        try
        {
            await View.CloseAsync();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            System.Diagnostics.Trace.TraceWarning($"Plakette: Formular beim Schließen: {ex.GetType().Name}");
        }
        _closeDone = true;
        Close();
    }
}
