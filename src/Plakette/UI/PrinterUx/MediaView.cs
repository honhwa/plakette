// SPDX-License-Identifier: MIT
using Avalonia.Media;
using Plakette.Core.Devices;
using Plakette.Core.Model;
using Plakette.Core.Printing;
using Plakette.Core.Printing.Languages;
using Plakette.UI.Designer;

namespace Plakette.UI.PrinterUx;

/// <summary>Farbe des P-touch-Bandes in der Ansicht (nur Darstellung, Spezifikation 0.3 §7 C15 Nr. 2); gedruckt wird immer schwarz.</summary>
internal enum TapeColor
{
    /// <summary>Weiß.</summary>
    White,
    /// <summary>Gelb.</summary>
    Yellow,
    /// <summary>Rot.</summary>
    Red,
    /// <summary>Blau.</summary>
    Blue,
    /// <summary>Grün.</summary>
    Green,
    /// <summary>Transparent (klar).</summary>
    Clear,
}

/// <summary>Wie die Arbeitsfläche das Material um das Etikett zeigt.</summary>
internal enum MediaLook
{
    /// <summary>Nur das Etikett (Bürodrucker auf Rolle, unbekannte Sprache).</summary>
    Plain,
    /// <summary>Brother P-touch: Bandstreifen quer über die Fläche.</summary>
    Tape,
    /// <summary>Brother QL: Endlosrolle, senkrecht.</summary>
    RollContinuous,
    /// <summary>Brother QL: gestanzte Etiketten auf dem Träger.</summary>
    RollDieCut,
    /// <summary>Etiketten mit Lücke auf dem Trägerband.</summary>
    Liner,
    /// <summary>Etiketten mit Schwarzmarke auf dem Trägerband.</summary>
    BlackMark,
    /// <summary>Endlosmaterial (Abriss- bzw. Schnittkante).</summary>
    Continuous,
    /// <summary>Bogen (zeigt die vorhandene Papieransicht).</summary>
    Sheet,
}

/// <summary>
/// Was der Designer über das Medium des Etiketts zeigt (Spezifikation 0.3 §7 C15 Nr. 2): Familie und Drucker, an die das
/// Etikett gebunden ist (sonst der aktive Drucker), die Sprache, das Aussehen des Materials und der druckbare Bereich. Reine
/// Ansicht – sie ändert weder Etikett noch Druckbild.
/// </summary>
/// <param name="Look">Aussehen des Materials.</param>
/// <param name="Family">Die Druckerfamilie; null = unbekannt (Sprache einer neueren Plakette).</param>
/// <param name="Printer">Der gebundene bzw. aktive Drucker; null = keiner.</param>
/// <param name="Language">Die Sprache, in der das Etikett gedruckt würde.</param>
/// <param name="Printable">Der druckbare Bereich in mm (Koordinaten des Etiketts); null = das ganze Etikett.</param>
internal sealed record MediaView(MediaLook Look, PrinterFamily? Family, PrinterDefinition? Printer, PrinterLanguage Language, RectMm? Printable)
{
    /// <summary>Die Ansicht für ein Etikett mit der Einrichtung <paramref name="setup"/> im Zustand <paramref name="state"/>.</summary>
    public static MediaView For(AppState state, LabelSetup setup)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(setup);
        var printer = BoundPrinter(state, setup) ?? state.ActivePrinter;
        var document = new LabelDocument { Labels = [new LabelDefinition { Setup = setup }] };
        // Eine Gruppe druckt ein Etikett ohne eigene Sprache (ZPL) in der Sprache jedes Mitglieds: die Ansicht folgt einem
        // Mitglied, wenn alle derselben Familie angehören, sonst zeigt sie keine Familie (nicht „Zebra ZPL“ der Gruppe)
        bool byMembers = printer?.Kind == PrinterKind.Group && PrinterLanguages.SendsZpl(document, null);
        var device = byMembers ? CommonMember(state, printer!) : printer;
        // Dieselbe Regel wie beim Druck (Bindung des Etiketts und Sprache des Druckers)
        var language = PrinterLanguages.Resolve(document, device ?? printer);
        PrinterFamily? family = device is not null && device.Language == language ? PrinterFamilies.ForPrinter(device) : null;
        if (!byMembers) family ??= PrinterFamilies.ForLanguage(language);
        var look = LookFor(setup, family?.Type, language);
        return new MediaView(look, family, printer, language, PrintableArea(setup, look, device, language));
    }

    /// <summary>
    /// Ein Mitglied der Gruppe <paramref name="group"/>, wenn alle eingerichteten Mitglieder derselben Druckerfamilie
    /// angehören (<see cref="PrinterFamilies.ForPrinter"/>); null = keine Mitglieder, verschiedene oder unbekannte Familien.
    /// </summary>
    internal static PrinterDefinition? CommonMember(AppState state, PrinterDefinition group)
    {
        var members = group.Members
            .Select(id => state.Settings.Printers.FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase)))
            .OfType<PrinterDefinition>()
            .ToList();
        if (members.Count == 0) return null;
        var families = members.Select(PrinterFamilies.ForPrinter).ToList();
        if (families.Any(f => f is null) || families.Select(f => f!.Id).Distinct(StringComparer.Ordinal).Count() != 1) return null;
        return members[0];
    }

    /// <summary>Der Drucker, an den das Etikett gebunden ist; null = keiner bzw. nicht (mehr) eingerichtet.</summary>
    internal static PrinterDefinition? BoundPrinter(AppState state, LabelSetup setup) =>
        setup.Printer?.PrinterId is { } id ? state.Settings.Printers.FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase)) : null;

    /// <summary>Das Aussehen nach Sprache bzw. Familie, Papier und Materialart.</summary>
    internal static MediaLook LookFor(LabelSetup setup, DeviceType? type, PrinterLanguage language)
    {
        if (setup.Paper?.Kind == PaperKind.Sheet) return MediaLook.Sheet;
        if (language == PrinterLanguage.BrotherPt || type == DeviceType.TapeLabeler) return MediaLook.Tape;
        if (language == PrinterLanguage.BrotherQl || type == DeviceType.LabelRoll)
            return setup.Media == MediaType.Gap ? MediaLook.RollDieCut : MediaLook.RollContinuous;
        if (language == PrinterLanguage.Raster || type == DeviceType.Office) return MediaLook.Plain;
        // Mehrere Etiketten nebeneinander zeigt die vorhandene Papieransicht (graue Nachbarn)
        if (setup.Layout is { } layout && (layout.Columns > 1 || layout.Rows > 1)) return MediaLook.Plain;
        return setup.Media switch
        {
            MediaType.Continuous => MediaLook.Continuous,
            MediaType.BlackMark => MediaLook.BlackMark,
            _ => MediaLook.Liner,
        };
    }

    /// <summary>
    /// Der druckbare Bereich in mm: bei Brother P-touch und QL der Bereich aus Band- bzw. Medientabelle (wie die Vorschau
    /// der Seite Drucken), sonst – mit bekanntem Drucker – bis zur Druckbreite seiner Familie (Profil); null = alles.
    /// </summary>
    internal static RectMm? PrintableArea(LabelSetup setup, MediaLook look, PrinterDefinition? printer, PrinterLanguage language)
    {
        if (language == PrinterLanguage.BrotherPt && BrotherPtPreview.Window(setup) is { } pt)
            return ToMm(pt, BrotherPtLanguage.DotsPerMm);
        if (language == PrinterLanguage.BrotherQl && BrotherQlPreview.Window(setup) is { } ql)
            return ToMm(ql, BrotherQlLanguage.Info.DotsPerMm(BrotherQlMedia.Dpi));
        if (look is MediaLook.Sheet or MediaLook.Plain || printer is null) return null;
        var profile = Core.Devices.Profiles.PrinterProfiles.For(printer);
        double head = (printer.HeadWidthMm ?? profile.MaxPrintWidthMm ?? double.PositiveInfinity) * Math.Max(1, printer.Heads);
        return setup.WidthMm > head + 0.05 ? new RectMm(0, 0, head, setup.HeightMm) : null;
    }

    private static RectMm ToMm((int Left, int Top, int Right, int Bottom) dots, double dotsPerMm) =>
        new(dots.Left / dotsPerMm, dots.Top / dotsPerMm, (dots.Right - dots.Left) / dotsPerMm, (dots.Bottom - dots.Top) / dotsPerMm);

    /// <summary>Farbe des Bandes in der Ansicht (Transparent: helles Blaugrau, wie klares Band auf hellem Grund).</summary>
    public static Color TapeFill(TapeColor color) => color switch
    {
        TapeColor.Yellow => Color.FromRgb(0xFF, 0xE0, 0x3D),
        TapeColor.Red => Color.FromRgb(0xE5, 0x48, 0x48),
        TapeColor.Blue => Color.FromRgb(0x4A, 0x8F, 0xE0),
        TapeColor.Green => Color.FromRgb(0x5C, 0xB8, 0x6B),
        TapeColor.Clear => Color.FromRgb(0xDC, 0xE5, 0xEB),
        _ => Colors.White,
    };
}
