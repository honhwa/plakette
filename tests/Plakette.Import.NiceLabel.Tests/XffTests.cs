// SPDX-License-Identifier: MIT
using System.Text;
using Plakette.Import.NiceLabel.Model;
using Plakette.Import.NiceLabel.Reporting;

namespace Plakette.Import.NiceLabel.Tests;

/// <summary>.xff (Grundstruktur).</summary>
public sealed class XffTests
{
    internal const string Xff = """
        <?xml version="1.0" encoding="utf-8"?>
        <Form>
          <General><FileVersion>6</FileVersion><Description>Alt</Description><Locked>False</Locked></General>
          <Window><Left>10</Left><Top>10</Top><Width>640</Width><Height>480</Height></Window>
          <Variables><PromptVariable><Name>Menge</Name></PromptVariable><DatabaseVariable><Name>Artikel</Name></DatabaseVariable></Variables>
          <Databases><Excel><Name>Lager</Name><FileName>.\lager.xls</FileName></Excel></Databases>
          <Objects>
            <Button><Name>Drucken</Name><Caption>Drucken</Caption><Left>5</Left><Top>6</Top><Width>80</Width><Height>25</Height>
              <EventActions><OnClick><Action><Type>VBScript</Type><Script>MsgBox "hi"</Script></Action><Action><Type>PrintLabel</Type></Action></OnClick></EventActions>
            </Button>
            <Picture><Name>Logo</Name><EmbeddedData Compressed="True">eJzLSM3JyQcABiwCFQ==</EmbeddedData></Picture>
          </Objects>
          <Events><OnLoad><Action><Type>ShellExecute</Type></Action></OnLoad></Events>
        </Form>
        """;

    [Fact]
    public void Grundstruktur_wird_gelesen_Skripte_nur_als_Text()
    {
        var r = NiceLabelImporter.Import(new MemoryStream(Encoding.UTF8.GetBytes(Xff)), "alt.xff");
        Assert.True(r.Succeeded, r.Message);
        var form = r.Document!.Forms.Single();
        Assert.Equal(640, form.Width);
        Assert.Equal(2, form.Objects.Count);
        var btn = form.Objects[0];
        Assert.Equal("Button", btn.TypeName);
        Assert.Equal(80, btn.Geometry!.Width);
        Assert.Equal("MsgBox \"hi\"", btn.Events.Single().Actions[0].Script);
        Assert.Equal("ShellExecute", form.Events.Single().Actions.Single().TypeName);
        Assert.Equal(3, form.DataSources.Special.Count);
        Assert.Contains(r.Report.Entries, e => e.Category == ReportCategory.Skript);
        Assert.Contains(r.Report.Entries, e => e.Reason.Contains("EmbeddedData", StringComparison.Ordinal));
    }

    [Fact]
    public void Gesperrtes_Formular_und_DTD_werden_abgelehnt()
    {
        var locked = Xff.Replace("<Locked>False</Locked>", "<Locked>True</Locked><LockPassword>abc</LockPassword>", StringComparison.Ordinal);
        Assert.Equal(ImportFailure.Locked, NiceLabelImporter.Import(new MemoryStream(Encoding.UTF8.GetBytes(locked)), "x.xff").Failure);
        var dtd = "<?xml version=\"1.0\"?><!DOCTYPE Form [<!ENTITY e SYSTEM \"http://example.invalid/\">]><Form>&e;</Form>";
        Assert.Equal(ImportFailure.Unsafe, NiceLabelImporter.Import(new MemoryStream(Encoding.UTF8.GetBytes(dtd)), "x.xff").Failure);
        Assert.Equal(ImportFailure.Corrupt, NiceLabelImporter.Import(new MemoryStream("<Anders/>"u8.ToArray()), "x.xff").Failure);
    }

    [Fact]
    public void Format_wird_ohne_Endung_am_Inhalt_erkannt()
    {
        Assert.Equal(SourceFormat.Xff, NiceLabelImporter.Import(new MemoryStream(Encoding.UTF8.GetBytes(Xff)), "ohne").Document!.SourceFormat);
        Assert.Equal(SourceFormat.Nlbl, NiceLabelImporter.Import(new MemoryStream(TestContainers.Zip(TestContainers.Minimal())), "ohne", TestContainers.WithTestPassword()).Document!.SourceFormat);
        Assert.Equal(SourceFormat.Lbl, NiceLabelImporter.Import(new MemoryStream(new CfbBuilder().Add("Contents", LblTests.Contents(texts: ["", "", ""])).Build()), "ohne").Document!.SourceFormat);
        Assert.True(NiceLabelImporter.CanImport("a.NLBL"));
        Assert.False(NiceLabelImporter.CanImport("a.zpl"));
    }
}
