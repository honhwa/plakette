// SPDX-License-Identifier: MIT
using System.Buffers.Binary;
using System.Text;
using Plakette.Import.NiceLabel.Reporting;

namespace Plakette.Import.NiceLabel.Tests;

/// <summary>Kaputte, zu große und bösartige Dateien werden sicher abgelehnt.</summary>
public sealed class MaliciousFileTests
{
    private static ImportResult Import(byte[] data, string name = "x.nlbl", ImportOptions? o = null)
        => NiceLabelImporter.Import(new MemoryStream(data), name, TestContainers.WithTestPassword(o));

    private static void AssertRejected(ImportResult r, ImportFailure failure)
    {
        Assert.Equal(failure, r.Failure);
        Assert.Null(r.Document);
        Assert.NotNull(r.Message);
        Assert.Contains(r.Report.Entries, e => e.Status == ReportStatus.NichtUebernommen);
    }

    [Fact]
    public void Zip_Bombe_ueber_Kompressionsverhaeltnis()
    {
        var entries = TestContainers.Minimal();
        entries["Formats/Bombe"] = new byte[8 * 1024 * 1024];
        var r = Import(TestContainers.Zip(entries, level: 9));
        AssertRejected(r, ImportFailure.LimitExceeded);
        Assert.Equal(ImportStatus.Abgelehnt, r.Status);
    }

    [Fact]
    public void Eintrag_groesser_als_Grenze()
    {
        var entries = TestContainers.Minimal();
        entries["Formats/Gross"] = RandomBytes(300_000);
        var r = Import(TestContainers.Zip(entries), o: new ImportOptions { Limits = new ImportLimits { MaxEntryBytes = 100_000 } });
        AssertRejected(r, ImportFailure.LimitExceeded);
    }

    [Fact]
    public void Gesamtgroesse_ueber_Grenze()
    {
        var entries = TestContainers.Minimal();
        for (var i = 0; i < 5; i++) entries[$"Thumbnails/{i}"] = RandomBytes(50_000);
        var r = Import(TestContainers.Zip(entries), o: new ImportOptions { Limits = new ImportLimits { MaxTotalBytes = 120_000 } });
        AssertRejected(r, ImportFailure.LimitExceeded);
    }

    [Fact]
    public void Zu_viele_Eintraege()
    {
        var entries = TestContainers.Minimal();
        for (var i = 0; i < 30; i++) entries[$"Thumbnails/{i}"] = [1];
        var r = Import(TestContainers.Zip(entries), o: new ImportOptions { Limits = new ImportLimits { MaxEntries = 10 } });
        AssertRejected(r, ImportFailure.LimitExceeded);
    }

    [Fact]
    public void Gefaelschte_Eintragszahl_im_Zip_Verzeichnis()
    {
        var zip = TestContainers.Zip(TestContainers.Minimal());
        var eocd = zip.Length - 22;
        Assert.Equal(0x06054b50u, BinaryPrimitives.ReadUInt32LittleEndian(zip.AsSpan(eocd)));
        BinaryPrimitives.WriteUInt16LittleEndian(zip.AsSpan(eocd + 8), 65000);
        BinaryPrimitives.WriteUInt16LittleEndian(zip.AsSpan(eocd + 10), 65000);
        AssertRejected(Import(zip), ImportFailure.LimitExceeded);
    }

    [Fact]
    public void Pfade_mit_Punkten_oder_absolut_werden_ignoriert()
    {
        var entries = TestContainers.Minimal();
        entries["../boese.slnx"] = Encoding.UTF8.GetBytes("<x/>");
        entries["Formats/../../boese"] = Encoding.UTF8.GetBytes("<x/>");
        entries["/absolut/boese"] = Encoding.UTF8.GetBytes("<x/>");
        entries["C:/Windows/boese"] = Encoding.UTF8.GetBytes("<x/>");
        var r = Import(TestContainers.Zip(entries));
        Assert.True(r.Succeeded, r.Message);
        // SharpZipLib entschärft „/“ und „C:“ schon beim Schreiben; diese Fälle prüft der Test darunter direkt.
        Assert.Equal(2, r.Report.Entries.Count(e => e.Category == ReportCategory.Sicherheit && e.Reason.Contains("unzulässiger Pfad", StringComparison.Ordinal)));
        Assert.Single(r.Document!.Labels);
    }

    [Theory]
    [InlineData("../x", null)]
    [InlineData("a/../../x", null)]
    [InlineData("/etc/passwd", null)]
    [InlineData(@"\server\share", null)]
    [InlineData("C:/Windows/x", null)]
    [InlineData("a/./b", null)]
    [InlineData("a\u0001b", null)]
    [InlineData(@"Formats\Etikett", "Formats/Etikett")]
    [InlineData("Formats//Etikett", "Formats/Etikett")]
    public void Eintragsnamen_werden_streng_geprueft(string name, string? expected)
        => Assert.Equal(expected, Plakette.Import.NiceLabel.Container.EntryRules.Normalize(name));

    [Fact]
    public void Zu_tiefe_XML_Verschachtelung()
    {
        var deep = string.Concat(Enumerable.Repeat("<a>", 500)) + string.Concat(Enumerable.Repeat("</a>", 500));
        var r = TestContainers.ImportZip(TestContainers.Minimal(deep));
        AssertRejected(r, ImportFailure.LimitExceeded);
    }

    [Fact]
    public void DTD_und_externe_Entitaeten_werden_abgelehnt()
    {
        var entries = TestContainers.Minimal();
        entries["Test.slnx"] = Encoding.UTF8.GetBytes("""
            <?xml version="1.0"?>
            <!DOCTYPE r [<!ENTITY xxe SYSTEM "file:///c:/windows/win.ini">]>
            <EuroPlus.NiceLabel><Name>&xxe;</Name></EuroPlus.NiceLabel>
            """);
        AssertRejected(TestContainers.ImportZip(entries), ImportFailure.Unsafe);
    }

    [Fact]
    public void Entitaeten_Explosion_wird_abgelehnt()
    {
        var entries = TestContainers.Minimal();
        entries["Test.slnx"] = Encoding.UTF8.GetBytes("""
            <?xml version="1.0"?>
            <!DOCTYPE lolz [<!ENTITY lol "lol"><!ENTITY lol2 "&lol;&lol;&lol;&lol;&lol;&lol;&lol;&lol;&lol;&lol;">]>
            <EuroPlus.NiceLabel><Name>&lol2;</Name></EuroPlus.NiceLabel>
            """);
        AssertRejected(TestContainers.ImportZip(entries), ImportFailure.Unsafe);
    }

    [Fact]
    public void Falsches_Zip_Passwort()
    {
        var zip = TestContainers.Zip(TestContainers.Minimal(), password: "ganz-anderes-Passwort");
        var r = Import(zip);
        AssertRejected(r, ImportFailure.WrongContainerPassword);
        Assert.Equal(ImportStatus.Abgelehnt, r.Status);
    }

    [Fact]
    public void Ueberschriebenes_Zip_Passwort_wird_verwendet()
    {
        var zip = TestContainers.Zip(TestContainers.Minimal(), password: "OEM-Variante-42");
        Assert.True(Import(zip, o: new ImportOptions { ZipPassword = "OEM-Variante-42" }).Succeeded);
    }

    [Fact]
    public void Unverschluesselter_Container_wird_ebenfalls_gelesen()
        => Assert.True(Import(TestContainers.Zip(TestContainers.Minimal(), password: null)).Succeeded);

    [Fact]
    public void Kein_Zip()
    {
        var r = Import(RandomBytes(5000));
        AssertRejected(r, ImportFailure.Corrupt);
        Assert.Equal(ImportStatus.Fehlerhaft, r.Status);
    }

    [Fact]
    public void Abgeschnittenes_Zip()
    {
        var zip = TestContainers.Zip(TestContainers.Minimal());
        AssertRejected(Import(zip[..(zip.Length / 2)]), ImportFailure.Corrupt);
    }

    [Fact]
    public void Kaputtes_XML()
    {
        var entries = TestContainers.Minimal();
        entries["Formats/Test"] = Encoding.UTF8.GetBytes("<EuroPlus.NiceLabel Type=\"Format\"><Name>offen");
        AssertRejected(TestContainers.ImportZip(entries), ImportFailure.Corrupt);
    }

    [Fact]
    public void Manifest_fehlt()
    {
        var entries = TestContainers.Minimal();
        entries.Remove("Test.slnx");
        AssertRejected(TestContainers.ImportZip(entries), ImportFailure.Corrupt);
    }

    /// <summary>
    /// Abgelaufenes Zeitlimit: der Import wird als Zeitüberschreitung abgelehnt. Das Zeitlimit null ist sofort abgelaufen
    /// (nicht erst, wenn ein Zeitgeber im Thread-Pool läuft) – sonst war der kleine Import auf schnellen CI-Rechnern fertig,
    /// bevor der Abbruch ankam. Der Test hängt so von keiner Rechnergeschwindigkeit ab.
    /// </summary>
    [Fact]
    public void Zeitlimit()
    {
        var r = TestContainers.ImportZip(SyntheticFixture.Build(), options: new ImportOptions { Timeout = TimeSpan.Zero });
        AssertRejected(r, ImportFailure.Timeout);
        Assert.Equal(ImportStatus.Abgelehnt, r.Status);
        // Negativ ebenso
        AssertRejected(TestContainers.ImportZip(SyntheticFixture.Build(), options: new ImportOptions { Timeout = TimeSpan.FromSeconds(-1) }), ImportFailure.Timeout);
    }

    [Fact]
    public void Eingebettetes_Bild_zu_gross()
    {
        var big = Convert.ToBase64String(RandomBytes(200_000));
        var r = TestContainers.ImportZip(TestContainers.Minimal($"""
            <DocumentDesigns><DocumentDesign Type="FormatDocumentDesign"><Items>
              <Item Type="GraphicDocumentItem"><EmbeddedGraphicContents Type="BinaryContents"><Base64StringValue>{big}</Base64StringValue></EmbeddedGraphicContents></Item>
            </Items></DocumentDesign></DocumentDesigns>
            """), options: new ImportOptions { Limits = new ImportLimits { MaxEmbeddedBytes = 100_000 } });
        AssertRejected(r, ImportFailure.LimitExceeded);
    }

    [Fact]
    public void Zu_viele_Objekte()
    {
        var items = string.Concat(Enumerable.Range(0, 200).Select(i => $"<Item Type=\"LineDocumentItem\"><Name>L{i}</Name></Item>"));
        var r = TestContainers.ImportZip(TestContainers.Minimal($"<DocumentDesigns><DocumentDesign Type=\"FormatDocumentDesign\"><Items>{items}</Items></DocumentDesign></DocumentDesigns>"),
            options: new ImportOptions { Limits = new ImportLimits { MaxItems = 50 } });
        AssertRejected(r, ImportFailure.LimitExceeded);
    }

    [Fact]
    public void Zu_tief_verschachtelte_Gruppen()
    {
        var sb = new StringBuilder("<GroupedItems>");
        for (var i = 1; i <= 40; i++)
        {
            sb.Append($"<Item Type=\"SolutionItemReferenceCollectionWrapper\"><Id>{Id(i)}</Id><Name>G{i}</Name><SolutionItemReferences>");
            if (i > 1) sb.Append($"<Item Type=\"SolutionItemReference\"><Id>{Id(i - 1)}</Id></Item>");
            sb.Append("</SolutionItemReferences></Item>");
        }
        sb.Append("</GroupedItems>");
        AssertRejected(TestContainers.ImportZip(TestContainers.Minimal(sb.ToString())), ImportFailure.LimitExceeded);
        static string Id(int i) => $"99999999-0000-0000-0000-{i:D12}";
    }

    [Fact]
    public void Zyklische_Gruppen_werden_gebrochen()
    {
        var r = TestContainers.ImportZip(TestContainers.Minimal("""
            <GroupedItems>
              <Item Type="SolutionItemReferenceCollectionWrapper"><Id>99999999-0000-0000-0000-000000000001</Id><Name>A</Name>
                <SolutionItemReferences><Item Type="SolutionItemReference"><Id>99999999-0000-0000-0000-000000000002</Id></Item></SolutionItemReferences></Item>
              <Item Type="SolutionItemReferenceCollectionWrapper"><Id>99999999-0000-0000-0000-000000000002</Id><Name>B</Name>
                <SolutionItemReferences><Item Type="SolutionItemReference"><Id>99999999-0000-0000-0000-000000000001</Id></Item></SolutionItemReferences></Item>
            </GroupedItems>
            """));
        Assert.True(r.Succeeded, r.Message);
        Assert.Contains(r.Report.Entries, e => e.Reason.Contains("zyklisch", StringComparison.Ordinal));
    }

    [Fact]
    public void Kennwortgeschuetzte_Loesung_wird_abgelehnt()
    {
        var r = TestContainers.ImportZip(TestContainers.Minimal(manifestBody: "<Encrypted>True</Encrypted><Password>xyz</Password>"));
        AssertRejected(r, ImportFailure.Locked);
    }

    [Fact]
    public void Datei_groesser_als_Eingabegrenze()
    {
        var r = Import(TestContainers.Zip(TestContainers.Minimal()), o: new ImportOptions { Limits = new ImportLimits { MaxInputBytes = 100 } });
        AssertRejected(r, ImportFailure.LimitExceeded);
    }

    [Fact]
    public void Unbekanntes_Format()
    {
        var r = Import(Encoding.UTF8.GetBytes("hallo"), "x.dat");
        AssertRejected(r, ImportFailure.UnsupportedFormat);
    }

    [Fact]
    public void Ordner_ohne_Manifest_und_fehlende_Datei()
    {
        var dir = Directory.CreateTempSubdirectory("nlbl-leer");
        try
        {
            AssertRejected(NiceLabelImporter.Import(dir.FullName), ImportFailure.UnsupportedFormat);
            AssertRejected(NiceLabelImporter.Import(Path.Combine(dir.FullName, "fehlt.slnx")), ImportFailure.Corrupt);
        }
        finally { dir.Delete(true); }
    }

    private static byte[] RandomBytes(int n)
    {
        var b = new byte[n];
        new Random(42).NextBytes(b);
        return b;
    }
}
