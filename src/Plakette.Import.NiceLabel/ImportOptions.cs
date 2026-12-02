// SPDX-License-Identifier: MIT
namespace Plakette.Import.NiceLabel;

/// <summary>Grenzwerte gegen kaputte oder bösartige Dateien.</summary>
public sealed class ImportLimits
{
    /// <summary>Größte zulässige Eingabedatei (Container) in Byte.</summary>
    public long MaxInputBytes { get; init; } = 256L * 1024 * 1024;

    /// <summary>Höchstzahl der Einträge im Container bzw. Streams im Compound File.</summary>
    public int MaxEntries { get; init; } = 1024;

    /// <summary>Größte zulässige entpackte Größe eines Eintrags in Byte.</summary>
    public long MaxEntryBytes { get; init; } = 64L * 1024 * 1024;

    /// <summary>Größte zulässige entpackte Gesamtgröße aller Einträge in Byte.</summary>
    public long MaxTotalBytes { get; init; } = 256L * 1024 * 1024;

    /// <summary>Höchstes Verhältnis entpackt/gepackt je Eintrag (ZIP-Bombe); gilt ab 1 MiB entpackt.</summary>
    public double MaxCompressionRatio { get; init; } = 200;

    /// <summary>Größte zulässige Verschachtelungstiefe der XML-Dokumente.</summary>
    public int MaxXmlDepth { get; init; } = 96;

    /// <summary>Höchstzahl Zeichen je XML-Dokument.</summary>
    public long MaxXmlCharacters { get; init; } = 128L * 1024 * 1024;

    /// <summary>Größte eingebettete Binärdatei (Bild, DEVMODE) nach Base64-Dekodierung in Byte.</summary>
    public int MaxEmbeddedBytes { get; init; } = 48 * 1024 * 1024;

    /// <summary>Höchstzahl Objekte, Datenquellen und Formularelemente insgesamt.</summary>
    public int MaxItems { get; init; } = 20000;

    /// <summary>Größte Verschachtelungstiefe von Gruppen und Verweisketten.</summary>
    public int MaxReferenceDepth { get; init; } = 32;
}

/// <summary>Einstellungen für einen Import.</summary>
/// <remarks>
/// Passwörter sind nur schreibbar (Lesen nur innerhalb des Moduls) und erscheinen nie in
/// <see cref="ToString"/>, Log, Bericht oder Fehlermeldung.
/// </remarks>
public sealed class ImportOptions
{
    /// <summary>
    /// Passwort des Containers <c>.nlbl</c>/<c>.nsln</c> (ZIP mit AES). Ohne Angabe wird ein verschlüsselter Container mit
    /// <see cref="ImportFailure.ContainerPasswordRequired"/> abgelehnt; ein eingebautes Passwort gibt es nicht. Entpackte
    /// Lösungen (<c>.slnx</c>) und unverschlüsselte Container brauchen keins.
    /// </summary>
    public string? ZipPassword { internal get; set; }

    /// <summary>
    /// Liefert das Containerpasswort erst, wenn ein verschlüsselter Eintrag es wirklich braucht (nur innerhalb von Plakette
    /// gesetzt): andere Formate, entpackte und unverschlüsselte Container fragen die Quelle nie ab. Ein Fehler der Quelle
    /// (z. B. eine unlesbare Passwortdatei) kommt unverändert beim Aufrufer an.
    /// </summary>
    internal Func<string?>? ZipPasswordProvider { get; set; }

    /// <summary>
    /// Das Containerpasswort: <see cref="ZipPassword"/> bzw. einmalig aus <see cref="ZipPasswordProvider"/>; null = keins.
    /// </summary>
    internal string? ResolveZipPassword()
    {
        if (string.IsNullOrEmpty(ZipPassword) && ZipPasswordProvider is { } provider)
        {
            ZipPasswordProvider = null;
            try
            {
                ZipPassword = provider();
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                throw new SecretProviderFailure(ex);
            }
        }
        return string.IsNullOrEmpty(ZipPassword) ? null : ZipPassword;
    }

    /// <summary>
    /// Etikettenpasswort für passwortgeschützte <c>.lbl</c>. Ohne Angabe werden solche Dateien abgelehnt.
    /// </summary>
    public string? LabelPassword { internal get; set; }

    /// <summary>
    /// Vierstelliger Verschiebeschlüssel, mit dem <c>.lbl</c> das Etikettenpasswort ablegt (Stream
    /// <c>V322 Data</c>). Er ist nicht dokumentiert und daher nicht eingebaut. Ohne ihn kann das angegebene
    /// Passwort nicht geprüft werden; geschützte Dateien werden dann abgelehnt.
    /// </summary>
    public string? LblPasswordKey { internal get; set; }

    /// <summary>Codepage für ANSI-Texte in <c>.lbl</c> (Standard Windows-1252).</summary>
    public int LblCodePage { get; set; } = 1252;

    /// <summary>Grenzwerte.</summary>
    public ImportLimits Limits { get; set; } = new();

    /// <summary>Zeitlimit für einen Import; null oder weniger gilt als sofort abgelaufen (der Import wird abgelehnt).</summary>
    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(60);

    /// <summary>
    /// Optionaler Empfänger für Ablaufmeldungen (deutsch). Meldungen sind vorher von Passwörtern bereinigt.
    /// </summary>
    public Action<string>? Log { get; set; }

    /// <summary>Beschreibung ohne Passwörter.</summary>
    public override string ToString()
        => $"ImportOptions(ZipPassword={(ZipPassword is null ? "keins" : "gesetzt")}, " +
           $"LabelPassword={(LabelPassword is null ? "keins" : "gesetzt")}, " +
           $"LblPasswordKey={(LblPasswordKey is null ? "keiner" : "gesetzt")}, LblCodePage={LblCodePage}, Timeout={Timeout})";
}

/// <summary>
/// Hülle für einen Fehler der Passwortquelle beim Nachladen (<see cref="ImportOptions.ResolveZipPassword"/>): der Import
/// gibt den ursprünglichen Fehler weiter, statt ihn als beschädigte Datei zu melden.
/// </summary>
internal sealed class SecretProviderFailure(Exception inner) : Exception(inner.Message, inner);
