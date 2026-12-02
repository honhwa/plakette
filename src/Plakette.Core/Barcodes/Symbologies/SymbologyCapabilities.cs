// SPDX-License-Identifier: MIT
using Plakette.Core.Model;

namespace Plakette.Core.Barcodes.Symbologies;

/// <summary>Ob und wie eine Symbologie eine Prüfziffer hat.</summary>
public enum CheckDigitSupport
{
    /// <summary>Keine Prüfziffer (oder eine, die der Benutzer nicht beeinflusst, z. B. Code 128).</summary>
    None,
    /// <summary>Optional: einbeziehen oder nicht (Code 39, Interleaved 2 of 5, Codabar, MSI).</summary>
    Optional,
    /// <summary>Immer vorhanden: berechnet oder im Inhalt mitgeliefert und geprüft (EAN/UPC, ITF-14, GS1-Schlüssel).</summary>
    Mandatory,
}

/// <summary>
/// Fähigkeiten einer Symbologie (Kapitel 14 OB-344 … OB-352): welche Einstellungen die Oberfläche anbietet und die
/// Darstellung auswertet.
/// </summary>
/// <param name="TwoDimensional">2D-Code (Modulgröße statt Höhe, keine Klarschrift).</param>
/// <param name="HumanReadable">Klarschrift möglich.</param>
/// <param name="HumanReadableAbove">Klarschrift auch oberhalb.</param>
/// <param name="CustomFont">Eigene Klarschrift-Schrift erlaubt.</param>
/// <param name="CheckDigit">Prüfziffer.</param>
/// <param name="Algorithms">Wählbare Prüfziffer-Verfahren (erstes = Standard); leer = keine Wahl.</param>
/// <param name="CheckDigitInText">Prüfziffer in der Klarschrift abschaltbar.</param>
/// <param name="Ratio">Verhältnis breit zu schmal einstellbar.</param>
/// <param name="QuietZones">Ruhezonen einstellbar.</param>
/// <param name="DescenderBars">Verlängerte Begrenzungsstriche einstellbar (EAN/UPC).</param>
/// <param name="QuietZoneMarkers">EAN-Leerraumzeichen einstellbar.</param>
/// <param name="Mask">Inhaltsmaske erlaubt.</param>
/// <param name="BearerBar">Trägerbalken einstellbar.</param>
/// <param name="InterCharacterGap">Zeichenabstand einstellbar (Code 39).</param>
/// <param name="StartStop">Start-/Stoppzeichen in der Klarschrift (Code 39).</param>
/// <param name="Hidden">In der Oberfläche nicht angeboten (keine Kodierung).</param>
public sealed record SymbologyCapabilities(
    bool TwoDimensional,
    bool HumanReadable,
    bool HumanReadableAbove,
    bool CustomFont,
    CheckDigitSupport CheckDigit,
    string[] Algorithms,
    bool CheckDigitInText,
    bool Ratio,
    bool QuietZones,
    bool DescenderBars,
    bool QuietZoneMarkers,
    bool Mask,
    bool BearerBar,
    bool InterCharacterGap,
    bool StartStop,
    bool Hidden)
{
    /// <summary>Die Fähigkeiten einer Symbologie.</summary>
    public static SymbologyCapabilities Of(Symbology symbology)
    {
        bool twoD = BarcodeEncoder.IsTwoDimensional(symbology);
        bool ratio = BarcodeEncoder.UsesRatio(symbology);
        bool ean = symbology is Symbology.Ean13 or Symbology.Ean8 or Symbology.UpcA or Symbology.UpcE or Symbology.UpcE1 or Symbology.Bookland
            or Symbology.Ean13Plus2 or Symbology.Ean13Plus5 or Symbology.Ean8Plus2 or Symbology.Ean8Plus5 or Symbology.UpcAPlus2
            or Symbology.UpcAPlus5 or Symbology.UpcEPlus2 or Symbology.UpcEPlus5;
        bool code39 = symbology is Symbology.Code39 or Symbology.Code39FullAscii or Symbology.Code39TriOptic;
        bool gs1Key = symbology is Symbology.Ean14 or Symbology.Dun14 or Symbology.UpcCaseCode or Symbology.Sscc or Symbology.Sscc18
            or Symbology.Itf14 or Symbology.Itf16 or Symbology.Gs1DataBar or Symbology.Gs1DataBarExpandedStacked;
        bool postal = symbology is Symbology.Postnet or Symbology.Planet or Symbology.RoyalMail4State or Symbology.Kix;
        var check = symbology switch
        {
            Symbology.Code39 or Symbology.Code39FullAscii or Symbology.Code39TriOptic or Symbology.Interleaved2of5 or Symbology.Codabar
                or Symbology.Msi => CheckDigitSupport.Optional,
            _ when ean || gs1Key || symbology is Symbology.Code32 or Symbology.Postnet or Symbology.Planet or Symbology.Plessey
                or Symbology.Gs1_128 => CheckDigitSupport.Mandatory,
            _ => CheckDigitSupport.None,
        };
        string[] algorithms = symbology switch
        {
            Symbology.Msi => [CheckDigits.Luhn, CheckDigits.Mod1010, CheckDigits.Mod11, CheckDigits.Mod1110],
            Symbology.Codabar => [CheckDigits.Mod16, CheckDigits.Mod7],
            _ when code39 => [CheckDigits.Mod43],
            Symbology.Interleaved2of5 or Symbology.Itf14 or Symbology.Itf16 => [CheckDigits.Mod10],
            Symbology.Plessey => [CheckDigits.PlesseyCrc],
            _ => [],
        };
        // SSCC (GS1-128-Basis) ohne Klarschrift (OB-453); DUN-14, ITF-14/16, UPC Case Code und DataBar nur unten
        bool humanReadable = !twoD && symbology is not (Symbology.Sscc or Symbology.IntelligentMail);
        return new SymbologyCapabilities(
            TwoDimensional: twoD,
            HumanReadable: humanReadable,
            HumanReadableAbove: humanReadable && symbology is not (Symbology.Dun14 or Symbology.Itf14 or Symbology.Itf16 or Symbology.UpcCaseCode
                or Symbology.Gs1DataBar or Symbology.Gs1DataBarExpandedStacked),
            CustomFont: !twoD && symbology != Symbology.Gs1_128,
            CheckDigit: check,
            Algorithms: algorithms,
            CheckDigitInText: check != CheckDigitSupport.None && !postal || symbology is Symbology.Postnet or Symbology.Planet,
            Ratio: ratio,
            QuietZones: symbology is not (Symbology.Itf14 or Symbology.Itf16),
            DescenderBars: ean,
            QuietZoneMarkers: symbology is Symbology.Ean13 or Symbology.Ean8 or Symbology.Ean13Plus2 or Symbology.Ean13Plus5
                or Symbology.Ean8Plus2 or Symbology.Ean8Plus5 or Symbology.Bookland,
            Mask: !ean && symbology is not (Symbology.Code32 or Symbology.Pharmacode),
            BearerBar: !twoD && !postal,
            InterCharacterGap: code39 || symbology == Symbology.Code32,
            StartStop: code39,
            Hidden: !BarcodeEncoder.IsSupported(symbology));
    }
}
