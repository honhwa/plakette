// SPDX-License-Identifier: MIT
using System.Text;
using Plakette.Core.Data;
using Plakette.Core.Format;
using Plakette.Core.Library;
using Plakette.Core.Model;
using Plakette.Tests.TestSupport;

namespace Plakette.Tests.Library;

/// <summary>B14 Vorlagenbibliothek (E11, Kapitel 14 IC-602 … IC-610, IC-671, IC-681): Versionen, Auschecken, Freigabe, Papierkorb, Suche, mehrere Benutzer.</summary>
public sealed class TemplateLibraryTests : IDisposable
{
    private static readonly FixedClock Clock = new(new DateTimeOffset(2026, 11, 28, 9, 30, 0, TimeSpan.FromHours(1)));
    private static readonly LibraryUser Anna = new("anna", "PC-1");
    private static readonly LibraryUser Ben = new("ben", "PC-2");

    private readonly TempFolder _temp = new();

    public void Dispose() => _temp.Dispose();

    private string Root => _temp.File("bibliothek");

    private TemplateLibrary Create(LibraryUser? user = null) => TemplateLibrary.Create(Root, user ?? Anna, Clock);

    private static byte[] Label(string text, string? name = "Titel")
    {
        var document = new LabelDocument { Setup = { WidthMm = 50, HeightMm = 25 } };
        document.Items.Add(new TextItem { Id = "titel001", Name = name ?? "", Content = text, X = 2, Y = 2 });
        return LabelFile.SerializeToUtf8(document);
    }

    [Fact]
    public void Einrichten_legt_den_Verwaltungsordner_an_und_oeffnen_findet_ihn_wieder()
    {
        Assert.False(TemplateLibrary.IsLibrary(Root));
        var library = Create();
        Assert.True(TemplateLibrary.IsLibrary(Root));
        Assert.True(File.Exists(Path.Combine(Root, ".plakette-bibliothek", "bibliothek.json")));
        Assert.Equal("bibliothek", library.Name);

        var again = TemplateLibrary.Open(Root, Ben, Clock);
        Assert.Equal(library.Root, again.Root);
        var ex = Assert.Throws<LibraryException>(() => TemplateLibrary.Open(_temp.File("fehlt"), Anna));
        Assert.Equal(LibraryErrorKind.NotFound, ex.Kind);
        Directory.CreateDirectory(_temp.File("leer"));
        Assert.Equal(LibraryErrorKind.NotALibrary, Assert.Throws<LibraryException>(() => TemplateLibrary.Open(_temp.File("leer"), Anna)).Kind);
    }

    [Fact]
    public void Hinzufuegen_ergibt_Version_1_mit_Kommentar_Name_Rechner_und_Zeit()
    {
        var library = Create();
        var version = library.Add("Versand/Paket", Label("A"), "erste Fassung");

        Assert.Equal(1, version.Number);
        Assert.Equal("erste Fassung", version.Comment);
        Assert.Equal("anna", version.User);
        Assert.Equal("PC-1", version.Machine);
        Assert.Equal(Clock.Now, version.Time);
        var entry = Assert.Single(library.List());
        Assert.Equal("Versand/Paket.plakette", entry.Path);
        Assert.Equal("Versand", entry.Folder);
        Assert.Equal("Paket", entry.Name);
        Assert.False(entry.Modified);
        Assert.True(File.Exists(Path.Combine(Root, "Versand", "Paket.plakette")));
        Assert.Equal(["Versand"], library.Folders());
        Assert.Equal(LibraryErrorKind.Exists, Assert.Throws<LibraryException>(() => library.Add("Versand/Paket.plakette", Label("B"), "")).Kind);
    }

    [Fact]
    public void Ungueltige_Pfade_und_Inhalte_werden_abgelehnt()
    {
        var library = Create();
        foreach (var path in new[] { "../aus.plakette", "C:/x.plakette", ".plakette-bibliothek/x", "a/../b", "", "a/.versteckt/b" })
            Assert.Equal(LibraryErrorKind.InvalidPath, Assert.Throws<LibraryException>(() => library.Add(path, Label("A"), "")).Kind);
        Assert.Equal(LibraryErrorKind.InvalidLabel, Assert.Throws<LibraryException>(() => library.Add("kaputt", Encoding.UTF8.GetBytes("{ kein json"), "")).Kind);
    }

    [Fact]
    public void Einchecken_legt_Versionen_an_und_ohne_Aenderung_keine_neue()
    {
        var library = Create();
        library.Add("a", Label("1"), "eins");
        library.CheckOut("a");
        File.WriteAllBytes(library.FullPath("a.plakette"), Label("2"));
        Assert.True(library.Get("a").Modified);

        var v2 = library.CheckIn("a", "zwei");
        Assert.Equal(2, v2!.Number);
        Assert.Null(library.Get("a").CheckOut);
        Assert.False(library.Get("a").Modified);

        library.CheckOut("a");
        Assert.Null(library.CheckIn("a", "nichts geändert"));
        Assert.Equal(2, library.History("a").Count);
        Assert.Equal(Label("1"), library.ReadVersion("a", 1));
        Assert.Equal("1", ((TextItem)library.LoadVersion("a", 1).Items[0]).Content);
        Assert.Equal(LibraryErrorKind.InvalidVersion, Assert.Throws<LibraryException>(() => library.ReadVersion("a", 9)).Kind);
    }

    [Fact]
    public void Ausgecheckte_Vorlage_kann_nur_ihr_Bearbeiter_aendern()
    {
        var anna = Create(Anna);
        anna.Add("a", Label("1"), "");
        var ben = TemplateLibrary.Open(Root, Ben, Clock);

        var checkOut = anna.CheckOut("a");
        Assert.Equal("anna", checkOut.User);
        Assert.Equal("anna", ben.Get("a").CheckOut!.User);

        Assert.Equal(LibraryErrorKind.Locked, Assert.Throws<LibraryException>(() => ben.CheckOut("a")).Kind);
        Assert.Equal(LibraryErrorKind.Locked, Assert.Throws<LibraryException>(() => ben.Commit("a", Label("Ben"), "")).Kind);
        Assert.Equal(LibraryErrorKind.Locked, Assert.Throws<LibraryException>(() => ben.CheckIn("a", "")).Kind);
        Assert.Equal(LibraryErrorKind.Locked, Assert.Throws<LibraryException>(() => ben.Delete("a")).Kind);
        Assert.Equal(LibraryErrorKind.Locked, Assert.Throws<LibraryException>(() => ben.Rollback("a", 1, "")).Kind);
        var message = Assert.Throws<LibraryException>(() => ben.CheckOut("a")).Message;
        Assert.Contains("anna", message);
        Assert.Contains("PC-1", message);

        // Gleicher Name an einem anderen Rechner ist ein anderer Bearbeiter
        var annaElsewhere = TemplateLibrary.Open(Root, new LibraryUser("anna", "PC-9"), Clock);
        Assert.Equal(LibraryErrorKind.Locked, Assert.Throws<LibraryException>(() => annaElsewhere.CheckIn("a", "")).Kind);

        // Verwalter hebt die Sperre auf
        ben.ReleaseCheckOut("a");
        Assert.Null(anna.Get("a").CheckOut);
        Assert.Equal(LibraryErrorKind.NotCheckedOut, Assert.Throws<LibraryException>(() => anna.CheckIn("a", "")).Kind);
    }

    [Fact]
    public void Auschecken_verwerfen_stellt_die_letzte_Version_wieder_her()
    {
        var library = Create();
        library.Add("a", Label("gut"), "");
        library.CheckOut("a");
        File.WriteAllBytes(library.FullPath("a.plakette"), Label("kaputt gespeichert"));

        library.DiscardCheckOut("a");

        Assert.Equal(Label("gut"), File.ReadAllBytes(library.FullPath("a.plakette")));
        Assert.Null(library.Get("a").CheckOut);
        Assert.Single(library.History("a"));
    }

    [Fact]
    public void Zurueckrollen_macht_eine_alte_Version_zur_neuen_ohne_Verlust()
    {
        // IC-681: „Kollege hat Vorlage kaputt gespeichert“
        var library = Create();
        library.Add("a", Label("gut"), "gut");
        library.Commit("a", Label("kaputt"), "versehentlich");

        var version = library.Rollback("a", 1, "zurück");

        Assert.Equal(3, version.Number);
        Assert.Equal(LibraryVersionKind.Rollback, version.Kind);
        Assert.Equal(1, version.BasedOn);
        Assert.Equal(Label("gut"), File.ReadAllBytes(library.FullPath("a.plakette")));
        Assert.Equal([1, 2, 3], library.History("a").Select(v => v.Number));
        Assert.Equal(Label("kaputt"), library.ReadVersion("a", 2));
    }

    [Fact]
    public void Freigabe_mit_Name_und_Zeit_gilt_fuer_eine_Version_und_laesst_sich_widerrufen()
    {
        var library = Create();
        library.Add("a", Label("1"), "");
        Assert.Equal(LibraryErrorKind.InvalidVersion, Assert.Throws<LibraryException>(() => library.Approve("a", 5, "")).Kind);

        var approval = library.Approve("a", null, "geprüft");
        Assert.Equal(1, approval.Version);
        Assert.Equal("anna", approval.User);
        Assert.Equal(Clock.Now, approval.Time);
        Assert.True(library.Get("a").LatestApproved);

        library.Commit("a", Label("2"), "");
        var entry = library.Get("a");
        Assert.False(entry.LatestApproved);
        Assert.Equal(1, entry.Approval!.Version);
        Assert.Equal(1, library.ApprovedVersion("a")!.Number);

        library.Revoke("a", "zurückgezogen");
        Assert.Null(library.Get("a").Approval);
        Assert.Equal(2, library.Approvals("a").Count);
        Assert.True(library.Approvals("a")[1].Revoked);
        Assert.Equal(LibraryErrorKind.InvalidVersion, Assert.Throws<LibraryException>(() => library.Revoke("a", "")).Kind);
    }

    [Fact]
    public void Schlagwoerter_Beschreibung_und_Suche_ueber_Metadaten_und_Inhalt()
    {
        var library = Create();
        library.Add("Versand/Paket", Label("DHL Paketschein"), "Versandetikett");
        library.Add("Lager/Regal", Label("Fach 12"), "Regal");
        Assert.Equal(["Lager", "versand"], library.SetTags("Versand/Paket", [" versand ", "Lager", "VERSAND", ""]));
        library.SetDescription("Lager/Regal", "für das Hochregal");

        Assert.Equal(["Lager", "versand"], library.AllTags());
        Assert.Equal("Versand/Paket.plakette", Assert.Single(library.Search("dhl")).Path);
        Assert.Equal("Lager/Regal.plakette", Assert.Single(library.Search("hochregal")).Path);
        Assert.Equal("Versand/Paket.plakette", Assert.Single(library.Search("", ["VERSAND"])).Path);
        Assert.Empty(library.Search("dhl", ["fehlt"]));
        Assert.Empty(library.Search("dhl", content: false));
        Assert.Equal(2, library.Search("").Count);
        Assert.Equal(2, library.Search("plakette").Count);
    }

    [Fact]
    public void Verschieben_nimmt_Versionen_und_Freigaben_mit()
    {
        var library = Create();
        library.Add("a", Label("1"), "");
        library.Approve("a", 1, "");
        library.SetTags("a", ["x"]);

        library.Move("a", "Neu/b");

        Assert.False(File.Exists(library.FullPath("a.plakette")));
        var entry = library.Get("Neu/b");
        Assert.Single(entry.Versions);
        Assert.Equal(["x"], entry.Tags);
        Assert.NotNull(entry.Approval);
        Assert.Equal(LibraryErrorKind.NotFound, Assert.Throws<LibraryException>(() => library.Get("a")).Kind);
    }

    [Fact]
    public void Papierkorb_legt_ab_stellt_wieder_her_und_loescht_endgueltig()
    {
        // IC-608
        var library = Create();
        library.Add("a", Label("1"), "");
        library.Commit("a", Label("2"), "");
        library.Add("b", Label("b"), "");

        var trash = library.Delete("a");
        Assert.False(File.Exists(library.FullPath("a.plakette")));
        Assert.Equal("b.plakette", Assert.Single(library.List()).Path);
        var listed = Assert.Single(library.Trash());
        Assert.Equal(trash.Id, listed.Id);
        Assert.Equal("a.plakette", listed.OriginalPath);
        Assert.Equal(2, listed.Versions);
        Assert.Equal("anna", listed.DeletedBy);

        // Gleicher Name inzwischen neu angelegt: Wiederherstellen dorthin geht nicht, an einen anderen Platz schon
        library.Add("a", Label("neu"), "");
        Assert.Equal(LibraryErrorKind.Exists, Assert.Throws<LibraryException>(() => library.Restore(trash.Id)).Kind);
        Assert.Equal("alt/a.plakette", library.Restore(trash.Id, "alt/a"));
        Assert.Equal(2, library.History("alt/a").Count);
        Assert.Single(library.History("a"));
        Assert.Empty(library.Trash());

        library.Delete("b");
        library.Delete("a");
        Assert.Equal(2, library.EmptyTrash());
        Assert.Empty(library.Trash());
        Assert.Equal(LibraryErrorKind.NotFound, Assert.Throws<LibraryException>(() => library.Purge("../x")).Kind);
    }

    [Fact]
    public void Vorschaubild_entsteht_je_Inhalt_und_wird_zwischengespeichert()
    {
        var library = Create();
        library.Add("a", Label("Hallo"), "");
        var png = library.Thumbnail("a", maxSize: 100);
        Assert.NotNull(png);
        Assert.Equal(0x89, png![0]);
        Assert.NotEmpty(Directory.GetFiles(Path.Combine(Root, ".plakette-bibliothek"), "*.png", SearchOption.AllDirectories));
        Assert.Equal(png, library.Thumbnail("a", 1, maxSize: 100));
    }

    [Fact]
    public void Vergleich_zweier_Versionen_zeigt_Eigenschaften_und_Druckbild()
    {
        var library = Create();
        library.Add("a", Label("Alt"), "");
        library.Commit("a", Label("Neu und länger"), "");

        var comparison = library.Compare("a", 1, 2);

        Assert.False(comparison.Same);
        var change = Assert.Single(comparison.Changes, c => c.Path.EndsWith("content", StringComparison.Ordinal));
        Assert.Equal(LabelChangeKind.Changed, change.Kind);
        Assert.Equal("Alt", change.Before);
        Assert.Equal("Neu und länger", change.After);
        Assert.Contains("Titel", change.Path);
        Assert.NotNull(comparison.Image);
        Assert.True(comparison.Image!.Added > 0);
        Assert.Equal(0x89, comparison.Image.Difference[0]);

        var same = library.Compare("a", 2, null);
        Assert.True(same.Same);
    }

    [Fact]
    public async Task Viele_Benutzer_gleichzeitig_vergeben_nie_dieselbe_Versionsnummer()
    {
        // Sperrsicher bei mehreren Benutzern: jeder Schreibvorgang läuft unter der Schreibsperre der Bibliothek
        Create().Add("a", Label("0"), "");
        const int writers = 4, each = 5;
        var tasks = Enumerable.Range(0, writers).Select(w => Task.Run(() =>
        {
            var library = TemplateLibrary.Open(Root, new LibraryUser("user" + w, "PC"), Clock);
            for (int i = 0; i < each; i++) library.Commit("a", Label($"{w}-{i}"), $"{w}-{i}");
        })).ToArray();
        await Task.WhenAll(tasks);

        var history = TemplateLibrary.Open(Root, Anna).History("a");
        Assert.Equal(Enumerable.Range(1, 1 + writers * each), history.Select(v => v.Number));
        Assert.Equal(writers * each, history.Select(v => v.Comment).Where(c => c.Length > 0).Distinct().Count());
        foreach (var version in history)
            Assert.Equal(version.Sha256, Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(TemplateLibrary.Open(Root, Anna).ReadVersion("a", version.Number))).ToLowerInvariant());
    }

    [Fact]
    public void Gehaltene_Schreibsperre_laesst_andere_mit_Meldung_warten()
    {
        var library = Create();
        library.Add("a", Label("0"), "");
        using (LibraryWriteLock.Acquire(library.Root, TimeSpan.FromSeconds(1)))
        {
            var quick = TemplateLibrary.Open(Root, Ben, Clock).WithLockTimeout(TimeSpan.FromMilliseconds(200));
            var ex = Assert.Throws<LibraryException>(() => quick.SetTags("a", ["x"]));
            Assert.Equal(LibraryErrorKind.Busy, ex.Kind);
            Assert.Equal("library.busy", ex.Code);
        }
        library.SetTags("a", ["x"]);
    }

    [Fact]
    public void Verbindungspruefung_meldet_Erreichbarkeit_Schreibrecht_und_Anzahl()
    {
        var missing = TemplateLibrary.Check(_temp.File("fehlt"));
        Assert.False(missing.Exists);
        Assert.NotNull(missing.Problem);

        Directory.CreateDirectory(Root);
        File.WriteAllBytes(Path.Combine(Root, "alt.plakette"), Label("x"));
        var plain = TemplateLibrary.Check(Root);
        Assert.True(plain.Exists);
        Assert.False(plain.IsLibrary);
        Assert.Equal(1, plain.Templates);
        Assert.NotNull(plain.Problem);

        var library = Create();
        var check = TemplateLibrary.Check(Root);
        Assert.True(check.IsLibrary);
        Assert.True(check.CanWrite);
        Assert.Null(check.Problem);
        // Vorhandene Datei ohne Version: neu, beim Einchecken Version 1
        var entry = Assert.Single(library.List());
        Assert.Null(entry.Latest);
        Assert.True(entry.Modified);
        Assert.Equal(1, library.Commit("alt", "übernommen").Number);
    }

    [Fact]
    public void Relativer_Pfad_einer_Datei_in_der_Bibliothek()
    {
        var library = Create();
        Assert.Equal("a/b.plakette", library.RelativeOf(Path.Combine(Root, "a", "b.plakette")));
        Assert.Null(library.RelativeOf(_temp.File("anders.plakette")));
        Assert.Null(library.RelativeOf(Path.Combine(Root, ".plakette-bibliothek", "x.plakette")));
    }
}
