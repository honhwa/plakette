// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;

namespace Plakette.Core.Data;

/// <summary>
/// Übersetzt einfache Skripte fremder Vorlagen in Formeln (Kapitel 14 DA-694/695, IC-515): VBScript-Ausdrücke und
/// Zuweisungen an <c>Result</c>, einfache <c>If … Then … Else … End If</c> mit Zuweisungen, Python-Zuweisungen an
/// <c>Result.Value</c> und bedingte Ausdrücke <c>a if b else c</c>. Unterstützt werden die Operatoren
/// <c>&amp; + - * / \ Mod ^ = &lt;&gt; &lt; &gt; &lt;= &gt;= And Or Not</c> (Python <c>== != and or not %</c>) und
/// die Funktionen Left, Right, Mid, Len, Trim, UCase, LCase, Replace, InStr, CStr, CInt, CLng, CDbl, Format, Date, Now,
/// DateAdd, Year, Month, Day, Hour, Minute, Second, Asc, Chr, Abs, Round, Int, Fix, Sgn, IIf (Python str, int, float,
/// len, upper, lower, strip, replace, zfill). Skripte werden nie ausgeführt; was nicht passt, liefert einen festen
/// Grund für den Import-Bericht.
/// </summary>
public sealed class ScriptTranslator : IScriptTranslator
{
    /// <summary>Die eine Übersetzung.</summary>
    public static ScriptTranslator Instance { get; } = new();

    /// <summary>Gründe (fester Code für den Import-Bericht).</summary>
    public static class Reasons
    {
        /// <summary>Leeres Skript.</summary>
        public const string Empty = "script.empty";
        /// <summary>Syntax nicht verstanden.</summary>
        public const string Syntax = "script.syntax";
        /// <summary>Anweisung, die keine Formel ausdrücken kann (Schleife, Variable, Unterprogramm, mehrere Zuweisungen).</summary>
        public const string Statement = "script.statement";
        /// <summary>Unbekannte Funktion.</summary>
        public const string Function = "script.function";
        /// <summary>Objekte, COM, Dateien oder Benutzeroberfläche.</summary>
        public const string Object = "script.object";
        /// <summary>Sprache wird nicht übersetzt.</summary>
        public const string Language = "script.language";
    }

    /// <inheritdoc/>
    public ScriptTranslation Translate(string script, ScriptLanguage language)
    {
        if (string.IsNullOrWhiteSpace(script)) return new ScriptTranslation(null, Reasons.Empty);
        if (language == ScriptLanguage.Other) return new ScriptTranslation(null, Reasons.Language);
        try
        {
            var lines = Lines(script, language);
            if (lines.Count == 0) return new ScriptTranslation(null, Reasons.Empty);
            string formula = language == ScriptLanguage.Python ? Python(lines) : VbScript(lines);
            // Die Formel muss sich zerlegen lassen
            Formulas.FormulaParser.Parse(formula);
            return new ScriptTranslation(formula, null);
        }
        catch (TranslationException ex)
        {
            return new ScriptTranslation(null, ex.Reason);
        }
        catch (Formulas.FormulaSyntaxException)
        {
            return new ScriptTranslation(null, Reasons.Syntax);
        }
    }

    private sealed class TranslationException(string reason) : Exception(reason)
    {
        public string Reason { get; } = reason;
    }

    /// <summary>
    /// Ein Skript aus einer fremden Datei kann beliebig tief verschachtelt sein; ein Stapelüberlauf beendete das Programm.
    /// Was so tief reicht, nähme auch die Formel nicht an (<see cref="Formulas.FormulaParser.MaxDepth"/>).
    /// </summary>
    private static void EnsureStack()
    {
        if (!RuntimeHelpers.TryEnsureSufficientExecutionStack()) throw new TranslationException(Reasons.Syntax);
    }

    /// <summary>Zeilen ohne Kommentare und Leerzeilen; VBScript-Fortsetzung „ _“ und „:“ als Trenner.</summary>
    private static List<string> Lines(string script, ScriptLanguage language)
    {
        var result = new List<string>();
        var pending = new StringBuilder();
        foreach (var raw in script.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'))
        {
            var line = StripComment(raw, language).Trim();
            if (language == ScriptLanguage.VbScript && line.EndsWith(" _", StringComparison.Ordinal))
            {
                pending.Append(line[..^2]).Append(' ');
                continue;
            }
            pending.Append(line);
            var full = pending.ToString().Trim();
            pending.Clear();
            if (full.Length == 0) continue;
            if (language == ScriptLanguage.VbScript) result.AddRange(SplitOutside(full, ':').Select(s => s.Trim()).Where(s => s.Length > 0));
            else result.Add(full);
        }
        return result;
    }

    private static string StripComment(string line, ScriptLanguage language)
    {
        bool inString = false;
        char quote = '"';
        for (int i = 0; i < line.Length; i++)
        {
            char c = line[i];
            if (inString)
            {
                if (c == quote) inString = false;
                continue;
            }
            if (c == '"' || (language == ScriptLanguage.Python && c == '\''))
            {
                inString = true;
                quote = c;
                continue;
            }
            if (language == ScriptLanguage.Python && c == '#') return line[..i];
            if (language == ScriptLanguage.VbScript)
            {
                if (c == '\'') return line[..i];
                if ((i == 0 || !char.IsLetterOrDigit(line[i - 1])) && string.Compare(line, i, "Rem ", 0, 4, StringComparison.OrdinalIgnoreCase) == 0) return line[..i];
            }
        }
        return line;
    }

    private static List<string> SplitOutside(string text, char separator)
    {
        var parts = new List<string>();
        var current = new StringBuilder();
        bool inString = false;
        foreach (char c in text)
        {
            if (c == '"') inString = !inString;
            if (c == separator && !inString)
            {
                parts.Add(current.ToString());
                current.Clear();
            }
            else current.Append(c);
        }
        parts.Add(current.ToString());
        return parts;
    }

    // ================= VBScript =================

    private static string VbScript(List<string> lines)
    {
        int index = 0;
        var formula = VbBlock(lines, ref index, topLevel: true);
        if (index < lines.Count) throw new TranslationException(Reasons.Statement);
        return formula ?? throw new TranslationException(Reasons.Statement);
    }

    /// <summary>Ein Block: genau eine Zuweisung an Result (bzw. ein Ausdruck auf oberster Ebene) oder ein If-Block.</summary>
    private static string? VbBlock(List<string> lines, ref int index, bool topLevel)
    {
        string? result = null;
        while (index < lines.Count)
        {
            var line = lines[index];
            var lower = line.ToLowerInvariant();
            if (lower.StartsWith("else", StringComparison.Ordinal) || lower.StartsWith("end if", StringComparison.Ordinal) || lower == "endif") break;
            if (result is not null) throw new TranslationException(Reasons.Statement);
            if (lower.StartsWith("if ", StringComparison.Ordinal))
            {
                result = VbIf(lines, ref index);
                continue;
            }
            if (lower.StartsWith("dim ", StringComparison.Ordinal) || lower.StartsWith("for ", StringComparison.Ordinal) || lower.StartsWith("do", StringComparison.Ordinal)
                || lower.StartsWith("while ", StringComparison.Ordinal) || lower.StartsWith("function ", StringComparison.Ordinal) || lower.StartsWith("sub ", StringComparison.Ordinal)
                || lower.StartsWith("set ", StringComparison.Ordinal) || lower.StartsWith("select ", StringComparison.Ordinal))
                throw new TranslationException(lower.StartsWith("set ", StringComparison.Ordinal) ? Reasons.Object : Reasons.Statement);
            result = VbAssignment(line, topLevel);
            index++;
        }
        return result;
    }

    private static string VbAssignment(string line, bool topLevel)
    {
        foreach (var target in new[] { "result.value", "result" })
        {
            if (line.StartsWith(target, StringComparison.OrdinalIgnoreCase))
            {
                var rest = line[target.Length..].TrimStart();
                if (rest.StartsWith('=')) return new VbExpression(rest[1..]).Translate();
            }
        }
        if (!topLevel) throw new TranslationException(Reasons.Statement);
        return new VbExpression(line).Translate();
    }

    private static string VbIf(List<string> lines, ref int index)
    {
        EnsureStack();
        var line = lines[index];
        int then = IndexOfWord(line, "then");
        if (then < 0) throw new TranslationException(Reasons.Syntax);
        var condition = new VbExpression(line[3..then]).Translate();
        var after = line[(then + 4)..].Trim();
        index++;
        if (after.Length > 0)
        {
            // Einzeilig: If c Then Result = a [Else Result = b]
            int elsePos = IndexOfWord(after, "else");
            var yes = VbAssignment(elsePos < 0 ? after : after[..elsePos].Trim(), topLevel: false);
            var no = elsePos < 0 ? "\"\"" : VbAssignment(after[(elsePos + 4)..].Trim(), topLevel: false);
            return $"IF({condition}; {yes}; {no})";
        }
        var thenPart = VbBlock(lines, ref index, topLevel: false) ?? "\"\"";
        string elsePart = "\"\"";
        if (index < lines.Count && lines[index].StartsWith("elseif ", StringComparison.OrdinalIgnoreCase))
        {
            lines[index] = lines[index][4..];
            elsePart = VbIf(lines, ref index);
            return $"IF({condition}; {thenPart}; {elsePart})";
        }
        if (index < lines.Count && lines[index].Equals("else", StringComparison.OrdinalIgnoreCase))
        {
            index++;
            elsePart = VbBlock(lines, ref index, topLevel: false) ?? "\"\"";
        }
        if (index >= lines.Count || !(lines[index].Equals("end if", StringComparison.OrdinalIgnoreCase) || lines[index].Equals("endif", StringComparison.OrdinalIgnoreCase)))
            throw new TranslationException(Reasons.Syntax);
        index++;
        return $"IF({condition}; {thenPart}; {elsePart})";
    }

    private static int IndexOfWord(string text, string word)
    {
        bool inString = false;
        for (int i = 0; i + word.Length <= text.Length; i++)
        {
            if (text[i] == '"') inString = !inString;
            if (inString) continue;
            if (string.Compare(text, i, word, 0, word.Length, StringComparison.OrdinalIgnoreCase) == 0
                && (i == 0 || !char.IsLetterOrDigit(text[i - 1])) && (i + word.Length == text.Length || !char.IsLetterOrDigit(text[i + word.Length])))
                return i;
        }
        return -1;
    }

    /// <summary>Ein VBScript-Ausdruck, übersetzt mit Vorrang: Or, And, Not, Vergleich, &amp;, + -, Mod, \, * /, ^, Vorzeichen.</summary>
    private sealed class VbExpression(string text) : ExpressionTranslator(text, python: false)
    {
    }

    // ================= Python =================

    private static string Python(List<string> lines)
    {
        if (lines.Count == 1)
        {
            var line = lines[0];
            foreach (var target in new[] { "Result.Value", "result.value", "Result", "result" })
            {
                if (line.StartsWith(target, StringComparison.Ordinal))
                {
                    var rest = line[target.Length..].TrimStart();
                    if (rest.StartsWith('=') && !rest.StartsWith("==", StringComparison.Ordinal)) return new ExpressionTranslator(rest[1..], python: true).Translate();
                }
            }
            if (line.StartsWith("import ", StringComparison.Ordinal) || line.StartsWith("from ", StringComparison.Ordinal)) throw new TranslationException(Reasons.Object);
            return new ExpressionTranslator(line, python: true).Translate();
        }
        // if …: Result.Value = …  else: Result.Value = …
        if (lines.Count == 4 && lines[0].StartsWith("if ", StringComparison.Ordinal) && lines[0].EndsWith(':') && lines[2] == "else:")
        {
            var condition = new ExpressionTranslator(lines[0][3..^1], python: true).Translate();
            return $"IF({condition}; {Python([lines[1]])}; {Python([lines[3]])})";
        }
        throw new TranslationException(Reasons.Statement);
    }

    /// <summary>Gemeinsamer Ausdrucksübersetzer für VBScript und Python.</summary>
    private class ExpressionTranslator(string text, bool python)
    {
        private int _pos;

        public string Translate()
        {
            var result = Or();
            SkipSpace();
            if (_pos < text.Length) throw new TranslationException(Reasons.Syntax);
            return result;
        }

        private void SkipSpace()
        {
            while (_pos < text.Length && char.IsWhiteSpace(text[_pos])) _pos++;
        }

        private bool Word(string word)
        {
            SkipSpace();
            if (_pos + word.Length > text.Length || string.Compare(text, _pos, word, 0, word.Length, python ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase) != 0) return false;
            if (_pos + word.Length < text.Length && (char.IsLetterOrDigit(text[_pos + word.Length]) || text[_pos + word.Length] == '_')) return false;
            _pos += word.Length;
            return true;
        }

        private bool Symbol(string symbol)
        {
            SkipSpace();
            if (string.CompareOrdinal(text, _pos, symbol, 0, symbol.Length) != 0) return false;
            _pos += symbol.Length;
            return true;
        }

        private string Or()
        {
            var left = And();
            while (Word(python ? "or" : "Or")) left = $"OR({left}; {And()})";
            if (python && Word("if"))
            {
                var condition = Or();
                if (!Word("else")) throw new TranslationException(Reasons.Syntax);
                return $"IF({condition}; {left}; {Or()})";
            }
            return left;
        }

        private string And()
        {
            var left = Not();
            while (Word(python ? "and" : "And")) left = $"AND({left}; {Not()})";
            return left;
        }

        private string Not()
        {
            EnsureStack();
            return Word(python ? "not" : "Not") ? $"NOT({Not()})" : Comparison();
        }

        private string Comparison()
        {
            var left = Concat();
            while (true)
            {
                string? op = null;
                foreach (var candidate in python ? new[] { "==", "!=", "<=", ">=", "<", ">" } : ["<>", "<=", ">=", "=", "<", ">"])
                {
                    if (Symbol(candidate))
                    {
                        op = candidate;
                        break;
                    }
                }
                if (op is null) return left;
                var right = Concat();
                op = op switch { "==" => "=", "!=" => "<>", _ => op };
                // Wie in der Formel-Engine: Zahlen numerisch, Texte ohne Groß-/Kleinschreibung (docs/usage.md, Formeln)
                left = $"({left} {op} {right})";
            }
        }

        private string Concat()
        {
            var left = Additive();
            while (!python && Symbol("&")) left = $"{left} & {Additive()}";
            return left;
        }

        private string Additive()
        {
            var left = Mod();
            while (true)
            {
                // In Python steht die linke Seite dreimal im Ergebnis: Ohne Grenze wüchse eine lange Summe über jeden Speicher
                if (left.Length > Formulas.FormulaParser.MaxLength) throw new TranslationException(Reasons.Syntax);
                SkipSpace();
                if (Symbol("+"))
                {
                    var right = Mod();
                    // In Python verbindet „+“ auch Texte; ohne Typwissen wie in VBScript: Zahl, wenn beide Zahlen sind
                    left = python ? $"IF(AND(ISNUMBER({left}); ISNUMBER({right})); {left} + {right}; {left} & {right})" : $"({left} + {right})";
                }
                else if (Symbol("-")) left = $"({left} - {Mod()})";
                else return left;
            }
        }

        private string Mod()
        {
            var left = IntegerDivision();
            while (python ? Symbol("%") : Word("Mod")) left = $"MOD({left}; {IntegerDivision()})";
            return left;
        }

        private string IntegerDivision()
        {
            var left = Multiplicative();
            while (python ? Symbol("//") : Symbol("\\")) left = $"INT({left} / {Multiplicative()})";
            return left;
        }

        private string Multiplicative()
        {
            var left = Power();
            while (true)
            {
                SkipSpace();
                if (python && _pos + 1 < text.Length && text[_pos] == '/' && text[_pos + 1] == '/') return left;
                if (python && _pos + 1 < text.Length && text[_pos] == '*' && text[_pos + 1] == '*') return left;
                if (Symbol("*")) left = $"({left} * {Power()})";
                else if (Symbol("/")) left = $"({left} / {Power()})";
                else return left;
            }
        }

        private string Power()
        {
            EnsureStack();
            var left = Unary();
            if (python ? Symbol("**") : Symbol("^")) return $"({left} ^ {Power()})";
            return left;
        }

        private string Unary()
        {
            EnsureStack();
            if (Symbol("-")) return $"-{Unary()}";
            if (Symbol("+")) return Unary();
            return Postfix(Primary());
        }

        /// <summary>Python: Methoden (.upper() …) und Schnitte ([a:b]) hinter einem Wert.</summary>
        private string Postfix(string value)
        {
            while (python)
            {
                SkipSpace();
                if (Symbol("["))
                {
                    var from = SliceNumber();
                    if (Symbol(":"))
                    {
                        var to = SliceNumber();
                        if (!Symbol("]")) throw new TranslationException(Reasons.Syntax);
                        value = to is null
                            ? $"MID({value}; {(from ?? 0) + 1}; {FormulaEngine.MaxTextLength})"
                            : $"MID({value}; {(from ?? 0) + 1}; {Math.Max(0, to.Value - (from ?? 0))})";
                    }
                    else
                    {
                        if (!Symbol("]") || from is null) throw new TranslationException(Reasons.Syntax);
                        value = $"MID({value}; {from + 1}; 1)";
                    }
                    continue;
                }
                if (_pos < text.Length && text[_pos] == '.')
                {
                    _pos++;
                    var name = Identifier();
                    if (name == "Value") continue;
                    if (!Symbol("(")) throw new TranslationException(Reasons.Object);
                    var args = Arguments();
                    value = name switch
                    {
                        "upper" when args.Count == 0 => $"UPPER({value})",
                        "lower" when args.Count == 0 => $"LOWER({value})",
                        "strip" when args.Count == 0 => $"TRIM({value})",
                        "replace" when args.Count == 2 => $"SUBSTITUTE({value}; {args[0]}; {args[1]})",
                        "zfill" when args.Count == 1 => $"PADLEFT({value}; {args[0]}; \"0\")",
                        _ => throw new TranslationException(Reasons.Function),
                    };
                    continue;
                }
                break;
            }
            return value;
        }

        private int? SliceNumber()
        {
            SkipSpace();
            int start = _pos;
            if (_pos < text.Length && text[_pos] == '-') _pos++;
            while (_pos < text.Length && char.IsAsciiDigit(text[_pos])) _pos++;
            if (start == _pos) return null;
            var n = int.Parse(text[start.._pos], CultureInfo.InvariantCulture);
            if (n < 0) throw new TranslationException(Reasons.Syntax);
            return n;
        }

        private string Identifier()
        {
            int start = _pos;
            while (_pos < text.Length && (char.IsLetterOrDigit(text[_pos]) || text[_pos] == '_')) _pos++;
            if (start == _pos) throw new TranslationException(Reasons.Syntax);
            return text[start.._pos];
        }

        private List<string> Arguments()
        {
            var args = new List<string>();
            if (Symbol(")")) return args;
            while (true)
            {
                args.Add(Or());
                if (Symbol(",")) continue;
                if (Symbol(")")) return args;
                throw new TranslationException(Reasons.Syntax);
            }
        }

        private string Primary()
        {
            SkipSpace();
            if (_pos >= text.Length) throw new TranslationException(Reasons.Syntax);
            char c = text[_pos];
            if (c == '(')
            {
                _pos++;
                var inner = Or();
                if (!Symbol(")")) throw new TranslationException(Reasons.Syntax);
                return $"({inner})";
            }
            if (c == '"' || (python && c == '\'')) return StringLiteral(c);
            if (char.IsAsciiDigit(c))
            {
                int start = _pos;
                while (_pos < text.Length && (char.IsAsciiDigit(text[_pos]) || text[_pos] == '.')) _pos++;
                return text[start.._pos];
            }
            if (c == '[')
            {
                int close = text.IndexOf(']', _pos);
                if (close < 0) throw new TranslationException(Reasons.Syntax);
                var bracketed = text[(_pos + 1)..close];
                _pos = close + 1;
                return Reference(bracketed);
            }
            if (!char.IsLetter(c) && c != '_') throw new TranslationException(Reasons.Syntax);
            var name = Identifier();
            if (!python && _pos < text.Length && text[_pos] == '.')
            {
                // Variable.Value
                _pos++;
                var member = Identifier();
                if (!member.Equals("Value", StringComparison.OrdinalIgnoreCase)) throw new TranslationException(Reasons.Object);
                return Reference(name);
            }
            switch (python ? name : name.ToLowerInvariant())
            {
                case "True" or "true":
                    return "TRUE";
                case "False" or "false":
                    return "FALSE";
                case "None":
                    return "\"\"";
                case "vbcrlf" when !python:
                    return "CHAR(13) & CHAR(10)";
                case "vbcr" when !python:
                    return "CHAR(13)";
                case "vblf" when !python:
                    return "CHAR(10)";
                case "vbtab" when !python:
                    return "CHAR(9)";
                case "empty" when !python:
                    return "\"\"";
                case "date" when !python && !NextIs('('):
                    return "TODAY()";
                case "now" when !python && !NextIs('('):
                    return "NOW()";
            }
            if (Symbol("(")) return Call(name, Arguments());
            if (!python && name.Equals("Date", StringComparison.OrdinalIgnoreCase)) return "TODAY()";
            return Reference(name);
        }

        private bool NextIs(char c)
        {
            int p = _pos;
            while (p < text.Length && char.IsWhiteSpace(text[p])) p++;
            return p < text.Length && text[p] == c;
        }

        private static string Reference(string name)
        {
            name = name.Trim();
            if (!Template.IsValidReference(name)) throw new TranslationException(Reasons.Syntax);
            return "[" + name + "]";
        }

        private string StringLiteral(char quote)
        {
            var sb = new StringBuilder();
            _pos++;
            while (true)
            {
                if (_pos >= text.Length) throw new TranslationException(Reasons.Syntax);
                char c = text[_pos++];
                if (python && c == '\\' && _pos < text.Length)
                {
                    char next = text[_pos++];
                    sb.Append(next switch { 'n' => '\n', 'r' => '\r', 't' => '\t', _ => next });
                    continue;
                }
                if (c == quote)
                {
                    if (!python && _pos < text.Length && text[_pos] == quote)
                    {
                        sb.Append(quote);
                        _pos++;
                        continue;
                    }
                    break;
                }
                sb.Append(c);
            }
            var literal = sb.ToString();
            // Steuerzeichen als CHAR(), damit die Formel lesbar bleibt
            var parts = new List<string>();
            var run = new StringBuilder();
            foreach (char c in literal)
            {
                if (c < ' ')
                {
                    if (run.Length > 0) parts.Add("\"" + run.ToString().Replace("\"", "\"\"", StringComparison.Ordinal) + "\"");
                    run.Clear();
                    parts.Add("CHAR(" + ((int)c).ToString(CultureInfo.InvariantCulture) + ")");
                }
                else run.Append(c);
            }
            if (run.Length > 0 || parts.Count == 0) parts.Add("\"" + run.ToString().Replace("\"", "\"\"", StringComparison.Ordinal) + "\"");
            return parts.Count == 1 ? parts[0] : "(" + string.Join(" & ", parts) + ")";
        }

        private string Call(string name, List<string> a)
        {
            string Need(int min, int max, Func<string> build) => a.Count >= min && a.Count <= max ? build() : throw new TranslationException(Reasons.Syntax);
            if (python)
            {
                return name switch
                {
                    "str" => Need(1, 1, () => $"({a[0]} & \"\")"),
                    "int" => Need(1, 1, () => $"TRUNC(VALUE({a[0]}))"),
                    "float" => Need(1, 1, () => $"VALUE({a[0]})"),
                    "len" => Need(1, 1, () => $"LEN({a[0]})"),
                    "abs" => Need(1, 1, () => $"ABS({a[0]})"),
                    "round" => Need(1, 2, () => a.Count == 1 ? $"ROUND({a[0]}; 0)" : $"ROUND({a[0]}; {a[1]})"),
                    "min" => Need(1, 255, () => $"MIN({string.Join("; ", a)})"),
                    "max" => Need(1, 255, () => $"MAX({string.Join("; ", a)})"),
                    "chr" => Need(1, 1, () => $"UNICHAR({a[0]})"),
                    "ord" => Need(1, 1, () => $"UNICODE({a[0]})"),
                    "open" or "eval" or "exec" or "__import__" => throw new TranslationException(Reasons.Object),
                    _ => throw new TranslationException(Reasons.Function),
                };
            }
            return name.ToLowerInvariant() switch
            {
                "left" => Need(2, 2, () => $"LEFT({a[0]}; {a[1]})"),
                "right" => Need(2, 2, () => $"RIGHT({a[0]}; {a[1]})"),
                "mid" => Need(2, 3, () => a.Count == 3 ? $"MID({a[0]}; {a[1]}; {a[2]})" : $"MID({a[0]}; {a[1]}; {FormulaEngine.MaxTextLength})"),
                "len" => Need(1, 1, () => $"LEN({a[0]})"),
                "trim" => Need(1, 1, () => $"TRIM({a[0]})"),
                "ucase" => Need(1, 1, () => $"UPPER({a[0]})"),
                "lcase" => Need(1, 1, () => $"LOWER({a[0]})"),
                "replace" => Need(3, 3, () => $"SUBSTITUTE({a[0]}; {a[1]}; {a[2]})"),
                "instr" => Need(2, 3, () => a.Count == 2 ? $"IFERROR(FIND({a[1]}; {a[0]}); 0)" : $"IFERROR(FIND({a[2]}; {a[1]}; {a[0]}); 0)"),
                "cstr" => Need(1, 1, () => $"({a[0]} & \"\")"),
                "cint" or "clng" => Need(1, 1, () => $"ROUND(VALUE({a[0]}); 0)"),
                "cdbl" or "csng" or "ccur" => Need(1, 1, () => $"VALUE({a[0]})"),
                "format" => Need(2, 2, () => $"TEXT({a[0]}; {VbFormat(a[1])})"),
                "date" => Need(0, 0, () => "TODAY()"),
                "now" => Need(0, 0, () => "NOW()"),
                "dateadd" => Need(3, 3, () => DateAdd(a[0], a[1], a[2])),
                "year" => Need(1, 1, () => $"YEAR({a[0]})"),
                "month" => Need(1, 1, () => $"MONTH({a[0]})"),
                "day" => Need(1, 1, () => $"DAY({a[0]})"),
                "hour" => Need(1, 1, () => $"HOUR({a[0]})"),
                "minute" => Need(1, 1, () => $"MINUTE({a[0]})"),
                "second" => Need(1, 1, () => $"SECOND({a[0]})"),
                "asc" or "ascw" => Need(1, 1, () => $"CODE({a[0]})"),
                "chr" or "chrw" => Need(1, 1, () => $"CHAR({a[0]})"),
                "abs" => Need(1, 1, () => $"ABS({a[0]})"),
                "round" => Need(1, 2, () => a.Count == 1 ? $"ROUND({a[0]}; 0)" : $"ROUND({a[0]}; {a[1]})"),
                "int" => Need(1, 1, () => $"INT({a[0]})"),
                "fix" => Need(1, 1, () => $"TRUNC({a[0]})"),
                "sgn" => Need(1, 1, () => $"SIGN({a[0]})"),
                "iif" => Need(3, 3, () => $"IF({a[0]}; {a[1]}; {a[2]})"),
                "isempty" => Need(1, 1, () => $"ISBLANK({a[0]})"),
                "isnumeric" => Need(1, 1, () => $"ISNUMBER({a[0]})"),
                "createobject" or "getobject" or "msgbox" or "inputbox" or "execute" or "eval" => throw new TranslationException(Reasons.Object),
                _ => throw new TranslationException(Reasons.Function),
            };
        }

        private static string DateAdd(string interval, string number, string date)
        {
            var unit = interval.Trim('"').ToLowerInvariant();
            return unit switch
            {
                "d" or "y" or "w" => $"ADDDAYS({date}; {number})",
                "ww" => $"ADDDAYS({date}; ({number}) * 7)",
                "m" => $"EDATE({date}; {number})",
                "q" => $"EDATE({date}; ({number}) * 3)",
                "yyyy" => $"EDATE({date}; ({number}) * 12)",
                "h" => $"ADDDAYS({date}; ({number}) / 24)",
                "n" => $"ADDDAYS({date}; ({number}) / 1440)",
                "s" => $"ADDDAYS({date}; ({number}) / 86400)",
                _ => throw new TranslationException(Reasons.Function),
            };
        }

        /// <summary>Formatmuster von VBScript (mm nach h = Minuten, nn = Minuten, AM/PM) in die Schreibweise von Plakette.</summary>
        private static string VbFormat(string literal)
        {
            if (literal.Length < 2 || literal[0] != '"' || literal[^1] != '"') return literal;
            var f = literal[1..^1];
            if (f.All(c => "0#.,%".Contains(c, StringComparison.Ordinal))) return literal;
            var sb = new StringBuilder();
            bool afterHour = false;
            for (int i = 0; i < f.Length; i++)
            {
                char c = f[i];
                int run = 1;
                while (i + run < f.Length && char.ToLowerInvariant(f[i + run]) == char.ToLowerInvariant(c)) run++;
                switch (char.ToLowerInvariant(c))
                {
                    case 'm':
                        sb.Append(afterHour ? new string('m', run) : new string('M', run));
                        afterHour = false;
                        break;
                    case 'n':
                        sb.Append(new string('m', run));
                        break;
                    case 'h':
                        sb.Append(new string('H', run));
                        afterHour = true;
                        break;
                    case 'd' or 'y' or 's':
                        sb.Append(new string(char.ToLowerInvariant(c), run));
                        if (char.ToLowerInvariant(c) != 's') afterHour = false;
                        break;
                    case 'a' when string.Compare(f, i, "AM/PM", 0, 5, StringComparison.OrdinalIgnoreCase) == 0:
                        sb.Append("{AM,PM}");
                        run = 5;
                        break;
                    default:
                        sb.Append(f, i, run);
                        break;
                }
                i += run - 1;
            }
            // Mit AM/PM gilt die 12-Stunden-Uhr
            var result = sb.ToString();
            if (result.Contains("{AM,PM}", StringComparison.Ordinal)) result = result.Replace('H', 'h');
            return "\"" + result + "\"";
        }
    }
}
