// SPDX-License-Identifier: MIT
using Plakette.Core.Model;

namespace Plakette.Core.Barcodes.Symbologies;

/// <summary>Rechteck in Punkten im ungedrehten Barcode-Objekt (Ursprung oben links).</summary>
internal readonly record struct Box(int X, int Y, int Width, int Height)
{
    public int Right => X + Width;
    public int Bottom => Y + Height;
}

/// <summary>Ein Stück Klarschrift: Text, Fläche (Schrift füllt die Höhe), Ausrichtung; <c>Outside</c> = schwebend außerhalb des Objekts.</summary>
internal sealed record HriText(string Text, Box Area, HumanReadableAlign Align, bool Outside);

/// <summary>
/// Lage aller Teile eines Barcodes in Punkten, ungedreht: Ruhezonen, Striche bzw. Module, verlängerte Begrenzungsstriche,
/// Trägerbalken, Zusatzcode, Klarschrift. Eine Rechnung für Vorschau (<c>BarcodeDrawing</c>) und ZPL, damit der
/// Drucker jedes Teil an derselben Stelle druckt.
/// </summary>
internal sealed class BarcodeLayout
{
    /// <summary>Breite und Höhe des Objekts (ohne schwebende Klarschrift).</summary>
    public int Width { get; private set; }

    /// <summary>Höhe des Objekts.</summary>
    public int Height { get; private set; }

    /// <summary>Modulbreite in Punkten.</summary>
    public int Module { get; private set; }

    /// <summary>Aufbau des Symbols.</summary>
    public SymbolShape Shape { get; private set; }

    /// <summary>Linke obere Ecke der Striche bzw. der Matrix.</summary>
    public int BarsX { get; private set; }

    /// <summary>Oberkante der Striche bzw. der Matrix.</summary>
    public int BarsY { get; private set; }

    /// <summary>Höhe der Striche (Strichcode, Post-Barcode).</summary>
    public int BarHeight { get; private set; }

    /// <summary>Breiten der Elemente in Punkten, abwechselnd Strich und Lücke, beginnend mit einem Strich.</summary>
    public int[] Runs { get; private set; } = [];

    /// <summary>Breite der Striche zusammen.</summary>
    public int BarsWidth { get; private set; }

    /// <summary>Weitere schwarze Flächen: verlängerte Begrenzungsstriche und Trägerbalken.</summary>
    public List<Box> Extras { get; } = [];

    /// <summary>Trägerbalken (Teilmenge von <see cref="Extras"/>).</summary>
    public List<Box> BearerBars { get; } = [];

    /// <summary>Klarschrift.</summary>
    public List<HriText> Texts { get; } = [];

    /// <summary>Höhe der Klarschrift in Punkten (Fläche; 0 = keine).</summary>
    public int TextHeight { get; private set; }

    /// <summary>Zusatzcode: Elemente, Lage und Höhe der Striche.</summary>
    public int[]? AddOnRuns { get; private set; }

    /// <summary>Linke Kante des Zusatzcodes.</summary>
    public int AddOnX { get; private set; }

    /// <summary>Oberkante der Striche des Zusatzcodes.</summary>
    public int AddOnY { get; private set; }

    /// <summary>Höhe der Striche des Zusatzcodes.</summary>
    public int AddOnHeight { get; private set; }

    /// <summary>Höhe einer Modulzeile der Matrix in Punkten.</summary>
    public int RowHeight { get; private set; }

    /// <summary>Striche des Post-Barcodes.</summary>
    public List<Box> PostalBars { get; } = [];

    /// <summary>MaxiCode: Abstand der Sechsecke in Punkten (waagerecht) und die linke obere Ecke.</summary>
    public double HexUnit { get; private set; }

    /// <summary>Ruhezone links (Strichcode) bzw. rundum (Matrix) in Punkten.</summary>
    public int QuietLeft { get; private set; }

    /// <summary>Ruhezone rechts in Punkten.</summary>
    public int QuietRight { get; private set; }

    /// <summary>
    /// Berechnet die Lage. <paramref name="symbol"/> ist das gelungene Symbol, <paramref name="item"/> liefert Modul,
    /// Höhe, Verhältnis, Klarschrift, Ruhezonen, Trägerbalken, Leerraumkorrektur und Zeichenabstand.
    /// </summary>
    public static BarcodeLayout Create(BarcodeItem item, EncodedSymbol symbol, DotPitch dpi, bool twoDimensional)
    {
        var layout = new BarcodeLayout
        {
            Module = Math.Clamp(item.ModuleWidthDots, BarcodeItem.MinModuleDots, BarcodeItem.MaxModuleDots),
            Shape = symbol.Shape,
        };
        switch (symbol.Shape)
        {
            case SymbolShape.Hexagonal:
                layout.Hexagonal(item, dpi);
                break;
            case SymbolShape.Matrix when twoDimensional || symbol.Text is null:
                layout.Matrix(item, symbol, withText: false, dpi);
                break;
            case SymbolShape.Matrix:
                layout.Matrix(item, symbol, withText: true, dpi);
                break;
            default:
                layout.Linear(item, symbol, dpi);
                break;
        }
        return layout;
    }

    /// <summary>Höhe der Klarschrift mit Druckerschrift in Punkten (Spezifikation §6.2, wie 0.1).</summary>
    public static int DefaultTextHeight(int module) => Math.Max(module * 9, 18);

    /// <summary>Klarschrift-Höhe: eigene Schrift (mit dem Barcode skaliert, Bezug 0,25 mm Modulbreite) oder Standard.</summary>
    internal static int TextHeightOf(BarcodeItem item, int module, DotPitch dpi)
    {
        if (item.HumanReadableFont is not { } font) return DefaultTextHeight(module);
        double mm = double.IsFinite(font.HeightMm) && font.HeightMm > 0 ? font.HeightMm : 2.5;
        if (item.HumanReadableAutoScale) mm *= Units.ToMm(module, dpi) / 0.25;
        return Math.Max(4, Units.ToDots(Math.Clamp(mm, 0.5, 100), dpi));
    }

    private HumanReadablePosition Position(BarcodeItem item, EncodedSymbol symbol) =>
        symbol.Text is null ? HumanReadablePosition.None : Enum.IsDefined(item.HumanReadable) ? item.HumanReadable : HumanReadablePosition.Below;

    // ---------------- Strichcode und Post-Barcode ----------------

    private void Linear(BarcodeItem item, EncodedSymbol symbol, DotPitch dpi)
    {
        int m = Module;
        var position = Position(item, symbol);
        int text = position == HumanReadablePosition.None ? 0 : TextHeightOf(item, m, dpi);
        TextHeight = text;
        BarHeight = Math.Max(1, Units.ToDots(double.IsFinite(item.HeightMm) ? item.HeightMm : 15, dpi));

        if (symbol.Shape == SymbolShape.Postal)
        {
            var bars = symbol.Bars ?? [];
            Runs = [];
            BarsWidth = Math.Max(m, bars.Length * 2 * m - m);
        }
        else
        {
            Runs = Elements(symbol.Row, m, symbol.UsesRatio ? Ratio(item) : null, symbol.CharacterGaps, item.InterCharacterGap, item.SpaceCorrectionDots);
            BarsWidth = Math.Max(1, Runs.Sum());
        }

        // ITF-14/ITF-16 mit Trägerbalken: die Ruhezone (10 X) innerhalb der Balken ist Pflicht (GS1 General
        // Specifications), ohne sie liest kein Scanner das Symbol (ZPL-011); einstellbar ist sie dort nicht
        bool quiet = (item.QuietZones ?? false)
            || (item.Symbology is Symbology.Itf14 or Symbology.Itf16 && item.BearerBar != BearerBar.None);
        QuietLeft = quiet ? symbol.QuietLeft * m : 0;
        QuietRight = quiet ? symbol.QuietRight * m : 0;

        // EAN/UPC: Gruppen unter den Hälften, verlängerte Begrenzungsstriche (nur mit Klarschrift unten)
        bool below = position is HumanReadablePosition.Below or HumanReadablePosition.FloatingBelow;
        bool eanStyle = symbol.Ean is not null && below && (item.DescenderBars ?? true);
        int leftText = 0, rightText = 0;
        if (eanStyle)
        {
            var ean = symbol.Ean!;
            int columns = symbol.Columns;
            int minStart = Math.Min(0, ean.Groups.Min(g => g.Start));
            int maxEnd = Math.Max(columns, ean.Groups.Max(g => g.End));
            if (ean.LeftMarker) minStart = Math.Min(minStart, -7);
            if (ean.RightMarker) maxEnd = Math.Max(maxEnd, columns + 7);
            leftText = -minStart * m;
            rightText = (maxEnd - columns) * m;
        }

        // Zusatzcode rechts neben dem Hauptsymbol
        int addOnWidth = 0, addOnGap = 0;
        if (symbol.AddOn is { } addOn)
        {
            AddOnRuns = Elements(addOn, m, null, null, 1, item.SpaceCorrectionDots);
            addOnWidth = AddOnRuns.Sum();
            addOnGap = SymbolEncoder.AddOnGap * m;
            rightText = 0;
        }

        int bearer = item.BearerBar == BearerBar.None ? 0 : Math.Clamp(item.BearerBarThickness, 1, 10) * m;
        int frame = item.BearerBar == BearerBar.Frame ? bearer : 0;

        int left = frame + Math.Max(QuietLeft, leftText);
        int right = Math.Max(QuietRight, rightText) + frame;
        BarsX = left;
        int top = bearer + (position == HumanReadablePosition.Above ? text : 0);
        BarsY = top;
        int symbolRight = BarsX + BarsWidth + (addOnWidth > 0 ? addOnGap + addOnWidth : 0);
        Width = symbolRight + right;
        Height = top + BarHeight + bearer + (position == HumanReadablePosition.Below ? text : 0);

        if (symbol.Shape == SymbolShape.Postal) PostalLayout(symbol);

        if (bearer > 0)
        {
            // Trägerbalken umschließen Striche und Ruhezonen
            int x0 = frame, x1 = Width - frame;
            BearerBars.Add(new Box(x0 - frame, BarsY - bearer, x1 - x0 + 2 * frame, bearer));
            BearerBars.Add(new Box(x0 - frame, BarsY + BarHeight, x1 - x0 + 2 * frame, bearer));
            if (frame > 0)
            {
                BearerBars.Add(new Box(0, BarsY, frame, BarHeight));
                BearerBars.Add(new Box(Width - frame, BarsY, frame, BarHeight));
            }
            Extras.AddRange(BearerBars);
        }

        int textTop = position switch
        {
            HumanReadablePosition.Above => BarsY - bearer - text,
            HumanReadablePosition.FloatingAbove => -text,
            _ => BarsY + BarHeight + bearer,
        };
        bool outside = position is HumanReadablePosition.FloatingAbove or HumanReadablePosition.FloatingBelow;

        if (eanStyle)
        {
            var ean = symbol.Ean!;
            int extension = Math.Max(1, text / 2);
            foreach (var (start, end) in ean.Guards)
                foreach (var box in ModuleBoxes(symbol.Row, start, end, BarsX, BarsY + BarHeight, extension))
                    Extras.Add(box);
            foreach (var (groupText, start, end) in ean.Groups)
            {
                if (string.IsNullOrWhiteSpace(groupText)) continue;
                Texts.Add(new HriText(groupText.TrimEnd(), new Box(BarsX + start * m, textTop, (end - start) * m, text), HumanReadableAlign.Center, outside));
            }
            if (ean.LeftMarker) Texts.Add(new HriText("<", new Box(BarsX - 7 * m, textTop, 6 * m, text), HumanReadableAlign.Center, outside));
            if (ean.RightMarker && symbol.AddOn is null)
                Texts.Add(new HriText(">", new Box(BarsX + BarsWidth + m, textTop, 6 * m, text), HumanReadableAlign.Center, outside));
        }
        else if (text > 0 && symbol.Text is { Length: > 0 } hri)
        {
            string main = symbol.AddOn is null ? hri : hri[..^(symbol.AddOnText!.Length + 1)];
            var align = Enum.IsDefined(item.HumanReadableAlignment) ? item.HumanReadableAlignment : HumanReadableAlign.Center;
            Texts.Add(new HriText(main, new Box(BarsX, textTop, BarsWidth, text), align, outside));
        }

        if (AddOnRuns is not null)
        {
            AddOnX = BarsX + BarsWidth + addOnGap;
            // Ziffern des Zusatzcodes über seinen Strichen; die Striche enden unten wie die Begrenzungsstriche
            int addOnText = text > 0 ? text : 0;
            AddOnY = BarsY + addOnText;
            AddOnHeight = Math.Max(1, BarHeight - addOnText + (eanStyle ? Math.Max(1, text / 2) : 0));
            if (addOnText > 0 && symbol.AddOnText is { } digits)
                Texts.Add(new HriText(digits, new Box(AddOnX, BarsY, addOnWidth, addOnText), HumanReadableAlign.Center, false));
        }
    }

    /// <summary>Striche eines Post-Barcodes: Breite = Modul, Lücke = Modul; POSTNET/PLANET mit halben Strichen unten (40 %).</summary>
    private void PostalLayout(EncodedSymbol symbol)
    {
        int m = Module;
        var bars = symbol.Bars ?? [];
        int h = BarHeight;
        int third = Math.Max(1, (int)Math.Round(h / 3.0, MidpointRounding.AwayFromZero));
        int half = Math.Max(1, (int)Math.Round(h * 0.4, MidpointRounding.AwayFromZero));
        for (int i = 0; i < bars.Length; i++)
        {
            int x = BarsX + i * 2 * m;
            var (y, height) = symbol.HalfBars
                ? bars[i] == PostalBar.Full ? (0, h) : (h - half, half)
                : bars[i] switch
                {
                    PostalBar.Full => (0, h),
                    PostalBar.Ascender => (0, h - third),
                    PostalBar.Descender => (third, h - third),
                    _ => (third, Math.Max(1, h - 2 * third)),
                };
            PostalBars.Add(new Box(x, BarsY + y, m, height));
        }
    }

    // ---------------- Matrix ----------------

    private void Matrix(BarcodeItem item, EncodedSymbol symbol, bool withText, DotPitch dpi)
    {
        int m = Module;
        bool quiet = item.QuietZones ?? false;
        int q = quiet ? symbol.QuietAround * m : 0;
        QuietLeft = QuietRight = q;
        RowHeight = symbol.RowHeight == 1 ? m : Math.Max(1, (int)Math.Round(symbol.RowHeight * m, MidpointRounding.AwayFromZero));
        BarsWidth = symbol.Columns * m;
        BarHeight = symbol.Rows * RowHeight;
        var position = withText ? Position(item, symbol) : HumanReadablePosition.None;
        int text = position == HumanReadablePosition.None ? 0 : TextHeightOf(item, m, dpi);
        TextHeight = text;
        BarsX = q;
        BarsY = q + (position == HumanReadablePosition.Above ? text : 0);
        Width = 2 * q + BarsWidth;
        Height = 2 * q + BarHeight + (position is HumanReadablePosition.Above or HumanReadablePosition.Below ? text : 0);
        if (text > 0 && symbol.Text is { Length: > 0 } hri)
        {
            int textTop = position switch
            {
                HumanReadablePosition.Above => BarsY - text,
                HumanReadablePosition.FloatingAbove => -text,
                HumanReadablePosition.FloatingBelow => Height,
                _ => BarsY + BarHeight + q,
            };
            var align = Enum.IsDefined(item.HumanReadableAlignment) ? item.HumanReadableAlignment : HumanReadableAlign.Center;
            Texts.Add(new HriText(hri, new Box(BarsX, textTop, BarsWidth, text), align,
                position is HumanReadablePosition.FloatingAbove or HumanReadablePosition.FloatingBelow));
        }
    }

    // ---------------- MaxiCode ----------------

    /// <summary>Nennbreite eines MaxiCode-Symbols in mm (ISO/IEC 16023: 28,14 mm × 26,91 mm, feste Größe).</summary>
    internal const double MaxiCodeWidthMm = 28.14;

    private void Hexagonal(BarcodeItem item, DotPitch dpi)
    {
        // 30 Spalten, ungerade Zeilen um ein halbes Sechseck versetzt → 30,5 Einheiten Breite; 33 Zeilen im Abstand √3/2
        double width = Units.ToDots(MaxiCodeWidthMm, dpi);
        HexUnit = width / 30.5;
        bool quiet = item.QuietZones ?? false;
        int q = quiet ? (int)Math.Ceiling(HexUnit) : 0;
        QuietLeft = QuietRight = q;
        BarsX = BarsY = q;
        BarsWidth = (int)Math.Round(width);
        BarHeight = (int)Math.Ceiling(HexUnit * (32 * Math.Sqrt(3) / 2 + 2 / Math.Sqrt(3)));
        Width = BarsWidth + 2 * q;
        Height = BarHeight + 2 * q;
    }

    // ---------------- Hilfen ----------------

    private static double Ratio(BarcodeItem item) =>
        double.IsFinite(item.Ratio) ? Math.Clamp(item.Ratio, BarcodeItem.MinRatio, BarcodeItem.MaxRatio) : BarcodeItem.MaxRatio;

    /// <summary>
    /// Elemente einer Modulzeile in Punkten. Mit Verhältnis: das schmalste Element ist schmal, alle breiteren sind breit
    /// (Verhältnis × Modulbreite, gerundet, mindestens Modul + 1). Zeichenzwischenräume (Code 39) bekommen
    /// <paramref name="gap"/> × Modul, Lücken die Leerraumkorrektur zusätzlich.
    /// </summary>
    internal static int[] Elements(bool[] modules, int module, double? ratio, int[]? gaps, int gap, int spaceCorrection)
    {
        var lengths = new List<int>();
        int run = 1;
        for (int x = 1; x < modules.Length; x++)
        {
            if (modules[x] == modules[x - 1]) run++;
            else
            {
                lengths.Add(run);
                run = 1;
            }
        }
        if (modules.Length > 0) lengths.Add(run);
        int[] result;
        if (ratio is { } r && lengths.Count > 0)
        {
            int narrow = lengths.Min();
            int wide = WideDots(module, r);
            result = [.. lengths.Select(l => l > narrow ? wide : module)];
        }
        else result = [.. lengths.Select(l => l * module)];
        if (gaps is not null && gap > 1)
            foreach (int g in gaps)
                if (g < result.Length) result[g] = Math.Clamp(gap, 1, 5) * module;
        int correction = Math.Clamp(spaceCorrection, 0, 4);
        if (correction > 0)
            for (int i = 1; i < result.Length; i += 2) result[i] += correction;
        return result;
    }

    /// <summary>
    /// Breites Element in Punkten: das Verhältnis auf 0,1 gerundet (die Schrittweite von <c>^BY</c>) mal Modul,
    /// abgeschnitten, mindestens Modul + 1 (ZPL-008: der Drucker nimmt nur ganze Punkte und rundet nicht auf).
    /// Gerechnet wird in Zehnteln, damit kein Gleitkommafehler eine Stelle kostet.
    /// </summary>
    internal static int WideDots(int module, double ratio)
    {
        int tenths = (int)Math.Round(ratio * 10, MidpointRounding.AwayFromZero);
        return Math.Max(module + 1, tenths * module / 10);
    }

    /// <summary>
    /// Das Verhältnis für <c>^BY</c> in Zehnteln: das kleinste, das mit <paramref name="module"/> genau
    /// <see cref="WideDots"/> ergibt – abgeschnitten wie gerundet dieselbe Breite, soweit das Raster es zulässt.
    /// </summary>
    internal static int ZplRatioTenths(int module, double ratio)
    {
        int wide = WideDots(module, ratio);
        return Math.Clamp((wide * 10 + module - 1) / module, 20, 30);
    }

    /// <summary>Tatsächliches Verhältnis auf dem Druckerraster.</summary>
    internal static double ActualRatio(int module, double ratio) => WideDots(module, ratio) / (double)module;

    /// <summary>
    /// Flächen der Striche, die ganz zwischen den Modulen <paramref name="start"/> … <paramref name="end"/>
    /// (ausschließlich) liegen, ab <paramref name="y"/> mit <paramref name="height"/> – aus den Elementen, damit die
    /// Leerraumkorrektur mitzählt.
    /// </summary>
    private IEnumerable<Box> ModuleBoxes(bool[] row, int start, int end, int x0, int y, int height)
    {
        int module = 0, dots = 0, element = 0, x = 0;
        while (x < row.Length && element < Runs.Length)
        {
            int count = 1;
            while (x + count < row.Length && row[x + count] == row[x]) count++;
            if (row[x] && module >= start && module + count <= end) yield return new Box(x0 + dots, y, Runs[element], height);
            module += count;
            dots += Runs[element];
            x += count;
            element++;
        }
    }
}
