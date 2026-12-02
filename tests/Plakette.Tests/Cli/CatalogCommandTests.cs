// SPDX-License-Identifier: MIT
using Plakette.Cli;
using Plakette.Core.Catalog;
using Plakette.Core.Data;
using Plakette.Core.Format;
using Plakette.Core.Model;
using Plakette.Core.Settings;
using Plakette.Tests.TestSupport;

namespace Plakette.Tests.Cli;

/// <summary>B11: Befehle <c>pruefen</c>/<c>check</c> und <c>katalog</c>/<c>catalog</c> mit festen Exitcodes.</summary>
public sealed class CatalogCommandTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public CatalogCommandTests()
    {
        // Eigene Einträge im Temp-Ordner, nie im Datenordner des Benutzers
        SettingsStore.Save(new PlaketteSettings { UserStockCatalog = _temp.File("eigen.json") }, _temp.File("einstellungen.json"));
    }

    public void Dispose() => _temp.Dispose();

    private (int Code, string Out, string Err) Run(params string[] args)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        var context = new CliContext(output, error)
        {
            SettingsPath = _temp.File("einstellungen.json"),
            Clock = new FixedClock(new DateTimeOffset(2026, 11, 28, 8, 0, 0, TimeSpan.Zero)),
        };
        var code = CommandLine.Run(args, context);
        return (code, output.ToString(), error.ToString());
    }

    private string Label(params LabelItem[] items)
    {
        var document = new LabelDocument();
        document.Items.AddRange(items);
        var path = _temp.File("etikett.plakette");
        LabelFile.Save(document, path);
        return path;
    }

    [Fact]
    public void Pruefen_ohne_Befunde_mit_Warnungen_und_mit_Fehlern()
    {
        var (ok, okOut, _) = Run("pruefen", Label(new TextItem { Id = "t", X = 5, Y = 5, Content = "Hallo" }));
        Assert.Equal(CommandLine.ExitOk, ok);
        Assert.Equal("etikett.plakette: keine Befunde." + Environment.NewLine, okOut);

        var (warn, warnOut, _) = Run("check", Label(new TextItem { Id = "t", Name = "Klein", X = 5, Y = 5, Content = "Hallo", FontHeightMm = 1 }));
        // Zusammenführung B11/B14: Warnungen allein enden mit 0, mit --streng mit 2
        Assert.Equal(CommandLine.ExitOk, warn);
        Assert.Contains("Warnung: Objekt „Klein“: Schrifthöhe 1 mm", warnOut, StringComparison.Ordinal);
        Assert.Contains("[check.font.tooSmall]", warnOut, StringComparison.Ordinal);
        Assert.Contains("    Beheben: Schrift auf 1,5 mm vergrößern", warnOut, StringComparison.Ordinal);
        Assert.Contains("0 Fehler, 1 Warnungen", warnOut, StringComparison.Ordinal);
        Assert.Equal(CatalogCommands.ExitFindings, Run("check", Label(new TextItem { Id = "t", Name = "Klein", X = 5, Y = 5, Content = "Hallo", FontHeightMm = 1 }), "--streng").Code);

        var (error, errorOut, _) = Run("pruefen", Label(new RectangleItem { Id = "r", Name = "Weg", X = 500, Y = 5 }), "--ohne-datensaetze");
        Assert.Equal(CatalogCommands.ExitFindings, error);
        Assert.Contains("Fehler: Objekt „Weg“ liegt außerhalb des Druckbereichs", errorOut, StringComparison.Ordinal);
    }

    [Fact]
    public void Pruefen_falscher_Aufruf_und_fehlende_Datei()
    {
        Assert.Equal(CommandLine.ExitError, Run("pruefen").Code);
        Assert.Equal(CommandLine.ExitError, Run("pruefen", _temp.File("a.plakette"), _temp.File("b.plakette")).Code);
        Assert.Equal(CommandLine.ExitError, Run("pruefen", "--zauber").Code);
        var (code, _, err) = Run("pruefen", _temp.File("fehlt.plakette"));
        Assert.Equal(CommandLine.ExitError, code);
        Assert.Contains("fehlt.plakette", err, StringComparison.Ordinal);
        var (help, text, _) = Run("pruefen", "--hilfe");
        Assert.Equal(0, help);
        Assert.Contains("katalog export", text, StringComparison.Ordinal);
        Assert.Contains("pruefen <datei.plakette>", Run("--hilfe").Out, StringComparison.Ordinal);
    }

    [Fact]
    public void Katalog_liste_export_und_import()
    {
        var (code, list, _) = Run("katalog", "liste", "Röhrchen");
        Assert.Equal(0, code);
        Assert.Contains("plakette.lab.tube.25x10\t25 × 10 mm\tLabor (Röhrchen, Objektträger, Beutel)\tPlakette", list, StringComparison.Ordinal);
        Assert.DoesNotContain("plakette.roll.100x50", list, StringComparison.Ordinal);

        var all = _temp.File("alle.json");
        var (exported, exportOut, _) = Run("catalog", "export", all, "--all");
        Assert.Equal(0, exported);
        Assert.Contains($"{StockCatalog.BuiltIn.Count} Einträge", exportOut, StringComparison.Ordinal);
        var tausch = _temp.File("tausch.json");
        StockCatalog.Export(tausch, [new LabelStock { Id = "firma.x", Name = "X", WidthMm = 40, HeightMm = 20 }]);
        var (imported, importOut, _) = Run("katalog", "import", tausch);
        Assert.Equal(0, imported);
        Assert.Contains("Importiert: 1 neu, 0 ersetzt, 0 übergangen.", importOut, StringComparison.Ordinal);
        Assert.NotNull(StockCatalog.Load(_temp.File("eigen.json"), null).Find("firma.x"));
        Assert.Contains("firma.x", Run("katalog", "liste").Out, StringComparison.Ordinal);
        var own = _temp.File("eigene.json");
        Assert.Equal(0, Run("katalog", "export", own).Code);
        Assert.Single(StockCatalogFile.Read(own).Stocks);

        Assert.Equal(CommandLine.ExitError, Run("katalog").Code);
        Assert.Equal(CommandLine.ExitError, Run("katalog", "zaubern").Code);
        Assert.Equal(CommandLine.ExitError, Run("katalog", "import", _temp.File("weg.json")).Code);
    }
}
