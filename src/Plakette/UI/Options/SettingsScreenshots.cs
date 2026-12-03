// SPDX-License-Identifier: MIT
using Avalonia.Controls;
using Plakette.Core.Resources;
using Plakette.UI.Pages;

namespace Plakette.UI.Options;

/// <summary>
/// Die Bilder der Seite Einstellungen für <c>--screenshots</c>: die Suche (Treffer „Werbung auf dem Testetikett“) und der
/// Auftrag „An Ihre KI auslagern“ (über die Suche nach seinem Titel gefunden). Danach ist das Suchfeld wieder leer.
/// </summary>
internal static class SettingsScreenshots
{
    /// <summary>Die Namen der Bilder (ohne Theme und Endung), in der Reihenfolge der Aufnahme.</summary>
    internal static readonly string[] Names = ["einstellungen-suche", "einstellungen-ki-auslagern"];

    /// <summary>Nimmt die Bilder auf; Rückgabe = Zahl der geschriebenen Dateien.</summary>
    /// <param name="window">Das Hauptfenster der Aufnahme.</param>
    /// <param name="save">Speichert ein Fenster unter einem Namen (ohne Theme und Endung) und gibt 1 zurück.</param>
    public static async Task<int> RunAsync(MainWindow window, Func<Window, string, int> save)
    {
        ArgumentNullException.ThrowIfNull(window);
        ArgumentNullException.ThrowIfNull(save);
        await window.PrepareScreenshotAsync("einstellungen");
        var page = (SettingsPage)window.PageFor("einstellungen");
        int written = 0;
        try
        {
            foreach (var (search, name) in new[] { (OptionsStrings.Options_Field_TestLabelBranding, Names[0]), (LiveStrings.Live_Settings_Setup, Names[1]) })
            {
                page.SetSearchText(search);
                // Fluent-Übergänge zu Ende laufen lassen
                await Task.Delay(300);
                await Ui.IdleAsync();
                written += save(window, name);
            }
        }
        finally
        {
            page.SetSearchText("");
        }
        return written;
    }
}
