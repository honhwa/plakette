// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Text;
using Plakette.Core.Printing.Jobs;
using Plakette.Core.Resources;

namespace Plakette.Core.Devices.Status;

/// <summary>
/// Die Statusabfrage von cab JScript (Spezifikation 0.3 §4.5, §7 C2). Quelle: cab „JScript Programming Manual“, Ausgabe
/// 07/2026, Firmware 5.48, Abschnitt 2.19 (Statusabfrage <c>ESC s</c>) und 2.25 (erweiterte Abfrage <c>ESC z</c>).
/// </summary>
/// <remarks>
/// <para>
/// Die Antwort auf <c>ESC s</c> hat laut 2.19 genau neun Zeichen <c>XYNNNNNNZ</c> ohne Abschluss: <c>X</c> ist
/// <c>Y</c>/<c>N</c> für online/offline, <c>Y</c> ist <c>-</c> (kein Fehler) oder einer der 39 Fehlerbuchstaben der
/// Tabelle in 2.19, <c>NNNNNN</c> die Zahl der noch zu druckenden Etiketten, <c>Z</c> ist <c>Y</c>/<c>N</c> für „Auftrag
/// läuft“ bzw. „bereit“. Ein bekannter Fehlerbuchstabe steht in <see cref="PrinterStatus.ErrorCode"/> und als eigener
/// Befund in <see cref="PrinterStatus.LanguageProblems"/> (Texte in <see cref="JscriptStrings"/>, eigene Formulierung je
/// Wert); offline ist ebenfalls ein Befund, damit der Druck vorher abgelehnt wird wie bei ZPL. Ein nicht belegter
/// Buchstabe, eine zu kurze oder sonst unlesbare Antwort ergibt <see cref="PrinterStatus.Unreadable(string)"/>.
/// </para>
/// <para>
/// 2.19 verlangt mindestens 0,5 s zwischen zwei Abfragen (<see cref="MinInterval"/>; eingehalten über alle Wege von
/// <c>PrinterStatusQuery.WaitForTurnAsync</c>). <c>ESC z</c> (13 Zeichen und CR) dient nur der Detailanzeige
/// (<see cref="Details"/>), nicht der Entscheidung, ob gedruckt wird.
/// </para>
/// </remarks>
public sealed class JscriptStatusProtocol : IPrinterStatusProtocol
{
    /// <summary>Die eine Instanz (Abfrage <c>ESC s</c>).</summary>
    public static JscriptStatusProtocol Instance { get; } = new();

    /// <summary>Länge der Antwort auf <c>ESC s</c> (Handbuch 2.19: neun Zeichen).</summary>
    public const int ResponseLength = 9;

    /// <summary>Länge der Antwort auf <c>ESC z</c> ohne das abschließende CR (Handbuch 2.25: 13 Zeichen).</summary>
    public const int DetailLength = 13;

    /// <summary>Kleinster Abstand zweier Abfragen (Handbuch 2.19: nicht unter 0,5 s).</summary>
    public static TimeSpan Spacing { get; } = TimeSpan.FromMilliseconds(500);

    private static readonly byte[] s_request = [0x1B, (byte)'s'];
    private static readonly byte[] s_detailRequest = [0x1B, (byte)'z'];

    /// <summary>
    /// Die belegten Werte des Fehlerbuchstabens laut Handbuch 2.19 (Spalte „Y“) – 40 Werte samt <c>-</c> (kein Fehler);
    /// je Buchstabe der Schlüssel des Textes in <see cref="JscriptStrings"/>. Die Texte sind eigene Formulierungen.
    /// </summary>
    private static readonly Dictionary<char, Func<string>> s_errors = new()
    {
        ['a'] = () => JscriptStrings.Jscript_Status_ApplicatorTop,
        ['b'] = () => JscriptStrings.Jscript_Status_ApplicatorBottom,
        ['c'] = () => JscriptStrings.Jscript_Status_VacuumEmpty,
        ['d'] = () => JscriptStrings.Jscript_Status_LabelNotPlaced,
        ['e'] = () => JscriptStrings.Jscript_Status_HostStop,
        ['f'] = () => JscriptStrings.Jscript_Status_ReflectiveSensor,
        ['g'] = () => JscriptStrings.Jscript_Status_TampPad90,
        ['h'] = () => JscriptStrings.Jscript_Status_TampPad0,
        ['i'] = () => JscriptStrings.Jscript_Status_TableFront,
        ['j'] = () => JscriptStrings.Jscript_Status_TableRear,
        ['k'] = () => JscriptStrings.Jscript_Status_HeadLifted,
        ['l'] = () => JscriptStrings.Jscript_Status_HeadLowered,
        ['m'] = () => JscriptStrings.Jscript_Status_ScanNegative,
        ['n'] = () => JscriptStrings.Jscript_Status_Network,
        ['o'] = () => JscriptStrings.Jscript_Status_CompressedAir,
        ['r'] = () => JscriptStrings.Jscript_Status_Rfid,
        ['s'] = () => JscriptStrings.Jscript_Status_System,
        ['u'] = () => JscriptStrings.Jscript_Status_Usb,
        ['x'] = () => JscriptStrings.Jscript_Status_StackerFull,
        ['A'] = () => JscriptStrings.Jscript_Status_Applicator,
        ['B'] = () => JscriptStrings.Jscript_Status_InvalidData,
        ['C'] = () => JscriptStrings.Jscript_Status_MemoryCard,
        ['D'] = () => JscriptStrings.Jscript_Status_HeadOpen,
        ['E'] = () => JscriptStrings.Jscript_Status_NoLabelFound,
        ['F'] = () => JscriptStrings.Jscript_Status_RibbonOut,
        ['G'] = () => JscriptStrings.Jscript_Status_PppReload,
        ['H'] = () => JscriptStrings.Jscript_Status_HeatingVoltage,
        ['I'] = () => JscriptStrings.Jscript_Status_CutterJammed,
        ['N'] = () => JscriptStrings.Jscript_Status_MaterialTooThick,
        ['O'] = () => JscriptStrings.Jscript_Status_OutOfMemory,
        ['P'] = () => JscriptStrings.Jscript_Status_PaperOut,
        ['R'] = () => JscriptStrings.Jscript_Status_RibbonInDirect,
        ['S'] = () => JscriptStrings.Jscript_Status_RibbonSaver,
        ['U'] = () => JscriptStrings.Jscript_Status_UserError,
        ['V'] = () => JscriptStrings.Jscript_Status_BufferOverflow,
        ['W'] = () => JscriptStrings.Jscript_Status_HeadOverheated,
        ['X'] = () => JscriptStrings.Jscript_Status_ExternalIo,
        ['Y'] = () => JscriptStrings.Jscript_Status_HeadError,
        ['Z'] = () => JscriptStrings.Jscript_Status_HeadDamaged,
    };

    /// <summary>
    /// Die Kennzeichen der Antwort auf <c>ESC z</c> in ihrer Reihenfolge (Handbuch 2.25, Stellen A … M) mit dem Text, der
    /// in der Detailanzeige erscheint, wenn die Stelle <c>Y</c> ist.
    /// </summary>
    private static readonly Func<string>[] s_details =
    [
        () => JscriptStrings.Jscript_Detail_Paused,
        () => JscriptStrings.Jscript_Detail_HasJob,
        () => JscriptStrings.Jscript_Detail_NotReadyForData,
        () => JscriptStrings.Jscript_Detail_PaperMoving,
        () => JscriptStrings.Jscript_Detail_RibbonWarning,
        () => JscriptStrings.Jscript_Detail_PaperEndWarning,
        () => JscriptStrings.Jscript_Detail_LabelAtPeelPosition,
        () => JscriptStrings.Jscript_Detail_LabelOnVacuumPlate,
        () => JscriptStrings.Jscript_Detail_ApplicatorReady,
        () => JscriptStrings.Jscript_Detail_ExternalPause,
        () => JscriptStrings.Jscript_Detail_ExternalPrint,
        () => JscriptStrings.Jscript_Detail_CleanHead,
        () => JscriptStrings.Jscript_Detail_CoverOpen,
    ];

    private JscriptStatusProtocol()
    {
    }

    /// <summary>Die belegten Fehlerbuchstaben aus Handbuch 2.19 ohne <c>-</c> (39 Werte), für Tests und Anzeige.</summary>
    public static IReadOnlyCollection<char> ErrorLetters => s_errors.Keys;

    /// <inheritdoc/>
    /// <remarks><c>ESC s</c> (1Bh 73h), Handbuch 2.19.</remarks>
    public ReadOnlyMemory<byte> Request => s_request;

    /// <inheritdoc/>
    public TimeSpan MinInterval => Spacing;

    /// <inheritdoc/>
    /// <remarks>Die Antwort hat immer neun Zeichen (Handbuch 2.19); kommen weniger, gilt sie als unlesbar.</remarks>
    public int? ExpectedLength(ReadOnlySpan<byte> received) => ResponseLength;

    /// <summary>Der Text zu einem Fehlerbuchstaben aus Handbuch 2.19 in der Sprache der Oberfläche; null = nicht belegt bzw. <c>-</c>.</summary>
    public static string? ErrorText(char letter) => s_errors.TryGetValue(letter, out var text) ? text() : null;

    /// <inheritdoc/>
    public PrinterStatus Parse(ReadOnlySpan<byte> response)
    {
        string text = Encoding.Latin1.GetString(response);
        if (text.Length != ResponseLength) return PrinterStatus.Unreadable(text);
        char online = text[0], error = text[1], job = text[8];
        string count = text[2..8];
        if (online is not ('Y' or 'N') || job is not ('Y' or 'N') || !count.All(char.IsAsciiDigit)) return PrinterStatus.Unreadable(text);
        if (error != '-' && !s_errors.ContainsKey(error)) return PrinterStatus.Unreadable(text);
        var problems = new List<string>();
        if (online == 'N') problems.Add(JscriptStrings.Jscript_Status_Offline);
        if (ErrorText(error) is { } message)
            problems.Add(string.Format(CultureInfo.CurrentCulture, JscriptStrings.Jscript_Status_Error, error, message));
        return new PrinterStatus
        {
            Raw = PrinterStatus.Readable(text),
            ErrorCode = error == '-' ? null : error.ToString(),
            LanguageProblems = problems,
            LabelsRemaining = long.Parse(count, NumberStyles.None, CultureInfo.InvariantCulture),
        };
    }

    /// <summary>Die Anfrage der Detailanzeige: <c>ESC z</c> (1Bh 7Ah), Handbuch 2.25.</summary>
    public static ReadOnlyMemory<byte> DetailRequest => s_detailRequest;

    /// <summary>
    /// Höchstlänge einer Antwort auf <c>ESC z</c> ohne CR, nach der das Lesen endet (Schutz gegen eine Gegenstelle, die
    /// nie ein CR schickt); weit mehr als die 13 Stellen von heute.
    /// </summary>
    public const int DetailMaxLength = 256;

    /// <summary>
    /// Wie lang die Antwort auf <see cref="DetailRequest"/> wird: fertig mit dem CR (Handbuch 2.25). Das CR steht laut 2.25
    /// am Ende, damit spätere Firmware weitere Stellen anhängen kann; deshalb wird bis zum CR gelesen, nicht nach 13
    /// Zeichen abgebrochen. Ohne CR endet das Lesen erst nach <see cref="DetailMaxLength"/> Zeichen; null = weiter lesen.
    /// </summary>
    public static int? DetailExpectedLength(ReadOnlySpan<byte> received)
    {
        int cr = received.IndexOf((byte)'\r');
        if (cr >= 0) return cr + 1;
        return received.Length >= DetailMaxLength ? DetailMaxLength : null;
    }

    /// <summary>
    /// Die Detailanzeige aus der Antwort auf <c>ESC z</c> (Handbuch 2.25): je Stelle A … M mit <c>Y</c> ein Text in der
    /// Sprache der Oberfläche, leer = nichts gesetzt; null = unlesbar (weniger als 13 Stellen vor dem CR, anderes Zeichen
    /// als <c>Y</c>/<c>N</c> in den 13 Stellen). Weitere Stellen nach den 13 (neuere Firmware, 2.25) werden übergangen.
    /// </summary>
    public static IReadOnlyList<string>? Details(ReadOnlySpan<byte> response)
    {
        string text = Encoding.Latin1.GetString(response);
        int cr = text.IndexOf('\r', StringComparison.Ordinal);
        if (cr >= 0) text = text[..cr];
        if (text.Length < DetailLength) return null;
        text = text[..DetailLength];
        var result = new List<string>();
        for (int i = 0; i < DetailLength; i++)
        {
            if (text[i] == 'Y') result.Add(s_details[i]());
            else if (text[i] != 'N') return null;
        }
        return result;
    }
}
