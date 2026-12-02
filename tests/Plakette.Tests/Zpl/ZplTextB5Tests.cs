// SPDX-License-Identifier: MIT
using Plakette.Core.Data;
using Plakette.Core.Model;
using Plakette.Core.Zpl;

namespace Plakette.Tests.Zpl;

/// <summary>B5: ZPL der Texte als Golden File (Bitmap-Schriften, Zeichenabstand, Feldblock, Textfeld mit Auto-Fit, Inhaltsmaske).</summary>
public sealed class ZplTextB5Tests
{
    [Fact]
    public void Golden_Text_B5()
    {
        var doc = new LabelDocument
        {
            Items =
            [
                new TextItem { Id = "a", X = 1, Y = 1, PrinterFont = "A", FontHeightMm = 2.25, Content = "Font A" },
                new TextItem { Id = "e", X = 1, Y = 4, PrinterFont = "E", FontHeightMm = 3.5, Content = "OCR-B 123" },
                new TextItem { Id = "g", X = 40, Y = 1, PrinterFont = "G", FontHeightMm = 7.5, Content = "G" },
                new TextItem { Id = "s", X = 1, Y = 10, Content = "Abstand", CharacterSpacingMm = 0.5 },
                new TextItem { Id = "f", X = 1, Y = 16, Content = "Zeile eins und Zeile zwei", BoxWidthMm = 30, MaxLines = 2, LineSpacingMm = 0.5, Alignment = TextAlign.Center },
                new TextBoxItem { Id = "t", X = 50, Y = 16, Content = "Textfeld mit Auto-Fit", WidthMm = 30, HeightMm = 10, FontHeightMm = 6, AutoFit = TextAutoFit.FontSize },
                new TextItem { Id = "m", X = 1, Y = 30, Content = "ADC", Rules = new ContentRules { Mask = "*-*-*" } },
            ],
        };
        GoldenFiles.AssertMatches("b5_text", ZplWriter.Write(doc, ResolvedLabel.Empty, 1));
    }
}
