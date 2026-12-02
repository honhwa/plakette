// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Plakette.Core.Barcodes;
using Plakette.Core.Barcodes.Symbologies;
using CheckDigits = Plakette.Core.Barcodes.Symbologies.CheckDigits;
using Plakette.Core.Data;
using Plakette.Core.Format;
using Plakette.Core.Model;
using Plakette.Core.Resources;
using Plakette.Core.Zpl;

namespace Plakette.UI.Designer;

// Barcode (B6): Karten Barcode, Klarschrift, Prüfziffer, Details, Trägerbalken, 2D, GS1 DataBar, GS1-Assistent,
// strukturierter Inhalt und Inhaltsregeln – je nach Fähigkeiten der Symbologie (SymbologyCapabilities)
internal sealed partial class PropertyPanel
{
    /// <summary>Anzeigename eines Barcode-Typs.</summary>
    public static string SymbologyLabel(Symbology symbology) => SymbologyNames.DisplayName(symbology);

    /// <summary>Barcode-Typen, die die Oberfläche anbietet (kodiert; der eingestellte immer).</summary>
    internal static IReadOnlyList<Symbology> OfferedSymbologies(Symbology current) =>
        [.. Enum.GetValues<Symbology>().Where(s => !SymbologyCapabilities.Of(s).Hidden || s == current)];

    private void BuildBarcode(BarcodeItem barcode)
    {
        BuildContent(barcode, () => barcode.Content, v => barcode.Content = v, multiline: false);
        var caps = SymbologyCapabilities.Of(barcode.Symbology);
        BuildBarcodeMain(barcode, caps);
        if (caps.HumanReadable) BuildHumanReadable(barcode, caps);
        if (caps.CheckDigit != CheckDigitSupport.None) BuildCheckDigit(barcode, caps);
        if (!caps.TwoDimensional) BuildDetails1D(barcode, caps);
        if (caps.BearerBar) BuildBearerBar(barcode);
        if (caps.TwoDimensional) BuildDetails2D(barcode);
        if (barcode.Symbology is Symbology.Gs1DataBar or Symbology.Gs1DataBarExpandedStacked) BuildDataBar(barcode);
        if (Gs1Assistant.Applies(barcode.Symbology)) Gs1Assistant.Build(this, barcode);
        StructuredContentCards.Build(this, barcode);
        if (caps.Mask) BuildContentRules(barcode);
    }

    // ---------------- Barcode ----------------

    private void BuildBarcodeMain(BarcodeItem barcode, SymbologyCapabilities caps)
    {
        var symbology = Add(new ChoiceField<Symbology>(_context, DesignerStrings.Designer_Props_Symbology,
            OfferedSymbologies(barcode.Symbology).Select(s => (SymbologyLabel(s), s)).ToList(),
            () => barcode.Symbology, v =>
            {
                barcode.Symbology = v;
                // ITF-14/16 tragen üblicherweise einen Rahmen aus Trägerbalken (OB-449)
                if (v is Symbology.Itf14 or Symbology.Itf16 && barcode.BearerBar == BearerBar.None) barcode.BearerBar = BearerBar.Frame;
            }, rebuild: true));
        var rows = new List<Control> { symbology.View };
        if (barcode.Symbology != Symbology.MaxiCode)
        {
            var module = Add(new IntegerField(_context, caps.TwoDimensional ? DesignerStrings.Designer_Props_ModuleSize : DesignerStrings.Designer_Props_Module,
                BarcodeItem.MinModuleDots, BarcodeItem.MaxModuleDots, () => barcode.ModuleWidthDots,
                v => { barcode.ModuleWidthDots = (int)v!.Value; return null; }, suffix: DesignerStrings.Designer_Props_DotsUnit));
            rows.Add(module.View);
            // X-Dimension in mm und mil, tatsächliche Werte auf dem Druckerraster (OB-005, UI-400)
            rows.Add(Add(new InfoField(() => ModuleInfo(barcode))).View);
        }
        else rows.Add(FieldLayout.Caption(BarcodeStrings.Barcode_Props_MaxiCodeSize));
        if (caps.Ratio)
        {
            var ratio = Add(new NumberField(_context, DesignerStrings.Designer_Props_Ratio, NumberKind.Decimal, BarcodeItem.MinRatio, BarcodeItem.MaxRatio,
                () => barcode.Ratio, v => barcode.Ratio = v!.Value));
            rows.Add(ratio.View);
            rows.Add(Add(new InfoField(() => RatioInfo(barcode))).View);
        }
        if (!caps.TwoDimensional || barcode.Symbology is Symbology.Gs1DataBar)
        {
            var height = Add(new NumberField(_context, DesignerStrings.Designer_Props_BarHeight, NumberKind.Length, 1, LabelValidator.MaxBarcodeHeightMm,
                () => barcode.HeightMm, v => barcode.HeightMm = v!.Value));
            rows.Add(height.View);
        }
        if (barcode.Symbology is Symbology.Pdf417 or Symbology.MicroPdf417)
        {
            var rowHeight = Add(new NumberField(_context, BarcodeStrings.Barcode_Props_RowHeight, NumberKind.Decimal, 1.5, 20,
                () => barcode.Pdf417RowHeightFactor, v => barcode.Pdf417RowHeightFactor = v, optional: true, placeholder: BarcodeStrings.Barcode_Choice_Standard));
            rows.Add(rowHeight.View);
        }
        // Wie der Drucker den Barcode bekommt (Druckerbefehl oder Grafik, OB-548)
        rows.Add(Add(new InfoField(() => PrintInfo(barcode))).View);
        AddCard(DesignerStrings.Designer_Props_Barcode, rows.ToArray());
    }

    /// <summary>„0,25 mm · 9,8 mil“ für die eingestellte Modulbreite bei der Auflösung des Etiketts.</summary>
    internal string ModuleInfo(BarcodeItem barcode)
    {
        int dpi = _session.Setup.Dpi;
        int module = Math.Clamp(barcode.ModuleWidthDots, BarcodeItem.MinModuleDots, BarcodeItem.MaxModuleDots);
        double mm = Units.ToMm(module, dpi);
        return Text(BarcodeStrings.Barcode_Props_ModuleInfo, mm.ToString("0.###", CultureInfo.CurrentCulture),
            (mm / 0.0254).ToString("0.#", CultureInfo.CurrentCulture), dpi);
    }

    /// <summary>Tatsächliches Verhältnis auf dem Druckerraster (breit = Verhältnis × Modul, auf Punkte gerundet).</summary>
    internal static string RatioInfo(BarcodeItem barcode)
    {
        int module = Math.Clamp(barcode.ModuleWidthDots, BarcodeItem.MinModuleDots, BarcodeItem.MaxModuleDots);
        double ratio = double.IsFinite(barcode.Ratio) ? Math.Clamp(barcode.Ratio, BarcodeItem.MinRatio, BarcodeItem.MaxRatio) : BarcodeItem.MaxRatio;
        return Text(BarcodeStrings.Barcode_Props_ActualRatio, BarcodeLayout.ActualRatio(module, ratio).ToString("0.##", CultureInfo.CurrentCulture),
            module, BarcodeLayout.WideDots(module, ratio));
    }

    private string? PrintInfo(BarcodeItem barcode)
    {
        if (ItemError(barcode) is not null) return null;
        string content = _session.Analysis.For(barcode)?.Content ?? barcode.Content;
        string? reason = ZplWriter.NativeSupport(barcode, content, _session.Setup.Dpi);
        return reason is null ? BarcodeStrings.Barcode_Props_PrintElement : Text(BarcodeStrings.Barcode_Props_PrintGraphic, reason);
    }

    // ---------------- Klarschrift ----------------

    private void BuildHumanReadable(BarcodeItem barcode, SymbologyCapabilities caps)
    {
        var positions = new List<(string, HumanReadablePosition)>
        {
            (DesignerStrings.Designer_HumanReadable_Below, HumanReadablePosition.Below),
        };
        if (caps.HumanReadableAbove) positions.Add((DesignerStrings.Designer_HumanReadable_Above, HumanReadablePosition.Above));
        positions.Add((DesignerStrings.Designer_HumanReadable_None, HumanReadablePosition.None));
        positions.Add((BarcodeStrings.Barcode_Hri_FloatingBelow, HumanReadablePosition.FloatingBelow));
        if (caps.HumanReadableAbove) positions.Add((BarcodeStrings.Barcode_Hri_FloatingAbove, HumanReadablePosition.FloatingAbove));
        var position = Add(new ChoiceField<HumanReadablePosition>(_context, DesignerStrings.Designer_Props_HumanReadable, positions,
            () => barcode.HumanReadable, v => barcode.HumanReadable = v, rebuild: true));
        var rows = new List<Control> { position.View };
        if (barcode.HumanReadable != HumanReadablePosition.None)
        {
            var alignment = Add(new ChoiceField<HumanReadableAlign>(_context, BarcodeStrings.Barcode_Props_HriAlignment,
            [
                (DesignerStrings.Designer_TextAlign_Center, HumanReadableAlign.Center),
                (DesignerStrings.Designer_TextAlign_Left, HumanReadableAlign.Left),
                (DesignerStrings.Designer_TextAlign_Right, HumanReadableAlign.Right),
            ], () => barcode.HumanReadableAlignment, v => barcode.HumanReadableAlignment = v));
            rows.Add(alignment.View);
            if (caps.CustomFont)
            {
                var custom = Add(new CheckField(_context, BarcodeStrings.Barcode_Props_CustomFont, () => barcode.HumanReadableFont is not null,
                    v => barcode.HumanReadableFont = v ? new BarcodeFont() : null, rebuild: true));
                rows.Add(custom.View);
                if (barcode.HumanReadableFont is { } font)
                {
                    var family = Add(new TextField(_context, DesignerStrings.Designer_Props_FontFamily, "hri-family:" + barcode.Id,
                        () => font.Family ?? "", v => { font.Family = string.IsNullOrWhiteSpace(v) ? null : v.Trim(); return null; }, live: false, placeholder: "Inter"));
                    var size = Add(new NumberField(_context, DesignerStrings.Designer_Props_FontHeight, NumberKind.Length, 0.5, 100,
                        () => font.HeightMm, v => font.HeightMm = v!.Value));
                    var bold = Add(new CheckField(_context, DesignerStrings.Designer_Props_Bold, () => font.Bold, v => font.Bold = v));
                    var italic = Add(new CheckField(_context, DesignerStrings.Designer_Props_Italic, () => font.Italic, v => font.Italic = v));
                    var scale = Add(new CheckField(_context, BarcodeStrings.Barcode_Props_AutoScale, () => barcode.HumanReadableAutoScale,
                        v => barcode.HumanReadableAutoScale = v));
                    rows.Add(family.View);
                    rows.Add(size.View);
                    rows.Add(bold.View);
                    rows.Add(italic.View);
                    rows.Add(scale.View);
                }
            }
            if (caps.StartStop)
                rows.Add(Add(new CheckField(_context, BarcodeStrings.Barcode_Props_StartStop, () => barcode.ShowStartStop, v => barcode.ShowStartStop = v)).View);
            if (caps.QuietZoneMarkers)
                rows.Add(Add(new CheckField(_context, BarcodeStrings.Barcode_Props_QuietZoneMarkers, () => barcode.QuietZoneMarkers, v => barcode.QuietZoneMarkers = v)).View);
        }
        AddCard(BarcodeStrings.Barcode_Card_HumanReadable, rows.ToArray());
    }

    // ---------------- Prüfziffer ----------------

    private void BuildCheckDigit(BarcodeItem barcode, SymbologyCapabilities caps)
    {
        var rows = new List<Control>();
        bool optional = caps.CheckDigit == CheckDigitSupport.Optional;
        if (optional)
            rows.Add(Add(new CheckField(_context, BarcodeStrings.Barcode_Props_CheckDigitInclude, () => barcode.CheckDigit, v => barcode.CheckDigit = v, rebuild: true)).View);
        if (!optional || barcode.CheckDigit)
        {
            var mode = Add(new ChoiceField<bool>(_context, BarcodeStrings.Barcode_Props_CheckDigitMode,
            [
                (BarcodeStrings.Barcode_CheckMode_Generate, false),
                (BarcodeStrings.Barcode_CheckMode_Verify, true),
            ], () => barcode.CheckDigitProvided, v => barcode.CheckDigitProvided = v));
            rows.Add(mode.View);
            if (caps.Algorithms.Length > 1)
            {
                var choices = caps.Algorithms.Select((a, i) => (AlgorithmLabel(a), i == 0 ? null : a)).ToList();
                var algorithm = Add(new ChoiceField<string?>(_context, BarcodeStrings.Barcode_Props_Algorithm, choices,
                    () => barcode.CheckDigitAlgorithm, v => barcode.CheckDigitAlgorithm = v));
                rows.Add(algorithm.View);
            }
            if (caps.CheckDigitInText && caps.HumanReadable)
                rows.Add(Add(new CheckField(_context, BarcodeStrings.Barcode_Props_CheckDigitInText, () => barcode.CheckDigitInText, v => barcode.CheckDigitInText = v)).View);
        }
        AddCard(BarcodeStrings.Barcode_Card_CheckDigit, rows.ToArray());
    }

    /// <summary>Anzeigename eines Prüfziffer-Verfahrens.</summary>
    internal static string AlgorithmLabel(string algorithm) => algorithm switch
    {
        CheckDigits.Luhn => BarcodeStrings.Barcode_Algorithm_Luhn,
        CheckDigits.Mod1010 => BarcodeStrings.Barcode_Algorithm_Mod1010,
        CheckDigits.Mod11 => BarcodeStrings.Barcode_Algorithm_Mod11,
        CheckDigits.Mod1110 => BarcodeStrings.Barcode_Algorithm_Mod1110,
        CheckDigits.Mod16 => BarcodeStrings.Barcode_Algorithm_Mod16,
        CheckDigits.Mod7 => BarcodeStrings.Barcode_Algorithm_Mod7,
        CheckDigits.Mod43 => BarcodeStrings.Barcode_Algorithm_Mod43,
        CheckDigits.PlesseyCrc => BarcodeStrings.Barcode_Algorithm_Crc,
        _ => BarcodeStrings.Barcode_Algorithm_Mod10,
    };

    // ---------------- Details (1D) ----------------

    private static IReadOnlyList<(string, bool?)> Tristate() =>
    [
        (BarcodeStrings.Barcode_Choice_Standard, null),
        (BarcodeStrings.Barcode_Choice_On, true),
        (BarcodeStrings.Barcode_Choice_Off, false),
    ];

    private void BuildDetails1D(BarcodeItem barcode, SymbologyCapabilities caps)
    {
        var rows = new List<Control>();
        if (caps.QuietZones)
            rows.Add(Add(new ChoiceField<bool?>(_context, BarcodeStrings.Barcode_Props_QuietZones, Tristate(), () => barcode.QuietZones, v => barcode.QuietZones = v)).View);
        rows.Add(Add(new IntegerField(_context, BarcodeStrings.Barcode_Props_SpaceCorrection, 0, 4, () => barcode.SpaceCorrectionDots,
            v => { barcode.SpaceCorrectionDots = (int)v!.Value; return null; }, suffix: DesignerStrings.Designer_Props_DotsUnit)).View);
        if (caps.InterCharacterGap)
            rows.Add(Add(new IntegerField(_context, BarcodeStrings.Barcode_Props_InterCharacterGap, 1, 5, () => barcode.InterCharacterGap,
                v => { barcode.InterCharacterGap = (int)v!.Value; return null; })).View);
        if (caps.DescenderBars)
            rows.Add(Add(new ChoiceField<bool?>(_context, BarcodeStrings.Barcode_Props_DescenderBars, Tristate(), () => barcode.DescenderBars, v => barcode.DescenderBars = v)).View);
        if (barcode.Symbology == Symbology.Code128)
        {
            rows.Add(Add(new ChoiceField<Code128Mode>(_context, BarcodeStrings.Barcode_Props_Code128Mode,
            [
                (BarcodeStrings.Barcode_Code128_Auto, Code128Mode.Auto),
                (BarcodeStrings.Barcode_Code128_A, Code128Mode.A),
                (BarcodeStrings.Barcode_Code128_B, Code128Mode.B),
                (BarcodeStrings.Barcode_Code128_C, Code128Mode.C),
                (BarcodeStrings.Barcode_Code128_Manual, Code128Mode.Manual),
            ], () => barcode.Code128Mode, v => barcode.Code128Mode = v, rebuild: true)).View);
            if (barcode.Code128Mode == Code128Mode.Manual) rows.Add(FieldLayout.Caption(BarcodeStrings.Barcode_Props_Code128ManualHint));
        }
        if (barcode.Symbology == Symbology.Bookland)
            rows.Add(Add(new ChoiceField<AddOnLength>(_context, BarcodeStrings.Barcode_Props_AddOn,
            [
                (BarcodeStrings.Barcode_AddOn_Auto, AddOnLength.Auto),
                (BarcodeStrings.Barcode_AddOn_Two, AddOnLength.Two),
                (BarcodeStrings.Barcode_AddOn_Five, AddOnLength.Five),
            ], () => barcode.AddOn, v => barcode.AddOn = v)).View);
        if (barcode.Symbology is Symbology.UpcE or Symbology.UpcEPlus2 or Symbology.UpcEPlus5)
            rows.Add(Add(new ChoiceField<int?>(_context, BarcodeStrings.Barcode_Props_UpcNumberSystem,
            [
                (BarcodeStrings.Barcode_UpcNumberSystem_Content, null),
                ("0", 0),
                ("1", 1),
            ], () => barcode.UpcENumberSystem, v => barcode.UpcENumberSystem = v)).View);
        rows.Add(Add(new CheckField(_context, BarcodeStrings.Barcode_Props_MirrorHorizontal, () => barcode.MirrorHorizontal, v => barcode.MirrorHorizontal = v)).View);
        rows.Add(Add(new CheckField(_context, BarcodeStrings.Barcode_Props_MirrorVertical, () => barcode.MirrorVertical, v => barcode.MirrorVertical = v)).View);
        AddCard(BarcodeStrings.Barcode_Card_Details, rows.ToArray());
    }

    private void BuildBearerBar(BarcodeItem barcode)
    {
        var bearer = Add(new ChoiceField<BearerBar>(_context, BarcodeStrings.Barcode_Props_BearerBar,
        [
            (BarcodeStrings.Barcode_Bearer_None, BearerBar.None),
            (BarcodeStrings.Barcode_Bearer_Horizontal, BearerBar.Horizontal),
            (BarcodeStrings.Barcode_Bearer_Frame, BearerBar.Frame),
        ], () => barcode.BearerBar, v => barcode.BearerBar = v, rebuild: true));
        var rows = new List<Control> { bearer.View };
        if (barcode.BearerBar != BearerBar.None)
            rows.Add(Add(new IntegerField(_context, BarcodeStrings.Barcode_Props_BearerThickness, 1, 10, () => barcode.BearerBarThickness,
                v => { barcode.BearerBarThickness = (int)v!.Value; return null; })).View);
        AddCard(BarcodeStrings.Barcode_Card_BearerBar, rows.ToArray());
    }

    // ---------------- 2D ----------------

    private void BuildDetails2D(BarcodeItem barcode)
    {
        var rows = new List<Control>();
        switch (barcode.Symbology)
        {
            case Symbology.QrCode or Symbology.Gs1QrCode or Symbology.Gs1DigitalLinkQr or Symbology.MicroQrCode:
            {
                bool micro = barcode.Symbology == Symbology.MicroQrCode;
                rows.Add(Add(new ChoiceField<QrErrorCorrection>(_context, DesignerStrings.Designer_Props_QrErrorCorrection,
                [
                    (DesignerStrings.Designer_Qr_L, QrErrorCorrection.L),
                    (DesignerStrings.Designer_Qr_M, QrErrorCorrection.M),
                    (DesignerStrings.Designer_Qr_Q, QrErrorCorrection.Q),
                    (DesignerStrings.Designer_Qr_H, QrErrorCorrection.H),
                ], () => barcode.QrErrorCorrection, v => barcode.QrErrorCorrection = v)).View);
                var versions = new List<(string, int)> { (BarcodeStrings.Barcode_Choice_Automatic, 0) };
                versions.AddRange(Enumerable.Range(1, micro ? 4 : 40).Select(v => (micro ? "M" + v.ToString(CultureInfo.InvariantCulture) : v.ToString(CultureInfo.CurrentCulture), v)));
                rows.Add(Add(new ChoiceField<int>(_context, BarcodeStrings.Barcode_Props_Version, versions, () => barcode.QrVersion, v => barcode.QrVersion = v)).View);
                if (barcode.Symbology is Symbology.QrCode or Symbology.MicroQrCode)
                    rows.Add(Add(new ChoiceField<QrEncoding>(_context, BarcodeStrings.Barcode_Props_Encoding,
                    [
                        (BarcodeStrings.Barcode_Choice_Automatic, QrEncoding.Auto),
                        (BarcodeStrings.Barcode_Encoding_Numeric, QrEncoding.Numeric),
                        (BarcodeStrings.Barcode_Encoding_Alphanumeric, QrEncoding.Alphanumeric),
                        (BarcodeStrings.Barcode_Encoding_Kanji, QrEncoding.Kanji),
                        (BarcodeStrings.Barcode_Encoding_Byte, QrEncoding.Byte),
                    ], () => barcode.QrEncoding, v => barcode.QrEncoding = v)).View);
                break;
            }
            case Symbology.DataMatrix or Symbology.Gs1DataMatrix or Symbology.Gs1DigitalLinkDataMatrix:
            {
                rows.Add(Add(new ChoiceField<DataMatrixShape>(_context, BarcodeStrings.Barcode_Props_Shape,
                [
                    (BarcodeStrings.Barcode_Shape_Square, DataMatrixShape.Square),
                    (BarcodeStrings.Barcode_Shape_Rectangle, DataMatrixShape.Rectangle),
                    (BarcodeStrings.Barcode_Shape_Dmre, DataMatrixShape.Dmre),
                ], () => barcode.DataMatrixShape, v =>
                {
                    barcode.DataMatrixShape = v;
                    (barcode.DataMatrixRows, barcode.DataMatrixColumns) = (0, 0);
                }, rebuild: true)).View);
                var sizes = new List<(string, (int, int))> { (BarcodeStrings.Barcode_Choice_Automatic, (0, 0)) };
                int first = barcode.DataMatrixShape switch { DataMatrixShape.Rectangle => 24, DataMatrixShape.Dmre => 24, _ => 0 };
                int last = barcode.DataMatrixShape switch { DataMatrixShape.Square => 24, DataMatrixShape.Rectangle => 30, _ => SymbolEncoder.DataMatrixSizes.Length };
                foreach (var (r, c) in SymbolEncoder.DataMatrixSizes[first..last])
                    sizes.Add((Text(BarcodeStrings.Barcode_Size_RowsColumns, r, c), (r, c)));
                rows.Add(Add(new ChoiceField<(int, int)>(_context, BarcodeStrings.Barcode_Props_Size, sizes,
                    () => (barcode.DataMatrixRows, barcode.DataMatrixColumns), v => (barcode.DataMatrixRows, barcode.DataMatrixColumns) = v)).View);
                if (barcode.Symbology == Symbology.DataMatrix)
                    rows.Add(Add(new ChoiceField<DataMatrixEncoding>(_context, BarcodeStrings.Barcode_Props_Encoding,
                    [
                        (BarcodeStrings.Barcode_Choice_Automatic, DataMatrixEncoding.Auto),
                        ("ASCII", DataMatrixEncoding.Ascii),
                        ("C40", DataMatrixEncoding.C40),
                        (BarcodeStrings.Barcode_Encoding_Text, DataMatrixEncoding.Text),
                        ("Base 256", DataMatrixEncoding.Base256),
                    ], () => barcode.DataMatrixEncoding, v => barcode.DataMatrixEncoding = v)).View);
                else rows.Add(FieldLayout.Caption(BarcodeStrings.Barcode_Props_Gs1AsciiHint));
                break;
            }
            case Symbology.Pdf417:
            {
                var security = new List<(string, int?)> { (BarcodeStrings.Barcode_Choice_Automatic, null) };
                security.AddRange(Enumerable.Range(0, 9).Select(s => (s.ToString(CultureInfo.CurrentCulture), (int?)s)));
                rows.Add(Add(new ChoiceField<int?>(_context, BarcodeStrings.Barcode_Props_Security, security, () => barcode.Pdf417Security, v => barcode.Pdf417Security = v)).View);
                var columns = Add(new IntegerField(_context, BarcodeStrings.Barcode_Props_Columns, 0, 30, () => barcode.Pdf417Columns,
                    v => { barcode.Pdf417Columns = (int)v!.Value; return null; }, placeholder: BarcodeStrings.Barcode_Choice_Automatic));
                var rowCount = Add(new IntegerField(_context, BarcodeStrings.Barcode_Props_Rows, 0, 90, () => barcode.Pdf417Rows,
                    v => { barcode.Pdf417Rows = v is > 0 and < 3 ? 3 : (int)v!.Value; return null; }, placeholder: BarcodeStrings.Barcode_Choice_Automatic));
                rows.Add(FieldLayout.Pair(columns.View, rowCount.View));
                rows.Add(Add(new CheckField(_context, BarcodeStrings.Barcode_Props_Truncated, () => barcode.Pdf417Truncated, v => barcode.Pdf417Truncated = v)).View);
                rows.Add(CompactionField(barcode));
                break;
            }
            case Symbology.MicroPdf417:
            {
                var versions = new List<(string, string?)> { (BarcodeStrings.Barcode_Choice_Automatic, null) };
                versions.AddRange(SymbolEncoder.MicroPdfSizes.Select(s => (Text(BarcodeStrings.Barcode_Size_ColumnsRows, s.Columns, s.Rows),
                    (string?)(s.Columns.ToString(CultureInfo.InvariantCulture) + "x" + s.Rows.ToString(CultureInfo.InvariantCulture)))));
                rows.Add(Add(new ChoiceField<string?>(_context, BarcodeStrings.Barcode_Props_Version, versions, () => barcode.MicroPdfVersion, v => barcode.MicroPdfVersion = v)).View);
                rows.Add(CompactionField(barcode));
                rows.Add(Add(new CheckField(_context, BarcodeStrings.Barcode_Props_ReaderInit, () => barcode.MicroPdfReaderInit, v => barcode.MicroPdfReaderInit = v)).View);
                rows.Add(Add(new CheckField(_context, BarcodeStrings.Barcode_Props_Emulation, () => barcode.MicroPdfEmulation, v => barcode.MicroPdfEmulation = v)).View);
                rows.Add(Add(new CheckField(_context, BarcodeStrings.Barcode_Props_MacroCharacters, () => barcode.MicroPdfMacroCharacters, v => barcode.MicroPdfMacroCharacters = v)).View);
                break;
            }
            case Symbology.Aztec:
            {
                rows.Add(Add(new ChoiceField<AztecFormat>(_context, BarcodeStrings.Barcode_Props_AztecFormat,
                [
                    (BarcodeStrings.Barcode_Choice_Automatic, AztecFormat.Auto),
                    (BarcodeStrings.Barcode_Aztec_Compact, AztecFormat.Compact),
                    (BarcodeStrings.Barcode_Aztec_Full, AztecFormat.Full),
                    (BarcodeStrings.Barcode_Aztec_Rune, AztecFormat.Rune),
                ], () => barcode.AztecFormat, v => barcode.AztecFormat = v, rebuild: true)).View);
                if (barcode.AztecFormat != AztecFormat.Rune)
                {
                    int max = barcode.AztecFormat == AztecFormat.Compact ? 4 : 32;
                    rows.Add(Add(new IntegerField(_context, BarcodeStrings.Barcode_Props_AztecLayers, 0, max, () => barcode.AztecLayers,
                        v => { barcode.AztecLayers = (int)v!.Value; return null; }, placeholder: BarcodeStrings.Barcode_Choice_Automatic)).View);
                    rows.Add(Add(new IntegerField(_context, BarcodeStrings.Barcode_Props_AztecErrorCorrection, 5, 95, () => barcode.AztecErrorCorrectionPercent,
                        v => { barcode.AztecErrorCorrectionPercent = (int?)v; return null; }, optional: true, placeholder: BarcodeStrings.Barcode_Choice_Automatic, suffix: "%")).View);
                    rows.Add(Add(new CheckField(_context, BarcodeStrings.Barcode_Props_AztecMenu, () => barcode.AztecMenu, v => barcode.AztecMenu = v)).View);
                    rows.Add(Add(new IntegerField(_context, BarcodeStrings.Barcode_Props_AztecAppendCount, 0, 26, () => barcode.AztecStructuredAppendCount,
                        v => { barcode.AztecStructuredAppendCount = (int)v!.Value; return null; })).View);
                }
                break;
            }
            case Symbology.MaxiCode:
                rows.Add(Add(new ChoiceField<int>(_context, BarcodeStrings.Barcode_Props_MaxiCodeMode,
                [
                    (BarcodeStrings.Barcode_MaxiMode_2, 2),
                    (BarcodeStrings.Barcode_MaxiMode_3, 3),
                    (BarcodeStrings.Barcode_MaxiMode_4, 4),
                    (BarcodeStrings.Barcode_MaxiMode_5, 5),
                    (BarcodeStrings.Barcode_MaxiMode_6, 6),
                ], () => barcode.MaxiCodeMode, v => barcode.MaxiCodeMode = v)).View);
                break;
        }
        if (barcode.Symbology is not (Symbology.Gs1QrCode or Symbology.Gs1DataMatrix or Symbology.Gs1DigitalLinkQr or Symbology.Gs1DigitalLinkDataMatrix))
        {
            var pages = new List<(string, int?)> { (BarcodeStrings.Barcode_CodePage_Default, null) };
            pages.AddRange(SymbolEncoder.EciOfCodePage.Keys.Where(c => c != 65001).Order().Select(c => (CodePageName(c), (int?)c)));
            rows.Add(Add(new ChoiceField<int?>(_context, BarcodeStrings.Barcode_Props_CodePage, pages, () => barcode.CodePage, v => barcode.CodePage = v)).View);
            rows.Add(Add(new CheckField(_context, BarcodeStrings.Barcode_Props_TildeEscapes, () => barcode.TildeEscapes, v => barcode.TildeEscapes = v)).View);
        }
        if (rows.Count > 0) AddCard(BarcodeStrings.Barcode_Card_TwoD, rows.ToArray());
    }

    private Control CompactionField(BarcodeItem barcode) => Add(new ChoiceField<PdfCompaction>(_context, BarcodeStrings.Barcode_Props_Compaction,
    [
        (BarcodeStrings.Barcode_Choice_Automatic, PdfCompaction.Auto),
        (BarcodeStrings.Barcode_Compaction_Binary, PdfCompaction.Binary),
        (BarcodeStrings.Barcode_Encoding_Text, PdfCompaction.Text),
        (BarcodeStrings.Barcode_Encoding_Numeric, PdfCompaction.Numeric),
    ], () => barcode.PdfCompaction, v => barcode.PdfCompaction = v)).View;

    /// <summary>Name einer Codepage (Nummer und .NET-Name, z. B. „1252 · windows-1252“).</summary>
    private static string CodePageName(int codePage)
    {
        string? name = null;
        try
        {
            name = (CodePagesEncodingProvider.Instance.GetEncoding(codePage) ?? Encoding.GetEncoding(codePage)).WebName;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException)
        {
        }
        return name is null ? codePage.ToString(CultureInfo.InvariantCulture) : codePage.ToString(CultureInfo.InvariantCulture) + " · " + name;
    }

    // ---------------- GS1 DataBar ----------------

    private void BuildDataBar(BarcodeItem barcode)
    {
        var rows = new List<Control>();
        if (barcode.Symbology == Symbology.Gs1DataBar)
            rows.Add(Add(new ChoiceField<DataBarType>(_context, BarcodeStrings.Barcode_Props_DataBarType,
                Enum.GetValues<DataBarType>().Select(t => (DataBarTypeLabel(t), t)).ToList(),
                () => barcode.DataBarType, v => barcode.DataBarType = v, rebuild: true)).View);
        if (barcode.Symbology == Symbology.Gs1DataBarExpandedStacked || barcode.DataBarType == DataBarType.ExpandedStacked)
            rows.Add(Add(new ChoiceField<int>(_context, BarcodeStrings.Barcode_Props_Segments,
                Enumerable.Range(1, 11).Select(n => ((2 * n).ToString(CultureInfo.CurrentCulture), 2 * n)).ToList(),
                () => barcode.DataBarSegmentsPerRow, v => barcode.DataBarSegmentsPerRow = v)).View);
        rows.Add(Add(new ChoiceField<CompositeComponent>(_context, BarcodeStrings.Barcode_Props_Composite,
        [
            (BarcodeStrings.Barcode_Composite_None, CompositeComponent.None),
            ("CC-A", CompositeComponent.CcA),
            ("CC-B", CompositeComponent.CcB),
            ("CC-C", CompositeComponent.CcC),
        ], () => barcode.Composite, v => barcode.Composite = v)).View);
        rows.Add(FieldLayout.Caption(BarcodeStrings.Barcode_Props_CompositeHint));
        AddCard(BarcodeStrings.Barcode_Card_DataBar, rows.ToArray());
    }

    /// <summary>Anzeigename einer DataBar-Variante.</summary>
    internal static string DataBarTypeLabel(DataBarType type) => type switch
    {
        DataBarType.Truncated => BarcodeStrings.Barcode_DataBar_Truncated,
        DataBarType.Stacked => BarcodeStrings.Barcode_DataBar_Stacked,
        DataBarType.StackedOmnidirectional => BarcodeStrings.Barcode_DataBar_StackedOmni,
        DataBarType.Limited => BarcodeStrings.Barcode_DataBar_Limited,
        DataBarType.Expanded => BarcodeStrings.Barcode_DataBar_Expanded,
        DataBarType.ExpandedStacked => BarcodeStrings.Barcode_DataBar_ExpandedStacked,
        DataBarType.UpcAComposite => BarcodeStrings.Barcode_DataBar_UpcAComposite,
        DataBarType.UpcEComposite => BarcodeStrings.Barcode_DataBar_UpcEComposite,
        DataBarType.Ean13Composite => BarcodeStrings.Barcode_DataBar_Ean13Composite,
        DataBarType.Ean8Composite => BarcodeStrings.Barcode_DataBar_Ean8Composite,
        DataBarType.Gs1_128CompositeA => BarcodeStrings.Barcode_DataBar_Gs1128CompositeA,
        DataBarType.Gs1_128CompositeC => BarcodeStrings.Barcode_DataBar_Gs1128CompositeC,
        _ => BarcodeStrings.Barcode_DataBar_Omni,
    };

    // ---------------- Inhaltsregeln ----------------

    private void BuildContentRules(BarcodeItem barcode)
    {
        ContentRules Rules() => barcode.Rules ??= new ContentRules();
        void Clean()
        {
            if (barcode.Rules is { } r && r.Allowed == AllowedCharacters.Any && r.CustomCharacters is null && r.MaxLength is null && r.MinLength is null
                && !r.FixedLength && r.Mask is null && r.MaskCharacter == "*" && (r.Extra is null || r.Extra.Count == 0)) barcode.Rules = null;
        }
        var mask = Add(new TextField(_context, BarcodeStrings.Barcode_Props_Mask, "mask:" + barcode.Id, () => barcode.Rules?.Mask ?? "",
            v => { Rules().Mask = v.Length == 0 ? null : v; Clean(); return null; }, placeholder: "**-***"));
        var character = Add(new TextField(_context, BarcodeStrings.Barcode_Props_MaskCharacter, "mask-char:" + barcode.Id,
            () => barcode.Rules?.MaskCharacter ?? "*", v =>
            {
                if (v.Length != 1) return BarcodeStrings.Barcode_Props_MaskCharacterError;
                Rules().MaskCharacter = v;
                Clean();
                return null;
            }, live: false));
        var allowed = Add(new ChoiceField<AllowedCharacters>(_context, BarcodeStrings.Barcode_Props_Allowed,
            Enum.GetValues<AllowedCharacters>().Select(a => (AllowedLabel(a), a)).ToList(),
            () => barcode.Rules?.Allowed ?? AllowedCharacters.Any, v => { Rules().Allowed = v; Clean(); }, rebuild: true));
        var rows = new List<Control> { mask.View, FieldLayout.Caption(BarcodeStrings.Barcode_Props_MaskHint), character.View, allowed.View };
        if (barcode.Rules?.Allowed == AllowedCharacters.Custom)
            rows.Add(Add(new TextField(_context, BarcodeStrings.Barcode_Props_CustomCharacters, "custom-chars:" + barcode.Id,
                () => barcode.Rules?.CustomCharacters ?? "", v => { Rules().CustomCharacters = v.Length == 0 ? null : v; Clean(); return null; })).View);
        var min = Add(new IntegerField(_context, BarcodeStrings.Barcode_Props_MinLength, 0, 10000, () => barcode.Rules?.MinLength,
            v => { Rules().MinLength = (int?)v; Clean(); return null; }, optional: true, placeholder: DesignerStrings.Designer_Props_NoLimit));
        var max = Add(new IntegerField(_context, BarcodeStrings.Barcode_Props_MaxLength, 1, 10000, () => barcode.Rules?.MaxLength,
            v => { Rules().MaxLength = (int?)v; Clean(); return null; }, optional: true, placeholder: DesignerStrings.Designer_Props_NoLimit));
        rows.Add(FieldLayout.Pair(min.View, max.View));
        rows.Add(Add(new CheckField(_context, BarcodeStrings.Barcode_Props_FixedLength, () => barcode.Rules?.FixedLength ?? false,
            v => { Rules().FixedLength = v; Clean(); })).View);
        AddCard(BarcodeStrings.Barcode_Card_Rules, rows.ToArray());
    }

    /// <summary>Anzeigename eines Zeichenvorrats.</summary>
    internal static string AllowedLabel(AllowedCharacters allowed) => allowed switch
    {
        AllowedCharacters.Digits => DesignerStrings.Designer_Allowed_Digits,
        AllowedCharacters.Alphanumeric => DesignerStrings.Designer_Allowed_Alphanumeric,
        AllowedCharacters.Letters => BarcodeStrings.Barcode_Allowed_Letters,
        AllowedCharacters.Ascii7 => BarcodeStrings.Barcode_Allowed_Ascii7,
        AllowedCharacters.Hexadecimal => BarcodeStrings.Barcode_Allowed_Hexadecimal,
        AllowedCharacters.DigitsAndUppercase => BarcodeStrings.Barcode_Allowed_DigitsUppercase,
        AllowedCharacters.Custom => BarcodeStrings.Barcode_Allowed_Custom,
        AllowedCharacters.Code39 => SymbologyNames.DisplayName(Symbology.Code39),
        AllowedCharacters.Code128A => SymbologyNames.DisplayName(Symbology.Code128A),
        AllowedCharacters.Code128B => SymbologyNames.DisplayName(Symbology.Code128B),
        AllowedCharacters.Code128C => SymbologyNames.DisplayName(Symbology.Code128C),
        AllowedCharacters.Code128 => SymbologyNames.DisplayName(Symbology.Code128),
        AllowedCharacters.Codabar => SymbologyNames.DisplayName(Symbology.Codabar),
        AllowedCharacters.Interleaved2of5 => SymbologyNames.DisplayName(Symbology.Interleaved2of5),
        AllowedCharacters.NumericField => BarcodeStrings.Barcode_Allowed_NumericField,
        AllowedCharacters.Smart => BarcodeStrings.Barcode_Allowed_Smart,
        _ => DesignerStrings.Designer_Allowed_Any,
    };

    // ---------------- für Teile in eigenen Dateien ----------------

    /// <summary>Feld anmelden (für die Karten des GS1-Assistenten und des strukturierten Inhalts).</summary>
    internal T AddField<T>(T field) where T : IPropertyField => Add(field);

    /// <summary>Karte anhängen.</summary>
    internal void AppendCard(string title, params Control[] rows) => AddCard(title, rows);

    /// <summary>Gemeinsame Felder-Umgebung.</summary>
    internal FieldContext Context => _context;

    /// <summary>Der Arbeitsstand.</summary>
    internal DesignerSession Session => _session;

    /// <summary>Knopf in einer Karte.</summary>
    internal static Button CardButton(string label, Action click)
    {
        var button = new Button { Content = new TextBlock { Text = label, TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis }, Margin = new Thickness(0, 0, 0, 8), HorizontalAlignment = HorizontalAlignment.Left };
        Avalonia.Automation.AutomationProperties.SetName(button, label);
        button.Click += (_, _) => click();
        return button;
    }
}
