// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Plakette.Core.Data;
using Plakette.Core.Format;
using Plakette.Core.Model;
using Plakette.Core.Rendering;
using Plakette.Core.Resources;
using SkiaSharp;

namespace Plakette.Core.Settings.Thumbnails;

/// <summary>Ein Vorschaubild der Seite Start.</summary>
/// <param name="Png">Das Bild (PNG, höchstens <see cref="ThumbnailCache.MaxSize"/> Pixel an der längeren Kante).</param>
/// <param name="Info">Größe und Auflösung des Etiketts in der Sprache der Oberfläche.</param>
public sealed record Thumbnail(byte[] Png, string Info);

/// <summary>
/// Vorschaubilder der zuletzt verwendeten Etiketten (Kapitel 14 UI-032/033, DF-598): je Datei ein PNG im
/// Zwischenspeicher-Ordner (<see cref="AppPaths.CacheDirectory"/>/vorschau) und ein Verzeichnis <c>index.json</c> mit
/// Pfad, Änderungszeit, Größe der Datei und Information. Ein Bild gilt, solange Änderungszeit und Größe der Datei gleich
/// sind; sonst wird neu gezeichnet. Das Bild ist die Vorschau des Drucks (ohne Fehlermarken). Alles darf jederzeit
/// gelöscht werden; fehlt etwas, entsteht es neu. Nur lokal, nie im Netz.
/// </summary>
public sealed class ThumbnailCache
{
    /// <summary>Längere Kante eines Bildes in Pixeln.</summary>
    public const int MaxSize = 160;

    /// <summary>Höchstens so viele Einträge (die ältesten fallen weg).</summary>
    public const int MaxEntries = 50;

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    private readonly string _folder;
    private readonly Lock _lock = new();

    /// <summary>Zwischenspeicher in <paramref name="folder"/> (null = Standardordner).</summary>
    public ThumbnailCache(string? folder = null) => _folder = folder ?? Path.Combine(AppPaths.CacheDirectory, "vorschau");

    /// <summary>Der Ordner des Zwischenspeichers.</summary>
    public string Folder => _folder;

    private sealed class Entry
    {
        public string Path { get; set; } = "";
        public long ModifiedUtcTicks { get; set; }
        public long Length { get; set; }
        public string Image { get; set; } = "";
        public string Info { get; set; } = "";
        public long UsedUtcTicks { get; set; }
    }

    /// <summary>
    /// Das Vorschaubild von <paramref name="path"/> (aus dem Zwischenspeicher oder neu gezeichnet); null, wenn die Datei
    /// fehlt oder sich nicht öffnen bzw. zeichnen lässt. Wirft nie.
    /// </summary>
    public Thumbnail? Get(string path)
    {
        try
        {
            var file = new FileInfo(path);
            if (!file.Exists) return null;
            long modified = file.LastWriteTimeUtc.Ticks, length = file.Length;
            lock (_lock)
            {
                var index = ReadIndex();
                var entry = index.FirstOrDefault(e => SettingsStore.PathComparer.Equals(e.Path, file.FullName));
                var imagePath = entry is null ? null : System.IO.Path.Combine(_folder, entry.Image);
                if (entry is not null && entry.ModifiedUtcTicks == modified && entry.Length == length && File.Exists(imagePath))
                {
                    entry.UsedUtcTicks = DateTime.UtcNow.Ticks;
                    TryWriteIndex(index);
                    return new Thumbnail(File.ReadAllBytes(imagePath!), entry.Info);
                }
            }

            // Außerhalb der Sperre zeichnen (kann bei großen Etiketten dauern)
            var (png, info) = Render(file.FullName);
            lock (_lock)
            {
                Directory.CreateDirectory(_folder);
                var name = Name(file.FullName);
                File.WriteAllBytes(System.IO.Path.Combine(_folder, name), png);
                var index = ReadIndex();
                index.RemoveAll(e => SettingsStore.PathComparer.Equals(e.Path, file.FullName));
                index.Insert(0, new Entry
                {
                    Path = file.FullName, ModifiedUtcTicks = modified, Length = length, Image = name, Info = info, UsedUtcTicks = DateTime.UtcNow.Ticks,
                });
                foreach (var old in index.OrderByDescending(e => e.UsedUtcTicks).Skip(MaxEntries).ToArray())
                {
                    index.Remove(old);
                    TryDelete(System.IO.Path.Combine(_folder, old.Image));
                }
                TryWriteIndex(index);
            }
            return new Thumbnail(png, info);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or LabelFileException or ArgumentException
                                       or InvalidOperationException or InsufficientMemoryException or NotSupportedException or JsonException)
        {
            return null;
        }
    }

    /// <summary>Löscht den ganzen Zwischenspeicher.</summary>
    public void Clear()
    {
        lock (_lock)
        {
            try { if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    /// <summary>Zeichnet das erste Etikett der Datei wie der Druck (Werte wie im Designer: Standardwerte, Startwerte, jetzt).</summary>
    internal static (byte[] Png, string Info) Render(string path)
    {
        // SEC-001: Vorschaubilder entstehen ohne Zutun des Benutzers – nie auf andere Rechner zugreifen (Bilder, Daten)
        using var localOnly = Security.PathGuard.LocalOnly();
        var document = LabelFile.Load(path);
        var setup = document.Setup;
        int dpi = setup.Dpi;
        double widthDots = Units.ToDots(setup.WidthMm, dpi), heightDots = Units.ToDots(setup.HeightMm, dpi);
        double scale = Math.Min(1, MaxSize / Math.Max(1, Math.Max(widthDots, heightDots)));
        var data = new LabelDataEngine(document, new Dictionary<string, string>(), new Dictionary<string, long>(), SystemClock.Instance).Resolve(0);
        using var bitmap = LabelRenderer.Render(document, data, new RenderOptions { Scale = scale, ShowErrors = false });
        using var image = SKImage.FromBitmap(bitmap);
        using var encoded = image.Encode(SKEncodedImageFormat.Png, 100);
        var info = string.Format(CultureInfo.CurrentCulture, OptionsStrings.Options_Thumbnail_Info,
            setup.WidthMm.ToString("0.##", CultureInfo.CurrentCulture), setup.HeightMm.ToString("0.##", CultureInfo.CurrentCulture), dpi);
        return (encoded.ToArray(), info);
    }

    private static string Name(string path) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(path.ToLowerInvariant())), 0, 12).ToLowerInvariant() + ".png";

    private List<Entry> ReadIndex()
    {
        var file = System.IO.Path.Combine(_folder, "index.json");
        if (!File.Exists(file)) return [];
        try { return JsonSerializer.Deserialize<List<Entry>>(File.ReadAllBytes(file), Json)?.Where(e => e is not null).ToList() ?? []; }
        catch (JsonException) { return []; }
    }

    private void TryWriteIndex(List<Entry> index)
    {
        try { AtomicFile.Write(System.IO.Path.Combine(_folder, "index.json"), JsonSerializer.SerializeToUtf8Bytes(index, Json)); }
        catch (Exception ex) when (FileProblems.IsExpected(ex)) { }
    }

    private static void TryDelete(string file)
    {
        try { File.Delete(file); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
