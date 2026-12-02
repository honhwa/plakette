// SPDX-License-Identifier: MIT
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Plakette.Core.Data;
using Plakette.Core.Devices;
using Plakette.Core.Devices.Discovery;
using Plakette.Core.Devices.Profiles;
using Plakette.Core.Devices.Serial;
using Plakette.Core.Model;
using Plakette.Core.Platform;
using Plakette.Core.Printing;

namespace Plakette.Tests.Printing.Languages;

/// <summary>B17: serielle Eingabe und Druck, TLS, Sperrliste, Druckergruppen, Abfrage, Suche, Profile, NFC.</summary>
public sealed class DeviceTests
{
    private static readonly IClock Clock = new FixedClock();

    private static PrintJob Job(LabelDocument? doc = null) =>
        new(doc ?? Doc(), 1, 1, new Dictionary<string, string>(), new Dictionary<string, long>());

    private static LabelDocument Doc()
    {
        var doc = new LabelDocument { Setup = { Dpi = 203, WidthMm = 20, HeightMm = 10 } };
        doc.Items.Add(new LineItem { Id = "l", X = 1, Y = 1, LengthMm = 5, ThicknessMm = 0.5 });
        return doc;
    }

    // ================= Seriell =================

    [Theory]
    [InlineData("COM3", "COM3", 9600, 8, SerialParity.None, SerialStopBits.One)]
    [InlineData("COM7:19200,7,E,2", "COM7", 19200, 7, SerialParity.Even, SerialStopBits.Two)]
    [InlineData("/dev/ttyUSB0:115200,8,N,1.5,R", "/dev/ttyUSB0", 115200, 8, SerialParity.None, SerialStopBits.OnePointFive)]
    public void Serielle_Adresse_lesen(string text, string port, int baud, int bits, SerialParity parity, SerialStopBits stop)
    {
        var settings = SerialPortSettings.ParseAddress(text)!;
        Assert.Equal((port, baud, bits, parity, stop), (settings.PortName, settings.BaudRate, settings.DataBits, settings.Parity, settings.StopBits));
        Assert.Equal(settings.ToAddress(), SerialPortSettings.ParseAddress(settings.ToAddress())!.ToAddress());
    }

    [Theory]
    [InlineData("")]
    [InlineData("COM3:abc")]
    [InlineData("COM3:9600,9")]
    [InlineData("COM3:9600,8,Q")]
    [InlineData("COM 3")]
    public void Ungueltige_serielle_Adressen(string text) => Assert.Null(SerialPortSettings.ParseAddress(text));

    [Fact]
    public async Task Waage_mit_Abfrage_Start_und_Stopptext()
    {
        var device = new SerialSimulator(sent => sent.EndsWith('\r') ? "\u0002ST,GS,  12.345kg\r\n" : null);
        var settings = new SerialInputSettings
        {
            Port = new SerialPortSettings { PortName = "SIM1", BaudRate = 2400 },
            InitData = "<ESC>@", PollData = "W<CR>", StartText = "ST,GS,", StopText = "kg", TimeoutMs = 2000,
        };
        var result = await SerialReader.ReadAsync(device, settings, CancellationToken.None);
        Assert.Equal("12.345", result.Value);
        Assert.Equal("\u001B@W\r", device.Written.ToString());
        Assert.Equal(2400, device.LastSettings!.BaudRate);
    }

    [Fact]
    public async Task Scanner_endet_an_der_Endezeichenfolge_und_filtert()
    {
        var device = new SerialSimulator(sent => sent.Length == 0 ? "X4006381333931\r\nREST" : null) { ChunkSize = 3 };
        var settings = new SerialInputSettings { Port = new SerialPortSettings { PortName = "SIM1" }, EndText = "<CR><LF>", FilterStart = 2, FilterEnd = 9 };
        Assert.Equal("40063813", (await SerialReader.ReadAsync(device, settings, CancellationToken.None)).Value);
        settings.FilterStart = null;
        settings.FilterEnd = null;
        settings.IncludeEndText = true;
        settings.Trim = false;
        Assert.Equal("X4006381333931\r\n", (await SerialReader.ReadAsync(device, settings, CancellationToken.None)).Value);
    }

    [Fact]
    public async Task Empfang_endet_nach_Zeichenzahl_und_nach_Pause()
    {
        var device = new SerialSimulator(sent => sent.Length == 0 ? "ABCDEFGH" : null);
        var count = new SerialInputSettings { Port = new SerialPortSettings { PortName = "SIM1" }, CharacterCount = 5 };
        Assert.Equal("ABCDE", (await SerialReader.ReadAsync(device, count, CancellationToken.None)).Value);
        var idle = new SerialInputSettings { Port = new SerialPortSettings { PortName = "SIM1" }, IdleMs = 100, TimeoutMs = 5000 };
        var started = DateTime.UtcNow;
        Assert.Equal("ABCDEFGH", (await SerialReader.ReadAsync(device, idle, CancellationToken.None)).Value);
        Assert.True(DateTime.UtcNow - started < TimeSpan.FromSeconds(4));
    }

    [Fact]
    public async Task Ohne_Daten_ist_es_ein_Fehler()
    {
        var device = new SerialSimulator(_ => null);
        var settings = new SerialInputSettings { Port = new SerialPortSettings { PortName = "SIM1" }, TimeoutMs = 150 };
        await Assert.ThrowsAsync<IOException>(() => SerialReader.ReadAsync(device, settings, CancellationToken.None));
        settings.Port.PortName = "COM99";
        await Assert.ThrowsAsync<IOException>(() => SerialReader.ReadAsync(device, settings, CancellationToken.None));
    }

    [Fact]
    public async Task Stopptext_fehlt()
    {
        var device = new SerialSimulator(sent => sent.Length == 0 ? "12.5" : null);
        var settings = new SerialInputSettings { Port = new SerialPortSettings { PortName = "SIM1" }, StopText = "kg", TimeoutMs = 200 };
        await Assert.ThrowsAsync<IOException>(() => SerialReader.ReadAsync(device, settings, CancellationToken.None));
    }

    [Fact]
    public async Task Serieller_Drucker_bekommt_die_Daten()
    {
        var device = new SerialSimulator(_ => null, "COM5");
        var service = new PrintService(Clock) { SerialPorts = device };
        var result = await service.PrintAsync(Job(), new PrinterDefinition("s", "Seriell", PrinterKind.Serial, "COM5:9600,8,N,1"), CancellationToken.None);
        Assert.True(result.Success, result.Message);
        Assert.StartsWith("^XA", device.Written.ToString().TrimStart(), StringComparison.Ordinal);
        var bad = await service.PrintAsync(Job(), new PrinterDefinition("s", "Seriell", PrinterKind.Serial, "COM5:x"), CancellationToken.None);
        Assert.False(bad.Success);
    }

    // ================= TLS =================

    [Fact]
    public async Task TLS_mit_gepinntem_Zertifikat()
    {
        using var certificate = SelfSigned();
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var received = new List<byte[]>();
        var errors = new List<string>();
        var server = Task.Run(async () =>
        {
            for (int i = 0; i < 3; i++)
            {
                using var client = await listener.AcceptTcpClientAsync();
                try
                {
                    await using var ssl = new SslStream(client.GetStream());
                    await ssl.AuthenticateAsServerAsync(certificate);
                    using var memory = new MemoryStream();
                    await ssl.CopyToAsync(memory);
                    lock (received) received.Add(memory.ToArray());
                }
                catch (Exception ex) when (ex is IOException or System.Security.Authentication.AuthenticationException)
                {
                    lock (errors) errors.Add(ex.GetType().Name + ": " + ex.Message);
                }
            }
        });
        string address = $"127.0.0.1:{port}";
        var fingerprint = await TlsTransport.FetchFingerprintAsync(address, CancellationToken.None);
        Assert.Equal(TlsTransport.Fingerprint(certificate), fingerprint);

        await TlsTransport.SendAsync(address, fingerprint, Encoding.ASCII.GetBytes("^XA^XZ"), CancellationToken.None);
        var wrong = new string('A', 64);
        await Assert.ThrowsAsync<IOException>(() => TlsTransport.SendAsync(address, wrong, Encoding.ASCII.GetBytes("^XA^XZ"), CancellationToken.None));
        await server.WaitAsync(TimeSpan.FromSeconds(20));
        Assert.True(received.Any(r => Encoding.ASCII.GetString(r) == "^XA^XZ"), string.Join(" | ", errors));
        Assert.DoesNotContain(received.Skip(2), r => r.Length > 0);
    }

    [Theory]
    [InlineData("drucker", 9143)]
    [InlineData("drucker:9100", 9100)]
    [InlineData("[fe80::1]:9200", 9200)]
    public void TLS_Standardport(string address, int port) => Assert.Equal(port, TlsTransport.ParseAddress(address)!.Value.Port);

    [Fact]
    public void Fingerabdruck_einheitlich()
    {
        var text = string.Join(":", Enumerable.Range(0, 32).Select(i => i.ToString("x2", System.Globalization.CultureInfo.InvariantCulture)));
        Assert.Equal(64, TlsTransport.NormalizeFingerprint(text)!.Length);
        Assert.Null(TlsTransport.NormalizeFingerprint("abc"));
    }

    private static X509Certificate2 SelfSigned()
    {
        using var key = RSA.Create(2048);
        var request = new CertificateRequest("CN=plakette-test", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var created = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
        return X509CertificateLoader.LoadPkcs12(created.Export(X509ContentType.Pfx), null);
    }

    // ================= Sperrliste, Gruppen =================

    [Fact]
    public async Task Gesperrte_und_nicht_erlaubte_Drucker()
    {
        using var temp = new TestSupport.TempFolder();
        var printer = new PrinterDefinition("f", "Lager 1", PrinterKind.File, temp.File("a.zpl"));
        var blocked = await new PrintService(Clock) { Restrictions = () => new PrinterRestrictions([], ["lager*"]) }.PrintAsync(Job(), printer, CancellationToken.None);
        Assert.False(blocked.Success);
        Assert.False(File.Exists(printer.Address));
        var allowed = new PrintService(Clock) { Restrictions = () => new PrinterRestrictions(["Büro ?"], []) };
        Assert.False((await allowed.PrintAsync(Job(), printer, CancellationToken.None)).Success);
        Assert.True((await allowed.PrintAsync(Job(), printer with { Name = "Büro 2" }, CancellationToken.None)).Success);
        Assert.True(PrinterRestrictions.Matches("*ZPL*", "Etikett ZPL 203"));
        Assert.False(PrinterRestrictions.Matches("a?c", "abbc"));
    }

    [Fact]
    public async Task Gruppe_nimmt_den_naechsten_Drucker_wenn_einer_nicht_geht()
    {
        using var temp = new TestSupport.TempFolder();
        var broken = new PrinterDefinition("a", "Weg", PrinterKind.File, temp.File("fehlt", "x.zpl"));
        var file = new PrinterDefinition("b", "Datei", PrinterKind.File, temp.File("b.zpl"));
        var other = new PrinterDefinition("c", "Datei 2", PrinterKind.File, temp.File("c.zpl"));
        var group = new PrinterDefinition("g", "Gruppe", PrinterKind.Group, "") { Members = ["a", "b"] };
        var robin = new PrinterDefinition("r", "Reihum", PrinterKind.Group, "") { Members = ["b", "c"], GroupMode = PrinterGroupMode.RoundRobin };
        var service = new PrintService(Clock) { Directory = () => [broken, file, other, group, robin] };
        {
            var result = await service.PrintAsync(Job(), group, CancellationToken.None);
            Assert.True(result.Success, result.Message);
            Assert.True(File.Exists(file.Address));
            File.Delete(file.Address);
            await service.PrintAsync(Job(), robin, CancellationToken.None);
            await service.PrintAsync(Job(), robin, CancellationToken.None);
            Assert.True(File.Exists(file.Address) && File.Exists(other.Address));

            // Ein Fehler in den Daten hilft kein anderer Drucker: sofort gemeldet
            var bad = Doc();
            bad.Items.Add(new TextItem { Id = "t", Content = "{Fehlt}" });
            Assert.False((await service.PrintAsync(Job(bad), group, CancellationToken.None)).Success);
            var empty = await service.PrintAsync(Job(), group with { Members = [] }, CancellationToken.None);
            Assert.False(empty.Success);
        }
    }

    // ================= Abfrage ZPL =================

    [Fact]
    public async Task ZPL_Drucker_meldet_Kennung_Zustand_und_Schriften()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var server = Task.Run(async () =>
        {
            for (int i = 0; i < 3; i++)
            {
                using var client = await listener.AcceptTcpClientAsync();
                var stream = client.GetStream();
                var buffer = new byte[256];
                int n = await stream.ReadAsync(buffer);
                string request = Encoding.ASCII.GetString(buffer, 0, n);
                string answer = request switch
                {
                    "~HI" => "\u0002ZT410-203dpi,V75.19.15Z,8,8192KB\u0003\r\n",
                    "~HS" => "\u0002030,0,0,1245,000,0,0,0,000,0,0,0\u0003\r\n\u0002001,0,1,0,1,2,6,0,00000000,1,000\u0003\r\n\u00021234,0\u0003\r\n",
                    _ => "- DIR R:*.*\r\n-1000 bytes free R:RAM\r\n- DIR E:*.*\r\n* E:ARIAL.TTF  123456\r\n*E:SWISS.FNT 100\r\n-2000 bytes free E:FLASH\r\n-0 bytes free B:\r\n-0 bytes free A:\r\n",
                };
                await stream.WriteAsync(Encoding.ASCII.GetBytes(answer));
            }
        });
        var printer = new PrinterDefinition("n", "Netz", PrinterKind.Network, $"127.0.0.1:{port}");
        var report = await PrinterQuery.QueryAsync(printer, CancellationToken.None);
        await server.WaitAsync(TimeSpan.FromSeconds(20));
        Assert.True(report.IsZpl);
        Assert.Equal(new ZplIdentity("ZT410-203dpi", "V75.19.15Z", 203, "8192KB"), report.Identity);
        Assert.Equal(1245, report.Status!.LabelLengthDots);
        Assert.True(report.Status.HeadUp);
        Assert.False(report.Status.Ready);
        Assert.True(report.Status.ThermalTransfer);
        Assert.Equal(["E:ARIAL.TTF", "E:SWISS.FNT"], report.Fonts);
    }

    [Fact]
    public async Task Abfrage_nur_fuer_Netzwerkdrucker() =>
        await Assert.ThrowsAsync<IOException>(() => PrinterQuery.QueryAsync(new PrinterDefinition("s", "S", PrinterKind.System, "Q"), CancellationToken.None));

    // ================= Suche =================

    [Fact]
    public async Task Suche_findet_offenen_Port_und_erkennt_ZPL()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        using var stop = new CancellationTokenSource();
        var server = Task.Run(async () =>
        {
            while (!stop.IsCancellationRequested)
            {
                TcpClient client;
                try { client = await listener.AcceptTcpClientAsync(stop.Token); }
                catch (OperationCanceledException) { break; }
                using (client)
                {
                    var stream = client.GetStream();
                    var buffer = new byte[64];
                    try
                    {
                        using var read = new CancellationTokenSource(TimeSpan.FromMilliseconds(300));
                        int n = await stream.ReadAsync(buffer, read.Token);
                        if (n > 0) await stream.WriteAsync(Encoding.ASCII.GetBytes("\u0002TEST-PRINTER,V1,8,4096KB\u0003"));
                    }
                    catch (Exception ex) when (ex is OperationCanceledException or IOException)
                    {
                    }
                }
            }
        });
        // Spezifikation 0.3 §7 C6 (SEC-043): ~HI ohne Beleg auf ZPL nur noch ausdrücklich an alle Geräte
        var found = await PrinterDiscovery.DiscoverAsync(new DiscoveryOptions { Addresses = [IPAddress.Loopback], Port = port, QueryZplAll = true }, null, CancellationToken.None);
        stop.Cancel();
        listener.Stop();
        var printer = Assert.Single(found);
        Assert.Equal("127.0.0.1", printer.Host);
        Assert.Equal("TEST-PRINTER", printer.Model);
        Assert.True(printer.Sources.HasFlag(DiscoverySource.Port) && printer.Sources.HasFlag(DiscoverySource.Zpl));
        Assert.Equal($"127.0.0.1:{port}", printer.Address);
    }

    [Fact]
    public void Netz_wird_ohne_Netz_und_Broadcast_durchsucht()
    {
        var hosts = PrinterDiscovery.Hosts(IPAddress.Parse("192.168.10.77"), 24, 1024).ToList();
        Assert.Equal(254, hosts.Count);
        Assert.Equal("192.168.10.1", hosts[0].ToString());
        Assert.Equal("192.168.10.254", hosts[^1].ToString());
        Assert.Equal(1024, PrinterDiscovery.Hosts(IPAddress.Parse("10.1.2.3"), 16, 1024).Count());
    }

    [Fact]
    public void mDNS_Anfrage_und_Antwort()
    {
        var query = MdnsQuery.BuildQuery(MdnsQuery.Services);
        Assert.Equal(3, query[5]);
        var answer = DnsAnswer();
        var records = MdnsQuery.Parse(answer);
        var printer = Assert.Single(MdnsQuery.Printers(records));
        Assert.Equal(("192.168.1.50", 9100, "Etikett-1", "Labeler 4"), (printer.Host, printer.Port, printer.Name!, printer.Model!));
        Assert.Empty(MdnsQuery.Parse([1, 2, 3]));
    }

    /// <summary>Antwort mit PTR, SRV, TXT und A (ohne Komprimierung, außer im PTR-Ziel).</summary>
    private static byte[] DnsAnswer()
    {
        var bytes = new List<byte> { 0, 0, 0x84, 0, 0, 0, 0, 4, 0, 0, 0, 0 };
        void Name(string name)
        {
            foreach (var label in name.Split('.'))
            {
                bytes.Add((byte)label.Length);
                bytes.AddRange(Encoding.ASCII.GetBytes(label));
            }
            bytes.Add(0);
        }
        void Record(string name, int type, byte[] data)
        {
            Name(name);
            bytes.AddRange([0, (byte)type, 0, 1, 0, 0, 0, 120, (byte)(data.Length >> 8), (byte)data.Length]);
            bytes.AddRange(data);
        }
        static byte[] Encoded(string name)
        {
            var list = new List<byte>();
            foreach (var label in name.Split('.'))
            {
                list.Add((byte)label.Length);
                list.AddRange(Encoding.ASCII.GetBytes(label));
            }
            list.Add(0);
            return list.ToArray();
        }
        Record("_pdl-datastream._tcp.local", 12, Encoded("Etikett-1._pdl-datastream._tcp.local"));
        Record("Etikett-1._pdl-datastream._tcp.local", 33, [0, 0, 0, 0, 0x23, 0x8C, .. Encoded("drucker1.local")]);
        Record("Etikett-1._pdl-datastream._tcp.local", 16, [.. new byte[] { 12 }, .. Encoding.ASCII.GetBytes("ty=Labeler 4")]);
        Record("drucker1.local", 1, [192, 168, 1, 50]);
        return bytes.ToArray();
    }

    [Fact]
    public async Task SNMP_Name_und_Beschreibung()
    {
        var request = SnmpQuery.BuildGet("public", 42, [SnmpQuery.SysDescr]);
        Assert.Equal(0x30, request[0]);
        using var udp = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        int port = ((IPEndPoint)udp.Client.LocalEndPoint!).Port;
        var server = Task.Run(async () =>
        {
            var incoming = await udp.ReceiveAsync();
            var id = ReadRequestId(incoming.Buffer);
            await udp.SendAsync(Response(id), incoming.RemoteEndPoint);
        });
        var answer = await SnmpQuery.GetAsync(new IPEndPoint(IPAddress.Loopback, port), "public", [SnmpQuery.SysDescr, SnmpQuery.SysName], TimeSpan.FromSeconds(5), CancellationToken.None);
        await server.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal("Etikettendrucker 203 dpi", answer[SnmpQuery.SysDescr]);
        Assert.Equal("LAGER-1", answer[SnmpQuery.SysName]);
        Assert.Null(SnmpQuery.ParseResponse([0x30, 0x01], 1));
    }

    private static int ReadRequestId(byte[] request)
    {
        // 30 L 02 01 00 04 n community A0 L 02 n id
        int at = 2;
        at += 3;
        at += 2 + request[at + 1];
        at += 2;
        int length = request[at + 1];
        int id = 0;
        for (int i = 0; i < length; i++) id = id << 8 | request[at + 2 + i];
        return id;
    }

    private static byte[] Response(int id)
    {
        static byte[] Tlv(byte tag, params byte[][] parts)
        {
            var value = parts.SelectMany(p => p).ToArray();
            return [tag, (byte)value.Length, .. value];
        }
        static byte[] Oid(params byte[] parts) => Tlv(0x06, parts);
        byte[] idBytes = [(byte)(id >> 24), (byte)(id >> 16), (byte)(id >> 8), (byte)id];
        var binding1 = Tlv(0x30, Oid(0x2B, 6, 1, 2, 1, 1, 1, 0), Tlv(0x04, Encoding.UTF8.GetBytes("Etikettendrucker 203 dpi")));
        var binding2 = Tlv(0x30, Oid(0x2B, 6, 1, 2, 1, 1, 5, 0), Tlv(0x04, Encoding.UTF8.GetBytes("LAGER-1")));
        var pdu = Tlv(0xA2, Tlv(0x02, idBytes), Tlv(0x02, [0]), Tlv(0x02, [0]), Tlv(0x30, binding1, binding2));
        return Tlv(0x30, Tlv(0x02, [0]), Tlv(0x04, Encoding.ASCII.GetBytes("public")), pdu);
    }

    // ================= Profile =================

    [Fact]
    public void Profilkatalog_ohne_Herstellerdateien()
    {
        Assert.Equal(PrinterProfiles.All.Count, PrinterProfiles.All.Select(p => p.Id).Distinct().Count());
        // Spezifikation 0.3 §7 C1 Nr. 10: ein Profil je umgesetzter Sprache (noch nicht gedruckte Sprachen haben noch keins)
        foreach (var language in Plakette.Core.Printing.Languages.PrinterLanguages.All)
            Assert.Contains(PrinterProfiles.All, p => p.Language == language);
        Assert.Equal(2, PrinterProfiles.InterfaceVersion);
        foreach (var profile in PrinterProfiles.All)
        {
            Assert.NotEqual(profile.Id, profile.DisplayName);
            Assert.All(profile.Fonts, f => Assert.False(string.IsNullOrWhiteSpace(f.Description)));
        }
        var zpl = PrinterProfiles.Find("zpl-4in")!;
        Assert.True(zpl.Query && zpl.PrinterCounters && zpl.CompressedGraphics && zpl.UnlimitedPrint);
        Assert.Equal(90, zpl.RotationStep);
        Assert.Equal("0", zpl.DefaultFont);
        var raster = PrinterProfiles.Find("raster")!;
        Assert.True(raster.Duplex && raster.FullColor);
        var tspl = new PrinterDefinition("t", "T", PrinterKind.Network, "h") { Language = PrinterLanguage.Tspl, ProfileId = "zpl-4in" };
        Assert.Equal("tspl", PrinterProfiles.For(tspl).Id);
    }

    [Theory]
    [InlineData("ZDesigner ZD420-203dpi ZPL", PrinterLanguage.Zpl)]
    [InlineData("Label printer EPL", PrinterLanguage.Epl2)]
    [InlineData("Mobile CPCL", PrinterLanguage.Cpcl)]
    [InlineData("Generic / Text Only", PrinterLanguage.Zpl)]
    [InlineData("Office Laser PCL6", PrinterLanguage.Raster)]
    [InlineData(null, PrinterLanguage.Raster)]
    public void Druckweg_nach_dem_Treiber(string? driver, PrinterLanguage expected) => Assert.Equal(expected, PrinterProfiles.SuggestLanguage(driver));

    // ================= NFC =================

    [Theory]
    [InlineData(NdefRecordKind.Uri, "")]
    [InlineData(NdefRecordKind.Text, "")]
    [InlineData(NdefRecordKind.Custom, "")]
    [InlineData(NdefRecordKind.BluetoothHandover, "")]
    public void NFC_Pflichtangaben_fehlen(NdefRecordKind kind, string value)
    {
        var record = new NdefRecord { Kind = kind, Uri = value, Text = value, Language = "de", Payload = value, DeviceAddress = value };
        Assert.NotNull(NfcError(record));
    }

    [Fact]
    public void NFC_Sprachcodes_und_Klassen()
    {
        Assert.NotNull(NfcError(new NdefRecord { Kind = NdefRecordKind.Text, Text = "Hallo" }));
        Assert.NotNull(NfcError(new NdefRecord { Kind = NdefRecordKind.Text, Text = "Hallo", Language = "dé" }));
        Assert.Null(NfcError(new NdefRecord { Kind = NdefRecordKind.Text, Text = "Hallo", Language = "de-CH" }));
        Assert.NotNull(NfcError(new NdefRecord
        {
            Kind = NdefRecordKind.SmartPoster, Uri = "https://a.b",
            Titles = [new NdefTitle { Language = "de", Text = "A" }, new NdefTitle { Language = "DE", Text = "B" }],
        }));
        Assert.NotNull(NfcError(new NdefRecord { Kind = NdefRecordKind.BluetoothHandover, DeviceAddress = "00:11:22:33:44:55", DeviceClass = "0102" }));
        Assert.NotNull(NfcError(new NdefRecord { Kind = NdefRecordKind.BluetoothHandover, DeviceAddress = "00:11:22:33:44:55", ServiceClasses = "123" }));
    }

    private static string? NfcError(NdefRecord record)
    {
        var doc = new LabelDocument();
        doc.PrimaryLabel.Functions.Add(new NfcFunction { Name = "Ndef", Records = [record] });
        doc.Items.Add(new TextItem { Id = "t", Content = "{Ndef}" });
        var engine = LabelDataEngine.ForJob(Job(doc), Clock);
        return engine.Validate(1).FirstOrDefault()?.Message;
    }

    private sealed class FixedClock : IClock
    {
        public DateTimeOffset Now => new(2026, 11, 28, 12, 0, 0, TimeSpan.FromHours(1));
    }
}
