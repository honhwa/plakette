// SPDX-License-Identifier: MIT
using System.Globalization;
using Plakette.Core.Extensibility;
using Plakette.Core.Model;
using Plakette.Core.Resources;

namespace Plakette.Core.Import.Zpl;

/// <summary>
/// Eingebauter Import von ZPL (E3, B12): <c>.zpl</c>, <c>.prn</c> und <c>.txt</c> – auch „Druck in Datei“, mehrere
/// Etiketten in einer Datei (jedes Format ein Etikett) und gespeicherte Formate (<c>^DF</c> mit <c>^FN</c> als
/// Variablen, Abrufe mit <c>^XF</c>). Nur lesen: kein Befehl wird ausgeführt, an einen Drucker gesendet oder als eigener
/// ZPL-Code ins Etikett übernommen (IC-597); was der Import nicht übersetzt, steht im Bericht. Grundlage ist allein die
/// öffentliche ZPL-Programmieranleitung.
/// </summary>
/// <remarks>
/// Einstellungen (<see cref="ImportOptions.Settings"/>): <c>dpi</c> = Auflösung der Datei (203, 300, 600; ZPL nennt sie
/// nicht, ohne Angabe 203 mit Hinweis im Bericht), <c>label</c> = nur dieses Etikett (ab 1) übernehmen.
/// </remarks>
public sealed class ZplImporter : ILabelImporter, IImportMessages
{
    /// <summary>Kennung des Importers.</summary>
    public const string ImporterId = "zpl";

    /// <summary>Schlüssel der Einstellung für die Auflösung.</summary>
    public const string DpiSetting = "dpi";

    /// <summary>Schlüssel der Einstellung für die Auswahl eines Etiketts.</summary>
    public const string LabelSetting = "label";

    /// <summary>Größte ZPL-Datei in Bytes (höchstens <see cref="ImportOptions.MaxInputBytes"/>).</summary>
    public const long MaxZplBytes = 64L * 1024 * 1024;

    /// <summary>Auflösung, wenn die Einstellung fehlt.</summary>
    public const int DefaultDpi = 203;

    /// <inheritdoc/>
    public string Id => ImporterId;

    /// <inheritdoc/>
    public string DisplayName => ZplImportStrings.ZplImport_DisplayName;

    /// <inheritdoc/>
    public IReadOnlyList<string> Extensions { get; } = [".zpl", ".prn", ".txt"];

    /// <inheritdoc/>
    public IImportMessages? Messages => this;

    /// <summary>Meldet den Importer im Katalog an (beim Start der App, in Tests).</summary>
    public static void Register(ModuleCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        catalog.AddImporter(new ZplImporter());
    }

    /// <inheritdoc/>
    /// <remarks>ZPL erkennt der Importer am Formatbeginn <c>^XA</c> (auch klein) oder am Laden einer Grafik (<c>~DG</c>, <c>~DY</c>) im Kopf der Datei.</remarks>
    public bool CanImport(string fileName, ReadOnlySpan<byte> header)
    {
        for (int i = 0; i + 2 < header.Length; i++)
        {
            byte a = header[i];
            if (a is not ((byte)'^' or (byte)'~')) continue;
            byte b = (byte)(header[i + 1] & 0xDF), c = (byte)(header[i + 2] & 0xDF);
            if (a == '^' && b == 'X' && c == 'A') return true;
            if (a == '~' && b == 'D' && c is (byte)'G' or (byte)'Y') return true;
            // Präfix umgestellt (^CC/~CC): dann hilft nur ein Blick auf die erste Umstellung
            if (b == 'C' && c == 'C') return true;
        }
        return false;
    }

    /// <inheritdoc/>
    public ImportResult Import(Stream input, string sourceName, ImportOptions options, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(options);
        var culture = options.Culture ?? CultureInfo.CurrentUICulture;
        long limit = Math.Min(options.MaxInputBytes, MaxZplBytes);
        byte[] data = ReadAll(input, limit, sourceName, culture);

        int dpi = DefaultDpi;
        bool given = false;
        if (options.Settings.TryGetValue(DpiSetting, out var dpiText) && dpiText.Trim().Length > 0)
        {
            if (!int.TryParse(dpiText.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out dpi) || !Units.SupportedDpi.Contains(dpi))
                throw new LabelImportException(string.Format(culture, ZplImportStrings.ZplImport_Error_Dpi, dpiText.Trim()));
            given = true;
        }

        var report = new ImportReport(Id, sourceName);
        LabelDocument document;
        try
        {
            document = new ZplInterpreter(data, dpi, given, culture, report).Run(sourceName, cancellationToken);
        }
        catch (Exception ex) when (ex.GetType() == typeof(Exception) || ex is InvalidOperationException or ArgumentException or InsufficientMemoryException)
        {
            // SEC-017: Skia meldet fehlenden Speicher für ein Bild als System.Exception – ein Fehler der Datei, kein Absturz
            System.Diagnostics.Trace.TraceWarning($"Plakette: ZPL-Import von „{sourceName}“ abgebrochen: {ex.GetType().Name} {ex.Message}");
            throw new LabelImportException(string.Format(culture, ZplImportStrings.ZplImport_Error_Resources, sourceName), ex);
        }

        if (options.Settings.TryGetValue(LabelSetting, out var labelText) && labelText.Trim().Length > 0)
        {
            if (!int.TryParse(labelText.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int index) || index < 1 || index > document.Labels.Count)
                throw new LabelImportException(string.Format(culture, ZplImportStrings.ZplImport_Error_Label, labelText.Trim(), document.Labels.Count));
            var chosen = document.Labels[index - 1];
            document.Labels = [chosen];
            // Nur die Bilder des gewählten Etiketts behalten
            var used = chosen.Pages.SelectMany(page => page.Items).SelectMany(Model.ItemTree.SelfAndDescendants).OfType<ImageItem>().Select(i => i.AssetId).ToHashSet(StringComparer.Ordinal);
            document.Assets = [.. document.Assets.Where(a => used.Contains(a.Id))];
        }
        return new ImportResult(document, report);
    }

    /// <summary>Liest höchstens <paramref name="limit"/> Bytes; mehr ist ein Fehler (Schutz vor Bomben, auch bei Strömen ohne Länge).</summary>
    private static byte[] ReadAll(Stream input, long limit, string sourceName, CultureInfo culture)
    {
        if (input.CanSeek && input.Length - input.Position > limit) throw TooLarge(sourceName, limit, culture);
        using var buffer = new MemoryStream();
        var chunk = new byte[81_920];
        long total = 0;
        int read;
        while ((read = input.Read(chunk, 0, chunk.Length)) > 0)
        {
            total += read;
            if (total > limit) throw TooLarge(sourceName, limit, culture);
            buffer.Write(chunk, 0, read);
        }
        return buffer.ToArray();
    }

    private static LabelImportException TooLarge(string sourceName, long limit, CultureInfo culture) =>
        new(string.Format(culture, Strings.Core_Import_TooLarge, sourceName, limit / (1024 * 1024)));

    /// <inheritdoc/>
    public string? Format(string code, IReadOnlyList<string> arguments, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(code);
        ArgumentNullException.ThrowIfNull(arguments);
        string key = "ZplImport_Report_" + code.Replace('.', '_');
        string? pattern = ZplImportStrings.ResourceManager.GetString(key, culture);
        if (pattern is null) return null;
        try
        {
            return string.Format(culture, pattern, [.. arguments]);
        }
        catch (FormatException)
        {
            return pattern;
        }
    }

    /// <summary>Alle Codes des Berichts (Tests prüfen, dass jeder einen Text in allen Sprachen hat).</summary>
    internal static IReadOnlyList<string> Codes { get; } =
    [
        "label", "storedFormat", "recall", "recall.formatMissing", "recall.second", "recall.field", "settingsBlock", "setup", "setup.dpi",
        "setup.size", "setup.clamped", "setup.media", "setup.printMode", "setup.mirror", "setup.relativeDarkness", "setup.units", "encoding",
        "quantity", "comment", "template", "format.unterminated", "outsideFormat", "printer", "action", "unknown", "stray", "report.truncated",
        "limit.labels", "limit.items", "limit.graphics", "field.truncated", "variable", "serial", "serial.mask", "clock", "text",
        "text.font", "text.loadedFont", "text.typeset", "text.lines", "text.indent", "text.hexBlock", "text.reverse", "text.fontSize", "font.alias",
        "font.download", "barcode", "barcode.unsupported", "barcode.approximated", "barcode.addOn", "barcode.addOnAlone",
        "barcode.typeset", "barcode.content", "barcode.notShown", "barcode.humanReadable", "line", "box", "circle", "ellipse", "diagonal", "diagonal.approximated", "symbol",
        "symbol.unsupported", "graphic", "graphic.stored", "graphic.download", "graphic.missing", "graphic.tooLarge", "graphic.invalid",
        "graphic.format", "graphic.budget", "graphic.png", "rfid", "rfid.read", "rfid.lock", "rfid.epc", "rfid.setup", "rfid.unsupported",
    ];
}
