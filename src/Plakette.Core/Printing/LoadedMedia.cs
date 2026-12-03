// SPDX-License-Identifier: MIT
using System.Globalization;
using Plakette.Core.Model;
using Plakette.Core.Resources;

namespace Plakette.Core.Printing;

/// <summary>Druckverfahren des geladenen Materials.</summary>
public enum PrintMethod
{
    /// <summary>Thermodirekt (wärmeempfindliches Material, kein Farbband).</summary>
    DirectThermal,
    /// <summary>Thermotransfer (mit Farbband).</summary>
    ThermalTransfer,
}

/// <summary>Woher die Angabe zur geladenen Rolle stammt.</summary>
public enum LoadedMediaSource
{
    /// <summary>Vom Benutzer eingetragen (auf der Druckerkarte oder im Gespräch mit dem KI-Assistenten).</summary>
    User,
    /// <summary>Vom Drucker gemeldet und vom Benutzer übernommen.</summary>
    Printer,
}

/// <summary>
/// Die Rolle bzw. das Band, das gerade im Drucker liegt (Einrichtung durch die KI): Breite, Länge je Etikett, Art (Lücke,
/// Marke, endlos), Druckverfahren und eine freie Bezeichnung. Plakette merkt sie je Drucker, weil viele Drucker ihr Material
/// nicht melden; der KI-Assistent und neue Etiketten richten sich danach. Alle Angaben sind optional.
/// </summary>
public sealed record LoadedMedia
{
    /// <summary>Kleinste Breite bzw. Länge in mm (schmalstes P-touch-Band 3,5 mm).</summary>
    public const double MinMm = 3;

    /// <summary>Größte Breite bzw. Länge in mm.</summary>
    public const double MaxMm = 2000;

    /// <summary>Längste Bezeichnung in Zeichen.</summary>
    public const int MaxNameLength = 80;

    /// <summary>Breite des Materials in mm; null = unbekannt.</summary>
    public double? WidthMm { get; init; }

    /// <summary>Länge eines Etiketts in mm (bei Endlosmaterial ohne Bedeutung); null = unbekannt bzw. endlos.</summary>
    public double? LengthMm { get; init; }

    /// <summary>Art des Materials (Lücke, endlos, Schwarzmarke); null = unbekannt.</summary>
    public MediaType? Media { get; init; }

    /// <summary>Druckverfahren; null = unbekannt bzw. ohne Bedeutung (Bänder).</summary>
    public PrintMethod? Method { get; init; }

    /// <summary>Freie Bezeichnung, z. B. „DK-22205“ oder „TZe-251“; null = keine.</summary>
    public string? Name { get; init; }

    /// <summary>Woher die Angabe stammt.</summary>
    public LoadedMediaSource Source { get; init; } = LoadedMediaSource.User;

    /// <summary>Ist gar nichts bekannt?</summary>
    public bool IsEmpty => WidthMm is null && LengthMm is null && Media is null && Method is null && Name is null;

    /// <summary>
    /// Bereinigt eine Angabe aus den Einstellungen: Maße nur endlich und zwischen <see cref="MinMm"/> und <see cref="MaxMm"/>
    /// (auf 0,1 mm gerundet), unbekannte Aufzählungswerte weg, die Bezeichnung ohne Steuerzeichen und höchstens
    /// <see cref="MaxNameLength"/> Zeichen, bei Endlosmaterial keine Länge. Bleibt nichts übrig: null.
    /// </summary>
    public static LoadedMedia? Normalize(LoadedMedia? media)
    {
        if (media is null) return null;
        var kind = media.Media is { } m && Enum.IsDefined(m) ? m : (MediaType?)null;
        var result = media with
        {
            WidthMm = Size(media.WidthMm),
            LengthMm = kind == MediaType.Continuous ? null : Size(media.LengthMm),
            Media = kind,
            Method = media.Method is { } p && Enum.IsDefined(p) ? p : null,
            Name = CleanName(media.Name),
            Source = Enum.IsDefined(media.Source) ? media.Source : LoadedMediaSource.User,
        };
        return result.IsEmpty ? null : result;
    }

    /// <summary>Ein Maß in mm, wenn es gültig ist (auf 0,1 mm gerundet); sonst null.</summary>
    public static double? Size(double? mm) =>
        mm is { } v && double.IsFinite(v) && v >= MinMm && v <= MaxMm ? Math.Round(v, 1, MidpointRounding.AwayFromZero) : null;

    /// <summary>Die Bezeichnung ohne Steuerzeichen und Leerraum am Rand, höchstens <see cref="MaxNameLength"/> Zeichen; null = leer.</summary>
    public static string? CleanName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        var text = new string([.. name.Select(c => char.IsControl(c) ? ' ' : c)]).Trim();
        if (text.Length > MaxNameLength) text = text[..MaxNameLength].TrimEnd();
        if (text.Length > 0 && char.IsHighSurrogate(text[^1])) text = text[..^1];
        return text.Length == 0 ? null : text;
    }

    /// <summary>
    /// Die Angabe in einer Zeile in der Sprache der Oberfläche, z. B. „62 mm endlos · Thermodirekt · DK-22205“ oder
    /// „100 × 50 mm, Einzeletiketten mit Lücke“.
    /// </summary>
    public string Describe()
    {
        var parts = new List<string>();
        string Mm(double v) => v.ToString("0.#", CultureInfo.CurrentCulture);
        if (Media == MediaType.Continuous)
            parts.Add(WidthMm is { } w ? string.Format(CultureInfo.CurrentCulture, DeviceStrings.Device_Media_ContinuousWidth, Mm(w)) : MediaName(MediaType.Continuous));
        else
        {
            string? size = (WidthMm, LengthMm) switch
            {
                ({ } w, { } l) => string.Format(CultureInfo.CurrentCulture, DeviceStrings.Device_Media_Size, Mm(w), Mm(l)),
                ({ } w, null) => string.Format(CultureInfo.CurrentCulture, DeviceStrings.Device_Media_Width, Mm(w)),
                (null, { } l) => string.Format(CultureInfo.CurrentCulture, DeviceStrings.Device_Media_Length, Mm(l)),
                _ => null,
            };
            if (size is not null) parts.Add(size);
            if (Media is { } kind) parts.Add(MediaName(kind));
        }
        if (Method is { } method) parts.Add(MethodName(method));
        if (Name is { } name) parts.Add(name);
        return parts.Count == 0 ? DeviceStrings.Device_Media_None : string.Join(" · ", parts);
    }

    /// <summary>Art des Materials als Text (Texte des Designers).</summary>
    public static string MediaName(MediaType media) => media switch
    {
        MediaType.Continuous => DesignerStrings.Designer_Media_Continuous,
        MediaType.BlackMark => DesignerStrings.Designer_Media_BlackMark,
        _ => DesignerStrings.Designer_Media_Gap,
    };

    /// <summary>Druckverfahren als Text.</summary>
    public static string MethodName(PrintMethod method) => method == PrintMethod.ThermalTransfer
        ? DeviceStrings.Device_Media_ThermalTransfer
        : DeviceStrings.Device_Media_DirectThermal;

    /// <summary>Kurzname der Art für Schnittstellen (<c>gap</c>, <c>continuous</c>, <c>blackMark</c>).</summary>
    public static string MediaKey(MediaType media) => media switch
    {
        MediaType.Continuous => "continuous",
        MediaType.BlackMark => "blackMark",
        _ => "gap",
    };

    /// <summary>Kurzname des Verfahrens für Schnittstellen (<c>directThermal</c>, <c>thermalTransfer</c>).</summary>
    public static string MethodKey(PrintMethod method) => method == PrintMethod.ThermalTransfer ? "thermalTransfer" : "directThermal";
}
