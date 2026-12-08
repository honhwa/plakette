// SPDX-License-Identifier: MIT
using System.Text.Json;
using System.Text.RegularExpressions;
using Plakette.Core.Data;
using Plakette.Core.Devices.Profiles;
using Plakette.Core.Devices.Status;
using Plakette.Core.Format;
using Plakette.Core.Model;
using Plakette.Core.Printing;
using Plakette.Core.Printing.Languages;
using Plakette.Core.Rendering;
using Plakette.Tests.Ai;

namespace Plakette.Tests.Printing.Languages;

/// <summary>
/// Spezifikation 0.3 §4.1–§4.6, §7 C1: Sprachkatalog, Beschreibung je Sprache, umgesetzte Einstellungen, Fähigkeiten der
/// Profile (nur einschränken), Profilwarnungen, Punktraster und die Quelltextsuche nach Fähigkeitsvergleichen mit ZPL.
/// </summary>
public sealed partial class LanguageCatalogTests
{
    [Fact]
    public void Katalog_in_der_Reihenfolge_der_Auswahl_mit_festen_Zahlen()
    {
        Assert.Equal(
            [PrinterLanguage.Zpl, PrinterLanguage.Epl2, PrinterLanguage.Cpcl, PrinterLanguage.Tspl, PrinterLanguage.Dpl, PrinterLanguage.Sbpl,
             PrinterLanguage.Jscript, PrinterLanguage.BrotherQl, PrinterLanguage.BrotherPt, PrinterLanguage.Raster],
            PrinterLanguageCatalog.All.Select(i => i.Language));
        Assert.Equal(7, (int)PrinterLanguage.Jscript);
        Assert.Equal(8, (int)PrinterLanguage.BrotherQl);
        // Nachtrag 0.3 (§7 C14): hinten angehängt mit fester Zahl
        Assert.Equal(9, (int)PrinterLanguage.BrotherPt);
        Assert.Equal(6, (int)PrinterLanguage.Raster);
        Assert.Equal(Enum.GetValues<PrinterLanguage>().Length, PrinterLanguageCatalog.All.Count);
    }

    [Fact]
    public void Kuerzel_sind_die_JSON_Namen_des_Dateiformats()
    {
        foreach (var info in PrinterLanguageCatalog.All)
        {
            Assert.Equal(JsonNamingPolicy.CamelCase.ConvertName(info.Language.ToString()), info.Key);
            var binding = new PrinterBinding { Language = info.Language };
            var json = JsonSerializer.Serialize(binding, LabelFile.JsonOptions);
            if (info.Language != PrinterLanguage.Zpl) Assert.Contains($"\"language\": \"{info.Key}\"", json, StringComparison.Ordinal);
            Assert.Same(info, PrinterLanguageCatalog.Find(info.Key.ToUpperInvariant()));
            Assert.Same(info, PrinterLanguageCatalog.Find(info.Language));
        }
        Assert.Equal("jscript", PrinterLanguageCatalog.Find(PrinterLanguage.Jscript)!.Key);
        Assert.Equal("brotherQl", PrinterLanguageCatalog.Find(PrinterLanguage.BrotherQl)!.Key);
        Assert.Null(PrinterLanguageCatalog.Find("escpos"));
        Assert.Null(PrinterLanguageCatalog.Find((PrinterLanguage)99));
    }

    [Fact]
    public void Neue_Sprachen_werden_gedruckt_noch_nicht_gedruckte_fehlen_in_jeder_Auswahl()
    {
        var jscript = PrinterLanguageCatalog.Find(PrinterLanguage.Jscript)!;
        var ql = PrinterLanguageCatalog.Find(PrinterLanguage.BrotherQl)!;
        Assert.Equal((".jscript", 3, "jscript-4in"), (jscript.Extension, jscript.MinFormatVersion, jscript.DefaultProfileId));
        Assert.Equal((".bin", 3, "brotherql-62mm"), (ql.Extension, ql.MinFormatVersion, ql.DefaultProfileId));
        foreach (var info in new[] { jscript, ql })
        {
            Assert.False(string.IsNullOrWhiteSpace(info.DisplayName()));
            Assert.False(string.IsNullOrWhiteSpace(info.FileTypeName()));
            Assert.False(info.Capabilities.UnlimitedPrint);
            // C2/C4: seit der Zusammenführung ihres Erzeugers gedruckt und in jeder Auswahl
            Assert.True(info.Implemented);
            Assert.Contains(info.Language, PrinterLanguages.All);
            Assert.Contains(Plakette.UI.Devices.DeviceUi.LanguageChoices(), c => c.Value == info.Language);
        }
        // Eine bekannte, noch nicht gedruckte Sprache (§4.1, über den Test-Haken des Katalogs) fehlt in jeder Auswahl
        using (PrinterLanguageCatalog.TreatAsNotPrintedForTests(PrinterLanguage.Jscript, PrinterLanguage.BrotherQl))
        {
            foreach (var language in new[] { PrinterLanguage.Jscript, PrinterLanguage.BrotherQl })
            {
                Assert.False(PrinterLanguageCatalog.IsImplemented(language));
                Assert.NotNull(PrinterLanguageCatalog.Find(language));
                Assert.DoesNotContain(language, PrinterLanguages.All);
                Assert.DoesNotContain(Plakette.UI.Devices.DeviceUi.LanguageChoices(), c => c.Value == language);
                // „noch nicht gedruckt“ in jedem Erzeugerweg
                var ex = Assert.Throws<Plakette.Core.Zpl.ZplException>(() => PrinterLanguages.CreateWriter(new LabelDocument(), language));
                Assert.Contains("setup.printer.language", ex.Message, StringComparison.Ordinal);
            }
        }
        Assert.True(PrinterLanguageCatalog.IsImplemented(PrinterLanguage.BrotherQl));
        Assert.DoesNotContain(".lbl", PrinterLanguageCatalog.All.Select(i => i.Extension));
    }

    [Fact]
    public void Sprachen_aus_0_2_unveraendert()
    {
        string[] extensions = [".zpl", ".epl", ".cpcl", ".tspl", ".dpl", ".sbpl", ".pdf"];
        var old = PrinterLanguageCatalog.All.Where(i => i.MinFormatVersion == 2).ToList();
        Assert.Equal(extensions, old.Select(i => i.Extension));
        foreach (var info in old)
        {
            Assert.True(info.Implemented);
            foreach (int dpi in Units.SupportedDpi) Assert.Equal(Units.DotsPerMm(dpi), info.DotsPerMm(dpi));
            Assert.Equal(info.Language == PrinterLanguage.Raster ? 1 : 90, info.Capabilities.RotationStep);
        }
        Assert.False(PrinterLanguages.IsRaw(PrinterLanguage.Raster));
        Assert.True(PrinterLanguages.IsRaw(PrinterLanguage.Tspl));
        Assert.IsType<ZplStatusProtocol>(PrinterLanguageCatalog.Find(PrinterLanguage.Zpl)!.Status);
        Assert.All(old.Where(i => i.Language != PrinterLanguage.Zpl), i => Assert.Null(i.Status));
    }

    // ================= Punktraster (§4.6, Abnahme 10) =================

    [Fact]
    public void Punktraster_dpi_durch_25_4_fuer_JScript_und_QL()
    {
        foreach (var language in new[] { PrinterLanguage.Jscript, PrinterLanguage.BrotherQl })
        {
            var info = PrinterLanguageCatalog.Find(language)!;
            Assert.Equal(300 / 25.4, info.DotsPerMm(300), 12);
            Assert.Equal(600 / 25.4, info.DotsPerMm(600), 12);
            Assert.Equal(1181, Units.ToDots(100, info.Pitch(300)));
        }
        Assert.Equal(1200, Units.ToDots(100, PrinterLanguageCatalog.Pitch(PrinterLanguage.Zpl, 300)));
        Assert.Equal(1200, Units.ToDots(100, 300));
    }

    [Fact]
    public void Rendern_mit_dpi_durch_25_4_ergibt_1181_statt_1200_Punkte()
    {
        var doc = new LabelDocument { Setup = { Dpi = 300, WidthMm = 100, HeightMm = 10 } };
        doc.Items.Add(new RectangleItem { Id = "f", X = 0, Y = 0, WidthMm = 50, HeightMm = 5, OutlineStyle = LineStyle.None, FillStyle = FillStyle.Solid });
        using var zebra = LabelRenderer.Render(doc, ResolvedLabel.Empty, new RenderOptions());
        using var exact = LabelRenderer.Render(doc, ResolvedLabel.Empty, new RenderOptions { DotsPerMm = PrinterLanguageCatalog.Find(PrinterLanguage.Jscript)!.DotsPerMm });
        Assert.Equal((1200, 120), (zebra.Width, zebra.Height));
        Assert.Equal((1181, 118), (exact.Width, exact.Height));
        // Das Rechteck ist 50 mm breit: 600 bzw. 591 Punkte schwarz in der ersten Zeile
        Assert.Equal(600, Enumerable.Range(0, zebra.Width).Count(x => zebra.GetPixel(x, 0).Red < 128));
        Assert.Equal(591, Enumerable.Range(0, exact.Width).Count(x => exact.GetPixel(x, 0).Red < 128));
    }

    [Fact]
    public void Ohne_Angabe_ist_das_Raster_das_der_ZPL_Drucker()
    {
        foreach (int dpi in Units.SupportedDpi)
        {
            DotPitch pitch = dpi;
            Assert.True(pitch.IsZebra);
            Assert.Equal(DotPitch.Zebra(dpi), DotPitch.Of(dpi, null));
            Assert.Equal(Units.ToDots(12.34, dpi), Units.ToDots(12.34, pitch));
        }
        Assert.False(DotPitch.Exact(300).IsZebra);
    }

    // ================= Umgesetzte Einstellungen (§4.3) =================

    [Fact]
    public void Umgesetzte_Einstellungen_wie_in_0_2()
    {
        var doc = new LabelDocument();
        doc.Setup.Cutter = new CutterSettings { Mode = CutMode.EveryN, Count = 2 };
        doc.Setup.Layout.Columns = 2;
        doc.Setup.Print.Duplex = DuplexMode.Duplex;
        Assert.DoesNotContain("setup.cutter", PrintSupport.Unsupported(doc, PrinterLanguage.Zpl));
        Assert.Contains("setup.cutter", PrintSupport.Unsupported(doc, PrinterLanguage.Epl2));
        Assert.Contains("setup.layout.columns", PrintSupport.Unsupported(doc, PrinterLanguage.Tspl));
        Assert.DoesNotContain("setup.layout.columns", PrintSupport.Unsupported(doc, PrinterLanguage.Raster));
        Assert.DoesNotContain("setup.print.duplex", PrintSupport.Unsupported(doc, PrinterLanguage.Raster));
        Assert.Contains("setup.print.duplex", PrintSupport.Unsupported(doc, PrinterLanguage.Sbpl));
        // ZPL als ganze Grafik: nur die Grundliste
        doc.Setup.Printer = new PrinterBinding { WholeLabelAsGraphic = true };
        Assert.Contains("setup.cutter", PrintSupport.Unsupported(doc, PrinterLanguage.Zpl));
        // Eine unbekannte Sprache (spätere Version) bzw. eine noch nicht gedruckte meldet setup.printer.language
        doc.Setup.Printer = new PrinterBinding { Language = (PrinterLanguage)99 };
        Assert.Contains("setup.printer.language", PrintSupport.Unsupported(doc));
        Assert.Contains("setup.printer.language", PrintSupport.Unsupported(new LabelDocument(), (PrinterLanguage)99));
        Assert.DoesNotContain("setup.printer.language", PrintSupport.Unsupported(new LabelDocument(), PrinterLanguage.BrotherQl));
        using (PrinterLanguageCatalog.TreatAsNotPrintedForTests(PrinterLanguage.BrotherQl))
            Assert.Contains("setup.printer.language", PrintSupport.Unsupported(new LabelDocument(), PrinterLanguage.BrotherQl));
    }

    // ================= Profile (§4.4) =================

    [Fact]
    public void Profile_duerfen_Faehigkeiten_nur_einschraenken()
    {
        var restricted = new PrinterProfile("zpl-test", PrinterLanguage.Zpl, [203], 104, 991, 9_999, [],
            new ProfileNotes(null, [], CompressedGraphics: false, Query: false, Rfid: false, PrinterCounters: false));
        Assert.False(restricted.CompressedGraphics || restricted.Query || restricted.Rfid || restricted.PrinterCounters);
        Assert.True(restricted.UnlimitedPrint);
        var wanted = new PrinterProfile("epl-test", PrinterLanguage.Epl2, [203], 104, 991, 9_999, [],
            new ProfileNotes(null, [], CompressedGraphics: true, Query: true, Rfid: true, PrinterCounters: true));
        Assert.False(wanted.CompressedGraphics || wanted.Query || wanted.Rfid || wanted.PrinterCounters);
        var plain = PrinterProfiles.Find("zpl-4in")!;
        Assert.True(plain.CompressedGraphics && plain.Query && plain.Rfid && plain.PrinterCounters);
        Assert.Null(plain.Notes);
    }

    [Fact]
    public void Profil_eines_Druckers_Standardprofil_und_Ersatz()
    {
        // cab JScript (C2) und Brother QL (C4): ein Profil einer anderen Sprache wird durch das Standardprofil ersetzt
        var jscript = new PrinterDefinition("j", "cab", PrinterKind.Network, "127.0.0.1") { Language = PrinterLanguage.Jscript, ProfileId = "zpl-4in" };
        Assert.Equal("jscript-4in", PrinterProfiles.For(jscript).Id);
        Assert.Equal("brotherql-62mm", PrinterProfiles.For(jscript with { Language = PrinterLanguage.BrotherQl }).Id);
        // Sprache ohne Profil (unbekannt, spätere Version): Ersatzprofil ohne Schriften und ohne Abfrage
        var unknown = jscript with { Language = (PrinterLanguage)99 };
        var profile = PrinterProfiles.For(unknown);
        Assert.Equal(((PrinterLanguage)99, "unknown"), (profile.Language, profile.Id));
        Assert.Empty(profile.Fonts);
        Assert.False(profile.Query);
        // Sprachen aus 0.2: wie bisher das erste Profil der Sprache
        Assert.Equal("epl2", PrinterProfiles.For(jscript with { Language = PrinterLanguage.Epl2 }).Id);
        Assert.Equal("zpl-4in", PrinterProfiles.For(jscript with { Language = PrinterLanguage.Zpl, ProfileId = null }).Id);
        Assert.Equal(2, PrinterProfiles.InterfaceVersion);
    }

    [Fact]
    public void Hinweise_des_Profils_fuer_die_Druckerkarte()
    {
        var profile = new PrinterProfile("zpl-emu", PrinterLanguage.Zpl, [203], 104, 991, 9_999, [],
            new ProfileNotes(() => "ZPL am Drucker einschalten", [], NotCheckedOnHardware: true, Source: "Datenblatt X, 2026"));
        var notes = Plakette.UI.Devices.DeviceUi.Notes(profile);
        Assert.Contains("ZPL am Drucker einschalten", notes, StringComparison.Ordinal);
        // Spezifikation 0.3 §7 C16c: kein Hinweis „nicht an echten Druckern geprüft“ in der App (nur in der Doku)
        Assert.DoesNotContain("echten Druckern", notes, StringComparison.Ordinal);
        Assert.Contains("Datenblatt X, 2026", notes, StringComparison.Ordinal);
        Assert.Equal("", Plakette.UI.Devices.DeviceUi.Notes(PrinterProfiles.Find("zpl-4in")!));
        // Nur „nicht geprüft“ ohne Hinweis und Quelle: nichts auf der Karte
        Assert.Equal("", Plakette.UI.Devices.DeviceUi.Notes(profile with { Notes = new ProfileNotes(null, [], NotCheckedOnHardware: true) }));
        // „Abfragen“ nach den Fähigkeiten: ZPL ja, EPL2 nein
        Assert.True(PrinterProfiles.Find("zpl-4in")!.Query);
        Assert.False(PrinterProfiles.Find("epl2")!.Query);
    }

    [Fact]
    public void Ausgelassene_Einstellungen_werden_gewarnt_nicht_still_weggelassen()
    {
        var profile = new PrinterProfile("zpl-emu", PrinterLanguage.Zpl, [203], 104, 991, 9_999, [],
            new ProfileNotes(() => "Hinweis", ["setup.speedIps", "setup.print.graphicCompression"]));
        var doc = new LabelDocument();
        Assert.Empty(ProfileWarnings.Omitted(doc, profile));
        doc.Setup.SpeedIps = 4;
        var warning = Assert.Single(ProfileWarnings.Omitted(doc, profile));
        Assert.Equal((ProfileWarnings.OmittedCode, "setup.speedIps"), (warning.Code, warning.Path));
        Assert.Contains("setup.speedIps", warning.Message, StringComparison.Ordinal);
        doc.Setup.Print.GraphicCompression = GraphicCompression.Z64;
        Assert.Equal(2, ProfileWarnings.Omitted(doc, profile).Count);
        Assert.Empty(ProfileWarnings.Omitted(doc, PrinterProfiles.Find("zpl-4in")!));
    }

    [Fact]
    public void ZPL_Weg_warnt_bei_Profil_ohne_Befehlsliste_und_ohne_Profil_bleibt_alles_wie_0_2()
    {
        var doc = new LabelDocument();
        doc.Items.Add(new LineItem { Id = "l", X = 1, Y = 1, LengthMm = 10, ThicknessMm = 0.5 });
        doc.Setup.SpeedIps = 4;
        var job = new PrintJob(doc, 1, 1, new Dictionary<string, string>(), new Dictionary<string, long>());
        var engine = LabelDataEngine.ForJob(job, new Clock());
        var plain = PrinterLanguages.WriteJobBytes(job, engine, PrinterLanguage.Zpl, long.MaxValue, CancellationToken.None);

        var warnings = new List<PrintWarning>();
        var zebra = PrinterLanguages.WriteJobBytes(job, engine, PrinterLanguage.Zpl, long.MaxValue, CancellationToken.None, null, PrinterProfiles.Find("zpl-4in"), warnings);
        Assert.Equal(plain, zebra);
        Assert.Empty(warnings);

        var emulation = new PrinterProfile("zpl-emu", PrinterLanguage.Zpl, [203], 104, 991, 9_999, [], new ProfileNotes(null, ["setup.speedIps"]));
        var bytes = PrinterLanguages.WriteJobBytes(job, engine, PrinterLanguage.Zpl, long.MaxValue, CancellationToken.None, null, emulation, warnings);
        // C5: die ausgelassene Einstellung geht nicht mit (kein ^PR), sonst gleiche Bytes
        Assert.Equal(System.Text.Encoding.UTF8.GetString(plain).Replace("^PR4\n", "", StringComparison.Ordinal), System.Text.Encoding.UTF8.GetString(bytes));
        Assert.Equal([ProfileWarnings.OmittedCode, ProfileWarnings.UncheckedCode], warnings.Select(w => w.Code));
    }

    [Fact]
    public void Treibername_schlaegt_nur_gedruckte_Sprachen_vor()
    {
        Assert.Equal(PrinterLanguage.Epl2, PrinterProfiles.SuggestLanguage("Label printer EPL"));
        Assert.Equal(PrinterLanguage.Tspl, PrinterProfiles.SuggestLanguage("Label TSPL2"));
        Assert.Equal(PrinterLanguage.Raster, PrinterProfiles.SuggestLanguage("Office Laser PCL6"));
        // Ganze Wörter: „DPLX“ ist kein DPL
        Assert.Equal(PrinterLanguage.Raster, PrinterProfiles.SuggestLanguage("Printer DPLX"));
        foreach (var info in PrinterLanguageCatalog.All.Where(i => !i.Implemented))
            foreach (var keyword in info.DriverKeywords)
                Assert.NotEqual(info.Language, PrinterProfiles.SuggestLanguage("Printer " + keyword));
        // Eine noch nicht gedruckte Sprache (Test-Haken) wird nie vorgeschlagen, eine gedruckte schon
        Assert.Equal(PrinterLanguage.BrotherQl, PrinterProfiles.SuggestLanguage("Brother QL-820NWB"));
        using (PrinterLanguageCatalog.TreatAsNotPrintedForTests(PrinterLanguage.Jscript, PrinterLanguage.BrotherQl))
        {
            Assert.NotEqual(PrinterLanguage.BrotherQl, PrinterProfiles.SuggestLanguage("Brother QL-820NWB"));
            Assert.NotEqual(PrinterLanguage.Jscript, PrinterProfiles.SuggestLanguage("cab SQUIX 4.3/300"));
        }
    }

    // ================= Quelltextsuche (Abnahme 3) =================

    /// <summary>
    /// Stellen, die mit <c>PrinterLanguage.Zpl</c> vergleichen dürfen, weil sie keine Fähigkeit abfragen: die Auflösung
    /// der Sprache (Drucker ZPL übernimmt die des Etiketts), die ausdrücklichen ZPL-Wege (§4.2, die ZPL-Vorlage), „ZPL als ganze Grafik“, die
    /// Anzeige des Namens und das Weglassen einer Bindung mit Standardwerten in der Oberfläche.
    /// </summary>
    private static readonly string[] s_allowedZplComparisons =
    [
        "src/Plakette.Core/Printing/Languages/PrinterLanguages.cs",
        "src/Plakette.Core/Rendering/Support/PrintSupport.cs",
        "src/Plakette/UI/Devices/DeviceUi.cs",
        "src/Plakette/UI/Pages/PrintPage.axaml.cs",
        "src/Plakette/UI/Catalog/LabelProperties.cs",
        "src/Plakette/UI/Designer/Print/PropertyPanel.Print.cs",
        // 1.5: die ZPL-Vorlage mit Feldern (^DF/^FN gibt es nur in ZPL)
        "src/Plakette.Core/Zpl/ZplTemplate.cs",
    ];

    [Fact]
    public void Kein_Faehigkeitsvergleich_mit_ZPL_ausserhalb_des_Katalogs()
    {
        var root = Path.Combine(RepositoryRoot(), "src");
        var found = new List<string>();
        foreach (var file in Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(RepositoryRoot(), file).Replace('\\', '/');
            if (relative.Contains("/obj/", StringComparison.Ordinal) || relative.Contains("/bin/", StringComparison.Ordinal)) continue;
            if (relative.StartsWith("src/Plakette.Core/Printing/Languages/Info/", StringComparison.Ordinal)) continue;
            if (relative.EndsWith("/PrinterLanguageCatalog.cs", StringComparison.Ordinal)) continue;
            if (s_allowedZplComparisons.Contains(relative)) continue;
            var text = File.ReadAllText(file);
            if (ZplComparison().IsMatch(text)) found.Add(relative);
        }
        Assert.True(found.Count == 0, "Vergleich mit PrinterLanguage.Zpl außerhalb des Katalogs: " + string.Join(", ", found));
    }

    [Fact]
    public void ZPL_Erzeuger_nur_ueber_den_gemeinsamen_Weg_und_die_ausdruecklichen_ZPL_Wege()
    {
        var root = Path.Combine(RepositoryRoot(), "src");
        var callers = Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Where(f => File.ReadAllText(f).Contains("ZplWriter.WriteJobBytes(", StringComparison.Ordinal))
            .Select(f => Path.GetFileName(f))
            .Order(StringComparer.Ordinal)
            .ToList();
        // PrinterLanguages (gemeinsamer Weg), JobRunner.RenderZpl (/zpl) und FormRun.RecallZpl (^XF)
        Assert.Equal(["FormRun.Print.cs", "JobRunner.cs", "PrinterLanguages.cs"], callers);
        foreach (var (file, method) in new[] { ("Forms/FormRun.Print.cs", "RecallZpl"), ("Production/Jobs/JobRunner.cs", "RenderZpl") })
        {
            var text = File.ReadAllText(Path.Combine(root, "Plakette.Core", file));
            int at = text.IndexOf(method + "(", StringComparison.Ordinal);
            int call = text.IndexOf("ZplWriter.WriteJobBytes(", at, StringComparison.Ordinal);
            int guard = text.IndexOf("PrinterLanguages.RequireZpl(", at, StringComparison.Ordinal);
            Assert.True(at >= 0 && guard > at && guard < call, file);
        }
    }

    /// <summary>
    /// Vergleiche mit ZPL in jeder Form: <c>==</c>/<c>!=</c>, Muster (<c>is</c>, <c>is not</c>, <c>or</c>, <c>and</c>),
    /// <c>case</c>, Schalterarme (<c>PrinterLanguage.Zpl =&gt;</c>, <c>… when</c>) und <c>Equals(PrinterLanguage.Zpl)</c>.
    /// </summary>
    [GeneratedRegex(@"[=!]=\s*PrinterLanguage\.Zpl\b|PrinterLanguage\.Zpl\s*[=!]=|\b(?:is|or|and)\s+(?:not\s+)?\(?\s*PrinterLanguage\.Zpl\b"
        + @"|\bcase\s+PrinterLanguage\.Zpl\b|PrinterLanguage\.Zpl\s*(?:=>|when\b)|Equals\(\s*PrinterLanguage\.Zpl\b")]
    private static partial Regex ZplComparison();

    [Theory]
    [InlineData("if (language == PrinterLanguage.Zpl)")]
    [InlineData("if (PrinterLanguage.Zpl != language)")]
    [InlineData("if (language is PrinterLanguage.Zpl)")]
    [InlineData("if (language is not PrinterLanguage.Zpl)")]
    [InlineData("if (language is PrinterLanguage.Raster or PrinterLanguage.Zpl)")]
    [InlineData("if (language is not (PrinterLanguage.Zpl or PrinterLanguage.Raster))")]
    [InlineData("case PrinterLanguage.Zpl:")]
    [InlineData("PrinterLanguage.Zpl => true,")]
    [InlineData("PrinterLanguage.Zpl when raw => true,")]
    [InlineData("if (language.Equals(PrinterLanguage.Zpl))")]
    [InlineData("if (Equals( PrinterLanguage.Zpl, language))")]
    public void Quelltextsuche_erkennt_jede_Form_des_Vergleichs(string line) => Assert.Matches(ZplComparison(), line);

    [Theory]
    [InlineData("var language = PrinterLanguage.Zpl;")]
    [InlineData("PrinterLanguage language = PrinterLanguage.Zpl)")]
    [InlineData("return printer?.Language ?? PrinterLanguage.Zpl;")]
    [InlineData("Language = PrinterLanguage.Zpl,")]
    public void Quelltextsuche_laesst_Zuweisungen_und_Standardwerte_stehen(string line) => Assert.DoesNotMatch(ZplComparison(), line);

    /// <summary>
    /// Der Ordner des Repositorys: vom Testprogramm aufwärts bis zu <c>Plakette.sln</c>. Nicht über <c>[CallerFilePath]</c> –
    /// der deterministische CI-Build (<c>ContinuousIntegrationBuild</c>) bildet die Quellpfade auf <c>/_/</c> ab, dort gibt
    /// es keinen Quellordner (in der CI: „Could not find a part of the path 'D:\_\src'“).
    /// </summary>
    private static string RepositoryRoot() => McpTestHost.RepositoryRoot();

    private sealed class Clock : IClock
    {
        public DateTimeOffset Now => new(2026, 11, 28, 12, 0, 0, TimeSpan.FromHours(1));
    }
}
