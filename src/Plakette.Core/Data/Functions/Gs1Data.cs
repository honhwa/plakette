// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Text;
using Plakette.Core.Resources;

namespace Plakette.Core.Data;

/// <summary>
/// GS1-Daten aus Datenbezeichnern (GS1 General Specifications): in Klammerschreibweise für GS1-128, GS1 DataMatrix und
/// GS1 QR, unformatiert mit FNC1 als Trenner nach Datenbezeichnern ohne vorbestimmte Länge, oder als GS1 Digital Link
/// (URI mit Primärschlüssel und Qualifizierern im Pfad, übrige Datenbezeichner als Abfrage). Die Ausgabe bauen die
/// GS1-Bausteine der Barcodes (B6, <c>Gs1</c>); die Vorschau im Barcode-Editor ruft diese Auswertung.
/// </summary>
internal static class Gs1Data
{
    public static FunctionResult Evaluate(Gs1Function function, IFunctionContext context)
    {
        var elements = new List<(string Ai, string Value)>();
        foreach (var element in function.Elements ?? [])
        {
            if (element is null) continue;
            string ai = (element.Ai ?? "").Trim();
            if (ai.Length is < 2 or > 4 || !ai.All(char.IsAsciiDigit)) return FunctionResult.Fail(Format(DataStrings.Data_Gs1_AiInvalid, ai));
            var value = context.Render(element.Value);
            if (value.Error is not null) return value;
            string text = value.Value!;
            if (element.Multiplier is { } multiplier)
            {
                if (!BasicFunctions.TryNumber(text, context.Culture, out var number)) return FunctionResult.Fail(Format(DataStrings.Data_Function_NotANumber, text));
                decimal scaled = Math.Round(number * multiplier, 0, MidpointRounding.AwayFromZero);
                if (scaled < 0) return FunctionResult.Fail(Format(DataStrings.Data_Function_NotANumber, text));
                text = scaled.ToString("0", CultureInfo.InvariantCulture);
                // Mengen und Maße (31nn … 36nn) haben sechs Stellen
                if (ai.Length == 4 && ai[0] == '3' && ai[1] is >= '1' and <= '6') text = text.PadLeft(6, '0');
            }
            if (element.AutoCheckDigit)
            {
                if (!text.All(char.IsAsciiDigit) || text.Length == 0) return FunctionResult.Fail(Format(DataStrings.Data_Gs1_CheckDigitDigits, ai, text));
                text += CheckDigits.Gs1Mod10(text).ToString(CultureInfo.InvariantCulture);
            }
            elements.Add((ai, text));
        }
        // Ausgabe mit den GS1-Bausteinen der Barcodes (B6): Klammern, unformatiert mit Gruppentrenner (FNC1), Digital Link
        // mit den Primärschlüsseln und Qualifizierern des Katalogs
        var values = elements.Select(e => new Barcodes.Symbologies.Gs1ElementValue(e.Ai, e.Value)).ToList();
        try
        {
            return function.Output switch
            {
                Gs1Output.Raw => FunctionResult.Ok(Barcodes.Symbologies.Gs1.FormatRaw(values)),
                Gs1Output.DigitalLink => FunctionResult.Ok(Barcodes.Symbologies.Gs1.ToDigitalLink(DigitalLinkValues(values), function.DigitalLinkBase)),
                _ => FunctionResult.Ok(Barcodes.Symbologies.Gs1.Format(values, function.LeftBracket ?? "(", function.RightBracket ?? ")")),
            };
        }
        catch (FormatException ex)
        {
            return FunctionResult.Fail(ex.Message);
        }
    }

    /// <summary>GTIN im Pfad von GS1 Digital Link immer mit 14 Stellen (GS1 Digital Link Standard).</summary>
    private static List<Barcodes.Symbologies.Gs1ElementValue> DigitalLinkValues(List<Barcodes.Symbologies.Gs1ElementValue> values) =>
        [.. values.Select(v => v.Ai == "01" && v.Data.Length < 14 && v.Data.All(char.IsAsciiDigit) ? v with { Data = v.Data.PadLeft(14, '0') } : v)];

    private static string Format(string pattern, params object[] args) => string.Format(CultureInfo.CurrentCulture, pattern, args);
}
