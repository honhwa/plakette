// SPDX-License-Identifier: MIT
using System.Diagnostics;
using System.Globalization;
using System.Net.Sockets;
using System.Text;
using Plakette.Core.Resources;

namespace Plakette.Core.Printing.Jobs;

/// <summary>Zustand eines Druckers in einem Wort (Statuskarte, Befehl <c>status</c>).</summary>
public enum PrinterState
{
    /// <summary>Bereit.</summary>
    Ready,
    /// <summary>Druckt, aber mit Hinweis (z. B. Druckkopf reinigen, Material fast zu Ende).</summary>
    Warning,
    /// <summary>Kann nicht drucken (Papier aus, Kopf offen, angehalten …).</summary>
    Error,
    /// <summary>Keine Antwort bzw. nicht abfragbar.</summary>
    Unknown,
}

/// <summary>
/// Der Zustand eines Druckers aus <c>~HS</c> (Host Status) und – wenn der Drucker es kennt – <c>~HQES</c> (erweiterter
/// Status) (Kapitel 14 DR-266 … DR-271, IC-335, IC-526, IC-531, IC-534).
/// </summary>
public sealed record PrinterStatus
{
    /// <summary>Kein Papier (Material aus).</summary>
    public bool PaperOut { get; init; }

    /// <summary>Angehalten (Pause).</summary>
    public bool Paused { get; init; }

    /// <summary>Druckkopf offen.</summary>
    public bool HeadOpen { get; init; }

    /// <summary>Farbband aus.</summary>
    public bool RibbonOut { get; init; }

    /// <summary>Empfangspuffer voll.</summary>
    public bool BufferFull { get; init; }

    /// <summary>Druckkopf zu kalt.</summary>
    public bool UnderTemperature { get; init; }

    /// <summary>Druckkopf zu heiß.</summary>
    public bool OverTemperature { get; init; }

    /// <summary>Speicher beschädigt (Konfiguration verloren).</summary>
    public bool CorruptRam { get; init; }

    /// <summary>Ein Format ist nur teilweise empfangen.</summary>
    public bool PartialFormat { get; init; }

    /// <summary>Ein Etikett wartet auf Entnahme (Abziehen).</summary>
    public bool LabelWaiting { get; init; }

    /// <summary>Formate im Empfangspuffer.</summary>
    public int FormatsInBuffer { get; init; }

    /// <summary>Etiketten, die vom laufenden Auftrag noch zu drucken sind.</summary>
    public long LabelsRemaining { get; init; }

    /// <summary>Etikettlänge in Punkten (Einstellung des Druckers).</summary>
    public int LabelLengthDots { get; init; }

    /// <summary>Druckmodus des Druckers (<c>^MM</c>-Buchstabe: T, P, R, A, C …); null = unbekannt.</summary>
    public char? PrintMode { get; init; }

    /// <summary>Schneidwerk meldet einen Fehler (aus <c>~HQES</c>).</summary>
    public bool CutterFault { get; init; }

    /// <summary>Weitere Fehlerbits aus <c>~HQES</c> (über die bekannten hinaus), 0 = keine.</summary>
    public uint OtherErrors { get; init; }

    /// <summary>Warnungen aus <c>~HQES</c>: Material kalibrieren, Kopf reinigen, Kopf tauschen, Material fast zu Ende.</summary>
    public uint Warnings { get; init; }

    /// <summary>Gab es eine Antwort auf <c>~HS</c>?</summary>
    public bool Answered { get; init; } = true;

    /// <summary>UX-034: Die Verbindung wurde abgelehnt (Port geschlossen, falsche Adresse) – nicht nur „keine Antwort“.</summary>
    public bool Refused { get; init; }

    /// <summary>
    /// Spezifikation 0.3 §4.5: die Rohantwort des Druckers in lesbarer Form (Steuerzeichen als <c>\xNN</c>); null = nicht
    /// gemerkt (ZPL füllt das Feld nicht).
    /// </summary>
    public string? Raw { get; init; }

    /// <summary>Spezifikation 0.3 §4.5: Fehlercode der Sprache (z. B. der Fehlerbuchstabe von JScript); null = keiner.</summary>
    public string? ErrorCode { get; init; }

    /// <summary>
    /// Spezifikation 0.3 §4.5: Befunde, die das Statusprotokoll der Sprache schon übersetzt hat (leer = keine). Jeder Befund
    /// macht den Zustand zum Fehler.
    /// </summary>
    public IReadOnlyList<string> LanguageProblems { get; init; } = [];

    /// <summary>Spezifikation 0.3 §4.5: Die Antwort war lesbar (false = <see cref="Unreadable(string)"/>, Zustand unbekannt).</summary>
    public bool Understood { get; init; } = true;

    /// <summary>
    /// Spezifikation 0.3 §4.5: Der Drucker hat geantwortet, aber die Antwort ist nicht lesbar (zu kurz, unbekannter Code):
    /// Zustand unbekannt, Rohtext in <see cref="Raw"/> (lesbar).
    /// </summary>
    public static PrinterStatus Unreadable(string raw) => new() { Answered = true, Understood = false, Raw = Readable(raw ?? "") };

    /// <summary>Text mit Steuerzeichen und Zeichen außerhalb von ASCII als <c>\xNN</c>, „\“ als „\\“ (Rohantworten in Meldungen).</summary>
    public static string Readable(string raw)
    {
        ArgumentNullException.ThrowIfNull(raw);
        var sb = new StringBuilder(raw.Length);
        foreach (char c in raw)
        {
            if (c == '\\') sb.Append(@"\\");
            else if (c is >= ' ' and < (char)0x7F) sb.Append(c);
            else sb.Append(@"\x").Append(((int)c).ToString(c > 0xFF ? "X4" : "X2", CultureInfo.InvariantCulture));
        }
        return sb.ToString();
    }

    /// <summary>Höchstens so viele Zeichen der Rohantwort kommen in eine Meldung (<see cref="Problems"/>, <see cref="Summary"/>).</summary>
    public const int MaxRawInMessage = 200;

    /// <summary>
    /// Die Rohantwort eines fremden Geräts für eine Meldung: höchstens <see cref="MaxRawInMessage"/> Zeichen, sonst gekürzt
    /// mit „…“ (die ganze Antwort bleibt in <see cref="Raw"/>).
    /// </summary>
    public static string Shortened(string raw)
    {
        ArgumentNullException.ThrowIfNull(raw);
        return raw.Length <= MaxRawInMessage ? raw : raw[..MaxRawInMessage] + "…";
    }

    /// <summary>Der Zustand in einem Wort.</summary>
    public PrinterState State => !Answered || !Understood ? PrinterState.Unknown
        : LanguageProblems is { Count: > 0 } ? PrinterState.Error
        : PaperOut || Paused || HeadOpen || RibbonOut || BufferFull || OverTemperature || CorruptRam || CutterFault || OtherErrors != 0 ? PrinterState.Error
        : UnderTemperature || PartialFormat || Warnings != 0 ? PrinterState.Warning
        : PrinterState.Ready;

    /// <summary>Die Befunde in der Sprache der Oberfläche (leer = bereit).</summary>
    public IReadOnlyList<string> Problems
    {
        get
        {
            var list = new List<string>();
            if (!Answered) list.Add(Refused ? JobStrings.Job_Status_Refused : JobStrings.Job_Status_NoAnswer);
            // Spezifikation 0.3 §4.5: unlesbare Antwort mit Rohtext, Befunde des Statusprotokolls der Sprache
            if (Answered && !Understood) list.Add(string.Format(CultureInfo.CurrentCulture, DeviceStrings.Device_Status_Unreadable, Shortened(Raw ?? "")));
            foreach (var problem in LanguageProblems ?? []) list.Add(problem);
            if (PaperOut) list.Add(JobStrings.Job_Status_PaperOut);
            if (RibbonOut) list.Add(JobStrings.Job_Status_RibbonOut);
            if (HeadOpen) list.Add(JobStrings.Job_Status_HeadOpen);
            if (Paused) list.Add(JobStrings.Job_Status_Paused);
            if (BufferFull) list.Add(JobStrings.Job_Status_BufferFull);
            if (OverTemperature) list.Add(JobStrings.Job_Status_OverTemperature);
            if (UnderTemperature) list.Add(JobStrings.Job_Status_UnderTemperature);
            if (CorruptRam) list.Add(JobStrings.Job_Status_CorruptRam);
            if (CutterFault) list.Add(JobStrings.Job_Status_CutterFault);
            if (OtherErrors != 0) list.Add(string.Format(CultureInfo.CurrentCulture, JobStrings.Job_Status_OtherErrors, OtherErrors.ToString("X8", CultureInfo.InvariantCulture)));
            if (PartialFormat) list.Add(JobStrings.Job_Status_PartialFormat);
            if ((Warnings & 0x1) != 0) list.Add(JobStrings.Job_Status_Calibrate);
            if ((Warnings & 0x2) != 0) list.Add(JobStrings.Job_Status_CleanHead);
            if ((Warnings & 0x4) != 0) list.Add(JobStrings.Job_Status_ReplaceHead);
            if ((Warnings & 0x8) != 0) list.Add(JobStrings.Job_Status_PaperLow);
            return list;
        }
    }

    /// <summary>Eine Zeile wie „bereit“ bzw. die Befunde, getrennt durch Kommas.</summary>
    public string Summary => State switch
    {
        PrinterState.Ready => LabelsRemaining > 0
            ? string.Format(CultureInfo.CurrentCulture, JobStrings.Job_Status_Printing, LabelsRemaining)
            : JobStrings.Job_Status_Ready,
        _ => string.Join(", ", Problems),
    };

    /// <summary>Kein Drucker antwortet.</summary>
    public static PrinterStatus NoAnswer { get; } = new() { Answered = false };

    /// <summary>Liest die Antwort auf <c>~HS</c> (drei Zeilen zwischen STX und ETX).</summary>
    /// <exception cref="FormatException">Keine drei Zeilen bzw. ungültige Felder (übersetzte Meldung).</exception>
    public static PrinterStatus ParseHostStatus(string response)
    {
        ArgumentNullException.ThrowIfNull(response);
        var lines = Packets(response);
        if (lines.Count < 2) throw new FormatException(JobStrings.Job_Status_Invalid);
        var a = lines[0].Split(',');
        var b = lines[1].Split(',');
        if (a.Length < 12 || b.Length < 9) throw new FormatException(JobStrings.Job_Status_Invalid);
        bool Flag(string[] parts, int index) => parts[index].Trim() == "1";
        long Number(string[] parts, int index) => long.TryParse(parts[index].Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out long n) ? n : 0;
        char? mode = b[5].Trim() switch
        {
            "0" => 'R',
            "1" => 'P',
            "2" => 'T',
            "3" => 'C',
            "4" => 'A',
            _ => null,
        };
        return new PrinterStatus
        {
            PaperOut = Flag(a, 1),
            Paused = Flag(a, 2),
            LabelLengthDots = (int)Math.Min(int.MaxValue, Number(a, 3)),
            FormatsInBuffer = (int)Math.Min(int.MaxValue, Number(a, 4)),
            BufferFull = Flag(a, 5),
            PartialFormat = Flag(a, 7),
            CorruptRam = Flag(a, 9),
            UnderTemperature = Flag(a, 10),
            OverTemperature = Flag(a, 11),
            HeadOpen = Flag(b, 2),
            RibbonOut = Flag(b, 3),
            PrintMode = mode,
            LabelWaiting = Flag(b, 7),
            LabelsRemaining = Number(b, 8),
        };
    }

    /// <summary>
    /// Ergänzt den Zustand um die Antwort auf <c>~HQES</c> („ERRORS: 1 00000000 0000000X“, „WARNINGS: …“): Fehlerbits
    /// Material aus (1), Farbband aus (2), Kopf offen (4), Schneidwerk (8), Übertemperatur (16, 32) und weitere;
    /// Warnungen Kalibrieren (1), Kopf reinigen (2), Kopf tauschen (4), Material fast zu Ende (8).
    /// </summary>
    public PrinterStatus WithExtended(string response)
    {
        ArgumentNullException.ThrowIfNull(response);
        uint errors = Bits(response, "ERRORS:"), warnings = Bits(response, "WARNINGS:");
        const uint known = 0x1 | 0x2 | 0x4 | 0x8 | 0x10 | 0x20;
        return this with
        {
            PaperOut = PaperOut || (errors & 0x1) != 0,
            RibbonOut = RibbonOut || (errors & 0x2) != 0,
            HeadOpen = HeadOpen || (errors & 0x4) != 0,
            CutterFault = (errors & 0x8) != 0,
            OverTemperature = OverTemperature || (errors & 0x30) != 0,
            OtherErrors = errors & ~known,
            Warnings = warnings,
        };
    }

    private static uint Bits(string response, string label)
    {
        int at = response.IndexOf(label, StringComparison.OrdinalIgnoreCase);
        if (at < 0) return 0;
        var parts = response[(at + label.Length)..].Split((char[])['\r', '\n'], 2)[0].Split(' ', StringSplitOptions.RemoveEmptyEntries);
        // Kennzeichen, dann die Gruppen; maßgeblich ist die letzte (niedrigste 32 Bit)
        if (parts.Length < 2 || parts[0] != "1") return 0;
        return uint.TryParse(parts[^1], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint bits) ? bits : 0;
    }

    /// <summary>Die Pakete zwischen STX (0x02) und ETX (0x03).</summary>
    private static List<string> Packets(string response)
    {
        var result = new List<string>();
        int start = -1;
        for (int i = 0; i < response.Length; i++)
        {
            if (response[i] == '\u0002') start = i + 1;
            else if (response[i] == '\u0003' && start >= 0)
            {
                result.Add(response[start..i]);
                start = -1;
            }
        }
        return result;
    }
}

/// <summary>Fragt den Zustand eines Netzwerkdruckers über TCP ab (<c>~HS</c>, dann <c>~HQES</c>).</summary>
public static class PrinterStatusQuery
{
    /// <summary>Höchstdauer für Verbindung und Antwort.</summary>
    public static TimeSpan Timeout { get; } = TimeSpan.FromSeconds(3);

    /// <summary>
    /// Fragt <paramref name="address"/> („host“ oder „host:port“) ab. Antwortet der Drucker nicht oder ist er nicht
    /// erreichbar, ist das Ergebnis <see cref="PrinterStatus.NoAnswer"/>; eine ungültige Adresse ist eine
    /// <see cref="IOException"/> mit übersetzter Meldung. Nur ein Abbruch durch <paramref name="ct"/> wirft sonst.
    /// </summary>
    public static Task<PrinterStatus> QueryAsync(string address, CancellationToken ct) => QueryAsync(address, Timeout, ct);

    /// <summary>Wie <see cref="QueryAsync(string, CancellationToken)"/> mit eigener Höchstdauer (Tests).</summary>
    public static async Task<PrinterStatus> QueryAsync(string address, TimeSpan timeout, CancellationToken ct)
    {
        if (NetworkTransport.ParseAddress(address ?? "") is not { } target)
            throw new IOException(string.Format(CultureInfo.CurrentCulture, PrinterStrings.Transport_Network_InvalidAddress, address?.Trim() ?? ""));
        using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutSource.CancelAfter(timeout);
        try
        {
            using var client = new TcpClient();
            await client.ConnectAsync(target.Host, target.Port, timeoutSource.Token).ConfigureAwait(false);
            var stream = client.GetStream();
            await stream.WriteAsync("~HS\r\n"u8.ToArray(), timeoutSource.Token).ConfigureAwait(false);
            string hs = await ReadPacketsAsync(stream, 3, timeoutSource.Token).ConfigureAwait(false);
            var status = PrinterStatus.ParseHostStatus(hs);
            // Erweiterter Status: ältere Drucker kennen ~HQES nicht – dann bleibt es bei ~HS
            using var extended = CancellationTokenSource.CreateLinkedTokenSource(ct);
            extended.CancelAfter(timeout / 2);
            try
            {
                await stream.WriteAsync("~HQES\r\n"u8.ToArray(), extended.Token).ConfigureAwait(false);
                string hq = await ReadPacketsAsync(stream, 1, extended.Token).ConfigureAwait(false);
                status = status.WithExtended(hq);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                Trace.TraceInformation($"Plakette: {address} beantwortet ~HQES nicht.");
            }
            catch (Exception ex) when (ex is SocketException or IOException)
            {
                // Zusammenführung B10/B14: manche Drucker schließen nach ~HS die Verbindung – dann bleibt es bei ~HS
                Trace.TraceInformation($"Plakette: {address} schließt die Verbindung vor ~HQES: {ex.Message}");
            }
            return status;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return PrinterStatus.NoAnswer;
        }
        catch (SocketException ex) when (ex.SocketErrorCode == SocketError.ConnectionRefused)
        {
            Trace.TraceWarning($"Plakette: Status von {address}: Verbindung abgelehnt.");
            return PrinterStatus.NoAnswer with { Refused = true };
        }
        catch (Exception ex) when (ex is SocketException or IOException or FormatException)
        {
            Trace.TraceWarning($"Plakette: Status von {address} nicht lesbar: {ex.GetType().Name} {ex.Message}");
            return PrinterStatus.NoAnswer;
        }
    }

    /// <summary>
    /// Spezifikation 0.3 §4.5: fragt <paramref name="address"/> mit dem Statusprotokoll einer Sprache ab. ZPL bleibt beim Weg
    /// aus 0.2 (<c>~HS</c>, dann <c>~HQES</c>); jede andere Sprache sendet <see cref="IPrinterStatusProtocol.Request"/> und
    /// liest, bis <see cref="IPrinterStatusProtocol.ExpectedLength"/> eine erreichte Länge nennt. Endet die Antwort vorher,
    /// gilt sie als unlesbar (Rohtext); keine Antwort ergibt <see cref="PrinterStatus.NoAnswer"/>. Vorher wartet die Abfrage
    /// den Mindestabstand zur letzten Abfrage an dieselbe Adresse ab (<see cref="WaitForTurnAsync"/>).
    /// </summary>
    /// <exception cref="IOException">Ungültige Adresse (übersetzte Meldung).</exception>
    public static async Task<PrinterStatus> QueryAsync(string address, Devices.Status.IPrinterStatusProtocol protocol, TimeSpan timeout, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(protocol);
        await WaitForTurnAsync(address, protocol.MinInterval, null, ct).ConfigureAwait(false);
        return await QueryOnceAsync(address, protocol, timeout, ct).ConfigureAwait(false);
    }

    /// <summary>Zeitpunkt der letzten (bzw. schon eingeplanten) Abfrage je Adresse (<see cref="WaitForTurnAsync"/>).</summary>
    private static readonly Dictionary<string, DateTimeOffset> s_lastQuery = new(StringComparer.OrdinalIgnoreCase);

    private static readonly Lock s_spacing = new();

    /// <summary>
    /// Spezifikation 0.3 §4.5: hält den kleinsten Abstand <paramref name="minInterval"/> zweier Abfragen an denselben Drucker
    /// (<paramref name="address"/>) ein – über alle Wege hinweg (Druck vor und nach dem Senden, aufeinanderfolgende
    /// Aufträge, „Abfragen“ auf der Druckerkarte). Wartet, bis die Abfrage an der Reihe ist, und merkt ihren Zeitpunkt.
    /// </summary>
    /// <param name="address">Adresse des Druckers („host“ oder „host:port“).</param>
    /// <param name="minInterval">Mindestabstand des Statusprotokolls; null oder negativ = keiner.</param>
    /// <param name="time">Uhr (Tests: eingeschleust); null = Systemuhr.</param>
    /// <param name="ct">Abbruch des Wartens.</param>
    internal static async Task WaitForTurnAsync(string? address, TimeSpan minInterval, TimeProvider? time, CancellationToken ct)
    {
        if (minInterval <= TimeSpan.Zero) return;
        time ??= TimeProvider.System;
        string key = SpacingKey(address ?? "");
        TimeSpan wait;
        lock (s_spacing)
        {
            var now = time.GetUtcNow();
            var slot = now;
            // Ein Zeitpunkt weit in der Zukunft stammt von einer anderen Uhr (Tests) – er zählt nicht
            if (s_lastQuery.TryGetValue(key, out var last) && last - now < TimeSpan.FromMinutes(1) && last + minInterval > now) slot = last + minInterval;
            s_lastQuery[key] = slot;
            wait = slot - now;
        }
        if (wait > TimeSpan.Zero) await Task.Delay(wait, time, ct).ConfigureAwait(false);
    }

    /// <summary>Derselbe Drucker unter derselben Adresse: Host und Port wie beim Senden (ohne Port 9100).</summary>
    private static string SpacingKey(string address) =>
        NetworkTransport.ParseAddress(address) is { } target ? NetworkTransport.DisplayEndpoint(target.Host, target.Port) : address.Trim();

    /// <summary>
    /// Wie <see cref="QueryAsync(string, Devices.Status.IPrinterStatusProtocol, TimeSpan, CancellationToken)"/>, aber ohne
    /// den Mindestabstand abzuwarten (den hat der Aufrufer schon mit <see cref="WaitForTurnAsync"/> eingehalten).
    /// </summary>
    /// <exception cref="IOException">Ungültige Adresse (übersetzte Meldung).</exception>
    internal static async Task<PrinterStatus> QueryOnceAsync(string address, Devices.Status.IPrinterStatusProtocol protocol, TimeSpan timeout, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(protocol);
        if (protocol is Devices.Status.ZplStatusProtocol) return await QueryAsync(address, timeout, ct).ConfigureAwait(false);
        if (NetworkTransport.ParseAddress(address ?? "") is not { } target)
            throw new IOException(string.Format(CultureInfo.CurrentCulture, PrinterStrings.Transport_Network_InvalidAddress, address?.Trim() ?? ""));
        using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutSource.CancelAfter(timeout);
        var received = new List<byte>();
        try
        {
            using var client = new TcpClient();
            await client.ConnectAsync(target.Host, target.Port, timeoutSource.Token).ConfigureAwait(false);
            var stream = client.GetStream();
            await stream.WriteAsync(protocol.Request, timeoutSource.Token).ConfigureAwait(false);
            var buffer = new byte[1024];
            while (true)
            {
                if (protocol.ExpectedLength(received.ToArray()) is { } length && received.Count >= length)
                    return protocol.Parse(received.ToArray().AsSpan(0, length));
                int read = await stream.ReadAsync(buffer, timeoutSource.Token).ConfigureAwait(false);
                if (read == 0) break;
                received.AddRange(buffer.AsSpan(0, read));
                if (received.Count > 64 * 1024) break;
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            // Zeit abgelaufen: ohne Bytes keine Antwort, sonst eine unvollständige Antwort
        }
        catch (SocketException ex) when (ex.SocketErrorCode == SocketError.ConnectionRefused)
        {
            Trace.TraceWarning($"Plakette: Status von {address}: Verbindung abgelehnt.");
            return PrinterStatus.NoAnswer with { Refused = true };
        }
        catch (Exception ex) when (ex is SocketException or IOException)
        {
            Trace.TraceWarning($"Plakette: Status von {address} nicht lesbar: {ex.GetType().Name} {ex.Message}");
        }
        if (received.Count == 0) return PrinterStatus.NoAnswer;
        return PrinterStatus.Unreadable(Encoding.Latin1.GetString(received.ToArray()));
    }

    private static async Task<string> ReadPacketsAsync(NetworkStream stream, int packets, CancellationToken ct)
    {
        var buffer = new byte[4096];
        var text = new StringBuilder();
        int ends = 0;
        while (ends < packets)
        {
            int read = await stream.ReadAsync(buffer, ct).ConfigureAwait(false);
            if (read == 0) break;
            string chunk = Encoding.ASCII.GetString(buffer, 0, read);
            text.Append(chunk);
            ends += chunk.Count(c => c == '\u0003');
            if (text.Length > 64 * 1024) break;
        }
        return text.ToString();
    }
}
