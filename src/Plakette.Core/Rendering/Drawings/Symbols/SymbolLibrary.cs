// SPDX-License-Identifier: MIT
using System.Globalization;
using SkiaSharp;

namespace Plakette.Core.Rendering;

/// <summary>Art eines Teils eines Symbols.</summary>
public enum SymbolPartKind
{
    /// <summary>Fläche in der Tinte (Füllregel „non-zero“).</summary>
    Fill,
    /// <summary>Fläche in der Tinte mit Füllregel „even-odd“ (Löcher, Ringe).</summary>
    FillEvenOdd,
    /// <summary>Strich in der Tinte (runde Enden).</summary>
    Stroke,
    /// <summary>Fläche im Papier (weiß über dem Bisherigen).</summary>
    Erase,
    /// <summary>Strich im Papier.</summary>
    EraseStroke,
}

/// <summary>Ein Teil eines Symbols: SVG-Pfad in einem Feld 100 × 100 (y nach unten), bei Strichen mit Strichstärke.</summary>
/// <param name="Kind">Art des Teils.</param>
/// <param name="Path">Pfaddaten wie SVG <c>d</c>.</param>
/// <param name="StrokeWidth">Strichstärke in Einheiten des Felds (nur Striche).</param>
public sealed record SymbolPart(SymbolPartKind Kind, string Path, float StrokeWidth = 0);

/// <summary>Ein Symbol der Bibliothek.</summary>
/// <param name="Library">Kennung der Bibliothek („ghs“, „arrows“, „recycling“, „packaging“).</param>
/// <param name="Id">Kennung des Symbols in der Bibliothek (z. B. „ghs02“).</param>
/// <param name="Parts">Teile in Zeichenreihenfolge.</param>
/// <param name="License">Herkunft und Lizenz (für <c>docs/symbols.md</c>).</param>
public sealed record SymbolDefinition(string Library, string Id, IReadOnlyList<SymbolPart> Parts, string License)
{
    /// <summary>
    /// Anzeigename in der Sprache der Oberfläche (Schlüssel <c>Object_Symbol_&lt;id&gt;</c>, für die Symbole aus 0.3
    /// <c>Symbol_&lt;id&gt;</c> in <c>SymbolStrings</c>), sonst die Kennung.
    /// </summary>
    public string DisplayName => Symbols.SymbolNames.Name(this, CultureInfo.CurrentUICulture);
}

/// <summary>
/// Symbolbibliothek (E5): selbst gezeichnete Vektorsymbole, die mit Plakette unter MIT stehen. Die GHS-Piktogramme sind
/// eigene, vereinfachte Zeichnungen der Motive aus dem GHS der Vereinten Nationen (Rahmen als schwarze Raute, weil der
/// Druck einfarbig ist); Pfeile, Recycling und Verpackung sind eigene Zeichnungen allgemeiner Motive, keine Kopien
/// genormter Vorlagen. Alle Symbole liegen in einem Feld 100 × 100 und werden proportional eingepasst. Seit 0.3 kommen
/// die Symbole aus <see cref="Symbols.SymbolSet"/> dazu (Spezifikation 0.3 §7 C16b).
/// </summary>
public static class SymbolLibrary
{
    /// <summary>Bibliothek der GHS-Gefahrenpiktogramme.</summary>
    public const string Ghs = "ghs";

    /// <summary>Bibliothek der Pfeile.</summary>
    public const string Arrows = "arrows";

    /// <summary>Bibliothek Recycling.</summary>
    public const string Recycling = "recycling";

    /// <summary>Bibliothek der Verpackungssymbole (Handhabung).</summary>
    public const string Packaging = "packaging";

    private const string OwnLicense = "Eigene Zeichnung (Plakette), MIT";
    private const string GhsLicense = "Eigene vereinfachte Zeichnung des GHS-Motivs (UN GHS), MIT";

    /// <summary>Raute der GHS-Piktogramme (Ring).</summary>
    private const string Diamond = "M50,1 L99,50 L50,99 L1,50 Z M50,9 L91,50 L50,91 L9,50 Z";

    // Spezifikation 0.3 §7 C16b: die Symbole aus 0.3 (Plakette.Core.Symbols.SymbolSet) hinter denen aus 0.2
    private static readonly Lazy<IReadOnlyList<SymbolDefinition>> s_all = new(() => [.. Build(), .. Symbols.SymbolSet.Build()]);

    /// <summary>Kennungen der Bibliotheken in Anzeigereihenfolge (seit 0.3 mit den Bibliotheken aus <c>SymbolSet</c>).</summary>
    public static IReadOnlyList<string> Libraries { get; } =
    [
        Symbols.SymbolSet.Safety, Ghs, Symbols.SymbolSet.Electrical, Arrows, Packaging, Symbols.SymbolSet.Marks, Recycling,
        Symbols.SymbolSet.Tools, Symbols.SymbolSet.Building, Symbols.SymbolSet.Communication,
    ];

    /// <summary>Alle Symbole in Anzeigereihenfolge.</summary>
    public static IReadOnlyList<SymbolDefinition> All => s_all.Value;

    /// <summary>Die Symbole einer Bibliothek (ohne Beachtung der Groß-/Kleinschreibung); leer, wenn es sie nicht gibt.</summary>
    public static IReadOnlyList<SymbolDefinition> In(string? library) =>
        All.Where(s => string.Equals(s.Library, library?.Trim(), StringComparison.OrdinalIgnoreCase)).ToList();

    /// <summary>Das Symbol; null, wenn es das nicht gibt.</summary>
    public static SymbolDefinition? Find(string? library, string? id) =>
        All.FirstOrDefault(s => string.Equals(s.Library, library?.Trim(), StringComparison.OrdinalIgnoreCase)
            && string.Equals(s.Id, id?.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>Anzeigename einer Bibliothek in der Sprache der Oberfläche.</summary>
    public static string LibraryName(string library) => Symbols.SymbolNames.LibraryName(library, CultureInfo.CurrentUICulture);

    private static SymbolPart F(string path) => new(SymbolPartKind.Fill, path);
    private static SymbolPart E(string path) => new(SymbolPartKind.FillEvenOdd, path);
    private static SymbolPart S(string path, float width) => new(SymbolPartKind.Stroke, path, width);
    private static SymbolPart W(string path) => new(SymbolPartKind.Erase, path);
    private static SymbolPart WS(string path, float width) => new(SymbolPartKind.EraseStroke, path, width);

    /// <summary>Kreis als Pfad.</summary>
    private static string Circle(float cx, float cy, float r) =>
        Invariant($"M{cx - r},{cy} A{r},{r} 0 1,0 {cx + r},{cy} A{r},{r} 0 1,0 {cx - r},{cy} Z");

    private static string Invariant(FormattableString text) => FormattableString.Invariant(text);

    /// <summary>Stern mit <paramref name="points"/> Spitzen um (cx, cy).</summary>
    private static string Star(float cx, float cy, float outer, float inner, int points, float rotation = 0)
    {
        var parts = new List<string>();
        for (int i = 0; i < 2 * points; i++)
        {
            double angle = (rotation + i * 180.0 / points - 90) * Math.PI / 180;
            double r = i % 2 == 0 ? outer : inner;
            parts.Add(Invariant($"{(i == 0 ? "M" : "L")}{cx + r * Math.Cos(angle):0.###},{cy + r * Math.Sin(angle):0.###}"));
        }
        return string.Join(' ', parts) + " Z";
    }

    /// <summary>Pfad um (50, 50) um <paramref name="degrees"/> gedreht.</summary>
    private static string Rotate(string path, float degrees)
    {
        using var parsed = SKPath.ParseSvgPathData(path) ?? throw new InvalidOperationException(path);
        parsed.Transform(SKMatrix.CreateRotationDegrees(degrees, 50, 50));
        return parsed.ToSvgPathData();
    }

    /// <summary>Ein Pfeil der Recycling-Schleife entlang der Kante von <paramref name="from"/> nach <paramref name="to"/>.</summary>
    private static string RecyclingArrow(SKPoint from, SKPoint to)
    {
        float dx = to.X - from.X, dy = to.Y - from.Y;
        float length = MathF.Sqrt(dx * dx + dy * dy);
        float ux = dx / length, uy = dy / length, nx = -uy, ny = ux;
        SKPoint At(float t, float side) => new(from.X + dx * t + nx * side, from.Y + dy * t + ny * side);
        const float half = 5, head = 11;
        var points = new[]
        {
            At(0.14f, -half), At(0.66f, -half), At(0.66f, -head), At(0.86f, 0), At(0.66f, head), At(0.66f, half), At(0.14f, half),
        };
        return string.Join(' ', points.Select((p, i) => Invariant($"{(i == 0 ? "M" : "L")}{p.X:0.###},{p.Y:0.###}"))) + " Z";
    }

    private static List<SymbolDefinition> Build()
    {
        const string arrowUp = "M50,8 L84,46 L62,46 L62,92 L38,92 L38,46 L16,46 Z";
        const string arrowUpDown = "M50,6 L78,34 L60,34 L60,66 L78,66 L50,94 L22,66 L40,66 L40,34 L22,34 Z";
        var a = new SKPoint(50, 14);
        var b = new SKPoint(88, 80);
        var c = new SKPoint(12, 80);
        return
        [
            // GHS01 Explodierende Bombe
            new(Ghs, "ghs01", [
                E(Diamond),
                F(Circle(42, 60, 10)),
                F("M48,50 L52,46 L55,49 L51,53 Z"),
                F(Star(60, 38, 13, 5, 8, 10)),
                F("M33,40 L38,36 L40,39 L35,43 Z"),
                F("M68,56 L74,58 L73,61 L67,59 Z"),
            ], GhsLicense),
            // GHS02 Flamme
            new(Ghs, "ghs02", [
                E(Diamond),
                F("M50,22 C58,34 66,42 64,56 C63,64 57,70 50,70 C42,70 36,64 36,56 C36,49 40,44 43,39 C44,46 46,49 49,50 C47,41 46,31 50,22 Z"),
                F("M36,72 L64,72 L64,76 L36,76 Z"),
            ], GhsLicense),
            // GHS03 Flamme über Kreis
            new(Ghs, "ghs03", [
                E(Diamond),
                E(Circle(50, 58, 10) + " " + Circle(50, 58, 6)),
                F("M50,22 C56,30 61,36 60,44 C59,49 55,51 50,51 C45,51 41,49 40,44 C40,40 43,36 45,33 C46,38 48,40 50,41 C48,34 47,28 50,22 Z"),
                F("M37,72 L63,72 L63,76 L37,76 Z"),
            ], GhsLicense),
            // GHS04 Gasflasche
            new(Ghs, "ghs04", [
                E(Diamond),
                F("M30,46 L64,46 C69,46 72,50 72,55 C72,60 69,64 64,64 L30,64 C28,64 27,63 27,61 L27,49 C27,47 28,46 30,46 Z"),
                F("M72,52 L77,52 L77,58 L72,58 Z"),
                F("M77,50 L80,50 L80,60 L77,60 Z"),
            ], GhsLicense),
            // GHS05 Ätzwirkung (Reagenzgläser, Tropfen, Oberfläche, Hand)
            new(Ghs, "ghs05", [
                E(Diamond),
                F("M31,27 L38,23 L47,38 L40,42 Z"),
                F("M53,38 L62,23 L69,27 L60,42 Z"),
                F(Circle(42, 49, 2.5f)),
                F(Circle(58, 49, 2.5f)),
                F("M28,62 L46,62 L46,69 L41,66 L37,70 L33,67 L28,69 Z"),
                F("M54,60 L72,60 L72,64 L66,64 L66,70 L54,70 Z"),
            ], GhsLicense),
            // GHS06 Totenkopf mit gekreuzten Knochen
            new(Ghs, "ghs06", [
                E(Diamond),
                E(Circle(50, 40, 13) + " " + Circle(45, 40, 3.5f) + " " + Circle(55, 40, 3.5f)),
                F("M43,50 L57,50 L57,57 L43,57 Z"),
                W("M48.5,47 L51.5,47 L50,44 Z"),
                S("M37,61 L63,73 M37,73 L63,61", 5),
                F(Circle(36, 60, 3)),
                F(Circle(64, 60, 3)),
                F(Circle(36, 74, 3)),
                F(Circle(64, 74, 3)),
            ], GhsLicense),
            // GHS07 Ausrufezeichen
            new(Ghs, "ghs07", [
                E(Diamond),
                F("M46,26 L54,26 L52.5,60 L47.5,60 Z"),
                F(Circle(50, 69, 4.5f)),
            ], GhsLicense),
            // GHS08 Gesundheitsgefahr
            new(Ghs, "ghs08", [
                E(Diamond),
                F(Circle(46, 31, 7)),
                F("M31,70 L31,56 C31,46 39,42 46,42 C53,42 61,46 61,56 L61,70 Z"),
                W(Star(46, 56, 8, 3.5f, 8)),
            ], GhsLicense),
            // GHS09 Umwelt (toter Baum, toter Fisch)
            new(Ghs, "ghs09", [
                E(Diamond),
                F("M40,28 L43,28 L44,58 L39,58 Z"),
                S("M41.5,40 L33,32 M41.5,46 L52,37 M41.5,35 L47,27", 2.5f),
                S("M30,58 L70,58", 2.5f),
                F("M48,66 C51,62 60,62 63,66 C60,70 51,70 48,66 Z"),
                F("M62,66 L68,62.5 L68,69.5 Z"),
            ], GhsLicense),

            // Pfeile
            new(Arrows, "arrow-up", [F(arrowUp)], OwnLicense),
            new(Arrows, "arrow-right", [F(Rotate(arrowUp, 90))], OwnLicense),
            new(Arrows, "arrow-down", [F(Rotate(arrowUp, 180))], OwnLicense),
            new(Arrows, "arrow-left", [F(Rotate(arrowUp, 270))], OwnLicense),
            new(Arrows, "arrow-up-down", [F(arrowUpDown)], OwnLicense),
            new(Arrows, "arrow-left-right", [F(Rotate(arrowUpDown, 90))], OwnLicense),

            // Recycling: drei Pfeile in einer Schleife
            new(Recycling, "recycling", [F(RecyclingArrow(a, b)), F(RecyclingArrow(b, c)), F(RecyclingArrow(c, a))], OwnLicense),

            // Verpackung: zerbrechlich, oben, trocken halten
            new(Packaging, "fragile", [
                F("M30,10 L70,10 L66,40 C64,50 57,54 54,55 L54,80 L66,84 L66,90 L34,90 L34,84 L46,80 L46,55 C43,54 36,50 34,40 Z"),
                WS("M51,12 L45,24 L54,30 L48,44", 3),
            ], OwnLicense),
            new(Packaging, "this-way-up", [
                F("M30,12 L45,32 L35,32 L35,72 L25,72 L25,32 L15,32 Z"),
                F("M70,12 L85,32 L75,32 L75,72 L65,72 L65,32 L55,32 Z"),
                F("M12,80 L88,80 L88,88 L12,88 Z"),
            ], OwnLicense),
            new(Packaging, "keep-dry", [
                F("M14,48 C14,28 30,16 50,16 C70,16 86,28 86,48 C80,44 74,44 68,48 C62,44 56,44 50,48 C44,44 38,44 32,48 C26,44 20,44 14,48 Z"),
                S("M50,47 L50,80 C50,88 40,88 40,80", 4),
                F("M24,2 C26,6 27,8 24,10 C21,8 22,6 24,2 Z"),
                F("M50,0 C52,4 53,6 50,8 C47,6 48,4 50,0 Z"),
                F("M76,2 C78,6 79,8 76,10 C73,8 74,6 76,2 Z"),
            ], OwnLicense),
        ];
    }
}
