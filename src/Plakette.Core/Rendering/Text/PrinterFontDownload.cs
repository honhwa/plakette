// SPDX-License-Identifier: MIT
using System.Diagnostics;
using System.Globalization;
using System.Text;
using Plakette.Core.Platform;
using Plakette.Core.Printing;
using Plakette.Core.Resources;

namespace Plakette.Core.Rendering;

/// <summary>Mit welchem ZPL-Befehl eine Schrift in den Drucker geht.</summary>
public enum FontDownloadCommand
{
    /// <summary><c>~DY</c> (Download Objects) mit Endung T: TrueType-Schrift (.TTF), Daten als Hex.</summary>
    DownloadObject,
    /// <summary><c>~DU</c> (Download Unbounded TrueType Font): auch große Schriften und .OTF, Daten als Hex.</summary>
    Unbounded,
}

/// <summary>
/// Schriften in den Drucker laden (Kapitel 14 OB-591, OB-610, DR-166, DR-473): eine TrueType-/OpenType-Datei als
/// <c>~DY</c> bzw. <c>~DU</c> auf ein Laufwerk des Druckers (R: RAM, E: Flash, B: Speicherkarte, A: Option), auf Wunsch mit
/// Kennbuchstaben über <c>^CW</c>. Danach druckt ein Text mit <c>printerFont</c> = <c>E:NAME.TTF</c> über <c>^A@</c>; die
/// Vorschau nimmt die Kopie im Ordner der geladenen Schriften (<see cref="PrinterFontStore"/>).
/// </summary>
public static class PrinterFontDownload
{
    /// <summary>Größte Schriftdatei (32 MiB; als Hex doppelt so viele Bytes im Auftrag).</summary>
    public const int MaxFontBytes = 32 * 1024 * 1024;

    /// <summary>Druckername aus einem Dateinamen: Großbuchstaben, nur A–Z, 0–9, _ und -, höchstens 16 Zeichen, auf Laufwerk <paramref name="drive"/>.</summary>
    public static string SuggestName(string fileName, char drive = 'E')
    {
        string stem = Path.GetFileNameWithoutExtension(fileName ?? "").ToUpperInvariant();
        var sb = new StringBuilder();
        foreach (char c in stem)
        {
            if (sb.Length == 16) break;
            if (c is (>= 'A' and <= 'Z') or (>= '0' and <= '9') or '_' or '-') sb.Append(c);
        }
        if (sb.Length == 0) sb.Append("FONT");
        string extension = string.Equals(Path.GetExtension(fileName), ".otf", StringComparison.OrdinalIgnoreCase) ? "OTF" : "TTF";
        return string.Create(CultureInfo.InvariantCulture, $"{char.ToUpperInvariant(drive)}:{sb}.{extension}");
    }

    /// <summary>Ist <paramref name="data"/> eine TrueType-/OpenType-Schrift (Kennung am Anfang der Datei)?</summary>
    public static bool LooksLikeFont(ReadOnlySpan<byte> data) =>
        data.Length >= 12 && (data[..4].SequenceEqual(new byte[] { 0, 1, 0, 0 }) || data[..4].SequenceEqual("true"u8)
            || data[..4].SequenceEqual("OTTO"u8) || data[..4].SequenceEqual("ttcf"u8));

    /// <summary>
    /// Das ZPL zum Laden: <c>~DYd:NAME,A,T,Größe,,Hex</c> bzw. <c>~DUd:NAME.EXT,Größe,Hex</c>, mit Kennbuchstaben danach
    /// <c>^XA^CWx,d:NAME.EXT^XZ</c>. Zeilenende <c>\n</c>.
    /// </summary>
    /// <exception cref="ArgumentException">Name, Daten oder Kennbuchstabe ungültig (übersetzte Meldung).</exception>
    public static string Create(byte[] data, string printerName, FontDownloadCommand command, char? alias = null)
    {
        ArgumentNullException.ThrowIfNull(data);
        string name = PrinterFonts.Normalize(printerName);
        if (!PrinterFonts.IsLoadedName(name) || name.EndsWith(".TTE", StringComparison.Ordinal))
            throw new ArgumentException(string.Format(CultureInfo.CurrentCulture, TextStrings.Text_Download_NameInvalid, printerName));
        if (data.Length == 0 || data.Length > MaxFontBytes || !LooksLikeFont(data))
            throw new ArgumentException(string.Format(CultureInfo.CurrentCulture, TextStrings.Text_Download_NotAFont, MaxFontBytes / (1024 * 1024)));
        bool otf = name.EndsWith(".OTF", StringComparison.Ordinal);
        if (command == FontDownloadCommand.DownloadObject && otf)
            throw new ArgumentException(TextStrings.Text_Download_OtfNeedsUnbounded);
        if (alias is { } a && !(a is >= 'A' and <= 'Z' or >= '0' and <= '9'))
            throw new ArgumentException(string.Format(CultureInfo.CurrentCulture, TextStrings.Text_Download_AliasInvalid, a));

        string hex = Convert.ToHexString(data);
        var sb = new StringBuilder(hex.Length + 64);
        string stem = Path.GetFileNameWithoutExtension(name[2..]);
        if (command == FontDownloadCommand.DownloadObject)
            sb.Append(CultureInfo.InvariantCulture, $"~DY{name[0]}:{stem},A,T,{data.Length},,").Append(hex).Append('\n');
        else
            sb.Append(CultureInfo.InvariantCulture, $"~DU{name},{data.Length},").Append(hex).Append('\n');
        if (alias is { } letter) sb.Append(CultureInfo.InvariantCulture, $"^XA\n^CW{letter},{name}\n^XZ\n");
        return sb.ToString();
    }

    /// <summary>
    /// Sendet das ZPL roh an den Drucker (Netzwerk, Datei oder Warteschlange des Systems) und legt bei Erfolg eine Kopie
    /// der Schrift für die Vorschau ab. Ergebnis: Erfolg und übersetzte Meldung; wirft nur bei Abbruch.
    /// </summary>
    public static async Task<(bool Success, string Message)> SendAsync(PrinterDefinition printer, string zpl, string printerName, byte[] data,
        Func<IPlatform>? platform, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(printer);
        ArgumentNullException.ThrowIfNull(zpl);
        string target = string.IsNullOrWhiteSpace(printer.Name) ? printer.Address ?? "" : printer.Name;
        byte[] bytes = new UTF8Encoding(false).GetBytes(zpl);
        try
        {
            // SEC-010: über den gemeinsamen Druckweg (Druckersperren, TLS mit gepinntem Zertifikat, Gruppen nicht, seriell)
            if (printer.Kind == PrinterKind.Group)
                return (false, string.Format(CultureInfo.CurrentCulture, TextStrings.Text_Download_Failed, target, PrintStrings.Print_Service_KindUnknown));
            // Spezifikation 0.3 §4.2, §10.4: die Daten sind ZPL ohne Etikett – nur an einen Drucker, der selbst ZPL spricht
            // (PrinterLanguages.DataRefusal; ein EPL2-, CPCL-, … oder Raster-Drucker bekommt nichts)
            await PrintGate.DeliverAsync(printer, bytes, new PrintRoute
            {
                Platform = platform,
                JobName = TextStrings.Text_Download_JobName,
                Language = Model.PrinterLanguage.Zpl,
            }, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException)
        {
            Trace.TraceWarning($"Plakette: Schrift an „{target}“ nicht gesendet: {ex.GetType().Name}");
            return (false, string.Format(CultureInfo.CurrentCulture, TextStrings.Text_Download_Failed, target, ex.Message));
        }
        try
        {
            PrinterFontStore.Save(printerName, data);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return (true, string.Format(CultureInfo.CurrentCulture, TextStrings.Text_Download_SentNoCopy, PrinterFonts.Normalize(printerName), target, PrinterFontStore.Directory));
        }
        return (true, string.Format(CultureInfo.CurrentCulture, TextStrings.Text_Download_Sent, PrinterFonts.Normalize(printerName), target));
    }
}
