// SPDX-License-Identifier: MIT
using Avalonia.Controls;
using Avalonia.Threading;
using Plakette.Core.Resources;

namespace Plakette.UI;

/// <summary>Eine Seite rechts im Hauptfenster.</summary>
internal interface IPage
{
    /// <summary>Seite wird sichtbar (auch: Fenster wieder eingeblendet).</summary>
    void OnShown();

    /// <summary>Seite wird verlassen oder das Fenster ausgeblendet.</summary>
    void OnHidden();

    /// <summary>Definierten Zustand für <c>--screenshots</c> herstellen und warten, bis alles geladen ist.</summary>
    Task PrepareScreenshotAsync();
}

internal static class Ui
{
    /// <summary>Eigenschaft an eine Ressource binden (folgt Hell/Dunkel) – wie SetResourceReference in WPF.</summary>
    public static void SetResource(this Avalonia.StyledElement element, Avalonia.AvaloniaProperty property, string key) =>
        element.Bind(property, element.GetResourceObservable(key));

    /// <summary>
    /// Startet Arbeit aus einem Ereignis heraus. Fehler werden als Meldung gezeigt statt abzustürzen – außer im
    /// Screenshot-Modus, dort sollen sie den Lauf sichtbar abbrechen.
    /// </summary>
    public static async void Run(AppState state, Func<Task> work, string failure)
    {
        try
        {
            await work();
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex) when (!state.Strict)
        {
            state.Report(NoticeKind.Error, string.Format(Strings.App_Ui_Failure, failure, ex.Message));
        }
    }

    /// <summary>
    /// Abos an langlebigen Ereignissen (z. B. von <see cref="AppState"/>) nur, solange <paramref name="control"/> im
    /// Baum hängt: <paramref name="subscribe"/> beim Anhängen, <paramref name="unsubscribe"/> beim Lösen – so hält der
    /// Zustand eine geschlossene oder herausgenommene Seite nicht fest. Jedes läuft nur im Wechsel mit dem anderen.
    /// </summary>
    public static void WhileAttached(this Control control, Action subscribe, Action unsubscribe)
    {
        bool attached = false;
        control.AttachedToVisualTree += (_, _) =>
        {
            if (attached) return;
            attached = true;
            subscribe();
        };
        control.DetachedFromVisualTree += (_, _) =>
        {
            if (!attached) return;
            attached = false;
            unsubscribe();
        };
    }

    /// <summary>Wartet, bis Layout und anstehende Arbeit erledigt sind (für Screenshots).</summary>
    public static async Task IdleAsync()
    {
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
    }
}
