// SPDX-License-Identifier: MIT
using Plakette.Core.Data;
using Plakette.Core.Model;
using Plakette.Core.Printing.Languages;
using Plakette.Core.Rendering;
using Plakette.Tests.Printing.Languages.Independent;
using Plakette.Tests.TestSupport;
using SkiaSharp;

namespace Plakette.Tests.Printing.Languages.BrotherPt;

/// <summary>
/// Spezifikation 0.3 §7 C14 Abnahme 3: Der unabhängige Prüf-Leser (<see cref="BrotherPtReferenceReader"/>, nur aus dem
/// Handbuch geschrieben) dekodiert jedes Golden File zurück – Rahmen ohne Probleme, Zahl der Rasterzeilen, Bild – und das
/// Bild entspricht Punkt für Punkt der Vorschau (Ziel Druck, 180 dpi), in der Lage des Drucks (Verschiebung, 180°) und auf
/// die Bandbreite der Tabelle beschnitten. Die Kopfwerte sind von Hand gerechnet.
/// </summary>
public sealed class BrotherPtGoldenReadTests
{
    /// <summary>mm → Punkte bei 180 dpi, selbst gerechnet (§2.3.1 des Handbuchs; nicht über Units).</summary>
    private static int Dots(double mm) => (int)Math.Round(mm * 180 / 25.4, MidpointRounding.AwayFromZero);

    /// <summary>Die Bytes eines Golden Files (lesbare Form zurück in Bytes).</summary>
    private static byte[] Golden(string name)
    {
        var text = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Printing", "Languages", "Golden", "c14_brotherpt_" + name + ".golden"))
            .Replace("\r\n", "\n", StringComparison.Ordinal);
        var bytes = new List<byte>(text.Length);
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] == '\\' && text[i + 1] == '\\')
            {
                bytes.Add((byte)'\\');
                i++;
            }
            else if (text[i] == '\\' && text[i + 1] == 'x')
            {
                bytes.Add(Convert.ToByte(text.Substring(i + 2, 2), 16));
                i += 3;
            }
            else
            {
                bytes.Add((byte)text[i]);
            }
        }
        return [.. bytes];
    }

    [Theory]
    [MemberData(nameof(C14Documents.Names), MemberType = typeof(C14Documents))]
    public void Golden_File_wird_ohne_Probleme_zurueckgelesen_und_ist_die_Vorschau(string name)
    {
        var item = C14Documents.Get(name);
        var bytes = Golden(name);
        // Das Golden File ist genau die Ausgabe des Erzeugers (sonst wäre Golden_File_je_Fall rot)
        Assert.Equal(BrotherPtWriterTests.Bytes(item), bytes);

        var result = BrotherPtReferenceReader.Read(bytes);
        Assert.Empty(result.Problems);
        Assert.Equal(100, result.InvalidateBytes);
        Assert.Equal(item.Quantity * item.Copies, result.Pages.Count);

        var setup = item.Document.Setup;
        int length = Dots(setup.WidthMm), height = Dots(setup.HeightMm);
        var tape = PtReferenceTape.All.Single(t => Math.Abs(t.Name - setup.HeightMm) < 0.31);
        var engine = LabelDataEngine.ForJob(item.Job(), new FixedClock(new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.FromHours(1))));
        for (int p = 0; p < result.Pages.Count; p++)
        {
            var page = result.Pages[p];
            // Kopfwerte von Hand: Breite n3, Rand 14 (2 mm), TIFF, Rasterzeilen = Länge − 2 · 14
            Assert.Equal((tape.WidthCode, 14, 2, length - 28), (page.WidthMm!.Value, page.Margin!.Value, page.Compression!.Value, page.Lines));
            // ESC i ! 00h: automatische Statusmeldungen an (§2.1 (2) Nr. 2, §4 „ESC i !“; Spezifikation 0.3 §7 C16a Nr. 1)
            Assert.Equal((0x84, 1, 0), (page.ValidFlags!.Value, page.CommandMode!.Value, page.Notification!.Value));

            // Vorschau des Etiketts (bei Zählern das Etikett dieser Seite), in Lage des Drucks, auf die Tabellenbreite beschnitten
            var values = engine.Resolve(item.Copies > 1 ? p / item.Copies : p);
            var preview = Render(item.Document, values);
            Assert.Equal((length, height), (preview.Width, preview.Height));
            var placed = preview.Shifted(Dots(setup.OffsetXMm), Dots(setup.OffsetYMm));
            if (setup.Rotate180) placed = placed.Rotated180();
            Assert.Null(page.Canvas!.Difference(placed.Cropped(0, 0, length, tape.WidthDots)));
            // Nichts Schwarzes fällt unter der Tabellenbreite weg
            Assert.Equal(placed.BlackCount(), page.Canvas!.BlackCount());
        }
    }

    /// <summary>Die Vorschau (Ziel Druck, Punktraster des Sprachkatalogs) als eigene Fläche, Schwelle 128.</summary>
    private static IndependentCanvas Render(LabelDocument document, ResolvedLabel values)
    {
        using var bitmap = LabelRenderer.Render(document, values, new RenderOptions
        {
            Target = RenderTarget.Print,
            DotsPerMm = PrinterLanguageCatalog.Find(PrinterLanguage.BrotherPt)!.DotsPerMm,
            MonochromeThreshold = ReferencePreview.Threshold,
        });
        var canvas = new IndependentCanvas(bitmap.Width, bitmap.Height);
        for (int y = 0; y < bitmap.Height; y++)
            for (int x = 0; x < bitmap.Width; x++)
                canvas[x, y] = Dark(bitmap.GetPixel(x, y));
        return canvas;
    }

    private static bool Dark(SKColor color) => (299 * color.Red + 587 * color.Green + 114 * color.Blue) / 1000 < ReferencePreview.Threshold;
}
