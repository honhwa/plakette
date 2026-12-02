// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Text;
using Plakette.Core.Model;
using Plakette.Core.Resources;
using Zx = ZXingCpp;

namespace Plakette.Core.Barcodes.Symbologies;

/// <summary>
/// Kodiert jeden Barcode-Typ aus §4.7 zu einem <see cref="EncodedSymbol"/>: Inhalt prüfen (Zeichen, Längen,
/// Prüfziffern nach <see cref="BarcodeOptions"/>), Module erzeugen (zxing-cpp oder eigener Kodierer), Klarschrift und
/// Ruhezonen der Symbologie festlegen. Wirft <see cref="BarcodeEncodeException"/> mit übersetzter Meldung.
/// </summary>
internal static partial class SymbolEncoder
{
    /// <summary>Kodiert; der Inhalt ist nicht leer und frei von einzelnen Surrogaten (prüft der Aufrufer).</summary>
    public static EncodedSymbol Encode(Symbology symbology, string content, BarcodeOptions o) => EncodePrepared(symbology,
        FunctionCharacters.Prepare(symbology, content), o);

    private static EncodedSymbol EncodePrepared(Symbology symbology, string content, BarcodeOptions o) => symbology switch
    {
        Symbology.Code128 => Code128Auto(content, o),
        Symbology.Code128A => Code128Fixed('A', content),
        Symbology.Code128B => Code128Fixed('B', content),
        Symbology.Code128C => Code128Fixed('C', content),
        Symbology.Gs1_128 => Gs1_128(content, o, showText: true),
        Symbology.Ean14 or Symbology.Dun14 or Symbology.UpcCaseCode => Gtin14(content, o),
        Symbology.Sscc => Sscc(content, o, showText: false),
        Symbology.Sscc18 => Sscc(content, o, showText: true),
        Symbology.Code39 or Symbology.Code39TriOptic => Code39(content, o, fullAscii: false),
        Symbology.Code39FullAscii => Code39(content, o, fullAscii: true),
        Symbology.Code32 => Code32(content, o),
        Symbology.Code93 => Code93(content),
        Symbology.Ean13 or Symbology.Ean8 or Symbology.UpcA or Symbology.UpcE or Symbology.UpcE1 => EanUpc(symbology, content, o, 0),
        Symbology.Ean13Plus2 => EanUpc(Symbology.Ean13, content, o, 2),
        Symbology.Ean13Plus5 => EanUpc(Symbology.Ean13, content, o, 5),
        Symbology.Ean8Plus2 => EanUpc(Symbology.Ean8, content, o, 2),
        Symbology.Ean8Plus5 => EanUpc(Symbology.Ean8, content, o, 5),
        Symbology.UpcAPlus2 => EanUpc(Symbology.UpcA, content, o, 2),
        Symbology.UpcAPlus5 => EanUpc(Symbology.UpcA, content, o, 5),
        Symbology.UpcEPlus2 => EanUpc(Symbology.UpcE, content, o, 2),
        Symbology.UpcEPlus5 => EanUpc(Symbology.UpcE, content, o, 5),
        Symbology.Bookland => Bookland(content, o),
        Symbology.Interleaved2of5 => Itf(content, o, 0),
        Symbology.Itf14 => Itf(content, o, 14),
        Symbology.Itf16 => Itf(content, o, 16),
        Symbology.Codabar => Codabar(content, o),
        Symbology.Msi => Msi(content, o),
        Symbology.Plessey => Plessey(content, o),
        Symbology.Pharmacode => Linear(OwnEncoders.Pharmacode(content), ratio: false, quiet: 10),
        Symbology.Postnet => Postal(OwnEncoders.PostnetPlanet(content, planet: false, o.CheckDigitProvided), halfBars: true, o),
        Symbology.Planet => Postal(OwnEncoders.PostnetPlanet(content, planet: true, o.CheckDigitProvided), halfBars: true, o),
        Symbology.RoyalMail4State => Postal(OwnEncoders.Royal(content, kix: false), halfBars: false, o),
        Symbology.Kix => Postal(OwnEncoders.Royal(content, kix: true), halfBars: false, o),
        Symbology.Gs1DataBar => DataBar(o.DataBarType, content, o),
        Symbology.Gs1DataBarExpandedStacked => DataBar(DataBarType.ExpandedStacked, content, o),
        _ => EncodeMatrix(symbology, content, o),
    };

    // ---------------- Code 128 ----------------

    private static EncodedSymbol Code128Auto(string content, BarcodeOptions o)
    {
        switch (o.Code128Mode)
        {
            case Code128Mode.A: return Code128Fixed('A', content);
            case Code128Mode.B: return Code128Fixed('B', content);
            case Code128Mode.C: return Code128Fixed('C', content);
            case Code128Mode.Manual:
            {
                var manual = Code128.EncodeManual(content);
                if (manual.Error is { } error) throw new BarcodeEncodeException(error);
                return Code128Symbol(manual.Values!, Printable(ManualText(content)), quiet: 10);
            }
        }
        if (FunctionCharacters.Contains(content))
        {
            // Funktionszeichen kodiert die Bibliothek nicht aus Text: eigene automatische Codesatzwahl
            var auto = Code128.EncodeAuto(content);
            if (auto.Error is { } autoError) throw new BarcodeEncodeException(autoError);
            return Code128Symbol(auto.Values!, Printable(content), quiet: 10);
        }
        if (BarcodeRules.Ascii(content) is { } ascii) throw new BarcodeEncodeException(ascii);
        var modules = ZxingCreator.Create(Zx.BarcodeFormat.Code128, null, content, ZxingCreator.Read.Linear);
        return FromCode128Modules(modules, Printable(content));
    }

    private static EncodedSymbol Code128Fixed(char set, string content)
    {
        var fixedSet = Code128.EncodeFixed(set, content);
        if (fixedSet.Error is { } error) throw new BarcodeEncodeException(error);
        return Code128Symbol(fixedSet.Values!, Printable(content), quiet: 10);
    }

    /// <summary>Symbol aus Code-128-Modulen der Bibliothek; die Zeichen werden für <c>^BC</c> zurückgerechnet.</summary>
    private static EncodedSymbol FromCode128Modules(bool[,] modules, string? text)
    {
        var row = new bool[modules.GetLength(1)];
        for (int x = 0; x < row.Length; x++) row[x] = modules[0, x];
        return new EncodedSymbol
        {
            Shape = SymbolShape.Linear,
            Modules = modules,
            Text = text,
            QuietLeft = 10,
            QuietRight = 10,
            Code128Symbols = Code128.Decode(row),
        };
    }

    private static EncodedSymbol Code128Symbol(int[] symbols, string? text, int quiet) => new()
    {
        Shape = SymbolShape.Linear,
        Modules = EncodedSymbol.OneRow(Code128.Modules(symbols)),
        Text = text,
        QuietLeft = quiet,
        QuietRight = quiet,
        Code128Symbols = symbols,
    };

    /// <summary>Klarschrift der manuellen Kodierung: Umschaltfolgen weg, „&gt;&lt;“ → „&gt;“.</summary>
    private static string ManualText(string content)
    {
        var sb = new StringBuilder(content.Length);
        for (int i = 0; i < content.Length; i++)
        {
            if (content[i] == '>' && i + 1 < content.Length)
            {
                if (content[i + 1] == '<') sb.Append('>');
                i++;
                continue;
            }
            sb.Append(content[i]);
        }
        return sb.ToString();
    }

    // ---------------- GS1-128 und Typen auf GS1-128-Basis ----------------

    private static EncodedSymbol Gs1_128(string content, BarcodeOptions o, bool showText)
    {
        content = Gs1.CompleteCheckDigits(FunctionCharacters.Gs1Brackets(content), o.CheckDigit && !o.CheckDigitProvided);
        if (BarcodeRules.Gs1(content) is { } error) throw new BarcodeEncodeException(error);
        var modules = ZxingCreator.Create(Zx.BarcodeFormat.Code128, "gs1", content, ZxingCreator.Read.Linear);
        var symbol = FromCode128Modules(modules, showText ? content : null);
        return With(symbol, native: content);
    }

    /// <summary>EAN-14, DUN-14, UPC Case Code: GTIN-14 (13 Ziffern + Prüfziffer) als GS1-128 mit (01).</summary>
    private static EncodedSymbol Gtin14(string content, BarcodeOptions o)
    {
        string digits = StripAi(content, "01");
        string gtin = KeyWithCheck(digits, 14, o);
        string element = "(01)" + gtin;
        string text = o.CheckDigitInText ? element : element[..^1];
        return Gs1_128Prepared(element, text);
    }

    private static EncodedSymbol Sscc(string content, BarcodeOptions o, bool showText)
    {
        string digits = StripAi(content, "00");
        string sscc = KeyWithCheck(digits, 18, o);
        string element = "(00)" + sscc;
        string? text = showText ? (o.CheckDigitInText ? element : element[..^1]) : null;
        return Gs1_128Prepared(element, text);
    }

    private static EncodedSymbol Gs1_128Prepared(string element, string? text)
    {
        if (BarcodeRules.Gs1(element) is { } error) throw new BarcodeEncodeException(error);
        var modules = ZxingCreator.Create(Zx.BarcodeFormat.Code128, "gs1", element, ZxingCreator.Read.Linear);
        return With(FromCode128Modules(modules, text), native: element);
    }

    /// <summary>„(01)…“ oder „01…“ am Anfang weg (der Typ setzt den Datenbezeichner selbst).</summary>
    private static string StripAi(string content, string ai)
    {
        string trimmed = content.Replace(" ", "", StringComparison.Ordinal);
        if (trimmed.StartsWith("(" + ai + ")", StringComparison.Ordinal)) return trimmed[(ai.Length + 2)..];
        return trimmed;
    }

    /// <summary>
    /// Schlüssel mit Prüfziffer: <paramref name="length"/> − 1 Ziffern → Prüfziffer ergänzt; <paramref name="length"/>
    /// Ziffern → geprüft. Sonst ein Fehler.
    /// </summary>
    private static string KeyWithCheck(string digits, int length, BarcodeOptions o)
    {
        if (BarcodeRules.Digits(digits) is { } error) throw new BarcodeEncodeException(error);
        if (digits.Length == length - 1 && !o.CheckDigitProvided) return digits + (char)('0' + CheckDigits.Gs1(digits));
        if (digits.Length != length)
            throw new BarcodeEncodeException(Format(BarcodeStrings.Barcode_Key_Length, length - 1, length, digits.Length));
        char expected = (char)('0' + CheckDigits.Gs1(digits[..^1]));
        if (digits[^1] != expected) throw new BarcodeEncodeException(Format(DesignerStrings.Barcode_CheckDigitWrong, expected, digits[^1]));
        return digits;
    }

    // ---------------- Code 39 und Code 32 ----------------

    private static EncodedSymbol Code39(string content, BarcodeOptions o, bool fullAscii)
    {
        string data = content;
        if (fullAscii)
        {
            if (BarcodeRules.Ascii(content) is { } ascii) throw new BarcodeEncodeException(ascii);
            data = Code39Extended.Expand(content);
        }
        else if (BarcodeRules.Code39Characters(content) is { } error) throw new BarcodeEncodeException(error);

        string? check = null;
        if (o.CheckDigitProvided && o.CheckDigit)
        {
            if (data.Length < 2) throw new BarcodeEncodeException(DesignerStrings.Barcode_Empty);
            char expected = CheckDigits.Code39(data[..^1]);
            if (data[^1] != expected) throw new BarcodeEncodeException(Format(DesignerStrings.Barcode_CheckDigitWrong, expected, data[^1]));
            check = data[^1].ToString();
            data = data[..^1];
        }
        else if (o.CheckDigit)
        {
            if (o.CheckDigitAlgorithm is { } algorithm && algorithm != CheckDigits.Mod43)
                throw new BarcodeEncodeException(Format(BarcodeStrings.Barcode_Algorithm_Unknown, algorithm));
            check = CheckDigits.Code39(data).ToString();
        }
        string encoded = data + (check ?? "");
        var modules = ZxingCreator.Create(Zx.BarcodeFormat.Code39Std, null, encoded, ZxingCreator.Read.Linear);
        string visible = (fullAscii ? content : data) + (check is not null && o.CheckDigitInText ? check : "");
        if (o.ShowStartStop) visible = "*" + visible + "*";
        return new EncodedSymbol
        {
            Shape = SymbolShape.Linear,
            Modules = modules,
            UsesRatio = true,
            CharacterGaps = Code39Gaps(encoded.Length + 2),
            Text = Printable(visible),
            QuietLeft = 10,
            QuietRight = 10,
            NativeData = encoded,
        };
    }

    /// <summary>Stellen der Zeichenzwischenräume: nach je neun Elementen eines Zeichens eine schmale Lücke.</summary>
    private static int[] Code39Gaps(int characters)
    {
        var gaps = new int[Math.Max(0, characters - 1)];
        for (int i = 0; i < gaps.Length; i++) gaps[i] = i * 10 + 9;
        return gaps;
    }

    /// <summary>Zeichen von Code 32 (Basis 32 ohne Vokale).</summary>
    private const string Code32Charset = "0123456789BCDFGHJKLMNPQRSTUVWXYZ";

    /// <summary>
    /// Code 32 (italienischer Pharmacode): 8 Ziffern + Prüfziffer (ergänzt oder geprüft) als Zahl zur Basis 32 mit sechs
    /// Zeichen in Code 39; Klarschrift „A“ + neun Ziffern.
    /// </summary>
    private static EncodedSymbol Code32(string content, BarcodeOptions o)
    {
        string digits = content.StartsWith('A') ? content[1..] : content;
        if (BarcodeRules.Digits(digits) is { } error) throw new BarcodeEncodeException(error);
        if (digits.Length == 8) digits += (char)('0' + CheckDigits.Code32(digits));
        else if (digits.Length == 9)
        {
            char expected = (char)('0' + CheckDigits.Code32(digits[..8]));
            if (digits[8] != expected) throw new BarcodeEncodeException(Format(DesignerStrings.Barcode_CheckDigitWrong, expected, digits[8]));
        }
        else throw new BarcodeEncodeException(Format(BarcodeStrings.Barcode_Key_Length, 8, 9, digits.Length));
        long value = long.Parse(digits, CultureInfo.InvariantCulture);
        var chars = new char[6];
        for (int i = 5; i >= 0; i--)
        {
            chars[i] = Code32Charset[(int)(value % 32)];
            value /= 32;
        }
        string encoded = new(chars);
        var modules = ZxingCreator.Create(Zx.BarcodeFormat.Code39Std, null, encoded, ZxingCreator.Read.Linear);
        return new EncodedSymbol
        {
            Shape = SymbolShape.Linear,
            Modules = modules,
            UsesRatio = true,
            CharacterGaps = Code39Gaps(8),
            Text = "A" + (o.CheckDigitInText ? digits : digits[..8]),
            QuietLeft = 10,
            QuietRight = 10,
            NativeData = encoded,
        };
    }

    // ---------------- Code 93 ----------------

    private static EncodedSymbol Code93(string content)
    {
        if (BarcodeRules.Ascii(content) is { } error) throw new BarcodeEncodeException(error);
        var modules = ZxingCreator.Create(Zx.BarcodeFormat.Code93, null, content, ZxingCreator.Read.Linear);
        return new EncodedSymbol { Shape = SymbolShape.Linear, Modules = modules, Text = Printable(content), QuietLeft = 10, QuietRight = 10 };
    }

    // ---------------- Interleaved 2 of 5, ITF-14, ITF-16 ----------------

    private static EncodedSymbol Itf(string content, BarcodeOptions o, int fixedLength)
    {
        if (BarcodeRules.Digits(content) is { } error) throw new BarcodeEncodeException(error);
        string data;
        string text;
        if (fixedLength > 0)
        {
            data = KeyWithCheck(content, fixedLength, o);
            text = o.CheckDigitInText ? data : data[..^1];
        }
        else if (o.CheckDigit && o.CheckDigitProvided)
        {
            if (content.Length % 2 != 0) throw new BarcodeEncodeException(Format(DesignerStrings.Barcode_Itf_Even, content.Length));
            char expected = (char)('0' + CheckDigits.Gs1(content[..^1]));
            if (content[^1] != expected) throw new BarcodeEncodeException(Format(DesignerStrings.Barcode_CheckDigitWrong, expected, content[^1]));
            data = content;
            text = o.CheckDigitInText ? data : data[..^1];
        }
        else if (o.CheckDigit)
        {
            if (content.Length % 2 == 0) throw new BarcodeEncodeException(Format(DesignerStrings.Barcode_Itf_OddWithCheckDigit, content.Length));
            data = content + (char)('0' + CheckDigits.Gs1(content));
            text = o.CheckDigitInText ? data : content;
        }
        else
        {
            if (content.Length % 2 != 0) throw new BarcodeEncodeException(Format(DesignerStrings.Barcode_Itf_Even, content.Length));
            data = content;
            text = content;
        }
        var modules = ZxingCreator.Create(Zx.BarcodeFormat.ITF, null, data, ZxingCreator.Read.Linear);
        return new EncodedSymbol { Shape = SymbolShape.Linear, Modules = modules, UsesRatio = true, Text = text, QuietLeft = 10, QuietRight = 10, NativeData = data };
    }

    // ---------------- Codabar ----------------

    private static EncodedSymbol Codabar(string content, BarcodeOptions o)
    {
        if (BarcodeRules.CodabarCheck(content) is { } error) throw new BarcodeEncodeException(error);
        string upper = content.ToUpperInvariant();
        string data = upper;
        string? check = null;
        string algorithm = o.CheckDigitAlgorithm ?? CheckDigits.Mod16;
        if (algorithm is not (CheckDigits.Mod16 or CheckDigits.Mod7)) throw new BarcodeEncodeException(Format(BarcodeStrings.Barcode_Algorithm_Unknown, algorithm));
        if (o.CheckDigit && o.CheckDigitProvided)
        {
            if (upper.Length < 4) throw new BarcodeEncodeException(DesignerStrings.Barcode_Codabar_NoData);
            string without = upper[..^2] + upper[^1];
            char expected = CodabarCheck(without, algorithm);
            if (upper[^2] != expected) throw new BarcodeEncodeException(Format(DesignerStrings.Barcode_CheckDigitWrong, expected, upper[^2]));
            check = expected.ToString();
            data = upper;
        }
        else if (o.CheckDigit)
        {
            char c = CodabarCheck(upper, algorithm);
            check = c.ToString();
            data = upper[..^1] + c + upper[^1];
        }
        var modules = ZxingCreator.Create(Zx.BarcodeFormat.Codabar, null, data, ZxingCreator.Read.Linear);
        string text = check is not null && !o.CheckDigitInText ? data.Remove(data.Length - 2, 1) : data;
        return new EncodedSymbol { Shape = SymbolShape.Linear, Modules = modules, UsesRatio = true, Text = text, QuietLeft = 10, QuietRight = 10, NativeData = data };
    }

    private static char CodabarCheck(string withStartStop, string algorithm) => algorithm == CheckDigits.Mod7
        ? CheckDigits.Codabar7(new string(withStartStop[1..^1].Where(char.IsAsciiDigit).ToArray()))
        : CheckDigits.Codabar16(withStartStop);

    // ---------------- MSI, Plessey, Pharmacode, Post ----------------

    private static EncodedSymbol Msi(string content, BarcodeOptions o)
    {
        string algorithm = o.CheckDigitAlgorithm ?? CheckDigits.Luhn;
        if (algorithm is not (CheckDigits.Luhn or CheckDigits.Mod10 or CheckDigits.Mod1010 or CheckDigits.Mod11 or CheckDigits.Mod1110))
            throw new BarcodeEncodeException(Format(BarcodeStrings.Barcode_Algorithm_Unknown, algorithm));
        if (algorithm == CheckDigits.Mod10) algorithm = CheckDigits.Luhn;
        var result = OwnEncoders.Msi(content, algorithm, o.CheckDigit, o.CheckDigitProvided);
        if (result.Error is { } error) throw new BarcodeEncodeException(error);
        string text = result.Text!;
        if (o.CheckDigit && !o.CheckDigitInText) text = text[..^(algorithm is CheckDigits.Mod1010 or CheckDigits.Mod1110 ? 2 : 1)];
        return new EncodedSymbol
        {
            Shape = SymbolShape.Linear,
            Modules = EncodedSymbol.OneRow(result.Modules!),
            UsesRatio = true,
            Text = text,
            QuietLeft = 12,
            QuietRight = 12,
            NativeData = content,
        };
    }

    private static EncodedSymbol Plessey(string content, BarcodeOptions o)
    {
        if (o.CheckDigitAlgorithm is { } algorithm && algorithm != CheckDigits.PlesseyCrc)
            throw new BarcodeEncodeException(Format(BarcodeStrings.Barcode_Algorithm_Unknown, algorithm));
        var result = OwnEncoders.Plessey(content, appendCrc: true);
        if (result.Error is { } error) throw new BarcodeEncodeException(error);
        string text = o.CheckDigitInText ? result.Text! : result.Text![..^2];
        return new EncodedSymbol
        {
            Shape = SymbolShape.Linear,
            Modules = EncodedSymbol.OneRow(result.Modules!),
            UsesRatio = true,
            Text = text,
            QuietLeft = 12,
            QuietRight = 12,
            NativeData = content.ToUpperInvariant(),
        };
    }

    private static EncodedSymbol Linear(OwnEncoders.Linear result, bool ratio, int quiet)
    {
        if (result.Error is { } error) throw new BarcodeEncodeException(error);
        return new EncodedSymbol
        {
            Shape = SymbolShape.Linear,
            Modules = EncodedSymbol.OneRow(result.Modules!),
            UsesRatio = ratio,
            Text = result.Text,
            QuietLeft = quiet,
            QuietRight = quiet,
        };
    }

    private static EncodedSymbol Postal(OwnEncoders.Linear result, bool halfBars, BarcodeOptions o)
    {
        if (result.Error is { } error) throw new BarcodeEncodeException(error);
        string text = result.Text!;
        if (!o.CheckDigitInText && halfBars) text = text[..^1];
        return new EncodedSymbol
        {
            Shape = SymbolShape.Postal,
            Bars = result.Bars,
            HalfBars = halfBars,
            Text = text,
            QuietLeft = 10,
            QuietRight = 10,
            NativeData = halfBars ? result.Text![..^1] : result.Text,
        };
    }

    // ---------------- GS1 DataBar ----------------

    private static EncodedSymbol DataBar(DataBarType type, string content, BarcodeOptions o)
    {
        switch (type)
        {
            case DataBarType.Omnidirectional:
            case DataBarType.Truncated:
            case DataBarType.Stacked:
            case DataBarType.StackedOmnidirectional:
            case DataBarType.Limited:
            {
                string digits = StripAi(content, "01");
                string gtin = KeyWithCheck(digits, 14, o);
                if (type == DataBarType.Limited && gtin[0] is not ('0' or '1'))
                    throw new BarcodeEncodeException(BarcodeStrings.Barcode_DataBarLimited_Indicator);
                var format = type switch
                {
                    DataBarType.Stacked => Zx.BarcodeFormat.DataBarStk,
                    DataBarType.StackedOmnidirectional => Zx.BarcodeFormat.DataBarStkOmni,
                    DataBarType.Limited => Zx.BarcodeFormat.DataBarLtd,
                    _ => Zx.BarcodeFormat.DataBarOmni,
                };
                bool stacked = type is DataBarType.Stacked or DataBarType.StackedOmnidirectional;
                var modules = ZxingCreator.Create(format, null, gtin[..13], stacked ? ZxingCreator.Read.Matrix : ZxingCreator.Read.Linear);
                string text = "(01)" + (o.CheckDigitInText ? gtin : gtin[..^1]);
                return new EncodedSymbol
                {
                    Shape = stacked ? SymbolShape.Matrix : SymbolShape.Linear,
                    Modules = modules,
                    Text = text,
                    QuietLeft = 1,
                    QuietRight = 1,
                    QuietAround = 1,
                    NativeData = gtin[..13],
                };
            }
            case DataBarType.Expanded:
            case DataBarType.ExpandedStacked:
            {
                string element = Gs1.CompleteCheckDigits(content, o.CheckDigit && !o.CheckDigitProvided);
                if (BarcodeRules.Gs1(element) is { } error) throw new BarcodeEncodeException(error);
                bool stacked = type == DataBarType.ExpandedStacked;
                string? options = stacked ? "columns=" + Math.Clamp(o.DataBarSegmentsPerRow / 2, 1, 11).ToString(CultureInfo.InvariantCulture) : null;
                var modules = ZxingCreator.Create(stacked ? Zx.BarcodeFormat.DataBarExpStk : Zx.BarcodeFormat.DataBarExp, options, element,
                    stacked ? ZxingCreator.Read.Matrix : ZxingCreator.Read.Linear);
                return new EncodedSymbol
                {
                    Shape = stacked ? SymbolShape.Matrix : SymbolShape.Linear,
                    Modules = modules,
                    Text = element,
                    QuietLeft = 1,
                    QuietRight = 1,
                    QuietAround = 1,
                    NativeData = element,
                };
            }
            default:
                // Composite-Varianten: der 2D-Anteil lässt sich nicht erzeugen (RenderSupport meldet das vorher)
                throw new BarcodeEncodeException(Format(DesignerStrings.Render_PropertyNotYetSupported, "dataBarType"));
        }
    }

    // ---------------- Hilfen ----------------

    private static EncodedSymbol With(EncodedSymbol symbol, string native) => new()
    {
        Shape = symbol.Shape,
        Modules = symbol.Modules,
        Text = symbol.Text,
        QuietLeft = symbol.QuietLeft,
        QuietRight = symbol.QuietRight,
        Code128Symbols = symbol.Code128Symbols,
        NativeData = native,
    };

    /// <summary>Steuerzeichen der Klarschrift als Leerzeichen; Funktionszeichen (FNC1 … FNC4) erscheinen nicht.</summary>
    internal static string Printable(string content)
    {
        var sb = new StringBuilder(content.Length);
        foreach (char c in content)
        {
            if (Data.SpecialCharacters.IsFunctionCharacter(c)) continue;
            sb.Append(char.IsControl(c) ? ' ' : c);
        }
        return sb.ToString();
    }

    private static string Format(string pattern, params object[] args) => string.Format(CultureInfo.CurrentCulture, pattern, args);
}
