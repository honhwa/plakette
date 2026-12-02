// SPDX-License-Identifier: MIT
using Plakette.Core.Data;
using Plakette.Core.Model;
using Plakette.UI.Print;

namespace Plakette.Tests.Print;

/// <summary>Objektprüfung der Seite Drucken: alle Objekte für sich, gemerkte Ergebnisse je Inhalt.</summary>
public sealed class ObjectCheckTests
{
    private static ResolvedLabel Values(params (string Name, string Value)[] values) =>
        new(values.ToDictionary(v => v.Name, v => v.Value, StringComparer.OrdinalIgnoreCase));

    [Fact]
    public void Meldet_die_Fehler_aller_Objekte_auch_hinter_einem_Datenfehler()
    {
        var doc = new LabelDocument { Setup = { WidthMm = 80, HeightMm = 40 } };
        doc.Items.Add(new TextItem { Name = "Text", Content = "{Unbekannt}", X = 2, Y = 2 });
        doc.Items.Add(new BarcodeItem { Name = "Erster", Symbology = Symbology.Ean8, Content = "abc", X = 2, Y = 10 });
        doc.Items.Add(new BarcodeItem { Name = "Zweiter", Symbology = Symbology.Ean8, Content = "xyz", X = 2, Y = 25 });

        var errors = new ObjectCheck().Check(doc, Values());

        Assert.Equal([doc.Items[0].Id, doc.Items[1].Id, doc.Items[2].Id], errors.Select(e => e.ItemId));
        Assert.Contains("Erster", errors[1].Message, StringComparison.Ordinal);
        Assert.Contains("Zweiter", errors[2].Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Ungueltige_Einrichtung_ergibt_nur_deren_Fehler()
    {
        var doc = new LabelDocument { Setup = { WidthMm = 80, HeightMm = 40, Dpi = 123 } };
        doc.Items.Add(new BarcodeItem { Symbology = Symbology.Ean8, Content = "abc", X = 2, Y = 2 });

        var error = Assert.Single(new ObjectCheck().Check(doc, Values()));
        Assert.Null(error.ItemId);
        Assert.Contains("123", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Erzeugt_nur_Objekte_neu_deren_Inhalt_sich_geaendert_hat()
    {
        var doc = new LabelDocument { Setup = { WidthMm = 80, HeightMm = 40 } };
        doc.Items.Add(new TextItem { Content = "Fester Text", X = 2, Y = 2 });
        doc.Items.Add(new RectangleItem { X = 1, Y = 1, WidthMm = 20, HeightMm = 10 });
        doc.Items.Add(new BarcodeItem { Name = "Code", Symbology = Symbology.Ean8, Content = "{Nr}", X = 2, Y = 12 });
        var check = new ObjectCheck();

        Assert.Empty(check.Check(doc, Values(("Nr", "1234567"))));
        Assert.Equal(3, check.WriteCount);
        Assert.Empty(check.Check(doc, Values(("Nr", "1234567"))));
        Assert.Equal(3, check.WriteCount);

        // Nur der Barcode hängt an der Eingabe; sein Fehler bleibt auch gemerkt erhalten
        var error = Assert.Single(check.Check(doc, Values(("Nr", "12x"))));
        Assert.Equal(doc.Items[2].Id, error.ItemId);
        Assert.Equal(4, check.WriteCount);
        Assert.Single(check.Check(doc, Values(("Nr", "12x"))));
        Assert.Equal(4, check.WriteCount);

        // Gelöschtes Objekt wird vergessen, nach Clear wird alles neu erzeugt
        doc.Items.RemoveAt(1);
        check.Check(doc, Values(("Nr", "12x")));
        Assert.Equal(2, check.CachedCount);
        check.Clear();
        Assert.Single(check.Check(doc, Values(("Nr", "12x"))));
        Assert.Equal(6, check.WriteCount);
    }
}
