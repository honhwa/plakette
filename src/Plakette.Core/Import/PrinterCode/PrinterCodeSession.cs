// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Text;
using System.Text.Json;
using Plakette.Core.Data;
using Plakette.Core.Extensibility;
using Plakette.Core.Format;
using Plakette.Core.Model;
using Plakette.Core.Printing.Languages;
using Plakette.Core.Resources;

namespace Plakette.Core.Import.PrinterCode;

/// <summary>
/// Zustand eines Imports von Druckdaten (DPL, SBPL, cab JScript): Eingabe, Auflösung, Bericht mit Grenzen, das entstehende
/// Dokument und die gemeinsamen Bausteine der Etiketten (Objekte, Bilder, Einrichtung). Die Sprachen rechnen selbst in mm um
/// und geben fertige Lagen in mm.
/// </summary>
internal sealed class PrinterCodeSession
{
    /// <summary>Größte Zahl der Etiketten einer Datei.</summary>
    public const int MaxLabels = 1000;

    /// <summary>Größte Zahl der Objekte eines Etiketts.</summary>
    public const int MaxItemsPerLabel = 20_000;

    /// <summary>Größte Zahl der Objekte aller Etiketten.</summary>
    public const int MaxItemsTotal = 200_000;

    /// <summary>Größte Zahl der Einträge im Bericht (danach eine Zusammenfassung).</summary>
    public const int MaxReportEntries = 5000;

    /// <summary>Größte Länge der Daten eines Feldes in Zeichen.</summary>
    public const int MaxFieldData = 100_000;

    /// <summary>Größte Summe der entpackten Bilddaten einer Datei in Bytes (Schutz vor Bild-Bomben, SEC-017).</summary>
    public const long MaxDecodedBytes = 256L * 1024 * 1024;

    private readonly string _prefix;
    private readonly HashSet<string> _once = new(StringComparer.Ordinal);
    private int _truncated;
    private int _itemsTotal;

    public PrinterCodeSession(byte[] data, int dpi, bool dpiGiven, CultureInfo culture, ImportReport report, string prefix, PrinterLanguage language,
        string sourceName)
    {
        Data = data;
        Dpi = dpi;
        DpiGiven = dpiGiven;
        Culture = culture;
        Report = report;
        _prefix = prefix;
        Language = language;
        SourceName = sourceName;
    }

    /// <summary>Die Bytes der Datei.</summary>
    public byte[] Data { get; }

    /// <summary>Auflösung (aus der Einstellung bzw. 203; nennt die Datei sie, ändert die Sprache sie – die Datei gewinnt, eine abweichende Einstellung wird gemeldet).</summary>
    public int Dpi { get; set; }

    /// <summary>Hat der Benutzer die Auflösung eingestellt?</summary>
    public bool DpiGiven { get; }

    /// <summary>Kultur der Meldungen.</summary>
    public CultureInfo Culture { get; }

    /// <summary>Der Bericht.</summary>
    public ImportReport Report { get; }

    /// <summary>Die gelesene Sprache.</summary>
    public PrinterLanguage Language { get; }

    /// <summary>Name der Quelle.</summary>
    public string SourceName { get; }

    /// <summary>Das entstehende Dokument.</summary>
    public LabelDocument Document { get; } = new() { Labels = [] };

    /// <summary>Summe der bisher entpackten Bilddaten (gegen <see cref="MaxDecodedBytes"/>).</summary>
    public long DecodedBytes { get; set; }

    /// <summary>Wurde der Text-Inhalt der Datei als UTF-8 erkannt (sonst Latin-1)?</summary>
    public bool Utf8 { get; set; }

    // ================= Bericht =================

    /// <summary>Ein Eintrag; über <see cref="MaxReportEntries"/> nur noch gezählt (Grenzen stehen immer darin).</summary>
    public void Add(ImportOutcome outcome, string code, string? location, string? itemId = null, params string[] arguments)
    {
        if (Report.Entries.Count >= MaxReportEntries && !code.StartsWith("limit.", StringComparison.Ordinal))
        {
            _truncated++;
            return;
        }
        Report.Add(outcome, code, location, itemId, arguments);
    }

    /// <summary>Ein Eintrag nur einmal je Datei und Code.</summary>
    public bool Once(ImportOutcome outcome, string code, string? location, params string[] arguments)
    {
        if (!_once.Add(code)) return false;
        Add(outcome, code, location, null, arguments);
        return true;
    }

    /// <summary>Stelle in der Datei: Zeile bzw. Befehlsnummer und Befehl.</summary>
    public string Location(int line, string command) => string.Format(Culture, Text("Location"), line, Shorten(command, 40));

    /// <summary>Stelle in einem Etikett.</summary>
    public string Location(int label, int line, string command) => string.Format(Culture, Text("LocationLabel"), label, line, Shorten(command, 40));

    /// <summary>Ein Text des Importers (Schlüssel ohne Präfix).</summary>
    public string Text(string name) => PrinterImportStrings.ResourceManager.GetString(_prefix + name, Culture) ?? _prefix + name;

    /// <summary>Schließt den Bericht ab und prüft, dass es ein Etikett gibt.</summary>
    /// <exception cref="LabelImportException">Kein Etikett in der Datei.</exception>
    public LabelDocument Finish()
    {
        if (Document.Labels.Count == 0)
            throw new LabelImportException(string.Format(Culture, Text("Error_NoLabel"), SourceName));
        if (_truncated > 0) Report.Add(ImportOutcome.Missing, "report.truncated", null, null, Number(_truncated));
        foreach (var label in Document.Labels) label.OriginalFileName = SourceName;
        return Document;
    }

    // ================= Etiketten und Objekte =================

    /// <summary>Ein neues Etikett, gebunden an die gelesene Sprache.</summary>
    public static LabelDefinition NewLabel(PrinterLanguage language, int dpi) => new()
    {
        Pages = [new LabelPage()],
        Setup = { Dpi = dpi, Printer = new PrinterBinding { Language = language } },
    };

    /// <summary>Nimmt ein fertiges Etikett auf (Grenze <see cref="MaxLabels"/>); false, wenn die Grenze erreicht ist.</summary>
    public bool AddLabel(LabelDefinition label, int number, int quantity, string location)
    {
        if (Document.Labels.Count >= MaxLabels)
        {
            Once(ImportOutcome.Missing, "limit.labels", null, Number(MaxLabels));
            return false;
        }
        label.Id = "label-" + (Document.Labels.Count + 1).ToString(CultureInfo.InvariantCulture);
        label.Name = string.Format(Culture, Text("LabelName"), number);
        if (quantity > 1)
        {
            label.Extra ??= [];
            label.Extra["x-" + JsonNamingPolicy.CamelCase.ConvertName(Language.ToString())] =
                JsonSerializer.SerializeToElement(new Dictionary<string, int> { ["printQuantity"] = quantity });
            Add(ImportOutcome.Approximated, "quantity", location, null, Number(quantity));
        }
        Document.Labels.Add(label);
        Add(ImportOutcome.Taken, "label", location, null, label.Name, Number(label.MainPage.Items.Count));
        return true;
    }

    /// <summary>Hängt ein Objekt an (Grenzen je Etikett und Datei); false, wenn eine Grenze erreicht ist.</summary>
    public bool AddItem(LabelDefinition label, LabelItem item, string location, ImportOutcome outcome, string code, params string[] arguments)
    {
        var items = label.MainPage.Items;
        if (items.Count >= MaxItemsPerLabel || _itemsTotal >= MaxItemsTotal)
        {
            Once(ImportOutcome.Missing, "limit.items", location, Number(items.Count >= MaxItemsPerLabel ? MaxItemsPerLabel : MaxItemsTotal));
            return false;
        }
        item.Id = "i" + (items.Count + 1).ToString(CultureInfo.InvariantCulture);
        items.Add(item);
        _itemsTotal++;
        Add(outcome, code, location, item.Id, arguments);
        return true;
    }

    /// <summary>Ein 1-Bit-Bild als eingebettetes PNG (gleiche Daten nur einmal), Punkt für Punkt mit fester Schwelle.</summary>
    public ImageItem Image(MonoBitmap bitmap, double xMm, double yMm, double widthMm, double heightMm, string? name)
    {
        string assetId = LabelAssets.Add(Document, PrinterCodeImages.Png(bitmap), "image/png", name);
        return new ImageItem
        {
            AssetId = assetId,
            X = xMm,
            Y = yMm,
            WidthMm = widthMm,
            HeightMm = heightMm,
            Fit = ImageFit.Stretch,
            DitherMode = DitherMode.Threshold,
            Threshold = 128,
        };
    }

    /// <summary>
    /// Ein Text in der skalierbaren Druckerschrift „0“ (die Schriften der Drucker gibt es in Plakette nicht; sie werden
    /// durch Höhe und Breite angenähert).
    /// </summary>
    public static TextItem Text(string content, double xMm, double yMm, double heightMm, double? widthMm) => new()
    {
        Content = Literal(content),
        X = xMm,
        Y = yMm,
        Font = TextFont.Printer,
        PrinterFont = "0",
        FontHeightMm = Math.Clamp(heightMm, 0.1, LabelValidator.MaxSizeMm),
        FontWidthMm = widthMm is { } w ? Math.Clamp(w, 0.1, LabelValidator.MaxSizeMm) : null,
    };

    /// <summary>Wörtlicher Text als Inhalt: geschweifte Klammern und „&lt;“ maskiert (sonst Platzhalter bzw. Funktion).</summary>
    public static string Literal(string text) => Template.Escape(text).Replace("<", "<<", StringComparison.Ordinal);

    /// <summary>Ein Zähler als Inhalt: Startwert aus den Ziffern am Ende von <paramref name="start"/> (Text davor als Präfix).</summary>
    public string Counter(LabelDefinition label, string start, long step, int repeat, string location, int trailingFixed = 0)
    {
        string fixedTail = trailingFixed > 0 && trailingFixed < start.Length ? start[^trailingFixed..] : "";
        string head = fixedTail.Length > 0 ? start[..^trailingFixed] : start;
        int digitsStart = head.Length;
        while (digitsStart > 0 && char.IsAsciiDigit(head[digitsStart - 1])) digitsStart--;
        string prefix = head[..digitsStart], digits = head[digitsStart..];
        var counter = new CounterVariable
        {
            Name = "Counter" + (label.Variables.OfType<CounterVariable>().Count() + 1).ToString(CultureInfo.InvariantCulture),
            Start = digits.Length > 0 && long.TryParse(digits.Length > 18 ? digits[^18..] : digits, NumberStyles.None, CultureInfo.InvariantCulture, out long value) ? value : 1,
            Step = step == 0 ? 1 : step,
            RepeatEach = Math.Max(1, repeat),
            Digits = Math.Min(digits.Length, CounterVariable.MaxDigits),
            Prefix = prefix.Length > 0 ? prefix : null,
            Suffix = fixedTail.Length > 0 ? fixedTail : null,
        };
        label.Variables.Add(counter);
        Add(ImportOutcome.Taken, "counter", location, null, counter.Name);
        return Template.Placeholder(counter.Name);
    }

    /// <summary>
    /// Größe des Etiketts in mm, begrenzt auf die Grenzen der Einrichtung (gemeldet); <paramref name="estimated"/> = aus dem
    /// Inhalt geschätzt (gemeldet).
    /// </summary>
    public void Size(LabelSetup setup, double widthMm, double heightMm, bool estimated, string location)
    {
        setup.WidthMm = Clamp(widthMm, LabelSetup.MinWidthMm, LabelSetup.MaxWidthMm, location);
        setup.HeightMm = Clamp(heightMm, LabelSetup.MinHeightMm, LabelSetup.MaxHeightMm, location);
        if (estimated) Add(ImportOutcome.Approximated, "setup.size", location, null, Mm2(setup.WidthMm), Mm2(setup.HeightMm));
    }

    private double Clamp(double mm, double min, double max, string location)
    {
        if (!double.IsFinite(mm)) mm = min;
        double clamped = Math.Clamp(mm, min, max);
        if (Math.Abs(clamped - mm) > 1e-9) Add(ImportOutcome.Approximated, "setup.clamped", location, null, Mm2(mm), Mm2(clamped));
        return clamped;
    }

    /// <summary>Meldet einmal je Datei die angenommene Auflösung, wenn weder Einstellung noch Datei sie nennen.</summary>
    public void AssumedDpi()
    {
        if (!DpiGiven) Once(ImportOutcome.Approximated, "setup.dpi", null, Number(Dpi));
    }

    // ================= Text der Datei =================

    /// <summary>
    /// Text aus den Bytes: UTF-8, wenn die ganze Datei gültiges UTF-8 mit Zeichen über 127 ist (<see cref="Utf8"/>), sonst
    /// Latin-1. Steuerzeichen werden zu Leerzeichen.
    /// </summary>
    public string Decode(ReadOnlySpan<byte> bytes)
    {
        string text = Utf8 ? Encoding.UTF8.GetString(bytes) : Encoding.Latin1.GetString(bytes);
        return string.Create(text.Length, text, (span, source) =>
        {
            for (int i = 0; i < source.Length; i++) span[i] = char.IsControl(source[i]) ? ' ' : source[i];
        });
    }

    /// <summary>Stellt fest, ob die Datei als UTF-8 gelesen wird (meldet einmal die gewählte Kodierung, wenn sie zählt).</summary>
    public void DetectEncoding(ReadOnlySpan<byte> textBytes)
    {
        bool high = false;
        foreach (byte b in textBytes)
        {
            if (b >= 0x80)
            {
                high = true;
                break;
            }
        }
        if (!high) return;
        try
        {
            _ = new UTF8Encoding(false, true).GetCharCount(textBytes);
            Utf8 = true;
        }
        catch (DecoderFallbackException)
        {
            Utf8 = false;
        }
        Once(ImportOutcome.Approximated, "encoding", null, Utf8 ? "UTF-8" : "ISO-8859-1");
    }

    // ================= Zahlen =================

    /// <summary>Eine ganze Zahl invariant.</summary>
    public static string Number(long value) => value.ToString(CultureInfo.InvariantCulture);

    /// <summary>mm mit zwei Stellen in der Kultur des Berichts.</summary>
    public string Mm2(double mm) => mm.ToString("0.##", Culture);

    /// <summary>Text gekürzt, Steuerzeichen als Leerzeichen.</summary>
    public static string Shorten(string text, int max)
    {
        var clean = new string([.. text.Select(c => char.IsControl(c) ? ' ' : c)]);
        return clean.Length <= max ? clean : clean[..max] + "…";
    }
}
