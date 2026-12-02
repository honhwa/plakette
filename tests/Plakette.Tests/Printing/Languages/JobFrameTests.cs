// SPDX-License-Identifier: MIT
using System.Text;
using Plakette.Core.Data;
using Plakette.Core.Model;
using Plakette.Core.Printing;
using Plakette.Core.Printing.Languages;

namespace Plakette.Tests.Printing.Languages;

/// <summary>
/// Spezifikation 0.3 §4.2 Auftragsrahmen, §7 C1 Abnahme 1: <c>WriteJobStart</c>/<c>WriteJobEnd</c> laufen genau einmal je
/// Auftrag, mit und ohne Zähler, und jeder Block kennt seine Lage im Auftrag (<see cref="BlockContext"/>).
/// </summary>
public sealed class JobFrameTests
{
    /// <summary>Ein Erzeuger, der nur mitschreibt (Anfang, Blöcke mit Lage und Kopien, Ende).</summary>
    private sealed class RecordingWriter(LabelDocument document, int maxCopies) : LanguageWriter(document)
    {
        public int Starts { get; private set; }
        public int Ends { get; private set; }
        public List<(BlockContext Block, int Copies)> Blocks { get; } = [];
        public List<string> Order { get; } = [];

        public override PrinterLanguage Language => PrinterLanguage.Epl2;
        protected override int MaxCopiesPerBlock => maxCopies;

        protected override void WriteJobStart(LanguageOutput output)
        {
            Starts++;
            Order.Add("start");
            output.Ascii("S;");
        }

        protected override void WriteJobEnd(LanguageOutput output)
        {
            Ends++;
            Order.Add("end");
            output.Ascii("E;");
        }

        protected override void WriteBlock(LanguageOutput output, LabelFrame frame, IReadOnlyList<LabelElement> elements, int copies, BlockContext block)
        {
            Blocks.Add((block, copies));
            Order.Add("block");
            output.Line($"B{block.Index}/{block.Count}:{copies};");
        }
    }

    private static LabelDocument Document(bool counter)
    {
        var doc = new LabelDocument { Setup = { Dpi = 203, WidthMm = 20, HeightMm = 10 } };
        if (counter)
        {
            doc.Variables.Add(new CounterVariable { Name = "N", Start = 1 });
            doc.Items.Add(new TextItem { Id = "t", X = 1, Y = 1, Content = "{N}", FontHeightMm = 3 });
        }
        else
        {
            doc.Items.Add(new LineItem { Id = "l", X = 1, Y = 1, LengthMm = 10, ThicknessMm = 0.5 });
        }
        return doc;
    }

    private static (RecordingWriter Writer, string Bytes) Run(bool counter, int quantity, int copies, int maxCopies)
    {
        var doc = Document(counter);
        var job = new PrintJob(doc, quantity, copies, new Dictionary<string, string>(), new Dictionary<string, long>());
        var engine = LabelDataEngine.ForJob(job, new Clock());
        Assert.Equal(counter, engine.DependsOnIndex);
        var writer = new RecordingWriter(doc, maxCopies);
        var bytes = PrinterLanguages.WriteWith(writer, job, engine, long.MaxValue, CancellationToken.None);
        return (writer, Encoding.ASCII.GetString(bytes));
    }

    [Theory]
    // ohne Zähler: ein Etikett mit Menge × Kopien, geteilt nach der Blockgröße (⌈12 / 5⌉ = 3 Blöcke: 5, 5, 2)
    [InlineData(false, 3, 4, 5, new[] { 5, 5, 2 })]
    [InlineData(false, 1, 1, 9_999, new[] { 1 })]
    [InlineData(false, 11, 999, 9_999, new[] { 9_999, 990 })]
    // mit Zähler: ein Block je Etikett, große Kopienzahlen geteilt (3 × ⌈7 / 5⌉ = 6 Blöcke)
    [InlineData(true, 3, 7, 5, new[] { 5, 2, 5, 2, 5, 2 })]
    [InlineData(true, 2, 1, 1, new[] { 1, 1 })]
    public void Anfang_und_Ende_genau_einmal_Bloecke_mit_Lage(bool counter, int quantity, int copies, int maxCopies, int[] expected)
    {
        var (writer, bytes) = Run(counter, quantity, copies, maxCopies);

        Assert.Equal(1, writer.Starts);
        Assert.Equal(1, writer.Ends);
        Assert.Equal("start", writer.Order[0]);
        Assert.Equal("end", writer.Order[^1]);
        Assert.Equal(expected, writer.Blocks.Select(b => b.Copies));
        for (int i = 0; i < writer.Blocks.Count; i++)
        {
            var block = writer.Blocks[i].Block;
            Assert.Equal(new BlockContext(i, expected.Length, i == 0, i == expected.Length - 1), block);
        }
        Assert.StartsWith("S;B0/", bytes, StringComparison.Ordinal);
        Assert.EndsWith(";E;", bytes, StringComparison.Ordinal);
        Assert.Equal(quantity * copies, writer.Blocks.Sum(b => b.Copies));
    }

    [Fact]
    public void Ein_Etikett_ueber_Write_ist_ein_Auftrag_mit_Rahmen()
    {
        var doc = Document(counter: false);
        doc.Setup.Printer = new PrinterBinding { Language = PrinterLanguage.Epl2 };
        var text = PrinterLanguages.Write(doc, ResolvedLabel.Empty, 70_000, PrinterLanguage.Epl2);
        // EPL2 hat keinen eigenen Rahmen: zwei Blöcke wie in 0.2 (65 535 und 4 465)
        Assert.Contains("\nP65535\n", text, StringComparison.Ordinal);
        Assert.Contains("\nP4465\n", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Zahl_der_Bloecke_vorab()
    {
        Assert.Equal(1, PrinterLanguages.Blocks(1, 9_999));
        Assert.Equal(1, PrinterLanguages.Blocks(9_999, 9_999));
        Assert.Equal(2, PrinterLanguages.Blocks(10_000, 9_999));
        Assert.Equal(99_999 * 999, PrinterLanguages.Blocks(99_999L * 999, 1));
    }

    [Fact]
    public void Erzeuger_aus_0_2_bleiben_ohne_eigenen_Rahmen_byte_gleich()
    {
        // Die Golden Files b17_* und c1_*_300/600 prüfen die Bytes; hier: der Rahmen schreibt bei ihnen nichts
        foreach (var info in PrinterLanguageCatalog.Implemented.Where(i => i.Raw && i.Language != PrinterLanguage.Zpl && i.MinFormatVersion == 2))
        {
            var doc = Document(counter: false);
            doc.Setup.Printer = new PrinterBinding { Language = info.Language };
            var job = new PrintJob(doc, 1, 1, new Dictionary<string, string>(), new Dictionary<string, long>());
            var engine = LabelDataEngine.ForJob(job, new Clock());
            var framed = PrinterLanguages.WriteJobBytes(job, engine, info.Language, long.MaxValue, CancellationToken.None);
            var single = Encoding.Latin1.GetBytes(PrinterLanguages.Write(doc, ResolvedLabel.Empty, 1, info.Language));
            Assert.Equal(single, framed);
        }
    }

    private sealed class Clock : IClock
    {
        public DateTimeOffset Now => new(2026, 11, 28, 12, 0, 0, TimeSpan.FromHours(1));
    }
}
