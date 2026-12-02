// SPDX-License-Identifier: MIT
using System.Globalization;
using Plakette.Core.Extensibility;
using Plakette.Core.Model;
using Plakette.Core.Resources;

namespace Plakette.Core.Import.Printer;

/// <summary>
/// Gemeinsamer Rahmen der eingebauten Importer für Druckdaten anderer Druckersprachen als ZPL (Spezifikation §7 C18):
/// Lesen mit Größengrenze, Einstellungen <c>dpi</c> und <c>label</c> wie beim ZPL-Import, Bericht mit Texten aus
/// <see cref="PrinterImportStrings"/>. Nur lesen: kein Befehl wird ausgeführt oder an einen Drucker gesendet.
/// </summary>
/// <remarks>
/// Druckdaten sind keine Etikettendateien: „Druck in Datei“ darf ihre Endungen (z. B. <c>.prn</c>) weiter beschreiben
/// (<see cref="Printing.Languages.PrintToFile.IsLabelTarget"/>).
/// </remarks>
public abstract class PrinterDataImporter : ILabelImporter, IImportMessages
{
    /// <summary>Schlüssel der Einstellung für die Auflösung (wie beim ZPL-Import).</summary>
    public const string DpiSetting = "dpi";

    /// <summary>Schlüssel der Einstellung für die Auswahl eines Etiketts (wie beim ZPL-Import).</summary>
    public const string LabelSetting = "label";

    /// <summary>Auflösung, wenn weder Datei noch Einstellung sie nennen.</summary>
    public const int DefaultDpi = 203;

    /// <summary>Größte Datei in Bytes (höchstens <see cref="ImportOptions.MaxInputBytes"/>).</summary>
    public const long MaxDataBytes = 64L * 1024 * 1024;

    /// <inheritdoc/>
    public abstract string Id { get; }

    /// <inheritdoc/>
    public abstract string DisplayName { get; }

    /// <inheritdoc/>
    public abstract IReadOnlyList<string> Extensions { get; }

    /// <inheritdoc/>
    public IImportMessages? Messages => this;

    /// <summary>Die Druckersprache, an die die importierten Etiketten gebunden werden.</summary>
    public abstract PrinterLanguage Language { get; }

    /// <summary>Teil des Schlüssels der eigenen Berichtstexte (z. B. „Epl2“ → <c>PrinterImport_Epl2_Report_…</c>).</summary>
    internal abstract string MessagePrefix { get; }

    /// <summary>Die Codes dieses Importers, die nicht zu den gemeinsamen gehören (Tests prüfen ihre Texte).</summary>
    internal abstract IReadOnlyList<string> OwnCodes { get; }

    /// <inheritdoc/>
    public abstract bool CanImport(string fileName, ReadOnlySpan<byte> header);

    /// <summary>Liest die Befehle und gibt das Dokument zurück (noch nicht normalisiert).</summary>
    internal abstract LabelDocument Interpret(byte[] data, PrinterLabelBuilder builder, string sourceName, CancellationToken cancellationToken);

    /// <inheritdoc/>
    public ImportResult Import(Stream input, string sourceName, ImportOptions options, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(options);
        var culture = options.Culture ?? CultureInfo.CurrentUICulture;
        byte[] data = ReadAll(input, Math.Min(options.MaxInputBytes, MaxDataBytes), sourceName, culture);

        int dpi = DefaultDpi;
        bool given = false;
        if (options.Settings.TryGetValue(DpiSetting, out var dpiText) && dpiText.Trim().Length > 0)
        {
            if (!int.TryParse(dpiText.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out dpi) || !Units.SupportedDpi.Contains(dpi))
                throw new LabelImportException(string.Format(culture, PrinterImportStrings.PrinterImport_Common_Error_Dpi, dpiText.Trim()));
            given = true;
        }

        var report = new ImportReport(Id, sourceName);
        var builder = new PrinterLabelBuilder(Language, dpi, given, culture, report);
        LabelDocument document;
        try
        {
            document = Interpret(data, builder, sourceName, cancellationToken);
        }
        catch (Exception ex) when (ex.GetType() == typeof(Exception) || ex is InvalidOperationException or ArgumentException or InsufficientMemoryException)
        {
            // SEC-017: Skia meldet fehlenden Speicher für ein Bild als System.Exception – ein Fehler der Datei, kein Absturz
            System.Diagnostics.Trace.TraceWarning($"Plakette: Import ({Id}) von „{sourceName}“ abgebrochen: {ex.GetType().Name}");
            throw new LabelImportException(string.Format(culture, PrinterImportStrings.PrinterImport_Common_Error_Resources, sourceName), ex);
        }
        catch (Exception ex) when (ex is ArithmeticException or IndexOutOfRangeException or FormatException)
        {
            // Sicherheitsnetz: Werte werden beim Lesen begrenzt; ein übersehener Fall bleibt ein Fehler der Datei, kein Absturz
            System.Diagnostics.Trace.TraceWarning($"Plakette: Import ({Id}) von „{sourceName}“ abgebrochen: {ex.GetType().Name}");
            throw new LabelImportException(string.Format(culture, PrinterImportStrings.PrinterImport_Common_Error_Invalid, sourceName), ex);
        }
        if (document.Labels.Count == 0)
            throw new LabelImportException(string.Format(culture, PrinterImportStrings.PrinterImport_Common_Error_NoLabel, sourceName, DisplayName));

        if (options.Settings.TryGetValue(LabelSetting, out var labelText) && labelText.Trim().Length > 0)
        {
            if (!int.TryParse(labelText.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int index) || index < 1 || index > document.Labels.Count)
                throw new LabelImportException(string.Format(culture, PrinterImportStrings.PrinterImport_Common_Error_Label, labelText.Trim(), document.Labels.Count));
            var chosen = document.Labels[index - 1];
            document.Labels = [chosen];
            // Nur die Bilder des gewählten Etiketts behalten
            var used = chosen.Pages.SelectMany(page => page.Items).SelectMany(ItemTree.SelfAndDescendants).OfType<ImageItem>()
                .Select(i => i.AssetId).ToHashSet(StringComparer.Ordinal);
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
    /// <remarks>Erst der eigene Text der Sprache (<c>PrinterImport_&lt;Sprache&gt;_Report_…</c>), dann der gemeinsame (<c>PrinterImport_Common_Report_…</c>).</remarks>
    public string? Format(string code, IReadOnlyList<string> arguments, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(code);
        ArgumentNullException.ThrowIfNull(arguments);
        string suffix = "_Report_" + code.Replace('.', '_');
        string? pattern = PrinterImportStrings.ResourceManager.GetString("PrinterImport_" + MessagePrefix + suffix, culture)
            ?? PrinterImportStrings.ResourceManager.GetString("PrinterImport_Common" + suffix, culture);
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

    /// <summary>Die gemeinsamen Codes aller Importer für Druckdaten (Tests prüfen, dass jeder einen Text in allen Sprachen hat).</summary>
    internal static IReadOnlyList<string> CommonCodes { get; } =
    [
        "label", "setup", "setup.dpi", "setup.size", "setup.clamped", "setup.media", "setup.speed", "setup.darkness", "setup.rotate",
        "setup.offset", "setup.language", "quantity", "comment", "encoding", "unknown", "ignored", "notPrinted", "report.truncated",
        "limit.labels", "limit.items", "text", "text.font", "text.fontSize", "text.align", "barcode", "barcode.unsupported",
        "barcode.approximated", "barcode.ratio", "line", "box", "filled", "diagonal", "circle", "ellipse", "inverse", "erase", "graphic",
        "graphic.mode", "graphic.tooLarge", "graphic.invalid", "graphic.budget", "graphic.stored", "variable", "counter", "expression",
        "syntax", "syntax.part", "field.truncated",
    ];
}
