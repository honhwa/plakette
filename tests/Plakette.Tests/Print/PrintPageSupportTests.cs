// SPDX-License-Identifier: MIT
using Avalonia.Media.Imaging;
using Plakette.Core.Data;
using Plakette.Tests.Ui;
using Plakette.UI.Print;
using Plakette.UI.Rendering;
using SkiaSharp;

namespace Plakette.Tests.Print;

/// <summary>Hilfen der Seite Drucken: Vorschaubild, Maßstab, Beschreibungen der Eingabekarten.</summary>
public sealed class PrintPageSupportTests
{
    [Fact]
    public void Vorschaubild_uebernimmt_Groesse_und_Farben_auch_aus_RGBA()
    {
        UiSession.Run(() =>
        {
            foreach (var colorType in new[] { SKColorType.Bgra8888, SKColorType.Rgba8888 })
            {
                using var source = new SKBitmap(new SKImageInfo(3, 2, colorType, SKAlphaType.Premul));
                source.Erase(SKColors.White);
                source.SetPixel(1, 0, new SKColor(0xC0, 0x10, 0x20));
                source.SetPixel(2, 1, SKColors.Black);

                using var bitmap = PreviewBitmap.ToAvalonia(source);
                Assert.Equal(new Avalonia.PixelSize(3, 2), bitmap.PixelSize);
                using var buffer = bitmap.Lock();
                Assert.Equal([0xFF, 0xFF, 0xFF, 0xFF], Pixel(buffer, 0, 0));
                Assert.Equal([0x20, 0x10, 0xC0, 0xFF], Pixel(buffer, 1, 0)); // BGRA
                Assert.Equal([0x00, 0x00, 0x00, 0xFF], Pixel(buffer, 2, 1));
            }
        });
    }

    private static byte[] Pixel(Avalonia.Platform.ILockedFramebuffer buffer, int x, int y)
    {
        var bytes = new byte[4];
        System.Runtime.InteropServices.Marshal.Copy(buffer.Address + y * buffer.RowBytes + x * 4, bytes, 0, 4);
        return bytes;
    }

    [Theory]
    [InlineData(799, 400, 1.0)]
    [InlineData(1600, 10, 1.0)]
    [InlineData(3200, 1600, 0.5)]
    [InlineData(100, 6400, 0.25)]
    [InlineData(0, 0, 1.0)]
    public void Massstab_begrenzt_die_laengere_Kante(int width, int height, double expected) =>
        Assert.Equal(expected, PreviewBitmap.ScaleFor(width, height, 1600), 6);

    [Fact]
    public void Beschreibung_einer_Eingabe_nennt_Name_und_Regeln()
    {
        var prompt = new PromptVariable
        {
            Name = "Kunde", Prompt = "Kundennummer?", Description = "aus dem Lieferschein", Required = true, MaxLength = 8,
            Allowed = AllowedCharacters.Digits,
        };
        Assert.Equal("Kunde · aus dem Lieferschein · Pflicht · höchstens 8 Zeichen · nur Ziffern", InputCard.PromptDescription(prompt));
        Assert.Equal("nur Buchstaben und Ziffern", InputCard.PromptDescription(new PromptVariable { Name = "A", Allowed = AllowedCharacters.Alphanumeric }));
        // Ohne eigene Frage ist der Name schon der Titel
        Assert.Equal("", InputCard.PromptDescription(new PromptVariable { Name = "A", Prompt = "" }));
    }

    [Fact]
    public void Beschreibung_eines_Zaehlers_nennt_Schrittweite_und_Wiederholung()
    {
        Assert.Equal("Schrittweite -5", InputCard.CounterDescription(new CounterVariable { Name = "N", Step = -5 }));
        Assert.Equal("Laufnummer · Schrittweite 1 · jeder Wert für 3 Etiketten",
            InputCard.CounterDescription(new CounterVariable { Name = "N", Description = "Laufnummer", RepeatEach = 3 }));
    }

    [Fact]
    public void Druckerauswahl_zeigt_Art_und_Aufloesung()
    {
        var choice = new PrinterChoice(new Core.Printing.PrinterDefinition("p", "", Core.Printing.PrinterKind.Network, "10.0.0.5", 300));
        Assert.Equal("10.0.0.5", choice.Label);
        Assert.Equal("Netzwerk · 300 dpi", choice.Detail);
    }
}
