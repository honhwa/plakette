// SPDX-License-Identifier: MIT
using Plakette.Core.Data;
using Plakette.Core.Model;

namespace Plakette.Core.Format;

/// <summary>
/// Bringt ein Dokument nach dem Laden in gültige Bereiche (Spezifikation §5, Spezifikation 0.2 §5): Zahlen begrenzt, unbekannte
/// Aufzählungswerte auf den Standard, null-Listen und -Texte ersetzt, Kennungen eindeutig. Was sich nicht ohne
/// Bedeutungsänderung reparieren lässt (ein ungültiger Variablenname, ein Verweis auf eine fehlende Ebene oder ein fehlendes
/// Objekt), bleibt stehen; <see cref="Validate"/> meldet es.
/// </summary>
/// <remarks>
/// Aufgeteilt nach Bereichen: dieses Teil (Dokument, Etiketten, Seiten, Ebenen, Kennungen),
/// <c>LabelValidator.Items.cs</c> (Objekte), <c>LabelValidator.Data.cs</c> (Datenmodell), <c>LabelValidator.Rules.cs</c>
/// (Prüfregeln).
/// </remarks>
public static partial class LabelValidator
{
    /// <summary>Kleinste Größe (Länge, Breite, Höhe, Strichstärke) eines Objekts in mm.</summary>
    public const double MinSizeMm = 0.1;
    /// <summary>Größte Größe eines Objekts in mm (die längste Etikettenseite).</summary>
    public const double MaxSizeMm = LabelSetup.MaxHeightMm;
    /// <summary>Größte Balkenhöhe eines 1D-Barcodes in mm.</summary>
    public const double MaxBarcodeHeightMm = 500;
    /// <summary>Größte Verschiebung des Ursprungs (<c>^LH</c>) in mm.</summary>
    public const double MaxOffsetMm = 50;
    /// <summary>Größter Betrag der Druckkorrektur (<c>^LT</c>, <c>^LS</c>) in mm.</summary>
    public const double MaxShiftMm = 15;
    /// <summary>Größte Schwärzung (<c>~SD</c>).</summary>
    public const int MaxDarkness = 30;
    /// <summary>Kleinste Geschwindigkeit in Zoll je Sekunde.</summary>
    public const int MinSpeedIps = 1;
    /// <summary>Größte Geschwindigkeit in Zoll je Sekunde.</summary>
    public const int MaxSpeedIps = 14;
    /// <summary>Betrag, über den hinaus eine Position als unsinnig gilt (mm).</summary>
    public const double MaxPositionMm = 10_000;
    /// <summary>Größte Zahl von Etiketten nebeneinander bzw. untereinander je Seite.</summary>
    public const int MaxLayoutCount = 100;

    /// <summary>Normalisiert <paramref name="document"/> an Ort und Stelle und gibt es zurück.</summary>
    public static LabelDocument Normalize(LabelDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        // Neuere Versionen lehnt LabelFile vorher ab; Spezifikation 0.3 E1: geschrieben wird die kleinste Version, die das
        // Dokument braucht (LabelFile.RequiredVersion; beim Schreiben ohnehin neu bestimmt)
        document.FormatVersion = LabelFile.RequiredVersion(document);

        document.Labels = (document.Labels ?? []).Where(l => l is not null).ToList();
        if (document.Labels.Count == 0) document.Labels.Add(new LabelDefinition());
        UniqueIds(document.Labels, l => l.Id, (l, id) => l.Id = id, "label-");
        foreach (var label in document.Labels) NormalizeLabel(label);

        document.Forms = (document.Forms ?? []).Where(f => f is not null).ToList();
        foreach (var form in document.Forms) NormalizeForm(form);
        UniqueIds(document.Forms, f => f.Id, (f, id) => f.Id = id, "form-");
        if (string.IsNullOrWhiteSpace(document.StartFormId)) document.StartFormId = null;

        document.Assets = (document.Assets ?? []).Where(a => a is not null).ToList();
        foreach (var asset in document.Assets)
        {
            asset.Id = asset.Id?.Trim().ToLowerInvariant() ?? "";
            asset.MediaType ??= "";
            asset.Data ??= "";
        }
        document.SolutionVariables = (document.SolutionVariables ?? []).Where(v => v is not null).ToList();
        foreach (var variable in document.SolutionVariables) NormalizeVariable(variable);
        return document;
    }

    private static void NormalizeLabel(LabelDefinition label)
    {
        label.Name ??= "";
        label.Description ??= "";
        label.Author ??= "";
        label.Comments ??= "";
        label.Revision = Math.Max(0, label.Revision);
        // B11: Name der Etikettenvorlage
        if (string.IsNullOrWhiteSpace(label.StockName)) label.StockName = null;
        if (string.IsNullOrWhiteSpace(label.ScriptLanguage)) label.ScriptLanguage = null;
        label.Setup = NormalizeSetup(label.Setup ?? new LabelSetup());

        label.Variables = (label.Variables ?? []).Where(v => v is not null).ToList();
        foreach (var variable in label.Variables) NormalizeVariable(variable);
        label.Functions = (label.Functions ?? []).Where(f => f is not null).ToList();
        foreach (var function in label.Functions) NormalizeFunction(function);
        label.Databases = (label.Databases ?? []).Where(d => d is not null).ToList();
        foreach (var database in label.Databases) NormalizeDatabase(database);
        label.DatabaseLinks = (label.DatabaseLinks ?? []).Where(l => l is not null).ToList();
        foreach (var link in label.DatabaseLinks)
        {
            link.Master ??= "";
            link.MasterField ??= "";
            link.Detail ??= "";
            link.DetailField ??= "";
        }

        label.Pages = (label.Pages ?? []).Where(p => p is not null).ToList();
        if (label.Pages.Count == 0) label.Pages.Add(new LabelPage());
        UniqueIds(label.Pages, p => p.Id, (p, id) => p.Id = id, "page-");
        foreach (var page in label.Pages) NormalizePage(page);

        // Kennungen der Objekte eindeutig im ganzen Etikett (alle Seiten, auch in Gruppen und Tabellen)
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var location in ItemTree.All(label).ToList())
        {
            var item = location.Item;
            item.Id = item.Id?.Trim() ?? "";
            while (item.Id.Length == 0 || !ids.Add(item.Id)) item.Id = LabelItem.NewId();
        }
    }

    private static void NormalizePage(LabelPage page)
    {
        page.Name ??= "";
        page.Role = Defined(page.Role, PageRole.Body);
        page.Side = Defined(page.Side, PageSide.Front);
        if (page.HeightMm is { } height) page.HeightMm = double.IsFinite(height) && height > 0 ? Math.Clamp(height, MinSizeMm, LabelSetup.MaxHeightMm) : null;
        page.VerticalAlignment = Defined(page.VerticalAlignment, ContentAlignment.None);
        page.Layers = (page.Layers ?? []).Where(l => l is not null).ToList();
        foreach (var layer in page.Layers)
        {
            layer.Name ??= "";
            if (string.IsNullOrWhiteSpace(layer.Color)) layer.Color = null;
            if (layer.PrintCondition is { } condition) NormalizeCondition(condition);
        }
        UniqueIds(page.Layers, l => l.Id, (l, id) => l.Id = id, "layer-");
        page.Items = (page.Items ?? []).Where(i => i is not null).ToList();
        foreach (var item in page.Items) NormalizeItem(item, nested: false);
    }

    private static LabelSetup NormalizeSetup(LabelSetup setup)
    {
        setup.WidthMm = Clamp(setup.WidthMm, LabelSetup.MinWidthMm, LabelSetup.MaxWidthMm, 100);
        setup.HeightMm = Clamp(setup.HeightMm, LabelSetup.MinHeightMm, LabelSetup.MaxHeightMm, 50);
        setup.Dpi = NearestDpi(setup.Dpi);
        setup.Media = Defined(setup.Media, MediaType.Gap);
        if (setup.Darkness is { } darkness) setup.Darkness = Math.Clamp(darkness, 0, MaxDarkness);
        if (setup.SpeedIps is { } speed) setup.SpeedIps = Math.Clamp(speed, MinSpeedIps, MaxSpeedIps);
        setup.OffsetXMm = Clamp(setup.OffsetXMm, 0, MaxOffsetMm, 0);
        setup.OffsetYMm = Clamp(setup.OffsetYMm, 0, MaxOffsetMm, 0);
        setup.TopShiftMm = NullableClamp(setup.TopShiftMm, -MaxShiftMm, MaxShiftMm);
        setup.LeftShiftMm = NullableClamp(setup.LeftShiftMm, -MaxShiftMm, MaxShiftMm);
        if (setup.DisplayUnit is { } unit && !Enum.IsDefined(unit)) setup.DisplayUnit = null;
        if (setup.PrintMode is { } mode && !Enum.IsDefined(mode)) setup.PrintMode = null;

        var layout = setup.Layout ??= new PageLayoutSettings();
        layout.Columns = Math.Clamp(layout.Columns, 1, MaxLayoutCount);
        layout.Rows = Math.Clamp(layout.Rows, 1, MaxLayoutCount);
        layout.HorizontalGapMm = Clamp(layout.HorizontalGapMm, 0, MaxSizeMm, 0);
        layout.VerticalGapMm = Clamp(layout.VerticalGapMm, 0, MaxSizeMm, 0);
        layout.MarginLeftMm = Clamp(layout.MarginLeftMm, 0, MaxSizeMm, 0);
        layout.MarginTopMm = Clamp(layout.MarginTopMm, 0, MaxSizeMm, 0);
        layout.MarginRightMm = Clamp(layout.MarginRightMm, 0, MaxSizeMm, 0);
        layout.MarginBottomMm = Clamp(layout.MarginBottomMm, 0, MaxSizeMm, 0);
        layout.Order = Defined(layout.Order, LayoutOrder.Horizontal);
        layout.StartCorner = Defined(layout.StartCorner, LayoutCorner.TopLeft);
        layout.CornerRadiusXMm = Clamp(layout.CornerRadiusXMm, 0, setup.WidthMm / 2, 0);
        layout.CornerRadiusYMm = Clamp(layout.CornerRadiusYMm, 0, setup.HeightMm / 2, 0);

        var paper = setup.Paper ??= new PaperSettings();
        paper.Kind = Defined(paper.Kind, PaperKind.Roll);
        paper.Orientation = Defined(paper.Orientation, PaperOrientation.Portrait);
        if (string.IsNullOrWhiteSpace(paper.FormatName)) paper.FormatName = null;
        paper.WidthMm = PositiveSize(paper.WidthMm);
        paper.HeightMm = PositiveSize(paper.HeightMm);

        if (setup.VariableLength is { } length)
        {
            length.BottomGapMm = Clamp(length.BottomGapMm, 0, MaxSizeMm, 2);
            length.HeadOffsetMm = Clamp(length.HeadOffsetMm, 0, MaxSizeMm, 0);
            length.TailOffsetMm = Clamp(length.TailOffsetMm, 0, MaxSizeMm, 0);
            length.MinHeightMm = PositiveSize(length.MinHeightMm);
            length.MaxHeightMm = PositiveSize(length.MaxHeightMm);
        }
        if (setup.Cutter is { } cutter)
        {
            cutter.Mode = Defined(cutter.Mode, CutMode.EndOfJob);
            cutter.Count = Math.Max(1, cutter.Count);
            if (cutter.Condition is { } condition) NormalizeCondition(condition);
        }
        if (setup.Background is { } background)
        {
            background.ImageBase64 ??= "";
            background.AssetId = NullIfBlank(background.AssetId);
            background.Fit = Defined(background.Fit, BackgroundFit.Stretch);
            background.Rotation = ((background.Rotation % 360) + 360) % 360 / 90 * 90;
            background.DitherMode = Defined(background.DitherMode, DitherMode.FloydSteinberg);
            background.Threshold = Math.Clamp(background.Threshold, 0, 255);
            // B7: Seite der Datei ab 1, leere Farbe beim Einfärben = schwarz
            background.Page = Math.Clamp(background.Page, 1, Rendering.Images.ImageLimits.MaxPage);
            background.ImageColor = NullIfBlank(background.ImageColor);
        }
        if (setup.Printer is { } printer)
        {
            // Spezifikation 0.3 §5.1: eine unbekannte Sprache bleibt (Validate meldet sie, der Druck bricht mit
            // setup.printer.language ab) – nie still ZPL
            printer.DriverData = NullIfBlank(printer.DriverData);
            printer.Options ??= new(StringComparer.Ordinal);
        }
        // B10: weitere Druckerbindungen
        setup.AlternativePrinters = (setup.AlternativePrinters ?? []).Where(p => p is not null).ToList();
        foreach (var alternative in setup.AlternativePrinters)
        {
            // Spezifikation 0.3 §5.1: wie printer.language – unbekannt bleibt unbekannt
            alternative.DriverData = NullIfBlank(alternative.DriverData);
            alternative.Options ??= new(StringComparer.Ordinal);
        }
        if (setup.ZplBefore is { } before) before.Code ??= "";
        if (setup.ZplAfter is { } after) after.Code ??= "";

        var print = setup.Print ??= new PrintOptions();
        print.MergeGraphics = Defined(print.MergeGraphics, GraphicMerge.None);
        print.Duplex = Defined(print.Duplex, DuplexMode.None);
        if (print.Recall is { } recall)
        {
            recall.Storage = Defined(recall.Storage, PrinterStorage.Ram);
            recall.Name ??= "";
            if (recall.RecallStorage is { } recallStorage) recall.RecallStorage = Defined(recallStorage, PrinterStorage.Ram);
        }
        // B10: Kompression, Pause
        print.GraphicCompression = Defined(print.GraphicCompression, GraphicCompression.None);
        if (print.PauseEvery is { } pause) print.PauseEvery = pause < 1 ? null : Math.Min(pause, 99_999_999);
        if (print.Batch is { } batch)
        {
            batch.Mode = Defined(batch.Mode, BatchMode.WholeJob);
            batch.Count = Math.Max(1, batch.Count);
            if (batch.Condition is { } condition) NormalizeCondition(condition);
        }
        return setup;
    }

    private static void NormalizeForm(FormDefinition form)
    {
        // B16: Objekte, Ereignisse, Aktionen, Einstellungen (Standardwerte des Katalogs), Kennungen
        Forms.FormNormalizer.Normalize(form);
        foreach (var database in form.Databases) NormalizeDatabase(database);
    }

    private static void NormalizeCondition(LabelCondition condition)
    {
        condition.Left ??= "";
        condition.Right ??= "";
        condition.Operator = Defined(condition.Operator, ConditionOperator.Equal);
        if (string.IsNullOrWhiteSpace(condition.Formula)) condition.Formula = null;
    }

    /// <summary>Die nächstgelegene unterstützte Auflösung (203, 300, 600); bei Gleichstand die kleinere.</summary>
    public static int NearestDpi(int dpi) =>
        Units.SupportedDpi.OrderBy(d => Math.Abs((long)d - dpi)).ThenBy(d => d).First();

    /// <summary>
    /// Macht Kennungen eindeutig (ohne Groß-/Kleinschreibung): Leere und doppelte bekommen deterministisch
    /// <paramref name="prefix"/> plus die erste freie Nummer (z. B. „layer-2“).
    /// </summary>
    private static void UniqueIds<T>(List<T> entries, Func<T, string?> get, Action<T, string> set, string prefix)
    {
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var repair = new List<T>();
        foreach (var entry in entries)
        {
            var id = get(entry)?.Trim() ?? "";
            if (id.Length > 0 && used.Add(id)) set(entry, id);
            else repair.Add(entry);
        }
        int next = 1;
        foreach (var entry in repair)
        {
            string id;
            do id = prefix + next++.ToString(System.Globalization.CultureInfo.InvariantCulture);
            while (!used.Add(id));
            set(entry, id);
        }
    }

    private static double Size(double value, double fallback) => Clamp(value, MinSizeMm, MaxSizeMm, fallback);

    private static double? PositiveSize(double? value) =>
        value is { } v ? double.IsFinite(v) && v > 0 ? Math.Clamp(v, MinSizeMm, MaxSizeMm) : null : null;

    private static double? NullableClamp(double? value, double min, double max) =>
        value is { } v ? double.IsFinite(v) ? Math.Clamp(v, min, max) : null : null;

    /// <summary>Begrenzt auf [min, max]; NaN und Unendlich → <paramref name="fallback"/>.</summary>
    private static double Clamp(double value, double min, double max, double fallback) =>
        double.IsFinite(value) ? Math.Clamp(value, min, max) : fallback;

    private static T Defined<T>(T value, T fallback) where T : struct, Enum => Enum.IsDefined(value) ? value : fallback;

    private static T? DefinedOrNull<T>(T? value) where T : struct, Enum => value is { } v && Enum.IsDefined(v) ? v : null;

    private static string? NullIfBlank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;
}
