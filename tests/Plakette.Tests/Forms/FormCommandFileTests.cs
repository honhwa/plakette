// SPDX-License-Identifier: MIT
using Plakette.Core.Data;
using Plakette.Core.Format;
using Plakette.Core.Forms;
using Plakette.Core.Model;
using Plakette.Core.Printing;
using Plakette.Core.Settings;
using Plakette.Tests.TestSupport;
using static Plakette.Tests.Forms.FormTest;

namespace Plakette.Tests.Forms;

/// <summary>
/// Zusammenführung B16/B19: Die Formularaktion „Befehlsdatei ausführen“ liest Auftragsdateien mit <c>CommandFiles</c> und
/// druckt sie mit <c>JobRunner</c> (Kapitel 14 FO-265 … FO-267).
/// </summary>
public sealed class FormCommandFileTests
{
    [Fact]
    public async Task Befehlsdatei_druckt_die_Auftraege_ueber_den_Auftragslauf_von_B19()
    {
        using var temp = new TempFolder();
        var document = new LabelDocument { Setup = new LabelSetup { WidthMm = 60, HeightMm = 20 } };
        document.Variables.Add(new PromptVariable { Name = "Artikel", Prompt = "Artikel" });
        document.Items.Add(new TextItem { Id = "t1", X = 2, Y = 2, Content = "A{Artikel}", FontHeightMm = 3 });
        LabelFile.Save(LabelValidator.Normalize(document), temp.File("artikel.plakette"));
        var output = temp.File("ausgabe.zpl");
        var settings = new PlaketteSettings { Printers = [new PrinterDefinition("p1", "Lager", PrinterKind.File, output)], DefaultPrinterId = "p1" };
        File.WriteAllText(temp.File("auftrag.csv"), "_FORMAT;Artikel\nartikel;4711\nartikel;4712\n");
        var (session, host, _) = Session(services: s => s with { Settings = settings });

        await session.Run(A(FormActionTypes.RunCommandFile, ("file", temp.File("auftrag.csv")), ("format", "csv"), ("resultVariable", "Ergebnis")));

        NoMessages(host);
        Assert.Equal("2", session.Values.Get("Ergebnis"));
        var zpl = File.ReadAllText(output);
        Assert.Contains("A4711", zpl, StringComparison.Ordinal);
        Assert.Contains("A4712", zpl, StringComparison.Ordinal);

        // Eine Vorlage außerhalb des Vorlagenordners oder eine fehlende Datei ist ein Fehler der Aktion
        await session.Run(A(FormActionTypes.RunCommandFile, ("file", temp.File("fehlt.csv"))));
        Assert.Single(host.Messages);
    }
}
