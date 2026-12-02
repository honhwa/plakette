// SPDX-License-Identifier: MIT
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Plakette.Core.Model;
using Plakette.Core.Resources;

namespace Plakette.UI.Forms;

/// <summary>
/// Die Bilder von „Nur das Formular“ für <c>--screenshots</c> (Spezifikation §7 C19): der Dialog „Verknüpfung erstellen“
/// mit dem Hinweis auf den Temp-Ordner und die kleine Meldung, wenn das Formular nicht starten kann. Angelegt wird nichts.
/// </summary>
internal static class FormOnlyScreenshots
{
    /// <summary>Die Namen der Bilder (ohne Theme und Endung), in der Reihenfolge der Aufnahme.</summary>
    internal static readonly string[] Names = ["formular-verknuepfung", "nur-formular-fehler"];

    /// <summary>Nimmt die Bilder auf; Rückgabe = Zahl der geschriebenen Dateien.</summary>
    /// <param name="state">Der Demo-Zustand.</param>
    /// <param name="save">Speichert ein Fenster unter einem Namen (ohne Theme und Endung) und gibt 1 zurück.</param>
    /// <param name="open">Öffnet ein weiteres Fenster in fester Größe (Breite, Höhe).</param>
    public static async Task<int> RunAsync(AppState state, Func<Window, string, int> save, Func<Window, double, double, Window> open)
    {
        int written = 0;
        var form = new FormDefinition { Id = "station", Name = FormStrings.Form_BuiltIn_StationName };
        var dialog = FormShortcutDialog.ForScreenshot(state, form, DemoDesktop, DemoTempFile);
        written += await ShotAsync(dialog.Window, "formular-verknuepfung", 560, 440, save, open);
        var error = FormOnlyStart.ErrorWindow(string.Format(CultureInfo.CurrentCulture, FormStrings.Form_FormOnly_UnknownForm, "station.plakette", "versand"));
        written += await ShotAsync(error, "nur-formular-fehler", 480, 200, save, open);
        return written;
    }

    // Beispielordner nur fürs Bild (kein echter Pfad des Benutzers)
    private static string DemoDesktop => OperatingSystem.IsWindows() ? @"C:\Users\Anna\Desktop" : "/home/anna/Desktop";

    private static string DemoTempFile => OperatingSystem.IsWindows() ? @"C:\Users\Anna\AppData\Local\Temp\station.plakette" : "/tmp/station.plakette";

    private static async Task<int> ShotAsync(Window window, string name, double width, double height, Func<Window, string, int> save, Func<Window, double, double, Window> open)
    {
        open(window, width, height);
        try
        {
            window.UpdateLayout();
            // Höhe nach dem Inhalt (die Fenster passen sich sonst selbst an, SizeToContent.Height); height ist die Obergrenze
            if (window.Content is Control content)
            {
                content.Measure(new Size(width, double.PositiveInfinity));
                if (content.DesiredSize.Height is > 0 and var fitted && fitted < height)
                {
                    window.Height = Math.Ceiling(fitted);
                    window.UpdateLayout();
                }
            }
            await Ui.IdleAsync();
            // Fluent-Übergänge zu Ende laufen lassen
            await Task.Delay(300);
            await Ui.IdleAsync();
            return save(window, name);
        }
        finally
        {
            window.Close();
        }
    }
}
