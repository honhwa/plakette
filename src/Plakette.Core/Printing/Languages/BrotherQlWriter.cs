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
/// Brother QL-Raster für QL-800/810W/820NWB (Spezifikation 0.3 §7 C4). Quelle: Brother, „Software Developer's Manual – Raster
/// Command Reference QL-800/810W/820NWB“, Version 1.01 (im Folgenden „Referenz“). Das ganze Etikett geht als Rasterbild:
/// Der Drucker kennt keine Schriften, Balken oder Barcodes in diesem Modus.
/// </summary>
/// <remarks>
/// <para>Aufbau eines Auftrags (Referenz §2.1 „Print data overview“, §3 „Print Command List“, §4 „Printing Command Details“):</para>
/// <list type="number">
/// <item>Anfang, genau einmal (<see cref="WriteJobStart"/>): 400 × <c>00h</c> („Invalidate“, §2.1 (1): 400 Bytes beim
/// QL-800), dann <c>ESC @</c> („Initialize“).</item>
/// <item>Je Seite (ein Block = ein Etikett, <see cref="MaxCopiesPerBlock"/> = 1): <c>ESC i a 01h</c> (Rastermodus),
/// <c>ESC i z</c> (Medium, Zahl der Rasterzeilen, erste Seite), <c>ESC i M</c> (Auto-Schnitt), bei „alle n“
/// <c>ESC i A n</c>, <c>ESC i K</c> (Schnitt am Ende), <c>ESC i d</c> (Rand: gestanzt 0, Endlosband 35 Punkte = 3 mm,
/// §2.3.3). Keine Kompression (<c>M</c>) und kein <c>Z</c>: laut §4 kann der QL-800 beides nicht.</item>
/// <item>Je Rasterzeile <c>g 00h 5Ah</c> und 90 Bytes (720 Nadeln, höchstwertiges Bit zuerst, §2.3.5 und §4 „Raster
/// graphics transfer“).</item>
/// <item>Seitenende: <c>0Ch</c> („Print command“), wenn weitere Seiten folgen; <c>1Ah</c> („Print command with
/// feeding“) nur nach der letzten Seite des Auftrags.</item>
/// </list>
/// <para>
/// Rasterbild = Druckbereich laut Medientabelle (<see cref="BrotherQlMedia"/>): ohne Breitenversatz links und rechts, beim
/// gestanzten Etikett ab dem Längenversatz in der Länge des Druckbereichs, beim Endlosband die Länge des Etiketts ohne den
/// Vorschub am Anfang und am Ende (§2.3.2 (a): Länge = Druckbereichslänge + zweimal Längenversatz, der Längenversatz ist der
/// Vorschub aus §2.3.3). So ist ein Etikett von n mm auch als Abschnitt n mm lang und alles steht an derselben Stelle wie in
/// der Vorschau. Schwarze Punkte außerhalb des Druckbereichs sind ein Fehler, nie still abgeschnitten.
/// </para>
/// <para>
/// Verschiebung (<c>offsetXMm</c>/<c>offsetYMm</c>) und 180°-Drehung rechnet dieser Erzeuger selbst ein, nicht der
/// Grundteil: Der Grundteil schnitte beim Verschieben ab, was über den rechten oder unteren Rand des Etiketts geschoben wird,
/// bevor der Erzeuger es sieht. So prüft der Erzeuger den Rand am ungeschnittenen Etikett in dessen Koordinaten (wie
/// Designer und Vorschau), und was eine Verschiebung aus dem Druckbereich schiebt, ist ein Fehler statt still verloren.
/// </para>
/// <para>
/// Bildrichtung (eigene Herleitung aus den Abbildungen der Referenz, an Hardware zu prüfen – Prüfplan §12): §2.3.2 (a)
/// „Portrait“ zeigt die Förderrichtung nach oben, der obere Rand des Etiketts kommt zuerst; die erste Rasterzeile ist
/// deshalb die oberste Zeile des Druckbereichs (§2.3.5: „RasterLine 1“ liegt am Kopf, in Förderrichtung vorn). Die
/// Nadelabbildung in §2.3.5 zeigt dieselbe Lage um 90° gedreht (Förderrichtung nach links): Das erste Byte der Zeile liegt
/// oben auf der Seite der rechten Randnadeln, das letzte Byte unten bei „0 pin“ auf der Seite der linken Randnadeln. Dreht
/// man das Etikett so, dass sein oberer Rand nach links zeigt, zeigt sein rechter Rand nach oben. Also: die Bits einer Zeile
/// in Senderichtung = erst die rechten Randnadeln (0), dann der Druckbereich vom rechten zum linken Rand des Etiketts, zuletzt
/// die linken Randnadeln (0). Gegenüber einem Bild „links nach rechts“ ist jede Zeile also gespiegelt.
/// </para>
/// <para>
/// Schneiden (§4 <c>ESC i M</c> Bit 7 „Auto cut“, <c>ESC i A</c> „cut each * labels“ 1 … 255, <c>ESC i K</c> Bit 4 „Cut at
/// end“, ab Werk an): ohne Schneidwerk M = 0, K = 0; „am Ende des Auftrags“ M = 0, K = 08h; „alle n“ M = 40h, A = n,
/// K = 08h nur mit „nach dem letzten schneiden“.
/// </para>
/// </remarks>
internal sealed class BrotherQlWriter : LanguageWriter
{
    private const byte Esc = 0x1B;

    /// <summary>Länge von „Invalidate“ am Anfang des Auftrags (Referenz §2.1 (1): 400 Bytes).</summary>
    internal const int InvalidateBytes = 400;

    private readonly QlMedium _medium;

    // Die Einrichtung des Etiketts (mit Verschiebung und Drehung); der Grundteil sieht eine Kopie ohne beides
    private readonly LabelSetup _setup;
    private readonly int _width, _height, _offsetX, _offsetY;

    // Rasterdaten der zuletzt geschriebenen Seite (gleiche Elemente = gleiche Seite, ohne Zähler bei jeder Kopie)
    private IReadOnlyList<LabelElement>? _pageElements;
    private byte[]? _pageData;
    private int _pageLines;

    private BrotherQlWriter(LabelDocument document) : base(Unshifted(document), BrotherQlLanguage.Info.DotsPerMm)
    {
        // Create hat die Einrichtung schon geprüft; der Basiskonstruktor prüft Größe und umgesetzte Einstellungen
        _setup = document.Setup!;
        _medium = BrotherQlMedia.Find(_setup) ?? throw PrinterLanguages.NotPrinted("setup.widthMm");
        // Wie im Grundteil: Größe und Verschiebung im Punktraster der Sprache
        _width = Units.ToDots(_setup.WidthMm, Pitch);
        _height = Units.ToDots(_setup.HeightMm, Pitch);
        _offsetX = Units.ToDots(_setup.OffsetXMm, Pitch);
        _offsetY = Units.ToDots(_setup.OffsetYMm, Pitch);
    }

    /// <summary>
    /// Der Erzeuger für <paramref name="document"/>. Was Brother QL nicht druckt (Auflösung, Format, Länge, Schwarzmarke,
    /// Schwärzung, Geschwindigkeit, Schneiden), bricht vorher mit den Meldungen aus <see cref="QlRasterStrings"/> ab.
    /// </summary>
    /// <exception cref="ZplException">Die Einrichtung passt nicht zu Brother QL oder ist ungültig.</exception>
    public static BrotherQlWriter Create(LabelDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (document.Setup is { } setup && BrotherQlMedia.Problems(setup) is { Count: > 0 } problems)
            throw new ZplException([.. problems.Select(p => new DataError(null, null, p.Message))]);
        return new BrotherQlWriter(document);
    }

    /// <summary>
    /// Prüfung ohne Druckdaten (Seite Drucken, bei jeder Eingabe): bricht mit denselben Fehlern ab wie der Druck von
    /// <paramref name="document"/> mit den Werten <paramref name="values"/> (Einrichtung, Objekte, Schwarzes im nicht
    /// druckbaren Rand), rechnet aber keine Rasterzeilen und keinen Text daraus.
    /// </summary>
    /// <exception cref="ZplException">Der Druck würde abbrechen.</exception>
    internal static void Validate(LabelDocument document, ResolvedLabel values)
    {
        ArgumentNullException.ThrowIfNull(values);
        var writer = Create(document);
        writer.CheckMargin(writer.Compose(writer.Elements(values)));
    }

    /// <inheritdoc/>
    public override PrinterLanguage Language => PrinterLanguage.BrotherQl;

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
        // §2.1 (1): Invalidate (400 Bytes 00h), dann Initialize
        output.Append(new byte[InvalidateBytes]);
        output.Append([Esc, (byte)'@']);
    }

    /// <inheritdoc/>
    protected override void WriteBlock(LanguageOutput output, LabelFrame frame, IReadOnlyList<LabelElement> elements, int copies, BlockContext block)
    {
        Debug.Assert(copies == 1, "Brother QL: eine Seite je Block");
        Debug.Assert(frame.Width == _width && frame.Height == _height, "Brother QL: Größe wie im Grundteil");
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
    /// Die Rasterzeilen einer Seite (je <c>g 00h 5Ah</c> und 90 Bytes) aus dem Druckbereich des Etiketts; schwarze Punkte
    /// außerhalb des Druckbereichs brechen ab.
    /// </summary>
    private byte[] RasterData(IReadOnlyList<LabelElement> elements, out int lines)
    {
        var image = Compose(elements);
        CheckMargin(image);
        var medium = _medium;
        int left = medium.WidthOffsetDots, top = medium.LengthOffsetDots, width = medium.PrintWidthDots;
        lines = medium.RasterLines(_height);
        bool rotate = _setup.Rotate180;

        const int lineLength = 3 + BrotherQlMedia.BytesPerLine;
        var data = new byte[lines * lineLength];
        for (int row = 0; row < lines; row++)
        {
            int at = row * lineLength;
            data[at] = (byte)'g';
            data[at + 1] = 0x00;
            data[at + 2] = BrotherQlMedia.BytesPerLine;
            // Druckbild → Etikett (wie LanguageWriter.Place rückwärts): Drehung um die Mitte zurück, Verschiebung abziehen
            int printY = top + row;
            int y = (rotate ? _height - 1 - printY : printY) - _offsetY;
            if (y < 0 || y >= image.Height) continue;
            for (int column = 0; column < width; column++)
            {
                int printX = left + column;
                int x = (rotate ? _width - 1 - printX : printX) - _offsetX;
                if (x < 0 || x >= image.Width || !image.Get(x, y)) continue;
                // Herleitung im Kopf der Klasse: erst die rechten Randnadeln, dann der Druckbereich von rechts nach links
                int bit = medium.RightPins + (width - 1 - column);
                data[at + 3 + (bit >> 3)] |= (byte)(0x80 >> (bit & 7));
            }
        }
        return data;
    }

    /// <summary>Die Steuerbefehle einer Seite (Referenz §2.1 (2), §4).</summary>
    private void WritePageHeader(LanguageOutput output, int lines, bool first)
    {
        var medium = _medium;
        // ESC i a 01h: Rastermodus
        output.Append([Esc, (byte)'i', (byte)'a', 0x01]);
        // ESC i z: gültige Felder (02h Medientyp, 04h Breite, gestanzt 08h Länge, 80h Wiederherstellung), Medientyp
        // (0Ah Endlosband, 0Bh gestanzt), Breite und Länge in mm, Rasterzeilen (Little-Endian), Seite (0 = erste), 0
        byte flags = (byte)(0x02 | 0x04 | 0x80 | (medium.DieCut ? 0x08 : 0x00));
        output.Append(
        [
            Esc, (byte)'i', (byte)'z',
            flags,
            medium.DieCut ? (byte)0x0B : (byte)0x0A,
            (byte)medium.NominalWidthMm,
            (byte)medium.NominalLengthMm,
            (byte)lines, (byte)(lines >> 8), (byte)(lines >> 16), (byte)(lines >> 24),
            first ? (byte)0 : (byte)1,
            0,
        ]);
        var cutter = _setup.Cutter;
        bool everyN = cutter is { Mode: CutMode.EveryN };
        bool cutAtEnd = cutter is { Mode: CutMode.EndOfJob } || everyN && cutter!.CutAfterLast;
        // ESC i M: Bit 7 (40h) Auto-Schnitt
        output.Append([Esc, (byte)'i', (byte)'M', everyN ? (byte)0x40 : (byte)0x00]);
        // ESC i A n: Schnitt alle n Etiketten (1 … 255, geprüft in BrotherQlMedia)
        if (everyN) output.Append([Esc, (byte)'i', (byte)'A', (byte)cutter!.Count]);
        // ESC i K: Bit 4 (08h) Schnitt am Ende (ab Werk an, deshalb immer gesendet); keine Hochauflösung, kein Zweifarbdruck
        output.Append([Esc, (byte)'i', (byte)'K', cutAtEnd ? (byte)0x08 : (byte)0x00]);
        // ESC i d: Rand in Punkten (Little-Endian); gestanzt nur 0 (§4), Endlosband der Vorschub aus §2.3.3
        int margin = medium.DieCut ? 0 : medium.LengthOffsetDots;
        output.Append([Esc, (byte)'i', (byte)'d', (byte)margin, (byte)(margin >> 8)]);
    }

    /// <summary>
    /// Das ganze Etikett in seinen eigenen Koordinaten, ohne Verschiebung und Drehung und ungeschnitten (der Grundteil hat
    /// beides nicht gesehen, siehe <see cref="Unshifted"/>).
    /// </summary>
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
    /// Schwarze Punkte außerhalb des Druckbereichs sind ein Fehler (§7 C4: „liegt im nicht druckbaren Rand“) – nie still
    /// abgeschnitten, auch nicht, wenn erst die Verschiebung sie über den Rand des Etiketts schiebt. Geprüft wird
    /// <paramref name="image"/> (Koordinaten des Etiketts wie im Designer) gegen den Druckbereich in diesen Koordinaten
    /// (<see cref="QlMedium.DesignWindow"/>, nicht auf das Etikett begrenzt); die Meldung nennt die erste Stelle.
    /// </summary>
    private void CheckMargin(MonoBitmap image)
    {
        var (left, top, right, bottom) = _medium.DesignWindow(_width, _height, _offsetX, _offsetY, _setup.Rotate180);
        for (int y = 0; y < image.Height; y++)
        {
            bool rowInside = y >= top && y < bottom;
            int rowStart = y * image.RowBytes;
            for (int x = 0; x < image.Width; x++)
            {
                // Ganze weiße Bytes überspringen (schnell bei großen Etiketten)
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
        var window = _medium.DesignWindow(_width, _height, _offsetX, _offsetY, _setup.Rotate180);
        double perMm = Pitch.DotsPerMm;
        // Der Bereich auf dem Etikett (eine Verschiebung kann ihn über den Rand hinaus verlegen)
        int left = Math.Clamp(window.Left, 0, _width), right = Math.Clamp(window.Right, 0, _width);
        int top = Math.Clamp(window.Top, 0, _height), bottom = Math.Clamp(window.Bottom, 0, _height);
        // Schiebt die Verschiebung den ganzen Druckbereich vom Etikett, hilft kein „nach innen verschieben“: die Ursache nennen
        if (left >= right || top >= bottom)
            return ZplException.General(string.Format(CultureInfo.CurrentCulture, QlRasterStrings.QlRaster_Error_OffsetOutside,
                _medium.DisplayName, BrotherQlMedia.Mm(_setup.OffsetXMm), BrotherQlMedia.Mm(_setup.OffsetYMm)));
        string Mm(int dots) => BrotherQlMedia.Mm(dots / perMm);
        return ZplException.General(string.Format(CultureInfo.CurrentCulture, QlRasterStrings.QlRaster_Error_Margin,
            _medium.DisplayName, BrotherQlMedia.Mm(x / perMm), BrotherQlMedia.Mm(y / perMm),
            Mm(left), Mm(right), Mm(top), Mm(bottom)));
    }

    /// <summary>
    /// Das Dokument für den Grundteil: bei Verschiebung oder 180°-Drehung eine flache Kopie (dieselben Seiten, Objekte,
    /// Daten und eingebetteten Dateien, derselbe Bildordner), deren Einrichtung beides nicht hat – der Grundteil liefert dann
    /// das ganze Etikett ungeschnitten in seinen eigenen Koordinaten, und <see cref="RasterData"/> rechnet Verschiebung und
    /// Drehung ein. Ohne beides oder bei ungültiger Verschiebung (die meldet der Grundteil) das Dokument selbst.
    /// </summary>
    private static LabelDocument Unshifted(LabelDocument document)
    {
        var setup = document.Setup;
        if (setup is null || setup.OffsetXMm == 0 && setup.OffsetYMm == 0 && !setup.Rotate180) return document;
        if (!ValidOffset(setup.OffsetXMm) || !ValidOffset(setup.OffsetYMm)) return document;
        // Flache Kopie der Einrichtung (alle Eigenschaften; verschachtelte Einstellungen geteilt, geändert werden nur die drei
        // Werte unten). Nicht über das Dateiformat: Das scheiterte an nicht endlichen Werten (z. B. NaN), bevor der Grundteil
        // sie mit seiner Meldung ablehnt.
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
