// SPDX-License-Identifier: MIT
using System.Text;
using System.Text.Json.Nodes;
using Plakette.Core.Automation;
using Plakette.Core.Data;
using Plakette.Core.Data.Databases;
using Plakette.Core.Extensibility;
using Plakette.Core.Format;
using Plakette.Core.Model;
using Plakette.Core.Security;
using Plakette.Core.Settings;
using Plakette.Tests.Security;
using Plakette.Tests.TestSupport;

namespace Plakette.Tests.Ai;

/// <summary>
/// C9 Abnahme 5 und 6: Geheimnisse (eigenes Testpasswort, nie in einer Antwort oder im Protokoll, kein Passwortfeld) und Pfade
/// (andere Rechner ohne Zugriff abgelehnt, Überschreiben nur mit overwrite, nur in Schreibordnern, lesende Pfade nur mit
/// unterstützter Endung und bis 32 MiB ohne Lesen des Inhalts, Bilder und Datenbanken im Dokument auf fremden Rechnern
/// auch bei <c>files.remote = allow</c> ohne Zugriff abgelehnt – Nachweis über PathGuard.Decided und DriveTarget).
/// </summary>
[Collection(PathGuardCollection.Name)]
public sealed class McpSecurityTests
{
    // ================= Geheimnisse (SEC-041) =================

    [Fact]
    public async Task Import_mit_Passwort_aus_der_Ablage_verraet_es_nirgends()
    {
        var secrets = new MemorySecretStore();
        secrets.Set(ProtectedImporter.ImporterId, ProtectedImporter.Key, ProtectedImporter.TestPassword.AsSpan());
        await using var host = await McpTestHost.StartAsync(secrets: secrets, modules: ProtectedImporter.Catalog());
        var file = ProtectedImporter.WriteFile(host.Temp.File("versand.geschuetzt"));
        var texts = new StringBuilder();
        async Task<JsonObject> Call(string tool, object args)
        {
            var result = await host.CallAsync(tool, args);
            texts.AppendLine(McpTestHost.AllText(result));
            Assert.True(result.IsError != true, tool + ": " + McpTestHost.Text(result));
            return tool == "label_printer_code" ? [] : JsonNode.Parse(McpTestHost.Text(result))!.AsObject();
        }

        var imported = await Call("label_import", new { path = file });
        Assert.Equal(ProtectedImporter.ImporterId, (string?)imported["importer"]);
        var document = (string)imported["document"]!;
        foreach (var view in new[] { "outline", "full", "items", "setup", "data", "assets" })
            await Call("label_get", new { document, view });
        await Call("label_check", new { document });
        await Call("data_resolve", new { document });
        await Call("label_printer_code", new { document });
        await Call("plakette_status", new { });
        await Call("label_save", new { document, path = Path.Combine(host.Output, "versand.plakette") });
        texts.AppendLine(File.ReadAllText(host.Tools.ActivityLog.FilePath, Encoding.UTF8));

        Assert.DoesNotContain(ProtectedImporter.TestPassword, texts.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain(ProtectedImporter.TestPassword, File.ReadAllText(Path.Combine(host.Output, "versand.plakette"), Encoding.UTF8), StringComparison.Ordinal);
        // Falsches Format verlangt: Ablehnung mit Hinweis
        Assert.Equal(AutomationCodes.Argument, (string?)(await host.FailAsync("label_import", new { path = file, format = "zpl" }))["code"]);
    }

    [Fact]
    public async Task Ohne_Passwort_scheitert_der_Import_ohne_es_zu_nennen()
    {
        await using var host = await McpTestHost.StartAsync(modules: ProtectedImporter.Catalog());
        var file = ProtectedImporter.WriteFile(host.Temp.File("versand.geschuetzt"));
        var error = await host.FailAsync("label_import", new { path = file });
        Assert.Equal(AutomationCodes.ImportFailed, (string?)error["code"]);
        Assert.DoesNotContain(ProtectedImporter.TestPassword, error.ToJsonString(), StringComparison.Ordinal);
    }

    /// <summary>
    /// Importer der Tests für eine Datei, die nur mit einem geheimen Wert aus der Ablage aufgeht (wie ein geschütztes Format
    /// eines Importmoduls); eigenes Testpasswort.
    /// </summary>
    private sealed class ProtectedImporter : ILabelImporter
    {
        public const string ImporterId = "geschuetzt";
        public const string Key = "passwort";
        public const string TestPassword = "Test-Passwort-7Q2x";

        public string Id => ImporterId;
        public string DisplayName => "Geschützt";
        public IReadOnlyList<string> Extensions { get; } = [".geschuetzt"];
        public IImportMessages? Messages => null;

        public bool CanImport(string fileName, ReadOnlySpan<byte> header) => header.StartsWith("GESCHUETZT"u8);

        public ImportResult Import(Stream input, string sourceName, ImportOptions options, CancellationToken cancellationToken)
        {
            using var secret = options.Secrets?.Get(Id, Key);
            if (secret is null) throw new LabelImportException("Passwort fehlt", ImportProblem.PasswordRequired, Id, Key);
            if (!secret.Use(value => value.SequenceEqual(TestPassword))) throw new LabelImportException("Passwort falsch", ImportProblem.PasswordWrong, Id, Key);
            var document = new LabelDocument();
            var item = new TextItem { Content = "Versand" };
            document.Items.Add(item);
            var report = new ImportReport(Id, sourceName);
            report.Add(ImportOutcome.Taken, "text", null, item.Id);
            return new ImportResult(document, report);
        }

        /// <summary>Die eingebauten Module und dieser Importer.</summary>
        public static ModuleCatalog Catalog()
        {
            var catalog = AppModules.Catalog();
            catalog.AddImporter(new ProtectedImporter());
            return catalog;
        }

        /// <summary>Schreibt eine geschützte Testdatei.</summary>
        public static string WriteFile(string path)
        {
            System.IO.File.WriteAllText(path, "GESCHUETZT\n");
            return path;
        }
    }

    // ================= Pfade (SEC-001, SEC-039) =================

    [Fact]
    public async Task Andere_Rechner_werden_ohne_Zugriff_abgelehnt()
    {
        var decided = new List<(string Path, string? Denial)>();
        void Handler(string path, string? denial)
        {
            lock (decided) decided.Add((path, denial));
        }
        PathGuard.Decided += Handler;
        try
        {
            await using var host = await McpTestHost.StartAsync();
            host.WriteSettings(host.Default() with { RemoteFiles = RemoteFileAccess.Allow });
            var paths = new List<string> { @"\\c9-fremd\s\x.plakette", "//c9-fremd/s/x.plakette" };
            if (OperatingSystem.IsWindows()) paths.Add(@"\\?\UNC\c9-fremd\s\x.plakette");
            foreach (var path in paths)
            {
                Assert.Equal(AutomationCodes.PathRemote, (string?)(await host.FailAsync("label_open", new { path }))["code"]);
                Assert.Equal(AutomationCodes.PathRemote, (string?)(await host.FailAsync("label_get", new { path }))["code"]);
            }
            var document = await host.NewLabelAsync();
            Assert.Equal(AutomationCodes.PathRemote, (string?)(await host.FailAsync("label_save", new { document, path = @"\\c9-fremd\s\neu.plakette" }))["code"]);
            Assert.Equal(AutomationCodes.PathRemote, (string?)(await host.FailAsync("label_export", new { document, format = "pdf", outputPath = @"\\c9-fremd\s\neu.pdf" }))["code"]);
            lock (decided)
            {
                Assert.Contains(decided, d => d.Path.Contains("c9-fremd", StringComparison.Ordinal) && d.Denial is not null);
                Assert.DoesNotContain(decided, d => d.Path.Contains("c9-fremd", StringComparison.Ordinal) && d.Denial is null);
            }
        }
        finally
        {
            PathGuard.Decided -= Handler;
        }
    }

    [Fact]
    public async Task Schreiben_nur_in_Schreibordnern_und_Ueberschreiben_nur_mit_overwrite()
    {
        await using var host = await McpTestHost.StartAsync();
        var document = await host.NewLabelAsync();
        var target = Path.Combine(host.Output, "a.plakette");
        await host.OkAsync("label_save", new { document, path = target });
        Assert.Equal(AutomationCodes.PathExists, (string?)(await host.FailAsync("label_save", new { document, path = target }))["code"]);
        Assert.Equal(AutomationCodes.PathExists, (string?)(await host.FailAsync("label_save", new { document }))["code"]);
        await host.OkAsync("label_save", new { document, overwrite = true });
        Assert.Equal(AutomationCodes.PathDenied, (string?)(await host.FailAsync("label_save", new { document, path = host.Temp.File("ausserhalb.plakette") }))["code"]);
        Assert.Equal(AutomationCodes.PathDenied, (string?)(await host.FailAsync("label_save", new { document, path = Path.Combine(host.Output, "a.txt") }))["code"]);
        Assert.Equal(AutomationCodes.PathDenied, (string?)(await host.FailAsync("label_export", new { document, format = "pdf", outputPath = host.Temp.File("x.pdf") }))["code"]);
        Assert.Equal(AutomationCodes.PathDenied, (string?)(await host.FailAsync("label_export", new { document, format = "pdf", outputPath = Path.Combine(host.Output, "x.png") }))["code"]);
        await host.OkAsync("label_export", new { document, format = "pdf", outputPath = Path.Combine(host.Output, "x.pdf") });
        Assert.Equal(AutomationCodes.PathExists, (string?)(await host.FailAsync("label_export", new { document, format = "pdf", outputPath = Path.Combine(host.Output, "x.pdf") }))["code"]);
        // Mehrere PNG: jede nummerierte Datei wird vorher geprüft
        var many = await host.OkAsync("label_export", new { document, format = "png", outputPath = Path.Combine(host.Output, "n.png"), quantity = 3 });
        Assert.Equal(3, many["files"]!.AsArray().Count);
        Assert.Equal(AutomationCodes.PathExists, (string?)(await host.FailAsync("label_export", new { document, format = "png", outputPath = Path.Combine(host.Output, "n.png"), quantity = 2 }))["code"]);
        Assert.False(File.Exists(host.Temp.File("ausserhalb.plakette")));
    }

    [Fact]
    public async Task Lesende_Pfade_nur_mit_unterstuetzter_Endung_und_bis_32_MiB_ohne_den_Inhalt_zu_lesen()
    {
        await using var host = await McpTestHost.StartAsync();
        const string Secret = "GEHEIMER-SCHLUESSEL-c9-0815";
        Directory.CreateDirectory(host.Temp.File(".ssh"));
        var rsa = host.Temp.File(".ssh", "id_rsa");
        File.WriteAllText(rsa, Secret);
        var env = host.Temp.File(".env");
        File.WriteAllText(env, "TOKEN=" + Secret);
        foreach (var path in new[] { rsa, env })
            foreach (var tool in new[] { "label_open", "label_import", "label_get", "label_check", "label_preview", "label_printer_code" })
            {
                var result = await host.CallAsync(tool, new { path });
                Assert.True(result.IsError == true, tool);
                Assert.Equal(AutomationCodes.PathDenied, (string?)JsonNode.Parse(McpTestHost.Text(result))!["code"]);
                Assert.DoesNotContain(Secret, McpTestHost.AllText(result), StringComparison.Ordinal);
            }
        var large = host.Temp.File("gross.plakette");
        using (var stream = File.Create(large)) stream.SetLength(AutomationLimits.MaxFileBytes + 1);
        Assert.Equal(AutomationCodes.PathDenied, (string?)(await host.FailAsync("label_open", new { path = large }))["code"]);
        Assert.Equal(AutomationCodes.FileMissing, (string?)(await host.FailAsync("label_open", new { path = host.Temp.File("fehlt.plakette") }))["code"]);
    }

    [Fact]
    public async Task Bild_auf_einem_fremden_Rechner_wird_bei_files_remote_allow_ueberall_ohne_Zugriff_abgelehnt()
    {
        var decided = new List<(string Path, string? Denial)>();
        void Handler(string path, string? denial)
        {
            lock (decided) decided.Add((path, denial));
        }
        var before = PathGuard.DriveTarget;
        PathGuard.Decided += Handler;
        try
        {
            await using var host = await McpTestHost.StartAsync();
            // ai.readData: data_resolve löst eine verknüpfte Textdatei auf – auch die wird nur ohne Zugriff abgelehnt
            host.WriteSettings(host.Default() with { RemoteFiles = RemoteFileAccess.Allow, TrustedFileHosts = ["c9-vertraut"], AiReadData = true });
            PathGuard.DriveTarget = letter => letter == 'Q' ? @"\??\UNC\c9-angreifer\laufwerk" : null;
            var targets = new List<string> { @"\\c9-angreifer\s\x" };
            if (OperatingSystem.IsWindows()) targets.Add(@"Q:\x");
            foreach (var target in targets)
            {
                var label = C8Documents.Simple();
                label.Items.Add(new ImageItem { Id = "c9image1", Path = target + ".png", X = 1, Y = 1, WidthMm = 10, HeightMm = 10 });
                label.PrimaryLabel.Functions.Add(new FileLinkFunction { Name = "Fremd", FileName = target + ".txt", Content = FileLinkContent.Text });
                label.Items.Add(new TextItem { Id = "c9text1", X = 3, Y = 30, Content = "{Fremd}" });
                var file = Path.Combine(host.Output, "bild.plakette");
                LabelFile.Save(label, file);
                var document = (string)(await host.OkAsync("label_open", new { path = file }))["document"]!;
                var output = Path.Combine(host.Output, "bild-" + targets.IndexOf(target) + ".png");

                // Jeder Weg entscheidet den fremden Pfad selbst und lehnt ihn ab; keiner lässt einen Pfad eines anderen Rechners zu
                var calls = new (string Tool, object Arguments, string Extension)[]
                {
                    ("label_preview", new { document }, ".png"),
                    ("label_check", new { document }, ".png"),
                    ("label_printer_code", new { document }, ".png"),
                    ("label_export", new { document, format = "png", outputPath = output }, ".png"),
                    ("data_resolve", new { document }, ".txt"),
                };
                foreach (var (tool, arguments, extension) in calls)
                {
                    lock (decided) decided.Clear();
                    await host.CallAsync(tool, arguments);
                    lock (decided)
                    {
                        Assert.True(decided.Any(d => d.Denial is not null && Foreign(d.Path) && d.Path.EndsWith("x" + extension, StringComparison.OrdinalIgnoreCase)),
                            tool + ": " + string.Join(", ", decided.Select(d => d.Path + " → " + (d.Denial is null ? "erlaubt" : "abgelehnt"))));
                        Assert.DoesNotContain(decided, d => d.Denial is null && PathGuard.Classify(d.Path).Kind == PathKind.Remote);
                    }
                }
                // Lesen über den Pfad zeichnet nichts, lässt aber auch nichts zu
                lock (decided) decided.Clear();
                await host.CallAsync("label_get", new { path = file, view = "full" });
                lock (decided) Assert.DoesNotContain(decided, d => d.Denial is null && PathGuard.Classify(d.Path).Kind == PathKind.Remote);
                await host.OkAsync("label_close", new { document });
            }
        }
        finally
        {
            PathGuard.Decided -= Handler;
            PathGuard.DriveTarget = before;
        }

        static bool Foreign(string path) => path.Contains("c9-angreifer", StringComparison.Ordinal) || path.StartsWith("Q:", StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Datenbank_auf_einem_fremden_Rechner_wird_in_data_resolve_ohne_Zugriff_abgelehnt()
    {
        await using var host = await McpTestHost.StartAsync();
        host.WriteSettings(host.Default() with { RemoteFiles = RemoteFileAccess.Allow, AiReadData = true });
        var label = C8Documents.Simple();
        label.PrimaryLabel.Databases.Add(new DatabaseSource
        {
            Name = "Kunden", Kind = DatabaseKind.Csv, Connection = new DatabaseConnection { FilePath = @"\\c9-angreifer\s\kunden.csv" },
            Tables = [new DatabaseTable { Name = "kunden", Fields = [new DatabaseField { Name = "Name" }] }],
        });
        label.Items.Add(new TextItem { X = 3, Y = 30, Content = "{Kunden.Name}" });
        var file = Path.Combine(host.Output, "db.plakette");
        LabelFile.Save(label, file);
        var document = (string)(await host.OkAsync("label_open", new { path = file }))["document"]!;
        Assert.Equal(AutomationCodes.PathRemote, (string?)(await host.FailAsync("data_resolve", new { document, record = 1 }))["code"]);
        Assert.Equal(AutomationCodes.PathRemote, (string?)(await host.FailAsync("label_preview", new { document, record = 1 }))["code"]);
        // Ohne Datensatz: Platzhalter, nichts gelesen
        var resolved = await host.OkAsync("data_resolve", new { document });
        Assert.Contains("Kunden", resolved["missing"]!.AsArray().Select(m => (string?)m));
    }

    [Fact]
    public async Task Datensatz_einer_lokalen_CSV_nur_mit_ai_readData()
    {
        await using var host = await McpTestHost.StartAsync();
        var csv = Path.Combine(host.Output, "kunden.csv");
        File.WriteAllText(csv, "Name\nErster Kunde\nZweiter Kunde\n");
        var label = C8Documents.Simple();
        label.PrimaryLabel.Databases.Add(new DatabaseSource
        {
            Name = "Kunden", Kind = DatabaseKind.Csv, Connection = new DatabaseConnection { FilePath = csv },
            Tables = [new DatabaseTable { Name = "kunden", Fields = [new DatabaseField { Name = "Name" }] }],
        });
        label.Items.Add(new TextItem { Id = "c9kunde1", X = 3, Y = 30, Content = "{Kunden.Name}" });
        var file = Path.Combine(host.Output, "db.plakette");
        LabelFile.Save(label, file);
        var document = (string)(await host.OkAsync("label_open", new { path = file }))["document"]!;
        var placeholders = await host.OkAsync("data_resolve", new { document });
        Assert.DoesNotContain("Kunde", placeholders["items"]!.ToJsonString().Replace("Kunden", "", StringComparison.Ordinal), StringComparison.Ordinal);
        Assert.Equal(AutomationCodes.DataDisabled, (string?)(await host.FailAsync("data_resolve", new { document, record = 2 }))["code"]);
        host.WriteSettings(host.Default() with { AiReadData = true });
        var second = await host.OkAsync("data_resolve", new { document, record = 2, values = new { artikel = "B-7" } });
        var item = second["items"]!.AsArray().Single(i => (string?)i!["id"] == "c9kunde1")!;
        Assert.Equal("Zweiter Kunde", (string?)item["resolved"]);
        Assert.Equal("B-7", (string?)second["items"]!.AsArray().Single(i => (string?)i!["id"] == "70000001")!["resolved"]);
        Assert.Equal(AutomationCodes.DataError, (string?)(await host.FailAsync("data_resolve", new { document, record = 5 }))["code"]);
    }
}
