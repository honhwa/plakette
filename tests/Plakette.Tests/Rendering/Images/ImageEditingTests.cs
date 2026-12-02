// SPDX-License-Identifier: MIT
using Plakette.Core.Rendering.Images;
using Plakette.Tests.TestSupport;
using SkiaSharp;

namespace Plakette.Tests.Rendering.Images;

/// <summary>Bild-Editor im Kern (Kapitel 14 UI-998, IC-416), Zwischenspeicher und Grenzen beim Lesen von Dateien.</summary>
public sealed class ImageEditingTests
{
    [Fact]
    public void Zuschneiden_Helligkeit_und_Graustufen()
    {
        Assert.True(new ImageEdit(QuarterTurns: 4).IsEmpty);
        Assert.False(new ImageEdit(Invert: true).IsEmpty);
        // Rechte Hälfte abschneiden: nur Schwarz bleibt, Breite halb, Originalgröße je Pixel gleich
        var cropped = ImageEditing.Apply(ImageFixtures.Png(), null, 1, new ImageEdit(CropRight: 50));
        using (var bitmap = SKBitmap.Decode(cropped))
        {
            Assert.Equal((4, 8), (bitmap.Width, bitmap.Height));
            Assert.Equal(SKColors.Black, bitmap.GetPixel(3, 4));
        }
        Assert.Equal(LabelImages.Read(ImageFixtures.Png(), null).WidthMm / 2, LabelImages.Read(cropped, null).WidthMm, 2);
        // Helligkeit +100: Schwarz wird hellgrau
        var bright = ImageEditing.Apply(ImageFixtures.Png(), null, 1, new ImageEdit(Brightness: 100));
        using (var bitmap = SKBitmap.Decode(bright)) Assert.True(bitmap.GetPixel(0, 0).Red > 200);
        // Vektor: mit 300 dpi gerastert (SVG 8 mm ≈ 94 Pixel)
        var svg = ImageEditing.Apply(ImageFixtures.Svg(), null, 1, new ImageEdit(Grayscale: true));
        using (var bitmap = SKBitmap.Decode(svg)) Assert.InRange(bitmap.Width, 90, 96);
        // Vorschau verkleinert
        using (var preview = SKBitmap.Decode(ImageEditing.Apply(ImageFixtures.Svg(), null, 1, new ImageEdit(), maxSide: 20))) Assert.True(preview.Width <= 20);
    }

    [Fact]
    public void Zwischenspeicher_liest_ein_Bild_einmal_und_haelt_die_Grenze()
    {
        string key = "test:" + Guid.NewGuid().ToString("N");
        int loads = 0;
        (byte[], string?) Load()
        {
            loads++;
            return (ImageFixtures.Png(), null);
        }
        using (var a = ImageCache.Get(key, 1, Load))
        using (var b = ImageCache.Get(key, 1, Load))
            Assert.Same(a.Image, b.Image);
        Assert.Equal(1, loads);
        // Andere Seite = anderer Eintrag; gemerkte Fehler werden nicht erneut gelesen
        string broken = "test:" + Guid.NewGuid().ToString("N");
        int brokenLoads = 0;
        for (int i = 0; i < 3; i++)
            Assert.Throws<ImageDecodeException>(() => ImageCache.Get(broken, 1, () => { brokenLoads++; return ([1, 2, 3], null); }));
        Assert.Equal(1, brokenLoads);
        Assert.True(ImageCache.CachedBytes <= ImageCache.Budget);
    }

    [NotWindowsFact]
    public void Geraetedateien_werden_nie_gelesen()
    {
        // Der Pfad-Wächter (SEC-001) lehnt das Gerät ab, bevor irgendetwas auf den Pfad zugreift – genau seine Meldung, nicht
        // „gibt es nicht“ oder „zu groß“ (das hieße: es wurde nachgesehen bzw. gelesen)
        var item = new Plakette.Core.Model.ImageItem { Path = "/dev/zero" };
        var error = Plakette.Core.Rendering.LabelLayout.Measure(item, "", 203).Error;
        Assert.Equal(Plakette.Core.Security.PathGuard.Denial("/dev/zero"), error);
        Assert.Equal(Plakette.Core.Security.PathKind.Device, Plakette.Core.Security.PathGuard.Classify("/dev/zero").Kind);
    }

    [Fact]
    public void Zu_grosse_verknuepfte_Datei_ist_ein_Fehler()
    {
        using var folder = new TempFolder();
        using (var file = File.Create(folder.File("gross.png"))) file.SetLength(ImageLimits.MaxFileBytes + 1);
        var item = new Plakette.Core.Model.ImageItem { Path = folder.File("gross.png") };
        Assert.Equal("Die Bilddatei ist größer als 64 MB.", Plakette.Core.Rendering.LabelLayout.Measure(item, "", 203).Error);
    }
}
