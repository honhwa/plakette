// SPDX-License-Identifier: MIT
namespace Plakette.Tests.TestSupport;

/// <summary>
/// Golden Files mit gerastertem Text (Grafikschrift im Rasterbild der Druckersprachen, z. B. EPL2 <c>GW</c>, cab JScript,
/// Brother-Raster, ZPL im Grafikmodus): Die Punkte am Rand der Glyphen setzt die Schrift-Rasterung des Systems, die Skia
/// nutzt (Windows DirectWrite, Linux FreeType, macOS CoreText) – auch mit der eingebetteten Inter. Die Dateien sind unter
/// Windows erzeugt; unter Linux und macOS weichen einzelne Kantenpunkte ab (CI: einzelne Bits in den Rasterzeilen, bei
/// TSPL auch der umschließende Rahmen des Bilds). Deshalb wird bitgenau nur unter Windows verglichen; anderswo prüfen die
/// Tests, was nicht von der Rasterung abhängt (siehe <c>LanguageGolden.AssertMatchesTextRaster</c>), oder überspringen
/// sich (<see cref="TextRasterGoldenFactAttribute"/>). Golden Files nie unter Linux/macOS neu erzeugen. Siehe
/// <c>docs/development.md</c>, Abschnitt „Golden files“.
/// </summary>
internal static class TextRaster
{
    /// <summary>Rastert dieses System Text wie das System, unter dem die Golden Files erzeugt wurden (Windows)?</summary>
    public static bool IsReferenceSystem => OperatingSystem.IsWindows();

    /// <summary>Grund zum Überspringen auf den anderen Systemen.</summary>
    public const string SkipReason = "Golden File mit gerastertem Text: bitgenau nur unter Windows (Schrift-Rasterung des Systems, siehe docs/development.md, Golden files).";
}

/// <summary>Reiner Vergleich mit einem Golden File, dessen Rasterbild Text enthält: nur unter Windows (siehe <see cref="TextRaster"/>).</summary>
public sealed class TextRasterGoldenFactAttribute : FactAttribute
{
    public TextRasterGoldenFactAttribute()
    {
        if (!TextRaster.IsReferenceSystem) Skip = TextRaster.SkipReason;
    }
}

/// <summary>Wie <see cref="TextRasterGoldenFactAttribute"/>, für Tests mit Fällen.</summary>
public sealed class TextRasterGoldenTheoryAttribute : TheoryAttribute
{
    public TextRasterGoldenTheoryAttribute()
    {
        if (!TextRaster.IsReferenceSystem) Skip = TextRaster.SkipReason;
    }
}
