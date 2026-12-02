// SPDX-License-Identifier: MIT
using Plakette.Core.Model;

namespace Plakette.Tests.TestSupport;

/// <summary>
/// Quelldokumente der Golden Files von C7b (Spezifikation 0.3 §7 C7b, §8.4: Präfix <c>c7b_</c>): je ein Etikett für jede
/// Ausgabe, die C7b an den Erzeugern aus 0.2 geändert hat und die kein Golden File aus 0.2 festhält. Die Etiketten stammen
/// aus <see cref="C7aDocuments"/> (dieselben wie in den Querprüfungen), nur Material, Lage, Auflösung und Geschwindigkeit
/// werden hier gesetzt.
/// </summary>
public static class C7bDocuments
{
    /// <summary>Die Namen der Fälle (ohne Präfix <c>c7b_</c>).</summary>
    public static IReadOnlyList<string> Names { get; } =
    [
        "epl2_blackmark",
        "cpcl_edge",
        "cpcl_edge_continuous",
        "tspl_edge",
        "tspl_edge_300",
        "dpl_offset",
        "dpl_rotated",
        "sbpl_speed_203",
        "sbpl_speed_600",
    ];

    /// <summary>Das Etikett des Falls <paramref name="name"/> (ohne Präfix <c>c7b_</c>).</summary>
    public static LabelDocument Get(string name) => name switch
    {
        // EPL2 Schwarzmarke: Q mit Versatz p3 = 0
        "epl2_blackmark" => C7aDocuments.Simple(PrinterLanguage.Epl2, s => s.Media = MediaType.BlackMark),
        // CPCL Ränder: Kopf 200, PAGE-WIDTH aufgerundet (168 für 162), Zeile 0 über EG, LINE mit Dicke − 1, EG mit Y + 1
        "cpcl_edge" => C7aDocuments.Edge(PrinterLanguage.Cpcl),
        // CPCL Endlos: JOURNAL ohne FORM
        "cpcl_edge_continuous" => Edge(PrinterLanguage.Cpcl, 203, MediaType.Continuous),
        // TSPL SIZE mit den Punkten des Etiketts: 20,3 × 10,1 mm bei 8/mm = 162 × 81 → SIZE 20.3 mm,10.13 mm
        "tspl_edge" => C7aDocuments.Edge(PrinterLanguage.Tspl),
        // TSPL bei 300 dpi (12/mm): 244 × 121 Punkte → SIZE 20.34 mm,10.1 mm (Hardware-Prüfplan §14.8)
        "tspl_edge_300" => Edge(PrinterLanguage.Tspl, 300, MediaType.Gap),
        // DPL: Bild des ganzen Etiketts an 0,0 mit der verschobenen bzw. gedrehten Grafik an ihrer Lage
        "dpl_offset" => C7aDocuments.Simple(PrinterLanguage.Dpl, s => Offset(s, false)),
        "dpl_rotated" => C7aDocuments.Simple(PrinterLanguage.Dpl, s => Offset(s, true)),
        // SBPL <CS>: 1 Zoll/s bei 203 dpi → CS2; 14 Zoll/s bei 600 dpi → CS6
        "sbpl_speed_203" => C7aDocuments.Simple(PrinterLanguage.Sbpl, s => s.SpeedIps = 1),
        "sbpl_speed_600" => C7aDocuments.Simple(PrinterLanguage.Sbpl, s =>
        {
            s.Dpi = 600;
            s.SpeedIps = 14;
        }),
        _ => throw new ArgumentOutOfRangeException(nameof(name), name, null),
    };

    /// <summary>Das Rand-Etikett von <see cref="C7aDocuments.Edge"/> mit anderer Auflösung bzw. anderem Material.</summary>
    private static LabelDocument Edge(PrinterLanguage language, int dpi, MediaType media)
    {
        var doc = C7aDocuments.Edge(language);
        doc.Setup.Dpi = dpi;
        doc.Setup.Media = media;
        return doc;
    }

    private static void Offset(LabelSetup setup, bool rotate)
    {
        setup.OffsetXMm = 1;
        setup.OffsetYMm = 0.5;
        setup.Rotate180 = rotate;
    }
}
