// SPDX-License-Identifier: MIT
using Plakette.Core.Devices;
using Plakette.Core.Settings;

namespace Plakette.UI.Devices;

/// <summary>B17: Die Einstellungen der Druckwege für den Druckdienst (Sperr- und Erlaubnisliste, auch aus Richtlinien).</summary>
internal static class DeviceSettings
{
    /// <summary>Sperr- und Erlaubnisliste aus <paramref name="settings"/>.</summary>
    public static PrinterRestrictions Restrictions(PlaketteSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return new PrinterRestrictions(settings.AllowedPrinters ?? [], settings.BlockedPrinters ?? []);
    }
}
