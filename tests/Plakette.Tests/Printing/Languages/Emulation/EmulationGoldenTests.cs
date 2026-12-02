// SPDX-License-Identifier: MIT
using Plakette.Core.Devices.Profiles;
using Plakette.Core.Model;
using static Plakette.Tests.Printing.Languages.Emulation.EmulationTestSupport;

namespace Plakette.Tests.Printing.Languages.Emulation;

/// <summary>
/// Spezifikation 0.3 §7 C5 Abnahme 1: Golden Files je abweichendem Verhalten (Präfix <c>c5_</c>, lesbar über
/// <see cref="LanguageGolden"/>): Grafik unkomprimiert trotz Z64 im Etikett (cab, Brother, Profil ohne Befehlsliste),
/// Brother ohne <c>^PR</c>, und dasselbe Etikett ohne Profil zum Vergleich.
/// </summary>
public sealed class EmulationGoldenTests
{
    /// <summary>Etikett mit Grafik, Z64-Kompression, Geschwindigkeit und Schwärzung.</summary>
    private static LabelDocument Sample()
    {
        var doc = Label();
        doc.Items.Add(Graphic());
        doc.Setup.SpeedIps = 4;
        doc.Setup.Darkness = 20;
        doc.Setup.Print.GraphicCompression = GraphicCompression.Z64;
        return doc;
    }

    [Theory]
    [InlineData(null, "c5_zpl_ohne_profil")]
    [InlineData("cab-zpl", "c5_cab_zpl")]
    [InlineData("brother-td-zpl", "c5_brother_td_zpl")]
    [InlineData("honeywell-zsim", "c5_honeywell_zsim")]
    public void Golden(string? profileId, string name)
    {
        var (text, bytes, warnings) = Write(Sample(), profileId, 3);
        LanguageGolden.AssertMatches(name, bytes);
        if (profileId is null)
        {
            Assert.Contains(":Z64:", text, StringComparison.Ordinal);
            return;
        }
        Assert.DoesNotContain(":Z64:", text, StringComparison.Ordinal);
        Assert.Contains(warnings, w => w.Path == EmulationCommandCheck.CompressionPath);
        Assert.Equal(profileId != "brother-td-zpl", text.Contains("^PR4\n", StringComparison.Ordinal));
    }

    [Fact]
    public void Honeywell_DSim_schreibt_DPL_wie_das_Profil_dpl()
    {
        var doc = Sample();
        // Kompression kennt nur ZPL (in DPL „noch nicht gedruckt“)
        doc.Setup.Print.GraphicCompression = GraphicCompression.None;
        doc.Setup.Printer = new PrinterBinding { Language = PrinterLanguage.Dpl };
        var (_, dsim, warnings) = Write(doc, "honeywell-dsim");
        var (_, dpl, _) = Write(doc, "dpl");
        Assert.Equal(dpl, dsim);
        Assert.Empty(warnings);
        // DPL lädt das ganze Etikett als Bild (mit Text): bitgenau nur unter Windows (TextRaster); dsim = dpl gilt überall
        LanguageGolden.AssertMatchesTextRaster("c5_honeywell_dsim", dsim);
    }
}
