// SPDX-License-Identifier: MIT
using Plakette.Core.Extensibility;
using Plakette.Core.Import.PrinterCode;
using Plakette.Core.Model;

namespace Plakette.Core.Import.Sbpl;

/// <summary>
/// Eingebauter Import von SBPL (Spezifikation §7 C18b): <c>.sbpl</c> (Druck in Datei), <c>.prn</c> und <c>.txt</c> mit
/// SBPL-Inhalt. Grundlage ist allein die öffentliche Programmieranleitung „CX208/212 Desktop Printer Programming Guide“,
/// SATO America, PN 9001092 Rev. A (2001), als öffentliche Kopie auf Fremdseiten (SATO bietet sie nicht selbst an; Herkunft
/// im <see cref="SbplInterpreter"/>); die Seiten stehen an den Befehlen.
/// </summary>
public sealed class SbplImporter : PrinterCodeImporter
{
    /// <summary>Kennung des Importers.</summary>
    public const string ImporterId = "sbpl";

    /// <summary>Neuer Importer.</summary>
    public SbplImporter() : base(ImporterId, PrinterLanguage.Sbpl, "PrinterImport_Sbpl_", [".sbpl", ".prn", ".txt"])
    {
    }

    /// <summary>Meldet den Importer im Katalog an (beim Start der App, in Tests).</summary>
    public static void Register(ModuleCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        catalog.AddImporter(new SbplImporter());
    }

    /// <inheritdoc/>
    /// <remarks>
    /// SBPL erkennt der Importer am Beginn eines Auftrags: nach Leerraum und den Rahmenzeichen STX/ETX folgt <c>ESC A</c>
    /// (S. 6, „Start/Stop Label“ S. 69) und danach ein weiterer Befehl, ein Zeilenende oder die Größe <c>A1</c>.
    /// </remarks>
    public override bool CanImport(string fileName, ReadOnlySpan<byte> header)
    {
        var start = SkipBlank(header, skipStx: true);
        if (start.Length < 2 || start[0] != 0x1B || start[1] != (byte)'A') return false;
        if (start.Length == 2) return true;
        byte next = start[2];
        return next is 0x1B or 0x0D or 0x0A or 0x20 or 0x03 or (byte)'1' or (byte)'3' or (byte)'R';
    }

    /// <inheritdoc/>
    private protected override LabelDocument Interpret(PrinterCodeSession session, CancellationToken cancellationToken) =>
        new SbplInterpreter(session).Run(cancellationToken);
}
