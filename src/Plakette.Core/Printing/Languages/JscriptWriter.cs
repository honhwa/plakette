// SPDX-License-Identifier: MIT
using System.Globalization;
using Plakette.Core.Data;
using Plakette.Core.Model;
using Plakette.Core.Resources;
using Plakette.Core.Zpl;

namespace Plakette.Core.Printing.Languages;

/// <summary>
/// Erzeuger für cab JScript (Spezifikation 0.3 §7 C2). Quelle aller Angaben: cab „JScript Programming Manual“, Ausgabe 07/2026,
/// Firmware 5.48; die Abschnitte stehen an den Stellen, die sie betreffen. Eigener Code nach der Beschreibung, kein Text
/// und kein Beispiel aus dem Handbuch.
/// </summary>
/// <remarks>
/// <para>
/// Das ganze Etikett geht als ein Bild (wie DPL): Es wird vor dem Auftrag als monochromes BMP geladen (3.3 <c>d</c>,
/// Bilddaten zwischen <c>ESC .</c> nach 2.3, jedes <c>ESC</c> darin verdoppelt nach 2.1, CR LF nach dem schließenden
/// <c>ESC .</c>), dann folgt je Block der Auftrag <c>m m</c> (3.9) · <c>J</c> (4.10) · <c>H</c> (4.8, nur mit
/// Geschwindigkeit) · <c>S</c> (4.15) · <c>C</c> (4.3, nur beim Schneiden) · <c>P</c> (4.13, nur beim Spenden) ·
/// <c>I 0,0,0;name</c> (4.9) · <c>A n</c> (4.1) und danach <c>e IMG;name</c> (3.4). Jede Zeile endet mit CR LF (1.3).
/// </para>
/// <para>
/// Maße in Millimetern mit genau vier Nachkommastellen; Punkte n bei d dpi sind <c>n · 25,4 / d</c> mm (Punktraster
/// <c>dpi / 25,4</c>, §4.6). Drehung um 180° und Verschiebung stecken schon im Bild (<see cref="LanguageWriter"/>), es wird
/// kein <c>O</c> gesendet. Die Druckart (Thermotransfer/Thermodirekt) sendet Plakette nie; es gilt das Druckermenü.
/// </para>
/// <para>
/// Gewählte Lesarten (Hardware-Prüfpunkte in <c>docs/hardware-test-plan.md</c> §11): das Bild wird direkt nach <c>A</c>
/// gelöscht (3.4 und der Hinweis in 4.9, unbenutzte Bilder zu löschen; wann Kleinbuchstaben-Befehle ausgeführt werden,
/// klären 1.4/3.4 nicht); Schwarzmarke über den Sensor <c>l2</c> (Reflexmarke unten, laut 4.15 in allen Generationen
/// vorhanden, anders als <c>l0</c>); <c>C e</c> zusätzlich zu <c>C n</c> für den Rest; Blockgröße 9 999 (4.1 nennt keine
/// Höchstzahl).
/// </para>
/// </remarks>
internal sealed class JscriptWriter : LanguageWriter
{
    /// <summary>
    /// Höchstzahl der Etiketten je <c>A</c>-Befehl – eine gewählte Erzeugerkonstante, nicht aus dem Handbuch (4.1 nennt keine
    /// Höchstzahl; 9 999 ist der Zählbereich von <c>C n</c> in 4.3). Mehr Etiketten gehen in weiteren Blöcken.
    /// </summary>
    public const int MaxCopies = 9_999;

    /// <summary>Größte Zahl bei <c>C n</c> (Handbuch 4.3: 1 … 9 999).</summary>
    public const int MaxCutCount = 9_999;

    /// <summary>Kleinster und größter Wert der Wärme bei <c>H</c> (Handbuch 4.8: −20 … +20).</summary>
    public const int MaxHeat = 20;

    private const char Esc = '\u001B';
    private const string NewLine = "\r\n";

    private JscriptWriter(LabelDocument document) : base(document, JscriptLanguage.DotsPerMm)
    {
    }

    /// <summary>
    /// Der Erzeuger für <paramref name="document"/>. Schwärzung ohne Geschwindigkeit ist „noch nicht gedruckt“ mit der
    /// Erklärung aus <see cref="JscriptStrings"/> (bei cab gibt es die Wärme nur zusammen mit der Geschwindigkeit, 4.8).
    /// </summary>
    /// <exception cref="ZplException">Einrichtung ungültig oder noch nicht gedruckt (übersetzte Meldungen).</exception>
    public static JscriptWriter Create(LabelDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        var errors = new List<DataError>();
        string darkness = NotPrinted("setup.darkness");
        if (document.Setup is { Darkness: not null, SpeedIps: null })
            errors.Add(new DataError(null, null, darkness + " " + JscriptStrings.Jscript_DarknessNeedsSpeed));
        try
        {
            var writer = new JscriptWriter(document);
            if (errors.Count == 0) return writer;
        }
        catch (ZplException ex)
        {
            // Die allgemeine Meldung zu setup.darkness steht oben schon mit Erklärung
            bool explained = errors.Count > 0;
            errors.AddRange(ex.Errors.Where(e => !explained || e.Message != darkness).ToList());
        }
        throw new ZplException(errors);
    }

    /// <inheritdoc/>
    public override PrinterLanguage Language => PrinterLanguage.Jscript;

    /// <inheritdoc/>
    protected override int MaxCopiesPerBlock => MaxCopies;

    /// <inheritdoc/>
    /// <remarks>Balken als <c>G</c> erst nach einer Prüfung an Hardware (Spezifikation 0.3 §7 C2).</remarks>
    protected override bool CanBar(int width, int height) => false;

    /// <inheritdoc/>
    protected override bool AlwaysWholeLabel => true;

    /// <inheritdoc/>
    protected override bool CropWholeLabel => false;

    /// <inheritdoc/>
    protected override void WriteBlock(LanguageOutput output, LabelFrame frame, IReadOnlyList<LabelElement> elements, int copies, BlockContext block)
    {
        var setup = frame.Setup;
        string name = ImageName(block.Index);
        string? cut = CutLines(setup, copies, block);

        // 3.3: Bild laden, Daten zwischen ESC . (2.3) mit verdoppeltem ESC (2.1), CR LF nach dem schließenden ESC .
        output.Ascii("d BMP;" + name + NewLine);
        output.Append([(byte)Esc, (byte)'.']);
        output.Append(Escaped(BitmapFormats.Bmp(Image(frame, elements), BitmapFormats.PixelsPerMeter(frame.Dpi))));
        output.Append([(byte)Esc, (byte)'.']);
        output.Ascii(NewLine);

        // 3.9 Millimeter, 4.10 Auftrag
        output.Ascii("m m" + NewLine);
        output.Ascii("J" + NewLine);
        // 4.8: Geschwindigkeit in mm/s (Pflicht), Wärme −20 … +20 nur mit Geschwindigkeit
        if (setup.SpeedIps is { } speed)
        {
            string heat = setup.Darkness is { } darkness ? "," + Heat(darkness).ToString(CultureInfo.InvariantCulture) : "";
            output.Ascii("H " + SpeedMmPerSecond(speed).ToString(CultureInfo.InvariantCulture) + heat + NewLine);
        }
        // 4.15: Sensor; Nullpunkt 0,0; Höhe, Höhe plus Lücke (Endlos: Höhe), Breite
        double height = Mm(frame.Height, frame.Dpi), width = Mm(frame.Width, frame.Dpi);
        double pitch = setup.Media == MediaType.Continuous ? height : height + LanguageDefaults.GapMm;
        output.Ascii("S " + SensorType(setup.Media) + ";0,0," + Number(height) + "," + Number(pitch) + "," + Number(width) + NewLine);
        // 4.3 nach S; 4.13 nach S
        if (cut is not null) output.Ascii(cut);
        if (setup.PrintMode == PrintMode.PeelOff) output.Ascii("P" + NewLine);
        // 4.9: das Bild an 0,0 ohne Drehung; 4.1: Menge
        output.Ascii("I 0,0,0;" + name + NewLine);
        output.Ascii("A " + copies.ToString(CultureInfo.InvariantCulture) + NewLine);
        // 3.4: Bild wieder löschen (gewählte Lesart, Hardware-Prüfpunkt)
        output.Ascii("e IMG;" + name + NewLine);
    }

    /// <summary>
    /// Name des Bildes eines Blocks: <c>PLK</c> und fünfstellige Blocknummer (<c>Index % 100000</c>) – 8 Zeichen, die
    /// Höchstlänge laut 3.3.
    /// </summary>
    internal static string ImageName(int index) =>
        "PLK" + (index % 100_000).ToString("00000", CultureInfo.InvariantCulture);

    /// <summary>
    /// Die Zeilen von <c>C</c> für diesen Block (Handbuch 4.3) bzw. null. Am Ende des Auftrags: <c>C e</c> nur im letzten
    /// Block. Nach je n: <c>C n</c> nur, wenn der Auftrag genau ein Block ist (der Zähler von <c>C n</c> gilt laut 4.3 nur
    /// innerhalb eines Auftrags), mit Rest und „nach dem letzten schneiden“ zusätzlich <c>C e</c>. Druckmodus Schneiden ohne
    /// Einstellungen des Schneidwerks: nach jedem Etikett (<c>C 1</c>).
    /// </summary>
    /// <exception cref="ZplException">Nach je n über mehrere Blöcke: <c>setup.cutter.count</c> noch nicht gedruckt.</exception>
    private static string? CutLines(LabelSetup setup, int copies, BlockContext block)
    {
        switch (setup.Cutter)
        {
            case { Mode: CutMode.EndOfJob }:
                return block.IsLast ? "C e" + NewLine : null;
            case { Mode: CutMode.EveryN } cutter:
            {
                if (block.Count != 1)
                    throw ZplException.General(NotPrinted("setup.cutter.count") + " "
                        + string.Format(CultureInfo.CurrentCulture, JscriptStrings.Jscript_CutCountOneBlock, MaxCopies.ToString("N0", CultureInfo.CurrentCulture)));
                string lines = "C " + cutter.Count.ToString(CultureInfo.InvariantCulture) + NewLine;
                if (cutter.CutAfterLast && copies % cutter.Count != 0) lines += "C e" + NewLine;
                return lines;
            }
            case null when setup.PrintMode == PrintMode.Cutter:
                return "C 1" + NewLine;
            default:
                // Andere Arten meldet LanguageSupport.CheckValue vorher als „noch nicht gedruckt“
                return null;
        }
    }

    /// <summary>Das Bild des ganzen Etiketts in Etikettengröße, die Elemente (schon verschoben und gedreht) an ihrer Stelle.</summary>
    private static MonoBitmap Image(LabelFrame frame, IReadOnlyList<LabelElement> elements)
    {
        if (elements is [GraphicElement { X: 0, Y: 0 } only] && only.Bitmap.Width == frame.Width && only.Bitmap.Height == frame.Height)
            return only.Bitmap;
        var image = new MonoBitmap(frame.Width, frame.Height);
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

    /// <summary>Verdoppelt jedes <c>ESC</c> (1Bh) in Bilddaten (Handbuch 2.1).</summary>
    internal static byte[] Escaped(ReadOnlySpan<byte> data)
    {
        int count = data.Count((byte)Esc);
        if (count == 0) return data.ToArray();
        var result = new byte[data.Length + count];
        int at = 0;
        foreach (byte b in data)
        {
            result[at++] = b;
            if (b == (byte)Esc) result[at++] = b;
        }
        return result;
    }

    /// <summary>Sensor für <c>S</c> (Handbuch 4.15): <c>l1</c> Lücke, <c>e</c> Endlos, <c>l2</c> Reflexmarke unten (Schwarzmarke).</summary>
    internal static string SensorType(MediaType media) => media switch
    {
        MediaType.Continuous => "e",
        MediaType.BlackMark => "l2",
        _ => "l1",
    };

    /// <summary>Geschwindigkeit in ganzen mm/s aus Zoll je Sekunde: <c>round(ips · 25,4)</c> (Handbuch 4.8 zeigt nur ganze mm/s).</summary>
    internal static int SpeedMmPerSecond(int speedIps) => (int)Math.Round(speedIps * Units.MmPerInch, MidpointRounding.AwayFromZero);

    /// <summary>Wärme aus der Schwärzung 0 … 30: <c>round((s − 15) · 4 / 3)</c>, begrenzt auf −20 … +20 (Handbuch 4.8).</summary>
    internal static int Heat(int darkness) =>
        Math.Clamp((int)Math.Round((darkness - 15) * 4.0 / 3.0, MidpointRounding.AwayFromZero), -MaxHeat, MaxHeat);

    /// <summary>Millimeter aus Punkten im Punktraster <c>dpi / 25,4</c> (§4.6): <c>n · 25,4 / dpi</c>, auf vier Stellen gerundet.</summary>
    internal static double Mm(int dots, int dpi) => Math.Round(dots * Units.MmPerInch / dpi, 4, MidpointRounding.AwayFromZero);

    /// <summary>Eine Zahl mit genau vier Nachkommastellen und Dezimalpunkt.</summary>
    internal static string Number(double value) => value.ToString("0.0000", CultureInfo.InvariantCulture);

    private static string NotPrinted(string path) =>
        string.Format(CultureInfo.CurrentCulture, PrintStrings.Print_Zpl_SettingNotYetSupported, path);
}
