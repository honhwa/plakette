// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Plakette.Cli;
using Plakette.Core.Data;
using Plakette.Core.Format;
using Plakette.Core.Model;
using Plakette.Core.Platform;
using Plakette.Core.Printing;
using Plakette.Core.Settings;
using Plakette.Core.Zpl;
using Plakette.Tests.TestSupport;

namespace Plakette.Tests.Cli;

/// <summary>
/// <c>drucken</c>/<c>print</c> und <c>umwandeln</c>/<c>convert</c> (Spezifikation §9.1, §11). Nie an echte Drucker:
/// Einstellungen in einem eigenen Temp-Ordner, Netzwerk nur gegen einen eigenen <see cref="TcpListener"/> auf
/// 127.0.0.1, System-Warteschlangen nur über eine Test-Plattform, sonst Dateien im Temp-Ordner.
/// </summary>
public sealed class LabelCommandTests : IDisposable
{
    private static readonly IClock Clock = new FixedClock(new DateTimeOffset(2026, 11, 27, 8, 0, 0, TimeSpan.Zero));

    private readonly TempFolder _temp = new();
    private readonly FakePlatform _platform = new();
    private readonly MemoryStream _stdout = new();

    public void Dispose()
    {
        _stdout.Dispose();
        _temp.Dispose();
    }

    private string SettingsPath => _temp.File("einstellungen.json");

    private (int Code, string Out, string Err) Run(string[] args, CancellationToken ct = default, bool console = false)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        var context = new CliContext(output, error)
        {
            SettingsPath = SettingsPath,
            Clock = Clock,
            Platform = () => _platform,
            OpenStandardOutput = () => _stdout,
            StandardOutputIsConsole = console,
            CancellationToken = ct,
        };
        var code = CommandLine.Run(args, context);
        return (code, output.ToString(), error.ToString());
    }

    private (int Code, string Out, string Err) Run(params string[] args) => Run(args, default);

    /// <summary>Eingabe „Kunde“, Zähler „Nr“ (Start abfragbar), Zähler „Fest“ (fester Start 7), Datum „Heute“.</summary>
    private static LabelDocument Doc(string content = "{Kunde} {Nr}")
    {
        var doc = new LabelDocument { Setup = { WidthMm = 50, HeightMm = 25 } };
        doc.Variables.Add(new PromptVariable { Name = "Kunde", DefaultValue = "Standard" });
        doc.Variables.Add(new CounterVariable { Name = "Nr", PromptForStart = true });
        doc.Variables.Add(new CounterVariable { Name = "Fest", Start = 7 });
        doc.Variables.Add(new DateTimeVariable { Name = "Heute" });
        doc.Items.Add(new TextItem { Name = "Text", Content = content, X = 2, Y = 2 });
        return doc;
    }

    private string SaveLabel(LabelDocument? doc = null, string name = "etikett.plakette")
    {
        var path = _temp.File(name);
        LabelFile.Save(doc ?? Doc(), path);
        return path;
    }

    /// <summary>Das ZPL, das die Oberfläche für dieselbe Datei und dieselben Angaben erzeugen würde.</summary>
    private static string Expected(string labelPath, int quantity, int copies, Dictionary<string, string>? prompts = null, Dictionary<string, long>? starts = null) =>
        ZplWriter.WriteJob(new PrintJob(LabelFile.Load(labelPath), quantity, copies, prompts ?? [], starts ?? []), Clock);

    private void SaveSettings(PlaketteSettings settings) => SettingsStore.Save(settings, SettingsPath);

    // ---------- drucken in eine Datei ----------

    [Fact]
    public void Drucken_in_Datei_mit_Var()
    {
        var label = SaveLabel();
        var target = _temp.File("ausgabe.zpl");

        var (code, output, error) = Run("drucken", label, "--datei", target, "--var", "Kunde=Muster AG", "--menge", "2");

        Assert.Equal(CommandLine.ExitOk, code);
        Assert.Equal("", error);
        Assert.Contains("2 Etikett(en)", output);
        var zpl = File.ReadAllText(target);
        Assert.Equal(Expected(label, 2, 1, new() { ["Kunde"] = "Muster AG" }), zpl);
        Assert.Contains("^FDMuster AG 1^FS", zpl);
        Assert.Contains("^FDMuster AG 2^FS", zpl);
        Assert.NotEqual(0xEF, File.ReadAllBytes(target)[0]);
    }

    [Fact]
    public void Ohne_Var_gilt_der_Standardwert_und_ein_leerer_Wert_bleibt_leer()
    {
        var label = SaveLabel();
        var standard = _temp.File("standard.zpl");
        var empty = _temp.File("leer.zpl");

        Assert.Equal(CommandLine.ExitOk, Run("drucken", label, "--datei", standard).Code);
        Assert.Equal(CommandLine.ExitOk, Run("drucken", label, "--datei", empty, "--var", "Kunde=").Code);

        Assert.Contains("^FDStandard 1^FS", File.ReadAllText(standard));
        Assert.Contains("^FD 1^FS", File.ReadAllText(empty));
    }

    [Fact]
    public void Zaehler_mit_Start()
    {
        var label = SaveLabel();
        var target = _temp.File("start.zpl");

        var (code, _, error) = Run("drucken", label, "--datei", target, "--menge", "3", "--kopien", "2", "--start", "Nr=41", "--var", "Kunde=X");

        Assert.Equal(CommandLine.ExitOk, code);
        Assert.Equal("", error);
        var zpl = File.ReadAllText(target);
        Assert.Equal(Expected(label, 3, 2, new() { ["Kunde"] = "X" }, new() { ["Nr"] = 41 }), zpl);
        foreach (var n in new[] { 41, 42, 43 }) Assert.Contains($"^FDX {n}^FS", zpl);
        Assert.DoesNotContain("^FDX 44^FS", zpl);
        Assert.Equal(3, zpl.Split("^PQ2,").Length - 1);
    }

    // ---------- umwandeln ----------

    [Fact]
    public void Umwandeln_in_Datei()
    {
        var label = SaveLabel();
        var target = _temp.File("umgewandelt.zpl");

        var (code, output, error) = Run("umwandeln", label, target, "--menge", "3", "--kopien", "2");

        Assert.Equal(CommandLine.ExitOk, code);
        Assert.Equal("", error);
        Assert.Equal($"6 Etikett(en) als ZPL in „{target}“ gespeichert.", output.TrimEnd());
        Assert.Equal(Expected(label, 3, 2), File.ReadAllText(target));
    }

    [Fact]
    public void Umwandeln_nach_stdout_schreibt_nur_das_ZPL()
    {
        var label = SaveLabel();

        var (code, output, error) = Run("convert", label, "-", "--var", "Kunde=Grüße");

        Assert.Equal(CommandLine.ExitOk, code);
        Assert.Equal("", output);
        Assert.Equal("", error);
        Assert.Equal(new UTF8Encoding(false).GetBytes(Expected(label, 1, 1, new() { ["Kunde"] = "Grüße" })), _stdout.ToArray());
    }

    [Fact]
    public void Umwandeln_nach_stdout_in_der_Konsole_geht_als_Text()
    {
        var label = SaveLabel();

        var (code, output, _) = Run(["umwandeln", label, "-"], console: true);

        Assert.Equal(CommandLine.ExitOk, code);
        Assert.Equal(Expected(label, 1, 1), output);
        Assert.Equal(0, _stdout.Length);
    }

    [Fact]
    public void Umwandeln_in_fehlenden_Ordner_endet_mit_3()
    {
        var label = SaveLabel();
        var target = _temp.File("fehlt", "x.zpl");

        var (code, output, error) = Run("umwandeln", label, target);

        Assert.Equal(CommandLine.ExitError, code);
        Assert.Equal("", output);
        Assert.StartsWith("Fehler: ", error);
        Assert.False(File.Exists(target));
    }

    // ---------- Netzwerk ----------

    [Fact]
    public async Task Netzwerk_gegen_eigenen_Listener()
    {
        var label = SaveLabel();
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            var received = ReceiveAllAsync(listener);
            var address = $"127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}";

            var (code, output, error) = await Task.Run(() => Run("print", label, "--network", address, "--quantity", "2", "--var", "kunde=Netz", "--no-status-check"));
            var bytes = await received.WaitAsync(TimeSpan.FromSeconds(30));

            Assert.Equal(CommandLine.ExitOk, code);
            Assert.Equal("", error);
            Assert.Equal($"2 Etikett(en) an „{address}“ gesendet.", output.TrimEnd());
            Assert.Equal(new UTF8Encoding(false).GetBytes(Expected(label, 2, 1, new() { ["Kunde"] = "Netz" })), bytes);
        }
        finally
        {
            listener.Stop();
        }
    }

    [Fact]
    public async Task Netzwerk_auf_Deutsch_gegen_eigenen_Listener()
    {
        var label = SaveLabel();
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            var received = ReceiveAllAsync(listener);
            var address = $"127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}";

            var (code, output, error) = await Task.Run(() => Run("drucken", label, "--netzwerk", address, "--kopien", "2", "--ohne-status"));
            var bytes = await received.WaitAsync(TimeSpan.FromSeconds(30));

            Assert.Equal(CommandLine.ExitOk, code);
            Assert.Equal("", error);
            Assert.Equal($"2 Etikett(en) an „{address}“ gesendet.", output.TrimEnd());
            Assert.Equal(new UTF8Encoding(false).GetBytes(Expected(label, 1, 2)), bytes);
        }
        finally
        {
            listener.Stop();
        }
    }

    private static Task<byte[]> ReceiveAllAsync(TcpListener listener) => Task.Run(async () =>
    {
        using var client = await listener.AcceptTcpClientAsync();
        using var buffer = new MemoryStream();
        await client.GetStream().CopyToAsync(buffer);
        return buffer.ToArray();
    });

    // ---------- Drucker aus den Einstellungen ----------

    [Fact]
    public void Ohne_Ziel_druckt_der_Standarddrucker_aus_den_Einstellungen()
    {
        var label = SaveLabel();
        var first = _temp.File("erster.zpl");
        var standard = _temp.File("standard.zpl");
        SaveSettings(new PlaketteSettings
        {
            Printers = [new("p1", "Erster", PrinterKind.File, first), new("p2", "Büro", PrinterKind.File, standard)],
            DefaultPrinterId = "p2",
        });

        var (code, output, error) = Run("drucken", label);

        Assert.Equal(CommandLine.ExitOk, code);
        Assert.Equal("", error);
        Assert.Contains(standard, output);
        Assert.Equal(Expected(label, 1, 1), File.ReadAllText(standard));
        Assert.False(File.Exists(first));
    }

    [Fact]
    public void Ohne_Standard_gilt_der_erste_Drucker()
    {
        var label = SaveLabel();
        var first = _temp.File("erster.zpl");
        SaveSettings(new PlaketteSettings { Printers = [new("p1", "Erster", PrinterKind.File, first), new("p2", "Zweiter", PrinterKind.File, _temp.File("zweiter.zpl"))] });

        Assert.Equal(CommandLine.ExitOk, Run("drucken", label).Code);
        Assert.True(File.Exists(first));
    }

    [Theory]
    [InlineData("--drucker", "lager")]
    [InlineData("--drucker", "SYS-1")]
    [InlineData("--printer", "Lager")]
    [InlineData("--PRINTER", "sys-1")]
    public void Drucker_nach_Name_oder_Kennung_an_die_Test_Plattform(string option, string wanted)
    {
        var label = SaveLabel();
        SaveSettings(new PlaketteSettings
        {
            Printers = [new("datei", "Datei", PrinterKind.File, _temp.File("datei.zpl")), new("sys-1", "Lager", PrinterKind.System, "Q-Test", 300)],
            DefaultPrinterId = "datei",
        });

        var (code, output, error) = Run("drucken", label, option, wanted, "--kopien", "4");

        Assert.Equal(CommandLine.ExitOk, code);
        Assert.Equal("4 Etikett(en) an „Lager“ gesendet.", output.TrimEnd());
        Assert.Equal("Q-Test", _platform.Printers.Queue);
        Assert.Equal(new UTF8Encoding(false).GetBytes(Expected(label, 1, 4)), _platform.Printers.Data);
        // Gedruckt wird mit dem dpi des Etiketts, der Unterschied ist nur ein Hinweis
        Assert.Equal("Hinweis: Das Etikett ist für 203 dpi angelegt, der Drucker „Lager“ hat 300 dpi – gedruckt wird mit 203 dpi.", error.TrimEnd());
    }

    [Fact]
    public async Task Abbruch_mitten_im_Druck_endet_mit_3()
    {
        var label = SaveLabel();
        SaveSettings(new PlaketteSettings { Printers = [new("sys", "Lager", PrinterKind.System, "Q-Test")] });
        _platform.Printers.WaitForCancel = true;
        using var cts = new CancellationTokenSource();

        var run = Task.Run(() => Run(["drucken", label], cts.Token));
        await _platform.Printers.Started.Task.WaitAsync(TimeSpan.FromSeconds(30));
        await cts.CancelAsync();
        var (code, output, error) = await run.WaitAsync(TimeSpan.FromSeconds(30));

        Assert.Equal(CommandLine.ExitError, code);
        Assert.Equal("", output);
        Assert.Equal("Abgebrochen.", error.TrimEnd());
    }

    [Fact]
    public async Task Strg_C_ueber_den_Handler_bricht_ab_und_ist_danach_abgemeldet()
    {
        var label = SaveLabel();
        SaveSettings(new PlaketteSettings { Printers = [new("sys", "Lager", PrinterKind.System, "Q-Test")] });
        _platform.Printers.WaitForCancel = true;
        using var cts = new CancellationTokenSource();
        using var output = new StringWriter();
        using var error = new StringWriter();
        var exits = new List<int>();
        var handler = new CancelKeyHandler(cts, () => error, exits.Add);
        var subscribed = new List<ConsoleCancelEventHandler>();
        var context = new CliContext(output, error)
        {
            SettingsPath = SettingsPath,
            Clock = Clock,
            Platform = () => _platform,
            CancellationToken = cts.Token,
        };

        var run = Task.Run(() => CommandLine.Run(["drucken", label], context, subscribed.Add, h => subscribed.Remove(h), handler));
        await _platform.Printers.Started.Task.WaitAsync(TimeSpan.FromSeconds(30));
        // Wie die Konsole: der angemeldete Handler bekommt das Strg+C und hält das System vom harten Beenden ab
        var args = CancelKeyHandlerTests.ControlC();
        Assert.Single(subscribed)(null, args);
        var code = await run.WaitAsync(TimeSpan.FromSeconds(30));

        Assert.True(args.Cancel);
        Assert.Equal(CommandLine.ExitError, code);
        Assert.Empty(exits);
        Assert.Equal("Abgebrochen.", error.ToString().TrimEnd());
        Assert.Empty(subscribed);
    }

    [Fact]
    public void Abbruch_vor_dem_Start_schreibt_nichts()
    {
        var label = SaveLabel();
        var target = _temp.File("x.zpl");
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var (code, _, error) = Run(["umwandeln", label, target], cts.Token);

        Assert.Equal(CommandLine.ExitError, code);
        Assert.Contains("Abgebrochen.", error);
        Assert.False(File.Exists(target));
    }

    [Fact]
    public void Drucker_unbekannt_mehrdeutig_oder_keiner_eingerichtet()
    {
        var label = SaveLabel();

        var none = Run("drucken", label);
        Assert.Equal(CommandLine.ExitError, none.Code);
        Assert.Contains("Es ist kein Drucker eingerichtet", none.Err);

        var noneNamed = Run("drucken", label, "--drucker", "Büro");
        Assert.Contains("In Plakette ist kein Drucker „Büro“ eingerichtet – auf der Seite Drucker ist noch keiner eingerichtet.", noneNamed.Err);

        SaveSettings(new PlaketteSettings { Printers = [new("a", "Lager", PrinterKind.File, _temp.File("a.zpl")), new("b", "Lager", PrinterKind.File, _temp.File("b.zpl"))] });
        var unknown = Run("drucken", label, "--drucker", "Büro");
        Assert.Equal(CommandLine.ExitError, unknown.Code);
        Assert.Contains("In Plakette ist kein Drucker „Büro“ eingerichtet. Eingerichtet: „Lager“ (Kennung a), „Lager“ (Kennung b).", unknown.Err);

        var ambiguous = Run("drucken", label, "--drucker", "Lager");
        Assert.Equal(CommandLine.ExitError, ambiguous.Code);
        Assert.Contains("„Lager“ passt auf mehrere Drucker", ambiguous.Err);

        Assert.DoesNotContain(_temp.FileNames(), f => f.EndsWith(".zpl", StringComparison.Ordinal));
        Assert.Null(_platform.Printers.Data);
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("--drucker", "Ablage")]
    [InlineData("--printer", "p1")]
    public void Datei_Drucker_aus_den_Einstellungen_ueberschreibt_das_Etikett_nicht(string? option, string? wanted)
    {
        string[] extra = option is null ? [] : [option, wanted!];
        var label = SaveLabel();
        var before = File.ReadAllBytes(label);
        // Andere Schreibweise desselben Pfads: Leerraum am Rand und ein „.“-Abschnitt, wie ihn der Druckdienst auflöst
        var address = " " + Path.Combine(Path.GetDirectoryName(label)!, ".", Path.GetFileName(label)) + " ";
        SaveSettings(new PlaketteSettings { Printers = [new("p1", "Ablage", PrinterKind.File, address)], DefaultPrinterId = "p1" });

        var (code, output, error) = Run(["drucken", label, .. extra]);

        Assert.Equal(CommandLine.ExitError, code);
        Assert.Equal("", output);
        Assert.Equal($"Fehler: Der Drucker „Ablage“ schreibt in die Etikettdatei selbst („{label}“) – auf der Seite Drucker eine andere Datei für ihn wählen oder mit --datei ein Ziel angeben.", error.TrimEnd());
        Assert.Equal(before, File.ReadAllBytes(label));
        // Mit --datei geht es trotzdem
        var target = _temp.File("anders.zpl");
        Assert.Equal(CommandLine.ExitOk, Run("drucken", label, "--datei", target).Code);
        Assert.Equal(Expected(label, 1, 1), File.ReadAllText(target));
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("--drucker", "Ablage")]
    public void Datei_Drucker_aus_den_Einstellungen_schreibt_nie_in_ein_anderes_Etikett(string? option, string? wanted)
    {
        string[] extra = option is null ? [] : [option, wanted!];
        var label = SaveLabel();
        var other = SaveLabel(name: "anderes.plakette");
        var before = File.ReadAllBytes(other);
        SaveSettings(new PlaketteSettings { Printers = [new("p1", "Ablage", PrinterKind.File, other)], DefaultPrinterId = "p1" });

        var (code, output, error) = Run(["drucken", label, .. extra]);

        Assert.Equal(CommandLine.ExitError, code);
        Assert.Equal("", output);
        Assert.Equal($"Fehler: Der Drucker „Ablage“ schreibt in eine Etikettdatei (.plakette, „{other}“) – auf der Seite Drucker eine .zpl-Datei für ihn wählen oder mit --datei ein Ziel angeben.", error.TrimEnd());
        Assert.Equal(before, File.ReadAllBytes(other));
    }

    [Fact]
    public void Umwandeln_in_eine_vorhandene_plakette_Datei_laesst_sie_unveraendert()
    {
        var label = SaveLabel();
        var other = SaveLabel(name: "anderes.plakette");
        var before = File.ReadAllBytes(other);

        Assert.Equal(CommandLine.ExitError, Run("umwandeln", label, other).Code);
        Assert.Equal(CommandLine.ExitError, Run("drucken", label, "--datei", other).Code);
        Assert.Equal(before, File.ReadAllBytes(other));
    }

    // ---------- Fehler im Etikett und in den Daten ----------

    [Fact]
    public void Validierungsfehler_enden_mit_3_einzeln_und_ohne_Ausgabe()
    {
        var doc = Doc("{Pflicht} {Fehlt}");
        doc.Variables.Add(new PromptVariable { Name = "Pflicht", Required = true });
        var label = SaveLabel(doc);
        var target = _temp.File("nie.zpl");

        var (code, output, error) = Run("drucken", label, "--datei", target);

        Assert.Equal(CommandLine.ExitError, code);
        Assert.Equal("", output);
        var lines = error.TrimEnd().Split(Environment.NewLine);
        Assert.Equal("Fehler: Es wurde nichts gedruckt:", lines[0]);
        Assert.Contains("  „Pflicht“ braucht eine Eingabe.", lines);
        Assert.Contains(lines, l => l.StartsWith("  Objekt „Text“: ", StringComparison.Ordinal) && l.Contains("Fehlt", StringComparison.Ordinal));
        Assert.Equal("Hinweis: Werte für Eingaben: --var <name>=<wert>", lines[^1]);
        Assert.False(File.Exists(target));
    }

    [Fact]
    public void Validierungsfehler_beim_Umwandeln()
    {
        var doc = Doc("{Pflicht}");
        doc.Variables.Add(new PromptVariable { Name = "Pflicht", Required = true });
        var label = SaveLabel(doc);

        var (code, _, error) = Run("umwandeln", label, "-", "--var", "Pflicht= ");

        Assert.Equal(CommandLine.ExitError, code);
        Assert.StartsWith("Fehler: Es wurde kein ZPL geschrieben:", error);
        Assert.Contains("„Pflicht“ braucht eine Eingabe.", error);
        Assert.Equal(0, _stdout.Length);
    }

    [Theory]
    [InlineData("umwandeln", "Fehler: Es wurde kein ZPL geschrieben:")]
    [InlineData("drucken", "Fehler: Es wurde nichts gedruckt:")]
    public void Objektfehler_kommen_fuer_alle_Objekte_auf_einmal(string command, string header)
    {
        var doc = Doc();
        doc.Items.Add(new BarcodeItem { Name = "EAN", Symbology = Symbology.Ean13, Content = "123", X = 2, Y = 10 });
        doc.Items.Add(new BarcodeItem { Name = "EAN2", Symbology = Symbology.Ean13, Content = "12x", X = 2, Y = 20 });
        var label = SaveLabel(doc);
        var target = _temp.File("nie.zpl");

        var (code, output, error) = command == "umwandeln" ? Run(command, label, target) : Run(command, label, "--datei", target);

        Assert.Equal(CommandLine.ExitError, code);
        Assert.Equal("", output);
        var lines = error.TrimEnd().Split(Environment.NewLine);
        Assert.Equal(3, lines.Length);
        Assert.Equal(header, lines[0]);
        Assert.StartsWith("  Objekt „EAN“: ", lines[1]);
        Assert.StartsWith("  Objekt „EAN2“: ", lines[2]);
        Assert.False(File.Exists(target));
    }

    [Fact]
    public void Daten_und_Objektfehler_zusammen_ohne_Folgefehler()
    {
        var doc = Doc();
        doc.Variables.Add(new PromptVariable { Name = "Pflicht", Required = true });
        doc.Items.Add(new BarcodeItem { Name = "Kaputt", Symbology = Symbology.Ean13, Content = "123", X = 2, Y = 10 });
        // Leer, weil „Pflicht“ fehlt: kein zusätzlicher Fehler „Inhalt ungültig“, der Datenfehler genügt
        doc.Items.Add(new BarcodeItem { Name = "Folge", Symbology = Symbology.Ean13, Content = "{Pflicht}", X = 2, Y = 20 });
        var label = SaveLabel(doc);

        var (code, _, error) = Run("umwandeln", label, "-");

        Assert.Equal(CommandLine.ExitError, code);
        var lines = error.TrimEnd().Split(Environment.NewLine);
        Assert.Equal("Fehler: Es wurde kein ZPL geschrieben:", lines[0]);
        Assert.Equal("  „Pflicht“ braucht eine Eingabe.", lines[1]);
        Assert.StartsWith("  Objekt „Kaputt“: ", lines[2]);
        Assert.DoesNotContain(lines, l => l.Contains("„Folge“", StringComparison.Ordinal));
        Assert.Equal(0, _stdout.Length);
    }

    [Fact]
    public void Objektfehler_beim_letzten_Etikett_mit_Zaehler()
    {
        var doc = Doc();
        // Etikett 1: 12 Ziffern (Prüfziffer wird ergänzt), Etikett 2: 13 Ziffern mit falscher Prüfziffer
        doc.Items.Add(new BarcodeItem { Name = "EAN", Symbology = Symbology.Ean13, Content = "12345678901{Nr}", X = 2, Y = 10 });
        var label = SaveLabel(doc);
        var target = _temp.File("nie.zpl");

        var ok = Run("umwandeln", label, target, "--start", "Nr=9");
        Assert.Equal(CommandLine.ExitOk, ok.Code);

        var (code, _, error) = Run("umwandeln", label, target, "--start", "Nr=9", "--menge", "2");

        Assert.Equal(CommandLine.ExitError, code);
        var lines = error.TrimEnd().Split(Environment.NewLine);
        Assert.Equal(["Fehler: Es wurde kein ZPL geschrieben:"], lines[..1]);
        Assert.StartsWith("  Bei Etikett 2: Objekt „EAN“: ", lines[1]);
    }

    [Theory]
    [InlineData(new[] { "--var", "Unbekannt=1" }, "Fehler: Das Etikett hat keine Eingabe „Unbekannt“. Eingaben: Kunde.")]
    [InlineData(new[] { "--var", "nr=5" }, "Fehler: „Nr“ ist ein Zähler, keine Eingabe – den Startwert setzt --start Nr=<n>.")]
    [InlineData(new[] { "--var", "Heute=gestern" }, "Fehler: „Heute“ ist ein Datum/Uhrzeit, keine Eingabe")]
    [InlineData(new[] { "--start", "Fest=5" }, "Fehler: Zähler „Fest“ hat einen festen Startwert (7); --start gilt nur für Zähler mit „Startwert beim Druck abfragen“.")]
    [InlineData(new[] { "--start", "Kunde=5" }, "Fehler: „Kunde“ ist kein Zähler")]
    [InlineData(new[] { "--start", "Zahl=5" }, "Fehler: Das Etikett hat keinen Zähler „Zahl“. Zähler: Nr, Fest.")]
    public void Unbekannte_oder_falsche_Variablen_sind_Fehler(string[] extra, string expected)
    {
        var label = SaveLabel();
        var target = _temp.File("nie.zpl");

        var (code, output, error) = Run(["drucken", label, "--datei", target, .. extra]);

        Assert.Equal(CommandLine.ExitError, code);
        Assert.Equal("", output);
        Assert.Contains(expected, error);
        Assert.False(File.Exists(target));
    }

    [Fact]
    public void Alle_Fehler_bei_Variablen_einzeln()
    {
        var doc = new LabelDocument();
        doc.Items.Add(new TextItem { Content = "fest" });
        var label = SaveLabel(doc);

        var (code, _, error) = Run("umwandeln", label, "-", "--var", "A=1", "--start", "B=2");

        Assert.Equal(CommandLine.ExitError, code);
        Assert.Equal(
            ["Fehler: Das Etikett hat keine Eingabe „A“ – es fragt nichts ab.", "Fehler: Das Etikett hat keinen Zähler „B“ – es hat überhaupt keine Zähler."],
            error.TrimEnd().Split(Environment.NewLine));
    }

    [Fact]
    public void Datei_fehlt_kaputt_oder_zu_neu()
    {
        var missing = Run("drucken", _temp.File("gibt-es-nicht.plakette"), "--datei", _temp.File("a.zpl"));
        Assert.Equal(CommandLine.ExitError, missing.Code);
        Assert.Contains("„gibt-es-nicht.plakette“ ließ sich nicht öffnen", missing.Err);

        var broken = _temp.File("kaputt.plakette");
        File.WriteAllText(broken, "{ kaputt");
        var brokenRun = Run("umwandeln", broken, "-");
        Assert.Equal(CommandLine.ExitError, brokenRun.Code);
        Assert.Contains("„kaputt.plakette“ ließ sich nicht öffnen", brokenRun.Err);

        var tooNew = _temp.File("neu.plakette");
        File.WriteAllText(tooNew, "{ \"formatVersion\": 99 }");
        var tooNewRun = Run("umwandeln", tooNew, "-");
        Assert.Equal(CommandLine.ExitError, tooNewRun.Code);
        Assert.Contains("mit einer neueren Plakette erstellt", tooNewRun.Err);

        Assert.Equal(0, _stdout.Length);
        Assert.False(File.Exists(_temp.File("a.zpl")));
    }

    // ---------- Argumente ----------

    [Theory]
    [InlineData(new[] { "drucken" }, "Fehler: Es fehlt die Etikettdatei (.plakette).")]
    [InlineData(new[] { "convert" }, "Fehler: Es fehlt die Etikettdatei (.plakette).")]
    [InlineData(new[] { "umwandeln", "a.plakette" }, "Fehler: Es fehlt die Ausgabedatei")]
    [InlineData(new[] { "umwandeln", "a.plakette", "b.zpl", "c.zpl" }, "Fehler: Unerwartetes Argument „c.zpl“.")]
    [InlineData(new[] { "drucken", "a.plakette", "b.plakette" }, "Fehler: Unerwartetes Argument „b.plakette“.")]
    [InlineData(new[] { "drucken", "a.plakette", "--zaubern" }, "Fehler: Unbekannte Option „--zaubern“ für „drucken“.")]
    [InlineData(new[] { "drucken", "a.plakette", "--zaubern=1" }, "Fehler: Unbekannte Option „--zaubern“ für „drucken“.")]
    [InlineData(new[] { "umwandeln", "a.plakette", "b.zpl", "--drucker", "x" }, "Fehler: Unbekannte Option „--drucker“ für „umwandeln“.")]
    [InlineData(new[] { "drucken", "a.plakette", "--menge" }, "Fehler: Bei „--menge“ fehlt der Wert.")]
    [InlineData(new[] { "drucken", "a.plakette", "--menge", "--kopien", "2" }, "Fehler: Bei „--menge“ fehlt der Wert.")]
    [InlineData(new[] { "drucken", "a.plakette", "--menge=" }, "Fehler: Bei „--menge“ fehlt der Wert.")]
    [InlineData(new[] { "drucken", "a.plakette", "--datei", " " }, "Fehler: Bei „--datei“ fehlt der Wert.")]
    [InlineData(new[] { "drucken", "a.plakette", "--menge", "2", "--quantity", "3" }, "Fehler: „--quantity“ ist mehrfach angegeben.")]
    [InlineData(new[] { "drucken", "a.plakette", "--kopien=1", "--kopien", "1" }, "Fehler: „--kopien“ ist mehrfach angegeben.")]
    [InlineData(new[] { "drucken", "a.plakette", "--drucker", "a", "--printer", "b" }, "Fehler: „--printer“ ist mehrfach angegeben.")]
    [InlineData(new[] { "drucken", "a.plakette", "--menge", "0" }, "Fehler: --menge muss eine ganze Zahl von 1 bis 99999 sein, nicht „0“.")]
    [InlineData(new[] { "drucken", "a.plakette", "--menge", "100000" }, "Fehler: --menge muss eine ganze Zahl von 1 bis 99999 sein, nicht „100000“.")]
    [InlineData(new[] { "drucken", "a.plakette", "--menge", "-5" }, "Fehler: --menge muss eine ganze Zahl von 1 bis 99999 sein, nicht „-5“.")]
    [InlineData(new[] { "drucken", "a.plakette", "--menge", "1.000" }, "Fehler: --menge muss eine ganze Zahl von 1 bis 99999 sein, nicht „1.000“.")]
    [InlineData(new[] { "drucken", "a.plakette", "--menge", "viele" }, "Fehler: --menge muss eine ganze Zahl von 1 bis 99999 sein, nicht „viele“.")]
    [InlineData(new[] { "drucken", "a.plakette", "--kopien", "0" }, "Fehler: --kopien muss eine ganze Zahl von 1 bis 999 sein, nicht „0“.")]
    [InlineData(new[] { "print", "a.plakette", "--copies", "1000" }, "Fehler: --copies muss eine ganze Zahl von 1 bis 999 sein, nicht „1000“.")]
    [InlineData(new[] { "drucken", "a.plakette", "--var", "Kunde" }, "Fehler: „Kunde“ bei --var hat kein „=“ – erwartet wird Name=Wert.")]
    [InlineData(new[] { "drucken", "a.plakette", "--var", "=x" }, "Fehler: „=x“ bei --var: Vor dem „=“ fehlt der Name.")]
    [InlineData(new[] { "drucken", "a.plakette", "--var", "Kunde=a", "--var", "KUNDE=b" }, "Fehler: --var gibt für „KUNDE“ mehrfach einen Wert an.")]
    [InlineData(new[] { "drucken", "a.plakette", "--start", "Nr" }, "Fehler: „Nr“ bei --start hat kein „=“")]
    [InlineData(new[] { "drucken", "a.plakette", "--start", "Nr=abc" }, "Fehler: Der Startwert „abc“ für Zähler „Nr“ ist keine ganze Zahl.")]
    [InlineData(new[] { "drucken", "a.plakette", "--start", "Nr=99999999999999999999" }, "Fehler: Der Startwert „99999999999999999999“ für Zähler „Nr“ ist keine ganze Zahl.")]
    [InlineData(new[] { "drucken", "a.plakette", "--start", "Nr=1", "--start", "nr=2" }, "Fehler: --start gibt für „nr“ mehrfach einen Wert an.")]
    [InlineData(new[] { "drucken", "a.plakette", "--datei", "x.zpl", "--netzwerk", "127.0.0.1" }, "Fehler: Nur ein Ziel angeben: --drucker, --netzwerk oder --datei.")]
    [InlineData(new[] { "drucken", "a.plakette", "--netzwerk", "drucker:99999" }, "Fehler: „drucker:99999“ ist keine gültige Netzwerkadresse")]
    [InlineData(new[] { "drucken", "a.plakette", "--netzwerk", "192.168.1" }, "Fehler: „192.168.1“ ist keine gültige Netzwerkadresse")]
    [InlineData(new[] { "drucken", "a.plakette", "--datei", "a.plakette" }, "Fehler: Die Druckdaten können nicht in die Etikettdatei selbst geschrieben werden")]
    [InlineData(new[] { "umwandeln", "a.plakette", "a.plakette" }, "Fehler: Die Druckdaten können nicht in die Etikettdatei selbst geschrieben werden")]
    [InlineData(new[] { "umwandeln", "a.plakette", "b.plakette" }, "Fehler: Druckdaten werden nie in eine Etikettendatei geschrieben")]
    [InlineData(new[] { "umwandeln", "a.plakette", "B.PLAKETTE" }, "Fehler: Druckdaten werden nie in eine Etikettendatei geschrieben")]
    [InlineData(new[] { "drucken", "a.plakette", "--datei", "b.plakette" }, "Fehler: Druckdaten werden nie in eine Etikettendatei geschrieben")]
    [InlineData(new[] { "print", "a.plakette", "--file=ordner/b.Plakette" }, "Fehler: Druckdaten werden nie in eine Etikettendatei geschrieben")]
    [InlineData(new[] { "drucken", "a.plakette", "--datei", "-" }, "Fehler: --datei nimmt kein „-“: Das ZPL nach stdout schreibt")]
    [InlineData(new[] { "print", "a.plakette", "--file=-" }, "Fehler: --datei nimmt kein „-“: Das ZPL nach stdout schreibt")]
    public void Argumentfehler_enden_mit_3_und_Meldung(string[] args, string expected)
    {
        var (code, output, error) = Run(args);

        Assert.Equal(CommandLine.ExitError, code);
        Assert.Equal("", output);
        Assert.StartsWith(expected, error);
        bool print = args[0] is "drucken" or "print";
        Assert.Contains($"Aufruf: {CommandLine.CommandName} {(print ? "drucken" : "umwandeln")} <datei.plakette>", error);
        Assert.Contains("Hilfe: " + CommandLine.CommandName + " --hilfe", error);
        Assert.Null(_platform.Printers.Data);
        Assert.Equal(0, _stdout.Length);
    }

    [Fact]
    public void Deutsche_und_englische_Schreibweisen_ergeben_dasselbe()
    {
        var label = SaveLabel();
        string[] targets = [_temp.File("de.zpl"), _temp.File("en.zpl"), _temp.File("gleich.zpl"), _temp.File("umwandeln.zpl"), _temp.File("convert.zpl")];

        Assert.Equal(0, Run("drucken", label, "--datei", targets[0], "--menge", "2", "--kopien", "3", "--var", "Kunde=X", "--start", "Nr=5").Code);
        Assert.Equal(0, Run("PRINT", label, "--FILE", targets[1], "--quantity", "2", "--copies", "3", "--var", "kunde=X", "--start", "nr=5").Code);
        Assert.Equal(0, Run("print", label, $"--file={targets[2]}", "--Menge=2", "--copies=3", "--var=Kunde=X", "--start=Nr=5").Code);
        Assert.Equal(0, Run("umwandeln", label, targets[3], "--menge", "2", "--kopien", "3", "--var", "Kunde=X", "--start", "Nr=5").Code);
        Assert.Equal(0, Run("Convert", label, targets[4], "--quantity", "2", "--copies", "3", "--var", "Kunde=X", "--start", "Nr=5").Code);

        var expected = Expected(label, 2, 3, new() { ["Kunde"] = "X" }, new() { ["Nr"] = 5 });
        Assert.All(targets, t => Assert.Equal(expected, File.ReadAllText(t)));
    }

    [Fact]
    public void Leerraum_im_Wert_bleibt_in_beiden_Schreibweisen_gleich()
    {
        var label = SaveLabel();
        var joined = _temp.File("zusammen.zpl");
        var separate = _temp.File("getrennt.zpl");

        Assert.Equal(0, Run("umwandeln", label, joined, "--var=Kunde=a b ").Code);
        Assert.Equal(0, Run("umwandeln", label, separate, "--var", "Kunde=a b ").Code);

        Assert.Contains("^FDa b  1^FS", File.ReadAllText(joined));
        Assert.Equal(File.ReadAllText(separate), File.ReadAllText(joined));
    }

    // ---------- Hilfe und Sprache ----------

    [Theory]
    [InlineData("--hilfe")]
    [InlineData("--help")]
    public void Hilfe_nennt_die_Befehle_und_Optionen(string word)
    {
        var (code, output, error) = Run(word);

        Assert.Equal(CommandLine.ExitOk, code);
        Assert.Equal("", error);
        Assert.Contains(CommandLine.CommandName + " drucken <datei.plakette>", output);
        Assert.Contains(CommandLine.CommandName + " umwandeln <datei.plakette> <ausgabe.zpl>", output);
        foreach (var option in new[] { "--drucker", "--netzwerk", "--datei", "--menge", "--kopien", "--var", "--start", "drucken/print", "umwandeln/convert" })
            Assert.Contains(option, output);
        Assert.Contains("1–99999", output);
        Assert.Contains("1–999,", output);
        Assert.Contains("Strg+C", output);
        Assert.Contains("ein zweites Strg+C beendet sofort", output);
        Assert.Contains("PowerShell", output);
        Assert.DoesNotContain("noch nicht verfügbar", output);
    }

    [Theory]
    [InlineData("drucken", "--hilfe")]
    [InlineData("print", "-h")]
    [InlineData("umwandeln", "--help")]
    [InlineData("drucken", "/?")]
    [InlineData("print", "/H")]
    [InlineData("convert", "help")]
    [InlineData("umwandeln", "Hilfe")]
    [InlineData("drucken", "-hilfe")]
    [InlineData("drucken", "-?")]
    public void Hilfe_auch_innerhalb_eines_Befehls(string command, string word)
    {
        Assert.Contains(word, CommandLine.HelpWords, StringComparer.OrdinalIgnoreCase);
        var (code, output, error) = Run(command, word);

        Assert.Equal(CommandLine.ExitOk, code);
        Assert.Equal("", error);
        Assert.Equal(CommandLine.HelpText() + Environment.NewLine, output);
    }

    [Theory]
    [InlineData("drucken a.plakette --zaubern /?")]
    [InlineData("drucken --hilfe --zaubern")]
    [InlineData("drucken a.plakette b.plakette c.plakette help")]
    [InlineData("drucken a.plakette --menge 0 -h")]
    [InlineData("drucken a.plakette --menge --hilfe")]
    [InlineData("drucken a.plakette --datei x.zpl --netzwerk 1.2.3 --help")]
    [InlineData("umwandeln a.plakette a.plakette /h")]
    [InlineData("umwandeln --drucker x hilfe")]
    [InlineData("convert -?")]
    public void Hilfewort_irgendwo_zeigt_die_Hilfe_vor_jeder_anderen_Pruefung(string line)
    {
        var (code, output, error) = Run(line.Split(' '));

        Assert.Equal(CommandLine.ExitOk, code);
        Assert.Equal("", error);
        Assert.Equal(CommandLine.HelpText() + Environment.NewLine, output);
        Assert.Null(_platform.Printers.Data);
    }

    [Fact]
    public void Hilfewort_als_Wert_einer_Option_ist_ein_Wert()
    {
        // Ein Drucker namens „hilfe“ ist gemeint, keine Hilfe: er ist nicht eingerichtet
        var label = SaveLabel();
        SaveSettings(new PlaketteSettings());
        var (code, output, error) = Run("drucken", label, "--drucker", "hilfe");

        Assert.Equal(CommandLine.ExitError, code);
        Assert.Equal("", output);
        Assert.Contains("„hilfe“", error);
    }

    [Fact]
    public void Meldungen_und_Hilfe_auf_Englisch()
    {
        var previous = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");

            var help = Run("--help");
            Assert.Contains(CommandLine.CommandName + " print <file.plakette>", help.Out);
            Assert.Contains("--printer", help.Out);

            var wrong = Run("print", "a.plakette", "--zaubern");
            Assert.StartsWith("Error: Unknown option “--zaubern” for “print”.", wrong.Err);
            Assert.Contains($"Usage: {CommandLine.CommandName} print <file.plakette>", wrong.Err);

            var label = SaveLabel();
            var target = _temp.File("en.zpl");
            var ok = Run("umwandeln", label, target);
            Assert.Equal($"1 label(s) saved as ZPL to “{target}”.", ok.Out.TrimEnd());
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }

    // ---------- Test-Plattform: nie eine echte Warteschlange ----------

    private sealed class FakePlatform : IPlatform
    {
        public string Name => "Test";

        public FakePrinters Printers { get; } = new();

        IPrinterProvider IPlatform.Printers => Printers;
    }

    private sealed class FakePrinters : IPrinterProvider
    {
        public bool WaitForCancel { get; set; }

        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public string? Queue { get; private set; }

        public byte[]? Data { get; private set; }

        public bool IsSupported => true;

        public string? UnsupportedReason => null;

        public string? DefaultPrinterName => null;

        public IReadOnlyList<SystemPrinter> List() => [];

        public async Task SendRawAsync(string queueName, byte[] data, string jobName, CancellationToken ct)
        {
            Started.TrySetResult();
            if (WaitForCancel) await Task.Delay(Timeout.Infinite, ct);
            Queue = queueName;
            Data = data;
        }
    }
}
