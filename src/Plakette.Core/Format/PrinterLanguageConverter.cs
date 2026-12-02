// SPDX-License-Identifier: MIT
using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Serialization;
using Plakette.Core.Model;

namespace Plakette.Core.Format;

/// <summary>
/// Spezifikation 0.3 §5.1: Die Druckersprache im Dateiformat – wie jede Aufzählung (<see cref="TolerantEnumConverter{T}"/>),
/// aber ein <b>unbekannter Text</b> (z. B. die Sprache einer späteren Version) geht nicht verloren: Er bekommt einen eigenen,
/// nicht definierten Wert (unbekannt, druckt nie) und wird beim Schreiben wieder als derselbe Text geschrieben. So kann eine
/// spätere Plakette die Bindung einer Datei, die diese Version geöffnet und gespeichert hat, noch lesen. Eine unbekannte
/// Zahl bleibt dieselbe Zahl. <c>null</c> und ein leerer Text sind wie in 0.2 der Standard ZPL.
/// </summary>
internal sealed class PrinterLanguageConverter : JsonConverter<PrinterLanguage>
{
    /// <summary>Höchstens so viele verschiedene unbekannte Texte je Prozess; darüber hinaus gilt der allgemeine Unbekannt-Wert.</summary>
    internal const int MaxUnknownTexts = 1024;

    // Die Werte der unbekannten Texte liegen ganz unten im Zahlenbereich (int.MinValue + n), weit weg von jeder Zahl einer Datei
    private static readonly ConcurrentDictionary<string, PrinterLanguage> s_byText = new(StringComparer.Ordinal);
    private static readonly ConcurrentDictionary<PrinterLanguage, string> s_texts = new();
    private static readonly Lock s_lock = new();
    private static readonly TolerantEnumConverter<PrinterLanguage> s_tolerant = new();

    /// <summary>Der gemerkte Text eines unbekannten Werts, sonst null.</summary>
    internal static string? UnknownText(PrinterLanguage language) => s_texts.TryGetValue(language, out var text) ? text : null;

    /// <inheritdoc />
    /// <remarks>
    /// <c>null</c> und ein leerer bzw. nur aus Leerzeichen bestehender Text sind wie in Plakette 0.2 der Standard ZPL – sie
    /// sind keine unbekannte Sprache: Eine solche Datei aus 0.2 druckt weiter als ZPL und bleibt beim Speichern Version 2.
    /// </remarks>
    public override PrinterLanguage Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Null) return PrinterLanguage.Zpl;
        if (reader.TokenType == JsonTokenType.String)
        {
            var text = reader.GetString()?.Trim() ?? "";
            if (text.Length == 0) return PrinterLanguage.Zpl;
            var known = s_tolerant.Read(ref reader, typeToConvert, options);
            return Enum.IsDefined(known) ? known : Intern(text);
        }
        return s_tolerant.Read(ref reader, typeToConvert, options);
    }

    /// <inheritdoc />
    public override void Write(Utf8JsonWriter writer, PrinterLanguage value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        if (!Enum.IsDefined(value) && UnknownText(value) is { } text) writer.WriteStringValue(text);
        else s_tolerant.Write(writer, value, options);
    }

    /// <inheritdoc />
    public override bool HandleNull => true;

    /// <summary>Der Wert für einen unbekannten Text (immer derselbe für denselben Text).</summary>
    private static PrinterLanguage Intern(string text)
    {
        if (s_byText.TryGetValue(text, out var value)) return value;
        lock (s_lock)
        {
            if (s_byText.TryGetValue(text, out value)) return value;
            if (s_byText.Count >= MaxUnknownTexts) return TolerantEnumConverter<PrinterLanguage>.Unknown;
            value = (PrinterLanguage)(int.MinValue + s_byText.Count);
            s_texts[value] = text;
            s_byText[text] = value;
            return value;
        }
    }
}
