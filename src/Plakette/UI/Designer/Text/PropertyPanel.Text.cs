// SPDX-License-Identifier: MIT
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Plakette.Core.Format;
using Plakette.Core.Model;
using Plakette.Core.Rendering;
using TextBlock = Avalonia.Controls.TextBlock;
using Plakette.Core.Resources;
using Plakette.Core.Settings;

namespace Plakette.UI.Designer;

// Text und Textfeld (B5): Schrift mit Schriftliste, Größe in pt, Stile, Abstände, Effekte, Auto-Fit, Textfeld, Inhaltsmaske
internal sealed partial class PropertyPanel
{
    /// <summary>Größen in pt für „Schrift größer/kleiner“ (UI-086/087).</summary>
    internal static readonly double[] SizeSteps = [4, 5, 6, 7, 8, 9, 10, 11, 12, 14, 16, 18, 20, 22, 24, 26, 28, 32, 36, 40, 48, 56, 64, 72, 96, 120, 144, 200, 283];

    /// <summary>Millimeter je Punkt (1 pt = 25,4/72 mm).</summary>
    internal const double MmPerPoint = 25.4 / 72;

    /// <summary>Wählt der Benutzer „Schrift in den Drucker laden“, wird diese Aufgabe gestartet (Dialog der Seite).</summary>
    public Action<TextItemBase>? DownloadFont { get; set; }

    private void BuildText(TextItem text)
    {
        BuildContent(text, () => text.Content, v => text.Content = v, multiline: true);
        BuildFontCards(text);

        var box = Add(new CheckField(_context, DesignerStrings.Designer_Props_BoxEnabled, () => text.BoxWidthMm is not null, v =>
        {
            if (!v) text.BoxWidthMm = null;
            else
            {
                double measured = _session.Analysis.For(text)?.BoundsMm is { } b ? (text.Rotation is Rotation.R90 or Rotation.R270 ? b.Height : b.Width) : 30;
                text.BoxWidthMm = Math.Clamp(DesignerGeometry.Clean(Math.Max(measured, 10)), LabelValidator.MinSizeMm, LabelSetup.MaxWidthMm);
            }
        }, rebuild: true));
        var boxRows = new List<Control> { box.View };
        if (text.BoxWidthMm is not null)
        {
            var boxWidth = Add(new NumberField(_context, DesignerStrings.Designer_Props_BoxWidth, NumberKind.Length, LabelValidator.MinSizeMm, LabelSetup.MaxWidthMm,
                () => text.BoxWidthMm, v => text.BoxWidthMm = v));
            var lines = Add(new IntegerField(_context, DesignerStrings.Designer_Props_MaxLines, 1, TextItem.MaxLinesLimit,
                () => text.MaxLines, v => { text.MaxLines = (int)v!.Value; return null; }));
            boxRows.Add(FieldLayout.Pair(boxWidth.View, lines.View));
            var autoFit = Add(new ChoiceField<TextAutoFit>(_context, TextStrings.Text_Props_AutoFit,
            [
                (TextStrings.Text_AutoFit_None, TextAutoFit.None),
                (TextStrings.Text_AutoFit_FontSize, TextAutoFit.FontSize),
                (TextStrings.Text_AutoFit_FontScale, TextAutoFit.FontScale),
            ], () => text.AutoFit, v => text.AutoFit = v, rebuild: true));
            boxRows.Add(autoFit.View);
            if (text.AutoFit == TextAutoFit.FontSize)
                boxRows.Add(Add(PointField(TextStrings.Text_Props_AutoFitMin, () => text.AutoFitMinFontMm ?? Core.Rendering.TextBlock.DefaultAutoFitMinMm, v => text.AutoFitMinFontMm = v)).View);
            if (text.AutoFit == TextAutoFit.FontScale)
                boxRows.Add(Add(new NumberField(_context, TextStrings.Text_Props_AutoFitMinScale, NumberKind.Decimal, 1, 100,
                    () => text.AutoFitMinScalePercent, v => text.AutoFitMinScalePercent = v!.Value, suffix: "%")).View);
        }
        else boxRows.Add(FieldLayout.Caption(DesignerStrings.Designer_Props_BoxHint));
        AddCard(DesignerStrings.Designer_Props_Box, boxRows.ToArray());

        BuildEffectCards(text);
    }

    /// <summary>Feld für eine Schriftgröße in pt (Modell in mm).</summary>
    private NumberField PointField(string label, Func<double> getMm, Action<double> setMm) =>
        new(_context, label, NumberKind.Decimal, TextItemBase.MinFontMm / MmPerPoint, TextItemBase.MaxFontMm / MmPerPoint,
            () => Math.Round(getMm() / MmPerPoint, 1), v => setMm(Math.Clamp(v!.Value * MmPerPoint, TextItemBase.MinFontMm, TextItemBase.MaxFontMm)), suffix: "pt");

    /// <summary>Karte „Schrift“ (Schriftliste, Größe, Breite, Hinweise) und „Stil“ (fett … Abstände, Ausrichtung).</summary>
    private void BuildFontCards(TextItemBase text)
    {
        var settings = _session.State.Settings;
        bool printerOnly = settings.SystemFonts == SystemFontsMode.AlwaysHide || (settings.SystemFonts == SystemFontsMode.Optional && settings.PrinterFontsOnly);
        var picker = Add(new FontPickerField(_context, text, printerOnly, _session.Setup.Dpi));
        var rows = new List<Control> { picker.View };
        if (settings.SystemFonts == SystemFontsMode.Optional)
        {
            var filter = Add(new CheckField(_context, TextStrings.Text_Props_PrinterFontsOnly, () => _session.State.Settings.PrinterFontsOnly,
                v => _session.State.UpdateSettings(s => s with { PrinterFontsOnly = v }), rebuild: true));
            rows.Add(filter.View);
        }

        var height = Add(new NumberField(_context, DesignerStrings.Designer_Props_FontHeight, NumberKind.Length, TextItemBase.MinFontMm, TextItemBase.MaxFontMm,
            () => text.FontHeightMm, v => text.FontHeightMm = v!.Value));
        var points = Add(PointField(TextStrings.Text_Props_SizePt, () => text.FontHeightMm, v => text.FontHeightMm = v));
        rows.Add(FieldLayout.Pair(height.View, points.View));
        var grow = StepButton("+", TextStrings.Text_Props_Grow, () => _session.Edit(_ => text.FontHeightMm = Step(text.FontHeightMm, +1)));
        var shrink = StepButton("−", TextStrings.Text_Props_Shrink, () => _session.Edit(_ => text.FontHeightMm = Step(text.FontHeightMm, -1)));
        var scaling = Add(new NumberField(_context, TextStrings.Text_Props_Scaling, NumberKind.Decimal, TextItemBase.MinFontScalePercent, TextItemBase.MaxFontScalePercent,
            () => text.FontScalePercent, v => text.FontScalePercent = v!.Value, suffix: "%"));
        var reset = new Button { Content = TextStrings.Text_Props_ResetScaling, Margin = new Thickness(0, 0, 0, 10) };
        Avalonia.Automation.AutomationProperties.SetName(reset, TextStrings.Text_Props_ResetScaling);
        reset.Click += (_, _) => _session.Edit(_ => text.FontScalePercent = 100);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(0, 0, 0, 10) };
        buttons.Children.Add(shrink);
        buttons.Children.Add(grow);
        buttons.Children.Add(reset);
        var width = Add(new NumberField(_context, DesignerStrings.Designer_Props_FontWidth, NumberKind.Length, TextItemBase.MinFontMm, TextItemBase.MaxFontMm,
            () => text.FontWidthMm, v => text.FontWidthMm = v, optional: true, placeholder: DesignerStrings.Designer_Props_SameAsHeight));
        rows.Add(FieldLayout.Pair(width.View, scaling.View));
        rows.Add(buttons);

        var info = Add(new InfoField(() => FontInfo(text)));
        rows.Add(info.View);
        if (text.Font == TextFont.Printer)
        {
            var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(0, 0, 0, 10) };
            var download = new Button { Content = TextStrings.Text_Props_DownloadFont };
            Avalonia.Automation.AutomationProperties.SetName(download, TextStrings.Text_Props_DownloadFont);
            download.Click += (_, _) => DownloadFont?.Invoke(text);
            var standard = new Button { Content = TextStrings.Text_Props_SetDefault };
            Avalonia.Automation.AutomationProperties.SetName(standard, TextStrings.Text_Props_SetDefault);
            standard.Click += (_, _) =>
            {
                string name = PrinterFonts.Normalize(text.PrinterFont);
                _session.State.UpdateSettings(s => s with { DefaultPrinterFont = name });
                _session.State.Report(NoticeKind.Info, string.Format(CultureInfo.CurrentCulture, TextStrings.Text_Props_DefaultSet, name));
            };
            actions.Children.Add(download);
            actions.Children.Add(standard);
            rows.Add(actions);
        }
        AddCard(DesignerStrings.Designer_Props_Font, rows.ToArray());

        var bold = Add(new CheckField(_context, DesignerStrings.Designer_Props_Bold, () => text.Bold, v => text.Bold = v));
        var italic = Add(new CheckField(_context, DesignerStrings.Designer_Props_Italic, () => text.Italic, v => text.Italic = v));
        var underline = Add(new CheckField(_context, TextStrings.Text_Props_Underline, () => text.Underline, v => text.Underline = v));
        var strikeout = Add(new CheckField(_context, TextStrings.Text_Props_Strikeout, () => text.Strikeout, v => text.Strikeout = v));
        var alignment = Add(new ChoiceField<TextAlign>(_context, DesignerStrings.Designer_Props_Alignment,
        [
            (DesignerStrings.Designer_TextAlign_Left, TextAlign.Left),
            (DesignerStrings.Designer_TextAlign_Center, TextAlign.Center),
            (DesignerStrings.Designer_TextAlign_Right, TextAlign.Right),
            (DesignerStrings.Designer_TextAlign_Justify, TextAlign.Justify),
        ], () => text.Alignment, v => text.Alignment = v));
        var characterSpacing = Add(new NumberField(_context, TextStrings.Text_Props_CharacterSpacing, NumberKind.Length, -TextItemBase.MaxSpacingMm, TextItemBase.MaxSpacingMm,
            () => text.CharacterSpacingMm, v => text.CharacterSpacingMm = v!.Value));
        var lineSpacing = Add(new NumberField(_context, TextStrings.Text_Props_LineSpacing, NumberKind.Length, -TextItemBase.MaxSpacingMm, TextItemBase.MaxSpacingMm,
            () => text.LineSpacingMm, v => text.LineSpacingMm = v!.Value));
        AddCard(TextStrings.Text_Props_StyleCard, FieldLayout.Pair(bold.View, italic.View), FieldLayout.Pair(underline.View, strikeout.View), alignment.View,
            FieldLayout.Pair(characterSpacing.View, lineSpacing.View));
    }

    /// <summary>Karten „Effekte“ (Spiegeln, rechts nach links, gestapelt) und „Inhaltsmaske“.</summary>
    private void BuildEffectCards(TextItemBase text)
    {
        var mirror = Add(new CheckField(_context, TextStrings.Text_Props_Mirror, () => text.Mirror, v => text.Mirror = v));
        var rtl = Add(new CheckField(_context, TextStrings.Text_Props_RightToLeft, () => text.RightToLeft, v => text.RightToLeft = v));
        var stacked = Add(new CheckField(_context, TextStrings.Text_Props_Stacked, () => text.Stacked, v => text.Stacked = v));
        AddCard(TextStrings.Text_Props_EffectsCard, mirror.View, rtl.View, stacked.View);

        var mask = Add(new TextField(_context, TextStrings.Text_Props_Mask, "mask:" + text.Id, () => text.Rules?.Mask ?? "", v =>
        {
            if (string.IsNullOrEmpty(v))
            {
                if (text.Rules is { } rules) rules.Mask = null;
                if (text.Rules is { } empty && IsEmpty(empty)) text.Rules = null;
            }
            else (text.Rules ??= new ContentRules()).Mask = v;
            return null;
        }, live: false, placeholder: "**-**"));
        var character = Add(new TextField(_context, TextStrings.Text_Props_MaskCharacter, "maskCharacter:" + text.Id, () => text.Rules?.MaskCharacter ?? "*", v =>
        {
            if (new StringInfo(v ?? "").LengthInTextElements != 1) return TextStrings.Text_Props_MaskCharacterInvalid;
            if (v == "*" && text.Rules is null) return null;
            (text.Rules ??= new ContentRules()).MaskCharacter = v!;
            return null;
        }, live: false));
        AddCard(TextStrings.Text_Props_MaskCard, FieldLayout.Pair(mask.View, character.View), FieldLayout.Caption(TextStrings.Text_Props_MaskHint));
    }

    /// <summary>Regeln ohne Wirkung (alles Standard) – dann entfällt das Objekt ganz.</summary>
    private static bool IsEmpty(ContentRules rules) => rules.Mask is null && rules.MaskCharacter == "*" && rules.MaxLength is null && rules.MinLength is null
        && !rules.FixedLength && rules.CustomCharacters is null && rules.Allowed == Core.Data.AllowedCharacters.Any && (rules.Extra is null || rules.Extra.Count == 0);

    private static Button StepButton(string glyph, string label, Action click)
    {
        var button = new Button { Content = glyph, MinWidth = 36 };
        Avalonia.Automation.AutomationProperties.SetName(button, label);
        ToolTip.SetTip(button, label);
        button.Click += (_, _) => click();
        return button;
    }

    /// <summary>Nächste größere bzw. kleinere Stufe aus <see cref="SizeSteps"/> (in mm, im Bereich 1 … 100 mm).</summary>
    internal static double Step(double mm, int direction)
    {
        double pt = mm / MmPerPoint;
        double next = direction > 0
            ? SizeSteps.FirstOrDefault(s => s > pt + 0.05, double.PositiveInfinity)
            : SizeSteps.LastOrDefault(s => s < pt - 0.05, 0);
        // Über der größten bzw. unter der kleinsten Stufe: die Grenze des Modells
        if (double.IsPositiveInfinity(next)) return TextItemBase.MaxFontMm;
        return Math.Clamp(Math.Round(next * MmPerPoint, 3), TextItemBase.MinFontMm, TextItemBase.MaxFontMm);
    }

    /// <summary>Angaben zur Schrift (OB-570 … OB-577) und ob der Text als Druckerelement oder als Grafik geht.</summary>
    private string? FontInfo(TextItemBase text)
    {
        int dpi = _session.Setup.Dpi;
        if (text.Font != TextFont.Printer) return TextStrings.Text_Info_Graphic;
        var info = PrinterFonts.Find(text.PrinterFont);
        if (info is null) return null;
        string about = info.Kind switch
        {
            PrinterFontKind.Scalable => TextStrings.Text_Info_Scalable,
            PrinterFontKind.Bitmap when PrinterFonts.Matrix(info.Name, dpi) is { } m => string.Format(CultureInfo.CurrentCulture, TextStrings.Text_Info_Bitmap,
                m.Height, m.Width, m.Gap, string.Join(", ", PrinterFonts.RasterHeights(info.Name, dpi).Take(5)))
                + (m.Estimated ? " " + TextStrings.Text_Info_Estimated : "")
                + (info.UppercaseOnly ? " " + TextStrings.Text_Info_UppercaseOnly : ""),
            PrinterFontKind.Loaded => PrinterFontStore.FileFor(info.Name) is { } file
                ? string.Format(CultureInfo.CurrentCulture, TextStrings.Text_Info_Loaded, file) : null,
            _ => null,
        } ?? "";
        string content = text.Content ?? "";
        var spec = text switch
        {
            TextItem item => TextSpec.From(item, content, dpi),
            TextBoxItem box => TextSpec.From(box, content, dpi),
            _ => null,
        };
        if (spec is { Error: null, Native: false }) about = (about + " " + TextStrings.Text_Info_AsGraphic).Trim();
        return about.Length == 0 ? null : about;
    }
}
