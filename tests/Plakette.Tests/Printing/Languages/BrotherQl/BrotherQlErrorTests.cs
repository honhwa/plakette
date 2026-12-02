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

namespace Plakette.Tests.Printing.Languages.BrotherQl;

/// <summary>
/// Spezifikation 0.3 §7 C4 Abnahme 2: was Brother QL nicht druckt, ist ein Fehler mit Meldung aus <c>QlRasterStrings</c> in
/// fünf Sprachen – ungültiges Format, Inhalt im nicht druckbaren Rand, 203/600 dpi, Endlosband unter 12,7 mm, Schnitt alle
/// 256, Schwärzung, Geschwindigkeit, Schwarzmarke, unbekannte Materialart und Schnittarten. Nie still abgeschnitten oder
/// weggelassen.
/// </summary>
public sealed class BrotherQlErrorTests
{
    private static readonly IClock Clock = new FixedClock(new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.FromHours(1)));

    private static readonly string[] s_cultures = ["en", "de", "es", "fr", "zh-Hans"];

    private static LabelDocument Label(Action<LabelSetup>? change = null)
    {
        var doc = C4Documents.Ql(62, 29, MediaType.Continuous);
        change?.Invoke(doc.Setup);
        return doc;
    }

    private static ZplException Fails(LabelDocument doc) =>
        Assert.Throws<ZplException>(() => PrinterLanguages.WriteJob(
            new PrintJob(doc, 1, 1, new Dictionary<string, string>(), new Dictionary<string, long>()), Clock, PrinterLanguage.BrotherQl));

    /// <summary>Führt <paramref name="test"/> in jeder der fünf Sprachen der Oberfläche aus.</summary>
    private static void InEveryLanguage(Action<string> test)
    {
        var previous = CultureInfo.CurrentUICulture;
        try
        {
            foreach (var name in s_cultures)
            {
                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(name);
                test(name);
            }
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }

    private static string F(string pattern, params object[] args) => string.Format(CultureInfo.CurrentCulture, pattern, args);

    public static TheoryData<string, string> SettingErrors() => new()
    {
        { "dpi203", "setup.dpi" },
        { "dpi600", "setup.dpi" },
        { "format", "setup.heightMm" },
        { "width", "setup.widthMm" },
        { "short", "setup.heightMm" },
        { "cut256", "setup.cutter.count" },
        { "darkness", "setup.darkness" },
        { "speed", "setup.speedIps" },
        { "blackmark", "setup.media" },
        // Eine Materialart, die es nicht gibt (nur über Code, an der Normalisierung vorbei): keine rohe .NET-Ausnahme
        { "unknownmedia", "setup.media" },
        { "cutmode", "setup.cutter.mode" },
        { "cutcondition", "setup.cutter.condition" },
    };

    private static LabelDocument SettingCase(string name) => name switch
    {
        "dpi203" => Label(s => s.Dpi = 203),
        "dpi600" => Label(s => s.Dpi = 600),
        "format" => Label(s => { s.Media = MediaType.Gap; s.HeightMm = 45; }),
        "width" => Label(s => s.WidthMm = 45),
        "short" => Label(s => s.HeightMm = 12.5),
        "cut256" => Label(s => s.Cutter = new CutterSettings { Mode = CutMode.EveryN, Count = 256 }),
        "darkness" => Label(s => s.Darkness = 20),
        "speed" => Label(s => s.SpeedIps = 4),
        "blackmark" => Label(s => s.Media = MediaType.BlackMark),
        "unknownmedia" => Label(s => s.Media = (MediaType)7),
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

    /// <summary>Die erwartete Begründung in der aktuellen Sprache.</summary>
    private static string Reason(string name, LabelSetup setup) => name switch
    {
        "dpi203" or "dpi600" => F(QlRasterStrings.QlRaster_Reason_Dpi, 300, setup.Dpi),
        // Nur die gestanzten 62-mm-Etiketten (die Breite passt), nicht alle 22 Medien
        "format" => F(QlRasterStrings.QlRaster_Reason_Format, BrotherQlMedia.Mm(62), BrotherQlMedia.Mm(45), QlRasterStrings.QlRaster_Kind_DieCut,
            string.Join(", ", new[] { (62, 29), (62, 60), (62, 75), (62, 100) }.Select(m => F(QlRasterStrings.QlRaster_Media_DieCut, m.Item1, m.Item2)))),
        // Keine Breite passt: alle Endlosbänder, keine gestanzten Etiketten
        "width" => F(QlRasterStrings.QlRaster_Reason_Format, BrotherQlMedia.Mm(45), BrotherQlMedia.Mm(29), QlRasterStrings.QlRaster_Kind_Continuous,
            string.Join(", ", new[] { 12, 29, 38, 50, 54, 62 }.Select(w => F(QlRasterStrings.QlRaster_Media_Continuous, w)))),
        "short" => F(QlRasterStrings.QlRaster_Reason_Length, BrotherQlMedia.Mm(12.7), BrotherQlMedia.Mm(1000), BrotherQlMedia.Mm(12.5)),
        "cut256" => F(QlRasterStrings.QlRaster_Reason_CutCount, 255, 256),
        "darkness" => QlRasterStrings.QlRaster_Reason_Darkness,
        "speed" => QlRasterStrings.QlRaster_Reason_Speed,
        "blackmark" => QlRasterStrings.QlRaster_Reason_BlackMark,
        // Dieselbe Begründung wie bei ZPL
        "unknownmedia" => PrintStrings.Print_Zpl_MediaInvalid,
        "cutmode" => QlRasterStrings.QlRaster_Reason_CutMode,
        "cutcondition" => QlRasterStrings.QlRaster_Reason_CutCondition,
        _ => throw new ArgumentOutOfRangeException(nameof(name)),
    };

    [Theory]
    [MemberData(nameof(SettingErrors))]
    public void Einstellung_die_Brother_QL_nicht_druckt_ist_ein_Fehler_in_fuenf_Sprachen(string name, string path)
    {
        var messages = new Dictionary<string, string>();
        InEveryLanguage(culture =>
        {
            var doc = SettingCase(name);
            var ex = Fails(doc);
            string expected = F(QlRasterStrings.QlRaster_Error_Setting, path, Reason(name, doc.Setup));
            Assert.Contains(ex.Errors, e => e.Message == expected);
            messages[culture] = expected;
            // Dieselbe Stelle meldet die Prüfung der umgesetzten Einstellungen (Vorschauprüfung, Seite Drucken)
            Assert.Contains(path, PrintSupport.Unsupported(doc, PrinterLanguage.BrotherQl));
            // Dieselbe Meldung prüft die Seite Drucken ohne Druckdaten
            Assert.Contains(BrotherQlPreview.Check(doc, ResolvedLabel.Empty, PrinterLanguage.BrotherQl), e => e.Message == expected);
        });
        // Jede Sprache hat ihren eigenen Text (keine englische Kopie)
        Assert.Equal(s_cultures.Length, messages.Values.Distinct().Count());
    }

    [Fact]
    public void Inhalt_im_nicht_druckbaren_Rand_ist_ein_Fehler_in_fuenf_Sprachen()
    {
        var messages = new HashSet<string>();
        InEveryLanguage(_ =>
        {
            // Ein Rahmen ab 1 mm: links im Breitenversatz (1,5 mm) und oben im Vorschub (3 mm)
            var doc = Label();
            doc.Items.Add(new RectangleItem { Id = "rand", X = 1, Y = 1, WidthMm = 10, HeightMm = 5, OutlineStyle = LineStyle.None, FillStyle = FillStyle.Solid });
            var ex = Fails(doc);
            var message = Assert.Single(ex.Errors).Message;
            var pattern = QlRasterStrings.QlRaster_Error_Margin;
            Assert.StartsWith(pattern[..pattern.IndexOf("{0}", StringComparison.Ordinal)], message, StringComparison.Ordinal);
            var medium = BrotherQlMedia.Find(doc.Setup)!;
            Assert.Contains(medium.DisplayName, message, StringComparison.Ordinal);
            messages.Add(message);
        });
        Assert.Equal(s_cultures.Length, messages.Count);
    }

    [Theory]
    [InlineData(0.6, 10)]
    [InlineData(10, 0.6)]
    [InlineData(61, 10)]
    [InlineData(10, 27.5)]
    public void Jeder_Rand_wird_geprueft(double x, double y)
    {
        var doc = Label();
        doc.Items.Add(new RectangleItem { Id = "punkt", X = x, Y = y, WidthMm = 0.5, HeightMm = 0.5, OutlineStyle = LineStyle.None, FillStyle = FillStyle.Solid });
        var ex = Fails(doc);
        var pattern = QlRasterStrings.QlRaster_Error_Margin;
        Assert.StartsWith(pattern[..pattern.IndexOf("{0}", StringComparison.Ordinal)], Assert.Single(ex.Errors).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Formatfehler_nennt_nur_Medien_derselben_Art()
    {
        // Gestanzt in einer Breite, die es nicht gibt: alle gestanzten und runden Etiketten, kein Endlosband
        var offered = BrotherQlMedia.Offered(50, dieCut: true, out bool widthKnown);
        Assert.False(widthKnown);
        Assert.Equal(BrotherQlMedia.All.Count(m => m.DieCut), offered.Count);
        Assert.Contains(offered, m => m.Round);
        // Gestanzt 29 mm breit: nur 29 × 42 und 29 × 90
        offered = BrotherQlMedia.Offered(29, dieCut: true, out widthKnown);
        Assert.True(widthKnown);
        Assert.Equal([(29, 42), (29, 90)], offered.Select(m => (m.NominalWidthMm, m.NominalLengthMm)));
        // Die Meldung des Testetiketts aus 0.2 (50 × 25 mm gestanzt) bleibt kurz
        var doc = Label(s => { s.Media = MediaType.Gap; s.WidthMm = 50; s.HeightMm = 25; });
        var message = Assert.Single(Fails(doc).Errors).Message;
        Assert.DoesNotContain(F(QlRasterStrings.QlRaster_Media_Continuous, 62), message, StringComparison.Ordinal);
    }

    /// <summary>
    /// Die Stelle im Rand steht in Koordinaten des Etiketts wie im Designer, auch mit 180°-Drehung und Verschiebung
    /// (62 mm Endlosband, 29 mm lang: 732 × 343 Punkte, Druckbereich 18 … 714 quer und 35 … 308 entlang). Ein Punkt
    /// 0,5 × 0,5 mm (6 × 6 Punkte) bei <paramref name="x"/>/10 mm.
    /// </summary>
    [Theory]
    // Ohne Drehung: die erste schwarze Stelle ist die linke obere Ecke des Punkts
    [InlineData(false, 0, 0, 0.5, "0.5", "10", "1.5", "60.5", "3", "26.1")]
    // Mit Drehung: dieselbe Stelle links, nicht rechts (geprüft wird im Etikett, also wieder die linke obere Ecke)
    [InlineData(true, 0, 0, 0.5, "0.5", "10", "1.5", "60.5", "3", "26.1")]
    // Verschiebung 1 mm nach rechts und 0,5 mm nach unten: der Druckbereich liegt im Etikett um so viel weiter links und oben
    [InlineData(false, 1, 0.5, 60, "60", "10", "0.5", "59.4", "2.5", "25.6")]
    [InlineData(true, 1, 0.5, 60, "60", "10", "0.5", "59.4", "2.5", "25.6")]
    // Verschiebung 2 mm nach rechts schiebt den Punkt bei 60,3 mm ganz über den rechten Rand des Etiketts: trotzdem ein
    // Fehler (früher schnitt der Grundteil ihn vor der Prüfung still ab)
    [InlineData(false, 2, 0, 60.3, "60.3", "10", "0", "58.4", "3", "26.1")]
    [InlineData(true, 2, 0, 60.3, "60.3", "10", "0", "58.4", "3", "26.1")]
    public void Stelle_im_Rand_in_Koordinaten_des_Etiketts(bool rotate, double offsetX, double offsetY, double x,
        string atX, string atY, string fromX, string toX, string fromY, string toY)
    {
        var doc = Label(s =>
        {
            s.Rotate180 = rotate;
            s.OffsetXMm = offsetX;
            s.OffsetYMm = offsetY;
        });
        doc.Items.Clear();
        doc.Items.Add(new RectangleItem { Id = "punkt", X = x, Y = 10, WidthMm = 0.5, HeightMm = 0.5, OutlineStyle = LineStyle.None, FillStyle = FillStyle.Solid });
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
            var message = Assert.Single(Fails(doc).Errors).Message;
            Assert.Equal(F(QlRasterStrings.QlRaster_Error_Margin, BrotherQlMedia.Find(doc.Setup)!.DisplayName, atX, atY, fromX, toX, fromY, toY), message);
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    /// <summary>
    /// Was die Verschiebung über den unteren Rand des Etiketts schiebt, ist ein Fehler, nicht still verloren – im Druck
    /// und in der Prüfung der Seite Drucken (62 mm Endlosband, 29 mm lang, 2 mm nach unten: Druckbereich 0,9 … 24 mm
    /// entlang; der Punkt bei 27 mm landet ganz unterhalb des Etiketts).
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Unten_ueber_das_Etikett_verschoben_ist_ein_Fehler(bool rotate)
    {
        var doc = Label(s =>
        {
            s.Rotate180 = rotate;
            s.OffsetYMm = 2;
        });
        doc.Items.Clear();
        doc.Items.Add(new RectangleItem { Id = "punkt", X = 10, Y = 27, WidthMm = 0.5, HeightMm = 0.5, OutlineStyle = LineStyle.None, FillStyle = FillStyle.Solid });
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
            string expected = F(QlRasterStrings.QlRaster_Error_Margin, BrotherQlMedia.Find(doc.Setup)!.DisplayName, "10", "27", "1.5", "60.5", "0.9", "24");
            Assert.Equal(expected, Assert.Single(Fails(doc).Errors).Message);
            Assert.Equal(expected, Assert.Single(BrotherQlPreview.Check(doc, ResolvedLabel.Empty, PrinterLanguage.BrotherQl)).Message);
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Fact]
    public void Verschobener_Inhalt_im_Druckbereich_druckt_an_der_verschobenen_Stelle()
    {
        // 62 × 29 Endlosband, 2 mm nach rechts und unten: ein Punkt bei 40/10 mm (472/118 Punkte) liegt im Druckbild bei
        // 496/142 Punkten, also in Rasterzeile 142 − 35 = 107 und Spalte 496 − 18 = 478 des Druckbereichs
        foreach (bool rotate in new[] { false, true })
        {
            var doc = Label(s =>
            {
                s.Rotate180 = rotate;
                s.OffsetXMm = 2;
                s.OffsetYMm = 2;
            });
            doc.Items.Clear();
            doc.Items.Add(new RectangleItem { Id = "punkt", X = 40, Y = 10, WidthMm = 0.5, HeightMm = 0.5, OutlineStyle = LineStyle.None, FillStyle = FillStyle.Solid });
            var job = QlJob.Parse(PrinterLanguages.WriteJob(new PrintJob(doc, 1, 1, new Dictionary<string, string>(), new Dictionary<string, long>()), Clock, PrinterLanguage.BrotherQl));
            var raster = Assert.Single(job.Pages).Raster;
            Assert.Empty(BrotherQlPreview.Check(doc, ResolvedLabel.Empty, PrinterLanguage.BrotherQl));
            // Schwarze Zeilen: ohne Drehung ab Zeile 107, mit Drehung von unten gezählt (Etikett 343 Punkte, Punkt 6 hoch)
            var black = Enumerable.Range(0, raster.Count).Where(i => raster[i].Any(b => b != 0)).ToList();
            int firstRow = rotate ? 343 - 1 - (142 + 5) - 35 : 107;
            Assert.Equal(Enumerable.Range(firstRow, 6), black);
            // Schwarze Nadeln jeder dieser Zeilen (12 rechte Randnadeln, Druckbereich 696 Punkte von rechts nach links):
            // ohne Drehung Spalte 478 … 483 → Bit 12 + 695 − Spalte = 224 … 229; mit Drehung liegt der Punkt im Druckbild bei
            // 731 − (472 + 24) − 5 … 731 − (472 + 24) = 230 … 235, also Spalte 212 … 217 → Bit 490 … 495
            var bits = rotate ? Enumerable.Range(490, 6) : Enumerable.Range(224, 6);
            Assert.All(black, row => Assert.Equal(bits, BlackBits(raster[row])));
        }
    }

    /// <summary>Die gesetzten Bits einer Rasterzeile in Senderichtung (Bit 0 = höchstwertiges Bit des ersten Bytes).</summary>
    private static List<int> BlackBits(byte[] line) =>
        [.. Enumerable.Range(0, line.Length * 8).Where(bit => (line[bit >> 3] & (0x80 >> (bit & 7))) != 0)];

    /// <summary>
    /// Verschiebt der Versatz den ganzen Druckbereich vom Etikett (62 × 29 Endlosband, 50 mm nach rechts und 30 mm nach
    /// unten: entlang bliebe nichts), hilft „nach innen verschieben“ nicht: Die Meldung nennt den Versatz als Ursache – im
    /// Druck und in der Prüfung der Seite Drucken, in fünf Sprachen.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Versatz_schiebt_den_Druckbereich_vom_Etikett(bool rotate)
    {
        var messages = new HashSet<string>();
        InEveryLanguage(_ =>
        {
            var doc = Label(s =>
            {
                s.Rotate180 = rotate;
                s.OffsetXMm = 50;
                s.OffsetYMm = 30;
            });
            doc.Items.Clear();
            doc.Items.Add(new RectangleItem { Id = "punkt", X = 5, Y = 5, WidthMm = 0.5, HeightMm = 0.5, OutlineStyle = LineStyle.None, FillStyle = FillStyle.Solid });
            string expected = F(QlRasterStrings.QlRaster_Error_OffsetOutside, BrotherQlMedia.Find(doc.Setup)!.DisplayName, BrotherQlMedia.Mm(50), BrotherQlMedia.Mm(30));
            Assert.Equal(expected, Assert.Single(Fails(doc).Errors).Message);
            Assert.Equal(expected, Assert.Single(BrotherQlPreview.Check(doc, ResolvedLabel.Empty, PrinterLanguage.BrotherQl)).Message);
            messages.Add(expected);
        });
        Assert.Equal(s_cultures.Length, messages.Count);
    }

    /// <summary>
    /// Ein nicht endlicher Wert in der Einrichtung (nur über Code möglich, die Normalisierung begrenzt ihn sonst) ist mit
    /// Verschiebung oder 180°-Drehung dieselbe Meldung wie ohne – keine rohe .NET-Ausnahme aus der Kopie der Einrichtung, im
    /// Druck und in der Prüfung der Seite Drucken.
    /// </summary>
    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, 0)]
    [InlineData(false, 1)]
    [InlineData(true, 1)]
    public void Nicht_endlicher_Wert_mit_Drehung_oder_Verschiebung_ist_ein_Fehler(bool rotate, double offset)
    {
        var doc = Label(s =>
        {
            s.Rotate180 = rotate;
            s.OffsetXMm = offset;
            s.TopShiftMm = double.NaN;
        });
        string expected = F(PrintStrings.Print_Zpl_SettingNotYetSupported, "setup.topShiftMm");
        Assert.Contains(Fails(doc).Errors, e => e.Message == expected);
        Assert.Contains(BrotherQlPreview.Check(doc, ResolvedLabel.Empty, PrinterLanguage.BrotherQl), e => e.Message == expected);
    }

    [Fact]
    public void Gestanzt_oben_im_Laengenversatz_ist_ein_Fehler_knapp_darunter_nicht()
    {
        // 29 × 90: Längenversatz 35 Punkte (2,96 mm); ein Punkt bei 2,5 mm liegt im Rand, einer bei 3,5 mm nicht
        var inMargin = C4Documents.Ql(29, 90, MediaType.Gap);
        inMargin.Items.Add(new RectangleItem { Id = "p", X = 10, Y = 2.5, WidthMm = 0.3, HeightMm = 0.3, OutlineStyle = LineStyle.None, FillStyle = FillStyle.Solid });
        Fails(inMargin);
        var inside = C4Documents.Ql(29, 90, MediaType.Gap);
        inside.Items.Add(new RectangleItem { Id = "p", X = 10, Y = 3.5, WidthMm = 0.3, HeightMm = 0.3, OutlineStyle = LineStyle.None, FillStyle = FillStyle.Solid });
        Assert.NotEmpty(PrinterLanguages.WriteJob(new PrintJob(inside, 1, 1, new Dictionary<string, string>(), new Dictionary<string, long>()), Clock, PrinterLanguage.BrotherQl));
    }

    [Fact]
    public void Mehrere_Fehler_auf_einmal()
    {
        var doc = Label(s =>
        {
            s.Dpi = 203;
            s.Darkness = 10;
            s.SpeedIps = 2;
        });
        var ex = Fails(doc);
        Assert.Equal(3, ex.Errors.Count);
        Assert.Equal("setup.dpi", BrotherQlMedia.CheckValue(doc.Setup));
    }

    [Fact]
    public void Druckmodus_und_variable_Laenge_sind_noch_nicht_gedruckt()
    {
        var mode = Label(s => s.PrintMode = PrintMode.Cutter);
        Assert.Contains("setup.printMode", PrintSupport.Unsupported(mode, PrinterLanguage.BrotherQl));
        Fails(mode);
        var variable = Label(s => s.VariableLength = new VariableLengthSettings());
        Assert.Contains("setup.variableLength", PrintSupport.Unsupported(variable, PrinterLanguage.BrotherQl));
        Fails(variable);
    }

    [Fact]
    public void Gueltige_Einrichtungen_ohne_Befund()
    {
        foreach (var item in LanguageCases.BrotherQl().Concat(C4Documents.All()))
        {
            Assert.Empty(BrotherQlMedia.Problems(item.Document.Setup));
            Assert.Empty(PrintSupport.Unsupported(item.Document, PrinterLanguage.BrotherQl));
        }
    }

    [Fact]
    public void RFID_und_invertierte_Objekte_wie_in_den_uebrigen_Rohsprachen()
    {
        var nfc = Label();
        nfc.Items.Add(new NfcTagItem { Id = "n1", Data = "D1" });
        Assert.Equal("n1", Assert.Single(Fails(nfc).Errors).ItemId);
        var inverse = Label();
        inverse.Items.Add(new InverseItem { Id = "i1", X = 6, Y = 6, WidthMm = 10, HeightMm = 6 });
        Assert.NotEmpty(PrinterLanguages.WriteJob(new PrintJob(inverse, 1, 1, new Dictionary<string, string>(), new Dictionary<string, long>()), Clock, PrinterLanguage.BrotherQl));
    }

    [Fact]
    public void Leeres_Etikett_druckt_eine_weisse_Seite()
    {
        var doc = C4Documents.Ql(62, 29, MediaType.Continuous);
        doc.Items.Clear();
        var job = QlJob.Parse(PrinterLanguages.WriteJob(new PrintJob(doc, 1, 1, new Dictionary<string, string>(), new Dictionary<string, long>()), Clock, PrinterLanguage.BrotherQl));
        Assert.All(Assert.Single(job.Pages).Raster, line => Assert.All(line, b => Assert.Equal(0, b)));
    }
}
