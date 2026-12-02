// SPDX-License-Identifier: MIT
using Plakette.Core.Data;
using Plakette.Core.Extensibility;
using Plakette.Core.Settings;
using Plakette.Core.Settings.Policies;
using Plakette.Services.Options;

namespace Plakette.Ai;

/// <summary>
/// Womit der MCP-Server arbeitet: Einstellungen und Richtlinien (bei <b>jedem</b> Aufruf neu gelesen, §6.4), Uhr,
/// Umgebungsvariablen, geschützte Ablage, Module, Ordner des Aktivitätsprotokolls und die Live-Verbindung. Der Server im
/// Prozess nimmt die echten Werte; Tests setzen eigene (Einstellungen im Temp-Ordner, eigene Richtlinien, eigenes
/// Testpasswort in einer Ablage im Speicher).
/// </summary>
internal sealed class McpEnvironment
{
    /// <summary>
    /// Umgebungsvariable mit dem Ordner des Aktivitätsprotokolls (absolut); ohne sie der Datenordner von Plakette. Für
    /// getrennte Protokolle je Projekt und für Tests, die nicht in den Datenordner des Benutzers schreiben sollen.
    /// </summary>
    public const string LogFolderVariable = "PLAKETTE_MCP_LOG_FOLDER";

    /// <summary>Pfad der <c>einstellungen.json</c>; null = der Standardpfad des Benutzers. Wird nur gelesen.</summary>
    public string? SettingsPath { get; init; }

    /// <summary>Vorgaben und Richtlinien; Standard: die des Rechners, bei jedem Aufruf neu gelesen.</summary>
    public Func<SettingsLayers> Layers { get; init; } = () => SettingsLayers.Load(SystemSettings.DefaultSources(), SystemSettings.PolicySources());

    /// <summary>Uhr für Daten (Datum/Uhrzeit-Variablen) und Protokoll.</summary>
    public IClock Clock { get; init; } = SystemClock.Instance;

    /// <summary>Umgebungsvariablen (<c>CLAUDE_PROJECT_DIR</c>, <c>PLAKETTE_NLBL_PASSWORD</c> …).</summary>
    public Func<string, string?> Environment { get; init; } = System.Environment.GetEnvironmentVariable;

    /// <summary>Gemerkte geheime Werte (geschützte Ablage).</summary>
    public Func<ISecretSource> Secrets { get; init; } = () => Core.Settings.Secrets.PlaketteSecrets.Current;

    /// <summary>Import- und Export-Module.</summary>
    public Func<ModuleCatalog> Modules { get; init; } = () => PlaketteModules.Current;

    /// <summary>Ordner des Aktivitätsprotokolls (<c>ki-protokoll.jsonl</c>).</summary>
    public string LogFolder { get; init; } = DefaultLogFolder(System.Environment.GetEnvironmentVariable);

    /// <summary>Größe, ab der das Aktivitätsprotokoll rotiert (Tests kleiner).</summary>
    public long LogRotateBytes { get; init; } = AiActivityLog.RotateBytes;

    /// <summary>Das aktive Etikett der laufenden App (C10); ohne Verbindung <see cref="NoLiveDocuments"/>.</summary>
    public ILiveDocuments Live { get; init; } = NoLiveDocuments.Instance;

    /// <summary>Zufall für die Kennungen der Dokumente (Tests fest); null = kryptographischer Zufall.</summary>
    public Func<int, byte[]>? Random { get; init; }

    /// <summary>Datei der globalen Variablen; null = der Standard.</summary>
    public string? GlobalVariablesPath { get; init; }

    /// <summary>Der Ordner des Protokolls: <see cref="LogFolderVariable"/>, wenn absolut, sonst der Datenordner.</summary>
    internal static string DefaultLogFolder(Func<string, string?> environment) =>
        environment(LogFolderVariable) is { Length: > 0 } folder && Path.IsPathFullyQualified(folder) ? folder : AppPaths.DataDirectory;
}
