// SPDX-License-Identifier: MIT
using Avalonia.Controls;
using Plakette.Core.Devices.Serial;
using Plakette.Core.Forms;
using Plakette.Core.Model;
using Plakette.Tests.Forms;
using Plakette.Tests.Ui;
using Plakette.UI.Forms;

namespace Plakette.Tests.Security;

/// <summary>SEC-021: Serielle Schnittstellen des Formulars nur nach der Richtlinie „Geräte“, Puffer begrenzt.</summary>
public sealed class FormSerialPolicyTests
{
    [Fact]
    public void Richtlinie_Geraete_verbieten_oeffnet_keine_Schnittstelle_beim_Start()
    {
        UiSession.Run(async () =>
        {
            var serial = new TestSerial();
            var document = FormTest.Document();
            document.Forms.Add(new FormDefinition
            {
                Id = "f",
                SerialPorts = [new FormSerialPort { Port = "COM7", Variable = "Ergebnis", InitData = "^XA^JUF^XZ" }],
            });
            var policy = FormActionPolicy.AllowAll with { Devices = FormActionPermission.Deny };
            var view = new FormView(null, new FormServices { Printing = new TestPrinting(), Serial = serial }, policy);
            var window = new Window { Content = view };
            window.Show();
            try
            {
                await view.OpenAsync(document, null, "f", null);
                Assert.Empty(serial.Opened);
                Assert.Empty(serial.Written);
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void Seriell_lesen_nimmt_hoechstens_die_Grenze_an()
    {
        var flood = new string('x', 3 * FormSerialPorts.MaxReadBytes);
        var simulator = new SerialSimulator(sent => sent.Length > 0 ? flood : null, "COM9");
        using var connection = new FormSerialPorts(simulator).Open(new FormSerialPort { Port = "COM9" });
        connection.Write("?"u8.ToArray());
        var data = connection.Read(TimeSpan.FromSeconds(5), CancellationToken.None);
        Assert.InRange(data.Length, 1, FormSerialPorts.MaxReadBytes + 4096);
        Assert.Equal('x', (char)data[0]);
    }
}
