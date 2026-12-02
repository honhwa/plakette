// SPDX-License-Identifier: MIT
using Plakette.Core.Barcodes;
using Plakette.Core.Catalog;
using Plakette.Core.Data;
using Plakette.Core.Model;
using Plakette.Core.Rendering;
using Plakette.Tests.TestSupport;

namespace Plakette.Tests.Model;

/// <summary>
/// Kern der Befunde „Bedienung wie ein Kunde“: Etikett mit einem Objekt für die Prüfung (UX-001), automatische Namen
/// (UX-003), Rahmen und Ruhezone (UX-021), GS1-Meldung mit Wert (UX-010).
/// </summary>
public sealed class FixUxCoreTests
{
    [Fact]
    public void Etikett_mit_einem_Objekt_behaelt_Ebenen_Daten_und_Bezugsobjekte()
    {
        var doc = new LabelDocument { Setup = { WidthMm = 60, HeightMm = 30 } };
        doc.Variables.Add(new PromptVariable { Name = "Kunde" });
        var page = doc.PrimaryLabel.MainPage;
        page.Layers.Add(new Layer { Id = "a", Name = "A" });
        var anchor = new TextItem { Id = "kopf", Content = "A", LayerId = "a" };
        var follower = new TextItem
        {
            Id = "folge", Content = "{Kunde}", LayerId = "a",
            RelativeY = new VerticalPlacement { Reference = PositionReference.Object, ObjectId = "kopf", Edge = VerticalEdge.Bottom },
        };
        doc.Items.Add(new TextItem { Id = "anders", Content = "X" });
        doc.Items.Add(anchor);
        doc.Items.Add(follower);

        var slice = ItemSlice.ForItem(doc, follower);

        var items = slice.Items;
        Assert.Equal(2, items.Count);
        Assert.False(items[0].Printable);
        Assert.Equal("kopf", items[0].Id);
        Assert.Same(follower, items[1]);
        Assert.Same(page.Layers, slice.PrimaryLabel.MainPage.Layers);
        Assert.Same(doc.Variables, slice.Variables);
        Assert.Same(doc.Assets, slice.Assets);
    }

    [Fact]
    public void Automatische_Namen_im_Speicher_lassen_das_Dokument_unveraendert()
    {
        var doc = new LabelDocument();
        var barcode = new BarcodeItem();
        var text = new TextItem { Name = "Barcode 1" };
        var second = new BarcodeItem();
        doc.Items.Add(barcode);
        doc.Items.Add(text);
        doc.Items.Add(second);

        Assert.Equal(2, ItemNames.Register(doc));
        Assert.Equal("", barcode.Name);
        // „Barcode 1“ ist schon vergeben – das erste unbenannte heißt „Barcode 2“, das zweite „Barcode 3“
        Assert.Equal("Barcode 2", ItemNames.NameOf(barcode));
        Assert.Equal("Barcode 3", ItemKinds.MessageName(second));
        Assert.Equal(0, ItemNames.Register(doc));

        var imported = new LabelDocument();
        imported.Items.Add(new TextItem());
        Assert.Equal(1, ItemNames.AssignMissing(imported));
        Assert.Equal("Text 1", imported.Items[0].Name);
    }

    [Fact]
    public void Ein_Rahmen_um_den_Barcode_liegt_nicht_in_der_Ruhezone()
    {
        var doc = new LabelDocument { Setup = { WidthMm = 100, HeightMm = 50 } };
        doc.Items.Add(new RectangleItem { Name = "Rahmen", X = 1, Y = 1, WidthMm = 98, HeightMm = 48, ThicknessMm = 0.5 });
        doc.Items.Add(new BarcodeItem { Name = "Code", Symbology = Symbology.Code128, Content = "12345", X = 30, Y = 15, HeightMm = 10 });
        var issues = LabelCheck.Run(doc, new LabelCheckOptions { Clock = new FixedClock(new DateTimeOffset(2026, 11, 28, 8, 0, 0, TimeSpan.Zero)) });
        Assert.DoesNotContain(issues, i => i.Code == "check.barcode.quietZone");

        // Ein gefülltes Rechteck neben dem Barcode bleibt ein Befund
        doc.Items.Add(new RectangleItem { Name = "Block", X = 26, Y = 15, WidthMm = 3, HeightMm = 10, FillStyle = FillStyle.Solid });
        issues = LabelCheck.Run(doc, new LabelCheckOptions { Clock = new FixedClock(new DateTimeOffset(2026, 11, 28, 8, 0, 0, TimeSpan.Zero)) });
        Assert.Contains(issues, i => i.Code == "check.barcode.quietZone" && i.Message.Contains("Block", StringComparison.Ordinal));
    }

    [Fact]
    public void Gs1_Meldung_nennt_den_gelesenen_Wert_und_den_Excel_Hinweis()
    {
        var result = BarcodeEncoder.Encode(Symbology.Gs1_128, "(01)0400638133393A", new BarcodeOptions());
        Assert.False(result.Success);
        Assert.Contains("0400638133393A", result.Error, StringComparison.Ordinal);
        Assert.Contains("Excel", result.Error, StringComparison.Ordinal);
    }
}
