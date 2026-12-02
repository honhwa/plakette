// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Text;
using Plakette.Core.Data;
using Plakette.Core.Extensibility;
using Plakette.Core.Format;
using Plakette.Core.Import.Dpl;
using Plakette.Core.Import.Jscript;
using Plakette.Core.Import.PrinterCode;
using Plakette.Core.Import.Sbpl;
using Plakette.Core.Import.Zpl;
using Plakette.Core.Model;
using Plakette.Core.Printing;
using Plakette.Core.Printing.Languages;
using Plakette.Tests.Printing.Languages.Independent;

namespace Plakette.Tests.Import.PrinterCode;

/// <summary>Kurzschreibweisen für die Tests des Imports von DPL, SBPL und cab JScript (Spezifikation §7 C18b).</summary>
internal static class PrinterCodeImportSupport
{
    /// <summary>Die drei Sprachen von C18b.</summary>
    public static readonly PrinterLanguage[] Languages = [PrinterLanguage.Dpl, PrinterLanguage.Sbpl, PrinterLanguage.Jscript];

    /// <summary>Ein Katalog wie nach dem Start der App: ZPL zuerst, dann DPL, SBPL, JScript.</summary>
    public static ModuleCatalog AllImporters()
    {
        var catalog = new ModuleCatalog();
        ZplImporter.Register(catalog);
        DplImporter.Register(catalog);
        SbplImporter.Register(catalog);
        JscriptImporter.Register(catalog);
        return catalog;
    }

    /// <summary>Der Importer einer Sprache.</summary>
    public static PrinterCodeImporter For(PrinterLanguage language) => language switch
    {
        PrinterLanguage.Dpl => new DplImporter(),
        PrinterLanguage.Sbpl => new SbplImporter(),
        _ => new JscriptImporter(),
    };

    /// <summary>Importiert Bytes (mit Auflösung, wenn angegeben); das Ergebnis ist normalisiert.</summary>
    public static ImportResult Read(PrinterLanguage language, byte[] data, int? dpi = null, string? label = null)
    {
        var settings = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (dpi is { } d) settings[PrinterCodeImporter.DpiSetting] = d.ToString(CultureInfo.InvariantCulture);
        if (label is not null) settings[PrinterCodeImporter.LabelSetting] = label;
        var result = For(language).Import(new MemoryStream(data), "test" + PrinterLanguages.Extension(language), new ImportOptions
        {
            Settings = settings,
            Culture = CultureInfo.InvariantCulture,
        }, CancellationToken.None);
        LabelValidator.Normalize(result.Document);
        return result;
    }

    /// <summary>Text als Bytes (Latin-1), <c>{ESC}</c>/<c>{STX}</c>/<c>{CR}</c> als Steuerzeichen.</summary>
    public static byte[] Bytes(string text) => Encoding.Latin1.GetBytes(text.Replace("{ESC}", "\u001B", StringComparison.Ordinal)
        .Replace("{STX}", "\u0002", StringComparison.Ordinal).Replace("{CR}", "\r", StringComparison.Ordinal));

    /// <summary>Die Bytes, die Plakette für das Etikett in seiner Sprache druckt.</summary>
    public static byte[] Write(LabelDocument document, int quantity = 1, int copies = 1) =>
        PrinterLanguages.WriteJob(new PrintJob(document, quantity, copies, new Dictionary<string, string>(), new Dictionary<string, long>()),
            new FixedClock(new DateTimeOffset(2026, 12, 2, 9, 0, 0, TimeSpan.Zero)), document.Setup.Printer!.Language);

    /// <summary>Werte des ersten Etiketts (Variablen mit Standardwert, Zähler mit dem Start).</summary>
    public static ResolvedLabel Values(LabelDocument document) =>
        new LabelDataEngine(document, new Dictionary<string, string>(), new Dictionary<string, long>(),
            new FixedClock(new DateTimeOffset(2026, 12, 2, 9, 0, 0, TimeSpan.Zero))).Resolve(0);

    /// <summary>Die Vorschau (Ziel Druck, 1 Bit, Punktraster der gebundenen Sprache).</summary>
    public static IndependentCanvas Raster(LabelDocument document) => ReferencePreview.Render(document, Values(document));

    /// <summary>Die Bytes eines Golden Files der Sprachen (Umkehrung von <c>LanguageGolden.Dump</c>).</summary>
    public static byte[] Golden(string name)
    {
        var text = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Printing", "Languages", "Golden", name + ".golden"), Encoding.UTF8)
            .Replace("\r\n", "\n", StringComparison.Ordinal);
        var bytes = new List<byte>(text.Length);
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] == '\\' && i + 1 < text.Length && text[i + 1] == '\\')
            {
                bytes.Add((byte)'\\');
                i++;
            }
            else if (text[i] == '\\' && i + 3 < text.Length && text[i + 1] == 'x')
            {
                bytes.Add(byte.Parse(text.AsSpan(i + 2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture));
                i += 3;
            }
            else bytes.Add((byte)text[i]);
        }
        return [.. bytes];
    }

    /// <summary>Alle Einträge mit diesem Ergebnis als Codes (für Meldungen der Tests).</summary>
    public static string[] Codes(ImportResult result, ImportOutcome outcome) =>
        [.. result.Report.Entries.Where(e => e.Outcome == outcome).Select(e => e.Code + "(" + string.Join(",", e.Arguments) + ")")];
}
