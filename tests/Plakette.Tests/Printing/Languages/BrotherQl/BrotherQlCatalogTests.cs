// SPDX-License-Identifier: MIT
using Plakette.Core.Devices.Profiles;
using Plakette.Core.Model;
using Plakette.Core.Printing;
using Plakette.Core.Printing.Languages;
using Plakette.Core.Resources;

namespace Plakette.Tests.Printing.Languages.BrotherQl;

/// <summary>
/// Spezifikation 0.3 §7 C4: Beschreibung der Sprache, Profil <c>brotherql-62mm</c>, Treiberwort und Medientabelle (Raster
/// Command Reference QL-800/810W/820NWB 1.01, §2.3.2–§2.3.5).
/// </summary>
public sealed class BrotherQlCatalogTests
{
    [Fact]
    public void Sprache_wird_gedruckt_und_steht_in_der_Auswahl()
    {
        var info = PrinterLanguageCatalog.Find(PrinterLanguage.BrotherQl)!;
        Assert.True(info.Implemented);
        Assert.Contains(PrinterLanguage.BrotherQl, PrinterLanguages.All);
        Assert.Contains(Plakette.UI.Devices.DeviceUi.LanguageChoices(), c => c.Value == PrinterLanguage.BrotherQl);
        Assert.Equal((".bin", 3, "brotherql-62mm", true), (info.Extension, info.MinFormatVersion, info.DefaultProfileId, info.Raw));
        Assert.Null(info.Status);
        // Das ganze Etikett geht als ein Bild: jede Drehung wie in der Vorschau (Drehschritt 1° wie Raster), sonst nichts
        Assert.Equal(LanguageCapabilities.None with { RotationStep = 1 }, info.Capabilities);
        Assert.False(info.Capabilities.UnlimitedPrint || info.Capabilities.Query);
        Assert.Equal(300 / 25.4, info.DotsPerMm(300), 12);
        Assert.Equal(["cutter"], info.Support.Setup);
        Assert.IsType<BrotherQlWriter>(PrinterLanguages.CreateWriter(TestSupport.LanguageCases.Get("brotherQl", "continuous62").Document, PrinterLanguage.BrotherQl));
    }

    [Fact]
    public void Profil_62mm_nicht_an_echten_Druckern_geprueft()
    {
        var profile = PrinterProfiles.Find("brotherql-62mm")!;
        Assert.Equal(PrinterLanguage.BrotherQl, profile.Language);
        Assert.Equal([300], profile.Resolutions);
        Assert.Equal(58.9, profile.MaxPrintWidthMm);
        Assert.Equal(1000, profile.MaxLabelLengthMm);
        Assert.False(profile.Query || profile.UnlimitedPrint || profile.CompressedGraphics || profile.Rfid || profile.PrinterCounters);
        var notes = profile.Notes!;
        Assert.True(notes.NotCheckedOnHardware);
        Assert.Contains("Raster Command Reference QL-800/810W/820NWB", notes.Source, StringComparison.Ordinal);
        Assert.Equal(QlRasterStrings.QlRaster_Profile_Hint, notes.Hint!());
        Assert.Equal(QlRasterStrings.QlRaster_Profile_62mm, profile.DisplayName);
        Assert.Equal(1, profile.RotationStep);
        Assert.Contains(string.Format(System.Globalization.CultureInfo.CurrentCulture, DeviceStrings.Device_Cap_Rotation, 1),
            Plakette.UI.Devices.DeviceUi.Capabilities(profile), StringComparison.Ordinal);
        Assert.Single(PrinterProfiles.All, p => p.Language == PrinterLanguage.BrotherQl);

        // Ein Drucker ohne passende Profilkennung bekommt das Standardprofil der Sprache
        var printer = new PrinterDefinition("q", "QL", PrinterKind.Network, "127.0.0.1:9100") { Language = PrinterLanguage.BrotherQl, ProfileId = "zpl-4in" };
        Assert.Same(profile, PrinterProfiles.For(printer));
        // Keine Statusabfrage vor und nach dem Druck
        Assert.False(PrintGate.ChecksStatus(printer, new PrintRoute()));
    }

    [Theory]
    [InlineData("Brother QL-800", PrinterLanguage.BrotherQl)]
    [InlineData("Brother QL-820NWB", PrinterLanguage.BrotherQl)]
    [InlineData("brother ql-810w", PrinterLanguage.BrotherQl)]
    [InlineData("Brother HL-L2350DW series", PrinterLanguage.Raster)]
    // §7 C14 (Nachtrag) erkennt nur den PT-P710BT; andere P-touch-Treiber drucken weiter als Raster
    [InlineData("Brother PT-P900W", PrinterLanguage.Raster)]
    [InlineData("Brother QLX", PrinterLanguage.Raster)]
    [InlineData("ZBrother QL-800", PrinterLanguage.Raster)]
    public void Treiberwort_Brother_QL_als_ganzes_Wort(string driver, PrinterLanguage expected) =>
        Assert.Equal(expected, PrinterProfiles.SuggestLanguage(driver));

    [Fact]
    public void Medientabelle_ist_in_sich_stimmig()
    {
        foreach (var medium in BrotherQlMedia.All)
        {
            // §2.3.5: linke Randnadeln + Druckbereich + rechte Randnadeln = 720
            Assert.Equal(BrotherQlMedia.Pins, medium.LeftPins + medium.PrintWidthDots + medium.RightPins);
            // §2.3.2: Breite = Druckbreite + zweimal Breitenversatz
            Assert.Equal(medium.WidthDots, medium.PrintWidthDots + 2 * medium.WidthOffsetDots);
            if (medium.DieCut)
            {
                // Länge = Drucklänge + zweimal Längenversatz (62 × 60 und 62 × 75 laut Tabelle einen Punkt mehr)
                Assert.InRange(medium.LengthDots - medium.PrintLengthDots - 2 * medium.LengthOffsetDots, 0, 1);
                Assert.InRange(medium.NominalLengthMm, 1, 255);
            }
            else
            {
                Assert.Equal((0, 0, 0, BrotherQlMedia.ContinuousFeedDots), (medium.NominalLengthMm, medium.LengthDots, medium.PrintLengthDots, medium.LengthOffsetDots));
            }
            // Punkte und mm passen bei 300 dpi auf einen Punkt genau zusammen
            Assert.InRange(Math.Abs(medium.WidthMm * 300 / 25.4 - medium.WidthDots), 0, 1.0);
            Assert.False(string.IsNullOrWhiteSpace(medium.DisplayName));
        }
        Assert.Equal(6, BrotherQlMedia.All.Count(m => !m.DieCut));
        Assert.Equal(2, BrotherQlMedia.All.Count(m => m.Round));
    }

    [Theory]
    [InlineData(29, 90, MediaType.Gap, true)]
    [InlineData(29, 89.8, MediaType.Gap, true)]
    [InlineData(29.3, 90.3, MediaType.Gap, true)]
    [InlineData(29, 90.4, MediaType.Gap, false)]
    [InlineData(62, 60, MediaType.Gap, true)]
    [InlineData(62, 60.6, MediaType.Gap, true)]
    [InlineData(62, 60.3, MediaType.Gap, true)]
    [InlineData(62, 45, MediaType.Gap, false)]
    [InlineData(24, 24, MediaType.Gap, true)]
    [InlineData(23, 23, MediaType.Gap, true)]
    [InlineData(58, 58, MediaType.Gap, false)]
    [InlineData(54, 30, MediaType.Continuous, true)]
    [InlineData(53.8, 30, MediaType.Continuous, true)]
    [InlineData(62, 999, MediaType.Continuous, true)]
    [InlineData(100, 50, MediaType.Continuous, false)]
    [InlineData(29, 90, MediaType.Continuous, true)]
    public void Medium_nach_Bezeichnung_mit_Toleranz(double width, double height, MediaType media, bool found)
    {
        var setup = new LabelSetup { Dpi = 300, WidthMm = width, HeightMm = height, Media = media };
        var medium = BrotherQlMedia.Find(setup);
        Assert.Equal(found, medium is not null);
        if (medium is not null) Assert.Equal(media == MediaType.Gap, medium.DieCut);
    }

    [Fact]
    public void Rasterzeilen_je_Medium()
    {
        var continuous = BrotherQlMedia.Find(new LabelSetup { WidthMm = 62, HeightMm = 100, Media = MediaType.Continuous })!;
        // 100 mm = 1181 Punkte, minus 2 × 35 Punkte Vorschub
        Assert.Equal(1111, continuous.RasterLines(1181));
        var dieCut = BrotherQlMedia.Find(new LabelSetup { WidthMm = 62, HeightMm = 100, Media = MediaType.Gap })!;
        Assert.Equal(1109, dieCut.RasterLines(1181));
        Assert.Equal((12, 696, 12, 18), (dieCut.RightPins, dieCut.PrintWidthDots, dieCut.LeftPins, dieCut.WidthOffsetDots));
    }
}
