// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Plakette.Core.Data;
using Plakette.Core.Model;
using Plakette.Core.Printing.Jobs;

namespace Plakette.Core.Zpl;

// B10: Grafiken im Auftrag – Kompression (ACS, Z64), Grafiken zu einer zusammenfassen, Grafiken beim Store ablegen
public static partial class ZplWriter
{
    [GeneratedRegex(@"\^GFA,(?<total>\d+),\d+,(?<row>\d+),(?<hex>[0-9A-F]+)\^FS", RegexOptions.CultureInvariant)]
    private static partial Regex HexGraphic();

    [GeneratedRegex(@"^\^FO(?<x>\d+),(?<y>\d+)\n\^GFA,(?<total>\d+),\d+,(?<row>\d+),(?<hex>[0-9A-F]+)\^FS\n$", RegexOptions.CultureInvariant)]
    private static partial Regex PlainGraphicField();

    /// <summary>Komprimiert jede unkomprimierte <c>^GFA</c>-Grafik eines Felds (ACS bzw. Z64); ohne Kompression unverändert.</summary>
    internal static string Compress(string field, GraphicCompression compression)
    {
        if (compression == GraphicCompression.None || !field.Contains("^GFA", StringComparison.Ordinal)) return field;
        return HexGraphic().Replace(field, match =>
        {
            int total = int.Parse(match.Groups["total"].ValueSpan, CultureInfo.InvariantCulture);
            int row = int.Parse(match.Groups["row"].ValueSpan, CultureInfo.InvariantCulture);
            byte[] bits = Convert.FromHexString(match.Groups["hex"].ValueSpan);
            string data = compression == GraphicCompression.Z64 ? GraphicCodecs.EncodeZ64(bits) : GraphicCodecs.EncodeAcs(bits, row);
            return Invariant($"^GFA,{total},{total},{row},{data}^FS");
        });
    }

    private sealed partial class BlockWriter
    {
        /// <summary>
        /// Grafiken zusammenfassen (Kapitel 14 OB-092/093, DR-128 … DR-131): alle reinen Grafikfelder (<c>^FO</c> +
        /// <c>^GFA</c>) einer Seite werden eine Grafik (ODER der Bits, wie der Drucker sie übereinander druckt) – alle,
        /// alle außer denen mit Zählern oder nur feste. Gibt es Felder, bei denen die Reihenfolge zählt (<c>^FR</c>,
        /// weiße Flächen), bleibt alles einzeln. Danach die Kompression aller Felder.
        /// </summary>
        private void MergeGraphics(List<byte[]> fields)
        {
            var print = _document.Setup.Print ?? new PrintOptions();
            if (print.MergeGraphics == GraphicMerge.None) return;
            var texts = fields.Select(f => Utf8NoBom.GetString(f)).ToList();
            bool orderMatters = texts.Any(t => t.Contains("^FR", StringComparison.Ordinal) || t.Contains(",W,", StringComparison.Ordinal) || t.Contains(",W^FS", StringComparison.Ordinal));
            var candidates = new List<(int Index, Match Match)>();
            if (!orderMatters)
            {
                for (int i = 0; i < texts.Count; i++)
                {
                    var match = PlainGraphicField().Match(texts[i]);
                    if (!match.Success || !Mergeable(i, print.MergeGraphics)) continue;
                    candidates.Add((i, match));
                }
            }
            if (candidates.Count >= 2)
            {
                var parts = candidates.Select(c => (
                    X: int.Parse(c.Match.Groups["x"].ValueSpan, CultureInfo.InvariantCulture),
                    Y: int.Parse(c.Match.Groups["y"].ValueSpan, CultureInfo.InvariantCulture),
                    Row: int.Parse(c.Match.Groups["row"].ValueSpan, CultureInfo.InvariantCulture),
                    Bits: Convert.FromHexString(c.Match.Groups["hex"].ValueSpan))).ToList();
                int left = parts.Min(p => p.X), top = parts.Min(p => p.Y);
                int right = parts.Max(p => p.X + p.Row * 8), bottom = parts.Max(p => p.Y + p.Bits.Length / Math.Max(1, p.Row));
                int rowBytes = (right - left + 7) / 8, height = bottom - top;
                var merged = new byte[rowBytes * height];
                foreach (var p in parts)
                {
                    int rows = p.Bits.Length / p.Row;
                    for (int y = 0; y < rows; y++)
                        for (int xb = 0; xb < p.Row * 8; xb++)
                        {
                            if ((p.Bits[y * p.Row + xb / 8] & (0x80 >> (xb % 8))) == 0) continue;
                            int tx = p.X - left + xb, ty = p.Y - top + y;
                            merged[ty * rowBytes + tx / 8] |= (byte)(0x80 >> (tx % 8));
                        }
                }
                int total = merged.Length;
                string field = Invariant($"^FO{left},{top}\n^GFA,{total},{total},{rowBytes},{Convert.ToHexString(merged)}^FS\n");
                int first = candidates[0].Index;
                texts[first] = field;
                foreach (var (index, _) in candidates.Skip(1)) texts[index] = "";
            }
            var old = fields.ToList();
            fields.Clear();
            for (int i = 0; i < texts.Count; i++)
            {
                if (texts[i].Length == 0) continue;
                var bytes = Utf8NoBom.GetBytes(Compress(texts[i], print.GraphicCompression));
                // B11: die Live-ZPL-Ansicht ordnet das Feld weiter seinem Objekt zu (zusammengefasst: dem ersten)
                if (_fieldOwners.TryGetValue(old[i], out var owner)) _fieldOwners[bytes] = owner;
                fields.Add(bytes);
            }
        }

        /// <summary>Gehört das Feld an Stelle <paramref name="index"/> zu den zusammengefassten Grafiken?</summary>
        private bool Mergeable(int index, GraphicMerge mode)
        {
            if (mode == GraphicMerge.All) return true;
            var item = _mergeItems.Count > index ? _mergeItems[index] : null;
            if (item is null) return false;
            var names = NamesOf(item);
            if (mode == GraphicMerge.FixedOnly) return names.Count == 0;
            // Alle außer Zählern: kein Zähler unter den verwendeten Variablen
            return !names.Any(n => (_document.Variables ?? []).Any(v => v is CounterVariable && string.Equals(v.Name, n, StringComparison.OrdinalIgnoreCase)));
        }

        private static List<string> NamesOf(LabelItem item) =>
            Plakette.Core.Format.LabelValidator.ItemContents(item).SelectMany(c => Template.Parse(c).ReferencedNames).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

        /// <summary>Die Objekte zu den Feldern der Seite, die gerade zusammengefasst wird (gleiche Reihenfolge).</summary>
        private readonly List<LabelItem?> _mergeItems = [];

        /// <summary>
        /// Store mit „Grafiken ablegen“: jede <c>^GFA</c>-Grafik als eigene Datei (<c>~DG</c>, vor dem Format gesendet)
        /// und im Format nur ihr Abruf <c>^XG</c>.
        /// </summary>
        private string StoreGraphic(string field)
        {
            var storage = _settings.Storage ?? _recall.Storage;
            return HexGraphic().Replace(field, match =>
            {
                int row = int.Parse(match.Groups["row"].ValueSpan, CultureInfo.InvariantCulture);
                byte[] bits = Convert.FromHexString(match.Groups["hex"].ValueSpan);
                string name = StoredName(storage, bits, row);
                if (_stored.Add(name))
                {
                    var download = new StringBuilder(bits.Length * 2 + 48);
                    download.Append(Invariant($"~DG{name},{bits.Length},{row},"));
                    download.Append(match.Groups["hex"].Value);
                    download.Append('\n');
                    _downloads.Add(download.ToString());
                }
                return Invariant($"^XG{name},1,1^FS");
            });
        }
    }
}
