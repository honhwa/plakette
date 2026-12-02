// SPDX-License-Identifier: MIT
using Plakette.Cli;
using Plakette.Core.Format;
using Plakette.Core.Model;
using Plakette.Core.Platform;
using Plakette.Core.Printing;
using Plakette.Core.Production;
using Plakette.Core.Settings;
using Plakette.Tests.Production;
using Plakette.Tests.TestSupport;

namespace Plakette.Tests.Cli;

/// <summary>
/// Befunde der Prüfung „Bedienung wie ein Kunde“ auf der Befehlszeile: Freigabesperre mit Exitcode 4 und Versionshinweis
/// (UX-014), Nachdruck über die laufende Nummer (UX-015), fehlender Grund als Aufruffehler (UX-032), Stapel mit Vorlagen
/// ohne Importmodul (UX-006) und lesbare Namen in Meldungen (UX-003).
/// </summary>
[Collection(ProductionCollection.Name)]
public sealed class FixUxCliTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose() => _temp.Dispose();

    private string Settings(bool approvalLock = false, bool reasonRequired = false)
    {
        var path = _temp.File("einstellungen.json");
        SettingsStore.Save(new PlaketteSettings
        {
            Printers = [new PrinterDefinition("p1", "Datei", PrinterKind.File, _temp.File("aus.zpl"))],
            DefaultPrinterId = "p1",
            Production = new ProductionSettings { LogFolder = _temp.File("protokoll"), ApprovalLock = approvalLock, ReprintReasonRequired = reasonRequired },
        }, path);
        return path;
    }

    private static (int Code, string Out, string Err) Run(string settings, params string[] args)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        var context = new CliContext(output, error) { SettingsPath = settings, Platform = () => new UnsupportedPlatform(), Production = true };
        var code = CommandLine.Run(args, context);
        return (code, output.ToString(), error.ToString());
    }

    private string Label()
    {
        var path = _temp.File("vorlage.plakette");
        LabelFile.Save(ProductionMonitorTests.Document(), path);
        return path;
    }

    [Fact]
    public void Freigabesperre_endet_mit_Exitcode_4_und_nennt_den_Ausweg()
    {
        var settings = Settings(approvalLock: true);
        var (code, _, error) = Run(settings, "drucken", Label());
        Assert.Equal(CommandLine.ExitRefused, code);
        Assert.Contains("Freigabesperre", error, StringComparison.Ordinal);
        Assert.False(File.Exists(_temp.File("aus.zpl")));
    }

    [Fact]
    public void Nachdruck_ueber_die_laufende_Nummer_und_Grund_als_Aufruffehler()
    {
        var settings = Settings(reasonRequired: true);
        Assert.Equal(0, Run(settings, "drucken", Label()).Code);
        var log = new ProductionLog(_temp.File("protokoll"));
        var first = Assert.Single(log.Read());

        // Ohne Grund: Aufruffehler, kein Eintrag „gesperrt“
        var missing = Run(settings, "nachdrucken", first.Sequence.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal(CommandLine.ExitError, missing.Code);
        Assert.DoesNotContain(log.Read(), e => e.Kind == ProductionEventKind.Blocked);

        // Laufende Nummer wie in „protokoll anzeigen“ und eindeutiger Anfang der Kennung
        var bySequence = Run(settings, "nachdrucken", first.Sequence.ToString(System.Globalization.CultureInfo.InvariantCulture), "--grund", "Etikett beschädigt");
        Assert.True(bySequence.Code == 0, bySequence.Err);
        var byPrefix = Run(settings, "reprint", first.Id[..8], "--reason", "noch einmal");
        Assert.True(byPrefix.Code == 0, byPrefix.Err);
        Assert.Equal(2, log.Read().Count(e => e.Kind == ProductionEventKind.Reprinted));
    }

    [Fact]
    public void Stapel_nennt_Vorlagen_ohne_Importmodul_statt_sie_still_zu_uebergehen()
    {
        var settings = Settings();
        var source = _temp.File("alt");
        Directory.CreateDirectory(source);
        File.WriteAllText(Path.Combine(source, "e.nlbl"), "PK");
        var (code, output, error) = Run(settings, "convert", "--batch", source, _temp.File("neu"));

        Assert.Equal(CommandLine.ExitError, code);
        Assert.Contains("e.nlbl", error, StringComparison.Ordinal);
        Assert.Contains("Importmodul", error, StringComparison.Ordinal);
        Assert.Contains("ICT Baden", error, StringComparison.Ordinal);
        Assert.Contains("1 übersprungen (Importmodul fehlt)", output, StringComparison.Ordinal);
    }

    [Fact]
    public void Meldungen_nennen_Namen_statt_Kennungen()
    {
        var settings = Settings();
        var doc = new LabelDocument { Setup = { WidthMm = 50, HeightMm = 25 } };
        doc.Items.Add(new BarcodeItem { Symbology = Symbology.Ean8, Content = "abc", X = 2, Y = 2 });
        var path = _temp.File("ohne-namen.plakette");
        LabelFile.Save(doc, path);
        var before = File.ReadAllText(path);

        var (code, _, error) = Run(settings, "convert", path, _temp.File("x.zpl"));

        Assert.Equal(CommandLine.ExitError, code);
        Assert.True(error.Contains("Barcode 1", StringComparison.Ordinal), error);
        Assert.DoesNotContain(doc.Items[0].Id, error, StringComparison.Ordinal);
        // Die Datei bleibt unverändert (Fingerabdruck der Freigabe)
        Assert.Equal(before, File.ReadAllText(path));
    }
}
