// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Text;
using Plakette.Core.Barcodes;
using Plakette.Core.Data;
using Plakette.Core.Format;
using Plakette.Core.Model;
using Plakette.Core.Printing;
using Plakette.Core.Rendering;
using Plakette.Core.Resources;

namespace Plakette.Core.Zpl;

/// <summary>
/// Erzeugt ZPL (Spezifikation §7): deterministisch (gleiche Eingabe → gleiche Bytes), <c>\n</c> nach jedem Befehl,
/// Zahlen in invarianter Kultur, Feldinhalte mit <c>^FH\</c> maskiert (Felder mit <c>^FB</c> mit <c>^FH_</c>).
/// </summary>
/// <remarks>
/// <para>
/// Aufbau eines Blocks: <c>~SD</c> (nur mit Schwärzung, vor <c>^XA</c>), <c>^XA</c>, <c>^CI28</c>, <c>^PW</c>,
/// <c>^LL</c>, <c>^LH</c>, <c>^MN</c>, <c>^PO</c>, <c>^PR</c> (nur mit Geschwindigkeit), die Felder in
/// Zeichenreihenfolge, <c>^PQ{Kopien},0,1,Y</c> und <c>^XZ</c>. Jedes Feld beginnt mit <c>^FO</c> am Ursprung des
/// umschließenden Rechtecks aus <see cref="LabelLayout"/> (bei <see cref="LabelItem.Inverted"/> gefolgt von
/// <c>^FR</c>). Ausnahmen, damit der Drucker an derselben Stelle druckt wie die Vorschau: <c>^BQ</c> setzt das Symbol
/// um die Höhe aus <c>^BY</c> tiefer (gesendet wird <c>^BY…,10</c> und ein um 10 Punkte höherer Ursprung); eine
/// Klarschrift, die beim Drucker zur Ober- oder linken Kante zeigt, steht außerhalb des Feldes (<c>N</c> oberhalb und
/// <c>I</c> unterhalb: Ursprung um die Klarschrifthöhe tiefer; <c>R</c> unterhalb und <c>B</c> oberhalb: um sie weiter
/// rechts). Nach den Daten von <c>^FD</c> und <c>^GFA</c> folgt <c>^FS</c> in derselben Zeile; jeder andere Befehl
/// steht in einer eigenen Zeile.
/// </para>
/// <para>
/// Was die Druckerbefehle anders (oder gar nicht) zeigen würden als die Vorschau, geht als Grafik (<c>^GFA</c>) aus
/// demselben Renderer: ein gedrehter QR-Code (<c>^BQ</c> kennt nur <c>N</c>), ein QR-Code näher als 10 Punkte an der
/// Oberkante, QR, Data Matrix, PDF417 und Aztec mit Nicht-ASCII-Inhalt (die Vorschau kodiert ihn als UTF-8 mit ECI, die
/// Druckerbefehle ohne ECI), Data Matrix mit <c>~</c>, GS1 Data Matrix mit <c>_</c>, GS1-128 mit <c>&gt;</c>, Code 93
/// mit Zeichen außerhalb des direkten Zeichensatzes von <c>^BA</c>, UPC-E mit Zahlensystem 1, Text mit Druckerschrift in
/// einer Box (und Klarschrift) mit Backslash, den <c>^FB</c> als Steuerfolge liest, sowie Ellipsen außerhalb der Wertebereiche von
/// <c>^GE</c>/<c>^GC</c> (Strich unter 2, Kante unter 3 oder über 4095 Punkte).
/// </para>
/// <para>
/// Ein Fehler wird nie stillschweigend übergangen: ungültige Einrichtung, ein Objekt mit Fehler (Platzhalter,
/// Barcode-Inhalt, Bilddaten, Lage außerhalb des Bereichs von <c>^FO</c>), ungültige Daten des Auftrags oder ein zu
/// großer Auftrag ergeben eine <see cref="ZplException"/> mit übersetzter Meldung.
/// </para>
/// <para>
/// Teilklasse: Bausteine, die ZPL für ein Objekt oder eine Einstellung ergänzen, legen eigene Dateien
/// <c>ZplWriter.&lt;Bereich&gt;.cs</c> an (z. B. <c>ZplWriter.Shapes.cs</c>) und ändern hier nur die Verteilung in
/// <c>Field</c>.
/// </para>
/// </remarks>
public static partial class ZplWriter
{
    /// <summary>Größte Menge verschiedener Etiketten eines Auftrags (Spezifikation §9.3).</summary>
    public const int MaxQuantity = 99_999;

    /// <summary>Größte Zahl der Kopien je Etikett eines Auftrags (Spezifikation §9.3).</summary>
    public const int MaxCopies = 999;

    /// <summary>Größter Wert von <c>^PQ</c> (Druckmenge eines Blocks).</summary>
    public const int MaxPrintQuantity = 99_999_999;

    /// <summary>Größter Wert der Koordinaten von <c>^FO</c> in Punkten.</summary>
    public const int MaxFieldOrigin = 32_000;

    /// <summary>
    /// Größte Länge eines Auftrags in Bytes (UTF-8, 512 MiB). Gesendet wird der Auftrag als ein Stück; mit Zähler
    /// wiederholt jeder Block alle Felder, auch die Hex-Daten von Bildern und Grafikschrift.
    /// </summary>
    public const long MaxJobBytes = 512L * 1024 * 1024;

    /// <summary>Schwelle für die 1-Bit-Wandlung von Grafikschrift und Bildern (die Bilder sind schon 1-Bit gerendert).</summary>
    private const int GraphicThreshold = 128;

    /// <summary>Kleinste Höhe und Breite der skalierbaren Druckerschrift <c>^A0</c> in Punkten; darunter geht Text als Grafik.</summary>
    internal const int MinScalableFontDots = 10;

    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    /// <summary>ZPL für <b>ein</b> Etikett mit den Werten <paramref name="data"/>, <paramref name="copies"/> Mal gedruckt (<c>^PQ</c>).</summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="copies"/> liegt nicht in 1 … <see cref="MaxPrintQuantity"/>.</exception>
    /// <exception cref="ZplException">Einrichtung ungültig oder ein Objekt hat einen Fehler (übersetzte Meldung).</exception>
    public static string Write(LabelDocument document, ResolvedLabel data, int copies)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(data);
        ArgumentOutOfRangeException.ThrowIfLessThan(copies, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(copies, MaxPrintQuantity);
        var output = new ZplOutput(MaxJobBytes);
        new BlockWriter(document, Printing.Jobs.JobSettings.Default).WriteSingle(data, copies, output);
        return Utf8NoBom.GetString(output.ToArray());
    }

    /// <summary>
    /// ZPL für einen ganzen Auftrag: ohne Zähler ein Block mit <c>^PQ{Quantity × Copies}</c>, sonst ein Block je Etikett
    /// mit <c>^PQ{Copies}</c>. Die Uhr wird einmal gelesen (Auftragsbeginn).
    /// </summary>
    /// <remarks>
    /// Vorher werden Menge (1 … <see cref="MaxQuantity"/>), Kopien (1 … <see cref="MaxCopies"/>) und die Daten mit
    /// <see cref="LabelDataEngine.Validate(int)"/> für genau diese Menge geprüft. Mehr als <see cref="MaxJobBytes"/>
    /// Bytes (UTF-8) sind ein Fehler.
    /// </remarks>
    /// <exception cref="ZplException">Menge, Kopien, Daten, Einrichtung, Größe oder ein Objekt ungültig (übersetzte Meldungen).</exception>
    public static string WriteJob(PrintJob job, IClock clock)
    {
        ArgumentNullException.ThrowIfNull(job);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(job.Document);
        var engine = LabelDataEngine.ForJob(job, clock);
        return Utf8NoBom.GetString(WriteJobBytes(job, engine, MaxJobBytes, CancellationToken.None));
    }

    /// <summary>
    /// Wie <see cref="WriteJob(PrintJob, IClock)"/>, aber gleich als UTF-8 ohne BOM, mit einer schon angelegten
    /// Daten-Engine (ein Zeitpunkt für Prüfen und Erzeugen), einer Obergrenze in Bytes und Abbruch zwischen den Blöcken.
    /// Die Blöcke werden direkt als Bytes gesammelt; je Objekt bleibt nur das Feld des letzten Inhalts gemerkt.
    /// </summary>
    /// <exception cref="ZplException">Wie <see cref="WriteJob(PrintJob, IClock)"/>, Grenze ist <paramref name="maxBytes"/>.</exception>
    /// <param name="beforeBlock">Wird vor jedem Block mit seinem Index aufgerufen (Tests: Abbruch an fester Stelle).</param>
    /// <exception cref="OperationCanceledException"><paramref name="ct"/> wurde abgebrochen.</exception>
    /// <param name="profile">
    /// Spezifikation 0.3 §4.2: Profil des Druckers (Emulationen, §4.4); null = ohne Profil, Ausgabe byte-gleich wie 0.2.
    /// </param>
    /// <param name="warnings">Nimmt die Profilwarnungen auf (§4.4); null = nicht gesammelt.</param>
    internal static byte[] WriteJobBytes(PrintJob job, LabelDataEngine engine, long maxBytes, CancellationToken ct, Action<int>? beforeBlock = null,
        Devices.Profiles.PrinterProfile? profile = null, ICollection<Devices.Profiles.PrintWarning>? warnings = null)
    {
        ArgumentNullException.ThrowIfNull(job);
        ArgumentNullException.ThrowIfNull(engine);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxBytes);
        if (job.Quantity is < 1 or > MaxQuantity)
            throw ZplException.General(Format(PrintStrings.Print_Zpl_QuantityInvalid, job.Quantity, MaxQuantity));
        if (job.Copies is < 1 or > MaxCopies)
            throw ZplException.General(Format(PrintStrings.Print_Zpl_CopiesInvalid, job.Copies, MaxCopies));

        var errors = engine.Validate(job.Quantity);
        if (errors.Count > 0) throw new ZplException(errors);
        ct.ThrowIfCancellationRequested();

        // B10: Planung (Sätze, Seitenlayout, Schnitte, Stapel, Rückseite, Store/Recall) in ZplWriter.Job.cs
        return WritePlannedJob(job, engine, maxBytes, ct, beforeBlock, profile, warnings);
    }

    /// <summary>ZPL-Orientierung zur Drehung (§3): R0 → N, R90 → R, R180 → I, R270 → B; Unbekanntes wie R0 (wie der Renderer).</summary>
    internal static char Orientation(Rotation rotation) => rotation switch
    {
        Rotation.R90 => 'R',
        Rotation.R180 => 'I',
        Rotation.R270 => 'B',
        _ => 'N',
    };

    /// <summary>
    /// Kennzeichen von <c>^FH</c> in Feldern mit Feldblock <c>^FB</c>: der Standard der Referenz („_“). Mit „\“ verbrauchte
    /// <c>^FH</c> den Backslash, bevor <c>^FB</c> den Zeilenumbruch <c>\&amp;</c> sieht (ZPL-003).
    /// </summary>
    internal const char BoxHexIndicator = '_';

    /// <summary>
    /// Feldinhalt für <c>^FH\</c>: <c>^</c> → <c>\5E</c>, <c>~</c> → <c>\7E</c>, <c>\</c> → <c>\5C</c>, Steuerzeichen
    /// (U+0000 … U+001F, U+007F) als <c>\XX</c>; ein UTF-16-Ersatzzeichen ohne Partner wird U+FFFD. Alles andere bleibt
    /// (UTF-8 über <c>^CI28</c>).
    /// </summary>
    internal static string Escape(string text) => Escape(text, '\\');

    /// <summary>Wie <see cref="Escape(string)"/> mit dem Kennzeichen <paramref name="indicator"/> von <c>^FH</c> (es selbst wird maskiert).</summary>
    internal static string Escape(string text, char indicator)
    {
        var sb = new StringBuilder(text.Length + 8);
        AppendEscaped(sb, text, indicator);
        return sb.ToString();
    }

    private static void AppendEscaped(StringBuilder sb, string text, char indicator = '\\')
    {
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c == indicator || c is '^' or '~' or < ' ' or '\u007F')
            {
                sb.Append(indicator).Append(((int)c).ToString("X2", CultureInfo.InvariantCulture));
                continue;
            }
            if (char.IsHighSurrogate(c) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
            {
                sb.Append(c).Append(text[++i]);
            }
            else if (char.IsSurrogate(c))
            {
                sb.Append('�');
            }
            else
            {
                sb.Append(c);
            }
        }
    }

    /// <summary>
    /// Ob ein Inhalt mit <c>^FB</c> einen Backslash hat. <c>^FB</c> liest jeden Backslash als Beginn einer Steuerfolge
    /// (<c>\&amp;</c>, <c>\(*)</c>, <c>\\</c>), auch einen einzelnen (ZPL-012), und laut Referenz ergibt <c>\\</c> nur
    /// unter <c>^CI13</c> einen Backslash, nicht unter <c>^CI28</c>: solcher Text geht als Grafik.
    /// </summary>
    internal static bool HasBoxControlSequence(string content) => content.Contains('\\', StringComparison.Ordinal);

    private static string Format(string pattern, params object[] args) => string.Format(CultureInfo.CurrentCulture, pattern, args);

    private static string Invariant(FormattableString text) => FormattableString.Invariant(text);

    /// <summary>
    /// Sammelt die Bytes eines Auftrags in Stücken zu 1 MiB (ohne Umkopieren beim Wachsen) und meldet das Überschreiten
    /// der Obergrenze als <see cref="ZplException"/>, bevor sie überschritten ist.
    /// </summary>
    private sealed class ZplOutput(long maxBytes)
    {
        private const int ChunkSize = 1 << 20;
        private readonly List<byte[]> _chunks = [];
        private int _used = ChunkSize;

        public long Length { get; private set; }

        public void Append(ReadOnlySpan<byte> bytes)
        {
            if (Length + bytes.Length > maxBytes)
            {
                string megabytes = (maxBytes / (1024.0 * 1024)).ToString("0.###", CultureInfo.CurrentCulture);
                throw ZplException.General(Format(PrintStrings.Print_Zpl_JobTooLarge, megabytes));
            }
            while (!bytes.IsEmpty)
            {
                if (_used == ChunkSize)
                {
                    _chunks.Add(new byte[ChunkSize]);
                    _used = 0;
                }
                int count = Math.Min(bytes.Length, ChunkSize - _used);
                bytes[..count].CopyTo(_chunks[^1].AsSpan(_used));
                _used += count;
                Length += count;
                bytes = bytes[count..];
            }
        }

        /// <summary>Alle Bytes in einem Feld genauer Länge; die Stücke werden dabei freigegeben.</summary>
        public byte[] ToArray()
        {
            var result = new byte[Length];
            long offset = 0;
            for (int i = 0; i < _chunks.Count; i++)
            {
                int count = (int)Math.Min(ChunkSize, Length - offset);
                _chunks[i].AsSpan(0, count).CopyTo(result.AsSpan((int)offset));
                offset += count;
                _chunks[i] = [];
            }
            _chunks.Clear();
            _used = ChunkSize;
            Length = 0;
            return result;
        }
    }

    /// <summary>
    /// Schreibt Blöcke eines Dokuments. Je Objekt bleibt das Feld des letzten Inhalts gemerkt: Unveränderte Felder
    /// (Bilder, feste Texte) werden nur einmal erzeugt, der Speicher wächst aber nicht mit der Zahl der Etiketten.
    /// </summary>
    private sealed partial class BlockWriter
    {
        private readonly LabelDocument _document;
        private readonly int _dpi;
        private readonly byte[] _blockStart;
        private readonly Dictionary<string, (string Content, DotRect Bounds, byte[] Field)> _last = new(StringComparer.Ordinal);

        public BlockWriter(LabelDocument document, Printing.Jobs.JobSettings settings)
        {
            _document = document;
            _settings = settings;
            var setup = document.Setup ?? throw ZplException.General(PrintStrings.Print_Zpl_SetupMissing);
            CheckSetup(setup);
            // Was der Druck noch nicht umsetzt (Sprache, NFC …), bricht ab, statt still zu fehlen
            var unsupported = PrintSupport.Unsupported(document);
            if (unsupported.Count > 0)
                throw new ZplException(unsupported.Select(p => new DataError(null, null, Format(PrintStrings.Print_Zpl_SettingNotYetSupported, p))).ToList());
            _dpi = setup.Dpi;
            // B10: Kopf des Formats (Druckmodus, Korrekturen, eigene ZPL) in ZplWriter.Job.cs
            _blockStart = Utf8NoBom.GetBytes(Header(Units.ToDots(setup.WidthMm, _dpi), Units.ToDots(setup.HeightMm, _dpi), back: false));
            PrepareJob();
        }

        /// <summary>Prüft die Einrichtung (§4.1); ein Dokument aus dem Code kann Werte haben, die Normalize nie zulässt.</summary>
        private static void CheckSetup(LabelSetup setup)
        {
            var errors = new List<DataError>();
            void Add(string message) => errors.Add(new DataError(null, null, message));

            if (!Units.SupportedDpi.Contains(setup.Dpi)) Add(Format(PrintStrings.Print_Zpl_DpiInvalid, setup.Dpi));
            if (!InRange(setup.WidthMm, LabelSetup.MinWidthMm, LabelSetup.MaxWidthMm) || !InRange(setup.HeightMm, LabelSetup.MinHeightMm, LabelSetup.MaxHeightMm))
                Add(Format(PrintStrings.Print_Zpl_SizeInvalid, setup.WidthMm, setup.HeightMm, LabelSetup.MinWidthMm, LabelSetup.MaxWidthMm, LabelSetup.MinHeightMm, LabelSetup.MaxHeightMm));
            if (!Enum.IsDefined(setup.Media)) Add(PrintStrings.Print_Zpl_MediaInvalid);
            if (setup.Darkness is { } darkness && darkness is < 0 or > LabelValidator.MaxDarkness)
                Add(Format(PrintStrings.Print_Zpl_DarknessInvalid, darkness, LabelValidator.MaxDarkness));
            if (setup.SpeedIps is { } speed && speed is < LabelValidator.MinSpeedIps or > LabelValidator.MaxSpeedIps)
                Add(Format(PrintStrings.Print_Zpl_SpeedInvalid, speed, LabelValidator.MinSpeedIps, LabelValidator.MaxSpeedIps));
            if (!InRange(setup.OffsetXMm, 0, LabelValidator.MaxOffsetMm) || !InRange(setup.OffsetYMm, 0, LabelValidator.MaxOffsetMm))
                Add(Format(PrintStrings.Print_Zpl_OffsetInvalid, setup.OffsetXMm, setup.OffsetYMm, LabelValidator.MaxOffsetMm));
            if (errors.Count > 0) throw new ZplException(errors);
        }

        private static bool InRange(double value, double min, double max) => double.IsFinite(value) && value >= min && value <= max;

        /// <summary>
        /// Ein Feld: Ursprung, Invertieren und die Befehle des Objekts. Mit <see cref="PrintElementMode.AlwaysGraphic"/> geht
        /// jedes Objekt als Grafik; mit <see cref="PrintElementMode.AlwaysElement"/> ist es ein Fehler, wenn es als Grafik
        /// gehen müsste.
        /// </summary>
        private string Field(PlacedItem placed)
        {
            var item = placed.Item;
            string content = placed.Content;
            var drawing = placed.Drawing ?? throw ItemError(item, string.Format(CultureInfo.CurrentCulture, DesignerStrings.Render_TypeNotYetSupported, ItemKinds.DisplayName(item)));
            var bounds = placed.Bounds;
            CheckOrigin(item, bounds.X, bounds.Y);

            // Beschnittene Objekte und gedrehte bzw. beschnittene Gruppen und Tabellen: Grafik (ZplWriter.Colors.cs)
            if (drawing is CompositeDrawing or ClipDrawing) return GraphicField(placed, drawing, item.PrintMode == PrintElementMode.AlwaysElement);

            // Objekte von B4 (Formen, Tabelle …) und freie Drehung jeder Objektart: ZplWriter.Shapes.cs
            if (ObjectField(placed, drawing) is { } objectField) return objectField;

            var body = new StringBuilder();
            int x = bounds.X, y = bounds.Y;
            // B7: Bilder aus der vorbereiteten Zeichnung, inline (^GFA) oder im Drucker abgelegt (~DG/^XG)
            if (item is ImageItem image)
            {
                if (item.PrintMode == PrintElementMode.AlwaysElement) throw ItemError(item, PrintStrings.Print_Zpl_ElementImpossible);
                Image(body, image, drawing);
                return Assemble(item, x, y, body);
            }
            // Barcodes (B6): Striche, Klarschrift, Trägerbalken als eigene Felder bzw. Grafik (ZplWriter.Barcode.cs)
            if (item is BarcodeItem barcodeItem) return BarcodeField(barcodeItem, placed, (BarcodeDrawing)drawing);
            if (item.PrintMode == PrintElementMode.AlwaysGraphic)
            {
                // Text aus dem schon gesetzten Text (Auto-Fit, Größengruppe), alles andere neu gezeichnet
                if (drawing is TextDrawing textGraphic) TextGraphic(body, item, textGraphic);
                else Graphic(body, item, content);
                return Assemble(item, x, y, body);
            }
            bool element = item.PrintMode == PrintElementMode.AlwaysElement;
            switch (item)
            {
                case TextItem text when text.Font == TextFont.Printer && drawing is TextDrawing counterDrawing && PrinterValue(text) is { } printerValue:
                    // Druckerzähler bzw. Druckeruhr: der Drucker bildet den Wert (B8, ZplWriter.Data.cs) – nur mit einer
                    // Druckerschrift, die der Drucker wie die Vorschau druckt (B5), sonst stünde auf jedem Etikett derselbe Wert
                    if (!counterDrawing.Block.Spec.Native) throw ItemError(item, DataStrings.Data_Printer_FontNotNative);
                    PrinterFieldText(body, text, counterDrawing.Block, printerValue);
                    break;
                case TextItem or TextBoxItem when drawing is TextDrawing textDrawing:
                    var (tx, ty) = Text(body, item, content, textDrawing, element);
                    x += tx;
                    y += ty;
                    break;
                default:
                    throw ItemError(item, string.Format(CultureInfo.CurrentCulture, DesignerStrings.Render_TypeNotYetSupported, ItemKinds.DisplayName(item)));
            }
            return Assemble(item, x, y, body);
        }

        /// <summary>Ursprung <c>^FO</c>, Invertieren <c>^FR</c> und die Befehle des Objekts.</summary>
        private static string Assemble(LabelItem item, int x, int y, StringBuilder body)
        {
            CheckOrigin(item, x, y);
            var sb = new StringBuilder(body.Length + 24);
            sb.Append(Invariant($"^FO{x},{y}\n"));
            if (item.Inverted || item is InverseItem) sb.Append("^FR\n");
            sb.Append(body);
            return sb.ToString();
        }

        private static void CheckOrigin(LabelItem item, int x, int y)
        {
            if (x is < 0 or > MaxFieldOrigin || y is < 0 or > MaxFieldOrigin)
                throw ItemError(item, Format(PrintStrings.Print_Zpl_ItemOutside, x, y, MaxFieldOrigin));
        }

        /// <summary>
        /// Bild und andere Objekte als Grafik: mit dem Renderer gedreht gezeichnet, 1-Bit, als <c>^GFA</c> ohne Kompression.
        /// </summary>
        private void Graphic(StringBuilder sb, LabelItem item, string content)
        {
            (byte[] Bytes, int WidthBytes, int Height) bits;
            try
            {
                using var bitmap = LabelRenderer.RenderItem(item, content, _dpi);
                bits = MonochromeImage.FromBitmap(bitmap, GraphicThreshold, false);
            }
            catch (Exception ex) when (ex is InvalidOperationException or InsufficientMemoryException)
            {
                throw ItemError(item, ex.Message);
            }
            int total = bits.Bytes.Length;
            sb.Append(Invariant($"^GFA,{total},{total},{bits.WidthBytes},"));
            sb.Append(Convert.ToHexString(bits.Bytes));
            sb.Append("^FS\n");
        }

        private static ZplException ItemError(LabelItem item, string message)
        {
            string name = Plakette.Core.Model.ItemKinds.MessageName(item);
            return ZplException.ForItem(item.Id, Format(Strings.Data_Item_ContentError, name, message));
        }
    }
}
