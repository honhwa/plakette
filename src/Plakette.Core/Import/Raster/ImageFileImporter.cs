// SPDX-License-Identifier: MIT
using System.Globalization;
using Plakette.Core.Extensibility;
using Plakette.Core.Format;
using Plakette.Core.Model;
using Plakette.Core.Rendering.Images;
using Plakette.Core.Resources;

namespace Plakette.Core.Import.Raster;

/// <summary>
/// Eingebauter Import von Bilddateien als neues Etikett (Spezifikation §7 C18c): PNG, BMP, JPEG, GIF (erstes Bild), TIFF,
/// WebP und PDF. Jede Seite (TIFF, PDF) wird ein Etikett in der Größe des Bildes mit dem Bild als eingebettetem Bildobjekt
/// an (0, 0). Das ist kein Ersatz für das Einfügen eines Bildes im Designer: Es entsteht ein neues Etikett.
/// </summary>
/// <remarks>
/// <para>
/// Größe: aus der Auflösung der Datei (PNG <c>pHYs</c>, JPEG JFIF, BMP, TIFF; PDF aus der Seitengröße). Nennt die Datei
/// keine, gilt die Einstellung <c>dpi</c> bzw. 203 dpi, mit Hinweis im Bericht. Größer als das größte Etikett
/// (<see cref="LabelSetup.MaxWidthMm"/> × <see cref="LabelSetup.MaxHeightMm"/>) wird proportional verkleinert, kleiner als
/// das kleinste Etikett vergrößert nur das Etikett – beides mit Hinweis.
/// </para>
/// <para>
/// Gelesen wird mit den Bildlesern von Plakette (<see cref="LabelImages"/>; PDF über PDFium, das ohnehin für PDF-Bilder
/// dabei ist). Einstellungen: <c>dpi</c> (203, 300, 600) = Auflösung des Etiketts und – ohne Angabe in der Datei – des
/// Bildes; <c>label</c> = nur diese Seite (ab 1).
/// </para>
/// </remarks>
public sealed class ImageFileImporter : ILabelImporter, IImportMessages
{
    /// <summary>Kennung des Importers.</summary>
    public const string ImporterId = "image";

    /// <summary>Schlüssel der Einstellung für die Auflösung.</summary>
    public const string DpiSetting = "dpi";

    /// <summary>Schlüssel der Einstellung für die Auswahl einer Seite.</summary>
    public const string LabelSetting = "label";

    /// <summary>Auflösung, wenn weder Datei noch Einstellung eine nennen.</summary>
    public const int DefaultDpi = 203;

    /// <summary>Höchstzahl der Seiten (TIFF, PDF), die Etiketten werden.</summary>
    public const int MaxPages = 100;

    /// <summary>Die Formate, die dieser Importer liest.</summary>
    private static readonly ImageFormat[] s_formats =
        [ImageFormat.Png, ImageFormat.Jpeg, ImageFormat.Bmp, ImageFormat.Gif, ImageFormat.Tiff, ImageFormat.WebP, ImageFormat.Pdf];

    /// <inheritdoc/>
    public string Id => ImporterId;

    /// <inheritdoc/>
    public string DisplayName => PrinterImportStrings.PrinterImport_Image_DisplayName;

    /// <inheritdoc/>
    public IReadOnlyList<string> Extensions { get; } = [.. s_formats.SelectMany(ImageFormats.ExtensionsOf).Where(e => e != "rle").Select(e => "." + e)];

    /// <inheritdoc/>
    public IImportMessages? Messages => this;

    /// <summary>Meldet den Importer im Katalog an (beim Start der App, in Tests).</summary>
    public static void Register(ModuleCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        catalog.AddImporter(new ImageFileImporter());
    }

    /// <inheritdoc/>
    /// <remarks>Am Inhalt erkannt (Kennung der Datei, <see cref="ImageFormats.Detect"/>), nicht an der Endung allein.</remarks>
    public bool CanImport(string fileName, ReadOnlySpan<byte> header) => s_formats.Contains(ImageFormats.Detect(header, fileName));

    /// <inheritdoc/>
    public ImportResult Import(Stream input, string sourceName, ImportOptions options, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(options);
        var culture = options.Culture ?? CultureInfo.CurrentUICulture;
        byte[] data = ImportFiles.ReadAll(input, Math.Min(options.MaxInputBytes, ImageLimits.MaxFileBytes), sourceName, culture);
        int? setting = ImportFiles.Dpi(options, DpiSetting, culture, ImportFiles.Text(nameof(PrinterImportStrings.PrinterImport_Image_Error_Dpi), culture));
        var format = ImageFormats.Detect(data, sourceName);
        if (!s_formats.Contains(format))
            throw new LabelImportException(string.Format(culture, ImportFiles.Text(nameof(PrinterImportStrings.PrinterImport_Image_Error_Read), culture), sourceName,
                ImageStrings.ResourceManager.GetString(nameof(ImageStrings.Image_Error_Format), culture) ?? ImageStrings.Image_Error_Format));

        var report = new ImportReport(Id, sourceName);
        var document = new LabelDocument { Labels = [] };
        string name = Path.GetFileNameWithoutExtension(sourceName);
        try
        {
            var first = LabelImages.Read(data, sourceName, 1);
            int pages = Math.Min(first.PageCount, MaxPages);
            if (first.PageCount > MaxPages)
                report.Add(ImportOutcome.Missing, "limit.pages", null, null, Number(MaxPages, culture), Number(first.PageCount, culture));
            var fileDpi = FileDpi(data, format, first);
            for (int page = 1; page <= pages; page++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var info = page == 1 ? first : LabelImages.Read(data, sourceName, page);
                string? where = first.PageCount > 1 ? string.Format(culture, ImportFiles.Text(nameof(PrinterImportStrings.PrinterImport_Image_LocationPage), culture), page) : null;
                document.Labels.Add(Label(document, data, sourceName, info, format, page, page == 1 ? fileDpi : FileDpi(data, format, info), setting,
                    first.PageCount > 1 ? string.Format(culture, ImportFiles.Text(nameof(PrinterImportStrings.PrinterImport_Image_LabelNamePage), culture), name, page) : name, where, report, culture));
            }
        }
        catch (ImageDecodeException ex)
        {
            throw new LabelImportException(string.Format(culture, ImportFiles.Text(nameof(PrinterImportStrings.PrinterImport_Image_Error_Read), culture), sourceName, ex.Message), ex);
        }
        catch (Exception ex) when (ex.GetType() == typeof(Exception) || ex is InvalidOperationException or ArgumentException or InsufficientMemoryException)
        {
            // SEC-017: Skia meldet fehlenden Speicher für ein Bild als System.Exception – ein Fehler der Datei, kein Absturz
            System.Diagnostics.Trace.TraceWarning($"Plakette: Import des Bildes „{sourceName}“ abgebrochen: {ex.GetType().Name} {ex.Message}");
            // Der Typname steht nur im Trace; der Benutzer bekommt einen übersetzten Grund
            throw new LabelImportException(string.Format(culture, ImportFiles.Text(nameof(PrinterImportStrings.PrinterImport_Image_Error_Resources), culture), sourceName), ex);
        }
        ImportFiles.SelectLabel(document, options, LabelSetting, culture, ImportFiles.Text(nameof(PrinterImportStrings.PrinterImport_Image_Error_Label), culture));
        return new ImportResult(document, report);
    }

    /// <summary>Ein Etikett mit dem Bild einer Seite in Originalgröße.</summary>
    private static LabelDefinition Label(LabelDocument document, byte[] data, string sourceName, ImageInfo info, ImageFormat format, int page,
        double? fileDpi, int? setting, string name, string? where, ImportReport report, CultureInfo culture)
    {
        double width = info.WidthMm, height = info.HeightMm;
        if (info.IsVector || fileDpi is not null)
        {
            if (!info.IsVector) report.Add(ImportOutcome.Taken, "dpi.file", where, null, Number(Math.Round(fileDpi!.Value), culture));
        }
        else
        {
            // Ohne Angabe in der Datei: Einstellung bzw. 203 dpi
            int dpi = setting ?? DefaultDpi;
            width = info.PixelWidth * Units.MmPerInch / dpi;
            height = info.PixelHeight * Units.MmPerInch / dpi;
            report.Add(ImportOutcome.Approximated, "dpi.assumed", where, null, Number(dpi, culture));
        }

        // Originalgröße des Bildes, wie der Importer sie bestimmt hat (vor dem Verkleinern): „Originalgröße“ im Designer
        // stellt dann genau diese Größe wieder her, auch ohne Auflösung in der Datei (der Bildleser nähme 96 dpi an)
        double originalWidth = Round(width), originalHeight = Round(height);
        double scale = Math.Min(1, Math.Min(LabelSetup.MaxWidthMm / width, LabelSetup.MaxHeightMm / height));
        if (scale < 1)
        {
            report.Add(ImportOutcome.Approximated, "scaled", where, null, Mm(width, culture), Mm(height, culture), Mm(width * scale, culture), Mm(height * scale, culture));
            width *= scale;
            height *= scale;
        }
        width = Math.Max(Round(width), LabelValidator.MinSizeMm);
        height = Math.Max(Round(height), LabelValidator.MinSizeMm);
        double labelWidth = Math.Max(width, LabelSetup.MinWidthMm), labelHeight = Math.Max(height, LabelSetup.MinHeightMm);
        if (labelWidth > width || labelHeight > height)
            report.Add(ImportOutcome.Approximated, "small", where, null, Mm(width, culture), Mm(height, culture), Mm(labelWidth, culture), Mm(labelHeight, culture));

        // Auflösung des Etiketts: Einstellung, sonst die der Datei, wenn Plakette sie kennt, sonst 203 dpi
        int labelDpi = setting ?? (fileDpi is { } d && Units.SupportedDpi.FirstOrDefault(s => Math.Abs(s - d) < 1) is var known and > 0 ? known : DefaultDpi);
        var label = new LabelDefinition
        {
            Name = name,
            OriginalFileName = sourceName,
            Setup = new LabelSetup { WidthMm = labelWidth, HeightMm = labelHeight, Dpi = labelDpi },
        };
        var item = new ImageItem { X = 0, Y = 0, WidthMm = width, HeightMm = height, KeepAspectRatio = true, Page = page };
        LabelImages.Embed(document, item, data, sourceName);
        item.OriginalWidthMm = originalWidth;
        item.OriginalHeightMm = originalHeight;
        label.MainPage.Items.Add(item);
        report.Add(ImportOutcome.Taken, info.IsVector ? "vector" : "image", where, item.Id,
            Number(info.PixelWidth, culture), Number(info.PixelHeight, culture), FormatName(format), Mm(width, culture), Mm(height, culture));
        return label;
    }

    /// <summary>
    /// Die Auflösung, die die Datei selbst nennt; null = keine. PNG, JPEG und BMP aus dem Kopf; TIFF über die Größe, die der
    /// Leser aus dem Tag berechnet hat (ohne Tag nimmt er 96 dpi an – das gilt hier als „keine Angabe“).
    /// </summary>
    private static double? FileDpi(byte[] data, ImageFormat format, ImageInfo info)
    {
        if (info.IsVector) return null;
        if (format is ImageFormat.Png or ImageFormat.Jpeg or ImageFormat.Bmp) return ImageDecoder.Resolution(data, format).X;
        if (format != ImageFormat.Tiff || info.WidthMm <= 0) return null;
        double dpi = info.PixelWidth * Units.MmPerInch / info.WidthMm;
        return Math.Abs(dpi - ImageLimits.DefaultDpi) < 0.01 ? null : dpi;
    }

    /// <inheritdoc/>
    public string? Format(string code, IReadOnlyList<string> arguments, CultureInfo culture) =>
        ImportFiles.Format("PrinterImport_Image_Report_", code, arguments, culture);

    /// <summary>Alle Codes des Berichts (Tests prüfen, dass jeder einen Text in allen Sprachen hat).</summary>
    internal static IReadOnlyList<string> Codes { get; } = ["image", "vector", "dpi.file", "dpi.assumed", "scaled", "small", "limit.pages"];

    private static string FormatName(ImageFormat format) => format == ImageFormat.Jpeg ? "JPEG" : format.ToString().ToUpperInvariant();

    private static string Number(double value, CultureInfo culture) => value.ToString("0", culture);

    private static string Mm(double value, CultureInfo culture) => value.ToString("0.##", culture);

    /// <summary>mm auf 2 Nachkommastellen (Etikettengröße wie im Designer).</summary>
    private static double Round(double mm) => Math.Round(mm, 2, MidpointRounding.AwayFromZero);
}
