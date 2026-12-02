// SPDX-License-Identifier: MIT
using Avalonia.Controls;
using Avalonia.Threading;
using Plakette.Core.Model;
using Plakette.Core.Printing;
using Plakette.Core.Printing.Languages;
using Plakette.Core.Resources;
using Plakette.Tests.Ui;
using Plakette.UI;
using Plakette.UI.Pages;

namespace Plakette.Tests.Printing.Languages.BrotherQl;

/// <summary>
/// Spezifikation 0.3 §7 C4 Abnahme 4, §4.8 (ohne Bildschirm): Die Druckerkarte eines Brother-QL-Druckers zeigt Sprache und
/// Profil und den Hinweis des Profils (seit §7 C16c ohne „nicht an echten Druckern geprüft“); ohne Statusabfrage gibt es
/// keinen Knopf „Abfragen“.
/// </summary>
[Collection(Plakette.Tests.Production.ProductionCollection.Name)]
public sealed class BrotherQlCardTests
{
    [Fact]
    public void Druckerkarte_zeigt_nicht_an_echten_Druckern_geprueft()
    {
        UiSession.Run(() =>
        {
            using var state = AppState.OpenDemo(strict: false);
            state.UpdateSettings(s => s with
            {
                Printers = [new PrinterDefinition("ql", "QL-820NWB", PrinterKind.Network, "127.0.0.1:9") { Language = PrinterLanguage.BrotherQl, Dpi = 300 }],
                DefaultPrinterId = null,
            });
            var window = new MainWindow(state);
            window.Show();
            try
            {
                window.ShowPage("drucker");
                var page = (PrintersPage)window.PageFor("drucker");
                Dispatcher.UIThread.RunJobs();
                var card = Assert.Single(page.Cards);
                Assert.Equal(PrinterLanguage.BrotherQl, (PrinterLanguage)((ComboBoxItem)card.LanguageBox.SelectedItem!).Tag!);
                Assert.Equal("brotherql-62mm", (string)((ComboBoxItem)card.ProfileBox.SelectedItem!).Tag!);
                Assert.True(card.NotesText.IsVisible);
                // Spezifikation 0.3 §7 C16c: kein Hinweis „nicht an echten Druckern geprüft“ in der App (nur in der Doku)
                Assert.DoesNotContain("echten Druckern", card.NotesText.Text, StringComparison.Ordinal);
                Assert.Contains(QlRasterStrings.QlRaster_Profile_Hint, card.NotesText.Text, StringComparison.Ordinal);
                Assert.True(card.CapabilitiesText.IsVisible);
                Assert.False(card.QueryButton.IsVisible);
                Assert.Equal(PrinterLanguages.DisplayName(PrinterLanguage.BrotherQl), ((ComboBoxItem)card.LanguageBox.SelectedItem!).Content);
            }
            finally
            {
                window.CloseDiscarding();
            }
            return Task.CompletedTask;
        });
    }
}
