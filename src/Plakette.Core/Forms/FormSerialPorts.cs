// SPDX-License-Identifier: MIT
using System.Diagnostics;
using System.Globalization;
using Plakette.Core.Devices.Serial;
using Plakette.Core.Model;
using Plakette.Core.Resources;

namespace Plakette.Core.Forms;

/// <summary>
/// Serielle Schnittstellen der Formulare (B16) über die Geräteschicht von B17 (<see cref="Devices.Serial.ISerialPorts"/>):
/// eine Umsetzung von System.IO.Ports für Waagen und Scanner der Variablen (B17), serielle Drucker und die Aktionen
/// „seriell senden/lesen“ sowie das Ereignis „serielle Daten“ der Formulare. Tests geben den Simulator von B17 hinein.
/// </summary>
public sealed class FormSerialPorts : ISerialPorts
{
    /// <summary>Höchstzahl der Bytes, die „Seriell lesen“ in einem Aufruf annimmt (SEC-021).</summary>
    public const int MaxReadBytes = 1024 * 1024;

    private readonly Devices.Serial.ISerialPorts _ports;

    /// <summary>Über die Schnittstellen des Systems.</summary>
    public FormSerialPorts() : this(SystemSerialPorts.Instance)
    {
    }

    /// <summary>Über eigene Schnittstellen (Tests: <see cref="SerialSimulator"/>).</summary>
    public FormSerialPorts(Devices.Serial.ISerialPorts ports)
    {
        ArgumentNullException.ThrowIfNull(ports);
        _ports = ports;
    }

    /// <summary>Die Einstellungen einer Schnittstelle des Formulars als Einstellungen der Geräteschicht.</summary>
    public static SerialPortSettings Settings(FormSerialPort port)
    {
        ArgumentNullException.ThrowIfNull(port);
        return new SerialPortSettings
        {
            PortName = port.Port.Trim(),
            BaudRate = port.BaudRate,
            DataBits = port.DataBits,
            Parity = port.Parity switch
            {
                "odd" => SerialParity.Odd,
                "even" => SerialParity.Even,
                "mark" => SerialParity.Mark,
                "space" => SerialParity.Space,
                _ => SerialParity.None,
            },
            StopBits = port.StopBits switch { "two" => SerialStopBits.Two, "onePointFive" => SerialStopBits.OnePointFive, _ => SerialStopBits.One },
            Handshake = port.Handshake switch
            {
                "xOnXOff" => SerialHandshake.XOnXOff,
                "requestToSend" => SerialHandshake.RequestToSend,
                "requestToSendXOnXOff" => SerialHandshake.RequestToSendXOnXOff,
                _ => SerialHandshake.None,
            },
        };
    }

    /// <inheritdoc/>
    /// <exception cref="IOException">Die Schnittstelle lässt sich nicht öffnen (übersetzte Meldung).</exception>
    public ISerialConnection Open(FormSerialPort settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ISerialChannel channel;
        try
        {
            channel = _ports.Open(Settings(settings));
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        {
            throw new IOException(string.Format(CultureInfo.CurrentCulture, FormStrings.Form_Ui_SerialOpenFailed, settings.Port, ex.GetType().Name), ex);
        }
        return new Connection(channel);
    }

    /// <summary>Eine geöffnete Schnittstelle: Lesen auf Abruf; wer <see cref="Received"/> abonniert, bekommt eine Leseschleife.</summary>
    private sealed class Connection(ISerialChannel channel) : ISerialConnection
    {
        private readonly CancellationTokenSource _stop = new();
        private readonly object _gate = new();
        private Action<byte[]>? _received;
        private Task? _loop;

        public event Action<byte[]>? Received
        {
            add
            {
                lock (_gate)
                {
                    _received += value;
                    _loop ??= Task.Run(ListenAsync);
                }
            }
            remove
            {
                lock (_gate) _received -= value;
            }
        }

        public void Write(byte[] data) => channel.WriteAsync(data, CancellationToken.None).GetAwaiter().GetResult();

        public byte[] Read(TimeSpan wait, CancellationToken ct)
        {
            using var buffer = new MemoryStream();
            var end = DateTime.UtcNow + wait;
            var chunk = new byte[4096];
            // SEC-021: höchstens MaxReadBytes, auch wenn das Gerät weiter sendet
            while (!ct.IsCancellationRequested && buffer.Length < MaxReadBytes)
            {
                var left = end - DateTime.UtcNow;
                if (left <= TimeSpan.Zero) break;
                int read = channel.ReadAsync(chunk, left, ct).GetAwaiter().GetResult();
                if (read > 0) buffer.Write(chunk, 0, read);
            }
            return buffer.ToArray();
        }

        private async Task ListenAsync()
        {
            var chunk = new byte[4096];
            while (!_stop.IsCancellationRequested)
            {
                try
                {
                    int read = await channel.ReadAsync(chunk, TimeSpan.FromMilliseconds(200), _stop.Token).ConfigureAwait(false);
                    if (read > 0) _received?.Invoke(chunk[..read]);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
                catch (Exception ex) when (ex is IOException or InvalidOperationException or TimeoutException or ObjectDisposedException)
                {
                    Trace.TraceWarning($"Plakette: serielle Daten nicht gelesen: {ex.GetType().Name}");
                    return;
                }
            }
        }

        public void Dispose()
        {
            _stop.Cancel();
            try { _loop?.Wait(TimeSpan.FromSeconds(1)); }
            catch (AggregateException) { /* Leseschleife endet mit dem Abbruch */ }
            channel.Dispose();
            _stop.Dispose();
        }
    }
}
