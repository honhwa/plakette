// SPDX-License-Identifier: MIT
using System.Globalization;
using Plakette.Core.Format;
using Plakette.Core.Model;
using Plakette.Core.Printing.Languages;
using Plakette.Core.Resources;

namespace Plakette.Core.Printing.TestLabels;

/// <summary>Die Gestaltungen des Testetiketts, gewählt nach der Größe des Druckbereichs (<see cref="TestLabelDesigner.Choose"/>).</summary>
public enum TestLabelDesign
{
    /// <summary>Schmales Band (P-touch 6 bis 12 mm): Kurzzeichen und bis zu drei Zeilen quer.</summary>
    Tape,
    /// <summary>Breites Band (P-touch 18 und 24 mm): Logo, Zeilen mit Code 128, QR-Code.</summary>
    Banner,
    /// <summary>Sehr kleines Etikett (z. B. 25 × 25 mm): Logo, QR-Code, Kurzname.</summary>
    Tiny,
    /// <summary>Schmales Hochformat (z. B. Brother QL 29 × 90 mm, 17 × 54 mm): alles untereinander.</summary>
    Column,
    /// <summary>Kleines Querformat (z. B. 50 × 25, 38 × 25, 57 × 32 mm): Logo und Angaben links, QR-Code rechts, Code 128 unten.</summary>
    Small,
    /// <summary>Mittleres Querformat (z. B. 100 × 50, 76 × 51, 62 mm Endlos): Kopf mit Logo und Werbetext, Prüfteile, QR-Code rechts, Fußzeile.</summary>
    Medium,
    /// <summary>Großes Hoch- oder Quadratformat (z. B. 100 × 150, 100 × 100 mm, A6): Werbeetikett mit großem QR-Code und Prüfteilen.</summary>
    Poster,
    /// <summary>Bogen (A4, Letter) über den Treiber: Seite mit Kopf, QR-Code, Tabelle der Prüfteile und Fußzeile.</summary>
    Sheet,
}

/// <summary>Die Angaben, die das Testetikett zur Fehlersuche zeigt.</summary>
/// <param name="PrinterName">Name des Druckers.</param>
/// <param name="Language">Druckersprache.</param>
/// <param name="Dpi">Auflösung, mit der gedruckt wird.</param>
/// <param name="Time">Zeitpunkt des Drucks.</param>
public sealed record TestLabelInfo(string PrinterName, PrinterLanguage Language, int Dpi, DateTimeOffset Time)
{
    /// <summary>
    /// Mit der Werbung für ICT Baden (Logo, Werbetext, QR-Code, Fußzeile; Einstellung bzw. Richtlinie
    /// <c>testLabel.branding</c>, Standard an); false = die neutrale Fassung nur mit den Prüfteilen.
    /// </summary>
    public bool Branded { get; init; } = true;
}

/// <summary>
/// Das Testetikett von Plakette (Spezifikation §9.3, erweitert um die Werbung für ICT Baden): je Größe ein eigenes Layout
/// (<see cref="TestLabelDesign"/>) mit Logo, kurzem Werbetext, QR-Code auf <see cref="TestLabelBrand.Url"/> und der
/// Fußzeile „Built with Plakette …“, dazu die Prüfteile zur Fehlersuche: Rahmen am Druckbereich, Druckername, Sprache, dpi,
/// Zeitpunkt, Umlaute und ein Code 128. Kleine Formate zeigen mindestens „Plakette · ICT Baden“. Der QR-Code wird im
/// Druckraster gerendert und mit zxing-cpp gegengelesen; liest er sich nicht (oder passt er nicht mit 0,25 mm je Modul),
/// entfällt er und das Layout wird ohne ihn gesetzt. QR-Code und Code 128 halten ihre Ruhezone ganz im Inhaltsbereich frei.
/// Ist die Werbung abgeschaltet (<see cref="TestLabelInfo.Branded"/>), trägt das Etikett nur Rahmen und Prüfteile.
/// </summary>
public static class TestLabelDesigner
{
    /// <summary>Die Umlaute, an denen man Zeichensatz und Schrift prüft (Prüfinhalt, nicht übersetzt).</summary>
    public const string Umlauts = "ÄÖÜ äöü ß";

    /// <summary>Inhalt des Code 128: „TEST“ und dpi (ASCII, für jeden Leser), auf sehr schmalen Etiketten kürzer.</summary>
    public static string BarcodeContent(int dpi) => string.Create(CultureInfo.InvariantCulture, $"TEST-{dpi}");

    /// <summary>
    /// Name der Überschrift auf dem Etikett: der KI-Assistent ersetzt sie (und <see cref="PromoName"/>) für ein persönliches
    /// Etikett durch die Angaben des Benutzers (<c>label_new</c> mit <c>testLabel</c>, dann <c>label_edit</c>).
    /// </summary>
    public const string HeadlineName = "Headline";

    /// <summary>Name des Werbetexts auf dem Etikett (siehe <see cref="HeadlineName"/>).</summary>
    public const string PromoName = "Promo";

    /// <summary>Der kurze Inhalt des Code 128 für schmale Etiketten, z. B. „T300“.</summary>
    public static string ShortBarcodeContent(int dpi) => string.Create(CultureInfo.InvariantCulture, $"T{dpi}");

    /// <summary>Die Gestaltung für einen Druckbereich von <paramref name="width"/> × <paramref name="height"/> mm.</summary>
    public static TestLabelDesign Choose(double width, double height)
    {
        if (height < 14 && width >= 2.5 * height) return TestLabelDesign.Tape;
        if (height < 27 && width >= 2.6 * height) return TestLabelDesign.Banner;
        if (width >= 150 && height >= 150) return TestLabelDesign.Sheet;
        if (width < 31 && height < 31) return TestLabelDesign.Tiny;
        if (width < 60 && height >= 1.35 * width) return TestLabelDesign.Column;
        if (width >= 60 && height >= 60 && height >= 0.8 * width) return TestLabelDesign.Poster;
        if (width * height < 2000 && height < 45) return TestLabelDesign.Small;
        return TestLabelDesign.Medium;
    }

    /// <summary>
    /// Baut das Testetikett für <paramref name="setup"/> (Größe, dpi, Material) mit dem Druckbereich <paramref name="area"/>
    /// (Etikettkoordinaten in mm); gemessen und gegengelesen wird im Raster <paramref name="pitch"/>, in dem gedruckt wird.
    /// </summary>
    public static LabelDocument Create(LabelSetup setup, TestLabelArea area, DotPitch pitch, TestLabelInfo info)
    {
        ArgumentNullException.ThrowIfNull(setup);
        ArgumentNullException.ThrowIfNull(info);
        var design = Choose(area.Width, area.Height);
        var composer = new TestLabelComposer(pitch);
        var items = Build(design, composer, area, info, withQr: true);
        // Den QR-Code so lesen, wie er gedruckt wird; liest er sich nicht, lieber ohne ihn
        if (items.OfType<BarcodeItem>().FirstOrDefault(b => b.Symbology == Symbology.QrCode) is { } qr && !composer.QrReadable(qr))
            items = Build(design, composer, area, info, withQr: false);
        return LabelValidator.Normalize(new LabelDocument { Setup = setup, Items = [.. items] });
    }

    // ================= Texte =================

    private sealed record Texts(string Name, string Language, string LanguageDpi, string Time, int Dpi)
    {
        public static Texts Of(TestLabelInfo info)
        {
            var language = PrinterLanguages.DisplayName(info.Language);
            return new Texts(info.PrinterName, language,
                string.Format(CultureInfo.CurrentCulture, PrinterStrings.Printers_TestLabel_LanguageShort, language, info.Dpi),
                info.Time.ToString("g", CultureInfo.CurrentCulture), info.Dpi);
        }

        public string PrinterLine => string.Format(CultureInfo.CurrentCulture, PrinterStrings.Printers_TestLabel_Printer, Name);

        public string LanguageLine => string.Format(CultureInfo.CurrentCulture, PrinterStrings.Printers_TestLabel_Language, Language, Dpi);

        public string PrintedLine => string.Format(CultureInfo.CurrentCulture, PrinterStrings.Printers_TestLabel_Printed, Time);

        public string CharactersLine => string.Format(CultureInfo.CurrentCulture, PrinterStrings.Printers_TestLabel_Characters, Umlauts);
    }

    private static List<LabelItem> Build(TestLabelDesign design, TestLabelComposer c, TestLabelArea area, TestLabelInfo info, bool withQr)
    {
        var t = Texts.Of(info);
        // Rahmen am Druckbereich: mindestens zwei Punkte stark, damit er auf jedem Drucker sichtbar ist
        double thickness = Math.Max(0.3, Math.Ceiling(200 / c.DotsPerMm) / 100);
        bool narrow = Math.Min(area.Width, area.Height) < 25;
        double inset = design switch
        {
            TestLabelDesign.Tape or TestLabelDesign.Banner => 0.4,
            _ when narrow => 0.6,
            TestLabelDesign.Sheet => 0,
            _ => 1,
        };
        var frame = new RectangleItem
        {
            Name = "Frame",
            X = Math.Round(area.X + inset, 2),
            Y = Math.Round(area.Y + inset, 2),
            WidthMm = Math.Round(area.Width - 2 * inset, 2),
            HeightMm = Math.Round(area.Height - 2 * inset, 2),
            ThicknessMm = Math.Round(design == TestLabelDesign.Sheet ? Math.Max(thickness, 0.5) : thickness, 2),
            Rounding = design == TestLabelDesign.Sheet ? 0 : 1,
        };
        double pad = design switch
        {
            TestLabelDesign.Tape or TestLabelDesign.Banner => 0.4,
            _ when narrow => 0.5,
            TestLabelDesign.Sheet => 8,
            TestLabelDesign.Poster => 3,
            TestLabelDesign.Medium => 1.6,
            _ => 1,
        };
        var content = area.Inset(inset + frame.ThicknessMm + pad);
        var items = new List<LabelItem> { frame };
        if (!info.Branded)
        {
            items.AddRange(Neutral(design, c, content, t));
            return items;
        }
        items.AddRange(design switch
        {
            TestLabelDesign.Tape => Tape(c, content, t),
            TestLabelDesign.Banner => Banner(c, content, t, withQr),
            TestLabelDesign.Tiny => Tiny(c, content, t, withQr),
            TestLabelDesign.Column => Column(c, content, t, withQr),
            TestLabelDesign.Small => Small(c, content, t, withQr),
            TestLabelDesign.Poster => Poster(c, content, t, withQr),
            TestLabelDesign.Sheet => Sheet(c, content, t, withQr),
            _ => Medium(c, content, t, withQr),
        });
        return items;
    }

    // ================= Ohne Werbung =================

    /// <summary>
    /// Die neutrale Fassung (Werbung abgeschaltet): nur die Prüfteile – Überschrift „Plakette-Testetikett“, Drucker, Sprache
    /// und dpi, Zeitpunkt, Umlaute und Code 128, so viele wie passen; auf schmalem Band als Zeilen quer.
    /// </summary>
    private static List<LabelItem> Neutral(TestLabelDesign design, TestLabelComposer c, TestLabelArea area, Texts t)
    {
        if (design == TestLabelDesign.Tape)
        {
            List<(string Text, bool Bold)> lines = [(t.LanguageDpi + " · " + Umlauts, true), (t.Name, false), (PrinterStrings.Printers_TestLabel_Title, false)];
            for (int count = lines.Count; count >= 1; count--)
                if (Lines(c, lines.Take(count).ToList(), area.X, area.Y, area.Width, area.Height, 3.4, 1.5) is { } placed)
                    return placed;
            return [];
        }
        double font = design == TestLabelDesign.Sheet ? 5.6 : Math.Clamp(Math.Min(area.Height / 9, area.Width / 16), 1.6, 5);
        // Schmale Formate: Zeilen dürfen umbrechen, damit Drucker, Sprache und dpi auch dort stehen
        return Tech(c, area.X, area.Y, area.Width, area.Height, t, font, title: true, maxLines: area.Width < 40 ? 2 : 1);
    }

    // ================= Schmales Band =================

    /// <summary>Kurzzeichen links, daneben so viele Zeilen, wie quer passen (Kurzname; Sprache, dpi und Umlaute; Name).</summary>
    private static List<LabelItem> Tape(TestLabelComposer c, TestLabelArea area, Texts t)
    {
        var items = new List<LabelItem>();
        double x = area.X;
        if (area.Height >= 3.5)
        {
            items.Add(TestLabelBrand.Mark(area.X, area.Y, area.Height));
            x += area.Height + 1.2;
        }
        double width = area.Right - x;
        List<(string Text, bool Bold)> lines = [(TestLabelBrand.ShortName, true), (t.LanguageDpi + " · " + Umlauts, false), (t.Name, false)];
        for (int count = lines.Count; count >= 1; count--)
            if (Lines(c, lines.Take(count).ToList(), x, area.Y, width, area.Height, 3.4, 1.5) is { } placed)
                return [.. items, .. placed];
        return items;
    }

    /// <summary>
    /// Zeilen untereinander in gleicher Größe (die erste etwas größer), so groß wie möglich bis <paramref name="maxFont"/>,
    /// mittig in der Höhe; null, wenn sie auch mit <paramref name="minFont"/> nicht passen.
    /// </summary>
    private static List<LabelItem>? Lines(TestLabelComposer c, List<(string Text, bool Bold)> lines, double x, double y, double width, double height,
        double maxFont, double minFont)
    {
        for (double font = maxFont; font >= minFont - 1e-9; font -= 0.1)
        {
            var placed = new List<LabelItem>();
            double top = 0;
            bool ok = true;
            for (int i = 0; i < lines.Count; i++)
            {
                double size = i == 0 ? font : font * 0.9;
                var item = c.Text(lines[i].Text, x, top, width, size, Math.Max(minFont * 0.9, size * 0.8), lines[i].Bold);
                if (item is null)
                {
                    ok = false;
                    break;
                }
                placed.Add(item);
                top = c.Measure(item, lines[i].Text).Bottom + size * 0.18;
            }
            double used = placed.Count == 0 ? 0 : c.Measure(placed[^1], lines[^1].Text).Bottom;
            if (!ok || used > height + 1e-6) continue;
            foreach (var item in placed) item.Y = Math.Round(item.Y + y + (height - used) / 2, 2);
            return placed;
        }
        return null;
    }

    // ================= Breites Band =================

    /// <summary>Logo links, QR-Code rechts, dazwischen Fußzeile bzw. Kurzname, Angaben und Code 128.</summary>
    private static List<LabelItem> Banner(TestLabelComposer c, TestLabelArea area, Texts t, bool withQr)
    {
        var items = new List<LabelItem>();
        double logoWidth = Math.Min(area.Height * TestLabelBrand.LogoAspect, area.Width * 0.3);
        double logoHeight = logoWidth / TestLabelBrand.LogoAspect;
        items.Add(TestLabelBrand.Logo(area.X, area.Y + (area.Height - logoHeight) / 2, logoWidth));
        double left = area.X + logoWidth + 2, right = area.Right;
        if (withQr && c.Qr(area.Height) is { } qr)
        {
            // Die Ruhezone liegt ganz im Inhaltsbereich: Rahmen und Zeilen bleiben draußen
            qr.Item.X = Math.Round(area.Right - qr.Side - qr.Quiet, 2);
            qr.Item.Y = Math.Round(area.Y + (area.Height - qr.Side) / 2, 2);
            items.Add(qr.Item);
            right = area.Right - qr.Side - 2 * qr.Quiet - 0.3;
        }
        double width = right - left;
        // Unten der Code 128, darüber die Zeilen
        double bar = Math.Clamp(area.Height * 0.28, 3.5, 6);
        var code = c.Code128(BarcodeContent(t.Dpi), width, bar, humanReadable: false) ?? c.Code128(ShortBarcodeContent(t.Dpi), width, bar, humanReadable: false);
        double textHeight = area.Height;
        if (code is { } bc && area.Height >= 11)
        {
            textHeight = area.Height - bc.Height - 1;
            bc.Item.X = Math.Round(left + CodeQuiet(c, bc.Item), 2);
            bc.Item.Y = Math.Round(area.Bottom - bc.Height, 2);
            items.Add(bc.Item);
        }
        var footer = PrinterStrings.Printers_TestLabel_Footer;
        foreach (var brand in new[] { footer, TestLabelBrand.ShortName })
        {
            List<(string, bool)> lines = [(brand, true), (t.LanguageDpi + " · " + Umlauts, false), (t.Name, false)];
            for (int count = lines.Count; count >= 1; count--)
                if (Lines(c, lines.Take(count).ToList(), left, area.Y, width, textHeight, 3, 1.6) is { } placed && (count >= 2 || brand != footer))
                    return [.. items, .. placed];
        }
        return items;
    }

    /// <summary>Gibt dem Text des Bausteins den Namen <paramref name="name"/> (für den KI-Assistenten); null bleibt null.</summary>
    private static TestLabelBlock? Named(TestLabelBlock? block, string name)
    {
        if (block is not null)
            foreach (var item in block.Items) item.Name = name;
        return block;
    }

    private static double CodeQuiet(TestLabelComposer c, BarcodeItem item) => TestLabelComposer.CodeQuietModules * item.ModuleWidthDots / c.DotsPerMm;

    // ================= Sehr klein =================

    /// <summary>Logo oben, QR-Code darunter, Kurzname unten – alles mittig.</summary>
    private static List<LabelItem> Tiny(TestLabelComposer c, TestLabelArea area, Texts t, bool withQr)
    {
        double gap = 0.5;
        var name = c.TextBlockAt(3, TestLabelBrand.ShortName, area.X, area.Width, 2, 1.2, bold: true, TextAlign.Center);
        double logoWidth = Math.Min(area.Width * 0.7, area.Height * 0.26 * TestLabelBrand.LogoAspect);
        double rest = area.Height - logoWidth / TestLabelBrand.LogoAspect - (name?.Height ?? 0) - 2 * gap;
        if (withQr && c.Qr(Math.Min(rest, area.Width)) is { } qr)
        {
            qr.Item.X = Math.Round(area.X + (area.Width - qr.Side) / 2, 2);
            qr.Item.Y = Math.Round(qr.Quiet, 2);
            var qrBlock = new TestLabelBlock(2, qr.Side + 2 * qr.Quiet, [qr.Item]);
            return TestLabelComposer.Stack([TestLabelComposer.LogoBlock(1, area.X, area.Width, logoWidth), qrBlock, name], area.Y, area.Height, gap, 2);
        }
        // Ohne QR-Code ist Platz für ein größeres Logo und die Angaben
        var logo = TestLabelComposer.LogoBlock(1, area.X, area.Width, Math.Min(area.Width, area.Height * 0.42 * TestLabelBrand.LogoAspect));
        var tech = c.TextBlockAt(4, t.LanguageDpi, area.X, area.Width, 1.8, 1.2, bold: false, TextAlign.Center);
        var chars = c.TextBlockAt(5, Umlauts, area.X, area.Width, 1.8, 1.2, bold: false, TextAlign.Center);
        return TestLabelComposer.Stack([logo, name, tech, chars], area.Y, area.Height, gap, 2);
    }

    // ================= Schmales Hochformat =================

    /// <summary>Alles untereinander, mittig: Logo, Kurzname, Werbezeile, QR-Code, Angaben, Code 128, Fußzeile.</summary>
    private static List<LabelItem> Column(TestLabelComposer c, TestLabelArea area, Texts t, bool withQr)
    {
        double w = area.Width, x = area.X;
        double unit = Math.Clamp(w / 13, 1.3, 3), small = unit * 0.85, tight = unit * 0.3;
        TestLabelBlock? Tech(bool all) => TestLabelComposer.Group(4, tight,
            all ? c.TextBlockAt(0, t.Name, x, w, small, 1.3, bold: false, TextAlign.Center, maxLines: 2) : null,
            c.TextBlockAt(0, t.LanguageDpi, x, w, small, 1.3, bold: false, TextAlign.Center, maxLines: 2),
            c.TextBlockAt(0, Umlauts, x, w, small, 1.3, bold: false, TextAlign.Center),
            all ? c.TextBlockAt(0, t.Time, x, w, small, 1.3, bold: false, TextAlign.Center) : null);
        var blocks = new List<TestLabelBlock?>
        {
            TestLabelComposer.LogoBlock(1, x, w, Math.Min(Math.Min(w * 0.9, 45), area.Height * 0.2 * TestLabelBrand.LogoAspect)),
            c.TextBlockAt(2, TestLabelBrand.ShortName, x, w, unit * 1.15, 1.2, bold: true, TextAlign.Center, maxLines: 3),
            Named(c.TextBlockAt(7, PrinterStrings.Printers_TestLabel_Headline, x, w, small, 1.3, bold: false, TextAlign.Center, maxLines: 2), HeadlineName),
        };
        if (withQr && c.Qr(Math.Min(w, Math.Max(area.Height * 0.33, Math.Min(area.Height * 0.4, 12)))) is { } qr)
        {
            qr.Item.X = Math.Round(x + (w - qr.Side) / 2, 2);
            qr.Item.Y = Math.Round(qr.Quiet, 2);
            var caption = c.TextBlockAt(0, TestLabelBrand.Domain, x, w, small, 1.3, bold: false, TextAlign.Center);
            blocks.Add(TestLabelComposer.Group(3, 0, new TestLabelBlock(0, qr.Side + 2 * qr.Quiet, [qr.Item]), caption));
        }
        blocks.Add(Tech(true) is { } tech ? new TestLabelBlock(5, tech.Height, tech.Items) { Fallback = Tech(false) } : null);
        blocks.Add(c.CodeBlock(4, BarcodeContent(t.Dpi), x, w, Math.Clamp(w * 0.15, 3, 7), humanReadable: false)
            ?? c.CodeBlock(4, ShortBarcodeContent(t.Dpi), x, w, Math.Clamp(w * 0.15, 3, 7), humanReadable: false));
        blocks.Add(c.TextBlockAt(6, PrinterStrings.Printers_TestLabel_Footer, x, w, small, 1.3, bold: false, TextAlign.Center, maxLines: 2));
        return TestLabelComposer.Stack(blocks, area.Y, area.Height, Math.Max(0.8, unit * 0.6), unit * 2);
    }

    // ================= Kleines Querformat =================

    /// <summary>Links Logo, Kurzname und Angaben, rechts der QR-Code, unten über die ganze Breite der Code 128.</summary>
    private static List<LabelItem> Small(TestLabelComposer c, TestLabelArea area, Texts t, bool withQr)
    {
        var items = new List<LabelItem>();
        double top = area.Height;
        if (area.Height >= 17)
        {
            double bar = Math.Clamp(area.Height * 0.16, 3, 5);
            var code = c.Code128(BarcodeContent(t.Dpi), area.Width, bar, humanReadable: false)
                ?? c.Code128(ShortBarcodeContent(t.Dpi), area.Width, bar, humanReadable: false);
            if (code is { } bc)
            {
                bc.Item.X = Math.Round(area.X + (area.Width - bc.Width) / 2, 2);
                bc.Item.Y = Math.Round(area.Bottom - bc.Height, 2);
                items.Add(bc.Item);
                top = area.Height - bc.Height - 1;
            }
        }
        double columnWidth = area.Width;
        if (withQr && c.Qr(Math.Min(top, area.Width * 0.42)) is { } qr)
        {
            // Die Ruhezone liegt ganz im Inhaltsbereich (Qr lässt sie oben und unten frei): Rahmen und Texte bleiben draußen
            qr.Item.X = Math.Round(area.Right - qr.Side - qr.Quiet, 2);
            qr.Item.Y = Math.Round(area.Y + Math.Max(qr.Quiet, (top - qr.Side) / 2), 2);
            items.Add(qr.Item);
            columnWidth = area.Width - qr.Side - 2 * qr.Quiet - 0.3;
        }
        double unit = Math.Clamp(top / 8, 1.6, 2.8);
        double x = area.X;
        var blocks = new List<TestLabelBlock?>
        {
            new TestLabelBlock(1, 0, []),
        };
        double logoWidth = Math.Min(columnWidth, top * 0.38 * TestLabelBrand.LogoAspect);
        blocks[0] = new TestLabelBlock(1, logoWidth / TestLabelBrand.LogoAspect, [TestLabelBrand.Logo(x, 0, logoWidth)]);
        blocks.Add(c.TextBlockAt(2, TestLabelBrand.ShortName, x, columnWidth, unit * 1.1, 1.5, bold: true));
        blocks.Add(c.TextBlockAt(4, t.Name, x, columnWidth, unit * 0.9, 1.4, bold: false));
        // Sprache, dpi und Umlaute in einer Zeile; ist sie zu lang, in zwei
        blocks.Add(c.TextBlockAt(3, t.LanguageDpi + " · " + Umlauts, x, columnWidth, unit * 0.9, 1.4, bold: false)
            ?? TestLabelComposer.Group(3, Math.Max(0.4, unit * 0.2),
                c.TextBlockAt(0, t.LanguageDpi, x, columnWidth, unit * 0.9, 1.4, bold: false, maxLines: 2),
                c.TextBlockAt(0, Umlauts, x, columnWidth, unit * 0.9, 1.4, bold: false)));
        blocks.Add(c.TextBlockAt(5, t.Time, x, columnWidth, unit * 0.9, 1.4, bold: false));
        items.AddRange(TestLabelComposer.Stack(blocks, area.Y, top, Math.Max(0.4, unit * 0.2), unit * 0.6));
        return items;
    }

    // ================= Mittleres Querformat =================

    /// <summary>
    /// Kopf mit Logo und Werbetext, darunter die Prüfteile mit Code 128; rechts über die ganze Höhe der QR-Code mit Adresse;
    /// unten eine Linie und die Fußzeile.
    /// </summary>
    private static List<LabelItem> Medium(TestLabelComposer c, TestLabelArea area, Texts t, bool withQr)
    {
        var items = new List<LabelItem>();
        double unit = Math.Clamp(Math.Min(area.Height / 14, area.Width / 26), 1.7, 4.5);
        double main = Footer(c, area, unit, items);
        double columnWidth = area.Width;
        if (withQr && c.Qr(Math.Min(main * 0.8, area.Width * 0.3)) is { } qr)
        {
            // Die Ruhezone liegt ganz im Inhaltsbereich: Rahmen, Adresse, Linie und Texte bleiben draußen
            double qrX = area.Right - qr.Side - qr.Quiet;
            var caption = c.Text(TestLabelBrand.Domain, qrX, 0, qr.Side, unit * 0.9, 1.4, bold: false, TextAlign.Center);
            double captionHeight = caption is null ? 0 : c.Measure(caption, TestLabelBrand.Domain).Height;
            // Ohne Platz für die Adresse unter der Ruhezone nur der QR-Code
            if (caption is not null && qr.Side + 2 * qr.Quiet + captionHeight > main + 1e-6) caption = null;
            double block = qr.Side + (caption is null ? qr.Quiet : qr.Quiet + captionHeight);
            double y = area.Y + Math.Max(qr.Quiet, (main - block + qr.Quiet) / 2);
            qr.Item.X = Math.Round(qrX, 2);
            qr.Item.Y = Math.Round(y, 2);
            items.Add(qr.Item);
            if (caption is not null)
            {
                caption.Y = Math.Round(y + qr.Side + qr.Quiet, 2);
                items.Add(caption);
            }
            columnWidth = area.Width - qr.Side - 2 * qr.Quiet - 0.5;
        }
        // Kopf: Logo und daneben Überschrift und Werbetext
        double logoHeight = Math.Min(main * 0.32, columnWidth * 0.4 / TestLabelBrand.LogoAspect);
        double headerHeight = Header(c, area.X, area.Y, columnWidth, logoHeight, unit * 1.2, unit * 0.85, items);
        double techTop = area.Y + headerHeight + unit * 0.8;
        items.AddRange(Tech(c, area.X, techTop, columnWidth, main - headerHeight - unit * 0.8, t, unit * 0.74, title: false, compact: true));
        return items;
    }

    /// <summary>Linie und Fußzeile unten im Bereich; gibt die Höhe darüber zurück.</summary>
    private static double Footer(TestLabelComposer c, TestLabelArea area, double unit, List<LabelItem> items)
    {
        var footer = PrinterStrings.Printers_TestLabel_Footer;
        var text = c.Text(footer, area.X, 0, area.Width, unit * 0.95, 1.4, bold: false, TextAlign.Center)
            ?? c.Text(TestLabelBrand.ShortName, area.X, 0, area.Width, unit * 0.95, 1.4, bold: false, TextAlign.Center);
        if (text is null) return area.Height;
        double height = c.Measure(text, footer).Height;
        text.Y = Math.Round(area.Bottom - height, 2);
        double rule = Math.Max(0.25, Math.Ceiling(200 / c.DotsPerMm) / 100);
        double ruleY = area.Bottom - height - unit * 0.5 - rule;
        items.Add(new LineItem { X = Math.Round(area.X, 2), Y = Math.Round(ruleY, 2), LengthMm = Math.Round(area.Width, 2), ThicknessMm = Math.Round(rule, 2) });
        items.Add(text);
        return ruleY - area.Y - unit * 0.6;
    }

    /// <summary>
    /// Kopfzeile: Logo der Höhe <paramref name="logoHeight"/> links, daneben Überschrift (fett, bis zwei Zeilen) und
    /// Werbetext (bis drei Zeilen), so groß, dass beide neben das Logo passen; gibt die Höhe der Kopfzeile zurück.
    /// </summary>
    private static double Header(TestLabelComposer c, double x, double y, double width, double logoHeight, double headline, double body, List<LabelItem> items)
    {
        double logoWidth = logoHeight * TestLabelBrand.LogoAspect;
        items.Add(TestLabelBrand.Logo(x, y, logoWidth));
        double textX = x + logoWidth + Math.Max(1.5, body * 0.8), textWidth = x + width - textX;
        var head = PrinterStrings.Printers_TestLabel_Headline;
        var promo = PrinterStrings.Printers_TestLabel_Promo;
        double room = logoHeight * 1.3;
        for (double scale = 1; scale >= 0.5; scale -= 0.05)
        {
            var a = c.Text(head, textX, 0, textWidth, headline * scale, headline * scale, bold: true, maxLines: 2);
            var b = c.Text(promo, textX, 0, textWidth, body * scale, body * scale, bold: false, maxLines: 3);
            if (a is null || b is null) continue;
            double ha = c.Measure(a, head).Height, hb = c.Measure(b, promo).Height, gap = body * scale * 0.35;
            if (ha + gap + hb > room + 1e-6) continue;
            double top = y + Math.Max(0, (logoHeight - (ha + gap + hb)) / 2);
            a.Name = HeadlineName;
            b.Name = PromoName;
            a.Y = Math.Round(top, 2);
            b.Y = Math.Round(top + ha + gap, 2);
            items.Add(a);
            items.Add(b);
            return Math.Max(logoHeight, ha + gap + hb);
        }
        // Nur die Überschrift, wenn für beide kein Platz ist
        var only = c.Text(head, textX, y, textWidth, headline, 1.4, bold: true, maxLines: 2);
        if (only is not null)
        {
            only.Name = HeadlineName;
            items.Add(only);
        }
        return logoHeight;
    }

    /// <summary>Die Prüfteile untereinander (Drucker, Sprache und dpi, Umlaute, Zeitpunkt, Code 128), so viele wie passen.</summary>
    private static List<LabelItem> Tech(TestLabelComposer c, double x, double y, double width, double height, Texts t, double font, bool title,
        bool compact = false, int maxLines = 1)
    {
        // So groß wie möglich (bis 130 %), solange alle Teile passen; sonst entfallen die unwichtigsten
        for (double scale = 1.3; ; scale -= 0.05)
        {
            bool last = scale < 0.75;
            var blocks = TechBlocks(c, x, width, t, font * scale, title, compact, maxLines);
            double gap = font * scale * 0.3;
            var present = blocks.OfType<TestLabelBlock>().ToList();
            double needed = present.Sum(b => b.Height) + gap * Math.Max(0, present.Count - 1);
            if (needed > height + 1e-6 && !last) continue;
            var items = TestLabelComposer.Stack(blocks, y, height, gap, font * scale * 0.9);
            // Oben bündig: der Überschuss bleibt unten frei
            if (items.Count > 0)
            {
                double first = items.Min(i => i.Y);
                foreach (var item in items) item.Y = Math.Round(item.Y - (first - y), 2);
            }
            return items;
        }
    }

    /// <summary>
    /// Die Bausteine der Prüfteile in der Schrifthöhe <paramref name="font"/>; mit <paramref name="maxLines"/> über 1 dürfen
    /// die Zeilen umbrechen, und statt der zu langen Zeile mit Sprache und dpi steht die kurze.
    /// </summary>
    private static List<TestLabelBlock?> TechBlocks(TestLabelComposer c, double x, double width, Texts t, double font, bool title, bool compact, int maxLines = 1)
    {
        double min = Math.Min(font, 1.4);
        // Knapp: Zeitpunkt und Umlaute in einer Zeile (passt sie nicht, nur die Umlaute)
        var printedAndChars = t.PrintedLine + " · " + Umlauts;
        return
        [
            title ? c.TextBlockAt(7, PrinterStrings.Printers_TestLabel_Title, x, width, font * 1.15, min, bold: true, maxLines: maxLines) : null,
            c.TextBlockAt(2, t.PrinterLine, x, width, font, min, bold: false, maxLines: maxLines),
            c.TextBlockAt(1, t.LanguageLine, x, width, font, min, bold: false, maxLines: maxLines)
                ?? (maxLines > 1 ? c.TextBlockAt(1, t.LanguageDpi, x, width, font, min, bold: false, maxLines: maxLines) : null),
            compact ? null : c.TextBlockAt(6, t.PrintedLine, x, width, font, min, bold: false, maxLines: maxLines),
            compact
                ? c.TextBlockAt(4, printedAndChars, x, width, font, min, bold: false) ?? c.TextBlockAt(4, t.CharactersLine, x, width, font, min, bold: false)
                : c.TextBlockAt(4, t.CharactersLine, x, width, font, min, bold: false),
            c.CodeBlock(3, BarcodeContent(t.Dpi), x, width, Math.Clamp(font * 2.6, 4, 15), humanReadable: font >= 2.4, center: false)
                ?? c.CodeBlock(3, ShortBarcodeContent(t.Dpi), x, width, Math.Clamp(font * 2.6, 4, 15), humanReadable: font >= 2.4, center: false),
        ];
    }

    // ================= Großes Hoch- oder Quadratformat =================

    /// <summary>
    /// Hochformat: Logo, Überschrift, Werbetext, großer QR-Code, Prüfteile und Fußzeile untereinander. Fast quadratisch:
    /// Kopf mit Logo und Werbetext, darunter QR-Code und Prüfteile nebeneinander, unten die Fußzeile.
    /// </summary>
    private static List<LabelItem> Poster(TestLabelComposer c, TestLabelArea area, Texts t, bool withQr)
    {
        var items = new List<LabelItem>();
        double unit = Math.Clamp(area.Width / 30, 2, 5);
        double main = Footer(c, area, unit, items);
        double x = area.X, w = area.Width;
        if (area.Height >= 1.3 * area.Width)
        {
            double font = unit * 0.95, tight = unit * 0.35;
            TestLabelBlock? Promo(bool body) => TestLabelComposer.Group(4, unit * 0.6,
                Named(c.TextBlockAt(0, PrinterStrings.Printers_TestLabel_Headline, x, w, unit * 1.9, 2, bold: true, TextAlign.Center, maxLines: 2), HeadlineName),
                body ? Named(c.TextBlockAt(0, PrinterStrings.Printers_TestLabel_Promo, x + w * 0.05, w * 0.9, unit * 1.1, 1.6, bold: false, TextAlign.Center, maxLines: 3), PromoName) : null);
            TestLabelBlock? Tech(int level) => TestLabelComposer.Group(5, tight,
                level >= 2 ? c.TextBlockAt(0, PrinterStrings.Printers_TestLabel_Title, x, w, font * 1.1, 1.6, bold: true, TextAlign.Center) : null,
                level >= 1 ? c.TextBlockAt(0, t.PrinterLine, x, w, font, 1.4, bold: false, TextAlign.Center, maxLines: 2) : null,
                c.TextBlockAt(0, t.LanguageLine, x, w, font, 1.4, bold: false, TextAlign.Center, maxLines: 2),
                level >= 2 ? c.TextBlockAt(0, t.PrintedLine, x, w, font, 1.4, bold: false, TextAlign.Center) : null,
                c.TextBlockAt(0, t.CharactersLine, x, w, font, 1.4, bold: false, TextAlign.Center));
            var blocks = new List<TestLabelBlock?> { TestLabelComposer.LogoBlock(1, x, w, w * 0.5) };
            blocks.Add(Promo(true) is { } promo ? new TestLabelBlock(promo.Priority, promo.Height, promo.Items) { Fallback = Promo(false) } : null);
            if (withQr && c.Qr(w * 0.42) is { } qr)
            {
                qr.Item.X = Math.Round(x + (w - qr.Side) / 2, 2);
                qr.Item.Y = Math.Round(qr.Quiet, 2);
                blocks.Add(TestLabelComposer.Group(2, 0, new TestLabelBlock(0, qr.Side + 2 * qr.Quiet, [qr.Item]),
                    c.TextBlockAt(0, TestLabelBrand.Domain, x, w, unit, 1.6, bold: false, TextAlign.Center)));
            }
            blocks.Add(Tech(2) is { } tech ? new TestLabelBlock(tech.Priority, tech.Height, tech.Items) { Fallback = Tech(1) is { } less ? new TestLabelBlock(less.Priority, less.Height, less.Items) { Fallback = Tech(0) } : null } : null);
            blocks.Add(c.CodeBlock(3, BarcodeContent(t.Dpi), x, w, Math.Clamp(unit * 2.4, 6, 12), humanReadable: true)
                ?? c.CodeBlock(3, ShortBarcodeContent(t.Dpi), x, w, Math.Clamp(unit * 2.4, 6, 12), humanReadable: true));
            items.AddRange(TestLabelComposer.Stack(blocks, area.Y, main, unit * 0.8, unit * 2.5));
            return items;
        }
        // Fast quadratisch: Kopf über die ganze Breite, darunter QR-Code links und Prüfteile rechts
        double header = Header(c, x, area.Y, w, Math.Min(main * 0.26, w * 0.4 / TestLabelBrand.LogoAspect), unit * 1.5, unit, items);
        double rowTop = area.Y + header + unit * 1.2, rowHeight = main - header - unit * 1.2;
        double techX = x;
        if (withQr && c.Qr(Math.Min(rowHeight, w * 0.45)) is { } square)
        {
            // Die Ruhezone liegt ganz im Inhaltsbereich: Rahmen, Kopf, Adresse und Prüfteile bleiben draußen
            double qrX = x + square.Quiet;
            var caption = c.Text(TestLabelBrand.Domain, qrX, 0, square.Side, unit * 0.9, 1.4, bold: false, TextAlign.Center);
            double captionHeight = caption is null ? 0 : c.Measure(caption, TestLabelBrand.Domain).Height;
            if (caption is not null && square.Side + 2 * square.Quiet + captionHeight > rowHeight + 1e-6) caption = null;
            double block = square.Side + square.Quiet + captionHeight;
            double qrTop = rowTop + Math.Max(square.Quiet, (rowHeight - block + square.Quiet) / 2);
            square.Item.X = Math.Round(qrX, 2);
            square.Item.Y = Math.Round(qrTop, 2);
            items.Add(square.Item);
            if (caption is not null)
            {
                caption.Y = Math.Round(qrTop + square.Side + square.Quiet, 2);
                items.Add(caption);
            }
            techX = x + square.Side + 2 * square.Quiet + unit;
        }
        items.AddRange(Tech(c, techX, rowTop, x + w - techX, rowHeight, t, unit * 0.95, title: true));
        return items;
    }

    // ================= Bogen =================

    /// <summary>
    /// Bogen über den Treiber: Kopf mit Logo, Überschrift und Werbetext, darunter QR-Code und die Prüfteile als Liste mit
    /// Code 128 und Hinweis auf den Rahmen, unten die Fußzeile. Der Rahmen liegt am üblichen Druckbereich des Treibers.
    /// </summary>
    private static List<LabelItem> Sheet(TestLabelComposer c, TestLabelArea area, Texts t, bool withQr)
    {
        var items = new List<LabelItem>();
        double main = Footer(c, area, 4.6, items);
        double x = area.X, w = area.Width;
        double header = Header(c, x, area.Y, w, Math.Min(40, w * 0.32 / TestLabelBrand.LogoAspect), 10, 5.6, items);
        double rule = Math.Max(0.4, Math.Ceiling(300 / c.DotsPerMm) / 100);
        double ruleY = area.Y + header + 10;
        items.Add(new LineItem { X = Math.Round(x, 2), Y = Math.Round(ruleY, 2), LengthMm = Math.Round(w, 2), ThicknessMm = Math.Round(rule, 2) });
        double top = ruleY + rule + 10, height = main - (top - area.Y);
        // Links der QR-Code mit Adresse, rechts die Prüfteile; der Block steht mittig im Platz bis zur Fußzeile
        var row = new List<LabelItem>();
        double techX = x, qrHeight = 0;
        if (withQr && c.Qr(Math.Min(80, w * 0.4)) is { } qr)
        {
            // Die Ruhezone bleibt frei: Adresse darunter, Prüfteile rechts daneben
            qr.Item.X = Math.Round(x + qr.Quiet, 2);
            qr.Item.Y = Math.Round(qr.Quiet, 2);
            row.Add(qr.Item);
            qrHeight = qr.Side + 2 * qr.Quiet;
            if (c.Text(TestLabelBrand.Domain, x + qr.Quiet, qr.Side + 2 * qr.Quiet, qr.Side, 5.5, 3, bold: false, TextAlign.Center) is { } caption)
            {
                row.Add(caption);
                qrHeight = c.Measure(caption, TestLabelBrand.Domain).Bottom;
            }
            techX = x + qr.Side + 2 * qr.Quiet + 12;
        }
        double techWidth = x + w - techX;
        var tech = TestLabelComposer.Group(1, 4.5,
            c.TextBlockAt(0, PrinterStrings.Printers_TestLabel_Title, techX, techWidth, 8.5, 4, bold: true),
            c.TextBlockAt(0, t.PrinterLine, techX, techWidth, 5.6, 3, bold: false, maxLines: 2),
            c.TextBlockAt(0, t.LanguageLine, techX, techWidth, 5.6, 3, bold: false, maxLines: 2),
            c.TextBlockAt(0, t.PrintedLine, techX, techWidth, 5.6, 3, bold: false),
            c.TextBlockAt(0, t.CharactersLine, techX, techWidth, 5.6, 3, bold: false),
            c.CodeBlock(0, BarcodeContent(t.Dpi), techX, techWidth, 18, humanReadable: true, center: false),
            c.TextBlockAt(0, PrinterStrings.Printers_TestLabel_Frame, techX, techWidth, 4.6, 3, bold: false, maxLines: 2));
        if (tech is not null) row.AddRange(tech.Items);
        double rowHeight = Math.Max(qrHeight, tech?.Height ?? 0);
        double y = top + Math.Max(0, (height - rowHeight) / 2.5);
        foreach (var item in row) item.Y = Math.Round(item.Y + y, 2);
        items.AddRange(row);
        return items;
    }
}
