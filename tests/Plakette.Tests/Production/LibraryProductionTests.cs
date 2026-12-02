// SPDX-License-Identifier: MIT
using Plakette.Core.Data;
using Plakette.Core.Format;
using Plakette.Core.Library;
using Plakette.Core.Production;
using Plakette.Tests.TestSupport;

namespace Plakette.Tests.Production;

/// <summary>
/// Zusammenführung B14/B19: eine Freigabe-Logik. Die Freigabe in der Bibliothek kommt in die Freigabeliste der Produktion
/// (Freigabesperre beim Druck, Protokoll), der Widerruf ebenso; jede neue Version steht im Änderungsprotokoll.
/// </summary>
[Collection(ProductionCollection.Name)]
public sealed class LibraryProductionTests : IDisposable
{
    private static readonly IClock Clock = new FixedClock(new DateTimeOffset(2026, 11, 28, 10, 0, 0, TimeSpan.FromHours(1)));
    private readonly TempFolder _temp = new();
    private readonly ProductionMonitor? _previous = ProductionMonitor.Current;

    public void Dispose()
    {
        ProductionMonitor.Use(_previous);
        _temp.Dispose();
    }

    [Fact]
    public void Freigabe_und_Widerruf_der_Bibliothek_gelten_fuer_die_Freigabesperre_der_Produktion()
    {
        var monitor = new ProductionMonitor(new ProductionSettings { LogFolder = _temp.File("protokoll"), ApprovalLock = true }, Clock, "anna", "PC1");
        ProductionMonitor.Use(monitor);
        var library = TemplateLibrary.Create(_temp.File("bibliothek"), new LibraryUser("anna", "PC1"), Clock);
        var document = ProductionMonitorTests.Document();
        library.Add("Versand/Etikett", System.Text.Encoding.UTF8.GetBytes(LabelFile.Serialize(document)), "erste Fassung");
        string hash = TemplateHash.Of(LabelFile.Serialize(library.LoadVersion("Versand/Etikett", 1)));

        Assert.False(monitor.Approvals.IsApproved(hash));
        library.Approve("Versand/Etikett", null, "geprüft");
        Assert.True(monitor.Approvals.IsApproved(hash));
        Assert.Contains(monitor.Log.Read(), e => e.Kind == ProductionEventKind.Approved && e.Source == ProductionSource.Library);
        Assert.Contains(monitor.Log.Read(), e => e.Kind == ProductionEventKind.Saved && e.Source == ProductionSource.Library);

        library.Revoke("Versand/Etikett", "Fehler im Barcode");
        Assert.False(monitor.Approvals.IsApproved(hash));

        // Eine falsche E-Signatur lehnt die Produktion ab – dann gibt auch die Bibliothek nicht frei
        Assert.Throws<LibraryException>(() => library.Approve("Versand/Etikett", null, "nochmal", confirmation: "jemand"));
        Assert.Null(library.ApprovedVersion("Versand/Etikett"));
    }
}
