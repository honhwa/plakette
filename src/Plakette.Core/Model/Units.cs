// SPDX-License-Identifier: MIT
namespace Plakette.Core.Model;

/// <summary>
/// Umrechnung zwischen Millimetern (Modell) und Druckerpunkten (Layout, ZPL). Es gibt genau eine Rundung
/// (<see cref="ToDots"/>), die Renderer, Designer und ZPL-Erzeuger gemeinsam verwenden (Spezifikation §3).
/// </summary>
public static class Units
{
    /// <summary>Millimeter je Zoll.</summary>
    public const double MmPerInch = 25.4;

    /// <summary>Auflösungen, die ein Etikett haben kann (Punkte je Zoll).</summary>
    public static IReadOnlyList<int> SupportedDpi { get; } = [203, 300, 600];

    /// <summary>
    /// Punkte je Millimeter einer Auflösung. Die Druckköpfe der ZPL-Drucker haben ganze Punkte je Millimeter: 6 (152 dpi),
    /// 8 (203 dpi), 12 (300 dpi), 16 (406 dpi) und 24 (600 dpi) – „300 dpi“ sind in Wahrheit 304,8 dpi (Referenz „Font
    /// Matrices“: „12 dot/mm (300 dpi) Printhead“). Mit dpi/25,4 würde ein 300-dpi-Etikett 1,6 % zu klein gedruckt
    /// (ZPL-009). Andere Auflösungen (Bildschirm, Bildexport) gelten genau: dpi/25,4.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="dpi"/> ist nicht positiv.</exception>
    public static double DotsPerMm(int dpi)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(dpi);
        return dpi switch
        {
            152 => 6,
            203 => 8,
            300 => 12,
            406 => 16,
            600 => 24,
            _ => dpi / MmPerInch,
        };
    }

    /// <summary>
    /// Millimeter in Druckerpunkte: <c>(int)Math.Round(mm * DotsPerMm(dpi), MidpointRounding.AwayFromZero)</c>
    /// (<see cref="DotsPerMm"/>: 8/12/24 Punkte je mm bei 203/300/600 dpi).
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="dpi"/> ist nicht positiv.</exception>
    public static int ToDots(double mm, int dpi) => (int)Math.Round(mm * DotsPerMm(dpi), MidpointRounding.AwayFromZero);

    /// <summary>Druckerpunkte in Millimeter (Umkehrung von <see cref="ToDots"/>, ohne Rundung).</summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="dpi"/> ist nicht positiv.</exception>
    public static double ToMm(int dots, int dpi) => dots / DotsPerMm(dpi);

    /// <summary>Druckerpunkte (auch Bruchteile) in Millimeter, wie <see cref="ToMm(int, int)"/>.</summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="dpi"/> ist nicht positiv.</exception>
    public static double ToMm(double dots, int dpi) => dots / DotsPerMm(dpi);

    /// <summary>Punkte je Millimeter eines Punktrasters (Spezifikation 0.3 §4.6).</summary>
    public static double DotsPerMm(DotPitch pitch) => pitch.DotsPerMm;

    /// <summary>
    /// Millimeter in Druckerpunkte eines Punktrasters (§4.6): dieselbe Rundung wie <see cref="ToDots(double, int)"/>, mit
    /// den Punkten je mm des Rasters; beim Raster der ZPL-Drucker gleich <see cref="ToDots(double, int)"/>.
    /// </summary>
    public static int ToDots(double mm, DotPitch pitch) => (int)Math.Round(mm * pitch.DotsPerMm, MidpointRounding.AwayFromZero);

    /// <summary>Druckerpunkte eines Punktrasters in Millimeter (ohne Rundung).</summary>
    public static double ToMm(int dots, DotPitch pitch) => dots / pitch.DotsPerMm;

    /// <summary>Druckerpunkte (auch Bruchteile) eines Punktrasters in Millimeter.</summary>
    public static double ToMm(double dots, DotPitch pitch) => dots / pitch.DotsPerMm;

    /// <summary>Millimeter in Zoll (für die Anzeige, Einstellung „Einheit“).</summary>
    public static double MmToInch(double mm) => mm / MmPerInch;

    /// <summary>Zoll in Millimeter (Eingaben in der Anzeigeeinheit Zoll).</summary>
    public static double InchToMm(double inch) => inch * MmPerInch;
}
