// SPDX-License-Identifier: MIT
using System.Reflection;
using System.Text.Json.Nodes;
using Plakette.Core.Automation;
using Plakette.Core.Data;
using Plakette.Core.Data.Databases;
using Plakette.Core.Model;
using Plakette.Core.Security;
using Plakette.Core.Settings;
using Plakette.Tests.Security;
using Plakette.Tests.TestSupport;

namespace Plakette.Tests.Automation;

/// <summary>
/// C8: Schema in Abschnitten, Übersicht, Vorschau, Befunde und feste Codes. Pfade im Dokument (Bilder, Datenbankdateien) auf
/// anderen Rechnern werden beim Zeichnen nur aus files.trustedHosts gelesen (SEC-039, SEC-044).
/// </summary>
[Collection(PathGuardCollection.Name)]
public sealed class AutomationViewsTests : IDisposable
{
    private static readonly FixedClock Clock = new(new DateTimeOffset(2026, 11, 30, 12, 0, 0, TimeSpan.FromHours(1)));
    private readonly C8TempFolder _temp = new();

    public void Dispose() => _temp.Dispose();

    // ================= Schema in Abschnitten =================

    [Fact]
    public void Jeder_Abschnitt_des_Schemas_ist_ein_eigenstaendiges_Schema()
    {
        Assert.Contains("overview", SchemaSections.Names);
        Assert.Contains("setup", SchemaSections.Names);
        Assert.Contains("item:text", SchemaSections.Names);
        Assert.Contains("variable:counter", SchemaSections.Names);
        Assert.Contains("function:concatenate", SchemaSections.Names);
        Assert.Contains("database", SchemaSections.Names);
        foreach (var name in SchemaSections.Names)
        {
            var section = SchemaSections.Get(name);
            Assert.Equal(name, (string?)section["section"]);
            Assert.False(string.IsNullOrWhiteSpace((string?)section["summary"]));
            var schema = section["schema"]!.AsObject();
            Assert.Equal("https://json-schema.org/draft/2020-12/schema", (string?)schema["$schema"]);
            // Jeder Verweis zeigt auf eine mitgelieferte Definition
            var defs = schema["$defs"] as JsonObject;
            foreach (var reference in References(schema))
                Assert.True(defs is not null && defs.ContainsKey(reference), $"{name}: #/$defs/{reference} fehlt");
            Assert.True(section.ToJsonString().Length < AutomationLimits.MaxLargeTextChars, name);
        }
    }

    [Fact]
    public void Abschnitt_eines_Objekts_nennt_seine_Eigenschaften()
    {
        var text = SchemaSections.Get("item:text")["schema"]!["properties"]!.AsObject();
        Assert.Equal("text", (string?)text["type"]!["const"]);
        Assert.True(text.ContainsKey("fontHeightMm"));
        var group = SchemaSections.Get("ITEM:GROUP")["schema"]!["properties"]!["items"]!["items"]!;
        Assert.Contains("item:<type>", (string?)group["$comment"], StringComparison.Ordinal);
        var ex = Assert.Throws<ArgumentException>(() => SchemaSections.Get("item:hologram"));
        Assert.Contains("item:text", ex.Message, StringComparison.Ordinal);
    }

    private static IEnumerable<string> References(JsonNode node)
    {
        switch (node)
        {
            case JsonObject obj:
                foreach (var (key, value) in obj)
                {
                    if (key == "$ref" && ((string?)value)?.StartsWith("#/$defs/", StringComparison.Ordinal) == true) yield return ((string)value!)[8..];
                    else if (value is not null) foreach (var r in References(value)) yield return r;
                }
                break;
            case JsonArray array:
                foreach (var item in array) if (item is not null) foreach (var r in References(item)) yield return r;
                break;
        }
    }

    // ================= Übersicht =================

    [Fact]
    public void Uebersicht_nennt_Objekte_mit_Lage_Rechteck_und_Inhalt()
    {
        var outline = LabelOutline.Build(C8Documents.Simple(), clock: Clock);

        var label = outline["labels"]![0]!;
        Assert.Equal(60, (double)label["widthMm"]!);
        Assert.Equal("Artikel", (string?)label["variables"]![0]!["name"]);
        var items = label["pages"]![0]!["items"]!.AsArray();
        Assert.Equal(["70000001", "70000002", "70000003"], items.Select(i => (string?)i!["id"]));
        Assert.Equal("text", (string?)items[0]!["type"]);
        Assert.Equal("{Artikel}", (string?)items[0]!["content"]);
        Assert.Equal("code128", (string?)items[1]!["symbology"]);
        var bounds = items[2]!["boundsMm"]!.AsArray().Select(n => (double)n!).ToList();
        Assert.Equal([30, 25, 20, 10], bounds);
    }

    [Fact]
    public void Uebersicht_laesst_sich_auf_Etikett_und_Seite_einschraenken()
    {
        var document = C8Documents.Simple();
        document.Labels.Add(new LabelDefinition { Id = "zweites" });

        Assert.Equal(2, (int)LabelOutline.Build(document, clock: Clock)["labels"]!.AsArray().Count);
        Assert.Equal("zweites", (string?)LabelOutline.Build(document, label: 1, clock: Clock)["labels"]![0]!["id"]);
        Assert.Equal(AutomationCodes.OperationNotFound, Assert.Throws<AutomationException>(() => LabelOutline.Build(document, label: 2)).Code);
        Assert.Equal(AutomationCodes.OperationNotFound, Assert.Throws<AutomationException>(() => LabelOutline.Build(document, page: "rueckseite")).Code);
        Assert.Single(LabelOutline.Build(document, label: 0, page: "main", clock: Clock)["labels"]![0]!["pages"]!.AsArray());
    }

    // ================= Vorschau =================

    [Fact]
    public void Vorschau_ist_ein_PNG_und_nennt_fehlende_Werte()
    {
        var result = AutomationPreview.Render(C8Documents.Simple(), new AutomationPreviewRequest { ShowBounds = true }, new AutomationPolicy(new PlaketteSettings()), Clock);

        Assert.Equal([0x89, (byte)'P', (byte)'N', (byte)'G'], result.Png.Take(4));
        Assert.Equal(["Artikel"], result.Missing);
        Assert.Equal(203, result.Dpi);
        Assert.Empty(result.Errors);

        var given = AutomationPreview.Render(C8Documents.Simple(), new AutomationPreviewRequest { Values = new Dictionary<string, string> { ["artikel"] = "B-2" } },
            new AutomationPolicy(new PlaketteSettings()), Clock);
        Assert.Empty(given.Missing);
    }

    [Fact]
    public void Datensatz_nur_mit_ai_readData()
    {
        var csv = _temp.File("kunden.csv");
        File.WriteAllText(csv, "Name\nErster\nZweiter\n");
        var document = C8Documents.Simple();
        document.PrimaryLabel.Databases.Add(new DatabaseSource
        {
            Name = "Kunden", Kind = DatabaseKind.Csv, Connection = new DatabaseConnection { FilePath = csv },
            Tables = [new DatabaseTable { Name = "kunden", Fields = [new DatabaseField { Name = "Name" }] }],
        });
        document.Items.Add(new TextItem { X = 3, Y = 30, Content = "{Kunden.Name}" });

        var ex = Assert.Throws<AutomationException>(() => AutomationPreview.Render(document, new AutomationPreviewRequest { Record = 1 }, new AutomationPolicy(new PlaketteSettings()), Clock));
        Assert.Equal(AutomationCodes.DataDisabled, ex.Code);

        var placeholders = AutomationPreview.Render(document, new AutomationPreviewRequest(), new AutomationPolicy(new PlaketteSettings()), Clock);
        Assert.Contains("Kunden", placeholders.Missing);

        var policy = new AutomationPolicy(new PlaketteSettings { AiReadData = true });
        var second = AutomationPreview.Render(document, new AutomationPreviewRequest { Record = 2 }, policy, Clock);
        Assert.DoesNotContain("Kunden", second.Missing);
        Assert.Empty(second.Errors);
        Assert.Equal(AutomationCodes.DataError, Assert.Throws<AutomationException>(() => AutomationPreview.Render(document, new AutomationPreviewRequest { Record = 3 }, policy, Clock)).Code);
        // Ungültige Nummer: eigene Meldung, keine falsche Zahl der Datensätze
        foreach (var record in new[] { 0, -1 })
        {
            var invalid = Assert.Throws<AutomationException>(() => AutomationPreview.Render(document, new AutomationPreviewRequest { Record = record }, policy, Clock));
            Assert.Equal(AutomationCodes.DataError, invalid.Code);
            Assert.Equal(string.Format(System.Globalization.CultureInfo.CurrentCulture, Core.Resources.AutomationStrings.Automation_Preview_RecordInvalid, record), invalid.Message);
        }
    }

    /// <summary>SEC-044: ein präpariertes Etikett löst auch in der Übersicht keine Verbindung zu einem fremden Rechner aus.</summary>
    [Fact]
    public void Uebersicht_liest_Bilder_auf_fremden_Rechnern_nicht_auch_bei_files_remote_allow()
    {
        var decided = new List<(string Path, string? Denial)>();
        void Handler(string path, string? denial) => decided.Add((path, denial));
        PathGuard.Decided += Handler;
        try
        {
            PathGuard.Configure(RemoteFileAccess.Allow, ["fileserver"]);
            var document = C8Documents.Simple();
            document.Items.Add(new ImageItem { Id = "70000010", Path = @"\\c8-angreifer\s\x.png", X = 1, Y = 1 });

            LabelOutline.Build(document, clock: Clock);

            Assert.Contains(decided, d => d.Path.Contains("c8-angreifer", StringComparison.Ordinal) && d.Denial is not null);
            Assert.DoesNotContain(decided, d => d.Path.Contains("c8-angreifer", StringComparison.Ordinal) && d.Denial is null);
        }
        finally
        {
            PathGuard.Decided -= Handler;
            PathGuard.ResetForTests();
        }
    }

    /// <summary>
    /// SEC-039, SEC-044: eine Datenbankdatei auf einem fremden Rechner wird ohne Zugriff abgelehnt – auch wenn der Aufrufer einen
    /// Kontext mit AllowRemote oder bestätigten Zielen mitgibt; ein Datenbankserver auf einem anderen Rechner wird nie erreicht.
    /// </summary>
    [Fact]
    public void Datenbank_auf_einem_fremden_Rechner_wird_ohne_Zugriff_abgelehnt_auch_mit_fremdem_Kontext()
    {
        var decided = new List<(string Path, string? Denial)>();
        void Handler(string path, string? denial) => decided.Add((path, denial));
        var before = PathGuard.DriveTarget;
        PathGuard.Decided += Handler;
        try
        {
            PathGuard.Configure(RemoteFileAccess.Allow, ["fileserver"]);
            PathGuard.DriveTarget = letter => letter == 'Q' ? @"\??\UNC\c8host\freigabe" : null;
            var policy = new AutomationPolicy(new PlaketteSettings { AiReadData = true, RemoteFiles = RemoteFileAccess.Allow });
            // Windows: auch in der Geräteschreibweise mit „..“ über den Laufwerksteil hinweg (aufgelöst Q:\… bzw. \\c8host\…)
            var drive = Path.GetPathRoot(Path.GetFullPath(_temp.Path))![0];
            var paths = OperatingSystem.IsWindows()
                ? new[] { @"Q:\kunden.csv", @"\\c8host\s\kunden.csv", $@"\\.\{drive}:\..\Q:\kunden.csv", $@"\\.\{drive}:\..\UNC\c8host\s\kunden.csv" }
                : [@"\\c8host\s\kunden.csv", "//c8host/s/kunden.csv"];
            foreach (var path in paths)
            {
                var document = WithDatabase(new DatabaseConnection { FilePath = path }, DatabaseKind.Csv);
                foreach (var context in new[]
                {
                    new DatabaseContext { AllowRemote = true, AllowCustomQueries = true },
                    new DatabaseContext { ConfirmedTargets = new HashSet<string>([path, @"\\c8host", "c8host"], StringComparer.OrdinalIgnoreCase) },
                })
                {
                    decided.Clear();
                    var ex = Assert.Throws<AutomationException>(() => AutomationPreview.Render(document, new AutomationPreviewRequest { Record = 1, Databases = context }, policy, Clock));
                    Assert.Equal(AutomationCodes.PathRemote, ex.Code);
                    Assert.Contains("files.trustedHosts", ex.Message, StringComparison.Ordinal);
                    Assert.Contains(decided, d => d.Path == path && d.Denial is not null);
                    Assert.DoesNotContain(decided, d => d.Denial is null && PathGuard.Classify(d.Path).Kind == PathKind.Remote);
                }
            }

            var server = WithDatabase(new DatabaseConnection { Server = "c8-datenbank.example", Database = "erp" }, DatabaseKind.SqlServer);
            var refused = Assert.Throws<AutomationException>(() => AutomationPreview.Render(server, new AutomationPreviewRequest { Record = 1, Databases = new DatabaseContext { AllowRemote = true } }, policy, Clock));
            Assert.Equal(AutomationCodes.DataError, refused.Code);
            Assert.Contains("Kunden", refused.Message, StringComparison.Ordinal);
        }
        finally
        {
            PathGuard.Decided -= Handler;
            PathGuard.DriveTarget = before;
            PathGuard.ResetForTests();
        }
    }

    private static LabelDocument WithDatabase(DatabaseConnection connection, DatabaseKind kind)
    {
        var document = C8Documents.Simple();
        document.PrimaryLabel.Databases.Add(new DatabaseSource
        {
            Name = "Kunden", Kind = kind, Connection = connection,
            Tables = [new DatabaseTable { Name = "kunden", Fields = [new DatabaseField { Name = "Name" }] }],
        });
        document.Items.Add(new TextItem { X = 3, Y = 30, Content = "{Kunden.Name}" });
        return document;
    }

    /// <summary>SEC-044: Bilder auf fremden Rechnern in der Vorschau nur aus files.trustedHosts.</summary>
    [Fact]
    public void Bild_auf_einem_fremden_Rechner_wird_ohne_Zugriff_abgelehnt_auch_bei_files_remote_allow()
    {
        var decided = new List<(string Path, string? Denial)>();
        void Handler(string path, string? denial) => decided.Add((path, denial));
        PathGuard.Decided += Handler;
        try
        {
            PathGuard.Configure(RemoteFileAccess.Allow, ["fileserver"]);
            var document = C8Documents.Simple();
            document.Items.Add(new ImageItem { Id = "70000010", Path = @"\\c8-angreifer\s\x.png", X = 1, Y = 1 });

            var result = AutomationPreview.Render(document, new AutomationPreviewRequest(), new AutomationPolicy(new PlaketteSettings { RemoteFiles = RemoteFileAccess.Allow }), Clock);

            Assert.Contains(decided, d => d.Path.Contains("c8-angreifer", StringComparison.Ordinal) && d.Denial is not null);
            Assert.DoesNotContain(decided, d => d.Path.Contains("c8-angreifer", StringComparison.Ordinal) && d.Denial is null);
            Assert.NotEmpty(result.Errors);
        }
        finally
        {
            PathGuard.Decided -= Handler;
            PathGuard.ResetForTests();
        }
    }

    /// <summary>
    /// SEC-044, §6.8: Ein Bild in der Geräteschreibweise mit „..“ über den Laufwerksteil hinweg
    /// (<c>\\.\C:\..\UNC\rechner\…</c>) wird nach dem Auflösen beurteilt und ohne Zugriff abgelehnt – auch bei
    /// <c>files.remote = allow</c>. Als Rechner dient nur die Loopback-Adresse; die Freigabe gibt es nicht.
    /// </summary>
    [WindowsFact]
    public void Bild_in_der_Geraeteschreibweise_wird_aufgeloest_geprueft()
    {
        var drive = Path.GetPathRoot(Path.GetFullPath(_temp.Path))![0];
        var decided = new List<(string Path, string? Denial)>();
        void Handler(string path, string? denial) => decided.Add((path, denial));
        PathGuard.Decided += Handler;
        try
        {
            PathGuard.Configure(RemoteFileAccess.Allow, ["fileserver"]);
            foreach (var rest in new[] { @"\..\UNC\127.0.0.1\c8nichtda\x.png", @"\x\..\..\GLOBALROOT\Device\Mup\127.0.0.1\c8nichtda\x.png", @"\x\..\..\pipe\c8nichtda.png" })
            {
                var image = $@"\\.\{drive}:{rest}";
                decided.Clear();
                var document = C8Documents.Simple();
                document.Items.Add(new ImageItem { Id = "70000011", Path = image, X = 1, Y = 1 });

                var result = AutomationPreview.Render(document, new AutomationPreviewRequest(), new AutomationPolicy(new PlaketteSettings { RemoteFiles = RemoteFileAccess.Allow }), Clock);

                Assert.Contains(decided, d => d.Path.Contains("c8nichtda", StringComparison.Ordinal) && d.Denial is not null);
                Assert.DoesNotContain(decided, d => d.Path.Contains("c8nichtda", StringComparison.Ordinal) && d.Denial is null);
                Assert.NotEmpty(result.Errors);
                using (PathGuard.TrustedHostsOnly()) Assert.NotNull(PathGuard.Denial(image));
            }
        }
        finally
        {
            PathGuard.Decided -= Handler;
            PathGuard.ResetForTests();
        }
    }

    [Fact]
    public void Vorschau_eines_anderen_Etiketts_und_einer_fehlenden_Seite()
    {
        var document = C8Documents.Simple();
        document.Labels.Add(new LabelDefinition { Id = "zwei", Setup = new LabelSetup { WidthMm = 30, HeightMm = 30 } });
        var policy = new AutomationPolicy(new PlaketteSettings());

        var second = AutomationPreview.Render(document, new AutomationPreviewRequest { Label = 1 }, policy, Clock);
        Assert.Equal(second.Width, second.Height);
        Assert.Equal(AutomationCodes.OperationNotFound, Assert.Throws<AutomationException>(() => AutomationPreview.Render(document, new AutomationPreviewRequest { Label = 2 }, policy, Clock)).Code);
        Assert.Equal(AutomationCodes.OperationNotFound, Assert.Throws<AutomationException>(() => AutomationPreview.Render(document, new AutomationPreviewRequest { Page = "back" }, policy, Clock)).Code);
        Assert.Equal(AutomationCodes.Disabled, Assert.Throws<AutomationException>(() => AutomationPreview.Render(document, new AutomationPreviewRequest(), new AutomationPolicy(new PlaketteSettings { AiEnabled = false }), Clock)).Code);
    }

    [Theory]
    [InlineData(2400, 1568)]
    [InlineData(1569, 1568)]
    [InlineData(1567, 1568)]
    [InlineData(100, 1568)]
    [InlineData(3000, 1000)]
    public void Massstab_haelt_die_laengste_Kante(int longest, int limit)
    {
        var scale = AutomationPreview.FitScale(longest, limit);
        Assert.True(Math.Ceiling(longest * scale) <= limit);
        Assert.True(scale <= AutomationPreview.MaxUpscale);
    }

    // ================= Befunde =================

    [Fact]
    public void Vergleich_der_Befunde_zaehlt_mehrfache_einzeln()
    {
        var a = new AutomationIssue("error", "x", "1", "i1", 0);
        var b = new AutomationIssue("warning", "y", "2", "i2", 0);
        var diff = AutomationIssues.Diff([a, a, b], [a, new AutomationIssue("error", "x", "anderer Text", "i1", 0), new AutomationIssue("error", "z", "3")]);

        Assert.Equal("z", Assert.Single(diff.New).Code);
        Assert.Equal("y", Assert.Single(diff.Resolved).Code);
        Assert.Equal(3, diff.Remaining);
    }

    [Fact]
    public void Etikett_Pruefung_liefert_Befunde_mit_Seite()
    {
        var document = C8Documents.Simple();
        document.Items[2].X = 500; // weit außerhalb

        var issues = AutomationIssues.Check(document, new Core.Catalog.LabelCheckOptions { Clock = Clock });

        Assert.Contains(issues, i => i.ItemId == "70000003" && i.Page == "page-1");
        Assert.All(issues, i => Assert.Contains(i.Severity, new[] { "error", "warning" }));
        Assert.Equal(["severity", "code", "itemId", "label", "page", "message"], issues.First(i => i.ItemId == "70000003").ToJson().Select(p => p.Key));
    }

    // ================= Codes =================

    [Fact]
    public void Codes_sind_fest_eindeutig_und_wie_im_Vertrag()
    {
        var all = AutomationCodes.All;
        Assert.Equal(all.Count, all.Values.Distinct(StringComparer.Ordinal).Count());
        Assert.All(all.Values, code => Assert.Matches("^[a-z]+(\\.[A-Za-z]+)*$", code));
        foreach (var code in new[]
                 {
                     "ai.disabled", "ai.mode", "ai.document.unknown", "ai.document.limit", "ai.path.denied", "ai.path.remote", "ai.path.exists",
                     "ai.write.disabled", "ai.data.disabled", "ai.print.disabled", "ai.print.quantity", "ai.print.risk", "ai.print.blocked",
                     "ai.live.notConnected", "ai.live.disabled", "ai.live.busy", "ai.live.denied", "ai.size",
                     "operation.property", "operation.featureDisabled", "operation.protected", "operation.revision",
                 })
            Assert.Contains(code, all.Values);
    }

    [Fact]
    public void Codes_mit_Gegenstueck_in_der_Befehlszeile_sind_gleich()
    {
        var cli = typeof(Plakette.Cli.Batch.CliCodes).GetFields(BindingFlags.Public | BindingFlags.Static | BindingFlags.NonPublic)
            .Where(f => f.IsLiteral).ToDictionary(f => f.Name, f => (string)f.GetRawConstantValue()!);
        var pairs = new Dictionary<string, string>
        {
            [nameof(AutomationCodes.FileMissing)] = "FileMissing",
            [nameof(AutomationCodes.FileInvalid)] = "FileInvalid",
            [nameof(AutomationCodes.Io)] = "Io",
            [nameof(AutomationCodes.DataError)] = "DataError",
            [nameof(AutomationCodes.ItemError)] = "ItemError",
            [nameof(AutomationCodes.ImportFailed)] = "ImportFailed",
            [nameof(AutomationCodes.ImportNoImporter)] = "ImportNoImporter",
            [nameof(AutomationCodes.Exporter)] = "Exporter",
        };
        foreach (var (automation, command) in pairs)
            Assert.Equal(cli[command], AutomationCodes.All[automation]);
        // Kein Code der KI hat in der Befehlszeile eine andere Bedeutung
        foreach (var (name, value) in AutomationCodes.All.Where(c => !pairs.ContainsKey(c.Key)))
            Assert.DoesNotContain(value, cli.Values);
        Assert.All(pairs.Keys, key => Assert.True(AutomationCodes.All.ContainsKey(key), key));
    }

    [Fact]
    public void Ausnahme_als_JSON_mit_Code_Meldung_und_Angaben()
    {
        var ex = new AutomationException(AutomationCodes.OperationProperty, "m") { Details = new JsonObject { ["index"] = 2, ["path"] = "operations[2].set.x" } };

        Assert.Equal("""{"code":"operation.property","message":"m","index":2,"path":"operations[2].set.x"}""", ex.ToJson().ToJsonString());
    }
}
