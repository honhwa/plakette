// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Text;
using Plakette.Core.Data;
using Plakette.Core.Model;
using Plakette.Core.Printing;
using Plakette.Core.Printing.Languages;
using Plakette.Core.Rendering;

namespace Plakette.Tests.TestSupport;

/// <summary>
/// Quelldokumente und Hilfen der Querprüfungen von C7a (Spezifikation 0.3 §4.7 Nr. 4, §7 C7a): die Dokumente der vorhandenen
/// Golden Files der Sprachen aus 0.2 (<c>b17_*</c>, <c>c1_*_300/600</c>) – nachgebaut aus den Tests, die die Golden Files
/// schreiben, nur mit dem Modell –, weitere Fälle für Grenzen der Sprachen, die Vorschau (Ziel Druck) als Punktbild und
/// das Zurücklesen der lesbaren Golden Files in Bytes.
/// </summary>
public static class C7aDocuments
{
    /// <summary>Die Sprachen aus 0.2 mit eigenem Erzeuger.</summary>
    public static IReadOnlyList<PrinterLanguage> Languages { get; } =
        [PrinterLanguage.Epl2, PrinterLanguage.Cpcl, PrinterLanguage.Tspl, PrinterLanguage.Dpl, PrinterLanguage.Sbpl];

    /// <summary>
    /// Das Muster-Etikett der Golden Files <c>b17_&lt;sprache&gt;</c> (wie <c>PrinterLanguageTests.Sample</c>): 203 dpi,
    /// Schwärzung 20, 4 Zoll/s, Rahmen, Linie, Balken, Text, Barcode; DPL mit 20 × 10 mm, sonst 40 × 20 mm; 2 Kopien.
    /// </summary>
    public static LabelDocument B17(PrinterLanguage language)
    {
        double width = language == PrinterLanguage.Dpl ? 20 : 40, height = language == PrinterLanguage.Dpl ? 10 : 20;
        var doc = Bound(language, 203, width, height);
        doc.Items.AddRange(
        [
            new RectangleItem { Id = "r1", X = 1, Y = 1, WidthMm = width - 2, HeightMm = height - 2, ThicknessMm = 0.5 },
            new LineItem { Id = "l1", X = 3, Y = 9, LengthMm = 20, ThicknessMm = 0.5 },
            new RectangleItem { Id = "f1", X = 30, Y = 3, WidthMm = 4, HeightMm = 4, OutlineStyle = LineStyle.None, FillStyle = FillStyle.Solid },
            new TextItem { Id = "t1", X = 3, Y = 3, Content = "AB12", FontHeightMm = 3 },
            new BarcodeItem { Id = "b1", X = 3, Y = 11, Symbology = Symbology.Code128, Content = "42", HeightMm = 5, HumanReadable = HumanReadablePosition.None },
        ]);
        return doc;
    }

    /// <summary>
    /// Das Etikett der Golden Files <c>c1_&lt;sprache&gt;_&lt;dpi&gt;</c> (wie <c>ResolutionGoldenTests.Sample</c>): 20 × 10 mm,
    /// Schwärzung 20, 4 Zoll/s, Rahmen, Linie, Balken, Text; 2 Kopien.
    /// </summary>
    public static LabelDocument C1(PrinterLanguage language, int dpi)
    {
        var doc = Bound(language, dpi, 20, 10);
        doc.Items.AddRange(
        [
            new RectangleItem { Id = "r1", X = 1, Y = 1, WidthMm = 18, HeightMm = 8, ThicknessMm = 0.5 },
            new LineItem { Id = "l1", X = 3, Y = 6, LengthMm = 12, ThicknessMm = 0.5 },
            new RectangleItem { Id = "f1", X = 15, Y = 2, WidthMm = 3, HeightMm = 3, OutlineStyle = LineStyle.None, FillStyle = FillStyle.Solid },
            new TextItem { Id = "t1", X = 2, Y = 2, Content = "AB", FontHeightMm = 2.5 },
        ]);
        return doc;
    }

    /// <summary>
    /// Ein Etikett, das die Ränder der Sprachen trifft: Balken in der Ecke (0, 0), eine Linie von 0,1 mm (1 Punkt bei
    /// 203 dpi), Maße, die keine ganzen Punkte sind (20,3 × 10,1 mm).
    /// </summary>
    public static LabelDocument Edge(PrinterLanguage language)
    {
        var doc = Bound(language, 203, 20.3, 10.1);
        doc.Items.AddRange(
        [
            new RectangleItem { Id = "f0", X = 0, Y = 0, WidthMm = 3, HeightMm = 2, OutlineStyle = LineStyle.None, FillStyle = FillStyle.Solid },
            new LineItem { Id = "l1", X = 3, Y = 6, LengthMm = 12, ThicknessMm = 0.1 },
            new TextItem { Id = "t1", X = 5, Y = 2, Content = "AB", FontHeightMm = 2.5 },
        ]);
        return doc;
    }

    /// <summary>Ein einfaches Etikett (20 × 10 mm, 203 dpi) mit Abstand zu allen Rändern, für Material und Lage.</summary>
    public static LabelDocument Simple(PrinterLanguage language, Action<LabelSetup>? change = null)
    {
        var doc = Bound(language, 203, 20, 10);
        doc.Items.AddRange(
        [
            new RectangleItem { Id = "r1", X = 1, Y = 1, WidthMm = 18, HeightMm = 8, ThicknessMm = 0.5 },
            new RectangleItem { Id = "f1", X = 2, Y = 2, WidthMm = 3, HeightMm = 2, OutlineStyle = LineStyle.None, FillStyle = FillStyle.Solid },
            new TextItem { Id = "t1", X = 6, Y = 2, Content = "AB", FontHeightMm = 2.5 },
        ]);
        change?.Invoke(doc.Setup);
        return doc;
    }

    /// <summary>Ein Etikett mit Zähler <c>{N}</c> ab 1 (ein Format je Etikett).</summary>
    public static LabelDocument Counter(PrinterLanguage language)
    {
        var doc = Simple(language);
        doc.Variables.Add(new CounterVariable { Name = "N", Start = 1 });
        doc.Items.Add(new TextItem { Id = "c", X = 12, Y = 4, Content = "{N}", FontHeightMm = 2.5 });
        return doc;
    }

    private static LabelDocument Bound(PrinterLanguage language, int dpi, double width, double height)
    {
        var doc = new LabelDocument { Setup = { Dpi = dpi, WidthMm = width, HeightMm = height, Darkness = 20, SpeedIps = 4 } };
        doc.Setup.Printer = new PrinterBinding { Language = language };
        return doc;
    }

    /// <summary>Der Auftrag als Bytes der gebundenen Sprache (der Erzeuger als schwarzer Kasten).</summary>
    public static byte[] Write(LabelDocument document, int quantity, int copies) =>
        PrinterLanguages.WriteJob(Job(document, quantity, copies), new FixedClock(), document.Setup.Printer!.Language);

    private static PrintJob Job(LabelDocument document, int quantity, int copies) =>
        new(document, quantity, copies, new Dictionary<string, string>(), new Dictionary<string, long>());

    /// <summary>Die Bytes des Golden Files <paramref name="name"/> (lesbare Form zurückgewandelt, siehe <c>LanguageGolden</c>).</summary>
    public static byte[] Golden(string name)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Printing", "Languages", "Golden", name + ".golden");
        string text = File.ReadAllText(path, new UTF8Encoding(false)).Replace("\r\n", "\n", StringComparison.Ordinal);
        var bytes = new List<byte>(text.Length);
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c == '\\' && i + 1 < text.Length && text[i + 1] == '\\')
            {
                bytes.Add((byte)'\\');
                i++;
            }
            else if (c == '\\' && i + 3 < text.Length && text[i + 1] == 'x')
            {
                bytes.Add(byte.Parse(text.AsSpan(i + 2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture));
                i += 3;
            }
            else bytes.Add(checked((byte)c));
        }
        return [.. bytes];
    }

    /// <summary>
    /// Die Vorschau (<see cref="LabelRenderer"/>, Ziel Druck, im Punktraster der Sprache) des Etiketts <paramref name="index"/>
    /// als Punktbild [y, x] in der Lage des Drucks: um die Verschiebung versetzt und, wenn eingestellt, um 180° gedreht
    /// (wie ZPL <c>^LH</c> und <c>^POI</c>, siehe <see cref="LabelSetup.OffsetXMm"/>, <see cref="LabelSetup.Rotate180"/>).
    /// </summary>
    public static bool[,] Preview(LabelDocument document, int quantity = 1, int copies = 1, int index = 0)
    {
        var language = document.Setup.Printer?.Language ?? PrinterLanguage.Zpl;
        var info = PrinterLanguageCatalog.Find(language);
        var engine = LabelDataEngine.ForJob(Job(document, quantity, copies), new FixedClock());
        using var bitmap = LabelRenderer.Render(document, engine.Resolve(index), new RenderOptions { DotsPerMm = info?.DotsPerMm });
        var mono = MonoBitmap.From(bitmap);
        double perMm = info?.DotsPerMm(document.Setup.Dpi) ?? Units.DotsPerMm(document.Setup.Dpi);
        int dx = (int)Math.Round(document.Setup.OffsetXMm * perMm, MidpointRounding.AwayFromZero);
        int dy = (int)Math.Round(document.Setup.OffsetYMm * perMm, MidpointRounding.AwayFromZero);
        var dots = new bool[mono.Height, mono.Width];
        for (int y = 0; y < mono.Height; y++)
            for (int x = 0; x < mono.Width; x++)
            {
                int tx = x + dx, ty = y + dy;
                if (mono.Get(x, y) && tx < mono.Width && ty < mono.Height) dots[ty, tx] = true;
            }
        if (!document.Setup.Rotate180) return dots;
        var turned = new bool[mono.Height, mono.Width];
        for (int y = 0; y < mono.Height; y++)
            for (int x = 0; x < mono.Width; x++)
                turned[mono.Height - 1 - y, mono.Width - 1 - x] = dots[y, x];
        return turned;
    }

    /// <summary>Feste Uhr der Querprüfungen.</summary>
    private sealed class FixedClock : IClock
    {
        public DateTimeOffset Now => new(2026, 11, 28, 12, 0, 0, TimeSpan.FromHours(1));
    }
}
