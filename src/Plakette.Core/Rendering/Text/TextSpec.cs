// SPDX-License-Identifier: MIT
using System.Globalization;
using Plakette.Core.Model;
using Plakette.Core.Resources;
using Plakette.Core.Zpl;
using SkiaSharp;

namespace Plakette.Core.Rendering;

/// <summary>Womit ein Text gesetzt wird.</summary>
internal enum TextFace
{
    /// <summary>Grafikschrift (System oder Inter), immer als Grafik gedruckt.</summary>
    Graphic,
    /// <summary>Skalierbare Druckerschrift 0 (Vorschau mit Inter Bold).</summary>
    Scalable,
    /// <summary>Bitmap-Druckerschrift A … H (Vorschau zeichengenau in den Zellen der Matrix).</summary>
    Bitmap,
    /// <summary>In den Drucker geladene Schrift (Vorschau mit derselben Datei).</summary>
    Loaded,
}

/// <summary>Eine Seite der Umfließ-Kontur eines Textfelds in Punkten.</summary>
internal readonly record struct ContourSide(TextContour Shape, int Width, int Height)
{
    /// <summary>Wie weit die Kontur im Band [<paramref name="top"/>, <paramref name="bottom"/>) eines Rahmens der Höhe <paramref name="frame"/> einrückt.</summary>
    public int Indent(int top, int bottom, int frame)
    {
        if (Shape == TextContour.Rectangular || Width <= 0 || Height <= 0) return 0;
        int h = Math.Min(Height, frame);
        switch (Shape)
        {
            case TextContour.TopCut:
                return top < h ? Width : 0;
            case TextContour.BottomCut:
                return bottom > frame - h ? Width : 0;
            case TextContour.MiddleCut:
            {
                int start = (frame - h) / 2;
                return bottom > start && top < start + h ? Width : 0;
            }
            case TextContour.TopBevel:
                // Schräge von voller Breite oben bis 0 bei Höhe h: im Band zählt die oberste Stelle
                return top >= h ? 0 : (int)Math.Ceiling(Width * (h - Math.Max(0, top)) / (double)h);
            case TextContour.BottomBevel:
            {
                int start = frame - h;
                return bottom <= start ? 0 : (int)Math.Ceiling(Width * (Math.Min(frame, bottom) - start) / (double)h);
            }
            default:
                return 0;
        }
    }
}

/// <summary>
/// Die aufgelösten Einstellungen eines Texts in Druckerpunkten (Schrift, Größe, Stile, Abstände, Box bzw. Rahmen) und die
/// Entscheidung, ob eine Druckerschrift als Druckerelement (<c>^A</c>) gehen kann oder – wie die Vorschau – als Grafik.
/// </summary>
internal sealed class TextSpec
{
    public TextFace Face { get; set; }
    public string PrinterFont { get; set; } = PrinterFonts.Scalable;
    public PrinterFontInfo? PrinterInfo { get; set; }
    public BitmapFontMatrix? Matrix { get; set; }
    public SKTypeface? LoadedTypeface { get; set; }
    public string? Family { get; set; }
    public bool Bold { get; set; }
    public bool Italic { get; set; }
    public bool Underline { get; set; }
    public bool Strikeout { get; set; }

    /// <summary>Schrifthöhe in Punkten (Bitmap-Schrift: Vielfaches der Matrix).</summary>
    public int Height { get; set; }

    /// <summary>Schriftbreite in Punkten; null = natürliche Breite (nur Grafikschrift).</summary>
    public int? Width { get; set; }

    public int CharacterSpacing { get; set; }
    public int LineSpacing { get; set; }
    public TextAlign Align { get; set; }
    public bool Mirror { get; set; }
    public bool RightToLeft { get; set; }
    public bool Stacked { get; set; }

    /// <summary>Breite der Box bzw. des Rahmens; null = einzeilig und frei breit.</summary>
    public int? BoxWidth { get; set; }

    /// <summary>Höchstzahl der Zeilen der Box (Text); beim Textfeld aus der Rahmenhöhe.</summary>
    public int MaxLines { get; set; } = 1;

    /// <summary>Textfeld: fester Rahmen <see cref="BoxWidth"/> × <see cref="FrameHeight"/>.</summary>
    public bool Frame { get; set; }
    public int FrameHeight { get; set; }
    public bool AutoHeight { get; set; }
    public bool IgnoreOverflow { get; set; }
    public ContourSide ContourLeft { get; set; }
    public ContourSide ContourRight { get; set; }

    /// <summary>Die Druckerschrift kann als Druckerelement gedruckt werden (sonst als Grafik wie die Vorschau).</summary>
    public bool Native { get; set; }

    /// <summary>Fehler beim Auflösen (unbekannte Druckerschrift, fehlende Datei …); dann wird nichts gezeichnet.</summary>
    public string? Error { get; set; }

    /// <summary>Die Grafikschrift gibt es nicht, es gilt ein Ersatz (für „Ersetzen verbieten“).</summary>
    public bool Substituted { get; set; }

    /// <summary>Ersatzschriften und Formung: Grafikschrift und Druckerschrift, die als Grafik geht.</summary>
    public bool Fallback => Face == TextFace.Graphic || !Native;

    /// <summary>Eine Box oder ein Rahmen mit Umbruch.</summary>
    public bool Wraps => BoxWidth is not null;

    public TextSpec Copy() => (TextSpec)MemberwiseClone();

    /// <summary>Einstellungen eines Texts (Plakette 0.1 plus B5) bei <paramref name="dpi"/>.</summary>
    public static TextSpec From(TextItem item, string content, DotPitch dpi)
    {
        var spec = Base(item, dpi);
        if (item.BoxWidthMm is { } bw && double.IsFinite(bw) && bw > 0)
        {
            spec.BoxWidth = Math.Max(1, Units.ToDots(bw, dpi));
            spec.MaxLines = Math.Clamp(item.MaxLines, 1, TextItem.MaxLinesLimit);
        }
        spec.Native = spec.Face != TextFace.Graphic && CanPrintNative(spec, content);
        return spec;
    }

    /// <summary>Einstellungen eines Textfelds bei <paramref name="dpi"/>.</summary>
    public static TextSpec From(TextBoxItem item, string content, DotPitch dpi)
    {
        var spec = Base(item, dpi);
        spec.Frame = true;
        spec.BoxWidth = LabelLayout.Dots(item.WidthMm, dpi);
        spec.FrameHeight = LabelLayout.Dots(item.HeightMm, dpi);
        spec.AutoHeight = item.AutoFit == TextAutoFit.Height;
        spec.IgnoreOverflow = item.IgnoreOverflow;
        spec.ContourLeft = new ContourSide(Enum.IsDefined(item.ContourLeft) ? item.ContourLeft : TextContour.Rectangular,
            LabelLayout.Dots(item.ContourLeftWidthMm, dpi), LabelLayout.Dots(item.ContourLeftHeightMm, dpi));
        spec.ContourRight = new ContourSide(Enum.IsDefined(item.ContourRight) ? item.ContourRight : TextContour.Rectangular,
            LabelLayout.Dots(item.ContourRightWidthMm, dpi), LabelLayout.Dots(item.ContourRightHeightMm, dpi));
        spec.MaxLines = int.MaxValue;
        spec.Native = spec.Face != TextFace.Graphic && CanPrintNative(spec, content);
        return spec;
    }

    /// <summary>Schrift, Größe, Stile und Abstände (gemeinsam für Text und Textfeld).</summary>
    private static TextSpec Base(TextItemBase item, DotPitch dpi)
    {
        var spec = new TextSpec
        {
            Bold = item.Bold,
            Italic = item.Italic,
            Underline = item.Underline,
            Strikeout = item.Strikeout,
            CharacterSpacing = Spacing(item.CharacterSpacingMm, dpi),
            LineSpacing = Spacing(item.LineSpacingMm, dpi),
            Align = Enum.IsDefined(item.Alignment) ? item.Alignment : TextAlign.Left,
            Mirror = item.Mirror,
            RightToLeft = item.RightToLeft,
            Stacked = item.Stacked,
            Height = Math.Max(1, Units.ToDots(Clamp(item.FontHeightMm), dpi)),
        };
        // Breitenfaktor (fontScalePercent) auf die eingestellte Breite, sonst auf die Höhe bzw. die natürliche Breite
        double scale = double.IsFinite(item.FontScalePercent) && item.FontScalePercent > 0
            ? Math.Clamp(item.FontScalePercent, TextItemBase.MinFontScalePercent, TextItemBase.MaxFontScalePercent) / 100 : 1;
        int? width = item.FontWidthMm is { } fw && double.IsFinite(fw) && fw > 0
            ? ScaledDots(Clamp(fw) * scale, dpi)
            : Math.Abs(scale - 1) > 1e-9 ? ScaledDots(Clamp(item.FontHeightMm) * scale, dpi) : null;
        if (item.Font != TextFont.Printer)
        {
            spec.Face = TextFace.Graphic;
            spec.Family = item.FontFamily;
            spec.Width = width;
            EmbeddedFonts.Resolve(item.FontFamily, item.Bold, item.Italic, out _, out _, out bool substituted);
            spec.Substituted = substituted;
            return spec;
        }

        spec.PrinterFont = PrinterFonts.Normalize(item.PrinterFont);
        var info = PrinterFonts.Find(spec.PrinterFont);
        spec.PrinterInfo = info;
        switch (info?.Kind)
        {
            case PrinterFontKind.Scalable:
                spec.Face = TextFace.Scalable;
                spec.Width = width ?? spec.Height;
                break;
            case PrinterFontKind.Bitmap:
                spec.Face = TextFace.Bitmap;
                var matrix = PrinterFonts.Matrix(spec.PrinterFont, dpi.Dpi)!;
                spec.Matrix = matrix;
                spec.UppercaseOnly = info.UppercaseOnly;
                int magnifyH = PrinterFonts.Magnification(spec.Height, matrix.Height);
                // Ohne eigene Breite: dieselbe Vergrößerung wie die Höhe (die Schrift bleibt in ihren Verhältnissen)
                // Breitenfaktor ohne eigene Breite: auf die Breite der Vergrößerung der Höhe (200 % = doppelt so breit)
                int magnifyW = item.FontWidthMm is null
                    ? PrinterFonts.Magnification((int)Math.Round(magnifyH * matrix.Width * scale, MidpointRounding.AwayFromZero), matrix.Width)
                    : PrinterFonts.Magnification(width!.Value, matrix.Width);
                spec.Height = magnifyH * matrix.Height;
                spec.Width = magnifyW * matrix.Width;
                break;
            case PrinterFontKind.Loaded:
                spec.Face = TextFace.Loaded;
                spec.Width = width ?? spec.Height;
                spec.LoadedTypeface = PrinterFontStore.Typeface(spec.PrinterFont);
                if (spec.LoadedTypeface is null)
                    spec.Error = Format(TextStrings.Text_Error_LoadedFontMissing, spec.PrinterFont, spec.PrinterFont[2..], PrinterFontStore.Directory);
                break;
            case PrinterFontKind.NotYetShown:
                spec.Face = TextFace.Scalable;
                spec.Width = width ?? spec.Height;
                spec.Error = Format(TextStrings.Text_Error_PrinterFontNotYetShown, spec.PrinterFont);
                break;
            default:
                spec.Face = TextFace.Scalable;
                spec.Width = width ?? spec.Height;
                spec.Error = Format(TextStrings.Text_Error_PrinterFontUnknown, spec.PrinterFont);
                break;
        }
        return spec;
    }

    /// <summary>
    /// Ob der Drucker den Text mit seiner Schrift so druckt wie die Vorschau: keine Stile, Spiegelung, rechts nach links
    /// oder gestapelt (das kann <c>^A</c> nicht), Zeichenabstand nur ≥ 0 ohne Box (<c>^FP</c>), nur Zeichen, die die
    /// Schrift unter <c>^CI28</c> hat, Schrift 0 ab 10 Punkten, in einer Box kein Backslash (den <c>^FB</c> als Steuerfolge liest), gerade
    /// Konturen. Sonst geht der Text als Grafik (die Vorschau zeigt dann Ersatzschriften und formt die Schrift).
    /// </summary>
    internal static bool CanPrintNative(TextSpec spec, string content)
    {
        if (spec.Error is not null) return true;
        if (spec.Bold || spec.Italic || spec.Underline || spec.Strikeout || spec.Mirror || spec.RightToLeft || spec.Stacked) return false;
        if (spec.CharacterSpacing < 0 || (spec.CharacterSpacing > 0 && spec.Wraps)) return false;
        if (spec.ContourLeft.Shape != TextContour.Rectangular || spec.ContourRight.Shape != TextContour.Rectangular) return false;
        if (spec.Face == TextFace.Scalable && (spec.Height < ZplWriter.MinScalableFontDots || (spec.Width ?? spec.Height) < ZplWriter.MinScalableFontDots)) return false;
        if (spec.Wraps && ZplWriter.HasBoxControlSequence(content)) return false;
        switch (spec.Face)
        {
            case TextFace.Scalable:
                return PrinterFonts.IsNativeText(content, PrinterFontKind.Scalable);
            case TextFace.Bitmap:
                return PrinterFonts.IsNativeText(content, PrinterFontKind.Bitmap);
            case TextFace.Loaded:
                if (spec.LoadedTypeface is null) return true;
                string flat = content.Replace("\r", "", StringComparison.Ordinal).Replace("\n", "", StringComparison.Ordinal);
                if (Bidi.NeedsShaping(flat) || Bidi.HasRightToLeft(flat)) return false;
                foreach (char c in flat)
                    if (char.IsControl(c)) return false;
                using (var font = new SKFont(spec.LoadedTypeface, 12)) return flat.Length == 0 || font.ContainsGlyphs(flat);
            default:
                return false;
        }
    }

    /// <summary>Breite in Punkten, mindestens 1, höchstens 1000 mm (Schutz vor riesigen Bildern).</summary>
    private static int ScaledDots(double mm, DotPitch dpi) => Math.Max(1, Units.ToDots(Math.Min(mm, 1000), dpi));

    private static int Spacing(double mm, DotPitch dpi) =>
        double.IsFinite(mm) ? Units.ToDots(Math.Clamp(mm, -TextItemBase.MaxSpacingMm, TextItemBase.MaxSpacingMm), dpi) : 0;

    private static double Clamp(double mm) => double.IsFinite(mm) ? Math.Clamp(mm, TextItemBase.MinFontMm, TextItemBase.MaxFontMm) : TextItemBase.MinFontMm;

    private static string Format(string pattern, params object[] args) => string.Format(CultureInfo.CurrentCulture, pattern, args);

    public bool UppercaseOnly { get; set; }
}
