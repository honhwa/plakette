// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Text;
using Plakette.Core.Resources;

namespace Plakette.Core.Data;

/// <summary>
/// Strukturierte Daten: ANSI MH10.8.2 (ASC Data Identifier: Kennung und Wert, mehrere durch GS getrennt) und
/// Transfer Data Syntax nach ISO/IEC 15434 (Umschlag „[)&gt;“ RS, je Format Kopf, Datenelemente durch GS getrennt,
/// RS; am Ende EOT). Die einzige Auswertung beider Funktionen; der Barcode-Editor (B6, <c>StructuredContent</c>) ruft sie
/// über <see cref="FunctionAdapters"/>.
/// </summary>
internal static class StructuredData
{
    private const char Gs = '\u001D';
    private const char Rs = '\u001E';
    private const char Eot = '\u0004';

    public static FunctionResult Mh10(Mh10Function function, IFunctionContext context)
    {
        var parts = new List<string>();
        foreach (var element in function.Elements ?? [])
        {
            if (element is null) continue;
            string identifier = (element.Identifier ?? "").Trim().ToUpperInvariant();
            if (!IsDataIdentifier(identifier)) return FunctionResult.Fail(Format(DataStrings.Data_Mh10_IdentifierInvalid, identifier));
            var value = context.Render(element.Value);
            if (value.Error is not null) return value;
            // Numerische Datenbezeichner des Katalogs (B6) brauchen Ziffern
            if (Barcodes.Symbologies.StructuredContent.Mh10Catalog.FirstOrDefault(e => e.Identifier == identifier) is { Kind: "n" }
                && !value.Value!.All(char.IsAsciiDigit))
                return FunctionResult.Fail(Format(BarcodeStrings.Barcode_Mh10_Numeric, identifier));
            parts.Add(identifier + value.Value);
        }
        return FunctionResult.Ok(string.Join(Gs, parts));
    }

    /// <summary>Datenbezeichner nach ANSI MH10.8.2: bis zu drei Ziffern, dann genau ein Buchstabe (z. B. „P“, „1P“, „25S“).</summary>
    internal static bool IsDataIdentifier(string identifier) =>
        identifier.Length is >= 1 and <= 4 && char.IsAsciiLetterUpper(identifier[^1]) && identifier[..^1].All(char.IsAsciiDigit);

    public static FunctionResult TransferSyntax(TransferSyntaxFunction function, IFunctionContext context)
    {
        // Ohne Formatblock gibt es keine Nachricht (B6)
        if (!(function.Blocks ?? []).Any(b => b is not null)) return FunctionResult.Fail(BarcodeStrings.Barcode_Tds_NoBlocks);
        var sb = new StringBuilder("[)>").Append(Rs);
        foreach (var block in function.Blocks ?? [])
        {
            if (block is null) continue;
            var elements = new List<string>();
            foreach (var element in block.Elements ?? [])
            {
                var value = context.Render(element);
                if (value.Error is not null) return value;
                elements.Add(value.Value!);
            }
            string data = string.Join(Gs, elements);
            sb.Append(Header(block, data)).Append(data).Append(Rs);
        }
        sb.Append(Eot);
        return FunctionResult.Ok(sb.ToString());
    }

    /// <summary>
    /// Kopf eines Formats: Formatkennung (zwei Ziffern), bei Transport (01) GS und Version, bei ASC X12 (03) und
    /// UN/EDIFACT (04) Version, Release und Edition direkt dahinter, bei Binärdaten (09) GS Datentyp GS Kompression GS
    /// Anzahl Bytes GS; sonst GS.
    /// </summary>
    private static string Header(TransferSyntaxBlock block, string data)
    {
        string code = block.Format switch
        {
            TransferSyntaxFormat.Transportation => "01",
            TransferSyntaxFormat.CompleteEdi => "02",
            TransferSyntaxFormat.X12 => "03",
            TransferSyntaxFormat.Edifact => "04",
            TransferSyntaxFormat.Gs1 => "05",
            TransferSyntaxFormat.Mh10 => "06",
            TransferSyntaxFormat.FreeText => "07",
            TransferSyntaxFormat.Cii => "08",
            TransferSyntaxFormat.Binary => "09",
            TransferSyntaxFormat.Reserved => "10",
            TransferSyntaxFormat.Asn => "11",
            _ => "12",
        };
        switch (block.Format)
        {
            case TransferSyntaxFormat.Transportation:
                return code + Gs + (block.Version ?? "") + Gs;
            case TransferSyntaxFormat.X12 or TransferSyntaxFormat.Edifact:
                return code + (block.Version ?? "") + (block.Release ?? "") + (block.Edition ?? "") + Gs;
            case TransferSyntaxFormat.CompleteEdi:
                return code;
            case TransferSyntaxFormat.Binary:
                string bytes = block.Bytes ?? Encoding.UTF8.GetByteCount(data).ToString(CultureInfo.InvariantCulture);
                return code + Gs + (block.DataType ?? "") + Gs + (block.Compression ?? "") + Gs + bytes + Gs;
            default:
                return code + Gs;
        }
    }

    private static string Format(string pattern, params object[] args) => string.Format(CultureInfo.CurrentCulture, pattern, args);
}
