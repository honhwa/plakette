// SPDX-License-Identifier: MIT
using System.Globalization;
using Plakette.Core.Model;

namespace Plakette.UI.Designer;

/// <summary>Formatierung eines Zeichens im Editor für formatierten Text.</summary>
/// <param name="FontFamily">Schriftfamilie; null = Inter.</param>
/// <param name="FontHeightMm">Schrifthöhe in mm.</param>
/// <param name="Bold">Fett.</param>
/// <param name="Italic">Kursiv.</param>
/// <param name="Underline">Unterstrichen.</param>
/// <param name="Strikeout">Durchgestrichen.</param>
/// <param name="Color">Farbe als #RRGGBB; null = Farbe des Objekts.</param>
internal sealed record CharFormat(string? FontFamily, double FontHeightMm, bool Bold, bool Italic, bool Underline, bool Strikeout, string? Color)
{
    /// <summary>Standard eines neuen Stücks (wie <see cref="RichTextRun"/>).</summary>
    public static CharFormat Default { get; } = new(null, 4.0, false, false, false, false, null);

    /// <summary>Formatierung eines Stücks.</summary>
    public static CharFormat Of(RichTextRun run) => new(run.FontFamily, run.FontHeightMm, run.Bold, run.Italic, run.Underline, run.Strikeout, run.Color);
}

/// <summary>Format eines Absatzes im Editor.</summary>
/// <param name="Alignment">Ausrichtung.</param>
/// <param name="LineSpacingMm">Zusätzlicher Zeilenabstand in mm.</param>
internal sealed record ParagraphFormat(TextAlign Alignment, double LineSpacingMm)
{
    /// <summary>Standard eines neuen Absatzes.</summary>
    public static ParagraphFormat Default { get; } = new(TextAlign.Left, 0);
}

/// <summary>
/// Der Inhalt eines formatierten Texts zum Bearbeiten (Kapitel 14 UI-538, UI-917): ein Text mit Zeilenumbrüchen als
/// Absatzgrenzen, je Zeichen eine <see cref="CharFormat"/>, je Absatz ein <see cref="ParagraphFormat"/>. Tippen ändert nur
/// den Text (<see cref="SetText"/>: eingefügte Zeichen übernehmen das Format vor ihnen bzw. das gewählte Format zum
/// Weiterschreiben), Formatieren wirkt auf eine Auswahl (<see cref="Apply"/>), Ausrichten auf die Absätze der Auswahl.
/// <see cref="ToParagraphs"/> fasst gleich formatierte Zeichen wieder zu Stücken zusammen.
/// </summary>
internal sealed class RichTextModel
{
    private readonly List<CharFormat> _formats = [];
    private readonly List<ParagraphFormat> _paragraphs = [ParagraphFormat.Default];
    private CharFormat? _typing;

    /// <summary>Der Text (Absätze durch <c>\n</c> getrennt).</summary>
    public string Text { get; private set; } = "";

    /// <summary>Format für neue Zeichen, wenn vorher nichts steht (leerer Text).</summary>
    public CharFormat DefaultFormat { get; set; } = CharFormat.Default;

    /// <summary>Zahl der Absätze.</summary>
    public int ParagraphCount => _paragraphs.Count;

    /// <summary>Liest die Absätze eines formatierten Texts.</summary>
    public static RichTextModel From(IEnumerable<RichTextParagraph> paragraphs)
    {
        var model = new RichTextModel();
        var text = new System.Text.StringBuilder();
        model._paragraphs.Clear();
        bool first = true;
        foreach (var paragraph in paragraphs.Where(p => p is not null))
        {
            if (!first)
            {
                text.Append('\n');
                model._formats.Add(model._formats.Count > 0 ? model._formats[^1] : CharFormat.Default);
            }
            first = false;
            model._paragraphs.Add(new ParagraphFormat(paragraph.Alignment, paragraph.LineSpacingMm));
            foreach (var run in (paragraph.Runs ?? []).Where(r => r is not null))
            {
                var format = CharFormat.Of(run);
                string value = (run.Text ?? "").Replace("\r\n", " ", StringComparison.Ordinal).Replace('\n', ' ').Replace('\r', ' ');
                text.Append(value);
                for (int i = 0; i < value.Length; i++) model._formats.Add(format);
                if (model._formats.Count == 0 || value.Length == 0) model.DefaultFormat = format;
            }
        }
        if (model._paragraphs.Count == 0) model._paragraphs.Add(ParagraphFormat.Default);
        model.Text = text.ToString();
        if (model._formats.Count > 0) model.DefaultFormat = model._formats[0];
        return model;
    }

    /// <summary>Ersetzt den ganzen Inhalt durch diese Absätze (z. B. RTF aus der Zwischenablage).</summary>
    public void Load(IEnumerable<RichTextParagraph> paragraphs)
    {
        var other = From(paragraphs);
        _formats.Clear();
        _formats.AddRange(other._formats);
        _paragraphs.Clear();
        _paragraphs.AddRange(other._paragraphs);
        Text = other.Text;
        DefaultFormat = other.DefaultFormat;
        _typing = null;
    }

    /// <summary>Formatierung des Zeichens an <paramref name="index"/> (bzw. davor am Ende); leerer Text: das Standardformat.</summary>
    public CharFormat FormatAt(int index)
    {
        if (_formats.Count == 0) return _typing ?? DefaultFormat;
        index = Math.Clamp(index, 0, _formats.Count - 1);
        return _formats[index];
    }

    /// <summary>Format zum Weiterschreiben an der Schreibmarke: das gewählte oder das des Zeichens davor.</summary>
    public CharFormat FormatForTyping(int caret) => _typing ?? (caret > 0 ? FormatAt(caret - 1) : FormatAt(0));

    /// <summary>Index des Absatzes, in dem das Zeichen <paramref name="index"/> steht.</summary>
    public int ParagraphOf(int index)
    {
        int count = 0;
        for (int i = 0; i < Math.Min(index, Text.Length); i++)
            if (Text[i] == '\n') count++;
        return count;
    }

    /// <summary>Format des Absatzes.</summary>
    public ParagraphFormat Paragraph(int index) => _paragraphs[Math.Clamp(index, 0, _paragraphs.Count - 1)];

    /// <summary>
    /// Übernimmt einen neuen Text (Tippen, Einfügen, Löschen): Was vor und nach der Änderung gleich bleibt, behält seine
    /// Formatierung; eingefügte Zeichen bekommen das Format zum Weiterschreiben. Absätze behalten ihr Format, neue erben es
    /// vom Absatz, in dem sie entstehen.
    /// </summary>
    public void SetText(string text)
    {
        text = (text ?? "").Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        string old = Text;
        if (text == old) return;
        int prefix = 0;
        while (prefix < old.Length && prefix < text.Length && old[prefix] == text[prefix]) prefix++;
        int suffix = 0;
        while (suffix < old.Length - prefix && suffix < text.Length - prefix && old[^(suffix + 1)] == text[^(suffix + 1)]) suffix++;
        int removed = old.Length - prefix - suffix, inserted = text.Length - prefix - suffix;
        var format = FormatForTyping(prefix);

        int paragraph = ParagraphOf(prefix);
        int removedBreaks = old.Substring(prefix, removed).Count(c => c == '\n');
        int insertedBreaks = text.Substring(prefix, inserted).Count(c => c == '\n');
        var inherit = Paragraph(paragraph);
        if (removedBreaks > 0) _paragraphs.RemoveRange(paragraph + 1, Math.Min(removedBreaks, _paragraphs.Count - paragraph - 1));
        for (int i = 0; i < insertedBreaks; i++) _paragraphs.Insert(paragraph + 1, inherit);

        _formats.RemoveRange(prefix, removed);
        _formats.InsertRange(prefix, Enumerable.Repeat(format, inserted));
        Text = text;
        if (_formats.Count == 0) DefaultFormat = format;
        _typing = null;
    }

    /// <summary>
    /// Ändert die Formatierung der Zeichen <paramref name="start"/> … <paramref name="start"/> + <paramref name="length"/>;
    /// ohne Auswahl die Formatierung zum Weiterschreiben an <paramref name="start"/>.
    /// </summary>
    public void Apply(int start, int length, Func<CharFormat, CharFormat> change)
    {
        ArgumentNullException.ThrowIfNull(change);
        start = Math.Clamp(start, 0, _formats.Count);
        length = Math.Clamp(length, 0, _formats.Count - start);
        if (length == 0)
        {
            _typing = change(FormatForTyping(start));
            if (_formats.Count == 0) DefaultFormat = _typing;
            return;
        }
        for (int i = start; i < start + length; i++) _formats[i] = change(_formats[i]);
    }

    /// <summary>Setzt das Format der Absätze, die die Auswahl berührt.</summary>
    public void ApplyParagraphs(int start, int length, Func<ParagraphFormat, ParagraphFormat> change)
    {
        ArgumentNullException.ThrowIfNull(change);
        int first = ParagraphOf(start), last = ParagraphOf(start + Math.Max(0, length));
        for (int p = first; p <= last && p < _paragraphs.Count; p++) _paragraphs[p] = change(_paragraphs[p]);
    }

    /// <summary>Nächste Fundstelle von <paramref name="search"/> ab <paramref name="from"/> (am Ende wieder von vorn); −1 = keine.</summary>
    public int Find(string search, int from, bool matchCase)
    {
        if (string.IsNullOrEmpty(search)) return -1;
        var comparison = matchCase ? StringComparison.Ordinal : StringComparison.CurrentCultureIgnoreCase;
        from = Math.Clamp(from, 0, Text.Length);
        int index = Text.IndexOf(search, from, comparison);
        return index >= 0 ? index : Text.IndexOf(search, 0, comparison);
    }

    /// <summary>Ersetzt jede Fundstelle; die Ersetzung bekommt das Format der ersten ersetzten Stelle. Ergebnis = Anzahl.</summary>
    public int ReplaceAll(string search, string replacement, bool matchCase)
    {
        if (string.IsNullOrEmpty(search)) return 0;
        var comparison = matchCase ? StringComparison.Ordinal : StringComparison.CurrentCultureIgnoreCase;
        int count = 0, index = 0;
        while ((index = Text.IndexOf(search, index, comparison)) >= 0)
        {
            Replace(index, search.Length, replacement);
            index += replacement.Length;
            count++;
        }
        return count;
    }

    /// <summary>Ersetzt <paramref name="length"/> Zeichen ab <paramref name="start"/>; der neue Text übernimmt das Format der ersetzten Stelle.</summary>
    public void Replace(int start, int length, string replacement)
    {
        var format = FormatAt(start);
        _typing = format;
        SetText(Text[..start] + replacement + Text[(start + length)..]);
        // SetText übernimmt das Format zum Weiterschreiben nur für eingefügte Zeichen ohne gemeinsamen Anfang
        for (int i = start; i < start + replacement.Length && i < _formats.Count; i++) _formats[i] = format;
    }

    /// <summary>Die Absätze mit Stücken gleicher Formatierung (für das Objekt).</summary>
    public List<RichTextParagraph> ToParagraphs()
    {
        var result = new List<RichTextParagraph>();
        var lines = Text.Split('\n');
        int offset = 0;
        for (int p = 0; p < lines.Length; p++)
        {
            var format = Paragraph(p);
            var paragraph = new RichTextParagraph { Alignment = format.Alignment, LineSpacingMm = format.LineSpacingMm };
            string line = lines[p];
            int i = 0;
            while (i < line.Length)
            {
                var current = _formats[offset + i];
                int j = i + 1;
                while (j < line.Length && _formats[offset + j] == current) j++;
                paragraph.Runs.Add(Run(line[i..j], current));
                i = j;
            }
            // Ein leerer Absatz behält seine Schrift (für seine Höhe)
            if (line.Length == 0)
            {
                var empty = offset > 0 ? _formats[Math.Min(offset, _formats.Count) - 1] : (_formats.Count > 0 ? _formats[0] : DefaultFormat);
                paragraph.Runs.Add(Run("", empty));
            }
            result.Add(paragraph);
            offset += line.Length + 1;
        }
        return result;
    }

    private static RichTextRun Run(string text, CharFormat format) => new()
    {
        Text = text,
        FontFamily = format.FontFamily,
        FontHeightMm = format.FontHeightMm,
        Bold = format.Bold,
        Italic = format.Italic,
        Underline = format.Underline,
        Strikeout = format.Strikeout,
        Color = format.Color,
    };

    /// <summary>Kurzbeschreibung (für Tests): Text mit Stücken je Absatz.</summary>
    public override string ToString() => string.Join(" | ", ToParagraphs().Select(p =>
        string.Join("", p.Runs.Select(r => string.Create(CultureInfo.InvariantCulture, $"[{r.Text}{(r.Bold ? "*" : "")}{(r.Italic ? "/" : "")}]")))));
}
