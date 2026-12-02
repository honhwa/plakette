// SPDX-License-Identifier: MIT
using Plakette.Core.Data;
using Plakette.Core.Model;
using Plakette.Core.Printing;
using Plakette.Core.Zpl;

namespace Plakette.Tests.Zpl;

/// <summary>Druckerzähler (^SN/^SF) und Druckeruhr (^FC/^SO) im ZPL (B8, Kapitel 14 DR-151 … DR-225, NL-191/192).</summary>
public sealed class PrinterFieldsTests
{
    private static readonly FixedClock Clock = new(new DateTimeOffset(2026, 11, 28, 14, 30, 15, TimeSpan.FromHours(1)));

    private static LabelDocument Doc(Variable variable, string content)
    {
        var doc = new LabelDocument { Variables = [variable] };
        doc.Items.Add(new TextItem { Id = "t0000001", X = 5, Y = 5, Content = content, FontHeightMm = 4 });
        return doc;
    }

    private static string Write(LabelDocument doc, int quantity = 3, int copies = 1) =>
        ZplWriter.WriteJob(new PrintJob(doc, quantity, copies, new Dictionary<string, string>(), new Dictionary<string, long>()), Clock);

    [Fact]
    public void Druckerzaehler_mit_SN_in_einem_Block()
    {
        var doc = Doc(new CounterVariable { Name = "Nr", Start = 5, Step = 1, Digits = 4, RepeatEach = 2, PrinterCounter = PrinterResourceUse.Always }, "{Nr}");
        var zpl = Write(doc, quantity: 3, copies: 2);
        GoldenFiles.AssertMatches("b8_printer_counter", zpl);
        Assert.Single(zpl.Split("^XA").Skip(1));
        Assert.Contains("^SN0005,1,Y\n", zpl, StringComparison.Ordinal);
        Assert.Contains("^PQ6,0,4,Y", zpl, StringComparison.Ordinal);
    }

    [Fact]
    public void Druckerzaehler_mit_Praefix_und_Suffix_ueber_SF()
    {
        var doc = Doc(new CounterVariable { Name = "Nr", Start = 42, Digits = 5, Prefix = "SN-", Suffix = "/A", PrinterCounter = PrinterResourceUse.IfSupported }, "Serie {Nr}");
        var zpl = Write(doc);
        GoldenFiles.AssertMatches("b8_printer_counter_mask", zpl);
        // Schrittweite rechtsbündig unter der Maske: unter dem Suffix „/A“ zwei Nullen (ZPL-005)
        Assert.Contains("^FDSerie SN-00042/A^SF%%%%%%%%%DDDDD%%,100^FS", zpl, StringComparison.Ordinal);
    }

    [Fact]
    public void Hexadezimaler_Druckerzaehler()
    {
        var doc = Doc(new CounterVariable { Name = "H", Mode = CounterMode.CharacterSet, Allowed = AllowedCharacters.Hexadecimal, StartText = "00FE", MaxLength = 4, FixedLength = true, PrinterCounter = PrinterResourceUse.Always }, "{H}");
        Assert.Contains("^FD00FE^SFHHHH,1^FS", Write(doc), StringComparison.Ordinal);
    }

    [Fact]
    public void Falls_unterstuetzt_zaehlt_sonst_der_Rechner()
    {
        // Grafikschrift: kein Druckerelement → ein Block je Etikett mit fertigen Werten
        var doc = Doc(new CounterVariable { Name = "Nr", PrinterCounter = PrinterResourceUse.IfSupported }, "{Nr}");
        ((TextItem)doc.Items[0]).Font = TextFont.Graphic;
        var zpl = Write(doc);
        Assert.DoesNotContain("^SN", zpl, StringComparison.Ordinal);
        Assert.Equal(3, zpl.Split("^XA").Length - 1);
    }

    [Theory]
    [InlineData("rollover", "Der Drucker kann bei Minimum und Maximum nicht neu beginnen.")]
    [InlineData("graphic", "Der Wert steht nicht allein in einem Text in Druckerschrift (mindestens 10 Punkte, ohne Box).")]
    [InlineData("prefixDown", "Der Drucker kann dieses Präfix nicht (nur beim Aufwärtszählen und mit einfachen Zeichen).")]
    [InlineData("smart", "Der Drucker kann den Zeichensatz Alle Zeichen nicht (nur Ziffern oder hexadezimal).")]
    [InlineData("negative", "Der Drucker zählt keine negativen Werte.")]
    [InlineData("width", "Präfix, Suffix oder hexadezimales Zählen brauchen eine feste Stellenzahl, die sich im Auftrag nicht ändert.")]
    public void Immer_Druckerzaehler_ist_ein_Fehler_wenn_es_nicht_geht(string kind, string reason)
    {
        var counter = new CounterVariable { Name = "Nr", Start = 1, PrinterCounter = PrinterResourceUse.Always };
        var doc = Doc(counter, "{Nr}");
        switch (kind)
        {
            case "rollover": counter.RolloverAtLimits = true; counter.Maximum = "9"; break;
            case "graphic": ((TextItem)doc.Items[0]).Font = TextFont.Graphic; break;
            case "prefixDown": counter.Prefix = "A"; counter.Step = -1; counter.Start = 9; counter.Digits = 1; break;
            case "smart": counter.Mode = CounterMode.Smart; counter.StartText = "A1"; break;
            case "negative": counter.Start = -1; break;
            case "width": counter.Suffix = "x"; break;
        }
        var engine = new LabelDataEngine(doc, new Dictionary<string, string>(), new Dictionary<string, long>(), Clock, new DataContext { Quantity = 3 });
        Assert.Contains($"Zähler „Nr“ kann nicht im Drucker zählen: {reason}", engine.Validate(3).Select(e => e.Message));
        Assert.Throws<ZplException>(() => Write(doc));
    }

    [Fact]
    public void Druckeruhr_mit_Versatz()
    {
        var doc = new LabelDocument
        {
            Variables =
            [
                new DateTimeVariable { Name = "Heute", Format = "dd.MM.yyyy", PrinterClock = PrinterResourceUse.Always },
                new DateTimeVariable { Name = "MHD", Format = "dd.MM.yy HH:mm", OffsetDays = 30, OffsetHours = 1, PrinterClock = PrinterResourceUse.IfSupported },
            ],
        };
        doc.Items.Add(new TextItem { Id = "t0000001", X = 5, Y = 5, Content = "Datum {Heute}", FontHeightMm = 4 });
        doc.Items.Add(new TextItem { Id = "t0000002", X = 5, Y = 15, Content = "MHD 100% {MHD}", FontHeightMm = 4 });
        var zpl = Write(doc, quantity: 1);
        GoldenFiles.AssertMatches("b8_printer_clock", zpl);
        Assert.Contains("^FC%,{,#\n^FH\\\n^FDDatum %d.%m.%Y^FS", zpl, StringComparison.Ordinal);
        Assert.Contains("^SO2,0,30,0,1,0,0\n^FC{,#,&\n^FH\\\n^FDMHD 100% #d.#m.#y #H:#M^FS", zpl, StringComparison.Ordinal);
    }

    [Fact]
    public void Druckeruhr_kann_nicht_jedes_Format()
    {
        var doc = Doc(new DateTimeVariable { Name = "D", Format = "d.M.yy", PrinterClock = PrinterResourceUse.Always }, "{D}");
        var ex = Assert.Throws<ZplException>(() => Write(doc, 1));
        Assert.Contains(ex.Errors, e => e.Message.StartsWith("Datum „D“ kann die Druckeruhr nicht verwenden: Die Druckeruhr kann das Format „d.M.yy“ nicht", StringComparison.Ordinal));
        // Falls unterstützt: der Rechner schreibt das Datum
        ((DateTimeVariable)doc.Variables[0]).PrinterClock = PrinterResourceUse.IfSupported;
        Assert.Contains("^FD28.11.26^FS", Write(doc, 1), StringComparison.Ordinal);
    }

    [Fact]
    public void Ohne_Druckerressourcen_rechnet_immer_der_Rechner()
    {
        var doc = Doc(new CounterVariable { Name = "Nr", PrinterCounter = PrinterResourceUse.Always }, "{Nr}");
        var engine = new LabelDataEngine(doc, new Dictionary<string, string>(), new Dictionary<string, long>(), Clock,
            new DataContext { Options = new DataEngineOptions { PrinterResources = false } });
        Assert.Empty(engine.Validate(3));
        Assert.True(engine.DependsOnIndex);
        Assert.Empty(engine.Resolve(0).PrinterFields);
    }
}
