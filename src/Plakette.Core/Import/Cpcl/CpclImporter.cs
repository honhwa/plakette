// SPDX-License-Identifier: MIT
using System.Text;
using System.Text.RegularExpressions;
using Plakette.Core.Extensibility;
using Plakette.Core.Import.Printer;
using Plakette.Core.Model;
using Plakette.Core.Resources;

namespace Plakette.Core.Import.Cpcl;

/// <summary>
/// Eingebauter Import von CPCL (Spezifikation §7 C18a): <c>.cpcl</c>, <c>.prn</c> und <c>.txt</c> – auch Plakettes eigener
/// „Druck in Datei“ und mehrere Etiketten (je Sitzung <c>! …</c> bis <c>PRINT</c> eines). Nur lesen: kein Befehl wird
/// ausgeführt oder an einen Drucker gesendet; was nicht übersetzt wird, steht im Bericht.
/// Quelle: „CPCL Programming Guide for Link-OS-Enabled Printers“, Zebra, P1073699-001 Rev. A.
/// </summary>
/// <remarks>Einstellungen wie beim ZPL-Import: <c>dpi</c> (CPCL nennt nur „volle“ bzw. „halbe“ Auflösung; ohne Angabe 203 mit Hinweis), <c>label</c>.</remarks>
public sealed partial class CpclImporter : PrinterDataImporter
{
    /// <summary>Kennung des Importers.</summary>
    public const string ImporterId = "cpcl";

    /// <inheritdoc/>
    public override string Id => ImporterId;

    /// <inheritdoc/>
    public override string DisplayName => PrinterImportStrings.PrinterImport_Cpcl_DisplayName;

    /// <inheritdoc/>
    public override IReadOnlyList<string> Extensions { get; } = [".cpcl", ".prn", ".txt"];

    /// <inheritdoc/>
    public override PrinterLanguage Language => PrinterLanguage.Cpcl;

    /// <inheritdoc/>
    internal override string MessagePrefix => "Cpcl";

    /// <inheritdoc/>
    internal override IReadOnlyList<string> OwnCodes { get; } = ["session", "session.unterminated", "outsideSession", "utility", "units", "block"];

    /// <summary>Meldet den Importer im Katalog an (beim Start der App, in Tests).</summary>
    public static void Register(ModuleCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        catalog.AddImporter(new CpclImporter());
    }

    /// <inheritdoc/>
    /// <remarks>Erkannt am Kopf einer Etikett-Sitzung <c>! &lt;Versatz&gt; &lt;Auflösung&gt; &lt;Auflösung&gt; &lt;Höhe&gt; &lt;Menge&gt;</c> (6.1); ZPL (<c>^XA</c>) geht vor.</remarks>
    public override bool CanImport(string fileName, ReadOnlySpan<byte> header)
    {
        string text = Encoding.Latin1.GetString(header);
        if (text.Contains("^XA", StringComparison.OrdinalIgnoreCase)) return false;
        foreach (var raw in text.Split('\n'))
            if (SessionHeader().IsMatch(raw.TrimEnd('\r'))) return true;
        return false;
    }

    /// <inheritdoc/>
    internal override LabelDocument Interpret(byte[] data, PrinterLabelBuilder builder, string sourceName, CancellationToken cancellationToken) =>
        new CpclInterpreter(data, builder).Run(sourceName, cancellationToken);

    /// <summary>Kopf einer Etikett-Sitzung (6.1).</summary>
    [GeneratedRegex(@"^\s*!\s+-?\d+(\.\d+)?\s+\d+\s+\d+\s+\d+(\.\d+)?\s+\d+\s*$")]
    internal static partial Regex SessionHeader();
}
