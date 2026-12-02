// SPDX-License-Identifier: MIT
using Plakette.Core.Extensibility;
using Plakette.Core.Import.PrinterCode;
using Plakette.Core.Model;

namespace Plakette.Core.Import.Dpl;

/// <summary>
/// Eingebauter Import von DPL (Spezifikation §7 C18b): <c>.dpl</c> (Druck in Datei), <c>.prn</c> und <c>.txt</c> mit
/// DPL-Inhalt. Grundlage sind dieselben öffentlichen Unterlagen wie beim Erzeuger: „E-Class DPL Programmer's Manual“,
/// Datamax, und „Programmer's Reference Manual for DGL, a Datamax DPL Printer Protocol Interpreter“, Printronix (2016);
/// die Stellen stehen an den Befehlen im <see cref="DplInterpreter"/>.
/// </summary>
public sealed class DplImporter : PrinterCodeImporter
{
    /// <summary>Kennung des Importers.</summary>
    public const string ImporterId = "dpl";

    /// <summary>Neuer Importer.</summary>
    public DplImporter() : base(ImporterId, PrinterLanguage.Dpl, "PrinterImport_Dpl_", [".dpl", ".prn", ".txt"])
    {
    }

    /// <summary>Meldet den Importer im Katalog an (beim Start der App, in Tests).</summary>
    public static void Register(ModuleCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        catalog.AddImporter(new DplImporter());
    }

    /// <inheritdoc/>
    /// <remarks>
    /// DPL erkennt der Importer am ersten Befehl: nach Leerraum und Sofortbefehlen (<c>&lt;SOH&gt;</c> + Buchstabe) folgt
    /// <c>&lt;STX&gt;</c> mit einem Buchstaben (Systembefehl, DGL-Handbuch Kapitel 2 „System-Level Command Functions“).
    /// </remarks>
    public override bool CanImport(string fileName, ReadOnlySpan<byte> header)
    {
        var start = SkipBlank(header, skipStx: false);
        while (start.Length >= 2 && start[0] == 0x01 && start[1] is >= (byte)'#' and <= (byte)'z') start = SkipBlank(start[2..], skipStx: false);
        return start.Length >= 2 && start[0] == 0x02 && start[1] is >= (byte)'A' and <= (byte)'Z' or >= (byte)'a' and <= (byte)'z';
    }

    /// <inheritdoc/>
    private protected override LabelDocument Interpret(PrinterCodeSession session, CancellationToken cancellationToken) =>
        new DplInterpreter(session).Run(cancellationToken);
}
