// SPDX-License-Identifier: MIT
using System.Text.RegularExpressions;
using Plakette.Core.Data;
using Plakette.Core.Model;
using Plakette.Core.Printing;
using Plakette.Core.Printing.Jobs;
using Plakette.Core.Zpl;

namespace Plakette.Tests.Zpl;

/// <summary>B10: Store/Recall, RFID (Schreiben, Sperren, Read &amp; Print), EPC-Kodierung, Grafik-Kompression.</summary>
public sealed class B10StoreRfidTests
{
    private static readonly IClock Clock = new FixedClock(new DateTimeOffset(2026, 11, 28, 10, 0, 0, TimeSpan.FromHours(1)));

    private static LabelDocument Doc(params LabelItem[] items)
    {
        var doc = new LabelDocument { Items = [.. items] };
        doc.Setup.WidthMm = 50;
        doc.Setup.HeightMm = 25;
        return doc;
    }

    private static string Job(LabelDocument doc, int quantity = 1, int copies = 1, JobSettings? settings = null, Dictionary<string, string>? prompts = null) =>
        ZplWriter.WriteJob(new PrintJob(doc, quantity, copies, prompts ?? new Dictionary<string, string>(), new Dictionary<string, long>()) { Settings = settings }, Clock);

    private static int Count(string text, string part) => Regex.Matches(text, Regex.Escape(part)).Count;

    private static LabelDocument Versand()
    {
        var doc = Doc(
            new TextItem { Id = "fest", Content = "Versand", X = 2, Y = 2, FontHeightMm = 3 },
            new TextItem { Id = "name", Content = "{Name}", X = 2, Y = 8, FontHeightMm = 3 },
            new BarcodeItem { Id = "code", Content = "{Nr}", X = 2, Y = 14, HeightMm = 6 });
        doc.PrimaryLabel.Name = "Versand 1";
        doc.Variables.Add(new PromptVariable { Name = "Name", DefaultValue = "Muster" });
        doc.Variables.Add(new PromptVariable { Name = "Nr", DefaultValue = "123" });
        return doc;
    }

    // ================= Store/Recall =================

    [Fact]
    public void Golden_Store_legt_das_Format_mit_nummerierten_Feldern_ab()
    {
        var zpl = Job(Versand(), settings: new JobSettings { Store = StoreMode.Store, Storage = PrinterStorage.Flash });
        GoldenFiles.AssertMatches("b10_store", zpl);
        Assert.Contains("^XA\n^DFE:VERSAND_1.ZPL^FS\n", zpl, StringComparison.Ordinal);
        Assert.Contains("^FDVersand^FS", zpl, StringComparison.Ordinal);
        // Je variables Objekt zehn Nummern: Name 1, Barcode 11 (Striche) und 12 (Klarschrift)
        Assert.Contains("^FN1^FS", zpl, StringComparison.Ordinal);
        Assert.Contains("^FN11^FS", zpl, StringComparison.Ordinal);
        Assert.Contains("^FN12^FS", zpl, StringComparison.Ordinal);
        Assert.DoesNotContain("^PQ", zpl, StringComparison.Ordinal);
        Assert.DoesNotContain("Muster", zpl, StringComparison.Ordinal);
    }

    [Fact]
    public void Golden_Recall_sendet_nur_Werte_und_Menge()
    {
        var doc = Versand();
        doc.Setup.Print.Recall = new RecallSettings { Storage = PrinterStorage.Flash, Name = "VERSAND" };
        var zpl = Job(doc, 2, 3, prompts: new Dictionary<string, string> { ["Name"] = "Meier", ["Nr"] = "456" });
        GoldenFiles.AssertMatches("b10_recall", zpl);
        Assert.StartsWith("^XA\n^XFE:VERSAND.ZPL^FS\n", zpl, StringComparison.Ordinal);
        Assert.Contains("^FN1^FH\\^FDMeier^FS", zpl, StringComparison.Ordinal);
        Assert.DoesNotContain("^FO", zpl, StringComparison.Ordinal);
        Assert.Contains("^PQ6,0,1,Y", zpl, StringComparison.Ordinal);
    }

    [Fact]
    public void Recall_mit_eigenem_Speicherort_fuer_den_Abruf()
    {
        var doc = Versand();
        doc.Setup.Print.Recall = new RecallSettings { Storage = PrinterStorage.Flash, Name = "V", RecallStorage = PrinterStorage.Card };
        Assert.StartsWith("^XA\n^XFB:V.ZPL^FS\n", Job(doc), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("zu-lang-fuer-den-drucker")]
    [InlineData("Ä")]
    public void Store_mit_ungueltigem_Namen_ist_ein_Fehler(string name)
    {
        var ex = Assert.Throws<ZplException>(() => Job(Versand(), settings: new JobSettings { Store = StoreMode.Store, FormatName = name }));
        Assert.Contains("Formatname", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Store_mit_variabler_Grafik_ist_ein_Fehler_oder_wird_eingefroren()
    {
        var doc = Versand();
        doc.Items.Add(new TextItem { Id = "gr", Content = "{Name}", Font = TextFont.Graphic, FontFamily = "DejaVu Sans", X = 25, Y = 2, FontHeightMm = 3 });
        var settings = new JobSettings { Store = StoreMode.Store };
        var ex = Assert.Throws<ZplException>(() => Job(doc, settings: settings));
        Assert.Equal("gr", Assert.Single(ex.Errors).ItemId);
        doc.Setup.Print.Recall = new RecallSettings { InternalElementsOnly = false };
        Assert.Contains("^GFA", Job(doc, settings: settings), StringComparison.Ordinal);
    }

    [Fact]
    public void Store_mit_Bedingung_oder_Layout_ist_ein_Fehler()
    {
        var doc = Versand();
        doc.Items[1].Condition = new LabelCondition { Left = "{Nr}", Operator = ConditionOperator.NotEmpty };
        Assert.Throws<ZplException>(() => Job(doc, settings: new JobSettings { Store = StoreMode.Store }));
        var layout = Versand();
        layout.Setup.Layout.Columns = 2;
        Assert.Throws<ZplException>(() => Job(layout, settings: new JobSettings { Store = StoreMode.Store }));
    }

    [Fact]
    public void Store_mit_Kommentaren_und_abgelegten_Grafiken()
    {
        var doc = Versand();
        doc.Items.Add(new EllipseItem { Id = "e", X = 30, Y = 2, WidthMm = 10, HeightMm = 6, OutlineStyle = LineStyle.Dashed });
        doc.Setup.Print.Recall = new RecallSettings { Comments = true, StoreGraphics = true, Storage = PrinterStorage.Ram, Name = "V" };
        var zpl = Job(doc, settings: new JobSettings { Store = StoreMode.Store });
        Assert.Contains("^FXName^FS", zpl, StringComparison.Ordinal);
        Assert.StartsWith("~DGR:P", zpl, StringComparison.Ordinal);
        Assert.Contains("^XGR:P", zpl, StringComparison.Ordinal);
        Assert.DoesNotContain("^GFA", zpl, StringComparison.Ordinal);
    }

    [Fact]
    public void Formatname_aus_dem_Etikettnamen()
    {
        Assert.Equal("VERSAND_1", ZplWriter.SuggestFormatName("Versand 1"));
        Assert.Equal("LABEL", ZplWriter.SuggestFormatName("äöü"));
        Assert.True(ZplWriter.IsValidFormatName("A-1_B"));
        Assert.False(ZplWriter.IsValidFormatName("a"));
    }

    // ================= RFID =================

    [Fact]
    public void Golden_RFID_mit_Einrichtung_Feldern_Passwoertern_und_Sperren()
    {
        var rfid = new RfidTagItem
        {
            Id = "r", TagType = "Gen 2", ProgramPositionMm = 12, VoidLengthMm = 10, MaxBadTags = 3, ErrorHandling = RfidErrorHandling.Pause,
            ReadPower = 18, WritePower = 25, Antenna = "A4", Retries = 2,
            AccessPassword = "{Pin}", KillPassword = "12345678",
            Fields =
            [
                new RfidDataField { Bank = RfidBank.Epc, DataType = RfidDataType.Epc, Data = "{Epc}", EpcHeader = "30", Lock = RfidLockAction.Lock },
                new RfidDataField { Bank = RfidBank.User, DataType = RfidDataType.Ascii, StartBlock = 1, Data = "Lot {Pin}", Lock = RfidLockAction.PermanentLock, LockBlocks = "0-3,6" },
                new RfidDataField { Bank = RfidBank.Reserved, Data = "", Lock = RfidLockAction.PermanentLock },
            ],
        };
        var doc = Doc(rfid, new TextItem { Id = "t", Content = "{Epc}", X = 2, Y = 2, FontHeightMm = 2.5 });
        doc.Variables.Add(new PromptVariable { Name = "Pin", DefaultValue = "ABCD" });
        doc.PrimaryLabel.Functions.Add(new EpcFunction
        {
            Name = "Epc", Scheme = EpcScheme.Sgtin96, Filter = 3,
            Fields = new(StringComparer.Ordinal) { ["companyPrefix"] = "0614141", ["itemReference"] = "812345", ["serial"] = "6789" },
        });
        var zpl = Job(doc);
        GoldenFiles.AssertMatches("b10_rfid", zpl);
        Assert.Contains("^RS8,F12,80,3,P\n", zpl, StringComparison.Ordinal);
        Assert.Contains("^RW18,25,A4\n", zpl, StringComparison.Ordinal);
        Assert.Contains("^RR2\n", zpl, StringComparison.Ordinal);
        // Ganzer EPC mit 96 Bit über die Bank „E“ (ZPL-010)
        Assert.Contains("^RFW,H,,,E^FD3074257BF7194E4000001A85^FS", zpl, StringComparison.Ordinal);
        Assert.Contains("^RFW,H,1,8,3^FD4C6F742041424344^FS", zpl, StringComparison.Ordinal);
        Assert.Contains("^RFW,H,P^FD41424344,12345678^FS", zpl, StringComparison.Ordinal);
        Assert.Contains("^RLB,0,4^FS\n^RLB,6,1^FS\n^RLM,P,P,L^FS", zpl, StringComparison.Ordinal);
    }

    [Fact]
    public void RFID_ohne_Schreiben_sendet_nur_die_Einrichtung()
    {
        var doc = Doc(new RfidTagItem { Id = "r", WriteEnabled = false, Retries = 1, Fields = [new RfidDataField { Data = "3000" }] });
        var zpl = Job(doc);
        Assert.Contains("^RR1\n", zpl, StringComparison.Ordinal);
        Assert.DoesNotContain("^RFW", zpl, StringComparison.Ordinal);
    }

    public static TheoryData<RfidTagItem, string> RfidErrors() => new()
    {
        { new RfidTagItem { Id = "r", Fields = [new RfidDataField { Data = "3000", Lock = RfidLockAction.Lock }] }, "Zugangspasswort" },
        { new RfidTagItem { Id = "r", Fields = [new RfidDataField { Bank = RfidBank.Tid, Data = "3000" }] }, "nur lesbar" },
        { new RfidTagItem { Id = "r", Fields = [new RfidDataField { Bank = RfidBank.Gid, Data = "3000" }] }, "Gen-2" },
        { new RfidTagItem { Id = "r", Fields = [new RfidDataField { Data = "30G0" }] }, "kein Hex" },
        { new RfidTagItem { Id = "r", Fields = [new RfidDataField { Data = "300011" }] }, "ganze Wörter" },
        { new RfidTagItem { Id = "r", Fields = [new RfidDataField { Data = "3000", EpcHeader = "35" }] }, "Header" },
        { new RfidTagItem { Id = "r", TagType = "ISO 15693", Fields = [new RfidDataField { Data = "3000" }] }, "Tag-Typ" },
        { new RfidTagItem { Id = "r", MaxBadTags = 11, Fields = [new RfidDataField { Data = "3000" }] }, "1 bis 10" },
        { new RfidTagItem { Id = "r", VerifyWrite = true, Fields = [new RfidDataField { Data = "3000" }] }, "verifyWrite" },
        { new RfidTagItem { Id = "r", PowerLevel = RfidPowerLevel.Half, Fields = [new RfidDataField { Data = "3000" }] }, "powerLevel" },
        { new RfidTagItem { Id = "r", AccessPassword = "12x", Fields = [new RfidDataField { Data = "3000" }] }, "RFID-Passwort" },
        { new RfidTagItem { Id = "r", Fields = [new RfidDataField { Bank = RfidBank.Epc, Data = "3000", Lock = RfidLockAction.PermanentLock, LockBlocks = "1" }] }, "Nutzdaten" },
    };

    [Theory]
    [MemberData(nameof(RfidErrors))]
    public void RFID_Fehler_stehen_am_Objekt(RfidTagItem rfid, string part)
    {
        var ex = Assert.Throws<ZplException>(() => Job(Doc(rfid)));
        var error = Assert.Single(ex.Errors);
        Assert.Equal("r", error.ItemId);
        Assert.Contains(part, error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(RfidDataType.Hex, "30 00", "3000")]
    [InlineData(RfidDataType.Numeric, "255", "00FF")]
    [InlineData(RfidDataType.BinaryLittleEndian, "4660", "3412")]
    [InlineData(RfidDataType.BinaryBigEndian, "4660", "1234")]
    [InlineData(RfidDataType.StringLeft, "A", "4100")]
    [InlineData(RfidDataType.StringRight, "A", "0041")]
    [InlineData(RfidDataType.WideStringLeft, "A", "0041")]
    [InlineData(RfidDataType.Block, "ABCD", "ABCD")]
    public void RFID_Datentypen_als_Hex(RfidDataType type, string value, string hex) => Assert.Equal(hex, ZplWriter.RfidHex(type, value));

    [Theory]
    [InlineData("1234ABCD", "1234ABCD")]
    [InlineData("255", "000000FF")]
    [InlineData("pass", "70617373")]
    public void RFID_Passwoerter(string value, string hex) => Assert.Equal(hex, ZplWriter.RfidPassword(value));

    [Fact]
    public void Golden_Read_and_Print_liest_den_Tag_in_ein_Feld()
    {
        var doc = Doc(
            new TextItem { Id = "tid", Content = "", X = 2, Y = 2, FontHeightMm = 3, ReadFromTag = new RfidReadSource { Source = RfidReadSourceKind.TagId } },
            new TextItem { Id = "user", Content = "", X = 2, Y = 8, FontHeightMm = 3, ReadFromTag = new RfidReadSource { Source = RfidReadSourceKind.User, Format = RfidReadFormat.Ascii, Start = 2, Length = 4 } },
            new BarcodeItem { Id = "epc", Content = "", X = 2, Y = 14, HeightMm = 5, ReadFromTag = new RfidReadSource { Preview = "3074257BF7194E40" } });
        var zpl = Job(doc);
        GoldenFiles.AssertMatches("b10_read_print", zpl);
        Assert.Contains("^RFR,H,0,8,2^FN9001^FS", zpl, StringComparison.Ordinal);
        Assert.Contains("^RFR,A,1,4,3^FN9002^FS", zpl, StringComparison.Ordinal);
        Assert.Contains("^RFR,H,,,E^FN9003^FS", zpl, StringComparison.Ordinal);
        Assert.DoesNotContain("????", zpl, StringComparison.Ordinal);
        Assert.Equal("????????????????", Core.Rendering.LabelRenderer.ReadPreview(new RfidReadSource { Source = RfidReadSourceKind.TagId }));
    }

    [Fact]
    public void Read_and_Print_als_Grafik_oder_numerisch_ist_ein_Fehler()
    {
        var graphic = Doc(new TextItem { Id = "g", Font = TextFont.Graphic, FontFamily = "DejaVu Sans", FontHeightMm = 3, ReadFromTag = new RfidReadSource() });
        Assert.Contains("Druckerelement", Assert.Throws<ZplException>(() => Job(graphic)).Message, StringComparison.Ordinal);
        var numeric = Doc(new TextItem { Id = "n", FontHeightMm = 3, ReadFromTag = new RfidReadSource { Format = RfidReadFormat.Numeric } });
        Assert.Throws<ZplException>(() => Job(numeric));
    }

    [Fact]
    public void RFID_Vorschub_ohne_Druck_laesst_die_Felder_weg()
    {
        var doc = Doc(new RfidTagItem { Id = "r", FeedWithoutPrint = true, Fields = [new RfidDataField { Data = "3000" }] },
            new TextItem { Id = "t", Content = "nicht drucken", FontHeightMm = 3 });
        var zpl = Job(doc);
        Assert.Contains("^RFW", zpl, StringComparison.Ordinal);
        Assert.DoesNotContain("nicht drucken", zpl, StringComparison.Ordinal);
    }

    [Fact]
    public void NFC_bleibt_noch_nicht_gedruckt()
    {
        var ex = Assert.Throws<ZplException>(() => Job(Doc(new NfcTagItem { Id = "n", Data = "D1" })));
        Assert.Equal("n", Assert.Single(ex.Errors).ItemId);
    }

    // ================= EPC =================

    [Theory]
    [InlineData(EpcScheme.Sgtin96, 3, "companyPrefix=0614141;itemReference=812345;serial=6789", "3074257BF7194E4000001A85")]
    [InlineData(EpcScheme.Sgtin96, 3, "gtin=80614141123458;companyPrefixLength=7;serial=6789", "3074257BF7194E4000001A85")]
    [InlineData(EpcScheme.Sgtin96Ean13, 1, "gtin=4006381333931;companyPrefixLength=7;serial=1", "3034F487B4209C4000000001")]
    public void EPC_SGTIN_96_nach_dem_Tag_Data_Standard(EpcScheme scheme, int filter, string fields, string hex) =>
        Assert.Equal(hex, EpcEncoder.Encode(scheme, filter, Fields(fields)));

    [Theory]
    [InlineData(EpcScheme.Sscc96, "companyPrefix=0614141;serialReference=1234567890", 24)]
    [InlineData(EpcScheme.Sgln96, "companyPrefix=0614141;locationReference=12345;extension=400", 24)]
    [InlineData(EpcScheme.Sgln195, "companyPrefix=0614141;locationReference=12345;extension=A1", 52)]
    [InlineData(EpcScheme.Grai96, "companyPrefix=0614141;assetType=12345;serial=5678", 24)]
    [InlineData(EpcScheme.Grai170, "companyPrefix=0614141;assetType=12345;serial=ab-1", 44)]
    [InlineData(EpcScheme.Giai96, "companyPrefix=0614141;assetReference=5678", 24)]
    [InlineData(EpcScheme.Giai202, "companyPrefix=0614141;assetReference=X-1", 52)]
    [InlineData(EpcScheme.Gsrn96, "companyPrefix=0614141;serviceReference=1234567890", 24)]
    [InlineData(EpcScheme.Gdti96, "companyPrefix=0614141;documentType=12345;serial=678", 24)]
    [InlineData(EpcScheme.Gdti113, "companyPrefix=0614141;documentType=12345;serial=00678", 32)]
    [InlineData(EpcScheme.Gid96, "generalManager=95100000;objectClass=12345;serial=400", 24)]
    [InlineData(EpcScheme.Dod96, "cageCode=2S194;serial=12345", 24)]
    [InlineData(EpcScheme.AdiVar, "cageCode=2S194;partNumber=12345;serial=AB-1", 32)]
    [InlineData(EpcScheme.Sgtin198, "companyPrefix=0614141;itemReference=812345;serial=32a/b", 52)]
    public void EPC_Schemas_haben_ihre_Laenge(EpcScheme scheme, string fields, int hexLength)
    {
        string hex = EpcEncoder.Encode(scheme, 1, Fields(fields));
        Assert.Equal(hexLength, hex.Length);
        Assert.Matches("^[0-9A-F]+$", hex);
    }

    [Fact]
    public void EPC_SSCC_96_traegt_Header_Filter_Partition_und_Felder()
    {
        string hex = EpcEncoder.Encode(EpcScheme.Sscc96, 3, Fields("companyPrefix=0614141;serialReference=1234567890"));
        var bits = string.Concat(Convert.FromHexString(hex).Select(b => Convert.ToString(b, 2).PadLeft(8, '0')));
        Assert.Equal(0x31, Convert.ToInt32(bits[..8], 2));
        Assert.Equal(3, Convert.ToInt32(bits[8..11], 2));
        Assert.Equal(5, Convert.ToInt32(bits[11..14], 2));
        Assert.Equal(614141L, Convert.ToInt64(bits[14..38], 2));
        Assert.Equal(1234567890L, Convert.ToInt64(bits[38..72], 2));
    }

    [Theory]
    [InlineData(EpcScheme.Sgtin64, "companyPrefix=0614141;itemReference=812345;serial=1", "64-Bit")]
    [InlineData(EpcScheme.Sgtin96, "companyPrefix=0614141;itemReference=81234;serial=1", "Referenz")]
    [InlineData(EpcScheme.Sgtin96, "companyPrefix=0614141;itemReference=812345;serial=0123", "ungültigen")]
    [InlineData(EpcScheme.Sgtin96, "itemReference=812345;serial=1", "fehlt")]
    [InlineData(EpcScheme.Sgtin198, "companyPrefix=0614141;itemReference=812345;serial=ä", "Zeichen")]
    public void EPC_Fehler_sind_uebersetzt(EpcScheme scheme, string fields, string part)
    {
        var ex = Assert.Throws<FormatException>(() => EpcEncoder.Encode(scheme, 1, Fields(fields)));
        Assert.Contains(part, ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void EPC_Funktion_ist_eine_ausgewertete_Datenquelle()
    {
        var doc = Doc(new TextItem { Id = "t", Content = "{Epc}", FontHeightMm = 3 });
        doc.Variables.Add(new PromptVariable { Name = "S", DefaultValue = "6789" });
        doc.PrimaryLabel.Functions.Add(new EpcFunction { Name = "Epc", Filter = 3, Fields = new(StringComparer.Ordinal) { ["companyPrefix"] = "0614141", ["itemReference"] = "812345", ["serial"] = "{S}" } });
        var engine = new LabelDataEngine(doc, new Dictionary<string, string>(), new Dictionary<string, long>(), Clock);
        Assert.Empty(engine.Validate());
        Assert.Equal("3074257BF7194E4000001A85", engine.Resolve(0).Values["Epc"]);
    }

    private static Dictionary<string, string> Fields(string text) =>
        text.Split(';').Select(p => p.Split('=')).ToDictionary(p => p[0], p => p[1], StringComparer.OrdinalIgnoreCase);

    // ================= Grafiken =================

    [Theory]
    [InlineData(GraphicCompression.Acs)]
    [InlineData(GraphicCompression.Z64)]
    public void Komprimierte_Grafik_ergibt_dieselben_Bits(GraphicCompression compression)
    {
        var doc = Doc(new EllipseItem { Id = "e", X = 2, Y = 2, WidthMm = 20, HeightMm = 10, OutlineStyle = LineStyle.Dashed });
        string plain = Job(doc);
        doc.Setup.Print.GraphicCompression = compression;
        string packed = Job(doc);
        var raw = Regex.Match(plain, @"\^GFA,(\d+),\d+,(\d+),([0-9A-F]+)\^FS");
        var data = Regex.Match(packed, @"\^GFA,(\d+),\d+,(\d+),([^\^]+)\^FS");
        Assert.True(raw.Success && data.Success, packed);
        int total = int.Parse(raw.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
        int row = int.Parse(raw.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture);
        byte[] bits = compression == GraphicCompression.Z64 ? GraphicCodecs.DecodeZ64(data.Groups[3].Value) : GraphicCodecs.DecodeAcs(data.Groups[3].Value, row, total);
        Assert.Equal(raw.Groups[3].Value, Convert.ToHexString(bits));
        Assert.True(data.Groups[3].Value.Length < raw.Groups[3].Value.Length);
    }

    [Fact]
    public void ACS_kodiert_Wiederholungen_Zeilenenden_und_gleiche_Zeilen()
    {
        byte[] bits = [0xFF, 0xFF, 0x00, 0x00, 0xFF, 0xFF, 0x00, 0x00, 0x12, 0x00, 0x00, 0x00];
        string acs = GraphicCodecs.EncodeAcs(bits, 4);
        Assert.Equal("JF,:12,", acs);
        Assert.Equal(bits, GraphicCodecs.DecodeAcs(acs, 4, 12));
        var big = new byte[100];
        Array.Fill(big, (byte)0xAA);
        Assert.Equal(big, GraphicCodecs.DecodeAcs(GraphicCodecs.EncodeAcs(big, 100), 100, 100));
    }

    [Fact]
    public void Z64_prueft_die_Pruefsumme()
    {
        string z64 = GraphicCodecs.EncodeZ64([1, 2, 3]);
        Assert.StartsWith(":Z64:", z64, StringComparison.Ordinal);
        Assert.Equal([1, 2, 3], GraphicCodecs.DecodeZ64(z64));
        Assert.Throws<FormatException>(() => GraphicCodecs.DecodeZ64(z64[..^1] + (z64[^1] == '0' ? '1' : '0')));
        Assert.Equal(0x31C3, GraphicCodecs.Crc16("123456789"u8));
    }

    [Fact]
    public void Grafiken_zusammenfassen_ergibt_eine_Grafik()
    {
        var doc = Doc(
            new EllipseItem { Id = "a", X = 2, Y = 2, WidthMm = 10, HeightMm = 6, OutlineStyle = LineStyle.Dashed },
            new EllipseItem { Id = "b", X = 20, Y = 10, WidthMm = 10, HeightMm = 6, OutlineStyle = LineStyle.Dotted },
            new RectangleItem { Id = "c", X = 1, Y = 18, WidthMm = 5, HeightMm = 3, Filled = true });
        Assert.Equal(2, Count(Job(doc), "^GFA"));
        doc.Setup.Print.MergeGraphics = GraphicMerge.All;
        var merged = Job(doc);
        Assert.Equal(1, Count(merged, "^GFA"));
        Assert.Contains("^GB", merged, StringComparison.Ordinal);
    }
}
