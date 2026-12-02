// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Text;
using Plakette.Core.Extensibility;
using Plakette.Import.NiceLabel.Security;
using PX = Plakette.Core.Extensibility;
using P = Plakette.Core.Model;

namespace Plakette.Import.NiceLabel.Mapping;

/// <summary>
/// Einstieg des Imports (Spezifikation 0.2 §7.4): meldet den Importer für <c>.nlbl</c>, <c>.nsln</c>, <c>.slnz</c>,
/// <c>.slnx</c>, <c>.lbl</c> und <c>.xff</c> an. Plakette baut ihn fest ein und meldet ihn beim Start an (wie den
/// ZPL-Import); die DLL trägt die Kennzeichnung „eingebaut“, damit <see cref="ModuleCatalog.LoadFrom"/> sie nicht ein
/// zweites Mal als optionales Modul lädt.
/// </summary>
public sealed class NiceLabelModule : IPlaketteModule
{
    /// <inheritdoc/>
    public string Name => "Plakette.Import.NiceLabel";

    /// <inheritdoc/>
    public void Register(IModuleRegistry registry) => RegisterBuiltIn(registry);

    /// <summary>Meldet den Importer an (App-Start, wie <c>ZplImporter.Register</c>; eine schon angemeldete Kennung wird ersetzt).</summary>
    public static void RegisterBuiltIn(IModuleRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);
        registry.AddImporter(new NiceLabelLabelImporter());
    }
}

/// <summary>
/// Importer nach Spezifikation 0.2 §7.1: liest die Datei mit dem Lesemodul (nur lesen, nichts wird ausgeführt) und bildet das
/// Zwischenmodell auf das Plakette-Modell 0.2 ab. Der Bericht ist sprachunabhängig (Codes + Werte), die Texte liefert
/// <see cref="Messages"/> in fünf Sprachen.
/// </summary>
public sealed class NiceLabelLabelImporter : ILabelImporter
{
    /// <summary>
    /// Schlüssel des geheimen Werts „Container-Passwort“ (<c>.nlbl</c>/<c>.nsln</c>). Es gibt kein eingebautes Passwort:
    /// fehlt der Wert, scheitert der Import mit <see cref="ImportProblem.PasswordRequired"/> und diesem Schlüssel.
    /// </summary>
    public const string ZipPasswordKey = "zipPassword";

    /// <summary>Schlüssel des geheimen Werts „Etikettenpasswort“ für geschützte <c>.lbl</c>.</summary>
    public const string LabelPasswordKey = "labelPassword";

    /// <summary>Schlüssel des geheimen Werts „Prüfschlüssel des .lbl-Passworts“.</summary>
    public const string LblKeyKey = "lblPasswordKey";

    /// <summary>Einstellung „Codepage für ANSI-Texte in .lbl“ (Standard 1252).</summary>
    public const string CodePageSetting = "codepage";

    /// <summary>Einstellung „Zeitlimit je Datei in Sekunden“ (Standard 60).</summary>
    public const string TimeoutSetting = "timeoutSeconds";

    /// <inheritdoc/>
    public string Id => PlaketteMapper.ImporterId;

    /// <inheritdoc/>
    public string DisplayName => Mapping.Messages.Text("importer.name", CultureInfo.CurrentUICulture);

    /// <inheritdoc/>
    public IReadOnlyList<string> Extensions { get; } = [".nlbl", ".nsln", ".slnz", ".slnx", ".lbl", ".xff"];

    /// <inheritdoc/>
    public IImportMessages? Messages => ImportMessages.Instance;

    /// <inheritdoc/>
    public bool CanImport(string fileName, ReadOnlySpan<byte> header)
    {
        var ext = Path.GetExtension(fileName ?? "").ToLowerInvariant();
        if (!Extensions.Contains(ext)) return false;
        return ext switch
        {
            ".nlbl" or ".nsln" or ".slnz" => header.StartsWith("PK\x03\x04"u8),
            ".lbl" => header.StartsWith(new byte[] { 0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1 }),
            ".slnx" => Text(header).Contains("<EuroPlus.NiceLabel", StringComparison.Ordinal),
            _ => Text(header).TrimStart('﻿', ' ', '\r', '\n', '\t').StartsWith('<'),
        };

        static string Text(ReadOnlySpan<byte> h) => Encoding.UTF8.GetString(h);
    }

    /// <inheritdoc/>
    public PX.ImportResult Import(Stream input, string sourceName, PX.ImportOptions options, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(options);
        var culture = options.Culture ?? CultureInfo.CurrentUICulture;
        var name = string.IsNullOrEmpty(sourceName) ? "?" : Path.GetFileName(sourceName);
        var readerOptions = new ImportOptions { Limits = new ImportLimits { MaxInputBytes = options.MaxInputBytes, MaxTotalBytes = Math.Max(options.MaxInputBytes, new ImportLimits().MaxTotalBytes) } };
        if (options.Settings.TryGetValue(CodePageSetting, out var cp) && int.TryParse(cp, NumberStyles.Integer, CultureInfo.InvariantCulture, out var codePage))
            readerOptions.LblCodePage = codePage;
        if (options.Settings.TryGetValue(TimeoutSetting, out var to) && double.TryParse(to, NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds) && seconds > 0)
            readerOptions.Timeout = TimeSpan.FromSeconds(seconds);
        // Geheimnisse nur aus ImportOptions.Secrets – es gibt keinen Rückfall auf ein eingebautes Passwort. Das
        // Containerpasswort erst, wenn ein verschlüsselter Eintrag es braucht: andere Dateien fragen die Quelle nie ab
        readerOptions.ZipPasswordProvider = () => Secret(options.Secrets, ZipPasswordKey);
        readerOptions.LabelPassword = Secret(options.Secrets, LabelPasswordKey);
        readerOptions.LblPasswordKey = Secret(options.Secrets, LblKeyKey);

        ImportResult result;
        if (string.Equals(Path.GetExtension(name), ".slnx", StringComparison.OrdinalIgnoreCase))
        {
            // Entpackte Lösung: Manifest plus Ordner daneben, nur über den Pfad lesbar
            if (options.SourcePath is null || !File.Exists(options.SourcePath))
                throw new LabelImportException(Mapping.Messages.Text("failure.slnxPath", culture, name));
            result = NiceLabelImporter.Import(options.SourcePath, readerOptions, cancellationToken);
        }
        else
        {
            result = NiceLabelImporter.Import(input, name, readerOptions, cancellationToken);
        }
        cancellationToken.ThrowIfCancellationRequested();
        if (!result.Succeeded) throw Failure(result.Failure, readerOptions, culture, name);
        var scrubber = SecretScrubber.For(readerOptions.ZipPassword, readerOptions.LabelPassword, readerOptions.LblPasswordKey);
        try
        {
            return PlaketteConversion.Convert(result, name, culture, scrubber, cancellationToken);
        }
        catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException or LabelImportException))
        {
            // Nur der Typ: Meldungen können Inhalte der Datei enthalten
            throw new LabelImportException(Mapping.Messages.Text("failure.mapping", culture, name, ex.GetType().Name), ex);
        }
    }

    /// <summary>
    /// Ablehnung als <see cref="LabelImportException"/>; fehlt ein Passwort oder passt es nicht, mit maschinenlesbarem Grund
    /// und Schlüssel, damit Oberfläche und Befehlszeile gezielt danach fragen können. Ein geschütztes <c>.lbl</c> ohne
    /// Prüfschlüssel lässt sich mit keinem Passwort öffnen – dann ein gewöhnlicher Fehler statt einer Nachfrage; ebenso,
    /// wenn das Passwort aus anderen Gründen nicht prüfbar ist. Nur ein geprüft abweichendes Passwort gilt als falsch.
    /// </summary>
    private LabelImportException Failure(ImportFailure failure, ImportOptions reader, CultureInfo culture, string name)
    {
        bool lblKey = !string.IsNullOrEmpty(reader.LblPasswordKey);
        return failure switch
        {
            ImportFailure.ContainerPasswordRequired => new LabelImportException(Mapping.Messages.Text("failure.ContainerPasswordRequired", culture, name),
                ImportProblem.PasswordRequired, Id, ZipPasswordKey),
            ImportFailure.WrongContainerPassword => new LabelImportException(Mapping.Messages.Text("failure.WrongContainerPassword", culture, name),
                ImportProblem.PasswordWrong, Id, ZipPasswordKey),
            ImportFailure.LabelPasswordRequired or ImportFailure.LabelPasswordUncheckable or ImportFailure.LabelPasswordInvalid when !lblKey =>
                new LabelImportException(Mapping.Messages.Text("failure.lblKeyMissing", culture, name)),
            ImportFailure.LabelPasswordRequired => new LabelImportException(Mapping.Messages.Text("failure.LabelPasswordRequired", culture, name),
                ImportProblem.PasswordRequired, Id, LabelPasswordKey),
            ImportFailure.LabelPasswordInvalid when !string.IsNullOrEmpty(reader.LabelPassword) =>
                new LabelImportException(Mapping.Messages.Text("failure.LabelPasswordInvalid", culture, name), ImportProblem.PasswordWrong, Id, LabelPasswordKey),
            _ => new LabelImportException(Mapping.Messages.Text("failure." + failure, culture, name)),
        };
    }

    /// <summary>Geheimer Wert als Text für das Lesemodul (nur intern, nie geloggt); null = nicht gesetzt.</summary>
    private string? Secret(ISecretSource? source, string key)
    {
        using var value = source?.Get(Id, key);
        return value is null || value.Length == 0 ? null : value.Use(span => new string(span));
    }
}

/// <summary>Abbildung eines gelesenen Zwischenmodells auf ein Plakette-Dokument (für Importer und Befehlszeile).</summary>
public static class PlaketteConversion
{
    /// <summary>Kennung des Importers (Bericht, geheime Werte, <see cref="ISecretSource.Get"/>).</summary>
    public const string ImporterId = PlaketteMapper.ImporterId;

    /// <summary>
    /// Bildet ein erfolgreich gelesenes Ergebnis ab. Das Dokument ist noch nicht normalisiert (<see cref="Plakette.Core.Format.LabelValidator.Normalize"/>
    /// übernimmt <see cref="LabelImport"/> bzw. der Aufrufer).
    /// </summary>
    public static PX.ImportResult Convert(ImportResult result, string? sourceName = null, CultureInfo? culture = null, CancellationToken cancellationToken = default) =>
        Convert(result, sourceName ?? result.Document?.FileName ?? "", culture ?? CultureInfo.CurrentUICulture, SecretScrubber.None, cancellationToken);

    internal static PX.ImportResult Convert(ImportResult result, string sourceName, CultureInfo culture, SecretScrubber scrubber, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(result);
        if (!result.Succeeded) throw new LabelImportException(Messages.Text("failure." + result.Failure, culture, sourceName));
        var report = new PX.ImportReport(PlaketteMapper.ImporterId, sourceName);
        var ctx = new MapContext(report, culture, scrubber, cancellationToken);
        P.LabelDocument document = PlaketteMapper.Map(result.Document!, result.Report, ctx);
        return new PX.ImportResult(document, report);
    }
}
