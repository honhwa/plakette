// SPDX-License-Identifier: MIT
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;
using Plakette.Cli;
using Plakette.Core.Data;
using Plakette.Core.Format;
using Plakette.Core.Forms;
using Plakette.Core.Model;
using Plakette.Core.Printing;
using Plakette.Core.Printing.Jobs;
using Plakette.Core.Production;
using Plakette.Core.Settings;
using Plakette.Core.Settings.Policies;
using Plakette.Tests.Forms;
using Plakette.Tests.Production;
using Plakette.Tests.TestSupport;
using static Plakette.Tests.Forms.FormTest;

namespace Plakette.Tests.Security;

/// <summary>
/// SEC-006, SEC-007, SEC-010, SEC-026, SEC-028: der gemeinsame Druckweg – kein Sendeweg (Druckdienst, Formulare, CSV-Lauf,
/// Sitzung von Druck-API und Hotfolder, Nachdruck, Befehlszeile) kommt an Rückfragen, Freigabesperre, Nur-lesen, Protokoll,
/// TLS-Pinning, Druckersperren und Funktionsschaltern vorbei.
/// </summary>
[Collection(ProductionCollection.Name)]
public sealed class PrintGateTests : IDisposable
{
    private static readonly FixedClock Clock = new(new DateTimeOffset(2026, 11, 28, 10, 0, 0, TimeSpan.Zero));
    private readonly TempFolder _temp = new();
    private readonly ProductionMonitor? _previous = ProductionMonitor.Current;

    public void Dispose()
    {
        ProductionMonitor.Use(_previous);
        _temp.Dispose();
    }

    private ProductionMonitor UseMonitor(ProductionSettings settings)
    {
        var monitor = new ProductionMonitor(settings with { LogFolder = _temp.File("protokoll"), ApprovalListPath = _temp.File("freigaben.json") }, Clock, "ICT\\anna", "PC1");
        ProductionMonitor.Use(monitor);
        return monitor;
    }

    private static LabelDocument WithCustomCode(LabelDocument document, string code = "^XA^JUF^XZ")
    {
        document.PrimaryLabel.Setup.ZplBefore = new CustomCode { Enabled = true, Code = code };
        return document;
    }

    private static PrintJob Job(LabelDocument document) =>
        new(document, 1, 1, new Dictionary<string, string>(), new Dictionary<string, long>());

    // ================= SEC-006: Rückfragen auf jedem Weg =================

    [Fact]
    public async Task Druckdienst_ohne_Bestaetiger_sendet_keine_eigene_ZPL()
    {
        var printer = new PrinterDefinition("d", "Datei", PrinterKind.File, _temp.File("a.zpl"));
        var document = WithCustomCode(ProductionMonitorTests.Document());
        var result = await new PrintService(Clock).PrintAsync(Job(document), printer, CancellationToken.None);
        Assert.False(result.Success);
        Assert.Contains("Eigene Druckerbefehle", result.Message, StringComparison.Ordinal);
        Assert.False(File.Exists(printer.Address));
        var trusted = await new PrintService(Clock) { Confirmation = PrintConfirmations.TrustedSource }.PrintAsync(Job(document), printer, CancellationToken.None);
        Assert.True(trusted.Success, trusted.Message);
        Assert.Contains("^JUF", File.ReadAllText(printer.Address), StringComparison.Ordinal);
    }

    [Fact]
    public void Rueckfragen_fuer_RFID_Sperren_und_dauerhaftes_Speichern()
    {
        var document = ProductionMonitorTests.Document();
        document.Items.Add(new RfidTagItem { Id = "r", WriteEnabled = true, Fields = [new RfidDataField { Lock = RfidLockAction.PermanentLock }] });
        var risks = PrintGate.Risks(document, new JobSettings { Store = StoreMode.Store, Storage = PrinterStorage.Flash, FormatName = "A" });
        Assert.Equal([PrintRisk.PermanentRfidLock, PrintRisk.PermanentStore], risks.Select(r => r.Risk));
        Assert.Empty(PrintGate.Risks(ProductionMonitorTests.Document(), new JobSettings { Store = StoreMode.Store, Storage = PrinterStorage.Ram, FormatName = "A" }));
    }

    [Fact]
    public async Task Formular_druckt_eigene_ZPL_nur_nach_Rueckfrage()
    {
        var (session, host, printing) = Session(WithCustomCode(Document()), FormActionPolicy.ConfirmAll);
        host.ConfirmAnswer = false;
        await session.Run(Open(A(FormActionTypes.PrintLabel)));
        Assert.Empty(printing.Sent);
        Assert.Contains(host.Confirms, c => c.Risk == FormRisk.Printer && c.Text.Contains("^JUF", StringComparison.Ordinal));

        host.ConfirmAnswer = true;
        await session.Run(Open(A(FormActionTypes.PrintLabel)));
        Assert.Single(printing.Sent);
        Assert.Contains("^JUF", printing.Text(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Formular_mit_verbotener_Richtlinie_Drucker_sendet_keine_eigene_ZPL()
    {
        var policy = FormActionPolicy.AllowAll with { Printer = FormActionPermission.Deny };
        var (session, host, printing) = Session(WithCustomCode(Document()), policy);
        await session.Run(Open(A(FormActionTypes.PrintLabel)));
        Assert.Empty(printing.Sent);
        Assert.Single(host.Messages);
    }

    [Fact]
    public async Task Formular_Daten_an_Drucker_senden_achtet_auf_den_Schalter_eigene_ZPL()
    {
        var (session, host, printing) = Session(services: s => s with { CustomZplAllowed = false });
        await session.Run(A(FormActionTypes.SendDataToPrinter, ("source", "custom"), ("data", "^XA^JUF^XZ")));
        Assert.Empty(printing.Sent);
        Assert.Single(host.Messages);
    }

    [Fact]
    public async Task Formular_Etikett_oeffnen_lehnt_abgeschaltete_Funktionen_ab()
    {
        var file = _temp.File("fremd.plakette");
        LabelFile.Save(ProductionMonitorTests.Document(), file);
        var settings = new PlaketteSettings { DisabledFeatures = ["object.text"] };
        var (session, host, printing) = Session(services: s => s with { Settings = settings });
        await session.Run(A(FormActionTypes.OpenLabel, [("label", file)], A(FormActionTypes.PrintLabel)));
        Assert.Empty(printing.Sent);
        Assert.Single(host.Messages);
    }

    // ================= SEC-007: Freigabesperre, Nur-lesen, Protokoll auf jedem Sendeweg =================

    [Fact]
    public async Task Nur_lesen_sperrt_jeden_Sendeweg()
    {
        UseMonitor(new ProductionSettings { ReadOnly = true, LogEnabled = false });
        var document = ProductionMonitorTests.Document();
        var printer = new PrinterDefinition("d", "Datei", PrinterKind.File, _temp.File("a.zpl"));

        // Druckseite bzw. Befehlszeile ohne CSV: Druckdienst
        Assert.False((await new PrintService(Clock).PrintAsync(Job(document), printer, CancellationToken.None)).Success);
        // Druck-API und Hotfolder: Sitzung
        Assert.NotNull(new PrintSession(printer, Clock, () => new Core.Platform.UnsupportedPlatform()).Add(Job(document), CancellationToken.None));
        // Gemeinsamer Weg für Rohdaten (CSV, Formulare)
        Assert.False((await PrintGate.SendWithProductionAsync(printer, [[1, 2]], [Job(document)], null, ProductionSource.CommandLine, CancellationToken.None)).Success);
        Assert.False((await PrintGate.SendWithProductionAsync(printer, [[1, 2]], [], null, ProductionSource.App, CancellationToken.None)).Success);
        Assert.False(File.Exists(printer.Address));

        // Formulare: Etikett drucken, eigene Befehle, Sitzungsdruck, Daten an Drucker
        var (session, host, printing) = Session();
        await session.Run(Open(A(FormActionTypes.PrintLabel)));
        await session.Run(Open(A(FormActionTypes.SendCustomCommands, ("commands", "^XA^XZ"))));
        await session.Run(Open(A(FormActionTypes.SessionPrint, [], A(FormActionTypes.PrintLabel))));
        await session.Run(A(FormActionTypes.SendDataToPrinter, ("source", "custom"), ("data", "^XA^XZ")));
        Assert.Empty(printing.Sent);
        Assert.Equal(4, host.Messages.Count);
    }

    [Fact]
    public async Task Freigabesperre_gilt_fuer_Formulare_und_Druck_wird_protokolliert()
    {
        var monitor = UseMonitor(new ProductionSettings { ApprovalLock = true });
        var document = Document();
        var (session, host, printing) = Session(document);
        await session.Run(Open(A(FormActionTypes.PrintLabel)));
        Assert.Empty(printing.Sent);
        Assert.Single(host.Messages);

        // Freigegeben: gedruckt und mit Archiv im Protokoll (Nachdruck möglich)
        var path = _temp.File("loesung.plakette");
        var single = SolutionOps.SingleLabel(document, document.PrimaryLabel);
        LabelFile.Save(single, path);
        monitor.Approve(path, single, "ICT\\anna", "geprüft");
        var events = new List<ProductionEvent>();
        void Collect(ProductionEvent e) => events.Add(e);
        ProductionMonitor.Recorded += Collect;
        try
        {
            await session.Run(Open(A(FormActionTypes.PrintLabel)));
        }
        finally
        {
            ProductionMonitor.Recorded -= Collect;
        }
        Assert.Single(printing.Sent);
        var printed = Assert.Single(events, e => e.Kind == ProductionEventKind.Printed);
        Assert.True(Reprint.IsPossible(printed));
    }

    [Fact]
    public void Befehlszeile_csv_haelt_Nur_lesen_ein()
    {
        var label = _temp.File("etikett.plakette");
        LabelFile.Save(ProductionMonitorTests.Document(), label);
        File.WriteAllText(_temp.File("daten.csv"), "Charge\nA\nB\n");
        var target = _temp.File("aus.zpl");
        var (code, _, error) = Cli("drucken", label, "--csv", _temp.File("daten.csv"), "--datei", target, "--nur-lesen");
        Assert.NotEqual(0, code);
        Assert.False(File.Exists(target), error);
    }

    [Fact]
    public void Befehlszeile_csv_wird_je_Zeile_protokolliert()
    {
        var label = _temp.File("etikett.plakette");
        LabelFile.Save(ProductionMonitorTests.Document(), label);
        File.WriteAllText(_temp.File("daten.csv"), "Charge\nA\nB\n");
        UseMonitor(new ProductionSettings());
        var events = new List<ProductionEvent>();
        void Collect(ProductionEvent e) => events.Add(e);
        ProductionMonitor.Recorded += Collect;
        try
        {
            var (code, _, error) = Cli("drucken", label, "--csv", _temp.File("daten.csv"), "--datei", _temp.File("aus.zpl"));
            Assert.True(code == 0, error);
        }
        finally
        {
            ProductionMonitor.Recorded -= Collect;
        }
        Assert.Equal(2, events.Count(e => e.Kind == ProductionEventKind.Printed && e.Source == ProductionSource.CommandLine));
    }

    // ================= SEC-010: TLS, Sperren, Gruppen für Rohdaten =================

    [Fact]
    public async Task Rohdaten_an_einen_Drucker_mit_gepinntem_Zertifikat_gehen_nie_im_Klartext()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            var received = Task.Run(async () =>
            {
                using var client = await listener.AcceptTcpClientAsync();
                var buffer = new byte[4096];
                using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                int read = await client.GetStream().ReadAsync(buffer, limit.Token);
                return Encoding.ASCII.GetString(buffer, 0, read);
            });
            int port = ((IPEndPoint)listener.LocalEndpoint).Port;
            var printer = new PrinterDefinition("t", "TLS", PrinterKind.Network, $"127.0.0.1:{port}") { CertificateSha256 = new string('A', 64) };
            var result = await RawPrinting.SendAsync(Encoding.ASCII.GetBytes("^XA^FDGEHEIM^FS^XZ"), 1, printer, () => new Core.Platform.UnsupportedPlatform(), CancellationToken.None);
            Assert.False(result.Success);
            Assert.DoesNotContain("GEHEIM", await received.WaitAsync(TimeSpan.FromSeconds(15)), StringComparison.Ordinal);
        }
        finally
        {
            listener.Stop();
        }
    }

    [Fact]
    public async Task Rohdaten_halten_Druckersperren_und_Gruppen_ein()
    {
        var blocked = new PrinterDefinition("g", "Gesperrt", PrinterKind.File, _temp.File("gesperrt.zpl"));
        var member = new PrinterDefinition("m", "Mitglied", PrinterKind.File, _temp.File("mitglied.zpl"));
        var group = new PrinterDefinition("grp", "Gruppe", PrinterKind.Group, "") { Members = ["m"] };
        var settings = new PlaketteSettings { BlockedPrinters = ["Gesperrt"], Printers = [blocked, member, group] };
        using (PrintGate.UseSettings(() => settings, local: true))
        {
            var refused = await RawPrinting.SendAsync([1, 2, 3], 1, blocked, () => new Core.Platform.UnsupportedPlatform(), CancellationToken.None);
            Assert.False(refused.Success);
            Assert.False(File.Exists(blocked.Address));
            var viaGroup = await RawPrinting.SendAsync([1, 2, 3], 1, group, () => new Core.Platform.UnsupportedPlatform(), CancellationToken.None);
            Assert.True(viaGroup.Success, viaGroup.Message);
            Assert.Equal([1, 2, 3], File.ReadAllBytes(member.Address));
            // Formulare (FormPrinting) ebenso
            var forms = new FormPrinting(settings.Printers, null, () => new Core.Platform.UnsupportedPlatform());
            await Assert.ThrowsAsync<FormActionException>(() => forms.SendAsync(blocked, [1], "x", CancellationToken.None));
        }
        // Schalter print.file gilt auf jedem Weg
        using (PrintGate.UseSettings(() => new PlaketteSettings { DisabledFeatures = [FeatureSwitches.PrintToFile] }, local: true))
            Assert.False((await RawPrinting.SendAsync([1], 1, member with { Address = _temp.File("x.zpl") }, () => new Core.Platform.UnsupportedPlatform(), CancellationToken.None)).Success);
    }

    // ================= SEC-026: Befehlszeile =================

    [Fact]
    public void Befehlszeile_sendet_eigene_ZPL_nur_mit_Schalter()
    {
        var label = _temp.File("fremd.plakette");
        LabelFile.Save(WithCustomCode(ProductionMonitorTests.Document()), label);
        var target = _temp.File("aus.zpl");
        var (code, _, error) = Cli("drucken", label, "--datei", target);
        Assert.NotEqual(0, code);
        Assert.Contains("--eigene-zpl-erlauben", error, StringComparison.Ordinal);
        Assert.False(File.Exists(target));

        var (allowed, _, error2) = Cli("drucken", label, "--datei", target, "--eigene-zpl-erlauben");
        Assert.True(allowed == 0, error2);
        Assert.Contains("^JUF", File.ReadAllText(target), StringComparison.Ordinal);
    }

    [Fact]
    public void Befehlszeile_lehnt_abgeschaltete_Funktionen_beim_Laden_ab()
    {
        var label = _temp.File("etikett.plakette");
        LabelFile.Save(ProductionMonitorTests.Document(), label);
        var layers = SettingsLayers.Load([], [new FixedSettingsSource("test", new JsonObject { ["features.disabled"] = new JsonArray("object.text") })]);
        var (code, _, error) = Cli(layers, "umwandeln", label, _temp.File("aus.zpl"));
        Assert.NotEqual(0, code);
        Assert.Contains("abgeschaltet", error, StringComparison.Ordinal);
        Assert.False(File.Exists(_temp.File("aus.zpl")));
        var csv = _temp.File("d.csv");
        File.WriteAllText(csv, "Charge\nA\n");
        Assert.NotEqual(0, Cli(layers, "umwandeln", label, _temp.File("aus.zpl"), "--csv", csv).Code);
    }

    [Fact]
    public void Befehlszeile_csv_sendet_eigene_ZPL_nur_mit_Schalter()
    {
        var label = _temp.File("fremd.plakette");
        LabelFile.Save(WithCustomCode(ProductionMonitorTests.Document()), label);
        File.WriteAllText(_temp.File("daten.csv"), "Charge\nA\n");
        var target = _temp.File("aus.zpl");
        Assert.NotEqual(0, Cli("drucken", label, "--csv", _temp.File("daten.csv"), "--datei", target).Code);
        Assert.False(File.Exists(target));
        Assert.Equal(0, Cli("drucken", label, "--csv", _temp.File("daten.csv"), "--datei", target, "--allow-custom-zpl").Code);
        Assert.True(File.Exists(target));
    }

    // ================= SEC-028: verteilter Druck =================

    [Fact]
    public async Task Job_Datei_zeigt_und_merkt_den_gerenderten_Ordner()
    {
        var document = Document();
        document.SolutionVariables.Add(new PromptVariable { Name = "Ordner", DefaultValue = _temp.File("eins"), AskAtPrint = false });
        var (session, host, _) = Session(document, FormActionPolicy.ConfirmAll);
        var form = new FormDefinition { Id = "f" };
        form.Set("distributedPrinting", "jobFile");
        form.Set("jobFolder", "{Ordner}");
        await OpenForm(session, form);
        await session.Run(Open(A(FormActionTypes.PrintLabel)));
        Assert.Contains(host.Confirms, c => c.Risk == FormRisk.WriteFiles && c.Text.Contains(_temp.File("eins"), StringComparison.Ordinal));
        Assert.Single(Directory.GetFiles(_temp.File("eins")));

        // Ein anderes Ziel aus der Variablen fragt neu
        await session.SetValueAsync("Ordner", _temp.File("zwei"), CancellationToken.None);
        int before = host.Confirms.Count;
        await session.Run(Open(A(FormActionTypes.PrintLabel)));
        Assert.Contains(host.Confirms.Skip(before), c => c.Text.Contains(_temp.File("zwei"), StringComparison.Ordinal));
    }

    // ================= Hilfen =================

    private (int Code, string Out, string Err) Cli(params string[] args) => Cli(SettingsLayers.Empty, args);

    private (int Code, string Out, string Err) Cli(SettingsLayers layers, params string[] args)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        var context = new CliContext(output, error) { SettingsPath = _temp.File("einstellungen.json"), Clock = Clock, Layers = layers };
        int code = CommandLine.Run(args, context);
        return (code, output.ToString(), error.ToString());
    }
}
