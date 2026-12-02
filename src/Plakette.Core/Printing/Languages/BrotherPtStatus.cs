// SPDX-License-Identifier: MIT
using System.Globalization;
using Plakette.Core.Printing.Jobs;
using Plakette.Core.Resources;

namespace Plakette.Core.Printing.Languages;

/// <summary>
/// Art einer Statusmeldung des P-touch (Handbuch §4 „Status information request“, Tabelle (5) „Status type“).
/// </summary>
public enum BrotherPtStatusType
{
    /// <summary>Antwort auf <c>ESC i S</c> (00h).</summary>
    Reply = 0x00,
    /// <summary>Druck einer Seite fertig (01h).</summary>
    PrintingCompleted = 0x01,
    /// <summary>Fehler aufgetreten (02h).</summary>
    ErrorOccurred = 0x02,
    /// <summary>IF-Modus verlassen (03h, laut Handbuch nicht benutzt).</summary>
    ExitIfMode = 0x03,
    /// <summary>Ausgeschaltet (04h).</summary>
    TurnedOff = 0x04,
    /// <summary>Benachrichtigung, z. B. Deckel offen/zu (05h).</summary>
    Notification = 0x05,
    /// <summary>Phasenwechsel „Druckt“ bzw. „Wartet auf Daten“ (06h).</summary>
    PhaseChange = 0x06,
}

/// <summary>
/// Die 32 Bytes einer Statusmeldung des Brother PT-P710BT (Spezifikation 0.3 §7 C17 Nr. 3). Quelle: Brother, „Software
/// Developer's Manual – Raster Command Reference PT-E550W/P750W/P710BT“, Version 1.02 (im Folgenden „Handbuch“), §4
/// „ESC i S – Status information request“ und die Tabellen danach: Kopf 80h, Größe 20h, „B“, Serie „0“; Byte 8/9
/// Fehlerinformation 1/2 (Tabellen (1), (2)), Byte 10 Bandbreite in mm und Byte 11 Bandart (Tabellen (3), (4)), Byte 18
/// Statusart (5), Byte 19–21 Phase (6), Byte 22 Benachrichtigung (7), Byte 24/25 Band- und Schriftfarbe (8), (9).
/// </summary>
/// <remarks>
/// Den Modellcode (Byte 4) nennt das Handbuch nur für PT-E550W („f“) und PT-P750W („h“), nicht für den PT-P710BT; er wird
/// deshalb nicht geprüft, sondern nur gemerkt (Hardware-Prüfplan §16).
/// </remarks>
public sealed class BrotherPtStatus
{
    /// <summary>Länge einer Statusmeldung (Handbuch §4 „ESC i S“: „The size is fixed at 32 bytes“).</summary>
    public const int Length = 32;

    // Tabelle (1) „Error information 1“: Bit 0 kein Band, Bit 2 Schneidwerk blockiert, Bit 3 Batterien schwach, Bit 6
    // falsches Netzteil („High-voltage adapter“); die übrigen Bits sind „not used“
    private const byte NoMedia = 0x01, CutterJam = 0x04, WeakBatteries = 0x08, HighVoltage = 0x40;

    // Tabelle (2) „Error information 2“: Bit 0 falsches Band („Replace media“/„Wrong media“), Bit 4 Deckel offen, Bit 5
    // Überhitzung
    private const byte WrongMedia = 0x01, CoverOpen = 0x10, Overheating = 0x20;

    private readonly byte[] _raw;

    private BrotherPtStatus(byte[] raw) => _raw = raw;

    /// <summary>
    /// Die Anfrage vor dem Druck (Handbuch §1 (2), §4 „ESC i S“ und Ablauf §5.1): „Invalidate“ (100 × 00h, §2.1 (1)) und
    /// <c>ESC @</c> setzen den Drucker in den Empfangszustand zurück, dann <c>ESC i S</c>.
    /// </summary>
    public static byte[] Request() => [.. new byte[BrotherPtWriter.InvalidateBytes], 0x1B, 0x40, 0x1B, 0x69, 0x53];

    /// <summary>
    /// Bricht einen begonnenen Auftrag ab (Handbuch §4 „NULL – Invalidate“: „If data transmission is to be stopped midway,
    /// send the initialize command after sending the invalidate command“).
    /// </summary>
    public static byte[] Reset() => [.. new byte[BrotherPtWriter.InvalidateBytes], 0x1B, 0x40];

    /// <summary>Liest eine Statusmeldung; null, wenn es keine ist (Länge oder Kopf passt nicht).</summary>
    public static BrotherPtStatus? TryParse(ReadOnlySpan<byte> data)
    {
        if (data.Length != Length || !IsHeader(data)) return null;
        return new BrotherPtStatus(data.ToArray());
    }

    /// <summary>Beginnt hier eine Statusmeldung (Kopf 80h, Größe 20h, „B“, Serie „0“ – Handbuch §4, Zeilen 1–4)?</summary>
    internal static bool IsHeader(ReadOnlySpan<byte> data) =>
        data.Length >= 4 && data[0] == 0x80 && data[1] == Length && data[2] == (byte)'B' && data[3] == (byte)'0';

    /// <summary>Die Rohbytes.</summary>
    public ReadOnlySpan<byte> Raw => _raw;

    /// <summary>Modellcode (Byte 4).</summary>
    public byte ModelCode => _raw[4];

    /// <summary>Fehlerinformation 1 (Byte 8).</summary>
    public byte Error1 => _raw[8];

    /// <summary>Fehlerinformation 2 (Byte 9).</summary>
    public byte Error2 => _raw[9];

    /// <summary>Breite des eingelegten Bandes in mm (Byte 10; 0 = kein Band, 4 = 3,5-mm-Band – Tabelle (3)).</summary>
    public int MediaWidthMm => _raw[10];

    /// <summary>Bandart (Byte 11, Tabelle (4)): 00h keins, 01h laminiert, 03h nicht laminiert, 11h/17h Schrumpfschlauch, FFh unpassend.</summary>
    public byte MediaType => _raw[11];

    /// <summary>Art der Meldung (Byte 18).</summary>
    public BrotherPtStatusType StatusType => (BrotherPtStatusType)_raw[18];

    /// <summary>Phase (Byte 19): 0 = Bearbeiten (Empfang möglich), 1 = Druckt.</summary>
    public byte PhaseType => _raw[19];

    /// <summary>Phasennummer (Byte 20 höherwertig, Byte 21 niederwertig).</summary>
    public int PhaseNumber => (_raw[20] << 8) | _raw[21];

    /// <summary>Benachrichtigung (Byte 22, Tabelle (7)): 0 keine, 1 Deckel offen, 2 Deckel zu.</summary>
    public byte Notification => _raw[22];

    /// <summary>Bandfarbe (Byte 24, Tabelle (8)).</summary>
    public byte TapeColor => _raw[24];

    /// <summary>Schriftfarbe (Byte 25, Tabelle (9)).</summary>
    public byte TextColor => _raw[25];

    /// <summary>Die Rohbytes als Hex-Text (für <see cref="PrinterStatus.Raw"/>).</summary>
    public string Hex => Convert.ToHexString(_raw);

    /// <summary>Das eingelegte Band aus der Bandtabelle (nach Byte 10); null = kein bzw. unbekanntes Band.</summary>
    internal PtTape? Tape => BrotherPtMedia.All.FirstOrDefault(t => t.WidthCode == MediaWidthMm);

    /// <summary>Das Band als Text, z. B. „12-mm-Band“; bei einer unbekannten Breite die Zahl in mm.</summary>
    public string TapeName => Tape?.DisplayName
        ?? string.Format(CultureInfo.CurrentCulture, PtRasterStrings.PtRaster_Tape, MediaWidthMm.ToString(CultureInfo.CurrentCulture));

    /// <summary>Bandart als Text.</summary>
    public string MediaTypeName => MediaType switch
    {
        0x01 => PtRasterStrings.PtRaster_Usb_Media_Laminated,
        0x03 => PtRasterStrings.PtRaster_Usb_Media_NonLaminated,
        0x11 => PtRasterStrings.PtRaster_Usb_Media_HeatShrink21,
        0x17 => PtRasterStrings.PtRaster_Usb_Media_HeatShrink31,
        _ => string.Format(CultureInfo.CurrentCulture, PtRasterStrings.PtRaster_Usb_Media_Unknown, Code(MediaType)),
    };

    /// <summary>Bandfarbe als Text (Tabelle (8)).</summary>
    public string TapeColorName => Color(TapeColor);

    /// <summary>Schriftfarbe als Text (Tabelle (9)).</summary>
    public string TextColorName => Color(TextColor);

    /// <summary>
    /// Die Befunde in der Sprache der Oberfläche (leer = bereit): Fehlerbits, kein bzw. unpassendes Band; nach einem Fehler
    /// während des Drucks ohne gesetztes Bit „Fehler beim Drucken“, nach „ausgeschaltet“ dieser Hinweis.
    /// </summary>
    public IReadOnlyList<string> Problems
    {
        get
        {
            var list = new List<string>();
            if ((Error1 & NoMedia) != 0 || MediaType == 0x00 && StatusType == BrotherPtStatusType.Reply) list.Add(PtRasterStrings.PtRaster_Usb_Error_NoMedia);
            if ((Error1 & CutterJam) != 0) list.Add(PtRasterStrings.PtRaster_Usb_Error_CutterJam);
            if ((Error1 & WeakBatteries) != 0) list.Add(PtRasterStrings.PtRaster_Usb_Error_WeakBatteries);
            if ((Error1 & HighVoltage) != 0) list.Add(PtRasterStrings.PtRaster_Usb_Error_HighVoltage);
            if ((Error2 & WrongMedia) != 0) list.Add(PtRasterStrings.PtRaster_Usb_Error_WrongMedia);
            if ((Error2 & CoverOpen) != 0) list.Add(PtRasterStrings.PtRaster_Usb_Error_CoverOpen);
            if ((Error2 & Overheating) != 0) list.Add(PtRasterStrings.PtRaster_Usb_Error_Overheating);
            int other1 = Error1 & ~(NoMedia | CutterJam | WeakBatteries | HighVoltage), other2 = Error2 & ~(WrongMedia | CoverOpen | Overheating);
            if (other1 != 0 || other2 != 0)
                list.Add(string.Format(CultureInfo.CurrentCulture, PtRasterStrings.PtRaster_Usb_Error_Other, Code((byte)other1) + " " + Code((byte)other2)));
            if (MediaType == 0xFF || TapeColor == 0xFF) list.Add(PtRasterStrings.PtRaster_Usb_Error_Incompatible);
            if (StatusType == BrotherPtStatusType.TurnedOff) list.Add(PtRasterStrings.PtRaster_Usb_Error_TurnedOff);
            if (StatusType == BrotherPtStatusType.ErrorOccurred && list.Count == 0) list.Add(PtRasterStrings.PtRaster_Usb_Error_DuringPrint);
            return list;
        }
    }

    /// <summary>Der Zustand für Druckweg und Druckprotokoll: Befunde als <see cref="PrinterStatus.LanguageProblems"/>, Rohbytes in Hex.</summary>
    public PrinterStatus ToPrinterStatus() => new()
    {
        Raw = Hex,
        ErrorCode = Error1 != 0 || Error2 != 0 ? Code(Error1) + " " + Code(Error2) : null,
        LanguageProblems = Problems,
    };

    /// <summary>Ein Byte als „0Ah“.</summary>
    private static string Code(byte value) => value.ToString("X2", CultureInfo.InvariantCulture) + "h";

    /// <summary>
    /// Farbe nach Tabelle (8) bzw. (9) des Handbuchs. Die Serienkennzeichen der Bänder (D, S, F) entfallen; matt, satiniert,
    /// fluoreszierend, Schrumpfschlauch und Flexi-Band werden genannt.
    /// </summary>
    internal static string Color(byte id) => id switch
    {
        0x01 => PtRasterStrings.PtRaster_Usb_Color_White,
        0x02 => PtRasterStrings.PtRaster_Usb_Color_Other,
        0x03 => PtRasterStrings.PtRaster_Usb_Color_Clear,
        0x04 or 0x31 => PtRasterStrings.PtRaster_Usb_Color_Red,
        0x05 or 0x30 or 0x62 => PtRasterStrings.PtRaster_Usb_Color_Blue,
        0x06 or 0x60 => PtRasterStrings.PtRaster_Usb_Color_Yellow,
        0x07 => PtRasterStrings.PtRaster_Usb_Color_Green,
        0x08 => PtRasterStrings.PtRaster_Usb_Color_Black,
        0x09 => PtRasterStrings.PtRaster_Usb_Color_ClearWhiteText,
        0x0A => PtRasterStrings.PtRaster_Usb_Color_Gold,
        0x20 => Styled(PtRasterStrings.PtRaster_Usb_Style_Matte, PtRasterStrings.PtRaster_Usb_Color_White),
        0x21 => Styled(PtRasterStrings.PtRaster_Usb_Style_Matte, PtRasterStrings.PtRaster_Usb_Color_Clear),
        0x22 => Styled(PtRasterStrings.PtRaster_Usb_Style_Matte, PtRasterStrings.PtRaster_Usb_Color_Silver),
        0x23 => Styled(PtRasterStrings.PtRaster_Usb_Style_Satin, PtRasterStrings.PtRaster_Usb_Color_Gold),
        0x24 => Styled(PtRasterStrings.PtRaster_Usb_Style_Satin, PtRasterStrings.PtRaster_Usb_Color_Silver),
        0x40 => Styled(PtRasterStrings.PtRaster_Usb_Style_Fluorescent, PtRasterStrings.PtRaster_Usb_Color_Orange),
        0x41 => Styled(PtRasterStrings.PtRaster_Usb_Style_Fluorescent, PtRasterStrings.PtRaster_Usb_Color_Yellow),
        0x50 or 0x61 => PtRasterStrings.PtRaster_Usb_Color_Pink,
        0x51 => PtRasterStrings.PtRaster_Usb_Color_Gray,
        0x52 => PtRasterStrings.PtRaster_Usb_Color_LimeGreen,
        0x70 => Styled(PtRasterStrings.PtRaster_Usb_Style_HeatShrink, PtRasterStrings.PtRaster_Usb_Color_White),
        0x90 => Styled(PtRasterStrings.PtRaster_Usb_Style_FlexId, PtRasterStrings.PtRaster_Usb_Color_White),
        0x91 => Styled(PtRasterStrings.PtRaster_Usb_Style_FlexId, PtRasterStrings.PtRaster_Usb_Color_Yellow),
        0xF0 => PtRasterStrings.PtRaster_Usb_Color_Cleaning,
        0xF1 => PtRasterStrings.PtRaster_Usb_Color_Stencil,
        0xFF => PtRasterStrings.PtRaster_Usb_Color_Incompatible,
        _ => string.Format(CultureInfo.CurrentCulture, PtRasterStrings.PtRaster_Usb_Color_Unknown, Code(id)),
    };

    private static string Styled(string format, string color) => string.Format(CultureInfo.CurrentCulture, format, color);
}
