// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Text;
using Plakette.Core.Extensibility;
using Plakette.Core.Format;
using Plakette.Core.Import.Cpcl;
using Plakette.Core.Import.Epl2;
using Plakette.Core.Import.Printer;
using Plakette.Core.Import.Tspl;
using Plakette.Core.Model;

namespace Plakette.Tests.Import.Printer;

/// <summary>Kurzschreibweisen für die Tests des Imports von EPL2, CPCL und TSPL (Spezifikation §7 C18a).</summary>
internal static class PrinterImportSupport
{
    /// <summary>Der Importer einer Sprache.</summary>
    public static PrinterDataImporter For(PrinterLanguage language) => language switch
    {
        PrinterLanguage.Epl2 => new Epl2Importer(),
        PrinterLanguage.Cpcl => new CpclImporter(),
        PrinterLanguage.Tspl => new TsplImporter(),
        _ => throw new ArgumentOutOfRangeException(nameof(language)),
    };

    /// <summary>Importiert Text (Latin-1, ein Zeichen je Byte) mit fester Auflösung; das Ergebnis ist normalisiert.</summary>
    public static ImportResult ImportAs(PrinterLanguage language, string text, int? dpi = 203, string? label = null) =>
        ImportAs(language, Encoding.Latin1.GetBytes(text), dpi, label);

    /// <summary>Importiert Bytes mit fester Auflösung; das Ergebnis ist normalisiert.</summary>
    public static ImportResult ImportAs(PrinterLanguage language, byte[] data, int? dpi = 203, string? label = null)
    {
        var settings = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (dpi is { } d) settings[PrinterDataImporter.DpiSetting] = d.ToString(CultureInfo.InvariantCulture);
        if (label is not null) settings[PrinterDataImporter.LabelSetting] = label;
        var result = For(language).Import(new MemoryStream(data), "test" + PrinterLanguagesExtension(language), new ImportOptions { Settings = settings },
            CancellationToken.None);
        LabelValidator.Normalize(result.Document);
        return result;
    }

    private static string PrinterLanguagesExtension(PrinterLanguage language) => Core.Printing.Languages.PrinterLanguages.Extension(language);

    /// <summary>Die Bytes einer lesbaren Golden-Datei (<c>LanguageGolden.Dump</c> umgekehrt).</summary>
    public static byte[] Undump(string text)
    {
        var bytes = new List<byte>(text.Length);
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c == '\r') continue;
            if (c == '\\' && i + 1 < text.Length && text[i + 1] == '\\')
            {
                bytes.Add((byte)'\\');
                i++;
            }
            else if (c == '\\' && i + 3 < text.Length && text[i + 1] == 'x')
            {
                bytes.Add(byte.Parse(text.AsSpan(i + 2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture));
                i += 3;
            }
            else bytes.Add((byte)c);
        }
        return [.. bytes];
    }

    /// <summary>Die Golden-Datei <paramref name="name"/> als Bytes.</summary>
    public static byte[] Golden(string name) =>
        Undump(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Printing", "Languages", "Golden", name + ".golden"), Encoding.UTF8));

    /// <summary>Alle Codes des Berichts, die der Importer kennt (gemeinsame und eigene).</summary>
    public static HashSet<string> KnownCodes(PrinterDataImporter importer) => [.. PrinterDataImporter.CommonCodes, .. importer.OwnCodes];

    /// <summary>Einträge des Berichts mit diesem Ergebnis als „Code (Werte)“ (für Meldungen der Tests).</summary>
    public static string[] Entries(ImportReport report, ImportOutcome outcome) =>
        [.. report.Entries.Where(e => e.Outcome == outcome).Select(e => e.Code + " (" + string.Join(", ", e.Arguments) + ") @ " + e.Location)];
}
