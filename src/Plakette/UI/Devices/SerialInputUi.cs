// SPDX-License-Identifier: MIT
using Avalonia;
using Avalonia.Controls;
using Plakette.Core.Data;
using Plakette.Core.Devices.Serial;
using Plakette.Core.Resources;
using Plakette.UI.Print;

namespace Plakette.UI.Devices;

/// <summary>
/// B17: Serielle Eingabe auf der Seite Drucken (DR-424, DR-441): „Vom Gerät lesen“ an der Eingabekarte und automatisches
/// Lesen beim Druck für Variablen mit <see cref="SerialInputSettings.ReadAtPrint"/>. Der gelesene Wert steht im Feld wie
/// eine Eingabe.
/// </summary>
internal static class SerialInputUi
{
    /// <summary>Serielle Ports (Tests: Simulator).</summary>
    internal static ISerialPorts Ports { get; set; } = SystemSerialPorts.Instance;

    /// <summary>Hängt „Vom Gerät lesen“ an die Karte.</summary>
    public static void Attach(InputCard card, PromptVariable prompt, AppState state)
    {
        if (card.TextBox is null || prompt.SerialInput is null) return;
        var button = new Button { Content = DeviceStrings.Device_Ui_SerialRead, Margin = new Thickness(0, 6, 0, 0) };
        ToolTip.SetTip(button, DeviceUi.Format(DeviceStrings.Device_Ui_SerialReadTip, prompt.SerialInput.Port?.PortName ?? ""));
        button.Click += (_, _) => Ui.Run(state, async () =>
        {
            button.IsEnabled = false;
            try
            {
                await ReadAsync(card, prompt, state);
            }
            finally
            {
                button.IsEnabled = true;
            }
        }, DeviceStrings.Device_Ui_SerialRead);
        card.AddAction(button);
    }

    /// <summary>Liest alle Geräte mit „beim Druck lesen“; false, wenn eines scheiterte (Meldung ist gezeigt).</summary>
    public static async Task<bool> ReadAtPrintAsync(IEnumerable<InputCard> cards, AppState state)
    {
        foreach (var card in cards)
        {
            if (card.Variable is not PromptVariable { SerialInput.ReadAtPrint: true } prompt) continue;
            if (!await ReadAsync(card, prompt, state)) return false;
        }
        return true;
    }

    private static async Task<bool> ReadAsync(InputCard card, PromptVariable prompt, AppState state)
    {
        try
        {
            var result = await SerialReader.ReadAsync(Ports, prompt.SerialInput!, CancellationToken.None);
            card.TextBox!.Text = result.Value;
            return true;
        }
        catch (IOException ex)
        {
            state.Report(NoticeKind.Error, DeviceUi.Format(DeviceStrings.Device_Ui_SerialReadFailed, card.Header, ex.Message));
            return false;
        }
    }
}
