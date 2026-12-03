// SPDX-License-Identifier: MIT
using Avalonia.Controls;
using Plakette.Core.Resources;
using Plakette.UI.Options;

namespace Plakette.UI.DataSources;

/// <summary>
/// Seite Start: „Etikett aus Datenquelle drucken“ – Datenquelle wählen, Vorlage wählen, Datensätze suchen und drucken,
/// ohne Designer. In der vollständigen Ansicht immer (ohne Datenquelle mit dem Weg zur Seite Datenquellen), in der
/// einfachen Ansicht nur, wenn es gespeicherte Datenquellen gibt (z. B. eine Firmenvorgabe).
/// </summary>
internal static class DataSourceStartCard
{
    /// <summary>Hängt die Karte in <paramref name="host"/> ein und gibt sie zurück.</summary>
    public static Control Attach(Control page, AppState state, Panel host)
    {
        var print = OptionsBuilder.Button("", DatabaseStrings.Database_Start_Button, () => Ui.Run(state, async () =>
        {
            if (state.DataSources.Entries.Count == 0)
            {
                state.RequestPage("datenquellen");
                return;
            }
            await new DataSourcePrintDialog(state, null).ShowAsync(page);
        }, DatabaseStrings.Database_Start_Title));
        var card = new SettingCard
        {
            Glyph = "",
            Header = DatabaseStrings.Database_Start_Title,
            Description = DatabaseStrings.Database_Start_Text,
            Content = print,
        };
        host.Children.Add(card);
        bool simple = SimpleView.IsSimple(state.Settings);
        void Sync() => card.IsVisible = !simple || state.DataSources.Entries.Count > 0;
        SimpleView.Watch(card, state, now =>
        {
            simple = now;
            Sync();
        });
        card.WhileAttached(() => state.DataSourcesChanged += Sync, () => state.DataSourcesChanged -= Sync);
        return card;
    }
}
