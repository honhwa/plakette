// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Text;
using Plakette.Core.Data;
using P = Plakette.Core.Model;

namespace Plakette.Import.NiceLabel.Mapping;

/// <summary>
/// Liest einfaches RTF in Absätze und Textstücke (<see cref="P.RichTextItem"/>): Absätze, Ausrichtung, fett, kursiv,
/// unterstrichen, durchgestrichen, Schriftgröße, Schriftart, Farbe, Sonderzeichen. Bilder, Tabellen, Felder und andere
/// Ziele werden übersprungen. Nichts wird ausgeführt; die Verschachtelung ist begrenzt.
/// </summary>
internal static class RtfReader
{
    private const int MaxDepth = 64;

    private sealed record State(bool Bold, bool Italic, bool Underline, bool Strike, double SizePt, int Font, int Color, bool Skip, int UnicodeSkip)
    {
        internal static State Default(double sizePt) => new(false, false, false, false, sizePt, -1, 0, false, 1);
    }

    /// <summary>Absätze aus RTF; <paramref name="defaultFont"/> und <paramref name="defaultHeightMm"/> gelten ohne Angabe im RTF.</summary>
    internal static List<P.RichTextParagraph> Read(string rtf, string? defaultFont, double defaultHeightMm)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var ansi = Encoding.GetEncoding(1252);
        var fonts = new Dictionary<int, string>();
        var colors = new List<string?>();
        var paragraphs = new List<P.RichTextParagraph>();
        var paragraph = new P.RichTextParagraph();
        var text = new StringBuilder();
        var stack = new Stack<State>();
        var state = State.Default(defaultHeightMm * 72 / 25.4);
        var runState = state;
        var align = P.TextAlign.Left;
        var destination = "";
        int? fontTableIndex = null;
        var colorParts = new int[3];
        var skipChars = 0;

        void Flush()
        {
            if (text.Length == 0) return;
            paragraph.Runs.Add(new P.RichTextRun
            {
                Text = Template.Escape(text.ToString()),
                FontFamily = runState.Font >= 0 && fonts.TryGetValue(runState.Font, out var f) ? f : defaultFont,
                FontHeightMm = Math.Clamp(Math.Round(runState.SizePt * 25.4 / 72, 6), P.TextItemBase.MinFontMm, P.TextItemBase.MaxFontMm),
                Bold = runState.Bold,
                Italic = runState.Italic,
                Underline = runState.Underline,
                Strikeout = runState.Strike,
                Color = runState.Color > 0 && runState.Color < colors.Count ? colors[runState.Color] : null,
            });
            text.Clear();
        }

        void Append(string s)
        {
            if (state.Skip) return;
            if (skipChars > 0)
            {
                var n = Math.Min(skipChars, s.Length);
                skipChars -= n;
                s = s[n..];
                if (s.Length == 0) return;
            }
            if (destination == "fonttbl")
            {
                if (fontTableIndex is { } fi)
                {
                    var name = s.TrimEnd(';').Trim();
                    if (name.Length > 0) fonts[fi] = fonts.TryGetValue(fi, out var prev) ? prev + name : name;
                }
                return;
            }
            if (destination == "colortbl")
            {
                foreach (var ch in s)
                {
                    if (ch != ';') continue;
                    colors.Add(colorParts.All(c => c < 0) ? null : $"#{Math.Max(0, colorParts[0]):X2}{Math.Max(0, colorParts[1]):X2}{Math.Max(0, colorParts[2]):X2}");
                    colorParts = [-1, -1, -1];
                }
                return;
            }
            if (destination.Length > 0) return;
            if (!runState.Equals(state)) Flush();
            runState = state;
            text.Append(s);
        }

        void EndParagraph()
        {
            Flush();
            paragraph.Alignment = align;
            paragraphs.Add(paragraph);
            paragraph = new P.RichTextParagraph();
        }

        colorParts = [-1, -1, -1];
        var destinationStack = new Stack<string>();
        var i = 0;
        while (i < rtf.Length)
        {
            var c = rtf[i];
            if (c == '{')
            {
                if (stack.Count >= MaxDepth) break;
                stack.Push(state);
                destinationStack.Push(destination);
                i++;
                continue;
            }
            if (c == '}')
            {
                if (stack.Count == 0) break;
                state = stack.Pop();
                destination = destinationStack.Pop();
                fontTableIndex = destination == "fonttbl" ? fontTableIndex : null;
                i++;
                continue;
            }
            if (c is '\r' or '\n')
            {
                i++;
                continue;
            }
            if (c != '\\')
            {
                var start = i;
                while (i < rtf.Length && rtf[i] is not ('\\' or '{' or '}' or '\r' or '\n')) i++;
                Append(rtf[start..i]);
                continue;
            }
            // Steuerzeichen
            i++;
            if (i >= rtf.Length) break;
            var next = rtf[i];
            if (next is '\\' or '{' or '}')
            {
                Append(next.ToString());
                i++;
                continue;
            }
            if (next == '\'')
            {
                if (i + 2 < rtf.Length && byte.TryParse(rtf.AsSpan(i + 1, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var b))
                    Append(ansi.GetString([b]));
                i += 3;
                continue;
            }
            if (next == '*')
            {
                state = state with { Skip = true };
                i++;
                continue;
            }
            if (!char.IsAsciiLetter(next))
            {
                if (next == '~') Append(" ");
                i++;
                continue;
            }
            var wordStart = i;
            while (i < rtf.Length && char.IsAsciiLetter(rtf[i])) i++;
            var word = rtf[wordStart..i];
            int? param = null;
            var numStart = i;
            if (i < rtf.Length && (rtf[i] == '-' || char.IsAsciiDigit(rtf[i])))
            {
                i++;
                while (i < rtf.Length && char.IsAsciiDigit(rtf[i])) i++;
                if (int.TryParse(rtf.AsSpan(numStart, i - numStart), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var p)) param = p;
            }
            if (i < rtf.Length && rtf[i] == ' ') i++;
            var on = param is null or not 0;
            switch (word)
            {
                case "fonttbl" or "colortbl":
                    destination = word;
                    break;
                case "stylesheet" or "info" or "pict" or "object" or "header" or "footer" or "footnote" or "field" or "fldinst" or "themedata" or "listtable" or "listoverridetable":
                    state = state with { Skip = true };
                    break;
                case "f" when destination == "fonttbl":
                    fontTableIndex = param;
                    break;
                case "red" when destination == "colortbl": colorParts[0] = param ?? 0; break;
                case "green" when destination == "colortbl": colorParts[1] = param ?? 0; break;
                case "blue" when destination == "colortbl": colorParts[2] = param ?? 0; break;
                case "f": state = state with { Font = param ?? -1 }; break;
                case "fs": state = state with { SizePt = (param ?? 24) / 2.0 }; break;
                case "b": state = state with { Bold = on }; break;
                case "i": state = state with { Italic = on }; break;
                case "ul": state = state with { Underline = on }; break;
                case "ulnone": state = state with { Underline = false }; break;
                case "strike": state = state with { Strike = on }; break;
                case "cf": state = state with { Color = param ?? 0 }; break;
                case "plain": state = State.Default(defaultHeightMm * 72 / 25.4) with { Skip = state.Skip, UnicodeSkip = state.UnicodeSkip }; break;
                case "ql": align = P.TextAlign.Left; break;
                case "qc": align = P.TextAlign.Center; break;
                case "qr": align = P.TextAlign.Right; break;
                case "qj": align = P.TextAlign.Justify; break;
                case "pard": align = P.TextAlign.Left; break;
                case "par": if (!state.Skip && destination.Length == 0) EndParagraph(); break;
                case "line": Append("\n"); break;
                case "tab": Append("\t"); break;
                case "uc": state = state with { UnicodeSkip = Math.Max(0, param ?? 1) }; break;
                case "u" when param is { } code:
                    Append(((char)(code < 0 ? code + 65536 : code)).ToString());
                    skipChars = state.UnicodeSkip;
                    break;
            }
        }
        Flush();
        if (paragraph.Runs.Count > 0 || paragraphs.Count == 0)
        {
            paragraph.Alignment = align;
            paragraphs.Add(paragraph);
        }
        return paragraphs;
    }
}
