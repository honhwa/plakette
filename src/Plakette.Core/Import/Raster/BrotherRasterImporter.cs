// SPDX-License-Identifier: MIT
using System.Globalization;
using Plakette.Core.Extensibility;
using Plakette.Core.Model;
using Plakette.Core.Printing.Languages;
using Plakette.Core.Resources;

namespace Plakette.Core.Import.Raster;

/// <summary>
/// Eingebauter Import von Brother-Rasterdaten (Spezifikation §7 C18c): Brother QL-Raster (QL-800/810W/820NWB) und Brother
/// P-touch-Raster (PT-E550W/P750W/P710BT), z. B. „Druck in Datei“ von Plakette (<c>.bin</c>). Jede Seite wird ein
/// Etikett mit <b>einem</b> 1-Bit-Bild in Originalgröße an der Stelle des Druckbereichs; Druckersprache, Medium bzw. Band,
/// Länge und Schneiden kommen aus den Steuerbefehlen. Gleiche aufeinanderfolgende Seiten (Kopien) werden ein Etikett. Nur
/// lesen: kein Befehl wird ausgeführt oder an einen Drucker gesendet; was nicht übernommen wird, steht im Bericht.
/// </summary>
/// <remarks>
/// <para>
/// Quellen: Brother, „Software Developer's Manual – Raster Command Reference QL-800/810W/820NWB“, Version 1.01 („QL“), und
/// „Software Developer's Manual – Raster Command Reference PT-E550W/P750W/P710BT“, Version 1.02 („PT“), je §2.3 (Seite,
/// Medien, Rasterzeile) und §4 (Befehle); Medien- und Bandtabelle wie beim Erzeuger (<see cref="BrotherQlMedia"/>,
/// <see cref="BrotherPtMedia"/>). Die Bildrichtung ist die Umkehrung der Herleitung im jeweiligen Erzeuger
/// (<c>BrotherQlWriter</c>, <c>BrotherPtWriter</c>): QL – erste Rasterzeile = oberste Zeile des Druckbereichs, die Bits
/// einer Zeile von den rechten Randnadeln über den Druckbereich vom rechten zum linken Rand; P-touch – erste Rasterzeile =
/// linke Spalte des Druckbereichs, die Bits von den Nadeln für den rechten Rand über den Druckbereich von oben nach unten.
/// So ergibt „Etikett drucken → importieren → wieder drucken“ dieselben Rasterzeilen.
/// </para>
/// <para>
/// Einstellungen (<see cref="ImportOptions.Settings"/>): <c>dpi</c> = Auflösung der P-touch-Etiketten (203, 300, 600; der
/// Kopf druckt immer mit 180 dpi, die Auflösung zählt nur für Druckerschriften und Muster); QL-Etiketten haben immer 300 dpi.
/// <c>label</c> = nur dieses Etikett (ab 1) übernehmen.
/// </para>
/// </remarks>
public sealed class BrotherRasterImporter : ILabelImporter, IImportMessages
{
    /// <summary>Kennung des Importers.</summary>
    public const string ImporterId = "brotherRaster";

    /// <summary>Schlüssel der Einstellung für die Auflösung der P-touch-Etiketten.</summary>
    public const string DpiSetting = "dpi";

    /// <summary>Schlüssel der Einstellung für die Auswahl eines Etiketts.</summary>
    public const string LabelSetting = "label";

    /// <summary>Größte Datei in Bytes (höchstens <see cref="ImportOptions.MaxInputBytes"/>).</summary>
    public const long MaxRasterFileBytes = 64L * 1024 * 1024;

    /// <summary>Vorschub der QL-Endlosbänder in Punkten (QL §2.3.3, wie <see cref="BrotherQlMedia.ContinuousFeedDots"/>).</summary>
    private const int QlFeed = BrotherQlMedia.ContinuousFeedDots;

    /// <inheritdoc/>
    public string Id => ImporterId;

    /// <inheritdoc/>
    public string DisplayName => PrinterImportStrings.PrinterImport_Raster_DisplayName;

    /// <inheritdoc/>
    /// <remarks>
    /// Nur <c>.bin</c> (Endung von „Druck in Datei“ beider Sprachen). <c>.prn</c> nicht: Druckdaten in eine Datei mit einer
    /// Endung, die ein anderer Importer als ZPL öffnet, lehnt „Druck in Datei“ ab (<see cref="PrintToFile.IsLabelTarget"/>).
    /// </remarks>
    public IReadOnlyList<string> Extensions { get; } = [".bin"];

    /// <inheritdoc/>
    public IImportMessages? Messages => this;

    /// <summary>Meldet den Importer im Katalog an (beim Start der App, in Tests).</summary>
    public static void Register(ModuleCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        catalog.AddImporter(new BrotherRasterImporter());
    }

    /// <inheritdoc/>
    /// <remarks>Am Inhalt erkannt (<see cref="BrotherRasterReader.LooksLikeRaster"/>), nicht an der Endung allein.</remarks>
    public bool CanImport(string fileName, ReadOnlySpan<byte> header) => BrotherRasterReader.LooksLikeRaster(header);

    /// <inheritdoc/>
    public ImportResult Import(Stream input, string sourceName, ImportOptions options, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(options);
        var culture = options.Culture ?? CultureInfo.CurrentUICulture;
        byte[] data = ImportFiles.ReadAll(input, Math.Min(options.MaxInputBytes, MaxRasterFileBytes), sourceName, culture);
        int? dpiSetting = ImportFiles.Dpi(options, DpiSetting, culture, ImportFiles.Text(nameof(PrinterImportStrings.PrinterImport_Raster_Error_Dpi), culture));

        var report = new ImportReport(Id, sourceName);
        var capped = new CappedReport((outcome, code, location, itemId, arguments) => report.Add(outcome, code, location, itemId, arguments));
        if (!BrotherRasterReader.LooksLikeRaster(data.AsSpan(0, Math.Min(data.Length, LabelImport.HeaderBytes))))
            throw new LabelImportException(string.Format(culture, ImportFiles.Text(nameof(PrinterImportStrings.PrinterImport_Raster_Error_NotRaster), culture), sourceName));

        var document = new LabelDocument { Labels = [] };
        try
        {
            var reader = BrotherRasterReader.Read(data, culture, capped, cancellationToken);
            new Builder(document, capped, culture, sourceName, dpiSetting).Build(reader);
            capped.Finish(culture);
        }
        catch (Exception ex) when (ex.GetType() == typeof(Exception) || ex is InvalidOperationException or ArgumentException or InsufficientMemoryException)
        {
            // SEC-017: Skia meldet fehlenden Speicher für ein Bild als System.Exception – ein Fehler der Datei, kein Absturz
            System.Diagnostics.Trace.TraceWarning($"Plakette: Import der Rasterdaten „{sourceName}“ abgebrochen: {ex.GetType().Name} {ex.Message}");
            throw new LabelImportException(string.Format(culture, ImportFiles.Text(nameof(PrinterImportStrings.PrinterImport_Raster_Error_Resources), culture), sourceName), ex);
        }
        if (document.Labels.Count == 0)
            throw new LabelImportException(string.Format(culture, ImportFiles.Text(nameof(PrinterImportStrings.PrinterImport_Raster_Error_Empty), culture), sourceName));
        ImportFiles.SelectLabel(document, options, LabelSetting, culture, ImportFiles.Text(nameof(PrinterImportStrings.PrinterImport_Raster_Error_Label), culture));
        return new ImportResult(document, report);
    }

    /// <inheritdoc/>
    public string? Format(string code, IReadOnlyList<string> arguments, CultureInfo culture) =>
        ImportFiles.Format("PrinterImport_Raster_Report_", code, arguments, culture);

    /// <summary>Alle Codes des Berichts (Tests prüfen, dass jeder einen Text in allen Sprachen hat).</summary>
    internal static IReadOnlyList<string> Codes { get; } =
    [
        "label", "image", "pages.repeated", "page.empty", "medium.unknown", "tape.unknown", "margin", "lines.count", "raster.margin",
        "raster.cropped", "length", "highResolution", "twoColor", "mirror", "halfCut", "specialTape", "cut.everyN", "cut.endOfJob",
        "cut.count", "cut.chain", "compression", "rasterParameter", "mode", "unknown", "truncated", "noEnd", "mixed", "limit.pages",
        "limit.raster", "limit.report", "repeated", "line.long", "dpi.assumed",
    ];

    /// <summary>Macht aus den gelesenen Seiten die Etiketten.</summary>
    /// <param name="dpiSetting">Einstellung <c>dpi</c> für P-touch-Etiketten; null = 203 dpi mit Hinweis.</param>
    private sealed class Builder(LabelDocument document, CappedReport report, CultureInfo culture, string sourceName, int? dpiSetting)
    {
        private readonly int _ptDpi = dpiSetting ?? Units.SupportedDpi[0];
        private BrotherRasterPage? _last;
        private LabelDefinition? _lastLabel;
        private int _repeats;

        public void Build(BrotherRasterReader reader)
        {
            // P-touch nennt keine Auflösung des Etiketts (der Kopf druckt 180 dpi): ohne Einstellung 203 dpi, einmal gemeldet
            if (reader.Kind == BrotherRasterKind.Pt && dpiSetting is null && reader.Pages.Any(p => p.Lines.Count > 0))
                Add(ImportOutcome.Approximated, "dpi.assumed", null, Number(_ptDpi), Number(BrotherPtMedia.Dpi));
            foreach (var page in reader.Pages)
            {
                if (page.Lines.Count == 0)
                {
                    Add(ImportOutcome.Missing, "page.empty", Page(page.Number));
                    continue;
                }
                if (_last is not null && Same(_last, page))
                {
                    _repeats++;
                    continue;
                }
                FlushRepeats();
                var label = reader.Kind == BrotherRasterKind.Ql ? Ql(page) : Pt(page);
                document.Labels.Add(label);
                _last = page;
                _lastLabel = label;
            }
            FlushRepeats();
        }

        /// <summary>Gleiche Seiten hintereinander (Kopien): ein Etikett, Hinweis auf die Menge.</summary>
        private void FlushRepeats()
        {
            if (_repeats > 0 && _last is not null && _lastLabel is not null)
                Add(ImportOutcome.Approximated, "pages.repeated", Page(_last.Number), Number(_last.Number), Number(_last.Number + _repeats), Number(_repeats + 1));
            _repeats = 0;
        }

        /// <summary>Gleiche Steuerwerte (ohne Seitenzähler n9 von <c>ESC i z</c>) und gleiche Rasterzeilen.</summary>
        private static bool Same(BrotherRasterPage a, BrotherRasterPage b)
        {
            if (a.Various != b.Various || a.CutEvery != b.CutEvery || a.Expanded != b.Expanded || a.Margin != b.Margin || a.TwoColor != b.TwoColor) return false;
            if (a.PrintInfo is null != b.PrintInfo is null) return false;
            if (a.PrintInfo is { } x && !x.AsSpan(0, 4).SequenceEqual(b.PrintInfo!.AsSpan(0, 4))) return false;
            if (a.Lines.Count != b.Lines.Count || a.DroppedLines != b.DroppedLines) return false;
            for (int i = 0; i < a.Lines.Count; i++)
                if (!a.Lines[i].AsSpan().SequenceEqual(b.Lines[i])) return false;
            return true;
        }

        // ================= Brother QL =================

        private LabelDefinition Ql(BrotherRasterPage page)
        {
            string where = Page(page.Number);
            var medium = FindMedium(page.PrintInfo);
            if (medium is null)
            {
                medium = BrotherQlMedia.All.First(m => !m.DieCut && m.NominalWidthMm == 62);
                Add(ImportOutcome.Approximated, "medium.unknown", where, Info(page.PrintInfo, 2), Info(page.PrintInfo, 3), medium.DisplayName);
            }
            byte expanded = page.Expanded ?? 0x08;
            // QL §4 „ESC i K“ Bit 7 (40h): 600 dpi in Vorschubrichtung – eine Rasterzeile ist dann einen halben Punkt hoch
            bool high = (expanded & 0x40) != 0;
            int perDot = high ? 2 : 1;
            if (high) Add(ImportOutcome.Approximated, "highResolution", where);
            if (page.TwoColor || (expanded & 0x01) != 0) Add(ImportOutcome.Approximated, "twoColor", where);

            int lines = page.Lines.Count;
            int cropped = page.DroppedLines;
            int maxLines = medium.DieCut ? medium.PrintLengthDots * perDot : (BrotherQlLength(BrotherQlMedia.MaxContinuousMm) - 2 * QlFeed) * perDot;
            if (lines > maxLines)
            {
                cropped += lines - maxLines;
                lines = maxLines;
            }
            if (cropped > 0) Add(ImportOutcome.Missing, "raster.cropped", where, Number(cropped));
            CheckLineCount(page, where);
            if (!medium.DieCut && page.Margin is { } margin && margin != QlFeed) Add(ImportOutcome.Approximated, "margin", where, Number(margin), Number(QlFeed));

            var setup = new LabelSetup
            {
                Dpi = BrotherQlMedia.Dpi,
                WidthMm = medium.NominalWidthMm,
                Media = medium.DieCut ? MediaType.Gap : MediaType.Continuous,
                Printer = new PrinterBinding { Language = PrinterLanguage.BrotherQl },
            };
            if (medium.DieCut) setup.HeightMm = medium.NominalLengthMm;
            else
            {
                // QL §2.3.2 (a): Länge = Druckbereich + zweimal Vorschub (wie im Erzeuger)
                int dots = (lines + perDot - 1) / perDot + 2 * QlFeed;
                double mm = QlMm(dots);
                if (mm < BrotherQlMedia.MinContinuousMm)
                {
                    Add(ImportOutcome.Approximated, "length", where, Mm(mm), Mm(BrotherQlMedia.MinContinuousMm), Mm(BrotherQlMedia.MaxContinuousMm), Mm(BrotherQlMedia.MinContinuousMm));
                    mm = BrotherQlMedia.MinContinuousMm;
                }
                setup.HeightMm = Round(mm);
            }
            QlCutter(page, setup, where);

            // Bits einer Zeile: erst die rechten Randnadeln, dann der Druckbereich vom rechten zum linken Rand
            int width = medium.PrintWidthDots, right = medium.RightPins;
            int marginDots = 0;
            var image = new bool[lines, width];
            for (int row = 0; row < lines; row++)
            {
                var line = page.Lines[row];
                for (int bit = 0; bit < BrotherRasterReader.QlLineBytes * 8; bit++)
                {
                    if ((line[bit >> 3] & (0x80 >> (bit & 7))) == 0) continue;
                    int column = bit - right;
                    if (column < 0 || column >= width)
                    {
                        marginDots++;
                        continue;
                    }
                    image[row, width - 1 - column] = true;
                }
            }
            if (marginDots > 0) Add(ImportOutcome.Missing, "raster.margin", where, Number(marginDots));

            var label = NewLabel(page, setup, medium.DisplayName);
            AddImage(label, image, QlMm(medium.WidthOffsetDots), QlMm(medium.LengthOffsetDots), QlMm(width), lines * 25.4 / (BrotherQlMedia.Dpi * perDot), where);
            return label;
        }

        /// <summary>Das Medium aus <c>ESC i z</c> (QL §4: n2 Medientyp, n3 Breite, n4 Länge in mm); null = keins der Tabelle.</summary>
        private static QlMedium? FindMedium(byte[]? info)
        {
            if (info is null || info[2] == 0) return null;
            bool dieCut = (info[0] & 0x02) != 0 ? info[1] == 0x0B : info[3] != 0;
            return BrotherQlMedia.All.FirstOrDefault(m => m.DieCut == dieCut && m.NominalWidthMm == info[2] && (!dieCut || m.NominalLengthMm == info[3]));
        }

        /// <summary>
        /// QL §4 „ESC i M“ Bit 7 (40h) Auto-Schnitt, „ESC i A“ alle n, „ESC i K“ Bit 4 (08h) Schnitt am Ende (ab Werk an) –
        /// die Umkehrung des Erzeugers.
        /// </summary>
        private void QlCutter(BrotherRasterPage page, LabelSetup setup, string where)
        {
            bool auto = (page.Various & 0x40) != 0;
            bool atEnd = page.Expanded is not { } expanded || (expanded & 0x08) != 0;
            if (auto)
            {
                int count = page.CutEvery is { } n and > 0 ? n : 1;
                setup.Cutter = new CutterSettings { Mode = CutMode.EveryN, Count = count, CutAfterLast = atEnd };
                Add(ImportOutcome.Taken, "cut.everyN", where, Number(count));
            }
            else if (atEnd)
            {
                setup.Cutter = new CutterSettings { Mode = CutMode.EndOfJob };
                Add(ImportOutcome.Taken, "cut.endOfJob", where);
            }
        }

        private static int BrotherQlLength(double mm) => (int)Math.Round(mm * BrotherQlMedia.Dpi / Units.MmPerInch, MidpointRounding.AwayFromZero);

        private static double QlMm(double dots) => dots * Units.MmPerInch / BrotherQlMedia.Dpi;

        // ================= Brother P-touch =================

        private LabelDefinition Pt(BrotherRasterPage page)
        {
            string where = Page(page.Number);
            var info = page.PrintInfo;
            var tape = info is not null && info[2] != 0 ? BrotherPtMedia.Offered.FirstOrDefault(t => t.WidthCode == info[2]) : null;
            if (tape is null)
            {
                // Unbekanntes oder nicht wählbares Band (3,5 mm): das 24-mm-Band hat alle 128 Nadeln im Druckbereich
                // Im Bericht die Bezeichnung des Bandes (3,5 statt n3 = 4), wenn die Tabelle es kennt
                var known = info is null ? null : BrotherPtMedia.All.FirstOrDefault(t => t.WidthCode == info[2]);
                tape = BrotherPtMedia.All[^1];
                Add(ImportOutcome.Approximated, "tape.unknown", where, known is null ? Info(info, 3) : Mm(known.NominalMm), tape.DisplayName);
            }
            byte expanded = page.Expanded ?? 0x08;
            // PT §4 „ESC i K“ Bit 6 (40h): 360 dpi in Bandrichtung – eine Rasterzeile ist dann einen halben Punkt breit
            bool high = (expanded & 0x40) != 0;
            int perDot = high ? 2 : 1;
            if (high) Add(ImportOutcome.Approximated, "highResolution", where);
            if ((expanded & 0x04) != 0) Add(ImportOutcome.Missing, "halfCut", where);
            if ((expanded & 0x10) != 0) Add(ImportOutcome.Missing, "specialTape", where);
            // PT §4 „ESC i M“ Bit 7 (80h): Spiegeldruck – das Bild kommt so, wie es gedruckt wird (gespiegelt)
            bool mirror = (page.Various & 0x80) != 0;
            if (mirror) Add(ImportOutcome.Approximated, "mirror", where);

            int feed = BrotherPtMedia.FeedDots;
            int lines = page.Lines.Count, cropped = page.DroppedLines;
            int maxLines = (PtDots(BrotherPtMedia.MaxLengthMm) - 2 * feed) * perDot;
            if (lines > maxLines)
            {
                cropped += lines - maxLines;
                lines = maxLines;
            }
            if (cropped > 0) Add(ImportOutcome.Missing, "raster.cropped", where, Number(cropped));
            CheckLineCount(page, where);
            if (page.Margin is { } margin && margin != feed) Add(ImportOutcome.Approximated, "margin", where, Number(margin), Number(feed));

            // PT §2.3.2 (a): Länge = Druckbereich + zweimal Vorschub; Etikettenbreite = Länge entlang des Bandes
            double length = PtMm((lines + perDot - 1) / perDot + 2 * feed);
            if (length < BrotherPtMedia.MinLengthMm)
            {
                Add(ImportOutcome.Approximated, "length", where, Mm(length), Mm(BrotherPtMedia.MinLengthMm), Mm(BrotherPtMedia.MaxLengthMm), Mm(BrotherPtMedia.MinLengthMm));
                length = BrotherPtMedia.MinLengthMm;
            }
            var setup = new LabelSetup
            {
                Dpi = _ptDpi,
                WidthMm = Round(length),
                HeightMm = tape.NominalMm,
                Media = MediaType.Continuous,
                Printer = new PrinterBinding { Language = PrinterLanguage.BrotherPt },
            };
            PtCutter(page, setup, where);

            // Rasterzeile r = Spalte r des Druckbereichs; Bit i = Nadel, erst die Nadeln für den rechten Rand, dann der
            // Druckbereich von oben nach unten
            int height = tape.PrintDots, right = tape.RightPins;
            int marginDots = 0;
            var image = new bool[height, lines];
            for (int row = 0; row < lines; row++)
            {
                var line = page.Lines[row];
                int x = mirror ? lines - 1 - row : row;
                for (int bit = 0; bit < BrotherRasterReader.PtLineBytes * 8; bit++)
                {
                    if ((line[bit >> 3] & (0x80 >> (bit & 7))) == 0) continue;
                    int k = bit - right;
                    if (k < 0 || k >= height)
                    {
                        marginDots++;
                        continue;
                    }
                    image[k, x] = true;
                }
            }
            if (marginDots > 0) Add(ImportOutcome.Missing, "raster.margin", where, Number(marginDots));

            var label = NewLabel(page, setup, tape.DisplayName);
            AddImage(label, image, PtMm(feed), PtMm(tape.OffsetDots), lines * Units.MmPerInch / (BrotherPtMedia.Dpi * perDot), PtMm(height), where);
            return label;
        }

        /// <summary>
        /// PT §4 „ESC i M“ Bit 6 (40h) Auto-Schnitt nach jedem Etikett, „ESC i K“ Bit 3 (08h) kein Kettendruck (Schnitt nach
        /// dem letzten) – die Umkehrung des Erzeugers; „ESC i A“ (nur PT-E550W/P750W) kann Plakette nicht.
        /// </summary>
        private void PtCutter(BrotherRasterPage page, LabelSetup setup, string where)
        {
            bool auto = (page.Various & 0x40) != 0;
            bool chain = page.Expanded is { } expanded && (expanded & 0x08) == 0;
            if (auto)
            {
                setup.Cutter = new CutterSettings { Mode = CutMode.EveryN, Count = 1, CutAfterLast = !chain };
                if (page.CutEvery is > 1) Add(ImportOutcome.Approximated, "cut.count", where, Number(page.CutEvery.Value));
                Add(ImportOutcome.Taken, "cut.everyN", where, Number(1));
            }
            else if (chain) Add(ImportOutcome.Approximated, "cut.chain", where);
        }

        private static int PtDots(double mm) => (int)Math.Round(mm * BrotherPtMedia.Dpi / Units.MmPerInch, MidpointRounding.AwayFromZero);

        private static double PtMm(double dots) => dots * Units.MmPerInch / BrotherPtMedia.Dpi;

        // ================= Gemeinsam =================

        /// <summary>QL/PT §4 „ESC i z“ n5–n8: angekündigte Zahl der Rasterzeilen.</summary>
        private void CheckLineCount(BrotherRasterPage page, string where)
        {
            if (page.PrintInfo is not { } info) return;
            long announced = info[4] | (long)info[5] << 8 | (long)info[6] << 16 | (long)info[7] << 24;
            int actual = page.Lines.Count + page.DroppedLines;
            if (announced != 0 && announced != actual) Add(ImportOutcome.Approximated, "lines.count", where, Number(announced), Number(actual));
        }

        private LabelDefinition NewLabel(BrotherRasterPage page, LabelSetup setup, string medium)
        {
            var label = new LabelDefinition
            {
                Name = string.Format(culture, ImportFiles.Text(nameof(PrinterImportStrings.PrinterImport_Raster_LabelName), culture), page.Number),
                OriginalFileName = sourceName,
                Setup = setup,
            };
            Add(ImportOutcome.Taken, "label", Page(page.Number), medium, Mm(setup.WidthMm), Mm(setup.HeightMm));
            return label;
        }

        /// <summary>Das Rasterbild als eingebettetes PNG, Punkt für Punkt (Schwelle statt Rastern, gestreckt auf seine Größe).</summary>
        private void AddImage(LabelDefinition label, bool[,] image, double x, double y, double widthMm, double heightMm, string where)
        {
            int rows = image.GetLength(0), columns = image.GetLength(1);
            byte[] png = MonoPng.Encode(columns, rows, (c, r) => image[r, c]);
            var item = new ImageItem
            {
                AssetId = LabelAssets.Add(document, png, "image/png"),
                X = Round(x),
                Y = Round(y),
                WidthMm = Round(widthMm),
                HeightMm = Round(heightMm),
                Fit = ImageFit.Stretch,
                DitherMode = DitherMode.Threshold,
                Threshold = 128,
            };
            label.MainPage.Items.Add(item);
            report.Add(ImportOutcome.Taken, "image", where, item.Id, Number(columns), Number(rows));
        }

        private void Add(ImportOutcome outcome, string code, string? location, params string[] arguments) => report.Add(outcome, code, location, null, arguments);

        private string Page(int number) => string.Format(culture, ImportFiles.Text(nameof(PrinterImportStrings.PrinterImport_Raster_LocationPage), culture), number);

        private string Number(long value) => value.ToString(culture);

        private string Mm(double value) => value.ToString("0.##", culture);

        /// <summary>Ein Byte von <c>ESC i z</c> (n<paramref name="n"/>) für den Bericht; „?“ ohne Druckinformation.</summary>
        private string Info(byte[]? info, int n) => info is null ? "?" : Number(info[n - 1]);

        /// <summary>mm auf 4 Nachkommastellen (weit unter einem Punkt, Punktzahlen bleiben exakt).</summary>
        private static double Round(double mm) => Math.Round(mm, 4, MidpointRounding.AwayFromZero);
    }
}
