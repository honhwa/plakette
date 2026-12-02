// SPDX-License-Identifier: MIT
using System.Text;
using System.Text.RegularExpressions;
using Plakette.Core.Extensibility;
using Plakette.Core.Import.PrinterCode;
using Plakette.Core.Model;

namespace Plakette.Core.Import.Jscript;

/// <summary>
/// Eingebauter Import von cab JScript (Spezifikation §7 C18b): <c>.jscript</c> (Druck in Datei), <c>.prn</c> und
/// <c>.txt</c> mit JScript-Inhalt. Grundlage ist allein das öffentliche „JScript Programming Manual“ von cab, Ausgabe
/// 07/2026, Firmware 5.48 (dieselbe Quelle wie der Erzeuger); die Abschnitte stehen an den Befehlen im
/// <see cref="JscriptInterpreter"/>. Eigener Code nach der Beschreibung, kein Text und kein Beispiel aus dem Handbuch.
/// </summary>
public sealed partial class JscriptImporter : PrinterCodeImporter
{
    /// <summary>Kennung des Importers.</summary>
    public const string ImporterId = "jscript";

    /// <summary>Neuer Importer.</summary>
    public JscriptImporter() : base(ImporterId, PrinterLanguage.Jscript, "PrinterImport_Jscript_", [".jscript", ".prn", ".txt"])
    {
    }

    /// <summary>Meldet den Importer im Katalog an (beim Start der App, in Tests).</summary>
    public static void Register(ModuleCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        catalog.AddImporter(new JscriptImporter());
    }

    /// <inheritdoc/>
    /// <remarks>
    /// JScript erkennt der Importer an seinen Zeilen: Die erste Zeile lädt ein Bild (3.3 <c>d TYPE;name</c>) und danach
    /// beginnen die Daten mit <c>ESC .</c>, <c>ESC :</c> oder <c>&lt;BASE64&gt;</c> – oder der Kopf enthält einen Auftrag (4.10
    /// <c>J</c>) bzw. die Maßeinheit (3.9 <c>m m</c>/<c>m i</c>) zusammen mit der Etikettengröße (4.15 <c>S</c> mit Semikolon
    /// oder fünf Zahlen) oder einem Feld (4.16 <c>T</c>, 4.2 <c>B</c>, 4.7 <c>G</c>, 4.9 <c>I</c>). EPL2 (<c>N</c>, <c>q</c>,
    /// <c>JF</c>) und ZPL (<c>^XA</c>) passen nicht.
    /// </remarks>
    public override bool CanImport(string fileName, ReadOnlySpan<byte> header)
    {
        var start = SkipBlank(header, skipStx: false);
        string text = Encoding.Latin1.GetString(start);
        if (text.Contains("^XA", StringComparison.OrdinalIgnoreCase)) return false;
        var lines = text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
        if (lines.Length == 0) return false;
        if (Download().IsMatch(lines[0]))
        {
            int after = text.IndexOf('\n', StringComparison.Ordinal);
            if (after < 0 || after + 1 >= text.Length) return lines.Length == 1;
            string rest = text[(after + 1)..];
            return rest.StartsWith("\u001B.", StringComparison.Ordinal) || rest.StartsWith("\u001B:", StringComparison.Ordinal)
                || rest.StartsWith("<BASE64>", StringComparison.OrdinalIgnoreCase);
        }
        bool job = false, field = false;
        foreach (var raw in lines)
        {
            string line = raw.Trim();
            if (line == "J" || line.StartsWith("J ", StringComparison.Ordinal) || Unit().IsMatch(line)) job = true;
            else if (Size().IsMatch(line) || FieldLine().IsMatch(line)) field = true;
        }
        return job && field;
    }

    [GeneratedRegex(@"^d\s*(BMP|PCX|GIF|PNG|TIF|IMG|MAC|ASC);[^;]{1,16}", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex Download();

    [GeneratedRegex(@"^m\s*[mi]$", RegexOptions.CultureInvariant)]
    private static partial Regex Unit();

    [GeneratedRegex(@"^S\s*(\[?[a-z0-9]{1,2};)?-?[0-9.]+,-?[0-9.]+,[0-9.]+,[0-9.]+,[0-9.]+", RegexOptions.CultureInvariant)]
    private static partial Regex Size();

    [GeneratedRegex(@"^[TBGI](:[A-Za-z][A-Za-z0-9]*;)?\s*-?[0-9.]+,-?[0-9.]+,[0-9.]+[,;]", RegexOptions.CultureInvariant)]
    private static partial Regex FieldLine();

    /// <inheritdoc/>
    private protected override LabelDocument Interpret(PrinterCodeSession session, CancellationToken cancellationToken) =>
        new JscriptInterpreter(session).Run(cancellationToken);
}
