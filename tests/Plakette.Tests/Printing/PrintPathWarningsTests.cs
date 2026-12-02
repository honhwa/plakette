// SPDX-License-Identifier: MIT
using System.Text;
using System.Text.Json.Nodes;
using Plakette.Cli;
using Plakette.Core.Data;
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
using Plakette.Tests.Forms;
using Plakette.Tests.TestSupport;
using static Plakette.Tests.Forms.FormTest;

namespace Plakette.Tests.Printing;

/// <summary>
/// Spezifikation 0.3 §4.4 und §4.2 auf den Druckwegen ohne Druckdienst: Profilwarnungen von <c>drucken --csv</c> und von
/// Formularen kommen auf stderr bzw. in den Ablauf des Formulars und ins Druckprotokoll, <c>drucken --json</c> hat das Feld
/// <c>warnings</c>; Formulare mischen nie ZPL in einen Auftrag einer anderen Sprache (Metadaten, übersprungene Etiketten,
/// Kopf- und Fußetiketten) und nennen die Job-Datei nach der Sprache.
/// </summary>
[Collection(Plakette.Tests.Production.ProductionCollection.Name)]
public sealed class PrintPathWarningsTests : IDisposable
{
    private const string ProfileId = "zpl-emu-c1-pfade";
    private readonly TempFolder _temp = new();
    private readonly ProductionMonitor? _previous = ProductionMonitor.Current;
    private readonly IDisposable _profile;

    public PrintPathWarningsTests()
    {
        // Ein Profil wie eine ZPL-Emulation ohne Geschwindigkeitsbefehl und ohne vollständige Befehlsliste
        _profile = PrinterProfiles.UseForTests(new PrinterProfile(ProfileId, PrinterLanguage.Zpl, [203], 104, 991, 9_999, [], new ProfileNotes(null, ["setup.speedIps"])));
    }

    public void Dispose()
    {
        _profile.Dispose();
        ProductionMonitor.Use(_previous);
        _temp.Dispose();
    }

    private ProductionMonitor Monitor()
    {
        var monitor = new ProductionMonitor(new ProductionSettings { LogFolder = _temp.File("protokoll") }, new FixedClock(new DateTimeOffset(2026, 11, 28, 12, 0, 0, TimeSpan.Zero)), "anna", "PC1");
        ProductionMonitor.Use(monitor);
        return monitor;
    }

    /// <summary>Etikett mit gesetzter Geschwindigkeit und einer Eingabe „Spalte“ (für den CSV-Stapel).</summary>
    private string Label()
    {
        var doc = new LabelDocument { Setup = { SpeedIps = 4 } };
        doc.Variables.Add(new PromptVariable { Name = "Spalte", DefaultValue = "x" });
        doc.Items.Add(new TextItem { Id = "t", X = 1, Y = 1, Content = "{Spalte}", FontHeightMm = 3 });
        var path = _temp.File("etikett.plakette");
        LabelFile.Save(doc, path);
        return path;
    }

    private string Settings()
    {
        var path = _temp.File("einstellungen.json");
        SettingsStore.Save(new PlaketteSettings
        {
            Printers = [new PrinterDefinition("emu", "Emulation", PrinterKind.File, _temp.File("aus.zpl")) { ProfileId = ProfileId }],
            DefaultPrinterId = "emu",
        }, path);
        return path;
    }

    private (int Code, string Out, string Err) Cli(params string[] args)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        var context = new CliContext(output, error)
        {
            SettingsPath = Settings(),
            Clock = new FixedClock(new DateTimeOffset(2026, 11, 28, 12, 0, 0, TimeSpan.Zero)),
            Input = new StringReader(""),
            Layers = SettingsLayers.Empty,
            DesktopFolder = _temp.Path,
            Platform = () => new UnsupportedPlatform(),
        };
        int code = CommandLine.Run(args, context);
        return (code, output.ToString(), error.ToString());
    }

    // ================= Befehlszeile =================

    [Fact]
    public void Csv_Stapel_meldet_die_Profilwarnungen_auf_stderr_und_im_Protokoll()
    {
        var monitor = Monitor();
        File.WriteAllText(_temp.File("daten.csv"), "Spalte\na\nb\n");

        var (code, _, error) = Cli("drucken", Label(), "--drucker", "Emulation", "--csv", _temp.File("daten.csv"), "--ohne-status");

        Assert.True(code == CommandLine.ExitOk, error);
        // Jede Warnung einmal auf stderr (nicht je Zeile)
        Assert.Single(error.Split('\n'), l => l.Contains(ProfileWarnings.OmittedCode, StringComparison.Ordinal));
        Assert.Contains("setup.speedIps", error, StringComparison.Ordinal);
        Assert.Contains(ProfileWarnings.UncheckedCode, error, StringComparison.Ordinal);
        // Je Zeile ein Eintrag im Druckprotokoll mit den Warnungen
        var entries = monitor.Log.Read();
        Assert.Equal(2, entries.Count);
        Assert.All(entries, e => Assert.Contains(e.Warnings!, w => w.StartsWith(ProfileWarnings.OmittedCode + ": ", StringComparison.Ordinal)));
        Assert.True(monitor.Log.Verify().Valid);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Drucken_mit_json_hat_das_Feld_warnings(bool csv)
    {
        ProductionMonitor.Use(null);
        File.WriteAllText(_temp.File("daten.csv"), "Spalte\na\n");
        string[] args = csv
            ? ["drucken", Label(), "--drucker", "Emulation", "--csv", _temp.File("daten.csv"), "--ohne-status", "--json"]
            : ["drucken", Label(), "--drucker", "Emulation", "--ohne-status", "--json"];

        var (code, output, error) = Cli(args);

        Assert.True(code == CommandLine.ExitOk, output + error);
        Assert.Equal("", error);
        var warnings = JsonNode.Parse(output)!["result"]!["warnings"]!.AsArray();
        var omitted = Assert.Single(warnings, w => (string?)w!["code"] == ProfileWarnings.OmittedCode)!;
        Assert.Equal("setup.speedIps", (string?)omitted["path"]);
        Assert.Equal(string.Format(System.Globalization.CultureInfo.CurrentCulture, DeviceStrings.Device_Profile_Omitted, "setup.speedIps"), (string?)omitted["message"]);
        Assert.Contains(warnings, w => (string?)w!["code"] == ProfileWarnings.UncheckedCode);
    }

    // ================= Formulare =================

    [Fact]
    public async Task Formular_meldet_die_Profilwarnungen_im_Ablauf_und_im_Protokoll()
    {
        var monitor = Monitor();
        var document = Document();
        document.PrimaryLabel.Setup.SpeedIps = 4;
        var (session, host, printing) = Session(document);
        printing.List[0] = TestPrinting.Zebra with { ProfileId = ProfileId };

        await session.Run(Open(A(FormActionTypes.PrintLabel)));

        NoMessages(host);
        Assert.Single(printing.Sent);
        Assert.Contains(session.Trace, t => t.Kind == FormTraceKind.Warning && t.Text.Contains(ProfileWarnings.OmittedCode, StringComparison.Ordinal));
        var entry = Assert.Single(monitor.Log.Read());
        Assert.Contains(entry.Warnings!, w => w.Contains("setup.speedIps", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Formular_in_EPL2_ohne_ZPL_Metadaten_und_ohne_uebersprungene_Etiketten()
    {
        var document = Document();
        document.PrimaryLabel.Setup.Printer = new PrinterBinding { Language = PrinterLanguage.Epl2 };

        // Übersprungene Etiketten gibt es nur in ZPL: „noch nicht gedruckt“, nichts gesendet
        var (skipSession, skipHost, skipPrinting) = Session(document);
        await skipSession.Run(Open(A(FormActionTypes.PrintLabel, ("skip", "2"))));
        Assert.Empty(skipPrinting.Sent);
        Assert.Contains(skipHost.Messages, m => m.Text.Contains("job.skippedLabels", StringComparison.Ordinal));

        // Metadaten sind ein ZPL-Kommentar: weggelassen, mit Hinweis im Ablauf
        var (session, host, printing) = Session(document);
        await session.Run(Open(A(FormActionTypes.PrintLabel, ("metadata", "Charge 7"))));
        NoMessages(host);
        var sent = Encoding.Latin1.GetString(Assert.Single(printing.Sent).Data);
        Assert.DoesNotContain("^XA", sent, StringComparison.Ordinal);
        Assert.DoesNotContain("Charge 7", sent, StringComparison.Ordinal);
        Assert.StartsWith("\nN\n", sent, StringComparison.Ordinal);
        Assert.Contains(session.Trace, t => t.Kind == FormTraceKind.Warning
            && t.Text == string.Format(System.Globalization.CultureInfo.CurrentCulture, DeviceStrings.Device_Form_MetadataLeftOut, PrinterLanguages.DisplayName(PrinterLanguage.Epl2)));

        // In ZPL bleibt alles wie in 0.2
        var (zplSession, _, zplPrinting) = Session();
        await zplSession.Run(Open(A(FormActionTypes.PrintLabel, ("skip", "2"), ("metadata", "Charge 7"))));
        Assert.Contains("^XA^PQ2,0,1,Y^XZ", zplPrinting.Text(), StringComparison.Ordinal);
        Assert.Contains("^FXCharge 7", zplPrinting.Text(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Formular_mischt_keine_Sprachen_in_einem_Auftrag()
    {
        var document = Document();
        var head = SolutionOps.AddLabel(document);
        head.Id = "kopf";
        head.Setup.Printer = new PrinterBinding { Language = PrinterLanguage.Epl2 };
        head.MainPage.Items.Add(new TextItem { Id = "k", Content = "KOPF", X = 1, Y = 1 });
        var (session, host, printing) = Session(document);

        await session.Run(Open(A(FormActionTypes.PrintLabel, ("headerLabel", "kopf"))));

        Assert.Empty(printing.Sent);
        Assert.Contains(host.Messages, m => m.Text.Contains(PrinterLanguages.DisplayName(PrinterLanguage.Epl2), StringComparison.Ordinal)
            && m.Text.Contains(PrinterLanguages.DisplayName(PrinterLanguage.Zpl), StringComparison.Ordinal));
    }

    [Fact]
    public async Task Job_Datei_hat_die_Endung_der_Sprache()
    {
        var document = Document();
        document.PrimaryLabel.Setup.Printer = new PrinterBinding { Language = PrinterLanguage.Epl2 };
        var (session, _, _) = Session(document);
        var form = new FormDefinition { Id = "f" };
        form.Set("distributedPrinting", "jobFile");
        form.Set("jobFolder", _temp.File("auftraege"));
        await OpenForm(session, form);

        await session.Run(Open(A(FormActionTypes.PrintLabel)));

        var file = Assert.Single(Directory.GetFiles(_temp.File("auftraege")));
        Assert.Equal(".epl", Path.GetExtension(file));
        Assert.StartsWith("\nN\n", Encoding.Latin1.GetString(File.ReadAllBytes(file)), StringComparison.Ordinal);
    }
}
