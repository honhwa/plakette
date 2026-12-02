// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Text;
using Plakette.Core.Model;

namespace Plakette.Core.Rendering;

/// <summary>
/// Liest formatierten Text im Rich Text Format (RTF, wie ihn andere Programme in die Zwischenablage legen) in die Absätze
/// und Stücke eines <see cref="RichTextItem"/> (Kapitel 14 UI-545, OB-256). Übernommen werden Schriftfamilie
/// (<c>\fonttbl</c>, <c>\f</c>), Schriftgröße (<c>\fs</c> in halben Punkt), fett, kursiv, unterstrichen, durchgestrichen,
/// Farbe (<c>\colortbl</c>, <c>\cf</c>), Absätze (<c>\par</c>, <c>\line</c>), Ausrichtung (<c>\ql</c>, <c>\qc</c>,
/// <c>\qr</c>, <c>\qj</c>) und Zeichen (<c>\'hh</c> in Windows-1252, <c>\u</c> mit <c>\uc</c>). Alles andere (Bilder,
/// Tabellen, Kopfzeilen, Stilvorlagen, Felder mit Ergebnis außer dem Ergebnis) wird übergangen. Ein Platzhalter-Zeichen
/// „{“ bzw. „}“ im Text wird verdoppelt, damit es als Text bleibt.
/// </summary>
public static class RtfReader
{
    /// <summary>Höchste Schachtelung von Gruppen; tiefer ist ein Fehler (Schutz vor bösartigen Daten).</summary>
    public const int MaxDepth = 256;

    /// <summary>Höchste Länge der Daten in Zeichen (16 Mio.).</summary>
    public const int MaxLength = 16 * 1024 * 1024;

    private static readonly HashSet<string> s_skipDestinations = new(StringComparer.Ordinal)
    {
        "stylesheet", "info", "pict", "header", "headerl", "headerr", "headerf", "footer", "footerl", "footerr", "footerf",
        "footnote", "object", "listtable", "listoverridetable", "rsidtbl", "generator", "themedata", "colorschememapping",
        "latentstyles", "datastore", "xmlnstbl", "mmathPr", "fldinst", "pgdsctbl", "revtbl", "filetbl", "bkmkstart", "bkmkend",
    };

    private sealed class State
    {
        public int Font = -1;
        public double SizePt = 12;
        public bool Bold, Italic, Underline, Strikeout;
        public int Color;
        public TextAlign Align = TextAlign.Left;
        public int UnicodeSkip = 1;
        public bool Skip;
        public string Destination = "";

        public State Copy() => (State)MemberwiseClone();
    }

    /// <summary>Ob die Daten wie RTF beginnen (<c>{\rtf</c>).</summary>
    public static bool LooksLikeRtf(string? text) => text is not null && text.TrimStart().StartsWith("{\\rtf", StringComparison.Ordinal);

    /// <summary>Liest RTF in Absätze; leere Daten ergeben einen leeren Absatz.</summary>
    /// <exception cref="FormatException">Kein RTF, zu tief geschachtelt oder zu lang.</exception>
    public static List<RichTextParagraph> Read(string rtf)
    {
        ArgumentNullException.ThrowIfNull(rtf);
        if (rtf.Length > MaxLength || !LooksLikeRtf(rtf)) throw new FormatException();
        var fonts = new Dictionary<int, string>();
        var colors = new List<string?>();
        var paragraphs = new List<RichTextParagraph>();
        var current = new RichTextParagraph();
        var text = new StringBuilder();
        var stack = new Stack<State>();
        var state = new State();
        RichTextRun? last = null;
        // SEC-024: Text des letzten Laufs sammeln statt „+=“ (sonst quadratisch bei vielen gleich formatierten Gruppen)
        StringBuilder? lastText = null;
        var encoding = Windows1252();
        var fontName = new StringBuilder();
        int fontIndex = -1;
        int skipChars = 0;
        int red = 0, green = 0, blue = 0;
        bool colorSet = false;

        void Flush()
        {
            if (text.Length == 0) return;
            string value = text.ToString().Replace("{", "{{", StringComparison.Ordinal).Replace("}", "}}", StringComparison.Ordinal);
            text.Clear();
            var run = new RichTextRun
            {
                Text = value,
                FontFamily = fonts.TryGetValue(state.Font, out var family) ? family : null,
                FontHeightMm = Math.Clamp(Math.Round(state.SizePt * Units.MmPerInch / 72, 3), TextItemBase.MinFontMm, TextItemBase.MaxFontMm),
                Bold = state.Bold,
                Italic = state.Italic,
                Underline = state.Underline,
                Strikeout = state.Strikeout,
                Color = state.Color > 0 && state.Color < colors.Count ? colors[state.Color] : null,
            };
            if (last is not null && SameFormat(last, run)) (lastText ??= new StringBuilder(last.Text)).Append(run.Text);
            else
            {
                CommitLast();
                current.Runs.Add(run);
                last = run;
            }
        }

        void CommitLast()
        {
            if (last is not null && lastText is not null) last.Text = lastText.ToString();
            lastText = null;
        }

        void EndParagraph()
        {
            Flush();
            CommitLast();
            current.Alignment = state.Align;
            paragraphs.Add(current);
            current = new RichTextParagraph();
            last = null;
        }

        void AddText(string value)
        {
            if (state.Skip) return;
            if (state.Destination == "fonttbl")
            {
                fontName.Append(value);
                return;
            }
            if (state.Destination == "colortbl")
            {
                // Jeder Strichpunkt schließt eine Farbe ab; ohne Angaben ist es die Standardfarbe
                foreach (char ch in value)
                {
                    if (ch != ';') continue;
                    colors.Add(colorSet ? FormattableString.Invariant($"#{red:X2}{green:X2}{blue:X2}") : null);
                    red = green = blue = 0;
                    colorSet = false;
                }
                return;
            }
            if (skipChars > 0)
            {
                int take = Math.Min(skipChars, value.Length);
                skipChars -= take;
                value = value[take..];
            }
            text.Append(value);
        }

        int i = 0;
        while (i < rtf.Length)
        {
            char c = rtf[i];
            switch (c)
            {
                case '{':
                    Flush();
                    stack.Push(state);
                    if (stack.Count > MaxDepth) throw new FormatException();
                    state = state.Copy();
                    i++;
                    continue;
                case '}':
                    Flush();
                    if (state.Destination == "fonttbl" && fontIndex >= 0 && fontName.Length > 0) AddFont();
                    if (stack.Count == 0) throw new FormatException();
                    state = stack.Pop();
                    i++;
                    continue;
                case '\r' or '\n':
                    i++;
                    continue;
                case '\\':
                    break;
                default:
                    AddText(c.ToString());
                    i++;
                    continue;
            }

            // Steuerwort oder Steuerzeichen
            i++;
            if (i >= rtf.Length) break;
            char next = rtf[i];
            if (!char.IsAsciiLetter(next))
            {
                i++;
                switch (next)
                {
                    case '\'':
                        if (i + 2 <= rtf.Length && byte.TryParse(rtf.AsSpan(i, 2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var b))
                        {
                            AddText(encoding.GetString([b]));
                            i += 2;
                        }
                        break;
                    case '*':
                        state.Skip = true;
                        break;
                    case '~':
                        AddText("\u00A0");
                        break;
                    case '-':
                        break;
                    case '_':
                        AddText("\u2011");
                        break;
                    case '\\' or '{' or '}':
                        AddText(next.ToString());
                        break;
                    case '\r' or '\n':
                        if (!state.Skip && state.Destination == "") EndParagraph();
                        break;
                }
                continue;
            }
            int start = i;
            while (i < rtf.Length && char.IsAsciiLetter(rtf[i])) i++;
            string word = rtf[start..i];
            int? parameter = null;
            int numberStart = i;
            if (i < rtf.Length && (rtf[i] == '-' || char.IsAsciiDigit(rtf[i])))
            {
                i++;
                while (i < rtf.Length && char.IsAsciiDigit(rtf[i])) i++;
                if (int.TryParse(rtf.AsSpan(numberStart, i - numberStart), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var value)) parameter = value;
            }
            if (i < rtf.Length && rtf[i] == ' ') i++;
            Control(word, parameter);
        }
        Flush();
        CommitLast();
        if (current.Runs.Count > 0 || paragraphs.Count == 0)
        {
            current.Alignment = state.Align;
            paragraphs.Add(current);
        }
        return paragraphs;

        void AddFont()
        {
            string name = fontName.ToString().Trim().TrimEnd(';').Trim();
            if (name.Length > 0) fonts[fontIndex] = name;
            fontName.Clear();
        }

        void Control(string word, int? parameter)
        {
            if (state.Skip && word != "bin") return;
            bool on = parameter is null || parameter != 0;
            switch (word)
            {
                case "fonttbl":
                    state.Destination = "fonttbl";
                    return;
                case "colortbl":
                    state.Destination = "colortbl";
                    colorSet = false;
                    return;
                case "red" when state.Destination == "colortbl":
                    red = parameter ?? 0;
                    colorSet = true;
                    return;
                case "green" when state.Destination == "colortbl":
                    green = parameter ?? 0;
                    colorSet = true;
                    return;
                case "blue" when state.Destination == "colortbl":
                    blue = parameter ?? 0;
                    colorSet = true;
                    return;
                case "f" when state.Destination == "fonttbl":
                    if (fontIndex >= 0 && fontName.Length > 0) AddFont();
                    fontIndex = parameter ?? -1;
                    fontName.Clear();
                    return;
            }
            if (state.Destination == "colortbl") return;
            if (s_skipDestinations.Contains(word))
            {
                state.Skip = true;
                return;
            }
            switch (word)
            {
                case "par":
                    EndParagraph();
                    break;
                case "line":
                    EndParagraph();
                    break;
                case "tab":
                    AddText(" ");
                    break;
                case "pard":
                    Flush();
                    state.Align = TextAlign.Left;
                    break;
                case "plain":
                    Flush();
                    state.Bold = state.Italic = state.Underline = state.Strikeout = false;
                    state.SizePt = 12;
                    state.Font = -1;
                    state.Color = 0;
                    break;
                case "ql": state.Align = TextAlign.Left; break;
                case "qc": state.Align = TextAlign.Center; break;
                case "qr": state.Align = TextAlign.Right; break;
                case "qj": state.Align = TextAlign.Justify; break;
                case "b": Flush(); state.Bold = on; break;
                case "i": Flush(); state.Italic = on; break;
                case "ul": Flush(); state.Underline = on; break;
                case "ulnone": Flush(); state.Underline = false; break;
                case "strike": Flush(); state.Strikeout = on; break;
                case "fs": Flush(); state.SizePt = Math.Clamp((parameter ?? 24) / 2.0, 1, 300); break;
                case "f": Flush(); state.Font = parameter ?? -1; break;
                case "cf": Flush(); state.Color = parameter ?? 0; break;
                case "uc": state.UnicodeSkip = Math.Max(0, parameter ?? 1); break;
                case "u" when parameter is { } code:
                    AddText(((char)(code < 0 ? code + 65536 : code)).ToString());
                    skipChars = state.UnicodeSkip;
                    break;
                case "bin":
                    // Binärdaten: übergehen
                    break;
            }
        }
    }

    private static bool SameFormat(RichTextRun a, RichTextRun b) =>
        a.FontFamily == b.FontFamily && a.FontHeightMm.Equals(b.FontHeightMm) && a.Bold == b.Bold && a.Italic == b.Italic
        && a.Underline == b.Underline && a.Strikeout == b.Strikeout && a.Color == b.Color;

    /// <summary>Windows-1252 (Standard-Codepage von RTF); ohne Codepages des Systems Latin-1.</summary>
    private static Encoding Windows1252()
    {
        try
        {
            return CodePagesEncodingProvider.Instance.GetEncoding(1252) ?? Encoding.Latin1;
        }
        catch (ArgumentException)
        {
            return Encoding.Latin1;
        }
    }
}
