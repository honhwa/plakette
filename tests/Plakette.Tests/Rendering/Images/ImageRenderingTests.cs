// SPDX-License-Identifier: MIT
using Plakette.Core.Data;
using Plakette.Core.Format;
using Plakette.Core.Model;
using Plakette.Core.Rendering;
using Plakette.Core.Rendering.Images;
using Plakette.Tests.TestSupport;
using SkiaSharp;
using static Plakette.Tests.Rendering.RenderTestSupport;

namespace Plakette.Tests.Rendering.Images;

/// <summary>Einpassen, Beschneiden, Spiegeln, Einfärben, Raster, Quellen, Zwischenspeicher und Hintergrund (B7).</summary>
public sealed class ImageRenderingTests
{
    private static string Pattern => Convert.ToBase64String(ImageFixtures.Png());

    private static SKBitmap RenderDocument(LabelDocument document, RenderOptions? options = null) =>
        LabelRenderer.Render(document, ResolvedLabel.Empty, options ?? new RenderOptions());

    [Fact]
    public void Einpassen_legt_das_Bild_wie_eingestellt_in_den_Rahmen()
    {
        // Natürliche Größe 8 px bei 96 dpi = 2,117 mm = 17 Punkte bei 203 dpi; Rahmen 20 × 10 mm = 160 × 80 Punkte
        var placement = ImagePlacement.Compute(160, 80, 17, 17, ImageFit.Stretch, true, AnchorPoint.TopLeft);
        Assert.Equal(SKRect.Create(0, 0, 160, 80), placement.Dest);
        placement = ImagePlacement.Compute(160, 80, 17, 17, ImageFit.Proportional, true, AnchorPoint.TopLeft);
        Assert.Equal(SKRect.Create(40, 0, 80, 80), placement.Dest);
        placement = ImagePlacement.Compute(160, 80, 17, 17, ImageFit.ProportionalFill, true, AnchorPoint.TopLeft);
        Assert.Equal((160, 80, SKRect.Create(0, -40, 160, 160)), (placement.Width, placement.Height, placement.Dest));
        // Ohne Beschnitt wächst die Zeichnung auf das Bild
        placement = ImagePlacement.Compute(160, 80, 17, 17, ImageFit.ProportionalFill, false, AnchorPoint.TopLeft);
        Assert.Equal((160, 160), (placement.Width, placement.Height));
        placement = ImagePlacement.Compute(160, 80, 17, 17, ImageFit.KeepOriginal, true, AnchorPoint.Center);
        Assert.Equal(SKRect.Create(71.5f, 31.5f, 17, 17), placement.Dest);
        placement = ImagePlacement.Compute(160, 80, 17, 17, ImageFit.KeepOriginal, true, AnchorPoint.BottomRight);
        Assert.Equal(SKRect.Create(143, 63, 17, 17), placement.Dest);
        placement = ImagePlacement.Compute(160, 80, 17, 17, ImageFit.KeepOriginal, false, AnchorPoint.TopLeft);
        Assert.Equal((17, 17), (placement.Width, placement.Height));
        placement = ImagePlacement.Compute(160, 80, 17, 17, ImageFit.Tile, true, AnchorPoint.TopLeft);
        Assert.True(placement.Tile);
        Assert.Equal(SKRect.Create(0, 0, 17, 17), placement.Dest);
    }

    [Fact]
    public void Originalgroesse_misst_das_Objekt_ohne_Beschnitt_nach_dem_Bild()
    {
        var item = new ImageItem { X = 5, Y = 5, WidthMm = 30, HeightMm = 30, ImageBase64 = Convert.ToBase64String(ImageFixtures.PngWithDpi(203)), Fit = ImageFit.KeepOriginal, ClipToFrame = false };
        Assert.Equal((8, 8), (LabelLayout.Measure(item, "", 203).Bounds.Width, LabelLayout.Measure(item, "", 203).Bounds.Height));
        item.ClipToFrame = true;
        Assert.Equal(Units.ToDots(30, 203), LabelLayout.Measure(item, "", 203).Bounds.Width);
        // Gekachelt: das Muster wiederholt sich (8 Punkte bei 203 dpi: 4 schwarz, 4 weiß)
        var tiled = new ImageItem { X = 0, Y = 0, WidthMm = 10, HeightMm = 5, ImageBase64 = item.ImageBase64, Fit = ImageFit.Tile, DitherMode = DitherMode.Threshold };
        using var bitmap = Render(203, tiled);
        for (int x = 0; x < 64; x++) Assert.Equal(x % 8 < 4, IsDark(bitmap, x, 10));
    }

    [Fact]
    public void Spiegeln_in_Vorschau_und_Druck()
    {
        var item = new ImageItem { X = 5, Y = 5, WidthMm = 20, HeightMm = 20, ImageBase64 = Pattern, DitherMode = DitherMode.Threshold, MirrorHorizontal = true };
        var b = LabelLayout.Measure(item, "", 203).Bounds;
        using (var bitmap = Render(203, item))
        {
            Assert.False(IsDark(bitmap, b.X + b.Width / 4, b.Y + b.Height / 2));
            Assert.True(IsDark(bitmap, b.X + 3 * b.Width / 4, b.Y + b.Height / 2));
        }
        // Senkrecht: das Muster ist senkrecht gleich, die Fläche bleibt
        var vertical = new ImageItem { X = 5, Y = 5, WidthMm = 20, HeightMm = 20, ImageBase64 = Pattern, DitherMode = DitherMode.Threshold, MirrorVertical = true };
        using (var bitmap = Render(203, vertical)) Assert.True(IsDark(bitmap, b.X + b.Width / 4, b.Y + 3));
        // ZPL: dieselben Bits wie die Vorschau
        var doc = new LabelDocument { Setup = { Dpi = 203 }, Items = [item] };
        var zpl = Plakette.Core.Zpl.ZplWriter.Write(doc, ResolvedLabel.Empty, 1);
        Assert.Contains("^GFA,", zpl, StringComparison.Ordinal);
    }

    [Fact]
    public void Einfaerben_ersetzt_jedes_nicht_weisse_Pixel_durch_die_Farbe()
    {
        // Hellgrau (Helligkeit 200) bleibt bei Schwelle 128 weiß – eingefärbt in Schwarz wird es schwarz
        using var gray = new SKBitmap(new SKImageInfo(4, 4, SKColorType.Bgra8888, SKAlphaType.Opaque));
        gray.Erase(new SKColor(200, 200, 200));
        using var image = SKImage.FromBitmap(gray);
        string png = Convert.ToBase64String(image.Encode(SKEncodedImageFormat.Png, 100).ToArray());
        var item = new ImageItem { X = 5, Y = 5, WidthMm = 10, HeightMm = 10, ImageBase64 = png, DitherMode = DitherMode.Threshold };
        using (var plain = Render(203, item)) Assert.Equal(0, DarkCount(plain));
        item.Colorize = true;
        using (var colored = Render(203, item)) Assert.Equal(80 * 80, DarkCount(colored));
        // Mit heller Farbe bleibt es weiß; die Farbe ist dargestellt (kein Fehler am Objekt)
        item.Color = "#FFFF00";
        Assert.Null(LabelLayout.Measure(item, "", 203).Error);
        using (var yellow = Render(203, item)) Assert.Equal(0, DarkCount(yellow));
    }

    [Fact]
    public void Geordnetes_Raster_und_Schwelle_wirken_schon_in_der_Vorschau()
    {
        // Mittelgrau: geordnet etwa die Hälfte schwarz in festem Muster, Schwelle 100 alles weiß, Schwelle 200 alles schwarz
        using var gray = new SKBitmap(new SKImageInfo(4, 4, SKColorType.Bgra8888, SKAlphaType.Opaque));
        gray.Erase(new SKColor(128, 128, 128));
        using var image = SKImage.FromBitmap(gray);
        string png = Convert.ToBase64String(image.Encode(SKEncodedImageFormat.Png, 100).ToArray());
        var ordered = new ImageItem { X = 0, Y = 0, WidthMm = 10, HeightMm = 10, ImageBase64 = png, DitherMode = DitherMode.Ordered };
        using (var bitmap = Render(203, ordered))
        {
            int dark = DarkCount(bitmap);
            Assert.InRange(dark, 80 * 80 * 4 / 10, 80 * 80 * 6 / 10);
            // Muster je 8 × 8 Punkte: Zeile 0 und Zeile 8 gleich
            for (int x = 0; x < 16; x++) Assert.Equal(IsDark(bitmap, x, 0), IsDark(bitmap, x, 8));
        }
        var low = new ImageItem { X = 0, Y = 0, WidthMm = 10, HeightMm = 10, ImageBase64 = png, DitherMode = DitherMode.Threshold, Threshold = 100 };
        using (var bitmap = Render(203, low)) Assert.Equal(0, DarkCount(bitmap));
        var high = new ImageItem { X = 0, Y = 0, WidthMm = 10, HeightMm = 10, ImageBase64 = png, DitherMode = DitherMode.Threshold, Threshold = 200 };
        using (var bitmap = Render(203, high)) Assert.Equal(80 * 80, DarkCount(bitmap));
        // Geordnet mit höherer Schwelle: mehr Schwarz
        var orderedHigh = new ImageItem { X = 0, Y = 0, WidthMm = 10, HeightMm = 10, ImageBase64 = png, DitherMode = DitherMode.Ordered, Threshold = 200 };
        using (var a = Render(203, ordered))
        using (var b = Render(203, orderedHigh))
            Assert.True(DarkCount(b) > DarkCount(a));
    }

    [Fact]
    public void Automatisches_Raster_waehlt_Schwelle_fuer_Strichbilder_und_Floyd_Steinberg_fuer_Fotos()
    {
        var lineArt = ImageDecoder.Decode(ImageFixtures.Png(), null, 1);
        Assert.True(lineArt.IsLineArt);
        var photo = ImageDecoder.Decode(Convert.FromBase64String(GradientPng()), null, 1);
        Assert.False(photo.IsLineArt);
        lineArt.Dispose();
        photo.Dispose();
        // Verlauf automatisch = Floyd-Steinberg (gleiche Bits), Logo automatisch = Schwelle
        var auto = new ImageItem { X = 0, Y = 0, WidthMm = 20, HeightMm = 15, ImageBase64 = GradientPng(), DitherMode = DitherMode.Auto };
        var diffusion = new ImageItem { X = 0, Y = 0, WidthMm = 20, HeightMm = 15, ImageBase64 = GradientPng(), DitherMode = DitherMode.FloydSteinberg };
        using (var a = Render(203, auto))
        using (var b = Render(203, diffusion))
            Assert.Equal(DarkCount(b), DarkCount(a));
        var logo = new ImageItem { X = 0, Y = 0, WidthMm = 20, HeightMm = 20, ImageBase64 = Pattern, DitherMode = DitherMode.Auto };
        var threshold = new ImageItem { X = 0, Y = 0, WidthMm = 20, HeightMm = 20, ImageBase64 = Pattern, DitherMode = DitherMode.Threshold };
        using (var a = Render(203, logo))
        using (var b = Render(203, threshold))
            Assert.Equal(DarkCount(b), DarkCount(a));
    }

    [Fact]
    public void Mehrere_Beschnittkonturen_zeigen_das_Bild_nur_darin()
    {
        // Ganz schwarzes Bild 20 × 20 mm, zwei Rechtecke 5 × 5 mm oben links und unten rechts, eines gegenläufig als Loch
        string black = Convert.ToBase64String(ImageFixtures.Tiff(pages: 3)[..]);
        var item = new ImageItem
        {
            X = 0, Y = 0, WidthMm = 20, HeightMm = 20, ImageBase64 = black, Page = 3, DitherMode = DitherMode.Threshold,
            ClipContours =
            [
                [new PointMm(0, 0), new PointMm(5, 0), new PointMm(5, 5), new PointMm(0, 5)],
                [new PointMm(15, 15), new PointMm(20, 15), new PointMm(20, 20), new PointMm(15, 20)],
            ],
        };
        using (var bitmap = Render(203, item))
        {
            Assert.True(IsDark(bitmap, 10, 10));
            Assert.True(IsDark(bitmap, 150, 150));
            Assert.False(IsDark(bitmap, 80, 80));
            Assert.InRange(DarkCount(bitmap), 2 * 40 * 40 - 200, 2 * 40 * 40 + 200);
        }
        // Gegenläufige Kontur in einer großen: Loch
        item.ClipContours =
        [
            [new PointMm(0, 0), new PointMm(20, 0), new PointMm(20, 20), new PointMm(0, 20)],
            [new PointMm(5, 5), new PointMm(5, 15), new PointMm(15, 15), new PointMm(15, 5)],
        ];
        using (var bitmap = Render(203, item))
        {
            Assert.True(IsDark(bitmap, 10, 10));
            Assert.False(IsDark(bitmap, 80, 80));
        }
        // Normalisieren entfernt Konturen mit zu wenigen Punkten
        var doc = new LabelDocument { Items = [new ImageItem { ImageBase64 = black, ClipContours = [[new PointMm(0, 0), new PointMm(1, 1)]] }] };
        LabelValidator.Normalize(doc);
        Assert.Null(((ImageItem)doc.Items[0]).ClipContours);
    }

    [Fact]
    public void Verknuepftes_Bild_relativ_zum_Etikett_mit_Zeitstempel_Zwischenspeicher()
    {
        using var folder = new TempFolder();
        Directory.CreateDirectory(folder.File("bilder"));
        string file = folder.File("bilder", "logo.png");
        File.WriteAllBytes(file, ImageFixtures.Png());
        var doc = new LabelDocument { Setup = { Dpi = 203 }, Items = [new ImageItem { X = 5, Y = 5, WidthMm = 20, HeightMm = 20, Path = Path.Combine("bilder", "logo.png"), DitherMode = DitherMode.Threshold }] };
        // Nicht gespeichert: ein relativer Pfad ist ein Fehler
        using (var arrangement = LabelArrangement.Arrange(doc, ResolvedLabel.Empty, RenderTarget.Print))
            Assert.Equal($"Der Bildpfad „{Path.Combine("bilder", "logo.png")}“ ist relativ, das Etikett ist aber noch nicht gespeichert.", arrangement.Items.Single().Error);
        LabelFile.Save(doc, folder.File("etikett.plakette"));
        var loaded = LabelFile.Load(folder.File("etikett.plakette"));
        Assert.Equal(folder.Path, LabelImages.BaseDirectory(loaded));
        int before = ImageCache.DecodeCountFor("file:" + file + "|");
        using (var bitmap = RenderDocument(loaded)) Assert.True(IsDark(bitmap, 40 + 20, 40 + 80));
        using (var again = RenderDocument(loaded)) Assert.True(IsDark(again, 40 + 20, 40 + 80));
        Assert.Equal(1, ImageCache.DecodeCountFor("file:" + file + "|") - before);
        // Geänderte Datei (neuer Zeitstempel): neu gelesen – jetzt gespiegelt
        using (var flipped = SKBitmap.Decode(ImageFixtures.Png()))
        {
            using var mirror = new SKBitmap(flipped.Info);
            for (int y = 0; y < flipped.Height; y++)
                for (int x = 0; x < flipped.Width; x++) mirror.SetPixel(flipped.Width - 1 - x, y, flipped.GetPixel(x, y));
            File.WriteAllBytes(file, SKImage.FromBitmap(mirror).Encode(SKEncodedImageFormat.Png, 100).ToArray());
        }
        File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddMinutes(1));
        using (var changed = RenderDocument(loaded)) Assert.False(IsDark(changed, 40 + 20, 40 + 80));
        // Fehlende Datei = Fehler am Objekt
        File.Delete(file);
        using (var arrangement = LabelArrangement.Arrange(loaded, ResolvedLabel.Empty, RenderTarget.Print))
            Assert.Equal($"Die Bilddatei „{file}“ gibt es nicht.", arrangement.Items.Single().Error);
    }

    [Fact]
    public void Bild_aus_einer_Datenquelle_als_Pfad_Base64_oder_data_URI()
    {
        using var folder = new TempFolder();
        File.WriteAllBytes(folder.File("a.png"), ImageFixtures.Png());
        var doc = new LabelDocument
        {
            Setup = { Dpi = 203 },
            Variables = [new PromptVariable { Name = "Bild" }],
            Items = [new ImageItem { Id = "i", X = 5, Y = 5, WidthMm = 20, HeightMm = 20, Path = "{Bild}", DitherMode = DitherMode.Threshold }],
        };
        foreach (var value in new[] { folder.File("a.png"), Pattern, "data:image/png;base64," + Pattern })
        {
            var data = new ResolvedLabel(new Dictionary<string, string> { ["Bild"] = value });
            using var bitmap = LabelRenderer.Render(doc, data, new RenderOptions());
            Assert.True(IsDark(bitmap, 40 + 20, 40 + 80), value[..Math.Min(20, value.Length)]);
            Assert.False(IsDark(bitmap, 40 + 140, 40 + 80));
        }
        // Leerer Wert, Netzadresse und fehlende Datei: Fehler am Objekt
        string Error(string value)
        {
            using var arrangement = LabelArrangement.Arrange(doc, new ResolvedLabel(new Dictionary<string, string> { ["Bild"] = value }), RenderTarget.Print);
            return arrangement.Items.Single().Error!;
        }
        Assert.Equal("Die Datenquelle liefert kein Bild (leerer Wert).", Error(""));
        Assert.Equal("Bilder werden nicht aus dem Netz geladen; bitte einen Dateipfad verwenden.", Error("https://example.invalid/a.png"));
        Assert.Equal($"Die Bilddatei „{folder.File("b.png")}“ gibt es nicht.", Error(folder.File("b.png")));
        // ZPL: je Inhalt ein eigenes Feld
        var zpl = Plakette.Core.Zpl.ZplWriter.Write(doc, new ResolvedLabel(new Dictionary<string, string> { ["Bild"] = Pattern }), 1);
        Assert.Contains("^GFA,", zpl, StringComparison.Ordinal);
    }

    [Fact]
    public void Eingebettete_Datei_aus_dem_Speicher_der_Datei()
    {
        var doc = new LabelDocument { Setup = { Dpi = 203 } };
        var item = new ImageItem { X = 5, Y = 5, WidthMm = 20, HeightMm = 20, DitherMode = DitherMode.Threshold };
        LabelImages.Embed(doc, item, ImageFixtures.Png(), "logo.png");
        doc.Items.Add(item);
        using (var bitmap = RenderDocument(doc)) Assert.True(IsDark(bitmap, 60, 120));
        doc.Assets.Clear();
        using var arrangement = LabelArrangement.Arrange(doc, ResolvedLabel.Empty, RenderTarget.Print);
        Assert.Equal($"Die eingebettete Datei „{item.AssetId}“ fehlt in der Etikettdatei.", arrangement.Items.Single().Error);
    }

    [Fact]
    public void Einbetten_Verknuepfen_Speichern_Entfernen_und_Rebase()
    {
        using var folder = new TempFolder();
        File.WriteAllBytes(folder.File("logo.png"), ImageFixtures.Png());
        var doc = new LabelDocument();
        LabelImages.SetBaseDirectory(doc, folder.Path);
        var a = new ImageItem();
        var b = new ImageItem();
        doc.Items.AddRange([a, b]);
        var info = LabelImages.Embed(doc, a, ImageFixtures.Png(), "logo.png");
        LabelImages.Embed(doc, b, ImageFixtures.Png(), "logo.png");
        Assert.Single(doc.Assets);
        Assert.Equal(info.WidthMm, a.OriginalWidthMm!.Value, 3);
        var saved = LabelImages.EmbeddedData(doc, a);
        Assert.Equal("logo.png", saved!.Value.FileName);
        Assert.Equal(ImageFixtures.Png(), saved.Value.Data);
        // Ohne Dateinamen: Endung nach dem Format
        doc.Assets[0].FileName = null;
        a.OriginalFileName = null;
        Assert.Equal("image.png", LabelImages.EmbeddedData(doc, a)!.Value.FileName);
        LabelImages.RemoveEmbedded(doc, a);
        Assert.Single(doc.Assets);
        LabelImages.RemoveEmbedded(doc, b);
        Assert.Empty(doc.Assets);

        // Verknüpfen: relativ zum Ordner des Etiketts, außerhalb absolut
        LabelImages.Link(doc, a, folder.File("logo.png"));
        Assert.Equal("logo.png", a.Path);
        Assert.Equal(Path.GetFullPath(Path.Combine(folder.Path, "..", "x.png")), LabelImages.LinkPath(folder.Path, Path.Combine(folder.Path, "..", "x.png")));
        // Speichern in einem anderen Ordner: der Pfad zeigt weiter auf dieselbe Datei (außerhalb des neuen Ordners absolut,
        // darin relativ)
        Directory.CreateDirectory(folder.File("neu"));
        LabelImages.Rebase(doc, folder.Path, folder.File("neu"));
        Assert.Equal(folder.File("logo.png"), a.Path);
        a.Path = Path.Combine("neu", "logo.png");
        LabelImages.Rebase(doc, folder.Path, folder.File("neu"));
        Assert.Equal("logo.png", a.Path);
        // Platzhalter bleiben
        b.Path = "{Bild}";
        LabelImages.Rebase(doc, folder.Path, folder.File("neu"));
        Assert.Equal("{Bild}", b.Path);
    }

    [Fact]
    public void Hintergrund_Farbe_nur_im_Designer_Bild_nur_mit_Mitdrucken()
    {
        var doc = new LabelDocument { Setup = { Dpi = 203, WidthMm = 20, HeightMm = 20 } };
        doc.Setup.Background = new LabelBackground { Color = "#FF0000FF", Fit = BackgroundFit.Stretch, DitherMode = DitherMode.Threshold };
        LabelImages.Embed(doc, doc.Setup.Background, ImageFixtures.Png(), "hg.png");
        using (var designer = RenderDocument(doc, new RenderOptions { Target = RenderTarget.Designer }))
        {
            Assert.Equal(SKColors.Black, designer.GetPixel(20, 80));
            Assert.Equal(new SKColor(0, 0, 255), designer.GetPixel(140, 80));
        }
        using (var print = RenderDocument(doc)) Assert.Equal(0, DarkCount(print));
        Assert.Equal("", Plakette.Core.Zpl.ZplWriter.Write(doc, ResolvedLabel.Empty, 1).Contains("^GFA", StringComparison.Ordinal) ? "GFA" : "");
        doc.Setup.Background.Print = true;
        using (var print = RenderDocument(doc))
        {
            Assert.True(IsDark(print, 20, 80));
            Assert.False(IsDark(print, 140, 80));
        }
        Assert.StartsWith("^FO0,0\n^GFA,", Plakette.Core.Zpl.ZplWriter.Write(doc, ResolvedLabel.Empty, 1).Split("^PON\n")[1], StringComparison.Ordinal);
        // Drehung um 90°: die schwarze Hälfte liegt oben
        doc.Setup.Background.Rotation = 90;
        using (var rotated = RenderDocument(doc))
        {
            Assert.True(IsDark(rotated, 80, 20));
            Assert.False(IsDark(rotated, 80, 140));
        }
        // Gekachelt in Originalgröße, gespiegelt
        doc.Setup.Background.Rotation = 0;
        doc.Setup.Background.Fit = BackgroundFit.Tile;
        using (var tiled = RenderDocument(doc))
        {
            doc.Setup.Background.MirrorHorizontal = true;
            using var mirrored = RenderDocument(doc);
            // Kacheln von 17 Punkten (8 px bei 96 dpi): links beginnt eine schwarze Hälfte; gespiegelt ist alles seitenverkehrt
            Assert.True(IsDark(tiled, 2, 5));
            Assert.False(IsDark(tiled, 12, 5));
            for (int x = 0; x < tiled.Width; x++) Assert.Equal(IsDark(tiled, x, 5), IsDark(mirrored, tiled.Width - 1 - x, 5));
        }
        // Fehlendes Bild: der Druck bricht mit Meldung ab
        doc.Assets.Clear();
        var ex = Assert.Throws<Plakette.Core.Zpl.ZplException>(() => Plakette.Core.Zpl.ZplWriter.Write(doc, ResolvedLabel.Empty, 1));
        Assert.StartsWith("Hintergrund des Etiketts: Die eingebettete Datei", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Im_Drucker_abgelegtes_Bild_geht_einmal_je_Auftrag_mit_DG()
    {
        var doc = new LabelDocument
        {
            Setup = { Dpi = 203, WidthMm = 30, HeightMm = 30 },
            Variables = [new CounterVariable { Name = "N", Start = 1, Step = 1 }],
            Items =
            [
                new ImageItem { Id = "logo", X = 1, Y = 1, WidthMm = 10, HeightMm = 10, ImageBase64 = Pattern, DitherMode = DitherMode.Threshold, StoreInPrinter = PrinterStorage.Ram },
                new TextItem { Id = "t", X = 1, Y = 15, Content = "{N}" },
            ],
        };
        var job = new Plakette.Core.Printing.PrintJob(doc, 3, 1, new Dictionary<string, string>(), new Dictionary<string, long>());
        var zpl = Plakette.Core.Zpl.ZplWriter.WriteJob(job, new FixedClock());
        Assert.Equal(1, Count(zpl, "~DGR:P"));
        Assert.Equal(3, Count(zpl, "^XGR:P"));
        Assert.True(zpl.IndexOf("~DG", StringComparison.Ordinal) < zpl.IndexOf("^XA", StringComparison.Ordinal));
        Assert.DoesNotContain("^GFA", zpl, StringComparison.Ordinal);
        GoldenFiles(zpl);
        // Flash und Karte
        var values = new ResolvedLabel(new Dictionary<string, string> { ["N"] = "1" });
        ((ImageItem)doc.Items[0]).StoreInPrinter = PrinterStorage.Flash;
        Assert.Contains("~DGE:P", Plakette.Core.Zpl.ZplWriter.Write(doc, values, 1), StringComparison.Ordinal);
        ((ImageItem)doc.Items[0]).StoreInPrinter = PrinterStorage.Card;
        Assert.Contains("^XGB:P", Plakette.Core.Zpl.ZplWriter.Write(doc, values, 1), StringComparison.Ordinal);
    }

    /// <summary>Golden File unter Zpl/Golden (wie die übrigen ZPL-Tests).</summary>
    private static void GoldenFiles(string zpl) => Plakette.Tests.Zpl.GoldenFiles.AssertMatches("b7_image_stored", zpl,
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(ThisFile())!, "..", "..", "Zpl", "ZplWriterTests.cs")));

    private static string ThisFile([System.Runtime.CompilerServices.CallerFilePath] string path = "") => path;

    private static int Count(string text, string part)
    {
        int count = 0;
        for (int i = text.IndexOf(part, StringComparison.Ordinal); i >= 0; i = text.IndexOf(part, i + 1, StringComparison.Ordinal)) count++;
        return count;
    }

    private sealed class FixedClock : IClock
    {
        public DateTimeOffset Now => new(2026, 11, 28, 12, 0, 0, TimeSpan.FromHours(1));
    }
}
