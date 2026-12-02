// SPDX-License-Identifier: MIT
using System.Runtime.Versioning;
using System.Text.Json.Nodes;
using Microsoft.Win32;
using Plakette.Core.Settings.Policies;

namespace Plakette.Services.Options;

/// <summary>
/// Wo Plakette Vorgaben und Richtlinien des Rechners liest (Kapitel 14 IC-346, IC-588/589, DF-584/585):
/// <list type="table">
/// <item><term>Programmordner</term><description><c>defaults.json</c> neben dem Programm (Verteiler, OEM) – alle Systeme.</description></item>
/// <item><term>Windows</term><description>Vorgaben: <c>%ProgramData%\Plakette\defaults.json</c>, dann die Registry
/// <c>HKLM\SOFTWARE\ICT-Baden\Plakette\Defaults</c> (setzt das MSI). Richtlinien: <c>HKLM\SOFTWARE\Policies\ICT-Baden\Plakette</c>
/// vor <c>HKCU\SOFTWARE\Policies\ICT-Baden\Plakette</c> (ADMX-Vorlagen in <c>packaging/policies</c>), dazu
/// <c>%ProgramData%\Plakette\policies.json</c>.</description></item>
/// <item><term>Linux</term><description><c>/etc/plakette/defaults.json</c>, <c>/etc/plakette/policies.json</c>.</description></item>
/// <item><term>macOS</term><description><c>/Library/Application Support/Plakette/defaults.json</c> und <c>policies.json</c>.</description></item>
/// </list>
/// Gelesen wird einmal beim Start. Die Dateien im Ordner des Rechners gelten nur, wenn nur Administratoren sie ändern
/// können (SEC-009, <see cref="MachineFileTrust"/>; das MSI legt <c>%ProgramData%\Plakette</c> so an); sonst werden sie
/// übergangen und als Problem gemeldet. Die Registry unter HKLM ist durch Windows geschützt; HKCU\SOFTWARE\Policies kann
/// nur ein Administrator bzw. die Gruppenrichtlinie schreiben.
/// </summary>
internal static class SystemSettings
{
    /// <summary>Registry-Schlüssel der Richtlinien (unter HKLM und HKCU).</summary>
    public const string PolicyKey = @"SOFTWARE\Policies\ICT-Baden\Plakette";

    /// <summary>Registry-Schlüssel der Vorgaben (HKLM; das MSI schreibt seine Eigenschaften hierher).</summary>
    public const string DefaultsKey = @"SOFTWARE\ICT-Baden\Plakette\Defaults";

    private static readonly Lazy<SettingsLayers> MachineLayers = new(() => SettingsLayers.Load(DefaultSources(), PolicySources()));

    /// <summary>Die Ebenen dieses Rechners (beim ersten Zugriff gelesen).</summary>
    public static SettingsLayers Layers => MachineLayers.Value;

    /// <summary>Der Ordner für Vorgaben und Richtlinien des ganzen Rechners.</summary>
    public static string MachineFolder =>
        OperatingSystem.IsWindows()
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData, Environment.SpecialFolderOption.DoNotVerify), "Plakette")
            : OperatingSystem.IsMacOS() ? "/Library/Application Support/Plakette" : "/etc/plakette";

    /// <summary>Quellen der Vorgaben in aufsteigendem Vorrang.</summary>
    public static IReadOnlyList<ISettingsSource> DefaultSources()
    {
        var sources = new List<ISettingsSource>
        {
            new JsonFileSettingsSource(Path.Combine(AppContext.BaseDirectory, "defaults.json")),
            new ProtectedFileSettingsSource(Path.Combine(MachineFolder, "defaults.json")),
        };
        if (OperatingSystem.IsWindows()) sources.Add(new RegistrySettingsSource(RegistryHive.LocalMachine, DefaultsKey));
        return sources;
    }

    /// <summary>Quellen der Richtlinien, die erste mit einem Wert gewinnt.</summary>
    public static IReadOnlyList<ISettingsSource> PolicySources()
    {
        var sources = new List<ISettingsSource>();
        if (OperatingSystem.IsWindows())
        {
            sources.Add(new RegistrySettingsSource(RegistryHive.LocalMachine, PolicyKey));
            sources.Add(new RegistrySettingsSource(RegistryHive.CurrentUser, PolicyKey));
        }
        sources.Add(new ProtectedFileSettingsSource(Path.Combine(MachineFolder, "policies.json")));
        return sources;
    }
}

/// <summary>Werte eines Registry-Schlüssels (64-Bit-Ansicht) als Einstellungen; Unterschlüssel werden nicht gelesen.</summary>
[SupportedOSPlatform("windows")]
internal sealed class RegistrySettingsSource(RegistryHive hive, string subKey) : ISettingsSource
{
    /// <inheritdoc/>
    public string Name { get; } = (hive == RegistryHive.LocalMachine ? "HKLM\\" : "HKCU\\") + subKey;

    /// <inheritdoc/>
    public JsonObject? Read(out string? problem)
    {
        problem = null;
        try
        {
            using var root = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);
            using var key = root.OpenSubKey(subKey, writable: false);
            if (key is null) return null;
            var values = new List<KeyValuePair<string, object?>>();
            foreach (var name in key.GetValueNames())
            {
                if (name.Length == 0) continue; // Standardwert ohne Namen
                values.Add(new(name, key.GetValue(name)));
            }
            return values.Count == 0 ? null : RawSettingValues.ToJson(values);
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            problem = string.Format(Core.Resources.OptionsStrings.Options_Policy_ReadError, Name, ex.GetType().Name);
            return null;
        }
    }
}
