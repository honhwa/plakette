// SPDX-License-Identifier: MIT
using Plakette.Core.Format;
using Plakette.Core.Resources;

namespace Plakette.Core.Library;

/// <summary>
/// Pfade in einer Bibliothek: immer relativ, mit „/“, ohne „..“, ohne versteckte Teile (Name mit „.“ am Anfang, z. B. der
/// Verwaltungsordner) und ohne Zeichen, die ein Dateisystem nicht erlaubt. Vorlagen enden auf „.plakette“.
/// </summary>
public static class LibraryPaths
{
    private static readonly char[] Invalid = ['<', '>', ':', '"', '|', '?', '*', '\0'];

    /// <summary>Der bereinigte Pfad; bei einem ungültigen eine <see cref="LibraryException"/> (<see cref="LibraryErrorKind.InvalidPath"/>).</summary>
    /// <param name="relative">Pfad relativ zur Bibliothek, „\“ oder „/“.</param>
    /// <param name="template">true = Vorlage (Endung „.plakette“ wird ergänzt, wenn sie fehlt), false = Ordner.</param>
    public static string Normalize(string relative, bool template) =>
        TryNormalize(relative, template) ?? throw new LibraryException(LibraryErrorKind.InvalidPath, string.Format(System.Globalization.CultureInfo.CurrentCulture, LibraryStrings.Library_Error_InvalidPath, relative));

    /// <summary>Wie <see cref="Normalize"/>, ungültig = null. Ein leerer Ordnerpfad ist die oberste Ebene („“).</summary>
    public static string? TryNormalize(string? relative, bool template)
    {
        if (relative is null) return null;
        var text = relative.Trim().Replace('\\', '/');
        while (text.StartsWith("./", StringComparison.Ordinal)) text = text[2..];
        text = text.Trim('/');
        if (text.Length == 0) return template ? null : "";
        if (Path.IsPathRooted(text) || text.Length > 400) return null;
        var parts = text.Split('/');
        foreach (var part in parts)
        {
            var trimmed = part.Trim();
            if (trimmed.Length == 0 || trimmed != part || trimmed is "." or ".." || trimmed.StartsWith('.') || trimmed.EndsWith('.')
                || trimmed.IndexOfAny(Invalid) >= 0 || trimmed.Any(char.IsControl))
                return null;
        }
        if (template && !LabelFile.IsLabelPath(text)) text += LabelFile.Extension;
        return text;
    }

    /// <summary>Liegt ein relativer Pfad (mit „/“) in einem versteckten Ordner oder ist selbst versteckt?</summary>
    public static bool IsHidden(string relative) => relative.Split('/').Any(p => p.StartsWith('.') && p is not ("." or ".."));
}
