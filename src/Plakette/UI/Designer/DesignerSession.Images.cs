// SPDX-License-Identifier: MIT
using Plakette.Core.Data;
using Plakette.Core.Format;
using Plakette.Core.Model;
using Plakette.Core.Rendering.Images;
using Plakette.Core.Resources;

namespace Plakette.UI.Designer;

/// <summary>Woher ein Bildobjekt sein Bild bekommt (Seite „Quelle“).</summary>
internal enum ImageSourceKind
{
    /// <summary>Im Etikett eingebettet (eingebettete Datei).</summary>
    Embedded,
    /// <summary>Verknüpfte Datei (Pfad absolut oder relativ zum Etikett).</summary>
    Linked,
    /// <summary>Aus einer Datenquelle: Pfad oder Base64 kommt aus einer Variablen bzw. einem Datenbankfeld.</summary>
    DataSource,
}

// B7: Bilder einfügen, einbetten, verknüpfen, entfernen, Größe – und der Hintergrund des Etiketts
internal sealed partial class DesignerSession
{
    /// <summary>Größte Bilddatei, die eingefügt wird (MB).</summary>
    public const int MaxImageMegabytes = ImageLimits.MaxFileMegabytes;

    /// <summary>
    /// Prüft Bilddaten (jedes lesbare Format) und liefert die Größe in mm für <paramref name="widthMm"/> Breite
    /// (Seitenverhältnis des Bildes); Fehler als übersetzte Meldung.
    /// </summary>
    public static (double Width, double Height)? ImageSize(byte[] data, double widthMm, out string? error)
    {
        if (Read(data, null, out error) is not { } info) return null;
        return (widthMm, DesignerGeometry.Clean(Math.Clamp(widthMm * info.HeightMm / info.WidthMm, LabelValidator.MinSizeMm, LabelValidator.MaxSizeMm)));
    }

    /// <summary>Liest Bilddaten; null mit übersetzter Meldung bei ungeeigneten Daten.</summary>
    private static ImageInfo? Read(byte[] data, string? fileName, out string? error)
    {
        error = null;
        try
        {
            return LabelImages.Read(data, fileName);
        }
        catch (ImageDecodeException ex)
        {
            error = ex.Message;
            return null;
        }
    }

    /// <summary>
    /// Größe beim Einfügen: die natürliche Größe des Bildes (Auflösung der Datei), verkleinert auf höchstens 80 % des
    /// Etiketts.
    /// </summary>
    private (double Width, double Height) InsertSize(ImageInfo info)
    {
        double width = info.WidthMm, height = info.HeightMm;
        double limit = Math.Min(Setup.WidthMm / width, Setup.HeightMm / height) * 0.8;
        if (limit < 1)
        {
            width *= limit;
            height *= limit;
        }
        return (Math.Clamp(DesignerGeometry.Clean(width), LabelValidator.MinSizeMm, LabelValidator.MaxSizeMm),
            Math.Clamp(DesignerGeometry.Clean(height), LabelValidator.MinSizeMm, LabelValidator.MaxSizeMm));
    }

    /// <summary>
    /// Fügt ein eingebettetes Bild ein (eingebettete Datei, gleiche Daten nur einmal) in seiner natürlichen Größe; null
    /// bei ungeeigneten Daten (mit Meldung).
    /// </summary>
    public ImageItem? InsertImage(byte[] data, string? fileName = null)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (Read(data, fileName, out var error) is not { } info)
        {
            _state.Report(NoticeKind.Error, error!);
            return null;
        }
        var (width, height) = InsertSize(info);
        var image = new ImageItem { WidthMm = width, HeightMm = height, KeepAspectRatio = true };
        // Die eingebettete Datei kommt im selben Schritt ins Etikett wie das Objekt (Rückgängig entfernt beides)
        Insert(image, d => LabelImages.Embed(d, image, data, fileName));
        return image;
    }

    /// <summary>Fügt ein verknüpftes Bild ein (Pfad relativ zum Etikett, wenn möglich); null, wenn sich die Datei nicht lesen lässt.</summary>
    public ImageItem? InsertLinkedImage(string fullPath)
    {
        var image = new ImageItem { KeepAspectRatio = true };
        try
        {
            var info = LabelImages.Link(Document, image, fullPath);
            (image.WidthMm, image.HeightMm) = InsertSize(info);
        }
        catch (ImageDecodeException ex)
        {
            _state.Report(NoticeKind.Error, ex.Message);
            return null;
        }
        Insert(image);
        return image;
    }

    /// <summary>Ersetzt das Bild durch eingebettete Daten (Höhe nach dem neuen Seitenverhältnis); false bei ungeeigneten Daten (mit Meldung).</summary>
    public bool ReplaceImage(ImageItem image, byte[] data, string? fileName = null)
    {
        ArgumentNullException.ThrowIfNull(image);
        if (Read(data, fileName, out var error) is not { } info)
        {
            _state.Report(NoticeKind.Error, error!);
            return false;
        }
        return Edit(d =>
        {
            LabelImages.Embed(d, image, data, fileName);
            image.HeightMm = Math.Clamp(DesignerGeometry.Clean(image.WidthMm * info.HeightMm / info.WidthMm), LabelValidator.MinSizeMm, LabelValidator.MaxSizeMm);
        });
    }

    /// <summary>Verknüpft das Bildobjekt mit einer Datei (Höhe nach dem Seitenverhältnis); false, wenn sie sich nicht lesen lässt.</summary>
    public bool LinkImage(ImageItem image, string fullPath)
    {
        ArgumentNullException.ThrowIfNull(image);
        ImageInfo info;
        try
        {
            info = LabelImages.Read(ImageFileBytes(fullPath), fullPath, image.Page);
        }
        catch (ImageDecodeException ex)
        {
            _state.Report(NoticeKind.Error, ex.Message);
            return false;
        }
        return Edit(d =>
        {
            LabelImages.Link(d, image, fullPath);
            image.HeightMm = Math.Clamp(DesignerGeometry.Clean(image.WidthMm * info.HeightMm / info.WidthMm), LabelValidator.MinSizeMm, LabelValidator.MaxSizeMm);
        });
    }

    /// <summary>„Bild im Etikett einbetten“: die verknüpfte Datei wird gelesen und eingebettet; false mit Meldung, wenn das nicht geht.</summary>
    public bool EmbedLinkedImage(ImageItem image)
    {
        ArgumentNullException.ThrowIfNull(image);
        string? path = LinkedFile(image.Path, template: true);
        if (path is null)
        {
            _state.Report(NoticeKind.Error, ImageStrings.Image_Designer_NothingToEmbed);
            return false;
        }
        byte[] data;
        try
        {
            data = ImageFileBytes(path);
            LabelImages.Read(data, path, image.Page);
        }
        catch (ImageDecodeException ex)
        {
            _state.Report(NoticeKind.Error, ex.Message);
            return false;
        }
        return Edit(d => LabelImages.Embed(d, image, data, Path.GetFileName(path)));
    }

    /// <summary>„Eingebettetes Bild entfernen“ (die eingebettete Datei verschwindet, wenn sie sonst niemand nutzt).</summary>
    public bool RemoveEmbeddedImage(ImageItem image)
    {
        ArgumentNullException.ThrowIfNull(image);
        return Edit(d => LabelImages.RemoveEmbedded(d, image));
    }

    /// <summary>Wechselt die Quelle: eingebettet bettet eine verknüpfte Datei ein, verknüpft/aus Daten entfernt eingebettete Daten.</summary>
    public bool SetImageSource(ImageItem image, ImageSourceKind kind)
    {
        ArgumentNullException.ThrowIfNull(image);
        if (kind == SourceOf(image)) return false;
        switch (kind)
        {
            case ImageSourceKind.Embedded:
                if (LinkedFile(image.Path, template: true) is not null) return EmbedLinkedImage(image);
                return Edit(_ => image.Path = null);
            case ImageSourceKind.Linked:
                return Edit(d =>
                {
                    LabelImages.RemoveEmbedded(d, image);
                    // Leer bis eine Datei gewählt ist (Fehler am Objekt „hat keine Daten“)
                    image.Path = Template.Escape(image.OriginalFileName ?? "");
                });
            default:
                return Edit(d =>
                {
                    LabelImages.RemoveEmbedded(d, image);
                    var first = Variables.FirstOrDefault(v => !string.IsNullOrEmpty(v.Name));
                    // Ohne Variable ein Platzhalter mit dem Namen der Objektart: der Fehler am Objekt zeigt, dass sie fehlt
                    image.Path = Template.Placeholder(first?.Name ?? DesignerStrings.Designer_Type_Image);
                });
        }
    }

    /// <summary>Die Quelle eines Bildobjekts.</summary>
    public static ImageSourceKind SourceOf(ImageItem image)
    {
        if (!string.IsNullOrWhiteSpace(image.ImageBase64) || image.AssetId is not null) return ImageSourceKind.Embedded;
        if (image.Path is { } path && Template.Parse(path).HasPlaceholders) return ImageSourceKind.DataSource;
        return image.Path is null ? ImageSourceKind.Embedded : ImageSourceKind.Linked;
    }

    /// <summary>Eigenschaften des Bildes, das das Objekt gerade zeigt (mit den Werten der Vorschau); null mit Fehler.</summary>
    public ImageInfo? ImageInfoOf(ImageItem image, out string? error) => LabelImages.Inspect(Document, image, Analysis.Data, out error);

    /// <summary>„Auf Originalgröße zurücksetzen“: Rahmen = natürliche Größe des Bildes (sonst die beim Einfügen gemerkte).</summary>
    public bool ResetImageSize(ImageItem image)
    {
        ArgumentNullException.ThrowIfNull(image);
        double? width = image.OriginalWidthMm, height = image.OriginalHeightMm;
        if (ImageInfoOf(image, out _) is { } info) (width, height) = (info.WidthMm, info.HeightMm);
        if (width is not { } w || height is not { } h) return false;
        return Edit(_ =>
        {
            image.WidthMm = Math.Clamp(DesignerGeometry.Clean(w), LabelValidator.MinSizeMm, LabelValidator.MaxSizeMm);
            image.HeightMm = Math.Clamp(DesignerGeometry.Clean(h), LabelValidator.MinSizeMm, LabelValidator.MaxSizeMm);
        });
    }

    /// <summary>
    /// Neue Breite und/oder Höhe; mit „Seitenverhältnis beibehalten“ folgt das andere Maß (wenn nur eines geändert wurde).
    /// </summary>
    internal static void ResizeImage(ImageItem image, double? width, double? height)
    {
        double ratio = image.WidthMm > 0 ? image.HeightMm / image.WidthMm : 1;
        if (width is { } w) image.WidthMm = w;
        if (height is { } h) image.HeightMm = h;
        if (!image.KeepAspectRatio || !double.IsFinite(ratio) || ratio <= 0 || width.HasValue == height.HasValue) return;
        if (width is { } nw) image.HeightMm = Math.Clamp(DesignerGeometry.Clean(nw * ratio), LabelValidator.MinSizeMm, LabelValidator.MaxSizeMm);
        else if (height is { } nh) image.WidthMm = Math.Clamp(DesignerGeometry.Clean(nh / ratio), LabelValidator.MinSizeMm, LabelValidator.MaxSizeMm);
    }

    /// <summary>Voller Pfad der verknüpften Datei (fester Pfad, relativ zum Etikett aufgelöst); null ohne festen Pfad.</summary>
    public string? LinkedFile(string? path, bool template)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        string literal = path;
        if (template)
        {
            var parsed = Template.Parse(path);
            if (!parsed.IsValid || parsed.HasPlaceholders) return null;
            literal = parsed.Render(ResolvedLabel.Empty.Values);
        }
        try
        {
            if (Path.IsPathFullyQualified(literal)) return Path.GetFullPath(literal);
            return LabelImages.BaseDirectory(Document) is { } folder ? Path.GetFullPath(Path.Combine(folder, literal)) : null;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }

    private static byte[] ImageFileBytes(string path)
    {
        try
        {
            var info = new FileInfo(path);
            if (info.Length > ImageLimits.MaxFileBytes)
                throw new ImageDecodeException(string.Format(System.Globalization.CultureInfo.CurrentCulture, ImageStrings.Image_Error_FileTooLarge, MaxImageMegabytes));
            return File.ReadAllBytes(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new ImageDecodeException(string.Format(System.Globalization.CultureInfo.CurrentCulture, ImageStrings.Image_Error_FileRead, path, ex.Message), ex);
        }
    }

    // ================= Hintergrund =================

    /// <summary>Hintergrund ein- oder ausschalten (aus = kein Hintergrund, eine eingebettete Datei wird entfernt).</summary>
    public bool SetBackground(bool enabled)
    {
        var setup = Setup;
        if (enabled == setup.Background is not null) return false;
        return Edit(d =>
        {
            if (enabled)
            {
                d.Setup.Background = new LabelBackground();
                return;
            }
            var old = d.Setup.Background;
            d.Setup.Background = null;
            if (old is not null) LabelImages.PruneAsset(d, old.AssetId);
        });
    }

    /// <summary>Hintergrundbild einbetten; false mit Meldung bei ungeeigneten Daten.</summary>
    public bool LoadBackground(byte[] data, string? fileName)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (Read(data, fileName, out var error) is null)
        {
            _state.Report(NoticeKind.Error, error!);
            return false;
        }
        return Edit(d => LabelImages.Embed(d, d.Setup.Background ??= new LabelBackground(), data, fileName));
    }

    /// <summary>Hintergrundbild verknüpfen; false mit Meldung, wenn sich die Datei nicht lesen lässt.</summary>
    public bool LinkBackground(string fullPath)
    {
        try
        {
            LabelImages.Read(ImageFileBytes(fullPath), fullPath);
        }
        catch (ImageDecodeException ex)
        {
            _state.Report(NoticeKind.Error, ex.Message);
            return false;
        }
        return Edit(d => LabelImages.Link(d, d.Setup.Background ??= new LabelBackground(), fullPath));
    }

    /// <summary>„Bild im Dokument einbetten“ für den Hintergrund: die verknüpfte Datei wird eingebettet.</summary>
    public bool EmbedLinkedBackground()
    {
        if (Setup.Background is not { } background || LinkedFile(background.ImagePath, template: false) is not { } path)
        {
            _state.Report(NoticeKind.Error, ImageStrings.Image_Designer_NothingToEmbed);
            return false;
        }
        byte[] data;
        try
        {
            data = ImageFileBytes(path);
            LabelImages.Read(data, path, background.Page);
        }
        catch (ImageDecodeException ex)
        {
            _state.Report(NoticeKind.Error, ex.Message);
            return false;
        }
        return Edit(d => LabelImages.Embed(d, d.Setup.Background!, data, Path.GetFileName(path)));
    }

    /// <summary>„Eingebettetes Bild entfernen“ für den Hintergrund.</summary>
    public bool RemoveBackgroundImage()
    {
        if (Setup.Background is not { } background) return false;
        return Edit(d =>
        {
            LabelImages.RemoveEmbedded(d, background);
            background.ImagePath = null;
        });
    }
}
