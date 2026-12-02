// SPDX-License-Identifier: MIT
namespace Plakette.Core.Barcodes.Symbologies;

/// <summary>Wie ein kodiertes Symbol aufgebaut ist.</summary>
internal enum SymbolShape
{
    /// <summary>Strichcode: eine Zeile Module, Höhe aus <c>heightMm</c>.</summary>
    Linear,
    /// <summary>Matrix- oder Stapelcode: Zeilen × Spalten quadratischer Module (Zeilenhöhen siehe <see cref="EncodedSymbol.RowHeights"/>).</summary>
    Matrix,
    /// <summary>Post-Barcode mit Strichen verschiedener Höhe (POSTNET, PLANET, RM4SCC, KIX).</summary>
    Postal,
    /// <summary>MaxiCode: 33 Zeilen × 30 Sechsecke um ein Zielmuster, feste Größe.</summary>
    Hexagonal,
}

/// <summary>
/// Klarschrift von EAN/UPC nach GS1: Zifferngruppen unter den Hälften (Modulbereiche relativ zum ersten Modul, negativ =
/// vor dem Symbol, über die Breite hinaus = dahinter) und die Begrenzungsstriche, die nach unten verlängert werden.
/// </summary>
/// <param name="Groups">Text je Gruppe mit Anfang (einschließlich) und Ende (ausschließlich) in Modulen.</param>
/// <param name="Guards">Modulbereiche der verlängerten Striche.</param>
/// <param name="LeftMarker">Leerraumzeichen „&lt;“ vor dem Symbol (EAN-8).</param>
/// <param name="RightMarker">Leerraumzeichen „&gt;“ hinter dem Symbol (EAN-13, EAN-8).</param>
internal sealed record EanText((string Text, int Start, int End)[] Groups, (int Start, int End)[] Guards, bool LeftMarker, bool RightMarker);

/// <summary>
/// Ein kodiertes Symbol ohne Ruhezonen: Module bzw. Striche, Klarschrift, Zusatzcode und was der Druckerbefehl braucht.
/// Gemeinsame Grundlage von Vorschau (<c>BarcodeDrawing</c>) und ZPL.
/// </summary>
internal sealed record EncodedSymbol
{
    /// <summary>Aufbau.</summary>
    public required SymbolShape Shape { get; init; }

    /// <summary>Module (true = schwarz): Strichcode 1 × n, Matrix Zeilen × Spalten, MaxiCode 33 × 30.</summary>
    public bool[,] Modules { get; init; } = new bool[0, 0];

    /// <summary>Höhe jeder Modulzeile in Modulbreiten (Matrix; PDF417 und MicroPDF417 mit ihrer Zeilenhöhe, sonst 1).</summary>
    public double RowHeight { get; init; } = 1;

    /// <summary>Aztec: kompakt (true) oder voll; Zahl der Datenschichten (0 = Rune). Für <c>^BO</c>.</summary>
    public (bool Compact, int Layers)? AztecSize { get; init; }

    /// <summary>MaxiCode: Modus 2 … 6. Für <c>^BD</c>.</summary>
    public int MaxiCodeMode { get; init; }

    /// <summary>Strichcode aus schmalen und breiten Elementen: das Verhältnis (<c>ratio</c>) gilt.</summary>
    public bool UsesRatio { get; init; }

    /// <summary>Code 39: Stellen der Zeichenzwischenräume in der Folge der Elemente (für <c>interCharacterGap</c>).</summary>
    public int[]? CharacterGaps { get; init; }

    /// <summary>Striche eines Post-Barcodes.</summary>
    public PostalBar[]? Bars { get; init; }

    /// <summary>POSTNET/PLANET: halber Strich unten statt Spuren oben/Mitte/unten.</summary>
    public bool HalfBars { get; init; }

    /// <summary>Klarschrift als eine Zeile; null = keine.</summary>
    public string? Text { get; init; }

    /// <summary>Klarschrift von EAN/UPC in Gruppen (mit verlängerten Begrenzungsstrichen); null = einfache Zeile.</summary>
    public EanText? Ean { get; init; }

    /// <summary>Module des Zusatzcodes (EAN/UPC + 2/5); null = keiner.</summary>
    public bool[]? AddOn { get; init; }

    /// <summary>Ziffern des Zusatzcodes (Klarschrift darüber).</summary>
    public string? AddOnText { get; init; }

    /// <summary>Ruhezone links und rechts in Modulen, wenn Ruhezonen eingeschaltet sind (Strichcode).</summary>
    public int QuietLeft { get; init; }

    /// <summary>Ruhezone rechts in Modulen.</summary>
    public int QuietRight { get; init; }

    /// <summary>Ruhezone rundum in Modulen (Matrix).</summary>
    public int QuietAround { get; init; }

    /// <summary>Code 128 (alle Typen auf Code-128-Basis): Start- und Datenzeichen für <c>^BC</c>.</summary>
    public int[]? Code128Symbols { get; init; }

    /// <summary>Daten für den Druckerbefehl, z. B. die Ziffern ohne Prüfziffer bei EAN; null = der Inhalt.</summary>
    public string? NativeData { get; init; }

    /// <summary>
    /// GS1-Daten in Klammerschreibweise, wenn ein 2D-Code wegen FNC1 am Anfang als GS1 kodiert wurde (QR, Data Matrix,
    /// Aztec); null = nicht.
    /// </summary>
    public string? Gs1FromFnc1 { get; init; }

    /// <summary>Zahl der Modulzeilen.</summary>
    public int Rows => Modules.GetLength(0);

    /// <summary>Zahl der Modulspalten.</summary>
    public int Columns => Modules.GetLength(1);

    /// <summary>Die erste Modulzeile (Strichcode).</summary>
    public bool[] Row
    {
        get
        {
            var row = new bool[Columns];
            for (int x = 0; x < row.Length; x++) row[x] = Modules[0, x];
            return row;
        }
    }

    /// <summary>Strichcode aus einer Modulfolge.</summary>
    public static bool[,] OneRow(bool[] modules)
    {
        var result = new bool[1, modules.Length];
        for (int x = 0; x < modules.Length; x++) result[0, x] = modules[x];
        return result;
    }
}
