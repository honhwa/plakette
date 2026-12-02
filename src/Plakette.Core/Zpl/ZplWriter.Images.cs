// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Plakette.Core.Model;
using Plakette.Core.Rendering;
using Plakette.Core.Rendering.Images;
using Plakette.Core.Resources;

namespace Plakette.Core.Zpl;

// B7: Bilder und Hintergrund im ZPL
public static partial class ZplWriter
{
    private sealed partial class BlockWriter
    {
        /// <summary>Im Drucker abgelegte Grafiken dieses Auftrags (Name mit Laufwerk), schon gesendet oder vorgemerkt.</summary>
        private readonly HashSet<string> _stored = new(StringComparer.Ordinal);

        /// <summary><c>~DG</c>-Befehle, die vor dem nächsten <c>^XA</c> gesendet werden.</summary>
        private readonly List<string> _downloads = [];

        /// <summary>ZPL des mitgedruckten Hintergrunds (einmal je Auftrag erzeugt); null = noch nicht erzeugt.</summary>
        private byte[]? _background;

        /// <summary>
        /// Ein Bild aus der vorbereiteten Zeichnung (gedreht, eingepasst, gerastert wie die Vorschau), 1-Bit: inline als
        /// <c>^GFA</c> oder – mit <see cref="ImageItem.StoreInPrinter"/> – einmal je Auftrag mit <c>~DG</c> in den Drucker
        /// geladen und mit <c>^XG</c> abgerufen. Der Name kommt aus den Bilddaten (gleiches Bild, gleicher Name), so geht
        /// auch ein Bild aus einer Datenquelle je verschiedenem Inhalt nur einmal an den Drucker.
        /// </summary>
        private void Image(StringBuilder sb, ImageItem item, ItemDrawing drawing)
        {
            (byte[] Bytes, int WidthBytes, int Height) bits;
            try
            {
                using var bitmap = LabelRenderer.RenderItem(item, drawing, _dpi);
                bits = MonochromeImage.FromBitmap(bitmap, GraphicThreshold, false);
            }
            catch (Exception ex) when (ex is InvalidOperationException or InsufficientMemoryException)
            {
                throw ItemError(item, ex.Message);
            }
            int total = bits.Bytes.Length;
            if (item.StoreInPrinter is { } storage)
            {
                string name = StoredName(storage, bits.Bytes, bits.WidthBytes);
                if (_stored.Add(name))
                {
                    var download = new StringBuilder(total * 2 + 48);
                    download.Append(Invariant($"~DG{name},{total},{bits.WidthBytes},"));
                    download.Append(Convert.ToHexString(bits.Bytes));
                    download.Append('\n');
                    _downloads.Add(download.ToString());
                }
                sb.Append(Invariant($"^XG{name},1,1^FS\n"));
                return;
            }
            sb.Append(Invariant($"^GFA,{total},{total},{bits.WidthBytes},"));
            sb.Append(Convert.ToHexString(bits.Bytes));
            sb.Append("^FS\n");
        }

        /// <summary>
        /// Name einer abgelegten Grafik: Laufwerk (<c>R:</c>, <c>E:</c>, <c>B:</c>), „P“ und 7 Hex-Zeichen des SHA-256 der
        /// Bits, Endung <c>.GRF</c> (ZPL erlaubt 8 Zeichen).
        /// </summary>
        internal static string StoredName(PrinterStorage storage, byte[] bits, int widthBytes)
        {
            char drive = storage switch
            {
                PrinterStorage.Flash => 'E',
                PrinterStorage.Card => 'B',
                _ => 'R',
            };
            var hash = SHA256.HashData([.. BitConverter.GetBytes(widthBytes), .. bits]);
            return string.Create(CultureInfo.InvariantCulture, $"{drive}:P{Convert.ToHexString(hash)[..7]}.GRF");
        }

        /// <summary>Sendet die vorgemerkten <c>~DG</c> (vor <c>^XA</c> des Blocks, der sie zuerst braucht).</summary>
        private void AppendDownloads(ZplOutput output)
        {
            foreach (var download in _downloads) output.Append(Utf8NoBom.GetBytes(download));
            _downloads.Clear();
        }

        /// <summary>Der mitgedruckte Hintergrund als erstes Feld (unter allen Objekten); ein Fehler bricht den Druck ab.</summary>
        private void AppendBackground(ZplOutput output)
        {
            if (_background is null)
            {
                try
                {
                    _background = Utf8NoBom.GetBytes(BackgroundDrawing.Zpl(_document));
                }
                catch (Exception ex) when (ex is InvalidOperationException or InsufficientMemoryException)
                {
                    throw ZplException.General(Format(ImageStrings.Image_Zpl_BackgroundError, ex.Message));
                }
            }
            if (_background.Length > 0) output.Append(_background);
        }
    }
}
