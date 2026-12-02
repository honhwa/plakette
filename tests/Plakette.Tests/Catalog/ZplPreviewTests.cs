// SPDX-License-Identifier: MIT
using Plakette.Core.Data;
using Plakette.Core.Model;
using Plakette.Core.Zpl;

namespace Plakette.Tests.Catalog;

/// <summary>B11: Live-ZPL-Ansicht (E14) – dasselbe ZPL wie der Druck, Zeilen je Objekt in beide Richtungen.</summary>
public sealed class ZplPreviewTests
{
    private static LabelDocument Document() => new()
    {
        Items =
        [
            new TextItem { Id = "t", X = 2, Y = 2, Content = "Hallo" },
            new GroupItem
            {
                Id = "g", X = 10, Y = 10, WidthMm = 40, HeightMm = 20,
                Items = [new BarcodeItem { Id = "b", Content = "123", HeightMm = 8 }, new LineItem { Id = "l", Y = 12, LengthMm = 30 }],
            },
        ],
    };

    [Fact]
    public void Text_ist_genau_das_ZPL_des_Drucks()
    {
        var document = Document();
        var preview = ZplWriter.WritePreview(document, ResolvedLabel.Empty);
        Assert.Equal(ZplWriter.Write(document, ResolvedLabel.Empty, 1), preview.Text);
        Assert.Equal(preview.Text.TrimEnd('\n').Split('\n'), preview.Lines);
    }

    [Fact]
    public void Zeilen_je_Objekt_und_Objekt_je_Zeile()
    {
        var preview = ZplWriter.WritePreview(Document(), ResolvedLabel.Empty);
        Assert.Equal(["t", "b", "l"], preview.Fields.Select(f => f.ItemId));
        var text = preview.LinesOf(["t"]);
        Assert.StartsWith("^FO", preview.Lines[text[0]], StringComparison.Ordinal);
        Assert.Contains(text, line => preview.Lines[line].Contains("Hallo", StringComparison.Ordinal));
        Assert.All(text, line => Assert.Equal("t", preview.ItemAt(line)));
        // Eine Gruppe markiert die Zeilen ihrer Kinder
        var group = preview.LinesOf(["g", "b", "l"]);
        Assert.Equal(preview.LinesOf(["b"]).Concat(preview.LinesOf(["l"])).Order(), group);
        // Kopf und Ende gehören zu keinem Objekt
        Assert.Equal("^XA", preview.Lines[0]);
        Assert.Null(preview.ItemAt(0));
        Assert.Null(preview.ItemAt(preview.Lines.Length - 1));
        Assert.Null(preview.ItemAt(9999));
    }

    [Fact]
    public void Lange_Zeilen_werden_nur_in_der_Anzeige_gekuerzt()
    {
        Assert.Equal("abc", ZplPreview.Shorten("abc", 10));
        Assert.Equal("abcd…", ZplPreview.Shorten("abcdefghij", 5));
    }

    [Fact]
    public void Fehler_am_Objekt_wirft_wie_der_Druck()
    {
        var document = new LabelDocument { Items = [new BarcodeItem { Id = "e", Symbology = Symbology.Ean13, Content = "abc" }] };
        var ex = Assert.Throws<ZplException>(() => ZplWriter.WritePreview(document, ResolvedLabel.Empty));
        Assert.Contains(ex.Errors, e => e.ItemId == "e");
    }
}
