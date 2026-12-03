// SPDX-License-Identifier: MIT
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Plakette.Core.Data;
using Plakette.Core.Model;
using Plakette.Core.Rendering.Images;
using Plakette.Core.Resources;

namespace Plakette.UI.Designer;

/// <summary>Was die Bildseite von der Seite des Designers braucht (Dateidialoge, Zwischenablage, Bearbeiten).</summary>
internal enum ImageRequestKind
{
    /// <summary>Bilddatei wählen und einbetten.</summary>
    Load,
    /// <summary>Bilddatei wählen und verknüpfen.</summary>
    Link,
    /// <summary>Eingebettetes Bild als Datei speichern.</summary>
    SaveEmbedded,
    /// <summary>Bild aus der Zwischenablage einbetten.</summary>
    Paste,
    /// <summary>Bild bearbeiten (Bild-Editor).</summary>
    Edit,
    /// <summary>Hintergrundbild wählen und einbetten.</summary>
    LoadBackground,
    /// <summary>Hintergrundbild wählen und verknüpfen.</summary>
    LinkBackground,
    /// <summary>Eingebettetes Hintergrundbild als Datei speichern.</summary>
    SaveBackground,
}

// B7: Bildseite (Größe und Einpassen, Quelle, Darstellung) und Hintergrund des Etiketts
internal sealed partial class PropertyPanel
{
    /// <summary>Die Bildseite braucht einen Dialog der Seite (Datei wählen, speichern, Zwischenablage, Bearbeiten).</summary>
    public Action<ImageRequestKind, ImageItem?>? ImageRequest { get; set; }

    private Button ActionButton(string label, string glyph, Action click)
    {
        var button = new Button { Margin = new Thickness(0, 0, 0, 8), HorizontalAlignment = HorizontalAlignment.Stretch };
        // Raster statt waagerechtem StackPanel: nur so kürzt der Text in einer schmalen Spalte mit „…“ (voller Text im Tooltip)
        var content = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
        var icon = new TextBlock { Text = glyph };
        icon.Classes.Add("glyph");
        content.Children.Add(icon);
        var text = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis };
        Grid.SetColumn(text, 1);
        content.Children.Add(text);
        button.Content = content;
        ToolTip.SetTip(button, label);
        Avalonia.Automation.AutomationProperties.SetName(button, label);
        button.Click += (_, _) => click();
        return button;
    }

    private void BuildImage(ImageItem image)
    {
        // Größe und Einpassen (Graphic Resizing)
        var width = Add(new NumberField(_context, DesignerStrings.Designer_Props_Width, NumberKind.Length, Core.Format.LabelValidator.MinSizeMm,
            Core.Format.LabelValidator.MaxSizeMm, () => image.WidthMm, v => DesignerSession.ResizeImage(image, v!.Value, null)));
        var height = Add(new NumberField(_context, DesignerStrings.Designer_Props_Height, NumberKind.Length, Core.Format.LabelValidator.MinSizeMm,
            Core.Format.LabelValidator.MaxSizeMm, () => image.HeightMm, v => DesignerSession.ResizeImage(image, null, v!.Value)));
        var aspect = Add(new CheckField(_context, ImageStrings.Image_Props_KeepAspect, () => image.KeepAspectRatio, v => image.KeepAspectRatio = v));
        var fit = Add(new ChoiceField<ImageFit>(_context, ImageStrings.Image_Props_Fit,
        [
            (ImageStrings.Image_Fit_Stretch, ImageFit.Stretch),
            (ImageStrings.Image_Fit_KeepOriginal, ImageFit.KeepOriginal),
            (ImageStrings.Image_Fit_Proportional, ImageFit.Proportional),
            (ImageStrings.Image_Fit_ProportionalFill, ImageFit.ProportionalFill),
            (ImageStrings.Image_Fit_Tile, ImageFit.Tile),
        ], () => image.Fit, v => image.Fit = v));
        var clip = Add(new CheckField(_context, ImageStrings.Image_Props_Clip, () => image.ClipToFrame, v => image.ClipToFrame = v));
        var original = Add(new InfoField(() => OriginalSize(image)));
        var reset = ActionButton(ImageStrings.Image_Props_ResetSize, "", () => _session.ResetImageSize(image));
        AddCard(DesignerStrings.Designer_Props_Size, FieldLayout.Pair(width.View, height.View), aspect.View, fit.View, clip.View, original.View, reset);
        ClipContourCard(image);

        // Quelle: eingebettet, verknüpft oder aus einer Datenquelle
        var kind = DesignerSession.SourceOf(image);
        var source = Add(new ChoiceField<ImageSourceKind>(_context, ImageStrings.Image_Props_Source,
        [
            (ImageStrings.Image_Source_Embedded, ImageSourceKind.Embedded),
            (ImageStrings.Image_Source_Linked, ImageSourceKind.Linked),
            (ImageStrings.Image_Source_DataSource, ImageSourceKind.DataSource),
        ], () => DesignerSession.SourceOf(image), v => _session.SetImageSource(image, v), rebuild: true));
        var rows = new List<Control> { source.View };
        switch (kind)
        {
            case ImageSourceKind.Embedded:
                rows.Add(Add(new InfoField(() => EmbeddedText(image))).View);
                rows.Add(ActionButton(DesignerStrings.Designer_Props_LoadImage, "", () =>
                {
                    if (ImageRequest is { } request) request(ImageRequestKind.Load, image);
                    else LoadImage?.Invoke(image);
                }));
                rows.Add(ActionButton(ImageStrings.Image_Props_Paste, "", () => ImageRequest?.Invoke(ImageRequestKind.Paste, image)));
                if (LabelImages.EmbeddedData(_session.Document, image) is not null)
                {
                    rows.Add(ActionButton(ImageStrings.Image_Props_SaveEmbedded, "", () => ImageRequest?.Invoke(ImageRequestKind.SaveEmbedded, image)));
                    rows.Add(ActionButton(ImageStrings.Image_Props_Edit, "", () => ImageRequest?.Invoke(ImageRequestKind.Edit, image)));
                    rows.Add(ActionButton(ImageStrings.Image_Props_RemoveEmbedded, "", () =>
                    {
                        _session.RemoveEmbeddedImage(image);
                        RequestRebuild();
                    }));
                }
                break;
            case ImageSourceKind.Linked:
                var path = Add(new TextField(_context, ImageStrings.Image_Props_Path, "imagePath:" + image.Id, () => image.Path ?? "",
                    v => SetPath(image, v)));
                rows.Add(path.View);
                rows.Add(FieldLayout.Caption(ImageStrings.Image_Props_PathHint));
                rows.Add(ActionButton(ImageStrings.Image_Props_ChooseFile, "", () => ImageRequest?.Invoke(ImageRequestKind.Link, image)));
                rows.Add(ActionButton(ImageStrings.Image_Props_Embed, "", () =>
                {
                    if (_session.EmbedLinkedImage(image)) RequestRebuild();
                }));
                break;
            default:
                var value = Add(new TextField(_context, ImageStrings.Image_Props_Value, "imagePath:" + image.Id, () => image.Path ?? "",
                    v => SetPath(image, v)));
                rows.Add(value.View);
                rows.Add(FieldLayout.Caption(string.Format(CultureInfo.CurrentCulture, ImageStrings.Image_Props_ValueHint, Template.Placeholder(DesignerStrings.Designer_Type_Image))));
                break;
        }
        var page = Add(new IntegerField(_context, ImageStrings.Image_Props_Page, 1, ImageLimits.MaxPage, () => image.Page,
            v => { image.Page = (int)v!.Value; return null; }));
        rows.Add(page.View);
        rows.Add(Add(new InfoField(() => _session.ImageInfoOf(image, out _) is { PageCount: > 1 } info
            ? string.Format(CultureInfo.CurrentCulture, ImageStrings.Image_Props_PageCount, info.PageCount) : null)).View);
        AddCard(ImageStrings.Image_Props_SourceCard, rows.ToArray());

        // Darstellung (Style): Raster, Schwelle, Spiegeln, Bildfarbe, Ablage im Drucker
        var (dither, threshold, mirrorX, mirrorY, colorize) = StyleFields(() => image.DitherMode, v => image.DitherMode = v,
            () => image.Threshold, v => image.Threshold = v, () => image.MirrorHorizontal, v => image.MirrorHorizontal = v,
            () => image.MirrorVertical, v => image.MirrorVertical = v, () => image.Colorize, v => image.Colorize = v);
        var style = new List<Control> { dither.View, threshold.View, mirrorX.View, mirrorY.View, colorize.View };
        if (image.Colorize)
            style.Add(Add(new TextField(_context, ImageStrings.Image_Props_Color, "imageColor:" + image.Id, () => image.Color ?? "",
                v => SetColor(v, c => image.Color = c))).View);
        var store = Add(new ChoiceField<PrinterStorage?>(_context, ImageStrings.Image_Props_Store,
        [
            (ImageStrings.Image_Store_Inline, null),
            (ImageStrings.Image_Store_Ram, PrinterStorage.Ram),
            (ImageStrings.Image_Store_Flash, PrinterStorage.Flash),
            (ImageStrings.Image_Store_Card, PrinterStorage.Card),
        ], () => image.StoreInPrinter, v => image.StoreInPrinter = v));
        style.Add(store.View);
        AddCard(ImageStrings.Image_Props_StyleCard, style.ToArray());
    }

    /// <summary>
    /// Beschnittkonturen des Bildes (R1-Rest zu B7, <c>clipContours</c>): Ecken „x; y“ je Zeile relativ zum Rahmen, eine
    /// Leerzeile beginnt die nächste Kontur; der Rahmen als Kontur und Entfernen. Vorschau und Druck zeichnen nur, was
    /// in den Konturen liegt (Regel „nonzero“).
    /// </summary>
    private void ClipContourCard(ImageItem image)
    {
        var contours = Add(new TextField(_context, ImageStrings.Image_Props_ClipContours, "clipContours:" + image.Id, () => FormatContours(image.ClipContours), v =>
        {
            if (string.IsNullOrWhiteSpace(v))
            {
                image.ClipContours = null;
                return null;
            }
            if (ParseContours(v) is not { } list) return ImageStrings.Image_Props_ClipInvalid;
            image.ClipContours = list;
            return null;
        }, live: false, multiline: true));
        var frame = ActionButton(ImageStrings.Image_Props_ClipFrame, "", () =>
        {
            _session.Edit(_ => image.ClipContours = [[new PointMm(0, 0), new PointMm(image.WidthMm, 0), new PointMm(image.WidthMm, image.HeightMm), new PointMm(0, image.HeightMm)]]);
            RequestRebuild();
        });
        var rows = new List<Control> { contours.View, FieldLayout.Caption(string.Format(CultureInfo.CurrentCulture, ImageStrings.Image_Props_ClipHint, DesignerUnits.Symbol(_session.Unit))), frame };
        if (image.ClipContours is { Count: > 0 })
        {
            rows.Add(ActionButton(ImageStrings.Image_Props_ClipRemove, "", () =>
            {
                _session.Edit(_ => image.ClipContours = null);
                RequestRebuild();
            }));
        }
        AddCard(ImageStrings.Image_Props_ClipCard, rows.ToArray());
    }

    /// <summary>Konturen als Zeilen „x; y“, getrennt durch eine Leerzeile.</summary>
    private string FormatContours(List<List<PointMm>>? contours) =>
        contours is null ? "" : string.Join("\n\n", contours.Where(c => c is not null).Select(c => FormatPoints(c)));

    /// <summary>Liest Konturen (je mindestens drei Ecken, getrennt durch Leerzeilen); null bei einem Fehler.</summary>
    internal List<List<PointMm>>? ParseContours(string text)
    {
        var result = new List<List<PointMm>>();
        var blocks = new List<List<string>> { new() };
        foreach (var raw in text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'))
        {
            if (raw.Trim().Length == 0)
            {
                if (blocks[^1].Count > 0) blocks.Add([]);
                continue;
            }
            blocks[^1].Add(raw);
        }
        foreach (var block in blocks.Where(b => b.Count > 0))
        {
            if (ParsePoints(string.Join("\n", block)) is not { Count: >= 3 } points) return null;
            result.Add(points);
        }
        return result.Count > 0 ? result : null;
    }

    /// <summary>Raster, Schwelle, Spiegeln und Einfärben – für Bildobjekt und Hintergrund gleich.</summary>
    private (ChoiceField<DitherMode>, IntegerField, CheckField, CheckField, CheckField) StyleFields(
        Func<DitherMode> getMode, Action<DitherMode> setMode, Func<int> getThreshold, Action<int> setThreshold,
        Func<bool> getMirrorX, Action<bool> setMirrorX, Func<bool> getMirrorY, Action<bool> setMirrorY, Func<bool> getColorize, Action<bool> setColorize)
    {
        var dither = Add(new ChoiceField<DitherMode>(_context, ImageStrings.Image_Props_Dither,
        [
            (ImageStrings.Image_Dither_FloydSteinberg, DitherMode.FloydSteinberg),
            (ImageStrings.Image_Dither_Threshold, DitherMode.Threshold),
            (ImageStrings.Image_Dither_Ordered, DitherMode.Ordered),
            (ImageStrings.Image_Dither_Auto, DitherMode.Auto),
        ], getMode, setMode));
        var threshold = Add(new IntegerField(_context, DesignerStrings.Designer_Props_Threshold, 0, 255,
            () => getThreshold(), v => { setThreshold((int)v!.Value); return null; }));
        var mirrorX = Add(new CheckField(_context, ImageStrings.Image_Props_MirrorH, getMirrorX, setMirrorX));
        var mirrorY = Add(new CheckField(_context, ImageStrings.Image_Props_MirrorV, getMirrorY, setMirrorY));
        var colorize = Add(new CheckField(_context, ImageStrings.Image_Props_Colorize, getColorize, setColorize, rebuild: true));
        return (dither, threshold, mirrorX, mirrorY, colorize);
    }

    /// <summary>Pfad oder Wert übernehmen; ein Syntaxfehler der Platzhalter lässt das Etikett unverändert.</summary>
    private static string? SetPath(ImageItem image, string value)
    {
        var template = Template.Parse(value);
        if (!template.IsValid) return template.Error;
        image.Path = string.IsNullOrWhiteSpace(value) ? null : value;
        return null;
    }

    /// <summary>Farbe als <c>#RRGGBB</c>/<c>#AARRGGBB</c>; leer = schwarz bzw. Standard.</summary>
    private static string? SetColor(string value, Action<string?> set)
    {
        string text = value.Trim();
        if (text.Length == 0)
        {
            set(null);
            return null;
        }
        if (!LabelColor.TryParse(text, out _)) return ImageStrings.Image_Error_Color;
        set(text);
        return null;
    }

    private string? OriginalSize(ImageItem image)
    {
        var culture = CultureInfo.CurrentCulture;
        if (_session.ImageInfoOf(image, out _) is { } info)
        {
            string w = DesignerUnits.Format(info.WidthMm, _context.Unit, culture), h = DesignerUnits.Format(info.HeightMm, _context.Unit, culture);
            return info.IsVector
                ? string.Format(culture, ImageStrings.Image_Props_OriginalSizeVector, w, h, DesignerUnits.Symbol(_context.Unit))
                : string.Format(culture, ImageStrings.Image_Props_OriginalSize, w, h, DesignerUnits.Symbol(_context.Unit), info.PixelWidth, info.PixelHeight);
        }
        if (image.OriginalWidthMm is { } ow && image.OriginalHeightMm is { } oh)
            return string.Format(culture, ImageStrings.Image_Props_OriginalSizeStored, DesignerUnits.Format(ow, _context.Unit, culture),
                DesignerUnits.Format(oh, _context.Unit, culture), DesignerUnits.Symbol(_context.Unit));
        return null;
    }

    private string EmbeddedText(ImageItem image)
    {
        string? data = !string.IsNullOrWhiteSpace(image.ImageBase64) ? image.ImageBase64 : LabelAssets.Find(_session.Document, image.AssetId)?.Data;
        if (string.IsNullOrEmpty(data)) return ImageStrings.Image_Props_NoImage;
        int kb = Math.Max(1, (int)Math.Round(data.Length * 3 / 4 / 1024.0));
        string name = image.OriginalFileName ?? LabelAssets.Find(_session.Document, image.AssetId)?.FileName ?? "";
        return string.Format(CultureInfo.CurrentCulture, ImageStrings.Image_Props_Embedded, name, kb).Trim();
    }

    // ================= Hintergrund =================

    private void BuildBackground(LabelDocument document)
    {
        var setup = document.Setup;
        var enabled = Add(new CheckField(_context, ImageStrings.Image_Background_Enabled, () => setup.Background is not null,
            v =>
            {
                if (v) setup.Background ??= new LabelBackground();
                else
                {
                    var old = setup.Background;
                    setup.Background = null;
                    if (old is not null) LabelImages.PruneAsset(document, old.AssetId);
                }
            }, rebuild: true));
        var rows = new List<Control> { enabled.View };
        if (setup.Background is { } background)
        {
            rows.Add(Add(new TextField(_context, ImageStrings.Image_Background_Color, "backgroundColor", () => background.Color ?? "",
                v => SetColor(v, c => background.Color = c))).View);
            rows.Add(Add(new InfoField(() => BackgroundText(document, background))).View);
            rows.Add(ActionButton(DesignerStrings.Designer_Props_LoadImage, "", () => ImageRequest?.Invoke(ImageRequestKind.LoadBackground, null)));
            rows.Add(ActionButton(ImageStrings.Image_Background_LinkFile, "", () => ImageRequest?.Invoke(ImageRequestKind.LinkBackground, null)));
            if (background.ImagePath is not null)
                rows.Add(ActionButton(ImageStrings.Image_Props_Embed, "", () =>
                {
                    if (_session.EmbedLinkedBackground()) RequestRebuild();
                }));
            if (LabelImages.EmbeddedData(document, background) is not null)
                rows.Add(ActionButton(ImageStrings.Image_Props_SaveEmbedded, "", () => ImageRequest?.Invoke(ImageRequestKind.SaveBackground, null)));
            if (background.ImagePath is not null || background.AssetId is not null || background.ImageBase64.Length > 0)
                rows.Add(ActionButton(ImageStrings.Image_Background_Remove, "", () =>
                {
                    _session.RemoveBackgroundImage();
                    RequestRebuild();
                }));
            var fit = Add(new ChoiceField<BackgroundFit>(_context, ImageStrings.Image_Background_Fit,
            [
                (ImageStrings.Image_BgFit_Center, BackgroundFit.Center),
                (ImageStrings.Image_BgFit_Fit, BackgroundFit.Fit),
                (ImageStrings.Image_BgFit_Stretch, BackgroundFit.Stretch),
                (ImageStrings.Image_BgFit_Tile, BackgroundFit.Tile),
            ], () => background.Fit, v => background.Fit = v));
            var rotation = Add(new ChoiceField<int>(_context, ImageStrings.Image_Background_Rotation,
                [.. new[] { 0, 90, 180, 270 }.Select(d => (string.Format(CultureInfo.CurrentCulture, DesignerStrings.Designer_Props_Degrees, d), d))],
                () => background.Rotation, v => background.Rotation = v));
            var print = Add(new CheckField(_context, ImageStrings.Image_Background_Print, () => background.Print, v => background.Print = v));
            var page = Add(new IntegerField(_context, ImageStrings.Image_Props_Page, 1, ImageLimits.MaxPage, () => background.Page,
                v => { background.Page = (int)v!.Value; return null; }));
            var (dither, threshold, mirrorX, mirrorY, colorize) = StyleFields(() => background.DitherMode, v => background.DitherMode = v,
                () => background.Threshold, v => background.Threshold = v, () => background.MirrorHorizontal, v => background.MirrorHorizontal = v,
                () => background.MirrorVertical, v => background.MirrorVertical = v, () => background.Colorize, v => background.Colorize = v);
            rows.AddRange([fit.View, rotation.View, print.View, page.View, dither.View, threshold.View, mirrorX.View, mirrorY.View, colorize.View]);
            if (background.Colorize)
                rows.Add(Add(new TextField(_context, ImageStrings.Image_Props_Color, "backgroundImageColor", () => background.ImageColor ?? "",
                    v => SetColor(v, c => background.ImageColor = c))).View);
        }
        AddCard(ImageStrings.Image_Background_Card, rows.ToArray());
    }

    private static string? BackgroundText(LabelDocument document, LabelBackground background)
    {
        var info = LabelImages.Inspect(document, background, out var error);
        if (error is not null) return error;
        if (background.ImagePath is { } path) return string.Format(CultureInfo.CurrentCulture, ImageStrings.Image_Background_File, path);
        if (info is null) return ImageStrings.Image_Props_NoImage;
        var asset = LabelAssets.Find(document, background.AssetId);
        string? data = background.ImageBase64.Length > 0 ? background.ImageBase64 : asset?.Data;
        int kb = Math.Max(1, (int)Math.Round((data?.Length ?? 0) * 3 / 4 / 1024.0));
        return string.Format(CultureInfo.CurrentCulture, ImageStrings.Image_Props_Embedded, asset?.FileName ?? "", kb).Trim();
    }
}
