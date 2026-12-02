// SPDX-License-Identifier: MIT
using System.Globalization;
using Plakette.Core.Data;
using Plakette.Core.Model;
using Plakette.Core.Printing;
using Plakette.Core.Printing.Languages;
using Plakette.Core.Rendering;
using Plakette.Core.Resources;
using Plakette.Core.Zpl;
using Plakette.Tests.TestSupport;

namespace Plakette.Tests.Printing.Languages.BrotherPt;

/// <summary>
/// Spezifikation 0.3 §7 C14 Abnahme 2: was Brother P-touch nicht druckt, ist ein Fehler mit Meldung aus
/// <c>PtRasterStrings</c> in fünf Sprachen – Band passt nicht, Inhalt im Rand, falsche Auflösung, Länge außerhalb der
/// Grenzen, dazu Materialart, Schwärzung, Geschwindigkeit und Schnittarten. Nie still abgeschnitten oder weggelassen.
/// </summary>
public sealed class BrotherPtErrorTests
{
    private static readonly IClock Clock = new FixedClock(new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.FromHours(1)));

    private static readonly string[] s_cultures = ["en", "de", "es", "fr", "zh-Hans"];

    private static LabelDocument Label(Action<LabelSetup>? change = null)
    {
        var doc = C14Documents.Pt(50, 12);
        change?.Invoke(doc.Setup);
        return doc;
    }

    private static ZplException Fails(LabelDocument doc) =>
        Assert.Throws<ZplException>(() => PrinterLanguages.WriteJob(
            new PrintJob(doc, 1, 1, new Dictionary<string, string>(), new Dictionary<string, long>()), Clock, PrinterLanguage.BrotherPt));

    /// <summary>Führt <paramref name="test"/> in jeder der fünf Sprachen der Oberfläche aus.</summary>
    private static void InEveryLanguage(Action<string> test)
    {
        var previous = CultureInfo.CurrentUICulture;
        var previousCulture = CultureInfo.CurrentCulture;
        try
        {
            foreach (var name in s_cultures)
            {
                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(name);
                CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(name);
                test(name);
            }
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
            CultureInfo.CurrentCulture = previousCulture;
        }
    }

    private static string F(string pattern, params object[] args) => string.Format(CultureInfo.CurrentCulture, pattern, args);

    private static string Mm(double value) => value.ToString("0.#", CultureInfo.CurrentCulture);

    public static TheoryData<string, string> SettingErrors() => new()
    {
        { "tape", "setup.heightMm" },
        { "tape7", "setup.heightMm" },
        { "dpi", "setup.dpi" },
        { "short", "setup.widthMm" },
        { "long", "setup.widthMm" },
        { "gap", "setup.media" },
        { "blackmark", "setup.media" },
        { "darkness", "setup.darkness" },
        { "speed", "setup.speedIps" },
        { "cutcount", "setup.cutter.count" },
        { "cutmode", "setup.cutter.mode" },
        { "cutcondition", "setup.cutter.condition" },
    };

    private static LabelDocument SettingCase(string name) => name switch
    {
        // 15 mm ist kein Band (12 ± 0,3 und 18 ± 0,3 nicht)
        "tape" => Label(s => s.HeightMm = 15),
        // 7 mm liegt neben dem 6-mm-Band
        "tape7" => Label(s => s.HeightMm = 7),
        // 180 dpi gibt es als Auflösung eines Etiketts nicht (nur über Code, an der Normalisierung vorbei)
        "dpi" => Label(s => s.Dpi = 180),
        "short" => Label(s => s.WidthMm = 4.4),
        "long" => Label(s => s.WidthMm = 450),
        "gap" => Label(s => s.Media = MediaType.Gap),
        "blackmark" => Label(s => s.Media = MediaType.BlackMark),
        "darkness" => Label(s => s.Darkness = 20),
        "speed" => Label(s => s.SpeedIps = 2),
        "cutcount" => Label(s => s.Cutter = new CutterSettings { Mode = CutMode.EveryN, Count = 2 }),
        "cutmode" => WithVariable(Label(s => s.Cutter = new CutterSettings { Mode = CutMode.OnVariableChange, VariableName = "x" })),
        "cutcondition" => WithVariable(Label(s => s.Cutter = new CutterSettings
        {
            Mode = CutMode.EndOfJob,
            Condition = new LabelCondition { Left = "{x}", Right = "1" },
        })),
        _ => throw new ArgumentOutOfRangeException(nameof(name)),
    };

    /// <summary>Mit einem Zähler „x“, auf den sich Schnittart und Bedingung beziehen (die Daten sind gültig).</summary>
    private static LabelDocument WithVariable(LabelDocument doc)
    {
        doc.Variables.Add(new CounterVariable { Name = "x", Start = 1 });
        return doc;
    }

    private static string Reason(string name, LabelSetup setup) => name switch
    {
        "tape" or "tape7" => F(PtRasterStrings.PtRaster_Reason_Tape, Mm(setup.HeightMm), string.Join(", ", BrotherPtMedia.Offered.Select(t => t.DisplayName))),
        "dpi" => F(PtRasterStrings.PtRaster_Reason_Dpi, 180, 180, "203, 300, 600"),
        "short" or "long" => F(PtRasterStrings.PtRaster_Reason_Length, Mm(5), Mm(400), Mm(setup.WidthMm)),
        "gap" or "blackmark" => PtRasterStrings.PtRaster_Reason_Media,
        "darkness" => PtRasterStrings.PtRaster_Reason_Darkness,
        "speed" => PtRasterStrings.PtRaster_Reason_Speed,
        "cutcount" => F(PtRasterStrings.PtRaster_Reason_CutCount, 2),
        "cutmode" => PtRasterStrings.PtRaster_Reason_CutMode,
        "cutcondition" => PtRasterStrings.PtRaster_Reason_CutCondition,
        _ => throw new ArgumentOutOfRangeException(nameof(name)),
    };

    [Theory]
    [MemberData(nameof(SettingErrors))]
    public void Einstellung_die_Brother_PT_nicht_druckt_ist_ein_Fehler_in_fuenf_Sprachen(string name, string path)
    {
        var messages = new List<string>();
        InEveryLanguage(_ =>
        {
            var doc = SettingCase(name);
            var expected = F(PtRasterStrings.PtRaster_Error_Setting, path, Reason(name, doc.Setup));
            var error = Fails(doc);
            Assert.Contains(error.Errors, e => e.Message == expected);
            messages.Add(expected);
            // Dieselbe Prüfung meldet den Pfad in PrintSupport (Druckprüfung, Vorschau) und auf der Seite Drucken
            Assert.Contains(path, PrintSupport.Unsupported(doc, PrinterLanguage.BrotherPt));
            Assert.Contains(BrotherPtPreview.Check(doc, ResolvedLabel.Empty, PrinterLanguage.BrotherPt), e => e.Message == expected);
        });
        Assert.Equal(5, messages.Distinct().Count());
    }

    [Theory]
    // links im Vorschub (2 mm), oben im Breitenversatz (0,98 mm), unten, rechts im Vorschub
    [InlineData(0.5, 5)]
    [InlineData(10, 0.3)]
    [InlineData(10, 11.4)]
    [InlineData(48.5, 5)]
    public void Inhalt_im_nicht_druckbaren_Rand_ist_ein_Fehler_in_fuenf_Sprachen(double x, double y)
    {
        var messages = new List<string>();
        InEveryLanguage(_ =>
        {
            var doc = Label();
            doc.Items.Add(new RectangleItem { Id = "rand", X = x, Y = y, WidthMm = 0.4, HeightMm = 0.4, OutlineStyle = LineStyle.None, FillStyle = FillStyle.Solid });
            var error = Assert.Single(Fails(doc).Errors);
            var pattern = PtRasterStrings.PtRaster_Error_Margin;
            Assert.StartsWith(pattern[..pattern.IndexOf("{0}", StringComparison.Ordinal)], error.Message, StringComparison.Ordinal);
            // Druckbereich in Koordinaten des Etiketts: entlang 2 … 48 mm (354 Punkte − 14), quer 7 … 77 Punkte
            Assert.Contains(Mm(340 * 25.4 / 180), error.Message, StringComparison.Ordinal);
            Assert.Contains(BrotherPtMedia.All.Single(t => t.NominalMm == 12).DisplayName, error.Message, StringComparison.Ordinal);
            messages.Add(error.Message);
        });
        Assert.Equal(5, messages.Distinct().Count());
    }

    [Fact]
    public void Verschiebung_vom_Etikett_nennt_die_Verschiebung()
    {
        var doc = Label(s => s.OffsetYMm = 12);
        var error = Assert.Single(Fails(doc).Errors);
        var pattern = PtRasterStrings.PtRaster_Error_OffsetOutside;
        Assert.StartsWith(pattern[..pattern.IndexOf("{", StringComparison.Ordinal)], error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Gueltige_Einrichtungen_ohne_Befund()
    {
        foreach (var tape in BrotherPtMedia.Offered)
        {
            Assert.Empty(BrotherPtMedia.Problems(C14Documents.Pt(50, tape.NominalMm).Setup));
            // Auch die Breite laut Tabelle (z. B. 11,9 mm) passt
            Assert.Same(tape, BrotherPtMedia.Find(tape.WidthMm));
        }
        foreach (var dpi in new[] { 203, 300, 600 }) Assert.Empty(BrotherPtMedia.Problems(C14Documents.Pt(50, 12, dpi).Setup));
        Assert.Empty(BrotherPtMedia.Problems(Label(s => s.Cutter = new CutterSettings { Mode = CutMode.EveryN, Count = 1 }).Setup));
        Assert.Empty(BrotherPtMedia.Problems(Label(s => s.Cutter = new CutterSettings { Mode = CutMode.EndOfJob }).Setup));
        Assert.Empty(BrotherPtMedia.Problems(Label(s => s.WidthMm = 5).Setup));
        Assert.Empty(BrotherPtMedia.Problems(Label(s => s.WidthMm = 400).Setup));
        // Das 3,5-mm-Band steht in der Tabelle, wird aber nicht angeboten (Etiketten mindestens 5 mm hoch)
        Assert.DoesNotContain(BrotherPtMedia.Offered, t => t.NominalMm < LabelSetup.MinHeightMm);
        Assert.Equal(6, BrotherPtMedia.All.Count);
    }

    [Fact]
    public void Druckmodus_ist_noch_nicht_gedruckt()
    {
        var doc = Label(s => s.PrintMode = PrintMode.Cutter);
        Assert.Contains("setup.printMode", PrintSupport.Unsupported(doc, PrinterLanguage.BrotherPt));
        Fails(doc);
    }
}
