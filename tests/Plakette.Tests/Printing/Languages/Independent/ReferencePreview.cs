// SPDX-License-Identifier: MIT
using Plakette.Core.Data;
using Plakette.Core.Model;
using Plakette.Core.Printing.Languages;
using Plakette.Core.Rendering;
using SkiaSharp;

namespace Plakette.Tests.Printing.Languages.Independent;

/// <summary>
/// Die Gegenseite der Querprüfungen (Spezifikation 0.3 §4.7 Nr. 4): die Vorschau von Plakette (<see cref="LabelRenderer"/>,
/// Ziel Druck, im Punktraster der gebundenen Sprache) als <see cref="IndependentCanvas"/>, dazu die Lage des Drucks
/// (Verschiebung, Drehung 180°) in einem Rahmen. Nur die Tests nutzen diese Klasse, die Prüf-Leser nie.
/// </summary>
internal static class ReferencePreview
{
    /// <summary>Schwelle der 1-Bit-Vorschau: dunkler als die Mitte wird schwarz.</summary>
    public const int Threshold = 128;

    /// <summary>
    /// Die Vorschau des Etiketts mit den Werten <paramref name="data"/>: 1 Bit, Ziel Druck, Punktraster der Sprache aus
    /// dem Sprachkatalog (für JScript und Brother QL <c>dpi / 25,4</c>).
    /// </summary>
    public static IndependentCanvas Render(LabelDocument document, ResolvedLabel data)
    {
        ArgumentNullException.ThrowIfNull(document);
        var info = PrinterLanguageCatalog.Find(document.Setup.Printer?.Language ?? PrinterLanguage.Zpl);
        using var bitmap = LabelRenderer.Render(document, data, new RenderOptions
        {
            Target = RenderTarget.Print,
            DotsPerMm = info?.DotsPerMm,
            MonochromeThreshold = Threshold,
        });
        var canvas = new IndependentCanvas(bitmap.Width, bitmap.Height);
        for (int y = 0; y < bitmap.Height; y++)
            for (int x = 0; x < bitmap.Width; x++)
                canvas[x, y] = IsDark(bitmap.GetPixel(x, y));
        return canvas;
    }

    /// <summary>
    /// Die Vorschau in der Lage des Drucks in einem Rahmen von <paramref name="frameWidth"/> × <paramref name="frameHeight"/>
    /// Punkten (oben links bündig): erst um die Verschiebung des Etiketts versetzt (rechts bzw. unten positiv), dann im
    /// Rahmen um 180° gedreht, wenn gewünscht. Verschiebung in Punkten wie beim Leser: <c>mm · dpi / 25,4</c>, gerundet.
    /// </summary>
    public static IndependentCanvas Placed(IndependentCanvas preview, LabelSetup setup, int frameWidth, int frameHeight)
    {
        ArgumentNullException.ThrowIfNull(preview);
        ArgumentNullException.ThrowIfNull(setup);
        var frame = preview.Cropped(0, 0, frameWidth, frameHeight);
        frame = frame.Shifted(Dots(setup.OffsetXMm, setup.Dpi), Dots(setup.OffsetYMm, setup.Dpi));
        return setup.Rotate180 ? frame.Rotated180() : frame;
    }

    /// <summary>mm → Punkte bei echten dpi (Spezifikation 0.3 §4.6), selbst gerechnet.</summary>
    public static int Dots(double mm, int dpi) => (int)Math.Round(mm * dpi / 25.4, MidpointRounding.AwayFromZero);

    private static bool IsDark(SKColor color) => (299 * color.Red + 587 * color.Green + 114 * color.Blue) / 1000 < Threshold;
}
