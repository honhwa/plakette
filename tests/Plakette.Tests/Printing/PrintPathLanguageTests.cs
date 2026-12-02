// SPDX-License-Identifier: MIT
using System.Text;
using Plakette.Cli;
using Plakette.Core.Data;
using Plakette.Core.Format;
using Plakette.Core.Forms;
using Plakette.Core.Model;
using Plakette.Core.Platform;
using Plakette.Core.Printing;
using Plakette.Core.Printing.Languages;
using Plakette.Core.Production;
using Plakette.Core.Rendering;
using Plakette.Core.Settings;
using Plakette.Core.Settings.Policies;
using Plakette.Tests.Forms;
using Plakette.Tests.Printing.Languages;
using Plakette.Tests.TestSupport;
using static Plakette.Tests.Forms.FormTest;

namespace Plakette.Tests.Printing;

/// <summary>
/// Spezifikation 0.3 §4.2 „Ein Weg für alle Druckwege“, §7 C1 Abnahme 2: Ein Etikett, das eine noch nicht gedruckte Sprache
/// bindet (<c>"language":"brotherQl"</c>, seit C4 über den Test-Haken <see cref="PrinterLanguageCatalog.TreatAsNotPrintedForTests"/>), meldet <c>setup.printer.language</c> auf jedem Weg – Vorschauprüfung, Druckdienst
/// (Seite Drucken), <c>drucken</c>/<c>umwandeln</c>, Formular, Hotfolder bzw. Druck-API, CSV-Stapel und Druck in Datei. Ein
/// EPL2-gebundenes Etikett geht über dieselben Wege als EPL2 (Bytes = Golden File), nicht als ZPL.
/// </summary>
[Collection(Plakette.Tests.Production.ProductionCollection.Name)]
public sealed class PrintPathLanguageTests : IDisposable
{
    private const string NotPrinted = "setup.printer.language";
    private static readonly DateTimeOffset Now = new(2026, 11, 28, 11, 0, 0, TimeSpan.FromHours(1));
    private readonly TempFolder _temp = new();
    private readonly ProductionMonitor? _previous = ProductionMonitor.Current;

    public void Dispose()
    {
        ProductionMonitor.Use(_previous);
        _temp.Dispose();
    }

    /// <summary>
    /// Brother QL gilt im laufenden Test als bekannt, aber noch nicht gedruckt (seit C2/C4 druckt Plakette jede bekannte Sprache).
    /// </summary>
    private static IDisposable NotPrintedLanguage() => PrinterLanguageCatalog.TreatAsNotPrintedForTests(PrinterLanguage.BrotherQl);

    /// <summary>Ein kleines Etikett mit Linie und Text, gebunden an <paramref name="language"/>.</summary>
    private static LabelDocument Label(PrinterLanguage language)
    {
        var doc = new LabelDocument { Setup = { Dpi = 203, WidthMm = 30, HeightMm = 15 } };
        doc.Setup.Printer = new PrinterBinding { Language = language };
        doc.Items.Add(new LineItem { Id = "l1", X = 2, Y = 2, LengthMm = 20, ThicknessMm = 0.5 });
        doc.Items.Add(new TextItem { Id = "t1", X = 2, Y = 5, Content = "AB", FontHeightMm = 3 });
        return doc;
    }

    /// <summary>Die erwarteten Bytes: der Erzeuger der Sprache direkt (wie die Golden Files der Sprachen).</summary>
    private static byte[] Expected(LabelDocument doc, PrinterLanguage language, int quantity = 1, int copies = 1) =>
        PrinterLanguages.WriteJob(new PrintJob(doc, quantity, copies, new Dictionary<string, string>(), new Dictionary<string, long>()), new Clock(), language);

    private string Save(LabelDocument doc, string name)
    {
        var path = _temp.File(name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        LabelFile.Save(doc, path);
        return path;
    }

    // ================= Vorschauprüfung, Druckdienst, Druck in Datei =================

    [Fact]
    public void Vorschaupruefung_meldet_die_noch_nicht_gedruckte_Sprache()
    {
        using var notPrinted = NotPrintedLanguage();
        var doc = LabelFile.Deserialize(LabelFile.Serialize(Label(PrinterLanguage.BrotherQl)));
        Assert.Equal(PrinterLanguage.BrotherQl, doc.Setup.Printer!.Language);
        Assert.Contains(NotPrinted, PrintSupport.Unsupported(doc));
        Assert.Contains(NotPrinted, PrintSupport.Unsupported(doc, PrinterLanguage.Raster));
        Assert.DoesNotContain(NotPrinted, PrintSupport.Unsupported(Label(PrinterLanguage.Epl2), PrinterLanguage.Epl2));
    }

    [Fact]
    public async Task Druckdienst_der_Seite_Drucken_lehnt_ab_und_druckt_EPL2_als_EPL2()
    {
        using var notPrinted = NotPrintedLanguage();
        var file = _temp.File("ausgabe.epl");
        var printer = new PrinterDefinition("f", "Datei", PrinterKind.File, file);
        var service = new PrintService(new Clock(), () => new UnsupportedPlatform()) { CheckStatus = false, Settings = new PlaketteSettings() };

        var refused = await service.PrintAsync(Job(Label(PrinterLanguage.BrotherQl)), printer, CancellationToken.None);
        Assert.False(refused.Success);
        Assert.Contains(NotPrinted, refused.Message);
        Assert.False(File.Exists(file));

        var epl = Label(PrinterLanguage.Epl2);
        var printed = await service.PrintAsync(Job(epl), printer, CancellationToken.None);
        Assert.True(printed.Success, printed.Message);
        Assert.Equal(Expected(epl, PrinterLanguage.Epl2), File.ReadAllBytes(file));

        // Ein Drucker mit einer noch nicht gedruckten Sprache druckt auch ein ZPL-Etikett nicht
        var qlPrinter = printer with { Language = PrinterLanguage.BrotherQl };
        var none = await service.PrintAsync(Job(Label(PrinterLanguage.Zpl)), qlPrinter, CancellationToken.None);
        Assert.False(none.Success);
        Assert.Contains(NotPrinted, none.Message);
    }

    [Fact]
    public void Druck_in_Datei_schreibt_die_aufgeloeste_Sprache()
    {
        using var notPrinted = NotPrintedLanguage();
        var epl = Label(PrinterLanguage.Epl2);
        var job = Job(epl);
        Assert.Equal(Expected(epl, PrinterLanguage.Epl2), PrinterLanguages.ConvertJobBytes(job, LabelDataEngine.ForJob(job, new Clock()), long.MaxValue, CancellationToken.None));

        var ql = Job(Label(PrinterLanguage.BrotherQl));
        var ex = Assert.Throws<Plakette.Core.Zpl.ZplException>(() =>
            PrinterLanguages.ConvertJobBytes(ql, LabelDataEngine.ForJob(ql, new Clock()), long.MaxValue, CancellationToken.None));
        Assert.Contains(NotPrinted, ex.Message);
    }

    // ================= Befehlszeile: drucken, umwandeln, CSV-Stapel =================

    [Fact]
    public void Befehlszeile_drucken_und_umwandeln_lehnen_ab()
    {
        using var notPrinted = NotPrintedLanguage();
        var label = Save(Label(PrinterLanguage.BrotherQl), "ql.plakette");

        var (convert, _, convertError) = Cli("umwandeln", label, _temp.File("a.out"));
        Assert.Equal(CommandLine.ExitError, convert);
        Assert.Contains(NotPrinted, convertError);
        Assert.False(File.Exists(_temp.File("a.out")));

        var (print, _, printError) = Cli("drucken", label, "--datei", _temp.File("b.out"));
        Assert.Equal(CommandLine.ExitError, print);
        Assert.Contains(NotPrinted, printError);
        Assert.False(File.Exists(_temp.File("b.out")));
    }

    [Fact]
    public void Befehlszeile_umwandeln_und_drucken_EPL2_als_EPL2()
    {
        var epl = Label(PrinterLanguage.Epl2);
        var label = Save(epl, "epl.plakette");

        Assert.Equal(CommandLine.ExitOk, Cli("umwandeln", label, _temp.File("a.epl")).Code);
        Assert.Equal(Expected(epl, PrinterLanguage.Epl2), File.ReadAllBytes(_temp.File("a.epl")));
        Assert.Equal(CommandLine.ExitOk, Cli("drucken", label, "--datei", _temp.File("b.epl")).Code);
        Assert.Equal(Expected(epl, PrinterLanguage.Epl2), File.ReadAllBytes(_temp.File("b.epl")));
    }

    [Fact]
    public void Csv_Stapel_lehnt_ab_und_schreibt_EPL2_als_EPL2()
    {
        using var notPrinted = NotPrintedLanguage();
        File.WriteAllText(_temp.File("daten.csv"), "Spalte\na\nb\n");
        var ql = Save(Label(PrinterLanguage.BrotherQl), "ql.plakette");
        var (code, _, error) = Cli("umwandeln", ql, _temp.File("c.out"), "--csv", _temp.File("daten.csv"));
        Assert.Equal(CommandLine.ExitError, code);
        Assert.Contains(NotPrinted, error);

        var epl = Label(PrinterLanguage.Epl2);
        var eplPath = Save(epl, "epl.plakette");
        Assert.Equal(CommandLine.ExitOk, Cli("umwandeln", eplPath, _temp.File("c.epl"), "--csv", _temp.File("daten.csv")).Code);
        var one = Expected(epl, PrinterLanguage.Epl2);
        Assert.Equal([.. one, .. one], File.ReadAllBytes(_temp.File("c.epl")));

        Assert.Equal(CommandLine.ExitOk, Cli("drucken", eplPath, "--datei", _temp.File("d.epl"), "--csv", _temp.File("daten.csv")).Code);
        Assert.Equal([.. one, .. one], File.ReadAllBytes(_temp.File("d.epl")));
    }

    // ================= Formular =================

    [Fact]
    public async Task Formular_lehnt_ab_und_druckt_EPL2_als_EPL2()
    {
        using var notPrinted = NotPrintedLanguage();
        var ql = Document();
        ql.PrimaryLabel.Setup.Printer = new PrinterBinding { Language = PrinterLanguage.BrotherQl };
        var (session, host, printing) = Session(ql);
        await session.Run(Open(A(FormActionTypes.PrintLabel)));
        Assert.Empty(printing.Sent);
        Assert.Contains(host.Messages, m => m.Text.Contains(NotPrinted, StringComparison.Ordinal));

        var epl = Document();
        epl.PrimaryLabel.Setup.Printer = new PrinterBinding { Language = PrinterLanguage.Epl2 };
        var (eplSession, eplHost, eplPrinting) = Session(epl);
        await eplSession.Run(Open(A(FormActionTypes.PrintLabel)));
        NoMessages(eplHost);
        var sent = Encoding.Latin1.GetString(Assert.Single(eplPrinting.Sent).Data);
        Assert.StartsWith("\nN\n", sent, StringComparison.Ordinal);
        Assert.DoesNotContain("^XA", sent, StringComparison.Ordinal);
        Assert.Contains("P1\n", sent, StringComparison.Ordinal);
    }

    // ================= Hotfolder bzw. Druck-API (JobRunner, Sitzungsdruck), /zpl =================

    [Fact]
    public async Task Hotfolder_und_Druck_API_lehnen_ab_und_drucken_EPL2_als_EPL2()
    {
        using var notPrinted = NotPrintedLanguage();
        var templates = _temp.File("vorlagen");
        Directory.CreateDirectory(templates);
        LabelFile.Save(Label(PrinterLanguage.BrotherQl), Path.Combine(templates, "ql.plakette"));
        var epl = Label(PrinterLanguage.Epl2);
        LabelFile.Save(epl, Path.Combine(templates, "epl.plakette"));
        var output = _temp.File("ausgabe.epl");
        var runner = new JobRunner(new JobRunnerOptions
        {
            TemplateFolder = templates,
            Settings = new PlaketteSettings { Printers = [new PrinterDefinition("p1", "Lager", PrinterKind.File, output)], DefaultPrinterId = "p1" },
            Source = ProductionSource.Hotfolder,
            Clock = new Clock(),
            Platform = () => new UnsupportedPlatform(),
        });

        var refused = await runner.RunAsync([new ProductionJob { Template = "ql" }], CancellationToken.None);
        Assert.False(refused[0].Success);
        Assert.Contains(NotPrinted, refused[0].Message);
        Assert.False(File.Exists(output));

        var printed = await runner.RunAsync([new ProductionJob { Template = "epl" }], CancellationToken.None);
        Assert.True(printed[0].Success, printed[0].Message);
        Assert.Equal(Expected(LabelFile.Load(Path.Combine(templates, "epl.plakette")), PrinterLanguage.Epl2), File.ReadAllBytes(output));

        // Ausdrücklicher ZPL-Weg (/zpl): nur ohne Bindung an eine andere Sprache
        var ex = Assert.Throws<CommandFileException>(() => runner.RenderZpl(new ProductionJob { Template = "epl" }, CancellationToken.None));
        Assert.Contains(NotPrinted, ex.Message);
    }

    // ================= Golden File: EPL2 auf jedem Weg =================

    /// <summary>
    /// §7 C1 Abnahme 2 „Bytes = Golden File“: das Muster-Etikett der Sprachtests, an EPL2 gebunden, mit 2 Kopien – auf jedem
    /// Weg genau die Bytes des Golden Files <c>b17_epl2</c> aus 0.2 (nicht nur dieselben Bytes wie der Erzeuger im Test).
    /// </summary>
    [Fact]
    public async Task EPL2_auf_jedem_Weg_gleich_dem_Golden_File()
    {
        const string golden = "b17_epl2";
        // Bitgenau gegen das Golden File unter Windows; auf jedem System genau die Ausgabe des Erzeugers für das Muster-Etikett
        // (das Rasterbild enthält Text, siehe TestSupport.TextRaster und docs/development.md „Golden files“)
        static void MatchesGolden(byte[] bytes) =>
            LanguageGolden.AssertMatchesTextRaster(golden, bytes, () => PrinterLanguageTests.GoldenBytes(PrinterLanguage.Epl2));
        var epl = PrinterLanguageTests.Sample(PrinterLanguage.Epl2);
        epl.PrimaryLabel.Id = "etikett";
        var label = Save(epl, "muster.plakette");

        // Seite Drucken (Druckdienst) auf einen Datei-Drucker
        var file = _temp.File("dienst.epl");
        var service = new PrintService(new Clock(), () => new UnsupportedPlatform()) { CheckStatus = false, Settings = new PlaketteSettings() };
        var printed = await service.PrintAsync(new PrintJob(LabelFile.Load(label), 1, 2, new Dictionary<string, string>(), new Dictionary<string, long>()), new PrinterDefinition("f", "Datei", PrinterKind.File, file), CancellationToken.None);
        Assert.True(printed.Success, printed.Message);
        MatchesGolden(File.ReadAllBytes(file));

        // Druck in Datei (ConvertJobBytes), umwandeln, drucken --datei, CSV-Stapel mit einer Zeile
        var job = new PrintJob(LabelFile.Load(label), 1, 2, new Dictionary<string, string>(), new Dictionary<string, long>());
        MatchesGolden(PrinterLanguages.ConvertJobBytes(job, LabelDataEngine.ForJob(job, new Clock()), long.MaxValue, CancellationToken.None));
        Assert.Equal(CommandLine.ExitOk, Cli("umwandeln", label, _temp.File("a.epl"), "--kopien", "2").Code);
        MatchesGolden(File.ReadAllBytes(_temp.File("a.epl")));
        Assert.Equal(CommandLine.ExitOk, Cli("drucken", label, "--datei", _temp.File("b.epl"), "--kopien", "2").Code);
        MatchesGolden(File.ReadAllBytes(_temp.File("b.epl")));
        File.WriteAllText(_temp.File("eine.csv"), "Spalte\na\n");
        Assert.Equal(CommandLine.ExitOk, Cli("umwandeln", label, _temp.File("c.epl"), "--csv", _temp.File("eine.csv"), "--kopien", "2").Code);
        MatchesGolden(File.ReadAllBytes(_temp.File("c.epl")));
        Assert.Equal(CommandLine.ExitOk, Cli("drucken", label, "--datei", _temp.File("d.epl"), "--csv", _temp.File("eine.csv"), "--kopien", "2").Code);
        MatchesGolden(File.ReadAllBytes(_temp.File("d.epl")));

        // Formular
        var (session, host, printing) = Session(LabelFile.Load(label));
        await session.Run(Open(A(FormActionTypes.PrintLabel, ("copies", "2"))));
        NoMessages(host);
        MatchesGolden(Assert.Single(printing.Sent).Data);

        // Hotfolder bzw. Druck-API
        var templates = _temp.File("muster-vorlagen");
        Directory.CreateDirectory(templates);
        File.Copy(label, Path.Combine(templates, "muster.plakette"));
        var output = _temp.File("hotfolder.epl");
        var runner = new JobRunner(new JobRunnerOptions
        {
            TemplateFolder = templates,
            Settings = new PlaketteSettings { Printers = [new PrinterDefinition("p1", "Lager", PrinterKind.File, output)], DefaultPrinterId = "p1" },
            Source = ProductionSource.Hotfolder,
            Clock = new Clock(),
            Platform = () => new UnsupportedPlatform(),
        });
        var done = await runner.RunAsync([new ProductionJob { Template = "muster", Copies = 2 }], CancellationToken.None);
        Assert.True(done[0].Success, done[0].Message);
        MatchesGolden(File.ReadAllBytes(output));
    }

    // ================= Hilfen =================

    private static PrintJob Job(LabelDocument doc) => new(doc, 1, 1, new Dictionary<string, string>(), new Dictionary<string, long>());

    private (int Code, string Out, string Err) Cli(params string[] args)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        using var stdout = new MemoryStream();
        var context = new CliContext(output, error)
        {
            SettingsPath = _temp.File("einstellungen.json"),
            Clock = new Clock(),
            OpenStandardOutput = () => stdout,
            Input = new StringReader(""),
            Layers = SettingsLayers.Empty,
            DesktopFolder = _temp.Path,
            Platform = () => new UnsupportedPlatform(),
        };
        int code = CommandLine.Run(args, context);
        return (code, output.ToString(), error.ToString());
    }

    private sealed class Clock : IClock
    {
        public DateTimeOffset Now => PrintPathLanguageTests.Now;
    }
}
