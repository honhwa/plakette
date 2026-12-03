// SPDX-License-Identifier: MIT
using Plakette.Core.Data;
using Plakette.Core.Model;
using Plakette.Core.Printing;
using Plakette.Core.Printing.Languages;
using Plakette.Core.Printing.TestLabels;
using Plakette.Core.Rendering;
using SkiaSharp;

namespace Plakette.UI.Printers;

/// <summary>
/// Teil von <c>--screenshots</c>: das Testetikett für jedes Format der Auswahl als PNG (<c>testetikett-&lt;format&gt;.png</c>),
/// gerendert wie gedruckt – im Punktraster der Druckersprache, 1 Bit mit fester Schwelle –, vergrößert in ganzen Pixeln und mit
/// grauem Rand, damit die Kante des Etiketts zu sehen ist, dazu als Vorlage (<c>testetikett-&lt;format&gt;.plakette</c>) und
/// einmal die neutrale Fassung ohne Werbung (<c>-neutral</c>). Nur Demo-Drucker, nichts wird gesendet.
/// </summary>
internal static class TestLabelScreenshots
{
    /// <summary>Fester Zeitpunkt, damit die Bilder auf jedem Rechner gleich sind.</summary>
    private static readonly DateTimeOffset s_time = new(2026, 12, 3, 9, 30, 0, TimeSpan.FromHours(1));

    /// <summary>
    /// Die gezeigten Drucker und Formate: alle Etiketten (ZPL, 203 dpi), Bänder (P-touch), die gängigen Rollen (QL), Belegrollen
    /// (CPCL) und Bogen (Raster).
    /// </summary>
    internal static IReadOnlyList<(string Name, PrinterDefinition Printer, string Format)> Shots
    {
        get
        {
            var name = Core.Resources.PrinterStrings.Printers_Demo_Name;
            var zpl = new PrinterDefinition("shot-zpl", name, PrinterKind.File, "demo.zpl", 203);
            var pt = new PrinterDefinition("shot-pt", name, PrinterKind.File, "demo.bin") { Language = PrinterLanguage.BrotherPt };
            var ql = new PrinterDefinition("shot-ql", name, PrinterKind.File, "demo.bin", 300) { Language = PrinterLanguage.BrotherQl };
            var sheet = new PrinterDefinition("shot-sheet", name, PrinterKind.File, "demo.pdf", 300) { Language = PrinterLanguage.Raster };
            var mobile = new PrinterDefinition("shot-cpcl", name, PrinterKind.File, "demo.cpcl", 203) { Language = PrinterLanguage.Cpcl };
            var list = new List<(string, PrinterDefinition, string)>();
            // Alle Bänder, die gängigen Rollen des QL, alle Etikettengrößen, die Belegrollen und die Bogen
            foreach (var format in TestLabelFormats.For(pt)) list.Add(("band-" + format.Key["tape-".Length..], pt, format.Key));
            foreach (var key in new[] { "ql-17x54", "ql-29x90", "ql-62", "ql-62x29", "ql-62x100" })
                if (TestLabelFormats.For(ql).Any(f => f.Key == key)) list.Add((key, ql, key));
            foreach (var format in TestLabelFormats.For(zpl)) list.Add((format.Key == "105x148" ? "a6" : format.Key, zpl, format.Key));
            foreach (var format in TestLabelFormats.For(mobile).Where(f => f.Media == MediaType.Continuous)) list.Add((format.Key, mobile, format.Key));
            list.Add(("a4", sheet, "a4"));
            list.Add(("letter", sheet, "letter"));
            return list;
        }
    }

    /// <summary>Schreibt die Bilder nach <paramref name="folder"/>; gibt ihre Zahl zurück.</summary>
    public static int Write(string folder)
    {
        Directory.CreateDirectory(folder);
        int written = 0;
        foreach (var (name, printer, format) in Shots)
        {
            var document = TestLabelFormats.Create(printer, s_time, TestLabelFormats.Resolve(printer, format));
            using var png = Render(document, printer.Language);
            File.WriteAllBytes(Path.Combine(folder, $"testetikett-{name}.png"), png.ToArray());
            Core.Format.LabelFile.Save(document, Path.Combine(folder, $"testetikett-{name}.plakette"));
            written++;
        }
        // Die neutrale Fassung (Einstellung TestLabelBranding aus) an einem Beispiel
        var neutralPrinter = Shots.First(s => s.Name == "100x50").Printer;
        var neutral = TestLabelFormats.Create(neutralPrinter, s_time, TestLabelFormats.Resolve(neutralPrinter, "100x50"), branded: false);
        using (var png = Render(neutral, neutralPrinter.Language))
            File.WriteAllBytes(Path.Combine(folder, "testetikett-100x50-neutral.png"), png.ToArray());
        return written + 1;
    }

    /// <summary>Das Etikett als PNG: wie gedruckt gerastert, auf mindestens 700 Pixel vergrößert, mit grauem Rand.</summary>
    internal static SKData Render(LabelDocument document, PrinterLanguage language)
    {
        var options = new RenderOptions { MonochromeThreshold = 128, DotsPerMm = PrinterLanguageCatalog.Find(language)?.DotsPerMm };
        using var label = LabelRenderer.Render(document, ResolvedLabel.Empty, options);
        int scale = Math.Max(1, (int)Math.Ceiling(700.0 / Math.Max(label.Width, label.Height)));
        const int margin = 24;
        using var image = new SKBitmap(label.Width * scale + 2 * margin, label.Height * scale + 2 * margin);
        using (var canvas = new SKCanvas(image))
        {
            canvas.Clear(new SKColor(0xE6, 0xE6, 0xE6));
            using var source = SKImage.FromBitmap(label);
            canvas.DrawImage(source, new SKRect(margin, margin, margin + label.Width * scale, margin + label.Height * scale),
                new SKSamplingOptions(SKFilterMode.Nearest), null);
        }
        return image.Encode(SKEncodedImageFormat.Png, 100);
    }
}
