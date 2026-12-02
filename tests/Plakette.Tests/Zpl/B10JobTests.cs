// SPDX-License-Identifier: MIT
using System.Text.RegularExpressions;
using Plakette.Core.Data;
using Plakette.Core.Model;
using Plakette.Core.Printing;
using Plakette.Core.Printing.Jobs;
using Plakette.Core.Zpl;

namespace Plakette.Tests.Zpl;

/// <summary>B10: Aufträge – Druckmodus, Schneidwerk, eigene ZPL, mehrbahnig, Bogen, Sätze, Stapel, Rückseite, variable Länge.</summary>
public sealed class B10JobTests
{
    private static readonly IClock Clock = new FixedClock(new DateTimeOffset(2026, 11, 28, 10, 0, 0, TimeSpan.FromHours(1)));

    private static LabelDocument Doc(params LabelItem[] items)
    {
        var doc = new LabelDocument { Items = [.. items] };
        doc.Setup.WidthMm = 40;
        doc.Setup.HeightMm = 20;
        return doc;
    }

    private static TextItem Text(string content, double x = 2, double y = 2, string id = "t") =>
        new() { Id = id, Content = content, X = x, Y = y, FontHeightMm = 3 };

    private static string Job(LabelDocument doc, int quantity = 1, int copies = 1, JobSettings? settings = null,
        IReadOnlyDictionary<string, string>? prompts = null) =>
        ZplWriter.WriteJob(new PrintJob(doc, quantity, copies, prompts ?? new Dictionary<string, string>(), new Dictionary<string, long>()) { Settings = settings }, Clock);

    private static int Count(string text, string part) => Regex.Matches(text, Regex.Escape(part)).Count;

    private static IEnumerable<string> Lines(string zpl, string prefix) => zpl.Split('\n').Where(l => l.StartsWith(prefix, StringComparison.Ordinal));

    // ================= Druckmodus und Korrekturen =================

    [Theory]
    [InlineData(PrintMode.TearOff, "^MMT")]
    [InlineData(PrintMode.PeelOff, "^MMP")]
    [InlineData(PrintMode.Cutter, "^MMC")]
    [InlineData(PrintMode.DelayedCut, "^MMD")]
    [InlineData(PrintMode.Rewind, "^MMR")]
    [InlineData(PrintMode.Applicator, "^MMA")]
    [InlineData(PrintMode.Kiosk, "^MMK")]
    public void Druckmodus_wird_als_MM_gesendet(PrintMode mode, string command)
    {
        var doc = Doc(Text("A"));
        doc.Setup.PrintMode = mode;
        var zpl = Job(doc);
        Assert.Contains(command + "\n", zpl, StringComparison.Ordinal);
        Assert.True(zpl.IndexOf(command, StringComparison.Ordinal) < zpl.IndexOf("^FO", StringComparison.Ordinal));
    }

    [Fact]
    public void Ohne_neue_Einstellungen_bleibt_das_ZPL_wie_bisher()
    {
        var zpl = Job(Doc(Text("A")), 3, 2);
        Assert.DoesNotContain("^MM", zpl, StringComparison.Ordinal);
        Assert.DoesNotContain("^LT", zpl, StringComparison.Ordinal);
        Assert.DoesNotContain("^XB", zpl, StringComparison.Ordinal);
        Assert.Contains("^PQ6,0,1,Y\n^XZ\n", zpl, StringComparison.Ordinal);
        Assert.Equal(1, Count(zpl, "^XA"));
    }

    [Fact]
    public void Druckkorrektur_wird_als_LT_und_LS_gesendet_ausserhalb_ein_Fehler()
    {
        var doc = Doc(Text("A"));
        doc.Setup.TopShiftMm = -2;
        doc.Setup.LeftShiftMm = 1.5;
        var zpl = Job(doc);
        Assert.Contains("^LT-16\n", zpl, StringComparison.Ordinal);
        Assert.Contains("^LS12\n", zpl, StringComparison.Ordinal);
        doc.Setup.Dpi = 600;
        doc.Setup.TopShiftMm = 10;
        var ex = Assert.Throws<ZplException>(() => Job(doc));
        Assert.Contains("Druckkorrektur", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Einstellungen_nur_fuer_diesen_Auftrag_aendern_das_Etikett_nicht()
    {
        var doc = Doc(Text("A"));
        doc.Setup.Darkness = 10;
        var overrides = new PrinterOverrides { Darkness = 20, SpeedIps = 6, PrintMode = PrintMode.PeelOff, Media = MediaType.Continuous };
        var copy = JobPreparation.ApplyOverrides(doc, overrides);
        var zpl = Job(copy);
        Assert.StartsWith("~SD20\n", zpl, StringComparison.Ordinal);
        Assert.Contains("^PR6\n", zpl, StringComparison.Ordinal);
        Assert.Contains("^MMP\n", zpl, StringComparison.Ordinal);
        Assert.Contains("^MNN\n", zpl, StringComparison.Ordinal);
        Assert.Equal(10, doc.Setup.Darkness);
        Assert.Same(doc, JobPreparation.ApplyOverrides(doc, null));
    }

    [Fact]
    public void Gespeicherte_Druckereinstellungen_uebergehen_laesst_sie_weg()
    {
        var doc = Doc(Text("A"));
        doc.Setup.Darkness = 10;
        doc.Setup.SpeedIps = 4;
        doc.Setup.PrintMode = PrintMode.Rewind;
        doc.Setup.Printer = new PrinterBinding { IgnoreStoredSettings = true };
        var zpl = Job(JobPreparation.ApplyOverrides(doc, null));
        Assert.DoesNotContain("~SD", zpl, StringComparison.Ordinal);
        Assert.DoesNotContain("^PR", zpl, StringComparison.Ordinal);
        Assert.DoesNotContain("^MM", zpl, StringComparison.Ordinal);
    }

    // ================= Eigene ZPL =================

    [Fact]
    public void Golden_eigene_ZPL_vor_und_nach_dem_Etikett_je_Feld_und_je_Variable()
    {
        var doc = Doc(Text("Nr {N}"), new RectangleItem { Id = "r", X = 1, Y = 10, WidthMm = 5, HeightMm = 3, Filled = true, FieldZpl = new CustomCode { Code = "^FX Feld" } });
        doc.Variables.Add(new PromptVariable { Name = "N", DefaultValue = "7", ZplBefore = new CustomCode { Code = "^FX vor N" }, ZplAfter = new CustomCode { Code = "^FX nach N\r\n" } });
        doc.Setup.ZplBefore = new CustomCode { Code = "^MD5" };
        doc.Setup.ZplAfter = new CustomCode { Code = "^FX Ende" };
        var zpl = Job(doc);
        GoldenFiles.AssertMatches("b10_custom_zpl", zpl);
        Assert.True(zpl.IndexOf("^MD5", StringComparison.Ordinal) < zpl.IndexOf("^FO", StringComparison.Ordinal));
        Assert.True(zpl.IndexOf("^FX Ende", StringComparison.Ordinal) < zpl.IndexOf("^PQ", StringComparison.Ordinal));
        Assert.Contains("^FX vor N\n^FO", zpl, StringComparison.Ordinal);
        Assert.DoesNotContain("\r", zpl, StringComparison.Ordinal);
        // Ausgeschaltet bleibt der Text erhalten, wird aber nicht gesendet
        doc.Setup.ZplBefore.Enabled = false;
        Assert.DoesNotContain("^MD5", Job(doc), StringComparison.Ordinal);
    }

    [Fact]
    public void Eigene_Befehle_ergeben_einen_Fingerabdruck_der_sich_mit_dem_Befehl_aendert()
    {
        var doc = Doc(Text("A"));
        Assert.Null(JobPreparation.CustomCodeFingerprint(doc));
        doc.Setup.ZplAfter = new CustomCode { Code = "^FX a" };
        var first = JobPreparation.CustomCodeFingerprint(doc);
        Assert.NotNull(first);
        doc.Setup.ZplAfter.Code = "^FX b";
        Assert.NotEqual(first, JobPreparation.CustomCodeFingerprint(doc));
        Assert.Single(JobPreparation.CustomCodes(doc));
    }

    // ================= Mehrbahnig und Bogen =================

    [Fact]
    public void Golden_drei_Etiketten_nebeneinander_mit_uebersprungenen_Plaetzen()
    {
        var doc = Doc(Text("Nr {N}"));
        doc.Variables.Add(new CounterVariable { Name = "N", Start = 1 });
        doc.Setup.Layout = new PageLayoutSettings { Columns = 3, HorizontalGapMm = 2, MarginLeftMm = 1 };
        var zpl = Job(doc, 5, 1, new JobSettings { SkippedLabels = 1 });
        GoldenFiles.AssertMatches("b10_columns", zpl);
        // 1 leer + 5 Etiketten = zwei Reihen
        Assert.Equal(2, Count(zpl, "^XA"));
        Assert.Contains($"^PW{Units.ToDots(1 + 3 * 40 + 2 * 2, 203)}\n", zpl, StringComparison.Ordinal);
        var origins = Lines(zpl, "^LH").Skip(1).ToList();
        Assert.Equal($"^LH{Units.ToDots(1 + 42, 203)},0", origins[0]);
        Assert.Equal(["Nr 1", "Nr 2", "Nr 3", "Nr 4", "Nr 5"], Lines(zpl, "^FDNr").Select(l => l[3..^3]));
    }

    [Theory]
    [InlineData(203)]
    [InlineData(300)]
    [InlineData(600)]
    public void PW_reicht_bis_zum_rechten_Rand_der_letzten_Spalte(int dpi)
    {
        // ZPL-014: Ursprung und Breite der letzten Spalte werden einzeln gerundet; ^PW darf sie nie abschneiden
        for (double width = 20.01; width < 21; width += 0.037)
        {
            for (double gap = 0; gap < 2; gap += 0.29)
            {
                var setup = new LabelSetup { WidthMm = width, Layout = new PageLayoutSettings { Columns = 3, HorizontalGapMm = gap, MarginLeftMm = 0.7 } };
                var geometry = JobGeometry.For(setup);
                int right = Units.ToDots(geometry.CellOrigin(2, 0).X, dpi) + Units.ToDots(width, dpi);
                Assert.True(geometry.PageWidthDots(dpi) >= right, $"{width} {gap}");
                Assert.True(geometry.PageWidthDots(dpi) <= Units.ToDots(geometry.PageWidthMm, dpi) + 1);
            }
        }
    }

    [Fact]
    public void Fuellreihenfolge_senkrecht_von_unten_rechts()
    {
        var geometry = JobGeometry.For(new LabelSetup { Layout = new PageLayoutSettings { Columns = 2, Rows = 3, Order = LayoutOrder.Vertical, StartCorner = LayoutCorner.BottomRight } });
        Assert.Equal((1, 2), geometry.Place(0));
        Assert.Equal((1, 1), geometry.Place(1));
        Assert.Equal((0, 2), geometry.Place(3));
        Assert.Equal(6, geometry.CellsPerPage);
        Assert.Equal(2, geometry.CellsPerFormat);
    }

    [Fact]
    public void Bogen_ist_ein_Format_je_Seite_mit_Papiergroesse()
    {
        var doc = Doc(Text("A"));
        doc.Setup.Layout = new PageLayoutSettings { Columns = 2, Rows = 2, HorizontalGapMm = 5, VerticalGapMm = 5, MarginLeftMm = 10, MarginTopMm = 10 };
        doc.Setup.Paper = new PaperSettings { Kind = PaperKind.Sheet, FormatName = "A5", WidthMm = 148, HeightMm = 210 };
        var zpl = Job(doc, 6);
        Assert.Contains($"^PW{Units.ToDots(148, 203)}\n^LL{Units.ToDots(210, 203)}\n", zpl, StringComparison.Ordinal);
        // 6 gleiche Etiketten: eine volle Seite (×1) und eine halbe
        Assert.Equal(2, Count(zpl, "^XA"));
        Assert.Equal(6, Count(zpl, "^FDA^FS"));
        Assert.Contains($"^LH{Units.ToDots(10 + 45, 203)},{Units.ToDots(10 + 25, 203)}\n", zpl, StringComparison.Ordinal);
    }

    [Fact]
    public void Layout_das_nicht_auf_das_Blatt_passt_ist_ein_Fehler()
    {
        var doc = Doc(Text("A"));
        doc.Setup.Layout = new PageLayoutSettings { Columns = 4 };
        doc.Setup.Paper = new PaperSettings { Kind = PaperKind.Sheet, WidthMm = 100, HeightMm = 100 };
        var ex = Assert.Throws<ZplException>(() => Job(doc));
        Assert.Contains("passen nicht auf das Blatt", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Menge_aus_Seiten_fuellt_die_Plaetze()
    {
        var doc = Doc(Text("A"));
        doc.Setup.Layout = new PageLayoutSettings { Columns = 3, Rows = 4 };
        var engine = new LabelDataEngine(doc, new Dictionary<string, string>(), new Dictionary<string, long>(), Clock);
        var result = JobPreparation.ResolveQuantity(doc, new JobSettings { Mode = QuantityMode.Pages, Pages = 2, SkippedLabels = 2 }, 1, 2, null, engine);
        Assert.Equal((11, QuantitySource.Pages), (result.Quantity, result.Source));
    }

    // ================= Kopien, Sätze, Reihenfolge =================

    [Fact]
    public void Saetze_wiederholen_die_ganze_Folge()
    {
        var doc = Doc(Text("{N}"));
        doc.Variables.Add(new CounterVariable { Name = "N", Start = 1 });
        var zpl = Job(doc, 2, 2, new JobSettings { Sets = 2 });
        Assert.Equal(["1", "2", "1", "2"], Lines(zpl, "^FD").Select(l => l[3..^3]));
        Assert.Equal(4, Count(zpl, "^PQ2,0,1,Y"));
    }

    [Fact]
    public void Saetze_ohne_Zaehler_ergeben_eine_Menge()
    {
        var zpl = Job(Doc(Text("A")), 2, 3, new JobSettings { Sets = 4 });
        Assert.Contains("^PQ24,0,1,Y", zpl, StringComparison.Ordinal);
        Assert.Equal(1, Count(zpl, "^XA"));
    }

    [Fact]
    public void Umgekehrte_Reihenfolge()
    {
        var doc = Doc(Text("{N}"));
        doc.Variables.Add(new CounterVariable { Name = "N", Start = 1 });
        doc.Setup.Print.ReverseOrder = true;
        Assert.Equal(["3", "2", "1"], Lines(Job(doc, 3), "^FD").Select(l => l[3..^3]));
    }

    [Fact]
    public void Gleiche_Etiketten_einzeln_senden_wenn_ausgeschaltet()
    {
        var doc = Doc(Text("A"));
        doc.Setup.Print.SendIdenticalAsCopies = false;
        var zpl = Job(doc, 1, 3);
        Assert.Equal(3, Count(zpl, "^PQ1,0,1,Y"));
    }

    // ================= Schneidwerk und Pause =================

    [Fact]
    public void Schnitt_am_Ende_des_Auftrags()
    {
        var doc = Doc(Text("A"));
        doc.Setup.Cutter = new CutterSettings();
        var zpl = Job(doc, 4);
        Assert.Contains("^MMC\n", zpl, StringComparison.Ordinal);
        // Eine Gruppe aus allen vier: geschnitten wird nach dem letzten
        Assert.Contains("^PQ4,4,1,Y", zpl, StringComparison.Ordinal);
        Assert.Equal(0, Count(zpl, "^XB"));
        // Mit Zähler ein Format je Etikett: ohne Schnitt dazwischen unterdrückt ^XB das Schneiden
        doc.Variables.Add(new CounterVariable { Name = "N" });
        doc.Items.Add(Text("{N}", 2, 10, "n"));
        var each = Job(doc, 3);
        Assert.Equal(2, Count(each, "^XB"));
        Assert.EndsWith("^PQ1,1,1,Y\n^XZ\n", each, StringComparison.Ordinal);
    }

    [Fact]
    public void Golden_Schnitt_nach_je_zwei_Etiketten()
    {
        var doc = Doc(Text("A"));
        doc.Setup.Cutter = new CutterSettings { Mode = CutMode.EveryN, Count = 2 };
        var zpl = Job(doc, 5);
        GoldenFiles.AssertMatches("b10_cut_every", zpl);
        Assert.Contains("^PQ4,2,1,Y", zpl, StringComparison.Ordinal);
        Assert.Contains("^PQ1,1,1,Y", zpl, StringComparison.Ordinal);
    }

    [Fact]
    public void Schnitt_bei_Wertwechsel_und_nach_Menge_aus_Variable()
    {
        var doc = Doc(Text("{N}"));
        doc.Variables.Add(new CounterVariable { Name = "N", Start = 1, RepeatEach = 2 });
        doc.Setup.Cutter = new CutterSettings { Mode = CutMode.OnVariableChange, VariableName = "N" };
        var zpl = Job(doc, 4);
        Assert.Equal(["^PQ2,2,1,Y", "^PQ2,2,1,Y"], Lines(zpl, "^PQ"));

        var quantity = Doc(Text("A {M}"));
        quantity.Variables.Add(new PromptVariable { Name = "M", DefaultValue = "3" });
        quantity.Setup.Cutter = new CutterSettings { Mode = CutMode.VariableQuantity, VariableName = "M", CutAfterLast = false };
        quantity.Variables.Add(new CounterVariable { Name = "Z" });
        quantity.Items.Add(Text("{Z}", 2, 10, "z"));
        var lines = Lines(Job(quantity, 7), "^PQ").ToList();
        // Schnitte nach dem 3. und 6. Etikett, das 7. ohne Schnitt
        Assert.Equal(7, lines.Count);
        Assert.Equal(2, lines.Count(l => l == "^PQ1,1,1,Y"));
    }

    [Fact]
    public void Schnitt_mit_Bedingung_nur_wo_sie_erfuellt_ist()
    {
        var doc = Doc(Text("{N}"));
        doc.Variables.Add(new CounterVariable { Name = "N", Start = 1 });
        doc.Setup.Cutter = new CutterSettings { Mode = CutMode.EveryN, Count = 1, CutAfterLast = false, Condition = new LabelCondition { Left = "{N}", Right = "2" } };
        var lines = Lines(Job(doc, 3), "^PQ").ToList();
        Assert.Equal(["^PQ1,0,1,Y", "^PQ1,1,1,Y", "^PQ1,0,1,Y"], lines);
    }

    [Fact]
    public void Pause_nach_je_drei_Etiketten_und_nicht_zusammen_mit_Schneiden()
    {
        var doc = Doc(Text("A"));
        doc.Setup.Print.PauseEvery = 3;
        var zpl = Job(doc, 6);
        Assert.Contains("^PQ6,3,1,N", zpl, StringComparison.Ordinal);
        doc.Setup.Cutter = new CutterSettings();
        Assert.Throws<ZplException>(() => Job(doc, 6));
    }

    [Fact]
    public void Schneidwerk_mit_unpassendem_Druckmodus_ist_ein_Fehler()
    {
        var doc = Doc(Text("A"));
        doc.Setup.Cutter = new CutterSettings();
        doc.Setup.PrintMode = PrintMode.PeelOff;
        Assert.Throws<ZplException>(() => Job(doc));
        doc.Setup.PrintMode = PrintMode.DelayedCut;
        Assert.Contains("^MMD\n", Job(doc), StringComparison.Ordinal);
    }

    // ================= Stapel, Rückseite, variable Länge =================

    [Fact]
    public void Golden_Stapel_mit_Kopf_und_Fuss()
    {
        var doc = Doc(Text("{N}"));
        doc.Variables.Add(new CounterVariable { Name = "N", Start = 1 });
        doc.PrimaryLabel.Pages.Add(new LabelPage { Id = "k", Role = PageRole.Header, Items = [Text("Kopf {N}", id: "kt")] });
        doc.PrimaryLabel.Pages.Add(new LabelPage { Id = "f", Role = PageRole.Footer, Items = [Text("Fuss {N}", id: "ft")] });
        doc.Setup.Print.Batch = new BatchSettings { Mode = BatchMode.FixedCount, Count = 2 };
        var zpl = Job(doc, 3, 1, new JobSettings { SectionComments = true });
        GoldenFiles.AssertMatches("b10_batch", zpl);
        Assert.Equal(["Kopf 1", "1", "2", "Fuss 2", "Kopf 3", "3", "Fuss 3"], Lines(zpl, "^FD").Select(l => l[3..^3]));
        Assert.Contains("^FXHEADER^FS", zpl, StringComparison.Ordinal);
    }

    [Fact]
    public void Stapel_bei_Wertwechsel_mit_Bedingung()
    {
        var doc = Doc(Text("{N}"));
        doc.Variables.Add(new CounterVariable { Name = "N", Start = 1, RepeatEach = 2 });
        doc.PrimaryLabel.Pages.Add(new LabelPage { Id = "k", Role = PageRole.Header, Items = [Text("K{N}", id: "kt")] });
        doc.Setup.Print.Batch = new BatchSettings { Mode = BatchMode.OnVariableChange, VariableName = "N", Condition = new LabelCondition { Left = "{N}", Operator = ConditionOperator.NotEqual, Right = "2" } };
        var texts = Lines(Job(doc, 6), "^FD").Select(l => l[3..^3]).ToList();
        Assert.Equal(["K1", "1", "2", "K3", "3"], texts);
    }

    [Fact]
    public void Golden_Duplex_mit_gedrehter_Rueckseite()
    {
        var doc = Doc(Text("Vorne"));
        doc.PrimaryLabel.Pages.Add(new LabelPage { Id = "r", Side = PageSide.Back, Items = [Text("Hinten", id: "h")] });
        doc.Setup.Print.Duplex = DuplexMode.Duplex;
        doc.Setup.Print.RotateBack = true;
        var zpl = Job(doc, 2);
        GoldenFiles.AssertMatches("b10_duplex", zpl);
        Assert.Equal(["Vorne", "Hinten", "Vorne", "Hinten"], Lines(zpl, "^FD").Select(l => l[3..^3]));
        Assert.Equal(2, Count(zpl, "^POI"));
        doc.Setup.Print.Duplex = DuplexMode.BackOnly;
        Assert.Equal(["Hinten"], Lines(Job(doc), "^FD").Select(l => l[3..^3]));
    }

    [Fact]
    public void Rueckseite_ohne_Duplex_bricht_ab_statt_still_zu_fehlen()
    {
        var doc = Doc(Text("Vorne"));
        doc.PrimaryLabel.Pages.Add(new LabelPage { Id = "r", Side = PageSide.Back, Items = [Text("Hinten", id: "h")] });
        var ex = Assert.Throws<ZplException>(() => Job(doc));
        Assert.Contains("„pages“", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Golden_Beleg_mit_variabler_Laenge_Kopf_und_Fuss()
    {
        var doc = Doc(Text("Rumpf", 2, 5));
        doc.Setup.VariableLength = new VariableLengthSettings { BottomGapMm = 2, HeadOffsetMm = 1, TailOffsetMm = 1 };
        doc.PrimaryLabel.Pages.Add(new LabelPage { Id = "k", Role = PageRole.Header, HeightMm = 10, Items = [Text("Kopf", id: "kt")] });
        doc.PrimaryLabel.Pages.Add(new LabelPage { Id = "f", Role = PageRole.Footer, HeightMm = 8, Items = [Text("Fuss", id: "ft")] });
        var zpl = Job(doc);
        GoldenFiles.AssertMatches("b10_receipt", zpl);
        var ll = Lines(zpl, "^LL").Single();
        int length = int.Parse(ll[3..], System.Globalization.CultureInfo.InvariantCulture);
        Assert.InRange(length, Units.ToDots(1 + 10 + 8 + 1, 203), Units.ToDots(60, 203));
        doc.Setup.VariableLength.MaxHeightMm = 15;
        Assert.Throws<ZplException>(() => Job(doc));
    }

    // ================= Unbegrenzt =================

    [Fact]
    public void Unbegrenzt_ohne_Zaehler_wiederholt_der_Drucker_das_Etikett()
    {
        var zpl = Job(Doc(Text("A")), 1, 1, new JobSettings { Mode = QuantityMode.Unlimited });
        Assert.Contains($"^PQ{ZplWriter.MaxPrintQuantity},0,1,Y", zpl, StringComparison.Ordinal);
    }

    [Fact]
    public void Unbegrenzt_mit_Zaehler_bis_zur_Grenze_und_Datenbanken_werden_gekuerzt()
    {
        var doc = Doc(Text("{N}"));
        doc.Variables.Add(new CounterVariable { Name = "N", Start = 1, Maximum = "40" });
        var engine = new LabelDataEngine(doc, new Dictionary<string, string>(), new Dictionary<string, long>(), Clock);
        var unlimited = JobPreparation.ResolveQuantity(doc, new JobSettings { Mode = QuantityMode.Unlimited }, 1, 1, null, engine);
        Assert.Equal((40, QuantitySource.CounterLimit), (unlimited.Quantity, unlimited.Source));
        var records = JobPreparation.ResolveQuantity(doc, JobSettings.Default, 1, 1, 100, engine);
        Assert.Equal((40, QuantitySource.Database, true), (records.Quantity, records.Source, records.Shortened));
        Assert.NotEmpty(records.Note);
    }

    // ================= Druckerelemente =================

    [Fact]
    public void Variable_Inhalte_nur_in_Druckerelementen_wenn_verlangt()
    {
        var doc = Doc(new TextItem { Id = "g", Content = "{A}", Font = TextFont.Graphic, FontFamily = "DejaVu Sans", FontHeightMm = 3 });
        doc.Variables.Add(new PromptVariable { Name = "A", DefaultValue = "x" });
        Assert.Contains("^GFA", Job(doc), StringComparison.Ordinal);
        doc.Setup.Print.VariablesRequireElements = true;
        var ex = Assert.Throws<ZplException>(() => Job(doc));
        Assert.Equal("g", Assert.Single(ex.Errors).ItemId);
    }

    // ================= Andere Etiketten der Datei =================

    [Fact]
    public void Ein_anderes_Etikett_der_Datei_wird_gedruckt()
    {
        var doc = Doc(Text("Eins"));
        var second = new LabelDefinition { Id = "zwei" };
        second.MainPage.Items.Add(Text("Zwei"));
        doc.Labels.Add(second);
        var zpl = Job(JobPreparation.ForLabel(doc, 1));
        Assert.Contains("^FDZwei^FS", zpl, StringComparison.Ordinal);
        Assert.Throws<ArgumentOutOfRangeException>(() => JobPreparation.ForLabel(doc, 2));
    }
}
