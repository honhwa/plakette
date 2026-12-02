// SPDX-License-Identifier: MIT
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using Plakette.Core.Data;
using Plakette.Core.Format;
using Plakette.Core.Model;
using Plakette.Core.Rendering.Images;
using Plakette.Core.Resources;
using Plakette.Core.Zpl;

namespace Plakette.Core.Printing.Languages;

/// <summary>
/// Brother P-touch-Raster für den PT-P710BT (Spezifikation 0.3 §7 C14). Quelle: Brother, „Software Developer's Manual –
/// Raster Command Reference PT-E550W/P750W/P710BT“, Version 1.02 (im Folgenden „Handbuch“). Das ganze Etikett geht als
/// Rasterbild: Der Drucker kennt in diesem Modus keine Schriften, Balken oder Barcodes.
/// </summary>
/// <remarks>
/// <para>Aufbau eines Auftrags (Handbuch §2.1 „Print data overview“, §3 „Print Command List“, §4 „Printing Command
/// Details“; Reihenfolge und Werte wie in den Druckdaten des PT-P710BT in §2.2.3):</para>
/// <list type="number">
/// <item>Anfang, genau einmal (<see cref="WriteJobStart"/>): 100 × <c>00h</c> („Invalidate“, §2.1 (1)), dann <c>ESC @</c>
/// („Initialize“).</item>
/// <item>Je Seite (ein Block = ein Etikett, <see cref="MaxCopiesPerBlock"/> = 1): <c>ESC i a 01h</c> (Rastermodus),
/// <c>ESC i ! 00h</c> (automatische Statusmeldungen an, wie im Beispiel von §2.1 (2) Nr. 2; Herleitung unten),
/// <c>ESC i z</c> (n1 = <c>84h</c>: Breite gültig und Wiederherstellung, wie in §2.2.3; n3 = Bandbreite,
/// n5–n8 = Rasterzeilen, n9 = 0 nur auf der ersten Seite), <c>ESC i M</c> (Bit 6 Auto-Schnitt), <c>ESC i K</c> (Bit 3
/// „kein Kettendruck“), <c>ESC i d 0Eh 00h</c> (Rand 14 Punkte = 2 mm, das Minimum aus §2.3.3), <c>M 02h</c> (TIFF,
/// §4 „M“). <c>ESC i A</c> („cut each * labels“) hat der PT-P710BT nicht (§2.1, §3).</item>
/// <item>Je Rasterzeile (§2.3.5, §4 „G“, „Z“): eine leere Zeile als <c>Z</c>, sonst <c>G n1 n2</c> mit den 16 Bytes
/// (128 Nadeln, höchstwertiges Bit zuerst) nach PackBits (§4 „M“). Die erste Zeile jeder Seite geht immer als <c>G</c>,
/// wie in den Druckdaten von §2.2.3.</item>
/// <item>Seitenende: <c>0Ch</c> („Print command“), wenn weitere Seiten folgen; <c>1Ah</c> („Print command with
/// feeding“) nur nach der letzten Seite des Auftrags.</item>
/// </list>
/// <para>
/// Statusmeldungen (Spezifikation 0.3 §7 C16a Nr. 1): §4 „ESC i !“ nennt n1 = 0 „Notify (default)“ und n1 = 1 „Do not
/// notify“; der Drucker behält die Einstellung, bis er ausgeschaltet wird (ob <c>ESC @</c>, „Initializes mode
/// settings“, sie zurücksetzt, sagt das Handbuch nicht). Bis C16a
/// sandte Plakette <c>01h</c>. Am PT-P710BT über die Windows-Warteschlange (Treiber mit eigenem Sprachmonitor) stürzte
/// danach der Druckdienst ab und druckte den Auftrag nach jedem Neustart erneut. Plakette sendet jetzt ausdrücklich
/// <c>00h</c>, den Standard des Druckers und den Wert im Beispiel von §2.1 (2) Nr. 2 – Weglassen genügte nicht, weil ein
/// früherer Auftrag die Meldungen abgeschaltet haben kann. Die Meldungen gehen über den Rückkanal an
/// den, der ihn liest (den Sprachmonitor des Treibers); Plakette selbst liest über die Warteschlange nichts zurück.
/// Offener Punkt: Die Druckdaten des Brother-Treibers in §2.2.3 (Nr. 14) enthalten selbst <c>ESC i ! 01h</c>; ob
/// <c>00h</c> den Absturz behebt, klärt erst der Hardwaretest (Prüfplan §16, <c>docs/limitations.md</c>).
/// </para>
/// <para>
/// Nicht gesendet werden (§7 C16a Nr. 3, Befund in <c>docs/limitations.md</c>): <c>ESC i S</c> (Statusabfrage; §1 und
/// §4 „ESC i S“ sehen sie vor dem Senden der Druckdaten über eine offene Verbindung vor, deren Antwort gelesen wird –
/// über die Warteschlange liest niemand die 32 Bytes, und die Druckdaten des Treibers in §2.2.3 enthalten sie nicht) und
/// die Auftragskennung des Treibers (§2.2.3 Nr. 4 „Job ID setting commands“: interne Befehle, „unnecessary for the
/// user to send“). Invalidate (100 Bytes) und <c>1Ah</c> am Ende stimmen mit §2.1 und §2.2.3 überein.
/// </para>
/// <para>
/// Lage (eigene Herleitung aus den Abbildungen des Handbuchs, an Hardware zu prüfen – Prüfplan §16): §2.3.2 (a) zeigt das
/// Band quer („Landscape“), Förderrichtung nach links; die Länge ist waagerecht, die Breite senkrecht. Das Etikett hat
/// dieselbe Lage: seine Breite ist die Länge entlang des Bandes, seine Höhe die Bandbreite. §2.3.5 zeigt in dieser Lage den
/// Kopf links und „RasterLine 1“ direkt daneben: Die erste Rasterzeile ist die linke Spalte des Druckbereichs (der Anfang,
/// der zuerst aus dem Drucker kommt). Die zweite Abbildung in §2.3.5 zeigt eine Rasterzeile mit dem ersten Byte oben bei den
/// Nadeln für den rechten Rand und dem letzten Byte unten bei „0 pin“; das höchstwertige Bit kommt zuerst („MSB LSB“).
/// Also: Bit i der Zeile r ist der Punkt (Vorschub + r, Breitenversatz + i − Nadeln rechts) des Etiketts, wenn i im
/// Druckbereich liegt; die Randnadeln bleiben 0.
/// </para>
/// <para>
/// Rasterbild = Druckbereich laut Bandtabelle (<see cref="BrotherPtMedia"/>): quer ohne den Breitenversatz oben und unten,
/// entlang des Bandes die Länge des Etiketts ohne den Vorschub am Anfang und Ende (§2.3.2 (a): Länge = Drucklänge +
/// zweimal Längenversatz, der Längenversatz ist der Vorschub aus §2.3.3, wie bei Brother QL entschieden). So ist ein
/// Etikett von n mm auch als Abschnitt n mm lang. Schwarze Punkte außerhalb des Druckbereichs sind ein Fehler, nie still
/// abgeschnitten.
/// </para>
/// <para>
/// Verschiebung (<c>offsetXMm</c>/<c>offsetYMm</c>) und 180°-Drehung rechnet dieser Erzeuger selbst ein, nicht der
/// Grundteil – aus demselben Grund wie bei Brother QL: Der Grundteil schnitte beim Verschieben ab, was über den Rand des
/// Etiketts geschoben wird, bevor der Erzeuger es sieht; so prüft der Erzeuger den Rand am ungeschnittenen Etikett.
/// </para>
/// <para>
/// Schneiden (§4 <c>ESC i M</c> Bit 6 „Auto cut“, <c>ESC i K</c> Bit 3 „No chain printing“): ohne Einstellung und „am
/// Ende des Auftrags“ M = 00h, K = 08h (Vorschub und Schnitt nach dem letzten Etikett – sonst bliebe es im Drucker); „nach
/// jedem Etikett“ (alle n mit n = 1) M = 40h, K = 08h, ohne „nach dem letzten schneiden“ K = 00h (Kettendruck: das letzte
/// Etikett bleibt bis zum nächsten Auftrag im Drucker). Halbschnitt (Bit 2) nutzt der PT-P710BT nicht.
/// </para>
/// </remarks>
internal sealed class BrotherPtWriter : LanguageWriter
{
    private const byte Esc = 0x1B;

    /// <summary>Länge von „Invalidate“ am Anfang des Auftrags (§2.1 (1): 100 Bytes).</summary>
    internal const int InvalidateBytes = 100;

    /// <summary>
    /// n1 von <c>ESC i !</c> auf jeder Seite: 0 = automatische Statusmeldungen an (§4 „ESC i !“, Standard des Druckers;
    /// Spezifikation 0.3 §7 C16a Nr. 1, Herleitung im Kopf der Klasse).
    /// </summary>
    internal const byte StatusNotification = 0x00;

    private readonly PtTape _tape;

    // Die Einrichtung des Etiketts (mit Verschiebung und Drehung); der Grundteil sieht eine Kopie ohne beides
    private readonly LabelSetup _setup;
    private readonly int _width, _height, _offsetX, _offsetY;

    // Rasterdaten der zuletzt geschriebenen Seite (gleiche Elemente = gleiche Seite, ohne Zähler bei jeder Kopie)
    private IReadOnlyList<LabelElement>? _pageElements;
    private byte[]? _pageData;
    private int _pageLines;

    private BrotherPtWriter(LabelDocument document) : base(Unshifted(document), BrotherPtLanguage.Info.DotsPerMm)
    {
        // Create hat die Einrichtung schon geprüft; der Basiskonstruktor prüft Größe und umgesetzte Einstellungen
        _setup = document.Setup!;
        _tape = BrotherPtMedia.Find(_setup) ?? throw PrinterLanguages.NotPrinted("setup.heightMm");
        // Wie im Grundteil: Größe und Verschiebung im Punktraster des Kopfs (180 dpi)
        _width = Units.ToDots(_setup.WidthMm, Pitch);
        _height = Units.ToDots(_setup.HeightMm, Pitch);
        _offsetX = Units.ToDots(_setup.OffsetXMm, Pitch);
        _offsetY = Units.ToDots(_setup.OffsetYMm, Pitch);
    }

    /// <summary>
    /// Der Erzeuger für <paramref name="document"/>. Was Brother P-touch nicht druckt (Band, Länge, Materialart,
    /// Auflösung, Schwärzung, Geschwindigkeit, Schneiden), bricht vorher mit den Meldungen aus <see cref="PtRasterStrings"/> ab.
    /// </summary>
    /// <exception cref="ZplException">Die Einrichtung passt nicht zu Brother P-touch oder ist ungültig.</exception>
    public static BrotherPtWriter Create(LabelDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (document.Setup is { } setup && BrotherPtMedia.Problems(setup) is { Count: > 0 } problems)
            throw new ZplException([.. problems.Select(p => new DataError(null, null, p.Message))]);
        return new BrotherPtWriter(document);
    }

    /// <summary>
    /// Prüfung ohne Druckdaten (Seite Drucken, bei jeder Eingabe): bricht mit denselben Fehlern ab wie der Druck von
    /// <paramref name="document"/> mit den Werten <paramref name="values"/>, rechnet aber keine Rasterzeilen.
    /// </summary>
    /// <exception cref="ZplException">Der Druck würde abbrechen.</exception>
    internal static void Validate(LabelDocument document, ResolvedLabel values)
    {
        ArgumentNullException.ThrowIfNull(values);
        var writer = Create(document);
        writer.CheckMargin(writer.Compose(writer.Elements(values)));
    }

    /// <inheritdoc/>
    public override PrinterLanguage Language => PrinterLanguage.BrotherPt;

    /// <summary>Eine Seite je Etikett: Die Raster-Befehle haben keine Menge, Kopien sind wiederholte Seiten.</summary>
    protected override int MaxCopiesPerBlock => 1;

    /// <inheritdoc/>
    protected override bool AlwaysWholeLabel => true;

    /// <inheritdoc/>
    protected override bool CropWholeLabel => false;

    /// <inheritdoc/>
    protected override bool CanBar(int width, int height) => false;

    /// <inheritdoc/>
    protected override void WriteJobStart(LanguageOutput output)
    {
        // §2.1 (1): Invalidate (100 Bytes 00h), dann Initialize
        output.Append(new byte[InvalidateBytes]);
        output.Append([Esc, (byte)'@']);
    }

    /// <inheritdoc/>
    protected override void WriteBlock(LanguageOutput output, LabelFrame frame, IReadOnlyList<LabelElement> elements, int copies, BlockContext block)
    {
        Debug.Assert(copies == 1, "Brother P-touch: eine Seite je Block");
        Debug.Assert(frame.Width == _width && frame.Height == _height, "Brother P-touch: Größe wie im Grundteil");
        // Ohne Zähler kommen alle Seiten mit denselben Elementen: Rasterdaten nur einmal rechnen
        if (!ReferenceEquals(elements, _pageElements) || _pageData is null)
        {
            _pageData = RasterData(elements, out _pageLines);
            _pageElements = elements;
        }
        for (int copy = 0; copy < copies; copy++)
        {
            bool first = block.IsFirst && copy == 0, last = block.IsLast && copy == copies - 1;
            WritePageHeader(output, _pageLines, first);
            output.Append(_pageData);
            // §2.1 (4): 0Ch zwischen den Seiten, 1Ah nach der letzten Seite des Auftrags
            output.Append([last ? (byte)0x1A : (byte)0x0C]);
        }
    }

    /// <summary>
    /// Die Rasterzeilen einer Seite (<c>Z</c> bzw. <c>G</c> mit PackBits) aus dem Druckbereich des Etiketts; schwarze Punkte
    /// außerhalb des Druckbereichs brechen ab.
    /// </summary>
    private byte[] RasterData(IReadOnlyList<LabelElement> elements, out int lines)
    {
        var image = Compose(elements);
        CheckMargin(image);
        var tape = _tape;
        lines = PtTape.RasterLines(_width);
        bool rotate = _setup.Rotate180;
        var data = new List<byte>(lines * 4);
        var line = new byte[BrotherPtMedia.BytesPerLine];
        for (int row = 0; row < lines; row++)
        {
            Array.Clear(line);
            bool black = false;
            // Druckbild → Etikett (wie LanguageWriter.Place rückwärts): Drehung um die Mitte zurück, Verschiebung abziehen
            int printX = BrotherPtMedia.FeedDots + row;
            int x = (rotate ? _width - 1 - printX : printX) - _offsetX;
            if (x >= 0 && x < image.Width)
            {
                for (int k = 0; k < tape.PrintDots; k++)
                {
                    int printY = tape.OffsetDots + k;
                    int y = (rotate ? _height - 1 - printY : printY) - _offsetY;
                    if (y < 0 || y >= image.Height || !image.Get(x, y)) continue;
                    // Herleitung im Kopf der Klasse: erst die Nadeln für den rechten Rand, dann der Druckbereich von oben
                    int bit = tape.RightPins + k;
                    line[bit >> 3] |= (byte)(0x80 >> (bit & 7));
                    black = true;
                }
            }
            // §2.3.5: Zeilen ohne Daten als „zero raster graphics“; die erste Zeile der Seite immer als G (wie §2.2.3)
            if (!black && row > 0)
            {
                data.Add((byte)'Z');
                continue;
            }
            var packed = PackBits(line);
            data.Add((byte)'G');
            data.Add((byte)packed.Length);
            data.Add((byte)(packed.Length >> 8));
            data.AddRange(packed);
        }
        return [.. data];
    }

    /// <summary>
    /// Eine Rasterzeile nach PackBits (Handbuch §4 „M“, TIFF): eine Folge gleicher Bytes (ab zwei) als Zahl „1 − Länge“ und
    /// das Byte, verschiedene Bytes als Zahl „Länge − 1“ und die Bytes. Ergäbe das mehr als 16 Bytes, gilt die ganze Zeile
    /// als verschieden (17 Bytes: <c>0Fh</c> und die 16 Bytes), wie §4 es sagt.
    /// </summary>
    internal static byte[] PackBits(ReadOnlySpan<byte> line)
    {
        var packed = new List<byte>(line.Length + 1);
        int at = 0;
        while (at < line.Length)
        {
            int run = 1;
            while (at + run < line.Length && line[at + run] == line[at] && run < 128) run++;
            if (run >= 2)
            {
                packed.Add((byte)(sbyte)(1 - run));
                packed.Add(line[at]);
                at += run;
                continue;
            }
            // Verschiedene Bytes bis zur nächsten Folge gleicher Bytes
            int start = at;
            while (at < line.Length && at - start < 128 && (at + 1 >= line.Length || line[at + 1] != line[at])) at++;
            if (at == start) at++;
            packed.Add((byte)(at - start - 1));
            for (int i = start; i < at; i++) packed.Add(line[i]);
        }
        if (packed.Count <= line.Length) return [.. packed];
        return [(byte)(line.Length - 1), .. line];
    }

    /// <summary>Die Steuerbefehle einer Seite (Handbuch §2.1 (2), §4).</summary>
    private void WritePageHeader(LanguageOutput output, int lines, bool first)
    {
        // ESC i a 01h: Rastermodus; ESC i ! 00h: automatische Statusmeldungen an (Standard, §2.1 (2) Nr. 2; Herleitung im
        // Kopf der Klasse – nie 01h, C16a)
        output.Append([Esc, (byte)'i', (byte)'a', 0x01]);
        output.Append([Esc, (byte)'i', (byte)'!', StatusNotification]);
        // ESC i z: gültige Felder 84h (04h Breite, 80h Wiederherstellung; wie §2.2.3), Bandart 0 (nicht gültig), Breite in
        // mm, Länge 0 (§4: beim Band immer 00h), Rasterzeilen (n5 niederwertig), Seite (0 = erste), 0
        output.Append(
        [
            Esc, (byte)'i', (byte)'z',
            0x84,
            0x00,
            (byte)_tape.WidthCode,
            0x00,
            (byte)lines, (byte)(lines >> 8), (byte)(lines >> 16), (byte)(lines >> 24),
            first ? (byte)0 : (byte)1,
            0,
        ]);
        var cutter = _setup.Cutter;
        bool autoCut = cutter is { Mode: CutMode.EveryN };
        bool chain = cutter is { Mode: CutMode.EveryN, CutAfterLast: false };
        // ESC i M: Bit 6 (40h) Auto-Schnitt nach jedem Etikett; kein Spiegeldruck
        output.Append([Esc, (byte)'i', (byte)'M', autoCut ? (byte)0x40 : (byte)0x00]);
        // ESC i K: Bit 3 (08h) kein Kettendruck; kein Halbschnitt, keine Hochauflösung
        output.Append([Esc, (byte)'i', (byte)'K', chain ? (byte)0x00 : (byte)0x08]);
        // ESC i d: Rand in Punkten (n1 + n2 · 256), 14 = 2 mm (§2.3.3)
        output.Append([Esc, (byte)'i', (byte)'d', BrotherPtMedia.FeedDots, 0x00]);
        // M 02h: TIFF (PackBits)
        output.Append([(byte)'M', 0x02]);
    }

    /// <summary>Das ganze Etikett in seinen eigenen Koordinaten, ohne Verschiebung und Drehung und ungeschnitten.</summary>
    private MonoBitmap Compose(IReadOnlyList<LabelElement> elements)
    {
        var image = new MonoBitmap(_width, _height);
        foreach (var element in elements)
        {
            switch (element)
            {
                case GraphicElement graphic:
                    image.Or(graphic.Bitmap, graphic.X, graphic.Y);
                    break;
                case BarElement bar:
                    image.Fill(bar.X, bar.Y, bar.Width, bar.Height);
                    break;
            }
        }
        return image;
    }

    /// <summary>
    /// Schwarze Punkte außerhalb des Druckbereichs sind ein Fehler (§7 C14: „liegt im nicht druckbaren Rand“) – nie still
    /// abgeschnitten. Geprüft wird <paramref name="image"/> (Koordinaten des Etiketts wie im Designer) gegen den Druckbereich
    /// in diesen Koordinaten (<see cref="PtTape.DesignWindow"/>); die Meldung nennt die erste Stelle.
    /// </summary>
    private void CheckMargin(MonoBitmap image)
    {
        var (left, top, right, bottom) = _tape.DesignWindow(_width, _height, _offsetX, _offsetY, _setup.Rotate180);
        for (int y = 0; y < image.Height; y++)
        {
            bool rowInside = y >= top && y < bottom;
            int rowStart = y * image.RowBytes;
            for (int x = 0; x < image.Width; x++)
            {
                // Ganze weiße Bytes überspringen (schnell bei langen Etiketten)
                if ((x & 7) == 0 && image.Bits[rowStart + (x >> 3)] == 0)
                {
                    x += 7;
                    continue;
                }
                if (rowInside && x >= left && x < right) continue;
                if (!image.Get(x, y)) continue;
                throw MarginError(x, y);
            }
        }
    }

    /// <summary>Die Meldung zum schwarzen Punkt (<paramref name="x"/>, <paramref name="y"/>) des Etiketts im Rand.</summary>
    private ZplException MarginError(int x, int y)
    {
        var window = _tape.DesignWindow(_width, _height, _offsetX, _offsetY, _setup.Rotate180);
        double perMm = Pitch.DotsPerMm;
        int left = Math.Clamp(window.Left, 0, _width), right = Math.Clamp(window.Right, 0, _width);
        int top = Math.Clamp(window.Top, 0, _height), bottom = Math.Clamp(window.Bottom, 0, _height);
        // Schiebt die Verschiebung den ganzen Druckbereich vom Etikett, hilft kein „nach innen verschieben“: die Ursache nennen
        if (left >= right || top >= bottom)
            return ZplException.General(string.Format(CultureInfo.CurrentCulture, PtRasterStrings.PtRaster_Error_OffsetOutside,
                _tape.DisplayName, BrotherPtMedia.Mm(_setup.OffsetXMm), BrotherPtMedia.Mm(_setup.OffsetYMm)));
        string Mm(int dots) => BrotherPtMedia.Mm(dots / perMm);
        return ZplException.General(string.Format(CultureInfo.CurrentCulture, PtRasterStrings.PtRaster_Error_Margin,
            _tape.DisplayName, BrotherPtMedia.Mm(x / perMm), BrotherPtMedia.Mm(y / perMm),
            Mm(left), Mm(right), Mm(top), Mm(bottom)));
    }

    /// <summary>
    /// Das Dokument für den Grundteil: bei Verschiebung oder 180°-Drehung eine flache Kopie (dieselben Seiten, Objekte,
    /// Daten und eingebetteten Dateien, derselbe Bildordner), deren Einrichtung beides nicht hat; sonst das Dokument selbst.
    /// Gleiches Vorgehen wie bei Brother QL (<c>BrotherQlWriter</c>).
    /// </summary>
    private static LabelDocument Unshifted(LabelDocument document)
    {
        var setup = document.Setup;
        if (setup is null || setup.OffsetXMm == 0 && setup.OffsetYMm == 0 && !setup.Rotate180) return document;
        if (!ValidOffset(setup.OffsetXMm) || !ValidOffset(setup.OffsetYMm)) return document;
        // Flache Kopie der Einrichtung (alle Eigenschaften; verschachtelte Einstellungen geteilt, geändert werden nur die drei
        // Werte unten), nicht über das Dateiformat (nicht endliche Werte meldet der Grundteil mit seiner Meldung)
        var plain = new LabelSetup();
        foreach (var property in s_setupProperties) property.SetValue(plain, property.GetValue(setup));
        plain.OffsetXMm = 0;
        plain.OffsetYMm = 0;
        plain.Rotate180 = false;
        var label = document.PrimaryLabel;
        var view = new LabelDocument
        {
            FormatVersion = document.FormatVersion,
            Labels =
            [
                new LabelDefinition
                {
                    Id = label.Id,
                    Name = label.Name,
                    Description = label.Description,
                    Author = label.Author,
                    Comments = label.Comments,
                    Revision = label.Revision,
                    OriginalFileName = label.OriginalFileName,
                    OriginalTimestamp = label.OriginalTimestamp,
                    StockId = label.StockId,
                    StockName = label.StockName,
                    PrintFormId = label.PrintFormId,
                    StoreFormId = label.StoreFormId,
                    Setup = plain,
                    Variables = label.Variables,
                    Functions = label.Functions,
                    Databases = label.Databases,
                    DatabaseLinks = label.DatabaseLinks,
                    Pages = label.Pages,
                    Extra = label.Extra,
                    UseStoreForm = label.UseStoreForm,
                    ScriptLanguage = label.ScriptLanguage,
                },
            ],
            Forms = document.Forms,
            StartFormId = document.StartFormId,
            SolutionVariables = document.SolutionVariables,
            Assets = document.Assets,
            Protection = document.Protection,
            Extra = document.Extra,
        };
        LabelImages.SetBaseDirectory(view, LabelImages.BaseDirectory(document));
        return view;
    }

    // Die les- und schreibbaren Eigenschaften der Einrichtung (für die Kopie in Unshifted)
    private static readonly PropertyInfo[] s_setupProperties =
    [
        .. typeof(LabelSetup).GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.CanRead && p.CanWrite && p.GetIndexParameters().Length == 0),
    ];

    /// <summary>Wie die Prüfung im Grundteil: Verschiebung endlich, nicht negativ, höchstens <see cref="LabelValidator.MaxOffsetMm"/>.</summary>
    private static bool ValidOffset(double mm) => double.IsFinite(mm) && mm >= 0 && mm <= LabelValidator.MaxOffsetMm;
}
