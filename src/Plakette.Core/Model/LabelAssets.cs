// SPDX-License-Identifier: MIT
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Plakette.Core.Model;

/// <summary>
/// Eingebettete Datei der Datei (Bild, Vorlagenbild, Hintergrund) im gemeinsamen Speicher <see cref="LabelDocument.Assets"/>:
/// gleiche Daten stehen nur einmal in der Datei, Objekte verweisen über <see cref="Id"/>.
/// </summary>
public sealed class LabelAsset
{
    /// <summary>Kennung: SHA-256 der Daten als 64 Hex-Zeichen (Kleinbuchstaben) – gleiche Daten, gleiche Kennung.</summary>
    public string Id { get; set; } = "";

    /// <summary>MIME-Typ, z. B. „image/png“; leer = unbekannt (am Inhalt erkannt).</summary>
    public string MediaType { get; set; } = "";

    /// <summary>Ursprünglicher Dateiname (Anzeige, „als Datei speichern“); null = unbekannt.</summary>
    public string? FileName { get; set; }

    /// <summary>Die Daten als Base64.</summary>
    public string Data { get; set; } = "";

    /// <summary>Unbekannte Felder; bleiben beim Speichern erhalten.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; set; }
}

/// <summary>Ablegen und Finden eingebetteter Dateien in <see cref="LabelDocument.Assets"/>.</summary>
public static class LabelAssets
{
    /// <summary>Kennung zu Daten (SHA-256, Hex, Kleinbuchstaben).</summary>
    public static string IdOf(ReadOnlySpan<byte> data) => Convert.ToHexStringLower(SHA256.HashData(data));

    /// <summary>
    /// Legt <paramref name="data"/> im Speicher der Datei ab und gibt die Kennung zurück; gibt es die Daten schon, wird nichts
    /// doppelt abgelegt.
    /// </summary>
    public static string Add(LabelDocument document, ReadOnlySpan<byte> data, string mediaType, string? fileName = null)
    {
        ArgumentNullException.ThrowIfNull(document);
        string id = IdOf(data);
        document.Assets ??= [];
        if (Find(document, id) is null)
            document.Assets.Add(new LabelAsset { Id = id, MediaType = mediaType ?? "", FileName = fileName, Data = Convert.ToBase64String(data) });
        return id;
    }

    /// <summary>Die Datei mit der Kennung (ohne Groß-/Kleinschreibung); null, wenn es sie nicht gibt.</summary>
    public static LabelAsset? Find(LabelDocument document, string? id)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (string.IsNullOrEmpty(id)) return null;
        return (document.Assets ?? []).FirstOrDefault(a => a is not null && string.Equals(a.Id, id, StringComparison.OrdinalIgnoreCase));
    }
}
