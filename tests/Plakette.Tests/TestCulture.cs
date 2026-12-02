// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Runtime.CompilerServices;

namespace Plakette.Tests;

/// <summary>
/// Die Tests prüfen die deutschen Texte (*.de.resx) und deutsche Zahlen- und Datumsformate – unabhängig davon, in
/// welcher Sprache der Rechner läuft. Tests für andere Sprachen setzen die Kultur selbst.
/// </summary>
internal static class TestCulture
{
    public static readonly CultureInfo German = CultureInfo.GetCultureInfo("de-DE");

    [ModuleInitializer]
    internal static void UseGerman()
    {
        CultureInfo.DefaultThreadCurrentCulture = German;
        CultureInfo.DefaultThreadCurrentUICulture = German;
        CultureInfo.CurrentCulture = German;
        CultureInfo.CurrentUICulture = German;
        // Plakette als eigener Prozess erbt die Variable und spricht dann ebenfalls Deutsch
        Environment.SetEnvironmentVariable(Plakette.Core.Localization.UiLanguage.EnvironmentVariable, "de");
    }
}
