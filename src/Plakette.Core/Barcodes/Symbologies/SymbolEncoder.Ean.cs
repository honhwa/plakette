// SPDX-License-Identifier: MIT
using Plakette.Core.Model;
using Plakette.Core.Resources;
using Zx = ZXingCpp;

namespace Plakette.Core.Barcodes.Symbologies;

// EAN/UPC mit Zusatzcode, Bookland, UPC-E1: Prüfziffer, Klarschrift in Gruppen (GS1), Ruhezonen
internal static partial class SymbolEncoder
{
    /// <summary>Abstand des Zusatzcodes vom Hauptsymbol in Modulen (GS1: 7 … 12).</summary>
    internal const int AddOnGap = 9;

    private static EncodedSymbol EanUpc(Symbology main, string content, BarcodeOptions o, int addOnLength)
    {
        var (mainPart, addOn) = SplitAddOn(main, content, addOnLength);
        return EanUpcSymbol(main, mainPart, addOn, o);
    }

    /// <summary>Bookland: EAN-13 mit 978/979 und Zusatzcode (Länge aus <c>addOn</c> bzw. dem Inhalt).</summary>
    private static EncodedSymbol Bookland(string content, BarcodeOptions o)
    {
        string compact = Compact(content);
        int addOnLength = o.AddOn switch
        {
            AddOnLength.Two => 2,
            AddOnLength.Five => 5,
            _ => compact.Length switch { 14 or 15 => 2, 17 or 18 => 5, _ => 0 },
        };
        if (content.IndexOfAny([' ', '+', '|']) >= 0) addOnLength = -1;
        var (mainPart, addOn) = SplitAddOn(Symbology.Ean13, content, addOnLength);
        if (!(mainPart.StartsWith("978", StringComparison.Ordinal) || mainPart.StartsWith("979", StringComparison.Ordinal)))
            throw new BarcodeEncodeException(BarcodeStrings.Barcode_Bookland_Prefix);
        return EanUpcSymbol(Symbology.Ean13, mainPart, addOn, o);
    }

    private static string Compact(string content) =>
        content.Replace(" ", "", StringComparison.Ordinal).Replace("+", "", StringComparison.Ordinal).Replace("|", "", StringComparison.Ordinal);

    /// <summary>
    /// Trennt Hauptteil und Zusatzcode: an „ “, „+“ oder „|“, sonst nach der Länge (<paramref name="addOnLength"/> &gt; 0
    /// = fest, −1 = nur am Trenner, 0 = keiner).
    /// </summary>
    private static (string Main, string? AddOn) SplitAddOn(Symbology main, string content, int addOnLength)
    {
        int separator = content.IndexOfAny([' ', '+', '|']);
        if (addOnLength == 0 && separator < 0) return (content, null);
        string mainPart, addOn;
        if (separator >= 0)
        {
            mainPart = content[..separator];
            addOn = content[(separator + 1)..].Trim(' ', '+', '|');
        }
        else
        {
            if (content.Length <= addOnLength) throw new BarcodeEncodeException(Format(BarcodeStrings.Barcode_AddOn_Length, addOnLength, 0));
            mainPart = content[..^addOnLength];
            addOn = content[^addOnLength..];
        }
        if (BarcodeRules.Digits(addOn) is { } error) throw new BarcodeEncodeException(error);
        if (addOnLength > 0 && addOn.Length != addOnLength) throw new BarcodeEncodeException(Format(BarcodeStrings.Barcode_AddOn_Length, addOnLength, addOn.Length));
        if (addOn.Length is not (2 or 5)) throw new BarcodeEncodeException(Format(BarcodeStrings.Barcode_AddOn_Length, addOnLength > 0 ? addOnLength : 5, addOn.Length));
        return (mainPart, addOn);
    }

    private static EncodedSymbol EanUpcSymbol(Symbology main, string content, string? addOn, BarcodeOptions o)
    {
        string full;
        Zx.BarcodeFormat format;
        switch (main)
        {
            case Symbology.Ean13:
                full = EanDigits(content, 12, DesignerStrings.Barcode_Ean13_Length, o);
                format = Zx.BarcodeFormat.EAN13;
                break;
            case Symbology.Ean8:
                full = EanDigits(content, 7, DesignerStrings.Barcode_Ean8_Length, o);
                format = Zx.BarcodeFormat.EAN8;
                break;
            case Symbology.UpcA:
                full = EanDigits(content, 11, DesignerStrings.Barcode_UpcA_Length, o);
                format = Zx.BarcodeFormat.UPCA;
                break;
            default:
                full = UpcEDigits(content, main == Symbology.UpcE1 ? 1 : o.UpcENumberSystem, o);
                format = Zx.BarcodeFormat.UPCE;
                break;
        }
        var modules = ZxingCreator.Create(format, null, full, ZxingCreator.Read.Linear);
        bool[]? addOnModules = null;
        if (addOn is not null)
        {
            var extra = ZxingCreator.Create(addOn.Length == 2 ? Zx.BarcodeFormat.EAN2 : Zx.BarcodeFormat.EAN5, null, addOn, ZxingCreator.Read.Linear);
            addOnModules = new bool[extra.GetLength(1)];
            for (int x = 0; x < addOnModules.Length; x++) addOnModules[x] = extra[0, x];
        }
        string shown = o.CheckDigitInText ? full : full[..^1] + " ";
        var (left, right) = main switch
        {
            Symbology.Ean13 => (11, 7),
            Symbology.Ean8 => (7, 7),
            Symbology.UpcA => (9, 9),
            _ => (9, 7),
        };
        return new EncodedSymbol
        {
            Shape = SymbolShape.Linear,
            Modules = modules,
            Text = full + (addOn is null ? "" : " " + addOn),
            Ean = EanLayout(main, shown, o.QuietZoneMarkers),
            AddOn = addOnModules,
            AddOnText = addOn,
            QuietLeft = left,
            QuietRight = addOn is null ? right : 5,
            NativeData = main switch
            {
                Symbology.Ean13 => full[..12],
                Symbology.Ean8 => full[..7],
                Symbology.UpcA => full[..11],
                _ => full,
            },
        };
    }

    /// <summary>Ziffern mit Prüfziffer: <paramref name="dataDigits"/> → ergänzt, eine mehr → geprüft.</summary>
    private static string EanDigits(string content, int dataDigits, string lengthMessage, BarcodeOptions o)
    {
        if (BarcodeRules.Digits(content) is { } error) throw new BarcodeEncodeException(error);
        bool lengthOk = o.CheckDigitProvided ? content.Length == dataDigits + 1 : content.Length == dataDigits || content.Length == dataDigits + 1;
        if (!lengthOk) throw new BarcodeEncodeException(Format(lengthMessage, content.Length));
        string data = content[..dataDigits];
        char expected = (char)('0' + CheckDigits.Gs1(data));
        if (content.Length == dataDigits + 1 && content[^1] != expected)
            throw new BarcodeEncodeException(Format(DesignerStrings.Barcode_CheckDigitWrong, expected, content[^1]));
        return data + expected;
    }

    /// <summary>
    /// UPC-E: 6 Ziffern (Zahlensystem aus <paramref name="numberSystem"/>, sonst 0), 7 (mit Zahlensystem) oder 8 (mit
    /// Prüfziffer); Regeln der Nullunterdrückung wie 0.1. Ergebnis: Zahlensystem, sechs Ziffern, Prüfziffer.
    /// </summary>
    private static string UpcEDigits(string content, int? numberSystem, BarcodeOptions o)
    {
        if (BarcodeRules.Digits(content) is { } error) throw new BarcodeEncodeException(error);
        if (content.Length is < 6 or > 8 || (o.CheckDigitProvided && content.Length != 8))
            throw new BarcodeEncodeException(Format(DesignerStrings.Barcode_UpcE_Length, content.Length));
        char ns = content.Length == 6 ? (char)('0' + (numberSystem ?? 0)) : content[0];
        if (ns is not ('0' or '1') || (numberSystem is { } fixedNs && content.Length > 6 && ns - '0' != fixedNs))
            throw new BarcodeEncodeException(DesignerStrings.Barcode_UpcE_NumberSystem);
        string six = content.Length == 6 ? content : content.Substring(1, 6);
        if (BarcodeRules.UpcEZeroSuppression(six) is { } suppression) throw new BarcodeEncodeException(suppression);
        char expected = (char)('0' + CheckDigits.Gs1(BarcodeRules.ExpandUpcE(ns, six)));
        if (content.Length == 8 && content[7] != expected) throw new BarcodeEncodeException(Format(DesignerStrings.Barcode_CheckDigitWrong, expected, content[7]));
        return ns + six + expected;
    }

    /// <summary>Gruppen und verlängerte Striche nach GS1 (Modulbereiche relativ zum ersten Strich).</summary>
    private static EanText EanLayout(Symbology main, string digits, bool markers) => main switch
    {
        Symbology.Ean13 => new EanText(
            [(digits[..1], -7, -1), (digits[1..7], 3, 45), (digits[7..], 50, 92)],
            [(0, 3), (45, 50), (92, 95)], false, markers),
        Symbology.Ean8 => new EanText(
            [(digits[..4], 3, 31), (digits[4..], 36, 64)],
            [(0, 3), (31, 36), (64, 67)], markers, markers),
        Symbology.UpcA => new EanText(
            [(digits[..1], -7, -1), (digits[1..6], 10, 45), (digits[6..11], 50, 85), (digits[11..], 96, 102)],
            [(0, 10), (45, 50), (85, 95)], false, false),
        _ => new EanText(
            [(digits[..1], -7, -1), (digits[1..7], 3, 45), (digits[7..], 52, 58)],
            [(0, 3), (45, 51)], false, false),
    };
}
