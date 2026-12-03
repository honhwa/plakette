// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Text.RegularExpressions;
using Plakette.Core.Model;
using Plakette.Core.Platform;
using Plakette.Core.Printing;
using Plakette.Core.Printing.Languages;
using Plakette.Core.Resources;

namespace Plakette.Core.Devices;

/// <summary>Was ein Drucker über das geladene Material gemeldet hat (Einrichtung durch die KI).</summary>
/// <param name="Queried">Wurde der Drucker gefragt? false = er kann sein Material nicht melden (Grund in <see cref="Reason"/>).</param>
/// <param name="Media">Das gemeldete Material (Quelle <see cref="LoadedMediaSource.Printer"/>); null = keine lesbare Antwort.</param>
/// <param name="WidthReported">Meldet der Drucker die Breite des Materials selbst (P-touch: Band)? Bei ZPL nicht – dort nur die Druckbreite.</param>
/// <param name="PrintWidthMm">Eingestellte Druckbreite in mm (ZPL <c>^HH</c> „PRINT WIDTH“); null = unbekannt.</param>
/// <param name="Details">Die Antwort als Text in der Sprache der Oberfläche (Band, Farben, Zustand); leer = keine.</param>
/// <param name="Reason">Warum nicht gefragt bzw. nichts gelesen wurde (übersetzt); null = gelesen.</param>
public sealed record MediaReport(bool Queried, LoadedMedia? Media, bool WidthReported, double? PrintWidthMm, IReadOnlyList<string> Details, string? Reason)
{
    /// <summary>Nicht gefragt, mit Grund.</summary>
    public static MediaReport NotQueried(string reason) => new(false, null, false, null, [], reason);
}

/// <summary>Was ZPL über das Material meldet (<c>~HS</c> und <c>^HH</c>).</summary>
/// <param name="Media">Art laut „MEDIA TYPE“ bzw. „SENSOR TYPE“; null = unbekannt.</param>
/// <param name="Method">Verfahren laut „PRINT METHOD“ bzw. <c>~HS</c>; null = unbekannt.</param>
/// <param name="PrintWidthDots">„PRINT WIDTH“ in Punkten; null = unbekannt.</param>
/// <param name="LabelLengthDots">„LABEL LENGTH“ bzw. <c>~HS</c> in Punkten; null = unbekannt.</param>
public sealed record ZplMediaInfo(MediaType? Media, PrintMethod? Method, int? PrintWidthDots, int? LabelLengthDots);

/// <summary>
/// Einrichtung durch die KI: fragt einen eingerichteten Drucker nach dem geladenen Material, wo er es meldet – Brother
/// P-touch über USB (<c>ESC i S</c>, Band und Bandart, über <see cref="BrotherPtUsb.QueryAsync(PrinterDefinition, IPlatform, CancellationToken)"/>)
/// und ZPL im Netz (<c>~HS</c> und <c>^HH</c>: Materialart, Etikettlänge, Druckbreite, Verfahren). Alle anderen Drucker
/// bekommen nichts (Grund in <see cref="MediaReport.Reason"/>): ihre Sprachen melden das Material nicht, nachfragen.
/// Es wird nur gelesen, nie gedruckt; ZPL geht nur an Drucker der Sprache ZPL mit einem Profil, das die Abfrage erlaubt.
/// </summary>
public static partial class MediaQuery
{
    /// <summary>Fragt <paramref name="printer"/> ab.</summary>
    /// <exception cref="IOException">Drucker nicht erreichbar, Gerät belegt oder keine Antwort (übersetzte Meldung).</exception>
    public static async Task<MediaReport> QueryAsync(PrinterDefinition printer, IPlatform platform, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(printer);
        ArgumentNullException.ThrowIfNull(platform);
        // Brother P-touch an einer Warteschlange: direkt über USB (wie „Drucker abfragen“ auf der Druckerkarte)
        if (BrotherPtUsb.Enabled(printer) && platform.Printers is Usb.IUsbPrinterAccess)
        {
            var report = await BrotherPtUsb.QueryAsync(printer, platform, ct).ConfigureAwait(false);
            var tape = report.TapeMm;
            var media = tape is null ? null : LoadedMedia.Normalize(new LoadedMedia
            {
                WidthMm = tape,
                Media = MediaType.Continuous,
                Name = report.Status.TapeName + ", " + report.Status.MediaTypeName,
                Source = LoadedMediaSource.Printer,
            });
            return new MediaReport(true, media, media is not null, null, report.Text.Split(Environment.NewLine), null);
        }
        if (AsksZplHost(printer))
        {
            var status = PrinterQuery.ParseStatus(await PrinterQuery.ExchangeAsync(printer, "~HS", text => text.Count(c => c == '\u0003') >= 3, ct).ConfigureAwait(false));
            var configuration = await PrinterQuery.ExchangeAsync(printer, "^XA^HH^XZ", text => text.Contains('\u0003', StringComparison.Ordinal), ct).ConfigureAwait(false);
            var info = Merge(ParseConfiguration(configuration), status);
            if (info is null) return new MediaReport(true, null, false, null, [], string.Format(CultureInfo.CurrentCulture, DeviceStrings.Device_Media_NoAnswer, printer.Name));
            double Mm(int dots) => dots * 25.4 / Math.Max(printer.Dpi, 1);
            var media = LoadedMedia.Normalize(new LoadedMedia
            {
                Media = info.Media,
                Method = info.Method,
                LengthMm = info.LabelLengthDots is { } length && info.Media != MediaType.Continuous ? Mm(length) : null,
                Source = LoadedMediaSource.Printer,
            });
            double? printWidth = info.PrintWidthDots is { } width ? LoadedMedia.Size(Mm(width)) : null;
            var details = new List<string>();
            if (media is not null) details.Add(media.Describe());
            if (printWidth is { } pw) details.Add(string.Format(CultureInfo.CurrentCulture, DeviceStrings.Device_Media_PrintWidth, pw.ToString("0.#", CultureInfo.CurrentCulture)));
            return new MediaReport(true, media, false, printWidth, details, media is null ? string.Format(CultureInfo.CurrentCulture, DeviceStrings.Device_Media_NoAnswer, printer.Name) : null);
        }
        return MediaReport.NotQueried(string.Format(CultureInfo.CurrentCulture, DeviceStrings.Device_Media_NotReported, printer.Name));
    }

    /// <summary>Kann <paramref name="printer"/> sein Material melden (ohne zu fragen)?</summary>
    public static bool CanReport(PrinterDefinition printer, IPlatform platform)
    {
        ArgumentNullException.ThrowIfNull(printer);
        ArgumentNullException.ThrowIfNull(platform);
        return BrotherPtUsb.Enabled(printer) && platform.Printers is Usb.IUsbPrinterAccess
            || AsksZplHost(printer);
    }

    /// <summary>
    /// Ein Netzwerkdrucker, dessen Sprache laut Katalog den Hoststatus von ZPL spricht (<c>~HS</c>, <c>^HH</c>) und der
    /// abgefragt werden darf (Profil, TLS, Sprache; <see cref="PrinterQuery.StatusRefusal"/>).
    /// </summary>
    private static bool AsksZplHost(PrinterDefinition printer) =>
        printer.Kind == PrinterKind.Network && PrinterLanguageCatalog.Find(printer.Language)?.Status is Status.ZplStatusProtocol
        && PrinterQuery.StatusRefusal(printer) is null;

    /// <summary>Die Angaben aus <c>^HH</c>, ergänzt um <c>~HS</c> (Länge und Verfahren, wo <c>^HH</c> sie nicht nennt); null = nichts.</summary>
    internal static ZplMediaInfo? Merge(ZplMediaInfo? configuration, ZplStatus? status)
    {
        if (configuration is null && status is null) return null;
        var c = configuration ?? new ZplMediaInfo(null, null, null, null);
        return c with
        {
            Method = c.Method ?? (status is null ? null : status.ThermalTransfer ? PrintMethod.ThermalTransfer : PrintMethod.DirectThermal),
            LabelLengthDots = c.LabelLengthDots ?? (status is { LabelLengthDots: > 0 } s ? s.LabelLengthDots : null),
        };
    }

    /// <summary>
    /// Liest die Antwort auf <c>^HH</c> (ZPL II Programming Guide, „^HH – Configuration Label Return“): je Zeile ein Wert,
    /// Punkte, dann der Name der Einstellung, z. B. „GAP/NOTCH...... MEDIA TYPE“, „832 8/MM FULL.. PRINT WIDTH“,
    /// „1215........... LABEL LENGTH“, „THERMAL-TRANS.. PRINT METHOD“. Unbekannte Zeilen werden übergangen; null = keine
    /// der gesuchten Zeilen.
    /// </summary>
    public static ZplMediaInfo? ParseConfiguration(string? response)
    {
        MediaType? media = null;
        PrintMethod? method = null;
        int? width = null, length = null;
        bool any = false;
        foreach (var raw in (response ?? "").Split('\n'))
        {
            var match = ConfigurationLine().Match(raw.Trim('\r', '\u0002', '\u0003', ' ', '\t'));
            if (!match.Success) continue;
            string value = match.Groups["value"].Value.Trim().ToUpperInvariant();
            switch (match.Groups["name"].Value.Trim().ToUpperInvariant())
            {
                case "MEDIA TYPE":
                    media = value.StartsWith("CONTINUOUS", StringComparison.Ordinal) ? MediaType.Continuous
                        : value.StartsWith("MARK", StringComparison.Ordinal) ? MediaType.BlackMark
                        : value.StartsWith("GAP", StringComparison.Ordinal) || value.StartsWith("NON-CONT", StringComparison.Ordinal) ? MediaType.Gap
                        : media;
                    any = true;
                    break;
                case "PRINT METHOD":
                    method = value.StartsWith("THERMAL-TRANS", StringComparison.Ordinal) || value.StartsWith("THERMAL TRANS", StringComparison.Ordinal) ? PrintMethod.ThermalTransfer
                        : value.StartsWith("DIRECT", StringComparison.Ordinal) ? PrintMethod.DirectThermal
                        : method;
                    any = true;
                    break;
                case "PRINT WIDTH":
                    width = LeadingNumber(value) ?? width;
                    any = true;
                    break;
                case "LABEL LENGTH":
                    length = LeadingNumber(value) ?? length;
                    any = true;
                    break;
            }
        }
        return any ? new ZplMediaInfo(media, method, width, length) : null;
    }

    private static int? LeadingNumber(string text)
    {
        var match = Number().Match(text);
        return match.Success && int.TryParse(match.Value, NumberStyles.None, CultureInfo.InvariantCulture, out int n) && n > 0 ? n : null;
    }

    [GeneratedRegex(@"^(?<value>.*?\S)\s*\.{2,}\s*(?<name>[A-Z][A-Z0-9 /\-]*?)\s*$", RegexOptions.CultureInvariant)]
    private static partial Regex ConfigurationLine();

    [GeneratedRegex(@"^\d{1,6}", RegexOptions.CultureInvariant)]
    private static partial Regex Number();
}
