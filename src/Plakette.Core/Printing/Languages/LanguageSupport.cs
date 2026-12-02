// SPDX-License-Identifier: MIT
using Plakette.Core.Model;

namespace Plakette.Core.Printing.Languages;

/// <summary>Welche Seiten außer der Hauptseite eine Sprache druckt (Spezifikation 0.3 §4.3).</summary>
public enum LanguagePages
{
    /// <summary>Nur die Hauptseite (alle Rohsprachen außer dem ZPL-Erzeuger).</summary>
    MainOnly,
    /// <summary>Die Auftragsplanung des ZPL-Erzeugers: Rückseite bei Duplex, Kopf und Fuß bei Stapel oder variabler Länge.</summary>
    Planned,
    /// <summary>Raster: die Rückseite des Rumpfs beim doppelseitigen Druck über den Treiber.</summary>
    DuplexBack,
}

/// <summary>
/// Was der Druck einer Sprache über die Grundliste hinaus umsetzt (Spezifikation 0.3 §4.3): <c>PrintSupport.Unsupported</c>
/// liest diese Listen statt fester Wahrheitswerte je Sprache. Jede Einstellung, die weder in der Grundliste noch hier
/// steht, muss ihren Standardwert haben – sonst bricht der Druck mit „noch nicht gedruckt“ ab.
/// </summary>
/// <param name="Setup">Eigenschaften der Einrichtung zusätzlich zur Grundliste (z. B. <c>printMode</c>, <c>cutter</c>).</param>
/// <param name="Print">Optionen des Auftrags (<c>setup.print</c>) zusätzlich zur Grundliste.</param>
/// <param name="Layout">
/// Eigenschaften des Seitenlayouts zusätzlich zur Grundliste der Darstellung (Eckenradien); <see cref="All"/> = das ganze
/// Seitenlayout wird umgesetzt.
/// </param>
/// <param name="Paper">
/// Eigenschaften des Materials (<c>setup.paper</c>), nur ausgewertet, wenn <c>paper</c> in <paramref name="Setup"/> steht;
/// <see cref="All"/> = das ganze Material.
/// </param>
/// <param name="CheckValue">
/// Werte, die die Sprache nicht kann, obwohl die Eigenschaft umgesetzt ist (z. B. eine Schneidart): der Eigenschaftspfad
/// (<c>setup.cutter.mode</c>), sonst null. Regeln, die den ganzen Auftrag sehen müssen, prüft der Erzeuger selbst.
/// </param>
public sealed record LanguageSupport(
    IReadOnlyList<string> Setup,
    IReadOnlyList<string> Print,
    IReadOnlyList<string> Layout,
    IReadOnlyList<string> Paper,
    Func<LabelSetup, string?>? CheckValue)
{
    /// <summary>Kennwort in <see cref="Layout"/> bzw. <see cref="Paper"/>: alle Eigenschaften.</summary>
    public const string Everything = "*";

    /// <summary>Eine Liste mit <see cref="Everything"/>.</summary>
    public static IReadOnlyList<string> All { get; } = [Everything];

    /// <summary>Nur die Grundliste (EPL2, CPCL, TSPL, DPL, SBPL, ZPL als ganze Grafik).</summary>
    public static LanguageSupport Basic { get; } = new([], [], [], [], null);

    /// <summary>Welche weiteren Seiten die Sprache druckt (Standard: nur die Hauptseite).</summary>
    public LanguagePages Pages { get; init; } = LanguagePages.MainOnly;

    /// <summary>Steht <see cref="Everything"/> in <paramref name="list"/>?</summary>
    internal static bool Covers(IReadOnlyList<string> list) => list.Contains(Everything, StringComparer.Ordinal);
}

/// <summary>
/// Fähigkeiten einer Druckersprache (Spezifikation 0.3 §4.2), aus denen die Profile lesen; ein Profil darf sie nur
/// einschränken (<c>ProfileNotes</c>).
/// </summary>
/// <param name="Query">Statusabfrage über das Netz (Knopf „Abfragen“, Abfrage vor und nach dem Druck).</param>
/// <param name="UnlimitedPrint">„Unbegrenzt“ drucken (bis der Drucker angehalten wird).</param>
/// <param name="CompressedGraphics">Komprimierte Grafik (ZPL Z64/ACS).</param>
/// <param name="PrinterCounters">Druckerzähler und Druckeruhr als Elemente.</param>
/// <param name="Rfid">RFID/NFC schreiben.</param>
/// <param name="Duplex">Doppelseitiger Druck.</param>
/// <param name="FullColor">Vollfarbe.</param>
/// <param name="RotationStep">Drehschritt der Druckerelemente in Grad (Raster: 1).</param>
public sealed record LanguageCapabilities(
    bool Query,
    bool UnlimitedPrint,
    bool CompressedGraphics,
    bool PrinterCounters,
    bool Rfid,
    bool Duplex,
    bool FullColor,
    int RotationStep)
{
    /// <summary>Nichts außer Grafik und Balken (Drehschritt 90°): die Rohsprachen außer ZPL.</summary>
    public static LanguageCapabilities None { get; } = new(false, false, false, false, false, false, false, 90);
}
