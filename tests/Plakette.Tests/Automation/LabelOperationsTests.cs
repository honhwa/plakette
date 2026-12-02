// SPDX-License-Identifier: MIT
using System.Text.Json.Nodes;
using Plakette.Core.Automation;
using Plakette.Core.Data;
using Plakette.Core.Export;
using Plakette.Core.Format;
using Plakette.Core.Model;
using Plakette.Core.Rendering;
using Plakette.Core.Security;
using Plakette.Core.Settings;
using Plakette.Tests.Security;
using Plakette.Tests.TestSupport;

namespace Plakette.Tests.Automation;

/// <summary>
/// C8 Abnahme 2 – 4: Operationen auf Etiketten (atomar, Merge-Patch, Schutz, Revision, Probelauf, Gruppen, Kennungen). Beim
/// Gruppieren gelesene Bilder auf anderen Rechnern nur aus files.trustedHosts (SEC-044).
/// </summary>
[Collection(PathGuardCollection.Name)]
public sealed class LabelOperationsTests
{
    private static readonly AutomationPolicy Full = new(new PlaketteSettings());

    private static (AutomationWorkspace Workspace, WorkspaceDocument Entry) Open(LabelDocument? document = null)
    {
        var workspace = new AutomationWorkspace();
        return (workspace, workspace.Open(document ?? C8Documents.Simple(), WorkspaceOrigin.New));
    }

    private static OperationResult Edit(WorkspaceDocument entry, string operations, AutomationPolicy? policy = null, int? expected = null, bool dryRun = false) =>
        LabelOperations.Apply(entry, JsonNode.Parse(operations), policy ?? Full, expected, null, dryRun);

    private static AutomationException Refused(WorkspaceDocument entry, string operations, AutomationPolicy? policy = null, int? expected = null)
    {
        var before = LabelFile.Serialize(entry.Document);
        int revision = entry.Revision;
        var ex = Assert.Throws<AutomationException>(() => Edit(entry, operations, policy, expected));
        // Alles oder nichts: das Dokument bleibt byte-gleich, die Revision bleibt
        Assert.Equal(before, LabelFile.Serialize(entry.Document));
        Assert.Equal(revision, entry.Revision);
        return ex;
    }

    // ================= Abnahme 2: Eigenschaften und Atomarität =================

    [Fact]
    public void Unbekannte_Eigenschaft_wird_mit_Pfad_und_Schema_Ausschnitt_abgelehnt()
    {
        var (_, entry) = Open();

        var ex = Refused(entry, """[{"op":"update","id":"70000001","set":{"fontSize":12}}]""");

        Assert.Equal(AutomationCodes.OperationProperty, ex.Code);
        Assert.Equal("operations[0].set.fontSize", (string?)ex.Details!["path"]);
        var allowed = ex.Details["schema"]!["allowedProperties"]!.AsArray().Select(n => (string?)n).ToList();
        Assert.Contains("fontHeightMm", allowed);
        Assert.Contains("operations[0].set.fontSize", ex.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("""{"fontHeightMm":"groß"}""", "operations[0].set.fontHeightMm")]
    [InlineData("""{"alignment":"diagonal"}""", "operations[0].set.alignment")]
    [InlineData("""{"bold":1}""", "operations[0].set.bold")]
    [InlineData("""{"relativeX":{"edge":"middle"}}""", "operations[0].set.relativeX.edge")]
    public void Falscher_Typ_wird_mit_Pfad_abgelehnt(string set, string path)
    {
        var (_, entry) = Open();

        var ex = Refused(entry, """[{"op":"update","id":"70000001","set":""" + set + "}]");

        Assert.Equal(AutomationCodes.OperationProperty, ex.Code);
        Assert.Equal(path, (string?)ex.Details!["path"]);
        Assert.NotNull(ex.Details["schema"]);
    }

    [Fact]
    public void Zweihundert_Operationen_deren_letzte_scheitert_aendern_nichts()
    {
        var (_, entry) = Open();
        var ops = new JsonArray();
        for (int i = 0; i < 199; i++)
            ops.Add(JsonNode.Parse("""{"op":"add","item":{"type":"text","x":""" + (i % 50).ToString(System.Globalization.CultureInfo.InvariantCulture) + ""","y":1,"content":"T""" + i.ToString(System.Globalization.CultureInfo.InvariantCulture) + "\"}}"));
        ops.Add(JsonNode.Parse("""{"op":"update","id":"70000001","set":{"gibtEsNicht":true}}"""));
        Assert.Equal(AutomationLimits.MaxOperations, ops.Count);

        var ex = Refused(entry, ops.ToJsonString());

        Assert.Equal(AutomationCodes.OperationProperty, ex.Code);
        Assert.Equal(199, (int)ex.Details!["index"]!);
        Assert.Equal(3, entry.Document.Items.Count);
    }

    [Fact]
    public void Mehr_als_zweihundert_Operationen_werden_abgelehnt()
    {
        var (_, entry) = Open();
        var ops = new JsonArray();
        for (int i = 0; i < AutomationLimits.MaxOperations + 1; i++) ops.Add(JsonNode.Parse("""{"op":"order","id":"70000001","to":"front"}"""));

        var ex = Refused(entry, ops.ToJsonString());

        Assert.Equal(AutomationCodes.Size, ex.Code);
    }

    [Fact]
    public void Typ_und_Kennung_lassen_sich_nicht_aendern()
    {
        var (_, entry) = Open();
        Assert.Equal(AutomationCodes.OperationProperty, Refused(entry, """[{"op":"update","id":"70000001","set":{"type":"barcode"}}]""").Code);
        Assert.Equal(AutomationCodes.OperationProperty, Refused(entry, """[{"op":"update","id":"70000001","set":{"id":"neu"}}]""").Code);
    }

    // ================= Abnahme 3: jede Operationsart =================

    [Fact]
    public void Add_legt_an_mit_Ebene_und_nach_einem_Objekt()
    {
        var document = C8Documents.Simple();
        document.PrimaryLabel.MainPage.Layers.Add(new Layer { Id = "unten", Name = "Unten" });
        document.PrimaryLabel.MainPage.Layers.Add(new Layer { Id = "oben", Name = "Oben" });
        var (_, entry) = Open(document);

        var result = Edit(entry, """
            [{"op":"add","item":{"type":"text","id":"80000001","x":3,"y":30,"content":"{Artikel}","fontHeightMm":4},"label":0,"page":"main","layer":"oben","after":null},
             {"op":"add","item":{"type":"line","x":0,"y":20},"after":"70000001"}]
            """);

        Assert.Equal(1, result.Revision);
        Assert.Equal(2, result.Created.Count);
        Assert.Equal("80000001", result.Created[0]);
        var items = entry.Document.Items;
        Assert.IsType<LineItem>(items[1]); // direkt nach 70000001
        Assert.Equal("oben", items[^1].LayerId);
        Assert.Equal("80000001", items[^1].Id);
    }

    [Theory]
    [InlineData("""[{"op":"add"}]""", AutomationCodes.OperationInvalid)]
    [InlineData("""[{"op":"add","item":{"x":3}}]""", AutomationCodes.OperationProperty)]
    [InlineData("""[{"op":"add","item":{"type":"hologram"}}]""", AutomationCodes.OperationProperty)]
    [InlineData("""[{"op":"add","item":{"type":"text","id":"70000002"}}]""", AutomationCodes.OperationConflict)]
    [InlineData("""[{"op":"add","item":{"type":"text"},"layer":"fehlt"}]""", AutomationCodes.OperationNotFound)]
    [InlineData("""[{"op":"add","item":{"type":"text"},"page":"rückseite"}]""", AutomationCodes.OperationNotFound)]
    [InlineData("""[{"op":"add","item":{"type":"text"},"label":3}]""", AutomationCodes.OperationNotFound)]
    [InlineData("""[{"op":"add","item":{"type":"text"},"after":"00000000"}]""", AutomationCodes.OperationNotFound)]
    [InlineData("""[{"op":"update","id":"00000000","set":{"x":1}}]""", AutomationCodes.OperationNotFound)]
    [InlineData("""[{"op":"update","id":"70000001"}]""", AutomationCodes.OperationInvalid)]
    [InlineData("""[{"op":"delete","ids":["70000001","00000000"]}]""", AutomationCodes.OperationNotFound)]
    [InlineData("""[{"op":"delete","ids":[]}]""", AutomationCodes.OperationInvalid)]
    [InlineData("""[{"op":"order","id":"70000001","to":"oben"}]""", AutomationCodes.OperationInvalid)]
    [InlineData("""[{"op":"order","id":"00000000","to":"front"}]""", AutomationCodes.OperationNotFound)]
    [InlineData("""[{"op":"setup","set":{"widthMm":"breit"}}]""", AutomationCodes.OperationProperty)]
    [InlineData("""[{"op":"setup","label":1,"set":{"widthMm":50}}]""", AutomationCodes.OperationNotFound)]
    [InlineData("""[{"op":"addVariable","variable":{"type":"counter","name":"Artikel"}}]""", AutomationCodes.OperationConflict)]
    [InlineData("""[{"op":"addVariable","variable":{"type":"counter","name":"1 Nr"}}]""", AutomationCodes.OperationInvalid)]
    [InlineData("""[{"op":"addVariable","variable":{"type":"zufall","name":"Nr"}}]""", AutomationCodes.OperationProperty)]
    [InlineData("""[{"op":"updateVariable","name":"Fehlt","set":{"digits":5}}]""", AutomationCodes.OperationNotFound)]
    [InlineData("""[{"op":"updateVariable","name":"Artikel","set":{"digits":5}}]""", AutomationCodes.OperationProperty)]
    [InlineData("""[{"op":"deleteVariable","name":"Fehlt"}]""", AutomationCodes.OperationNotFound)]
    [InlineData("""[{"op":"addFunction","function":{"type":"concatenate","name":"Artikel"}}]""", AutomationCodes.OperationConflict)]
    [InlineData("""[{"op":"updateFunction","name":"Fehlt","set":{}}]""", AutomationCodes.OperationNotFound)]
    [InlineData("""[{"op":"deleteFunction","name":"Fehlt"}]""", AutomationCodes.OperationNotFound)]
    [InlineData("""[{"op":"addDatabase","database":{"name":"Kunden","kind":"papier"}}]""", AutomationCodes.OperationProperty)]
    [InlineData("""[{"op":"updateDatabase","name":"Fehlt","set":{}}]""", AutomationCodes.OperationNotFound)]
    [InlineData("""[{"op":"deleteDatabase","name":"Fehlt"}]""", AutomationCodes.OperationNotFound)]
    [InlineData("""[{"op":"group","ids":["70000001"]}]""", AutomationCodes.OperationInvalid)]
    [InlineData("""[{"op":"group","ids":["70000001","00000000"]}]""", AutomationCodes.OperationNotFound)]
    [InlineData("""[{"op":"ungroup","id":"70000001"}]""", AutomationCodes.OperationInvalid)]
    [InlineData("""[{"op":"ungroup","id":"00000000"}]""", AutomationCodes.OperationNotFound)]
    [InlineData("""[{"op":"zaubern"}]""", AutomationCodes.OperationInvalid)]
    [InlineData("""[42]""", AutomationCodes.OperationInvalid)]
    [InlineData("""{"op":"add"}""", AutomationCodes.OperationInvalid)]
    public void Fehlerfaelle_jeder_Operationsart(string operations, string code)
    {
        var (_, entry) = Open();

        Assert.Equal(code, Refused(entry, operations).Code);
    }

    [Theory]
    [InlineData("""[{"op":"delete","ids":["70000001","00000000"]}]""", "operations[0].ids[1]")]
    [InlineData("""[{"op":"delete","ids":["70000001","70000001","00000000"]}]""", "operations[0].ids[2]")]
    [InlineData("""[{"op":"delete","ids":["70000001",""]}]""", "operations[0].ids[1]")]
    [InlineData("""[{"op":"group","ids":["70000001","00000000"]}]""", "operations[0].ids[1]")]
    [InlineData("""[{"op":"add","item":{"type":"text"},"after":"00000000"}]""", "operations[0].after")]
    [InlineData("""[{"op":"update","id":"00000000","set":{"x":1}}]""", "operations[0].id")]
    public void Fehler_nennen_den_Pfad_der_Kennung(string operations, string path)
    {
        var (_, entry) = Open();

        Assert.Equal(path, (string?)Refused(entry, operations).Details!["path"]);
    }

    // Ein Dokument mit Gruppe „g1“ (Kind „c0“) vor dem Barcode 70000002 und einer Ellipse „e1“, die sich auf ihn bezieht
    private static LabelDocument WithGroupAndReference()
    {
        var document = C8Documents.Simple();
        document.Items.Insert(0, new GroupItem { Id = "g1", WidthMm = 10, HeightMm = 10, Items = [new TextItem { Id = "c0", Content = "alt" }] });
        document.Items.Add(new EllipseItem
        {
            Id = "e1",
            X = 30,
            RelativeY = new VerticalPlacement { Reference = PositionReference.Object, ObjectId = "70000002", Edge = VerticalEdge.Bottom, OffsetMm = 1 },
        });
        return document;
    }

    [Fact]
    public void Update_lehnt_vergebene_Kennungen_der_Kinder_ab_und_benennt_nichts_um()
    {
        var (_, entry) = Open(WithGroupAndReference());

        var taken = Refused(entry, """[{"op":"update","id":"g1","set":{"items":[{"type":"text","id":"70000002"}]}}]""");
        Assert.Equal(AutomationCodes.OperationConflict, taken.Code);
        Assert.Equal("operations[0].set.items[0].id", (string?)taken.Details!["path"]);
        var twice = Refused(entry, """[{"op":"update","id":"g1","set":{"items":[{"type":"text","id":"n1"},{"type":"text","id":"N1"}]}}]""");
        Assert.Equal(AutomationCodes.OperationConflict, twice.Code);
        Assert.Equal("operations[0].set.items[1].id", (string?)twice.Details!["path"]);

        var result = Edit(entry, """[{"op":"update","id":"g1","set":{"items":[{"type":"text","id":"n1"},{"type":"text","content":"neu"}]}}]""");

        var group = Assert.IsType<GroupItem>(entry.Document.Items[0]);
        Assert.Equal("n1", group.Items[0].Id);
        var generated = group.Items[1].Id;
        Assert.Equal(["g1"], result.Changed);
        Assert.Equal(["n1", generated], result.Created);
        Assert.Equal(["c0"], result.Deleted);
        // Nichts anderes wurde umbenannt; der Bezug der Ellipse zeigt weiter auf den Barcode
        Assert.Equal(["g1", "70000001", "70000002", "70000003", "e1"], entry.Document.Items.Select(i => i.Id));
        Assert.Equal("70000002", entry.Document.Items.OfType<EllipseItem>().Single().RelativeY!.ObjectId);
        Assert.IsType<BarcodeItem>(entry.Document.Items[2]);

        // Ein Kind, das bleibt, gilt als geändert, wenn es sich ändert
        var kept = Edit(entry, """[{"op":"update","id":"g1","set":{"items":[{"type":"text","id":"n1","content":"anders"}]}}]""");
        Assert.Equal(["g1", "n1"], kept.Changed);
        Assert.Equal([generated], kept.Deleted);
        Assert.Empty(kept.Created);
    }

    [Fact]
    public void Add_lehnt_doppelte_und_vergebene_Kennungen_der_Kinder_ab()
    {
        var (_, entry) = Open(WithGroupAndReference());

        var twice = Refused(entry, """[{"op":"add","item":{"type":"group","id":"g2","items":[{"type":"text","id":"c1"},{"type":"text","id":"c1"}]}}]""");
        Assert.Equal(AutomationCodes.OperationConflict, twice.Code);
        Assert.Equal("operations[0].item.items[1].id", (string?)twice.Details!["path"]);
        var taken = Refused(entry, """[{"op":"add","item":{"type":"group","items":[{"type":"text","id":"70000002"}]}}]""");
        Assert.Equal(AutomationCodes.OperationConflict, taken.Code);
        Assert.Equal("operations[0].item.items[0].id", (string?)taken.Details!["path"]);
        var root = Refused(entry, """[{"op":"add","item":{"type":"group","id":"g3","items":[{"type":"text","id":"G3"}]}}]""");
        Assert.Equal("operations[0].item.items[0].id", (string?)root.Details!["path"]);

        var result = Edit(entry, """[{"op":"add","item":{"type":"group","id":"g2","items":[{"type":"text","id":"c1"},{"type":"text"},{"type":"table","rows":[{"cells":[{"item":{"type":"text"}}]}]}]}}]""");

        var ids = ItemTree.All(entry.Document.PrimaryLabel).Select(l => l.Item.Id).ToList();
        Assert.Equal(5, result.Created.Count);
        Assert.Equal(["g2", "c1"], result.Created.Take(2));
        Assert.All(result.Created, id => Assert.Contains(id, ids));
        Assert.Equal(ids.Count, ids.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Equal("70000002", entry.Document.Items.OfType<EllipseItem>().Single().RelativeY!.ObjectId);
    }

    [Fact]
    public void Update_aendert_nur_die_genannten_Eigenschaften()
    {
        var (_, entry) = Open();

        var result = Edit(entry, """[{"op":"update","id":"70000002","set":{"x":5,"heightMm":12}}]""");

        Assert.Equal(["70000002"], result.Changed);
        var barcode = Assert.IsType<BarcodeItem>(entry.Document.Items[1]);
        Assert.Equal(5, barcode.X);
        Assert.Equal(10, barcode.Y);
        Assert.Equal("12345678", barcode.Content);
    }

    [Fact]
    public void Delete_entfernt_auch_die_Kinder_einer_Gruppe()
    {
        var (_, entry) = Open();
        Edit(entry, """[{"op":"group","ids":["70000001","70000002"],"name":"Kopf"}]""");
        var group = entry.Document.Items.OfType<GroupItem>().Single();

        var result = Edit(entry, $$"""[{"op":"delete","ids":["{{group.Id}}"]}]""");

        Assert.Equal([group.Id, "70000001", "70000002"], result.Deleted);
        Assert.Single(entry.Document.Items);
    }

    [Fact]
    public void Delete_uebergeht_Kinder_einer_genannten_Gruppe_und_doppelte_Kennungen()
    {
        var (_, entry) = Open();
        Edit(entry, """[{"op":"group","ids":["70000001","70000002"],"name":"Kopf"}]""");
        var group = entry.Document.Items.OfType<GroupItem>().Single();

        // Gruppe samt Kind (wie eine Auswahl über die Übersicht), dieselbe Kennung doppelt, anders geschrieben
        var result = Edit(entry, $$"""[{"op":"delete","ids":["{{group.Id}}","70000002","{{group.Id.ToLowerInvariant()}}","70000003","70000003"]}]""");

        Assert.Equal([group.Id, "70000001", "70000002", "70000003"], result.Deleted);
        Assert.Empty(entry.Document.Items);

        // Eine wirklich unbekannte Kennung bleibt ein Fehler
        var (_, other) = Open();
        Assert.Equal(AutomationCodes.OperationNotFound, Refused(other, """[{"op":"delete","ids":["70000001","70000001","00000000"]}]""").Code);
        Assert.Equal(3, other.Document.Items.Count);
    }

    /// <summary>
    /// Kennungen sind nur je Etikett eindeutig: ohne „label“ löscht delete wie update/order nur den ersten Treffer – eine gleiche
    /// Kennung in einem weiteren Etikett bleibt, und <c>deleted</c> nennt jedes Objekt einmal.
    /// </summary>
    [Fact]
    public void Delete_ohne_Etikett_laesst_gleiche_Kennungen_in_weiteren_Etiketten()
    {
        static (WorkspaceDocument Entry, string Group) TwoLabels()
        {
            var document = C8Documents.Simple();
            var second = new LabelDefinition { Id = "zwei" };
            second.MainPage.Items.Add(new TextItem { Id = "70000001", X = 1, Y = 1, Content = "zweites Etikett", FontHeightMm = 3 });
            document.Labels.Add(second);
            var (_, entry) = Open(document);
            Edit(entry, """[{"op":"group","ids":["70000001","70000002"],"label":0}]""");
            return (entry, entry.Document.Labels[0].MainPage.Items.OfType<GroupItem>().Single().Id);
        }

        // Das Objekt des zweiten Etiketts ist unverändert da
        static void SecondKept(WorkspaceDocument entry)
        {
            var text = Assert.IsType<TextItem>(Assert.Single(entry.Document.Labels[1].MainPage.Items));
            Assert.Equal(("70000001", "zweites Etikett"), (text.Id, text.Content));
        }

        // Gruppe samt Kind
        var (entry, group) = TwoLabels();
        var result = Edit(entry, $$"""[{"op":"delete","ids":["{{group}}","70000001"]}]""");
        Assert.Equal([group, "70000001", "70000002"], result.Deleted);
        Assert.Equal(["70000003"], entry.Document.Labels[0].MainPage.Items.Select(i => i.Id));
        SecondKept(entry);

        // Dieselbe Kennung doppelt: nur der erste Treffer (das Kind der Gruppe im ersten Etikett)
        (entry, _) = TwoLabels();
        result = Edit(entry, """[{"op":"delete","ids":["70000001","70000001"]}]""");
        Assert.Equal(["70000001"], result.Deleted);
        Assert.Equal(["70000002"], entry.Document.Labels[0].MainPage.Items.OfType<GroupItem>().Single().Items.Select(i => i.Id));
        SecondKept(entry);

        // Mit „label“ wird das Objekt des genannten Etiketts gelöscht
        (entry, _) = TwoLabels();
        result = Edit(entry, """[{"op":"delete","ids":["70000001"],"label":1}]""");
        Assert.Equal(["70000001"], result.Deleted);
        Assert.Empty(entry.Document.Labels[1].MainPage.Items);
        Assert.Equal(2, entry.Document.Labels[0].MainPage.Items.OfType<GroupItem>().Single().Items.Count);
    }

    [Theory]
    [InlineData("front", new[] { "70000002", "70000003", "70000001" })]
    [InlineData("forward", new[] { "70000002", "70000001", "70000003" })]
    [InlineData("back", new[] { "70000001", "70000002", "70000003" })]
    [InlineData("backward", new[] { "70000001", "70000002", "70000003" })]
    public void Order_verschiebt_in_der_Zeichenreihenfolge(string to, string[] expected)
    {
        var (_, entry) = Open();

        Edit(entry, $$"""[{"op":"order","id":"70000001","to":"{{to}}"}]""");

        Assert.Equal(expected, entry.Document.Items.Select(i => i.Id));
    }

    [Fact]
    public void Setup_patcht_die_Einrichtung()
    {
        var (_, entry) = Open();

        var result = Edit(entry, """[{"op":"setup","label":0,"set":{"widthMm":57,"heightMm":32,"dpi":300}}]""");

        Assert.Equal(["setup:label-1"], result.Changed);
        Assert.Equal(57, entry.Document.Setup.WidthMm);
        Assert.Equal(32, entry.Document.Setup.HeightMm);
        Assert.Equal(300, entry.Document.Setup.Dpi);
    }

    [Fact]
    public void Variablen_Funktionen_und_Datenbanken_anlegen_aendern_und_entfernen()
    {
        var (_, entry) = Open();

        var result = Edit(entry, """
            [{"op":"addVariable","label":0,"variable":{"type":"counter","name":"Nr","start":1}},
             {"op":"updateVariable","name":"Nr","set":{"digits":5}},
             {"op":"addFunction","function":{"type":"concatenate","name":"Kette"}},
             {"op":"updateFunction","name":"Kette","set":{"name":"Verbunden"}},
             {"op":"addDatabase","database":{"name":"Kunden","kind":"csv","connection":{"filePath":"kunden.csv"}}},
             {"op":"updateDatabase","name":"Kunden","set":{"description":"ERP"}},
             {"op":"deleteVariable","name":"Artikel"}]
            """);

        var label = entry.Document.PrimaryLabel;
        var counter = Assert.IsType<CounterVariable>(Assert.Single(label.Variables));
        Assert.Equal(5, counter.Digits);
        Assert.Equal("Verbunden", Assert.Single(label.Functions).Name);
        Assert.Equal("ERP", Assert.Single(label.Databases).Description);
        Assert.Equal(["variable:Nr", "function:Kette", "database:Kunden"], result.Created);
        Assert.Equal(["variable:Nr", "function:Verbunden", "database:Kunden"], result.Changed);
        Assert.Equal(["variable:Artikel"], result.Deleted);
        // Name einer anderen Datenquelle: Konflikt
        Assert.Equal(AutomationCodes.OperationConflict, Refused(entry, """[{"op":"updateFunction","name":"Verbunden","set":{"name":"Nr"}}]""").Code);
        // Datenbank und Funktion entfernen
        Edit(entry, """[{"op":"deleteDatabase","name":"Kunden"},{"op":"deleteFunction","name":"Verbunden"}]""");
        Assert.Empty(entry.Document.PrimaryLabel.Databases);
        Assert.Empty(entry.Document.PrimaryLabel.Functions);
    }

    [Fact]
    public void Gruppieren_und_Aufloesen_halten_die_Lage_der_Kinder()
    {
        var document = C8Documents.Simple();
        // Ein Kind mit relativer Position (Bezug: das andere Kind) und eines mit Ankerpunkt Mitte
        var rectangle = (RectangleItem)document.Items[2];
        rectangle.Anchor = AnchorPoint.Center;
        rectangle.X = 40;
        rectangle.Y = 30;
        document.Items.Add(new EllipseItem { Id = "70000004", RelativeY = new VerticalPlacement { Reference = PositionReference.Object, ObjectId = "70000003", Edge = VerticalEdge.Bottom, OffsetMm = 1 }, X = 30 });
        var (_, entry) = Open(document);
        var before = Bounds(entry.Document);

        var grouped = Edit(entry, """[{"op":"group","ids":["70000003","70000004","70000001"],"name":"Block"}]""");

        var group = Assert.Single(entry.Document.Items.OfType<GroupItem>());
        Assert.Equal("Block", group.Name);
        Assert.Equal([group.Id], grouped.Created);
        Assert.Equal(["70000001", "70000003", "70000004"], group.Items.Select(i => i.Id)); // Zeichenreihenfolge bleibt
        Assert.Equal(before, Bounds(entry.Document));

        Edit(entry, $$"""[{"op":"ungroup","id":"{{group.Id}}"}]""");

        Assert.Empty(entry.Document.Items.OfType<GroupItem>());
        Assert.Equal(before, Bounds(entry.Document));
    }

    // Lage aller gezeichneten Objekte (Kennung → Rechteck in Punkten), wie gedruckt
    private static Dictionary<string, DotRect> Bounds(LabelDocument document)
    {
        using var arrangement = LabelArrangement.Arrange(document, LabelExport.PreviewData(document, 0, new FixedClock(DateTimeOffset.UnixEpoch)), RenderTarget.Print);
        return arrangement.Items.ToDictionary(p => p.Item.Id, p => p.Bounds);
    }

    // ================= Abnahme 4: Schalter, Schutz, Revision, Probelauf =================

    [Fact]
    public void Abgeschaltete_Objektart_Variablenart_und_Datenbankart_werden_abgelehnt()
    {
        var (_, entry) = Open();
        var policy = new AutomationPolicy(new PlaketteSettings { DisabledFeatures = ["object.rfid", "variable.counter", "database.sqlServer"] });

        Assert.Equal(AutomationCodes.OperationFeatureDisabled, Refused(entry, """[{"op":"add","item":{"type":"rfid"}}]""", policy).Code);
        Assert.Equal(AutomationCodes.OperationFeatureDisabled, Refused(entry, """[{"op":"addVariable","variable":{"type":"counter","name":"Nr"}}]""", policy).Code);
        Assert.Equal(AutomationCodes.OperationFeatureDisabled, Refused(entry, """[{"op":"addDatabase","database":{"name":"Erp","kind":"sqlServer"}}]""", policy).Code);
        // Erlaubtes geht weiter
        Edit(entry, """[{"op":"add","item":{"type":"text"}}]""", policy);
    }

    [Fact]
    public void Eigene_Druckerbefehle_sind_ausgeschlossen()
    {
        var (_, entry) = Open();

        Assert.Equal(AutomationCodes.OperationExcluded, Refused(entry, """[{"op":"update","id":"70000001","set":{"fieldZpl":{"code":"^FWR"}}}]""").Code);
        Assert.Equal(AutomationCodes.OperationExcluded, Refused(entry, """[{"op":"setup","set":{"zplBefore":{"code":"^MMT"}}}]""").Code);
    }

    [Fact]
    public void Geschuetztes_Dokument_ist_nur_lesbar()
    {
        var document = C8Documents.Simple();
        document.Protection = new DocumentProtection { Salt = "c2FsdA==", Hash = "aGFzaA==" };
        var (_, entry) = Open(document);

        Assert.Equal(AutomationCodes.OperationProtected, Refused(entry, """[{"op":"update","id":"70000001","set":{"x":1}}]""").Code);
    }

    [Fact]
    public void Schreibgeschuetzt_geoeffnete_Vorlage_ist_nur_lesbar()
    {
        var workspace = new AutomationWorkspace();
        var entry = workspace.Open(C8Documents.Simple(), WorkspaceOrigin.Library, readOnly: true);

        Assert.Equal(AutomationCodes.OperationProtected, Refused(entry, """[{"op":"update","id":"70000001","set":{"x":1}}]""").Code);
    }

    [Fact]
    public void Betriebsart_ohne_Bearbeiten_lehnt_ab()
    {
        var (_, entry) = Open();
        foreach (var mode in new[] { Core.Library.OperatorMode.ReadOnly, Core.Library.OperatorMode.PrintOnly })
            Assert.Equal(AutomationCodes.Mode, Refused(entry, """[{"op":"update","id":"70000001","set":{"x":1}}]""", new AutomationPolicy(new PlaketteSettings { OperatorMode = mode })).Code);
        Edit(entry, """[{"op":"update","id":"70000001","set":{"x":1}}]""", new AutomationPolicy(new PlaketteSettings { OperatorMode = Core.Library.OperatorMode.NoSave }));
    }

    [Fact]
    public void Falsche_Revision_wird_abgelehnt()
    {
        var (_, entry) = Open();
        Edit(entry, """[{"op":"update","id":"70000001","set":{"x":1}}]""", expected: 0);

        var ex = Refused(entry, """[{"op":"update","id":"70000001","set":{"x":2}}]""", expected: 0);

        Assert.Equal(AutomationCodes.OperationRevision, ex.Code);
        Assert.Equal(1, (int)ex.Details!["revision"]!);
        Edit(entry, """[{"op":"update","id":"70000001","set":{"x":2}}]""", expected: 1);
        Assert.Equal(2, entry.Revision);
    }

    [Fact]
    public void Probelauf_aendert_nichts_und_liefert_dieselben_Befunde()
    {
        var (_, entry) = Open();
        // Ein Verweis auf eine fehlende Ebene erzeugt einen neuen Befund
        const string operations = """[{"op":"update","id":"70000003","set":{"layerId":"gibt-es-nicht"}},{"op":"delete","ids":["70000002"]}]""";
        var before = LabelFile.Serialize(entry.Document);

        var dry = Edit(entry, operations, dryRun: true);

        Assert.True(dry.DryRun);
        Assert.Equal(0, dry.Revision);
        Assert.Equal(before, LabelFile.Serialize(entry.Document));
        Assert.NotEmpty(dry.Issues.New);

        var real = Edit(entry, operations);

        Assert.Equal(1, real.Revision);
        Assert.Equal(dry.Issues.ToJson().ToJsonString(), real.Issues.ToJson().ToJsonString());
        Assert.Equal(dry.Created, real.Created);
        Assert.Equal(dry.Deleted, real.Deleted);
    }

    [Fact]
    public void Probelauf_vergibt_dieselben_Kennungen_wie_der_echte_Lauf()
    {
        var (_, entry) = Open();
        // Neue Objekte ohne Kennung, eines mit fehlender Ebene (Befund am neuen Objekt), dazu eine neue Gruppe
        const string operations = """
            [{"op":"add","item":{"type":"text","layerId":"gibt-es-nicht"}},
             {"op":"add","item":{"type":"group","items":[{"type":"text"},{"type":"line"}]}},
             {"op":"group","ids":["70000001","70000002"]}]
            """;

        var dry = Edit(entry, operations, dryRun: true);
        var real = Edit(entry, operations);

        Assert.Equal(5, dry.Created.Count);
        Assert.Equal(dry.Created, real.Created);
        Assert.Equal(dry.Changed, real.Changed);
        var issue = Assert.Single(real.Issues.New);
        Assert.Equal(real.Created[0], issue.ItemId);
        Assert.Equal(dry.Issues.ToJson().ToJsonString(), real.Issues.ToJson().ToJsonString());
        Assert.All(real.Created, id => Assert.NotNull(ItemTree.Find(entry.Document.PrimaryLabel, id)));
    }

    [Fact]
    public void Gruppieren_liest_Bilder_auf_fremden_Rechnern_nicht_auch_bei_files_remote_allow()
    {
        var decided = new List<(string Path, string? Denial)>();
        void Handler(string path, string? denial) => decided.Add((path, denial));
        PathGuard.Decided += Handler;
        try
        {
            PathGuard.Configure(RemoteFileAccess.Allow, ["fileserver"]);
            var document = C8Documents.Simple();
            document.Items.Add(new ImageItem { Id = "70000010", Path = @"\\c8-angreifer\s\x.png", X = 1, Y = 1 });
            var (_, entry) = Open(document);

            Edit(entry, """[{"op":"group","ids":["70000001","70000010"]}]""");

            Assert.Contains(decided, d => d.Path.Contains("c8-angreifer", StringComparison.Ordinal) && d.Denial is not null);
            Assert.DoesNotContain(decided, d => d.Path.Contains("c8-angreifer", StringComparison.Ordinal) && d.Denial is null);
        }
        finally
        {
            PathGuard.Decided -= Handler;
            PathGuard.ResetForTests();
        }
    }

    [Fact]
    public void Befunde_werden_als_neu_und_behoben_gemeldet()
    {
        var (_, entry) = Open();

        var broken = Edit(entry, """[{"op":"update","id":"70000003","set":{"layerId":"fehlt"}}]""");
        var issue = Assert.Single(broken.Issues.New);
        Assert.Equal("70000003", issue.ItemId);
        Assert.Equal(0, issue.Label);
        Assert.Equal("page-1", issue.Page);

        var fixedResult = Edit(entry, """[{"op":"update","id":"70000003","set":{"layerId":null}}]""");
        Assert.Empty(fixedResult.Issues.New);
        Assert.Equal(issue.Code, Assert.Single(fixedResult.Issues.Resolved).Code);
    }

    [Fact]
    public void Ergebnis_hat_die_Form_aus_dem_Vertrag()
    {
        var (_, entry) = Open();

        var json = Edit(entry, """[{"op":"add","item":{"type":"text","id":"80000002"}}]""").ToJson();

        Assert.Equal(["revision", "created", "changed", "deleted", "issues", "dryRun"], json.Select(p => p.Key));
        Assert.Equal(["new", "resolved", "remaining"], json["issues"]!.AsObject().Select(p => p.Key));
    }

    [Fact]
    public void Rueckgaengig_stellt_den_Stand_byte_gleich_wieder_her()
    {
        var (_, entry) = Open();
        var original = LabelFile.Serialize(entry.Document);
        LabelOperations.Apply(entry, JsonNode.Parse("""[{"op":"delete","ids":["70000001"]}]"""), Full, description: "Text weg");
        LabelOperations.Apply(entry, JsonNode.Parse("""[{"op":"update","id":"70000002","set":{"x":20}}]"""), Full);

        var undone = entry.Undo(2);

        Assert.Equal(2, undone.Count);
        Assert.Equal("Text weg", undone[1].Description);
        Assert.Equal(original, LabelFile.Serialize(entry.Document));
        Assert.Equal(3, entry.Revision);
        Assert.Empty(entry.Undo());
    }

    [Fact]
    public void Rueckgaengig_ueber_die_KI_prueft_Richtlinie_Betriebsart_und_Schutz()
    {
        var (_, entry) = Open();
        LabelOperations.Apply(entry, JsonNode.Parse("""[{"op":"delete","ids":["70000001"]}]"""), Full);
        var changed = LabelFile.Serialize(entry.Document);

        foreach (var (settings, code) in new[]
        {
            (new PlaketteSettings { OperatorMode = Core.Library.OperatorMode.PrintOnly }, AutomationCodes.Mode),
            (new PlaketteSettings { OperatorMode = Core.Library.OperatorMode.ReadOnly }, AutomationCodes.Mode),
            (new PlaketteSettings { AiEnabled = false }, AutomationCodes.Disabled),
        })
        {
            Assert.Equal(code, Assert.Throws<AutomationException>(() => LabelOperations.Undo(entry, 1, new AutomationPolicy(settings))).Code);
            Assert.Equal(changed, LabelFile.Serialize(entry.Document));
        }
        Assert.Throws<ArgumentOutOfRangeException>(() => LabelOperations.Undo(entry, 0, Full));
        Assert.Single(LabelOperations.Undo(entry, 1, Full));
        Assert.False(entry.HasUnsavedChanges);

        var library = new AutomationWorkspace().Open(C8Documents.Simple(), WorkspaceOrigin.Library, readOnly: true);
        Assert.Equal(AutomationCodes.OperationProtected, Assert.Throws<AutomationException>(() => LabelOperations.Undo(library, 1, Full)).Code);
    }

    [Fact]
    public void Beschreibung_wird_gekuerzt_und_von_Steuerzeichen_befreit()
    {
        Assert.Equal("a b", LabelOperations.Describe("a\nb", 1));
        Assert.Equal(120, LabelOperations.Describe(new string('x', 500), 1).Length);
        // Zeilen- und Absatztrenner werden Leerzeichen; ein Ersatzpaar an der Grenze wird nicht geteilt
        Assert.Equal("a b c", LabelOperations.Describe("a\u2028b\u2029c", 1));
        var cut = LabelOperations.Describe(new string('x', 119) + "\U0001F600" + new string('y', 10), 1);
        Assert.Equal(119, cut.Length);
        Assert.False(char.IsHighSurrogate(cut[^1]));
        Assert.Equal(120, LabelOperations.Describe(new string('x', 118) + "\U0001F600" + "y", 1).Length);
        Assert.Equal(string.Format(TestCulture.German, Core.Resources.AutomationStrings.Automation_History_Edit, 3), LabelOperations.Describe(" ", 3));
    }
}
