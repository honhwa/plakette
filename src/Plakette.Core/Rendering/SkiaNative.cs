// SPDX-License-Identifier: MIT
using System.Globalization;
using Plakette.Core.Resources;

namespace Plakette.Core.Rendering;

/// <summary>
/// Erkennt, dass die native SkiaSharp-Bibliothek nicht lädt (z. B. Linux ohne libfontconfig1), und macht daraus eine
/// übersetzte Meldung – statt „The type initializer for 'SkiaSharp.SKData' threw an exception.“
/// </summary>
internal static class SkiaNative
{
    /// <summary>
    /// Die übersetzte Meldung, wenn <paramref name="ex"/> (oder eine innere Ausnahme) vom Laden der nativen SkiaSharp-
    /// Bibliothek kommt; sonst null. Der Hinweis auf fontconfig steht nur unter Linux darin.
    /// </summary>
    public static string? Describe(Exception ex) => Describe(ex, OperatingSystem.IsLinux());

    /// <summary>Wie <see cref="Describe(Exception)"/>, mit oder ohne den Linux-Hinweis (für Tests auf jedem System).</summary>
    internal static string? Describe(Exception ex, bool linux)
    {
        ArgumentNullException.ThrowIfNull(ex);
        bool skia = false;
        Exception? reason = null;
        for (Exception? current = ex; current is not null; current = current.InnerException)
        {
            switch (current)
            {
                case TypeInitializationException init when init.TypeName?.StartsWith("SkiaSharp.", StringComparison.Ordinal) == true:
                    skia = true;
                    break;
                case DllNotFoundException or BadImageFormatException or EntryPointNotFoundException:
                    skia |= current.Message.Contains("SkiaSharp", StringComparison.OrdinalIgnoreCase);
                    reason = current;
                    break;
            }
        }
        if (!skia) return null;
        // Der Grund des Systems (kann englisch sein) – wie bei zxing-cpp
        var detail = (reason ?? ex.InnerException ?? ex).Message.Trim();
        // Unter Linux eine eigene, ganze Meldung mit dem fontconfig-Hinweis – Satzbau und Satzzeichen legt die Übersetzung fest
        var format = linux ? DesignerStrings.Render_SkiaUnavailable_Linux : DesignerStrings.Render_SkiaUnavailable;
        return string.Format(CultureInfo.CurrentCulture, format, detail);
    }
}
