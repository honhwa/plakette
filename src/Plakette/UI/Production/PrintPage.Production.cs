// SPDX-License-Identifier: MIT
using System.Globalization;
using Avalonia.Interactivity;
using Plakette.Core.Production;
using Plakette.Core.Resources;

namespace Plakette.UI.Pages;

// B19: Hinweis auf der Seite Drucken – Nur-lesen-Modus, Freigabesperre; Nachdruck führt zur Seite Verlauf (IC-535)
public partial class PrintPage
{
    /// <summary>Der Hinweis der Produktion (Tests); null = keiner.</summary>
    internal string? ProductionNoticeMessage => ProductionNotice.IsVisible ? ProductionNoticeText.Text : null;

    /// <summary>Zeigt, ob gerade nichts gedruckt werden kann bzw. darf (Nur-lesen, Vorlage nicht freigegeben) und wo es den Verlauf gibt.</summary>
    internal void UpdateProductionNotice()
    {
        string? text = null;
        if (ProductionMonitor.Current is { } monitor)
        {
            if (monitor.Settings.ReadOnly) text = ProductionStrings.Production_Check_ReadOnly;
            else if (monitor.Settings.ApprovalLock)
            {
                try
                {
                    string hash = TemplateHash.Of(State.Document);
                    if (!monitor.Approvals.IsApproved(hash))
                        text = ProductionMonitor.NotApproved(State.DocumentName, hash, State.DocumentPath);
                }
                catch (ProductionException ex)
                {
                    text = ex.Message;
                }
            }
        }
        ProductionNotice.IsVisible = text is not null;
        ProductionNoticeText.Text = text;
    }

    private void History_Click(object? sender, RoutedEventArgs e) => State.RequestPage("verlauf");
}
