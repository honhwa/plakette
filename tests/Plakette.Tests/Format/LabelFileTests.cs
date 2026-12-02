// SPDX-License-Identifier: MIT
using System.Text.Json.Nodes;
using Plakette.Core.Data;
using Plakette.Core.Format;
using Plakette.Core.Model;
using Plakette.Tests.TestSupport;

namespace Plakette.Tests.Format;

/// <summary>Dateiformat .plakette (Spezifikation §5): Rundlauf, unbekannte Felder, Versionen, Normalisieren.</summary>
public sealed class LabelFileTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose() => _temp.Dispose();

    /// <summary>Ein Dokument mit jedem Objekttyp und jeder Variablenart, alle Werte abweichend vom Standard.</summary>
    internal static LabelDocument Everything() => new()
    {
        Description = "Versand – Grüße",
        Setup = new LabelSetup
        {
            WidthMm = 101.6, HeightMm = 152.4, Dpi = 300, Media = MediaType.BlackMark, Darkness = 25, SpeedIps = 4,
            Rotate180 = true, OffsetXMm = 1.5, OffsetYMm = 2,
        },
        Variables =
        [
            new PromptVariable { Name = "Artikel", Description = "Nummer", Prompt = "Artikelnummer?", DefaultValue = "4711", Required = true, MaxLength = 13, Allowed = AllowedCharacters.Digits },
            new CounterVariable { Name = "Zähler", Start = -5, Step = -2, RepeatEach = 3, Digits = 6, PromptForStart = true },
            new DateTimeVariable { Name = "MHD", Format = "yyyy-MM-dd", OffsetDays = 30 },
        ],
        Items =
        [
            new TextItem
            {
                Id = "0000000a", Name = "Titel", X = 5, Y = 6.25, Rotation = Rotation.R90, Locked = true, Inverted = true,
                Content = "Art. {Artikel}\nZeile 2 {{x}}", Font = TextFont.Graphic, FontHeightMm = 7.5, FontWidthMm = 6, FontFamily = "DejaVu Sans",
                Bold = true, Italic = true, BoxWidthMm = 80, MaxLines = 3, Alignment = TextAlign.Center,
            },
            new BarcodeItem
            {
                Id = "0000000b", Name = "Code", X = 10, Y = 20, Rotation = Rotation.R180, Symbology = Symbology.Gs1_128,
                Content = "(01)04012345678901(10){Artikel}", ModuleWidthDots = 3, HeightMm = 20, HumanReadable = HumanReadablePosition.Above,
                CheckDigit = true, Ratio = 2.5, QrErrorCorrection = QrErrorCorrection.H,
            },
            new LineItem { Id = "0000000c", X = 1, Y = 2, Rotation = Rotation.R270, LengthMm = 50, ThicknessMm = 1 },
            new RectangleItem { Id = "0000000d", X = 3, Y = 4, WidthMm = 40, HeightMm = 10, ThicknessMm = 2, Filled = true, Rounding = 4, Inverted = true },
            new EllipseItem { Id = "0000000e", X = 7, Y = 8, WidthMm = 12, HeightMm = 9, ThicknessMm = 0.8, Filled = true },
            new ImageItem { Id = "0000000f", X = 9, Y = 10, ImageBase64 = "iVBORw0KGgo=", WidthMm = 20, HeightMm = 15, Threshold = 90, Dither = false },
        ],
    };

    [Fact]
    public void Rundlauf_erhaelt_alle_Objekte_und_Variablen()
    {
        var json = LabelFile.Serialize(Everything());
        var loaded = LabelFile.Deserialize(json);

        Assert.Equal(json, LabelFile.Serialize(loaded));
        Assert.Equivalent(Everything(), loaded, strict: true);
        Assert.Equal([typeof(TextItem), typeof(BarcodeItem), typeof(LineItem), typeof(RectangleItem), typeof(EllipseItem), typeof(ImageItem)],
            loaded.Items.Select(i => i.GetType()));
        Assert.Equal([typeof(PromptVariable), typeof(CounterVariable), typeof(DateTimeVariable)], loaded.Variables.Select(v => v.GetType()));
    }

    [Fact]
    public void Datei_ist_camelCase_eingerueckt_mit_Enums_als_Text_ohne_null()
    {
        var json = LabelFile.Serialize(Everything());

        Assert.Contains("\"formatVersion\": 2", json);
        Assert.Contains("\n  \"labels\": [", json);
        Assert.Contains("\"type\": \"text\"", json);
        Assert.Contains("\"type\": \"barcode\"", json);
        Assert.Contains("\"type\": \"counter\"", json);
        Assert.Contains("\"media\": \"blackMark\"", json);
        Assert.Contains("\"symbology\": \"gs1_128\"", json);
        Assert.Contains("\"angle\": 90", json);
        Assert.DoesNotContain("\"rotation\"", json);
        Assert.Contains("\"alignment\": \"center\"", json);
        Assert.Contains("Grüße", json);
        Assert.Contains("\n      \"setup\": {", json);
        Assert.DoesNotContain("\r", json);
        Assert.DoesNotContain("null", LabelFile.Serialize(new LabelDocument { Items = [new TextItem()] }));
        Assert.EndsWith("}\n", json);
    }

    [Fact]
    public void Gleiche_Eingabe_gibt_gleiche_Bytes()
    {
        Assert.Equal(LabelFile.SerializeToUtf8(Everything()), LabelFile.SerializeToUtf8(Everything()));
        Assert.NotEqual(0xEF, LabelFile.SerializeToUtf8(Everything())[0]);
    }

    [Fact]
    public void Zahlen_bleiben_bitgenau_in_kuerzester_Schreibweise()
    {
        // Kapitel 14 DF-388: Werte, die keine kurze Dezimalzahl sind, kommen nach dem Lesen Bit für Bit gleich zurück
        double[] values = [0.1 + 0.2, 1.0 / 3, 25.4 / 203 * 7, 123.456789012345678, 5e-7];
        var document = new LabelDocument { Items = [.. values.Select((v, i) => (LabelItem)new RectangleItem { Id = "r" + i, X = v, Y = -v, WidthMm = 10 + v })] };

        var json = LabelFile.Serialize(document);
        var items = LabelFile.Deserialize(json).Items;

        for (int i = 0; i < values.Length; i++)
        {
            Assert.Equal(BitConverter.DoubleToInt64Bits(values[i]), BitConverter.DoubleToInt64Bits(items[i].X));
            Assert.Equal(BitConverter.DoubleToInt64Bits(-values[i]), BitConverter.DoubleToInt64Bits(items[i].Y));
            Assert.Equal(BitConverter.DoubleToInt64Bits(10 + values[i]), BitConverter.DoubleToInt64Bits(((RectangleItem)items[i]).WidthMm));
        }
        // Kürzeste Rundlauf-Schreibweise: 0,1 + 0,2 braucht 17 Stellen, 1/3 nur 16 – keine feste Stellenzahl
        Assert.Contains("\"x\": 0.30000000000000004", json, StringComparison.Ordinal);
        Assert.Contains("\"x\": 0.3333333333333333,", json, StringComparison.Ordinal);
    }

    [Fact]
    public void Unbekannte_Felder_bleiben_auf_jeder_Ebene_erhalten()
    {
        var node = JsonNode.Parse(LabelFile.Serialize(Everything()))!.AsObject();
        node["zukunft"] = new JsonObject { ["a"] = 1, ["b"] = new JsonArray(1, 2) };
        var label = node["labels"]![0]!;
        label["setup"]!["papier"] = "glänzend";
        label["pages"]![0]!["items"]![1]!["farbe"] = "rot";
        label["variables"]![0]!["quelle"] = new JsonObject { ["db"] = "x" };
        label["pages"]![0]!["ecke"] = 3;
        label["herkunft"] = "Import";

        var loaded = LabelFile.Deserialize(node.ToJsonString());
        var again = JsonNode.Parse(LabelFile.Serialize(loaded))!.AsObject();
        var labelAgain = again["labels"]![0]!;

        Assert.True(JsonNode.DeepEquals(node["zukunft"], again["zukunft"]));
        Assert.Equal("glänzend", (string?)labelAgain["setup"]!["papier"]);
        Assert.Equal("rot", (string?)labelAgain["pages"]![0]!["items"]![1]!["farbe"]);
        Assert.Equal("x", (string?)labelAgain["variables"]![0]!["quelle"]!["db"]);
        Assert.Equal("barcode", (string?)labelAgain["pages"]![0]!["items"]![1]!["type"]);
        Assert.Equal(3, (int?)labelAgain["pages"]![0]!["ecke"]);
        Assert.Equal("Import", (string?)labelAgain["herkunft"]);
        // Die Kennung des Typs steht nicht doppelt in den unbekannten Feldern
        Assert.False(loaded.Items[1].Extra!.ContainsKey("type"));
    }

    [Fact]
    public void Fehlende_Felder_bekommen_Standardwerte()
    {
        var document = LabelFile.Deserialize("""
            { "items": [ { "type": "text" }, { "type": "barcode", "content": "42" } ], "variables": [ { "type": "counter", "name": "N" } ] }
            """);

        Assert.Equal(100, document.Setup.WidthMm);
        Assert.Equal(203, document.Setup.Dpi);
        var text = Assert.IsType<TextItem>(document.Items[0]);
        Assert.Equal("Text", text.Content);
        Assert.Equal(8, text.Id.Length);
        var barcode = Assert.IsType<BarcodeItem>(document.Items[1]);
        Assert.Equal(("42", Symbology.Code128, 2), (barcode.Content, barcode.Symbology, barcode.ModuleWidthDots));
        var counter = Assert.IsType<CounterVariable>(document.Variables[0]);
        Assert.Equal(("N", 1L, 1L), (counter.Name, counter.Start, counter.Step));
        Assert.Equal("", document.Description);
    }

    [Fact]
    public void Lesen_ist_tolerant_bei_Schreibweise_Kommentaren_und_Reihenfolge()
    {
        var document = LabelFile.Deserialize("""
            {
              // von Hand bearbeitet
              "FormatVersion": 1,
              "Setup": { "Dpi": 600, "Media": "CONTINUOUS", },
              "Items": [ { "x": 4, "type": "line", "lengthMm": 12 } ],
            }
            """);

        Assert.Equal(600, document.Setup.Dpi);
        Assert.Equal(MediaType.Continuous, document.Setup.Media);
        var line = Assert.IsType<LineItem>(Assert.Single(document.Items));
        Assert.Equal((4.0, 12.0), (line.X, line.LengthMm));
    }

    [Fact]
    public void Zu_neue_Version_wird_abgelehnt()
    {
        // Spezifikation 0.3 §5.1: Version 3 ist lesbar, 4 zu neu
        var ex = Assert.Throws<LabelFileException>(() => LabelFile.Deserialize("""{ "formatVersion": 4, "labels": [ { "pages": [ { "items": [ { "type": "hologramm" } ] } ] } ] }"""));

        Assert.Contains("neueren Plakette", ex.Message);
        Assert.Contains("Formatversion 4", ex.Message);
    }

    [Theory]
    [InlineData("3.5", "3.5")]
    [InlineData("4", "4")]
    [InlineData("99999999999999999999", "99999999999999999999")]
    [InlineData("1e3", "1e3")]
    [InlineData("1e999", "1e999")]
    [InlineData("\"1e999\"", "1e999")]
    [InlineData("\"4\"", "4")]
    public void Zu_neue_Version_wird_auch_als_Bruch_grosse_Zahl_oder_Text_erkannt(string version, string shown)
    {
        var ex = Assert.Throws<LabelFileException>(() => LabelFile.Deserialize($$"""{ "formatVersion": {{version}}, "items": [] }"""));

        Assert.Contains("neueren Plakette", ex.Message);
        Assert.Contains($"Formatversion {shown}", ex.Message);
    }

    [Theory]
    [InlineData("1")]
    [InlineData("2")]
    [InlineData("3")]
    [InlineData("2.5")]
    [InlineData("\"3\"")]
    [InlineData("2.0")]
    [InlineData("\"2\"")]
    [InlineData("1.0")]
    [InlineData("\"1\"")]
    [InlineData("\" 1.0 \"")]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("-1e999")]
    [InlineData("\"-1e999\"")]
    [InlineData("0.5")]
    public void Version_bis_zur_aktuellen_wird_gelesen_auch_als_Bruch_oder_Text(string version)
    {
        var document = LabelFile.Deserialize($$"""{ "formatVersion": {{version}}, "items": [] }""");

        // Spezifikation 0.3 E1: ohne Sprache aus 0.3 wird Version 2 geschrieben, auch aus einer v3-Datei
        Assert.Equal(LabelDocument.BaseFormatVersion, document.FormatVersion);
        Assert.Contains("\"formatVersion\": 2,", LabelFile.Serialize(document));
    }

    [Theory]
    [InlineData("\"NaN\"")]
    [InlineData("\"Infinity\"")]
    [InlineData("\"-Infinity\"")]
    [InlineData("\"eins\"")]
    [InlineData("true")]
    [InlineData("null")]
    [InlineData("[]")]
    public void Version_die_keine_Zahl_ist_meldet_die_Stelle(string version)
    {
        var ex = Assert.Throws<LabelFileException>(() => LabelFile.Deserialize($$"""{ "formatVersion": {{version}}, "items": [] }"""));

        Assert.Equal("Der Inhalt ist kein Plakette-Etikett (unerwarteter Wert bei $.formatVersion).", ex.Message);
    }

    [Fact]
    public void Unbekannte_Aufzaehlungstexte_werden_zum_Standard()
    {
        // Ein Barcode-Typ, ein Medium oder eine Drehung einer späteren Version: der Rest des Etiketts bleibt lesbar
        var document = LabelFile.Deserialize("""
            {
              "setup": { "widthMm": 60, "media": "rfidTag" },
              "variables": [ { "type": "prompt", "name": "P", "allowed": "hex", "defaultValue": "7" } ],
              "items": [
                { "type": "barcode", "symbology": "future", "content": "42", "qrErrorCorrection": "x", "humanReadable": null },
                { "type": "text", "content": "Hallo", "rotation": "r45", "font": "vector", "alignment": "", "x": 3 },
                { "type": "barcode", "symbology": "QRCODE", "qrErrorCorrection": "h" }
              ]
            }
            """);

        Assert.Equal((60.0, MediaType.Gap), (document.Setup.WidthMm, document.Setup.Media));
        var prompt = Assert.IsType<PromptVariable>(Assert.Single(document.Variables));
        Assert.Equal((AllowedCharacters.Any, "7"), (prompt.Allowed, prompt.DefaultValue));
        var barcode = Assert.IsType<BarcodeItem>(document.Items[0]);
        Assert.Equal((Symbology.Code128, "42", QrErrorCorrection.M, HumanReadablePosition.Below),
            (barcode.Symbology, barcode.Content, barcode.QrErrorCorrection, barcode.HumanReadable));
        var text = Assert.IsType<TextItem>(document.Items[1]);
        Assert.Equal((Rotation.R0, TextFont.Printer, TextAlign.Left, "Hallo", 3.0), (text.Rotation, text.Font, text.Alignment, text.Content, text.X));
        // Bekannte Texte weiter ohne Groß-/Kleinschreibung
        var qr = Assert.IsType<BarcodeItem>(document.Items[2]);
        Assert.Equal((Symbology.QrCode, QrErrorCorrection.H), (qr.Symbology, qr.QrErrorCorrection));

        // Geschrieben wird wieder der gültige Standard – als Standardwert weggelassen, beim Lesen derselbe
        var json = LabelFile.Serialize(document);
        Assert.DoesNotContain("\"symbology\": \"code128\"", json);
        Assert.DoesNotContain("\"media\"", json);
        Assert.Contains("\"symbology\": \"qrCode\"", json);
        Assert.Contains("\"qrErrorCorrection\": \"h\"", json);
        Assert.DoesNotContain("future", json);
        var again = LabelFile.Deserialize(json);
        Assert.Equal((Symbology.Code128, MediaType.Gap), (((BarcodeItem)again.Items[0]).Symbology, again.Setup.Media));
    }

    [Fact]
    public void Felder_mit_Dollarzeichen_bleiben_in_Objekten_und_Variablen_erhalten()
    {
        // Bei Typen mit Typkennung („type“) lehnt der JSON-Leser „$“-Felder sonst ab – eine Datei mit $comment wäre unlesbar
        var document = LabelFile.Deserialize("""
            {
              "$schema": "https://example.org/plakette.json",
              "items": [
                null,
                { "type": "text", "$comment": "Titel", "content": "A", "$id": 7 },
                { "$type": "x", "type": "line", "lengthMm": 12 }
              ],
              "variables": [ { "type": "counter", "name": "N", "$values": [1, 2] } ]
            }
            """);

        var text = Assert.IsType<TextItem>(document.Items[0]);
        Assert.Equal("A", text.Content);
        Assert.Equal("Titel", text.Extra!["$comment"].GetString());
        Assert.Equal(7, text.Extra["$id"].GetInt32());
        var line = Assert.IsType<LineItem>(document.Items[1]);
        Assert.Equal((12.0, "x"), (line.LengthMm, line.Extra!["$type"].GetString()));
        Assert.Equal(2, Assert.IsType<CounterVariable>(Assert.Single(document.Variables)).Extra!["$values"].GetArrayLength());

        // Rundlauf: geschrieben und wieder gelesen
        var json = LabelFile.Serialize(document);
        var again = JsonNode.Parse(json)!.AsObject();
        Assert.Equal("https://example.org/plakette.json", (string?)again["$schema"]);
        var items = again["labels"]![0]!["pages"]![0]!["items"]!;
        Assert.Equal("Titel", (string?)items[0]!["$comment"]);
        Assert.Equal("text", (string?)items[0]!["type"]);
        Assert.Equal(json, LabelFile.Serialize(LabelFile.Deserialize(json)));
    }

    [Fact]
    public void Kopie_ohne_Normalisieren_bleibt_genau_gleich()
    {
        var source = Everything();
        source.Items[0].Extra = new() { ["$comment"] = System.Text.Json.JsonDocument.Parse("\"x\"").RootElement.Clone() };
        var json = LabelFile.Serialize(source);

        var copy = LabelFile.DeserializeExact(json);

        Assert.Equal(json, LabelFile.Serialize(copy));
    }

    [Theory]
    [InlineData("{ \"setup\": { \"dpi\": \"viel\" } }", "$.setup.dpi")]
    [InlineData("{ \"items\": [ { \"type\": \"text\", \"fontHeightMm\": [] } ] }", "$.items[0].fontHeightMm")]
    [InlineData("{ \"items\": [ { \"type\": \"barcode\", \"symbology\": true } ] }", "$.items[0].symbology")]
    public void Meldung_nennt_die_Stelle_ohne_Text_des_JSON_Lesers(string json, string path)
    {
        var ex = Assert.Throws<LabelFileException>(() => LabelFile.Deserialize(json));

        Assert.Equal($"Der Inhalt ist kein Plakette-Etikett (unerwarteter Wert bei {path}).", ex.Message);
        Assert.DoesNotContain("Plakette.Core", ex.Message);
    }

    [Theory]
    [InlineData("", "leer")]
    [InlineData("   ", "leer")]
    [InlineData("{ \"items\": [", "kein gültiges JSON")]
    [InlineData("[1, 2]", "kein Plakette-Etikett")]
    [InlineData("null", "kein Plakette-Etikett")]
    [InlineData("{ \"items\": [ { \"type\": \"hologramm\" } ] }", "kein Plakette-Etikett")]
    [InlineData("{ \"items\": [ { \"x\": 1 } ] }", "kein Plakette-Etikett")]
    [InlineData("{ \"setup\": { \"dpi\": \"viel\" } }", "kein Plakette-Etikett")]
    public void Unbrauchbarer_Inhalt_meldet_sich_verstaendlich(string json, string expected)
    {
        var ex = Assert.Throws<LabelFileException>(() => LabelFile.Deserialize(json));
        Assert.Contains(expected, ex.Message);
    }

    [Fact]
    public void Normalisieren_bringt_Werte_in_gueltige_Bereiche()
    {
        var document = LabelFile.Deserialize("""
            {
              "formatVersion": 0,
              "description": null,
              "setup": { "widthMm": 1, "heightMm": 5000, "dpi": 260, "media": 7, "darkness": 99, "speedIps": 0, "offsetXMm": -3, "offsetYMm": 80 },
              "variables": [ null, { "type": "counter", "name": " N ", "step": 0, "repeatEach": 0, "digits": 99 },
                             { "type": "prompt", "name": "P", "maxLength": 0, "allowed": 99 }, { "type": "datetime", "name": "D", "format": "", "offsetDays": 99999 } ],
              "items": [
                null,
                { "type": "text", "id": "aaaaaaaa", "fontHeightMm": 0, "fontWidthMm": -1, "boxWidthMm": 0, "maxLines": 500, "rotation": 5, "fontFamily": " " },
                { "type": "barcode", "id": "AAAAAAAA", "moduleWidthDots": 0, "ratio": 9, "heightMm": 0 },
                { "type": "rectangle", "id": "", "widthMm": 0, "rounding": 12 },
                { "type": "image", "threshold": 300 }
              ]
            }
            """);

        Assert.Equal(LabelDocument.BaseFormatVersion, document.FormatVersion);
        Assert.Equal("", document.Description);
        var s = document.Setup;
        Assert.Equal((5.0, 1000.0, 300, MediaType.Gap, 30, 1, 0.0, 50.0), (s.WidthMm, s.HeightMm, s.Dpi, s.Media, s.Darkness, s.SpeedIps, s.OffsetXMm, s.OffsetYMm));

        Assert.Equal(3, document.Variables.Count);
        var counter = Assert.IsType<CounterVariable>(document.Variables[0]);
        Assert.Equal(("N", 1L, 1, 20), (counter.Name, counter.Step, counter.RepeatEach, counter.Digits));
        var prompt = Assert.IsType<PromptVariable>(document.Variables[1]);
        Assert.Null(prompt.MaxLength);
        Assert.Equal(AllowedCharacters.Any, prompt.Allowed);
        var date = Assert.IsType<DateTimeVariable>(document.Variables[2]);
        Assert.Equal(("dd.MM.yyyy", 36500), (date.Format, date.OffsetDays));

        Assert.Equal(4, document.Items.Count);
        var text = Assert.IsType<TextItem>(document.Items[0]);
        Assert.Equal((1.0, (double?)null, (double?)null, 99, Rotation.R0, (string?)null), (text.FontHeightMm, text.FontWidthMm, text.BoxWidthMm, text.MaxLines, text.Rotation, text.FontFamily));
        var barcode = Assert.IsType<BarcodeItem>(document.Items[1]);
        Assert.Equal((1, 3.0, 1.0), (barcode.ModuleWidthDots, barcode.Ratio, barcode.HeightMm));
        var rectangle = Assert.IsType<RectangleItem>(document.Items[2]);
        Assert.Equal((0.1, 8), (rectangle.WidthMm, rectangle.Rounding));
        Assert.Equal(255, Assert.IsType<ImageItem>(document.Items[3]).Threshold);

        // Kennungen eindeutig (ohne Groß-/Kleinschreibung), fehlende ergänzt
        Assert.Equal("aaaaaaaa", text.Id);
        Assert.NotEqual("AAAAAAAA", barcode.Id);
        Assert.All(document.Items, i => Assert.Equal(8, i.Id.Length));
        Assert.Equal(4, document.Items.Select(i => i.Id.ToLowerInvariant()).Distinct().Count());
    }

    [Theory]
    [InlineData(1, 203)]
    [InlineData(250, 203)]
    [InlineData(252, 300)]
    [InlineData(450, 300)]
    [InlineData(451, 600)]
    [InlineData(10_000, 600)]
    public void Naechste_Aufloesung(int dpi, int expected) => Assert.Equal(expected, LabelValidator.NearestDpi(dpi));

    [Fact]
    public void Speichern_und_Laden_einer_Datei()
    {
        var path = _temp.File("unter", "ordner", "versand.plakette");

        LabelFile.Save(Everything(), path);
        var loaded = LabelFile.Load(path);

        Assert.Equivalent(Everything(), loaded, strict: true);
        Assert.Equal(["versand.plakette"], Directory.GetFiles(Path.GetDirectoryName(path)!).Select(Path.GetFileName));
    }

    [Fact]
    public void Datei_mit_BOM_wird_gelesen()
    {
        var path = _temp.File("bom.plakette");
        File.WriteAllBytes(path, [0xEF, 0xBB, 0xBF, .. LabelFile.SerializeToUtf8(Everything())]);
        Assert.Equal(6, LabelFile.Load(path).Items.Count);
    }

    [Fact]
    public void Fehler_beim_Laden_nennen_die_Datei()
    {
        var missing = Assert.Throws<LabelFileException>(() => LabelFile.Load(_temp.File("fehlt.plakette")));
        Assert.Contains("„fehlt.plakette“ ließ sich nicht öffnen", missing.Message);
        Assert.Contains("Datei nicht gefunden", missing.Message);

        var broken = _temp.File("kaputt.plakette");
        File.WriteAllText(broken, "{ \"formatVersion\": 9 }");
        var tooNew = Assert.Throws<LabelFileException>(() => LabelFile.Load(broken));
        Assert.Contains("„kaputt.plakette“", tooNew.Message);
        Assert.Contains("neueren Plakette", tooNew.Message);
    }

    [Fact]
    public void Konstanten_wie_im_Vertrag()
    {
        Assert.Equal(".plakette", LabelFile.Extension);
        Assert.Equal("application/x-plakette+json", LabelFile.MimeType);
        // Spezifikation 0.3 §5.1: höchste lesbare Version 3, geschrieben mindestens 2 (E1)
        Assert.Equal(3, LabelDocument.CurrentFormatVersion);
        Assert.Equal(2, LabelDocument.BaseFormatVersion);
    }
}
