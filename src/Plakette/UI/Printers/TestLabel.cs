// SPDX-License-Identifier: MIT
using System.Globalization;
using Plakette.Core.Data;
using Plakette.Core.Format;
using Plakette.Core.Model;
using Plakette.Core.Printing;
using Plakette.Core.Printing.Languages;
using Plakette.Core.Rendering;
using Plakette.Core.Resources;

namespace Plakette.UI.Printers;

/// <summary>
/// Das feste, kleine Testetikett der Seite Drucker (Spezifikation §9.3): 50 × 25 mm mit Rahmen, Titel, Name des
/// Druckers, dpi und Zeitpunkt sowie einem waagrecht mittigen Code 128 – immer im dpi des Druckers, damit Größe und
/// Schärfe stimmen. Bei einem Drucker mit Brother QL-Raster (Spezifikation 0.3 §7 C4) liegt dasselbe Etikett mittig auf dem
/// 62-mm-Endlosband mit 300 dpi (<see cref="BrotherQlMedia.TestLabelSetup"/>), denn 50 × 25 mm gibt es dort nicht. Bei
/// Brother P-touch-Raster (§7 C14) ist es ein eigenes, flaches Etikett auf 64 mm des Bandes, das auf der Druckerkarte
/// gewählt ist (Vorgabe 12 mm, <see cref="BrotherPtMedia.TestLabelSetup"/>): Rahmen, Titel, Name, dpi und Zeitpunkt, soweit
/// sie quer passen, ohne Barcode (zu wenig Höhe).
/// </summary>
internal static class TestLabel
{
    /// <summary>Breite in mm (passt auf Rollen ab 2 Zoll).</summary>
    public const double WidthMm = 50;

    /// <summary>Höhe in mm.</summary>
    public const double HeightMm = 25;

    /// <summary>Abstand des Rahmens vom Rand des Etiketts in mm.</summary>
    public const double FrameMm = 1;

    /// <summary>Strichstärke des Rahmens in mm.</summary>
    public const double FrameThicknessMm = 0.3;

    /// <summary>
    /// Baut das Testetikett für <paramref name="printer"/> zum Zeitpunkt <paramref name="now"/>; <paramref name="tapeMm"/>
    /// ist bei Brother P-touch die Breite des eingelegten Bandes (auf der Druckerkarte gewählt; null = 12 mm), sonst ohne
    /// Bedeutung.
    /// </summary>
    public static LabelDocument Create(PrinterDefinition printer, DateTimeOffset now, double? tapeMm = null)
    {
        // Spezifikation 0.3 §7 C14: Brother P-touch druckt auf Band (Höhe = Bandbreite), eigenes Testetikett
        if (PrinterLanguages.Fixed(printer) == PrinterLanguage.BrotherPt) return PtouchLabel(printer, now, tapeMm);
        // Spezifikation 0.3 §7 C4: Brother QL druckt nur Medien seiner Tabelle (nur 300 dpi, Rand ringsum)
        bool brotherQl = PrinterLanguages.Fixed(printer) == PrinterLanguage.BrotherQl;
        int dpi = brotherQl ? BrotherQlMedia.Dpi : LabelValidator.NearestDpi(printer.Dpi);
        const double left = 3, boxWidth = WidthMm - 2 * left;
        var details = string.Format(CultureInfo.CurrentCulture, PrinterStrings.Printers_TestLabel_Details, dpi, now.ToString("g", CultureInfo.CurrentCulture));
        var barcode = new BarcodeItem
        {
            Y = 13.2, Symbology = Symbology.Code128, Content = BarcodeContent(dpi), HeightMm = 6,
            ModuleWidthDots = ModuleDots(dpi), HumanReadable = HumanReadablePosition.Below,
        };
        // Waagrecht mittig: so bleibt zum Rahmen links und rechts weit mehr als die Ruhezone von 10 Modulen, die
        // Handscanner brauchen (der Rahmen direkt neben den Strichen würde sonst als Strich gelesen)
        int barcodeDots = LabelLayout.Measure(barcode, barcode.Content, dpi).Bounds.Width;
        barcode.X = Math.Round((WidthMm - Units.ToMm(barcodeDots, dpi)) / 2, 2);
        var document = new LabelDocument
        {
            Setup = new LabelSetup { WidthMm = WidthMm, HeightMm = HeightMm, Dpi = dpi },
            Items =
            [
                new RectangleItem { X = FrameMm, Y = FrameMm, WidthMm = WidthMm - 2 * FrameMm, HeightMm = HeightMm - 2 * FrameMm, ThicknessMm = FrameThicknessMm, Rounding = 1 },
                // Grafikschrift: Name und Übersetzungen dürfen jede Schrift enthalten (Druckerschrift 0 kann nur Latein)
                Text(left, 2.4, 3.0, boxWidth, PrinterStrings.Printers_TestLabel_Title, bold: true),
                Text(left, 6.4, 2.4, boxWidth, printer.Name, bold: false),
                Text(left, 9.4, 2.4, boxWidth, details, bold: false),
                barcode,
            ],
        };
        if (brotherQl)
        {
            // Dasselbe Testetikett mittig auf dem 62-mm-Endlosband, ganz im Druckbereich
            document.Setup = BrotherQlMedia.TestLabelSetup();
            foreach (var item in document.Items)
            {
                item.X += BrotherQlMedia.TestLabelShiftX;
                item.Y += BrotherQlMedia.TestLabelShiftY;
            }
        }
        return LabelValidator.Normalize(document);
    }

    /// <summary>
    /// Das Testetikett für Brother P-touch (§7 C14): 64 mm des Bandes <paramref name="tapeMm"/> (ohne Angabe 12 mm,
    /// <see cref="BrotherPtMedia.TestLabelTape"/>). Rahmen und Texte liegen ganz im Druckbereich des Bandes: quer zwischen
    /// Breitenversatz und Druckbreite der Bandtabelle (§2.3.2 (a), Punkte bei 180 dpi), entlang nach dem Vorschub von 2 mm
    /// (§2.3.3). Es stehen so viele Zeilen darauf, wie quer passen (6 mm: Titel; 9 mm: Titel und Angaben; ab 12 mm dazu der
    /// Name); auf breitem Band werden sie größer. Gedruckt wird mit 180 dpi; die Auflösung des Etiketts ist die des Druckers.
    /// </summary>
    private static LabelDocument PtouchLabel(PrinterDefinition printer, DateTimeOffset now, double? tapeMm)
    {
        int dpi = LabelValidator.NearestDpi(printer.Dpi);
        var tape = BrotherPtMedia.TestLabelTape(tapeMm);
        var setup = BrotherPtMedia.TestLabelSetup(dpi, tape);
        var details = string.Format(CultureInfo.CurrentCulture, PrinterStrings.Printers_TestLabel_Details, BrotherPtMedia.Dpi, now.ToString("g", CultureInfo.CurrentCulture));
        // Druckbereich quer zum Band in mm (Etikettkoordinaten, BrotherPtMedia.DesignWindow ohne Verschiebung)
        double top = tape.OffsetDots / BrotherPtLanguage.DotsPerMm, height = tape.PrintDots / BrotherPtLanguage.DotsPerMm;
        // Rahmen 0,4 mm innerhalb des Druckbereichs (gut zwei Punkte Abstand bei 180 dpi), Text 0,3 mm innerhalb des Rahmens
        const double inset = 0.4, gap = 0.3, lineGap = 0.4, left = 4, boxWidth = 55;
        double inner = height - 2 * (inset + FrameThicknessMm + gap);
        (string Text, double Height, bool Bold) title = (PrinterStrings.Printers_TestLabel_Title, 2.4, true);
        (string, double, bool) name = (printer.Name, 2.2, false), info = (details, 2.2, false);
        List<(string Text, double Height, bool Bold)> lines = [title, name, info];
        // Höhe der Zeilen mit Abständen; dazu ein Drittel der letzten Zeile, denn Unterlängen (g, p, y) reichen unter sie
        static double Needed(List<(string Text, double Height, bool Bold)> l) => l.Sum(x => x.Height) + (l.Count - 1) * lineGap + l[^1].Height / 3;
        // Etwas kleiner (bis 85 %) ist besser als eine Zeile weniger
        if (Needed(lines) * 0.85 > inner) lines = [title, info];
        if (Needed(lines) * 0.85 > inner) lines = [(title.Text, Math.Min(title.Height, inner * 3 / 4), true)];
        // Auf breitem Band größer (höchstens das 1,5-Fache, damit die Zeilen in die Länge des Etiketts passen), mittig
        double scale = Math.Clamp(inner / Needed(lines), 0.85, 1.5);
        double y = top + inset + FrameThicknessMm + gap + (inner - Needed(lines) * scale) / 2;
        var items = new List<LabelItem>
        {
            new RectangleItem { X = 2.6, Y = Math.Round(top + inset, 2), WidthMm = setup.WidthMm - 5.2, HeightMm = Math.Round(height - 2 * inset, 2), ThicknessMm = FrameThicknessMm, Rounding = 1 },
        };
        // Gemessen wird im Raster des Drucks (180 dpi), denn so wird das Testetikett gedruckt
        var pitch = BrotherPtLanguage.Info.Pitch(dpi);
        foreach (var (text, lineHeight, bold) in lines)
        {
            // Passt die vergrößerte Zeile nicht in die Box (lange Übersetzung, z. B. Spanisch), wird sie schrittweise
            // kleiner, statt dass Wörter still entfallen; höchstens bis auf 1,5 mm
            double h = Math.Round(lineHeight * scale, 2);
            var item = Text(left, Math.Round(y, 2), h, boxWidth, text, bold);
            while (h > MinPtouchTextMm && !Fits(item, text, pitch))
            {
                h = Math.Max(MinPtouchTextMm, Math.Round(h - 0.1, 2));
                item = Text(left, Math.Round(y, 2), h, boxWidth, text, bold);
            }
            items.Add(item);
            y += (lineHeight + lineGap) * scale;
        }
        return LabelValidator.Normalize(new LabelDocument { Setup = setup, Items = [.. items] });
    }

    /// <summary>
    /// Inhalt des Barcodes: „TEST“ und dpi, z. B. „TEST-300“ (ASCII, für jeden Code-128-Leser) – kurz, damit neben dem
    /// Barcode genug Ruhezone bleibt.
    /// </summary>
    public static string BarcodeContent(int dpi) => string.Create(CultureInfo.InvariantCulture, $"TEST-{dpi}");

    /// <summary>Modulbreite in Punkten: überall etwa 0,25 mm (203 dpi: 2, 300 dpi: 3, 600 dpi: 6).</summary>
    public static int ModuleDots(int dpi) => Math.Clamp((int)Math.Round(dpi * 2 / 203.0, MidpointRounding.AwayFromZero), BarcodeItem.MinModuleDots, BarcodeItem.MaxModuleDots);

    /// <summary>Der Auftrag: ein Etikett, eine Kopie, ohne Variablen (<paramref name="tapeMm"/> wie bei <see cref="Create"/>).</summary>
    public static PrintJob Job(PrinterDefinition printer, DateTimeOffset now, double? tapeMm = null) =>
        new(Create(printer, now, tapeMm), 1, 1, new Dictionary<string, string>(), new Dictionary<string, long>());

    /// <summary>Kleinste Schrifthöhe der Zeilen des P-touch-Testetiketts in mm, wenn eine Zeile verkleinert werden muss.</summary>
    private const double MinPtouchTextMm = 1.5;

    /// <summary>Passt <paramref name="text"/> (der Inhalt von <paramref name="item"/>) ganz in die Box (keine Zeile entfällt, kein Wort getrennt)?</summary>
    internal static bool Fits(TextItem item, string text, DotPitch pitch)
    {
        var block = TextBlock.Create(item, text, pitch);
        return !block.Overflowed && !block.BrokeWord;
    }

    private static TextItem Text(double x, double y, double heightMm, double boxWidthMm, string text, bool bold) => new()
    {
        X = x,
        Y = y,
        Content = Template.Escape(text),
        Font = TextFont.Graphic,
        Bold = bold,
        FontHeightMm = heightMm,
        BoxWidthMm = boxWidthMm,
        MaxLines = 1,
    };
}
