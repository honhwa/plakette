// SPDX-License-Identifier: MIT
using System.Globalization;
using Plakette.Core.Format;
using Plakette.Core.Model;
using Plakette.Core.Resources;

namespace Plakette.Core.Rendering;

/// <summary>
/// Was Vorschau und Druck schon darstellen. Jede Eigenschaft eines Objekts, die hier nicht als dargestellt eingetragen ist,
/// muss ihren Standardwert haben – sonst ist das ein Fehler am Objekt („wird in dieser Version noch nicht dargestellt“),
/// statt still weggelassen zu werden. Eine neue Eigenschaft im Modell ist damit von selbst „noch nicht dargestellt“, bis
/// der Baustein, der sie darstellt, sie hier einträgt.
/// </summary>
/// <remarks>
/// Aufgeteilt nach Bereichen, damit parallele Bausteine verschiedene Dateien ändern: <c>RenderSupport.Text.cs</c> (B5),
/// <c>RenderSupport.Barcode.cs</c> (B6), <c>RenderSupport.Shapes.cs</c> (B4), <c>RenderSupport.Images.cs</c> (B7). Neue
/// Objektarten trägt ihr Baustein in <see cref="Items"/> ein.
/// </remarks>
internal static partial class RenderSupport
{
    /// <summary>Was eine Objektart darstellt: Eigenschaften (JSON-Namen) und eine Prüfung der Werte.</summary>
    /// <param name="Properties">Eigenschaften, die mit jedem Wert dargestellt werden.</param>
    /// <param name="CheckValues">Prüfung von Werten, die (noch) nicht dargestellt werden; Ergebnis = JSON-Name der Eigenschaft oder null.</param>
    /// <param name="Colors">
    /// Die Objektart bildet <see cref="LabelItem.Color"/> (und ihre Füllfarben) auf Schwarz/Weiß ab
    /// (<see cref="ShapeStyles.IsLight"/>); sonst ist jede Farbe außer Schwarz „noch nicht dargestellt“.
    /// </param>
    private sealed record ItemSupport(string[] Properties, Func<LabelItem, string?>? CheckValues = null, bool Colors = false);

    /// <summary>Eigenschaften aller Objekte, die die Kette auswertet (Lage, Sichtbarkeit, Ebene) oder die nur den Designer betreffen.</summary>
    private static readonly string[] s_common =
    [
        "id",
        "name",
        "description",
        "x",
        "y",
        "angle",
        "anchor",
        "relativeX",
        "relativeY",
        "layerId",
        "visible",
        "printable",
        "locked",
        "condition",
        "keepAspectRatio",
        "printMode",
        "inverted",
        "color",
        "sampleValue",
        // Beschnitt für jede Objektart (R1-Rest): ClipDrawing bzw. CompositeDrawing, im ZPL als Grafik
        "clip",
        // B10: eigene ZPL des Felds nach ^FO (ZplWriter.Job.cs)
        "fieldZpl",
    ];

    /// <summary>
    /// Die Objektarten, die Vorschau und Druck darstellen; andere sind „noch nicht dargestellt“. Die Einträge kommen aus den
    /// Teilen je Bereich (als Eigenschaften, damit die Reihenfolge der Initialisierung über Dateien keine Rolle spielt).
    /// </summary>
    private static Dictionary<Type, ItemSupport> Items => s_items ??= new()
    {
        [typeof(TextItem)] = TextSupport,
        [typeof(TextBoxItem)] = TextBoxSupport,
        [typeof(BarcodeItem)] = BarcodeSupport,
        [typeof(LineItem)] = LineSupport,
        [typeof(RectangleItem)] = RectangleSupport,
        [typeof(EllipseItem)] = EllipseSupport,
        [typeof(ImageItem)] = ImageSupport,
        // Gruppen: die Kinder prüft die Anordnung einzeln; gedreht bzw. beschnitten als ein Bild (CompositeDrawing)
        [typeof(GroupItem)] = new([
            "widthMm",
            "heightMm",
            "items",
        ]),
        // Objektarten von B4 (RenderSupport.Objects.cs)
        [typeof(InverseItem)] = InverseSupport,
        [typeof(PolygonItem)] = PolygonSupport,
        [typeof(RichTextItem)] = RichTextSupport,
        [typeof(ArcTextItem)] = ArcTextSupport,
        [typeof(SymbolItem)] = SymbolSupport,
        [typeof(TracingImageItem)] = TracingImageSupport,
        [typeof(TableItem)] = TableSupport,
        [typeof(RfidTagItem)] = RfidSupport,
        [typeof(NfcTagItem)] = NfcSupport,
    };

    private static Dictionary<Type, ItemSupport>? s_items;

    /// <summary>Stellt die Kette die Objektart dar?</summary>
    public static bool IsSupportedType(LabelItem item) => Items.ContainsKey(item.GetType());

    /// <summary>
    /// Fehler in der Sprache der Oberfläche, wenn die Kette das Objekt nicht so darstellen kann, wie es eingestellt ist;
    /// null = es wird vollständig dargestellt. Kinder einer Gruppe prüft der Aufrufer einzeln.
    /// </summary>
    public static string? Check(LabelItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (!Items.TryGetValue(item.GetType(), out var support))
            return string.Format(CultureInfo.CurrentCulture, DesignerStrings.Render_TypeNotYetSupported, ItemKinds.DisplayName(item));
        var property = FirstUnsupported(item, s_common, support.Properties);
        // Freie Drehung zeichnen Vorschau und Druck (Grafik) für jede Objektart (B4); Farben nur, wo eingetragen
        if (property is null && !support.Colors && !LabelColor.IsBlackOrDefault(item.Color)) property = "color";
        if (property is null && item.Condition?.Formula is not null && Data.FormulaEngines.Current is null) property = "condition.formula";
        property ??= support.CheckValues?.Invoke(item);
        if (property == "symbology" && item is BarcodeItem barcode)
            return string.Format(CultureInfo.CurrentCulture, DesignerStrings.Render_SymbologyNotYetSupported, Barcodes.SymbologyNames.DisplayName(barcode.Symbology));
        return property is null ? null : Feature(property);
    }

    /// <summary>Meldung „Eigenschaft … wird noch nicht dargestellt“.</summary>
    internal static string Feature(string property) =>
        string.Format(CultureInfo.CurrentCulture, DesignerStrings.Render_PropertyNotYetSupported, property);

    /// <summary>
    /// Die erste Eigenschaft von <paramref name="value"/> (JSON-Name), die weder in <paramref name="common"/> noch in
    /// <paramref name="supported"/> steht und nicht ihren Standardwert hat; null = keine.
    /// </summary>
    internal static string? FirstUnsupported(object value, string[] common, string[] supported)
    {
        var options = LabelFile.JsonOptions;
        var info = options.GetTypeInfo(value.GetType());
        var standard = DefaultValues.DefaultOf(value.GetType());
        if (standard is null) return null;
        foreach (var property in info.Properties)
        {
            if (property.IsExtensionData || property.Get is not { } get || DefaultValues.IsIgnored(property)) continue;
            if (Array.IndexOf(common, property.Name) >= 0 || Array.IndexOf(supported, property.Name) >= 0) continue;
            if (!DefaultValues.IsDefault(get(value), get(standard), options)) return property.Name;
        }
        return null;
    }
}
