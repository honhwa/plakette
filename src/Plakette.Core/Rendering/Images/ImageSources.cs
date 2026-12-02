// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Runtime.CompilerServices;
using Plakette.Core.Data;
using Plakette.Core.Model;
using Plakette.Core.Resources;

namespace Plakette.Core.Rendering.Images;

/// <summary>Woher ein Bild kommt: Schlüssel für den Zwischenspeicher, Seite und wie die Daten gelesen werden.</summary>
/// <param name="Key">Schlüssel (Inhalt bzw. Pfad mit Änderungszeit).</param>
/// <param name="Page">Seite ab 1 (TIFF, PDF).</param>
/// <param name="Load">Liest die Daten; wirft <see cref="ImageDecodeException"/>.</param>
/// <param name="Linked">Verknüpfte Datei (nicht eingebettet).</param>
internal sealed record ImageSourceRef(string Key, int Page, Func<(byte[] Data, string? FileName)> Load, bool Linked);

/// <summary>
/// Das Dokument, zu dem gerade gezeichnet wird (eingebettete Dateien, Ordner für relative Pfade). Gesetzt von
/// <see cref="LabelArrangement.Arrange"/> und vom Designer für das Messen einzelner Objekte; verschachtelbar, je Thread.
/// </summary>
internal static class ImageContext
{
    [ThreadStatic]
    private static List<LabelDocument>? t_stack;

    /// <summary>Das innerste Dokument; null außerhalb.</summary>
    public static LabelDocument? Current => t_stack is { Count: > 0 } stack ? stack[^1] : null;

    /// <summary>Setzt das Dokument bis zum Freigeben des Ergebnisses.</summary>
    public static IDisposable Enter(LabelDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        (t_stack ??= []).Add(document);
        return new Scope();
    }

    private sealed class Scope : IDisposable
    {
        private bool _done;

        public void Dispose()
        {
            if (_done) return;
            _done = true;
            if (t_stack is { Count: > 0 } stack) stack.RemoveAt(stack.Count - 1);
        }
    }
}

/// <summary>Findet die Daten eines Bildes: eingebettet, als eingebettete Datei, verknüpft oder aus einer Datenquelle.</summary>
internal static class ImageSources
{
    private static readonly ConditionalWeakTable<LabelDocument, StrongBox<string?>> s_folders = new();

    /// <summary>Ordner, gegen den relative Bildpfade des Dokuments aufgelöst werden; null = keiner (nicht gespeichert).</summary>
    public static string? BaseDirectory(LabelDocument? document) =>
        document is not null && s_folders.TryGetValue(document, out var box) ? box.Value : null;

    public static void SetBaseDirectory(LabelDocument document, string? directory) =>
        s_folders.AddOrUpdate(document, new StrongBox<string?>(string.IsNullOrWhiteSpace(directory) ? null : directory));

    /// <summary>Nutzt das Bildobjekt einen Pfad (keine eingebetteten Daten)? Dann ist sein Inhalt der aufgelöste Pfad.</summary>
    public static bool UsesPath(ImageItem item) => string.IsNullOrWhiteSpace(item.ImageBase64) && item.AssetId is null && item.Path is not null;

    /// <summary>Die Quelle eines Bildobjekts; <paramref name="resolvedPath"/> = Pfad mit eingesetzten Werten.</summary>
    public static ImageSourceRef? Resolve(ImageItem item, string? resolvedPath, out string? error)
    {
        int page = Math.Clamp(item.Page, 1, ImageLimits.MaxPage);
        if (!string.IsNullOrWhiteSpace(item.ImageBase64)) return Embedded(item.ImageBase64, item.OriginalFileName, page, out error);
        if (item.AssetId is { } id) return Asset(id, item.OriginalFileName, page, out error);
        if (item.Path is { } path)
        {
            bool variable = Template.Parse(path).HasPlaceholders;
            return FromValue(resolvedPath ?? path, page, variable, out error);
        }
        error = DesignerStrings.Render_ImageMissing;
        return null;
    }

    /// <summary>
    /// Die Quelle eines Vorlagenbilds (R1-Rest zu E2): eingebettete Daten, eingebettete Datei des Dokuments oder
    /// verknüpfte Datei (fester Pfad ohne Platzhalter), in jedem lesbaren Format; null mit Fehler in <paramref name="error"/>.
    /// </summary>
    public static ImageSourceRef? Resolve(TracingImageItem item, out string? error)
    {
        if (!string.IsNullOrWhiteSpace(item.ImageBase64)) return Embedded(item.ImageBase64, null, 1, out error);
        if (item.AssetId is { } id) return Asset(id, null, 1, out error);
        if (item.Path is { Length: > 0 } path) return FromValue(path, 1, false, out error);
        error = DesignerStrings.Render_ImageMissing;
        return null;
    }

    /// <summary>Die Quelle des Hintergrundbilds; null ohne Bild (kein Fehler) oder mit Fehler in <paramref name="error"/>.</summary>
    public static ImageSourceRef? Resolve(LabelBackground background, out string? error)
    {
        int page = Math.Clamp(background.Page, 1, ImageLimits.MaxPage);
        error = null;
        if (!string.IsNullOrWhiteSpace(background.ImageBase64)) return Embedded(background.ImageBase64, null, page, out error);
        if (background.AssetId is { } id) return Asset(id, null, page, out error);
        if (background.ImagePath is { Length: > 0 } path) return FromValue(path, page, false, out error);
        return null;
    }

    private static ImageSourceRef? Embedded(string base64, string? fileName, int page, out string? error)
    {
        error = null;
        return new ImageSourceRef(ImageCache.KeyOf(base64), page, () => (DecodeBase64(base64), fileName), false);
    }

    private static ImageSourceRef? Asset(string id, string? fileName, int page, out string? error)
    {
        var document = ImageContext.Current;
        var asset = document is null ? null : LabelAssets.Find(document, id);
        if (asset is null || string.IsNullOrEmpty(asset.Data))
        {
            error = string.Format(CultureInfo.CurrentCulture, ImageStrings.Image_Error_AssetMissing, id);
            return null;
        }
        return Embedded(asset.Data, asset.FileName ?? fileName, page, out error);
    }

    /// <summary>
    /// Ein Wert aus Pfad oder Datenquelle: „data:…;base64,…“ oder reines Base64 (wenn es ein Bild ergibt) sind Bilddaten,
    /// alles andere ein Dateipfad (absolut oder relativ zum Ordner des Etiketts). Adressen im Netz werden nie geladen.
    /// </summary>
    public static ImageSourceRef? FromValue(string value, int page, bool variable, out string? error)
    {
        error = null;
        string text = value.Trim();
        if (text.Length == 0)
        {
            error = variable ? ImageStrings.Image_Error_VariableEmpty : DesignerStrings.Render_ImageMissing;
            return null;
        }
        if (text.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
        {
            int comma = text.IndexOf(',', StringComparison.Ordinal);
            if (comma < 0 || !text[..comma].EndsWith(";base64", StringComparison.OrdinalIgnoreCase))
            {
                error = ImageStrings.Image_Error_Damaged;
                return null;
            }
            return Embedded(text[(comma + 1)..], null, page, out error);
        }
        if (LooksLikeBase64(text)) return Embedded(text, null, page, out error);
        if (Uri.TryCreate(text, UriKind.Absolute, out var uri) && !uri.IsFile && uri.Scheme.Length > 1)
        {
            error = ImageStrings.Image_Error_NoNetwork;
            return null;
        }
        if (uri is { IsFile: true } && text.StartsWith("file:", StringComparison.OrdinalIgnoreCase)) text = uri.LocalPath;
        return FromFile(text, page, out error);
    }

    /// <summary>Reines Base64, das zu einem bekannten Bildformat dekodiert (ein Pfad enthält „.“, „:“ oder „\“).</summary>
    internal static bool LooksLikeBase64(string text)
    {
        if (text.Length < 16 || text.Length % 4 != 0) return false;
        foreach (char c in text)
            if (!(char.IsAsciiLetterOrDigit(c) || c is '+' or '/' or '=')) return false;
        var buffer = new byte[Math.Min(text.Length, 4096) / 4 * 3];
        // Nur den Anfang prüfen: genügt für die Kennung des Formats
        if (!Convert.TryFromBase64String(text[..Math.Min(text.Length, 4096)], buffer, out int written)) return false;
        return ImageFormats.Detect(buffer.AsSpan(0, written)) != ImageFormat.Unknown;
    }

    private static ImageSourceRef? FromFile(string path, int page, out string? error)
    {
        error = null;
        string full;
        try
        {
            string? folder = null;
            // Unter Linux/macOS ist „\\server\…“ kein voller Pfad, gilt aber wie unter Windows als anderer Rechner (PathGuard)
            if (!Path.IsPathFullyQualified(path) && !Security.PathGuard.StaysAsWritten(path))
            {
                folder = BaseDirectory(ImageContext.Current);
                if (folder is null)
                {
                    error = string.Format(CultureInfo.CurrentCulture, ImageStrings.Image_Error_RelativeUnsaved, path);
                    return null;
                }
            }
            // Liegt das Etikett auf einem anderen Rechner, bleibt der Ordner auch unter Linux/macOS dort (PathGuard.FullPath)
            full = Security.PathGuard.FullPath(path, folder);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException or System.Security.SecurityException)
        {
            error = string.Format(CultureInfo.CurrentCulture, ImageStrings.Image_Error_FileMissing, path);
            return null;
        }
        // SEC-001: Geräte (/dev/zero, CON …) nie, Dateien auf anderen Rechnern (UNC, Netzlaufwerk, Verknüpfung dorthin) nur
        // nach dem Pfad-Wächter – vor jedem Zugriff, denn schon „Exists“ sendet die Anmeldung an den Rechner
        if (Security.PathGuard.Denial(full) is { } denied)
        {
            error = denied;
            return null;
        }
        FileInfo info;
        try
        {
            info = new FileInfo(full);
            // B18 (UI-844): eine fehlende verknüpfte Datei im Ordner der Bilder bzw. neben dem Etikett suchen
            if (!info.Exists && Settings.FolderFallback.FindMissing(full, Settings.FolderKind.Pictures, BaseDirectory(ImageContext.Current)) is { } found)
            {
                full = found;
                info = new FileInfo(full);
            }
            if (!info.Exists)
            {
                error = string.Format(CultureInfo.CurrentCulture, ImageStrings.Image_Error_FileMissing, full);
                return null;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            error = string.Format(CultureInfo.CurrentCulture, ImageStrings.Image_Error_FileRead, full, ex.Message);
            return null;
        }
        if (info.Length > ImageLimits.MaxFileBytes)
        {
            error = string.Format(CultureInfo.CurrentCulture, ImageStrings.Image_Error_FileTooLarge, ImageLimits.MaxFileMegabytes);
            return null;
        }
        string key = string.Create(CultureInfo.InvariantCulture, $"file:{full}|{info.LastWriteTimeUtc.Ticks}|{info.Length}");
        return new ImageSourceRef(key, page, () => (ReadFile(full), Path.GetFileName(full)), true);
    }

    /// <summary>Liest eine Datei, höchstens <see cref="ImageLimits.MaxFileBytes"/> (auch wenn sie inzwischen gewachsen ist).</summary>
    internal static byte[] ReadFile(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var buffer = new MemoryStream();
            var chunk = new byte[81920];
            int read;
            while ((read = stream.Read(chunk)) > 0)
            {
                buffer.Write(chunk, 0, read);
                if (buffer.Length > ImageLimits.MaxFileBytes)
                    throw new ImageDecodeException(string.Format(CultureInfo.CurrentCulture, ImageStrings.Image_Error_FileTooLarge, ImageLimits.MaxFileMegabytes));
            }
            return buffer.ToArray();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new ImageDecodeException(string.Format(CultureInfo.CurrentCulture, ImageStrings.Image_Error_FileRead, path, ex.Message), ex);
        }
    }

    /// <summary>Base64 → Bytes; ungültig = beschädigt.</summary>
    internal static byte[] DecodeBase64(string text)
    {
        // Grob vorab: 64 MiB Daten sind gut 85 Mio. Zeichen Base64
        if (text.Length > ImageLimits.MaxFileBytes / 3 * 4 + 1024)
            throw new ImageDecodeException(string.Format(CultureInfo.CurrentCulture, ImageStrings.Image_Error_FileTooLarge, ImageLimits.MaxFileMegabytes));
        try
        {
            return Convert.FromBase64String(text.Trim());
        }
        catch (FormatException ex)
        {
            throw ImageDecodeException.Damaged(ex);
        }
    }
}
