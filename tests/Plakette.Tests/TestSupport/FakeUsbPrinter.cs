// SPDX-License-Identifier: MIT
using Plakette.Core.Devices.Usb;
using Plakette.Core.Platform;

namespace Plakette.Tests.TestSupport;

/// <summary>Was das Test-Doppel nach einer Seite meldet.</summary>
internal enum FakePageReply
{
    /// <summary>Phasenwechsel „Druckt“, „Printing completed“, Phasenwechsel „Wartet auf Daten“ (Handbuch §5.1).</summary>
    Completed,
    /// <summary>Phasenwechsel „Druckt“, dann „Error occurred“ mit den Fehlerbits aus <see cref="FakeUsbPrinter.PageError1"/>/<see cref="FakeUsbPrinter.PageError2"/> (§5.2).</summary>
    Error,
    /// <summary>Gar nichts (z. B. Statusmeldungen am Drucker aus).</summary>
    Silent,
}

/// <summary>
/// Spezifikation 0.3 §7 C17 Nr. 4: Test-Doppel eines Brother PT-P710BT am USB. Beantwortet <c>ESC i S</c> mit einer
/// 32-Byte-Statusmeldung nach Handbuch §4 (Werte von Hand gesetzt) und meldet nach jeder Seite (Daten enden mit
/// <c>0Ch</c>/<c>1Ah</c>) Phasenwechsel und „Printing completed“ wie im Ablauf §5.1 – oder einen Fehler bzw. nichts. Merkt
/// alle geschriebenen Bytes und ob eine Seite kam, bevor die Meldung der vorigen gelesen war.
/// </summary>
internal sealed class FakeUsbPrinter
{
    private readonly Queue<byte> _out = new();
    private readonly Lock _gate = new();
    private long _read, _completedAt;

    /// <summary>Bandbreite in mm (Byte 10).</summary>
    public int WidthMm { get; set; } = 12;

    /// <summary>Bandart (Byte 11): 01h laminiert.</summary>
    public byte MediaType { get; set; } = 0x01;

    /// <summary>Fehlerinformation 1 und 2 der Antwort auf <c>ESC i S</c>.</summary>
    public byte Error1 { get; set; }

    /// <inheritdoc cref="Error1"/>
    public byte Error2 { get; set; }

    /// <summary>Band- und Schriftfarbe (Bytes 24, 25): weiß auf schwarz.</summary>
    public byte TapeColor { get; set; } = 0x01;

    /// <inheritdoc cref="TapeColor"/>
    public byte TextColor { get; set; } = 0x08;

    /// <summary>Antwortet der Drucker auf <c>ESC i S</c>?</summary>
    public bool Answers { get; set; } = true;

    /// <summary>Statt einer Antwort diese Bytes (unlesbare Antwort).</summary>
    public byte[]? Garbage { get; set; }

    /// <summary>Meldung nach jeder Seite.</summary>
    public FakePageReply PageReply { get; set; } = FakePageReply.Completed;

    /// <summary>Fehlerbits der Meldung „Error occurred“.</summary>
    public byte PageError1 { get; set; }

    /// <inheritdoc cref="PageError1"/>
    public byte PageError2 { get; set; }

    /// <summary>Wird nach jeder Seite mit ihrer Nummer (ab 1) aufgerufen.</summary>
    public Action<int>? AfterPage { get; set; }

    /// <summary>Wird vor dem Schreiben jeder Seite mit ihrer Nummer (ab 1) aufgerufen; ein Abbruch darin bricht das Schreiben ab.</summary>
    public Action<int>? BeforePage { get; set; }

    /// <summary>Alle geschriebenen Bytes.</summary>
    public List<byte> Written { get; } = [];

    /// <summary>Statusabfragen, Seiten und Rücksetzungen (Invalidate + Initialize ohne weitere Befehle).</summary>
    public int Requests { get; private set; }

    /// <inheritdoc cref="Requests"/>
    public int Pages { get; private set; }

    /// <inheritdoc cref="Requests"/>
    public int Resets { get; private set; }

    /// <summary>Kam eine Seite, bevor „Printing completed“ der vorigen gelesen war (Handbuch §1 (3), Hinweis)?</summary>
    public bool WroteBeforeCompletionRead { get; private set; }

    /// <summary>Offene Verbindungen.</summary>
    public int OpenConnections { get; private set; }

    /// <summary>Eine neue Verbindung.</summary>
    public IUsbPrinterConnection Connect()
    {
        OpenConnections++;
        return new Connection(this);
    }

    /// <summary>Eine Statusmeldung nach Handbuch §4 (Kopf 80h 20h „B“ „0“, Länge 32).</summary>
    public static byte[] Status(byte type, int widthMm = 12, byte media = 0x01, byte error1 = 0, byte error2 = 0, byte tapeColor = 0x01,
        byte textColor = 0x08, byte phaseType = 0, byte notification = 0)
    {
        var status = new byte[32];
        status[0] = 0x80;
        status[1] = 0x20;
        status[2] = (byte)'B';
        status[3] = (byte)'0';
        status[5] = (byte)'0';
        status[8] = error1;
        status[9] = error2;
        status[10] = (byte)widthMm;
        status[11] = media;
        status[18] = type;
        status[19] = phaseType;
        status[22] = notification;
        status[24] = tapeColor;
        status[25] = textColor;
        return status;
    }

    private void OnWrite(ReadOnlySpan<byte> data)
    {
        lock (_gate)
        {
            Written.AddRange(data);
            bool reset = data.Length == 102 && data[100] == 0x1B && data[101] == 0x40 && !data[..100].ContainsAnyExcept((byte)0);
            if (data.Length >= 3 && data[^3] == 0x1B && data[^2] == 0x69 && data[^1] == 0x53)
            {
                Requests++;
                if (Garbage is not null) Enqueue(Garbage);
                else if (Answers) Enqueue(Status(0x00, WidthMm, MediaType, Error1, Error2, TapeColor, TextColor));
                return;
            }
            if (reset)
            {
                Resets++;
                return;
            }
            if (data.Length == 0 || data[^1] is not (0x0C or 0x1A)) return;
            if (_read < _completedAt) WroteBeforeCompletionRead = true;
            Pages++;
            switch (PageReply)
            {
                case FakePageReply.Completed:
                    Enqueue(Status(0x06, WidthMm, MediaType, phaseType: 1));
                    Enqueue(Status(0x01, WidthMm, MediaType, phaseType: 1));
                    _completedAt = _read + _out.Count;
                    Enqueue(Status(0x06, WidthMm, MediaType));
                    break;
                case FakePageReply.Error:
                    Enqueue(Status(0x06, WidthMm, MediaType, phaseType: 1));
                    Enqueue(Status(0x02, WidthMm, MediaType, PageError1, PageError2, phaseType: 1));
                    break;
            }
        }
        AfterPage?.Invoke(Pages);
    }

    private void Enqueue(byte[] bytes)
    {
        foreach (var b in bytes) _out.Enqueue(b);
    }

    private int OnRead(Span<byte> buffer)
    {
        lock (_gate)
        {
            int n = 0;
            while (n < buffer.Length && _out.Count > 0) buffer[n++] = _out.Dequeue();
            _read += n;
            return n;
        }
    }

    private sealed class Connection(FakeUsbPrinter printer) : IUsbPrinterConnection
    {
        public Task WriteAsync(ReadOnlyMemory<byte> data, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            // Abbruch während des Schreibens einer Seite (wie CancelIoEx mitten in WriteFile)
            if (data.Length > 0 && data.Span[^1] is 0x0C or 0x1A) printer.BeforePage?.Invoke(printer.Pages + 1);
            ct.ThrowIfCancellationRequested();
            printer.OnWrite(data.Span);
            return Task.CompletedTask;
        }

        public Task<int> ReadAsync(Memory<byte> buffer, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            return Task.FromResult(printer.OnRead(buffer.Span));
        }

        public void Dispose() => printer.OpenConnections--;
    }
}

/// <summary>
/// Test-Plattform mit Warteschlangen und direktem USB-Zugang (Spezifikation 0.3 §7 C17): die Warteschlange
/// „Brother PT-P710BT“ hängt an „USB001“, dort steckt ein <see cref="FakeUsbPrinter"/>. Zählt, was über die Warteschlange
/// ginge (darf beim direkten Weg nie passieren).
/// </summary>
internal sealed class FakeUsbPlatform : IPlatform, IPrinterProvider, IUsbPrinterAccess
{
    /// <summary>Pfad der Schnittstelle des Test-Doppels (Form wie unter Windows).</summary>
    public const string DevicePath = @"\\?\usb#vid_04f9&pid_20af#000test0000#{28d78fad-5a12-11d1-ae5b-0000f803a8c2}";

    /// <inheritdoc/>
    public string Name => "Test";

    /// <inheritdoc/>
    public IPrinterProvider Printers => this;

    /// <inheritdoc/>
    public bool IsSupported => true;

    /// <inheritdoc/>
    public string? UnsupportedReason => null;

    /// <inheritdoc/>
    public string? DefaultPrinterName => null;

    /// <summary>Anschluss je Warteschlange.</summary>
    public Dictionary<string, string> Ports { get; } = new(StringComparer.OrdinalIgnoreCase) { ["Brother PT-P710BT"] = "USB001" };

    /// <summary>Die USB-Drucker.</summary>
    public List<UsbPrinterDevice> Devices { get; } = [new(DevicePath, 0x04F9, 0x20AF, "USB001", "PT-P710BT")];

    /// <summary>Das Gerät hinter jeder Verbindung.</summary>
    public FakeUsbPrinter Printer { get; } = new();

    /// <summary>Fehler beim Öffnen (z. B. belegt); null = öffnet.</summary>
    public IOException? OpenFailure { get; set; }

    /// <summary>Geöffnete Geräte.</summary>
    public List<UsbPrinterDevice> Opened { get; } = [];

    /// <summary>Aufträge über die Warteschlange.</summary>
    public int RawCalls { get; private set; }

    /// <inheritdoc/>
    public IReadOnlyList<SystemPrinter> List() => [.. Ports.Keys.Select(q => new SystemPrinter(q, false, "Brother PT-P710BT"))];

    /// <inheritdoc/>
    public Task SendRawAsync(string queueName, byte[] data, string jobName, CancellationToken ct)
    {
        RawCalls++;
        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public IReadOnlyList<UsbPrinterDevice> ListUsbPrinters() => Devices;

    /// <inheritdoc/>
    public string? QueuePort(string queueName) => Ports.GetValueOrDefault(queueName);

    /// <inheritdoc/>
    public IUsbPrinterConnection OpenUsbPrinter(UsbPrinterDevice device)
    {
        if (OpenFailure is not null) throw OpenFailure;
        Opened.Add(device);
        return Printer.Connect();
    }
}
