// SPDX-License-Identifier: MIT
using N = Plakette.Import.NiceLabel.Model;
using P = Plakette.Core.Model;

namespace Plakette.Import.NiceLabel.Mapping;

internal static partial class PlaketteMapper
{
    /// <summary>Symbologie der Quelle (Plugin-Kennung) → <see cref="P.Symbology"/> (Spezifikation 0.2 §4.7).</summary>
    private static readonly Dictionary<string, P.Symbology> Symbologies = new(StringComparer.Ordinal)
    {
        ["Anker"] = P.Symbology.Anker,
        ["Bookland"] = P.Symbology.Bookland,
        ["Codabar"] = P.Symbology.Codabar,
        ["Code93"] = P.Symbology.Code93,
        ["Code128"] = P.Symbology.Code128,
        ["Code128A"] = P.Symbology.Code128A,
        ["Code128B"] = P.Symbology.Code128B,
        ["Code128C"] = P.Symbology.Code128C,
        ["Code32"] = P.Symbology.Code32,
        ["Code39"] = P.Symbology.Code39,
        ["Code39FullAscii"] = P.Symbology.Code39FullAscii,
        ["Code39TriOptic"] = P.Symbology.Code39TriOptic,
        ["Dun14"] = P.Symbology.Dun14,
        ["Ean13"] = P.Symbology.Ean13,
        ["Ean13Addon2"] = P.Symbology.Ean13Plus2,
        ["Ean13Addon5"] = P.Symbology.Ean13Plus5,
        ["Ean14"] = P.Symbology.Ean14,
        ["Ean8"] = P.Symbology.Ean8,
        ["Ean8Addon2"] = P.Symbology.Ean8Plus2,
        ["Ean8Addon5"] = P.Symbology.Ean8Plus5,
        ["GS1128"] = P.Symbology.Gs1_128,
        ["Interleaved2of5"] = P.Symbology.Interleaved2of5,
        ["Itf14"] = P.Symbology.Itf14,
        ["Itf16"] = P.Symbology.Itf16,
        ["Msi"] = P.Symbology.Msi,
        ["Plessy"] = P.Symbology.Plessey,
        ["Sscc"] = P.Symbology.Sscc,
        ["Sscc18"] = P.Symbology.Sscc18,
        ["UpcCaseCode"] = P.Symbology.UpcCaseCode,
        ["UpcA"] = P.Symbology.UpcA,
        ["UpcAAddon2"] = P.Symbology.UpcAPlus2,
        ["UpcAAddon5"] = P.Symbology.UpcAPlus5,
        ["UpcE"] = P.Symbology.UpcE,
        ["UpcEAddon2"] = P.Symbology.UpcEPlus2,
        ["UpcEAddon5"] = P.Symbology.UpcEPlus5,
        ["IntelligentMailBarcode"] = P.Symbology.IntelligentMail,
        ["Aztec"] = P.Symbology.Aztec,
        ["Datamatrix"] = P.Symbology.DataMatrix,
        ["GS1Datamatrix"] = P.Symbology.Gs1DataMatrix,
        ["QR"] = P.Symbology.QrCode,
        ["GS1QR"] = P.Symbology.Gs1QrCode,
        ["Mqr"] = P.Symbology.MicroQrCode,
        ["Pdf417"] = P.Symbology.Pdf417,
        ["MicroPDF"] = P.Symbology.MicroPdf417,
        ["MaxiCode"] = P.Symbology.MaxiCode,
        ["GS1DataBar"] = P.Symbology.Gs1DataBar,
    };

    /// <summary>Barcode mit allen Parametern.</summary>
    private static P.BarcodeItem MapBarcode(LabelScope scope, N.BarcodeItem b, string at)
    {
        var ctx = scope.Context;
        var id = scope.ItemId(b.Id);
        var d = b.Barcode;
        var target = new P.BarcodeItem();
        target.Content = ItemContent(scope, b.Content, at, id, out var sample, barcode: true);
        if (sample is not null) target.SampleValue = sample;

        if (d.SymbologyId is { } sid && Symbologies.TryGetValue(sid, out var symbology))
        {
            target.Symbology = symbology;
            ctx.Taken("barcode.symbology", at, id, d.TypeName, symbology.ToString());
        }
        else
        {
            ctx.Missing("barcode.symbology.unknown", at, id, d.TypeName);
        }

        // Modulbreite (X-Dimension) in Druckerpunkten: die wirksame (schon auf Punkte gerundete) vor der Eingabe des Benutzers
        var xdim = d.BaseBarWidth > 0 ? d.BaseBarWidth : double.IsFinite(d.UserBarWidth) && d.UserBarWidth > 0 ? d.UserBarWidth : 0;
        if (xdim > 0)
        {
            var exact = xdim / 1000 * scope.Dpi / P.Units.MmPerInch;
            var dots = (int)Math.Clamp(Math.Round(exact, MidpointRounding.AwayFromZero), P.BarcodeItem.MinModuleDots, P.BarcodeItem.MaxModuleDots);
            target.ModuleWidthDots = dots;
            if (Math.Abs(exact - dots) > 0.05) ctx.Approx("barcode.moduleWidth", at, id, MapContext.Num(xdim), MapContext.Num(dots), MapContext.Num(scope.Dpi));
        }
        if (!d.Is2D && d.ModuleHeight > 0) target.HeightMm = MapContext.Mm(d.ModuleHeight);
        var ratio = double.IsFinite(d.UserRatio) && d.UserRatio > 0 ? d.UserRatio : d.Ratio;
        if (ratio > 0)
        {
            target.Ratio = Math.Clamp(Math.Round(ratio, 3), P.BarcodeItem.MinRatio, P.BarcodeItem.MaxRatio);
            if (Math.Abs(target.Ratio - ratio) > 0.001) ctx.Approx("barcode.ratio", at, id, MapContext.Num(ratio), MapContext.Num(target.Ratio));
        }
        if (d.SpaceCorrection > 0)
        {
            target.SpaceCorrectionDots = (int)Math.Clamp(Math.Round(d.SpaceCorrection / 1000 * scope.Dpi / P.Units.MmPerInch), 0, 4);
            ctx.Approx("barcode.spaceCorrection", at, id, MapContext.Num(d.SpaceCorrection), MapContext.Num(target.SpaceCorrectionDots));
        }
        target.QuietZones = d.HasQuietZones;
        target.DescenderBars = d.Is2D ? null : d.HasDescenderBars;
        target.HumanReadable = d.HumanInterpretationPosition switch
        {
            N.HumanInterpretationPosition.NoInterpretation => P.HumanReadablePosition.None,
            N.HumanInterpretationPosition.Above => P.HumanReadablePosition.Above,
            N.HumanInterpretationPosition.FloatingAbove => P.HumanReadablePosition.FloatingAbove,
            N.HumanInterpretationPosition.FloatingBelow => P.HumanReadablePosition.FloatingBelow,
            _ => P.HumanReadablePosition.Below,
        };
        target.HumanReadableAlignment = d.HumanInterpretationAlignment switch
        {
            N.HumanInterpretationAlignment.Left => P.HumanReadableAlign.Left,
            N.HumanInterpretationAlignment.Right => P.HumanReadableAlign.Right,
            _ => P.HumanReadableAlign.Center,
        };
        if (d.IsCustomHumanReadableFont && d.HumanInterpretationFont is { } hf && target.HumanReadable != P.HumanReadablePosition.None)
        {
            target.HumanReadableFont = new P.BarcodeFont
            {
                Family = hf.Name ?? hf.FaceName,
                HeightMm = Font(hf.Height),
                Bold = hf.Weight >= 700,
                Italic = hf.Italic,
            };
            if (hf.IsLikelyPrinterFont) ctx.Approx("barcode.hriPrinterFont", at, id, hf.Name ?? "");
        }
        target.HumanReadableAutoScale = d.AutoFontScaling;
        target.CheckDigit = d.HasCheckDigit;
        target.CheckDigitProvided = d.HasCheckDigit && !d.AutomaticCheckDigit;
        target.CheckDigitInText = d.DisplayCheckDigit;
        if (d.HasCustomCheckDigit)
        {
            target.CheckDigitAlgorithm = string.IsNullOrEmpty(d.CustomCheckDigitName) ? null : d.CustomCheckDigitName;
            ctx.Missing("barcode.customCheckDigit", at, id, d.CustomCheckDigitName ?? "");
        }
        target.MirrorHorizontal = d.HasHorizontalMirror;
        target.MirrorVertical = d.HasVerticalMirror;
        if (d.Is2D && d.CodePage != 0) target.CodePage = d.CodePage;
        var raw = new RawBag()
            .Add("barcodeType", d.TypeName)
            .Add("baseBarWidthUm", d.BaseBarWidth)
            .Add("userBarWidthUm", double.IsFinite(d.UserBarWidth) ? d.UserBarWidth : null)
            .AddIf("adjustHriSpaceToFont", d.AdjustHumanInterpretationSpaceToFont, false)
            .Unknown(d.Unknown);
        if (d.AdjustHumanInterpretationSpaceToFont) ctx.Missing("barcode.hriSpace", at, id);

        if (d.Code39 is { } c39)
        {
            target.ShowStartStop = c39.DisplayAsterisk;
            target.InterCharacterGap = Math.Clamp(c39.InterCharacterGap, 1, 5);
        }
        if (d.Code128 is { } c128)
        {
            target.Code128Mode = c128.HasManualEncoding ? P.Code128Mode.Manual : c128.CodingMode switch
            {
                N.Code128CodingMode.ModeA => P.Code128Mode.A,
                N.Code128CodingMode.ModeB => P.Code128Mode.B,
                N.Code128CodingMode.ModeC => P.Code128Mode.C,
                N.Code128CodingMode.ManualEncoding => P.Code128Mode.Manual,
                _ => P.Code128Mode.Auto,
            };
        }
        if (d.EanUpc is { } ean)
        {
            target.QuietZoneMarkers = ean.HasEanWhiteSpaceEnabled;
            if (ean.NumberSystemOneEncoding) target.UpcENumberSystem = 1;
            target.AddOn = ean.LimitationType switch
            {
                N.BooklandLimitationType.Two => P.AddOnLength.Two,
                N.BooklandLimitationType.Five => P.AddOnLength.Five,
                _ => P.AddOnLength.Auto,
            };
        }
        if (d.BearerBar is { } bearer)
        {
            target.BearerBar = bearer.BearerBarHasVerticalBars ? P.BearerBar.Frame : P.BearerBar.Horizontal;
            target.BearerBarThickness = Math.Clamp(bearer.BearerBarThicknessMultiplier, 1, 10);
            raw.AddIf("bearerBarFixedThickness", bearer.BearerBarHasFixedThickness, true);
        }
        if (d.Qr is { } qr)
        {
            target.QrVersion = Math.Max(0, qr.Version);
            target.QrEncoding = qr.Encoding switch
            {
                N.QrEncoding.Numeric => P.QrEncoding.Numeric,
                N.QrEncoding.Alphanumeric => P.QrEncoding.Alphanumeric,
                N.QrEncoding.Kanji => P.QrEncoding.Kanji,
                N.QrEncoding.Byte => P.QrEncoding.Byte,
                _ => P.QrEncoding.Auto,
            };
            target.QrErrorCorrection = qr.ErrorCorrectionLevel switch
            {
                N.QrErrorCorrectionLevel.LevelL => P.QrErrorCorrection.L,
                N.QrErrorCorrectionLevel.LevelQ => P.QrErrorCorrection.Q,
                N.QrErrorCorrectionLevel.LevelH => P.QrErrorCorrection.H,
                _ => P.QrErrorCorrection.M,
            };
        }
        if (d.Datamatrix is { } dm)
        {
            target.DataMatrixEncoding = dm.Encoding switch
            {
                N.DatamatrixEncoding.Ascii => P.DataMatrixEncoding.Ascii,
                N.DatamatrixEncoding.C40 => P.DataMatrixEncoding.C40,
                N.DatamatrixEncoding.Text => P.DataMatrixEncoding.Text,
                N.DatamatrixEncoding.Base256 => P.DataMatrixEncoding.Base256,
                _ => P.DataMatrixEncoding.Auto,
            };
            if (dm.Format != 0)
            {
                raw.Add("dataMatrixFormat", dm.Format);
                ctx.Missing("barcode.dataMatrix.format", at, id, MapContext.Num(dm.Format));
            }
        }
        if (d.Pdf417 is { } pdf)
        {
            target.Pdf417Security = Math.Clamp(pdf.SecurityLevel, 0, 8);
            target.Pdf417Columns = Math.Clamp(pdf.CodeWordsPerRow, 0, 30);
            target.Pdf417Rows = pdf.Rows == 0 ? 0 : Math.Clamp(pdf.Rows, 3, 90);
            target.Pdf417Truncated = pdf.TruncatedBarcode;
            target.PdfCompaction = Compaction(pdf.CompactionMode);
            if (pdf.ElementWidth > 0 && pdf.ElementHeight > 0)
            {
                target.Pdf417RowHeightFactor = Math.Max(1.5, Math.Round(pdf.ElementHeight / pdf.ElementWidth, 3));
                ctx.Approx("barcode.pdf417.rowHeight", at, id, MapContext.Num(target.Pdf417RowHeightFactor.Value));
            }
        }
        if (d.MicroPdf is { } mpdf)
        {
            target.PdfCompaction = Compaction(mpdf.CompactionMode);
            target.MicroPdfEmulation = mpdf.Emulation;
            target.MicroPdfMacroCharacters = mpdf.EnableMacroCharSubstitution;
            target.MicroPdfReaderInit = mpdf.EnableReaderInitialization;
            if (mpdf.Version != 0)
            {
                raw.Add("microPdfVersion", mpdf.Version);
                ctx.Missing("barcode.microPdf.version", at, id, MapContext.Num(mpdf.Version));
            }
        }
        if (d.Aztec is { } az)
        {
            target.AztecErrorCorrectionPercent = az.ErrorCorrection > 0 ? Math.Clamp(az.ErrorCorrection, 5, 95) : null;
            target.AztecMenu = az.IsMenuSymbol;
            target.AztecStructuredAppendCount = Math.Max(0, az.NumberOfSymbols);
            target.AztecStructuredAppendId = string.IsNullOrEmpty(az.AppendingId) ? null : az.AppendingId;
            if (az.IsSimpleAztecRune) target.AztecFormat = P.AztecFormat.Rune;
            else if (az.Format != 0)
            {
                raw.Add("aztecFormat", az.Format);
                ctx.Missing("barcode.aztec.format", at, id, MapContext.Num(az.Format));
            }
        }
        if (d.MaxiCode is { } maxi && maxi.MaxiCodeMode is { } mode) target.MaxiCodeMode = Math.Clamp(mode, 2, 6);
        if (d.DataBar is { } bar)
        {
            if (bar.BarcodeSubtype == N.GS1DataBarSubtype.GS1DataBar14ExpandedStacked) target.Symbology = P.Symbology.Gs1DataBarExpandedStacked;
            target.DataBarType = bar.BarcodeSubtype switch
            {
                N.GS1DataBarSubtype.GS1DataBar14Truncated => P.DataBarType.Truncated,
                N.GS1DataBarSubtype.GS1DataBar14Stacked => P.DataBarType.Stacked,
                N.GS1DataBarSubtype.GS1DataBar14StackedOmnidirectional => P.DataBarType.StackedOmnidirectional,
                N.GS1DataBarSubtype.GS1DataBar14Limited => P.DataBarType.Limited,
                N.GS1DataBarSubtype.GS1DataBar14Expanded => P.DataBarType.Expanded,
                N.GS1DataBarSubtype.GS1DataBar14ExpandedStacked => P.DataBarType.ExpandedStacked,
                N.GS1DataBarSubtype.UpcA => P.DataBarType.UpcAComposite,
                N.GS1DataBarSubtype.UpcE => P.DataBarType.UpcEComposite,
                N.GS1DataBarSubtype.Ean13 => P.DataBarType.Ean13Composite,
                N.GS1DataBarSubtype.Ean8 => P.DataBarType.Ean8Composite,
                N.GS1DataBarSubtype.U128A => P.DataBarType.Gs1_128CompositeA,
                N.GS1DataBarSubtype.U128C => P.DataBarType.Gs1_128CompositeC,
                _ => P.DataBarType.Omnidirectional,
            };
            target.DataBarSegmentsPerRow = Math.Clamp(bar.SegmentsPerRow - bar.SegmentsPerRow % 2, 2, 22);
            if (bar.IsComposite)
            {
                target.Composite = bar.BarcodeSubtype == N.GS1DataBarSubtype.U128C ? P.CompositeComponent.CcC : P.CompositeComponent.CcA;
                ctx.Approx("barcode.composite", at, id, target.Composite.ToString());
            }
        }
        target.ReadFromTag = ReadFromTag(scope, b.Rfid, at, id);
        MapContext.SetRaw(() => target.Extra, x => target.Extra = x, raw);
        return target;
    }

    private static P.PdfCompaction Compaction(N.PdfCompactionMode m) => m switch
    {
        N.PdfCompactionMode.Binary => P.PdfCompaction.Binary,
        N.PdfCompactionMode.Text => P.PdfCompaction.Text,
        N.PdfCompactionMode.Numeric => P.PdfCompaction.Numeric,
        _ => P.PdfCompaction.Auto,
    };
}
