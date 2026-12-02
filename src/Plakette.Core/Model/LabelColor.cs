// SPDX-License-Identifier: MIT
using System.Globalization;

namespace Plakette.Core.Model;

/// <summary>Farben im Dateiformat: <c>#RRGGBB</c> oder <c>#AARRGGBB</c> (hexadezimal, Groß-/Kleinschreibung egal).</summary>
public static class LabelColor
{
    /// <summary>Liest eine Farbe als ARGB; false, wenn der Text keine Farbe ist.</summary>
    public static bool TryParse(string? text, out uint argb)
    {
        argb = 0;
        var value = text?.Trim();
        if (value is null || value.Length is not (7 or 9) || value[0] != '#') return false;
        if (!uint.TryParse(value.AsSpan(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var parsed)) return false;
        argb = value.Length == 7 ? 0xFF000000 | parsed : parsed;
        return true;
    }

    /// <summary>Ist die Farbe deckendes Schwarz (oder nicht gesetzt)? So druckt Plakette 0.1 jedes Objekt.</summary>
    public static bool IsBlackOrDefault(string? text) => text is null || (TryParse(text, out var argb) && argb == 0xFF000000);

    /// <summary>Ist die Farbe deckendes Weiß?</summary>
    public static bool IsWhite(string? text) => TryParse(text, out var argb) && argb == 0xFFFFFFFF;
}
