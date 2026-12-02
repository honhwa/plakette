// SPDX-License-Identifier: MIT
using Plakette.Core.Model;
using Plakette.Core.Rendering;
using Plakette.UI.Designer;

namespace Plakette.Tests.Objects;

/// <summary>Editor für formatierten Text (Modell ohne Fenster) und RTF lesen.</summary>
public sealed class RichTextModelTests
{
    private static RichTextParagraph P(TextAlign align, params RichTextRun[] runs) => new() { Alignment = align, Runs = [.. runs] };

    [Fact]
    public void Absaetze_und_Stuecke_gehen_hin_und_zurueck()
    {
        var model = RichTextModel.From([P(TextAlign.Left, new RichTextRun { Text = "Fett", Bold = true }, new RichTextRun { Text = " normal" }), P(TextAlign.Right, new RichTextRun { Text = "zwei", Italic = true })]);
        Assert.Equal("Fett normal\nzwei", model.Text);
        Assert.Equal(2, model.ParagraphCount);
        Assert.Equal("[Fett*][ normal] | [zwei/]", model.ToString());
        Assert.Equal(TextAlign.Right, model.ToParagraphs()[1].Alignment);
    }

    [Fact]
    public void Tippen_behaelt_die_Formate_und_erbt_das_davor()
    {
        var model = RichTextModel.From([P(TextAlign.Center, new RichTextRun { Text = "AB", Bold = true }, new RichTextRun { Text = "CD" })]);
        model.SetText("ABxCD");
        Assert.Equal("[ABx*][CD]", model.ToString());
        // Neuer Absatz erbt die Ausrichtung
        model.SetText("ABx\nCD");
        Assert.Equal(2, model.ParagraphCount);
        Assert.Equal(TextAlign.Center, model.Paragraph(1).Alignment);
        // Absatz löschen
        model.SetText("ABxCD");
        Assert.Equal(1, model.ParagraphCount);
    }

    [Fact]
    public void Formatieren_wirkt_auf_die_Auswahl_oder_auf_das_Weiterschreiben()
    {
        var model = RichTextModel.From([P(TextAlign.Left, new RichTextRun { Text = "Hallo Welt" })]);
        model.Apply(6, 4, f => f with { Bold = true, FontHeightMm = 6 });
        Assert.Equal("[Hallo ][Welt*]", model.ToString());
        Assert.Equal(6, model.ToParagraphs()[0].Runs[1].FontHeightMm);
        model.Apply(10, 0, f => f with { Bold = false, Italic = true });
        model.SetText("Hallo Welt!");
        Assert.Equal("[Hallo ][Welt*][!/]", model.ToString());
        model.ApplyParagraphs(0, 0, p => p with { Alignment = TextAlign.Justify, LineSpacingMm = 1 });
        Assert.Equal(TextAlign.Justify, model.ToParagraphs()[0].Alignment);
        Assert.Equal(1, model.ToParagraphs()[0].LineSpacingMm);
    }

    [Fact]
    public void Suchen_und_Ersetzen()
    {
        var model = RichTextModel.From([P(TextAlign.Left, new RichTextRun { Text = "eins Zwei eins", Bold = true })]);
        Assert.Equal(10, model.Find("EINS", 1, matchCase: false));
        Assert.Equal(0, model.Find("eins", 11, matchCase: true));
        Assert.Equal(-1, model.Find("drei", 0, matchCase: false));
        Assert.Equal(2, model.ReplaceAll("eins", "1", matchCase: true));
        Assert.Equal("1 Zwei 1", model.Text);
        Assert.Equal("[1 Zwei 1*]", model.ToString());
    }

    [Fact]
    public void Leerer_Absatz_behaelt_seine_Schrift()
    {
        var model = RichTextModel.From([P(TextAlign.Left, new RichTextRun { Text = "A", FontHeightMm = 8 }), P(TextAlign.Left)]);
        var paragraphs = model.ToParagraphs();
        Assert.Equal(8, Assert.Single(paragraphs[1].Runs).FontHeightMm);
    }

    // ---------- RTF ----------

    [Fact]
    public void RTF_mit_Schriften_Farben_Stilen_und_Absaetzen()
    {
        const string rtf = @"{\rtf1\ansi\deff0{\fonttbl{\f0\fswiss Arial;}{\f1\froman Times New Roman;}}{\colortbl ;\red255\green0\blue0;}" +
            @"{\*\generator Test;}\pard\qc\f0\fs24 Hallo \b fett\b0  und \i kursiv\i0\par" +
            @"\pard\qr\f1\fs48\cf1\ul rot\ulnone  \strike weg\strike0\par " +
            @"Gr\'f6\'dfe \u8364? {Klammer\}}}";
        var paragraphs = RtfReader.Read(rtf);
        Assert.True(paragraphs.Count == 3, string.Join(" | ", paragraphs.Select(p => string.Join("+", p.Runs.Select(r => r.Text)))));
        Assert.Equal(TextAlign.Center, paragraphs[0].Alignment);
        Assert.Equal("Hallo fett und kursiv", string.Concat(paragraphs[0].Runs.Select(r => r.Text)));
        Assert.Contains(paragraphs[0].Runs, r => r.Text == "fett" && r.Bold && r.FontFamily == "Arial");
        Assert.Contains(paragraphs[0].Runs, r => r.Text == "kursiv" && r.Italic);
        Assert.Equal(12 * 25.4 / 72, paragraphs[0].Runs[0].FontHeightMm, 3);
        Assert.Equal(TextAlign.Right, paragraphs[1].Alignment);
        var red = paragraphs[1].Runs[0];
        Assert.Equal(("rot", "#FF0000", true, "Times New Roman"), (red.Text, red.Color, red.Underline, red.FontFamily));
        Assert.Contains(paragraphs[1].Runs, r => r.Text == "weg" && r.Strikeout);
        Assert.Equal("Größe € Klammer}}", string.Concat(paragraphs[2].Runs.Select(r => r.Text)));
    }

    [Fact]
    public void RTF_unlesbar_oder_zu_tief_ist_ein_Fehler()
    {
        Assert.Throws<FormatException>(() => RtfReader.Read("kein rtf"));
        Assert.Throws<FormatException>(() => RtfReader.Read("{\\rtf1 " + new string('{', RtfReader.MaxDepth + 2)));
        Assert.Throws<FormatException>(() => RtfReader.Read("{\\rtf1 a}}"));
        Assert.Single(RtfReader.Read("{\\rtf1}"));
    }
}
