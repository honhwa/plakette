// SPDX-License-Identifier: MIT
using Plakette.Core.Model;

namespace Plakette.Core.Data;

/// <summary>
/// Wann ein Objekt einen Wert vom Drucker bilden lassen kann (Druckerzähler <c>^SN</c>/<c>^SF</c>, Druckeruhr
/// <c>^FC</c>, Kapitel 14 DA-223, DR-209 … DR-211): ein Text in Druckerschrift (keine Grafik, keine Box), mindestens
/// 10 Punkte hoch und breit, Vierteldrehung, der Inhalt ist fester Text, genau ein Platzhalter, fester Text (nur
/// druckbares ASCII ohne <c>^</c>, <c>~</c>, <c>\</c>). Daten-Engine
/// und ZPL-Erzeugung prüfen mit derselben Regel.
/// </summary>
public static class PrinterFieldRules
{
    /// <summary>Kleinste Höhe und Breite der Druckerschrift in Punkten (wie <c>ZplWriter.MinScalableFontDots</c>).</summary>
    private const int MinFontDots = 10;

    /// <summary>
    /// Kann <paramref name="item"/> mit dem Inhalt <paramref name="content"/> (wie im Etikett, mit Platzhaltern) einen
    /// Druckerwert zeigen? Dann stehen fester Text davor und danach (eingesetzt, mit Sonderzeichen) und der Name in den
    /// Ausgaben.
    /// </summary>
    public static bool TryMatch(LabelItem item, string? content, int dpi, out string before, out string name, out string after)
    {
        before = name = after = "";
        if (item is not TextItem text || text.Font != TextFont.Printer || text.PrintMode == PrintElementMode.AlwaysGraphic) return false;
        if (text.BoxWidthMm is not null) return false;
        if (!(Math.Abs(text.Angle % 90) < 1e-9)) return false;
        int height = Units.ToDots(Math.Clamp(text.FontHeightMm, TextItem.MinFontMm, TextItem.MaxFontMm), dpi);
        int width = text.FontWidthMm is { } fw && double.IsFinite(fw) && fw > 0 ? Units.ToDots(Math.Clamp(fw, TextItem.MinFontMm, TextItem.MaxFontMm), dpi) : height;
        if (height < MinFontDots || width < MinFontDots) return false;
        var template = Template.Parse(content);
        if (!template.IsValid || template.ReferencedNames.Count != 1) return false;
        var parts = template.Parts;
        int placeholder = -1;
        for (int i = 0; i < parts.Count; i++)
        {
            if (!parts[i].IsPlaceholder) continue;
            if (placeholder >= 0) return false;
            placeholder = i;
        }
        if (placeholder < 0) return false;
        for (int i = 0; i < parts.Count; i++)
        {
            if (i == placeholder) continue;
            var literal = SpecialCharacters.Decode(parts[i].Text);
            // Nur einfache Zeichen: Steuerzeichen und die Zeichen, die ZPL im Feld maskiert, passen nicht zur Maske von ^SF
            if (literal.Any(c => c < ' ' || c >= '~' || c is '^' or '\\')) return false;
            if (i < placeholder) before += literal;
            else after += literal;
        }
        name = parts[placeholder].Text;
        return true;
    }
}
