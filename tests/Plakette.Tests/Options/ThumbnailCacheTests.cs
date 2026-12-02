// SPDX-License-Identifier: MIT
using Plakette.Core.Format;
using Plakette.Core.Model;
using Plakette.Core.Settings.Thumbnails;
using Plakette.Tests.TestSupport;
using SkiaSharp;

namespace Plakette.Tests.Options;

/// <summary>B18: Vorschaubilder der Seite Start im Zwischenspeicher (Kapitel 14 UI-032/033, DF-598).</summary>
public sealed class ThumbnailCacheTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose() => _temp.Dispose();

    private string Label(string name, double width = 100, double height = 50)
    {
        var path = _temp.File(name);
        var document = new LabelDocument { Setup = new LabelSetup { WidthMm = width, HeightMm = height } };
        document.Items.Add(new RectangleItem { X = 5, Y = 5, WidthMm = 50, HeightMm = 20, ThicknessMm = 2 });
        LabelFile.Save(document, path);
        return path;
    }

    [Fact]
    public void Bild_wird_gezeichnet_zwischengespeichert_und_wiederverwendet()
    {
        var cache = new ThumbnailCache(_temp.File("cache"));
        var path = Label("a.plakette");

        var first = cache.Get(path);
        var stamp = Directory.GetFiles(cache.Folder, "*.png").Select(File.GetLastWriteTimeUtc).Single();
        var second = cache.Get(path);

        Assert.NotNull(first);
        Assert.Equal(first.Png, second!.Png);
        Assert.Equal(stamp, Directory.GetFiles(cache.Folder, "*.png").Select(File.GetLastWriteTimeUtc).Single());
        Assert.True(File.Exists(Path.Combine(cache.Folder, "index.json")));
        Assert.Contains("100", first.Info, StringComparison.Ordinal);
        using var bitmap = SKBitmap.Decode(first.Png);
        Assert.Equal(ThumbnailCache.MaxSize, Math.Max(bitmap.Width, bitmap.Height));
        Assert.InRange(bitmap.Width / (double)bitmap.Height, 1.9, 2.1);
    }

    [Fact]
    public void Geaenderte_Datei_bekommt_ein_neues_Bild()
    {
        var cache = new ThumbnailCache(_temp.File("cache"));
        var path = Label("a.plakette");
        var first = cache.Get(path)!;

        Label("a.plakette", 50, 50);
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(1));
        var second = cache.Get(path)!;

        Assert.NotEqual(first.Png, second.Png);
        Assert.Single(Directory.GetFiles(cache.Folder, "*.png"));
    }

    [Fact]
    public void Fehlende_oder_kaputte_Datei_ergibt_kein_Bild()
    {
        var cache = new ThumbnailCache(_temp.File("cache"));
        var broken = _temp.File("kaputt.plakette");
        File.WriteAllText(broken, "{ nein");

        Assert.Null(cache.Get(_temp.File("fehlt.plakette")));
        Assert.Null(cache.Get(broken));
    }

    [Fact]
    public void Kaputter_Index_und_Leeren_schaden_nicht()
    {
        var cache = new ThumbnailCache(_temp.File("cache"));
        var path = Label("a.plakette");
        cache.Get(path);
        File.WriteAllText(Path.Combine(cache.Folder, "index.json"), "kaputt");

        Assert.NotNull(cache.Get(path));
        cache.Clear();
        Assert.False(Directory.Exists(cache.Folder));
        Assert.NotNull(cache.Get(path));
    }
}
