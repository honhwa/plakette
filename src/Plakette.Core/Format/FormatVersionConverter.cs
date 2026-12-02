// SPDX-License-Identifier: MIT
using System.Buffers;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Plakette.Core.Model;

namespace Plakette.Core.Format;

/// <summary>
/// <see cref="LabelDocument.FormatVersion"/> im Dateiformat: geschrieben als ganze Zahl, gelesen als Zahl oder als Zahl
/// in Anführungszeichen, auch als Bruch („1.0“). Eine Version bis zur aktuellen wird gelesen (eine kleinere bringt
/// <see cref="LabelValidator.Normalize"/> auf die aktuelle); eine höhere hat <see cref="LabelFile"/> schon vorher mit
/// „neuere Plakette“ abgelehnt. Was keine endliche Zahl ist (z. B. „NaN“, Text, <c>true</c>), ist ein Fehler.
/// </summary>
internal sealed class FormatVersionConverter : JsonConverter<int>
{
    /// <summary>
    /// Liest eine Version aus Text (Zahl in invarianter Schreibweise). Endliche Zahlen zählen; eine Zahl mit Ziffern, die
    /// nach unten überläuft (z. B. „-1e999“), gilt als kleinste Version – wie eine kleinere endliche Zahl, die
    /// <see cref="LabelValidator.Normalize"/> auf die aktuelle bringt. „NaN“ und „-Infinity“ als Wort sind keine Zahl.
    /// </summary>
    internal static bool TryParse(string? text, out double version) =>
        double.TryParse(text?.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out version)
        && (double.IsFinite(version) || (double.IsNegativeInfinity(version) && text!.Any(char.IsAsciiDigit)));

    /// <inheritdoc />
    public override int Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        double version = double.NaN;
        bool ok = reader.TokenType switch
        {
            // Rohtext statt TryGetDouble: so gilt für „-1e999“ dieselbe Regel wie in Anführungszeichen
            JsonTokenType.Number => TryParse(System.Text.Encoding.UTF8.GetString(reader.HasValueSequence ? reader.ValueSequence.ToArray() : reader.ValueSpan), out version),
            JsonTokenType.String => TryParse(reader.GetString(), out version),
            _ => false,
        };
        if (!ok || version > LabelDocument.CurrentFormatVersion)
            throw new JsonException(string.Create(CultureInfo.InvariantCulture, $"Formatversion: Zahl bis {LabelDocument.CurrentFormatVersion} erwartet, nicht {reader.TokenType}"));
        return (int)Math.Max(Math.Floor(version), int.MinValue);
    }

    /// <inheritdoc />
    public override void Write(Utf8JsonWriter writer, int value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.WriteNumberValue(value);
    }
}
