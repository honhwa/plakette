// SPDX-License-Identifier: MIT
using System.Text;
using System.Text.RegularExpressions;
using Plakette.Core.Extensibility;
using Plakette.Core.Import.Printer;
using Plakette.Core.Model;
using Plakette.Core.Resources;

namespace Plakette.Core.Import.Epl2;

/// <summary>
/// Eingebauter Import von EPL2 (Spezifikation §7 C18a): <c>.epl</c>, <c>.prn</c> und <c>.txt</c> – auch Plakettes eigener
/// „Druck in Datei“, mehrere Etiketten (je <c>P</c> eines), gespeicherte Formulare (<c>FS</c> … <c>FE</c>, Abruf mit
/// <c>FR</c> und Werten nach <c>?</c>), Variablen (<c>V</c>) und Zähler (<c>C</c>). Nur lesen: kein Befehl wird ausgeführt
/// oder an einen Drucker gesendet; was nicht übersetzt wird, steht im Bericht.
/// Quelle: „EPL Programming Guide“, Zebra, 14245L-003 Rev. A (12/16/13), Befehlsreferenz.
/// </summary>
/// <remarks>Einstellungen wie beim ZPL-Import: <c>dpi</c> (EPL2 nennt die Auflösung nicht; ohne Angabe 203 mit Hinweis), <c>label</c>.</remarks>
public sealed partial class Epl2Importer : PrinterDataImporter
{
    /// <summary>Kennung des Importers.</summary>
    public const string ImporterId = "epl2";

    /// <inheritdoc/>
    public override string Id => ImporterId;

    /// <inheritdoc/>
    public override string DisplayName => PrinterImportStrings.PrinterImport_Epl2_DisplayName;

    /// <inheritdoc/>
    public override IReadOnlyList<string> Extensions { get; } = [".epl", ".prn", ".txt"];

    /// <inheritdoc/>
    public override PrinterLanguage Language => PrinterLanguage.Epl2;

    /// <inheritdoc/>
    internal override string MessagePrefix => "Epl2";

    /// <inheritdoc/>
    internal override IReadOnlyList<string> OwnCodes { get; } = ["form", "form.stored", "form.missing", "form.values", "form.value", "form.unterminated"];

    /// <summary>Meldet den Importer im Katalog an (beim Start der App, in Tests).</summary>
    public static void Register(ModuleCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        catalog.AddImporter(new Epl2Importer());
    }

    /// <inheritdoc/>
    /// <remarks>
    /// Erkannt am Inhalt: typische Zeilen wie <c>N</c> (Bildspeicher leeren), <c>q…</c>/<c>Q…,…</c> (Breite, Länge),
    /// <c>A…</c>/<c>B…</c> mit Lage und Drehung, <c>P…</c>, <c>FR"…"</c>; mindestens eine Zeile muss ein Objekt, eine Größe
    /// oder ein Formular sein (nur <c>N</c> und <c>P1</c> reichen nicht). Dateien mit ZPL (<c>^XA</c> außerhalb von
    /// Anführungszeichen), einem CPCL-Kopf (<c>! 0 200 200 …</c>) oder TSPL-Befehlen (<c>SIZE</c>, <c>CLS</c>) sind kein EPL2.
    /// </remarks>
    public override bool CanImport(string fileName, ReadOnlySpan<byte> header)
    {
        string text = Encoding.Latin1.GetString(header);
        int score = 0;
        bool anchor = false, content = false;
        foreach (var raw in text.Split('\n'))
        {
            string line = raw.TrimEnd('\r');
            if (Foreign().IsMatch(line) || Unquoted(line).Contains("^XA", StringComparison.OrdinalIgnoreCase)) return false;
            bool setup = Setup().IsMatch(line) || Form().IsMatch(line), item = Item().IsMatch(line);
            content |= setup || item;
            if (line.Trim() == "N" || setup)
            {
                score += 2;
                anchor = true;
            }
            else if (item || Print().IsMatch(line) || line.StartsWith("I8,", StringComparison.Ordinal)) score++;
        }
        return anchor && content && score >= 3;
    }

    /// <summary>Die Zeile ohne Texte in Anführungszeichen (<c>\"</c> im Text beendet ihn nicht).</summary>
    private static string Unquoted(string line)
    {
        var result = new StringBuilder(line.Length);
        bool quoted = false;
        for (int i = 0; i < line.Length; i++)
        {
            char c = line[i];
            if (quoted && c == '\\')
            {
                i++;
                continue;
            }
            if (c == '"') quoted = !quoted;
            else if (!quoted) result.Append(c);
        }
        return result.ToString();
    }

    /// <inheritdoc/>
    internal override LabelDocument Interpret(byte[] data, PrinterLabelBuilder builder, string sourceName, CancellationToken cancellationToken) =>
        new Epl2Interpreter(data, builder).Run(sourceName, cancellationToken);

    [GeneratedRegex(@"^(! +\d+ +\d+ +\d+ +\d+|SIZE +\d|CLS\s*$)")]
    private static partial Regex Foreign();

    [GeneratedRegex(@"^(q\d+\s*$|Q\d+,)")]
    private static partial Regex Setup();

    [GeneratedRegex(@"^(FR|FS)""")]
    private static partial Regex Form();

    [GeneratedRegex(@"^(A|B|b|LO|LE|LW|X|GW)\d+,\d+,")]
    private static partial Regex Item();

    [GeneratedRegex(@"^P\d+(,\d+)?\s*$")]
    private static partial Regex Print();
}
