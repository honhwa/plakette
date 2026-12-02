// SPDX-License-Identifier: MIT
using System.Text;
using Avalonia.Interactivity;
using Avalonia.Controls;
using Avalonia.Threading;
using Plakette.Cli;
using Plakette.Core.Data;
using Plakette.Core.Format;
using Plakette.Core.Model;
using Plakette.Core.Printing;
using Plakette.Tests.TestSupport;
using Plakette.UI;
using Plakette.UI.Pages;
using Plakette.UI.Print;

namespace Plakette.Tests.Ui;

/// <summary>
/// UX-001: Ebenen sperren den Druck nicht – Ende zu Ende in der Oberfläche (Ebene anlegen → Seite Drucken → drucken) und
/// auf der Befehlszeile (<c>check</c>, <c>convert</c>, <c>print</c>). Eine Ebene „nur Entwurf“ fehlt im ZPL.
/// </summary>
public sealed class LayerPrintUiTests
{
    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    /// <summary>Zwei Ebenen: unten „Druck“ mit einem Text, oben „Entwurf“ (nur Entwurf) mit einem Hinweis; dazu ein relativ platzierter Text.</summary>
    private static LabelDocument LayeredLabel()
    {
        var doc = new LabelDocument { Setup = { WidthMm = 60, HeightMm = 30 } };
        var page = doc.PrimaryLabel.MainPage;
        page.Layers.Add(new Layer { Id = "druck", Name = "Druck" });
        page.Layers.Add(new Layer { Id = "entwurf", Name = "Entwurf", DesignOnly = true });
        doc.Items.Add(new TextItem { Id = "kopf", Name = "Kopf", Content = "GEDRUCKT", X = 2, Y = 2, LayerId = "druck" });
        doc.Items.Add(new TextItem
        {
            Id = "folge", Name = "Folge", Content = "DARUNTER", X = 2, Y = 0, LayerId = "druck",
            RelativeY = new VerticalPlacement { Reference = PositionReference.Object, ObjectId = "kopf", Edge = VerticalEdge.Bottom, OffsetMm = 1 },
        });
        doc.Items.Add(new TextItem { Id = "notiz", Name = "Notiz", Content = "NUR-ENTWURF", X = 2, Y = 20, LayerId = "entwurf" });
        return doc;
    }

    [Fact]
    public void Prüfung_je_Objekt_kennt_die_Ebenen_und_relativen_Bezüge()
    {
        var doc = LayeredLabel();
        var values = new ResolvedLabel(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase));
        Assert.Empty(new ObjectCheck().Check(doc, values));
    }

    [Fact]
    public void Neue_Ebene_im_Designer_sperrt_den_Druck_nicht()
    {
        using var temp = new TempFolder();
        var output = temp.File("auftrag.zpl");
        UiSession.Run(async () =>
        {
            using var state = AppState.OpenDemo(strict: false);
            state.UpdateSettings(s => s with
            {
                Printers = [new PrinterDefinition("datei", "Ablage", PrinterKind.File, output, 203)],
                DefaultPrinterId = "datei",
            });
            var doc = new LabelDocument { Setup = { WidthMm = 50, HeightMm = 25 } };
            doc.Items.Add(new TextItem { Name = "Zeile", Content = "HALLO", X = 2, Y = 2 });
            state.ReplaceDocument(doc, edited: false);
            var window = new MainWindow(state);
            window.Show();
            try
            {
                window.ShowPage("designer");
                Dispatcher.UIThread.RunJobs();
                var designer = (DesignerPage)window.PageFor("designer");
                var layer = designer.Session.AddLayer();
                Dispatcher.UIThread.RunJobs();
                // Eine Entwurfsebene mit eigenem Objekt dazu
                designer.Session.Edit(d =>
                {
                    var page = d.PrimaryLabel.MainPage;
                    var draft = new Layer { Id = "entwurf", Name = "Entwurf", DesignOnly = true };
                    page.Layers.Add(draft);
                    d.Items.Add(new TextItem { Name = "Notiz", Content = "NUR-ENTWURF", X = 2, Y = 12, LayerId = draft.Id });
                });
                Dispatcher.UIThread.RunJobs();
                Assert.Contains(state.Document.PrimaryLabel.MainPage.Layers, l => l.Id == layer.Id);

                window.ShowPage("drucken");
                Dispatcher.UIThread.RunJobs();
                var print = (PrintPage)window.PageFor("drucken");
                print.RefreshNow();
                Assert.False(print.HasErrors, string.Join(" | ", print.GeneralErrors));
                Assert.True(print.PrintButton.IsEnabled);

                Click(print.PrintButton);
                await print.Running;
                var written = File.ReadAllText(output, Encoding.UTF8);
                Assert.Contains("^FDHALLO^FS", written);
                Assert.DoesNotContain("NUR-ENTWURF", written);
            }
            finally
            {
                window.CloseDiscarding();
            }
        });
    }

    private static (int Code, string Out, string Err) Run(TempFolder temp, params string[] args)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        var context = new CliContext(output, error) { SettingsPath = temp.File("einstellungen.json") };
        var code = CommandLine.Run(args, context);
        return (code, output.ToString(), error.ToString());
    }

    [Fact]
    public void Befehlszeile_prüft_und_druckt_Etiketten_mit_Ebenen()
    {
        using var temp = new TempFolder();
        var label = temp.File("ebenen.plakette");
        LabelFile.Save(LayeredLabel(), label);

        var check = Run(temp, "check", label);
        Assert.True(check.Code == CommandLine.ExitOk, check.Out + check.Err);

        var target = temp.File("ebenen.zpl");
        var convert = Run(temp, "convert", label, target);
        Assert.True(convert.Code == CommandLine.ExitOk, convert.Out + convert.Err);
        var zpl = File.ReadAllText(target, Encoding.UTF8);
        Assert.Contains("^FDGEDRUCKT^FS", zpl);
        Assert.Contains("^FDDARUNTER^FS", zpl);
        Assert.DoesNotContain("NUR-ENTWURF", zpl);

        var printed = temp.File("druck.zpl");
        var print = Run(temp, "print", label, "--file", printed);
        Assert.True(print.Code == CommandLine.ExitOk, print.Out + print.Err);
        Assert.Equal(zpl, File.ReadAllText(printed, Encoding.UTF8));
    }
}
