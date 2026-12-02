// SPDX-License-Identifier: MIT
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;

namespace Plakette.Core.Rendering.Images;

/// <summary>
/// Zwischenspeicher der gelesenen Bilder (zuletzt benutzte zuerst behalten, Grenze in Bytes): ein Bild wird je Inhalt und
/// Seite einmal dekodiert, nicht bei jedem Zeichnen. Verknüpfte Dateien stehen unter Pfad, Änderungszeit und Länge – eine
/// geänderte Datei wird neu gelesen (Kapitel 14 OB-652). Auch Fehler werden gemerkt (sonst würde eine kaputte Datei bei
/// jedem Zeichnen neu gelesen). Wer ein Bild nutzt, hält einen <see cref="Lease"/>; verdrängte Bilder werden erst
/// freigegeben, wenn niemand sie mehr nutzt.
/// </summary>
internal static class ImageCache
{
    /// <summary>Größe des Zwischenspeichers in Bytes (256 MiB).</summary>
    internal const long Budget = 256L * 1024 * 1024;

    /// <summary>Größere Bilder werden nicht gemerkt (sie würden alles andere verdrängen).</summary>
    internal const long MaxEntry = 128L * 1024 * 1024;

    /// <summary>So viele Fehler werden höchstens gemerkt.</summary>
    private const int MaxErrors = 256;

    private static readonly Lock s_gate = new();
    private static readonly Dictionary<string, LinkedListNode<Entry>> s_entries = new(StringComparer.Ordinal);
    private static readonly LinkedList<Entry> s_order = new();
    private static readonly Dictionary<string, string> s_errors = new(StringComparer.Ordinal);
    private static readonly ConditionalWeakTable<string, string> s_hashes = new();
    private static long s_bytes;

    /// <summary>Bytes der gemerkten Bilder (Tests).</summary>
    internal static long CachedBytes
    {
        get
        {
            lock (s_gate) return s_bytes;
        }
    }

    /// <summary>Wie oft dekodiert wurde (Tests: ein Bild wird nur einmal gelesen).</summary>
    internal static int DecodeCount;

    /// <summary>Dekodierungen je Schlüssel (Tests, die parallel zu anderen laufen).</summary>
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, int> s_decodes = new(StringComparer.Ordinal);

    /// <summary>Wie oft Schlüssel dekodiert wurden, die mit <paramref name="prefix"/> beginnen (Tests).</summary>
    internal static int DecodeCountFor(string prefix) => s_decodes.Where(p => p.Key.StartsWith(prefix, StringComparison.Ordinal)).Sum(p => p.Value);

    /// <summary>Leert den Zwischenspeicher (Tests).</summary>
    internal static void Clear()
    {
        lock (s_gate)
        {
            foreach (var entry in s_order) entry.Evict();
            s_order.Clear();
            s_entries.Clear();
            s_errors.Clear();
            s_bytes = 0;
        }
    }

    /// <summary>Schlüssel für eingebettete Daten: SHA-256 des Texts (je Zeichenkette einmal berechnet).</summary>
    public static string KeyOf(string base64) => s_hashes.GetValue(base64, static text =>
        "data:" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text))));

    /// <summary>
    /// Das Bild unter <paramref name="key"/> (Seite <paramref name="page"/>); fehlt es, liest <paramref name="load"/> die Daten
    /// und es wird dekodiert. Der Aufrufer gibt den Lease frei.
    /// </summary>
    /// <exception cref="ImageDecodeException">Die Daten lassen sich nicht lesen (auch ein gemerkter Fehler).</exception>
    public static Lease Get(string key, int page, Func<(byte[] Data, string? FileName)> load)
    {
        string full = key + "#" + page.ToString(System.Globalization.CultureInfo.InvariantCulture);
        lock (s_gate)
        {
            if (s_entries.TryGetValue(full, out var node))
            {
                s_order.Remove(node);
                s_order.AddFirst(node);
                return node.Value.Acquire();
            }
            if (s_errors.TryGetValue(full, out var known)) throw new ImageDecodeException(known);
        }
        var (data, fileName) = load();
        DecodedImage image;
        try
        {
            Interlocked.Increment(ref DecodeCount);
            s_decodes.AddOrUpdate(full, 1, static (_, n) => n + 1);
            image = ImageDecoder.Decode(data, fileName, page);
        }
        catch (ImageDecodeException ex)
        {
            lock (s_gate)
            {
                if (s_errors.Count >= MaxErrors) s_errors.Clear();
                s_errors[full] = ex.Message;
            }
            throw;
        }
        var entry = new Entry(full, image);
        lock (s_gate)
        {
            if (s_entries.TryGetValue(full, out var other))
            {
                // Ein anderer Thread war schneller: dessen Bild nehmen
                image.Dispose();
                return other.Value.Acquire();
            }
            var lease = entry.Acquire();
            if (image.Bytes <= MaxEntry)
            {
                s_entries[full] = s_order.AddFirst(entry);
                s_bytes += image.Bytes;
                entry.Cached = true;
                while (s_bytes > Budget && s_order.Last is { } last && !ReferenceEquals(last.Value, entry))
                {
                    s_order.RemoveLast();
                    s_entries.Remove(last.Value.Key);
                    s_bytes -= last.Value.Image.Bytes;
                    last.Value.Evict();
                }
            }
            else
            {
                // Nicht gemerkt: frei, sobald der Lease frei ist
                entry.Evict();
            }
            return lease;
        }
    }

    /// <summary>Ein gemerktes Bild mit Zähler der Nutzer.</summary>
    private sealed class Entry(string key, DecodedImage image)
    {
        private int _users;
        private bool _evicted;
        private int _disposed;

        public string Key { get; } = key;
        public DecodedImage Image { get; } = image;
        public bool Cached { get; set; }

        public Lease Acquire()
        {
            Interlocked.Increment(ref _users);
            return new Lease(this);
        }

        public void Release()
        {
            if (Interlocked.Decrement(ref _users) == 0 && Volatile.Read(ref _evicted)) DisposeImage();
        }

        public void Evict()
        {
            Volatile.Write(ref _evicted, true);
            if (Volatile.Read(ref _users) == 0) DisposeImage();
        }

        private void DisposeImage()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0) Image.Dispose();
        }
    }

    /// <summary>Nutzung eines Bildes aus dem Zwischenspeicher; <see cref="Dispose"/> gibt es frei.</summary>
    internal sealed class Lease : IDisposable
    {
        private Entry? _entry;

        public Lease(object entry) => _entry = (Entry)entry;

        /// <summary>Das Bild.</summary>
        public DecodedImage Image => (_entry ?? throw new ObjectDisposedException(nameof(Lease))).Image;

        public void Dispose() => Interlocked.Exchange(ref _entry, null)?.Release();
    }
}
