// SPDX-License-Identifier: MIT
using Plakette.Core.Data;
using Plakette.Core.Model;
using Plakette.Core.Rendering;
using static Plakette.Tests.Objects.ObjectTestSupport;

namespace Plakette.Tests.Objects;

/// <summary>Formatierter Text und Text auf Bogen (B4; das Textfeld setzt B5).</summary>
public sealed class TextObjectTests
{
    private const string Long = "Eins zwei drei vier fünf sechs sieben acht neun zehn elf zwölf";

    // ---------- formatierter Text ----------

    private static RichTextItem Rich(params RichTextParagraph[] paragraphs) => new() { WidthMm = 40, HeightMm = 20, Paragraphs = [.. paragraphs] };

    private static RichTextParagraph Paragraph(TextAlign align, params RichTextRun[] runs) => new() { Alignment = align, Runs = [.. runs] };

    [Fact]
    public void Formatierter_Text_bricht_ueber_Stueckgrenzen_um()
    {
        var item = Rich(Paragraph(TextAlign.Left,
            new RichTextRun { Text = "Fett ", Bold = true, FontHeightMm = 3 },
            new RichTextRun { Text = "und normal, das ist ein langer Satz über mehrere Zeilen", FontHeightMm = 3 }));
        using var drawing = Assert.IsType<RichTextDrawing>(LabelLayout.Prepare(item, null, Dpi));
        Assert.Null(drawing.Error);
        Assert.True(drawing.Lines.Count >= 2);
        Assert.StartsWith("Fett und", drawing.Lines[0], StringComparison.Ordinal);
    }

    [Fact]
    public void Formatierter_Text_rechtsbuendig_und_zweiter_Absatz_darunter()
    {
        var item = Rich(Paragraph(TextAlign.Right, new RichTextRun { Text = "rechts", FontHeightMm = 3 }), Paragraph(TextAlign.Left, new RichTextRun { Text = "links", FontHeightMm = 6 }));
        using var bitmap = Render(Doc(item));
        // „rechts“ steht am rechten Rand der ersten Zeile, „links“ am linken Rand darunter
        Assert.Equal(0, Coverage(bitmap, 0, 0, Dots(20), Dots(3)));
        Assert.True(Coverage(bitmap, Dots(30), 0, Dots(10), Dots(4)) > 0);
        Assert.True(Coverage(bitmap, 0, Dots(4), Dots(8), Dots(6)) > 0);
    }

    [Fact]
    public void Formatierter_Text_setzt_Platzhalter_je_Stueck_ein()
    {
        var item = Rich(Paragraph(TextAlign.Left, new RichTextRun { Text = "Nr. " }, new RichTextRun { Text = "{N}", Bold = true }));
        item.Id = "r";
        var doc = Doc(item);
        doc.Variables.Add(new CounterVariable { Name = "N", Start = 7 });
        var engine = new LabelDataEngine(doc, new Dictionary<string, string>(), new Dictionary<string, long>(), new FixedClock(DateTimeOffset.UnixEpoch));
        Assert.True(engine.DependsOnIndex);
        var placed = Assert.Single(Arrange(doc, data: engine.Resolve(1)));
        Assert.Equal("Nr. " + RichTextDrawing.RunSeparator + "8", placed.Content);
        Assert.Equal(["Nr. 8"], ((RichTextDrawing)placed.Drawing!).Lines);
        doc.PrimaryLabel.MainPage.Items[0] = Rich(Paragraph(TextAlign.Left, new RichTextRun { Text = "{Fehlt}" }));
        doc.Items[0].Id = "r";
        var errors = new LabelDataEngine(doc, new Dictionary<string, string>(), new Dictionary<string, long>(), new FixedClock(DateTimeOffset.UnixEpoch)).Validate();
        Assert.Contains(errors, e => e.ItemId == "r");
    }

    [Fact]
    public void Formatierter_Text_Auto_Fit_verkleinert_alle_Schriften_gleich()
    {
        var item = Rich(Paragraph(TextAlign.Left, new RichTextRun { Text = Long, FontHeightMm = 6 }, new RichTextRun { Text = " Ende", FontHeightMm = 3 }));
        item.HeightMm = 12;
        using (var plain = (RichTextDrawing)LabelLayout.Prepare(item, null, Dpi)) Assert.NotNull(plain.Error);
        item.AutoFit = TextAutoFit.FontSize;
        using var fitted = (RichTextDrawing)LabelLayout.Prepare(item, null, Dpi);
        Assert.Null(fitted.Error);
        Assert.InRange(fitted.Scale, 0.2, 0.999);
        item.AutoFit = TextAutoFit.Height;
        using var grown = (RichTextDrawing)LabelLayout.Prepare(item, null, Dpi);
        Assert.Null(grown.Error);
        Assert.True(grown.Height > Dots(12));
    }

    [Fact]
    public void Formatierter_Text_unterstrichen_und_durchgestrichen()
    {
        var plain = Rich(Paragraph(TextAlign.Left, new RichTextRun { Text = "Wort", FontHeightMm = 5 }));
        var underline = Rich(Paragraph(TextAlign.Left, new RichTextRun { Text = "Wort", FontHeightMm = 5, Underline = true }));
        var strikeout = Rich(Paragraph(TextAlign.Left, new RichTextRun { Text = "Wort", FontHeightMm = 5, Strikeout = true }));
        using var a = Render(Doc(plain));
        using var b = Render(Doc(underline));
        using var c = Render(Doc(strikeout));
        double Ink(SkiaSharp.SKBitmap bitmap) => Coverage(bitmap, 0, 0, Dots(20), Dots(8));
        Assert.True(Ink(b) > Ink(a));
        Assert.True(Ink(c) > Ink(a));
    }

    // ---------- Text auf Bogen ----------

    [Fact]
    public void Text_auf_Bogen_im_Uhrzeigersinn_steht_oben_aufrecht()
    {
        var item = new ArcTextItem { Content = "ABC", WidthMm = 40, HeightMm = 40, FontHeightMm = 4, Alignment = TextAlign.Center, Font = TextFont.Graphic };
        using var drawing = Assert.IsType<ArcTextDrawing>(LabelLayout.Prepare(item, "ABC", Dpi));
        Assert.Null(drawing.Error);
        var b = drawing.Glyphs[1];
        Assert.Equal("B", b.Text);
        Assert.Equal(Dots(20), b.X, 1.5);
        Assert.True(b.Y < Dots(5));
        Assert.InRange(b.Degrees, -1, 1);
        Assert.True(drawing.Glyphs[0].X < b.X && drawing.Glyphs[2].X > b.X);
    }

    [Fact]
    public void Text_auf_Bogen_gegen_den_Uhrzeigersinn_steht_unten_aufrecht()
    {
        var item = new ArcTextItem { Content = "ABC", WidthMm = 40, HeightMm = 30, FontHeightMm = 4, Alignment = TextAlign.Center, StartAngle = 180, Clockwise = false };
        using var drawing = (ArcTextDrawing)LabelLayout.Prepare(item, "ABC", Dpi);
        var b = drawing.Glyphs[1];
        Assert.Equal(Dots(20), b.X, 1.5);
        Assert.True(b.Y > Dots(25));
        Assert.InRange((((b.Degrees + 180) % 360) + 360) % 360 - 180, -1, 1);
        // gegen den Uhrzeigersinn unten: A links, C rechts
        Assert.True(drawing.Glyphs[0].X < drawing.Glyphs[2].X);
    }

    [Fact]
    public void Text_auf_Bogen_mit_Zeichenwinkel_und_zu_kleinem_Bogen()
    {
        var item = new ArcTextItem { Content = "A", WidthMm = 40, HeightMm = 40, CharacterAngle = 30, Alignment = TextAlign.Center };
        using (var drawing = (ArcTextDrawing)LabelLayout.Prepare(item, "A", Dpi)) Assert.InRange(drawing.Glyphs[0].Degrees, 29, 31);
        var tiny = new ArcTextItem { Content = "A", WidthMm = 3, HeightMm = 3, FontHeightMm = 4 };
        using var small = LabelLayout.Prepare(tiny, "A", Dpi);
        Assert.Equal("Der Bogen ist kleiner als die Schrift.", small.Error);
    }

    [Fact]
    public void Textobjekte_mit_Rahmen_drucken_als_Grafik_wie_die_Vorschau()
    {
        var rich = Rich(Paragraph(TextAlign.Center, new RichTextRun { Text = "Hallo", Bold = true }));
        rich.Id = "r";
        var arc = new ArcTextItem { Id = "a", X = 50, Content = "Rund", Font = TextFont.Graphic };
        string zpl = ToZpl(Doc(rich, arc));
        AssertGraphicIsRendererImage(zpl, rich, RichTextDrawing.ResolveContent(rich, ResolvedLabel.Empty, out _));
        AssertGraphicIsRendererImage(zpl, arc, "Rund");
    }
}
