// SPDX-License-Identifier: MIT
using System.Text;
using System.Text.Json.Nodes;
using Plakette.Cli;
using Plakette.Core.Format;
using Plakette.Core.Forms;
using Plakette.Core.Model;
using Plakette.Core.Settings.Policies;
using Plakette.Tests.TestSupport;

namespace Plakette.Tests.Format;

/// <summary>
/// Spezifikation 0.3 §5.1, Entscheidung E1, §7 C1 Abnahme 6: Formatversion 3 nur, wenn ein Etikett eine Druckersprache aus
/// 0.3 bindet (auch nur als Ersatzdrucker), sonst 2; Version 3 lesbar, 4 zu neu; <c>library migrate</c> lässt v2-Dateien
/// ohne neue Sprache unverändert; die Formular-Zwischenablage bleibt bei Version 2; Golden File <c>v3/jscript.plakette</c>.
/// </summary>
public sealed class FormatVersion3Tests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose() => _temp.Dispose();

    private static LabelDocument Bound(PrinterLanguage language)
    {
        var doc = new LabelDocument { Setup = { WidthMm = 40, HeightMm = 20 } };
        doc.Setup.Printer = new PrinterBinding { Language = language };
        doc.Items.Add(new TextItem { Id = "t1", X = 2, Y = 2, Content = "cab", FontHeightMm = 3 });
        return doc;
    }

    private static int WrittenVersion(LabelDocument doc) => (int)JsonNode.Parse(LabelFile.Serialize(doc))!["formatVersion"]!;

    [Theory]
    [InlineData(PrinterLanguage.Zpl, 2)]
    [InlineData(PrinterLanguage.Epl2, 2)]
    [InlineData(PrinterLanguage.Raster, 2)]
    [InlineData(PrinterLanguage.Jscript, 3)]
    [InlineData(PrinterLanguage.BrotherQl, 3)]
    public void Version_nach_der_gebundenen_Sprache(PrinterLanguage language, int expected)
    {
        var doc = Bound(language);
        Assert.Equal(expected, LabelFile.RequiredVersion(doc));
        Assert.Equal(expected, WrittenVersion(doc));
        Assert.Equal(2, WrittenVersion(new LabelDocument()));
    }

    [Fact]
    public void Nur_ein_Ersatzdrucker_mit_JScript_ergibt_Version_3()
    {
        var doc = Bound(PrinterLanguage.Zpl);
        doc.Setup.AlternativePrinters.Add(new PrinterBinding { Language = PrinterLanguage.Jscript });
        Assert.Equal(3, WrittenVersion(doc));
        // auch im zweiten Etikett der Datei
        var two = new LabelDocument();
        two.Labels.Add(new LabelDefinition());
        two.Labels[1].Setup.AlternativePrinters.Add(new PrinterBinding { Language = PrinterLanguage.BrotherQl });
        Assert.Equal(3, LabelFile.RequiredVersion(two));
    }

    [Fact]
    public void Version_3_lesbar_4_zu_neu_und_Rundlauf()
    {
        var text = LabelFile.Serialize(Bound(PrinterLanguage.Jscript));
        var read = LabelFile.Deserialize(text);
        Assert.Equal(PrinterLanguage.Jscript, read.Setup.Printer!.Language);
        Assert.Equal(3, read.FormatVersion);
        Assert.Equal(text, LabelFile.Serialize(read));
        Assert.Contains("\"language\": \"jscript\"", text, StringComparison.Ordinal);

        var tooNew = Assert.Throws<LabelFileException>(() => LabelFile.Deserialize(text.Replace("\"formatVersion\": 3", "\"formatVersion\": 4", StringComparison.Ordinal)));
        // „mit neuerer Plakette erstellt“: genau die übersetzte Meldung für Version 4 (diese Version liest bis 3)
        Assert.Equal(string.Format(System.Globalization.CultureInfo.CurrentCulture, Plakette.Core.Resources.Strings.Core_Format_TooNew, "4", 3), tooNew.Message);

        // Ohne Bindung wird wieder Version 2 geschrieben
        read.Setup.Printer = null;
        Assert.Equal(2, WrittenVersion(read));
    }

    [Theory]
    [InlineData("null")]
    [InlineData("\"\"")]
    [InlineData("\"  \"")]
    public void Leere_Sprache_ist_wie_in_0_2_ZPL_und_bleibt_Version_2(string language)
    {
        // Plakette 0.2 las null und einen leeren Text als Standard ZPL – eine solche Datei druckt weiter und bleibt Version 2
        var text = "{\"formatVersion\":2,\"labels\":[{\"setup\":{\"printer\":{\"language\":" + language + "},\"alternativePrinters\":[{\"language\":" + language + "}]}}]}";
        var read = LabelFile.Deserialize(text);
        Assert.Equal(PrinterLanguage.Zpl, read.Setup.Printer!.Language);
        Assert.Equal(PrinterLanguage.Zpl, read.Setup.AlternativePrinters[0].Language);
        Assert.DoesNotContain(LabelValidator.Validate(read), i => i.Code == "setup.printer.language");
        Assert.DoesNotContain("setup.printer.language", Plakette.Core.Rendering.PrintSupport.Unsupported(read));
        var saved = LabelFile.Serialize(read);
        Assert.Equal(2, WrittenVersion(read));
        Assert.Contains("\"formatVersion\": 2", saved, StringComparison.Ordinal);
        Assert.DoesNotContain("-1", saved, StringComparison.Ordinal);
    }

    [Fact]
    public void Kette_1_2_3_und_unbekannte_Sprache_bleibt_stehen()
    {
        var v1 = LabelFile.Deserialize("""{ "formatVersion": 1, "setup": { "printer": { "language": "jscript" } }, "items": [] }""");
        Assert.Equal(PrinterLanguage.Jscript, v1.Setup.Printer!.Language);
        Assert.Equal(3, v1.FormatVersion);

        var unknown = LabelFile.Deserialize("""{ "formatVersion": 3, "labels": [ { "setup": { "printer": { "language": 99 }, "alternativePrinters": [ { "language": "escpos" } ] } } ] }""");
        Assert.False(Enum.IsDefined(unknown.Setup.Printer!.Language));
        Assert.False(Enum.IsDefined(unknown.Setup.AlternativePrinters[0].Language));
        Assert.Contains(LabelValidator.Validate(unknown), i => i.Code == "setup.printer.language");
        Assert.Contains("setup.printer.language", Plakette.Core.Rendering.PrintSupport.Unsupported(unknown));
    }

    [Theory]
    [InlineData("99")]
    [InlineData("\"escpos\"")]
    public void Unbekannte_Sprache_wird_mit_der_hoechsten_Version_geschrieben(string language)
    {
        // Sonst läse Plakette 0.2 die Datei (Version 2) und druckte sie still als ZPL
        var unknown = LabelFile.Deserialize("{ \"formatVersion\": 3, \"labels\": [ { \"setup\": { \"printer\": { \"language\": " + language + " } } } ] }");
        Assert.False(Enum.IsDefined(unknown.Setup.Printer!.Language));
        Assert.Equal(LabelDocument.CurrentFormatVersion, LabelFile.RequiredVersion(unknown));
        Assert.StartsWith("{\n  \"formatVersion\": 3,", LabelFile.Serialize(unknown), StringComparison.Ordinal);

        var alternative = LabelFile.Deserialize("{ \"formatVersion\": 3, \"labels\": [ { \"setup\": { \"alternativePrinters\": [ { \"language\": " + language + " } ] } } ] }");
        Assert.Equal(3, LabelFile.RequiredVersion(alternative));
        Assert.Equal(3, Plakette.Core.Printing.Languages.PrinterLanguageCatalog.MinFormatVersion((PrinterLanguage)99));
    }

    /// <summary>
    /// Eine unbekannte Druckersprache als Text (z. B. aus einer späteren Version) geht beim Speichern nicht verloren: Sie wird
    /// wieder als derselbe Text geschrieben (nicht als -1), auch nach Laden, Speichern und erneutem Laden; eine unbekannte
    /// Zahl bleibt die Zahl. Bekannte Sprachen schreiben ihren Namen wie bisher.
    /// </summary>
    [Fact]
    public void Unbekannte_Sprache_als_Text_bleibt_beim_Speichern_erhalten()
    {
        var json = """{ "formatVersion": 3, "labels": [ { "setup": { "printer": { "language": "escPosZukunft" }, "alternativePrinters": [ { "language": "Fantasie" }, { "language": 99 }, { "language": "epl2" } ] } } ] }""";
        var first = LabelFile.Deserialize(json);
        Assert.False(Enum.IsDefined(first.Setup.Printer!.Language));
        Assert.NotEqual(first.Setup.Printer!.Language, first.Setup.AlternativePrinters[0].Language);

        var saved = LabelFile.Serialize(first);
        var again = LabelFile.Serialize(LabelFile.Deserialize(saved));
        Assert.Equal(saved, again);
        var setup = System.Text.Json.Nodes.JsonNode.Parse(again)!["labels"]![0]!["setup"]!;
        Assert.Equal("escPosZukunft", (string?)setup["printer"]!["language"]);
        Assert.Equal("Fantasie", (string?)setup["alternativePrinters"]![0]!["language"]);
        Assert.Equal(99, (int?)setup["alternativePrinters"]![1]!["language"]);
        Assert.Equal("epl2", (string?)setup["alternativePrinters"]![2]!["language"]);
        Assert.DoesNotContain("-1", again, StringComparison.Ordinal);
        Assert.Contains(LabelValidator.Validate(LabelFile.Deserialize(again)), i => i.Code == "setup.printer.language");

        // Derselbe Text ergibt denselben Wert (gleiche Datei zweimal gelesen)
        Assert.Equal(first.Setup.Printer!.Language, LabelFile.Deserialize(json).Setup.Printer!.Language);
    }

    [Fact]
    public void Golden_File_v3_jscript()
    {
        var doc = Bound(PrinterLanguage.Jscript);
        var text = LabelFile.Serialize(doc);
        var path = Path.Combine(AppContext.BaseDirectory, "Format", "Golden", "v3", "jscript.plakette");
        if (Environment.GetEnvironmentVariable("PLAKETTE_GOLDEN_UPDATE") == "1")
        {
            var source = Path.Combine(SourceFolder(), "Golden", "v3", "jscript.plakette");
            Directory.CreateDirectory(Path.GetDirectoryName(source)!);
            File.WriteAllText(source, text, new UTF8Encoding(false));
            return;
        }
        Assert.True(File.Exists(path), "Golden File fehlt (mit PLAKETTE_GOLDEN_UPDATE=1 erzeugen)");
        var golden = File.ReadAllText(path).Replace("\r\n", "\n", StringComparison.Ordinal);
        Assert.Equal(golden, text);
        Assert.Equal(golden, LabelFile.Serialize(LabelFile.Deserialize(golden)));
        Assert.StartsWith("{\n  \"formatVersion\": 3,", golden, StringComparison.Ordinal);
    }

    [Fact]
    public void Formular_Zwischenablage_bleibt_bei_Version_2()
    {
        // Formulare binden keine Druckersprache: die Zwischenablage liest sie als Datei der Version 2
        var form = new FormDefinition { Id = "f" };
        var text = FormClipboard.CopyObjects([new FormObject { Id = "b1", Type = "button" }]);
        Assert.Single(FormClipboard.PasteObjects(text, form)!);
        var wrapped = new LabelDocument { Forms = [form] };
        Assert.Equal(2, LabelFile.RequiredVersion(wrapped));
        // Der JSON-Text, als den die Zwischenablage gelesen wird, trägt formatVersion 2 – für Objekte wie für Aktionen
        foreach (var (copied, kind, property) in new[]
        {
            (text, FormClipboard.ObjectsKind, "objects"),
            (FormClipboard.CopyActions([new FormAction { Id = "a1", Type = FormActionTypes.PrintLabel }]), FormClipboard.ActionsKind, "actions"),
        })
        {
            var carrier = JsonNode.Parse(FormClipboard.CarrierDocument(copied, kind, property)!)!;
            Assert.Equal(2, (int)carrier["formatVersion"]!);
            Assert.Equal(2, LabelFile.Deserialize(carrier.ToJsonString()).FormatVersion);
        }
    }

    [Fact]
    public void Library_migrate_laesst_v2_ohne_neue_Sprache_unveraendert()
    {
        var plain = _temp.File("plain.plakette");
        LabelFile.Save(Bound(PrinterLanguage.Epl2), plain);
        var before = File.ReadAllBytes(plain);
        // Eine handgemachte v2-Datei mit cab JScript braucht Version 3
        var handmade = _temp.File("handmade.plakette");
        File.WriteAllText(handmade, LabelFile.Serialize(Bound(PrinterLanguage.Jscript)).Replace("\"formatVersion\": 3", "\"formatVersion\": 2", StringComparison.Ordinal));

        var (code, output, error) = Cli("migrieren", _temp.Path, "--json");

        Assert.True(code == 0, output + error);
        Assert.Equal(before, File.ReadAllBytes(plain));
        Assert.False(File.Exists(plain + ".v2.bak"));
        var json = JsonNode.Parse(output)!;
        var files = json["result"]!["files"]!.AsArray();
        var plainEntry = files.Single(f => ((string?)f!["source"])!.EndsWith("plain.plakette", StringComparison.Ordinal))!;
        Assert.Equal("current", (string?)plainEntry["status"]);
        var handmadeEntry = files.Single(f => ((string?)f!["source"])!.EndsWith("handmade.plakette", StringComparison.Ordinal))!;
        Assert.Equal(("migrated", 3), ((string?)handmadeEntry["status"], (int?)handmadeEntry["targetVersion"]));
        Assert.True(File.Exists(handmade + ".v2.bak"));
        Assert.Contains("\"formatVersion\": 3", File.ReadAllText(handmade), StringComparison.Ordinal);
    }

    private (int Code, string Out, string Err) Cli(params string[] args)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        var context = new CliContext(output, error)
        {
            SettingsPath = _temp.File("einstellungen.json"),
            Input = new StringReader(""),
            Layers = SettingsLayers.Empty,
            DesktopFolder = _temp.Path,
        };
        int code = CommandLine.Run(args, context);
        return (code, output.ToString(), error.ToString());
    }

    private static string SourceFolder([System.Runtime.CompilerServices.CallerFilePath] string source = "") => Path.GetDirectoryName(source)!;
}
