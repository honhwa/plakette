// SPDX-License-Identifier: MIT
using System.Diagnostics;
using System.Globalization;
using Plakette.Core.Data;
using Plakette.Core.Format;
using Plakette.Core.Model;
using Plakette.Core.Rendering;
using Plakette.Core.Resources;
using Plakette.Core.Zpl;

namespace Plakette.Core.Printing.Languages;

/// <summary>Ein Element des Etiketts in Druckerpunkten (nach Verschiebung und Drehung des ganzen Etiketts).</summary>
internal abstract record LabelElement(int X, int Y);

/// <summary>Ein schwarzes Rechteck (Linie, Balken, Seite eines Rahmens) – in jeder Sprache ein eigener Befehl.</summary>
internal sealed record BarElement(int X, int Y, int Width, int Height) : LabelElement(X, Y);

/// <summary>Eine Grafik (1 Bit, 1 = schwarz) mit der oberen linken Ecke bei (<see cref="LabelElement.X"/>, <see cref="LabelElement.Y"/>).</summary>
internal sealed record GraphicElement(int X, int Y, MonoBitmap Bitmap) : LabelElement(X, Y);

/// <summary>Größe und Einrichtung eines Etiketts in Druckerpunkten.</summary>
/// <param name="Setup">Die Einrichtung.</param>
/// <param name="Dpi">Auflösung.</param>
/// <param name="Width">Breite in Punkten.</param>
/// <param name="Height">Höhe in Punkten.</param>
internal sealed record LabelFrame(LabelSetup Setup, int Dpi, int Width, int Height)
{
    /// <summary>Punktraster des Drucks (Spezifikation 0.3 §4.6); Standard: das der ZPL-Drucker.</summary>
    public DotPitch Pitch { get; init; } = DotPitch.Zebra(Dpi);
}

/// <summary>
/// Lage eines Blocks im Auftrag (Spezifikation 0.3 §4.2): <see cref="Index"/> und <see cref="Count"/> zählen über den ganzen
/// Auftrag (alle Etiketten, alle Teilblöcke großer Kopienzahlen).
/// </summary>
/// <param name="Index">Nummer des Blocks im Auftrag, ab 0.</param>
/// <param name="Count">Zahl der Blöcke des Auftrags.</param>
/// <param name="IsFirst">Erster Block des Auftrags.</param>
/// <param name="IsLast">Letzter Block des Auftrags.</param>
internal readonly record struct BlockContext(int Index, int Count, bool IsFirst, bool IsLast);

/// <summary>
/// Gemeinsamer Teil der Druckersprachen außer ZPL (B17): Auftrag (Menge, Kopien, Daten), Anordnung wie Vorschau und ZPL,
/// je Objekt Element oder Grafik, Prüfung „Vorschau = Druck“ und Rückfall auf das ganze Etikett als Grafik.
/// </summary>
/// <remarks>
/// <para>
/// Jedes Objekt wird mit demselben Renderer wie die Vorschau gezeichnet (1 Bit, Schwelle 128). Ergibt das ein schwarzes
/// Rechteck (Linie, gefülltes Rechteck) oder einen Rahmen mit gleicher Strichstärke, geht es als Balken-Befehl der Sprache,
/// sonst als Grafik. Druckerschriften und Barcode-Befehle der Sprachen werden nicht verwendet: Sie sähen anders aus als
/// die Vorschau.
/// </para>
/// <para>
/// Danach wird geprüft, ob die Elemente (mit ODER übereinander) genau das Bild der Vorschau ergeben. Tun sie das nicht
/// (invertierte Objekte, weiße Füllungen, Hintergrundbild, Überlappungen mit Kantenglättung), geht das ganze Etikett als
/// eine Grafik – nie anders als die Vorschau. <see cref="PrinterBinding.WholeLabelAsGraphic"/> erzwingt das.
/// </para>
/// <para>
/// Verschiebung (<c>offsetXMm</c>/<c>offsetYMm</c>) und 180°-Drehung rechnet der Erzeuger selbst in die Koordinaten ein; die
/// Sprachen bekommen fertige Lagen. RFID- und NFC-Tags schreibt keine dieser Sprachen (Fehler am Objekt).
/// </para>
/// <para>
/// Spezifikation 0.3 §4.2 Auftragsrahmen: Ein Auftrag beginnt mit <see cref="BeginJob"/> (genau einmal
/// <see cref="WriteJobStart"/>), dann folgen die Blöcke mit ihrer Lage im Auftrag (<see cref="BlockContext"/>), am Ende
/// <see cref="EndJob"/> (genau einmal <see cref="WriteJobEnd"/>). §4.6: Gerendert wird im Punktraster der Sprache, Vorschau
/// und Erzeuger mit demselben Raster.
/// </para>
/// </remarks>
internal abstract class LanguageWriter
{
    private readonly LabelDocument _document;
    private readonly LabelFrame _frame;
    private readonly int _offsetX, _offsetY;
    private readonly Func<int, double>? _dotsPerMm;
    private int _jobBlocks;

    /// <summary>Erzeuger für <paramref name="document"/> im Punktraster der ZPL-Drucker (Sprachen aus 0.2).</summary>
    protected LanguageWriter(LabelDocument document) : this(document, null)
    {
    }

    /// <summary>
    /// Erzeuger für <paramref name="document"/> im Punktraster <paramref name="dotsPerMm"/> (Spezifikation 0.3 §4.6, z. B.
    /// <c>dpi / 25,4</c> für cab JScript und Brother QL, aus <c>PrinterLanguageInfo.DotsPerMm</c>); null = das der ZPL-Drucker.
    /// </summary>
    protected LanguageWriter(LabelDocument document, Func<int, double>? dotsPerMm)
    {
        ArgumentNullException.ThrowIfNull(document);
        _document = document;
        _dotsPerMm = dotsPerMm;
        var setup = document.Setup ?? throw ZplException.General(PrintStrings.Print_Zpl_SetupMissing);
        CheckSetup(document, setup);
        var pitch = DotPitch.Of(setup.Dpi, dotsPerMm);
        _frame = new LabelFrame(setup, setup.Dpi, Units.ToDots(setup.WidthMm, pitch), Units.ToDots(setup.HeightMm, pitch)) { Pitch = pitch };
        _offsetX = Units.ToDots(setup.OffsetXMm, pitch);
        _offsetY = Units.ToDots(setup.OffsetYMm, pitch);
    }

    /// <summary>Das Punktraster des Drucks (§4.6).</summary>
    protected DotPitch Pitch => _frame.Pitch;

    /// <summary>Die Sprache.</summary>
    public abstract PrinterLanguage Language { get; }

    /// <summary>Größte Kopienzahl in einem Block; mehr Kopien werden als weitere Blöcke gesendet.</summary>
    protected virtual int MaxCopiesPerBlock => 99_999_999;

    /// <summary>Wie <see cref="MaxCopiesPerBlock"/>, für den Auftragsrahmen (Zahl der Blöcke vorab, §4.2).</summary>
    internal int CopiesPerBlock => Math.Max(1, MaxCopiesPerBlock);

    /// <summary>Kann die Sprache diesen Balken als eigenen Befehl? Sonst geht er als Grafik.</summary>
    protected virtual bool CanBar(int width, int height) => true;

    /// <summary>Immer das ganze Etikett als eine Grafik (Sprachen, deren Grafiken man erst laden muss).</summary>
    protected virtual bool AlwaysWholeLabel => false;

    /// <summary>Wie <see cref="AlwaysWholeLabel"/>, für Prüfungen außerhalb des Erzeugers (Tests über alle Sprachen).</summary>
    internal bool WholeLabelOnly => AlwaysWholeLabel;

    /// <summary>Das ganze Etikett als Grafik auf die schwarzen Punkte zuschneiden (sonst in voller Größe ab 0,0).</summary>
    protected virtual bool CropWholeLabel => true;

    /// <summary>Wie viele Etiketten (Blöcke) schon geschrieben sind – für eindeutige Namen geladener Grafiken.</summary>
    protected int BlockCount { get; private set; }

    /// <summary>
    /// Schreibt einen Block: ein Etikett mit <paramref name="copies"/> Kopien; <paramref name="block"/> nennt seine Lage im
    /// Auftrag (§4.2, z. B. ein Schnitt nur im letzten Block).
    /// </summary>
    protected abstract void WriteBlock(LanguageOutput output, LabelFrame frame, IReadOnlyList<LabelElement> elements, int copies, BlockContext block);

    /// <summary>Schreibt den Anfang des Auftrags, genau einmal vor dem ersten Block (§4.2); Standard: nichts.</summary>
    protected virtual void WriteJobStart(LanguageOutput output)
    {
    }

    /// <summary>Schreibt das Ende des Auftrags, genau einmal nach dem letzten Block (§4.2); Standard: nichts.</summary>
    protected virtual void WriteJobEnd(LanguageOutput output)
    {
    }

    /// <summary>Beginnt einen Auftrag mit <paramref name="blocks"/> vorab gerechneten Blöcken und schreibt seinen Anfang.</summary>
    internal void BeginJob(int blocks, LanguageOutput output)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(blocks, 1);
        _jobBlocks = blocks;
        BlockCount = 0;
        WriteJobStart(output);
    }

    /// <summary>Schreibt das Ende des Auftrags (nach dem letzten Block).</summary>
    internal void EndJob(LanguageOutput output) => WriteJobEnd(output);

    /// <summary>Druckt das Etikett mit den Werten <paramref name="data"/> <paramref name="copies"/> Mal (nach <see cref="BeginJob"/>).</summary>
    public void Write(ResolvedLabel data, int copies, LanguageOutput output)
    {
        var elements = Elements(data);
        while (copies > 0)
        {
            int block = Math.Min(copies, CopiesPerBlock);
            // Ohne BeginJob gilt der Auftrag als genau die bisher geschriebenen Blöcke
            int count = Math.Max(_jobBlocks, BlockCount + 1);
            WriteBlock(output, _frame, elements, block, new BlockContext(BlockCount, count, BlockCount == 0, BlockCount == count - 1));
            BlockCount++;
            copies -= block;
        }
    }

    /// <summary>Die Elemente eines Etiketts, fertig verschoben, gedreht und auf das Etikett beschnitten.</summary>
    internal IReadOnlyList<LabelElement> Elements(ResolvedLabel data)
    {
        // Druckerzähler und -uhr bildet nur der ZPL-Drucker mit Druckerelementen; sonst stünde überall derselbe Wert
        if (data.PrinterFields.Count > 0) throw ZplException.General(DeviceStrings.Device_Language_PrinterFields);
        bool whole = AlwaysWholeLabel || _frame.Setup.Printer?.WholeLabelAsGraphic == true;
        var elements = new List<LabelElement>();
        using (var arrangement = LabelArrangement.Arrange(_document, data, RenderTarget.Print, _frame.Pitch))
        {
            foreach (var placed in arrangement.Items)
            {
                var item = placed.Item;
                if (placed.Error is { } error) throw ItemError(item, error);
                if (!placed.Printed) continue;
                var drawing = placed.Drawing
                    ?? throw ItemError(item, string.Format(CultureInfo.CurrentCulture, DesignerStrings.Render_TypeNotYetSupported, ItemKinds.DisplayName(item)));
                if (item is RfidTagItem or NfcTagItem)
                    throw ItemError(item, Format(DeviceStrings.Device_Language_TagNotWritten, ItemKinds.DisplayName(item), PrinterLanguages.DisplayName(Language)));
                // Invertieren (ZPL ^FR) kennt keine dieser Sprachen: das ganze Etikett als Grafik
                if (item.Inverted || item is InverseItem)
                {
                    if (item.PrintMode == PrintElementMode.AlwaysElement) throw ItemError(item, ElementImpossible());
                    whole = true;
                }
                if (whole) continue;
                AddItem(elements, placed, drawing);
            }
        }

        var full = RenderLabel(data);
        if (!whole && !Composite(elements).SameAs(full))
        {
            Trace.TraceInformation($"Plakette: {Language}: Elemente ergeben nicht das Bild der Vorschau – ganzes Etikett als Grafik.");
            whole = true;
        }
        if (whole)
        {
            elements.Clear();
            if (CropWholeLabel)
            {
                if (full.BlackBounds() is { } area) elements.Add(new GraphicElement(area.X, area.Y, full.Crop(area)));
            }
            else
            {
                elements.Add(new GraphicElement(0, 0, full));
            }
        }
        return Place(elements);
    }

    /// <summary>Ein Objekt als Balken, Rahmen (vier Balken) oder Grafik.</summary>
    private void AddItem(List<LabelElement> elements, PlacedItem placed, ItemDrawing drawing)
    {
        var item = placed.Item;
        MonoBitmap mono;
        try
        {
            using var bitmap = LabelRenderer.RenderItem(item, drawing, _frame.Pitch);
            mono = MonoBitmap.From(bitmap);
        }
        catch (Exception ex) when (ex is InvalidOperationException or InsufficientMemoryException)
        {
            throw ItemError(item, ex.Message);
        }
        if (mono.BlackBounds() is not { } area) return;
        var crop = mono.Crop(area);
        int x = placed.Bounds.X + area.X, y = placed.Bounds.Y + area.Y;
        if (item.PrintMode != PrintElementMode.AlwaysGraphic)
        {
            if (crop.IsSolid() && CanBar(crop.Width, crop.Height))
            {
                elements.Add(new BarElement(x, y, crop.Width, crop.Height));
                return;
            }
            if (crop.FrameThickness() is { } t && CanBar(crop.Width, t) && CanBar(t, crop.Height))
            {
                elements.Add(new BarElement(x, y, crop.Width, t));
                elements.Add(new BarElement(x, y + crop.Height - t, crop.Width, t));
                elements.Add(new BarElement(x, y + t, t, crop.Height - 2 * t));
                elements.Add(new BarElement(x + crop.Width - t, y + t, t, crop.Height - 2 * t));
                return;
            }
        }
        if (item.PrintMode == PrintElementMode.AlwaysElement) throw ItemError(item, ElementImpossible());
        elements.Add(new GraphicElement(x, y, crop));
    }

    /// <summary>Das Etikett, wie die Vorschau es zeigt, in 1 Bit.</summary>
    private MonoBitmap RenderLabel(ResolvedLabel data)
    {
        try
        {
            using var bitmap = LabelRenderer.Render(_document, data, new RenderOptions { DotsPerMm = _dotsPerMm });
            return MonoBitmap.From(bitmap);
        }
        catch (ArgumentOutOfRangeException ex)
        {
            throw ZplException.General(ex.Message);
        }
        catch (InvalidOperationException ex)
        {
            throw ZplException.General(ex.Message);
        }
    }

    /// <summary>Die Elemente mit ODER übereinander, in der Größe des Etiketts (ohne Verschiebung).</summary>
    private MonoBitmap Composite(IReadOnlyList<LabelElement> elements)
    {
        var result = new MonoBitmap(_frame.Width, _frame.Height);
        foreach (var element in elements)
        {
            switch (element)
            {
                case BarElement bar:
                    result.Fill(bar.X, bar.Y, bar.Width, bar.Height);
                    break;
                case GraphicElement graphic:
                    result.Or(graphic.Bitmap, graphic.X, graphic.Y);
                    break;
            }
        }
        return result;
    }

    /// <summary>Verschiebung, 180°-Drehung und Beschnitt auf das Etikett.</summary>
    private List<LabelElement> Place(List<LabelElement> elements)
    {
        int w = _frame.Width, h = _frame.Height;
        bool rotate = _frame.Setup.Rotate180;
        var result = new List<LabelElement>(elements.Count);
        foreach (var element in elements)
        {
            switch (element)
            {
                case BarElement bar:
                {
                    int x = bar.X + _offsetX, y = bar.Y + _offsetY;
                    int left = Math.Max(0, x), top = Math.Max(0, y);
                    int right = Math.Min(w, x + bar.Width), bottom = Math.Min(h, y + bar.Height);
                    if (right <= left || bottom <= top) break;
                    result.Add(rotate
                        ? new BarElement(w - right, h - bottom, right - left, bottom - top)
                        : new BarElement(left, top, right - left, bottom - top));
                    break;
                }
                case GraphicElement graphic:
                {
                    int x = graphic.X + _offsetX, y = graphic.Y + _offsetY;
                    int left = Math.Max(0, x), top = Math.Max(0, y);
                    int right = Math.Min(w, x + graphic.Bitmap.Width), bottom = Math.Min(h, y + graphic.Bitmap.Height);
                    if (right <= left || bottom <= top) break;
                    var bitmap = left == x && top == y && right - left == graphic.Bitmap.Width && bottom - top == graphic.Bitmap.Height
                        ? graphic.Bitmap
                        : graphic.Bitmap.Crop(new DotRect(left - x, top - y, right - left, bottom - top));
                    result.Add(rotate
                        ? new GraphicElement(w - right, h - bottom, bitmap.Rotate180())
                        : new GraphicElement(left, top, bitmap));
                    break;
                }
            }
        }
        return result;
    }

    /// <summary>Prüft die Einrichtung wie der ZPL-Erzeuger; was der Druck noch nicht umsetzt, bricht ab.</summary>
    private void CheckSetup(LabelDocument document, LabelSetup setup)
    {
        var errors = new List<DataError>();
        if (!Units.SupportedDpi.Contains(setup.Dpi)) errors.Add(new(null, null, Format(PrintStrings.Print_Zpl_DpiInvalid, setup.Dpi)));
        if (!InRange(setup.WidthMm, LabelSetup.MinWidthMm, LabelSetup.MaxWidthMm) || !InRange(setup.HeightMm, LabelSetup.MinHeightMm, LabelSetup.MaxHeightMm))
            errors.Add(new(null, null, Format(PrintStrings.Print_Zpl_SizeInvalid, setup.WidthMm, setup.HeightMm, LabelSetup.MinWidthMm, LabelSetup.MaxWidthMm, LabelSetup.MinHeightMm, LabelSetup.MaxHeightMm)));
        if (!InRange(setup.OffsetXMm, 0, LabelValidator.MaxOffsetMm) || !InRange(setup.OffsetYMm, 0, LabelValidator.MaxOffsetMm))
            errors.Add(new(null, null, Format(PrintStrings.Print_Zpl_OffsetInvalid, setup.OffsetXMm, setup.OffsetYMm, LabelValidator.MaxOffsetMm)));
        foreach (var path in PrintSupport.Unsupported(document, Language))
            errors.Add(new(null, null, Format(PrintStrings.Print_Zpl_SettingNotYetSupported, path)));
        if (errors.Count > 0) throw new ZplException(errors);
    }

    private static bool InRange(double value, double min, double max) => double.IsFinite(value) && value >= min && value <= max;

    private string ElementImpossible() => Format(DeviceStrings.Device_Language_ElementImpossible, PrinterLanguages.DisplayName(Language));

    /// <summary>Fehler am Objekt mit Name bzw. Kennung (wie im ZPL).</summary>
    protected static ZplException ItemError(LabelItem item, string message)
    {
        string name = Plakette.Core.Model.ItemKinds.MessageName(item);
        return ZplException.ForItem(item.Id, Format(Strings.Data_Item_ContentError, name, message));
    }

    protected static string Format(string pattern, params object[] args) => string.Format(CultureInfo.CurrentCulture, pattern, args);
}
