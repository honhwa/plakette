// SPDX-License-Identifier: MIT
using System.Text;
using Plakette.Core.Devices.Serial;
using Plakette.Core.Forms;
using Plakette.Core.Model;

namespace Plakette.Tests.Forms;

/// <summary>
/// Zusammenführung B16/B17: Die seriellen Schnittstellen der Formulare laufen über die Geräteschicht von B17 (eine
/// Umsetzung von System.IO.Ports, im Test der Simulator).
/// </summary>
public sealed class FormSerialPortsTests
{
    [Fact]
    public void Einstellungen_des_Formulars_werden_zu_Einstellungen_der_Geraeteschicht()
    {
        var settings = FormSerialPorts.Settings(new FormSerialPort { Port = " COM3 ", BaudRate = 4800, DataBits = 7, Parity = "even", StopBits = "two", Handshake = "xOnXOff" });

        Assert.Equal("COM3", settings.PortName);
        Assert.Equal(4800, settings.BaudRate);
        Assert.Equal(7, settings.DataBits);
        Assert.Equal(SerialParity.Even, settings.Parity);
        Assert.Equal(SerialStopBits.Two, settings.StopBits);
        Assert.Equal(SerialHandshake.XOnXOff, settings.Handshake);
        Assert.Equal(SerialParity.None, FormSerialPorts.Settings(new FormSerialPort { Port = "x", Parity = "unbekannt" }).Parity);
    }

    [Fact]
    public void Senden_und_Lesen_ueber_den_Simulator_von_B17()
    {
        var simulator = new SerialSimulator(sent => sent.EndsWith("W\r", StringComparison.Ordinal) ? "ST,+0012.5kg\r" : null, "COM9");
        var ports = new FormSerialPorts(simulator);

        using var connection = ports.Open(new FormSerialPort { Port = "COM9", BaudRate = 9600 });
        connection.Write("W\r"u8.ToArray());
        var answer = Encoding.ASCII.GetString(connection.Read(TimeSpan.FromMilliseconds(300), CancellationToken.None));

        Assert.Equal("W\r", simulator.Written.ToString());
        Assert.Equal("ST,+0012.5kg\r", answer);
        Assert.Equal(9600, simulator.LastSettings!.BaudRate);
        Assert.Throws<IOException>(() => ports.Open(new FormSerialPort { Port = "COM1" }));
    }

    [Fact]
    public async Task Ereignis_serielle_Daten_kommt_aus_der_Leseschleife()
    {
        var simulator = new SerialSimulator(sent => sent.Length == 0 ? "1234\r" : null, "COM9");
        var received = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);

        using (var connection = new FormSerialPorts(simulator).Open(new FormSerialPort { Port = "COM9" }))
        {
            connection.Received += data => received.TrySetResult(Encoding.ASCII.GetString(data));
            Assert.Equal("1234\r", await received.Task.WaitAsync(TimeSpan.FromSeconds(10)));
        }
    }
}
