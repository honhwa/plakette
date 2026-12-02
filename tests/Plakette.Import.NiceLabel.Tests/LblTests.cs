// SPDX-License-Identifier: MIT
using System.Buffers.Binary;
using System.Text;
using Plakette.Import.NiceLabel.Lbl;
using Plakette.Import.NiceLabel.Model;
using Plakette.Import.NiceLabel.Reporting;

namespace Plakette.Import.NiceLabel.Tests;

/// <summary>.lbl: Compound File, Kopf, Version, Etikettenpasswort, Nutzungssperre, String-Varianten.</summary>
public sealed class LblTests
{
    internal static byte[] Contents(string header = "NicePower", short version = 25, params string[] texts)
    {
        var ms = new MemoryStream();
        ms.Write(CfbBuilder.Ansi(header));
        ms.Write(BitConverter.GetBytes(version));
        foreach (var t in texts) ms.Write(CfbBuilder.Ansi(t, Encoding.GetEncoding(1252)));
        ms.Write(new byte[64]);
        return ms.ToArray();
    }

    static LblTests() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    internal static byte[] ProtectedLbl(string password, string key)
    {
        var enc = Encoding.Latin1.GetBytes(password);
        var k = Encoding.Latin1.GetBytes(key);
        var stored = enc.Select((b, i) => (byte)(b + k[i % 4])).ToArray();
        return new CfbBuilder()
            .Add("Contents", Contents(texts: ["Titel", "Kommentar", "Autor"]))
            .Add("V21R6 Data", BitConverter.GetBytes((short)1))
            .Add("V322 Data", [.. BitConverter.GetBytes((ushort)stored.Length), .. stored])
            .Build();
    }

    private static ImportResult Import(byte[] data, ImportOptions? o = null) => NiceLabelImporter.Import(new MemoryStream(data), "alt.lbl", o);

    [Fact]
    public void Kopf_Version_Texte_und_Streamliste()
    {
        var data = new CfbBuilder()
            .Add("Contents", Contents(texts: ["Versandetikett", "Grüße ½ Zoll", "Müller"]))
            .Add("V2R5 Data", BitConverter.GetBytes((short)21))
            .Add("Embedded Graphics Data", new byte[6000])
            .Add("Eigener Stream", [1, 2, 3])
            .Build();
        var r = Import(data);
        Assert.True(r.Succeeded, r.Message);
        var doc = r.Document!;
        Assert.Equal(SourceFormat.Lbl, doc.SourceFormat);
        Assert.Equal("NicePower", doc.Lbl!.Header);
        Assert.Equal(25, doc.Lbl.Version);
        Assert.Equal(21, doc.Lbl.V2R5Version);
        Assert.Equal(4, doc.Lbl.Streams.Count);
        Assert.Equal(6000, doc.Lbl.Streams.Single(s => s.Name == "Embedded Graphics Data").Size);
        var props = doc.Labels.Single().DocumentProperties!;
        Assert.Equal("Versandetikett", props.Title);
        Assert.Equal("Grüße ½ Zoll", props.Comments);
        Assert.Equal("Müller", props.Author);
        Assert.Contains(r.Report.Entries, e => e.Status == ReportStatus.NichtUebernommen && e.Reason.Contains("Satzaufbau", StringComparison.Ordinal));
        Assert.Contains(r.Report.Entries, e => e.Subject == "Stream „Embedded Graphics Data“" && e.Reason.Contains("bekannter", StringComparison.Ordinal));
        Assert.Contains(r.Report.Entries, e => e.Subject == "Stream „Eigener Stream“" && e.Reason.Contains("unbekannter", StringComparison.Ordinal));
    }

    [Fact]
    public void Alte_V2R5_Version_wird_gemeldet()
    {
        var r = Import(new CfbBuilder().Add("Contents", Contents(texts: ["", "", ""])).Add("V2R5 Data", BitConverter.GetBytes((short)12)).Build());
        Assert.True(r.Succeeded);
        Assert.Contains(r.Report.Entries, e => e.Status == ReportStatus.Angenaehert && e.Reason.Contains("< 19", StringComparison.Ordinal));
    }

    [Fact]
    public void Codepage_waehlbar()
    {
        var cyr = Encoding.GetEncoding(1251);
        var ms = new MemoryStream();
        ms.Write(CfbBuilder.Ansi("NicePower"));
        ms.Write(BitConverter.GetBytes((short)20));
        ms.Write(CfbBuilder.Ansi("Привет", cyr));
        ms.Write(CfbBuilder.Ansi("", cyr));
        ms.Write(CfbBuilder.Ansi("", cyr));
        var r = Import(new CfbBuilder().Add("Contents", ms.ToArray()).Build(), new ImportOptions { LblCodePage = 1251 });
        Assert.Equal("Привет", r.Document!.Labels[0].DocumentProperties!.Title);
    }

    [Fact]
    public void Falscher_Kopf_und_zu_neue_Version()
    {
        Assert.Equal(ImportFailure.Corrupt, Import(new CfbBuilder().Add("Contents", Contents("Fremd")).Build()).Failure);
        Assert.Equal(ImportFailure.UnsupportedVersion, Import(new CfbBuilder().Add("Contents", Contents(version: 30)).Build()).Failure);
        Assert.Equal(ImportFailure.Corrupt, Import(new CfbBuilder().Add("Andere", [1]).Build()).Failure);
    }

    [Theory]
    [InlineData("NiceLabel")]
    [InlineData("NicePower")]
    public void Rechnergebundene_Nutzungssperre_wird_abgelehnt(string header)
    {
        var data = new CfbBuilder().Add("Contents", Contents(header)).Add("Label Usage Data", new byte[40]).Build();
        var r = Import(data);
        Assert.Equal(ImportStatus.Abgelehnt, r.Status);
        Assert.Equal(ImportFailure.UsageLocked, r.Failure);
        Assert.Null(r.Document);
    }

    [Fact]
    public void Etikettenpasswort_nur_mit_Angabe_und_Pruefung()
    {
        var data = ProtectedLbl("Geheim1", "AbC9");
        Assert.Equal(ImportFailure.LabelPasswordRequired, Import(data).Failure);
        Assert.Equal(ImportFailure.LabelPasswordUncheckable, Import(data, new ImportOptions { LabelPassword = "Geheim1" }).Failure);
        // Ungültiger Prüfschlüssel: nicht prüfbar statt „falsch“, auch ohne angegebenes Passwort
        Assert.Equal(ImportFailure.LabelPasswordUncheckable, Import(data, new ImportOptions { LabelPassword = "Geheim1", LblPasswordKey = "AbC" }).Failure);
        Assert.Equal(ImportFailure.LabelPasswordUncheckable, Import(data, new ImportOptions { LblPasswordKey = "AbC" }).Failure);
        Assert.Equal(ImportFailure.LabelPasswordInvalid, Import(data, new ImportOptions { LabelPassword = "falsch", LblPasswordKey = "AbC9" }).Failure);
        var ok = Import(data, new ImportOptions { LabelPassword = "Geheim1", LblPasswordKey = "AbC9" });
        Assert.True(ok.Succeeded, ok.Message);
        Assert.True(ok.Document!.Lbl!.WasPasswordProtected);
        Assert.Equal("Titel", ok.Document.Labels[0].DocumentProperties!.Title);
    }

    [Fact]
    public void Ungeschuetzt_trotz_Flagstream()
    {
        var data = new CfbBuilder().Add("Contents", Contents(texts: ["a", "b", "c"])).Add("V21R6 Data", BitConverter.GetBytes((short)0)).Build();
        Assert.True(Import(data).Succeeded);
    }

    [Fact]
    public void String_Varianten_und_Sonderzeichen()
    {
        var ms = new MemoryStream();
        ms.Write([0x05, 0x00, 0x41, 0xBC, 0xBD, 0xBE, 0xBF]);
        var utf8 = Encoding.UTF8.GetBytes("Grüß\0");
        ms.Write(BitConverter.GetBytes((short)utf8.Length)); ms.Write(utf8);
        var u16 = Encoding.Unicode.GetBytes("Ω€");
        ms.Write(BitConverter.GetBytes((short)2)); ms.Write(BitConverter.GetBytes((short)1)); ms.Write(u16);
        ms.Write(BitConverter.GetBytes((short)3)); ms.Write(BitConverter.GetBytes((short)0)); ms.Write("ab\0"u8);
        ms.Write(BitConverter.GetBytes(1.5));
        ms.Write(BitConverter.GetBytes(-7));
        var r = new LblBinaryReader(ms.ToArray(), Encoding.GetEncoding(1251), "Test");
        Assert.Equal("A¼½¾¿", r.AnsiString());
        Assert.Equal("Grüß", r.Utf8String());
        Assert.Equal("Ω€", r.FlaggedString());
        Assert.Equal("ab", r.FlaggedString());
        Assert.Equal(1.5, r.Double());
        Assert.Equal(-7, r.Int32());
        Assert.Throws<ImportAbortException>(() => r.Int16());
    }

    [Fact]
    public void Tabellen_Einheiten_Drehung_Barcodecodes()
    {
        Assert.Equal(12340, LblTables.ToMicrometer(1234));
        Assert.Equal(270, LblTables.Rotation(1, degrees: false));
        Assert.Equal(0, LblTables.Rotation(0, degrees: false));
        Assert.Equal(315, LblTables.Rotation(45, degrees: true));
        Assert.Equal(MeasurementUnit.Millimeter, LblTables.Unit(3));
        Assert.Equal("Text", LblTables.ObjectKinds[301]);
        Assert.Equal("GS1QR", LblTables.BarcodeCodes[76]);
        Assert.False(LblTables.BarcodeCodes.ContainsKey(13));
        Assert.All(LblTables.BarcodeCodes.Values, id => Assert.Contains(Plakette.Import.NiceLabel.Nlbl.Symbologies.All, s => s.PluginId == id));
    }

    [Fact]
    public void Compound_File_mit_Mini_und_normalen_Streams_und_vielen_Eintraegen()
    {
        var b = new CfbBuilder().Add("Contents", Contents(texts: ["", "", ""]));
        var big = Enumerable.Range(0, 70_000).Select(i => (byte)i).ToArray();
        b.Add("Gross", big);
        for (var i = 0; i < 40; i++) b.Add($"S{i}", [(byte)i]);
        var cf = new CompoundFile(b.Build(), 1024, 1 << 20, default);
        Assert.Equal(42, cf.RootStreams.Count);
        Assert.Equal(big, cf.ReadStream("Gross")!);
        Assert.Equal([(byte)7], cf.ReadStream("S7")!);
        Assert.Null(cf.ReadStream("fehlt"));
    }

    [Fact]
    public void Compound_File_von_Windows_ole32_wird_gelesen()
    {
        if (!OperatingSystem.IsWindows()) { Assert.Skip("nur unter Windows"); return; }
        var path = Path.Combine(Path.GetTempPath(), $"cfb-{Guid.NewGuid():N}.bin");
        try
        {
            var big = Enumerable.Range(0, 9000).Select(i => (byte)(i * 7)).ToArray();
            var streams = new List<(string, byte[])> { ("Contents", Contents(texts: ["T", "K", "A"])), ("Gross", big) };
            for (var i = 0; i < 30; i++) streams.Add(($"Stream {i:D2}", Encoding.ASCII.GetBytes(new string('x', i * 10 + 1))));
            Ole32Writer.Write(path, streams);
            var cf = new CompoundFile(File.ReadAllBytes(path), 1024, 1 << 20, default);
            Assert.Equal(32, cf.RootStreams.Count);
            Assert.Equal(big, cf.ReadStream("Gross")!);
            Assert.Equal(new string('x', 151), Encoding.ASCII.GetString(cf.ReadStream("Stream 15")!));
            var r = NiceLabelImporter.Import(new MemoryStream(File.ReadAllBytes(path)), "ole.lbl");
            Assert.True(r.Succeeded, r.Message);
            Assert.Equal("T", r.Document!.Labels[0].DocumentProperties!.Title);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Kaputte_Compound_Files_werden_sicher_abgelehnt()
    {
        var good = new CfbBuilder().Add("Contents", Contents(texts: ["", "", ""])).Add("Gross", new byte[5000]).Build();

        // FAT-Kette zyklisch: Startsektor von "Gross" zeigt auf sich selbst.
        var cyc = (byte[])good.Clone();
        var fatSector = BinaryPrimitives.ReadUInt32LittleEndian(cyc.AsSpan(76));
        var fatOff = (int)(fatSector + 1) * 512;
        BinaryPrimitives.WriteUInt32LittleEndian(cyc.AsSpan(fatOff), 0);
        var cycFile = new CompoundFile(cyc, 1024, 1 << 20, default);
        var ex = Assert.Throws<ImportAbortException>(() => cycFile.ReadStream("Gross"));
        Assert.Equal(ImportFailure.Corrupt, ex.Failure);

        // Verzeichnisverweis außerhalb.
        var dirSector = BinaryPrimitives.ReadUInt32LittleEndian(good.AsSpan(48));
        var badDir = (byte[])good.Clone();
        BinaryPrimitives.WriteUInt32LittleEndian(badDir.AsSpan((int)(dirSector + 1) * 512 + 76), 999);
        Assert.Equal(ImportFailure.Corrupt, Import(badDir).Failure);

        // Verzeichnis zyklisch (Geschwister zeigen aufeinander).
        var loop = (byte[])good.Clone();
        BinaryPrimitives.WriteUInt32LittleEndian(loop.AsSpan((int)(dirSector + 1) * 512 + 128 * 2 + 72), 1);
        Assert.Equal(ImportFailure.Corrupt, Import(loop).Failure);

        // Kopf beschädigt / abgeschnitten.
        var hdr = (byte[])good.Clone();
        hdr[30] = 20;
        Assert.Equal(ImportFailure.Corrupt, Import(hdr).Failure);
        Assert.Equal(ImportFailure.Corrupt, Import(good[..700]).Failure);

        // Stream größer als Grenze.
        var r = Import(good, new ImportOptions { Limits = new ImportLimits { MaxEntryBytes = 1000 } });
        Assert.Equal(ImportFailure.LimitExceeded, Import(new CfbBuilder().Add("Contents", new byte[3000]).Build(), new ImportOptions { Limits = new ImportLimits { MaxEntryBytes = 1000 } }).Failure);
        Assert.True(r.Succeeded);
    }
}
