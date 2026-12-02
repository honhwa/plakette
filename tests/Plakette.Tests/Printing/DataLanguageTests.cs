// SPDX-License-Identifier: MIT
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Plakette.Cli;
using Plakette.Core.Data;
using Plakette.Core.Devices;
using Plakette.Core.Devices.Profiles;
using Plakette.Core.Format;
using Plakette.Core.Forms;
using Plakette.Core.Model;
using Plakette.Core.Platform;
using Plakette.Core.Printing;
using Plakette.Core.Printing.Languages;
using Plakette.Core.Production;
using Plakette.Core.Resources;
using Plakette.Core.Settings;
using Plakette.Core.Settings.Policies;
using Plakette.Tests.Printing.Languages;
using Plakette.Tests.TestSupport;
using static Plakette.Tests.Forms.FormTest;

namespace Plakette.Tests.Printing;

/// <summary>
/// Spezifikation 0.3 §4.2, §4.5, §10.4: Fertige Druckdaten (CSV-Stapel, Formulare, Hotfolder bzw. Druck-API, Nachdruck) tragen
/// ihre Sprache auf den Druckweg. Die Statusabfrage nimmt das Protokoll der Sprache der Daten (ein EPL2-Etikett an einen
/// ZPL-Netzwerkdrucker bekommt kein <c>~HS</c>), ein Gruppenmitglied bekommt nur Daten in der Sprache, die es für das Etikett
/// bekäme (ein EPL2-Mitglied nie ZPL), ein Nachdruck geht nur an einen Drucker derselben Sprache, und „Drucker abfragen“
/// schickt nie ZPL an einen Drucker ohne Abfrage. Alles nur gegen Datei-Drucker und Empfänger auf 127.0.0.1.
/// </summary>
[Collection(Plakette.Tests.Production.ProductionCollection.Name)]
public sealed class DataLanguageTests : IDisposable
{
    private const string Golden = "b17_epl2";
    private static readonly DateTimeOffset Now = new(2026, 11, 30, 10, 0, 0, TimeSpan.FromHours(1));
    private readonly TempFolder _temp = new();
    private readonly ProductionMonitor? _previous = ProductionMonitor.Current;

    public void Dispose()
    {
        ProductionMonitor.Use(_previous);
        _temp.Dispose();
    }

    /// <summary>
    /// Die Bytes sind das Golden File <c>b17_epl2</c>: bitgenau unter Windows, auf jedem System genau die Ausgabe des Erzeugers
    /// für das Muster-Etikett (das Rasterbild enthält Text, siehe <see cref="TestSupport.TextRaster"/>).
    /// </summary>
    private static void MatchesGolden(byte[] bytes) =>
        LanguageGolden.AssertMatchesTextRaster(Golden, bytes, () => PrinterLanguageTests.GoldenBytes(PrinterLanguage.Epl2));

    /// <summary>Das Muster-Etikett der Sprachtests, an <paramref name="language"/> gebunden (mit 2 Kopien = Golden File <c>b17_epl2</c>).</summary>
    private static LabelDocument Sample(PrinterLanguage language)
    {
        var doc = PrinterLanguageTests.Sample(PrinterLanguage.Epl2);
        doc.PrimaryLabel.Id = "etikett";
        doc.Setup.Printer = new PrinterBinding { Language = language };
        return doc;
    }

    private string Save(LabelDocument doc, string name)
    {
        var path = _temp.File(name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        LabelFile.Save(doc, path);
        return path;
    }

    // ================= Statusabfrage nach der Sprache der Daten =================

    [Fact]
    public async Task Csv_Stapel_EPL2_an_ZPL_Netzwerkdrucker_ohne_ZPL_Statusabfrage()
    {
        using var receiver = new Receiver();
        var printer = new PrinterDefinition("netz", "Netz", PrinterKind.Network, receiver.Address);
        SettingsStore.Save(new PlaketteSettings { Printers = [printer], DefaultPrinterId = "netz" }, _temp.File("einstellungen.json"));
        var label = Save(Sample(PrinterLanguage.Epl2), "epl.plakette");
        File.WriteAllText(_temp.File("d.csv"), "Spalte\na\n");

        var (code, _, error) = Cli("drucken", label, "--drucker", "Netz", "--csv", _temp.File("d.csv"), "--kopien", "2");

        Assert.True(code == CommandLine.ExitOk, error);
        var connection = Assert.Single(await receiver.ConnectionsAsync(1));
        Assert.DoesNotContain("~HS", Encoding.Latin1.GetString(connection), StringComparison.Ordinal);
        MatchesGolden(connection);
    }

    [Fact]
    public async Task Formular_EPL2_an_ZPL_Netzwerkdrucker_ohne_ZPL_Statusabfrage()
    {
        using var receiver = new Receiver();
        var printer = new PrinterDefinition("netz", "Netz", PrinterKind.Network, receiver.Address);
        using var settings = PrintGate.UseSettings(() => new PlaketteSettings { CheckPrinterStatus = true }, local: true);
        var (session, host, _) = Session(Sample(PrinterLanguage.Epl2), services: s => s with { Printing = new FormPrinting([printer], printer, () => new UnsupportedPlatform()) });

        await session.Run(Open(A(FormActionTypes.PrintLabel, ("copies", "2"))));

        NoMessages(host);
        var connection = Assert.Single(await receiver.ConnectionsAsync(1));
        Assert.DoesNotContain("~HS", Encoding.Latin1.GetString(connection), StringComparison.Ordinal);
        MatchesGolden(connection);
    }

    [Fact]
    public async Task Hotfolder_EPL2_an_ZPL_Netzwerkdrucker_ohne_ZPL_Statusabfrage()
    {
        using var receiver = new Receiver();
        var printer = new PrinterDefinition("netz", "Netz", PrinterKind.Network, receiver.Address);
        using var settings = PrintGate.UseSettings(() => new PlaketteSettings { CheckPrinterStatus = true, Printers = [printer] }, local: true);
        var runner = Runner(Sample(PrinterLanguage.Epl2), [printer], "netz");

        var done = await runner.RunAsync([new ProductionJob { Template = "muster", Copies = 2 }], CancellationToken.None);

        Assert.True(done[0].Success, done[0].Message);
        var connection = Assert.Single(await receiver.ConnectionsAsync(1));
        Assert.DoesNotContain("~HS", Encoding.Latin1.GetString(connection), StringComparison.Ordinal);
        MatchesGolden(connection);
    }

    [Fact]
    public async Task ZPL_Etikett_an_ZPL_Netzwerkdrucker_fragt_weiter_mit_HS()
    {
        // Gegenprobe: ohne andere Sprache bleibt die Abfrage wie in 0.2 (keine Antwort = gesendet, nicht bestätigt)
        using var receiver = new Receiver();
        var printer = new PrinterDefinition("netz", "Netz", PrinterKind.Network, receiver.Address);
        using var settings = PrintGate.UseSettings(() => new PlaketteSettings { CheckPrinterStatus = true, Printers = [printer] }, local: true);
        var runner = Runner(Sample(PrinterLanguage.Zpl), [printer], "netz");

        var done = await runner.RunAsync([new ProductionJob { Template = "muster" }], CancellationToken.None);

        Assert.True(done[0].Success, done[0].Message);
        var connections = await receiver.ConnectionsAsync(2);
        Assert.StartsWith("~HS", Encoding.Latin1.GetString(connections[0]), StringComparison.Ordinal);
        Assert.Contains("^XA", Encoding.Latin1.GetString(connections[1]), StringComparison.Ordinal);
    }

    // ================= Gruppen: Daten nur an Mitglieder ihrer Sprache =================

    private (PrinterDefinition Epl, PrinterDefinition Zpl, PrinterDefinition Group) GroupOfEplAndZpl()
    {
        var epl = new PrinterDefinition("epl", "EPL", PrinterKind.File, _temp.File("mitglied.epl")) { Language = PrinterLanguage.Epl2 };
        var zpl = new PrinterDefinition("zpl", "ZPL", PrinterKind.File, _temp.File("mitglied.zpl"));
        var group = new PrinterDefinition("gruppe", "Gruppe", PrinterKind.Group, "") { Members = ["epl", "zpl"] };
        return (epl, zpl, group);
    }

    [Fact]
    public async Task Hotfolder_an_Gruppe_EPL2_Mitglied_bekommt_EPL2_nie_ZPL()
    {
        var (epl, zpl, group) = GroupOfEplAndZpl();
        using var settings = PrintGate.UseSettings(() => new PlaketteSettings { Printers = [epl, zpl, group] }, local: true);

        // ZPL-Etikett: das EPL2-Mitglied (zuerst) bekommt nichts, das ZPL-Mitglied druckt
        var zplDone = await Runner(Sample(PrinterLanguage.Zpl), [epl, zpl, group], "gruppe").RunAsync([new ProductionJob { Template = "muster" }], CancellationToken.None);
        Assert.True(zplDone[0].Success, zplDone[0].Message);
        Assert.False(File.Exists(epl.Address));
        Assert.Contains("^XA", File.ReadAllText(zpl.Address!), StringComparison.Ordinal);
        File.Delete(zpl.Address!);

        // EPL2-Etikett: das EPL2-Mitglied druckt genau das Golden File, die Meldung nennt EPL2
        var eplDone = await Runner(Sample(PrinterLanguage.Epl2), [epl, zpl, group], "gruppe").RunAsync([new ProductionJob { Template = "muster", Copies = 2 }], CancellationToken.None);
        Assert.True(eplDone[0].Success, eplDone[0].Message);
        MatchesGolden(File.ReadAllBytes(epl.Address!));
        Assert.False(File.Exists(zpl.Address));
    }

    [Fact]
    public async Task Formular_an_Gruppe_EPL2_Mitglied_bekommt_EPL2_nie_ZPL()
    {
        var (epl, zpl, group) = GroupOfEplAndZpl();
        var printing = new FormPrinting([epl, zpl, group], group, () => new UnsupportedPlatform());

        var (zplSession, zplHost, _) = Session(Sample(PrinterLanguage.Zpl), services: s => s with { Printing = printing });
        await zplSession.Run(Open(A(FormActionTypes.PrintLabel)));
        NoMessages(zplHost);
        Assert.False(File.Exists(epl.Address));
        Assert.Contains("^XA", File.ReadAllText(zpl.Address!), StringComparison.Ordinal);
        File.Delete(zpl.Address!);

        var (eplSession, eplHost, _) = Session(Sample(PrinterLanguage.Epl2), services: s => s with { Printing = printing });
        await eplSession.Run(Open(A(FormActionTypes.PrintLabel, ("copies", "2"))));
        NoMessages(eplHost);
        MatchesGolden(File.ReadAllBytes(epl.Address!));
        Assert.False(File.Exists(zpl.Address));
    }

    [Fact]
    public void Csv_Stapel_an_Gruppe_EPL2_Mitglied_bekommt_EPL2_nie_ZPL()
    {
        var (epl, zpl, group) = GroupOfEplAndZpl();
        SettingsStore.Save(new PlaketteSettings { Printers = [epl, zpl, group] }, _temp.File("einstellungen.json"));
        File.WriteAllText(_temp.File("eine.csv"), "Spalte\na\n");

        var zplLabel = Save(Sample(PrinterLanguage.Zpl), "zpl.plakette");
        var (zplCode, _, zplError) = Cli("drucken", zplLabel, "--drucker", "Gruppe", "--csv", _temp.File("eine.csv"));
        Assert.True(zplCode == CommandLine.ExitOk, zplError);
        Assert.False(File.Exists(epl.Address));
        Assert.Contains("^XA", File.ReadAllText(zpl.Address!), StringComparison.Ordinal);
        File.Delete(zpl.Address!);

        var eplLabel = Save(Sample(PrinterLanguage.Epl2), "epl.plakette");
        var (eplCode, eplOut, eplError) = Cli("drucken", eplLabel, "--drucker", "Gruppe", "--csv", _temp.File("eine.csv"), "--kopien", "2");
        Assert.True(eplCode == CommandLine.ExitOk, eplError);
        MatchesGolden(File.ReadAllBytes(epl.Address!));
        Assert.False(File.Exists(zpl.Address));
        // Die Erfolgsmeldung nennt die Sprache der Daten, nicht die eines Mitglieds
        Assert.Contains(PrinterLanguages.SavedMessage(2, epl.Address!, PrinterLanguage.Epl2), eplOut, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Gruppe_ohne_Mitglied_der_Sprache_sendet_nichts_und_sagt_warum()
    {
        var epl = new PrinterDefinition("epl", "EPL", PrinterKind.File, _temp.File("nur.epl")) { Language = PrinterLanguage.Epl2 };
        var group = new PrinterDefinition("gruppe", "Gruppe", PrinterKind.Group, "") { Members = ["epl"] };
        var route = new PrintRoute { Directory = () => [epl, group], Language = PrinterLanguage.Zpl, LabelLanguage = PrinterLanguage.Zpl };

        var result = await PrintGate.SendAsync(group, Encoding.ASCII.GetBytes("^XA^XZ"), 1, route, CancellationToken.None);

        Assert.False(result.Success);
        Assert.Contains(string.Format(System.Globalization.CultureInfo.CurrentCulture, DeviceStrings.Device_Language_DataMismatch, "ZPL", "EPL", "EPL2"), result.Message, StringComparison.Ordinal);
        Assert.False(File.Exists(epl.Address));
        // Ein ZPL-Drucker (Standard) nimmt die Sprache des Etiketts – EPL2-Daten eines EPL2-Etiketts, aber keine Rohdaten in EPL2
        var zpl = new PrinterDefinition("zpl", "ZPL", PrinterKind.File, _temp.File("z.out"));
        Assert.Null(PrinterLanguages.DataRefusal(zpl, PrinterLanguage.Epl2, PrinterLanguage.Epl2));
        Assert.NotNull(PrinterLanguages.DataRefusal(zpl, PrinterLanguage.Epl2, null));
        Assert.NotNull(PrinterLanguages.DataRefusal(zpl, PrinterLanguage.Epl2, PrinterLanguage.Zpl));
        Assert.Null(PrinterLanguages.DataRefusal(epl, PrinterLanguage.Epl2, PrinterLanguage.Zpl));
    }

    [Fact]
    public async Task Hotfolder_trennt_Auftraege_verschiedener_Sprachen_in_eigene_Sendungen()
    {
        var output = _temp.File("ausgabe.out");
        var printer = new PrinterDefinition("p1", "Lager", PrinterKind.File, output);
        var templates = _temp.File("gemischt");
        Directory.CreateDirectory(templates);
        LabelFile.Save(Sample(PrinterLanguage.Epl2), Path.Combine(templates, "epl.plakette"));
        LabelFile.Save(Sample(PrinterLanguage.Zpl), Path.Combine(templates, "zpl.plakette"));
        var session = new PrintSession(printer, new FixedClock(Now), () => new UnsupportedPlatform());
        var eplJob = new PrintJob(LabelFile.Load(Path.Combine(templates, "epl.plakette")), 1, 1, new Dictionary<string, string>(), new Dictionary<string, long>());
        var zplJob = eplJob with { Document = LabelFile.Load(Path.Combine(templates, "zpl.plakette")) };

        Assert.Null(session.Add(eplJob, CancellationToken.None));
        Assert.Equal(PrinterLanguage.Epl2, session.Language);
        Assert.False(session.Fits(zplJob));
        Assert.Contains(PrinterLanguages.DisplayName(PrinterLanguage.Zpl), session.Add(zplJob, CancellationToken.None), StringComparison.Ordinal);
        Assert.Equal(1, session.Count);

        // Der JobRunner beginnt dafür eine neue Sendung: beide gedruckt, jede in ihrer Sprache (die Datei hält die letzte)
        var runner = new JobRunner(new JobRunnerOptions
        {
            TemplateFolder = templates,
            Settings = new PlaketteSettings { Printers = [printer], DefaultPrinterId = "p1" },
            Source = ProductionSource.Hotfolder,
            Clock = new FixedClock(Now),
            Platform = () => new UnsupportedPlatform(),
        });
        var done = await runner.RunAsync([new ProductionJob { Template = "epl" }, new ProductionJob { Template = "zpl" }], CancellationToken.None);
        Assert.All(done, d => Assert.True(d.Success, d.Message));
        var last = File.ReadAllText(output);
        Assert.Contains("^XA", last, StringComparison.Ordinal);
        Assert.DoesNotContain("\nN\n", last, StringComparison.Ordinal);
    }

    // ================= Nachdruck nur in derselben Sprache =================

    [Fact]
    public async Task Nachdruck_eines_EPL2_Auftrags_geht_nicht_an_einen_ZPL_Drucker()
    {
        var monitor = new ProductionMonitor(new ProductionSettings { LogFolder = _temp.File("protokoll"), ReprintReasonRequired = false }, new FixedClock(Now), "ICT\\anna", "PC1");
        ProductionMonitor.Use(monitor);
        var epl = new PrinterDefinition("epl", "EPL", PrinterKind.File, _temp.File("erst.epl")) { Language = PrinterLanguage.Epl2 };
        var otherEpl = new PrinterDefinition("epl2", "EPL zwei", PrinterKind.File, _temp.File("zweit.epl")) { Language = PrinterLanguage.Epl2 };
        var zpl = new PrinterDefinition("zpl", "ZPL", PrinterKind.File, _temp.File("nach.zpl"));
        using var settings = PrintGate.UseSettings(() => new PlaketteSettings { Printers = [epl, otherEpl, zpl] }, local: true);
        var doc = Sample(PrinterLanguage.Zpl);
        var service = new PrintService(new FixedClock(Now), () => new UnsupportedPlatform()) { CheckStatus = false, Settings = new PlaketteSettings() };
        var first = await service.PrintAsync(new PrintJob(doc, 1, 2, new Dictionary<string, string>(), new Dictionary<string, long>()), epl, CancellationToken.None);
        Assert.True(first.Success, first.Message);
        var original = Assert.Single(monitor.Log.Read());

        var refused = await Reprint.RunAsync(monitor, original, zpl, null, () => new UnsupportedPlatform(), CancellationToken.None, checkStatus: false);
        Assert.False(refused.Success);
        Assert.Contains(string.Format(System.Globalization.CultureInfo.CurrentCulture, DeviceStrings.Device_Language_DataMismatch, "EPL2", "ZPL", "ZPL"), refused.Message, StringComparison.Ordinal);
        Assert.False(File.Exists(zpl.Address));
        Assert.Equal(ProductionEventKind.Failed, monitor.Log.Read().Last().Kind);

        // Auf einen anderen EPL2-Drucker: genau die archivierten Bytes
        var again = await Reprint.RunAsync(monitor, original, otherEpl, null, () => new UnsupportedPlatform(), CancellationToken.None, checkStatus: false);
        Assert.True(again.Success, again.Message);
        MatchesGolden(File.ReadAllBytes(otherEpl.Address!));
    }

    [Fact]
    public async Task Nachdruck_von_Rohdaten_ohne_bekannten_Drucker_nur_auf_dasselbe_Geraet()
    {
        var monitor = new ProductionMonitor(new ProductionSettings { LogFolder = _temp.File("protokoll"), ReprintReasonRequired = false }, new FixedClock(Now), "ICT\\anna", "PC1");
        ProductionMonitor.Use(monitor);
        var gone = new PrinterDefinition("weg", "Weg", PrinterKind.File, _temp.File("roh.out")) { Language = PrinterLanguage.Epl2 };
        var raw = await PrintGate.SendWithProductionAsync(gone, [Encoding.ASCII.GetBytes("\nN\nP1\n")], [], new PrintRoute(), ProductionSource.Other, CancellationToken.None);
        Assert.True(raw.Success, raw.Message);
        var original = Assert.Single(monitor.Log.Read());
        File.Delete(gone.Address!);
        // Der Drucker ist nicht mehr eingerichtet: die Sprache der Rohdaten ist unbekannt
        using var settings = PrintGate.UseSettings(() => new PlaketteSettings(), local: true);

        var other = new PrinterDefinition("zpl", "ZPL", PrinterKind.File, _temp.File("anders.zpl"));
        var refused = await Reprint.RunAsync(monitor, original, other, null, () => new UnsupportedPlatform(), CancellationToken.None, checkStatus: false);
        Assert.False(refused.Success);
        Assert.Contains(string.Format(System.Globalization.CultureInfo.CurrentCulture, DeviceStrings.Device_Reprint_LanguageUnknown, "Weg"), refused.Message, StringComparison.Ordinal);
        Assert.False(File.Exists(other.Address));

        var same = new PrinterDefinition("log", "Weg", PrinterKind.File, gone.Address);
        var again = await Reprint.RunAsync(monitor, original, same, null, () => new UnsupportedPlatform(), CancellationToken.None, checkStatus: false);
        Assert.True(again.Success, again.Message);
        Assert.Equal("\nN\nP1\n", File.ReadAllText(gone.Address!));
    }

    [Fact]
    public async Task Nachdruck_eines_Gruppenauftrags_mit_Mitgliedern_verschiedener_Sprachen_wird_abgelehnt()
    {
        var monitor = new ProductionMonitor(new ProductionSettings { LogFolder = _temp.File("protokoll"), ReprintReasonRequired = false }, new FixedClock(Now), "ICT\\anna", "PC1");
        ProductionMonitor.Use(monitor);
        // Gruppe [EPL2-Mitglied zuerst, ZPL-Mitglied]; die Seite Drucken erzeugt die Daten je Mitglied – das Protokoll nennt die Gruppe
        var (epl, zpl, group) = GroupOfEplAndZpl();
        var other = new PrinterDefinition("anders", "Anders", PrinterKind.File, _temp.File("anders.zpl"));
        PrinterDefinition[] printers = [epl, zpl, group, other];
        using var settings = PrintGate.UseSettings(() => new PlaketteSettings { Printers = printers }, local: true);
        var service = new PrintService(new FixedClock(Now), () => new UnsupportedPlatform()) { CheckStatus = false, Settings = new PlaketteSettings(), Directory = () => printers };
        var first = await service.PrintAsync(new PrintJob(Sample(PrinterLanguage.Zpl), 1, 2, new Dictionary<string, string>(), new Dictionary<string, long>()), group, CancellationToken.None);
        Assert.True(first.Success, first.Message);
        MatchesGolden(File.ReadAllBytes(epl.Address!));
        Assert.False(File.Exists(zpl.Address));
        File.Delete(epl.Address!);
        var original = Assert.Single(monitor.Log.Read());

        // Welche Sprache die archivierten Daten haben, lässt sich nicht bestimmen: abgelehnt, auf jedem Drucker, nichts geschrieben
        string expected = string.Format(System.Globalization.CultureInfo.CurrentCulture, DeviceStrings.Device_Reprint_GroupLanguagesDiffer, "Gruppe", "EPL2, ZPL");
        foreach (var target in new[] { other, group, zpl })
        {
            var refused = await Reprint.RunAsync(monitor, original, target, null, () => new UnsupportedPlatform(), CancellationToken.None, checkStatus: false);
            Assert.False(refused.Success);
            Assert.Contains(expected, refused.Message, StringComparison.Ordinal);
            Assert.Equal(ProductionEventKind.Failed, monitor.Log.Read().Last().Kind);
        }
        Assert.False(File.Exists(other.Address));
        Assert.False(File.Exists(zpl.Address));
        Assert.False(File.Exists(epl.Address));
    }

    [Fact]
    public async Task Nachdruck_eines_Gruppenauftrags_mit_Mitgliedern_einer_Sprache_nur_in_dieser_Sprache()
    {
        var monitor = new ProductionMonitor(new ProductionSettings { LogFolder = _temp.File("protokoll"), ReprintReasonRequired = false }, new FixedClock(Now), "ICT\\anna", "PC1");
        ProductionMonitor.Use(monitor);
        var a = new PrinterDefinition("a", "EPL A", PrinterKind.File, _temp.File("a.epl")) { Language = PrinterLanguage.Epl2 };
        var b = new PrinterDefinition("b", "EPL B", PrinterKind.File, _temp.File("b.epl")) { Language = PrinterLanguage.Epl2 };
        var group = new PrinterDefinition("gruppe", "Gruppe", PrinterKind.Group, "") { Members = ["a", "b"] };
        var zpl = new PrinterDefinition("zpl", "ZPL", PrinterKind.File, _temp.File("nach.zpl"));
        var otherEpl = new PrinterDefinition("e", "EPL C", PrinterKind.File, _temp.File("c.epl")) { Language = PrinterLanguage.Epl2 };
        PrinterDefinition[] printers = [a, b, group, zpl, otherEpl];
        using var settings = PrintGate.UseSettings(() => new PlaketteSettings { Printers = printers }, local: true);
        var service = new PrintService(new FixedClock(Now), () => new UnsupportedPlatform()) { CheckStatus = false, Settings = new PlaketteSettings(), Directory = () => printers };
        var first = await service.PrintAsync(new PrintJob(Sample(PrinterLanguage.Zpl), 1, 2, new Dictionary<string, string>(), new Dictionary<string, long>()), group, CancellationToken.None);
        Assert.True(first.Success, first.Message);
        var original = Assert.Single(monitor.Log.Read());

        var refused = await Reprint.RunAsync(monitor, original, zpl, null, () => new UnsupportedPlatform(), CancellationToken.None, checkStatus: false);
        Assert.False(refused.Success);
        Assert.Contains(string.Format(System.Globalization.CultureInfo.CurrentCulture, DeviceStrings.Device_Language_DataMismatch, "EPL2", "ZPL", "ZPL"), refused.Message, StringComparison.Ordinal);
        Assert.False(File.Exists(zpl.Address));

        var again = await Reprint.RunAsync(monitor, original, otherEpl, null, () => new UnsupportedPlatform(), CancellationToken.None, checkStatus: false);
        Assert.True(again.Success, again.Message);
        MatchesGolden(File.ReadAllBytes(otherEpl.Address!));
    }

    [Fact]
    public async Task Nachdruck_von_Rohdaten_an_eine_Gruppe_nur_auf_dieselbe_Gruppe()
    {
        var monitor = new ProductionMonitor(new ProductionSettings { LogFolder = _temp.File("protokoll"), ReprintReasonRequired = false }, new FixedClock(Now), "ICT\\anna", "PC1");
        ProductionMonitor.Use(monitor);
        var member = new PrinterDefinition("m", "Mitglied", PrinterKind.File, _temp.File("mitglied.zpl"));
        var group = new PrinterDefinition("gruppe", "Gruppe", PrinterKind.Group, "") { Members = ["m"] };
        var otherGroup = new PrinterDefinition("andere", "Andere Gruppe", PrinterKind.Group, "") { Members = ["m"] };
        var other = new PrinterDefinition("zpl", "ZPL", PrinterKind.File, _temp.File("anders.zpl"));
        using var settings = PrintGate.UseSettings(() => new PlaketteSettings { Printers = [member, group, otherGroup, other] }, local: true);
        var raw = await PrintGate.SendWithProductionAsync(group, [Encoding.ASCII.GetBytes("^XA^XZ")], [], new PrintRoute(), ProductionSource.Other, CancellationToken.None);
        Assert.True(raw.Success, raw.Message);
        var original = Assert.Single(monitor.Log.Read());
        File.Delete(member.Address!);

        // Rohdaten haben keine Sprache: auf dieselbe Gruppe wie in 0.2 (ungeprüft wie beim ersten Senden) …
        var again = await Reprint.RunAsync(monitor, original, group, null, () => new UnsupportedPlatform(), CancellationToken.None, checkStatus: false);
        Assert.True(again.Success, again.Message);
        Assert.Equal("^XA^XZ", File.ReadAllText(member.Address!));
        File.Delete(member.Address!);

        // … aber auf keinen anderen Drucker und keine andere Gruppe; die Meldung sagt nicht „nicht mehr eingerichtet“
        string expected = string.Format(System.Globalization.CultureInfo.CurrentCulture, DeviceStrings.Device_Reprint_LanguageUndetermined, "Gruppe");
        foreach (var target in new[] { other, otherGroup })
        {
            var refused = await Reprint.RunAsync(monitor, original, target, null, () => new UnsupportedPlatform(), CancellationToken.None, checkStatus: false);
            Assert.False(refused.Success);
            Assert.Contains(expected, refused.Message, StringComparison.Ordinal);
        }
        Assert.False(File.Exists(other.Address));
        Assert.False(File.Exists(member.Address));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Nachdruck_einer_entfernten_Gruppe_geht_nie_an_eine_andere_Gruppe_oder_einen_ZPL_Drucker(bool otherGroup)
    {
        var monitor = new ProductionMonitor(new ProductionSettings { LogFolder = _temp.File("protokoll"), ReprintReasonRequired = false }, new FixedClock(Now), "ICT\\anna", "PC1");
        ProductionMonitor.Use(monitor);
        var epl = new PrinterDefinition("epl", "EPL", PrinterKind.File, _temp.File("mitglied.epl")) { Language = PrinterLanguage.Epl2 };
        var group = new PrinterDefinition("gruppe", "Gruppe", PrinterKind.Group, "") { Members = ["epl"] };
        var zpl = new PrinterDefinition("zpl", "ZPL", PrinterKind.File, _temp.File("nach.zpl"));
        PrinterDefinition[] printers = [epl, group, zpl];
        using var settings = PrintGate.UseSettings(() => new PlaketteSettings { Printers = printers }, local: true);
        var service = new PrintService(new FixedClock(Now), () => new UnsupportedPlatform()) { CheckStatus = false, Settings = new PlaketteSettings(), Directory = () => printers };
        var first = await service.PrintAsync(new PrintJob(Sample(PrinterLanguage.Zpl), 1, 2, new Dictionary<string, string>(), new Dictionary<string, long>()), group, CancellationToken.None);
        Assert.True(first.Success, first.Message);
        MatchesGolden(File.ReadAllBytes(epl.Address!));
        File.Delete(epl.Address!);
        var original = Assert.Single(monitor.Log.Read());

        // Die Gruppe wird entfernt; ggf. kommt eine andere Gruppe (ohne Adresse wie jede Gruppe) nur mit einem ZPL-Mitglied
        var newGroup = new PrinterDefinition("neu", "Neue Gruppe", PrinterKind.Group, "") { Members = ["zpl"] };
        printers = otherGroup ? [epl, zpl, newGroup] : [epl, zpl];

        // Die EPL2-Daten gehen weder an den ZPL-Drucker noch an die andere Gruppe
        string expected = string.Format(System.Globalization.CultureInfo.CurrentCulture, DeviceStrings.Device_Reprint_LanguageUnknown, "Gruppe");
        foreach (var target in otherGroup ? new[] { zpl, newGroup } : [zpl])
        {
            var refused = await Reprint.RunAsync(monitor, original, target, null, () => new UnsupportedPlatform(), CancellationToken.None, checkStatus: false);
            Assert.False(refused.Success);
            Assert.Contains(expected, refused.Message, StringComparison.Ordinal);
            Assert.Equal(ProductionEventKind.Failed, monitor.Log.Read().Last().Kind);
        }
        Assert.False(File.Exists(zpl.Address));
        Assert.False(File.Exists(epl.Address));
    }

    [Fact]
    public async Task Nachdruck_nach_Sprachwechsel_des_Druckers_wird_abgelehnt()
    {
        var monitor = new ProductionMonitor(new ProductionSettings { LogFolder = _temp.File("protokoll"), ReprintReasonRequired = false }, new FixedClock(Now), "ICT\\anna", "PC1");
        ProductionMonitor.Use(monitor);
        var epl = new PrinterDefinition("epl", "EPL", PrinterKind.File, _temp.File("erst.epl")) { Language = PrinterLanguage.Epl2 };
        var otherEpl = new PrinterDefinition("epl2", "EPL zwei", PrinterKind.File, _temp.File("zweit.epl")) { Language = PrinterLanguage.Epl2 };
        PrinterDefinition[] printers = [epl, otherEpl];
        using var settings = PrintGate.UseSettings(() => new PlaketteSettings { Printers = printers }, local: true);
        var service = new PrintService(new FixedClock(Now), () => new UnsupportedPlatform()) { CheckStatus = false, Settings = new PlaketteSettings() };
        var first = await service.PrintAsync(new PrintJob(Sample(PrinterLanguage.Epl2), 1, 2, new Dictionary<string, string>(), new Dictionary<string, long>()), epl, CancellationToken.None);
        Assert.True(first.Success, first.Message);
        MatchesGolden(File.ReadAllBytes(epl.Address!));
        File.Delete(epl.Address!);
        var original = Assert.Single(monitor.Log.Read());

        // Der Drucker spricht jetzt CPCL: ein EPL2-Etikett kann er so nicht drucken – die Sprache wurde geändert
        var cpcl = epl with { Language = PrinterLanguage.Cpcl };
        printers = [cpcl, otherEpl];
        // Ein Protokoll ohne Sprache (vor 0.3): abgelehnt, auch auf dem anderen EPL2-Drucker
        var legacy = original with { Language = null };
        string expected = string.Format(System.Globalization.CultureInfo.CurrentCulture, DeviceStrings.Device_Reprint_LanguageChanged, "EPL");
        foreach (var target in new[] { cpcl, otherEpl })
        {
            var refused = await Reprint.RunAsync(monitor, legacy, target, null, () => new UnsupportedPlatform(), CancellationToken.None, checkStatus: false);
            Assert.False(refused.Success);
            Assert.Contains(expected, refused.Message, StringComparison.Ordinal);
        }
        Assert.False(File.Exists(cpcl.Address));
        Assert.False(File.Exists(otherEpl.Address));

        // C13: Das Protokoll nennt die Sprache der Daten – nie an den umgestellten CPCL-Drucker, an einen EPL2-Drucker schon
        Assert.Equal("epl2", original.Language);
        var mismatch = await Reprint.RunAsync(monitor, original, cpcl, null, () => new UnsupportedPlatform(), CancellationToken.None, checkStatus: false);
        Assert.False(mismatch.Success);
        Assert.Contains(string.Format(System.Globalization.CultureInfo.CurrentCulture, DeviceStrings.Device_Language_DataMismatch, "EPL2", "EPL", "CPCL"),
            mismatch.Message, StringComparison.Ordinal);
        Assert.False(File.Exists(cpcl.Address));
        var ok = await Reprint.RunAsync(monitor, original, otherEpl, null, () => new UnsupportedPlatform(), CancellationToken.None, checkStatus: false);
        Assert.True(ok.Success, ok.Message);
        MatchesGolden(File.ReadAllBytes(otherEpl.Address!));
    }

    [Fact]
    public async Task Nachdruck_eines_Etiketts_ohne_Bindung_von_einem_geloeschten_EPL2_Drucker_geht_nie_an_ZPL()
    {
        // C13 (Hinweis aus C1): Ohne Sprache im Protokoll galt für einen gelöschten Drucker die Bindung des Etiketts – ohne
        // Bindung ZPL –, und die EPL2-Daten hätten an einen ZPL-Drucker gehen können
        var monitor = new ProductionMonitor(new ProductionSettings { LogFolder = _temp.File("protokoll"), ReprintReasonRequired = false }, new FixedClock(Now), "ICT\anna", "PC1");
        ProductionMonitor.Use(monitor);
        var epl = new PrinterDefinition("epl", "EPL", PrinterKind.File, _temp.File("erst.epl")) { Language = PrinterLanguage.Epl2 };
        var zpl = new PrinterDefinition("zpl", "ZPL", PrinterKind.File, _temp.File("nach.zpl"));
        var otherEpl = new PrinterDefinition("epl2", "EPL zwei", PrinterKind.File, _temp.File("zweit.epl")) { Language = PrinterLanguage.Epl2 };
        PrinterDefinition[] printers = [epl, zpl, otherEpl];
        using var settings = PrintGate.UseSettings(() => new PlaketteSettings { Printers = printers }, local: true);
        var doc = Sample(PrinterLanguage.Zpl);
        doc.Setup.Printer = null;
        var service = new PrintService(new FixedClock(Now), () => new UnsupportedPlatform()) { CheckStatus = false, Settings = new PlaketteSettings() };
        var first = await service.PrintAsync(new PrintJob(doc, 1, 2, new Dictionary<string, string>(), new Dictionary<string, long>()), epl, CancellationToken.None);
        Assert.True(first.Success, first.Message);
        var original = Assert.Single(monitor.Log.Read());
        Assert.Equal("epl2", original.Language);

        // Der EPL2-Drucker wird gelöscht
        printers = [zpl, otherEpl];
        var refused = await Reprint.RunAsync(monitor, original, zpl, null, () => new UnsupportedPlatform(), CancellationToken.None, checkStatus: false);
        Assert.False(refused.Success);
        Assert.Contains(string.Format(System.Globalization.CultureInfo.CurrentCulture, DeviceStrings.Device_Language_DataMismatch, "EPL2", "ZPL", "ZPL"),
            refused.Message, StringComparison.Ordinal);
        Assert.False(File.Exists(zpl.Address));
        var again = await Reprint.RunAsync(monitor, original, otherEpl, null, () => new UnsupportedPlatform(), CancellationToken.None, checkStatus: false);
        Assert.True(again.Success, again.Message);
        Assert.Equal(File.ReadAllBytes(epl.Address!), File.ReadAllBytes(otherEpl.Address!));
    }

    [Fact]
    public async Task Nachdruck_einer_Gruppe_deren_Mitglieder_das_Etikett_nicht_mehr_drucken_wird_abgelehnt()
    {
        var monitor = new ProductionMonitor(new ProductionSettings { LogFolder = _temp.File("protokoll"), ReprintReasonRequired = false }, new FixedClock(Now), "ICT\\anna", "PC1");
        ProductionMonitor.Use(monitor);
        var epl = new PrinterDefinition("epl", "EPL", PrinterKind.File, _temp.File("mitglied.epl")) { Language = PrinterLanguage.Epl2 };
        var group = new PrinterDefinition("gruppe", "Gruppe", PrinterKind.Group, "") { Members = ["epl"] };
        PrinterDefinition[] printers = [epl, group];
        using var settings = PrintGate.UseSettings(() => new PlaketteSettings { Printers = printers }, local: true);
        var service = new PrintService(new FixedClock(Now), () => new UnsupportedPlatform()) { CheckStatus = false, Settings = new PlaketteSettings(), Directory = () => printers };
        var first = await service.PrintAsync(new PrintJob(Sample(PrinterLanguage.Epl2), 1, 2, new Dictionary<string, string>(), new Dictionary<string, long>()), group, CancellationToken.None);
        Assert.True(first.Success, first.Message);
        File.Delete(epl.Address!);
        var original = Assert.Single(monitor.Log.Read());

        // Das Mitglied spricht jetzt CPCL: kein Mitglied kann das EPL2-Etikett drucken – nicht ungeprüft an dieselbe Gruppe
        printers = [epl with { Language = PrinterLanguage.Cpcl }, group];
        var refused = await Reprint.RunAsync(monitor, original, group, null, () => new UnsupportedPlatform(), CancellationToken.None, checkStatus: false);
        Assert.False(refused.Success);
        Assert.Contains(string.Format(System.Globalization.CultureInfo.CurrentCulture, DeviceStrings.Device_Reprint_LanguageChanged, "Gruppe"), refused.Message, StringComparison.Ordinal);
        Assert.False(File.Exists(epl.Address));
    }

    [Fact]
    public async Task Nachdruck_einer_Gruppe_ohne_Vorlage_nennt_keine_geratene_Sprache()
    {
        var logFolder = _temp.File("protokoll");
        var monitor = new ProductionMonitor(new ProductionSettings { LogFolder = logFolder, ReprintReasonRequired = false }, new FixedClock(Now), "ICT\\anna", "PC1");
        ProductionMonitor.Use(monitor);
        // Gruppe [Standardsprache, EPL2]: beide drucken ein EPL2-Etikett als EPL2
        var standard = new PrinterDefinition("std", "Standard", PrinterKind.File, _temp.File("std.out"));
        var epl = new PrinterDefinition("epl", "EPL", PrinterKind.File, _temp.File("mitglied.epl")) { Language = PrinterLanguage.Epl2 };
        var group = new PrinterDefinition("gruppe", "Gruppe", PrinterKind.Group, "") { Members = ["std", "epl"] };
        PrinterDefinition[] printers = [standard, epl, group];
        using var settings = PrintGate.UseSettings(() => new PlaketteSettings { Printers = printers }, local: true);
        var service = new PrintService(new FixedClock(Now), () => new UnsupportedPlatform()) { CheckStatus = false, Settings = new PlaketteSettings(), Directory = () => printers };
        var first = await service.PrintAsync(new PrintJob(Sample(PrinterLanguage.Epl2), 1, 2, new Dictionary<string, string>(), new Dictionary<string, long>()), group, CancellationToken.None);
        Assert.True(first.Success, first.Message);
        var original = Assert.Single(monitor.Log.Read());
        Assert.NotNull(original.TemplateHash);
        foreach (var file in Directory.GetFiles(logFolder, "*" + LabelFile.Extension, SearchOption.AllDirectories)) File.Delete(file);
        Assert.Null(monitor.Archive.LoadTemplate(original.TemplateHash));
        foreach (var file in new[] { standard.Address!, epl.Address! }) File.Delete(file);

        // Ohne Vorlage ist die Sprache des Standard-Mitglieds unbekannt: abgelehnt, ohne „ZPL“ zu raten
        var refused = await Reprint.RunAsync(monitor, original, group, null, () => new UnsupportedPlatform(), CancellationToken.None, checkStatus: false);
        Assert.False(refused.Success);
        Assert.Contains(string.Format(System.Globalization.CultureInfo.CurrentCulture, DeviceStrings.Device_Reprint_GroupLanguagesLabelDependent, "Gruppe"), refused.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("ZPL", refused.Message, StringComparison.Ordinal);
        Assert.False(File.Exists(standard.Address));
        Assert.False(File.Exists(epl.Address));
    }

    // ================= Schrift laden nur an ZPL-Drucker =================

    [Fact]
    public async Task Schrift_laden_schickt_kein_ZPL_an_einen_Drucker_einer_anderen_Sprache()
    {
        string before = Plakette.Core.Rendering.PrinterFontStore.Directory;
        try
        {
            Plakette.Core.Rendering.PrinterFontStore.Directory = _temp.File("schriften");
            const string zpl = "^XA\n^CWQ,E:TEST.TTF\n^XZ\n";
            var epl = new PrinterDefinition("epl", "EPL", PrinterKind.File, _temp.File("schrift.epl")) { Language = PrinterLanguage.Epl2 };
            var (ok, message) = await Plakette.Core.Rendering.PrinterFontDownload.SendAsync(epl, zpl, "E:TEST.TTF", [1, 2, 3], null, CancellationToken.None);
            Assert.False(ok);
            Assert.Contains(string.Format(System.Globalization.CultureInfo.CurrentCulture, DeviceStrings.Device_Language_DataMismatch, "ZPL", "EPL", "EPL2"), message, StringComparison.Ordinal);
            Assert.False(File.Exists(epl.Address));
            Assert.False(Directory.Exists(_temp.File("schriften")) && Directory.EnumerateFiles(_temp.File("schriften")).Any());

            // Ein ZPL-Drucker bekommt die Schrift wie bisher
            var zplPrinter = new PrinterDefinition("zpl", "ZPL", PrinterKind.File, _temp.File("schrift.zpl"));
            var (sent, sentMessage) = await Plakette.Core.Rendering.PrinterFontDownload.SendAsync(zplPrinter, zpl, "E:TEST.TTF", [1, 2, 3], null, CancellationToken.None);
            Assert.True(sent, sentMessage);
            Assert.Equal(zpl, File.ReadAllText(zplPrinter.Address!));
        }
        finally
        {
            Plakette.Core.Rendering.PrinterFontStore.Directory = before;
        }
    }

    // ================= Druck in Datei der Formulare nie in eine Etikettendatei =================

    [Theory]
    [InlineData("opfer.plakette")]
    [InlineData("opfer.nlbl")]
    [InlineData("opfer.lbl")]
    public async Task Formular_Umleitung_in_eine_Etikettendatei_schreibt_nichts(string name)
    {
        var victim = _temp.File(name);
        File.WriteAllText(victim, "unverändert");
        var (session, host, printing) = Session(Sample(PrinterLanguage.Zpl));

        await session.Run(Open(A(FormActionTypes.RedirectToFile, ("fileName", victim)), A(FormActionTypes.PrintLabel)));

        Assert.Equal("unverändert", File.ReadAllText(victim));
        Assert.Empty(printing.Sent);
        Assert.Contains(host.Messages, m => m.Text.Contains(string.Format(System.Globalization.CultureInfo.CurrentCulture, DeviceStrings.Device_File_TargetIsLabelFile, victim), StringComparison.Ordinal));
    }

    [Fact]
    public async Task Formular_Auftragsdatei_mit_festem_Namen_einer_Etikettendatei_schreibt_nichts()
    {
        var folder = _temp.File("auftraege");
        Directory.CreateDirectory(folder);
        var victim = Path.Combine(folder, "x.plakette");
        File.WriteAllText(victim, "unverändert");
        var (session, host, _) = Session(Sample(PrinterLanguage.Zpl));
        var form = new FormDefinition { Id = "f" };
        form.Set("distributedPrinting", "jobFile");
        form.Set("jobFolder", folder);
        form.Set("jobFileNameKind", "fixed");
        form.Set("jobFileName", "x.plakette");
        await OpenForm(session, form);

        await session.Run(Open(A(FormActionTypes.PrintLabel)));

        Assert.Equal("unverändert", File.ReadAllText(victim));
        Assert.Equal([victim], Directory.GetFiles(folder));
        Assert.Contains(host.Messages, m => m.Text.Contains(string.Format(System.Globalization.CultureInfo.CurrentCulture, DeviceStrings.Device_File_TargetIsLabelFile, victim), StringComparison.Ordinal));
    }

    [Fact]
    public async Task Formular_Umleitung_in_ein_PDF_mit_Endung_einer_Etikettendatei_schreibt_nichts()
    {
        var victim = _temp.File("opfer.plakette");
        File.WriteAllText(victim, "unverändert");
        var pdf = new CountingPdf();
        var (session, host, printing) = Session(Sample(PrinterLanguage.Zpl), services: s => s with { FindExporter = id => id == "pdf" ? pdf : null });

        await session.Run(Open(A(FormActionTypes.RedirectToPdf, ("fileName", victim)), A(FormActionTypes.PrintLabel)));

        Assert.Equal("unverändert", File.ReadAllText(victim));
        Assert.Equal(0, pdf.Calls);
        Assert.Empty(printing.Sent);
        Assert.Contains(host.Messages, m => m.Text.Contains(string.Format(System.Globalization.CultureInfo.CurrentCulture, ExportStrings.Export_IsLabelFile, victim), StringComparison.Ordinal));
    }

    /// <summary>Ein PDF-Export für die Tests, der nur zählt.</summary>
    private sealed class CountingPdf : Plakette.Core.Extensibility.ILabelExporter
    {
        public int Calls { get; private set; }
        public string Id => "pdf";
        public string DisplayName => "PDF";
        public IReadOnlyList<string> Extensions => [".pdf"];
        public Plakette.Core.Extensibility.ExportResult Export(LabelDocument document, Stream output, Plakette.Core.Extensibility.ExportOptions options, CancellationToken cancellationToken)
        {
            Calls++;
            output.Write("%PDF"u8);
            return new Plakette.Core.Extensibility.ExportResult(output.Length, []);
        }
    }

    // ================= Drucker abfragen =================

    [Theory]
    [InlineData(99)]
    [InlineData(8)]             // bekannt, noch nicht gedruckt (Brother QL über den Test-Haken)
    [InlineData((int)PrinterLanguage.Epl2)]
    public async Task Abfrage_schickt_nichts_an_einen_Drucker_ohne_Abfrage(int language)
    {
        // Seit C4 druckt Plakette Brother QL; „bekannt, noch nicht gedruckt“ über den Test-Haken des Katalogs
        using var notPrinted = PrinterLanguageCatalog.TreatAsNotPrintedForTests(PrinterLanguage.BrotherQl);
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            int port = ((IPEndPoint)listener.LocalEndpoint).Port;
            var printer = new PrinterDefinition("p", "Gerät", PrinterKind.Network, "127.0.0.1:" + port.ToString(System.Globalization.CultureInfo.InvariantCulture)) { Language = (PrinterLanguage)language };
            await Assert.ThrowsAsync<IOException>(() => PrinterQuery.QueryAsync(printer, CancellationToken.None));
            Assert.False(listener.Pending());
        }
        finally
        {
            listener.Stop();
        }
    }

    [Fact]
    public async Task Abfrage_schickt_nichts_bei_Profil_ohne_Abfrage()
    {
        const string id = "zpl-ohne-abfrage-c1";
        using var profiles = PrinterProfiles.UseForTests(new PrinterProfile(id, PrinterLanguage.Zpl, [203], 104, 991, 9_999, [], new ProfileNotes(null, [], Query: false)));
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            int port = ((IPEndPoint)listener.LocalEndpoint).Port;
            var printer = new PrinterDefinition("p", "Emulation", PrinterKind.Network, "127.0.0.1:" + port.ToString(System.Globalization.CultureInfo.InvariantCulture)) { ProfileId = id };
            var ex = await Assert.ThrowsAsync<IOException>(() => PrinterQuery.QueryAsync(printer, CancellationToken.None));
            Assert.Equal(string.Format(System.Globalization.CultureInfo.CurrentCulture, DeviceStrings.Device_Query_NotForLanguage, "Emulation", "ZPL"), ex.Message);
            Assert.False(listener.Pending());
        }
        finally
        {
            listener.Stop();
        }
    }

    // ================= status --drucker =================

    /// <summary>Einstellungen mit einem Netzwerkdrucker „Netz“ (roher Eintrag) als Standarddrucker.</summary>
    private void Settings(string entry) =>
        File.WriteAllText(_temp.File("einstellungen.json"), "{\n  \"Printers\": [\n    " + entry + "\n  ],\n  \"DefaultPrinterId\": \"netz\"\n}");

    private static string NetworkEntry(string address, string language, string? profile = null) =>
        "{ \"Id\": \"netz\", \"Name\": \"Netz\", \"Kind\": \"Network\", \"Address\": \"" + address + "\", \"Language\": " + language
        + (profile is null ? "" : ", \"ProfileId\": \"" + profile + "\"") + " }";

    [Theory]
    [InlineData("1")]           // EPL2
    [InlineData("99")]          // unbekannt (neuere Version)
    [InlineData("\"Fantasie\"")]
    [InlineData("8")]           // bekannt, noch nicht gedruckt (Brother QL über den Test-Haken)
    public async Task Status_eines_Druckers_ohne_Abfrage_schickt_nichts(string language)
    {
        // Seit C4 druckt Plakette Brother QL; „bekannt, noch nicht gedruckt“ über den Test-Haken des Katalogs
        using var notPrinted = PrinterLanguageCatalog.TreatAsNotPrintedForTests(PrinterLanguage.BrotherQl);
        Assert.Equal(PrinterLanguage.Epl2, (PrinterLanguage)1);
        using var receiver = new Receiver();
        Settings(NetworkEntry(receiver.Address, language));
        foreach (var args in new[] { new[] { "zustand", "--drucker", "Netz" }, ["status"], ["status", "--printer", "netz", "--json"] })
        {
            var (code, output, error) = Cli([.. args, "--zeitlimit", "1"]);
            Assert.Equal(3, code);
            Assert.Contains(JobStrings.Job_Cli_StateUnknown, output + error, StringComparison.Ordinal);
        }
        Assert.Empty(await receiver.ConnectionsAsync(0));
    }

    [Fact]
    public async Task Status_bei_Profil_ohne_Abfrage_schickt_nichts_ZPL_fragt_weiter_mit_HS()
    {
        const string id = "zpl-ohne-abfrage-c1-status";
        using var profiles = PrinterProfiles.UseForTests(new PrinterProfile(id, PrinterLanguage.Zpl, [203], 104, 991, 9_999, [], new ProfileNotes(null, [], Query: false)));
        using (var receiver = new Receiver())
        {
            Settings(NetworkEntry(receiver.Address, "0", id));
            var (code, output, error) = Cli("status", "--drucker", "Netz", "--zeitlimit", "1");
            Assert.Equal(3, code);
            Assert.Contains(string.Format(System.Globalization.CultureInfo.CurrentCulture, DeviceStrings.Device_Query_NotForLanguage, "Netz", "ZPL"), output + error, StringComparison.Ordinal);
            Assert.Empty(await receiver.ConnectionsAsync(0));
        }

        // Gegenprobe: ein ZPL-Drucker mit Abfrage bekommt ~HS wie in 0.2 (der Empfänger antwortet nicht → unbekannt)
        using (var receiver = new Receiver())
        {
            Settings(NetworkEntry(receiver.Address, "0"));
            Assert.Equal(3, Cli("status", "--drucker", "Netz", "--zeitlimit", "1").Code);
            var sent = Assert.Single(await receiver.ConnectionsAsync(1));
            Assert.StartsWith("~HS", Encoding.ASCII.GetString(sent), StringComparison.Ordinal);
        }
    }

    // ================= Formularaktion „Druckerstatus“ =================

    /// <summary>Der Druckereintrag „Netz“ aus den Einstellungen (geladen wie in der App, auch mit unbekannter Sprache).</summary>
    private PrinterDefinition LoadedPrinter(string entry)
    {
        Settings(entry);
        return Assert.Single(SettingsStore.Load(_temp.File("einstellungen.json")).Printers);
    }

    /// <summary>Formular mit der Aktion „Druckerstatus“ an <paramref name="printer"/> über den echten Weg der Formulare.</summary>
    private static async Task<(Plakette.Tests.Forms.TestHost Host, FormSession Session)> FormStatusAsync(PrinterDefinition printer)
    {
        var document = Sample(PrinterLanguage.Zpl);
        foreach (var name in new[] { "Status", "Bereit", "Papier", "Kopf" }) document.SolutionVariables.Add(new PromptVariable { Name = name });
        var (session, host, _) = Session(document, services: s => s with { Printing = new FormPrinting([printer], printer, () => new UnsupportedPlatform()) });
        await session.Run(A(FormActionTypes.PrinterStatus, ("printer", printer.Name), ("timeoutSeconds", "1"), ("statusVariable", "Status"),
            ("readyVariable", "Bereit"), ("paperOutVariable", "Papier"), ("headOpenVariable", "Kopf")));
        return (host, session);
    }

    [Theory]
    [InlineData("1")]           // EPL2
    [InlineData("2")]           // CPCL
    [InlineData("99")]          // unbekannt (neuere Version)
    [InlineData("\"Fantasie\"")]
    [InlineData("8")]           // bekannt, noch nicht gedruckt (Brother QL über den Test-Haken)
    public async Task Formular_Druckerstatus_schickt_nichts_an_einen_Drucker_ohne_Abfrage(string language)
    {
        // Seit C4 druckt Plakette Brother QL; „bekannt, noch nicht gedruckt“ über den Test-Haken des Katalogs
        using var notPrinted = PrinterLanguageCatalog.TreatAsNotPrintedForTests(PrinterLanguage.BrotherQl);
        using var receiver = new Receiver();
        var printer = LoadedPrinter(NetworkEntry(receiver.Address, language));
        string refusal = PrinterQuery.StatusRefusal(printer)!;
        Assert.NotNull(refusal);

        var (host, session) = await FormStatusAsync(printer);

        Assert.Empty(await receiver.ConnectionsAsync(0));
        Assert.Contains(host.Messages, m => m.Text.Contains(refusal, StringComparison.Ordinal));
        Assert.True(string.IsNullOrEmpty(session.Values.Get("Bereit")));
        // Bekannte, noch nicht gedruckte Sprache: der Grund nennt den Drucker, nicht das Etikett (kein setup.printer.language)
        if (language == "8")
        {
            Assert.Equal(string.Format(System.Globalization.CultureInfo.CurrentCulture, DeviceStrings.Device_Query_LanguageNotPrintedYet, "Netz",
                PrinterLanguages.DisplayName(PrinterLanguage.BrotherQl)), refusal);
            Assert.DoesNotContain("setup.printer.language", refusal, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Formular_Druckerstatus_bei_Profil_ohne_Abfrage_schickt_nichts_ZPL_fragt_weiter_mit_HS()
    {
        const string id = "zpl-ohne-abfrage-c1-formular";
        using var profiles = PrinterProfiles.UseForTests(new PrinterProfile(id, PrinterLanguage.Zpl, [203], 104, 991, 9_999, [], new ProfileNotes(null, [], Query: false)));
        using (var receiver = new Receiver())
        {
            var printer = LoadedPrinter(NetworkEntry(receiver.Address, "0", id));
            var (host, _) = await FormStatusAsync(printer);
            Assert.Empty(await receiver.ConnectionsAsync(0));
            Assert.Contains(host.Messages, m => m.Text.Contains(string.Format(System.Globalization.CultureInfo.CurrentCulture,
                DeviceStrings.Device_Query_NotForLanguage, "Netz", "ZPL"), StringComparison.Ordinal));
        }

        // Gegenprobe: ein ZPL-Drucker mit Abfrage bekommt ~HS wie in 0.2 (der Empfänger antwortet nicht → nicht verfügbar)
        using (var receiver = new Receiver())
        {
            var printer = LoadedPrinter(NetworkEntry(receiver.Address, "0"));
            var (host, _) = await FormStatusAsync(printer);
            var sent = Assert.Single(await receiver.ConnectionsAsync(1));
            Assert.Equal("~HS\r\n", Encoding.ASCII.GetString(sent));
            Assert.Contains(host.Messages, m => m.Text.Contains(string.Format(System.Globalization.CultureInfo.CurrentCulture,
                FormStrings.Form_Run_StatusUnavailable, "Netz"), StringComparison.Ordinal));
        }
    }

    [Fact]
    public async Task Formular_Druckerstatus_fragt_Drucker_mit_gepinntem_Zertifikat_nur_ueber_TLS()
    {
        using var certificate = SelfSigned();
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var requests = new List<string>();
        var errors = new List<string>();
        var server = Task.Run(async () =>
        {
            for (int i = 0; i < 2; i++)
            {
                using var client = await listener.AcceptTcpClientAsync();
                try
                {
                    await using var ssl = new SslStream(client.GetStream());
                    await ssl.AuthenticateAsServerAsync(certificate);
                    var buffer = new byte[64];
                    int n = await ssl.ReadAsync(buffer);
                    if (n == 0)
                    {
                        // Unter Linux und macOS (OpenSSL, TLS 1.3) ist der Handschlag auf der Seite des Druckers schon fertig,
                        // wenn Plakette das Zertifikat prüft und ablehnt: dann kommt nur das Ende der Verbindung, keine Anfrage
                        lock (errors) errors.Add("Ende ohne Anfrage");
                        continue;
                    }
                    lock (requests) requests.Add(Encoding.ASCII.GetString(buffer, 0, n));
                    // Papier aus, Kopf offen
                    await ssl.WriteAsync(Encoding.ASCII.GetBytes("\u0002030,1,0,0245,000,0,0,0,000,0,0,0\u0003\r\n\u0002000,0,1,0,0,2,4,0,00000000,1,000\u0003\r\n\u00021234,0\u0003\r\n"));
                    await ssl.FlushAsync();
                }
                catch (Exception ex) when (ex is IOException or System.Security.Authentication.AuthenticationException)
                {
                    // Falsches Zertifikat beim Drucker: keine Anfrage, schon gar nicht im Klartext
                    lock (errors) errors.Add(ex.GetType().Name);
                }
            }
        });
        var address = "127.0.0.1:" + ((IPEndPoint)listener.LocalEndpoint).Port.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var printer = new PrinterDefinition("t", "Verschlüsselt", PrinterKind.Network, address) { CertificateSha256 = TlsTransport.Fingerprint(certificate) };

        var (host, session) = await FormStatusAsync(printer);
        NoMessages(host);
        Assert.Equal(["~HS\r\n"], requests);
        Assert.Equal("false", session.Values.Get("Bereit"));
        Assert.Equal("true", session.Values.Get("Papier"));
        Assert.Equal("true", session.Values.Get("Kopf"));
        Assert.Contains(FormStrings.Form_Status_PaperOut, session.Values.Get("Status"), StringComparison.Ordinal);

        // Anderes gepinntes Zertifikat: die Aktion scheitert, nichts im Klartext
        var (wrong, _) = await FormStatusAsync(printer with { CertificateSha256 = new string('A', 64) });
        Assert.Single(wrong.Messages);
        await server.WaitAsync(TimeSpan.FromSeconds(30));
        Assert.Equal(["~HS\r\n"], requests);
        Assert.Single(errors);
    }

    private static X509Certificate2 SelfSigned()
    {
        using var key = RSA.Create(2048);
        var request = new CertificateRequest("CN=plakette-test", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var created = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
        return X509CertificateLoader.LoadPkcs12(created.Export(X509ContentType.Pfx), null);
    }

    // ================= Abgebrochener Datenstrom: ~JA nur bei ZPL-Daten =================

    [Theory]
    [InlineData(PrinterLanguage.Epl2, false)]
    [InlineData(PrinterLanguage.Cpcl, false)]
    [InlineData(PrinterLanguage.Zpl, true)]
    public async Task Abgebrochener_Datenstrom_verwirft_nur_ZPL_Daten_mit_JA(PrinterLanguage language, bool discards)
    {
        // SEC-038: Bricht die Verbindung mitten im Auftrag ab, bekommt nur ein Drucker mit ZPL-Daten ~JA über eine zweite
        // Verbindung; ein Gerät einer anderen Sprache bekommt nie ZPL (Spezifikation 0.3 §4.2, §10.4)
        using var settings = PrintGate.UseSettings(() => new PlaketteSettings { CheckPrinterStatus = false }, local: true);
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            var address = "127.0.0.1:" + ((IPEndPoint)listener.LocalEndpoint).Port.ToString(System.Globalization.CultureInfo.InvariantCulture);
            var printer = new PrinterDefinition("netz", "Netz", PrinterKind.Network, address) { Language = language };
            var cut = Task.Run(async () =>
            {
                // Erste Verbindung: ein Stück lesen, dann hart zurücksetzen (mitten im Datenstrom)
                using var client = await listener.AcceptTcpClientAsync();
                var chunk = new byte[4096];
                await client.GetStream().ReadAtLeastAsync(chunk, 1);
                client.Client.LingerState = new LingerOption(true, 0);
                client.Close();
            });
            var route = new PrintRoute { Platform = () => new UnsupportedPlatform(), JobName = "abbruch", Directory = () => [printer], Language = language };

            var result = await PrintGate.SendAsync(printer, new byte[64 * 1024 * 1024], 1, route, CancellationToken.None);

            await cut.WaitAsync(TimeSpan.FromSeconds(30));
            Assert.False(result.Success);
            Assert.Equal(discards, listener.Pending());
            // Die Meldung behauptet ein Verwerfen (~JA) nur, wenn es geschah; sonst sagt sie, den Auftrag am Drucker zu löschen
            var template = discards ? PrintStrings.Print_Transport_Partial : DeviceStrings.Device_Transport_PartialNotDiscarded;
            var expected = string.Format(System.Globalization.CultureInfo.CurrentCulture, template, address, "\u0000", 64 * 1024 * 1024).Split('\u0000');
            Assert.Equal(2, expected.Length);
            Assert.Contains(expected[0], result.Message, StringComparison.Ordinal);
            Assert.Contains(expected[1], result.Message, StringComparison.Ordinal);
            Assert.Equal(discards, result.Message.Contains("~JA", StringComparison.Ordinal));
            if (discards)
            {
                using var second = await listener.AcceptTcpClientAsync();
                using var buffer = new MemoryStream();
                await second.GetStream().CopyToAsync(buffer);
                Assert.Equal("~JA", Encoding.ASCII.GetString(buffer.ToArray()));
            }
        }
        finally
        {
            listener.Stop();
        }
    }

    // ================= pruefen in einer anderen Sprache =================

    [Theory]
    [InlineData(PrinterLanguage.Zpl)]
    [InlineData(PrinterLanguage.Epl2)]
    [InlineData(PrinterLanguage.Cpcl)]
    public void Pruefen_zaehlt_die_Ueberschrift_der_Fehlerliste_nicht_als_Fehler(PrinterLanguage language)
    {
        var doc = new LabelDocument { Setup = { WidthMm = 50, HeightMm = 30, Printer = new PrinterBinding { Language = language } } };
        doc.Items.Add(new BarcodeItem { Id = "b", Name = "EAN", Symbology = Symbology.Ean13, Content = "abc" });
        var path = Save(doc, "ean-" + language + LabelFile.Extension);
        var (code, output, _) = Cli("check", path, "--json");
        Assert.Equal(CommandLine.ExitFound, code);
        var file = System.Text.Json.Nodes.JsonNode.Parse(output)!["result"]!["files"]![0]!;
        Assert.Equal(1, (int)file["errors"]!);
        var problems = file["problems"]!.AsArray().Select(p => (string)p!["text"]!).ToList();
        Assert.Contains(problems, p => p.Contains("EAN", StringComparison.Ordinal));
        Assert.DoesNotContain(problems, p => p.TrimEnd().EndsWith(':'));
    }

    // ================= Hilfen =================

    private JobRunner Runner(LabelDocument template, IReadOnlyList<PrinterDefinition> printers, string printerId)
    {
        var templates = _temp.File("vorlagen-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(templates);
        LabelFile.Save(template, Path.Combine(templates, "muster.plakette"));
        return new JobRunner(new JobRunnerOptions
        {
            TemplateFolder = templates,
            Settings = new PlaketteSettings { Printers = [.. printers], DefaultPrinterId = printerId },
            Source = ProductionSource.Hotfolder,
            Clock = new FixedClock(Now),
            Platform = () => new UnsupportedPlatform(),
        });
    }

    private (int Code, string Out, string Err) Cli(params string[] args)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        using var stdout = new MemoryStream();
        var context = new CliContext(output, error)
        {
            SettingsPath = _temp.File("einstellungen.json"),
            Clock = new FixedClock(Now),
            OpenStandardOutput = () => stdout,
            Input = new StringReader(""),
            Layers = SettingsLayers.Empty,
            DesktopFolder = _temp.Path,
            Platform = () => new UnsupportedPlatform(),
        };
        int code = CommandLine.Run(args, context);
        return (code, output.ToString(), error.ToString());
    }

    /// <summary>
    /// Ein Empfänger auf 127.0.0.1, der nie antwortet: hält je Verbindung alle empfangenen Bytes fest (eine Statusabfrage
    /// wartet vergeblich und schließt dann).
    /// </summary>
    private sealed class Receiver : IDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly CancellationTokenSource _stop = new();
        private readonly List<Task<byte[]>> _connections = [];
        private readonly Lock _lock = new();
        private readonly Task _accept;

        public Receiver()
        {
            _listener.Start();
            _accept = Task.Run(AcceptAsync);
        }

        public string Address => "127.0.0.1:" + ((IPEndPoint)_listener.LocalEndpoint).Port.ToString(System.Globalization.CultureInfo.InvariantCulture);

        /// <summary>Wartet, bis mindestens <paramref name="expected"/> Verbindungen zu Ende sind (höchstens 10 s), und liefert alle.</summary>
        public async Task<IReadOnlyList<byte[]>> ConnectionsAsync(int expected)
        {
            var until = DateTime.UtcNow.AddSeconds(10);
            while (DateTime.UtcNow < until)
            {
                Task<byte[]>[] all;
                lock (_lock) all = [.. _connections];
                if (all.Length >= expected && all.All(t => t.IsCompleted))
                {
                    // Kurz warten, ob noch eine weitere kommt (sonst fiele eine überzählige Verbindung nicht auf)
                    await Task.Delay(200);
                    int count;
                    lock (_lock) count = _connections.Count;
                    if (count == all.Length) return [.. await Task.WhenAll(all)];
                    continue;
                }
                await Task.Delay(20);
            }
            lock (_lock) return [.. _connections.Where(t => t.IsCompletedSuccessfully).Select(t => t.Result)];
        }

        private async Task AcceptAsync()
        {
            while (!_stop.IsCancellationRequested)
            {
                TcpClient client;
                try
                {
                    client = await _listener.AcceptTcpClientAsync(_stop.Token);
                }
                catch (Exception ex) when (ex is OperationCanceledException or SocketException or ObjectDisposedException)
                {
                    return;
                }
                lock (_lock) _connections.Add(ReadAsync(client));
            }
        }

        private async Task<byte[]> ReadAsync(TcpClient client)
        {
            using (client)
            {
                using var buffer = new MemoryStream();
                var chunk = new byte[4096];
                try
                {
                    var stream = client.GetStream();
                    int read;
                    while ((read = await stream.ReadAsync(chunk, _stop.Token)) > 0) buffer.Write(chunk, 0, read);
                }
                catch (Exception ex) when (ex is IOException or OperationCanceledException or SocketException or ObjectDisposedException)
                {
                    // Verbindung zu bzw. Test zu Ende: was bis hier kam, zählt
                }
                return buffer.ToArray();
            }
        }

        public void Dispose()
        {
            _stop.Cancel();
            _listener.Stop();
            try { _accept.Wait(TimeSpan.FromSeconds(2)); }
            catch (AggregateException) { }
            _stop.Dispose();
        }
    }
}
