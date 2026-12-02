// SPDX-License-Identifier: MIT
using System.Globalization;
using Plakette.Core.Printing;
using Plakette.Core.Resources;

namespace Plakette.Core.Devices;

// Zusammenführung B10/B14/B17: Prüfen, ob ein abgelegtes Format im Drucker liegt (store --verify, IC-564)
public static partial class PrinterQuery
{
    /// <summary>
    /// Liegt die Datei <paramref name="path"/> (z. B. <c>E:VERSAND.ZPL</c>) im Verzeichnis des Netzwerkdruckers? Fragt das
    /// Laufwerk mit <c>^HW</c> ab; ändert nichts am Drucker.
    /// </summary>
    /// <exception cref="IOException">Kein Netzwerkdrucker bzw. nicht erreichbar (übersetzte Meldung).</exception>
    public static async Task<bool> HasFileAsync(PrinterDefinition printer, string path, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(printer);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (printer.Kind != PrinterKind.Network) throw new IOException(string.Format(CultureInfo.CurrentCulture, DeviceStrings.Device_Query_NetworkOnly, printer.Name));
        string file = path.Trim().ToUpperInvariant();
        string drive = file.Length > 1 && file[1] == ':' ? file[..2] : "E:";
        var listing = await ExchangeAsync(printer, "^XA^HW" + drive + "*.*^XZ", text => text.Contains("bytes free", StringComparison.OrdinalIgnoreCase), ct).ConfigureAwait(false);
        return ListsFile(listing, file);
    }

    /// <summary>Nennt die Antwort auf <c>^HW</c> die Datei (Einträge „*E:NAME.ZPL  Größe“)?</summary>
    public static bool ListsFile(string response, string path) =>
        (response ?? "").Split('\n').Any(line => line.TrimStart().TrimStart('*').TrimStart().StartsWith(path.Trim(), StringComparison.OrdinalIgnoreCase));
}
