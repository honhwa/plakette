// SPDX-License-Identifier: MIT
using Plakette.Core.Model;

namespace Plakette.Core.Rendering;

// Text: was Vorschau und Druck von TextItem und TextBoxItem darstellen (B5)
internal static partial class RenderSupport
{
    /// <summary>Schrift, Stile, Abstände und Effekte der Textobjekte mit einer Schrift (B5).</summary>
    private static readonly string[] s_textBase =
    [
        "content",
        "font",
        "printerFont",
        "fontHeightMm",
        "fontWidthMm",
        "fontFamily",
        "fontScalePercent",
        "bold",
        "italic",
        "underline",
        "strikeout",
        "characterSpacingMm",
        "lineSpacingMm",
        "alignment",
        "mirror",
        "rightToLeft",
        "stacked",
        "rules",
    ];

    /// <summary>Regeln für den Inhalt, die der Text auswertet: die Inhaltsmaske (Prüfung der Zeichen und Längen: B8).</summary>
    private static readonly string[] s_textRules =
    [
        "allowed",
        "customCharacters",
        "maxLength",
        "minLength",
        "fixedLength",
        "mask",
        "maskCharacter",
    ];

    private static ItemSupport TextSupport => new(
        [
            .. s_textBase,
            "boxWidthMm",
            "maxLines",
            "autoFit",
            "autoFitMinFontMm",
            "autoFitMinScalePercent",
            // B10: Read & Print (ZplWriter.Rfid.cs)
            "readFromTag",
        ],
        CheckText,
        Colors: true);

    private static ItemSupport TextBoxSupport => new(
        [
            .. s_textBase,
            "widthMm",
            "heightMm",
            "autoFit",
            "autoFitMinFontMm",
            "autoFitMaxFontMm",
            "autoFitMinScalePercent",
            "autoFitMaxScalePercent",
            "ignoreOverflow",
            "sizeGroup",
            "contourLeft",
            "contourRight",
            "contourLeftWidthMm",
            "contourLeftHeightMm",
            "contourRightWidthMm",
            "contourRightHeightMm",
        ],
        CheckText,
        Colors: true);

    /// <summary>Teile der Regeln, die noch nicht ausgewertet werden (z. B. <c>rules.allowed</c>); null = alles dargestellt.</summary>
    private static string? CheckText(LabelItem item) =>
        item.Rules is { } rules && FirstUnsupported(rules, [], s_textRules) is { } property ? "rules." + property : null;
}
