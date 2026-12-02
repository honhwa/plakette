// SPDX-License-Identifier: MIT
using Plakette.Core.Data;
using Plakette.Core.Format;
using Plakette.Core.Model;
using Plakette.Core.Rendering;
using Plakette.Core.Rendering.Images;
using Plakette.Core.Resources;
using SkiaSharp;

namespace Plakette.Tests.R1;

/// <summary>
/// Vorlagenbild (E2) mit dem Bildlader von B7: eingebettete Daten, eingebettete Datei des Dokuments und verknüpfte Datei
/// in jedem lesbaren Format; das Bild für die Arbeitsfläche als PNG.
/// </summary>
public sealed class TracingImageTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "plakette-tracing-" + Guid.NewGuid().ToString("N"));

    public TracingImageTests() => Directory.CreateDirectory(_folder);

    public void Dispose()
    {
        try
        {
            Directory.Delete(_folder, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    private static byte[] Encode(SKEncodedImageFormat format, int width = 8, int height = 4)
    {
        using var bitmap = new SKBitmap(width, height);
        bitmap.Erase(SKColors.Black);
        using var data = bitmap.Encode(format, 90);
        return data.ToArray();
    }

    /// <summary>Ein BMP (kein PNG/JPEG): 2 × 2 Pixel, 24 Bit.</summary>
    private static byte[] Bmp()
    {
        var bytes = new List<byte>();
        void U16(int v) => bytes.AddRange(BitConverter.GetBytes((ushort)v));
        void U32(int v) => bytes.AddRange(BitConverter.GetBytes(v));
        bytes.AddRange("BM"u8.ToArray());
        U32(54 + 16);
        U32(0);
        U32(54);
        U32(40);
        U32(2);
        U32(2);
        U16(1);
        U16(24);
        U32(0);
        U32(16);
        U32(2835);
        U32(2835);
        U32(0);
        U32(0);
        for (int row = 0; row < 2; row++)
        {
            bytes.AddRange(new byte[] { 0, 0, 0, 255, 255, 255 });
            bytes.AddRange(new byte[] { 0, 0 });
        }
        return [.. bytes];
    }

    private static PlacedItem Designer(LabelDocument doc)
    {
        using var arrangement = LabelArrangement.Arrange(doc, ResolvedLabel.Empty, RenderTarget.Designer);
        return Assert.Single(arrangement.Items);
    }

    [Fact]
    public void Vorlagenbild_liest_jedes_Format_von_B7()
    {
        var bmp = new TracingImageItem { Id = "v", ImageBase64 = Convert.ToBase64String(Bmp()) };
        var doc = new LabelDocument { Items = [bmp] };
        Assert.Null(RenderSupport.Check(bmp));
        Assert.Null(Designer(doc).Error);
        var png = LabelImages.TracingPreview(doc, bmp, 64, out var error);
        Assert.Null(error);
        using var decoded = SKBitmap.Decode(png);
        Assert.Equal((2, 2), (decoded.Width, decoded.Height));
    }

    [Fact]
    public void Vorlagenbild_aus_eingebetteter_Datei_des_Dokuments()
    {
        var doc = new LabelDocument();
        var tracing = new TracingImageItem { Id = "v", AssetId = LabelAssets.Add(doc, Encode(SKEncodedImageFormat.Webp), "image/webp", "scan.webp") };
        doc.Items.Add(tracing);
        Assert.Null(RenderSupport.Check(tracing));
        Assert.Null(Designer(doc).Error);
        Assert.NotNull(LabelImages.TracingImageKey(doc, tracing));
        Assert.NotNull(LabelImages.TracingPreview(doc, tracing, 64, out _));
        tracing.AssetId = "ffffffff";
        Assert.NotNull(Designer(doc).Error);
    }

    [Fact]
    public void Verknuepftes_Vorlagenbild_relativ_zum_Etikett_und_Fehler_bei_fehlender_Datei()
    {
        string file = Path.Combine(_folder, "scan.png");
        File.WriteAllBytes(file, Encode(SKEncodedImageFormat.Png, 20, 10));
        var doc = new LabelDocument();
        LabelImages.SetBaseDirectory(doc, _folder);
        var tracing = new TracingImageItem { Id = "v", ImageBase64 = "iVBORw0KGgo=" };
        doc.Items.Add(tracing);
        LabelImages.Link(doc, tracing, file);
        Assert.Equal("scan.png", tracing.Path);
        Assert.Equal("", tracing.ImageBase64);
        Assert.Null(Designer(doc).Error);
        var preview = LabelImages.TracingPreview(doc, tracing, 4096, out _);
        using (var decoded = SKBitmap.Decode(preview))
            Assert.Equal((20, 10), (decoded.Width, decoded.Height));
        // Kennung ändert sich mit der Datei (der Cache der Arbeitsfläche liest neu)
        string key = LabelImages.TracingImageKey(doc, tracing)!;
        File.WriteAllBytes(file, Encode(SKEncodedImageFormat.Png, 30, 10));
        File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddMinutes(1));
        Assert.NotEqual(key, LabelImages.TracingImageKey(doc, tracing));

        File.Delete(file);
        Assert.Contains("scan.png", Designer(doc).Error, StringComparison.Ordinal);
        Assert.Null(LabelImages.TracingPreview(doc, tracing, 64, out var error));
        Assert.NotNull(error);
    }

    [Fact]
    public void Vorlagenbild_mit_unlesbaren_Daten_ist_ein_Fehler()
    {
        var doc = new LabelDocument { Items = [new TracingImageItem { Id = "v", ImageBase64 = Convert.ToBase64String("kein Bild"u8.ToArray()) }] };
        Assert.NotNull(Designer(doc).Error);
        var empty = new LabelDocument { Items = [new TracingImageItem { Id = "v" }] };
        Assert.Equal(DesignerStrings.Render_ImageMissing, Designer(empty).Error);
    }

    [Fact]
    public void Verknuepftes_Vorlagenbild_bleibt_beim_Speichern_erhalten()
    {
        var doc = new LabelDocument { Items = [new TracingImageItem { Id = "v", Path = "scan.tif", WidthMm = 40, HeightMm = 20 }] };
        var back = LabelFile.Deserialize(LabelFile.Serialize(doc));
        Assert.Equal("scan.tif", Assert.IsType<TracingImageItem>(Assert.Single(back.Items)).Path);
    }
}
