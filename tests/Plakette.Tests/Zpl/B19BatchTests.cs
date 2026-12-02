// SPDX-License-Identifier: MIT
using Plakette.Core.Data;
using Plakette.Core.Format;
using Plakette.Core.Model;
using Plakette.Core.Printing;
using Plakette.Core.Rendering;
using Plakette.Core.Zpl;

namespace Plakette.Tests.Zpl;

/// <summary>
/// Stapeldruck mit Kopf- und Fußetikett (B19, Kapitel 14 DR-120 … DR-126, UI-830 … UI-834, NL-021, OB-073): Stapelarten,
/// Bedingung, Aktion am Ende, Werte des ersten bzw. letzten Etiketts.
/// </summary>
public sealed class B19BatchTests
{
    private static readonly IClock Clock = new FixedClock(new DateTimeOffset(2026, 11, 28, 8, 0, 0, TimeSpan.FromHours(1)));

    private static LabelDocument Document(BatchSettings? batch, bool counter = true, bool header = true, bool footer = true)
    {
        var document = new LabelDocument { Setup = new LabelSetup { WidthMm = 50, HeightMm = 20, Print = new PrintOptions { Batch = batch } } };
        document.Variables.Add(new PromptVariable { Name = "Auftrag", Prompt = "Auftrag", DefaultValue = "A1" });
        document.Variables.Add(new PromptVariable { Name = "Gruppe", Prompt = "Gruppe", DefaultValue = "G" });
        if (counter) document.Variables.Add(new CounterVariable { Name = "Nr", Start = 1, Digits = 3 });
        document.Items.Add(new TextItem { Id = "b1", Name = "Rumpf", X = 2, Y = 2, Content = counter ? "Teil {Nr}" : "Teil", FontHeightMm = 3 });
        var label = document.PrimaryLabel;
        if (header) label.Pages.Add(new LabelPage { Id = "kopf", Role = PageRole.Header, Items = [new TextItem { Id = "h1", Name = "Kopf", X = 2, Y = 2, Content = counter ? "KOPF {Auftrag} ab {Nr}" : "KOPF {Auftrag}", FontHeightMm = 3 }] });
        if (footer) label.Pages.Add(new LabelPage { Id = "fuss", Role = PageRole.Footer, Items = [new TextItem { Id = "f1", Name = "Fuss", X = 2, Y = 2, Content = counter ? "FUSS bis {Nr}" : "FUSS", FontHeightMm = 3 }] });
        return LabelValidator.Normalize(document);
    }

    private static string Zpl(LabelDocument document, int quantity, int copies = 1, Dictionary<string, string>? prompts = null) =>
        ZplWriter.WriteJob(new PrintJob(document, quantity, copies, prompts ?? new Dictionary<string, string>(), new Dictionary<string, long>()), Clock);

    private static int Count(string text, string part) => text.Split(part).Length - 1;

    [Fact]
    public void Feste_Anzahl_mit_Kopf_Fuss_und_Pause()
    {
        var zpl = Zpl(Document(new BatchSettings { Mode = BatchMode.FixedCount, Count = 2, Action = BatchAction.Pause }), 5);

        GoldenFiles.AssertMatches("b19_batch_fixed", zpl);
        Assert.Equal(3, Count(zpl, "KOPF"));
        Assert.Equal(3, Count(zpl, "FUSS"));
        Assert.Equal(3, Count(zpl, "^PP"));
        Assert.Contains("KOPF A1 ab 003", zpl, StringComparison.Ordinal);
        Assert.Contains("FUSS bis 004", zpl, StringComparison.Ordinal);
        Assert.Contains("FUSS bis 005", zpl, StringComparison.Ordinal);
        // Reihenfolge: Kopf, Etiketten, Fuß
        Assert.True(zpl.IndexOf("KOPF A1 ab 001", StringComparison.Ordinal) < zpl.IndexOf("Teil 001", StringComparison.Ordinal));
        Assert.True(zpl.IndexOf("Teil 002", StringComparison.Ordinal) < zpl.IndexOf("FUSS bis 002", StringComparison.Ordinal));
    }

    [Fact]
    public void Ganzer_Auftrag_ohne_Zaehler_ist_ein_Block_mit_Vorschub_am_Ende()
    {
        var zpl = Zpl(Document(new BatchSettings { Action = BatchAction.FeedBlank }, counter: false), 4, copies: 3);

        GoldenFiles.AssertMatches("b19_batch_whole", zpl);
        Assert.Equal(3, Count(zpl, "^XA"));
        Assert.Contains("^PQ12,0,1,Y", zpl, StringComparison.Ordinal);
        Assert.Equal(2, Count(zpl, "^PQ1,0,1,Y"));
        Assert.Equal(1, Count(zpl, "^PH"));
        Assert.True(zpl.IndexOf("^PH", StringComparison.Ordinal) > zpl.IndexOf("FUSS", StringComparison.Ordinal));
    }

    [Fact]
    public void Ohne_Fusseetikett_kommt_die_Aktion_ans_letzte_Etikett_des_Stapels()
    {
        var zpl = Zpl(Document(new BatchSettings { Mode = BatchMode.FixedCount, Count = 3, Action = BatchAction.FeedBlank }, footer: false), 3);

        Assert.Equal(1, Count(zpl, "^PH"));
        Assert.True(zpl.IndexOf("^PH", StringComparison.Ordinal) > zpl.IndexOf("Teil 003", StringComparison.Ordinal));
    }

    [Fact]
    public void Stapel_bei_Variablenwechsel_und_aus_Variablenmenge()
    {
        // Zusammenführung B10/B19: eine Umsetzung des Stapeldrucks (Planung von B10, JobPlanner); geprüft am ZPL
        var change = Document(new BatchSettings { Mode = BatchMode.OnVariableChange, VariableName = "Nr" });
        Assert.Equal(3, Count(Zpl(change, 3), "KOPF"));

        var quantity = Document(new BatchSettings { Mode = BatchMode.VariableQuantity, VariableName = "Menge" });
        quantity.Variables.Add(new PromptVariable { Name = "Menge", Prompt = "Menge", DefaultValue = "3" });
        Assert.Equal(3, Count(Zpl(quantity, 7), "KOPF"));
        Assert.Throws<ZplException>(() => Zpl(quantity, 2, prompts: new Dictionary<string, string> { ["Menge"] = "x" }));
        Assert.Throws<ZplException>(() => Zpl(Document(new BatchSettings { Mode = BatchMode.OnVariableChange }), 2));

        // Mit einer Eingabe als Variable: ein Wert für alle Etiketten, also ein Stapel
        var document = Document(new BatchSettings { Mode = BatchMode.OnVariableChange, VariableName = "Gruppe" });
        var zpl = Zpl(document, 3);
        Assert.Equal(1, Count(zpl, "KOPF"));
    }

    [Fact]
    public void Bedingung_entscheidet_ueber_Kopf_und_Fuss()
    {
        var batch = new BatchSettings { Mode = BatchMode.FixedCount, Count = 1, Condition = new LabelCondition { Left = "{Auftrag}", Right = "A1" } };

        var formed = Zpl(Document(batch), 2);
        var notFormed = Zpl(Document(batch), 2, prompts: new Dictionary<string, string> { ["Auftrag"] = "B2" });

        Assert.Equal(2, Count(formed, "KOPF"));
        Assert.Equal(0, Count(notFormed, "KOPF"));
        Assert.Equal(0, Count(notFormed, "FUSS"));
        Assert.Equal(2, Count(notFormed, "Teil"));
    }

    [Fact]
    public void Kopf_und_Fuss_ohne_Stapel_druckt_weiterhin_nicht()
    {
        var document = Document(null);

        Assert.Contains("pages", PrintSupport.Unsupported(document));
        Assert.Empty(PrintSupport.Unsupported(Document(new BatchSettings())));
        var back = Document(new BatchSettings());
        back.PrimaryLabel.Pages.Add(new LabelPage { Id = "rueck", Side = PageSide.Back, Items = [new TextItem { Id = "r1", Content = "R" }] });
        Assert.Contains("pages", PrintSupport.Unsupported(back));
        var tall = Document(new BatchSettings());
        tall.PrimaryLabel.FindPage(PageRole.Header, PageSide.Front)!.HeightMm = 30;
        Assert.Contains("pages.heightMm", PrintSupport.Unsupported(tall));
    }

    [Fact]
    public void Variable_nur_im_Kopfetikett_wird_ausgewertet()
    {
        var document = Document(new BatchSettings(), counter: false);
        document.Variables.Add(new SpecialVariable { Name = "Im", Value = SpecialValue.BatchQuantity });
        document.PrimaryLabel.FindPage(PageRole.Header, PageSide.Front)!.Items.Add(new TextItem { Id = "h2", Name = "Menge", X = 2, Y = 10, Content = "{Im} Stk", FontHeightMm = 3 });

        var engine = new LabelDataEngine(document, new Dictionary<string, string>(), new Dictionary<string, long>(), Clock, DataContext.Empty with { Quantity = 6 });
        var zpl = Zpl(document, 6);

        Assert.Empty(engine.Validate(6));
        Assert.Contains("6 Stk", zpl, StringComparison.Ordinal);
    }
}
