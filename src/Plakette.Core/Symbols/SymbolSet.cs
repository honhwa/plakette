// SPDX-License-Identifier: MIT
using Plakette.Core.Rendering;
using static Plakette.Core.Symbols.SymbolShapes;

namespace Plakette.Core.Symbols;

/// <summary>
/// Die Symbole von Plakette 0.3 (Spezifikation 0.3 §7 C16b): eigene Vektorzeichnungen in den Kategorien Warnung und
/// Sicherheit, Elektro und IT, Kennzeichen (Haken, Kreuz, Info, Frage), Werkzeug, Gebäude und Räume, Kommunikation sowie
/// Ergänzungen der Pfeile, der Verpackungssymbole und von Recycling aus 0.2. Jedes Symbol liegt im Feld 100 × 100 und
/// nutzt die Strichstärken aus <see cref="SymbolShapes"/>. Die Warn- und Gebotszeichen sind eigene Gestaltungen
/// allgemeiner Motive – keine normgerechten Sicherheitszeichen nach ISO 7010 und keine Kopien genormter
/// Verpackungs- oder Entsorgungszeichen (ISO 780, EN 50419); ihre Namen stehen in <c>SymbolStrings</c>
/// (<c>Symbol_&lt;id&gt;</c>).
/// </summary>
internal static class SymbolSet
{
    /// <summary>Bibliothek Warnung und Sicherheit.</summary>
    public const string Safety = "safety";

    /// <summary>Bibliothek Elektro und IT.</summary>
    public const string Electrical = "electrical";

    /// <summary>Bibliothek Kennzeichen (Haken, Kreuz, Info, Frage).</summary>
    public const string Marks = "marks";

    /// <summary>Bibliothek Werkzeug.</summary>
    public const string Tools = "tools";

    /// <summary>Bibliothek Gebäude und Räume.</summary>
    public const string Building = "building";

    /// <summary>Bibliothek Kommunikation (Telefon, Mail …).</summary>
    public const string Communication = "communication";

    /// <summary>Herkunft und Lizenz der Symbole.</summary>
    public const string License = "Eigene Zeichnung (Plakette), MIT";

    /// <summary>Die neuen Bibliotheken in Anzeigereihenfolge.</summary>
    public static IReadOnlyList<string> Libraries { get; } = [Safety, Electrical, Marks, Tools, Building, Communication];

    /// <summary>Dreieck der Warnzeichen (als Strich zu zeichnen).</summary>
    private const string Triangle = "M50,10 L92,86 L8,86 Z";

    /// <summary>Volle Scheibe der Gebots- und Kennzeichen.</summary>
    private static readonly string s_disc = Circle(50, 50, 46);

    /// <summary>Pfeil nach oben (wie die Pfeile aus 0.2), Grundlage der schrägen Pfeile.</summary>
    private const string ArrowUp = "M50,8 L84,46 L62,46 L62,92 L38,92 L38,46 L16,46 Z";

    private static SymbolDefinition Def(string library, string id, params SymbolPart[] parts) => new(library, id, parts, License);

    /// <summary>Alle neuen Symbole, je Bibliothek in Anzeigereihenfolge.</summary>
    public static List<SymbolDefinition> Build() =>
    [
        .. SafetySymbols(), .. ElectricalSymbols(), .. MarkSymbols(), .. ToolSymbols(), .. BuildingSymbols(),
        .. CommunicationSymbols(), .. ArrowSymbols(), .. PackagingSymbols(), .. RecyclingSymbols(),
    ];

    // ================= Warnung und Sicherheit =================

    private static IEnumerable<SymbolDefinition> SafetySymbols()
    {
        // Allgemeine Gefahr: Dreieck mit Ausrufezeichen
        yield return Def(Safety, "warning-general",
            S(Triangle),
            F(Polygon(45.5, 36, 54.5, 36, 52.5, 64, 47.5, 64)),
            F(Circle(50, 73.5, 5)));
        // Elektrische Spannung: Dreieck mit Blitz
        yield return Def(Safety, "warning-voltage",
            S(Triangle),
            F(Polygon(49, 36, 58.5, 36, 52, 53, 59, 53, 44, 80, 47, 61, 39, 61)));
        // Heiße Oberfläche: drei Wärmewellen über einer Fläche
        yield return Def(Safety, "warning-hot",
            S(Triangle),
            S("M39,69 q5,-3 0,-6 t0,-6 t0,-6 t0,-6", Detail),
            S("M50,69 q5,-3 0,-6 t0,-6 t0,-6 t0,-6", Detail),
            S("M61,69 q5,-3 0,-6 t0,-6 t0,-6 t0,-6", Detail),
            F(Rect(32, 74, 68, 79.5)));
        // Laserstrahl: Lichtpunkt mit Strahlen und einem langen Strahl nach links
        yield return Def(Safety, "warning-laser",
            S(Triangle),
            F(Circle(50, 62, 6)),
            S(Rays(50, 62, 11, 17, -90, -45, 0, 45, 90, 135, 225), Detail),
            S("M39,62 L29,62", Detail));
        // Quetschgefahr: Hand unter einem Block, der herabkommt
        yield return Def(Safety, "warning-crush",
            S(Triangle),
            F(Rect(40, 38, 60, 47)),
            F(Polygon(43, 50, 57, 50, 50, 57)),
            F("M29,65 H59 C64,65 67,67.5 67,70.5 C67,73.5 64,76 59,76 H29 Z"),
            F("M41,65 L46,59.5 C48,57.5 52,58.5 51,61.5 L49.5,65 Z"));
        // Magnetfeld: Hufeisenmagnet
        yield return Def(Safety, "warning-magnet",
            S(Triangle),
            S("M40,70 V58 A10,10 0 0 1 60,58 V70"),
            F(Rect(34.5, 68, 45.5, 78)),
            F(Rect(54.5, 68, 65.5, 78)));
        // Verbot: Ring mit Schrägbalken
        yield return Def(Safety, "prohibited",
            E(Circle(50, 50, 45) + " " + Circle(50, 50, 37)),
            S("M24,24 L76,76"));
        // Berühren verboten: Hand hinter dem Schrägbalken
        yield return Def(Safety, "no-touching",
            E(Circle(50, 50, 45) + " " + Circle(50, 50, 37)),
            F(RoundRect(36, 50, 66, 74, 8)),
            S("M40.5,52 V33 M47.5,52 V28 M54.5,52 V29 M61.5,52 V35", Detail),
            S("M37,63 L29,52", Detail),
            WS("M30,30 L70,70", Halo),
            S("M24,24 L76,76"));
        // Anleitung beachten: aufgeschlagenes Buch auf voller Scheibe
        yield return Def(Safety, "read-manual",
            F(s_disc),
            W("M24,35 C32,31 41,31 48,36 L48,70 C41,65.5 32,65.5 24,69 Z"),
            W("M52,36 C59,31 68,31 76,35 L76,69 C68,65.5 59,65.5 52,70 Z"));
        // Schutzbrille tragen: Brille auf voller Scheibe
        yield return Def(Safety, "wear-goggles",
            F(s_disc),
            W("M20,40 H80 C82.5,40 84,41.5 84,44 V57 C84,63 80,66 74,66 H63 C60,66 58,64.5 57,62 L55,57 H45 L43,62 C42,64.5 40,66 37,66 H26 C20,66 16,63 16,57 V44 C16,41.5 17.5,40 20,40 Z"),
            F(RoundRect(22, 45.5, 44, 60.5, 4)),
            F(RoundRect(56, 45.5, 78, 60.5, 4)));
    }

    // ================= Elektro und IT =================

    private static IEnumerable<SymbolDefinition> ElectricalSymbols()
    {
        // Stecker mit zwei Stiften und Kabel
        yield return Def(Electrical, "plug",
            F(Rect(37, 10, 45, 38)),
            F(Rect(55, 10, 63, 38)),
            F(RoundRect(28, 36, 72, 70, 9)),
            S("M50,70 V92"));
        // Steckdose
        yield return Def(Electrical, "socket",
            S(RoundRect(10, 10, 90, 90, 16)),
            S(Circle(50, 50, 24)),
            F(Circle(39, 50, 5)),
            F(Circle(61, 50, 5)));
        // Netzwerkanschluss (Buchse mit Kontakten)
        yield return Def(Electrical, "network-port",
            S("M16,26 H84 V70 H66 V80 H34 V70 H16 Z"),
            S("M35,37 V47 M45,37 V47 M55,37 V47 M65,37 V47", Detail));
        // WLAN: drei Bögen über einem Punkt
        yield return Def(Electrical, "wifi",
            S(Arc(50, 74, 18, -135, 90)),
            S(Arc(50, 74, 34, -135, 90)),
            S(Arc(50, 74, 50, -135, 90)),
            F(Circle(50, 74, 7)));
        // USB-Stecker
        yield return Def(Electrical, "usb",
            S(Rect(33, 12, 67, 42)),
            F(Rect(41, 21, 47, 27)),
            F(Rect(53, 21, 59, 27)),
            F(RoundRect(24, 42, 76, 78, 6)),
            S("M50,78 V93"));
        // Glasfaser: Kabel mit Stecker und austretendem Licht
        yield return Def(Electrical, "fiber-optic",
            S("M8,80 C30,80 28,50 48,50"),
            F(RoundRect(44, 40, 67, 60, 3)),
            F(Rect(66, 45, 75, 55)),
            S("M82,50 H94 M81,40 L90,31 M81,60 L90,69", Detail));
        // Server: drei Einschübe mit Anzeige und Lüftungsschlitz
        yield return Def(Electrical, "server",
            F(RoundRect(14, 10, 86, 34, 4)),
            F(RoundRect(14, 38, 86, 62, 4)),
            F(RoundRect(14, 66, 86, 90, 4)),
            W(Circle(26, 22, 4)), W(Circle(26, 50, 4)), W(Circle(26, 78, 4)),
            WS("M44,22 H74 M44,50 H74 M44,78 H74", Detail));
        // Erdung
        yield return Def(Electrical, "earth",
            S("M50,14 V50 M20,50 H80 M31,67 H69 M42,84 H58"));
        // Sicherung
        yield return Def(Electrical, "fuse",
            S(Rect(22, 34, 78, 66)),
            S("M6,50 H94"));
        // Batterie mit Ladestand
        yield return Def(Electrical, "battery",
            S(RoundRect(8, 28, 82, 72, 6)),
            F(Rect(82, 40, 92, 60)),
            F(Rect(18, 38, 32, 62)),
            F(Rect(37, 38, 51, 62)),
            F(Rect(56, 38, 70, 62)));
        // Ein/Aus
        yield return Def(Electrical, "power",
            S(Arc(50, 54, 32, -58, 296)),
            S("M50,12 V50"));
        // Strom: Blitz
        yield return Def(Electrical, "lightning",
            F(Polygon(58, 6, 24, 56, 46, 56, 38, 94, 76, 40, 54, 40, 64, 6)));
        // Bildschirm
        yield return Def(Electrical, "monitor",
            S(RoundRect(8, 14, 92, 68, 6)),
            S("M50,68 V82"),
            S("M30,86 H70"));
        // Glühlampe
        yield return Def(Electrical, "light-bulb",
            S("M37,60 C28,53 24,45 24,36 A26,26 0 0 1 76,36 C76,45 72,53 63,60 L63,68 H37 Z"),
            S("M38,79 H62"),
            S("M43,90 H57"));
    }

    // ================= Kennzeichen =================

    private static IEnumerable<SymbolDefinition> MarkSymbols()
    {
        yield return Def(Marks, "check", S("M14,54 L38,78 L86,26"));
        yield return Def(Marks, "check-circle", F(s_disc), WS("M27,52 L43,68 L73,35"));
        yield return Def(Marks, "cross", S("M14,14 L86,86 M86,14 L14,86"));
        yield return Def(Marks, "cross-circle", F(s_disc), WS("M33,33 L67,67 M67,33 L33,67"));
        yield return Def(Marks, "info", F(s_disc), W(Circle(50, 28, 6.5)), W(RoundRect(44, 41, 56, 76, 2)));
        yield return Def(Marks, "question", F(s_disc),
            WS("M37,39 C37,29 43,22 51,22 C59,22 64.5,28 64.5,36 C64.5,44 58,47 54,50 C51,52 50,55 50,60"),
            W(Circle(50, 74, 6)));
        yield return Def(Marks, "attention", F(s_disc), W(Polygon(44.5, 21, 55.5, 21, 53, 60, 47, 60)), W(Circle(50, 72, 6.5)));
        yield return Def(Marks, "plus-circle", F(s_disc), WS("M50,27 V73 M27,50 H73"));
        yield return Def(Marks, "star", F(Star(50, 53, 47, 19, 5)));
        yield return Def(Marks, "flag",
            S("M24,92 V10"),
            F("M28,12 C42,5 55,20 78,12 L78,52 C55,60 42,45 28,52 Z"));
    }

    // ================= Werkzeug =================

    private static IEnumerable<SymbolDefinition> ToolSymbols()
    {
        // Maulschlüssel (schräg)
        yield return Def(Tools, "wrench", RotateFitted(-45, 88,
            F(Circle(24, 50, 19)),
            F(RoundRect(24, 42, 94, 58, 8)),
            W(Rect(0, 42.5, 24, 57.5))));
        // Schraubendreher (schräg)
        yield return Def(Tools, "screwdriver", RotateFitted(-45, 88,
            F(RoundRect(4, 37, 40, 63, 9)),
            F(Rect(39, 43, 47, 57)),
            F(Rect(46, 46, 86, 54)),
            F(Polygon(85, 46, 96, 48.5, 96, 51.5, 85, 54))));
        // Hammer (schräg)
        yield return Def(Tools, "hammer", RotateCentered(-35,
            F(Polygon(18, 14, 66, 14, 84, 21, 84, 31, 66, 37, 18, 37)),
            F(RoundRect(42, 36, 58, 96, 6))));
        // Zahnrad (Einstellungen)
        yield return Def(Tools, "gear",
            E(Gear(50, 50, 46, 35, 8) + " " + Circle(50, 50, 14)));
        // Maßstab (schräg)
        yield return Def(Tools, "ruler", RotateCentered(-45,
            F(Rect(4, 34, 96, 66)),
            WS("M16,32 V48 M28,32 V42 M40,32 V48 M52,32 V42 M64,32 V48 M76,32 V42 M88,32 V48", Detail)));
        // Werkzeugkasten
        yield return Def(Tools, "toolbox",
            S("M36,40 V28 C36,24 38,22 42,22 H58 C62,22 64,24 64,28 V40"),
            F(RoundRect(10, 38, 90, 88, 6)),
            WS("M10,58 H90", Detail),
            W(RoundRect(43, 51, 57, 65, 2)));
    }

    // ================= Gebäude und Räume =================

    private static IEnumerable<SymbolDefinition> BuildingSymbols()
    {
        yield return Def(Building, "house",
            S("M10,50 L50,14 L90,50"),
            S("M22,40 V88 H78 V40"),
            F(Rect(42, 60, 58, 88)));
        yield return Def(Building, "door",
            S(Rect(26, 10, 74, 90)),
            F(Circle(63, 52, 5)),
            S("M10,90 H90"));
        yield return Def(Building, "stairs",
            F(Polygon(8, 92, 8, 72, 28, 72, 28, 52, 48, 52, 48, 32, 68, 32, 68, 12, 92, 12, 92, 92)));
        yield return Def(Building, "elevator",
            S(RoundRect(16, 8, 84, 92, 6)),
            F(Polygon(50, 20, 66, 40, 34, 40)),
            F(Polygon(34, 60, 66, 60, 50, 80)));
        yield return Def(Building, "key",
            E(Circle(28, 50, 20) + " " + Circle(28, 50, 9)),
            F(Rect(46, 45, 92, 55)),
            F(Rect(70, 54, 78, 68)),
            F(Rect(84, 54, 92, 64)));
        yield return Def(Building, "lock",
            S("M33,46 V32 C33,22 41,14 50,14 C59,14 67,22 67,32 V46"),
            F(RoundRect(22, 44, 78, 92, 6)),
            W(Circle(50, 62, 6)),
            W(Rect(47, 64, 53, 78)));
        yield return Def(Building, "lock-open",
            S("M33,46 V26 C33,16 41,8 50,8 C59,8 67,16 67,26 V30"),
            F(RoundRect(22, 44, 78, 92, 6)),
            W(Circle(50, 62, 6)),
            W(Rect(47, 64, 53, 78)));
    }

    // ================= Kommunikation =================

    private static IEnumerable<SymbolDefinition> CommunicationSymbols()
    {
        // Telefonhörer
        yield return Def(Communication, "phone",
            F("M22,12 C28,8 34,10 37,16 L44,30 C46,35 44,39 40,42 L35,46 C40,56 46,62 56,67 L60,62 C63,58 67,57 72,59 L86,66 C91,69 92,75 88,80 L82,87 C77,92 68,93 58,89 C38,81 21,64 13,44 C9,34 10,24 16,18 Z"));
        yield return Def(Communication, "mobile-phone",
            S(RoundRect(28, 7, 72, 93, 8)),
            S("M44,18 H56", Detail),
            F(Circle(50, 81, 4.5)));
        yield return Def(Communication, "mail",
            S(RoundRect(10, 22, 90, 78, 4)),
            S("M14,28 L50,56 L86,28"));
        yield return Def(Communication, "at-sign",
            S(Circle(51, 50, 15)),
            S("M66,40 V58 C66,66 75,70 81,62 C87,54 87,44 85,37 C80,21 66,12 50,12 C29,12 12,29 12,50 C12,71 29,88 50,88 C59,88 66,86 73,81"));
        yield return Def(Communication, "chat",
            F(RoundRect(8, 12, 92, 70, 14)),
            F(Polygon(24, 64, 20, 90, 46, 68)),
            W(Circle(30, 41, 6)), W(Circle(50, 41, 6)), W(Circle(70, 41, 6)));
        yield return Def(Communication, "location",
            E("M50,94 C40,78 18,60 18,38 C18,20 32,6 50,6 C68,6 82,20 82,38 C82,60 60,78 50,94 Z " + Circle(50, 38, 12)));
        yield return Def(Communication, "clock",
            S(Circle(50, 50, 42)),
            S("M50,24 V50 L66,62"));
        yield return Def(Communication, "calendar",
            S(RoundRect(12, 18, 88, 90, 6)),
            F(RoundRect(12, 18, 88, 38, 6)),
            F(Rect(12, 32, 88, 38)),
            WS("M32,8 V28 M68,8 V28", Halo),
            S("M32,9 V26 M68,9 V26"),
            F(Rect(24, 48, 32, 56)), F(Rect(40, 48, 48, 56)), F(Rect(56, 48, 64, 56)), F(Rect(72, 48, 80, 56)),
            F(Rect(24, 66, 32, 74)), F(Rect(40, 66, 48, 74)), F(Rect(56, 66, 64, 74)));
        yield return Def(Communication, "globe",
            S(Circle(50, 50, 42)),
            S(Ellipse(50, 50, 18, 42), Detail),
            S("M8,50 H92 M14,30 H86 M14,70 H86", Detail));
        yield return Def(Communication, "person",
            F(Circle(50, 28, 17)),
            F("M16,92 C16,66 30,52 50,52 C70,52 84,66 84,92 Z"));
    }

    // ================= Ergänzungen der Bibliotheken aus 0.2 =================

    private static IEnumerable<SymbolDefinition> ArrowSymbols()
    {
        yield return Def(SymbolLibrary.Arrows, "arrow-up-right", RotateFitted(45, 86, F(ArrowUp)));
        yield return Def(SymbolLibrary.Arrows, "arrow-down-right", RotateFitted(135, 86, F(ArrowUp)));
        yield return Def(SymbolLibrary.Arrows, "arrow-down-left", RotateFitted(225, 86, F(ArrowUp)));
        yield return Def(SymbolLibrary.Arrows, "arrow-up-left", RotateFitted(315, 86, F(ArrowUp)));
        // Drehen im Uhrzeigersinn: Bogen mit Spitze am Ende, Lücke oben
        var arc = Arc(50, 54, 34, -45, 280);
        var (hx, hy) = At(50, 54, 34, 235);
        var (tx, ty) = At(hx, hy, 10, 325);
        var head = Head(tx, ty, 325, 23, 13);
        yield return Def(SymbolLibrary.Arrows, "rotate-right", Centered(S(arc), F(head)));
        yield return Def(SymbolLibrary.Arrows, "rotate-left", Centered(S(MirrorX(arc)), F(MirrorX(head))));
    }

    private static IEnumerable<SymbolDefinition> PackagingSymbols()
    {
        // Nicht stapeln: Kiste unten, durchgestrichene Kiste darüber
        yield return Def(SymbolLibrary.Packaging, "do-not-stack",
            F(Rect(24, 60, 76, 92)),
            S(Rect(34, 16, 66, 46), Detail),
            WS("M22,10 L78,52 M78,10 L22,52", Halo),
            S("M22,10 L78,52 M78,10 L22,52"));
        // Vor Wärme schützen: Sonne über einer überdachten Kiste
        yield return Def(SymbolLibrary.Packaging, "keep-from-heat",
            F(Circle(50, 28, 11)),
            S(Rays(50, 28, 16, 23, 180, 225, 270, 315, 0), Detail),
            S("M14,64 L50,48 L86,64"),
            F(Rect(26, 66, 74, 92)));
        // Keine Haken verwenden: durchgestrichener Haken
        yield return Def(SymbolLibrary.Packaging, "no-hooks",
            S("M60,8 V58 C60,76 50,86 38,86 C26,86 19,77 19,66"),
            F(Polygon(11, 68, 27, 68, 19, 54)),
            WS("M14,14 L86,86 M86,14 L14,86", Halo),
            S("M14,14 L86,86 M86,14 L14,86"));
        // Temperaturgrenzen: Thermometer mit oberer und unterer Marke
        yield return Def(SymbolLibrary.Packaging, "temperature-limit",
            S("M42,62 V20 A8,8 0 0 1 58,20 V62 A14,14 0 1 1 42,62 Z", Detail),
            F(Circle(50, 73.5, 8)),
            F(Rect(47, 36, 53, 73)),
            S("M66,22 H82 M66,60 H82", Detail));
    }

    private static IEnumerable<SymbolDefinition> RecyclingSymbols()
    {
        // Abfalleimer
        yield return Def(SymbolLibrary.Recycling, "waste-bin",
            S("M16,24 H84"),
            S("M40,22 V14 H60 V22", Detail),
            S("M25,32 L30,90 H70 L75,32"),
            S("M42,44 L43,78 M58,44 L57,78", Detail));
        // Nicht in den Hausmüll: durchgestrichener Abfalleimer auf Rädern (eigene Gestaltung)
        yield return Def(SymbolLibrary.Recycling, "no-household-waste",
            S("M26,24 H74"),
            S("M43,22 V15 H57 V22", Detail),
            S("M31,32 L35,78 H65 L69,32"),
            F(Circle(40, 86, 5)),
            F(Circle(60, 86, 5)),
            WS("M14,12 L86,92 M86,12 L14,92", Halo),
            S("M14,12 L86,92 M86,12 L14,92"));
        // Kompostierbar: Blatt mit Mittelrippe
        yield return Def(SymbolLibrary.Recycling, "compost",
            F("M10,90 C10,42 40,10 90,10 C90,60 58,90 10,90 Z"),
            WS("M20,80 C38,62 56,44 74,26", Detail));
    }
}
