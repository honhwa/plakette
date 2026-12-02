// SPDX-License-Identifier: MIT
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Path = Avalonia.Controls.Shapes.Path;
using Plakette.Core.Devices;
using Plakette.Core.Printing;

namespace Plakette.UI.PrinterUx;

/// <summary>
/// Ein eigenes Symbol auf einem 24×24-Raster (Pfadsyntax): <paramref name="Outline"/> ist der Umriss in der Farbe des Textes,
/// <paramref name="Accent"/> das Material (Etikett, Band, Papier, Kabel …) in der Akzentfarbe, leicht gefüllt.
/// </summary>
/// <param name="Outline">Umriss (Strich 1,5, runde Enden).</param>
/// <param name="Accent">Material in der Akzentfarbe; null = keins.</param>
internal readonly record struct IconData(string Outline, string? Accent = null);

/// <summary>
/// Eigene Symbole (Spezifikation 0.3 §7 C15 und C16c): selbst gezeichnete Umrisse auf einem 24×24-Raster im Stil der
/// Fluent-Umrisssymbole der Symbolschrift (Strich 1,5, runde Enden) – keine Logos, keine Bilder aus Herstellersoftware. Je
/// Druckerart ein unterscheidbares Gerät (Industrie, Desktop, Rolle, Band, Mobil, Büro), dazu Druckergruppe, Anschlüsse
/// (USB/Warteschlange, Netzwerk, Datei, Seriell) und Materialien (Trägerband, Rolle, laminiertes Band, Bögen). Das Material
/// steht als zweite Ebene in der Akzentfarbe, damit die Geräte auch klein unterscheidbar bleiben. Die Symbolschrift enthält
/// nur die Zeichen aus Lupe, deshalb ist alles als Geometrie gezeichnet.
/// </summary>
internal static class DeviceIcons
{
    /// <summary>Ressource der Umrisse (Text des Themas).</summary>
    internal const string TextBrush = "TextFillColorPrimaryBrush";

    /// <summary>Ressource des Materials (Akzent des Themas).</summary>
    internal const string AccentBrush = "AccentTextFillColorPrimaryBrush";

    /// <summary>Deckkraft der Füllung des Materials.</summary>
    private const double AccentFillOpacity = 0.22;

    /// <summary>Das Symbol einer Druckerart.</summary>
    internal static IconData For(DeviceType type) => type switch
    {
        // Großes, kantiges Gehäuse: Sichtfenster mit Rolle, Bedienfeld mit Anzeige und Tasten, Etikett aus dem Schlitz
        DeviceType.Industrial => new(
            "M3.5 2.5 H20.5 A1.5 1.5 0 0 1 22 4 V14.5 A1.5 1.5 0 0 1 20.5 16 H3.5 A1.5 1.5 0 0 1 2 14.5 V4 A1.5 1.5 0 0 1 3.5 2.5 Z "
            + "M15.5 2.5 V16 M17.5 5.5 H20 V8 H17.5 Z M17.75 11 H17.76 M19.75 11 H19.76 "
            + "M5 8.75 A3.25 3.25 0 1 0 11.5 8.75 A3.25 3.25 0 1 0 5 8.75 Z M8.25 8.75 H8.26 M4.5 13.75 H12.5",
            "M5.5 16 V21.5 H11.5 V16 M7 18.75 H10"),
        // Kleines Gerät mit gewölbtem Klappdeckel, Fuge und Anzeigelicht, Etikett vorne
        DeviceType.Desktop => new(
            "M7.5 6 H16.5 A5 5 0 0 1 21.5 11 V15 A1.5 1.5 0 0 1 20 16.5 H4 A1.5 1.5 0 0 1 2.5 15 V11 A5 5 0 0 1 7.5 6 Z "
            + "M2.75 11.5 H21.25 M17.75 14 H18.75",
            "M7 16.5 V21.5 H14 V16.5 M8.75 19 H12.25"),
        // Rolle mit Kern oben auf einem flachen Gehäuse, Endlosband mit Schnittlinie
        DeviceType.LabelRoll => new(
            "M8.25 6.25 A3.75 3.75 0 1 0 15.75 6.25 A3.75 3.75 0 1 0 8.25 6.25 Z M10.9 6.25 A1.1 1.1 0 1 0 13.1 6.25 A1.1 1.1 0 1 0 10.9 6.25 Z "
            + "M4.5 10 H19.5 A1.5 1.5 0 0 1 21 11.5 V14.5 A1.5 1.5 0 0 1 19.5 16 H4.5 A1.5 1.5 0 0 1 3 14.5 V11.5 A1.5 1.5 0 0 1 4.5 10 Z M7 13 H17",
            "M7 16 V21.5 H17 V16 M7 18.75 H8.5 M10 18.75 H11.5 M12.5 18.75 H14 M15.5 18.75 H17"),
        // Kompaktes Gerät mit Kassette (zwei Spulen), seitlich herauskommendes Band mit Schrift
        DeviceType.TapeLabeler => new(
            "M4 5.5 H13.5 A1.5 1.5 0 0 1 15 7 V17 A1.5 1.5 0 0 1 13.5 18.5 H4 A1.5 1.5 0 0 1 2.5 17 V7 A1.5 1.5 0 0 1 4 5.5 Z "
            + "M5 8.5 H12.5 V15.5 H5 Z M7.25 12 m-1 0 a1 1 0 1 0 2 0 a1 1 0 1 0 -2 0 M10.25 12 m-1 0 a1 1 0 1 0 2 0 a1 1 0 1 0 -2 0",
            "M15 10 H21.5 V14 H15 M16.75 12 H19.75"),
        // Handgerät hochkant mit Tasten, Beleg mit Abrisskante oben
        DeviceType.Mobile => new(
            "M6.5 8 H17.5 A2 2 0 0 1 19.5 10 V19.5 A2 2 0 0 1 17.5 21.5 H6.5 A2 2 0 0 1 4.5 19.5 V10 A2 2 0 0 1 6.5 8 Z "
            + "M7.5 11 H16.5 V14.5 H7.5 Z M8.5 18 H8.51 M12 18 H12.01 M15.5 18 H15.51",
            "M8 8 V3.5 L9.6 2.5 L11.2 3.5 L12.8 2.5 L14.4 3.5 L16 2.5 V8 M10 5.5 H14"),
        // Bürodrucker: Papier hinten, breites Gehäuse, Ausgabeblatt vorne
        _ => new(
            "M5 8 H19 A2 2 0 0 1 21 10 V15 A2 2 0 0 1 19 17 H17 M7 17 H5 A2 2 0 0 1 3 15 V10 A2 2 0 0 1 5 8 Z M16.5 10.75 H17.5",
            "M7 8 V2.5 H17 V8 M7 13.5 H17 V21.5 H7 Z M9.5 16.25 H14.5 M9.5 18.75 H13"),
    };

    /// <summary>Druckergruppe: zwei Drucker hintereinander.</summary>
    internal static IconData Group { get; } = new(
        "M7.5 7.5 V5.5 A1.5 1.5 0 0 1 9 4 H19.5 A1.5 1.5 0 0 1 21 5.5 V12 A1.5 1.5 0 0 1 19.5 13.5 H18 "
        + "M4.5 9 H15 A1.5 1.5 0 0 1 16.5 10.5 V16.5 A1.5 1.5 0 0 1 15 18 H4.5 A1.5 1.5 0 0 1 3 16.5 V10.5 A1.5 1.5 0 0 1 4.5 9 Z M13.25 11.5 H14.25",
        "M6 15 H13.5 V21.5 H6 Z M8 18.25 H11.5");

    /// <summary>Ein Anschluss (genau ein Wert von <see cref="ConnectionKinds"/>).</summary>
    internal static IconData For(ConnectionKinds connection) => connection switch
    {
        // Netzwerk: drei verbundene Knoten
        ConnectionKinds.Network => new(
            "M9.5 2.5 H14.5 A1 1 0 0 1 15.5 3.5 V7 A1 1 0 0 1 14.5 8 H9.5 A1 1 0 0 1 8.5 7 V3.5 A1 1 0 0 1 9.5 2.5 Z "
            + "M3.5 16 H8.5 A1 1 0 0 1 9.5 17 V20.5 A1 1 0 0 1 8.5 21.5 H3.5 A1 1 0 0 1 2.5 20.5 V17 A1 1 0 0 1 3.5 16 Z "
            + "M15.5 16 H20.5 A1 1 0 0 1 21.5 17 V20.5 A1 1 0 0 1 20.5 21.5 H15.5 A1 1 0 0 1 14.5 20.5 V17 A1 1 0 0 1 15.5 16 Z",
            "M12 8 V12 M6 16 V12 H18 V16"),
        // Datei: Blatt mit Eselsohr und Zeilen
        ConnectionKinds.File => new(
            "M6.5 2.5 H14 L19.5 8 V20 A1.5 1.5 0 0 1 18 21.5 H6.5 A1.5 1.5 0 0 1 5 20 V4 A1.5 1.5 0 0 1 6.5 2.5 Z M14 2.5 V8 H19.5",
            "M8 12.5 H16.5 M8 15.5 H16.5 M8 18.5 H12.5"),
        // Seriell: Stecker mit neun Stiften (zwei Reihen) und Kabel
        ConnectionKinds.Serial => new(
            "M3 6.5 H21 A1 1 0 0 1 21.95 7.8 L19.8 14.8 A1 1 0 0 1 18.85 15.5 H5.15 A1 1 0 0 1 4.2 14.8 L2.05 7.8 A1 1 0 0 1 3 6.5 Z",
            "M6.5 9.5 H6.51 M9.25 9.5 H9.26 M12 9.5 H12.01 M14.75 9.5 H14.76 M17.5 9.5 H17.51 "
            + "M7.9 12.5 H7.91 M10.6 12.5 H10.61 M13.4 12.5 H13.41 M16.1 12.5 H16.11 M12 15.5 V21.5"),
        // USB bzw. Warteschlange des Systems: Stecker mit Kontaktplatte und Kabel
        _ => new(
            "M8 11 H16 A1 1 0 0 1 17 12 V16 A1 1 0 0 1 16 17 H8 A1 1 0 0 1 7 16 V12 A1 1 0 0 1 8 11 Z M9 11 V3 H15 V11",
            "M10.75 5.5 H11.25 M12.75 5.5 H13.25 M12 17 V21.5"),
    };

    /// <summary>Ein Material.</summary>
    internal static IconData For(MediaKind media) => media switch
    {
        // Endlosrolle mit abgewickeltem Streifen und Stanzung
        MediaKind.RollMedia => new(
            "M3 9 A6 6 0 1 0 15 9 A6 6 0 1 0 3 9 Z M7 9 A2 2 0 1 0 11 9 A2 2 0 1 0 7 9 Z",
            "M9 15 H21.5 V19.5 H9 M15.5 15 V19.5"),
        // Laminiertes Band mit Schrift und abgelöster Ecke des Trägers
        MediaKind.LaminatedTape => new(
            "M2.5 8 H21.5 V14 L18 16 H2.5 Z M21.5 14 V16 H18",
            "M5.5 10.5 V13.5 M5.5 12 H8 M8 10.5 V13.5 M10.5 12 H17"),
        // Bogen mit Etiketten in zwei Spalten
        MediaKind.Paper => new(
            "M6 2.5 H18 A1.5 1.5 0 0 1 19.5 4 V20 A1.5 1.5 0 0 1 18 21.5 H6 A1.5 1.5 0 0 1 4.5 20 V4 A1.5 1.5 0 0 1 6 2.5 Z",
            "M7 5.5 H11 V9.5 H7 Z M13 5.5 H17 V9.5 H13 Z M7 11.5 H11 V15.5 H7 Z M13 11.5 H17 V15.5 H13 Z M7 17.5 H11 V19 H7 Z M13 17.5 H17 V19 H13 Z"),
        // Trägerband mit zwei Etiketten mit runden Ecken
        _ => new(
            "M6 2.5 V21.5 M18 2.5 V21.5",
            "M8.5 4.5 H15.5 A1 1 0 0 1 16.5 5.5 V10 A1 1 0 0 1 15.5 11 H8.5 A1 1 0 0 1 7.5 10 V5.5 A1 1 0 0 1 8.5 4.5 Z "
            + "M8.5 13 H15.5 A1 1 0 0 1 16.5 14 V18.5 A1 1 0 0 1 15.5 19.5 H8.5 A1 1 0 0 1 7.5 18.5 V14 A1 1 0 0 1 8.5 13 Z"),
    };

    /// <summary>Der Anschluss eines eingerichteten Druckers; <see cref="ConnectionKinds.None"/> bei einer Druckergruppe.</summary>
    internal static ConnectionKinds ConnectionOf(PrinterKind kind) => kind switch
    {
        PrinterKind.System => ConnectionKinds.SystemQueue,
        PrinterKind.Network => ConnectionKinds.Network,
        PrinterKind.File => ConnectionKinds.File,
        PrinterKind.Serial => ConnectionKinds.Serial,
        _ => ConnectionKinds.None,
    };

    /// <summary>Ein leeres Etikett mit Zeilen (allgemeines Etikett ohne Drucker), 24×24.</summary>
    internal static IconData GenericLabel { get; } = new(
        "M6 4.5 H18 A2 2 0 0 1 20 6.5 V17.5 A2 2 0 0 1 18 19.5 H6 A2 2 0 0 1 4 17.5 V6.5 A2 2 0 0 1 6 4.5 Z",
        "M7.5 9 H16.5 M7.5 12 H14 M7.5 15 H11.5");

    /// <summary>Pfeilspitze nach links (Zurück), 24×24.</summary>
    internal const string BackData = "M14.5 6 L8.5 12 L14.5 18";

    /// <summary>Pfeilspitze nach rechts (Weiter), 24×24.</summary>
    internal const string ForwardData = "M9.5 6 L15.5 12 L9.5 18";

    /// <summary>Alle Symbole mit Namen (Tests: jedes Symbol lässt sich lesen und bleibt im Raster).</summary>
    internal static IEnumerable<(string Name, IconData Icon)> All()
    {
        foreach (var type in Enum.GetValues<DeviceType>()) yield return ("type:" + type, For(type));
        yield return ("group", Group);
        foreach (var connection in Connections) yield return ("connection:" + connection, For(connection));
        foreach (var media in Enum.GetValues<MediaKind>()) yield return ("media:" + media, For(media));
        yield return ("label", GenericLabel);
    }

    /// <summary>Die einzelnen Anschlüsse in der Reihenfolge der Anzeige.</summary>
    internal static IReadOnlyList<ConnectionKinds> Connections { get; } =
        [ConnectionKinds.SystemQueue, ConnectionKinds.Network, ConnectionKinds.File, ConnectionKinds.Serial];

    /// <summary>Ein Umriss aus Pfaddaten (24×24) als Element, gezeichnet in <paramref name="brushKey"/>.</summary>
    public static Control Outline(string data, double size, string brushKey = TextBrush, double stroke = 1.5) =>
        Create(new IconData(data), size, brushKey, brushKey, stroke);

    /// <summary>
    /// Ein Symbol als Element (<paramref name="size"/> Punkte im Quadrat): Umriss in <paramref name="brushKey"/>, Material in
    /// <paramref name="accentKey"/> (Ressourcen des Themas), leicht gefüllt.
    /// </summary>
    public static Control Create(IconData icon, double size, string brushKey = TextBrush, string accentKey = AccentBrush, double stroke = 1.5)
    {
        var canvas = new Grid { Width = 24, Height = 24 };
        if (icon.Accent is { } accent)
        {
            var geometry = Geometry.Parse(accent);
            var fill = new Path { Data = geometry, Opacity = AccentFillOpacity, Stretch = Stretch.None };
            fill.SetResource(Shape.FillProperty, accentKey);
            canvas.Children.Add(fill);
            canvas.Children.Add(Stroke(geometry, accentKey, stroke));
        }
        canvas.Children.Add(Stroke(Geometry.Parse(icon.Outline), brushKey, stroke));
        return new Viewbox { Width = size, Height = size, Child = canvas, Stretch = Stretch.Uniform };
    }

    private static Path Stroke(Geometry geometry, string brushKey, double stroke)
    {
        var path = new Path
        {
            Data = geometry,
            StrokeThickness = stroke,
            StrokeLineCap = PenLineCap.Round,
            StrokeJoin = PenLineJoin.Round,
            Stretch = Stretch.None,
        };
        path.SetResource(Shape.StrokeProperty, brushKey);
        return path;
    }

    /// <summary>
    /// Das Symbol einer Druckerart als Element (<paramref name="size"/> Punkte im Quadrat), gezeichnet in
    /// <paramref name="brushKey"/> und <paramref name="accentKey"/> (Ressourcen des Themas).
    /// </summary>
    public static Control Create(DeviceType type, double size = 24, string brushKey = TextBrush, string accentKey = AccentBrush)
    {
        var box = Create(For(type), size, brushKey, accentKey);
        Avalonia.Automation.AutomationProperties.SetName(box, PrinterFamilies.TypeName(type));
        box.Tag = type;
        return box;
    }

    /// <summary>Das Symbol eines Anschlusses, beschriftet für Bildschirmleser.</summary>
    public static Control Create(ConnectionKinds connection, double size, string brushKey = TextBrush, string accentKey = AccentBrush)
    {
        var box = Create(For(connection), size, brushKey, accentKey);
        Avalonia.Automation.AutomationProperties.SetName(box, PrinterFamilies.ConnectionText(connection));
        box.Tag = connection;
        return box;
    }

    /// <summary>Das Symbol eines Materials, beschriftet für Bildschirmleser.</summary>
    public static Control Create(MediaKind media, double size, string brushKey = TextBrush, string accentKey = AccentBrush)
    {
        var box = Create(For(media), size, brushKey, accentKey);
        Avalonia.Automation.AutomationProperties.SetName(box, PrinterFamilies.MediaName(media));
        box.Tag = media;
        return box;
    }

    /// <summary>
    /// Ein Kreis mit dem Symbol (wie das Symbol der Druckerkarte); ohne Druckerart das allgemeine Etikett. Mit
    /// <paramref name="connection"/> sitzt unten rechts ein kleines Abzeichen mit dem Anschluss.
    /// </summary>
    public static Control Circle(DeviceType? type, double diameter = 40, bool accent = false, ConnectionKinds connection = ConnectionKinds.None)
    {
        string brush = accent ? "TextOnAccentFillColorPrimaryBrush" : TextBrush;
        string accentBrush = accent ? brush : AccentBrush;
        var symbol = type is { } t
            ? Create(t, diameter * 0.62, brush, accentBrush)
            : Create(GenericLabel, diameter * 0.62, brush, accentBrush);
        var border = new Border
        {
            Width = diameter,
            Height = diameter,
            CornerRadius = new CornerRadius(diameter / 2),
            Child = symbol,
        };
        border.SetResource(Border.BackgroundProperty, accent ? "AccentFillColorDefaultBrush" : "SubtleFillColorSecondaryBrush");
        if (connection == ConnectionKinds.None) return border;
        var host = new Panel { Width = diameter, Height = diameter };
        host.Children.Add(border);
        host.Children.Add(Badge(connection, Math.Max(14, Math.Round(diameter * 0.46))));
        return host;
    }

    /// <summary>
    /// Das Abzeichen des Anschlusses: kleiner Kreis in der Hintergrundfarbe mit Rand, unten rechts über dem Kreis eines Symbols
    /// (ragt leicht hinaus).
    /// </summary>
    public static Border Badge(ConnectionKinds connection, double diameter)
    {
        var badge = new Border
        {
            Width = diameter,
            Height = diameter,
            CornerRadius = new CornerRadius(diameter / 2),
            BorderThickness = new Thickness(1),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, -diameter * 0.25, -diameter * 0.2),
            Child = Create(connection, diameter * 0.7),
            Classes = { "connectionBadge" },
        };
        // Deckende Farben des Themas, damit das Abzeichen auch über dem Kreis und in hell und dunkel klar steht
        badge.SetResource(Border.BackgroundProperty, "ApplicationBackgroundBrush");
        badge.SetResource(Border.BorderBrushProperty, "ButtonBorderBrush");
        return badge;
    }

    /// <summary>Ein Symbol mit Text daneben (z. B. ein Anschluss in der Übersicht).</summary>
    public static StackPanel WithText(Control icon, string text, string cssClass = "caption")
    {
        icon.VerticalAlignment = VerticalAlignment.Center;
        var label = PrinterUxUi.Text(text, cssClass, wrap: false);
        label.VerticalAlignment = VerticalAlignment.Center;
        label.Margin = new Thickness(6, 0, 0, 0);
        label.SetResource(TextBlock.ForegroundProperty, TextBrush);
        return new StackPanel { Orientation = Orientation.Horizontal, Children = { icon, label } };
    }
}
