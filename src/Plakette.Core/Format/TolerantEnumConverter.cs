// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Plakette.Core.Format;

/// <summary>
/// Aufzählungen im Dateiformat (Spezifikation §5): geschrieben als Text in camelCase, gelesen ohne Groß-/Kleinschreibung,
/// als Text oder Zahl. Ein unbekannter Text (z. B. ein Barcode-Typ einer späteren Version) oder <c>null</c> macht die
/// Datei nicht unlesbar, sondern ergibt einen nicht definierten Wert, den <see cref="LabelValidator.Normalize"/> durch den
/// Standard des Feldes ersetzt – genau wie eine unbekannte Zahl.
/// </summary>
internal sealed class TolerantEnumConverterFactory : JsonConverterFactory
{
    /// <inheritdoc />
    public override bool CanConvert(Type typeToConvert) => typeToConvert.IsEnum;

    /// <inheritdoc />
    public override JsonConverter CreateConverter(Type typeToConvert, JsonSerializerOptions options) =>
        (JsonConverter)Activator.CreateInstance(typeof(TolerantEnumConverter<>).MakeGenericType(typeToConvert))!;
}

/// <summary>Der Konverter von <see cref="TolerantEnumConverterFactory"/> für eine Aufzählung <typeparamref name="T"/>.</summary>
internal sealed class TolerantEnumConverter<T> : JsonConverter<T> where T : struct, Enum
{
    private readonly Dictionary<string, T> _byName = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<T, string> _names = [];

    /// <summary>
    /// Ein Wert, den <typeparamref name="T"/> nicht definiert; steht für „unbekannt“ und wird beim Normalisieren zum
    /// Standard des Feldes.
    /// </summary>
    public static T Unknown { get; } = FindUndefined();

    /// <summary>Legt die Namen an (camelCase zum Schreiben; beim Lesen gilt auch der Name im Code).</summary>
    public TolerantEnumConverter()
    {
        foreach (var value in Enum.GetValues<T>())
        {
            var name = value.ToString();
            var camel = JsonNamingPolicy.CamelCase.ConvertName(name);
            _names.TryAdd(value, camel);
            _byName.TryAdd(camel, value);
            _byName.TryAdd(name, value);
        }
    }

    /// <inheritdoc />
    public override T Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        switch (reader.TokenType)
        {
            case JsonTokenType.String:
                var text = reader.GetString()?.Trim() ?? "";
                return _byName.TryGetValue(text, out var named) ? named : Unknown;
            case JsonTokenType.Number:
                // Zahlen wie bisher; was außerhalb des Bereichs liegt, ersetzt Normalize
                return reader.TryGetInt64(out var number) && number is >= int.MinValue and <= int.MaxValue
                    ? (T)Enum.ToObject(typeof(T), number)
                    : Unknown;
            case JsonTokenType.Null:
                return Unknown;
            default:
                throw new JsonException(string.Create(CultureInfo.InvariantCulture, $"Aufzählung {typeof(T).Name}: Text oder Zahl erwartet, nicht {reader.TokenType}"));
        }
    }

    /// <inheritdoc />
    public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        if (_names.TryGetValue(value, out var name)) writer.WriteStringValue(name);
        else writer.WriteNumberValue(Convert.ToInt64(value, CultureInfo.InvariantCulture));
    }

    /// <inheritdoc />
    public override bool HandleNull => true;

    private static T FindUndefined()
    {
        for (long candidate = -1; candidate > int.MinValue; candidate--)
        {
            var value = (T)Enum.ToObject(typeof(T), candidate);
            if (!Enum.IsDefined(value)) return value;
        }
        throw new InvalidOperationException(typeof(T).Name);
    }
}
