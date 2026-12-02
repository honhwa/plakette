// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Text;

namespace Plakette.Core.Rendering;

/// <summary>
/// Vereinfachter Unicode-Bidi-Algorithmus (UAX #9) für eine Zeile: Richtungsklassen aus Schriftbereichen und
/// Unicode-Kategorien, schwache Typen (W1 … W7), Neutrale (N1, N2), implizite Ebenen (I1, I2), Leerraum am Zeilenende
/// (L1) und Umordnen (L2) – ohne explizite Einbettungen und Isolate (U+202A … U+2069 gelten als neutral). Die Ebene des
/// Absatzes kommt vom Objekt (<c>rightToLeft</c>), nicht aus dem ersten starken Zeichen.
/// </summary>
internal static class Bidi
{
    /// <summary>Richtungsklassen (UAX #9, Tabelle 4), soweit sie hier vorkommen.</summary>
    internal enum Class : byte { L, R, AL, EN, AN, ES, ET, CS, NSM, BN, B, S, WS, ON }

    /// <summary>Ein Lauf gleicher Ebene: Bereich im Text (UTF-16) und Ebene (ungerade = rechts nach links).</summary>
    internal readonly record struct Run(int Start, int Length, int Level)
    {
        /// <summary>Rechts nach links.</summary>
        public bool RightToLeft => (Level & 1) == 1;
    }

    /// <summary>Braucht <paramref name="text"/> den Algorithmus (Zeichen von rechts nach links)?</summary>
    public static bool HasRightToLeft(string text)
    {
        foreach (var rune in text.EnumerateRunes())
        {
            var c = Classify(rune.Value);
            if (c is Class.R or Class.AL or Class.AN) return true;
        }
        return false;
    }

    /// <summary>
    /// Die Läufe einer Zeile in sichtbarer Reihenfolge (von links nach rechts); <paramref name="rightToLeft"/> = Absatz
    /// von rechts nach links (Ebene 1).
    /// </summary>
    public static IReadOnlyList<Run> VisualRuns(string text, bool rightToLeft)
    {
        int baseLevel = rightToLeft ? 1 : 0;
        if (text.Length == 0) return [];
        if (!rightToLeft && !HasRightToLeft(text)) return [new Run(0, text.Length, 0)];

        // Klassen je UTF-16-Einheit (die zweite Hälfte eines Ersatzpaares wie die erste)
        var classes = new Class[text.Length];
        for (int i = 0; i < text.Length; i++)
        {
            if (char.IsLowSurrogate(text[i]) && i > 0 && char.IsHighSurrogate(text[i - 1]))
            {
                classes[i] = classes[i - 1];
                continue;
            }
            int cp = char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1])
                ? char.ConvertToUtf32(text[i], text[i + 1]) : text[i];
            classes[i] = Classify(cp);
        }
        var original = (Class[])classes.Clone();
        var sos = baseLevel == 1 ? Class.R : Class.L;

        // W1: NSM übernimmt die Klasse davor; BN wird übergangen (wie NSM behandelt)
        for (int i = 0; i < classes.Length; i++)
            if (classes[i] is Class.NSM or Class.BN) classes[i] = i == 0 ? sos : classes[i - 1];
        // W2: EN nach AL → AN; W3: AL → R
        var lastStrong = sos;
        for (int i = 0; i < classes.Length; i++)
        {
            var c = classes[i];
            if (c is Class.L or Class.R or Class.AL) lastStrong = c;
            else if (c == Class.EN && lastStrong == Class.AL) classes[i] = Class.AN;
        }
        for (int i = 0; i < classes.Length; i++)
            if (classes[i] == Class.AL) classes[i] = Class.R;
        // W4: einzelnes ES/CS zwischen gleichen Zahlen
        for (int i = 1; i + 1 < classes.Length; i++)
        {
            var c = classes[i];
            if (c == Class.ES && classes[i - 1] == Class.EN && classes[i + 1] == Class.EN) classes[i] = Class.EN;
            else if (c == Class.CS && classes[i - 1] == Class.EN && classes[i + 1] == Class.EN) classes[i] = Class.EN;
            else if (c == Class.CS && classes[i - 1] == Class.AN && classes[i + 1] == Class.AN) classes[i] = Class.AN;
        }
        // W5: ET neben EN → EN
        for (int i = 0; i < classes.Length; i++)
        {
            if (classes[i] != Class.ET) continue;
            int end = i;
            while (end < classes.Length && classes[end] == Class.ET) end++;
            bool nearNumber = (i > 0 && classes[i - 1] == Class.EN) || (end < classes.Length && classes[end] == Class.EN);
            if (nearNumber)
                for (int k = i; k < end; k++) classes[k] = Class.EN;
            i = end - 1;
        }
        // W6: übrige Trenner → ON
        for (int i = 0; i < classes.Length; i++)
            if (classes[i] is Class.ES or Class.ET or Class.CS) classes[i] = Class.ON;
        // W7: EN nach L → L
        lastStrong = sos;
        for (int i = 0; i < classes.Length; i++)
        {
            var c = classes[i];
            if (c is Class.L or Class.R) lastStrong = c;
            else if (c == Class.EN && lastStrong == Class.L) classes[i] = Class.L;
        }
        // N1/N2: Neutrale zwischen gleicher Richtung bekommen sie, sonst die des Absatzes
        var eos = sos;
        for (int i = 0; i < classes.Length; i++)
        {
            if (!IsNeutral(classes[i])) continue;
            int end = i;
            while (end < classes.Length && IsNeutral(classes[end])) end++;
            var before = i == 0 ? sos : Strong(classes[i - 1]);
            var after = end >= classes.Length ? eos : Strong(classes[end]);
            var resolved = before == after ? before : (baseLevel == 1 ? Class.R : Class.L);
            for (int k = i; k < end; k++) classes[k] = resolved;
            i = end - 1;
        }
        // I1/I2: Ebenen
        var levels = new int[classes.Length];
        for (int i = 0; i < classes.Length; i++)
        {
            var c = classes[i];
            levels[i] = baseLevel == 0
                ? c switch { Class.R => 1, Class.AN or Class.EN => 2, _ => 0 }
                : c switch { Class.L or Class.EN or Class.AN => 2, _ => 1 };
        }
        // L1: Leerraum am Ende und vor Tabulatoren auf die Ebene des Absatzes
        for (int i = levels.Length - 1; i >= 0 && original[i] is Class.WS or Class.S or Class.BN or Class.B; i--) levels[i] = baseLevel;

        // Läufe gleicher Ebene (logische Reihenfolge), dann L2: von der höchsten Ebene bis zur kleinsten ungeraden umkehren
        var runs = new List<Run>();
        int start = 0;
        for (int i = 1; i <= levels.Length; i++)
        {
            if (i < levels.Length && levels[i] == levels[start]) continue;
            runs.Add(new Run(start, i - start, levels[start]));
            start = i;
        }
        int highest = runs.Max(r => r.Level);
        int lowestOdd = runs.Where(r => (r.Level & 1) == 1).Select(r => r.Level).DefaultIfEmpty(highest + 1).Min();
        for (int level = highest; level >= lowestOdd; level--)
        {
            for (int i = 0; i < runs.Count; i++)
            {
                if (runs[i].Level < level) continue;
                int end = i;
                while (end < runs.Count && runs[end].Level >= level) end++;
                runs.Reverse(i, end - i);
                i = end - 1;
            }
        }
        return runs;
    }

    private static bool IsNeutral(Class c) => c is Class.B or Class.S or Class.WS or Class.ON;

    /// <summary>Starke Richtung für N1: Zahlen zählen als rechts nach links.</summary>
    private static Class Strong(Class c) => c is Class.L ? Class.L : Class.R;

    /// <summary>Richtungsklasse eines Unicode-Zeichens (vereinfacht nach Schriftbereichen und Kategorien).</summary>
    internal static Class Classify(int cp)
    {
        if (cp == '\n' || cp == '\r' || cp == 0x2029) return Class.B;
        if (cp == '\t' || cp == 0x1F) return Class.S;
        if (cp is >= '0' and <= '9') return Class.EN;
        if (cp is '+' or '-' or 0x2212) return Class.ES;
        if (cp is '#' or '$' or '%' or 0xB0 or 0xB1 or 0x2030 or 0x2031) return Class.ET;
        if (cp is ',' or '.' or ':' or '/' or 0xA0 or 0x060C) return Class.CS;
        if (cp is >= 0x0660 and <= 0x0669 or 0x066B or 0x066C or >= 0x0600 and <= 0x0605) return Class.AN;
        if (cp is >= 0x06F0 and <= 0x06F9) return Class.EN;
        if (cp is 0x200E) return Class.L;
        if (cp is 0x200F) return Class.R;
        if (cp is 0x061C) return Class.AL;

        UnicodeCategory category = cp <= 0xFFFF ? CharUnicodeInfo.GetUnicodeCategory((char)cp) : CharUnicodeInfo.GetUnicodeCategory(cp);
        if (category is UnicodeCategory.NonSpacingMark or UnicodeCategory.EnclosingMark) return Class.NSM;
        if (category == UnicodeCategory.Format) return Class.BN;
        if (category == UnicodeCategory.SpaceSeparator) return Class.WS;
        if (category is UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator) return Class.B;
        if (category == UnicodeCategory.CurrencySymbol) return Class.ET;

        if (cp is >= 0x0590 and <= 0x05FF or >= 0x07C0 and <= 0x085F or >= 0xFB1D and <= 0xFB4F or >= 0x10800 and <= 0x10CFF or >= 0x10E80 and <= 0x10FFF or >= 0x1E800 and <= 0x1EDFF)
            return IsLetterLike(category) ? Class.R : Class.ON;
        if (cp is >= 0x0600 and <= 0x07BF or >= 0x0860 and <= 0x08FF or >= 0xFB50 and <= 0xFDFF or >= 0xFE70 and <= 0xFEFF or >= 0x10D00 and <= 0x10D3F or >= 0x1EE00 and <= 0x1EEFF)
            return IsLetterLike(category) ? Class.AL : Class.ON;
        return IsLetterLike(category) || category == UnicodeCategory.SpacingCombiningMark ? Class.L : Class.ON;
    }

    private static bool IsLetterLike(UnicodeCategory category) => category is UnicodeCategory.UppercaseLetter or UnicodeCategory.LowercaseLetter
        or UnicodeCategory.TitlecaseLetter or UnicodeCategory.ModifierLetter or UnicodeCategory.OtherLetter or UnicodeCategory.LetterNumber
        or UnicodeCategory.DecimalDigitNumber or UnicodeCategory.OtherNumber or UnicodeCategory.SpacingCombiningMark;

    /// <summary>Zeichen, für die Plakette die Schrift mit HarfBuzz formt (rechts nach links, Ligaturschriften, kombinierende Zeichen).</summary>
    public static bool NeedsShaping(string text)
    {
        foreach (var rune in text.EnumerateRunes())
        {
            int cp = rune.Value;
            if (cp < 0x0300) continue;
            // Kombinierende Zeichen, Formatzeichen (ZWJ/ZWNJ), Varianten-Selektoren
            var category = Rune.GetUnicodeCategory(rune);
            if (category is UnicodeCategory.NonSpacingMark or UnicodeCategory.EnclosingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.Format) return true;
            // Hebräisch, Arabisch, Syrisch, Thaana, NKo …, indische Schriften, Thai, Lao, Tibetisch, Myanmar, Khmer, Mongolisch, Hangul-Jamo
            if (cp is >= 0x0590 and <= 0x08FF or >= 0x0900 and <= 0x0DFF or >= 0x0E00 and <= 0x0FFF or >= 0x1000 and <= 0x109F
                or >= 0x1100 and <= 0x11FF or >= 0x1780 and <= 0x18AF or >= 0x1A00 and <= 0x1AFF or >= 0x1B00 and <= 0x1BFF
                or >= 0xA8E0 and <= 0xA8FF or >= 0xA980 and <= 0xA9FF or >= 0xAA00 and <= 0xAADF or >= 0xFB1D and <= 0xFDFF
                or >= 0xFE70 and <= 0xFEFF or >= 0x10800 and <= 0x10FFF or >= 0x11000 and <= 0x11FFF or >= 0x1E800 and <= 0x1EEFF)
                return true;
        }
        return false;
    }
}
