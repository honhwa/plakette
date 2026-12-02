// SPDX-License-Identifier: MIT
using Plakette.Core.Barcodes;
using Plakette.Core.Model;

namespace Plakette.UI.Designer;

/// <summary>
/// Größe eines Barcodes mit den Griffen ändern (Kapitel 14 UI-522): Die Breite geht in ganzen Modulschritten
/// (<c>moduleWidthDots</c> 1 … 10 Punkte), weil der Druck nur ganze Punkte kennt; die Höhe eines Strichcodes folgt
/// stufenlos (<c>heightMm</c> ohne Klarschrift), bei 2D-Codes bestimmt das Modul beide Maße. MaxiCode hat eine feste Größe.
/// </summary>
internal static class BarcodeResize
{
    /// <summary>
    /// Übernimmt die gezogene Größe (vor der Drehung, mm). <paramref name="originalWidth"/>/<paramref name="originalHeight"/>
    /// sind die Maße vor dem Ziehen.
    /// </summary>
    public static void Apply(BarcodeItem barcode, bool widthChanged, double width, bool heightChanged, double height, double originalWidth, double originalHeight)
    {
        if (barcode.Symbology == Symbology.MaxiCode) return;
        bool twoD = BarcodeEncoder.IsTwoDimensional(barcode.Symbology);
        int module = Math.Clamp(barcode.ModuleWidthDots, BarcodeItem.MinModuleDots, BarcodeItem.MaxModuleDots);
        double? factor = widthChanged && originalWidth > 0 ? width / originalWidth
            : twoD && heightChanged && originalHeight > 0 ? height / originalHeight : null;
        if (factor is { } f && double.IsFinite(f))
            barcode.ModuleWidthDots = Math.Clamp((int)Math.Round(module * f, MidpointRounding.AwayFromZero), BarcodeItem.MinModuleDots, BarcodeItem.MaxModuleDots);
        if (!twoD && heightChanged && double.IsFinite(height) && double.IsFinite(originalHeight))
        {
            // Die Klarschrift bleibt gleich hoch: nur die Striche wachsen oder schrumpfen
            double bars = barcode.HeightMm + height - originalHeight;
            barcode.HeightMm = Math.Clamp(DesignerGeometry.Clean(bars), 1, Core.Format.LabelValidator.MaxBarcodeHeightMm);
        }
    }
}
