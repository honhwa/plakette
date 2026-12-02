// SPDX-License-Identifier: MIT
using System.Globalization;

namespace Plakette.Core.Model;

/// <summary>
/// Punktraster eines Druckkopfs (Spezifikation 0.3 §4.6): die Auflösung in dpi und die echten Punkte je Millimeter. Die
/// Köpfe der ZPL-Drucker haben ganze Punkte je mm (<see cref="Units.DotsPerMm(int)"/>: „300 dpi“ = 12 Punkte/mm), cab- und
/// Brother-Köpfe laut Datenblatt bzw. Raster-Referenz echte dpi (300 dpi = 11,81 Punkte/mm). Ohne Angabe gilt überall
/// das Raster der ZPL-Drucker (<see cref="Zebra"/>), so bleiben alle Ausgaben aus 0.2 byte-gleich; eine ganze Zahl wird
/// deshalb still zu diesem Raster.
/// </summary>
/// <param name="Dpi">Auflösung in Punkten je Zoll (Schriftmatrizen, Muster, Anzeige).</param>
/// <param name="DotsPerMm">Punkte je Millimeter für jede Umrechnung mm ↔ Punkte.</param>
public readonly record struct DotPitch(int Dpi, double DotsPerMm)
{
    /// <summary>Das Raster der ZPL-Drucker und der Sprachen aus 0.2 (<see cref="Units.DotsPerMm(int)"/>).</summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="dpi"/> ist nicht positiv.</exception>
    public static DotPitch Zebra(int dpi) => new(dpi, Units.DotsPerMm(dpi));

    /// <summary>Das genaue Raster <c>dpi / 25,4</c> (cab JScript, Brother QL).</summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="dpi"/> ist nicht positiv.</exception>
    public static DotPitch Exact(int dpi)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(dpi);
        return new(dpi, dpi / Units.MmPerInch);
    }

    /// <summary>Raster einer Auflösung nach einer Rechenregel (z. B. <c>PrinterLanguageInfo.DotsPerMm</c>); null = <see cref="Zebra"/>.</summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="dpi"/> ist nicht positiv.</exception>
    public static DotPitch Of(int dpi, Func<int, double>? dotsPerMm)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(dpi);
        return dotsPerMm is null ? Zebra(dpi) : new(dpi, dotsPerMm(dpi));
    }

    /// <summary>Eine ganze Auflösung gilt als Raster der ZPL-Drucker (Verhalten aus 0.2).</summary>
    public static implicit operator DotPitch(int dpi) => Zebra(dpi);

    /// <summary>Ist das Raster das der ZPL-Drucker (Ausgabe wie 0.2)?</summary>
    public bool IsZebra => DotsPerMm == Units.DotsPerMm(Dpi);

    /// <inheritdoc/>
    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{Dpi} dpi ({DotsPerMm:0.####}/mm)");
}
