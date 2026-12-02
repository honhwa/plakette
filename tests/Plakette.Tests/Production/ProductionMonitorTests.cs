// SPDX-License-Identifier: MIT
using System.Text;
using Plakette.Core.Data;
using Plakette.Core.Format;
using Plakette.Core.Model;
using Plakette.Core.Printing;
using Plakette.Core.Production;
using Plakette.Tests.TestSupport;

namespace Plakette.Tests.Production;

/// <summary>Tests, die den globalen <see cref="ProductionMonitor"/> setzen, laufen allein (sonst protokollierten bzw. sperrten sie fremde Drucke).</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class ProductionCollection
{
    /// <summary>Name der Sammlung.</summary>
    public const string Name = "Produktion";
}

/// <summary>
/// Produktionsereignisse am Druckdienst (Kapitel 14 DR-024, DR-513, IC-581 … IC-584, IC-587, IC-613 … IC-615, IC-618, IC-662):
/// Protokoll mit Werten und Archiv, Nur-lesen, Freigabesperre, E-Signatur light, Vier-Augen, Nachdruck mit Begründung.
/// </summary>
[Collection(ProductionCollection.Name)]
public sealed class ProductionMonitorTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 11, 28, 10, 0, 0, TimeSpan.FromHours(1));
    private readonly TempFolder _temp = new();
    private readonly ProductionMonitor? _previous;

    public ProductionMonitorTests() => _previous = ProductionMonitor.Current;

    public void Dispose()
    {
        ProductionMonitor.Use(_previous);
        _temp.Dispose();
    }

    private ProductionMonitor Use(ProductionSettings? settings = null, string user = "ICT\\anna")
    {
        var monitor = new ProductionMonitor((settings ?? new ProductionSettings()) with { LogFolder = _temp.File("protokoll") }, new FixedClock(Now), user, "PC1");
        ProductionMonitor.Use(monitor);
        return monitor;
    }

    internal static LabelDocument Document(string text = "Charge {Charge}")
    {
        var document = new LabelDocument { Setup = new LabelSetup { WidthMm = 50, HeightMm = 25 } };
        document.Variables.Add(new PromptVariable { Name = "Charge", Prompt = "Charge", DefaultValue = "L1" });
        document.Items.Add(new TextItem { Id = "t1", Name = "Text", X = 2, Y = 2, Content = text, FontHeightMm = 3 });
        return LabelValidator.Normalize(document);
    }

    private (string Path, LabelDocument Document) SavedTemplate(string text = "Charge {Charge}")
    {
        var path = _temp.File("vorlage.plakette");
        LabelFile.Save(Document(text), path);
        return (path, LabelFile.Load(path));
    }

    private PrinterDefinition FilePrinter(string name = "ausgabe.zpl") => new("datei", "Datei", PrinterKind.File, _temp.File(name));

    private static PrintJob Job(LabelDocument document, string path, string charge = "L7", PrintOrigin? origin = null) =>
        new(document, 2, 1, new Dictionary<string, string> { ["Charge"] = charge }, new Dictionary<string, long>())
        {
            Data = DataContext.Empty with { LabelFilePath = path, Quantity = 2 },
            Origin = origin,
        };

    [Fact]
    public async Task Druck_wird_mit_Werten_Vorlage_und_gesendetem_ZPL_protokolliert()
    {
        var monitor = Use();
        var (path, document) = SavedTemplate();
        var events = new List<ProductionEvent>();
        void Collect(ProductionEvent e) => events.Add(e);
        ProductionMonitor.Recorded += Collect;
        try
        {
            var result = await new PrintService(new FixedClock(Now)).PrintAsync(Job(document, path), FilePrinter(), CancellationToken.None);

            Assert.True(result.Success, result.Message);
        }
        finally
        {
            ProductionMonitor.Recorded -= Collect;
        }
        var entry = Assert.Single(monitor.Log.Read());
        Assert.Equal(ProductionEventKind.Printed, entry.Kind);
        Assert.Equal("ICT\\anna", entry.User);
        Assert.Equal("PC1", entry.Machine);
        Assert.Equal(path, entry.Template);
        Assert.Equal(TemplateHash.OfFile(path), entry.TemplateHash);
        Assert.Equal(2, entry.Quantity);
        Assert.Equal(2, entry.Labels);
        Assert.Equal("Datei", entry.Printer);
        Assert.Equal("file", entry.PrinterKind);
        Assert.Equal("L7", entry.Values!["Charge"]);
        Assert.Equal(File.ReadAllBytes(_temp.File("ausgabe.zpl")), monitor.Archive.LoadJob(entry));
        Assert.NotNull(monitor.Archive.LoadTemplate(entry.TemplateHash));
        Assert.Equal(entry.Id, Assert.Single(events).Id);
        Assert.True(monitor.Log.Verify().Valid);
    }

    [Fact]
    public async Task Ohne_gespeicherte_Werte_steht_nur_Vorlage_Menge_und_Drucker_im_Protokoll()
    {
        var monitor = Use(new ProductionSettings { StoreValues = false });
        var (path, document) = SavedTemplate();

        await new PrintService(new FixedClock(Now)).PrintAsync(Job(document, path), FilePrinter(), CancellationToken.None);

        var entry = Assert.Single(monitor.Log.Read());
        Assert.Null(entry.Values);
        Assert.Null(entry.Archive);
        Assert.False(Reprint.IsPossible(entry));
    }

    [Fact]
    public async Task Nur_lesen_sendet_nichts_und_haelt_den_Versuch_fest()
    {
        var monitor = Use(new ProductionSettings { ReadOnly = true });
        var (path, document) = SavedTemplate();

        var result = await new PrintService(new FixedClock(Now)).PrintAsync(Job(document, path), FilePrinter(), CancellationToken.None);

        Assert.False(result.Success);
        Assert.Contains("Nur-lesen-Modus", result.Message);
        Assert.False(File.Exists(_temp.File("ausgabe.zpl")));
        Assert.Equal(ProductionEventKind.Blocked, Assert.Single(monitor.Log.Read()).Kind);
    }

    [Fact]
    public async Task Freigabesperre_druckt_nur_die_freigegebene_Fassung()
    {
        var monitor = Use(new ProductionSettings { ApprovalLock = true });
        var (path, document) = SavedTemplate();
        var service = new PrintService(new FixedClock(Now));

        var before = await service.PrintAsync(Job(document, path), FilePrinter(), CancellationToken.None);
        var approval = monitor.Approve(path, document, "anna", "Freigegeben für die Produktion");
        var after = await service.PrintAsync(Job(document, path), FilePrinter(), CancellationToken.None);
        document.Items[0].X = 5; // geänderte Fassung
        var changed = await service.PrintAsync(Job(document, path), FilePrinter("b.zpl"), CancellationToken.None);

        Assert.False(before.Success);
        Assert.Contains("nicht freigegeben", before.Message);
        Assert.True(after.Success, after.Message);
        Assert.False(changed.Success);
        Assert.Equal("ICT\\anna", approval.ApprovedBy);
        Assert.Equal(Now, approval.ApprovedAt);
        Assert.Equal(TemplateHash.OfFile(path), approval.Hash);
        Assert.True(monitor.Approvals.IsApproved(approval.Hash));
        Assert.Equal([ProductionEventKind.Blocked, ProductionEventKind.Approved, ProductionEventKind.Printed, ProductionEventKind.Blocked],
            monitor.Log.Read().Select(e => e.Kind));
    }

    [Fact]
    public void Freigabe_braucht_den_Anmeldenamen_und_laesst_sich_zurueckziehen()
    {
        var monitor = Use();
        var (path, document) = SavedTemplate();

        var wrong = Assert.Throws<ProductionException>(() => monitor.Approve(path, document, "bernd", "ok"));
        var approval = monitor.Approve(path, document, "ICT\\ANNA", "ok");
        var again = monitor.Approve(path, document, "anna", "zweimal");
        Assert.Throws<ProductionException>(() => monitor.Revoke(approval.Hash, "anna", " "));
        var revoked = monitor.Revoke(approval.Hash, "anna", "Fehler im Text");

        Assert.Contains("ICT\\anna", wrong.Message);
        Assert.Equal(approval, again);
        Assert.NotNull(revoked);
        Assert.Equal("Fehler im Text", revoked!.RevokeReason);
        Assert.False(monitor.Approvals.IsApproved(approval.Hash));
        Assert.Null(monitor.Revoke(approval.Hash, "anna", "noch einmal"));
        Assert.Equal([ProductionEventKind.Approved, ProductionEventKind.Revoked], monitor.Log.Read().Select(e => e.Kind));
        Assert.True(Signature.Confirms("anna", "ICT\\anna"));
        Assert.False(Signature.Confirms("", "anna"));
    }

    [Fact]
    public void Vier_Augen_Wer_gespeichert_hat_gibt_nicht_frei()
    {
        var anna = Use(new ProductionSettings { FourEyes = true });
        var (path, document) = SavedTemplate();
        anna.RecordSaved(path, document, null);

        var refused = Assert.Throws<ProductionException>(() => anna.Approve(path, document, "anna", "ok"));
        var bernd = Use(new ProductionSettings { FourEyes = true }, "ICT\\bernd");
        var approval = bernd.Approve(path, document, "bernd", "geprüft");

        Assert.Contains("Vier-Augen", refused.Message);
        Assert.Equal("ICT\\bernd", approval.ApprovedBy);
    }

    [Fact]
    public async Task Nachdruck_sendet_genau_das_archivierte_ZPL_mit_Begruendung()
    {
        var monitor = Use();
        var (path, document) = SavedTemplate();
        await new PrintService(new FixedClock(Now)).PrintAsync(Job(document, path, "L9"), FilePrinter(), CancellationToken.None);
        var original = Assert.Single(monitor.Log.Read());

        var noReason = await Reprint.RunAsync(monitor, original, FilePrinter("nach.zpl"), " ", () => new Core.Platform.UnsupportedPlatform(), CancellationToken.None);
        var reprint = await Reprint.RunAsync(monitor, original, FilePrinter("nach.zpl"), "Etikett beschädigt", () => new Core.Platform.UnsupportedPlatform(), CancellationToken.None);

        Assert.False(noReason.Success);
        Assert.Contains("Begründung", noReason.Message);
        Assert.True(reprint.Success, reprint.Message);
        Assert.Equal(File.ReadAllBytes(_temp.File("ausgabe.zpl")), File.ReadAllBytes(_temp.File("nach.zpl")));
        var entries = monitor.Log.Read();
        Assert.Equal([ProductionEventKind.Printed, ProductionEventKind.Blocked, ProductionEventKind.Reprinted], entries.Select(e => e.Kind));
        Assert.Equal(original.Id, entries[2].ReprintOf);
        Assert.Equal("Etikett beschädigt", entries[2].Reason);
        Assert.Equal("L9", entries[2].Values!["Charge"]);
        Assert.True(Reprint.IsPossible(entries[2]));
    }

    [Fact]
    public async Task Veraendertes_Archiv_wird_nicht_nachgedruckt()
    {
        var monitor = Use(new ProductionSettings { ReprintReasonRequired = false });
        var (path, document) = SavedTemplate();
        await new PrintService(new FixedClock(Now)).PrintAsync(Job(document, path), FilePrinter(), CancellationToken.None);
        var original = Assert.Single(monitor.Log.Read());
        var archive = Path.Combine(monitor.Log.Folder, original.Archive!);
        File.WriteAllBytes(archive, File.ReadAllBytes(archive).Reverse().ToArray());

        var result = await Reprint.RunAsync(monitor, original, FilePrinter("nach.zpl"), null, () => new Core.Platform.UnsupportedPlatform(), CancellationToken.None);

        Assert.False(result.Success);
        Assert.Contains("beschädigt", result.Message);
        Assert.False(File.Exists(_temp.File("nach.zpl")));
        // Ein Verweis außerhalb des Archivs wird nie gelesen
        Assert.Throws<ProductionException>(() => monitor.Archive.LoadJob(original with { Archive = "../../einstellungen.json" }));
    }

    [Fact]
    public void Speichern_haelt_Fassungen_und_Aenderungen_fest()
    {
        var monitor = Use();
        var (path, first) = SavedTemplate();
        monitor.RecordSaved(path, first, null);
        string before = LabelFile.Serialize(first);
        var second = LabelFile.Deserialize(before);
        second.Items[0].X = 9;
        second.Items.Add(new BarcodeItem { Id = "b1", Name = "Code", Content = "{Charge}" });
        second.Variables.Add(new PromptVariable { Name = "Menge", Prompt = "Menge" });
        LabelFile.Save(second, path);
        monitor.RecordSaved(path, second, before);
        // Unverändert gespeichert: kein Eintrag
        monitor.RecordSaved(path, second, LabelFile.Serialize(second));

        var saved = monitor.Log.Read();
        Assert.Equal(2, saved.Count);
        Assert.Null(saved[0].PreviousHash);
        Assert.Equal(TemplateDiff.Created, Assert.Single(saved[0].Changes!).Code);
        Assert.Equal(saved[0].TemplateHash, saved[1].PreviousHash);
        var changes = saved[1].Changes!;
        Assert.Contains(changes, c => c.Code == TemplateDiff.ItemChanged && c.Subject == "Text" && c.Detail == "x");
        Assert.Contains(changes, c => c.Code == TemplateDiff.ItemAdded && c.Subject == "Code");
        Assert.Contains(changes, c => c.Code == TemplateDiff.DataAdded && c.Subject == "Menge");
        Assert.Contains("Objekt „Text“ geändert: x", changes.Select(TemplateDiff.Describe));
        Assert.NotNull(monitor.Archive.LoadTemplate(saved[0].TemplateHash));
        var history = TemplateHistory.For(saved, path, TemplateHash.OfFile(path));
        Assert.Equal(2, history.Count);
        Assert.Equal(TemplateHash.Of(second), TemplateHash.OfFile(path));
    }

    [Fact]
    public async Task Protokoll_nicht_beschreibbar_sperrt_den_Druck()
    {
        var monitor = Use();
        Directory.CreateDirectory(monitor.Log.Folder);
        File.WriteAllText(Path.Combine(monitor.Log.Folder, "druckprotokoll-2026-11.jsonl"), "kaputt\n");
        var (path, document) = SavedTemplate();

        var result = await new PrintService(new FixedClock(Now)).PrintAsync(Job(document, path), FilePrinter(), CancellationToken.None);

        Assert.False(result.Success);
        Assert.Contains("Druckprotokoll", result.Message);
        Assert.False(File.Exists(_temp.File("ausgabe.zpl")));
    }

    [Fact]
    public async Task Ohne_Monitor_druckt_der_Druckdienst_wie_bisher()
    {
        ProductionMonitor.Use(null);
        var (path, document) = SavedTemplate();

        var result = await new PrintService(new FixedClock(Now)).PrintAsync(Job(document, path), FilePrinter(), CancellationToken.None);

        Assert.True(result.Success);
        Assert.False(Directory.Exists(_temp.File("protokoll")));
        Assert.StartsWith("~SD", Encoding.UTF8.GetString(File.ReadAllBytes(_temp.File("ausgabe.zpl"))).Replace("^XA", "~SD", StringComparison.Ordinal));
    }
}
