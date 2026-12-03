// SPDX-License-Identifier: MIT
using System.Reflection;
using Plakette.Core.Model;

namespace Plakette.Core.Printing.TestLabels;

/// <summary>
/// Das Werbliche am Testetikett: Link für den QR-Code, Kurzname und das Logo der ICT Baden GmbH. Das Logo ist eine Marke
/// der ICT Baden GmbH und fällt nicht unter die MIT-Lizenz (README, Abschnitt Lizenz; THIRD-PARTY-NOTICES.txt). Gedruckt
/// wird die einfarbige Fassung (<c>Branding/ict-baden-logo-mono.svg</c>, <c>ict-baden-zeichen-mono.svg</c>): weißes Feld
/// mit schwarzem Rand, schwarzer Schrägbalken, schwarze Wortmarke – mit fester Schwelle, ohne Rasterung.
/// </summary>
public static class TestLabelBrand
{
    /// <summary>Ziel des QR-Codes: die Seite von Plakette bei ICT Baden, mit Kennzeichen für die Statistik.</summary>
    public const string Url = "https://ict-baden.de/produkte/plakette/?utm_source=plakette-test";

    /// <summary>Die Adresse, wie sie unter dem QR-Code steht.</summary>
    public const string Domain = "ict-baden.de";

    /// <summary>Der Kurzname für kleine Formate (Produkt und Firma, nicht übersetzt).</summary>
    public const string ShortName = "Plakette · ICT Baden";

    /// <summary>Seitenverhältnis des Logos (Breite : Höhe, viewBox 360 × 200).</summary>
    public const double LogoAspect = 1.8;

    /// <summary>Die einfarbige Fassung des Logos (SVG).</summary>
    public static byte[] LogoSvg => s_logo.Value;

    /// <summary>Die einfarbige Fassung des Kurzzeichens (SVG, quadratisch).</summary>
    public static byte[] MarkSvg => s_mark.Value;

    private static readonly Lazy<byte[]> s_logo = new(() => Read("ict-baden-logo-mono.svg"));
    private static readonly Lazy<byte[]> s_mark = new(() => Read("ict-baden-zeichen-mono.svg"));

    /// <summary>Das Logo als Bild in <paramref name="widthMm"/> Breite (Höhe nach dem Seitenverhältnis).</summary>
    public static ImageItem Logo(double x, double y, double widthMm) => Image(LogoSvg, "ict-baden-logo.svg", x, y, widthMm, widthMm / LogoAspect);

    /// <summary>Das Kurzzeichen als quadratisches Bild mit der Kante <paramref name="sizeMm"/>.</summary>
    public static ImageItem Mark(double x, double y, double sizeMm) => Image(MarkSvg, "ict-baden-zeichen.svg", x, y, sizeMm, sizeMm);

    /// <summary>
    /// Ein eingebettetes SVG, proportional eingepasst und mit fester Schwelle in 1 Bit umgesetzt: saubere Kanten in jeder
    /// Auflösung, kein graues Rauschen.
    /// </summary>
    private static ImageItem Image(byte[] svg, string name, double x, double y, double width, double height) => new()
    {
        Name = "ICT Baden",
        X = Math.Round(x, 2),
        Y = Math.Round(y, 2),
        WidthMm = Math.Round(width, 2),
        HeightMm = Math.Round(height, 2),
        ImageBase64 = Convert.ToBase64String(svg),
        OriginalFileName = name,
        Fit = ImageFit.Proportional,
        DitherMode = DitherMode.Threshold,
        Threshold = 128,
    };

    private static byte[] Read(string file)
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Plakette.Core.Branding." + file)
            ?? throw new InvalidOperationException("Plakette.Core.Branding." + file);
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        return copy.ToArray();
    }
}
