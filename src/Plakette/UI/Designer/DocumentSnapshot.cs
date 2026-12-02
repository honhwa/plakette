// SPDX-License-Identifier: MIT
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Plakette.Core.Format;
using Plakette.Core.Model;

namespace Plakette.UI.Designer;

/// <summary>
/// Ein Zustand des Etiketts für Rückgängig/Wiederholen: der Text von <c>LabelFile.Serialize</c>, aber ohne die Bilddaten.
/// Die Base64-Texte der Bilder (bis zu einige zehn MB) stehen nicht in jedem Schnappschuss, sondern werden als
/// Verweise auf dieselben, unveränderlichen Zeichenketten gehalten – 100 Schritte mit einem großen Bild belegen das
/// Bild also einmal, nicht hundertmal, und eine Änderung serialisiert nur den kleinen Rest.
/// </summary>
internal sealed class DocumentSnapshot
{
    private DocumentSnapshot(string json, string[] images)
    {
        Json = json;
        Images = images;
    }

    /// <summary>Das Etikett als JSON-Text (wie <c>LabelFile.Serialize</c>), ohne die Bilddaten.</summary>
    public string Json { get; }

    /// <summary>Die Bilddaten der Bildobjekte in Dokumentreihenfolge (dieselben Zeichenketten wie im Etikett).</summary>
    public IReadOnlyList<string> Images { get; }

    /// <summary>Speicher für den JSON-Text in Byte (ohne die geteilten Bilddaten).</summary>
    public long JsonBytes => (long)Json.Length * sizeof(char);

    /// <summary>Ein Zustand ohne Bilder aus fertigem Text (Tests).</summary>
    public static DocumentSnapshot FromText(string json, params string[] images)
    {
        ArgumentNullException.ThrowIfNull(json);
        ArgumentNullException.ThrowIfNull(images);
        return new DocumentSnapshot(json, images);
    }

    /// <summary>
    /// Die Einstellungen von <see cref="LabelFile.JsonOptions"/>, nur ohne <see cref="ImageItem.ImageBase64"/>: die
    /// Bilddaten werden beim Serialisieren übersprungen, statt sie im Etikett vorübergehend zu leeren.
    /// </summary>
    private static readonly JsonSerializerOptions s_withoutImages = CreateOptions();

    private static JsonSerializerOptions CreateOptions()
    {
        var options = new JsonSerializerOptions(LabelFile.JsonOptions)
        {
            // Wie das Dateiformat (Standardwerte weglassen), dazu ohne Bilddaten
            TypeInfoResolver = LabelFile.CreateResolver(OmitImageData),
        };
        options.MakeReadOnly();
        return options;
    }

    private static void OmitImageData(JsonTypeInfo info)
    {
        // Bilddaten der Bildobjekte und der eingebetteten Dateien (LabelDocument.Assets) teilen sich alle Schnappschüsse
        string? name = info.Type == typeof(ImageItem) ? nameof(ImageItem.ImageBase64) : info.Type == typeof(LabelAsset) ? nameof(LabelAsset.Data) : null;
        if (name is null) return;
        foreach (var property in info.Properties)
            if (property.AttributeProvider is PropertyInfo { Name: var member } && member == name)
                property.ShouldSerialize = static (_, _) => false;
    }

    /// <summary>
    /// Hält den Zustand von <paramref name="document"/> fest, ohne das Etikett zu verändern – auch nicht vorübergehend:
    /// die Bilddaten werden nur gelesen (als Verweise) und beim Serialisieren ausgelassen.
    /// </summary>
    public static DocumentSnapshot Capture(LabelDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        var data = ImagesOf(document).Select(i => i.ImageBase64 ?? "").Concat((document.Assets ?? []).Where(a => a is not null).Select(a => a.Data ?? "")).ToArray();
        string json = JsonSerializer.Serialize(document, s_withoutImages);
        return new DocumentSnapshot(json, data);
    }

    /// <summary>Baut das Etikett wieder auf; Fehler als <see cref="LabelFileException"/>.</summary>
    public LabelDocument Restore()
    {
        var document = LabelFile.Deserialize(Json);
        // Normalize entfernt nur leere Einträge, die Reihenfolge der Bildobjekte bleibt die beim Festhalten
        var images = ImagesOf(document).ToList();
        for (int i = 0; i < images.Count && i < Images.Count; i++) images[i].ImageBase64 = Images[i];
        var assets = (document.Assets ?? []).Where(a => a is not null).ToList();
        for (int i = 0; i < assets.Count && images.Count + i < Images.Count; i++) assets[i].Data = Images[images.Count + i];
        return document;
    }

    /// <summary>Alle Bildobjekte der Datei in fester Reihenfolge (alle Etiketten und Seiten, auch in Gruppen und Tabellen).</summary>
    private static IEnumerable<ImageItem> ImagesOf(LabelDocument document) => ItemTree.All(document).Select(l => l.Item).OfType<ImageItem>();

    /// <summary>Beschreiben beide Zustände dasselbe Etikett?</summary>
    public bool SameAs(DocumentSnapshot other)
    {
        ArgumentNullException.ThrowIfNull(other);
        if (Json != other.Json || Images.Count != other.Images.Count) return false;
        // Meist dieselben Zeichenketten: string.Equals vergleicht dann nur die Verweise
        for (int i = 0; i < Images.Count; i++)
            if (!string.Equals(Images[i], other.Images[i], StringComparison.Ordinal)) return false;
        return true;
    }
}
