// SPDX-License-Identifier: MIT
using System.Globalization;
using Plakette.Core.Extensibility;
using Plakette.Core.Resources;
using Plakette.Import.NiceLabel.Mapping;

namespace Plakette.Cli;

/// <summary>
/// Passwort der Dateien aus ZebraDesigner 3 bzw. NiceLabel für die Befehle, die Importer nutzen (<c>importieren</c>,
/// <c>umwandeln --stapel</c>, <c>exportieren</c>, <c>vergleichen</c>): aus <c>--passwort-datei</c>, aus der Umgebungsvariablen
/// <c>PLAKETTE_NLBL_PASSWORD</c> (bzw. <c>PLAKETTE_NLBL_PASSWORD_FILE</c> mit einer Datei) oder gemerkt in der geschützten
/// Ablage. Nie als Klartext-Argument und nie in einer Ausgabe.
/// </summary>
internal static class ImportPasswords
{
    /// <summary>Umgebungsvariable mit dem Passwort selbst.</summary>
    public const string PasswordVariable = "PLAKETTE_NLBL_PASSWORD";

    /// <summary>Umgebungsvariable mit dem Pfad einer Datei, die das Passwort enthält (erste nicht leere Zeile).</summary>
    public const string PasswordFileVariable = "PLAKETTE_NLBL_PASSWORD_FILE";

    /// <summary>Option <c>--passwort-datei</c>/<c>--password-file</c> (Wert: Datei, erste nicht leere Zeile).</summary>
    public static readonly Batch.CliOption Option = new("passwordFile", true, false, "--passwort-datei", "--password-file");

    /// <summary>
    /// Die geheimen Werte für einen Import: das Passwort aus <paramref name="passwordFile"/> bzw. der Umgebung vor den gemerkten
    /// Werten. Reihenfolge: <c>--passwort-datei</c> vor <c>PLAKETTE_NLBL_PASSWORD_FILE</c> vor <c>PLAKETTE_NLBL_PASSWORD</c> vor
    /// dem gemerkten Passwort; die erste angegebene Quelle gilt, auch wenn sie nicht lesbar ist. Der Wert der Umgebungsvariablen
    /// wird wie der Inhalt einer Passwortdatei an beiden Rändern von Leerraum befreit (leer = nicht gesetzt). Eine mit <c>--passwort-datei</c> angegebene, aber nicht lesbare oder leere Datei beendet den Befehl sofort
    /// (<see cref="LabelImportException"/> mit übersetzter Meldung). Die Datei aus <c>PLAKETTE_NLBL_PASSWORD_FILE</c> wird erst
    /// gelesen, wenn ein Import das Containerpasswort braucht – ein veralteter Wert in der Umgebung stört so keine anderen
    /// Importe (z. B. ZPL), sondern nur Dateien aus ZebraDesigner 3 bzw. NiceLabel, mit klarer Meldung.
    /// </summary>
    public static ISecretSource Source(string? passwordFile, CliContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var given = new MemorySecretStore();
        if (passwordFile is not null)
        {
            using var value = ReadFile(passwordFile);
            value.Use(span => { given.Set(PlaketteConversion.ImporterId, NiceLabelLabelImporter.ZipPasswordKey, span); return 0; });
        }
        else if (NonEmpty(context.Environment(PasswordFileVariable)) is { } fromFile)
        {
            return new LayeredSecretSource(new DeferredFileSource(fromFile), context.Secrets());
        }
        else if (NonEmpty(context.Environment(PasswordVariable)?.Trim()) is { } fromEnvironment)
        {
            given.Set(PlaketteConversion.ImporterId, NiceLabelLabelImporter.ZipPasswordKey, fromEnvironment.AsSpan());
        }
        return new LayeredSecretSource(given, context.Secrets());
    }

    /// <summary>
    /// Das Containerpasswort aus einer Datei, erst beim ersten Bedarf gelesen (einmal je Befehl). Andere Schlüssel liefert
    /// sie nicht; ist die Datei nicht lesbar, scheitert nur der Import, der das Passwort braucht.
    /// </summary>
    private sealed class DeferredFileSource(string file) : ISecretSource
    {
        private readonly Lock _lock = new();
        private MemorySecretStore? _read;

        public Core.Extensibility.SecretValue? Get(string moduleId, string key)
        {
            if (moduleId != PlaketteConversion.ImporterId || key != NiceLabelLabelImporter.ZipPasswordKey) return null;
            lock (_lock)
            {
                if (_read is null)
                {
                    using var value = ReadFile(file);
                    var read = new MemorySecretStore();
                    value.Use(span => { read.Set(moduleId, key, span); return 0; });
                    _read = read;
                }
                return _read.Get(moduleId, key);
            }
        }
    }

    /// <summary>Die Meldung zu einem Import, der an einem Passwort scheiterte (mit den Wegen, es anzugeben); sonst die des Importers.</summary>
    public static string Message(string source, ImportProblem problem, string? secretKey, string fallback)
    {
        string name = Path.GetFileName(source);
        if (problem == ImportProblem.None) return fallback;
        if (secretKey == NiceLabelLabelImporter.ZipPasswordKey)
            return string.Format(CultureInfo.CurrentCulture, problem == ImportProblem.PasswordWrong ? ImportPasswordStrings.ImportPassword_Cli_Wrong : ImportPasswordStrings.ImportPassword_Cli_Missing, name);
        return string.Format(CultureInfo.CurrentCulture, problem == ImportProblem.PasswordWrong ? ImportPasswordStrings.ImportPassword_Cli_LabelWrong : ImportPasswordStrings.ImportPassword_Cli_LabelMissing, name);
    }

    /// <summary>Die Meldung zu einer gescheiterten Datei der Stapel-Umwandlung.</summary>
    public static string Message(BatchConversion result) =>
        Message(result.Source, result.Problem, result.SecretKey, result.Error ?? "");

    /// <summary>Die Meldung zu einer <see cref="LabelImportException"/>.</summary>
    public static string Message(string source, LabelImportException ex) => Message(source, ex.Problem, ex.SecretKey, ex.Message);

    /// <summary>
    /// Liest die erste nicht leere Zeile. Die Meldung, wenn das nicht geht, nennt den angegebenen Wert nicht (wer versehentlich
    /// das Passwort statt einer Datei angibt, findet es sonst in der Ausgabe und in Protokollen); nur eine vorhandene, aber
    /// leere Datei wird mit Namen genannt.
    /// </summary>
    private static Core.Extensibility.SecretValue ReadFile(string file)
    {
        string? line;
        try
        {
            line = File.ReadLines(file).Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            throw new LabelImportException(string.Format(CultureInfo.CurrentCulture, ImportPasswordStrings.ImportPassword_Cli_FileUnreadable,
                Core.Settings.FileProblems.Describe(ex)));
        }
        if (line is null) throw new LabelImportException(string.Format(CultureInfo.CurrentCulture, ImportPasswordStrings.ImportPassword_Cli_FileEmpty, Path.GetFileName(file)));
        return new Core.Extensibility.SecretValue(line);
    }

    private static string? NonEmpty(string? value) => string.IsNullOrEmpty(value) ? null : value;
}
