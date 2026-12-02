// SPDX-License-Identifier: MIT
using Plakette.Core.Printing.Jobs;

namespace Plakette.Core.Devices.Status;

/// <summary>
/// Statusabfrage einer Druckersprache (Spezifikation 0.3 §4.5): eine Anfrage über TCP, eine Antwort fester oder erkennbarer
/// Länge, daraus ein <see cref="PrinterStatus"/>. Jede Sprache mit Statusabfrage trägt ihr Protokoll in ihre
/// <c>PrinterLanguageInfo.Status</c> ein; null dort = keine Abfrage.
/// </summary>
public interface IPrinterStatusProtocol
{
    /// <summary>Die Bytes der Anfrage (ZPL <c>~HS</c>, JScript <c>ESC s</c>).</summary>
    ReadOnlyMemory<byte> Request { get; }

    /// <summary>Kleinster Abstand zweier Abfragen an denselben Drucker (JScript 0,5 s); <see cref="TimeSpan.Zero"/> = keiner.</summary>
    TimeSpan MinInterval { get; }

    /// <summary>
    /// Wie lang die Antwort wird, nach dem, was schon da ist: null = weiter lesen; eine Zahl = fertig, sobald so viele
    /// Bytes empfangen sind.
    /// </summary>
    int? ExpectedLength(ReadOnlySpan<byte> received);

    /// <summary>Die Antwort als Zustand. Wirft nie; Unlesbares ergibt <see cref="PrinterStatus.Unreadable(string)"/>.</summary>
    PrinterStatus Parse(ReadOnlySpan<byte> response);
}
