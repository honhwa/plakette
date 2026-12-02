// SPDX-License-Identifier: MIT
namespace Plakette.Import.NiceLabel.Security;

/// <summary>
/// Entfernt die Geheimnisse, die der Aufrufer für diesen Import übergeben hat (Container-Passwort, Etikettenpasswort,
/// Prüfschlüssel), aus Texten, bevor sie in Bericht, Log oder Fehlermeldung gelangen. Zweite Verteidigungslinie: der Code
/// schreibt Passwörter ohnehin nirgends hin. Eingebaute Geheimnisse gibt es nicht.
/// </summary>
internal sealed class SecretScrubber
{
    /// <summary>Ersatztext für entfernte Geheimnisse.</summary>
    internal const string Mask = "***";

    /// <summary>Filter ohne Geheimnisse (lässt Texte unverändert).</summary>
    internal static readonly SecretScrubber None = new([]);

    private readonly string[] _secrets;

    private SecretScrubber(IEnumerable<string> secrets)
    {
        // Sehr kurze Werte würden normalen Text zerstören; sie erscheinen ohnehin nie in Meldungen.
        _secrets = secrets.Where(s => !string.IsNullOrEmpty(s) && s.Length >= 3)
            .Distinct(StringComparer.Ordinal)
            .OrderByDescending(s => s.Length)
            .ToArray();
    }

    /// <summary>Filter für die übergebenen Geheimnisse (null und leere Werte zählen nicht).</summary>
    internal static SecretScrubber For(params string?[] secrets) => None.With(secrets);

    /// <summary>Erzeugt einen Filter, der zusätzlich die angegebenen Werte entfernt.</summary>
    internal SecretScrubber With(params string?[] more)
        => new(_secrets.Concat(more.Where(m => m is not null)!).Cast<string>());

    /// <summary>Ersetzt jedes bekannte Geheimnis durch <see cref="Mask"/>.</summary>
    internal string Scrub(string? text)
    {
        if (string.IsNullOrEmpty(text)) return text ?? "";
        foreach (var s in _secrets)
        {
            if (text.Contains(s, StringComparison.Ordinal))
                text = text.Replace(s, Mask, StringComparison.Ordinal);
        }
        return text;
    }
}
