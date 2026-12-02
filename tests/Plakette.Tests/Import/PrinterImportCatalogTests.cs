// SPDX-License-Identifier: MIT
using System.Globalization;
using Plakette.Core.Extensibility;
using Plakette.Core.Resources;
using Plakette.Tests.Import.NiceLabel;
using static Plakette.Tests.Import.Printer.PrinterImportSupport;

namespace Plakette.Tests.Import;

/// <summary>
/// Spezifikation §7 C18 (Zusammenführen C18a–c): Mit allen eingebauten Importern im Katalog – in der Reihenfolge von
/// <c>Program.cs</c> – erkennt Plakette jede Golden-Datei der Sprachen und die Beispieldateien von C18a auch unter den
/// mehrdeutigen Endungen <c>.prn</c>/<c>.txt</c> (Rasterdaten <c>.bin</c>) als die richtige Sprache.
/// </summary>
public sealed class PrinterImportCatalogTests
{
    private static string GoldenFolder => Path.Combine(AppContext.BaseDirectory, "Printing", "Languages", "Golden");

    /// <summary>Erwartete Importer-Kennung aus dem Namen der Golden-Datei (null = keine Druckdaten zum Import).</summary>
    private static string? ExpectedImporter(string name) =>
        name == "c5_honeywell_dsim" ? "dpl" // DSim: DPL-Emulation (Profil von C5)
        : name.Contains("_zpl", StringComparison.Ordinal) || name.StartsWith("c5_", StringComparison.Ordinal) ? "zpl"
        : name.Contains("_epl2", StringComparison.Ordinal) ? "epl2"
        : name.Contains("_cpcl", StringComparison.Ordinal) ? "cpcl"
        : name.Contains("_tspl", StringComparison.Ordinal) ? "tspl"
        : name.Contains("_dpl", StringComparison.Ordinal) ? "dpl"
        : name.Contains("_sbpl", StringComparison.Ordinal) ? "sbpl"
        : name.Contains("_jscript", StringComparison.Ordinal) ? "jscript"
        : name.Contains("_brotherql", StringComparison.Ordinal) || name.Contains("_brotherpt", StringComparison.Ordinal) ? "brotherRaster"
        : null;

    public static TheoryData<string> GoldenNames()
    {
        var data = new TheoryData<string>();
        foreach (var file in Directory.EnumerateFiles(GoldenFolder, "*.golden").Order(StringComparer.Ordinal))
        {
            var name = Path.GetFileNameWithoutExtension(file);
            if (ExpectedImporter(name) is not null) data.Add(name);
        }
        return data;
    }

    [Theory]
    [MemberData(nameof(GoldenNames))]
    public void Golden_Datei_wird_im_vollen_Katalog_als_ihre_Sprache_erkannt(string name)
    {
        var expected = ExpectedImporter(name)!;
        var bytes = Golden(name);
        var catalog = NiceLabelTestFiles.Catalog();
        string[] extensions = expected == "brotherRaster" ? [".bin"] : [".prn", ".txt"];
        foreach (var extension in extensions)
        {
            var importer = catalog.FindImporter(name + extension, bytes.AsSpan(0, Math.Min(bytes.Length, 64 * 1024)));
            Assert.True(importer is not null, $"{name}{extension}: kein Importer");
            Assert.Equal(expected, importer.Id);
        }
    }

    [Theory]
    [InlineData(".epl", "epl2")]
    [InlineData(".cpcl", "cpcl")]
    [InlineData(".tspl", "tspl")]
    public void Beispieldatei_als_prn_wird_im_vollen_Katalog_erkannt(string sampleExtension, string expected)
    {
        var bytes = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Import", "Printer", "Fixtures", "beispiel" + sampleExtension));
        var importer = NiceLabelTestFiles.Catalog().FindImporter("beispiel.prn", bytes);
        Assert.True(importer is not null, "kein Importer");
        Assert.Equal(expected, importer.Id);
    }

    [Fact]
    public void Unbekannter_Inhalt_in_txt_nennt_alle_Importe_der_Endung()
    {
        var folder = Directory.CreateTempSubdirectory("plakette-c18-").FullName;
        try
        {
            var path = Path.Combine(folder, "notiz.txt");
            File.WriteAllText(path, "Nur eine Notiz, kein Druckcode.");
            var ex = Assert.Throws<LabelImportException>(() =>
                LabelImport.ImportFile(NiceLabelTestFiles.Catalog(), path, new ImportOptions(), CancellationToken.None));
            var expected = string.Format(CultureInfo.CurrentCulture, Strings.Core_Import_NotRecognizedAny, "notiz.txt", "§").Split('§')[0];
            Assert.StartsWith(expected, ex.Message, StringComparison.Ordinal);
            Assert.Contains(ZplImportStrings.ZplImport_DisplayName, ex.Message, StringComparison.Ordinal);
            Assert.Contains(PrinterImportStrings.PrinterImport_Epl2_DisplayName, ex.Message, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}
