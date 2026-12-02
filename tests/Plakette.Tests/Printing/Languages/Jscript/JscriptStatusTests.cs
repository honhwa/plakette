// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Plakette.Core.Devices.Status;
using Plakette.Core.Model;
using Plakette.Core.Printing;
using Plakette.Core.Printing.Jobs;
using Plakette.Core.Printing.Languages;
using Plakette.Core.Resources;
using Plakette.Core.Settings;
using Plakette.Tests.TestSupport;

namespace Plakette.Tests.Printing.Languages.Jscript;

/// <summary>
/// Spezifikation 0.3 §7 C2 Abnahme 1 und 4: Statusabfrage <c>ESC s</c> von cab JScript (Handbuch 07/2026, Abschnitt 2.19) –
/// alle 40 Werte des Fehlerbuchstabens in fünf Sprachen, nicht belegte Buchstaben und zu kurze Antworten, offline,
/// Mindestabstand 0,5 s mit eingeschleuster Uhr, Detailanzeige <c>ESC z</c> (2.25) und Druck über TCP an einen Simulator
/// auf 127.0.0.1. Nie ein echter Drucker.
/// </summary>
[Collection(Plakette.Tests.Production.ProductionCollection.Name)]
public sealed class JscriptStatusTests
{
    private static readonly string[] s_cultures = ["en", "de", "es", "fr", "zh-Hans"];

    /// <summary>Die 40 Werte der Spalte „Y“ aus Handbuch 2.19 (von Hand übertragen), samt „-“ (kein Fehler).</summary>
    private const string Letters = "-abcdefghijklmnorsuxABCDEFGHINOPRSUVWXYZ";

    /// <summary>
    /// Die erwartete Bedeutung je Fehlerbuchstabe, von Hand aus der Tabelle in Handbuch 2.19 übertragen (Buchstabe →
    /// Schlüssel des eigenen Textes in <see cref="JscriptStrings"/>; der Schlüsselname nennt die Bedeutung). Unabhängig
    /// von der Tabelle im Protokoll: ein vertauschter Buchstabe dort fällt hier auf.
    /// </summary>
    private static readonly Dictionary<char, string> s_expectedKeys = new()
    {
        ['a'] = "Jscript_Status_ApplicatorTop",       // Applikator erreicht die obere Lage nicht
        ['b'] = "Jscript_Status_ApplicatorBottom",    // … die untere Lage nicht
        ['c'] = "Jscript_Status_VacuumEmpty",         // Vakuumplatte leer
        ['d'] = "Jscript_Status_LabelNotPlaced",      // Etikett nicht abgesetzt
        ['e'] = "Jscript_Status_HostStop",            // Stopp/Fehler vom Rechner
        ['f'] = "Jscript_Status_ReflectiveSensor",    // Reflexsensor verdeckt
        ['g'] = "Jscript_Status_TampPad90",           // Stempel 90°
        ['h'] = "Jscript_Status_TampPad0",            // Stempel 0°
        ['i'] = "Jscript_Status_TableFront",          // Tisch nicht vorn
        ['j'] = "Jscript_Status_TableRear",           // Tisch nicht hinten
        ['k'] = "Jscript_Status_HeadLifted",          // Kopf angehoben
        ['l'] = "Jscript_Status_HeadLowered",         // Kopf abgesenkt
        ['m'] = "Jscript_Status_ScanNegative",        // Scan negativ
        ['n'] = "Jscript_Status_Network",             // Netzwerkfehler
        ['o'] = "Jscript_Status_CompressedAir",       // Druckluft
        ['r'] = "Jscript_Status_Rfid",                // RFID
        ['s'] = "Jscript_Status_System",              // Systemfehler
        ['u'] = "Jscript_Status_Usb",                 // USB
        ['x'] = "Jscript_Status_StackerFull",         // Stapler voll
        ['A'] = "Jscript_Status_Applicator",          // Applikatorfehler
        ['B'] = "Jscript_Status_InvalidData",         // Protokollfehler, ungültige Barcodedaten
        ['C'] = "Jscript_Status_MemoryCard",          // Speicherkarte
        ['D'] = "Jscript_Status_HeadOpen",            // Kopf oder Andruckwalze offen
        ['E'] = "Jscript_Status_NoLabelFound",        // Synchronisation, kein Etikett gefunden
        ['F'] = "Jscript_Status_RibbonOut",           // Farbband zu Ende
        ['G'] = "Jscript_Status_PppReload",           // PPP nachladen
        ['H'] = "Jscript_Status_HeatingVoltage",      // Heizspannung
        ['I'] = "Jscript_Status_CutterJammed",        // Schneidwerk blockiert
        ['N'] = "Jscript_Status_MaterialTooThick",    // Material zu dick (Schneidwerk)
        ['O'] = "Jscript_Status_OutOfMemory",         // Speicher voll
        ['P'] = "Jscript_Status_PaperOut",            // Papier zu Ende
        ['R'] = "Jscript_Status_RibbonInDirect",      // Farbband im Thermodirektbetrieb
        ['S'] = "Jscript_Status_RibbonSaver",         // Farbbandsparer
        ['U'] = "Jscript_Status_UserError",           // Benutzerfehler
        ['V'] = "Jscript_Status_BufferOverflow",      // Eingangspuffer übergelaufen
        ['W'] = "Jscript_Status_HeadOverheated",      // Kopf überhitzt
        ['X'] = "Jscript_Status_ExternalIo",          // externe E/A
        ['Y'] = "Jscript_Status_HeadError",           // Kopffehler
        ['Z'] = "Jscript_Status_HeadDamaged",         // Kopf beschädigt
    };

    public static TheoryData<char> AllValues()
    {
        var data = new TheoryData<char>();
        foreach (char c in Letters) data.Add(c);
        return data;
    }

    private static PrinterStatus Parse(string answer) => JscriptStatusProtocol.Instance.Parse(Encoding.ASCII.GetBytes(answer));

    /// <summary>Der erwartete Text eines Fehlerbuchstabens in einer Sprache, aus der Handtabelle (nicht aus dem Protokoll).</summary>
    private static string Expected(char letter, CultureInfo culture)
    {
        string message = JscriptStrings.ResourceManager.GetString(s_expectedKeys[letter], culture)!;
        Assert.False(string.IsNullOrWhiteSpace(message));
        string pattern = JscriptStrings.ResourceManager.GetString(nameof(JscriptStrings.Jscript_Status_Error), culture)!;
        return string.Format(culture, pattern, letter, message);
    }

    [Fact]
    public void Anfrage_Laenge_und_Abstand_laut_Handbuch()
    {
        var protocol = JscriptStatusProtocol.Instance;
        Assert.Equal([0x1B, (byte)'s'], protocol.Request.ToArray());
        Assert.Equal(TimeSpan.FromMilliseconds(500), protocol.MinInterval);
        Assert.Equal(9, protocol.ExpectedLength([]));
        Assert.Same(protocol, PrinterLanguageCatalog.Find(PrinterLanguage.Jscript)!.Status);
        Assert.Equal(40, Letters.Length);
        Assert.Equal(39, JscriptStatusProtocol.ErrorLetters.Count);
        Assert.Equal(Letters[1..].OrderBy(c => c), JscriptStatusProtocol.ErrorLetters.OrderBy(c => c));
        Assert.Equal(Letters[1..].OrderBy(c => c), s_expectedKeys.Keys.OrderBy(c => c));
        Assert.Equal(39, s_expectedKeys.Values.Distinct(StringComparer.Ordinal).Count());
    }

    [Theory]
    [MemberData(nameof(AllValues))]
    public void Jeder_Wert_ergibt_die_richtige_Meldung_in_fuenf_Sprachen(char letter)
    {
        var previous = CultureInfo.CurrentUICulture;
        try
        {
            var texts = new HashSet<string>(StringComparer.Ordinal);
            foreach (var name in s_cultures)
            {
                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(name);
                var status = Parse("Y" + letter + "000000N");
                Assert.True(status.Answered);
                Assert.True(status.Understood);
                Assert.Equal("Y" + letter + "000000N", status.Raw);
                if (letter == '-')
                {
                    Assert.Equal(PrinterState.Ready, status.State);
                    Assert.Null(status.ErrorCode);
                    Assert.Empty(status.LanguageProblems);
                    continue;
                }
                Assert.Equal(PrinterState.Error, status.State);
                Assert.Equal(letter.ToString(), status.ErrorCode);
                string text = Assert.Single(status.LanguageProblems);
                string expected = Expected(letter, CultureInfo.GetCultureInfo(name));
                Assert.Equal(expected, text);
                Assert.Contains(text, status.Summary, StringComparison.Ordinal);
                texts.Add(expected);
            }
            // je Sprache ein eigener Text (die Übersetzungen unterscheiden sich vom Englischen)
            if (letter != '-') Assert.Equal(s_cultures.Length, texts.Count);
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }

    [Fact]
    public void Jeder_Fehlerbuchstabe_hat_einen_eigenen_Text()
    {
        var texts = JscriptStatusProtocol.ErrorLetters.Select(c => JscriptStatusProtocol.ErrorText(c)).ToList();
        Assert.Equal(texts.Count, texts.Distinct(StringComparer.Ordinal).Count());
        foreach (var (letter, key) in s_expectedKeys)
            Assert.Equal(JscriptStrings.ResourceManager.GetString(key, CultureInfo.CurrentUICulture), JscriptStatusProtocol.ErrorText(letter));
        Assert.Null(JscriptStatusProtocol.ErrorText('-'));
        Assert.Null(JscriptStatusProtocol.ErrorText('q'));
    }

    [Theory]
    [InlineData("Yq000000N")]   // nicht belegter Buchstabe
    [InlineData("YT000000N")]
    [InlineData("Y1000000N")]
    [InlineData("Y-00000")]     // zu kurz
    [InlineData("")]
    [InlineData("Y-000000NX")]  // zu lang
    [InlineData("X-000000N")]   // online weder Y noch N
    [InlineData("Y-00a000N")]   // Menge nicht dezimal
    [InlineData("Y-000000Q")]   // Auftrag weder Y noch N
    public void Unlesbare_Antwort_ergibt_unbekannt_mit_Rohtext(string answer)
    {
        var status = Parse(answer);
        Assert.True(status.Answered);
        Assert.False(status.Understood);
        Assert.Equal(PrinterState.Unknown, status.State);
        Assert.Equal(answer, status.Raw);
        Assert.Contains(string.Format(CultureInfo.CurrentCulture, DeviceStrings.Device_Status_Unreadable, answer), status.Summary, StringComparison.Ordinal);
    }

    [Fact]
    public void Steuerzeichen_im_Rohtext_sind_lesbar()
    {
        var status = JscriptStatusProtocol.Instance.Parse([(byte)'Y', 0x1B, (byte)'0']);
        Assert.Equal("Y\\x1B0", status.Raw);
    }

    [Fact]
    public void Offline_Menge_und_laufender_Auftrag()
    {
        var offline = Parse("N-000000N");
        Assert.Equal(PrinterState.Error, offline.State);
        Assert.Equal([JscriptStrings.Jscript_Status_Offline], offline.LanguageProblems);
        Assert.Null(offline.ErrorCode);

        var both = Parse("NP000000N");
        Assert.Equal(2, both.LanguageProblems.Count);
        Assert.Equal("P", both.ErrorCode);

        var printing = Parse("Y-000042Y");
        Assert.Equal(PrinterState.Ready, printing.State);
        Assert.Equal(42, printing.LabelsRemaining);
        Assert.Equal(string.Format(CultureInfo.CurrentCulture, JobStrings.Job_Status_Printing, 42L), printing.Summary);
    }

    [Fact]
    public void Detailanzeige_ESC_z()
    {
        Assert.Equal([0x1B, (byte)'z'], JscriptStatusProtocol.DetailRequest.ToArray());
        Assert.Null(JscriptStatusProtocol.DetailExpectedLength("NNNN"u8));
        Assert.Equal(14, JscriptStatusProtocol.DetailExpectedLength("NNNNNNNNYNNNN\r"u8));
        Assert.Equal(Array.Empty<string>(), JscriptStatusProtocol.Details("NNNNNNNNNNNNN\r"u8));
        Assert.Equal([JscriptStrings.Jscript_Detail_Paused, JscriptStrings.Jscript_Detail_ApplicatorReady, JscriptStrings.Jscript_Detail_CoverOpen],
            JscriptStatusProtocol.Details("YNNNNNNNYNNNY\r"u8));
        Assert.Equal(13, JscriptStatusProtocol.Details("YYYYYYYYYYYYY"u8)!.Count);
        Assert.Null(JscriptStatusProtocol.Details("NNNN\r"u8));
        Assert.Null(JscriptStatusProtocol.Details("NNNNNNNNNNNNX\r"u8));
    }

    [Fact]
    public void Detailanzeige_liest_bis_zum_CR_und_uebergeht_weitere_Stellen()
    {
        // Handbuch 2.25: das CR steht am Ende, damit spätere Firmware weitere Stellen anhängen kann
        Assert.Null(JscriptStatusProtocol.DetailExpectedLength("NNNNNNNNNNNNNN"u8));
        Assert.Null(JscriptStatusProtocol.DetailExpectedLength("NNNNNNNNNNNNNNNNNNNN"u8));
        Assert.Equal(16, JscriptStatusProtocol.DetailExpectedLength("NNNNNNNNNNNNNNN\r"u8));
        // ohne CR endet das Lesen spätestens nach der Höchstlänge
        var endless = Enumerable.Repeat((byte)'N', JscriptStatusProtocol.DetailMaxLength).ToArray();
        Assert.Equal(JscriptStatusProtocol.DetailMaxLength, JscriptStatusProtocol.DetailExpectedLength(endless));
        Assert.Null(JscriptStatusProtocol.DetailExpectedLength(endless.AsSpan(0, JscriptStatusProtocol.DetailMaxLength - 1)));

        Assert.Equal(Array.Empty<string>(), JscriptStatusProtocol.Details("NNNNNNNNNNNNNNN\r"u8));
        // die Stellen nach den 13 sind unbekannt und werden übergangen, auch wenn sie weder Y noch N sind
        Assert.Equal([JscriptStrings.Jscript_Detail_Paused, JscriptStrings.Jscript_Detail_CoverOpen],
            JscriptStatusProtocol.Details("YNNNNNNNNNNNYX7\r"u8));
        Assert.Equal(Array.Empty<string>(), JscriptStatusProtocol.Details(endless));
        // alles nach dem CR gehört nicht mehr zur Antwort
        Assert.Null(JscriptStatusProtocol.Details("NNNNNN\rNNNNNNN"u8));
    }

    // ================= Simulator auf 127.0.0.1 =================

    /// <summary>
    /// Ein cab-Simulator auf 127.0.0.1: beantwortet <c>ESC s</c> mit <paramref name="status"/> und sammelt Druckdaten
    /// (jede Verbindung ohne Statusanfrage).
    /// </summary>
    private sealed class Simulator : IDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly CancellationTokenSource _stop = new();
        private readonly Task _loop;

        public Simulator(string status)
        {
            _listener.Start();
            Address = "127.0.0.1:" + ((IPEndPoint)_listener.LocalEndpoint).Port.ToString(CultureInfo.InvariantCulture);
            _loop = Task.Run(async () =>
            {
                try
                {
                    while (!_stop.IsCancellationRequested)
                    {
                        using var client = await _listener.AcceptTcpClientAsync(_stop.Token);
                        var stream = client.GetStream();
                        using var memory = new MemoryStream();
                        var buffer = new byte[65536];
                        int n = await stream.ReadAsync(buffer, _stop.Token);
                        if (n == 2 && buffer[0] == 0x1B && buffer[1] == (byte)'s')
                        {
                            lock (Requests) Requests.Add(Encoding.ASCII.GetString(buffer, 0, n));
                            if (status.Length > 0) await stream.WriteAsync(Encoding.ASCII.GetBytes(status), _stop.Token);
                            continue;
                        }
                        memory.Write(buffer, 0, n);
                        await stream.CopyToAsync(memory, _stop.Token);
                        lock (Received) Received.Add(memory.ToArray());
                    }
                }
                catch (Exception ex) when (ex is OperationCanceledException or SocketException or ObjectDisposedException or IOException)
                {
                }
            });
        }

        public string Address { get; }
        public List<string> Requests { get; } = [];
        public List<byte[]> Received { get; } = [];

        public void Dispose()
        {
            _stop.Cancel();
            _listener.Stop();
            try
            {
                _loop.Wait(TimeSpan.FromSeconds(10));
            }
            catch (AggregateException)
            {
            }
            _stop.Dispose();
        }
    }

    /// <summary>Eine Uhr, die bei jedem Warten um die Wartezeit vorspringt (keine echte Wartezeit im Test).</summary>
    private sealed class JumpingClock : TimeProvider
    {
        private long _ticks = new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero).UtcTicks;

        public override DateTimeOffset GetUtcNow() => new(Interlocked.Read(ref _ticks), TimeSpan.Zero);

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            if (dueTime != Timeout.InfiniteTimeSpan)
            {
                Interlocked.Add(ref _ticks, dueTime.Ticks);
                ThreadPool.QueueUserWorkItem(_ => callback(state));
            }
            return new NoTimer();
        }

        private sealed class NoTimer : ITimer
        {
            public bool Change(TimeSpan dueTime, TimeSpan period) => true;
            public void Dispose() { }
            public ValueTask DisposeAsync() => default;
        }
    }

    private static PrintService Service(bool checkStatus, TimeProvider? time = null,
        Func<string, IPrinterStatusProtocol, TimeSpan, CancellationToken, Task<PrinterStatus>>? query = null) =>
        new(new C2Documents.FixedClock(), () => new Plakette.Core.Platform.UnsupportedPlatform())
        {
            CheckStatus = checkStatus,
            Settings = new PlaketteSettings(),
            StatusTime = time,
            StatusQuery = query,
        };

    [Fact]
    public async Task Druck_ueber_TCP_an_den_Simulator_liefert_die_Golden_Bytes()
    {
        using var simulator = new Simulator("Y-000000N");
        var item = LanguageCases.Get("jscript", "sample");
        var printer = new PrinterDefinition("cab", "cab SQUIX", PrinterKind.Network, simulator.Address) { Language = PrinterLanguage.Jscript };
        var result = await Service(checkStatus: true, new JumpingClock()).PrintAsync(item.Job(), printer, CancellationToken.None);
        Assert.True(result.Success, result.Message);
        await WaitFor(() => simulator.Received.Count == 1);
        var bytes = Assert.Single(simulator.Received);
        // Bitgenau gegen das Golden File nur unter Windows (Rasterbild mit Text, TestSupport.TextRaster); die Ausgabe des
        // Erzeugers auf diesem System überall
        LanguageGolden.AssertMatchesTextRaster("c2_jscript_sample", bytes);
        Assert.Equal(PrinterLanguages.WriteJob(item.Job(), new C2Documents.FixedClock(), PrinterLanguage.Jscript), bytes);
        // vor und nach dem Senden je eine Abfrage ESC s
        Assert.Equal(["\u001Bs", "\u001Bs"], simulator.Requests);
    }

    [Fact]
    public async Task Etikett_an_ZPL_Drucker_gebunden_an_JScript_geht_als_JScript()
    {
        using var simulator = new Simulator("Y-000000N");
        var item = LanguageCases.Get("jscript", "dpi300");
        var printer = new PrinterDefinition("z", "Standard", PrinterKind.Network, simulator.Address);
        var result = await Service(checkStatus: false).PrintAsync(item.Job(), printer, CancellationToken.None);
        Assert.True(result.Success, result.Message);
        await WaitFor(() => simulator.Received.Count == 1);
        // Bitgenau gegen das Golden File nur unter Windows (Rasterbild mit Text, TestSupport.TextRaster); überall die Ausgabe
        // des Erzeugers für cab JScript auf diesem System
        LanguageGolden.AssertMatchesTextRaster("c2_jscript_dpi300", simulator.Received[0], () => JscriptWriterTests.Bytes(item));
        Assert.Empty(simulator.Requests);
    }

    [Theory]
    [InlineData("N-000000N")]
    [InlineData("YD000000N")]
    public async Task Offline_oder_Fehler_lehnt_den_Druck_vorher_ab(string answer)
    {
        using var simulator = new Simulator(answer);
        var printer = new PrinterDefinition("cab", "cab SQUIX", PrinterKind.Network, simulator.Address) { Language = PrinterLanguage.Jscript };
        var result = await Service(checkStatus: true, new JumpingClock()).PrintAsync(LanguageCases.Get("jscript", "dpi300").Job(), printer, CancellationToken.None);
        Assert.False(result.Success);
        Assert.Contains(answer[0] == 'N' ? JscriptStrings.Jscript_Status_Offline : JscriptStrings.Jscript_Status_HeadOpen, result.Message, StringComparison.Ordinal);
        Assert.Single(simulator.Requests);
        Assert.Empty(simulator.Received);
    }

    [Fact]
    public async Task Zu_kurze_Antwort_ist_unbekannt_ohne_Absturz()
    {
        using var simulator = new Simulator("Y-00");
        var status = await PrinterStatusQuery.QueryAsync(simulator.Address, JscriptStatusProtocol.Instance, TimeSpan.FromSeconds(5), CancellationToken.None);
        Assert.True(status.Answered);
        Assert.Equal(PrinterState.Unknown, status.State);
        Assert.Equal("Y-00", status.Raw);
        Assert.False(status.Understood);
    }

    [Theory]
    [MemberData(nameof(AllValues))]
    public async Task Simulator_antwortet_mit_jedem_Wert_und_die_Meldung_stimmt(char letter)
    {
        // §7 C2 Abnahme 4: der Simulator auf 127.0.0.1 antwortet auf ESC s mit jedem der 40 Werte
        using var simulator = new Simulator("Y" + letter + "000000N");
        var status = await PrinterStatusQuery.QueryAsync(simulator.Address, JscriptStatusProtocol.Instance, TimeSpan.FromSeconds(5), CancellationToken.None);
        Assert.Equal(["\u001Bs"], simulator.Requests);
        Assert.True(status.Answered);
        Assert.True(status.Understood);
        Assert.Equal("Y" + letter + "000000N", status.Raw);
        if (letter == '-')
        {
            Assert.Equal(PrinterState.Ready, status.State);
            Assert.Null(status.ErrorCode);
            Assert.Empty(status.LanguageProblems);
            return;
        }
        Assert.Equal(PrinterState.Error, status.State);
        Assert.Equal(letter.ToString(), status.ErrorCode);
        Assert.Equal([Expected(letter, CultureInfo.CurrentUICulture)], status.LanguageProblems);
    }

    [Fact]
    public async Task Abfrage_ueber_den_Simulator_liest_genau_neun_Zeichen()
    {
        using var simulator = new Simulator("YP000003Y");
        var status = await PrinterStatusQuery.QueryAsync(simulator.Address, JscriptStatusProtocol.Instance, TimeSpan.FromSeconds(5), CancellationToken.None);
        Assert.Equal(PrinterState.Error, status.State);
        Assert.Equal("P", status.ErrorCode);
        Assert.Equal(3, status.LabelsRemaining);
        Assert.Equal(["\u001Bs"], simulator.Requests);
    }

    [Fact]
    public async Task Zwei_Abfragen_nie_unter_einer_halben_Sekunde()
    {
        var clock = new JumpingClock();
        var asked = new List<DateTimeOffset>();
        var protocols = new List<IPrinterStatusProtocol>();
        using var simulator = new Simulator("Y-000000N");
        var printer = new PrinterDefinition("cab", "cab SQUIX", PrinterKind.Network, simulator.Address) { Language = PrinterLanguage.Jscript };
        var service = Service(checkStatus: true, clock, (_, protocol, _, _) =>
        {
            lock (asked)
            {
                asked.Add(clock.GetUtcNow());
                protocols.Add(protocol);
            }
            return Task.FromResult(new PrinterStatus());
        });
        var job = LanguageCases.Get("jscript", "dpi300").Job();
        Assert.True((await service.PrintAsync(job, printer, CancellationToken.None)).Success);
        Assert.True((await service.PrintAsync(job, printer, CancellationToken.None)).Success);
        Assert.Equal(4, asked.Count);
        Assert.All(protocols, p => Assert.Same(JscriptStatusProtocol.Instance, p));
        for (int i = 1; i < asked.Count; i++) Assert.True(asked[i] - asked[i - 1] >= TimeSpan.FromMilliseconds(500), $"Abfrage {i}: {asked[i] - asked[i - 1]}");
    }

    private static async Task WaitFor(Func<bool> condition)
    {
        var until = DateTime.UtcNow + TimeSpan.FromSeconds(30);
        while (!condition() && DateTime.UtcNow < until) await Task.Delay(20);
        Assert.True(condition());
    }
}
