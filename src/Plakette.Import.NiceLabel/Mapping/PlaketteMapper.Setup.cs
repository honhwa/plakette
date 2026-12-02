// SPDX-License-Identifier: MIT
using Plakette.Core.Data;
using N = Plakette.Import.NiceLabel.Model;
using P = Plakette.Core.Model;

namespace Plakette.Import.NiceLabel.Mapping;

internal static partial class PlaketteMapper
{
    /// <summary>Medium, Layout, Hintergrund, Drucker, Schneidwerk, eigene ZPL (Spezifikation 0.2 §4.2, §7.6).</summary>
    private static void MapSetup(LabelScope scope)
    {
        var ctx = scope.Context;
        var label = scope.Source;
        var setup = scope.Target.Setup;
        var at = scope.Location;
        var media = label.Media;
        var layout = label.PageLayout;

        // Größe: Etikett auf der Seite (Layout), sonst Fläche, sonst Medium
        var design = label.Designs.FirstOrDefault(d => d.EffectiveType == N.FormatType.Main) ?? label.Designs.FirstOrDefault();
        var width = layout.ElementWidth > 0 ? layout.ElementWidth : design?.Width > 0 ? design.Width : media.Width;
        var height = layout.ElementHeight > 0 ? layout.ElementHeight : design?.Height > 0 ? design.Height : media.Height;
        if (width > 0 && height > 0)
        {
            setup.WidthMm = MapContext.Mm(width);
            setup.HeightMm = MapContext.Mm(height);
            var clampedW = Math.Clamp(setup.WidthMm, P.LabelSetup.MinWidthMm, P.LabelSetup.MaxWidthMm);
            var clampedH = Math.Clamp(setup.HeightMm, P.LabelSetup.MinHeightMm, P.LabelSetup.MaxHeightMm);
            if (clampedW != setup.WidthMm || clampedH != setup.HeightMm)
                ctx.Approx("setup.size.clamped", at, null, MapContext.Num(setup.WidthMm), MapContext.Num(setup.HeightMm), MapContext.Num(clampedW), MapContext.Num(clampedH));
            else
                ctx.Taken("setup.size", at, null, MapContext.Num(setup.WidthMm), MapContext.Num(setup.HeightMm));
        }
        else if (label.EntryName != "Contents")
        {
            ctx.Approx("setup.size.default", at, null, MapContext.Num(setup.WidthMm), MapContext.Num(setup.HeightMm));
        }

        // Papier
        setup.Paper.Kind = media.Type == N.MediaType.Sheet ? P.PaperKind.Sheet : P.PaperKind.Roll;
        setup.Paper.Orientation = media.Orientation == 2 ? P.PaperOrientation.Landscape : P.PaperOrientation.Portrait;
        if (media.Paper is { Id: not 256 } paper && !string.IsNullOrEmpty(paper.Name)) setup.Paper.FormatName = paper.Name;
        if (media.Type == N.MediaType.Sheet && media.Width > 0 && media.Height > 0)
        {
            setup.Paper.WidthMm = MapContext.Mm(media.Width);
            setup.Paper.HeightMm = MapContext.Mm(media.Height);
        }
        if (media.EpsonMediaTypeId != 0) setup.Paper.EpsonMediaType = MapContext.Num(media.EpsonMediaTypeId);
        setup.Paper.Borderless = media.IsEpsonBorderlessPrintingEnabled;
        if (label.EntryName != "Contents")
            ctx.Taken("setup.paper", at, null, setup.Paper.Kind.ToString(), setup.Paper.Orientation.ToString(), setup.Paper.FormatName ?? "");
        var paperRaw = new RawBag()
            .Add("paperFormat", media.PaperFormat)
            .Add("paperId", media.Paper?.Id)
            .AddIf("customEpsonPaper", media.Paper?.IsCustomEpsonPaper ?? false, false)
            .Add("mediaWidthMm", media.Type == N.MediaType.Sheet ? null : MapContext.Mm(media.Width))
            .Add("mediaHeightMm", media.Type == N.MediaType.Sheet ? null : MapContext.Mm(media.Height));
        MapContext.SetRaw(() => setup.Paper.Extra, v => setup.Paper.Extra = v, paperRaw);

        // Anzeigeeinheit
        setup.DisplayUnit = media.MediaUnit switch
        {
            N.MeasurementUnit.Millimeter => P.DisplayUnit.Millimeter,
            N.MeasurementUnit.Centimeter => P.DisplayUnit.Centimeter,
            N.MeasurementUnit.Inch => P.DisplayUnit.Inch,
            N.MeasurementUnit.Dot => P.DisplayUnit.Dots,
            N.MeasurementUnit.Pixel => P.DisplayUnit.Pixel,
            N.MeasurementUnit.Point => P.DisplayUnit.Point,
            N.MeasurementUnit.Mils => P.DisplayUnit.Mil,
            _ => null,
        };
        if (setup.DisplayUnit is null && media.MediaUnit != N.MeasurementUnit.None)
            ctx.Approx("setup.unit", at, null, media.MediaUnit.ToString());

        // Variable Länge
        if (media.IsVariableLabelSizeEnabled)
        {
            setup.VariableLength = new P.VariableLengthSettings { BottomGapMm = MapContext.Mm(media.VariableLabelSizeOffset) };
            ctx.Approx("setup.variableLength", at, null, MapContext.Num(setup.VariableLength.BottomGapMm));
        }

        // Layout (Einzel- oder Mehrfachnutzen)
        var l = setup.Layout;
        l.Columns = Math.Max(1, layout.HorizontalCount);
        l.Rows = Math.Max(1, layout.VerticalCount);
        l.HorizontalGapMm = MapContext.Mm(layout.HorizontalGap);
        l.VerticalGapMm = MapContext.Mm(layout.VerticalGap);
        l.MarginLeftMm = MapContext.Mm(layout.HorizontalOffset);
        l.MarginTopMm = MapContext.Mm(layout.VerticalOffset);
        l.CornerRadiusXMm = MapContext.Mm(layout.HorizontalRadius);
        l.CornerRadiusYMm = MapContext.Mm(layout.VerticalRadius);
        // Verarbeitungsreihenfolge: Horizontal=1, Vertical=2, Top=4, Bottom=8, Left=16, Right=32
        var web = layout.WebSettings;
        l.Order = (web & 2) != 0 && (web & 1) == 0 ? P.LayoutOrder.Vertical : P.LayoutOrder.Horizontal;
        var bottom = (web & 8) != 0;
        var right = (web & 32) != 0;
        l.StartCorner = (bottom, right) switch
        {
            (false, false) => P.LayoutCorner.TopLeft,
            (false, true) => P.LayoutCorner.TopRight,
            (true, false) => P.LayoutCorner.BottomLeft,
            _ => P.LayoutCorner.BottomRight,
        };
        if (label.EntryName != "Contents")
            ctx.Taken("setup.layout", at, null, MapContext.Num(l.Columns), MapContext.Num(l.Rows), MapContext.Num(l.MarginLeftMm), MapContext.Num(l.MarginTopMm));
        MapContext.SetRaw(() => l.Extra, v => l.Extra = v, new RawBag().AddIf("type", layout.TypeName, "SingleFormatLayout").Add("webSettings", web));
        if (layout.HorizontalCorrection != 0 || layout.VerticalCorrection != 0)
        {
            setup.LeftShiftMm = MapContext.Mm(layout.HorizontalCorrection);
            setup.TopShiftMm = MapContext.Mm(layout.VerticalCorrection);
            ctx.Approx("setup.correction", at, null, MapContext.Num(setup.LeftShiftMm.Value), MapContext.Num(setup.TopShiftMm.Value));
        }

        MapBackground(scope);
        MapPrinting(scope);

        // Eigene ZPL vor und nach dem Etikett (nur Text; wird nie ausgeführt, nur an den Drucker gesendet)
        if (label.HeaderZpl is { } head)
        {
            setup.ZplBefore = new P.CustomCode { Enabled = head.Enabled, Code = head.Script ?? "" };
            ctx.Taken("setup.zplBefore", at, null, head.Enabled ? "on" : "off");
        }
        if (label.FooterZpl is { } foot)
        {
            setup.ZplAfter = new P.CustomCode { Enabled = foot.Enabled, Code = foot.Script ?? "" };
            ctx.Taken("setup.zplAfter", at, null, foot.Enabled ? "on" : "off");
        }
    }

    private static void MapBackground(LabelScope scope)
    {
        var bg = scope.Source.Background;
        if (bg is null) return;
        var ctx = scope.Context;
        var at = scope.At(bg.Name);
        var color = MapContext.Color(bg.Color);
        var white = color is "#FFFFFF";
        var hasImage = bg.IsGraphicEnabled && (bg.Embedded is not null || !string.IsNullOrEmpty(bg.GraphicFileName));
        if ((white || color is null) && !hasImage && !bg.IsGraphicPrinted)
        {
            ctx.Taken("setup.background.none", at);
            return;
        }
        var target = new P.LabelBackground
        {
            Color = white ? null : color ?? "#000000",
            Print = bg.IsGraphicPrinted,
            MirrorHorizontal = bg.HorizontalMirror,
            MirrorVertical = bg.VerticalMirror,
            Rotation = (int)(Math.Round(P.ItemGeometry.NormalizeAngle(bg.Geometry?.Rotation ?? 0) / 90) * 90) % 360,
            Fit = bg.ResizeMode switch
            {
                N.GraphicResizeMode.None => P.BackgroundFit.Center,
                N.GraphicResizeMode.Uniform or N.GraphicResizeMode.UniformFill => P.BackgroundFit.Fit,
                N.GraphicResizeMode.Tile => P.BackgroundFit.Tile,
                _ => P.BackgroundFit.Stretch,
            },
        };
        (target.DitherMode, target.Threshold) = Dither(bg, scope, at, null);
        if (hasImage)
        {
            if (bg.Embedded is { } blob)
                target.AssetId = P.LabelAssets.Add(ctx.Document, blob.Data, MediaTypeOf(blob.DetectedFormat), FileName(bg.GraphicFileName));
            else
                target.ImagePath = LinkedPath(bg.GraphicFileName!);
        }
        scope.Target.Setup.Background = target;
        ctx.Taken("setup.background", at, null, target.Color ?? "", hasImage ? "image" : "");
        if (bg.ResizeMode is N.GraphicResizeMode.UniformFill)
            ctx.Approx("setup.background.fit", at, null, bg.ResizeMode.ToString());
        MapContext.SetRaw(() => target.Extra, v => target.Extra = v, new RawBag()
            .AddIf("graphicEnabled", bg.IsGraphicEnabled, false)
            .Add("graphicFileName", bg.GraphicFileName)
            .Unknown(bg.Unknown));
    }

    private static void MapPrinting(LabelScope scope)
    {
        var ctx = scope.Context;
        var label = scope.Source;
        var setup = scope.Target.Setup;
        var at = scope.Location;
        var scenario = label.PrintScenarios.FirstOrDefault();
        if (scenario is null)
        {
            if (label.EntryName != "Contents") ctx.Approx("setup.dpi.assumed", at, null, MapContext.Num(setup.Dpi));
            return;
        }
        var sat = scope.At(scenario.Name);
        // Weitere Druckszenarien: deren Drucker als Ersatzdrucker (B10); ihre übrigen Einstellungen gelten in Plakette nicht
        foreach (var extra in label.PrintScenarios.Skip(1))
        {
            if (extra.Printer is { } alt)
            {
                var binding = Binding(scope, extra, alt, scope.At(extra.Name));
                binding.Options["nicelabel.scenario"] = extra.Name;
                setup.AlternativePrinters.Add(binding);
                ctx.Approx("printer.scenario.extra", scope.At(extra.Name), null, extra.Name, alt.Name ?? "");
            }
            else
            {
                ctx.Missing("printer.scenario.empty", scope.At(extra.Name), null, extra.Name);
            }
        }

        var printer = scenario.Printer;
        // Auflösung (DEVMODE oder Druckername); Plakette kennt 203/300/600 dpi
        if (printer?.Dpi is { } dpi and > 0)
        {
            var nearest = P.Units.SupportedDpi.MinBy(d => Math.Abs(d - dpi));
            setup.Dpi = nearest;
            if (nearest != dpi) ctx.Approx("setup.dpi.rounded", sat, null, MapContext.Num(dpi), MapContext.Num(nearest));
            else ctx.Taken("setup.dpi", sat, null, MapContext.Num(dpi), printer.DpiSource ?? "");
        }
        else
        {
            ctx.Approx("setup.dpi.assumed", sat, null, MapContext.Num(setup.Dpi));
        }
        scope.Dpi = setup.Dpi;
        // Medium, Schwärzung, Geschwindigkeit, Druckmodus stehen im treiberprivaten Teil des DEVMODE (wird nicht ausgewertet)
        ctx.Missing("setup.media.driver", sat);

        if (printer is not null)
        {
            var binding = Binding(scope, scenario, printer, sat);
            setup.Printer = binding;
            ctx.Taken("printer.binding", sat, null, printer.Name ?? "", printer.DriverName ?? "");
            if (printer.DevMode is { Orientation: 2 } && media(scope).Orientation != 2)
                ctx.Approx("printer.orientation", sat, null, "landscape");

            setup.Print.MergeGraphics = !printer.MergeGraphicsObjects ? P.GraphicMerge.None : printer.MergeGraphicsObjectsType switch
            {
                N.MergeGraphicsObjectsType.AllButCounters => P.GraphicMerge.AllExceptCounters,
                N.MergeGraphicsObjectsType.FixedGraphicsObjectsOnly => P.GraphicMerge.FixedOnly,
                _ => P.GraphicMerge.All,
            };
            if (printer.PrintType == N.PrintType.RecallPrint)
            {
                var variant = printer.StoreVariant?.Trim().ToUpperInvariant() ?? "";
                setup.Print.Recall = new P.RecallSettings
                {
                    Name = scope.Target.Name,
                    Storage = variant.StartsWith('E') ? P.PrinterStorage.Flash : variant.StartsWith('B') ? P.PrinterStorage.Card : P.PrinterStorage.Ram,
                    InternalElementsOnly = scenario.AllowOnlyInternalVariableElementsForExport,
                };
                ctx.Approx("printer.recall", sat, null, printer.StoreVariant ?? "", setup.Print.Recall.Storage.ToString());
            }
        }

        setup.Rotate180 = scenario.PrintRotation == N.PrintRotationType.UpsideDown;
        if (setup.Rotate180) ctx.Taken("print.rotate180", sat);
        setup.Print.SendIdenticalAsCopies = scenario.OptimizeSameCopies;
        setup.Print.Duplex = scenario.IsDoublesidedPrint || scenario.PrintAlsoOnBackside ? P.DuplexMode.Duplex : P.DuplexMode.None;
        setup.Print.RotateBack = scenario.RotateBacksidePrint;
        if (setup.Print.Duplex != P.DuplexMode.None) ctx.Taken("print.duplex", sat);
        setup.Print.OutputFile = string.IsNullOrEmpty(scenario.OutputFileName) ? null : scenario.OutputFileName;
        setup.Print.AppendToFile = scenario.AppendOutputFile;
        if (setup.Print.OutputFile is not null) ctx.Taken("print.outputFile", sat, null, setup.Print.OutputFile);
        setup.Print.JobName = string.IsNullOrEmpty(scenario.PrintJobName) ? null : scenario.PrintJobName;
        setup.Print.Synchronous = scenario.IsSynchronizedPrint;
        setup.Print.AbortOnFontSubstitution = scenario.PreventFontReplacement;
        ctx.Taken("printer.scenario", sat, null, scenario.Name);

        if (scenario.Cutter is { Enabled: true } cutter)
        {
            var type = cutter.CutterProcessingType;
            var mode = type.HasFlag(N.CutterProcessingType.EveryFixedNumberOfLabels) ? P.CutMode.EveryN
                : type.HasFlag(N.CutterProcessingType.WhenVariableValueChanges) ? P.CutMode.OnVariableChange
                : type.HasFlag(N.CutterProcessingType.BasedOnVariableQuantity) ? P.CutMode.VariableQuantity
                : P.CutMode.EndOfJob;
            var settings = new P.CutterSettings { Mode = mode, Count = Math.Max(1, cutter.NumberOfLabelsToCutBy) };
            // „am Ende des Auftrags“ zusätzlich zu einer anderen Art: nach dem letzten Etikett schneiden (B10)
            settings.CutAfterLast = mode == P.CutMode.EndOfJob || type.HasFlag(N.CutterProcessingType.AtEndOfPrintJob);
            if (mode is P.CutMode.OnVariableChange or P.CutMode.VariableQuantity)
            {
                var source = cutter.CutterCondition?.Source ?? cutter.References.FirstOrDefault();
                settings.VariableName = scope.SourceName(source);
                if (settings.VariableName is null) ctx.Missing("print.cutter.variable", sat);
            }
            setup.Cutter = settings;
            ctx.Taken("print.cutter", sat, null, mode.ToString(), MapContext.Num(settings.Count));
            var flags = Enum.GetValues<N.CutterProcessingType>().Count(f => f is not 0 and not N.CutterProcessingType.AtEndOfPrintJob && type.HasFlag(f));
            if (flags > 1) ctx.Approx("print.cutter.combined", sat, null, type.ToString(), mode.ToString());
        }

        var raw = new RawBag()
            .Add("name", scenario.Name)
            .Unknown(scenario.Unknown);
        // „Nur interne Variablenelemente für den Export“: gilt für das Speichern im Drucker (B10)
        if (setup.Print.Recall is not null) ctx.Taken("print.internalOnly", sat, null, scenario.AllowOnlyInternalVariableElementsForExport ? "on" : "off");
        else if (!scenario.AllowOnlyInternalVariableElementsForExport && setup.Printer is { } p0)
        {
            p0.Options["allowOnlyInternalVariableElementsForExport"] = "false";
            ctx.Approx("print.internalOnly.option", sat);
        }
        // Datensatzauswahl je Druckszenario: als Option des Druckszenarios weitergegeben, nicht ausgewertet (B10)
        if (scenario.DataSetUsages.Count > 0)
        {
            if (setup.Printer is { } p1) p1.Options["dataSetUsages"] = System.Text.Json.JsonSerializer.Serialize(scenario.DataSetUsages);
            else raw.Add("dataSetUsages", scenario.DataSetUsages);
            ctx.Approx("print.dataSetUsage", sat, null, MapContext.Num(scenario.DataSetUsages.Count));
        }
        MapContext.SetRaw(() => setup.Print.Extra, v => setup.Print.Extra = v, raw);

        static N.Media media(LabelScope s) => s.Source.Media;
    }

    /// <summary>Druckerbindung eines Druckszenarios: Name, Treiber, Sprache (B17), DEVMODE opak, Windows-Modus (B17).</summary>
    private static P.PrinterBinding Binding(LabelScope scope, N.PrintScenario scenario, N.Printer printer, string sat)
    {
        var ctx = scope.Context;
        var driver = printer.DriverName ?? printer.Name;
        var binding = new P.PrinterBinding
        {
            PrinterName = printer.Name,
            DriverName = printer.DriverName,
            UseDefaultPrinter = scenario.UseDefaultPrinter,
            IgnoreStoredSettings = printer.UseDefaultPrinterSettings,
            Language = LanguageOf(driver, out var named),
            // Ohne erweiterte Druckerschnittstelle druckt die Quelle über den Windows-Treiber: Plakette druckt das ganze Etikett als Grafik
            WholeLabelAsGraphic = !printer.UseAdvancedInterface,
        };
        if (!named) ctx.Approx("printer.language", sat, null, binding.Language.ToString(), driver ?? "");
        if (binding.WholeLabelAsGraphic) ctx.Taken("printer.wholeLabelAsGraphic", sat, null, printer.Name ?? "");
        if (printer.DevModeBuffer is { } dm)
        {
            binding.DriverData = Convert.ToBase64String(dm.Data);
            binding.DriverDataFormat = (printer.DevMode?.IsUnicode ?? true) ? "nicelabel.devmodew" : "nicelabel.devmodea";
            ctx.Approx("printer.driverData", sat, null, MapContext.Num(dm.Length));
        }
        MapContext.SetRaw(() => binding.Extra, v => binding.Extra = v, new RawBag()
            .Add("loadedName", printer.LoadedName)
            .Add("loadedDriverName", printer.LoadedDriverName)
            .Add("loadedDevMode", printer.LoadedDevModeBuffer is { } ld ? Convert.ToBase64String(ld.Data) : null)
            .Add("devMode", printer.DevMode is { } info ? new
            {
                info.DeviceName, info.PaperSize, info.PaperWidth, info.PaperLength, info.Orientation, info.PrintQuality,
                info.YResolution, info.Copies, info.Duplex, info.DpiX, info.DpiY,
            } : null));
        return binding;
    }

    /// <summary>
    /// Druckersprache aus dem Treibernamen (B17; Spezifikation 0.3 §7 C6 Nr. 9 über
    /// <see cref="Plakette.Core.Devices.Profiles.LanguageSuggestion"/>): ein Sprachname im Treibernamen gilt (<paramref name="named"/>);
    /// sonst der Hersteller aus der Herstellertabelle (ein cab-Treiber → cab JScript, Zebra-Treiber ohne Sprache im Namen
    /// wie ZDesigner → ZPL), angenähert; ohne Beleg wie bisher (<see cref="Plakette.Core.Devices.Profiles.PrinterProfiles.SuggestLanguage"/>,
    /// andere Treiber → Raster). Eine noch nicht gedruckte Sprache (cab JScript vor C2) meldet danach die Prüfung des
    /// Etiketts („noch nicht gedruckt“).
    /// </summary>
    internal static P.PrinterLanguage LanguageOf(string? driver, out bool named)
    {
        var suggestion = Plakette.Core.Devices.Profiles.LanguageSuggestion.Suggest(new Plakette.Core.Devices.Profiles.PrinterEvidence { DriverName = driver });
        if (suggestion.Confidence != Plakette.Core.Devices.Profiles.SuggestionConfidence.Low)
        {
            named = suggestion.Confidence == Plakette.Core.Devices.Profiles.SuggestionConfidence.High;
            return suggestion.Language;
        }
        var language = Plakette.Core.Devices.Profiles.PrinterProfiles.SuggestLanguage(driver);
        named = language != P.PrinterLanguage.Raster || (driver is not null && !driver.Contains("ZDesigner", StringComparison.OrdinalIgnoreCase)
            && !driver.Contains("Zebra", StringComparison.OrdinalIgnoreCase));
        return language == P.PrinterLanguage.Raster && !named ? P.PrinterLanguage.Zpl : language;
    }

    /// <summary>MIME-Typ zum erkannten Bildformat.</summary>
    internal static string MediaTypeOf(string? format) => format switch
    {
        "png" => "image/png",
        "jpeg" => "image/jpeg",
        "bmp" => "image/bmp",
        "gif" => "image/gif",
        "tiff" => "image/tiff",
        "wmf" => "image/wmf",
        "emf" => "image/emf",
        "pdf" => "application/pdf",
        "svg" => "image/svg+xml",
        "pcx" => "image/x-pcx",
        _ => "",
    };

    private static string? FileName(string? path) =>
        string.IsNullOrEmpty(path) ? null : path.Replace('\\', '/').Split('/').LastOrDefault(p => p.Length > 0);

    /// <summary>Pfad einer verknüpften Datei: relative Pfade plattformneutral mit „/“, absolute unverändert.</summary>
    internal static string LinkedPath(string path)
    {
        var trimmed = path.Trim();
        var absolute = trimmed.StartsWith(@"\\", StringComparison.Ordinal) || (trimmed.Length > 2 && trimmed[1] == ':');
        if (absolute) return trimmed;
        var rel = trimmed.Replace('\\', '/');
        return rel.StartsWith("./", StringComparison.Ordinal) ? rel[2..] : rel;
    }

    private static (P.DitherMode, int) Dither(N.GraphicItem g, LabelScope scope, string at, string? itemId)
    {
        switch (g.DitheringType)
        {
            case N.DitheringType.Ordered: return (P.DitherMode.Ordered, 128);
            case N.DitheringType.Threshold: return (P.DitherMode.Threshold, Math.Clamp(g.DitheringValue, 0, 255));
            case N.DitheringType.FloydSteinberg: return (P.DitherMode.FloydSteinberg, 128);
            default:
                // „Standard (Treiber entscheidet)“: Plakette wählt je Bild (B7)
                if (g.Embedded is not null || !string.IsNullOrEmpty(g.GraphicFileName) || g.DataSourceReference is not null)
                    scope.Context.Approx("image.dither.default", at, itemId);
                return (P.DitherMode.Auto, 128);
        }
    }
}
