// SPDX-License-Identifier: MIT
using System.Text;
using Plakette.Core.Printing.Jobs;

namespace Plakette.Core.Devices.Status;

/// <summary>
/// Die Statusabfrage von ZPL (Spezifikation 0.3 §4.5) hinter <see cref="IPrinterStatusProtocol"/>: <c>~HS</c> (Host Status)
/// mit drei Paketen zwischen STX und ETX. Der Druckweg fragt ZPL-Drucker weiter wie in 0.2 über
/// <see cref="PrinterStatusQuery.QueryAsync(string, TimeSpan, CancellationToken)"/> ab (<c>~HS</c>, dann <c>~HQES</c>);
/// dieses Objekt beschreibt die Abfrage für Katalog, Simulatoren und Tests. Die Felder aus 0.3 (Rohtext, Fehlercode,
/// Befunde der Sprache) füllt ZPL nicht.
/// </summary>
public sealed class ZplStatusProtocol : IPrinterStatusProtocol
{
    /// <summary>Die eine Instanz.</summary>
    public static ZplStatusProtocol Instance { get; } = new();

    private static readonly byte[] s_request = "~HS\r\n"u8.ToArray();

    private ZplStatusProtocol()
    {
    }

    /// <inheritdoc/>
    public ReadOnlyMemory<byte> Request => s_request;

    /// <inheritdoc/>
    public TimeSpan MinInterval => TimeSpan.Zero;

    /// <inheritdoc/>
    /// <remarks>Fertig nach dem dritten ETX (0x03).</remarks>
    public int? ExpectedLength(ReadOnlySpan<byte> received)
    {
        int ends = 0;
        for (int i = 0; i < received.Length; i++)
        {
            if (received[i] != 0x03) continue;
            if (++ends == 3) return i + 1;
        }
        return null;
    }

    /// <inheritdoc/>
    public PrinterStatus Parse(ReadOnlySpan<byte> response)
    {
        string text = Encoding.ASCII.GetString(response);
        try
        {
            return PrinterStatus.ParseHostStatus(text);
        }
        catch (FormatException)
        {
            return PrinterStatus.Unreadable(text);
        }
    }
}
