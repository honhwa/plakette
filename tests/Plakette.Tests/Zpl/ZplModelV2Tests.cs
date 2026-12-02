// SPDX-License-Identifier: MIT
using Plakette.Core.Data;
using Plakette.Core.Model;
using Plakette.Core.Printing;
using Plakette.Core.Zpl;

namespace Plakette.Tests.Zpl;

/// <summary>ZPL mit dem Modell 0.2: Ebenen, Gruppen, Druckoptimierung und was noch nicht gedruckt wird.</summary>
public sealed class ZplModelV2Tests
{
    private static string Write(LabelDocument document) => ZplWriter.Write(document, ResolvedLabel.Empty, 1);

    private static RectangleItem Box(string id, double x) => new() { Id = id, X = x, Y = 1, WidthMm = 5, HeightMm = 5, Filled = true };

    [Fact]
    public void Ebenen_und_Gruppen_ergeben_die_Reihenfolge_im_ZPL()
    {
        var document = new LabelDocument
        {
            Items =
            [
                Box("oben", 30),
                new GroupItem { Id = "g", X = 10, Y = 0, Items = [Box("kind", 1)] },
                Box("entwurf", 40),
            ],
        };
        document.Items[0].LayerId = "oben";
        document.Items[2].LayerId = "entwurf";
        document.PrimaryLabel.MainPage.Layers = [new Layer { Id = "unten" }, new Layer { Id = "oben" }, new Layer { Id = "entwurf", DesignOnly = true }];

        var zpl = Write(document);

        // Gruppe (unterste Ebene) zuerst, dann „oben“; die Entwurfsebene fehlt
        int child = zpl.IndexOf($"^FO{Units.ToDots(11, 203)},{Units.ToDots(1, 203)}\n", StringComparison.Ordinal);
        int top = zpl.IndexOf($"^FO{Units.ToDots(30, 203)},", StringComparison.Ordinal);
        Assert.True(child > 0 && top > child, zpl);
        Assert.DoesNotContain($"^FO{Units.ToDots(40, 203)},", zpl, StringComparison.Ordinal);
    }

    [Fact]
    public void Nicht_druckbar_und_unsichtbar_fehlen_im_ZPL()
    {
        var document = new LabelDocument { Items = [Box("a", 10), Box("b", 20), Box("c", 30)] };
        document.Items[0].Printable = false;
        document.Items[1].Visible = false;

        var zpl = Write(document);

        Assert.Single(zpl.Split("^FO").Skip(1));
        Assert.Contains($"^FO{Units.ToDots(30, 203)},", zpl, StringComparison.Ordinal);
    }

    [Fact]
    public void Immer_als_Grafik_und_immer_als_Druckerelement()
    {
        var graphic = new LabelDocument { Items = [new TextItem { Id = "t", Content = "ABC", PrintMode = PrintElementMode.AlwaysGraphic }] };
        var zpl = Write(graphic);
        Assert.Contains("^GFA,", zpl, StringComparison.Ordinal);
        Assert.DoesNotContain("^A0", zpl, StringComparison.Ordinal);

        var element = new LabelDocument { Items = [new TextItem { Id = "t", Name = "Titel", Content = "ABC", Font = TextFont.Graphic, PrintMode = PrintElementMode.AlwaysElement }] };
        var ex = Assert.Throws<ZplException>(() => Write(element));
        var error = Assert.Single(ex.Errors);
        Assert.Equal("t", error.ItemId);
        Assert.Equal("Objekt „Titel“: Lässt sich nicht als Druckerelement drucken (Druckoptimierung „immer Druckerelement“).", error.Message);
    }

    [Fact]
    public void Neue_Objektarten_brechen_den_Druck_mit_Meldung_ab()
    {
        // B10 druckt RFID; NFC bleibt bis B17 „noch nicht gedruckt“
        var document = new LabelDocument { Items = [new NfcTagItem { Id = "r", Name = "Tag" }, new TextBoxItem { Id = "t" }] };

        var ex = Assert.Throws<ZplException>(() => Write(document));

        var error = Assert.Single(ex.Errors);
        Assert.Equal(("r", "Objekt „Tag“: Die Objektart „NFC-Tag“ wird in dieser Version noch nicht gedruckt."), (error.ItemId, error.Message));
    }

    [Fact]
    public void Vorlagenbild_wird_still_nicht_gedruckt()
    {
        var document = new LabelDocument { Items = [new TracingImageItem { Id = "v" }, Box("a", 1)] };
        Assert.Single(Write(document).Split("^FO").Skip(1));
    }

    public static TheoryData<Action<LabelDocument>, string> NotYetPrinted() => new()
    {
        // B10 druckt Schneidwerk, Druckmodus, eigene ZPL, Layout, Blatt, variable Länge, Duplex und Recall; Epson-Material ist B17
        { d => d.Setup.Paper.Borderless = true, "setup.paper.borderless" },
        { d => d.Setup.Paper.EpsonMediaType = "Matt", "setup.paper.epsonMediaType" },
        { d => d.PrimaryLabel.Pages.Add(new LabelPage { Id = "k", Role = PageRole.Header, Items = [new TextItem()] }), "pages" },
        { d => d.PrimaryLabel.Pages.Add(new LabelPage { Id = "b", Side = PageSide.Back, Items = [new TextItem()] }), "pages" },
    };

    [Theory]
    [MemberData(nameof(NotYetPrinted))]
    public void Einstellungen_die_noch_nicht_gedruckt_werden_brechen_ab(Action<LabelDocument> change, string setting)
    {
        var document = new LabelDocument { Items = [Box("a", 1)] };
        change(document);

        var ex = Assert.Throws<ZplException>(() => Write(document));

        Assert.Contains(ex.Errors, e => e.Message == $"Etikett: Die Einstellung „{setting}“ wird in dieser Version noch nicht gedruckt.");
    }

    [Fact]
    public void Einstellungen_ohne_Wirkung_auf_den_Ausdruck_stoeren_nicht()
    {
        var document = new LabelDocument { Items = [Box("a", 1)] };
        document.Setup.DisplayUnit = DisplayUnit.Inch;
        document.Setup.Printer = new PrinterBinding { PrinterName = "Zebra", DriverData = "AAEC" };
        document.Setup.Print.JobName = "Versand";
        document.PrimaryLabel.Pages.Add(new LabelPage { Id = "k", Role = PageRole.Header });
        document.Labels.Add(new LabelDefinition { Id = "zwei" });

        Assert.Equal(ZplWriter.Write(new LabelDocument { Items = [Box("a", 1)] }, ResolvedLabel.Empty, 1), Write(document));
    }

    [Fact]
    public void Auftrag_mit_Zaehler_in_einer_Gruppe_hat_je_Etikett_einen_Block()
    {
        var document = new LabelDocument
        {
            Variables = [new CounterVariable { Name = "N" }],
            Items = [new GroupItem { Id = "g", Items = [new TextItem { Id = "t", Content = "{N}" }] }],
        };
        var job = new PrintJob(document, 3, 1, new Dictionary<string, string>(), new Dictionary<string, long>());

        var zpl = ZplWriter.WriteJob(job, new FixedClock(new DateTimeOffset(2026, 11, 28, 0, 0, 0, TimeSpan.Zero)));

        Assert.Equal(3, zpl.Split("^XA").Length - 1);
        Assert.Contains("^FD3^FS", zpl, StringComparison.Ordinal);
    }
}
