// SPDX-License-Identifier: MIT
using Plakette.Core.Model;
using SkiaSharp;
using Zx = ZXingCpp;

namespace Plakette.Tests.Barcodes;

/// <summary>Liest Barcodes mit dem Leser von zxing-cpp aus einem gerenderten Etikett (Rundlauf erzeugen → rendern → lesen).</summary>
internal static class BarcodeTestReader
{
    /// <summary>Das Leseformat zu einem Barcode-Typ.</summary>
    public static Zx.BarcodeFormat ReaderFormat(Symbology symbology) => symbology switch
    {
        Symbology.Code128 or Symbology.Gs1_128 => Zx.BarcodeFormat.Code128,
        Symbology.Code39 => Zx.BarcodeFormat.Code39,
        Symbology.Code93 => Zx.BarcodeFormat.Code93,
        Symbology.Ean13 => Zx.BarcodeFormat.EAN13,
        Symbology.Ean8 => Zx.BarcodeFormat.EAN8,
        Symbology.UpcA => Zx.BarcodeFormat.UPCA,
        Symbology.UpcE => Zx.BarcodeFormat.UPCE,
        Symbology.Interleaved2of5 => Zx.BarcodeFormat.ITF,
        Symbology.Codabar => Zx.BarcodeFormat.Codabar,
        Symbology.QrCode => Zx.BarcodeFormat.QRCode,
        Symbology.DataMatrix or Symbology.Gs1DataMatrix => Zx.BarcodeFormat.DataMatrix,
        Symbology.Pdf417 => Zx.BarcodeFormat.PDF417,
        Symbology.Aztec => Zx.BarcodeFormat.Aztec,
        // Typen ab Formatversion 2 (B6)
        Symbology.Code128A or Symbology.Code128B or Symbology.Code128C or Symbology.Ean14 or Symbology.Dun14 or Symbology.UpcCaseCode
            or Symbology.Sscc or Symbology.Sscc18 => Zx.BarcodeFormat.Code128,
        Symbology.Code39FullAscii or Symbology.Code39TriOptic or Symbology.Code32 => Zx.BarcodeFormat.Code39,
        Symbology.Itf14 or Symbology.Itf16 => Zx.BarcodeFormat.ITF,
        Symbology.Bookland or Symbology.Ean13Plus2 or Symbology.Ean13Plus5 or Symbology.Ean8Plus2 or Symbology.Ean8Plus5 or Symbology.UpcAPlus2
            or Symbology.UpcAPlus5 or Symbology.UpcEPlus2 or Symbology.UpcEPlus5 or Symbology.UpcE1 => Zx.BarcodeFormat.EANUPC,
        Symbology.Gs1DataBar or Symbology.Gs1DataBarExpandedStacked => Zx.BarcodeFormat.DataBar,
        Symbology.Gs1QrCode or Symbology.Gs1DigitalLinkQr => Zx.BarcodeFormat.QRCode,
        Symbology.MicroQrCode => Zx.BarcodeFormat.MicroQRCode,
        Symbology.Gs1DigitalLinkDataMatrix => Zx.BarcodeFormat.DataMatrix,
        Symbology.MicroPdf417 => Zx.BarcodeFormat.MicroPDF417,
        Symbology.MaxiCode => Zx.BarcodeFormat.MaxiCode,
        _ => throw new ArgumentOutOfRangeException(nameof(symbology)),
    };

    /// <summary>Alle gelesenen Codes (Format, Text in HRI-Schreibweise – GS1 mit Klammern, Inhaltsart).</summary>
    public static IReadOnlyList<(string Format, string Text, Zx.ContentType ContentType)> Read(SKBitmap bitmap, Symbology symbology, bool tryInvert = false)
    {
        Assert.Equal(SKColorType.Bgra8888, bitmap.ColorType);
        using var options = new Zx.ReaderOptions
        {
            Formats = ReaderFormat(symbology),
            TryHarder = true,
            TryRotate = true,
            TryInvert = tryInvert,
            TextMode = Zx.TextMode.HRI,
            EanAddOnSymbol = Zx.EanAddOnSymbol.Read,
        };
        var view = new Zx.ImageView(bitmap.GetPixels(), bitmap.Width, bitmap.Height, Zx.ImageFormat.BGRA, bitmap.RowBytes, 0);
        var barcodes = Zx.BarcodeReader.Read(view, options);
        GC.KeepAlive(view);
        var result = new List<(string, string, Zx.ContentType)>();
        foreach (var b in barcodes)
            using (b)
                result.Add((b.Format.ToString(), b.Text, b.ContentType));
        GC.KeepAlive(bitmap);
        return result;
    }
}
