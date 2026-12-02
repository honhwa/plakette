// SPDX-License-Identifier: MIT
using Plakette.Cli;
using Plakette.Core.Catalog;
using Plakette.Core.Data;
using Plakette.Core.Format;
using Plakette.Core.Model;
using Plakette.Core.Platform;
using Plakette.Core.Printing;
using Plakette.Core.Settings;
using Plakette.Tests.TestSupport;

namespace Plakette.Tests.Printing.Languages.BrotherPt;

/// <summary>
/// Restbefund C14: Brother P-touch druckt immer mit 180 dpi (Spezifikation 0.3 §7 C14), deshalb gibt weder die Befehlszeile
/// (<c>drucken</c> mit einem Drucker aus den Einstellungen) noch die Etikettenprüfung (<c>check.printer.dpi</c>) einen
/// Hinweis auf verschiedene Auflösungen von Etikett und Drucker. Andere Sprachen behalten den Hinweis. Nie an echte
/// Drucker: Einstellungen und Ausgabe nur im Temp-Ordner.
/// </summary>
public sealed class BrotherPtDpiNoteTests : IDisposable
{
    private static readonly IClock Clock = new FixedClock(new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.FromHours(1)));

    private readonly TempFolder _temp = new();

    public void Dispose() => _temp.Dispose();

    private (int Code, string Out, string Err) Run(params string[] args)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        var context = new CliContext(output, error)
        {
            SettingsPath = _temp.File("einstellungen.json"),
            Clock = Clock,
            Platform = () => new UnsupportedPlatform(),
        };
        var code = CommandLine.Run(args, context);
        return (code, output.ToString(), error.ToString());
    }

    [Fact]
    public void Drucken_auf_P_touch_aus_den_Einstellungen_gibt_keinen_dpi_Hinweis()
    {
        var label = _temp.File("pt.plakette");
        LabelFile.Save(C14Documents.Pt(50, 12, dpi: 300), label);
        var target = _temp.File("pt.bin");
        SettingsStore.Save(new PlaketteSettings
        {
            Printers = [new("pt", "PT-P710BT", PrinterKind.File, target, 203) { Language = PrinterLanguage.BrotherPt }],
        }, _temp.File("einstellungen.json"));

        var (code, _, error) = Run("drucken", label);

        Assert.Equal(CommandLine.ExitOk, code);
        Assert.Equal("", error);
        Assert.True(File.Exists(target));
    }

    [Fact]
    public void Etikettenpruefung_meldet_bei_P_touch_keinen_dpi_Unterschied()
    {
        var document = C14Documents.Pt(50, 12, dpi: 300);
        document.Setup.Printer = new PrinterBinding { PrinterId = "pt", PrinterName = "PT-P710BT", Language = PrinterLanguage.BrotherPt };
        // Drucker mit eigener Sprache P-touch und Drucker mit Standardsprache (übernimmt die Bindung des Etiketts)
        foreach (var language in new[] { PrinterLanguage.BrotherPt, PrinterLanguage.Zpl })
        {
            var options = new LabelCheckOptions
            {
                Clock = Clock,
                Printers = [new PrinterDefinition("pt", "PT-P710BT", PrinterKind.Network, "127.0.0.1", 203) { Language = language }],
            };
            Assert.DoesNotContain(LabelCheck.Run(document, options), i => i.Code == "check.printer.dpi");
        }

        // Ein ZPL-Etikett auf einem ZPL-Drucker behält den Hinweis
        document.Setup.Printer = new PrinterBinding { PrinterId = "pt", PrinterName = "PT-P710BT" };
        var zpl = new LabelCheckOptions { Clock = Clock, Printers = [new PrinterDefinition("pt", "Lager", PrinterKind.Network, "127.0.0.1", 203)] };
        Assert.Contains(LabelCheck.Run(document, zpl), i => i.Code == "check.printer.dpi");
    }
}
