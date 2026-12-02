// SPDX-License-Identifier: MIT
using System.Globalization;
using Plakette.Core.Model;
using Plakette.Core.Resources;
using SkiaSharp;

namespace Plakette.Core.Rendering;

/// <summary>
/// Symbol aus der <see cref="SymbolLibrary"/>, als Grafik gedruckt: das Feld 100 × 100 des Symbols proportional in den
/// Rahmen Breite × Höhe eingepasst und mittig gesetzt, in der Farbe des Objekts (hell = weiß). Ein unbekanntes Symbol ist
/// ein Fehler am Objekt.
/// </summary>
internal sealed class SymbolDrawing : ItemDrawing
{
    private readonly SymbolDefinition? _symbol;
    private readonly int _width, _height;
    private readonly string? _error, _color;

    private SymbolDrawing(SymbolDefinition? symbol, int width, int height, string? error, string? color)
    {
        _symbol = symbol;
        _width = width;
        _height = height;
        _error = error;
        _color = color;
    }

    public override int Width => _width;
    public override int Height => _height;
    public override string? Error => _error;

    public static SymbolDrawing Create(SymbolItem item, DotPitch dpi)
    {
        int width = LabelLayout.Dots(item.WidthMm, dpi), height = LabelLayout.Dots(item.HeightMm, dpi);
        var symbol = SymbolLibrary.Find(item.Library, item.SymbolId);
        string? error = symbol is null
            ? string.Format(CultureInfo.CurrentCulture, ObjectStrings.Object_Symbol_Unknown, item.SymbolId ?? "", item.Library ?? "")
            : null;
        return new SymbolDrawing(symbol, width, height, error, item.Color);
    }

    public override void Draw(SKCanvas canvas, SKColor color)
    {
        if (_symbol is null) return;
        var ink = ShapeStyles.Ink(_color, color);
        var paper = ShapeStyles.Paper(ink);
        float scale = Math.Min(_width, _height) / 100f;
        canvas.Save();
        canvas.ClipRect(new SKRect(0, 0, _width, _height));
        canvas.Translate((_width - 100 * scale) / 2, (_height - 100 * scale) / 2);
        canvas.Scale(scale);
        DrawParts(canvas, _symbol, ink, paper);
        canvas.Restore();
    }

    /// <summary>
    /// Zeichnet die Teile eines Symbols im Feld 100 × 100 (die Abbildung auf das Ziel setzt der Aufrufer): Tinte für Flächen
    /// und Striche, Papier für die Teile „Löschen“. Auch für die Vorschaubilder der Symbolbibliothek (Spezifikation 0.3 §7 C16b).
    /// </summary>
    internal static void DrawParts(SKCanvas canvas, SymbolDefinition symbol, SKColor ink, SKColor paper)
    {
        foreach (var part in symbol.Parts)
        {
            using var path = SKPath.ParseSvgPathData(part.Path);
            if (path is null) continue;
            bool stroke = part.Kind is SymbolPartKind.Stroke or SymbolPartKind.EraseStroke;
            bool erase = part.Kind is SymbolPartKind.Erase or SymbolPartKind.EraseStroke;
            if (part.Kind == SymbolPartKind.FillEvenOdd) path.FillType = SKPathFillType.EvenOdd;
            using var paint = new SKPaint
            {
                Color = erase ? paper : ink,
                IsAntialias = true,
                Style = stroke ? SKPaintStyle.Stroke : SKPaintStyle.Fill,
                StrokeWidth = part.StrokeWidth,
                StrokeCap = SKStrokeCap.Round,
                StrokeJoin = SKStrokeJoin.Round,
            };
            canvas.DrawPath(path, paint);
        }
    }
}
