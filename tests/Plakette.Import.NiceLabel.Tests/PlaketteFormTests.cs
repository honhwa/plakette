// SPDX-License-Identifier: MIT
using Plakette.Core.Extensibility;
using Plakette.Core.Forms;
using P = Plakette.Core.Model;
using PResult = Plakette.Core.Extensibility.ImportResult;

namespace Plakette.Import.NiceLabel.Tests;

/// <summary>Formulare und Aktionen einer Lösung (.nsln) auf den Katalog von B16.</summary>
public sealed class PlaketteFormTests
{
    private const string VarMenge = "a1000000-0000-0000-0000-000000000001";
    private const string VarDrucker = "a1000000-0000-0000-0000-000000000002";
    private const string FormId = "33333333-3333-3333-3333-333333333333";
    private const string LabelId = "11111111-1111-1111-1111-111111111111";

    private static readonly Lazy<PResult> Result = new(() => PlaketteSupport.ImportEntries(Build(), "Formulare.nsln"));

    private static P.FormDefinition Form => Assert.Single(Result.Value.Document.Forms);

    private static P.FormObject Obj(string name) => Form.Objects.Single(o => o.Name == name);

    private static Dictionary<string, byte[]> Build()
    {
        var entries = TestContainers.Minimal(manifestBody: $"""
            <Variables>
              <Item Type="Variable"><Id>{VarMenge}</Id><Name>Menge</Name><DefaultValue Type="StringContents"><StringValue>1</StringValue></DefaultValue></Item>
              <Item Type="Variable"><Id>{VarDrucker}</Id><Name>Drucker</Name></Item>
            </Variables>
            <DefaultSolutionItemReference Type="SolutionItemReference"><Id>{FormId}</Id></DefaultSolutionItemReference>
            """);
        entries["Forms/Eingabe"] = TestContainers.Utf8Bom($"""
            <?xml version="1.0" encoding="utf-8"?>
            <EuroPlus.NiceLabel Type="Form">
              <Id>{FormId}</Id>
              <Name>Eingabe</Name>
              <DocumentDesign Type="FormDocumentDesign">
                <Items>
                  <Item Type="EditField">
                    <Id>44444444-0000-0000-0000-000000000001</Id><Name>MengeFeld</Name>
                    <Geometry Type="RectGeometry"><Width>200</Width><Height>28</Height><Left>10</Left><Top>20</Top></Geometry>
                    <DataSourceReference Type="SolutionDataSourceReference"><Id>{VarMenge}</Id></DataSourceReference>
                    <MaxLength>5</MaxLength><TabOrder>1</TabOrder><Color>FFFFFF00</Color>
                    <FontDescriptor Type="FontDescriptor"><Name>Arial</Name><Height>12</Height><Color>FFFF0000</Color>
                      <LogFontWrapper Type="LogFontWrapper"><Weight>700</Weight></LogFontWrapper></FontDescriptor>
                    <EventActionsCollection><Item Type="EventActions"><EventType>2</EventType><Actions>
                      <Item Type="SetVariableAction"><Id>55555555-0000-0000-0000-000000000001</Id><Name>Kopieren</Name>
                        <VariableReference Type="SolutionDataSourceReference"><Id>{VarDrucker}</Id></VariableReference>
                        <DataValue Type="DataValue"><DataSourceReference Type="SolutionDataSourceReference"><Id>{VarMenge}</Id></DataSourceReference></DataValue>
                      </Item>
                    </Actions></Item></EventActionsCollection>
                  </Item>
                  <Item Type="Button">
                    <Id>44444444-0000-0000-0000-000000000002</Id><Name>Drucken</Name>
                    <Geometry Type="RectGeometry"><Width>120</Width><Height>36</Height><Left>630</Left><Top>470</Top><AnchoringPoint>8</AnchoringPoint>
                      <Positioning Type="ItemPositioning"><HorizontalPositioningKind>1</HorizontalPositioningKind><VerticalPositioningKind>1</VerticalPositioningKind>
                        <HorizontalBorderKind>3</HorizontalBorderKind><VerticalBorderKind>4</VerticalBorderKind><HorizontalOffset>-10</HorizontalOffset><VerticalOffset>-10</VerticalOffset></Positioning>
                    </Geometry>
                    <Caption>Drucken {"{"}jetzt{"}"}</Caption><IsDefault>True</IsDefault>
                    <EmbeddedGraphicContents Type="BinaryContents"><Base64StringValue>{SyntheticFixture.PngBase64}</Base64StringValue></EmbeddedGraphicContents>
                    <EventActionsCollection><Item Type="EventActions"><EventType>1</EventType><Actions>
                      <Item Type="OpenFormatAction"><Id>55555555-0000-0000-0000-000000000002</Id><Name>Öffnen</Name>
                        <FormatReference Type="SolutionItemReference"><Id>{LabelId}</Id></FormatReference>
                        <Actions>
                          <Item Type="SetPrinterAction"><Id>55555555-0000-0000-0000-000000000003</Id>
                            <PrinterName Type="DataValue"><DataSourceReference Type="SolutionDataSourceReference"><Id>{VarDrucker}</Id></DataSourceReference></PrinterName>
                          </Item>
                          <Item Type="PrintFormatAction"><Id>55555555-0000-0000-0000-000000000004</Id>
                            <Quantity Type="PrintQuantity"><PrintType>2</PrintType><DataSourceValueReference Type="SolutionDataSourceReference"><Id>{VarMenge}</Id></DataSourceValueReference></Quantity>
                            <ConditionWithReferences>Menge.Value != ""</ConditionWithReferences>
                          </Item>
                        </Actions>
                      </Item>
                      <Item Type="VerifyLicenseAction"><Id>55555555-0000-0000-0000-000000000005</Id><Name>Lizenz</Name></Item>
                      <Item Type="OpenAnotherFormAction"><Id>55555555-0000-0000-0000-000000000006</Id>
                        <FormDocumentToOpen Type="SolutionItemReference"><Id>{FormId}</Id></FormDocumentToOpen><ReturnBack>True</ReturnBack>
                      </Item>
                    </Actions></Item></EventActionsCollection>
                  </Item>
                  <Item Type="ZukunftsObjekt"><Id>44444444-0000-0000-0000-000000000003</Id><Name>Neu</Name></Item>
                </Items>
                <Width>640</Width><Height>480</Height>
              </DocumentDesign>
              <General Type="GeneralProperties"><IsLocked>False</IsLocked><FileVersion>28</FileVersion><UseEnterAsTab>True</UseEnterAsTab></General>
              <Window Type="WindowProperties"><Position>1</Position><Width>640</Width><Height>480</Height>
                <Caption Type="DataValue"><FixedValue Type="StringContents"><StringValue>Eingabe</StringValue></FixedValue></Caption>
                <Background Type="FormBackground"><Color>FFF1F1F1</Color></Background></Window>
              <Events Type="FormEvents">
                <LoadActions Type="TimerActions"><Actions>
                  <Item Type="MessageBoxAction"><Id>55555555-0000-0000-0000-000000000007</Id>
                    <Caption Type="DataValue"><FixedValue Type="StringContents"><StringValue>Hallo</StringValue></FixedValue></Caption>
                    <Message Type="DataValue"><FixedValue Type="StringContents"><StringValue>Willkommen</StringValue></FixedValue></Message>
                    <Buttons>1</Buttons><MessageIcon>64</MessageIcon>
                  </Item>
                </Actions></LoadActions>
                <TimerActions Type="TimerActions"><IntervalMilliseconds>5000</IntervalMilliseconds></TimerActions>
              </Events>
              <ScriptType>2</ScriptType>
            </EuroPlus.NiceLabel>
            """);
        return entries;
    }

    [Fact]
    public void Rundlauf_Pruefung_und_Bericht()
    {
        PlaketteSupport.Roundtrip(Result.Value.Document);
        PlaketteSupport.AssertOnlyReportedErrors(Result.Value.Document, Result.Value.Report);
        PlaketteSupport.AssertTranslated(Result.Value.Report);
        Assert.Contains(Result.Value.Report.Entries, e => e.Code == "form.mapped" && e.Arguments[0] == "Eingabe");
        Assert.Equal("form-1", Result.Value.Document.StartFormId);
    }

    [Fact]
    public void Formular_Einstellungen_und_Loesungsvariablen()
    {
        Assert.Equal("python", Form.ScriptLanguage);
        Assert.Equal("true", Form.Properties["enterAsTab"]);
        Assert.Equal("screenCenter", Form.Properties["windowPosition"]);
        Assert.Equal("640", Form.Properties["width"]);
        Assert.Equal("Eingabe", Form.Properties["title"]);
        Assert.Equal("5000", Form.Properties["timerInterval"]);
        Assert.Equal(["Menge", "Drucker"], Result.Value.Document.SolutionVariables.Select(v => v.Name));
        var loaded = Assert.Single(Form.Events);
        Assert.Equal(FormEvents.Loaded, loaded.Event);
        var message = Assert.Single(loaded.Actions);
        Assert.Equal(FormActionTypes.Message, message.Type);
        Assert.Equal("okCancel", message.Parameters["buttons"]);
        Assert.Equal("information", message.Parameters["icon"]);
        Assert.Equal("Willkommen", message.Parameters["text"]);
    }

    [Fact]
    public void Objekte_mit_Lage_Schrift_Bindung_und_Ereignissen()
    {
        var edit = Obj("MengeFeld");
        Assert.Equal(FormObjectTypes.EditField, edit.Type);
        Assert.Equal("Menge", edit.Properties["variable"]);
        Assert.Equal("5", edit.Properties["maxLength"]);
        Assert.Equal("#FFFF00", edit.Properties["backgroundColor"]);
        Assert.Equal("#FF0000", edit.Properties["fontColor"]);
        Assert.Equal("bold", edit.Properties["fontWeight"]);
        Assert.Equal("Arial", edit.Properties["fontName"]);
        var change = Assert.Single(edit.Events);
        Assert.Equal(FormEvents.Change, change.Event);
        var set = Assert.Single(change.Actions);
        Assert.Equal("Drucker", set.Parameters["variable"]);
        Assert.Equal("{Menge}", set.Parameters["value"]);

        // Schaltfläche unten rechts verankert: Ankerpunkt 630/470 → linke obere Ecke 510/434
        var button = Obj("Drucken");
        Assert.Equal("bottomRight", button.Properties["anchor"]);
        Assert.Equal("510", button.Properties["left"]);
        Assert.Equal("434", button.Properties["top"]);
        Assert.Equal("form", button.Properties["positionX"]);
        Assert.Equal("right", button.Properties["positionXEdge"]);
        Assert.Equal("bottom", button.Properties["positionYEdge"]);
        Assert.Equal("Drucken {{jetzt}}", button.Properties["caption"]);
        Assert.NotNull(P.LabelAssets.Find(Result.Value.Document, button.Properties["imageAsset"]));
        var rects = FormLayout.Arrange(Form, 640, 480);
        Assert.Equal(510, rects[button.Id].X, 6);

        var unknown = Obj("Neu");
        Assert.Equal("ZukunftsObjekt", unknown.Type);
        Assert.Contains(Result.Value.Report.Entries, e => e.Code == "form.object.unknown" && e.ItemId == unknown.Id);
    }

    [Fact]
    public void Aktionen_mit_Parametern_Bedingung_und_unbekannter_Art()
    {
        var actions = Assert.Single(Obj("Drucken").Events).Actions;
        Assert.Equal([FormActionTypes.OpenLabel, FormActionTypes.Group, FormActionTypes.OpenForm], actions.Select(a => a.Type));
        var open = actions[0];
        Assert.Equal("label-1", open.Parameters["label"]);
        Assert.Equal("{Drucker}", open.Actions[0].Parameters["printer"]);
        var print = open.Actions[1];
        Assert.Equal(FormActionTypes.PrintLabel, print.Type);
        Assert.Equal("variable", print.Parameters["quantityMode"]);
        Assert.Equal("Menge", print.Parameters["quantityVariable"]);
        // Bedingung bleibt Python (Formular-Sprache); Plakette übersetzt sie beim Ausführen
        Assert.Equal("Menge.Value != \"\"", print.Condition);
        Assert.Contains(Result.Value.Report.Entries, e => e.Code == "form.script" && e.Arguments[1] == "python");
        // Unbekannte Aktion: abgeschaltete Gruppe mit Rohdaten
        Assert.False(actions[1].Enabled);
        Assert.Contains(Result.Value.Report.Entries, e => e.Code == "form.action.unknown" && e.ItemId == actions[1].Id && e.Arguments[1] == "VerifyLicenseAction");
        Assert.Equal("form-1", actions[2].Parameters["form"]);
        Assert.Equal("true", actions[2].Parameters["returnToPrevious"]);
    }
}
