// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Text;
using System.Text.Json;
using Plakette.Core.Data;
using Plakette.Core.Extensibility;
using Plakette.Core.Format;
using Plakette.Core.Model;
using Plakette.Core.Printing.Languages;
using Plakette.Core.Rendering;
using Plakette.Core.Resources;

namespace Plakette.Core.Import.Printer;

/// <summary>Was ein Drucker bis zum Druckbefehl gesammelt hat: Objekte, Variablen und Zähler, Beispielwerte, Ausdehnung.</summary>
internal sealed class LabelBuffer
{
    /// <summary>Die Objekte in der Reihenfolge der Befehle.</summary>
    public List<LabelItem> Items { get; } = [];

    /// <summary>Variablen und Zähler des Etiketts.</summary>
    public List<Variable> Variables { get; } = [];

    /// <summary>Beispielwerte der Variablen (zum Messen).</summary>
    public Dictionary<string, string> Samples { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Rechter bzw. unterer Rand des Inhalts in Punkten (für die Größe ohne Angabe).</summary>
    public int MaxRight { get; set; }

    /// <inheritdoc cref="MaxRight"/>
    public int MaxBottom { get; set; }

    /// <summary>Kommentare der Datei.</summary>
    public StringBuilder Comments { get; } = new();

    /// <summary>Leert den Puffer (z. B. EPL2 <c>N</c>, TSPL <c>CLS</c>); Variablen bleiben.</summary>
    public void ClearImage()
    {
        Items.Clear();
        MaxRight = 0;
        MaxBottom = 0;
    }

    /// <summary>
    /// Tiefe Kopie (Objekte mit neuen Kennungen, Variablen über das Dateiformat); <paramref name="idMap"/> ordnet jeder alten
    /// Kennung (auch in Gruppen) die neue zu.
    /// </summary>
    public LabelBuffer Copy(out Dictionary<string, string> idMap)
    {
        var copy = new LabelBuffer { MaxRight = MaxRight, MaxBottom = MaxBottom };
        idMap = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var item in Items)
        {
            var clone = item.Clone();
            foreach (var (from, to) in ItemTree.SelfAndDescendants(item).Zip(ItemTree.SelfAndDescendants(clone))) idMap[from.Id] = to.Id;
            copy.Items.Add(clone);
        }
        copy.Variables.AddRange(Variables.Select(PrinterLabelBuilder.CopyVariable));
        foreach (var (key, value) in Samples) copy.Samples[key] = value;
        copy.Comments.Append(Comments);
        return copy;
    }
}

/// <summary>Einrichtung, die die Befehle einer Datei setzen; null = nicht genannt.</summary>
internal sealed class PrinterSetupState
{
    /// <summary>Breite bzw. Länge in Punkten.</summary>
    public int? WidthDots, HeightDots;

    /// <summary>Breite bzw. Länge in mm (Sprachen, die mm nennen, z. B. TSPL <c>SIZE</c>).</summary>
    public double? WidthMm, HeightMm;

    /// <summary>Material.</summary>
    public MediaType? Media;

    /// <summary>Schwärzung (Skala 0 … 30) bzw. Geschwindigkeit in Zoll/s.</summary>
    public int? Darkness, SpeedIps;

    /// <summary>Um 180° gedreht drucken.</summary>
    public bool Rotate180;

    /// <summary>Ursprung des Etiketts in Punkten.</summary>
    public int HomeX, HomeY;

    /// <summary>Kopie (gespeicherte Formulare behalten ihre Einrichtung).</summary>
    public PrinterSetupState Copy() => (PrinterSetupState)MemberwiseClone();
}

/// <summary>
/// Baut aus den Befehlen einer Datei das Dokument: Objekte in Punkten mit Lage wie der Drucker, Bericht mit Stelle,
/// Grenzen gegen Bomben (Objekte, Etiketten, Grafikdaten), Einrichtung und Bindung an die Druckersprache.
/// </summary>
internal sealed class PrinterLabelBuilder
{
    /// <summary>Größte Zahl der Etiketten einer Datei.</summary>
    public const int MaxLabels = 1000;

    /// <summary>Größte Zahl der Objekte eines Etiketts.</summary>
    public const int MaxItemsPerLabel = 20_000;

    /// <summary>Größte Zahl der Objekte aller Etiketten.</summary>
    public const int MaxItemsTotal = 200_000;

    /// <summary>Größte Zahl der Einträge im Bericht (danach eine Zusammenfassung).</summary>
    public const int MaxReportEntries = 5000;

    /// <summary>Größte Summe der Grafikdaten einer Datei in Punkten (Schutz vor Grafik-Bomben).</summary>
    public const long MaxGraphicDots = 2L * 1024 * 1024 * 1024;

    /// <summary>Größter Betrag einer Lage oder Größe in Punkten (weit über dem größten Etikett; schützt Rechnungen vor Überlauf).</summary>
    public const int MaxCoordinate = 1_000_000;

    /// <summary>Größte Länge des Inhalts eines Feldes in Zeichen (wie beim ZPL-Import).</summary>
    public const int MaxFieldData = 100_000;

    private readonly PrinterLanguage _language;
    private readonly bool _dpiGiven;
    private readonly ImportReport _report;
    private readonly HashSet<string> _once = new(StringComparer.Ordinal);
    private readonly long _graphicBudget;
    private long _graphicDots;
    private int _itemsTotal;
    private int _truncated;

    // Berichtseinträge je Kennung eines Objekts im Puffer, das noch in keinem Etikett steht (Stellen in report.Entries)
    private readonly Dictionary<string, List<int>> _pendingIds = new(StringComparer.Ordinal);

    /// <summary>Für eine Sprache, Auflösung und Bericht; <paramref name="graphicBudget"/> = Summe der Grafikpunkte (Tests: kleiner).</summary>
    public PrinterLabelBuilder(PrinterLanguage language, int dpi, bool dpiGiven, CultureInfo culture, ImportReport report, long graphicBudget = MaxGraphicDots)
    {
        _language = language;
        Dpi = dpi;
        _dpiGiven = dpiGiven;
        Culture = culture;
        _report = report;
        _graphicBudget = graphicBudget;
    }

    /// <summary>Das entstehende Dokument.</summary>
    public LabelDocument Document { get; } = new() { Labels = [] };

    /// <summary>Auflösung der Datei.</summary>
    public int Dpi { get; private set; }

    /// <summary>Kultur der Meldungen.</summary>
    public CultureInfo Culture { get; }

    /// <summary>Hat die Datei selbst die Auflösung genannt (dann gilt sie statt der Einstellung)?</summary>
    public bool DpiFromFile { get; private set; }

    /// <summary>Die Datei nennt ihre Auflösung (z. B. CPCL-Kopf); nur 203/300/600 dpi.</summary>
    public void SetDpiFromFile(int dpi)
    {
        if (!Units.SupportedDpi.Contains(dpi)) return;
        Dpi = dpi;
        DpiFromFile = true;
    }

    // ================= Bericht =================

    /// <summary>Ein Eintrag im Bericht; über der Grenze nur gezählt (Grenzen stehen immer darin).</summary>
    public void Add(ImportOutcome outcome, string code, string? location, string? itemId = null, params string[] arguments)
    {
        if (_report.Entries.Count >= MaxReportEntries && !code.StartsWith("limit.", StringComparison.Ordinal))
        {
            _truncated++;
            return;
        }
        _report.Add(outcome, code, location, itemId, arguments);
    }

    /// <summary>Ein Eintrag nur einmal je Datei und Werten (z. B. die angenommene Auflösung, eine ersetzte Schrift).</summary>
    public bool Once(ImportOutcome outcome, string code, string? location, params string[] arguments)
    {
        if (!_once.Add(code + "\0" + string.Join("\0", arguments))) return false;
        Add(outcome, code, location, null, arguments);
        return true;
    }

    /// <summary>Stelle in der Datei: Zeile und Befehl.</summary>
    public string Location(int line, string command) => string.Format(Culture, PrinterImportStrings.PrinterImport_Common_Location, line, command);

    /// <summary>Schließt den Bericht ab (gekürzte Einträge) und setzt den Dateinamen an allen Etiketten.</summary>
    public LabelDocument Finish(string sourceName)
    {
        // Nie gedruckte Objekte stehen in keinem Etikett: ihre Einträge zeigen auf kein Objekt
        foreach (var indexes in _pendingIds.Values)
            foreach (int index in indexes) _report.Entries[index] = _report.Entries[index] with { ItemId = null };
        _pendingIds.Clear();
        if (_truncated > 0) _report.Add(ImportOutcome.Missing, "report.truncated", null, null, Number(_truncated));
        foreach (var label in Document.Labels) label.OriginalFileName = sourceName;
        return Document;
    }

    /// <summary>Zahl ohne Kultur (für Berichtswerte).</summary>
    public static string Number(long value) => value.ToString(CultureInfo.InvariantCulture);

    /// <summary>mm mit höchstens zwei Nachkommastellen in der Kultur des Berichts.</summary>
    public string Mm2(double mm) => mm.ToString("0.##", Culture);

    /// <summary>Text für den Bericht gekürzt, Steuerzeichen als Leerzeichen.</summary>
    public static string Shorten(string text, int max = 40)
    {
        var clean = new string([.. text.Select(c => char.IsControl(c) ? ' ' : c)]);
        return clean.Length <= max ? clean : clean[..max] + "…";
    }

    // ================= Einheiten =================

    /// <summary>Punkte → mm im Punktraster der Datei (wie die Erzeuger aus 0.2: <see cref="Units.DotsPerMm(int)"/>).</summary>
    public double Mm(double dots) => Units.ToMm(dots, Dpi);

    /// <summary>mm → Punkte.</summary>
    public int Dots(double mm) => Units.ToDots(mm, Dpi);

    /// <summary>Liegt ein Wert (Lage oder Größe in Punkten) im erlaubten Bereich (<see cref="MaxCoordinate"/>)?</summary>
    public static bool InRange(double value) => Math.Abs(value) <= MaxCoordinate;

    /// <summary>
    /// Begrenzt den Inhalt eines Feldes auf <see cref="MaxFieldData"/> Zeichen: Ist er länger, wird der Beispielwert gekürzt
    /// als fester Text übernommen (Platzhalter gehen dabei verloren) und im Bericht genannt.
    /// </summary>
    public (string Content, string Sample) LimitField(string content, string sample, string location)
    {
        if (content.Length <= MaxFieldData && sample.Length <= MaxFieldData) return (content, sample);
        Add(ImportOutcome.Approximated, "field.truncated", location, null, Number(MaxFieldData));
        string cut = sample.Length > MaxFieldData ? sample[..MaxFieldData] : sample;
        return (Literal(cut), cut);
    }

    /// <summary>Ist die Grenze der Objekte erreicht? Dann einmal im Bericht und true (vor dem teuren Messen prüfen).</summary>
    public bool LimitReached(LabelBuffer buffer, string location)
    {
        if (buffer.Items.Count < MaxItemsPerLabel && _itemsTotal < MaxItemsTotal) return false;
        Once(ImportOutcome.Missing, "limit.items", location, Number(buffer.Items.Count >= MaxItemsPerLabel ? MaxItemsPerLabel : MaxItemsTotal));
        return true;
    }

    /// <summary>Kopie eines Puffers (z. B. ein abgerufenes Formular); die Berichtseinträge seiner Objekte folgen der Kopie.</summary>
    public LabelBuffer CopyBuffer(LabelBuffer buffer)
    {
        var copy = buffer.Copy(out var idMap);
        foreach (var (from, to) in idMap)
            if (_pendingIds.Remove(from, out var indexes)) _pendingIds[to] = indexes;
        return copy;
    }

    /// <summary>Text als Inhalt ohne Platzhalter: <c>{</c>, <c>}</c> und <c>&lt;</c> verdoppelt (wie der ZPL-Import).</summary>
    public static string Literal(string text) => Template.Escape(text).Replace("<", "<<", StringComparison.Ordinal);

    // ================= Objekte =================

    /// <summary>Hängt ein Objekt an (mit Grenzen) und trägt es in den Bericht ein; false = Grenze erreicht.</summary>
    public bool AddItem(LabelBuffer buffer, LabelItem item, int right, int bottom, string location, string code, params string[] arguments)
    {
        if (LimitReached(buffer, location)) return false;
        buffer.Items.Add(item);
        _itemsTotal++;
        buffer.MaxRight = Math.Max(buffer.MaxRight, right);
        buffer.MaxBottom = Math.Max(buffer.MaxBottom, bottom);
        int index = _report.Entries.Count;
        Add(ImportOutcome.Taken, code, location, item.Id, arguments);
        // Die Kennung gilt erst im Etikett: Emit schreibt sie auf die Kopie um, die das erste Etikett mit dem Objekt bekommt
        if (_report.Entries.Count > index) _pendingIds[item.Id] = [index];
        return true;
    }

    /// <summary>
    /// Ein gefüllter Balken <paramref name="w"/> × <paramref name="h"/> Punkte: lang und schmal als Linie, sonst als gefülltes
    /// Rechteck; <paramref name="erase"/> = weiß (löscht, was darunter liegt).
    /// </summary>
    public void Bar(LabelBuffer buffer, int x, int y, int w, int h, bool erase, string location)
    {
        if (w <= 0 || h <= 0)
        {
            Add(ImportOutcome.Missing, "syntax", location);
            return;
        }
        LabelItem item;
        if (Math.Min(w, h) * 3 <= Math.Max(w, h))
        {
            bool horizontal = w >= h;
            item = new LineItem
            {
                LengthMm = Mm(horizontal ? w : h),
                ThicknessMm = Mm(horizontal ? h : w),
                Angle = horizontal ? 0 : 90,
                Style = erase ? LineStyle.Erase : LineStyle.Solid,
            };
        }
        else
        {
            item = new RectangleItem
            {
                WidthMm = Mm(w),
                HeightMm = Mm(h),
                OutlineStyle = LineStyle.None,
                FillStyle = erase ? FillStyle.Erase : FillStyle.Solid,
            };
        }
        item.X = Mm(x);
        item.Y = Mm(y);
        AddItem(buffer, item, x + w, y + h, location, erase ? "erase" : item is LineItem ? "line" : "filled");
    }

    /// <summary>Ein Rahmen (Außenmaß <paramref name="w"/> × <paramref name="h"/>, Strichstärke <paramref name="t"/> nach innen).</summary>
    public void Box(LabelBuffer buffer, int x, int y, int w, int h, int t, int rounding, string location)
    {
        if (w <= 0 || h <= 0)
        {
            Add(ImportOutcome.Missing, "syntax", location);
            return;
        }
        t = Math.Clamp(t, 1, Math.Max(1, Math.Min(w, h)));
        if (t * 2 >= Math.Min(w, h))
        {
            Bar(buffer, x, y, w, h, false, location);
            return;
        }
        var item = new RectangleItem
        {
            X = Mm(x),
            Y = Mm(y),
            WidthMm = Mm(w),
            HeightMm = Mm(h),
            ThicknessMm = Mm(t),
            Rounding = Math.Clamp(rounding, 0, RectangleItem.MaxRounding),
        };
        AddItem(buffer, item, x + w, y + h, location, "box");
    }

    /// <summary>Bereich, in dem schwarz und weiß getauscht werden (XOR).</summary>
    public void Inverse(LabelBuffer buffer, int x, int y, int w, int h, string location)
    {
        if (w <= 0 || h <= 0)
        {
            Add(ImportOutcome.Missing, "syntax", location);
            return;
        }
        var item = new InverseItem { X = Mm(x), Y = Mm(y), WidthMm = Mm(w), HeightMm = Mm(h) };
        AddItem(buffer, item, x + w, y + h, location, "inverse");
    }

    /// <summary>Schräge Linie von (<paramref name="x1"/>, <paramref name="y1"/>) nach (<paramref name="x2"/>, <paramref name="y2"/>), Stärke <paramref name="t"/>.</summary>
    public void Diagonal(LabelBuffer buffer, int x1, int y1, int x2, int y2, int t, string location)
    {
        if (!InRange(x1) || !InRange(y1) || !InRange(x2) || !InRange(y2) || !InRange(t))
        {
            Add(ImportOutcome.Missing, "syntax", location);
            return;
        }
        t = Math.Max(1, t);
        long dx = (long)x2 - x1, dy = (long)y2 - y1;
        if (dx == 0 || dy == 0)
        {
            // Waagerecht bzw. senkrecht: ein Balken, die Stärke nach unten bzw. rechts
            Bar(buffer, Math.Min(x1, x2), Math.Min(y1, y2), dx == 0 ? t : (int)Math.Abs(dx), dy == 0 ? t : (int)Math.Abs(dy), false, location);
            return;
        }
        double angle = Math.Atan2(dy, dx) * 180 / Math.PI;
        if (angle < 0) angle += 360;
        if (angle >= 180) angle -= 180;
        var item = new LineItem
        {
            LengthMm = Mm(Math.Sqrt((double)dx * dx + (double)dy * dy)),
            ThicknessMm = Mm(t),
            Angle = Math.Round(angle, 2),
            X = Mm(Math.Min(x1, x2)),
            Y = Mm(Math.Min(y1, y2)),
        };
        AddItem(buffer, item, Math.Max(x1, x2) + t, Math.Max(y1, y2) + t, location, "diagonal");
    }

    /// <summary>Ellipse bzw. Kreis mit umschließendem Rechteck und Strichstärke.</summary>
    public void Ellipse(LabelBuffer buffer, int x, int y, int w, int h, int t, string location)
    {
        if (w <= 0 || h <= 0)
        {
            Add(ImportOutcome.Missing, "syntax", location);
            return;
        }
        var item = new EllipseItem { X = Mm(x), Y = Mm(y), WidthMm = Mm(w), HeightMm = Mm(h), ThicknessMm = Mm(Math.Max(1, t)) };
        if (t * 2 >= Math.Min(w, h))
        {
            item.FillStyle = FillStyle.Solid;
            item.OutlineStyle = LineStyle.None;
        }
        AddItem(buffer, item, x + w, y + h, location, w == h ? "circle" : "ellipse");
    }

    /// <summary>Darf eine Grafik dieser Größe noch angelegt werden (Budget, größtes Etikett)? Sonst Meldung und false.</summary>
    public bool ReserveGraphic(long width, long height, string location)
    {
        int maxWidth = Dots(LabelSetup.MaxWidthMm), maxHeight = Dots(LabelSetup.MaxHeightMm);
        if (width <= 0 || height <= 0)
        {
            Add(ImportOutcome.Missing, "graphic.invalid", location);
            return false;
        }
        if (width > maxWidth || height > maxHeight)
        {
            Add(ImportOutcome.Missing, "graphic.tooLarge", location, null, Number(width), Number(height), Number(maxWidth), Number(maxHeight));
            return false;
        }
        if (_graphicDots + width * height > _graphicBudget)
        {
            Once(ImportOutcome.Missing, "graphic.budget", location, Number(_graphicBudget / 1_000_000));
            return false;
        }
        _graphicDots += width * height;
        return true;
    }

    /// <summary>Ein 1-Bit-Bild als eingebettetes PNG (gleiche Daten nur einmal), Punkt für Punkt, Schwelle statt Rastern.</summary>
    public void Image(LabelBuffer buffer, PrinterBitmap bitmap, int x, int y, bool inverted, string location)
    {
        if (LimitReached(buffer, location)) return;
        string assetId = LabelAssets.Add(Document, bitmap.Png(), "image/png");
        var item = new ImageItem
        {
            AssetId = assetId,
            WidthMm = Mm(bitmap.Width),
            HeightMm = Mm(bitmap.Height),
            Fit = ImageFit.Stretch,
            DitherMode = DitherMode.Threshold,
            Threshold = 128,
            X = Mm(x),
            Y = Mm(y),
            Inverted = inverted,
        };
        AddItem(buffer, item, x + bitmap.Width, y + bitmap.Height, location, "graphic", Number(bitmap.Width), Number(bitmap.Height));
    }

    /// <summary>
    /// Ein Text in einer Schrift des Druckers: als Druckerschrift 0 mit der Zellhöhe <paramref name="cellHeight"/> und – wenn
    /// bekannt – so breit, dass jedes Zeichen <paramref name="cellWidth"/> Punkte einnimmt (die Zeichen selbst sind
    /// angenähert). <paramref name="quarterTurns"/> = Drehung im Uhrzeigersinn um den Anfangspunkt (<paramref name="x"/>,
    /// <paramref name="y"/>), der links oben am ungedrehten Text liegt.
    /// </summary>
    public TextItem? Text(LabelBuffer buffer, string content, string sample, int x, int y, int quarterTurns, int cellWidth, int cellHeight,
        bool reverse, string location, string? fontName)
    {
        if (LimitReached(buffer, location)) return null;
        (content, sample) = LimitField(content, sample, location);
        var item = new TextItem
        {
            Font = TextFont.Printer,
            Content = content,
            FontHeightMm = FontMm(Math.Max(1, cellHeight), location),
            Inverted = reverse,
        };
        string resolvedSample = sample;
        var (w, h) = Measure(item, buffer, resolvedSample);
        int longest = resolvedSample.Split('\n').Max(l => l.Length);
        if (cellWidth > 0 && w > 0 && longest > 0)
        {
            double target = (double)cellWidth * longest;
            item.FontWidthMm = Math.Clamp(item.FontHeightMm * target / w, TextItemBase.MinFontMm, TextItemBase.MaxFontMm);
            (w, h) = Measure(item, buffer, resolvedSample);
        }
        if (fontName is not null) Once(ImportOutcome.Approximated, "text.font", location, fontName);
        int q = ((quarterTurns % 4) + 4) % 4;
        item.Angle = q * 90;
        var (left, top, rw, rh) = Rotated(x, y, w, h, q);
        item.X = Mm(left);
        item.Y = Mm(top);
        return AddItem(buffer, item, left + rw, top + rh, location, "text", Shorten(resolvedSample)) ? item : null;
    }

    /// <summary>
    /// Ein Barcode; Lage wie <see cref="Text"/>: gedreht um den Anfangspunkt, der links oben am ungedrehten Code liegt.
    /// </summary>
    public BarcodeItem? Barcode(LabelBuffer buffer, BarcodeItem item, string sample, int x, int y, int quarterTurns, string location, string typeName)
    {
        if (LimitReached(buffer, location)) return null;
        (item.Content, sample) = LimitField(item.Content, sample, location);
        int q = ((quarterTurns % 4) + 4) % 4;
        item.Angle = 0;
        var (w, h) = Measure(item, buffer, sample);
        item.Angle = q * 90;
        var (left, top, rw, rh) = Rotated(x, y, w, h, q);
        item.X = Mm(left);
        item.Y = Mm(top);
        return AddItem(buffer, item, left + rw, top + rh, location, "barcode", typeName, Shorten(sample)) ? item : null;
    }

    /// <summary>Umschließendes Rechteck eines um den Anfangspunkt gedrehten Rechtecks <paramref name="w"/> × <paramref name="h"/>.</summary>
    internal static (int X, int Y, int W, int H) Rotated(int x, int y, int w, int h, int quarterTurns) => quarterTurns switch
    {
        1 => (x - h, y, h, w),
        2 => (x - w, y - h, w, h),
        3 => (x, y - w, h, w),
        _ => (x, y, w, h),
    };

    /// <summary>Größe eines Objekts ungedreht in Punkten, mit den Beispielwerten gemessen.</summary>
    private (int Width, int Height) Measure(LabelItem item, LabelBuffer buffer, string sample)
    {
        double angle = item.Angle;
        item.Angle = 0;
        try
        {
            var values = new Dictionary<string, string>(buffer.Samples, StringComparer.OrdinalIgnoreCase);
            string resolved = LabelRenderer.ResolveContent(item, new ResolvedLabel(values), out string? error);
            if (error is not null) resolved = sample;
            using var drawing = LabelLayout.Prepare(item, resolved, Dpi);
            return (Math.Max(1, drawing.Width), Math.Max(1, drawing.Height));
        }
        finally
        {
            item.Angle = angle;
        }
    }

    /// <summary>Schriftgröße in mm; außerhalb von 1 … 100 mm begrenzt (angenähert).</summary>
    private double FontMm(int dots, string location)
    {
        double mm = Mm(dots);
        if (mm >= TextItemBase.MinFontMm && mm <= TextItemBase.MaxFontMm) return mm;
        double clamped = Math.Clamp(mm, TextItemBase.MinFontMm, TextItemBase.MaxFontMm);
        Add(ImportOutcome.Approximated, "text.fontSize", location, null, Number(dots), Mm2(clamped));
        return clamped;
    }

    // ================= Etiketten =================

    /// <summary>
    /// Ein Etikett aus dem Puffer (Kopie: der Drucker behält seinen Puffer): Einrichtung aus <paramref name="setup"/>, ohne
    /// Größe geschätzt aus dem Inhalt, gebunden an die Sprache des Imports. null = Grenze erreicht.
    /// </summary>
    public LabelDefinition? Emit(LabelBuffer buffer, PrinterSetupState setup, string location, long quantity = 1, long copies = 1, string? name = null)
    {
        if (Document.Labels.Count >= MaxLabels)
        {
            Once(ImportOutcome.Missing, "limit.labels", null, Number(MaxLabels));
            return null;
        }
        var copy = buffer.Copy(out var idMap);
        // Berichtseinträge der Objekte, die zum ersten Mal in einem Etikett stehen, zeigen auf deren Kopie
        foreach (var (from, to) in idMap)
        {
            if (!_pendingIds.Remove(from, out var indexes)) continue;
            foreach (int index in indexes) _report.Entries[index] = _report.Entries[index] with { ItemId = to };
        }
        var label = new LabelDefinition { Pages = [new LabelPage()] };
        label.MainPage.Items.AddRange(copy.Items);
        label.Variables.AddRange(copy.Variables);
        label.Name = name ?? string.Format(Culture, PrinterImportStrings.PrinterImport_Common_LabelName, Document.Labels.Count + 1);
        if (copy.Comments.Length > 0) label.Comments = copy.Comments.ToString().TrimEnd('\n');
        ApplySetup(label.Setup, setup, copy, location);
        if (quantity * copies > 1)
        {
            label.Extra ??= [];
            label.Extra["x-" + PrinterLanguageCatalog.Find(_language)?.Key] = JsonSerializer.SerializeToElement(
                new Dictionary<string, long> { ["printQuantity"] = quantity, ["copies"] = copies });
            Add(ImportOutcome.Approximated, "quantity", location, null, Number(quantity * copies));
        }
        Document.Labels.Add(label);
        Add(ImportOutcome.Taken, "label", location, null, label.Name, Number(label.MainPage.Items.Count));
        return label;
    }

    private void ApplySetup(LabelSetup target, PrinterSetupState setup, LabelBuffer buffer, string location)
    {
        target.Dpi = Dpi;
        if (!_dpiGiven && !DpiFromFile) Once(ImportOutcome.Approximated, "setup.dpi", null, Number(Dpi));
        bool estimated = false;
        double width, height;
        if (setup.WidthMm is { } wm) width = wm;
        else if (setup.WidthDots is { } wd and > 0) width = Mm(wd);
        else
        {
            width = Mm(Math.Max(buffer.MaxRight + setup.HomeX, Dots(LabelSetup.MinWidthMm)));
            estimated = true;
        }
        if (setup.HeightMm is { } hm) height = hm;
        else if (setup.HeightDots is { } hd and > 0) height = Mm(hd);
        else
        {
            height = Mm(Math.Max(buffer.MaxBottom + setup.HomeY, Dots(LabelSetup.MinHeightMm)));
            estimated = true;
        }
        target.WidthMm = Clamp(width, LabelSetup.MinWidthMm, LabelSetup.MaxWidthMm, location);
        target.HeightMm = Clamp(height, LabelSetup.MinHeightMm, LabelSetup.MaxHeightMm, location);
        if (estimated) Add(ImportOutcome.Approximated, "setup.size", location, null, Mm2(target.WidthMm), Mm2(target.HeightMm));
        target.OffsetXMm = Clamp(Mm(Math.Max(0, setup.HomeX)), 0, LabelValidator.MaxOffsetMm, location);
        target.OffsetYMm = Clamp(Mm(Math.Max(0, setup.HomeY)), 0, LabelValidator.MaxOffsetMm, location);
        if (setup.Media is { } media) target.Media = media;
        if (setup.Darkness is { } darkness) target.Darkness = Math.Clamp(darkness, 0, LabelValidator.MaxDarkness);
        if (setup.SpeedIps is { } speed) target.SpeedIps = Math.Clamp(speed, LabelValidator.MinSpeedIps, LabelValidator.MaxSpeedIps);
        target.Rotate180 = setup.Rotate180;
        target.Printer = new PrinterBinding { Language = _language };
        // Angenähert, damit der Bericht erscheint: Drucker mit der Standardsprache ZPL bekämen sonst still diese Sprache (C1)
        Once(ImportOutcome.Approximated, "setup.language", null, PrinterLanguages.DisplayName(_language));
    }

    private double Clamp(double mm, double min, double max, string location)
    {
        if (mm >= min && mm <= max) return Math.Round(mm, 4);
        double clamped = Math.Clamp(mm, min, max);
        Add(ImportOutcome.Approximated, "setup.clamped", location, null, Mm2(mm), Mm2(clamped));
        return clamped;
    }

    /// <summary>Tiefe Kopie einer Variablen über das Dateiformat.</summary>
    internal static Variable CopyVariable(Variable variable) =>
        JsonSerializer.Deserialize<Variable>(JsonSerializer.SerializeToUtf8Bytes(variable, LabelFile.JsonOptions), LabelFile.JsonOptions)
        ?? throw new InvalidOperationException(nameof(variable));

    // ================= Zeichensätze =================

    /// <summary>Kodierung zu einer Codepage (65001 = UTF-8); unbekannt → null.</summary>
    public static Encoding? EncodingFor(int codePage)
    {
        if (codePage == 65001) return new UTF8Encoding(false, false);
        try
        {
            return CodePagesEncodingProvider.Instance.GetEncoding(codePage) ?? Encoding.GetEncoding(codePage);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>Latin-1-Zeichen (ein Byte je Zeichen) im Zeichensatz <paramref name="encoding"/> gelesen.</summary>
    public static string Decode(string raw, Encoding encoding) => encoding.GetString(Encoding.Latin1.GetBytes(raw));
}
