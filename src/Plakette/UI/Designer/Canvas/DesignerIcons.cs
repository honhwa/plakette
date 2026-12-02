// SPDX-License-Identifier: MIT
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Media;

namespace Plakette.UI.Designer;

/// <summary>
/// Gezeichnete Symbole (16 × 16, Strich) für die Befehle, die die Symbolschrift nicht hat (Zwischenablage, Gruppieren,
/// Ebenen, Auge/Schloss, Werkzeugkasten). Eigene Zeichnungen, keine fremden Symbole.
/// </summary>
internal static class DesignerIcons
{
    public const string Cut = "M4,2 L11,11 M12,2 L5,11 M4.5,13.5 A2,2 0 1 1 4.5,9.5 A2,2 0 1 1 4.5,13.5 M11.5,13.5 A2,2 0 1 1 11.5,9.5 A2,2 0 1 1 11.5,13.5";
    public const string Copy = "M5,5 H13 V14 H5 Z M3,11 V2 H10";
    public const string Paste = "M4,3 H2.5 V14.5 H13.5 V3 H12 M5.5,1.5 H10.5 V4.5 H5.5 Z M5,8 H11 M5,11 H9";
    public const string FormatPainter = "M3,2 H12 V6 H3 Z M12,4 H14 V8.5 H8 V10.5 M7,10.5 H9 V14.5 H7 Z";
    public const string Group = "M1.5,1.5 H4 M12,1.5 H14.5 V4 M14.5,12 V14.5 H12 M4,14.5 H1.5 V12 M1.5,4 V1.5 M4,4 H9 V9 H4 Z M7,7 H12 V12 H7 Z";
    public const string Ungroup = "M2,2 H8 V8 H2 Z M8,8 H14 V14 H8 Z";
    public const string Front = "M2,9 H9 V14 H2 Z M5,2 H14 V10 H5 Z";
    public const string Back = "M5,2 H14 V10 H5 Z M2,9 H9 V14 H2 Z M2,9 V14 H9 V9";
    public const string Lock = "M3.5,7.5 H12.5 V14 H3.5 Z M5.5,7.5 V5 A2.5,2.5 0 0 1 10.5,5 V7.5";
    public const string Unlock = "M3.5,7.5 H12.5 V14 H3.5 Z M5.5,7.5 V5 A2.5,2.5 0 0 1 10.5,5";
    public const string Eye = "M1,8 C3,4 13,4 15,8 C13,12 3,12 1,8 Z M8,6 A2,2 0 1 1 8,10 A2,2 0 1 1 8,6";
    public const string EyeOff = "M1,8 C3,4 13,4 15,8 C13,12 3,12 1,8 Z M2,14 L14,2";
    public const string Printer = "M4,6 V2 H12 V6 M2,6 H14 V11.5 H12 M4,11.5 H2 V6 M4,9.5 H12 V14 H4 Z";
    public const string NoPrinter = "M4,6 V2 H12 V6 M2,6 H14 V11.5 H12 M4,11.5 H2 V6 M4,9.5 H12 V14 H4 Z M1,15 L15,1";
    public const string Layer = "M8,2 L15,5.5 L8,9 L1,5.5 Z M1,9 L8,12.5 L15,9";
    public const string ZoomIn = "M6.5,1.5 A5,5 0 1 1 6.5,11.5 A5,5 0 1 1 6.5,1.5 M10,10 L14.5,14.5 M4,6.5 H9 M6.5,4 V9";
    public const string ZoomOut = "M6.5,1.5 A5,5 0 1 1 6.5,11.5 A5,5 0 1 1 6.5,1.5 M10,10 L14.5,14.5 M4,6.5 H9";
    public const string FitObjects = "M1.5,5 V1.5 H5 M11,1.5 H14.5 V5 M14.5,11 V14.5 H11 M5,14.5 H1.5 V11 M5,5 H11 V11 H5 Z";
    public const string RotateView = "M13,8 A5,5 0 1 1 8,3 H12 M10,1 L12,3 L10,5";
    public const string DistributeH = "M1.5,2 V14 M14.5,2 V14 M5,5 H7 V11 H5 Z M9,5 H11 V11 H9 Z";
    public const string DistributeV = "M2,1.5 H14 M2,14.5 H14 M5,5 H11 V7 H5 Z M5,9 H11 V11 H5 Z";
    public const string AlignLeft = "M2,1 V15 M4,3 H13 V7 H4 Z M4,9 H9 V13 H4 Z";
    public const string Expanded = "M4,6 L8,10 L12,6";
    public const string Collapsed = "M6,4 L10,8 L6,12";
    public const string Guide = "M8,1 V15 M1,8 H15";

    // Werkzeugkasten
    public const string ToolText = "M3,3 H13 M8,3 V14 M6,14 H10";
    public const string ToolTextBox = "M1.5,2.5 H14.5 V13.5 H1.5 Z M4,5 H12 M4,8 H12 M4,11 H9";
    public const string ToolRichText = "M3,3 H9 M6,3 V13 M10,8 H14 M12,8 V13 M3,13 H8";
    public const string ToolArcText = "M2,12 A7,7 0 0 1 14,12 M6,6 L8,3 L10,6 M7,5 H9";
    public const string ToolBarcode = "M2,3 V13 M4,3 V13 M5.5,3 V13 M8,3 V13 M10,3 V13 M11,3 V13 M14,3 V13";
    public const string ToolImage = "M1.5,2.5 H14.5 V13.5 H1.5 Z M1.5,11 L5.5,7 L9,10.5 L11,8.5 L14.5,12 M11,5 A1,1 0 1 1 11,6.9 A1,1 0 1 1 11,5";
    public const string ToolRectangle = "M2,3.5 H14 V12.5 H2 Z";
    public const string ToolLine = "M2,14 L14,2";
    public const string ToolEllipse = "M8,3 A6,5 0 1 1 8,13 A6,5 0 1 1 8,3";
    public const string ToolInverse = "M2,3.5 H14 V12.5 H2 Z M2,3.5 L14,12.5 M5,3.5 L14,10.25 M2,6 L11,12.5";
    public const string ToolPolygon = "M8,1.5 L14.5,6.5 L12,14 H4 L1.5,6.5 Z";
    public const string ToolSymbol = "M8,1.5 L14.5,13.5 H1.5 Z M8,6 V9.5 M8,11.5 V12";
    public const string ToolTracing = "M1.5,2.5 H14.5 V13.5 H1.5 Z M4,11 L7,6 L10,9 L12,7 M4,4 H6";
    public const string ToolTable = "M1.5,2.5 H14.5 V13.5 H1.5 Z M1.5,6.5 H14.5 M1.5,10 H14.5 M6,2.5 V13.5 M10.5,2.5 V13.5";
    public const string ToolRfid = "M3,3 H13 V13 H3 Z M6,6 H10 V10 H6 Z M3,1 V3 M13,1 V3 M3,13 V15 M13,13 V15";
    public const string ToolNfc = "M4,12 C2,9 2,7 4,4 M7,11 C6,9 6,7 7,5 M10,11 C11,9 11,7 10,5 M12,12 C14,9 14,7 12,4";

    /// <summary>Ein Symbol als Pfad (Klasse <c>toolIcon</c> der Designer-Seite: Strichfarbe aus dem Theme).</summary>
    public static Avalonia.Controls.Shapes.Path Create(string data, double size = 16)
    {
        var path = new Avalonia.Controls.Shapes.Path { Data = Geometry.Parse(data), Width = size, Height = size, Stretch = Stretch.Uniform };
        path.Classes.Add("toolIcon");
        return path;
    }

    /// <summary>Ein Symbol mit Beschriftung daneben (Menüeinträge, Werkzeugkasten).</summary>
    public static Control WithLabel(string data, string label)
    {
        var panel = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 6 };
        panel.Children.Add(Create(data));
        panel.Children.Add(new TextBlock { Text = label, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center });
        return panel;
    }
}
