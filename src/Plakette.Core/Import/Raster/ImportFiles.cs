// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Runtime.InteropServices;
using Plakette.Core.Extensibility;
using Plakette.Core.Model;
using Plakette.Core.Resources;
using SkiaSharp;

namespace Plakette.Core.Import.Raster;

/// <summary>Gemeinsames der Importer für Rasterdaten und Bilder (Spezifikation §7 C18c): Lesen mit Grenze, Einstellungen, Bericht.</summary>
internal static class ImportFiles
{
    /// <summary>Liest höchstens <paramref name="limit"/> Bytes; mehr ist ein Fehler (Schutz vor Bomben, auch bei Strömen ohne Länge).</summary>
    public static byte[] ReadAll(Stream input, long limit, string sourceName, CultureInfo culture)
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
    /// Die Auflösung aus der Einstellung <paramref name="key"/> (203, 300, 600); null = nicht angegeben. Ein anderer Wert ist
    /// ein Fehler mit der Meldung <paramref name="error"/> (Platzhalter {0} = Wert).
    /// </summary>
    public static int? Dpi(ImportOptions options, string key, CultureInfo culture, string error)
    {
        if (!options.Settings.TryGetValue(key, out var text) || text.Trim().Length == 0) return null;
        if (!int.TryParse(text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int dpi) || !Units.SupportedDpi.Contains(dpi))
            throw new LabelImportException(string.Format(culture, error, text.Trim()));
        return dpi;
    }

    /// <summary>
    /// Behält nur das Etikett aus der Einstellung <paramref name="key"/> (ab 1) und die eingebetteten Dateien, die es braucht;
    /// ohne Angabe alle. Ein ungültiger Wert ist ein Fehler (<paramref name="error"/>: {0} = Wert, {1} = Zahl der Etiketten).
    /// </summary>
    public static void SelectLabel(LabelDocument document, ImportOptions options, string key, CultureInfo culture, string error)
    {
        if (!options.Settings.TryGetValue(key, out var text) || text.Trim().Length == 0) return;
        if (!int.TryParse(text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int index) || index < 1 || index > document.Labels.Count)
            throw new LabelImportException(string.Format(culture, error, text.Trim(), document.Labels.Count));
        var chosen = document.Labels[index - 1];
        document.Labels = [chosen];
        var used = chosen.Pages.SelectMany(page => page.Items).SelectMany(ItemTree.SelfAndDescendants).OfType<ImageItem>()
            .Select(i => i.AssetId).ToHashSet(StringComparer.Ordinal);
        document.Assets = [.. document.Assets.Where(a => used.Contains(a.Id))];
    }

    /// <summary>Text <paramref name="key"/> aus <see cref="PrinterImportStrings"/> in <paramref name="culture"/> (der Kultur des Imports).</summary>
    public static string Text(string key, CultureInfo culture) => PrinterImportStrings.ResourceManager.GetString(key, culture) ?? key;

    /// <summary>Text eines Berichtscodes aus <see cref="PrinterImportStrings"/> (Schlüssel = Präfix + Code mit „_“ statt „.“).</summary>
    public static string? Format(string prefix, string code, IReadOnlyList<string> arguments, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(code);
        ArgumentNullException.ThrowIfNull(arguments);
        string? pattern = PrinterImportStrings.ResourceManager.GetString(prefix + code.Replace('.', '_'), culture);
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
}

/// <summary>
/// Bericht mit Obergrenze (SEC-017-Klasse: eine präparierte Datei darf den Speicher nicht mit Einträgen füllen). Nach
/// <see cref="MaxEntries"/> Einträgen werden weitere nur gezählt (Grenzen „limit.*“ stehen immer im Bericht); am Ende
/// schreibt <see cref="Finish"/> einen Eintrag „limit.report“ mit der Zahl der ausgelassenen.
/// </summary>
internal sealed class CappedReport(Action<ImportOutcome, string, string?, string?, string[]> add)
{
    /// <summary>Höchstzahl der Einträge, wie beim ZPL-Import (<see cref="Zpl.ZplInterpreter.MaxReportEntries"/>).</summary>
    public const int MaxEntries = Zpl.ZplInterpreter.MaxReportEntries;

    private int _count;

    /// <summary>Ausgelassene Einträge (nach der Obergrenze).</summary>
    public int Dropped { get; private set; }

    /// <summary>
    /// Wird ein Eintrag mit <paramref name="code"/> noch aufgenommen? Sonst wird er gezählt – der Aufrufer formatiert dann
    /// nichts mehr (Ort, Argumente).
    /// </summary>
    public bool Accepts(string code)
    {
        if (_count < MaxEntries || code.StartsWith("limit.", StringComparison.Ordinal)) return true;
        Dropped++;
        return false;
    }

    /// <summary>Ein Eintrag (nach <see cref="Accepts"/>; unterhalb der Obergrenze immer).</summary>
    public void Add(ImportOutcome outcome, string code, string? location, string? itemId, params string[] arguments)
    {
        if (!Accepts(code)) return;
        _count++;
        add(outcome, code, location, itemId, arguments);
    }

    /// <summary>Am Ende: wie viele Einträge ausgelassen wurden („limit.report“: {0} = Obergrenze, {1} = ausgelassen).</summary>
    public void Finish(CultureInfo culture)
    {
        if (Dropped > 0)
            add(ImportOutcome.Missing, "limit.report", null, null, [MaxEntries.ToString(culture), Dropped.ToString(culture)]);
    }
}

/// <summary>Ein 1-Bit-Bild als PNG (Graustufen, schwarz = 0, weiß = 255), wie der ZPL-Import es für Grafiken einbettet.</summary>
internal static class MonoPng
{
    /// <summary>PNG mit <paramref name="width"/> × <paramref name="height"/> Pixeln; <paramref name="black"/>(x, y) = schwarz.</summary>
    public static byte[] Encode(int width, int height, Func<int, int, bool> black)
    {
        int w = Math.Max(1, width), h = Math.Max(1, height);
        using var bitmap = new SKBitmap(new SKImageInfo(w, h, SKColorType.Gray8, SKAlphaType.Opaque));
        var row = new byte[bitmap.RowBytes];
        nint pixels = bitmap.GetPixels();
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++) row[x] = y < height && x < width && black(x, y) ? (byte)0 : (byte)255;
            Marshal.Copy(row, 0, pixels + y * bitmap.RowBytes, bitmap.RowBytes);
        }
        using var image = SKImage.FromBitmap(bitmap);
        using var encoded = image.Encode(SKEncodedImageFormat.Png, 100);
        return encoded.ToArray();
    }
}
