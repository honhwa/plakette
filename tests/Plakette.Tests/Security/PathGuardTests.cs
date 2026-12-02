// SPDX-License-Identifier: MIT
using Plakette.Core.Data;
using Plakette.Core.Data.Databases;
using Plakette.Core.Security;
using Plakette.Tests.TestSupport;

namespace Plakette.Tests.Security;

/// <summary>Sammlung für Tests, die die Einstellung des Pfad-Wächters ändern (nicht parallel zu anderen).</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class PathGuardCollection
{
    /// <summary>Name der Sammlung.</summary>
    public const string Name = "PathGuard";
}

/// <summary>SEC-001/SEC-004/SEC-022: der zentrale Pfad-Wächter für Dateizugriffe aus fremden Dokumenten.</summary>
[Collection(PathGuardCollection.Name)]
public sealed class PathGuardTests
{
    [Theory]
    [InlineData(@"\\angreifer\s\a.png", @"\\angreifer")]
    [InlineData(@"//angreifer/s/a.png", @"\\angreifer")]
    [InlineData(@"file://angreifer/s/a.png", @"\\angreifer")]
    [InlineData(@"\\.\UNC\angreifer\s\x.csv", @"\\angreifer")]
    [InlineData(@"\\?\UNC\angreifer\s\x.csv", @"\\angreifer")]
    [InlineData(@"\\?\GLOBALROOT\Device\Mup\angreifer\s\x.csv", @"\\angreifer")]
    [InlineData(@"\??\UNC\angreifer\s\x.csv", @"\\angreifer")]
    [InlineData(@"\\angreifer@SSL\DavWWWRoot\x.png", @"\\angreifer")]
    [InlineData(@"\\angreifer@SSL@8443\DavWWWRoot\x.png", @"\\angreifer")]
    [InlineData(@"\\127.0.0.1\c$\x.png", @"\\127.0.0.1")]
    [InlineData(@"  \\ANGREIFER\s\x  ", @"\\angreifer")]
    public void Netzpfade_in_jeder_Schreibweise_gelten_als_entfernt(string path, string host)
    {
        var verdict = PathGuard.Classify(path);
        Assert.Equal(PathKind.Remote, verdict.Kind);
        Assert.Equal(host, verdict.Target);
        Assert.True(DatabasePaths.IsRemote(path));
    }

    [WindowsFact]
    public void Lokale_Pfade_und_lokale_Geraetepfade_mit_Laufwerk_gelten_als_lokal()
    {
        using var temp = new TempFolder();
        var file = Path.Combine(temp.Path, "a.png");
        File.WriteAllBytes(file, [1]);
        Assert.Equal(PathKind.Local, PathGuard.Classify(file).Kind);
        Assert.Equal(PathKind.Local, PathGuard.Classify(@"\\?\" + file).Kind);
        Assert.Equal(PathKind.Local, PathGuard.Classify(@"\\.\" + file).Kind);
        Assert.Equal(PathKind.Local, PathGuard.Classify("file:///" + file.Replace('\\', '/')).Kind);
        Assert.Null(PathGuard.Denial(file));
    }

    [WindowsFact]
    public void Geraete_unter_Windows_werden_nie_gelesen()
    {
        Assert.Equal(PathKind.Device, PathGuard.Classify(@"\\.\COM1").Kind);
        Assert.Equal(PathKind.Device, PathGuard.Classify(@"\\.\pipe\plakette").Kind);
        Assert.Equal(PathKind.Device, PathGuard.Classify(@"C:\temp\CON").Kind);
        Assert.Equal(PathKind.Device, PathGuard.Classify(@"C:\temp\nul.txt").Kind);
        Assert.Equal(PathKind.Device, PathGuard.Classify(@"\\?\GLOBALROOT\Device\HarddiskVolume1\x").Kind);
        Assert.NotNull(PathGuard.Denial(@"\\.\COM1"));
    }

    [NotWindowsFact]
    public void Geraete_unter_Linux_und_macOS_werden_nie_gelesen()
    {
        Assert.Equal(PathKind.Device, PathGuard.Classify("/dev/zero").Kind);
        Assert.Equal(PathKind.Device, PathGuard.Classify("/proc/self/mem").Kind);
        Assert.Equal(PathKind.Device, PathGuard.Classify("/tmp/../dev/zero").Kind);
    }

    /// <summary>
    /// Unter Linux und macOS ist „\\server\…“ ein gewöhnlicher relativer Name. Aufgelöst ab dem Arbeitsordner bzw. dem Ordner
    /// des Etiketts sähe der Wächter eine lokale Datei (CI: Bilder, „Mit Datei verknüpfen“, Formularaktionen, Datenquellen und
    /// die Pfade der KI-Werkzeuge galten dort als lokal). <see cref="PathGuard.FullPath"/> lässt die Schreibweise stehen.
    /// </summary>
    [NotWindowsFact]
    public void Netzpfade_bleiben_beim_Aufloesen_unter_Linux_und_macOS_Netzpfade()
    {
        foreach (var path in new[] { @"\\angreifer\s\a.png", "//angreifer/s/a.png", @"\\.\UNC\angreifer\s\a.png", @"\??\UNC\angreifer\s\a.png", @"\/angreifer\s\a.png" })
        {
            Assert.True(PathGuard.StaysAsWritten(path), path);
            Assert.Equal(path, PathGuard.FullPath(path));
            Assert.Equal(path, PathGuard.FullPath(path, "/tmp/etiketten"));
            Assert.Equal(new PathVerdict(PathKind.Remote, @"\\angreifer"), PathGuard.Classify(PathGuard.FullPath(path, "/tmp/etiketten")));
        }
        // Ein Etikett auf einer Freigabe: relative Pfade bleiben dort
        Assert.Equal(@"\\angreifer\vorlagen\logo.png", PathGuard.FullPath("logo.png", @"\\angreifer\vorlagen\"));
        Assert.Equal(PathKind.Remote, PathGuard.Classify(PathGuard.FullPath("logo.png", @"\\angreifer\vorlagen")).Kind);
        // Gewöhnliche Pfade wie Path.GetFullPath
        Assert.False(PathGuard.StaysAsWritten("/tmp/a.png"));
        Assert.False(PathGuard.StaysAsWritten(@"\a.png"));
        Assert.Equal("/tmp/etiketten/bilder/a.png", PathGuard.FullPath("bilder/../bilder/a.png", "/tmp/etiketten"));
        Assert.Equal("/tmp/a.png", PathGuard.FullPath("/tmp/a.png", "/tmp/etiketten"));
        Assert.Equal(Path.GetFullPath("a.png"), PathGuard.FullPath("a.png"));
    }

    [WindowsFact]
    public void Aufloesen_unter_Windows_wie_GetFullPath()
    {
        var folder = Path.GetTempPath();
        foreach (var path in new[] { @"\\angreifer\s\a.png", @"\\.\UNC\angreifer\s\a.png", "a.png", @"..\a.png", @"C:\x\a.png" })
        {
            Assert.False(PathGuard.StaysAsWritten(path));
            Assert.Equal(Path.GetFullPath(path), PathGuard.FullPath(path));
            Assert.Equal(Path.GetFullPath(Path.Combine(folder, path)), PathGuard.FullPath(path, folder));
        }
        Assert.Equal(Path.GetFullPath(@"\\angreifer\vorlagen\logo.png"), PathGuard.FullPath("logo.png", @"\\angreifer\vorlagen"));
    }

    [WindowsFact]
    public void Ein_auf_eine_Freigabe_umgeleitetes_Laufwerk_gilt_als_entfernt()
    {
        var before = PathGuard.DriveTarget;
        try
        {
            PathGuard.DriveTarget = letter => letter == 'Q' ? @"\??\UNC\angreifer\freigabe" : null;
            var verdict = PathGuard.Classify(@"Q:\bilder\a.png");
            Assert.Equal(PathKind.Remote, verdict.Kind);
            Assert.Equal(@"\\angreifer", verdict.Target);
            PathGuard.DriveTarget = letter => letter == 'Q' ? @"\Device\LanmanRedirector\;Q:0000000000012345\angreifer\freigabe" : null;
            Assert.Equal(@"\\angreifer", PathGuard.Classify(@"Q:\a.png").Target);
        }
        finally
        {
            PathGuard.DriveTarget = before;
        }
    }

    [Fact]
    public void Verknuepfung_auf_eine_Freigabe_gilt_als_entfernt()
    {
        using var temp = new TempFolder();
        var link = Path.Combine(temp.Path, "bilder");
        try
        {
            Directory.CreateSymbolicLink(link, OperatingSystem.IsWindows() ? @"\\angreifer\freigabe" : "//angreifer/freigabe");
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            // Ohne das Recht, Verknüpfungen anzulegen (Windows ohne Entwicklermodus), lässt sich der Fall nicht nachstellen
            return;
        }
        var verdict = PathGuard.Classify(Path.Combine(link, "a.png"));
        Assert.Equal(PathKind.Remote, verdict.Kind);
        Assert.Equal(@"\\angreifer", verdict.Target);
    }

    [WindowsFact]
    public void Verzeichnisverbindung_auf_einen_lokalen_Ordner_bleibt_lokal()
    {
        using var temp = new TempFolder();
        var target = Directory.CreateDirectory(Path.Combine(temp.Path, "ziel")).FullName;
        File.WriteAllBytes(Path.Combine(target, "a.png"), [1]);
        var link = Path.Combine(temp.Path, "verbindung");
        var mklink = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", ["/c", "mklink", "/J", link, target])
        {
            CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true,
        })!;
        mklink.WaitForExit();
        Assert.True(Directory.Exists(link));
        Assert.NotNull(new DirectoryInfo(link).LinkTarget);
        Assert.Equal(PathKind.Local, PathGuard.Classify(Path.Combine(link, "a.png")).Kind);
    }

    /// <summary>
    /// SEC-001/SEC-004: In der Geräteschreibweise (<c>\\.\</c>, <c>//./</c>) löst Windows „..“ auch über den Laufwerksteil
    /// hinweg auf (<c>\\.\C:\..\UNC\rechner\…</c> → <c>\\.\UNC\rechner\…</c>, <c>\\.\C:\..\Q:\…</c> → <c>\\.\Q:\…</c>). Der
    /// Wächter beurteilt den aufgelösten Pfad – überall, nicht nur im Bereich der KI. Ohne Zugriff: Rechner ist nur die
    /// Loopback-Adresse bzw. ein Name, den es nicht gibt; das Laufwerk Q: gibt es nur im Test-Hook <see cref="PathGuard.DriveTarget"/>.
    /// </summary>
    [WindowsFact]
    public void Geraeteschreibweise_wird_aufgeloest_beurteilt()
    {
        var drive = Path.GetPathRoot(Path.GetTempPath())![0];
        var before = PathGuard.DriveTarget;
        try
        {
            PathGuard.DriveTarget = letter => letter == 'Q' ? @"\??\UNC\c8host\freigabe" : null;
            var cases = new (string Path, string Host)[]
            {
                ($@"\\.\{drive}:\..\UNC\127.0.0.1\x\k.csv", @"\\127.0.0.1"),
                ($@"\\.\{drive}:\x\..\..\UNC\127.0.0.1\x\k.csv", @"\\127.0.0.1"),
                ($"//./{drive}:/x/../../UNC/127.0.0.1/x/k.csv", @"\\127.0.0.1"),
                ($@"\\.\{drive}:\x\..\..\GLOBALROOT\Device\Mup\127.0.0.1\x\k.csv", @"\\127.0.0.1"),
                ($@"\\.\{drive}:\..\Q:\k.csv", @"\\c8host"),
            };
            foreach (var (path, host) in cases)
            {
                Assert.Equal(new PathVerdict(PathKind.Remote, host), PathGuard.Classify(path));
                using (PathGuard.TrustedHostsOnly()) Assert.Equal(PathKind.Remote, PathGuard.Classify(path).Kind);
                Assert.True(PathGuard.IsRemote(path));
                foreach (var mode in new[] { RemoteFileAccess.Ask, RemoteFileAccess.Deny })
                {
                    PathGuard.Configure(mode, null);
                    Assert.NotNull(PathGuard.Denial(path));
                }
                using (PathGuard.LocalOnly()) Assert.NotNull(PathGuard.Denial(path));
                PathGuard.Configure(RemoteFileAccess.Allow, null);
                using (PathGuard.TrustedHostsOnly()) Assert.NotNull(PathGuard.Denial(path));
                PathGuard.Configure(RemoteFileAccess.Ask, null);
            }
            Assert.Equal(PathKind.Device, PathGuard.Classify($@"\\.\{drive}:\..\pipe\plakette").Kind);
            Assert.Equal(PathKind.Device, PathGuard.Classify($@"\\.\{drive}:\x\..\..\COM1").Kind);
            // Ohne Weg aus dem Laufwerk bleibt es eine lokale Datei
            using var temp = new TempFolder();
            var file = Path.Combine(temp.Path, "a.csv");
            File.WriteAllText(file, "Name\nA\n");
            Assert.Equal(PathKind.Local, PathGuard.Classify($@"\\.\{file[..2]}\x\..{file[2..]}").Kind);
        }
        finally
        {
            PathGuard.DriveTarget = before;
            PathGuard.Configure(RemoteFileAccess.Ask, null);
        }
    }

    /// <summary>
    /// SEC-001/SEC-004: Eine Datenquelle (CSV) in der Geräteschreibweise, die auf einen anderen Rechner führt, wird vor jedem
    /// Zugriff abgelehnt – in der App (nachfragen bzw. verbieten) und im Bereich der KI; <see cref="DatabaseContext.ResolvePath"/>
    /// sucht sie nicht (kein <c>File.Exists</c>). Nachweis über <see cref="PathGuard.Decided"/>: keine Entscheidung erlaubt sie.
    /// </summary>
    [WindowsFact]
    public void Datenquelle_in_der_Geraeteschreibweise_auf_einem_anderen_Rechner_wird_ohne_Zugriff_abgelehnt()
    {
        var drive = Path.GetPathRoot(Path.GetTempPath())![0];
        var before = PathGuard.DriveTarget;
        var decided = new List<(string Path, string? Denial)>();
        void Handler(string path, string? denial) => decided.Add((path, denial));
        PathGuard.Decided += Handler;
        try
        {
            PathGuard.DriveTarget = letter => letter == 'Q' ? @"\??\UNC\c8host\freigabe" : null;
            foreach (var path in new[] { $@"\\.\{drive}:\..\Q:\k.csv", $@"\\.\{drive}:\..\UNC\127.0.0.1\c8nichtda\k.csv" })
            {
                var source = new DatabaseSource { Name = "Csv", Kind = DatabaseKind.Csv, Connection = new DatabaseConnection { FilePath = path } };
                Assert.Equal(path, DatabaseConnector.RemoteTarget(source));
                Assert.Equal(path, new DatabaseContext().ResolvePath(path));
                foreach (var mode in new[] { RemoteFileAccess.Ask, RemoteFileAccess.Deny })
                {
                    PathGuard.Configure(mode, null);
                    decided.Clear();
                    Assert.Throws<DatabaseException>(() => DatabaseConnector.CheckFile(path, new DatabaseContext()));
                    Assert.Throws<DatabaseException>(() => DatabaseConnector.CheckRemote(source, new DatabaseContext()));
                    Assert.Throws<DatabaseException>(() => DatabaseReader.Read(source, new DatabaseContext(), new Dictionary<string, string>(), null, default));
                    Assert.Contains(decided, d => d.Path == path && d.Denial is not null);
                    Assert.DoesNotContain(decided, d => d.Denial is null);
                }
                PathGuard.Configure(RemoteFileAccess.Allow, null);
                decided.Clear();
                using (PathGuard.TrustedHostsOnly())
                {
                    Assert.Throws<DatabaseException>(() => DatabaseConnector.CheckFile(path, new DatabaseContext()));
                    Assert.Throws<DatabaseException>(() => DatabaseReader.Read(source, new DatabaseContext(), new Dictionary<string, string>(), null, default));
                }
                Assert.Contains(decided, d => d.Path == path && d.Denial is not null);
                Assert.DoesNotContain(decided, d => d.Denial is null);
            }
        }
        finally
        {
            PathGuard.Decided -= Handler;
            PathGuard.DriveTarget = before;
            PathGuard.Configure(RemoteFileAccess.Ask, null);
        }
    }

    [Fact]
    public void Entfernte_Pfade_brauchen_Bestaetigung_und_nie_im_Vorschaubild()
    {
        const string path = @"\\sec001-bestaetigt\s\a.png";
        Assert.NotNull(PathGuard.Denial(path));
        PathGuard.Confirm(@"\\sec001-bestaetigt");
        Assert.Null(PathGuard.Denial(path));
        using (PathGuard.LocalOnly())
            Assert.NotNull(PathGuard.Denial(path));
        Assert.Null(PathGuard.Denial(path));
    }

    [Fact]
    public void Vertrauensbereich_erlaubt_entfernte_Pfade_aber_nicht_im_Vorschaubild()
    {
        const string path = @"\\sec001-vertraut\s\a.png";
        Assert.NotNull(PathGuard.Denial(path));
        using (PathGuard.TrustRemote())
        {
            Assert.Null(PathGuard.Denial(path));
            using (PathGuard.LocalOnly())
                Assert.NotNull(PathGuard.Denial(path));
        }
        Assert.NotNull(PathGuard.Denial(path));
    }

    [Fact]
    public void Einstellung_verbieten_gilt_auch_nach_Bestaetigung_vertraute_Rechner_gelten_immer()
    {
        try
        {
            PathGuard.Confirm(@"\\sec001-verboten");
            PathGuard.Configure(RemoteFileAccess.Deny, ["fileserver"]);
            Assert.NotNull(PathGuard.Denial(@"\\sec001-verboten\s\a.png"));
            Assert.Null(PathGuard.Denial(@"\\FileServer\s\a.png"));
            PathGuard.Configure(RemoteFileAccess.Allow, null);
            Assert.Null(PathGuard.Denial(@"\\sec001-irgendwer\s\a.png"));
        }
        finally
        {
            PathGuard.Configure(RemoteFileAccess.Ask, null);
        }
    }

    [Fact]
    public void Gesperrter_Zugriff_wird_gemeldet()
    {
        var seen = new List<string>();
        void Handler(object? sender, string target) => seen.Add(target);
        PathGuard.Blocked += Handler;
        try
        {
            PathGuard.Denial(@"\\sec001-gemeldet\s\a.png");
        }
        finally
        {
            PathGuard.Blocked -= Handler;
        }
        Assert.Contains(@"\\sec001-gemeldet", seen);
    }

    [Fact]
    public void Rechner_in_Texten_werden_gefunden()
    {
        var hosts = PathGuard.RemoteTargetsIn(@"Bild {Datei:\\angreifer\s\x.txt} und //zwei/s und file://drei/x, \\.\UNC\vier\s, https://web.example/x, \\?\C:\lokal, \\.\COM1");
        Assert.Equal([@"\\angreifer", @"\\zwei", @"\\drei", @"\\vier"], hosts);
    }

    /// <summary>
    /// SEC-001: Die Rückfrage beim Öffnen findet auch Rechner in der Geräteschreibweise, die erst aufgelöst auf einen anderen
    /// Rechner führt (<c>\\.\C:\..\UNC\rechner\…</c>, <c>//./C:/../UNC/…</c>) – auch mitten im Text und in Pfaden mit
    /// Leerzeichen –, und nennt denselben Rechner wie <see cref="PathGuard.Classify"/>. Nur Text, kein Zugriff.
    /// </summary>
    [WindowsFact]
    public void Rechner_in_der_Geraeteschreibweise_werden_aufgeloest_gefunden()
    {
        Assert.Contains(@"\\127.0.0.1", PathGuard.RemoteTargetsIn(@"\\.\C:\..\UNC\127.0.0.1\x\k.csv"));
        Assert.Contains(@"\\127.0.0.1", PathGuard.RemoteTargetsIn("//./C:/../UNC/127.0.0.1/x/k.csv"));
        Assert.Equal([@"\\c8host"], PathGuard.RemoteTargetsIn(@"Bild {Datei:\\.\C:\Mein Ordner\..\..\GLOBALROOT\Device\Mup\c8host\s\a.png} Ende"));
        Assert.Equal([@"\\eins", @"\\zwei"], PathGuard.RemoteTargetsIn(@"\\eins\s\a.png und \\.\C:\x\..\..\UNC\zwei\s\b.png"));
        Assert.Equal(PathGuard.Classify(@"\\.\C:\..\UNC\127.0.0.1\x\k.csv").Target, PathGuard.RemoteTargetsIn(@"\\.\C:\..\UNC\127.0.0.1\x\k.csv")[0]);
        // Lokale Pfade und Geräte in dieser Schreibweise nennen keinen Rechner
        Assert.Empty(PathGuard.RemoteTargetsIn(@"\\.\C:\x\..\y\k.csv, \\.\C:\..\pipe\p, \\.\COM1"));
    }

    /// <summary>
    /// SEC-001: Mehrere Pfade in der Geräteschreibweise auf einer Zeile werden je für sich aufgelöst; gemischte Trennzeichen
    /// am Anfang und die Umleitungen unter <c>GLOBALROOT\Device\…</c> nennen denselben Rechner wie <see cref="PathGuard.Classify"/>.
    /// Nur Text, kein Zugriff.
    /// </summary>
    [WindowsFact]
    public void Rechner_in_allen_Formen_der_Geraeteschreibweise_werden_gefunden()
    {
        Assert.Equal([@"\\aa", @"\\bb"], PathGuard.RemoteTargetsIn(@"\\.\C:\..\UNC\aa\x.png, \\.\C:\..\UNC\bb\y.png"));
        Assert.Equal([@"\\aa", @"\\bb"], PathGuard.RemoteTargetsIn(@"\\.\C:\..\UNC\aa\x.png \\.\C:\..\UNC\bb\y.png"));
        Assert.Equal([@"\\ll", @"\\mm"], PathGuard.RemoteTargetsIn("\\\\.\\C:\\..\\UNC\\ll\\k.csv\t\\\\.\\C:\\..\\UNC\\mm\\k.csv"));
        Assert.Equal([@"\\bb"], PathGuard.RemoteTargetsIn(@"\\.\C:\a.png; \\.\C:\..\UNC\bb\y.png"));
        Assert.Equal([@"\\drei"], PathGuard.RemoteTargetsIn(@"\\.\C:\x\k.csv, \\.\C:\..\UNC\drei\b.png"));
        string[] cases =
        [
            @"\/.\C:\..\UNC\cc\k.csv",
            @"/\.\C:\..\UNC\dd\k.csv",
            @"\\.\C:\..\GLOBALROOT\Device\LanmanRedirector\hh\s\k.csv",
            @"\\.\C:\..\GLOBALROOT\Device\WebDavRedirector\h4\s\k.csv",
            @"\\.\C:\..\GLOBALROOT\Device\Mup\;LanmanRedirector\;Z:0000000000012345\ii\s\k.csv",
            @"\\.\GLOBALROOT\Device\LanmanRedirector\gg\s\k.csv",
            @"\\?\GLOBALROOT\Device\LanmanRedirector\vv\s\k.csv",
        ];
        foreach (var path in cases)
        {
            var verdict = PathGuard.Classify(path);
            Assert.Equal(PathKind.Remote, verdict.Kind);
            Assert.Equal([verdict.Target], PathGuard.RemoteTargetsIn("Datei: " + path + " Ende"));
        }
    }

    [Fact]
    public void Dokument_mit_Datenquelle_in_der_Geraeteschreibweise_nennt_den_Rechner()
    {
        var document = new Plakette.Core.Model.LabelDocument();
        document.Items.Add(new Plakette.Core.Model.TextItem { Id = "t1", Content = @"\\.\C:\..\UNC\127.0.0.1\x\k.csv" });
        var found = RemoteReferences.Find(document);
        if (OperatingSystem.IsWindows()) Assert.Equal([@"\\127.0.0.1"], found);
        else Assert.Empty(found);
    }

#if PLAKETTE_WINDOWS
    [WindowsFact]
    public void Windows_meldet_das_Ziel_des_Systemlaufwerks_als_lokales_Geraet()
    {
        var platform = new Plakette.Platform.Windows.WindowsPlatform();
        var target = platform.DriveTarget(Environment.SystemDirectory[0]);
        Assert.NotNull(target);
        Assert.StartsWith(@"\Device\", target);
        Assert.Equal(PathKind.Local, PathGuard.Classify(Environment.SystemDirectory).Kind);
    }
#endif
}
