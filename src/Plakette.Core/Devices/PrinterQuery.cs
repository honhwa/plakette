// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Text;
using System.Text.RegularExpressions;
using Plakette.Core.Printing;
using Plakette.Core.Resources;

namespace Plakette.Core.Devices;

/// <summary>Kennung eines ZPL-Druckers (Antwort auf <c>~HI</c>).</summary>
/// <param name="Model">Modell bzw. Kennung.</param>
/// <param name="Firmware">Firmware-Stand.</param>
/// <param name="Dpi">Auflösung in dpi (aus Punkten je mm); null = unbekannt.</param>
/// <param name="Memory">Speicher laut Drucker (z. B. „8192KB“); null = unbekannt.</param>
public sealed record ZplIdentity(string Model, string Firmware, int? Dpi, string? Memory);

/// <summary>Zustand eines ZPL-Druckers (Antwort auf <c>~HS</c>, öffentliche ZPL-Referenz).</summary>
/// <param name="PaperOut">Papier zu Ende.</param>
/// <param name="Paused">Angehalten.</param>
/// <param name="LabelLengthDots">Etikettlänge in Punkten.</param>
/// <param name="FormatsInBuffer">Formate im Empfangspuffer.</param>
/// <param name="BufferFull">Empfangspuffer voll.</param>
/// <param name="HeadUp">Druckkopf offen.</param>
/// <param name="RibbonOut">Farbband zu Ende.</param>
/// <param name="ThermalTransfer">Thermotransfer (sonst Thermodirekt).</param>
/// <param name="LabelsRemaining">Etiketten, die im Auftrag noch kommen.</param>
public sealed record ZplStatus(bool PaperOut, bool Paused, int LabelLengthDots, int FormatsInBuffer, bool BufferFull, bool HeadUp,
    bool RibbonOut, bool ThermalTransfer, int LabelsRemaining)
{
    /// <summary>Bereit (kein Papier- oder Bandende, nicht angehalten, Kopf zu).</summary>
    public bool Ready => !PaperOut && !Paused && !HeadUp && !RibbonOut;
}

/// <summary>Was ein Drucker über sich gemeldet hat.</summary>
/// <param name="Identity">Kennung; null = keine Antwort (kein ZPL-Drucker).</param>
/// <param name="Status">Zustand; null = keine Antwort.</param>
/// <param name="Fonts">Geladene Schriften (z. B. „E:ARIAL.TTF“).</param>
public sealed record PrinterReport(ZplIdentity? Identity, ZplStatus? Status, IReadOnlyList<string> Fonts)
{
    /// <summary>Hat der Drucker wie ein ZPL-Drucker geantwortet (DR-459)?</summary>
    public bool IsZpl => Identity is not null || Status is not null;

    /// <summary>
    /// Spezifikation 0.3 §4.5: Zustand eines Druckers einer anderen Sprache mit Statusprotokoll (nur der Status, keine Kennung
    /// und keine Schriften); null = ZPL bzw. nicht abgefragt.
    /// </summary>
    public Printing.Jobs.PrinterStatus? LanguageStatus { get; init; }

    /// <summary>
    /// Detailanzeige einer Sprache mit erweiterter Abfrage (cab JScript <c>ESC z</c>, Handbuch 2.25): die gesetzten
    /// Kennzeichen als Texte; leer = keines gesetzt; null = nicht abgefragt bzw. unlesbar.
    /// </summary>
    public IReadOnlyList<string>? LanguageDetails { get; init; }

    /// <summary>
    /// Hat der Drucker lesbar geantwortet – ZPL (<see cref="IsZpl"/>, nur mit gelesener Antwort) oder eine andere Sprache mit
    /// Statusprotokoll (<see cref="LanguageStatus"/> beantwortet und verstanden)? Eine unlesbare Antwort gilt wie bei ZPL als
    /// keine. Grundlage für Exitcode und Farbe der Anzeige.
    /// </summary>
    public bool Answered => IsZpl || LanguageStatus is { Answered: true, Understood: true };
}

/// <summary>
/// Fragt einen Netzwerkdrucker in ZPL ab (B17, Kapitel 14 DR-034, DR-459 … DR-461, B5 OB-569): Kennung (<c>~HI</c>),
/// Zustand (<c>~HS</c>) und geladene Schriften (<c>^HW</c>, Verzeichnis der Laufwerke R:, E:, B:, A:). Die Abfrage
/// ändert nichts am Drucker. Nur über das Netz (Rohdaten-Port, auf Wunsch TLS); Warteschlangen des Systems antworten nicht.
/// </summary>
public static partial class PrinterQuery
{
    private const char Stx = '\u0002', Etx = '\u0003';

    /// <summary>Höchstdauer einer Abfrage.</summary>
    public static TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(4);

    /// <summary>Höchstdauer der Detailanzeige <c>ESC z</c> von cab JScript (nur Zusatz zum Zustand).</summary>
    private static readonly TimeSpan DetailTimeout = TimeSpan.FromSeconds(2);

    /// <summary>
    /// Fragt Kennung, Zustand und Schriften ab (ZPL); bei einer anderen Sprache mit Statusprotokoll nur den Zustand. Ein Drucker
    /// mit unbekannter bzw. noch nicht gedruckter Sprache, mit einer Sprache ohne Statusprotokoll oder mit einem Profil ohne
    /// Abfrage bekommt nichts (Spezifikation 0.3 §4.4, §4.5, §5.3).
    /// </summary>
    /// <exception cref="IOException">
    /// Drucker nicht erreichbar, kein Netzwerkdrucker oder seine Sprache bzw. sein Profil kennt keine Abfrage (übersetzte Meldung).
    /// </exception>
    public static async Task<PrinterReport> QueryAsync(PrinterDefinition printer, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(printer);
        if (printer.Kind != PrinterKind.Network) throw new IOException(string.Format(CultureInfo.CurrentCulture, DeviceStrings.Device_Query_NetworkOnly, printer.Name));
        // §5.3 unbekannte bzw. noch nicht gedruckte Sprache, §4.4/§4.5 Sprache bzw. Profil ohne Abfrage: nichts senden
        var protocol = StatusProtocol(printer, out string? refusal) ?? throw new IOException(refusal);
        // Kennung und Schriften gibt es nur in ZPL; andere Sprachen mit Statusprotokoll nur den Status
        if (protocol is not Status.ZplStatusProtocol)
        {
            var languageStatus = await QueryLanguageStatusAsync(printer, protocol, null, ct).ConfigureAwait(false);
            IReadOnlyList<string>? details = null;
            // cab JScript: nach einer lesbaren Antwort auf ESC s die Detailanzeige ESC z (Handbuch 2.25), mit dem Mindestabstand
            if (protocol is Status.JscriptStatusProtocol && languageStatus is { Answered: true, Understood: true })
            {
                // ESC z ist nur Zusatz: scheitert die zweite Verbindung (belegter Port, Abbruch), bleibt der gelesene Zustand
                try { details = await QueryJscriptDetailsAsync(printer, protocol, ct).ConfigureAwait(false); }
                catch (IOException) { details = null; }
            }
            return new PrinterReport(null, null, []) { LanguageStatus = languageStatus, LanguageDetails = details };
        }
        var identity = ParseIdentity(await ExchangeAsync(printer, "~HI", text => text.Contains(Etx), ct).ConfigureAwait(false));
        var status = ParseStatus(await ExchangeAsync(printer, "~HS", text => text.Count(c => c == Etx) >= 3, ct).ConfigureAwait(false));
        IReadOnlyList<string> fonts = [];
        if (identity is not null || status is not null)
        {
            var listing = await ExchangeAsync(printer, "^XA^HWR:*.*^HWE:*.*^HWB:*.*^HWA:*.*^XZ", text => text.Split('\n').Count(l => l.Contains("bytes free", StringComparison.OrdinalIgnoreCase)) >= 4, ct).ConfigureAwait(false);
            fonts = ParseFonts(listing);
        }
        return new PrinterReport(identity, status, fonts);
    }

    /// <summary>
    /// Spezifikation 0.3 §4.4, §4.5, §5.3: Warum der Zustand von <paramref name="printer"/> nicht abgefragt werden darf
    /// (übersetzt); null = er darf. Ein Drucker mit unbekannter bzw. noch nicht gedruckter Sprache bekommt nichts, eine Sprache
    /// ohne Statusprotokoll bzw. ein Profil mit <c>Query = false</c> keine Abfrage – nie ZPL an ein Gerät einer anderen Sprache.
    /// Die Art des Druckers (nur Netzwerkdrucker antworten) prüft der Aufrufer.
    /// </summary>
    public static string? StatusRefusal(PrinterDefinition printer)
    {
        ArgumentNullException.ThrowIfNull(printer);
        return StatusProtocol(printer, out string? refusal) is null ? refusal : null;
    }

    /// <summary>
    /// Wie <see cref="StatusRefusal"/>, aber als Hinweis vor jedem Versuch (Tooltip des gesperrten Knopfs „Status“ der Seite
    /// Drucken): ohne den Zusatz „es wurde nichts gesendet“. null = der Drucker darf abgefragt werden.
    /// </summary>
    public static string? StatusUnavailableHint(PrinterDefinition printer)
    {
        ArgumentNullException.ThrowIfNull(printer);
        return StatusProtocol(printer, out string? refusal, attempted: false) is null ? refusal : null;
    }

    /// <summary>
    /// Spezifikation 0.3 §4.5: fragt den Zustand eines eingerichteten Netzwerkdruckers mit dem Statusprotokoll seiner Sprache ab
    /// (Knopf „Status“ der Seite Drucken, <c>status --drucker</c>) – nur, wenn <see cref="StatusRefusal"/> es erlaubt. ZPL
    /// bleibt beim Weg aus 0.2 (<c>~HS</c>, dann <c>~HQES</c>); ein Drucker mit gepinntem Zertifikat wird über TLS abgefragt
    /// (<see cref="ExchangeAsync"/>), nie im Klartext.
    /// </summary>
    /// <param name="printer">Drucker aus den Einstellungen.</param>
    /// <param name="timeout">Höchstdauer der Abfrage.</param>
    /// <param name="ct">Abbruch.</param>
    /// <exception cref="IOException">
    /// Kein Netzwerkdrucker, Abfrage für seine Sprache bzw. sein Profil nicht erlaubt (dann wurde nichts gesendet), ungültige
    /// Adresse oder – über TLS – nicht erreichbar bzw. falsches Zertifikat (übersetzte Meldung).
    /// </exception>
    public static async Task<Printing.Jobs.PrinterStatus> QueryStatusAsync(PrinterDefinition printer, TimeSpan timeout, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(printer);
        if (printer.Kind != PrinterKind.Network) throw new IOException(string.Format(CultureInfo.CurrentCulture, DeviceStrings.Device_Query_NetworkOnly, printer.Name));
        var protocol = StatusProtocol(printer, out string? refusal) ?? throw new IOException(refusal);
        if (printer.CertificateSha256 is not null) return await QueryLanguageStatusAsync(printer, protocol, null, ct, timeout).ConfigureAwait(false);
        return await Printing.Jobs.PrinterStatusQuery.QueryAsync(printer.Address ?? "", protocol, timeout, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Das Statusprotokoll, mit dem <paramref name="printer"/> abgefragt werden darf; null = keine Abfrage, der Grund steht in
    /// <paramref name="refusal"/> (§5.3: unbekannte bzw. noch nicht gedruckte Sprache; §4.4/§4.5: Sprache ohne Abfrage bzw.
    /// Profil mit <c>Query = false</c>). <paramref name="attempted"/> = false: Grund als Hinweis vor einem Versuch (ohne „es
    /// wurde nichts gesendet“).
    /// </summary>
    private static Status.IPrinterStatusProtocol? StatusProtocol(PrinterDefinition printer, out string? refusal, bool attempted = true)
    {
        refusal = Printing.Languages.PrinterLanguages.SendRefusal(printer);
        if (refusal is not null)
        {
            // Bekannte, noch nicht gedruckte Sprache: der Grund nennt den Drucker, nicht das Etikett (SendRefusal nennt für
            // Etikett und Druck den Code setup.printer.language, §4.1)
            if (!printer.FromNewerVersion && printer.Kind != PrinterKind.Group && !Printing.Languages.PrinterLanguageCatalog.IsImplemented(printer.Language))
            {
                string language = Printing.Languages.PrinterLanguages.DisplayName(printer.Language);
                refusal = attempted
                    ? string.Format(CultureInfo.CurrentCulture, DeviceStrings.Device_Query_LanguageNotPrintedYet, printer.Name, language)
                    : string.Format(CultureInfo.CurrentCulture, DeviceStrings.Device_Language_NotPrintedYet, language);
            }
            return null;
        }
        var protocol = Printing.Languages.PrinterLanguageCatalog.Find(printer.Language)?.Status;
        if (protocol is not null && Profiles.PrinterProfiles.For(printer).Query) return protocol;
        refusal = string.Format(CultureInfo.CurrentCulture, attempted ? DeviceStrings.Device_Query_NotForLanguage : DeviceStrings.Device_Query_NotAvailable, printer.Name,
            Printing.Languages.PrinterLanguages.DisplayName(printer.Language));
        return null;
    }

    /// <summary>
    /// Spezifikation 0.3 §4.5: der Zustand über das Statusprotokoll einer anderen Sprache als ZPL – über denselben Weg wie die
    /// übrigen Abfragen (<see cref="ExchangeAsync"/>: TLS mit gepinntem Zertifikat, wenn der Drucker so eingerichtet ist, nie
    /// im Klartext) und erst nach dem Mindestabstand zur letzten Abfrage an diesen Drucker
    /// (<see cref="Printing.Jobs.PrinterStatusQuery.WaitForTurnAsync"/>, auch nach einem Druck).
    /// </summary>
    /// <param name="printer">Netzwerkdrucker.</param>
    /// <param name="protocol">Statusprotokoll seiner Sprache.</param>
    /// <param name="time">Uhr für den Mindestabstand (Tests); null = Systemuhr.</param>
    /// <param name="ct">Abbruch.</param>
    /// <param name="limit">Höchstdauer; null = <see cref="Timeout"/>.</param>
    /// <exception cref="IOException">Nicht erreichbar, falsches Zertifikat oder ungültige Adresse (übersetzte Meldung).</exception>
    internal static async Task<Printing.Jobs.PrinterStatus> QueryLanguageStatusAsync(PrinterDefinition printer, Status.IPrinterStatusProtocol protocol,
        TimeProvider? time, CancellationToken ct, TimeSpan? limit = null)
    {
        ArgumentNullException.ThrowIfNull(printer);
        ArgumentNullException.ThrowIfNull(protocol);
        await Printing.Jobs.PrinterStatusQuery.WaitForTurnAsync(printer.Address, protocol.MinInterval, time, ct).ConfigureAwait(false);
        string answer = await ExchangeAsync(printer, Encoding.Latin1.GetString(protocol.Request.Span), text => Answered(protocol, text) is not null, ct, limit).ConfigureAwait(false);
        if (Answered(protocol, answer) is { } length) return protocol.Parse(Encoding.Latin1.GetBytes(answer).AsSpan(0, length));
        // Zu kurz bzw. Verbindung zu: unlesbar mit Rohtext; nichts = keine Antwort
        return answer.Length == 0 ? Printing.Jobs.PrinterStatus.NoAnswer : Printing.Jobs.PrinterStatus.Unreadable(answer);
    }

    /// <summary>
    /// cab JScript: die Detailanzeige über <c>ESC z</c> (Handbuch 07/2026, Abschnitt 2.25), gelesen bis zum CR; null = keine
    /// bzw. unlesbare Antwort. Hält den Mindestabstand der Sprache zur Abfrage davor ein. Wartet höchstens
    /// <see cref="DetailTimeout"/> (bzw. <see cref="Timeout"/>, falls kürzer), weil ältere Firmware <c>ESC z</c> nicht kennen kann.
    /// </summary>
    /// <exception cref="IOException">Nicht erreichbar bzw. Verbindung abgebrochen (übersetzte Meldung).</exception>
    private static async Task<IReadOnlyList<string>?> QueryJscriptDetailsAsync(PrinterDefinition printer, Status.IPrinterStatusProtocol protocol, CancellationToken ct)
    {
        await Printing.Jobs.PrinterStatusQuery.WaitForTurnAsync(printer.Address, protocol.MinInterval, null, ct).ConfigureAwait(false);
        string answer = await ExchangeAsync(printer, Encoding.Latin1.GetString(Status.JscriptStatusProtocol.DetailRequest.Span),
            text => Status.JscriptStatusProtocol.DetailExpectedLength(Encoding.Latin1.GetBytes(text)) is not null, ct,
            DetailTimeout < Timeout ? DetailTimeout : Timeout).ConfigureAwait(false);
        return answer.Length == 0 ? null : Status.JscriptStatusProtocol.Details(Encoding.Latin1.GetBytes(answer));
    }

    /// <summary>Länge der vollständigen Antwort, sobald <paramref name="text"/> sie erreicht; sonst null.</summary>
    private static int? Answered(Status.IPrinterStatusProtocol protocol, string text)
    {
        var bytes = Encoding.Latin1.GetBytes(text);
        return protocol.ExpectedLength(bytes) is { } length && length >= 0 && bytes.Length >= length ? length : null;
    }

    /// <summary>
    /// Sendet <paramref name="request"/> und sammelt die Antwort, bis <paramref name="complete"/> gilt, eine Pause eintritt oder
    /// die Zeit (<paramref name="limit"/>, sonst <see cref="Timeout"/>) abläuft.
    /// </summary>
    internal static async Task<string> ExchangeAsync(PrinterDefinition printer, string request, Func<string, bool> complete, CancellationToken ct, TimeSpan? limit = null)
    {
        var wait = limit ?? Timeout;
        var target = (printer.CertificateSha256 is null ? NetworkTransport.ParseAddress(printer.Address ?? "") : TlsTransport.ParseAddress(printer.Address ?? ""))
            ?? throw new IOException(string.Format(CultureInfo.CurrentCulture, PrinterStrings.Transport_Network_InvalidAddress, printer.Address ?? ""));
        string endpoint = NetworkTransport.DisplayEndpoint(target.Host, target.Port);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(wait);
        var received = new StringBuilder();
        try
        {
            using var client = new TcpClient { NoDelay = true };
            await client.ConnectAsync(target.Host, target.Port, timeout.Token).ConfigureAwait(false);
            Stream stream = client.GetStream();
            SslStream? ssl = null;
            if (printer.CertificateSha256 is { } pinned)
            {
                var expected = TlsTransport.NormalizeFingerprint(pinned);
                ssl = new SslStream(stream, false, (_, certificate, _, _) => certificate is not null && TlsTransport.Fingerprint(certificate) == expected);
                await ssl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions { TargetHost = target.Host, EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13 }, timeout.Token).ConfigureAwait(false);
                stream = ssl;
            }
            await using (ssl)
            {
                // Latin-1: jedes Zeichen ein Byte (ZPL-Anfragen sind ASCII und bleiben gleich; Statusprotokolle anderer Sprachen)
                await stream.WriteAsync(Encoding.Latin1.GetBytes(request), timeout.Token).ConfigureAwait(false);
                await stream.FlushAsync(timeout.Token).ConfigureAwait(false);
                var buffer = new byte[4096];
                while (!complete(received.ToString()))
                {
                    using var idle = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token);
                    idle.CancelAfter(received.Length == 0 ? wait : TimeSpan.FromMilliseconds(600));
                    int read;
                    try
                    {
                        read = await stream.ReadAsync(buffer, idle.Token).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                    {
                        break;
                    }
                    if (read == 0) break;
                    received.Append(Encoding.Latin1.GetString(buffer, 0, read));
                    if (received.Length > 1 << 20) break;
                }
            }
        }
        catch (OperationCanceledException ex) when (ct.IsCancellationRequested)
        {
            throw new OperationCanceledException(ex.Message, ex, ct);
        }
        catch (OperationCanceledException)
        {
            // Zeit abgelaufen: was bis dahin kam, gilt (leer = keine Antwort)
        }
        catch (Exception ex) when (ex is SocketException or IOException or AuthenticationException or ObjectDisposedException)
        {
            throw new IOException(string.Format(CultureInfo.CurrentCulture, DeviceStrings.Device_Query_Failed, endpoint, ex.Message), ex);
        }
        return received.ToString();
    }

    /// <summary><c>~HI</c>: „STX Modell,Firmware,Punkte je mm,Speicher[,Optionen] ETX“; null ohne gültige Antwort.</summary>
    public static ZplIdentity? ParseIdentity(string response)
    {
        var block = Blocks(response).FirstOrDefault();
        if (block is null) return null;
        var parts = block.Split(',', StringSplitOptions.TrimEntries);
        if (parts.Length < 2 || parts[0].Length == 0) return null;
        int? dpi = parts.Length > 2 && int.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out int dpmm)
            ? dpmm switch { 6 => 152, 8 => 203, 12 => 300, 24 => 600, _ => (int)Math.Round(dpmm * 25.4) }
            : null;
        return new ZplIdentity(parts[0], parts[1], dpi, parts.Length > 3 && parts[3].Length > 0 ? parts[3] : null);
    }

    /// <summary>
    /// <c>~HS</c>: drei Blöcke. Block 1 „aaa,b,c,dddd,eee,f,…“ (b Papierende, c Pause, dddd Etikettlänge, eee Formate im
    /// Puffer, f Puffer voll), Block 2 „mmm,n,o,p,q,r,s,t,uuuuuuuu,…“ (o Kopf offen, p Bandende, q Thermotransfer,
    /// uuuuuuuu verbleibende Etiketten). Null ohne gültige Antwort.
    /// </summary>
    public static ZplStatus? ParseStatus(string response)
    {
        var blocks = Blocks(response).ToList();
        if (blocks.Count < 2) return null;
        var one = blocks[0].Split(',', StringSplitOptions.TrimEntries);
        var two = blocks[1].Split(',', StringSplitOptions.TrimEntries);
        if (one.Length < 6 || two.Length < 9) return null;
        static bool Flag(string text) => text == "1";
        static int Number(string text) => int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int n) ? n : 0;
        return new ZplStatus(Flag(one[1]), Flag(one[2]), Number(one[3]), Number(one[4]), Flag(one[5]), Flag(two[2]), Flag(two[3]), Flag(two[4]), Number(two[8]));
    }

    /// <summary>Die Schriften aus der Antwort auf <c>^HW</c>: Einträge „*R:NAME.TTF  Größe“ mit Endung TTF, OTF, TTE oder FNT.</summary>
    public static IReadOnlyList<string> ParseFonts(string response) =>
        FontEntry().Matches(response ?? "").Select(m => m.Groups[1].Value.ToUpperInvariant()).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();

    [GeneratedRegex(@"\*\s*([REBA]:[A-Za-z0-9_\-]{1,16}\.(?:TTF|OTF|TTE|FNT))", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex FontEntry();

    /// <summary>Die Texte zwischen STX und ETX.</summary>
    private static IEnumerable<string> Blocks(string response)
    {
        int i = 0;
        while ((i = (response ?? "").IndexOf(Stx, i)) >= 0)
        {
            int end = response!.IndexOf(Etx, i + 1);
            if (end < 0) yield break;
            yield return response[(i + 1)..end];
            i = end + 1;
        }
    }
}
