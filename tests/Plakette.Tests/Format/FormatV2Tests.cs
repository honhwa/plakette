// SPDX-License-Identifier: MIT
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Plakette.Core.Data;
using Plakette.Core.Format;
using Plakette.Core.Model;
using Plakette.Tests.TestSupport;

namespace Plakette.Tests.Format;

/// <summary>Formatversion 2: Migration von Version 1 (Golden Files), Rundlauf aller Objektarten, Standardwerte, „$“-Felder.</summary>
public sealed class FormatV2Tests
{
    private static readonly UTF8Encoding Utf8NoBom = new(false);

    public static TheoryData<string> V1Files() => ["smoke", "text", "barcode", "shapes", "image", "variables", "unknown"];

    [Theory]
    [MemberData(nameof(V1Files))]
    public void Dateien_der_Version_1_werden_verlustfrei_auf_Version_2_gebracht(string name)
    {
        var v1 = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Format", "Golden", "v1", name + ".plakette"));

        var migrated = LabelFile.Serialize(LabelFile.Deserialize(v1));

        AssertGolden(name, migrated);
        // Deterministisch und stabil: erneut gelesen und geschrieben ergibt dieselben Bytes
        Assert.Equal(migrated, LabelFile.Serialize(LabelFile.Deserialize(v1)));
        Assert.Equal(migrated, LabelFile.Serialize(LabelFile.Deserialize(migrated)));
    }

    [Fact]
    public void Migration_stellt_Drehung_Fuellung_und_Raster_um()
    {
        var document = LabelFile.Deserialize(Read("shapes"));
        Assert.Equal(270, document.Items[0].Angle);
        Assert.Equal(Rotation.R270, document.Items[0].Rotation);
        var filled = Assert.IsType<RectangleItem>(document.Items[1]);
        Assert.Equal((FillStyle.Solid, true, true), (filled.FillStyle, filled.Filled, filled.Inverted));
        Assert.Equal(FillStyle.None, Assert.IsType<RectangleItem>(document.Items[2]).FillStyle);
        Assert.True(Assert.IsType<EllipseItem>(document.Items[3]).Filled);

        var images = LabelFile.Deserialize(Read("image"));
        Assert.Equal((DitherMode.Threshold, false), (((ImageItem)images.Items[0]).DitherMode, ((ImageItem)images.Items[0]).Dither));
        Assert.Equal(DitherMode.FloydSteinberg, ((ImageItem)images.Items[1]).DitherMode);

        var text = LabelFile.Deserialize(Read("text"));
        Assert.Equal([90.0, 0.0, 180.0], text.Items.Select(i => i.Angle));
        Assert.Equal("4711", ((PromptVariable)text.Variables[0]).DefaultValue);
    }

    [Fact]
    public void Migration_erhaelt_unbekannte_Felder_und_Dollarfelder()
    {
        var document = LabelFile.Deserialize(Read("unknown"));
        var json = JsonNode.Parse(LabelFile.Serialize(document))!.AsObject();

        Assert.Equal("https://example.org/plakette.json", (string?)json["$schema"]);
        Assert.Equal(1, (int?)json["zukunft"]!["a"]);
        var label = json["labels"]![0]!;
        Assert.Equal("glänzend", (string?)label["setup"]!["papier"]);
        Assert.Equal(600, (int?)label["setup"]!["dpi"]);
        var items = label["pages"]![0]!["items"]!.AsArray();
        Assert.Equal(2, items.Count);
        Assert.Equal(("Titel", "rot", 90), ((string?)items[0]!["$comment"], (string?)items[0]!["farbe"], (int?)items[0]!["angle"]));
        Assert.Equal("x", (string?)items[1]!["$type"]);
        var variable = label["variables"]![0]!;
        Assert.Equal(2, variable["$values"]!.AsArray().Count);
        Assert.Equal("x", (string?)variable["quelle"]!["db"]);
    }

    [Fact]
    public void Fehler_in_Dateien_der_Version_1_nennen_die_Stelle_der_Datei()
    {
        var wrongType = Assert.Throws<LabelFileException>(() => LabelFile.Deserialize("""{ "items": [ { "type": "rectangle", "filled": "ja" } ] }"""));
        Assert.Equal("Der Inhalt ist kein Plakette-Etikett (unerwarteter Wert bei $.items[0].filled).", wrongType.Message);

        var v2 = Assert.Throws<LabelFileException>(() => LabelFile.Deserialize("""{ "formatVersion": 2, "labels": [ { "pages": [ { "items": [ { "type": "text", "fontHeightMm": [] } ] } ] } ] }"""));
        Assert.Equal("Der Inhalt ist kein Plakette-Etikett (unerwarteter Wert bei $.labels[0].pages[0].items[0].fontHeightMm).", v2.Message);
    }

    [Fact]
    public void Ohne_Formatversion_entscheidet_der_Aufbau()
    {
        var v2 = LabelFile.Deserialize("""{ "labels": [ { "name": "A", "pages": [ { "items": [ { "type": "text", "angle": 45 } ] } ] } ] }""");
        Assert.Equal(("A", 45.0), (v2.PrimaryLabel.Name, v2.Items[0].Angle));

        var v1 = LabelFile.Deserialize("""{ "items": [ { "type": "text", "rotation": "r90" } ] }""");
        Assert.Equal(90, v1.Items[0].Angle);
    }

    [Fact]
    public void Vollstaendiges_Dokument_im_Rundlauf()
    {
        var json = LabelFile.Serialize(TestDocuments.Complete());

        AssertGolden("complete", json);
        var loaded = LabelFile.Deserialize(json);
        Assert.Equal(json, LabelFile.Serialize(loaded));
        Assert.Equivalent(TestDocuments.Complete(), loaded, strict: true);

        // Jede Objektart, Variablen- und Funktionsart kommt mit ihrer Art zurück
        var types = loaded.Items.Select(i => i.GetType()).ToList();
        foreach (var type in typeof(LabelItem).Assembly.GetTypes().Where(t => t.IsSubclassOf(typeof(LabelItem)) && !t.IsAbstract))
            Assert.Contains(type, types);
        foreach (var type in typeof(Variable).Assembly.GetTypes().Where(t => t.IsSubclassOf(typeof(Variable)) && !t.IsAbstract))
            Assert.Contains(type, loaded.Variables.Select(v => v.GetType()));
        foreach (var type in typeof(DataFunction).Assembly.GetTypes().Where(t => t.IsSubclassOf(typeof(DataFunction)) && !t.IsAbstract))
            Assert.Contains(type, loaded.PrimaryLabel.Functions.Select(f => f.GetType()));
        Assert.Equal(["etikett", "zweites"], loaded.Labels.Select(l => l.Id));
        Assert.Equal(3, loaded.PrimaryLabel.Pages.Count);
    }

    [Fact]
    public void Jede_Eigenschaft_des_vollstaendigen_Dokuments_steht_in_der_Datei()
    {
        // Abweichend vom Standard gesetzt → nichts darf als Standard weggelassen werden
        var json = JsonNode.Parse(LabelFile.Serialize(TestDocuments.Complete()))!;
        // Text und Barcode des Testdokuments setzen jede gemeinsame Eigenschaft und jede eigene
        var text = json["labels"]![0]!["pages"]![0]!["items"]![0]!.AsObject();
        foreach (var property in LabelFile.JsonOptions.GetTypeInfo(typeof(TextItem)).Properties.Where(p => !p.IsExtensionData && !DefaultValues.IsIgnored(p)))
            Assert.True(text.ContainsKey(property.Name), property.Name);
        var barcode = json["labels"]![0]!["pages"]![0]!["items"]![1]!.AsObject();
        foreach (var property in LabelFile.JsonOptions.GetTypeInfo(typeof(BarcodeItem)).Properties.Where(p => !p.IsExtensionData && !DefaultValues.IsIgnored(p) && p.Name is not ("name" or "description" or "anchor" or "layerId" or "visible" or "printable" or "locked" or "condition" or "keepAspectRatio" or "printMode" or "inverted" or "color" or "sampleValue" or "rules" or "clip" or "fieldZpl" or "relativeX" or "relativeY")))
            Assert.True(barcode.ContainsKey(property.Name), property.Name);
    }

    [Fact]
    public void Standardwerte_werden_weggelassen()
    {
        var json = LabelFile.Serialize(new LabelDocument { Items = [new TextItem { Id = "00000001" }] });

        Assert.Equal("""
            {
              "formatVersion": 2,
              "labels": [
                {
                  "pages": [
                    {
                      "items": [
                        {
                          "type": "text",
                          "id": "00000001"
                        }
                      ]
                    }
                  ]
                }
              ]
            }

            """.Replace("\r\n", "\n", StringComparison.Ordinal), json);
        var again = LabelFile.Deserialize(json);
        Assert.Equivalent(new TextItem { Id = "00000001" }, again.Items[0], strict: true);
    }

    [Fact]
    public void Dollarfelder_bleiben_auch_in_Gruppen_Funktionen_und_Formularen()
    {
        var json = """
            {
              "formatVersion": 2,
              "labels": [ {
                "functions": [ { "type": "concatenate", "name": "K", "$comment": "f" } ],
                "pages": [ { "items": [ { "type": "group", "items": [ { "type": "line", "$comment": "kind", "id": "abc" } ] } ] } ]
              } ],
              "forms": [ { "id": "f1", "objects": [ { "type": "button", "$id": 3 } ] } ]
            }
            """;
        var document = LabelFile.Deserialize(json);

        var child = ((GroupItem)document.Items[0]).Items[0];
        Assert.Equal("kind", child.Extra!["$comment"].GetString());
        Assert.Equal("f", document.PrimaryLabel.Functions[0].Extra!["$comment"].GetString());
        Assert.Equal(3, document.Forms[0].Objects[0].Extra!["$id"].GetInt32());
        var written = LabelFile.Serialize(document);
        Assert.Equal(written, LabelFile.Serialize(LabelFile.Deserialize(written)));
    }

    [Fact]
    public void Normalisieren_macht_Kennungen_eindeutig_und_deterministisch()
    {
        var document = LabelFile.Deserialize("""
            { "formatVersion": 2, "labels": [
              { "id": "a", "pages": [ { "id": "p", "layers": [ { "id": "" }, { "id": "x" }, { "id": "X" } ],
                "items": [ { "type": "text", "id": "same" }, { "type": "group", "items": [ { "type": "text", "id": "same", "layerId": "x" } ] } ] },
                { "id": "p", "role": "header" } ] },
              { "id": "a" }, null
            ] }
            """);

        Assert.Equal(["a", "label-1"], document.Labels.Select(l => l.Id));
        Assert.Equal(["p", "page-1"], document.PrimaryLabel.Pages.Select(p => p.Id));
        Assert.Equal(["layer-1", "x", "layer-2"], document.PrimaryLabel.MainPage.Layers.Select(l => l.Id));
        var child = ((GroupItem)document.Items[1]).Items[0];
        Assert.NotEqual("same", child.Id);
        // In Gruppen gilt die Ebene der Gruppe
        Assert.Null(child.LayerId);
    }

    [Fact]
    public void Kopie_eines_Objekts_ist_tief_mit_neuen_Kennungen()
    {
        var group = new GroupItem
        {
            Id = "g", RelativeX = new HorizontalPlacement { OffsetMm = 3 },
            Items = [new TextItem { Id = "t", Content = "a", Extra = new() { ["$comment"] = JsonDocument.Parse("\"k\"").RootElement.Clone() } }],
        };

        var copy = (GroupItem)group.Clone();

        Assert.NotEqual("g", copy.Id);
        Assert.NotEqual("t", copy.Items[0].Id);
        Assert.NotSame(group.RelativeX, copy.RelativeX);
        Assert.Equal(3, copy.RelativeX!.OffsetMm);
        Assert.Equal("k", copy.Items[0].Extra!["$comment"].GetString());
        copy.Items.Clear();
        Assert.Single(group.Items);
    }

    [Fact]
    public void Eingebettete_Dateien_stehen_nur_einmal_in_der_Datei()
    {
        var document = new LabelDocument();
        var first = LabelAssets.Add(document, [1, 2, 3], "image/png", "a.png");
        var second = LabelAssets.Add(document, [1, 2, 3], "image/png", "b.png");

        Assert.Equal(first, second);
        Assert.Single(document.Assets);
        Assert.Equal(64, first.Length);
        Assert.Equal("AQID", LabelAssets.Find(document, first.ToUpperInvariant())!.Data);
        Assert.Null(LabelAssets.Find(document, "fehlt"));
    }

    [Fact]
    public void Hauptseite_und_Sichten_fuer_Plakette_0_1()
    {
        var document = new LabelDocument();
        var back = new LabelPage { Id = "b", Side = PageSide.Back };
        document.PrimaryLabel.Pages.Insert(0, back);
        Assert.NotSame(back, document.PrimaryLabel.MainPage);
        Assert.Equal(PageSide.Front, document.PrimaryLabel.MainPage.Side);

        var empty = new LabelDocument { Labels = [] };
        Assert.Empty(empty.Items);
        Assert.Single(empty.Labels);

        var text = new TextItem { Angle = 135 };
        Assert.Equal(Rotation.R90, text.Rotation);
        text.Rotation = Rotation.R270;
        Assert.Equal(270, text.Angle);
        var rectangle = new RectangleItem { Filled = true };
        Assert.Equal(FillStyle.Solid, rectangle.FillStyle);
    }

    [Fact]
    public void Endpunkte_einer_Linie()
    {
        var line = new LineItem { X = 10, Y = 20, LengthMm = 30, ThicknessMm = 0 };
        var (start, end) = ItemGeometry.LineEndpoints(line);
        Assert.Equal((10.0, 20.0, 40.0, 20.0), (start.X, start.Y, end.X, end.Y));

        ItemGeometry.SetLineEndpoints(line, new PointMm(0, 0), new PointMm(30, 40));
        Assert.Equal(50, line.LengthMm, 9);
        Assert.Equal(53.130102354, line.Angle, 6);
        var (a, b) = ItemGeometry.LineEndpoints(line);
        Assert.Equal((0.0, 0.0, 30.0, 40.0), (Math.Round(a.X, 9), Math.Round(a.Y, 9), Math.Round(b.X, 9), Math.Round(b.Y, 9)));
    }

    private static string Read(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Format", "Golden", "v1", name + ".plakette"));

    /// <summary>Vergleich mit <c>Format/Golden/v2/*.plakette</c>; mit <c>PLAKETTE_GOLDEN_UPDATE=1</c> neu geschrieben.</summary>
    private static void AssertGolden(string name, string actual, [CallerFilePath] string sourceFile = "")
    {
        Assert.DoesNotContain('\r', actual);
        if (Environment.GetEnvironmentVariable("PLAKETTE_GOLDEN_UPDATE") == "1")
        {
            var folder = Path.Combine(Path.GetDirectoryName(sourceFile)!, "Golden", "v2");
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, name + ".plakette"), actual, Utf8NoBom);
            return;
        }
        var path = Path.Combine(AppContext.BaseDirectory, "Format", "Golden", "v2", name + ".plakette");
        Assert.True(File.Exists(path), $"Golden File fehlt: {path} (mit PLAKETTE_GOLDEN_UPDATE=1 erzeugen)");
        Assert.Equal(File.ReadAllText(path, Utf8NoBom), actual);
    }
}
