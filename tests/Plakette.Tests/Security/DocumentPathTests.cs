// SPDX-License-Identifier: MIT
using Plakette.Core.Data;
using Plakette.Core.Format;
using Plakette.Core.Forms;
using Plakette.Core.Model;
using Plakette.Core.Rendering;
using Plakette.Core.Security;
using Plakette.Core.Settings.Thumbnails;
using Plakette.Tests.Rendering.Images;
using Plakette.Tests.TestSupport;
using static Plakette.Tests.Data.DataTestSupport;
using static Plakette.Tests.Forms.FormTest;

namespace Plakette.Tests.Security;

/// <summary>
/// SEC-001/SEC-022/SEC-031: Pfade aus Dokumenten (Bilder, „Mit Datei verknüpfen“, Formularaktionen, Vorschaubilder)
/// gehen durch den Pfad-Wächter, bevor auf sie zugegriffen wird.
/// </summary>
[Collection(PathGuardCollection.Name)]
public sealed class DocumentPathTests
{
    /// <summary>Ein Ziel, das nie erreichbar ist: würde zugegriffen, käme „fehlt“ statt „anderer Rechner“.</summary>
    private const string Remote = @"\\sec001-angreifer.invalid\s\a.png";

    [Theory]
    [InlineData(Remote)]
    [InlineData("file://sec001-angreifer.invalid/s/a.png")]
    [InlineData(@"\\.\UNC\sec001-angreifer.invalid\s\a.png")]
    [InlineData(@"\\?\GLOBALROOT\Device\Mup\sec001-angreifer.invalid\s\a.png")]
    public void Bild_auf_einem_anderen_Rechner_wird_ohne_Bestaetigung_nicht_geoeffnet(string path)
    {
        var item = new ImageItem { X = 1, Y = 1, WidthMm = 10, HeightMm = 10, Path = path };
        var error = LabelLayout.Measure(item, "", 203).Error;
        // Genau die Meldung des Wächters, nicht „Datei fehlt“ (das hieße: es wurde zugegriffen)
        Assert.Equal(PathGuard.Denial(@"\\sec001-angreifer.invalid\s\a.png"), error);
    }

    [WindowsFact]
    public void Bild_mit_Geraetenamen_wird_nie_gelesen()
    {
        var item = new ImageItem { X = 1, Y = 1, WidthMm = 10, HeightMm = 10, Path = @"C:\temp\CON" };
        Assert.Contains("Gerät", LabelLayout.Measure(item, "", 203).Error ?? "", StringComparison.Ordinal);
    }

    [Fact]
    public void Bestaetigter_Rechner_gilt_im_Vorschaubild_nicht()
    {
        const string path = @"\\sec001-bestaetigt-bild.invalid\s\a.png";
        PathGuard.Confirm(@"\\sec001-bestaetigt-bild.invalid");
        using (PathGuard.LocalOnly())
            Assert.Contains("Vorschaubild", Error(path), StringComparison.Ordinal);
    }

    [Fact]
    public void Pruefung_je_Objekt_fragt_den_Pfad_Waechter_auch_fuer_relative_Bilder()
    {
        // Zusammenführung fix-sec/fix-ux: das Etikett mit einem Objekt (ItemSlice, Prüfung der Seite Drucken und der
        // Befehlszeile) behält den Ordner für relative Bilder – liegt das Etikett auf einem anderen Rechner, gilt der Wächter
        var doc = new LabelDocument { Setup = { WidthMm = 50, HeightMm = 25 } };
        var image = new ImageItem { Id = "bild", X = 1, Y = 1, WidthMm = 10, HeightMm = 10, Path = "logo.png" };
        doc.Items.Add(new TextItem { Id = "text", Content = "A" });
        doc.Items.Add(image);
        Core.Rendering.Images.LabelImages.SetBaseDirectory(doc, @"\\sec001-angreifer.invalid\vorlagen");

        var slice = ItemSlice.ForItem(doc, image);
        var error = Assert.Throws<Core.Zpl.ZplException>(() => Core.Zpl.ZplWriter.Write(slice, ResolvedLabel.Empty, 1));
        // Genau die Meldung des Wächters, nicht „Datei fehlt“ (das hieße: es wurde zugegriffen)
        Assert.Contains(PathGuard.Denial(@"\\sec001-angreifer.invalid\vorlagen\logo.png")!, Assert.Single(error.Errors).Message, StringComparison.Ordinal);
        Assert.Equal("bild", error.Errors[0].ItemId);
    }

    private static string Error(string path) =>
        LabelLayout.Measure(new ImageItem { X = 1, Y = 1, WidthMm = 10, HeightMm = 10, Path = path }, "", 203).Error ?? "";

    [Fact]
    public void Mit_Datei_verknuepfen_liest_keine_Datei_auf_einem_anderen_Rechner()
    {
        var read = new List<string>();
        var context = new DataContext { ReadFile = p => { read.Add(p); return "x"u8.ToArray(); } };
        var engine = Engine(Doc("{F}", [], new FileLinkFunction { Name = "F", FileName = @"\\sec001-angreifer.invalid\s\x.txt" }), context: context);
        var error = Assert.Single(engine.Validate());
        Assert.Contains(PathGuard.Denial(@"\\sec001-angreifer.invalid\s\x.txt")!, error.Message, StringComparison.Ordinal);
        Assert.Empty(read);
    }

    [Fact]
    public void Mit_Datei_verknuepfen_liest_hoechstens_die_Grenze()
    {
        using var folder = new TempFolder();
        var big = folder.File("gross.txt");
        using (var stream = File.Create(big)) stream.SetLength(BasicFunctions.MaxLinkedFileBytes + 1L);
        var context = new DataContext { LabelFilePath = folder.File("Etikett.plakette") };
        var engine = Engine(Doc("{F}", [], new FileLinkFunction { Name = "F", FileName = "gross.txt" }), context: context);
        Assert.Contains("16", Assert.Single(engine.Validate()).Message, StringComparison.Ordinal);
        // Die Datei wird nie ganz gelesen: das Lesen bricht nach der Grenze ab
        Assert.Throws<BasicFunctions.FileTooLargeException>(() => BasicFunctions.ReadLimited(big));
    }

    [Fact]
    public async Task Formularaktion_liest_und_schreibt_keine_Datei_auf_einem_anderen_Rechner()
    {
        var (session, host, _) = Session();
        var denied = PathGuard.Denial(@"\\sec001-angreifer.invalid\s\x.txt")!;
        await session.Run(A(FormActionTypes.ReadFile, ("file", @"\\sec001-angreifer.invalid\s\x.txt"), ("variable", "Ergebnis")));
        Assert.Contains(host.Messages, m => m.Text.Contains(denied, StringComparison.Ordinal));
        host.Messages.Clear();
        await session.Run(A(FormActionTypes.SaveFile, ("file", "file://sec001-angreifer.invalid/s/x.txt"), ("content", "A")));
        Assert.Contains(host.Messages, m => m.Text.Contains(denied, StringComparison.Ordinal));
    }

    [Fact]
    public void Vorschaubild_der_Startseite_greift_nie_auf_andere_Rechner_zu()
    {
        using var folder = new TempFolder();
        var document = new LabelDocument();
        document.Items.Add(new ImageItem { Id = "b1", X = 1, Y = 1, WidthMm = 10, HeightMm = 10, Path = @"\\sec001-vorschau.invalid\s\a.png" });
        var path = folder.File("fremd.plakette");
        LabelFile.Save(document, path);
        // Selbst bestätigt und im Vertrauensbereich: das Vorschaubild bleibt lokal
        PathGuard.Confirm(@"\\sec001-vorschau.invalid");
        var decisions = new List<string?>();
        void Handler(string p, string? denial)
        {
            if (p.Contains("sec001-vorschau", StringComparison.Ordinal)) lock (decisions) decisions.Add(denial);
        }
        PathGuard.Decided += Handler;
        try
        {
            using (PathGuard.TrustRemote())
                Assert.NotNull(new ThumbnailCache(folder.File("cache")).Get(path));
        }
        finally
        {
            PathGuard.Decided -= Handler;
        }
        Assert.NotEmpty(decisions);
        Assert.All(decisions, Assert.NotNull);
    }

    [Fact]
    public void Rechner_eines_Dokuments_werden_fuer_die_Rueckfrage_gefunden()
    {
        var document = new LabelDocument();
        document.Items.Add(new ImageItem { Id = "b1", X = 1, Y = 1, WidthMm = 10, HeightMm = 10, Path = @"\\eins\s\a.png" });
        document.Items.Add(new TextItem { Id = "t1", Content = "{F}" });
        document.PrimaryLabel.Functions = [new FileLinkFunction { Name = "F", FileName = "//zwei/s/x.txt" }];
        var found = RemoteReferences.Find(document);
        Assert.Equal(2, found.Count);
        Assert.Contains(@"\\eins", found);
        Assert.Contains(@"\\zwei", found);
    }

    [Fact]
    public void Lange_Kette_von_Datenquellen_ist_ein_Fehler_statt_Stapelueberlauf()
    {
        // Rückwärts angelegt: die Auswertung beginnt beim Ende der Kette und steigt bis zum Anfang hinab
        static DataFunction[] Chain(int length) => Enumerable.Range(0, length).Reverse()
            .Select(i => (DataFunction)new ConcatenateFunction { Name = "f" + i, Parts = [i == 0 ? "x" : "{f" + (i - 1) + "}"] }).ToArray();
        var engine = Engine(Doc("{f19999}", [], Chain(20_000)));
        Assert.Contains(engine.Validate(), e => e.Message.Contains("256", StringComparison.Ordinal));
        // Kurze Ketten bleiben erlaubt
        Assert.Equal("x", Value(Engine(Doc("{f200}", [], Chain(201))), "f200"));
    }
}
