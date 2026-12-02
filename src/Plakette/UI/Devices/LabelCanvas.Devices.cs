// SPDX-License-Identifier: MIT
using System.Globalization;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Plakette.Core.Devices.Profiles;
using Plakette.Core.Printing;
using Plakette.Core.Resources;

namespace Plakette.UI.Designer;

/// <summary>
/// B17: Mehrkopf-Drucker (UI-448, UI-568, DR-457) – graue gestrichelte Linien an den Grenzen der Druckköpfe mit
/// Beschriftung „Kopf 1“, „Kopf 2“ … Die Köpfe kommen vom aktiven Drucker (Zahl und Breite, sonst die Druckbreite seiner Familie).
/// </summary>
internal sealed partial class LabelCanvas
{
    private static readonly IBrush s_headBrush = new ImmutableSolidColorBrush(Color.FromArgb(0xA0, 0x80, 0x80, 0x80));

    /// <summary>Die Grenzen der Druckköpfe in mm ab der linken Kante (leer bei einem Kopf).</summary>
    internal static IReadOnlyList<double> HeadBoundaries(PrinterDefinition? printer, double labelWidthMm)
    {
        if (printer is not { Heads: > 1 }) return [];
        double head = printer.HeadWidthMm ?? PrinterProfiles.For(printer).MaxPrintWidthMm ?? labelWidthMm / printer.Heads;
        if (!(head > 0)) return [];
        var result = new List<double>();
        for (int i = 1; i < printer.Heads && i * head < labelWidthMm; i++) result.Add(i * head);
        return result;
    }

    private void DrawHeads(DrawingContext context, Rect label)
    {
        if (_session is null) return;
        var (w, h) = LabelSizeMm;
        var boundaries = HeadBoundaries(_session.State.ActivePrinter, w);
        if (boundaries.Count == 0) return;
        var pen = new Pen(s_headBrush, 1, new DashStyle([4, 4], 0));
        var typeface = new Typeface(FontFamily.Default);
        double previous = 0;
        for (int i = 0; i <= boundaries.Count; i++)
        {
            double edge = i < boundaries.Count ? boundaries[i] : w;
            if (i < boundaries.Count)
            {
                double x = Math.Round(label.X + edge * PixelsPerMm) + 0.5;
                context.DrawLine(pen, new Point(x, label.Y), new Point(x, label.Y + h * PixelsPerMm));
            }
            var text = new FormattedText(string.Format(CultureInfo.CurrentCulture, DeviceStrings.Device_Ui_Head, i + 1), CultureInfo.CurrentCulture,
                FlowDirection.LeftToRight, typeface, 10, s_headBrush);
            context.DrawText(text, new Point(label.X + previous * PixelsPerMm + 3, label.Y + 2));
            previous = edge;
        }
    }
}
