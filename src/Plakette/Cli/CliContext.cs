// SPDX-License-Identifier: MIT
using Plakette.Core.Data;
using Plakette.Core.Platform;

namespace Plakette.Cli;

/// <summary>
/// Womit ein Befehl der Befehlszeile arbeitet: Ausgaben, Einstellungsdatei, Uhr, Plattform und Abbruch. Der Aufruf aus
/// der Konsole nimmt die echten Werte; Tests setzen eigene ein (Temp-Ordner für die Einstellungen, Test-Plattform statt
/// System-Warteschlangen).
/// </summary>
internal sealed class CliContext
{
    /// <summary>Mit den Textausgaben für Meldungen (stdout) und Fehler (stderr).</summary>
    public CliContext(TextWriter output, TextWriter error)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(error);
        Output = output;
        Error = error;
    }

    /// <summary>stdout für Meldungen (Erfolg mit Anzahl der Etiketten).</summary>
    public TextWriter Output { get; }

    /// <summary>stderr für Fehler und Hinweise.</summary>
    public TextWriter Error { get; }

    /// <summary>
    /// Öffnet stdout als Bytestrom: <c>umwandeln … -</c> schreibt das ZPL als UTF-8 unverändert dorthin, unabhängig von
    /// der Kodierung der Textausgabe.
    /// </summary>
    public Func<Stream> OpenStandardOutput { get; init; } = Console.OpenStandardOutput;

    /// <summary>
    /// stdout ist eine Konsole (nicht umgeleitet): Dann geht das ZPL von <c>umwandeln … -</c> als Text über
    /// <see cref="Output"/>, weil die Windows-Konsole rohe UTF-8-Bytes sonst falsch anzeigt.
    /// </summary>
    public bool StandardOutputIsConsole { get; init; }

    /// <summary>Pfad der <c>einstellungen.json</c>; null = der Standardpfad des Benutzers. Wird nur gelesen.</summary>
    public string? SettingsPath { get; init; }

    /// <summary>Uhr für Datum/Uhrzeit-Variablen.</summary>
    public IClock Clock { get; init; } = SystemClock.Instance;

    /// <summary>Plattform für System-Warteschlangen.</summary>
    public Func<IPlatform> Platform { get; init; } = () => PlakettePlatform.Current;

    /// <summary>Abbruch (Strg+C).</summary>
    public CancellationToken CancellationToken { get; init; }

    /// <summary>B14: stdin (Kennwörter für <c>schuetzen</c>, nie als Argument).</summary>
    public TextReader Input { get; init; } = Console.In;

    /// <summary>B14: Vorgaben und Richtlinien; null = die des Rechners (Tests: eigene).</summary>
    public Core.Settings.Policies.SettingsLayers? Layers { get; init; }

    /// <summary>B14: Import- und Export-Module (Stapel-Umwandlung, Vergleich mit fremden Dateien); Standard: die des Programms.</summary>
    public Func<Core.Extensibility.ModuleCatalog> Modules { get; init; } = () => Core.Extensibility.PlaketteModules.Current;

    /// <summary>
    /// Umgebungsvariablen (z. B. <c>PLAKETTE_NLBL_PASSWORD</c> für den Import von ZebraDesigner-3-/NiceLabel-Dateien);
    /// Tests setzen eigene.
    /// </summary>
    public Func<string, string?> Environment { get; init; } = System.Environment.GetEnvironmentVariable;

    /// <summary>Gemerkte geheime Werte (geschützte Ablage); Tests setzen einen eigenen Speicher.</summary>
    public Func<Core.Extensibility.ISecretSource> Secrets { get; init; } = () => Core.Settings.Secrets.PlaketteSecrets.Current;

    /// <summary>B14: Ordner für Verknüpfungen zum Drucken; null = der Desktop des Benutzers.</summary>
    public string? DesktopFolder { get; init; }

    /// <summary>B14: Pfad des Programms für Verknüpfungen; null = dieses Programm.</summary>
    public string? ExecutablePath { get; init; }
    /// <summary>
    /// B19: Druckprotokoll und Freigabesperre aus den Einstellungen anwenden (die echte Befehlszeile; Tests nur, wenn sie
    /// es einschalten – sonst schrieben sie in das Protokoll des Benutzers).
    /// </summary>
    public bool Production { get; init; }

    /// <summary>
    /// Spezifikation 0.3 §4.4: sammelt die Warnungen zum Druck (<c>print.profileOmitted</c>, <c>print.profileUnchecked</c>) für
    /// das Feld <c>warnings</c> von <c>drucken … --json</c>; null = nur auf stderr.
    /// </summary>
    public List<Core.Devices.Profiles.PrintWarning>? PrintWarnings { get; init; }
}
