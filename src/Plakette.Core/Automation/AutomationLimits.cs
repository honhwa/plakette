// SPDX-License-Identifier: MIT
using System.Buffers.Text;
using System.Globalization;
using System.Text;
using Plakette.Core.Resources;

namespace Plakette.Core.Automation;

/// <summary>Eine Seite eines langen Textergebnisses.</summary>
/// <param name="Text">Der Ausschnitt.</param>
/// <param name="NextCursor">Kennung der nächsten Seite; null = das war die letzte.</param>
/// <param name="TotalChars">Länge des ganzen Texts in Zeichen.</param>
public sealed record TextPage(string Text, string? NextCursor, int TotalChars);

/// <summary>
/// Größengrenzen für Aufrufe von KI-Assistenten (Spezifikation 0.3 §6.5). Was darüber liegt, wird mit
/// <see cref="AutomationCodes.Size"/> abgelehnt (gelesene Dateien mit <see cref="AutomationCodes.PathDenied"/>, ohne den Inhalt zu
/// lesen); lange Textergebnisse kommen seitenweise (<see cref="Page"/>).
/// </summary>
public static class AutomationLimits
{
    /// <summary>Eingabe je Aufruf in Bytes (4 MiB).</summary>
    public const int MaxInputBytes = 4 * 1024 * 1024;

    /// <summary>Größe einer gelesenen Datei (Pfad-Argument) in Bytes (32 MiB; Etiketten mit eingebetteten Bildern sind größer als eine Eingabe).</summary>
    public const long MaxFileBytes = 32L * 1024 * 1024;

    /// <summary>Operationen je Aufruf von <c>label_edit</c>.</summary>
    public const int MaxOperations = 200;

    /// <summary>Textergebnisse in Zeichen; darüber seitenweise.</summary>
    public const int MaxTextChars = 40_000;

    /// <summary>Große Textergebnisse (<c>label_get</c>, <c>schema_get</c>) in Zeichen, mit <c>_meta["anthropic/maxResultSizeChars"]</c>.</summary>
    public const int MaxLargeTextChars = 200_000;

    /// <summary>Längste Kante eines Bildes in Pixeln.</summary>
    public const int MaxImagePixels = 1568;

    /// <summary>Größe eines PNG in Bytes (1 MB).</summary>
    public const int MaxPngBytes = 1_000_000;

    /// <summary>Druckercode in Zeichen.</summary>
    public const int MaxPrinterCodeChars = 200_000;

    /// <summary>Gleichzeitig offene Dokumente (Kennungen) je Server.</summary>
    public const int MaxDocuments = 16;

    /// <summary>Eine Nachricht der Live-Verbindung in Bytes (eine Zeile, 8 MiB).</summary>
    public const int MaxLiveMessageBytes = 8 * 1024 * 1024;

    /// <summary>Prüft die Größe einer Eingabe in Bytes.</summary>
    /// <exception cref="AutomationException"><see cref="AutomationCodes.Size"/>, wenn sie über <see cref="MaxInputBytes"/> liegt.</exception>
    public static void CheckInput(long bytes)
    {
        if (bytes > MaxInputBytes)
            throw new AutomationException(AutomationCodes.Size, Format(AutomationStrings.Automation_Size_Input, bytes, MaxInputBytes));
    }

    /// <summary>Prüft die Zahl der Operationen eines Aufrufs.</summary>
    /// <exception cref="AutomationException"><see cref="AutomationCodes.Size"/>, wenn es mehr als <see cref="MaxOperations"/> sind.</exception>
    public static void CheckOperations(int count)
    {
        if (count > MaxOperations)
            throw new AutomationException(AutomationCodes.Size, Format(AutomationStrings.Automation_Size_Operations, count, MaxOperations));
    }

    /// <summary>Prüft die Größe einer zu lesenden Datei (ohne sie zu lesen).</summary>
    /// <exception cref="AutomationException"><see cref="AutomationCodes.PathDenied"/>, wenn sie über <see cref="MaxFileBytes"/> liegt.</exception>
    public static void CheckFile(string path, long bytes)
    {
        if (bytes > MaxFileBytes)
            throw new AutomationException(AutomationCodes.PathDenied, Format(AutomationStrings.Automation_Path_TooLarge, path, MaxFileBytes / (1024 * 1024)));
    }

    /// <summary>Darf ein PNG dieser Größe zur KI (höchstens <see cref="MaxPngBytes"/>)?</summary>
    public static bool FitsPng(long bytes) => bytes <= MaxPngBytes;

    /// <summary>Prüft die Größe einer Nachricht der Live-Verbindung (eine Zeile) in Bytes.</summary>
    /// <exception cref="AutomationException"><see cref="AutomationCodes.Size"/>, wenn sie über <see cref="MaxLiveMessageBytes"/> liegt.</exception>
    public static void CheckLiveMessage(long bytes)
    {
        if (bytes > MaxLiveMessageBytes)
            throw new AutomationException(AutomationCodes.Size, Format(AutomationStrings.Automation_Size_LiveMessage, bytes, MaxLiveMessageBytes));
    }

    /// <summary>Prüft die Länge eines Druckercodes in Zeichen.</summary>
    /// <exception cref="AutomationException"><see cref="AutomationCodes.Size"/>, wenn er länger als <see cref="MaxPrinterCodeChars"/> ist.</exception>
    public static void CheckPrinterCode(int chars)
    {
        if (chars > MaxPrinterCodeChars)
            throw new AutomationException(AutomationCodes.Size, Format(AutomationStrings.Automation_Size_PrinterCode, chars, MaxPrinterCodeChars));
    }

    /// <summary>
    /// Ein Ausschnitt von höchstens <paramref name="maxChars"/> Zeichen ab <paramref name="cursor"/> (null = Anfang). Die
    /// Kennung der nächsten Seite ist undurchsichtig; ein Ersatzpaar (UTF-16) wird nie geteilt.
    /// </summary>
    /// <exception cref="ArgumentException">Die Kennung ist ungültig (übersetzte Meldung).</exception>
    public static TextPage Page(string text, string? cursor, int maxChars = MaxTextChars)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxChars, 2);
        int start = string.IsNullOrEmpty(cursor) ? 0 : DecodeCursor(cursor, text.Length);
        int length = Math.Min(maxChars, text.Length - start);
        if (length < text.Length - start && length > 0 && char.IsHighSurrogate(text[start + length - 1])) length--;
        int end = start + length;
        return new TextPage(text.Substring(start, length), end < text.Length ? EncodeCursor(end) : null, text.Length);
    }

    private static string EncodeCursor(int offset) =>
        Base64Url.EncodeToString(Encoding.ASCII.GetBytes("p:" + offset.ToString(CultureInfo.InvariantCulture)));

    private static int DecodeCursor(string cursor, int length)
    {
        try
        {
            var text = Encoding.ASCII.GetString(Base64Url.DecodeFromChars(cursor.Trim()));
            if (text.StartsWith("p:", StringComparison.Ordinal)
                && int.TryParse(text.AsSpan(2), NumberStyles.None, CultureInfo.InvariantCulture, out var offset) && offset > 0 && offset < length)
                return offset;
        }
        catch (FormatException)
        {
            // fällt unten auf die Meldung
        }
        throw new ArgumentException(AutomationStrings.Automation_Cursor_Invalid, nameof(cursor));
    }

    private static string Format(string pattern, params object[] args) => string.Format(CultureInfo.CurrentCulture, pattern, args);
}
