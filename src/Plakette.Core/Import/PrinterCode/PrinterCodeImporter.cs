// SPDX-License-Identifier: MIT
using System.Globalization;
using Plakette.Core.Extensibility;
using Plakette.Core.Model;
using Plakette.Core.Resources;

namespace Plakette.Core.Import.PrinterCode;

/// <summary>
/// Ein Importer für Druckdaten einer Druckersprache (Spezifikation §7 C18): Die Datei ist ein Druckauftrag, kein
/// Etikett eines Etikettenprogramms. „Druck in Datei“ darf deshalb auf seine Endungen schreiben
/// (<see cref="Printing.Languages.PrintToFile.IsLabelTarget"/>). Nur für die eingebauten Importer (intern): ein Modul
/// von außen kann so den Schutz der Etikettendateien nicht aufheben.
/// </summary>
internal interface IPrinterCodeImporter : ILabelImporter
{
    /// <summary>Die Druckersprache, die der Importer liest (und an die er die Etiketten bindet).</summary>
    PrinterLanguage Language { get; }
}

/// <summary>
/// Gemeinsamer Rahmen der eingebauten Importer für DPL, SBPL und cab JScript (Spezifikation §7 C18b) nach dem Vorbild
/// des ZPL-Imports: nur lesen, kein Befehl wird ausgeführt oder an einen Drucker gesendet; was der Import nicht
/// übersetzt, steht mit Zeile und Befehl im Bericht. Einstellungen: <c>dpi</c> (Auflösung; nennt die Datei sie, gilt die Datei;
/// ohne Angabe 203 mit Hinweis) und <c>label</c> (nur dieses Etikett, ab 1).
/// </summary>
public abstract class PrinterCodeImporter : IPrinterCodeImporter, IImportMessages
{
    /// <summary>Schlüssel der Einstellung für die Auflösung (wie beim ZPL-Import).</summary>
    public const string DpiSetting = "dpi";

    /// <summary>Schlüssel der Einstellung für die Auswahl eines Etiketts (wie beim ZPL-Import).</summary>
    public const string LabelSetting = "label";

    /// <summary>Größte Datei in Bytes (höchstens <see cref="ImportOptions.MaxInputBytes"/>).</summary>
    public const long MaxBytes = 64L * 1024 * 1024;

    /// <summary>Auflösung, wenn weder die Datei noch die Einstellung sie nennt.</summary>
    public const int DefaultDpi = 203;

    private readonly string _prefix;

    /// <summary>Neuer Importer mit Kennung, Sprache, Präfix der Texte in <see cref="PrinterImportStrings"/> und Endungen.</summary>
    private protected PrinterCodeImporter(string id, PrinterLanguage language, string prefix, IReadOnlyList<string> extensions)
    {
        Id = id;
        Language = language;
        _prefix = prefix;
        Extensions = extensions;
    }

    /// <inheritdoc/>
    public string Id { get; }

    /// <inheritdoc/>
    public PrinterLanguage Language { get; }

    /// <inheritdoc/>
    public string DisplayName => Text("DisplayName", CultureInfo.CurrentUICulture);

    /// <inheritdoc/>
    public IReadOnlyList<string> Extensions { get; }

    /// <inheritdoc/>
    public IImportMessages? Messages => this;

    /// <inheritdoc/>
    public abstract bool CanImport(string fileName, ReadOnlySpan<byte> header);

    /// <summary>Liest die Befehle der Datei in ein Dokument (noch nicht normalisiert); wirft bei einer Datei ohne Etikett.</summary>
    private protected abstract LabelDocument Interpret(PrinterCodeSession session, CancellationToken cancellationToken);

    /// <inheritdoc/>
    public ImportResult Import(Stream input, string sourceName, ImportOptions options, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(options);
        sourceName ??= "";
        var culture = options.Culture ?? CultureInfo.CurrentUICulture;
        byte[] data = ReadAll(input, Math.Min(options.MaxInputBytes, MaxBytes), sourceName, culture);

        int dpi = DefaultDpi;
        bool given = false;
        if (options.Settings.TryGetValue(DpiSetting, out var dpiText) && dpiText.Trim().Length > 0)
        {
            if (!int.TryParse(dpiText.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out dpi) || !Units.SupportedDpi.Contains(dpi))
                throw new LabelImportException(string.Format(culture, Text("Error_Dpi", culture), dpiText.Trim()));
            given = true;
        }

        var report = new ImportReport(Id, sourceName);
        var session = new PrinterCodeSession(data, dpi, given, culture, report, _prefix, Language, sourceName);
        LabelDocument document;
        try
        {
            document = Interpret(session, cancellationToken);
        }
        catch (Exception ex) when (ex.GetType() == typeof(Exception) || ex is InvalidOperationException or ArgumentException or InsufficientMemoryException
            or OverflowException or IndexOutOfRangeException)
        {
            // SEC-017: Skia meldet fehlenden Speicher als System.Exception – ein Fehler der Datei, kein Absturz
            System.Diagnostics.Trace.TraceWarning($"Plakette: Import ({Id}) von „{sourceName}“ abgebrochen: {ex.GetType().Name}");
            throw new LabelImportException(string.Format(culture, Text("Error_Resources", culture), sourceName), ex);
        }

        if (options.Settings.TryGetValue(LabelSetting, out var labelText) && labelText.Trim().Length > 0)
        {
            if (!int.TryParse(labelText.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int index) || index < 1 || index > document.Labels.Count)
                throw new LabelImportException(string.Format(culture, Text("Error_Label", culture), labelText.Trim(), document.Labels.Count));
            var chosen = document.Labels[index - 1];
            document.Labels = [chosen];
            // Nur die Bilder des gewählten Etiketts behalten
            var used = chosen.Pages.SelectMany(page => page.Items).SelectMany(ItemTree.SelfAndDescendants).OfType<ImageItem>()
                .Select(i => i.AssetId).ToHashSet(StringComparer.Ordinal);
            document.Assets = [.. document.Assets.Where(a => used.Contains(a.Id))];
        }
        return new ImportResult(document, report);
    }

    /// <inheritdoc/>
    public string? Format(string code, IReadOnlyList<string> arguments, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(code);
        ArgumentNullException.ThrowIfNull(arguments);
        string? pattern = PrinterImportStrings.ResourceManager.GetString(_prefix + "Report_" + code.Replace('.', '_'), culture);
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

    /// <summary>Alle Codes des Berichts (gleich für die drei Sprachen; Tests prüfen, dass jeder einen Text hat).</summary>
    internal static IReadOnlyList<string> Codes { get; } =
    [
        "label", "setup.dpi", "setup.dpiFile", "setup.dpiSetting", "setup.size", "setup.clamped", "setup.media", "setup.darkness", "setup.speed",
        "setup.cutter", "setup.printMode", "setup.offset", "setup.rotate180", "setup.units", "quantity", "encoding",
        "text", "text.font", "text.rotated", "text.functions", "barcode", "barcode.unsupported", "barcode.approximated",
        "line", "box", "circle", "inverse", "graphic", "graphic.stored", "graphic.missing", "graphic.format", "graphic.invalid",
        "graphic.tooLarge", "counter", "counter.approximated", "printer", "unknown", "stray",
        "format.unterminated", "report.truncated", "limit.labels", "limit.items", "field.truncated",
    ];

    /// <summary>Ein Text dieses Importers (Schlüssel ohne Präfix).</summary>
    private protected string Text(string name, CultureInfo culture) =>
        PrinterImportStrings.ResourceManager.GetString(_prefix + name, culture) ?? _prefix + name;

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

    /// <summary>
    /// Die ersten bedeutsamen Bytes des Kopfs: überspringt Leerraum, NUL und die Rahmenzeichen STX/ETX (SATO umschließt
    /// SBPL oft mit ihnen); gibt den Rest ab dort zurück.
    /// </summary>
    private protected static ReadOnlySpan<byte> SkipBlank(ReadOnlySpan<byte> header, bool skipStx)
    {
        int i = 0;
        while (i < header.Length && (header[i] is 0x00 or 0x20 or 0x09 or 0x0D or 0x0A || (skipStx && header[i] is 0x02 or 0x03))) i++;
        // UTF-8-Kennung am Anfang einer Textdatei
        if (header.Length - i >= 3 && header[i] == 0xEF && header[i + 1] == 0xBB && header[i + 2] == 0xBF) return SkipBlank(header[(i + 3)..], skipStx);
        return header[i..];
    }
}
