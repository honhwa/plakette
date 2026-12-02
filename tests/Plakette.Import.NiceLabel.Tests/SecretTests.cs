// SPDX-License-Identifier: MIT
using System.Text;
using System.Text.RegularExpressions;
using Plakette.Import.NiceLabel.Security;
using Plakette.Import.NiceLabel.Serialization;

namespace Plakette.Import.NiceLabel.Tests;

/// <summary>
/// Passwörter erscheinen nie in Log, Bericht, Modell oder Fehlermeldung; ein eingebautes Passwort gibt es nicht – weder im
/// Modul noch sonst im Repository.
/// </summary>
public sealed partial class SecretTests
{
    private const string UserZipPassword = "Kunden-Passwort-7781";
    private const string UserLabelPassword = "Etikett-Geheim-993";
    private const string UserKey = "Kq9!";

    private static IEnumerable<(string Name, Func<ImportOptions, ImportResult> Run)> Scenarios()
    {
        yield return ("Erfolg", o => NiceLabelImporter.Import(new MemoryStream(TestContainers.Zip(SyntheticFixture.Build(), UserZipPassword)), "Alles.nlbl", o));
        yield return ("falsches Passwort", o => NiceLabelImporter.Import(new MemoryStream(TestContainers.Zip(TestContainers.Minimal(), "anderes-Passwort-123")), "x.nlbl", o));
        // Container mit dem Testpasswort, übergeben ist ein anderes (das des Benutzers): abgelehnt, keins der beiden im Text
        yield return ("Testpasswort, Benutzerpasswort falsch", o => NiceLabelImporter.Import(new MemoryStream(TestContainers.Zip(TestContainers.Minimal())), "x.nlbl", o));
        yield return ("kein Zip", o => NiceLabelImporter.Import(new MemoryStream(Encoding.UTF8.GetBytes("PK kaputt")), "x.nlbl", o));
        yield return ("lbl geschützt", o => NiceLabelImporter.Import(new MemoryStream(LblTests.ProtectedLbl("geheim", UserKey)), "x.lbl", o));
        yield return ("Zeitlimit", o => { o.Timeout = TimeSpan.Zero; return NiceLabelImporter.Import(new MemoryStream(TestContainers.Zip(TestContainers.Minimal(), UserZipPassword)), "x.nlbl", o); });
    }

    public static TheoryData<int> ScenarioIndexes => new(Enumerable.Range(0, Scenarios().Count()));

    [Theory]
    [MemberData(nameof(ScenarioIndexes))]
    public void Kein_Passwort_in_Log_Bericht_Modell_und_Meldung(int index)
    {
        var log = new StringBuilder();
        var o = new ImportOptions { ZipPassword = UserZipPassword, LabelPassword = UserLabelPassword, LblPasswordKey = UserKey, Log = m => log.AppendLine(m) };
        var (_, run) = Scenarios().ElementAt(index);
        var r = run(o);
        var everything = string.Join("\n",
            log.ToString(),
            r.Message ?? "",
            ReportText.Format(r),
            ImportJson.Serialize(r.Report),
            ImportJson.Serialize(r, includeDocument: true, includeBinary: true),
            o.ToString());
        foreach (var secret in new[] { UserZipPassword, UserLabelPassword, UserKey, TestContainers.TestPassword })
            Assert.DoesNotContain(secret, everything, StringComparison.Ordinal);
        Assert.NotEmpty(log.ToString());
    }

    [Fact]
    public void Ohne_Passwort_wird_ein_verschluesselter_Container_abgelehnt()
    {
        var zip = TestContainers.Zip(TestContainers.Minimal());
        var r = NiceLabelImporter.Import(new MemoryStream(zip), "x.nlbl");
        Assert.Equal(ImportStatus.Abgelehnt, r.Status);
        Assert.Equal(ImportFailure.ContainerPasswordRequired, r.Failure);
        Assert.Equal(ImportFailure.ContainerPasswordRequired, NiceLabelImporter.Import(new MemoryStream(zip), "x.nlbl", new ImportOptions { ZipPassword = "" }).Failure);
        Assert.Equal(ImportFailure.WrongContainerPassword, NiceLabelImporter.Import(new MemoryStream(zip), "x.nlbl", new ImportOptions { ZipPassword = "falsch-0815" }).Failure);
        Assert.True(NiceLabelImporter.Import(new MemoryStream(zip), "x.nlbl", TestContainers.WithTestPassword()).Succeeded);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(6)]
    public void Beschaedigte_verschluesselte_Daten_heissen_beschaedigt_nicht_Passwort_falsch(int level)
    {
        // Ein großer Eintrag, verschlüsselt mit dem Testpasswort; mitten in seinen Daten werden Bytes gekippt
        var entries = TestContainers.Minimal();
        entries["Formats/Gross"] = Encoding.ASCII.GetBytes(string.Concat(Enumerable.Range(0, 4000).Select(i => (char)('A' + i * 7919 % 26))));
        var zip = TestContainers.Zip(entries, level: level);
        var name = Encoding.ASCII.GetBytes("Formats/Gross");
        int header = zip.AsSpan().IndexOf(name);
        Assert.True(header > 0);
        for (int i = header + 200; i < header + 400; i++) zip[i] ^= 0x5A;

        var r = NiceLabelImporter.Import(new MemoryStream(zip), "x.nlbl", TestContainers.WithTestPassword());
        Assert.Equal(ImportFailure.Corrupt, r.Failure);

        // Über die Schnittstelle der App: gewöhnlicher Fehler, keine Nachfrage nach dem Passwort
        var ex = Assert.Throws<Plakette.Core.Extensibility.LabelImportException>(() => PlaketteSupport.ImportBytes(zip, "x.nlbl"));
        Assert.Equal(Plakette.Core.Extensibility.ImportProblem.None, ex.Problem);
        Assert.DoesNotContain(TestContainers.TestPassword, ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Entpackte_Loesung_und_unverschluesselter_Container_brauchen_kein_Passwort()
    {
        Assert.True(NiceLabelImporter.Import(new MemoryStream(TestContainers.Zip(TestContainers.Minimal(), password: null)), "x.nlbl").Succeeded);
        var dir = Directory.CreateTempSubdirectory("nlbl-slnx-");
        try
        {
            foreach (var (name, data) in TestContainers.Minimal())
            {
                var path = Path.Combine(dir.FullName, name);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllBytes(path, data);
            }
            var r = NiceLabelImporter.Import(Path.Combine(dir.FullName, "Test.slnx"));
            Assert.True(r.Succeeded, r.Message);
        }
        finally { dir.Delete(true); }
    }

    /// <summary>Passwortquelle, die die Abfragen des Containerpassworts zählt und auf Wunsch scheitert (wie eine unlesbare Passwortdatei).</summary>
    private sealed class CountingSource(string? password, Exception? failure = null) : Plakette.Core.Extensibility.ISecretSource
    {
        internal int ContainerCalls { get; private set; }

        public Plakette.Core.Extensibility.SecretValue? Get(string moduleId, string key)
        {
            if (key != Mapping.NiceLabelLabelImporter.ZipPasswordKey) return null;
            ContainerCalls++;
            if (failure is not null) throw failure;
            return password is null ? null : new Plakette.Core.Extensibility.SecretValue(password);
        }
    }

    [Fact]
    public void Containerpasswort_wird_nur_fuer_verschluesselte_Container_abgefragt()
    {
        var failing = new CountingSource(null, new Plakette.Core.Extensibility.LabelImportException("Passwortquelle nicht lesbar"));
        var options = new Plakette.Core.Extensibility.ImportOptions { Secrets = failing };
        var open = TestContainers.Zip(TestContainers.Minimal(), password: null);
        var others = new (string Name, byte[] Data)[]
        {
            ("offen.nlbl", open),
            ("offen.nsln", open),
            ("alt.lbl", new CfbBuilder().Add("Contents", LblTests.Contents(texts: ["T", "K", "A"])).Build()),
            ("alt.xff", Encoding.UTF8.GetBytes(XffTests.Xff)),
        };
        foreach (var (name, data) in others)
            Assert.NotNull(PlaketteSupport.ImportBytes(data, name, options).Document);
        using (var dir = new PlaketteSupport.TempDir())
        {
            foreach (var (name, data) in TestContainers.Minimal())
            {
                var path = dir.File(name);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllBytes(path, data);
            }
            var slnx = Plakette.Core.Extensibility.LabelImport.ImportFile(PlaketteSupport.Catalog(), dir.File("Test.slnx"), options, CancellationToken.None);
            Assert.NotNull(slnx.Document);
        }
        Assert.Equal(0, failing.ContainerCalls);

        // Verschlüsselter Container: die Quelle wird genau einmal gefragt, ihr Fehler kommt unverändert an (keine „beschädigte Datei“)
        var encrypted = TestContainers.Zip(TestContainers.Minimal());
        var ex = Assert.Throws<Plakette.Core.Extensibility.LabelImportException>(() => PlaketteSupport.ImportBytes(encrypted, "zu.nlbl", options));
        Assert.Equal("Passwortquelle nicht lesbar", ex.Message);
        Assert.Equal(1, failing.ContainerCalls);

        var counting = new CountingSource(TestContainers.TestPassword);
        Assert.NotNull(PlaketteSupport.ImportBytes(encrypted, "zu.nlbl", new Plakette.Core.Extensibility.ImportOptions { Secrets = counting }).Document);
        Assert.Equal(1, counting.ContainerCalls);
    }

    [Fact]
    public void Nachgeladenes_Passwort_wird_ab_dann_aus_Bericht_und_Log_entfernt()
    {
        var calls = 0;
        var log = new StringBuilder();
        var o = new ImportOptions { ZipPasswordProvider = () => { calls++; return UserZipPassword; }, Log = m => log.AppendLine(m) };
        var report = new Reporting.ImportReport { FileName = "x.nlbl" };
        var ctx = new Xml.ReadContext(report, o, SecretScrubber.None, CancellationToken.None);
        Assert.Equal(UserZipPassword, ctx.ZipPassword());
        Assert.Equal(UserZipPassword, ctx.ZipPassword());
        Assert.Equal(1, calls);
        Assert.Equal(SecretScrubber.Mask, ctx.Scrubber.Scrub(UserZipPassword));
        Assert.Equal(SecretScrubber.Mask, report.Scrubber.Scrub(UserZipPassword));
        ctx.Log("Wert " + UserZipPassword);
        Assert.DoesNotContain(UserZipPassword, log.ToString(), StringComparison.Ordinal);
        Assert.Contains("gesetzt", o.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void Optionen_zeigen_keine_Passwoerter()
    {
        var o = new ImportOptions { ZipPassword = UserZipPassword, LabelPassword = UserLabelPassword };
        Assert.DoesNotContain(UserZipPassword, o.ToString(), StringComparison.Ordinal);
        Assert.Contains("gesetzt", o.ToString(), StringComparison.Ordinal);
        Assert.Null(new ImportOptions().ZipPassword);
        Assert.Contains("ZipPassword=keins", new ImportOptions().ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void Bereinigung_ersetzt_nur_uebergebene_Geheimnisse()
    {
        var s = SecretScrubber.For(UserZipPassword, null, UserLabelPassword);
        Assert.Equal("a *** b *** c", s.Scrub($"a {UserZipPassword} b {UserLabelPassword} c"));
        Assert.Equal("unverändert", SecretScrubber.None.Scrub("unverändert"));
    }

    /// <summary>Name der früheren Klasse mit eingebauten Werten (zusammengesetzt, damit diese Datei selbst nicht trifft).</summary>
    private static readonly string BuiltInSecretsName = "Default" + "Secrets";

    [GeneratedRegex(@"\b(?:const|static\s+readonly)\s+string\s+(\w*(?:Password|Passwort|Kennwort)\w*)\s*=\s*""[^""]+""")]
    private static partial Regex PasswordConstant();

    [GeneratedRegex(@"\b(?:Zip|Container)Password\s*(?:=>|=)\s*""[^""]*""")]
    private static partial Regex ZipPasswordLiteral();

    [GeneratedRegex(@"(?:Password|Passwort)\w*\s*\?\?\s*""[^""]+""")]
    private static partial Regex FallbackLiteral();

    /// <summary>Konstanten, die nur einen Namen tragen (Schlüssel, Umgebungsvariable, Datei, Option), keinen Wert.</summary>
    private static readonly string[] NameOnly = ["Key", "Variable", "File", "Option", "Name"];

    private static readonly string[] TextExtensions =
        [".cs", ".csproj", ".props", ".targets", ".sln", ".md", ".txt", ".json", ".xml", ".resx", ".axaml", ".ps1", ".py", ".sh", ".yml", ".yaml", ".wxs", ".csv", ".html", ".plakette"];

    [Fact]
    public void Repository_enthaelt_kein_eingebautes_Passwort()
    {
        var root = RepoRoot();
        if (root is null) Assert.Skip("Arbeitsstand des Repositorys nicht gefunden");
        var files = RepoFiles(root!).ToList();
        Assert.NotEmpty(files);
        var problems = new List<string>();
        foreach (var file in files)
        {
            var relative = Path.GetRelativePath(root!, file).Replace('\\', '/');
            if (Path.GetFileNameWithoutExtension(file).Equals(BuiltInSecretsName, StringComparison.OrdinalIgnoreCase)) problems.Add(relative + ": Datei mit eingebauten Geheimnissen");
            if (!TextExtensions.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase)) continue;
            var text = File.ReadAllText(file);
            if (text.Contains(BuiltInSecretsName, StringComparison.Ordinal)) problems.Add(relative + ": " + BuiltInSecretsName);
            // Im Quelltext der Programme: keine Passwort-Konstanten mit Wert und keine Rückfallwerte für das Container-Passwort
            if (relative.StartsWith("src/", StringComparison.Ordinal) && file.EndsWith(".cs", StringComparison.Ordinal))
            {
                foreach (Match m in PasswordConstant().Matches(text))
                    if (!NameOnly.Any(s => m.Groups[1].Value.EndsWith(s, StringComparison.Ordinal))) problems.Add(relative + ": Konstante " + m.Groups[1].Value);
                if (ZipPasswordLiteral().IsMatch(text)) problems.Add(relative + ": Container-Passwort mit festem Wert");
                if (FallbackLiteral().IsMatch(text))
                    problems.Add(relative + ": Rückfallwert neben einem Passwort");
            }
        }
        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
    }

    [Fact]
    public void Repository_enthaelt_das_Passwort_der_Original_Etiketten_nicht()
    {
        // Nur prüfbar, wenn das Passwort lokal vorliegt (Umgebungsvariable); es wird nie ausgegeben
        var secret = Samples.Password;
        if (secret is null) Assert.Skip($"{Samples.PasswordFileVariable} nicht gesetzt.");
        var root = RepoRoot();
        if (root is null) Assert.Skip("Arbeitsstand des Repositorys nicht gefunden");
        var needles = new[] { Encoding.UTF8.GetBytes(secret!), Encoding.Unicode.GetBytes(secret!) };
        var hits = RepoFiles(root!)
            .Where(f => new FileInfo(f).Length < 64 * 1024 * 1024)
            .Where(f => { var b = File.ReadAllBytes(f); return needles.Any(n => b.AsSpan().IndexOf(n) >= 0); })
            .Select(f => Path.GetRelativePath(root!, f))
            .ToList();
        Assert.True(hits.Count == 0, "Passwort gefunden in: " + string.Join(", ", hits));
    }

    /// <summary>
    /// Verweise auf interne Unterlagen in Kommentaren: zweistellige Kapitelnummern in Klammern oder vor einem Abschnitt,
    /// Kapitelangaben, die interne Beispielablage und verschleierte Bezeichner aus fremdem Code (einzelne Buchstaben mit Punkt).
    /// </summary>
    [GeneratedRegex(@"//.*(?:\((?:0[0-9])(?:, ?0[0-9])*\)|(?:0[0-9]|1[0-5]) ?§|Kapitel 1[0-9]|Doku[/\\][Bb]eispiele|\ba\.[a-d]\.[a-z]\b)")]
    private static partial Regex InternalReference();

    [Fact]
    public void Kommentare_des_Imports_nennen_keine_internen_Unterlagen()
    {
        var root = RepoRoot();
        if (root is null) Assert.Skip("Arbeitsstand des Repositorys nicht gefunden");
        var folders = new[] { "src/Plakette.Import.NiceLabel", "tests/Plakette.Import.NiceLabel.Tests", "tests/Plakette.Tests/Import/NiceLabel" };
        var problems = new List<string>();
        foreach (var folder in folders.Select(f => Path.Combine(root!, f)).Where(Directory.Exists))
        {
            foreach (var file in RepoFiles(folder).Where(f => f.EndsWith(".cs", StringComparison.Ordinal)))
            {
                var lines = File.ReadAllLines(file);
                for (int i = 0; i < lines.Length; i++)
                    if (InternalReference().IsMatch(lines[i])) problems.Add($"{Path.GetRelativePath(root!, file)}:{i + 1}");
            }
        }
        Assert.True(problems.Count == 0, "Verweis auf interne Unterlagen: " + string.Join(", ", problems));
    }

    /// <summary>Alle Dateien des Arbeitsstands ohne Build-Ausgaben, Git-Daten und lokale Einstellungen.</summary>
    private static IEnumerable<string> RepoFiles(string root)
    {
        var skip = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "bin", "obj", ".git", ".vs", ".claude", "TestResults", "node_modules" };
        var pending = new Stack<string>([root]);
        while (pending.Count > 0)
        {
            var dir = pending.Pop();
            foreach (var sub in Directory.EnumerateDirectories(dir))
                if (!skip.Contains(Path.GetFileName(sub))) pending.Push(sub);
            foreach (var file in Directory.EnumerateFiles(dir)) yield return file;
        }
    }

    private static string? RepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "Plakette.sln"))) return dir.FullName;
        return null;
    }
}
