// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Plakette.Core.Resources;
using Zx = ZXingCpp;

namespace Plakette.Core.Barcodes.Symbologies;

/// <summary>Fehler beim Kodieren mit übersetzter Meldung (wird in <see cref="BarcodeResult.Fail"/> umgewandelt).</summary>
internal sealed class BarcodeEncodeException(string message) : Exception(message);

/// <summary>
/// Erzeugt Module mit <c>ZXingCpp.BarcodeCreator</c> (zxing-cpp mit eingebautem zint, <c>WriterOptions { Scale = 1,
/// AddQuietZones = false, AddHRT = false }</c>). Nicht-ASCII-Text geht als Bytes (UTF-8 oder die gewählte Codepage)
/// mit ECI an die Bibliothek, weil die .NET-Brücke Texte nicht als UTF-8 übergibt.
/// </summary>
internal static partial class ZxingCreator
{
    /// <summary>Wie die Module aus dem Bild der Bibliothek gelesen werden.</summary>
    public enum Read
    {
        /// <summary>Eine Zeile: eine Spalte ist schwarz, wenn sie in irgendeiner Bildzeile schwarz ist; helle Ränder weg.</summary>
        Linear,
        /// <summary>Alle Zeilen, ein Pixel je Modul.</summary>
        Matrix,
    }

    /// <summary>
    /// Kodiert und gibt die Module zurück. <paramref name="bytes"/> statt <paramref name="data"/>, wenn die Daten schon
    /// Bytes sind (Codepage); Text mit Zeichen über U+007F geht als UTF-8.
    /// </summary>
    /// <exception cref="BarcodeEncodeException">Die Bibliothek lehnt ab (übersetzte Meldung) oder fehlt.</exception>
    public static bool[,] Create(Zx.BarcodeFormat format, string? options, string data, Read read, byte[]? bytes = null)
    {
        if (ZXingNative.Problem is { } problem)
            throw new BarcodeEncodeException(string.Format(CultureInfo.CurrentCulture, DesignerStrings.Barcode_LibraryUnavailable, problem));
        try
        {
            using var creator = new Zx.BarcodeCreator(format) { Options = options ?? "" };
            using var barcode = bytes is not null ? creator.From(bytes)
                : IsAscii(data) ? creator.From(data) : creator.From(Encoding.UTF8.GetBytes(data));
            using var writer = new Zx.WriterOptions { Scale = 1, AddQuietZones = false, AddHRT = false };
            using var image = barcode.ToImage(writer);
            var modules = ToModules(image, read);
            if (modules.GetLength(0) == 0 || modules.GetLength(1) == 0)
                throw new BarcodeEncodeException(string.Format(CultureInfo.CurrentCulture, DesignerStrings.Barcode_EncodeFailed, "-"));
            return modules;
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or BarcodeEncodeException))
        {
            throw new BarcodeEncodeException(BarcodeEncoder.TranslateLibraryMessage(ex.Message));
        }
    }

    /// <summary>
    /// MaxiCode: die 33 × 30 Sechsecke aus der SVG-Ausgabe der Bibliothek (Mittelpunkte der Pfade), ohne Zielmuster.
    /// <paramref name="mode"/> 4, 5 oder 6 (Fehlerkorrektur-Option der Bibliothek).
    /// </summary>
    /// <exception cref="BarcodeEncodeException">Die Bibliothek lehnt ab (übersetzte Meldung) oder fehlt.</exception>
    public static bool[,] MaxiCode(int mode, string data, byte[]? bytes)
    {
        if (ZXingNative.Problem is { } problem)
            throw new BarcodeEncodeException(string.Format(CultureInfo.CurrentCulture, DesignerStrings.Barcode_LibraryUnavailable, problem));
        try
        {
            using var creator = new Zx.BarcodeCreator(Zx.BarcodeFormat.MaxiCode) { Options = "ecLevel=" + mode.ToString(CultureInfo.InvariantCulture) };
            using var barcode = bytes is not null ? creator.From(bytes)
                : IsAscii(data) ? creator.From(data) : creator.From(Encoding.UTF8.GetBytes(data));
            using var writer = new Zx.WriterOptions { Scale = 1, AddQuietZones = true, AddHRT = false };
            string svg = barcode.ToSVG(writer);
            var grid = new bool[33, 30];
            foreach (Match m in HexStart().Matches(svg))
            {
                // Untere Spitze eines Sechsecks: Mitte = (x, y − 0,5); Ruhezone 1, Zeilenabstand √3/2, ungerade Zeilen +0,5
                double x = double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) - 1;
                double y = double.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture) - 1 - 0.5;
                int row = (int)Math.Round((y - 0.5) / (Math.Sqrt(3) / 2));
                int column = (int)Math.Round(x - 0.5 - (row % 2 == 1 ? 0.5 : 0));
                if (row is >= 0 and < 33 && column is >= 0 and < 30) grid[row, column] = true;
            }
            return grid;
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or BarcodeEncodeException))
        {
            throw new BarcodeEncodeException(BarcodeEncoder.TranslateLibraryMessage(ex.Message));
        }
    }

    /// <summary>Text nur aus ASCII?</summary>
    public static bool IsAscii(string text)
    {
        foreach (char c in text)
            if (c > 0x7F) return false;
        return true;
    }

    private static bool[,] ToModules(Zx.Image image, Read read)
    {
        int width = image.Width, height = image.Height;
        var pixels = image.ToArray();
        int channels = width > 0 && height > 0 ? Math.Max(1, pixels.Length / (width * height)) : 1;
        bool Dark(int x, int y) => pixels[(y * width + x) * channels] < 128;

        if (read == Read.Matrix)
        {
            var matrix = new bool[height, width];
            for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++)
                    matrix[y, x] = Dark(x, y);
            return matrix;
        }

        var columns = new bool[width];
        for (int x = 0; x < width; x++)
            for (int y = 0; y < height && !columns[x]; y++)
                columns[x] = Dark(x, y);
        int first = Array.IndexOf(columns, true), last = Array.LastIndexOf(columns, true);
        if (first < 0) return new bool[1, 0];
        var row = new bool[1, last - first + 1];
        for (int x = first; x <= last; x++) row[0, x - first] = columns[x];
        return row;
    }

    [GeneratedRegex(@"M(\d+(?:\.\d+)?) (\d+(?:\.\d+)?)L", RegexOptions.CultureInvariant)]
    private static partial Regex HexStart();
}
