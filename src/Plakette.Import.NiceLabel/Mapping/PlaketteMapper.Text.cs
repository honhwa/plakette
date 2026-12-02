// SPDX-License-Identifier: MIT
using Plakette.Core.Data;
using System.Text.RegularExpressions;
using N = Plakette.Import.NiceLabel.Model;
using P = Plakette.Core.Model;

namespace Plakette.Import.NiceLabel.Mapping;

internal static partial class PlaketteMapper
{
    /// <summary>Druckerschriften, die Plakette 0.2 als Modellwert kennt (Spezifikation 0.2 §4.1).</summary>
    private static readonly HashSet<string> PrinterFonts = new(StringComparer.Ordinal)
    {
        "0", "A", "B", "C", "D", "E", "F", "G", "H", "P", "Q", "R", "S", "T", "U", "V", "GS",
    };

    [GeneratedRegex(@"^(?:ZEBRA|ZDESIGNER)\s+(\S{1,3})$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex PrinterFontName();

    /// <summary>Text, Textfeld, Text auf Bogen, Rich Text.</summary>
    private static P.LabelItem MapText(LabelScope scope, N.TextItem t, string at)
    {
        var ctx = scope.Context;
        var id = scope.ItemId(t.Id);
        var rect = t.Geometry as N.RectGeometry;
        var content = ItemContent(scope, t.Content, at, id, out var sample);

        if (t.RichTextFormatting)
        {
            var rich = new P.RichTextItem
            {
                WidthMm = Positive(rect?.Width, 60),
                HeightMm = Positive(rect?.Height, 30),
                RightToLeft = t.RTLPrinting,
                IgnoreOverflow = t.IgnoreExcessiveContent,
                AutoFit = AutoFit(t.BestFit),
                AutoFitMinFontMm = t.BestFitMinimumFontSize > 0 ? MapContext.PtToMm(t.BestFitMinimumFontSize) : null,
                Color = MapContext.Color(t.Font.Color),
            };
            if (t.Content.Source is not null || string.IsNullOrEmpty(t.Content.FixedText) || !t.Content.FixedText.TrimStart().StartsWith("{\\rtf", StringComparison.Ordinal))
            {
                rich.Paragraphs.Add(new P.RichTextParagraph
                {
                    Alignment = Align(t.TextBoxAlignment),
                    Runs = [new P.RichTextRun { Text = content, FontFamily = t.Font.Name, FontHeightMm = Font(t.Font.Height), Bold = t.Font.Weight >= 700, Italic = t.Font.Italic }],
                });
                if (t.Content.Source is not null) ctx.Approx("text.richText.source", at, id, t.Name);
            }
            else
            {
                rich.Paragraphs.AddRange(RtfReader.Read(t.Content.FixedText, t.Font.Name, Font(t.Font.Height)));
                ctx.Approx("text.richText", at, id, t.Name, MapContext.Num(rich.Paragraphs.Count));
            }
            if (t.AlternativeRendering) ctx.Missing("text.alternativeRendering", at, id, t.Name);
            if (t.Rfid is not null) ctx.Missing("rfid.readAndPrint.richText", at, id, t.Name);
            return rich;
        }

        P.TextItemBase target;
        switch (t.TextType)
        {
            case N.TextType.TextBox:
                var box = new P.TextBoxItem
                {
                    WidthMm = Positive(rect?.Width, 40),
                    HeightMm = Positive(rect?.Height, 20),
                    AutoFit = AutoFit(t.BestFit),
                    AutoFitMinFontMm = t.BestFitMinimumFontSize > 0 ? MapContext.PtToMm(t.BestFitMinimumFontSize) : null,
                    AutoFitMaxFontMm = t.BestFitMaximumFontSize > 0 ? MapContext.PtToMm(t.BestFitMaximumFontSize) : null,
                    AutoFitMinScalePercent = t.BestFitMinimumFontScaling > 0 ? t.BestFitMinimumFontScaling : 10,
                    AutoFitMaxScalePercent = t.BestFitMaximumFontScaling > 0 ? t.BestFitMaximumFontScaling : 100,
                    IgnoreOverflow = t.IgnoreExcessiveContent,
                    SizeGroup = t.UseSameSize && !string.IsNullOrEmpty(t.SizeGroup) ? t.SizeGroup : null,
                    ContourLeft = Contour(t.LeftBoundaryShape),
                    ContourRight = Contour(t.RightBoundaryShape),
                };
                if (t.LeftBoundaryShape != N.TextBoxBoundaryShape.Square)
                {
                    box.ContourLeftWidthMm = Positive(t.LeftHorizontalCutout, 5);
                    box.ContourLeftHeightMm = Positive(t.LeftVerticalCutout, 5);
                }
                if (t.RightBoundaryShape != N.TextBoxBoundaryShape.Square)
                {
                    box.ContourRightWidthMm = Positive(t.RightHorizontalCutout, 5);
                    box.ContourRightHeightMm = Positive(t.RightVerticalCutout, 5);
                }
                if (t.LeftBoundaryShape != N.TextBoxBoundaryShape.Square || t.RightBoundaryShape != N.TextBoxBoundaryShape.Square)
                    ctx.Approx("text.contour", at, id, t.Name, t.LeftBoundaryShape.ToString(), t.RightBoundaryShape.ToString());
                if (t.BestFit != N.BestFitType.None) ctx.Taken("text.autoFit", at, id, t.Name, box.AutoFit.ToString());
                target = box;
                break;
            case N.TextType.TextOnPath:
                var path = t.Geometry as N.PathGeometry;
                var arc = new P.ArcTextItem
                {
                    WidthMm = Positive(path?.PathWidth > 0 ? path.PathWidth : rect?.Width, 40),
                    HeightMm = Positive(path?.PathHeight > 0 ? path.PathHeight : rect?.Height, 40),
                    StartAngle = path?.StartAngle ?? 0,
                    CharacterAngle = path?.TextAngle ?? 0,
                    Clockwise = path?.ClockwiseDirection ?? true,
                };
                ctx.Approx("text.arc", at, id, t.Name);
                target = arc;
                break;
            default:
                target = new P.TextItem();
                break;
        }
        target.Content = content;
        if (sample is not null) target.SampleValue = sample;
        ApplyFont(scope, t.Font, t.ScaleFactor, target, at, id, t.Name);
        target.Alignment = Align(t.TextBoxAlignment);
        target.Inverted = t.InverseText;
        target.Mirror = t.Mirror;
        target.RightToLeft = t.RTLPrinting;
        target.Stacked = t.Stacked;
        if (t.Stacked) ctx.Taken("text.stacked", at, id, t.Name);
        if (t.AlternativeRendering) ctx.Missing("text.alternativeRendering", at, id, t.Name);
        target.ReadFromTag = ReadFromTag(scope, t.Rfid, at, id);
        return target;
    }

    /// <summary>
    /// Inhalt: Datenquelle → <c>{Name}</c>; fester Text mit eingebetteten Datenquellen <c>[Name]</c> → <c>{Name}</c>.
    /// Ist eine Datenquelle gesetzt, ist der feste Text nur der Entwurfsplatzhalter (→ Beispielwert).
    /// </summary>
    private static string ItemContent(LabelScope scope, N.ItemContent c, string at, string itemId, out string? sample, bool barcode = false)
    {
        sample = null;
        if (c.FromLegacyFixedContents) scope.Context.Approx("item.legacyFixedContents", at, itemId);
        if (c.Source is not null)
        {
            var placeholder = scope.Placeholder(c.Source, at, itemId);
            if (placeholder is not null)
            {
                if (!string.IsNullOrEmpty(c.FixedText)) sample = c.FixedText.Replace("\r\n", "\n", StringComparison.Ordinal);
                return placeholder;
            }
        }
        var text = LabelScope.Literal(c.FixedText);
        foreach (var r in c.EmbeddedSources ?? [])
        {
            var placeholder = scope.Placeholder(r, at, itemId);
            var token = "[" + r.Name + "]";
            if (placeholder is not null && r.Name is not null && text.Contains(token, StringComparison.Ordinal))
            {
                text = text.Replace(token, placeholder, StringComparison.Ordinal);
                scope.Context.Taken("content.embedded", at, itemId, r.Name);
            }
            else if (placeholder is not null)
            {
                scope.Context.Approx("content.embedded.unplaced", at, itemId, r.Name ?? "");
            }
        }
        // Alte Funktionszeichen ¼ ½ ¾ ¿ (Alt+0188 … 0191) sind in Barcodes FNC1 … FNC4 (B8, DA-623/624); in Texten echte Zeichen
        if (barcode && text.Any(IsFnc))
        {
            text = SpecialCharacters.MapLegacyFnc(text);
            scope.Context.Taken("content.fnc", at, itemId, "");
        }
        return text;
    }

    private static void ApplyFont(LabelScope scope, N.FontSpec f, double scale, P.TextItemBase target, string at, string id, string name)
    {
        var ctx = scope.Context;
        var match = f.Name is null ? null : PrinterFontName().Match(f.Name.Trim());
        var code = match is { Success: true } ? match.Groups[1].Value.ToUpperInvariant() : null;
        if (code is not null && PrinterFonts.Contains(code))
        {
            target.Font = P.TextFont.Printer;
            target.PrinterFont = code == "0" ? null : code;
            ctx.Taken("text.printerFont", at, id, f.Name!, code);
        }
        else
        {
            target.Font = P.TextFont.Graphic;
            target.FontFamily = string.IsNullOrEmpty(f.Name) ? f.FaceName : f.Name;
            if (code is not null) ctx.Approx("text.printerFont.unknown", at, id, f.Name!);
            else ctx.Taken("text.graphicFont", at, id, target.FontFamily ?? "");
        }
        target.FontHeightMm = Font(f.Height);
        if (scale > 0 && Math.Abs(scale - 100) > 0.001)
        {
            // Schriftskalierung (<c>ScaleFactor</c>, 0,01 … 1000 %) = Breitenfaktor von B5
            target.FontScalePercent = Math.Clamp(scale, P.TextItemBase.MinFontScalePercent, P.TextItemBase.MaxFontScalePercent);
            ctx.Taken("text.scale", at, id, name, MapContext.Num(scale));
        }
        target.Bold = f.Weight >= 700;
        target.Italic = f.Italic;
        target.Underline = f.Underline;
        target.Strikeout = f.Strikeout;
        target.CharacterSpacingMm = Math.Clamp(MapContext.Mm(f.HorizontalSpacing), -P.TextItemBase.MaxSpacingMm, P.TextItemBase.MaxSpacingMm);
        target.LineSpacingMm = Math.Clamp(MapContext.Mm(f.VerticalSpacing), -P.TextItemBase.MaxSpacingMm, P.TextItemBase.MaxSpacingMm);
        if (f.HorizontalSpacing != 0 || f.VerticalSpacing != 0) ctx.Taken("text.spacing", at, id, name, MapContext.Num(target.CharacterSpacingMm), MapContext.Num(target.LineSpacingMm));
        target.Color = MapContext.Color(f.Color) ?? target.Color;
        var raw = new RawBag()
            .Add("font", new { f.Name, f.FaceName, f.Height, f.Width, f.Weight, f.CharSet, f.LogFontHeight, f.Quality, f.PitchAndFamily });
        MapContext.SetRaw(() => target.Extra, x => target.Extra = x, raw);
    }

    private static double Font(double pt) => Math.Clamp(MapContext.PtToMm(pt > 0 ? pt : 10), P.TextItemBase.MinFontMm, P.TextItemBase.MaxFontMm);

    private static double Positive(double? micrometer, double fallbackMm) =>
        micrometer is { } v && v > 0 ? MapContext.Mm(v) : fallbackMm;

    private static P.TextAlign Align(N.TextBoxAlignment a) => a switch
    {
        N.TextBoxAlignment.Center => P.TextAlign.Center,
        N.TextBoxAlignment.Right => P.TextAlign.Right,
        N.TextBoxAlignment.Justified => P.TextAlign.Justify,
        _ => P.TextAlign.Left,
    };

    private static P.TextAutoFit AutoFit(N.BestFitType b) => b switch
    {
        N.BestFitType.ScaleByFontSize => P.TextAutoFit.FontSize,
        N.BestFitType.ScaleByFontScaling => P.TextAutoFit.FontScale,
        N.BestFitType.VariableHeight => P.TextAutoFit.Height,
        _ => P.TextAutoFit.None,
    };

    private static P.TextContour Contour(N.TextBoxBoundaryShape s) => s switch
    {
        N.TextBoxBoundaryShape.TopCut => P.TextContour.TopBevel,
        N.TextBoxBoundaryShape.BottomCut => P.TextContour.BottomBevel,
        N.TextBoxBoundaryShape.CenterCutout => P.TextContour.MiddleCut,
        N.TextBoxBoundaryShape.TopCutout => P.TextContour.TopCut,
        N.TextBoxBoundaryShape.BottomCutout => P.TextContour.BottomCut,
        _ => P.TextContour.Rectangular,
    };

    /// <summary>Read &amp; Print: die Quelle nennt keine Speicherbank, Plakette nimmt EPC an.</summary>
    private static P.RfidReadSource? ReadFromTag(LabelScope scope, N.RfidReadAndPrint? r, string at, string id)
    {
        if (r is null) return null;
        scope.Context.Approx("rfid.readAndPrint", at, id);
        return new P.RfidReadSource
        {
            Format = r.DataFormat switch
            {
                N.RfidReadAndPrintDataFormat.Ascii => P.RfidReadFormat.Ascii,
                N.RfidReadAndPrintDataFormat.Numeric => P.RfidReadFormat.Numeric,
                _ => P.RfidReadFormat.Hex,
            },
            Start = Math.Max(0, r.DataStart),
            Length = Math.Max(0, r.DataLength),
            Unit = r.SelectionType == N.RfidReadAndPrintSelectionType.Blocks ? P.RfidReadUnit.Blocks : P.RfidReadUnit.Bytes,
            Preview = string.IsNullOrEmpty(r.Preview) ? null : r.Preview,
        };
    }
}
