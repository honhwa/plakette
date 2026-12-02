// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Text.RegularExpressions;
using Plakette.Core.Printing;
using Plakette.Core.Resources;

namespace Plakette.Core.Devices;

/// <summary>
/// Erlaubte und gesperrte Drucker (B17, Kapitel 14 DR-037, SE-030, SE-102): Muster mit <c>*</c> und <c>?</c> (ohne
/// Groß-/Kleinschreibung) gegen den Namen des Druckers, sein Ziel (Warteschlange, Host, Pfad, Port) und – bei
/// Systemdruckern – den Treibernamen. Ein gesperrter Drucker bricht den Druck ab; ist die Liste der erlaubten nicht leer,
/// gilt nur, was darauf passt. Die Einstellungen (und Richtlinien) setzen die Listen beim Start (<see cref="Use"/>).
/// </summary>
public sealed class PrinterRestrictions
{
    private static PrinterRestrictions s_current = new([], []);

    /// <summary>Mit erlaubten und gesperrten Mustern.</summary>
    public PrinterRestrictions(IReadOnlyList<string> allowed, IReadOnlyList<string> blocked)
    {
        Allowed = Clean(allowed);
        Blocked = Clean(blocked);
    }

    /// <summary>Die geltenden Beschränkungen des Programms (Standard: keine).</summary>
    public static PrinterRestrictions Current => Volatile.Read(ref s_current);

    /// <summary>Setzt die Beschränkungen (Start, geänderte Einstellungen, Tests); null = keine.</summary>
    public static void Use(PrinterRestrictions? restrictions) => Volatile.Write(ref s_current, restrictions ?? new([], []));

    /// <summary>Muster der erlaubten Drucker; leer = alle.</summary>
    public IReadOnlyList<string> Allowed { get; }

    /// <summary>Muster der gesperrten Drucker.</summary>
    public IReadOnlyList<string> Blocked { get; }

    /// <summary>Gibt es überhaupt eine Beschränkung?</summary>
    public bool IsEmpty => Allowed.Count == 0 && Blocked.Count == 0;

    /// <summary>
    /// Warum auf <paramref name="printer"/> nicht gedruckt werden darf (übersetzt), sonst null. <paramref name="driverName"/>
    /// ist der Treiber eines Systemdruckers, falls bekannt.
    /// </summary>
    public string? Check(PrinterDefinition printer, string? driverName = null)
    {
        ArgumentNullException.ThrowIfNull(printer);
        if (IsEmpty) return null;
        string[] texts = [printer.Name ?? "", printer.Address ?? "", driverName ?? ""];
        foreach (var pattern in Blocked)
            if (texts.Any(t => t.Length > 0 && Matches(pattern, t)))
                return string.Format(CultureInfo.CurrentCulture, DeviceStrings.Device_Restriction_Blocked, printer.Name, pattern);
        if (Allowed.Count > 0 && !Allowed.Any(pattern => texts.Any(t => t.Length > 0 && Matches(pattern, t))))
            return string.Format(CultureInfo.CurrentCulture, DeviceStrings.Device_Restriction_NotAllowed, printer.Name);
        return null;
    }

    /// <summary>Passt <paramref name="text"/> auf das Muster (<c>*</c> beliebig viele, <c>?</c> ein Zeichen, sonst wörtlich)?</summary>
    public static bool Matches(string pattern, string text)
    {
        var regex = "^" + Regex.Escape(pattern.Trim()).Replace("\\*", ".*", StringComparison.Ordinal).Replace("\\?", ".", StringComparison.Ordinal) + "$";
        return Regex.IsMatch(text.Trim(), regex, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));
    }

    private static string[] Clean(IReadOnlyList<string>? patterns) =>
        (patterns ?? []).Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
}
