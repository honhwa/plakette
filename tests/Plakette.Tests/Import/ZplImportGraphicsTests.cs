// SPDX-License-Identifier: MIT
using System.IO.Compression;
using Plakette.Core.Extensibility;
using Plakette.Core.Import.Zpl;
using Plakette.Core.Model;
using static Plakette.Tests.Import.ZplImportSupport;

namespace Plakette.Tests.Import;

/// <summary>B12: Grafikbefehle (^GB, ^GC, ^GE, ^GD) und Grafiken (^GF A/B, Z64/B64, ASCII-Kompression, ~DG/^XG, ~DY/^IM) mit Grenzen.</summary>
public sealed class ZplImportGraphicsTests
{
    private static double Mm(int dots) => Units.ToMm(dots, 203);

    [Fact]
    public void GB_wird_Linie_oder_Rechteck()
    {
        var items = ImportZpl("^XA^PW400^LL400^FO10,10^GB300,3,3^FS^FO10,20^GB4,200,4^FS^FO50,50^GB100,80,5,W,3^FS^FO200,200^GB50,50,50^FS^XZ").Document.Items;
        var horizontal = Assert.IsType<LineItem>(items[0]);
        Assert.Equal(Mm(300), horizontal.LengthMm, 9);
        Assert.Equal(Mm(3), horizontal.ThicknessMm, 9);
        Assert.Equal(0, horizontal.Angle);
        var vertical = Assert.IsType<LineItem>(items[1]);
        Assert.Equal(90, vertical.Angle);
        Assert.Equal(Mm(200), vertical.LengthMm, 9);
        var box = Assert.IsType<RectangleItem>(items[2]);
        Assert.Equal(LineStyle.Erase, box.OutlineStyle);
        Assert.Equal(3, box.Rounding);
        Assert.Equal(Mm(5), box.ThicknessMm, 9);
        var filled = Assert.IsType<RectangleItem>(items[3]);
        Assert.Equal(Mm(50), filled.ThicknessMm, 9);
    }

    [Fact]
    public void Kreis_Ellipse_und_schraege_Linie()
    {
        var doc = ImportZpl("^XA^PW600^LL600^FO10,10^GC100,4^FS^FO200,10^GE150,80,3^FS^FO10,200^GD120,180,5,B,L^FS^FO300,200^GD120,180,5,B,R^FS^XZ").Document;
        var circle = Assert.IsType<EllipseItem>(doc.Items[0]);
        Assert.Equal(circle.WidthMm, circle.HeightMm);
        var ellipse = Assert.IsType<EllipseItem>(doc.Items[1]);
        Assert.Equal(Mm(150), ellipse.WidthMm, 9);
        var left = Assert.IsType<LineItem>(doc.Items[2]);
        var right = Assert.IsType<LineItem>(doc.Items[3]);
        Assert.InRange(left.Angle, 30, 90);
        Assert.InRange(right.Angle, 90, 150);
        // Plakette schreibt dieselben ^GD zurück
        string zpl = ToZpl(doc);
        Assert.Contains("^GD120,180,5,B,L", zpl, StringComparison.Ordinal);
        Assert.Contains("^GD120,180,5,B,R", zpl, StringComparison.Ordinal);
    }

    /// <summary>Die Punkte eines Bildobjekts im gerenderten Etikett.</summary>
    private static bool[,] Pixels(LabelDocument doc) => Raster(doc);

    [Fact]
    public void GFA_Hex_ASCII_Kompression_B64_und_Z64_ergeben_dieselben_Punkte()
    {
        var raw = new byte[4 * 8];
        for (int i = 0; i < raw.Length; i++) raw[i] = (byte)(i % 3 == 0 ? 0xF0 : 0x0F);
        string hex = Convert.ToHexString(raw);
        string b64 = Convert.ToBase64String(raw);
        using var buffer = new MemoryStream();
        using (var z = new ZLibStream(buffer, CompressionLevel.Optimal, leaveOpen: true)) z.Write(raw);
        string z64 = Convert.ToBase64String(buffer.ToArray());
        string Label(string data) => "^XA^PW100^LL50^FO8,8^GFA,32,32,4," + data + "^FS^XZ";
        var reference = Pixels(ImportZpl(Label(hex)).Document);
        Assert.True(Black(reference) > 0);
        Assert.Equal(0, Difference(reference, Pixels(ImportZpl(Label(":B64:" + b64 + ":ABCD")).Document)));
        Assert.Equal(0, Difference(reference, Pixels(ImportZpl(Label(":Z64:" + z64 + ":ABCD")).Document)));
        // Binär (^GFB): dieselben Bytes direkt
        var binary = ImportZpl([.. "^XA^PW100^LL50^FO8,8^GFB,32,32,4,"u8.ToArray(), .. raw, .. "^FS^XZ"u8.ToArray()]).Document;
        Assert.Equal(0, Difference(reference, Pixels(binary)));
    }

    [Fact]
    public void ASCII_Kompression_mit_Wiederholung_Zeilenende_und_Zeilenkopie()
    {
        // 2 Bytes je Zeile, 4 Zeilen: „HF“ = FF, „!“ = Rest schwarz, „:“ = Zeile wie vorher, fehlende Zeilen weiß
        Assert.Equal(GraphicDecode.Ok, ZplGraphics.Decode("HFF0!:", false, 8, 2, 100, 100, out var bitmap));
        Assert.Equal([0xFF, 0xF0, 0xFF, 0xFF, 0xFF, 0xFF, 0x00, 0x00], bitmap!.Bits);
        Assert.Equal(GraphicDecode.Ok, ZplGraphics.Decode("gF", false, 8, 2, 100, 100, out var repeated));
        Assert.All(repeated!.Bits, b => Assert.Equal(0xFF, b));
    }

    [Fact]
    public void Abgelegte_Grafik_mit_Vergroesserung_und_Speicherort()
    {
        var doc = ImportZpl("~DGE:LOGO.GRF,8,1,FF00FF00FF00FF00\n^XA^PW100^LL100^FO10,10^XGE:LOGO.GRF,2,3^FS^FO50,10^XGLOGO^FS^XZ").Document;
        var images = doc.Items.Cast<ImageItem>().ToList();
        Assert.Equal(2, images.Count);
        Assert.Equal(PrinterStorage.Flash, images[0].StoreInPrinter);
        Assert.Equal(Mm(16), images[0].WidthMm, 9);
        Assert.Equal(Mm(24), images[0].HeightMm, 9);
        // Ohne Laufwerk findet ^XG die Grafik auf E: (wie der Drucker); vergrößert ist es ein anderes Bild
        Assert.Equal(PrinterStorage.Flash, images[1].StoreInPrinter);
        Assert.Equal(Mm(8), images[1].WidthMm, 9);
        Assert.Equal(2, doc.Assets.Count);
        Assert.Equal(DitherMode.Threshold, images[0].DitherMode);
    }

    [Fact]
    public void Fehlende_abgelegte_Grafik_steht_im_Bericht()
    {
        var result = ImportZpl("^XA^FO10,10^XGR:FEHLT.GRF,1,1^FS^FO10,40^A0N,30,30^FDx^FS^XZ");
        Assert.Contains(result.Report.Entries, e => e.Code == "graphic.missing" && e.Arguments[0] == "R:FEHLT.GRF");
    }

    [Fact]
    public void DY_mit_GRF_und_PNG_wird_Bild_fuer_IM()
    {
        using var png = new SkiaSharp.SKBitmap(16, 8);
        png.Erase(SkiaSharp.SKColors.Black);
        using var image = SkiaSharp.SKImage.FromBitmap(png);
        using var data = image.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
        string hex = Convert.ToHexString(data.ToArray());
        var doc = ImportZpl("~DYR:BILD,P,P," + data.Size + ",0," + hex + "\n~DYR:ROH,A,G,8,1,FFFFFFFFFFFFFFFF\n"
            + "^XA^PW200^LL100^FO10,10^IMR:BILD.PNG^FS^FO50,10^IMR:ROH.GRF^FS^XZ").Document;
        Assert.Equal(2, doc.Items.OfType<ImageItem>().Count());
        Assert.Equal(Mm(16), ((ImageItem)doc.Items[0]).WidthMm, 9);
    }

    [Fact]
    public void Schrift_in_DY_bleibt_Verweis()
    {
        var result = ImportZpl("~DYE:HAUS,B,T,4,0,ABCD\n^XA^FO1,1^A0N,30,30^FDx^FS^XZ");
        Assert.Contains(result.Report.Entries, e => e.Code == "font.download" && e.Arguments[0] == "E:HAUS.TTF");
    }

    [Fact]
    public void Zu_grosse_Grafik_wird_abgelehnt_ohne_Speicher_anzulegen()
    {
        // Angekündigt: 2 GB mit 3 Bytes Daten – geprüft vor dem Anlegen
        var result = ImportZpl("~DGR:BOMBE.GRF,2000000000,1000,FFF\n^XA^FO1,1^GFA,2000000000,2000000000,5000,FF^FS^FO1,50^A0N,30,30^FDRest^FS^XZ");
        Assert.Equal(2, result.Report.Entries.Count(e => e.Code == "graphic.tooLarge" && e.Outcome == ImportOutcome.Missing));
        Assert.IsType<TextItem>(Assert.Single(result.Document.Items));
    }

    [Fact]
    public void Z64_Bombe_wird_nicht_weiter_entpackt()
    {
        // 50 MB Nullen, komprimiert wenige KB, angekündigt aber nur 32 Bytes
        using var buffer = new MemoryStream();
        using (var z = new ZLibStream(buffer, CompressionLevel.Optimal, leaveOpen: true))
        {
            var zeros = new byte[1 << 20];
            for (int i = 0; i < 50; i++) z.Write(zeros);
        }
        string z64 = Convert.ToBase64String(buffer.ToArray());
        Assert.Equal(GraphicDecode.TooLarge, ZplGraphics.Decode(":Z64:" + z64 + ":0000", false, 32, 4, 100, 100, out _));
        var result = ImportZpl("^XA^FO1,1^GFA,32,32,4,:Z64:" + z64 + ":0000^FS^FO1,50^A0N,30,30^FDRest^FS^XZ");
        Assert.Contains(result.Report.Entries, e => e.Code == "graphic.tooLarge");
    }

    [Fact]
    public void Kaputte_Grafikdaten_stehen_im_Bericht()
    {
        var result = ImportZpl("^XA^FO1,1^GFA,8,8,2,XYZ^FS^FO1,1^GFA,8,8,2,:B64:%%%:0^FS^FO1,1^GFC,8,8,2,12345678^FS^FO1,50^A0N,30,30^FDx^FS^XZ");
        Assert.Equal(2, result.Report.Entries.Count(e => e.Code == "graphic.invalid"));
        Assert.Contains(result.Report.Entries, e => e.Code == "graphic.format");
    }

    [Fact]
    public void Summe_der_Grafiken_ist_begrenzt()
    {
        // Jede Grafik für sich erlaubt, zusammen über der (hier kleinen) Grenze
        var zpl = "^XA^PW100^LL100" + string.Concat(Enumerable.Repeat("^FO0,0^GFA,400,400,10,!^FS", 5)) + "^XZ";
        var report = new ImportReport(ZplImporter.ImporterId, "test.zpl");
        var doc = new ZplInterpreter(System.Text.Encoding.ASCII.GetBytes(zpl), 203, true, System.Globalization.CultureInfo.InvariantCulture, report, graphicBudget: 1000)
            .Run("test.zpl", CancellationToken.None);
        Assert.Equal(2, doc.Labels[0].MainPage.Items.Count);
        Assert.Equal(3, report.Entries.Count(e => e.Code == "graphic.budget"));
    }
}
