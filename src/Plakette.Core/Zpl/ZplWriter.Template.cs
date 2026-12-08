// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Plakette.Core.Data;
using Plakette.Core.Format;
using Plakette.Core.Model;
using Plakette.Core.Printing;
using Plakette.Core.Printing.Jobs;
using Plakette.Core.Rendering;
using Plakette.Core.Resources;

namespace Plakette.Core.Zpl;

// 1.5: ZPL-Vorlage mit Feldern – der Store von B10 (^DF mit ^FN), dazu am Anfang die Zuordnung Feldnummer → Variable als
// ^FX-Kommentare und ein auskommentiertes Abruf-Beispiel (^XF mit den Werten der Felder)
public static partial class ZplWriter
{
    /// <summary>Größte Länge eines Beispielwerts bzw. einer Inhaltsangabe im Kopf der Vorlage.</summary>
    private const int TemplateSampleLength = 40;

    /// <summary>
    /// Die Vorlage: derselbe Store wie „Im Drucker speichern“ (Feldnummern, Speicherort und Formatname wie dort), dazu der
    /// Kopf mit <see cref="ZplTemplate.Marker"/>, der Zuordnung und dem Abruf-Beispiel. Vorher werden Menge, Kopien und
    /// Daten wie bei <see cref="WriteJobBytes"/> geprüft.
    /// </summary>
    /// <exception cref="ZplException">Daten, Einrichtung, Größe oder ein Objekt ungültig, oder der Store geht mit diesem Etikett nicht.</exception>
    internal static byte[] WriteTemplate(PrintJob job, LabelDataEngine engine, long maxBytes, CancellationToken ct, out string formatPath,
        out IReadOnlyList<ZplTemplateField> fields, out IReadOnlyList<string> graphicObjects)
    {
        ArgumentNullException.ThrowIfNull(job);
        ArgumentNullException.ThrowIfNull(engine);
        var errors = engine.Validate(1);
        if (errors.Count > 0) throw new ZplException(errors);
        ct.ThrowIfCancellationRequested();
        // Lesbare Namen für Objekte ohne Namen („Text 2“) – nur im Speicher, wie in der Objektliste
        ItemNames.Register(job.Document);
        var settings = (job.Settings ?? JobSettings.Default) with { Store = StoreMode.Store };
        var writer = new BlockWriter(job.Document, settings) { TemplateMode = true };
        CheckPages(job.Document);
        var output = new ZplOutput(maxBytes);
        writer.WriteStore(engine.Resolve(0), output);
        formatPath = writer.FormatPath;
        fields = writer.TemplateFields;
        graphicObjects = writer.TemplateGraphics;
        return output.ToArray();
    }

    private sealed partial class BlockWriter
    {
        private readonly SortedDictionary<int, ZplTemplateField> _templateFields = [];
        private readonly List<string> _templateGraphics = [];

        /// <summary>1.5: Vorlage mit Feldern schreiben (Kopf mit Zuordnung und Abruf-Beispiel, Felder gemerkt).</summary>
        public bool TemplateMode { get; init; }

        /// <summary>Pfad des gespeicherten Formats im Drucker (z. B. <c>R:VERSAND.ZPL</c>).</summary>
        public string FormatPath => _formatPath;

        /// <summary>Die Felder der Vorlage nach Nummer.</summary>
        public IReadOnlyList<ZplTemplateField> TemplateFields => [.. _templateFields.Values];

        /// <summary>Objekte mit Datenquellen, die als Grafik mit dem Vorschauwert gesendet werden (kein Feld).</summary>
        public IReadOnlyList<string> TemplateGraphics => _templateGraphics;

        /// <summary>Ein variables Objekt geht als Grafik (mit dem Vorschauwert) in die Vorlage, nicht als Feld.</summary>
        private void RecordTemplateGraphic(LabelItem item)
        {
            string name = TemplateItemName(item);
            if (!_templateGraphics.Contains(name, StringComparer.Ordinal)) _templateGraphics.Add(name);
        }

        /// <summary>
        /// Merkt ein Feld der Vorlage: Name der Variablen, wenn der Inhalt genau ein Platzhalter einer Variablen ist, sonst
        /// ein Name aus dem Objekt (mit dem Inhalt als Angabe); dazu der Wert der Vorschau als Beispiel und ob die Daten in
        /// der Form des Druckers stehen (z. B. Zeichensatzwechsel im Code 128) statt als Wert der Variablen.
        /// </summary>
        private void RecordTemplateField(LabelItem item, int number, Match match)
        {
            if (_templateFields.ContainsKey(number)) return;
            char? indicator = match.Groups["ind"].Success ? match.Groups["ind"].Value[0] : null;
            // Die Felddaten als Bytes (UTF-8, ^CI28) lesen, ^FH-Folgen aufgelöst
            string raw = Encoding.Latin1.GetString(Utf8NoBom.GetBytes(match.Groups["data"].Value));
            string sample = Import.Zpl.ZplText.Decode(raw, indicator, Utf8NoBom);
            string? variable = SingleVariable(item);
            bool printerForm = false;
            if (variable is not null)
            {
                string value = LabelRenderer.ResolveContent(item, _data, out _);
                printerForm = !string.Equals(value, sample, StringComparison.Ordinal);
            }
            string name = variable ?? TemplateObjectName(item, number);
            string? source = variable is null ? string.Join(" ", LabelValidator.ItemContents(item).Where(c => !string.IsNullOrEmpty(c))) : null;
            var names = LabelValidator.ItemContents(item).SelectMany(c => Template.Parse(c).ReferencedNames).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            _templateFields[number] = new ZplTemplateField(number, name, source, sample, printerForm, item.Id ?? "", names);
        }

        /// <summary>Der Name der Variablen, wenn der Inhalt des Objekts genau ein Platzhalter einer Variablen des Etiketts ist; sonst null.</summary>
        private string? SingleVariable(LabelItem item)
        {
            string? content = item switch
            {
                TextItemBase text => text.Content,
                BarcodeItem { CompositeContent: null or "" } barcode => barcode.Content,
                _ => null,
            };
            if (content is null) return null;
            var parsed = Template.Parse(content);
            if (!parsed.IsValid || parsed.Parts.Count != 1 || !parsed.Parts[0].IsPlaceholder) return null;
            string name = parsed.Parts[0].Text;
            return (_document.PrimaryLabel.Variables ?? []).FirstOrDefault(v => v is not null && string.Equals(v.Name, name, StringComparison.OrdinalIgnoreCase))?.Name;
        }

        /// <summary>
        /// Name eines Felds aus dem Objekt (für Inhalte aus Text und Werten): ein gültiger Variablenname aus dem Namen des
        /// Objekts, der keine Variable des Etiketts verdeckt.
        /// </summary>
        private string TemplateObjectName(LabelItem item, int number)
        {
            var sb = new StringBuilder();
            foreach (char c in TemplateItemName(item))
            {
                if (sb.Length >= 40) break;
                sb.Append(char.IsLetterOrDigit(c) || c == '_' ? c : '_');
            }
            string name = sb.ToString().Trim('_');
            if (name.Length == 0) return Invariant($"FN{number}");
            if (!char.IsLetter(name[0])) name = "_" + name;
            if ((_document.PrimaryLabel.Variables ?? []).Any(v => v is not null && string.Equals(v.Name, name, StringComparison.OrdinalIgnoreCase))) name += Invariant($"_FN{number}");
            return Variable.IsValidName(name) ? name : Invariant($"FN{number}");
        }

        /// <summary>Der lesbare Name eines Objekts (eigener oder automatischer Name, sonst die Kennung).</summary>
        private static string TemplateItemName(LabelItem item) => ItemNames.NameOf(item) ?? DisplayName(item);

        /// <summary>
        /// Der Kopf der Vorlage (nach <c>^DF</c> und <c>^CI28</c>): Kennung, je Feld <c>^FX FNn = Name</c> und das
        /// Abruf-Beispiel. In Kommentaren darf kein <c>^</c> und kein <c>~</c> stehen – das Beispiel nennt die Befehle ohne
        /// Zirkumflex, Werte mit diesen Zeichen werden ersetzt.
        /// </summary>
        public string TemplateHeader()
        {
            var sb = new StringBuilder();
            sb.Append(Invariant($"^FX {ZplTemplate.Marker}^FS\n"));
            foreach (var field in _templateFields.Values)
            {
                sb.Append(Invariant($"^FX FN{field.Number} = {field.Name}"));
                if (field.Source is { Length: > 0 } source) sb.Append(" (").Append(Comment(source)).Append(')');
                sb.Append("^FS\n");
            }
            sb.Append("^FX ").Append(Comment(string.Format(CultureInfo.CurrentCulture, ExportStrings.Export_Template_Comment, _formatPath), int.MaxValue)).Append("^FS\n");
            var example = new StringBuilder(Invariant($"XA XF{_formatPath} FS"));
            foreach (var field in _templateFields.Values) example.Append(Invariant($" FN{field.Number} FD{Comment(field.Sample)} FS"));
            example.Append(" PQ1 XZ");
            sb.Append("^FX ").Append(example).Append("^FS\n");
            return sb.ToString();
        }

        /// <summary>Text für einen Kommentar: keine Steuerzeichen, kein <c>^</c>/<c>~</c>, gekürzt.</summary>
        private static string Comment(string text, int max = TemplateSampleLength)
        {
            var sb = new StringBuilder(text.Length);
            foreach (char c in text)
                sb.Append(c is '^' or '~' ? '?' : char.IsControl(c) ? ' ' : c);
            string clean = sb.ToString().Trim();
            return clean.Length <= max ? clean : clean[..max] + "…";
        }
    }
}
