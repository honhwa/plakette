// SPDX-License-Identifier: MIT
using System.Runtime.CompilerServices;

namespace Plakette.Tests.TestSupport;

/// <summary>
/// Spezifikation 0.3 §7 C17 Nr. 5: Kein Test öffnet je ein echtes USB-Gerät. Am Rechner kann ein echter P-touch hängen; die
/// Windows-Anbindung verweigert deshalb in der ganzen Testbibliothek das Öffnen (Aufzählen bleibt erlaubt). Tests des
/// direkten Wegs laufen über ein Test-Doppel (<c>FakeUsbPrinter</c>).
/// </summary>
internal static class NoRealUsbDevices
{
    [ModuleInitializer]
    internal static void Block()
    {
#if PLAKETTE_WINDOWS
        Plakette.Platform.Windows.WindowsUsbPrinters.OpenBlocked = true;
#endif
    }
}
