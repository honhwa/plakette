// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using Plakette.Core.Resources;

namespace Plakette.Core.Data.Formulas;

/// <summary>Syntaxfehler einer Formel (übersetzte Meldung).</summary>
internal sealed class FormulaSyntaxException(string message) : Exception(message);

/// <summary>Ein Knoten des Ausdrucks.</summary>
internal abstract record FormulaNode;

/// <summary>Fester Wert (Zahl, Text, Wahrheitswert).</summary>
internal sealed record LiteralNode(FormulaValue Value) : FormulaNode;

/// <summary>Verweis auf eine Datenquelle.</summary>
internal sealed record ReferenceNode(string Name) : FormulaNode;

/// <summary>Vorzeichen oder Prozent.</summary>
internal sealed record UnaryNode(char Operator, FormulaNode Operand) : FormulaNode;

/// <summary>Zweistelliger Operator.</summary>
internal sealed record BinaryNode(string Operator, FormulaNode Left, FormulaNode Right) : FormulaNode;

/// <summary>Funktionsaufruf.</summary>
internal sealed record CallNode(string Name, IReadOnlyList<FormulaNode> Arguments) : FormulaNode;

/// <summary>
/// Zerlegt eine Formel wie in einer Tabellenkalkulation: Zahlen, Texte in Anführungszeichen (<c>""</c> für ein
/// Anführungszeichen), Datenquellen als <c>[Name]</c> oder Name (auch <c>Datenbank.Feld</c>), Funktionen mit Argumenten,
/// Operatoren <c>+ - * / ^ &amp; % = &lt;&gt; &lt; &gt; &lt;= &gt;=</c>. Ein führendes „=“ ist erlaubt.
/// Argumente trennt „;“ oder „,“; kommt ein „;“ vor, ist „,“ der Dezimaltrenner (deutsche Schreibweise).
/// </summary>
/// <remarks>
/// Ketten aus <c>+ - * / &amp;</c> und Vergleichen dürfen so lang sein, wie die Formel erlaubt: Sie hängen links aneinander,
/// und die Auswertung läuft sie in einer Schleife ab. Alles, was sich ineinander schachtelt (Klammern, Aufrufe, Vorzeichen,
/// „^“, „%“), ist auf <see cref="MaxDepth"/> begrenzt – ein Stapelüberlauf ließe sich nicht abfangen.
/// </remarks>
internal sealed class FormulaParser
{
    /// <summary>Größte Länge einer Formel.</summary>
    public const int MaxLength = 10_000;

    /// <summary>Größte Verschachtelungstiefe.</summary>
    public const int MaxDepth = 64;

    private readonly string _text;
    private readonly bool _german;
    private int _pos;
    private int _depth;
    private int _powers;

    private FormulaParser(string text)
    {
        _text = text;
        _german = HasSemicolon(text);
    }

    /// <summary>Zerlegt die Formel; <see cref="FormulaSyntaxException"/> bei einem Fehler.</summary>
    public static FormulaNode Parse(string expression)
    {
        var text = expression ?? "";
        if (text.Length > MaxLength) throw new FormulaSyntaxException(Format(DataStrings.Data_Formula_TooLong, MaxLength));
        var parser = new FormulaParser(text);
        parser.SkipSpace();
        if (parser.Peek() == '=') parser._pos++;
        parser.SkipSpace();
        if (parser.AtEnd) throw new FormulaSyntaxException(DataStrings.Data_Formula_Empty);
        var node = parser.Comparison();
        parser.SkipSpace();
        if (!parser.AtEnd) throw parser.Unexpected();
        return node;
    }

    private static bool HasSemicolon(string text)
    {
        bool inString = false, inBracket = false;
        foreach (char c in text)
        {
            if (inString) { if (c == '"') inString = false; continue; }
            if (inBracket) { if (c == ']') inBracket = false; continue; }
            if (c == '"') inString = true;
            else if (c == '[') inBracket = true;
            else if (c == ';') return true;
        }
        return false;
    }

    private bool AtEnd => _pos >= _text.Length;

    private char Peek(int offset = 0) => _pos + offset < _text.Length ? _text[_pos + offset] : '\0';

    private void SkipSpace()
    {
        while (!AtEnd && char.IsWhiteSpace(_text[_pos])) _pos++;
    }

    private FormulaSyntaxException Unexpected() => AtEnd
        ? new FormulaSyntaxException(DataStrings.Data_Formula_UnexpectedEnd)
        : new FormulaSyntaxException(Format(DataStrings.Data_Formula_Unexpected, _text[_pos], _pos + 1));

    private void Enter()
    {
        if (++_depth > MaxDepth) throw TooDeep();
        EnsureStack();
    }

    private static FormulaSyntaxException TooDeep() => new(Format(DataStrings.Data_Formula_TooDeep, MaxDepth));

    // Auf einem Thread mit kleinem oder schon vollem Stapel reicht der Platz auch für weniger Ebenen nicht
    private static void EnsureStack()
    {
        if (!RuntimeHelpers.TryEnsureSufficientExecutionStack()) throw new FormulaSyntaxException(DataStrings.Data_NestingTooDeep);
    }

    private FormulaNode Comparison()
    {
        var left = Concatenation();
        while (true)
        {
            SkipSpace();
            string? op = Peek() switch
            {
                '=' => "=",
                '<' when Peek(1) == '>' => "<>",
                '<' when Peek(1) == '=' => "<=",
                '>' when Peek(1) == '=' => ">=",
                '<' => "<",
                '>' => ">",
                _ => null,
            };
            if (op is null) return left;
            _pos += op.Length;
            left = new BinaryNode(op, left, Concatenation());
        }
    }

    private FormulaNode Concatenation()
    {
        var left = Additive();
        while (true)
        {
            SkipSpace();
            if (Peek() != '&') return left;
            _pos++;
            left = new BinaryNode("&", left, Additive());
        }
    }

    private FormulaNode Additive()
    {
        var left = Multiplicative();
        while (true)
        {
            SkipSpace();
            char c = Peek();
            if (c is not ('+' or '-')) return left;
            _pos++;
            left = new BinaryNode(c.ToString(), left, Multiplicative());
        }
    }

    private FormulaNode Multiplicative()
    {
        var left = Power();
        while (true)
        {
            SkipSpace();
            char c = Peek();
            if (c is not ('*' or '/')) return left;
            _pos++;
            left = new BinaryNode(c.ToString(), left, Power());
        }
    }

    private FormulaNode Power()
    {
        var left = Unary();
        SkipSpace();
        if (Peek() != '^') return left;
        _pos++;
        // „^“ rechnet von rechts nach links, jede Potenz liegt also in der vorigen; eigene Zählung, damit Klammern wie bisher gelten
        if (++_powers > MaxDepth) throw TooDeep();
        EnsureStack();
        var right = Power();
        _powers--;
        return new BinaryNode("^", left, right);
    }

    private FormulaNode Unary()
    {
        SkipSpace();
        char c = Peek();
        if (c is '-' or '+')
        {
            _pos++;
            Enter();
            var operand = Unary();
            _depth--;
            return new UnaryNode(c, operand);
        }
        var node = Primary();
        for (int percent = 1; ; percent++)
        {
            SkipSpace();
            if (Peek() != '%') return node;
            if (percent > MaxDepth) throw TooDeep();
            _pos++;
            node = new UnaryNode('%', node);
        }
    }

    private FormulaNode Primary()
    {
        SkipSpace();
        if (AtEnd) throw Unexpected();
        char c = Peek();
        if (c == '(')
        {
            _pos++;
            Enter();
            var inner = Comparison();
            _depth--;
            SkipSpace();
            if (Peek() != ')') throw Unexpected();
            _pos++;
            return inner;
        }
        if (c == '"') return new LiteralNode(FormulaValue.FromText(ReadString()));
        if (c == '[')
        {
            int close = _text.IndexOf(']', _pos + 1);
            if (close < 0) throw new FormulaSyntaxException(DataStrings.Data_Formula_UnexpectedEnd);
            var name = _text[(_pos + 1)..close].Trim();
            if (!Template.IsValidReference(name)) throw new FormulaSyntaxException(Format(DataStrings.Data_Formula_NameInvalid, name));
            _pos = close + 1;
            return new ReferenceNode(name);
        }
        if (char.IsAsciiDigit(c) || (c is '.' or ',' && char.IsAsciiDigit(Peek(1)) && (c == '.' || _german))) return new LiteralNode(FormulaValue.FromNumber(ReadNumber()));
        if (char.IsLetter(c) || c == '_')
        {
            int start = _pos;
            while (!AtEnd && (char.IsLetterOrDigit(_text[_pos]) || _text[_pos] is '_' or '.')) _pos++;
            var word = _text[start.._pos].TrimEnd('.');
            _pos = start + word.Length;
            SkipSpace();
            if (Peek() == '(')
            {
                _pos++;
                Enter();
                var args = new List<FormulaNode>();
                SkipSpace();
                if (Peek() != ')')
                {
                    while (true)
                    {
                        SkipSpace();
                        // Leeres Argument (z. B. WENN(A;;"x")) ist ein leerer Text
                        if (IsSeparator(Peek()) || Peek() == ')') args.Add(new LiteralNode(FormulaValue.Empty));
                        else args.Add(Comparison());
                        SkipSpace();
                        if (IsSeparator(Peek()))
                        {
                            _pos++;
                            continue;
                        }
                        if (Peek() == ')') break;
                        throw Unexpected();
                    }
                }
                _pos++;
                _depth--;
                return new CallNode(word.ToUpperInvariant(), args);
            }
            switch (word.ToUpperInvariant())
            {
                case "TRUE" or "WAHR":
                    return new LiteralNode(FormulaValue.FromBool(true));
                case "FALSE" or "FALSCH":
                    return new LiteralNode(FormulaValue.FromBool(false));
            }
            if (!Template.IsValidReference(word)) throw new FormulaSyntaxException(Format(DataStrings.Data_Formula_NameInvalid, word));
            return new ReferenceNode(word);
        }
        throw Unexpected();
    }

    private bool IsSeparator(char c) => c == ';' || (c == ',' && !_german);

    private string ReadString()
    {
        var sb = new StringBuilder();
        _pos++;
        while (true)
        {
            if (AtEnd) throw new FormulaSyntaxException(DataStrings.Data_Formula_UnclosedText);
            char c = _text[_pos++];
            if (c == '"')
            {
                if (Peek() == '"')
                {
                    sb.Append('"');
                    _pos++;
                    continue;
                }
                return sb.ToString();
            }
            sb.Append(c);
        }
    }

    private decimal ReadNumber()
    {
        int start = _pos;
        char point = _german ? ',' : '.';
        while (!AtEnd && (char.IsAsciiDigit(_text[_pos]) || _text[_pos] == point)) _pos++;
        if (!AtEnd && _text[_pos] is 'e' or 'E' && (char.IsAsciiDigit(Peek(1)) || (Peek(1) is '+' or '-' && char.IsAsciiDigit(Peek(2)))))
        {
            _pos += 2;
            while (!AtEnd && char.IsAsciiDigit(_text[_pos])) _pos++;
        }
        var text = _text[start.._pos].Replace(',', '.');
        if (!decimal.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
            throw new FormulaSyntaxException(Format(DataStrings.Data_Formula_Unexpected, _text[start], start + 1));
        return value;
    }

    private static string Format(string pattern, params object[] args) => string.Format(CultureInfo.CurrentCulture, pattern, args);
}
