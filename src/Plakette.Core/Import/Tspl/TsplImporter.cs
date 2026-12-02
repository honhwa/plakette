// SPDX-License-Identifier: MIT
using System.Text;
using System.Text.RegularExpressions;
using Plakette.Core.Extensibility;
using Plakette.Core.Import.Printer;
using Plakette.Core.Model;
using Plakette.Core.Resources;

namespace Plakette.Core.Import.Tspl;

/// <summary>
/// Eingebauter Import von TSPL/TSPL2 (Spezifikation §7 C18a): <c>.tspl</c>, <c>.prn</c> und <c>.txt</c> – auch Plakettes
/// eigener „Druck in Datei“ und mehrere Etiketten (je <c>PRINT</c> eines). Nur lesen: kein Befehl wird ausgeführt oder an
/// einen Drucker gesendet; was nicht übersetzt wird, steht im Bericht.
/// Quelle: „TSPL/TSPL2 Programming Manual“, TSC Auto ID Technology, 31-0000001-00 (© 2025).
/// </summary>
/// <remarks>Einstellungen wie beim ZPL-Import: <c>dpi</c> (TSPL nennt die Auflösung nicht; ohne Angabe 203 mit Hinweis), <c>label</c>.</remarks>
public sealed partial class TsplImporter : PrinterDataImporter
{
    /// <summary>Kennung des Importers.</summary>
    public const string ImporterId = "tspl";

    /// <inheritdoc/>
    public override string Id => ImporterId;

    /// <inheritdoc/>
    public override string DisplayName => PrinterImportStrings.PrinterImport_Tspl_DisplayName;

    /// <inheritdoc/>
    public override IReadOnlyList<string> Extensions { get; } = [".tspl", ".prn", ".txt"];

    /// <inheritdoc/>
    public override PrinterLanguage Language => PrinterLanguage.Tspl;

    /// <inheritdoc/>
    internal override string MessagePrefix => "Tspl";

    /// <inheritdoc/>
    internal override IReadOnlyList<string> OwnCodes { get; } = ["block", "program", "file"];

    /// <summary>Meldet den Importer im Katalog an (beim Start der App, in Tests).</summary>
    public static void Register(ModuleCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        catalog.AddImporter(new TsplImporter());
    }

    /// <inheritdoc/>
    /// <remarks>
    /// Erkannt am Inhalt: <c>SIZE</c> mit Maß bzw. <c>CLS</c> und dazu ein weiterer TSPL-Befehl am Zeilenanfang (<c>GAP</c>,
    /// <c>BLINE</c>, <c>PRINT</c>, <c>TEXT</c>, <c>BAR</c>, <c>BITMAP</c>, <c>BARCODE</c> …). ZPL (<c>^XA</c>) und ein CPCL-Kopf gehen vor.
    /// </remarks>
    public override bool CanImport(string fileName, ReadOnlySpan<byte> header)
    {
        string text = Encoding.Latin1.GetString(header);
        if (text.Contains("^XA", StringComparison.OrdinalIgnoreCase)) return false;
        bool anchor = false;
        int others = 0;
        foreach (var raw in text.Split('\n'))
        {
            string line = raw.TrimEnd('\r').TrimStart();
            if (CpclImporterHeader().IsMatch(line)) return false;
            if (Anchor().IsMatch(line)) anchor = true;
            else if (Command().IsMatch(line)) others++;
        }
        return anchor && others > 0;
    }

    /// <inheritdoc/>
    internal override LabelDocument Interpret(byte[] data, PrinterLabelBuilder builder, string sourceName, CancellationToken cancellationToken) =>
        new TsplInterpreter(data, builder).Run(sourceName, cancellationToken);

    [GeneratedRegex(@"^(SIZE\s+\d|CLS\s*$)", RegexOptions.IgnoreCase)]
    private static partial Regex Anchor();

    [GeneratedRegex(@"^(GAP|BLINE|PRINT|TEXT|BAR|BOX|BITMAP|BARCODE|QRCODE|DENSITY|SPEED|DIRECTION|REFERENCE|CODEPAGE|BLOCK|DMATRIX|REVERSE|ERASE)\s", RegexOptions.IgnoreCase)]
    private static partial Regex Command();

    [GeneratedRegex(@"^!\s+\d+\s+\d+\s+\d+\s+\d+\s+\d+\s*$")]
    private static partial Regex CpclImporterHeader();
}
