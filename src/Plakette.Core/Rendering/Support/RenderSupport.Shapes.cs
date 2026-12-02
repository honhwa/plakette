// SPDX-License-Identifier: MIT
using Plakette.Core.Model;

namespace Plakette.Core.Rendering;

// Linie, Rechteck, Ellipse: was Vorschau und Druck darstellen (B4)
internal static partial class RenderSupport
{
    private static ItemSupport LineSupport => new(
        [
            "lengthMm",
            "thicknessMm",
            "style",
        ],
        Colors: true);

    private static ItemSupport RectangleSupport => new(
        [
            "widthMm",
            "heightMm",
            "thicknessMm",
            "rounding",
            "outlineStyle",
            "fillStyle",
            "fillColor",
        ],
        Colors: true);

    private static ItemSupport EllipseSupport => new(
        [
            "widthMm",
            "heightMm",
            "thicknessMm",
            "outlineStyle",
            "fillStyle",
            "fillColor",
        ],
        Colors: true);
}
