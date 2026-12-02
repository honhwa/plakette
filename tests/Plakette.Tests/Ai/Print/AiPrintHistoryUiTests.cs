// SPDX-License-Identifier: MIT
using System.Globalization;
using Avalonia.Controls;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Plakette.Core.Automation;
using Plakette.Core.Data;
using Plakette.Core.Production;
using Plakette.Core.Resources;
using Plakette.Tests.Production;
using Plakette.Tests.Ui;
using Plakette.UI;
using Plakette.UI.Production;

namespace Plakette.Tests.Ai.Print;

/// <summary>
/// C11 (Spezifikation 0.3 §7 C11, gemeinsame Stelle „Verlaufsseite“): Drucke über einen KI-Assistenten tragen auf der Seite
/// Verlauf den Hinweis „Über KI: …“; der Filter findet sie. Avalonia.Headless, Protokoll im Temp-Ordner.
/// </summary>
[Collection(ProductionCollection.Name)]
public sealed class AiPrintHistoryUiTests : IDisposable
{
    private readonly AiPrintHost _print = new();

    public void Dispose() => _print.Dispose();

    [Fact]
    public void Verlauf_zeigt_Drucke_ueber_KI_mit_Hinweis_und_der_Filter_findet_sie()
    {
        var time = new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.FromHours(1));
        var monitor = new ProductionMonitor(new ProductionSettings { LogFolder = _print.LogFolder }, new FixedClock(time), "ICT\\anna", "PC1");
        ProductionMonitor.Use(monitor);
        string agent = AiPrintAgent.Mcp("claude-code 2.1");
        monitor.Log.Append(new ProductionEvent { Id = ProductionLog.NewId(), Time = time, Kind = ProductionEventKind.Printed, Source = ProductionSource.CommandLine, User = "ICT\\anna", Printer = "Lager", Labels = 2, Success = true, Agent = agent });
        monitor.Log.Append(new ProductionEvent { Id = ProductionLog.NewId(), Time = time, Kind = ProductionEventKind.Printed, Source = ProductionSource.App, User = "ICT\\anna", Printer = "Lager", Labels = 1, Success = true });
        string hint = string.Format(CultureInfo.CurrentCulture, ProductionStrings.Production_Ui_Agent, agent);

        UiSession.Run(() =>
        {
            using var state = AppState.OpenDemo(strict: false);
            var window = new MainWindow(state) { Width = 1400, Height = 900 };
            window.Show();
            window.ShowPage("verlauf");
            Dispatcher.UIThread.RunJobs();
            try
            {
                var page = (HistoryPage)window.PageFor("verlauf");
                Assert.Equal(2, page.Entries.Count);
                var headers = page.GetLogicalDescendants().OfType<Expander>().Select(e => e.Header as string).OfType<string>().ToList();
                Assert.Single(headers, h => h.Contains(hint, StringComparison.Ordinal));
                // Der Druck aus der App trägt keinen Hinweis
                Assert.Equal(1, headers.Count(h => h.Contains(" · ICT\\anna", StringComparison.Ordinal) && !h.Contains(hint, StringComparison.Ordinal)));

                var filter = page.GetLogicalDescendants().OfType<TextBox>().First();
                filter.Text = "claude-code";
                Dispatcher.UIThread.RunJobs();
                Assert.Equal(agent, Assert.Single(page.Shown).Agent);
            }
            finally
            {
                window.CloseDiscarding();
            }
        });
    }
}
