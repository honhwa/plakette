// SPDX-License-Identifier: MIT
using Plakette.Core.Model;

namespace Plakette.Core.Printing.Jobs;

/// <summary>
/// Der Drucker, an den ein Etikett gebunden ist (Kapitel 14 OB-087, OB-108, UI-769, DR-040, Nachtrag B10: mehrere
/// Druckerbindungen): „immer den Standarddrucker“, sonst die Kennung bzw. der Name aus <see cref="LabelSetup.Printer"/>,
/// sonst der erste eingerichtete Ersatzdrucker aus <see cref="LabelSetup.AlternativePrinters"/>.
/// </summary>
public static class PrinterBindings
{
    /// <summary>Der gebundene Drucker unter den eingerichteten; null = keine Bindung bzw. keiner davon eingerichtet.</summary>
    public static PrinterDefinition? Find(LabelSetup setup, IReadOnlyList<PrinterDefinition> printers, string? defaultPrinterId)
    {
        ArgumentNullException.ThrowIfNull(setup);
        ArgumentNullException.ThrowIfNull(printers);
        foreach (var binding in new[] { setup.Printer }.Concat(setup.AlternativePrinters ?? []))
        {
            if (binding is null) continue;
            if (binding.UseDefaultPrinter)
            {
                var standard = printers.FirstOrDefault(p => p.Id == defaultPrinterId) ?? printers.FirstOrDefault();
                if (standard is not null) return standard;
                continue;
            }
            if (Match(binding, printers) is { } found) return found;
        }
        return null;
    }

    /// <summary>Der eingerichtete Drucker zu einer Bindung (Kennung, sonst Name ohne Groß-/Kleinschreibung); null = keiner.</summary>
    public static PrinterDefinition? Match(PrinterBinding binding, IReadOnlyList<PrinterDefinition> printers)
    {
        ArgumentNullException.ThrowIfNull(binding);
        ArgumentNullException.ThrowIfNull(printers);
        if (!string.IsNullOrWhiteSpace(binding.PrinterId) && printers.FirstOrDefault(p => p.Id == binding.PrinterId) is { } byId) return byId;
        if (!string.IsNullOrWhiteSpace(binding.PrinterName))
        {
            string name = binding.PrinterName.Trim();
            return printers.FirstOrDefault(p => string.Equals(p.Name.Trim(), name, StringComparison.OrdinalIgnoreCase))
                ?? printers.FirstOrDefault(p => p.Kind == PrinterKind.System && string.Equals(p.Address?.Trim(), name, StringComparison.OrdinalIgnoreCase));
        }
        return null;
    }

    /// <summary>Eine Bindung an <paramref name="printer"/> (Kennung und Name beim Speichern), Sprache und Optionen bleiben.</summary>
    public static PrinterBinding Bind(PrinterBinding? existing, PrinterDefinition printer)
    {
        ArgumentNullException.ThrowIfNull(printer);
        var binding = existing ?? new PrinterBinding();
        binding.PrinterId = printer.Id;
        binding.PrinterName = printer.Name;
        binding.UseDefaultPrinter = false;
        return binding;
    }
}
