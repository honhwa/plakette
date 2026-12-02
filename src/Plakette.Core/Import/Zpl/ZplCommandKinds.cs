// SPDX-License-Identifier: MIT
namespace Plakette.Core.Import.Zpl;

/// <summary>Wie der Import einen Befehl behandelt, den er nicht in ein Objekt oder eine Einstellung übersetzt.</summary>
internal enum ZplCommandKind
{
    /// <summary>Unbekannt.</summary>
    Unknown,
    /// <summary>Verändert den Drucker dauerhaft (Konfiguration, Netzwerk, Speicher, Uhr, Passwort …) – aus Sicherheitsgründen nie übernommen.</summary>
    Printer,
    /// <summary>Löst am Drucker sofort etwas aus (Vorschub, Pause, Abbruch, Statusabfrage, Testdruck) – nie übernommen.</summary>
    Action,
}

/// <summary>
/// Befehle der öffentlichen ZPL-Referenz, die der Import bewusst <b>nicht</b> übernimmt (IC-597: keine Befehle, die den
/// Drucker verändern, gelangen über einen Import in ein Etikett; nichts wird ausgeführt). Alles, was weder hier steht noch
/// übersetzt wird, ist „unbekannt“ – auch dann steht es im Bericht und nie im Etikett.
/// </summary>
internal static class ZplCommandKinds
{
    private static readonly HashSet<string> s_printer = new(StringComparer.Ordinal)
    {
        // Konfiguration speichern/laden, Kalibrierung, Sensoren, Kopf, Speicher
        "^JU", "^JZ", "~JR", "~JC", "~JL", "~JD", "~JE", "^JS", "~JS", "^JT", "^JW", "^JM", "^JJ", "^JB", "~JB", "^JH", "^JI", "~JI",
        "~JN", "~JO", "~JF", "~JG", "^JX", "~TA", "^MT", "^MF", "^ML", "^MP", "^MI", "^MW", "^MA", "~RO", "^XS", "^SR", "^SS",
        // Sprache, Name, Passwort, Uhr, Kommunikation, Netz, Funk, Alarme
        "^KD", "^KL", "^KN", "^KP", "^KV", "^NC", "^ND", "^NI", "^NN", "^NP", "^NS", "^NT", "^NW", "^NB", "~NC", "~NT", "^SC", "^SE",
        "^SL", "^SO", "^SQ", "^ST", "^SX", "^SZ", "^WA", "^WB", "^WE", "^WI", "^WL", "^WP", "^WR", "^WS", "^WT", "^WX", "~WL", "~WR",
        "^HZ",
        // Objekte im Drucker löschen, ablegen, kopieren, Kodierungen und Schriften laden
        "^ID", "^IS", "^TO", "~EG", "~DE", "~DN", "~DS", "~DT", "~DU", "~DB", "^SP",
    };

    private static readonly HashSet<string> s_action = new(StringComparer.Ordinal)
    {
        // Vorschub, Pause, Fortsetzen, Abbruch, Präsentieren, Ruhezustand
        "^PH", "~PH", "^PP", "~PP", "~PS", "~JA", "~JX", "~JP", "~JQ", "^PF", "^PN", "~PL", "^XB", "^ZZ", "^PA", "~KB",
        // Statusabfragen, Verzeichnisse, Rückgabe von Grafiken und Formaten, Testdrucke
        "~HB", "~HD", "~HI", "~HM", "~HQ", "~HS", "~HU", "^HH", "^HF", "^HG", "^HT", "^HW", "^HV", "^HY", "^HL", "~HL", "^WD", "~WC",
        "~WQ", "~RV", "^RI", "^RT", "^RU", "^RN", "^RA", "^RE", "^RM", "^RQ", "^MC",
    };

    /// <summary>Art eines Befehls, der nicht übersetzt wird.</summary>
    public static ZplCommandKind Of(string display) =>
        s_printer.Contains(display) ? ZplCommandKind.Printer : s_action.Contains(display) ? ZplCommandKind.Action : ZplCommandKind.Unknown;
}
