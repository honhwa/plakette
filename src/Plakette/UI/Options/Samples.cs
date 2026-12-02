// SPDX-License-Identifier: MIT
using System.Reflection;
using Plakette.Core.Format;
using Plakette.Core.Model;
using Plakette.Core.Resources;

namespace Plakette.UI.Options;

/// <summary>Ein mitgeliefertes Beispiel-Etikett.</summary>
/// <param name="Id">Dateiname ohne Endung (sprechend, z. B. „shipping-label-100x150“).</param>
/// <param name="Glyph">Zeichen der Symbolschrift für die Kachel.</param>
internal sealed record SampleLabel(string Id, string Glyph)
{
    /// <summary>Name in der Sprache der Oberfläche.</summary>
    public string DisplayName =>
        OptionsStrings.ResourceManager.GetString("Options_Sample_" + Id.Replace('-', '_'), OptionsStrings.Culture)
        // B19: Fachvorlagen mit Texten in ProductionStrings
        ?? ProductionStrings.ResourceManager.GetString("Production_Sample_" + Id.Replace('-', '_'), ProductionStrings.Culture) ?? Id;

    /// <summary>Kurzbeschreibung in der Sprache der Oberfläche.</summary>
    public string Description =>
        OptionsStrings.ResourceManager.GetString("Options_SampleText_" + Id.Replace('-', '_'), OptionsStrings.Culture)
        ?? ProductionStrings.ResourceManager.GetString("Production_SampleText_" + Id.Replace('-', '_'), ProductionStrings.Culture) ?? "";

    /// <summary>Dateiname mit Endung.</summary>
    public string FileName => Id + LabelFile.Extension;
}

/// <summary>
/// Beispiel-Etiketten und Beispieldaten (Kapitel 14 UI-038, UI-053, SE-170/171, DF-626, IC-446): in die App eingebettet
/// (eine einzelne Plakette.exe hat keine Dateien daneben) und zusätzlich als Ordner <c>Samples</c> neben dem Programm
/// (MSI, deb, tar.gz, .app). Ein Beispiel öffnet als neues, unbenanntes Etikett – das Original bleibt unverändert.
/// </summary>
internal static class Samples
{
    /// <summary>Die Beispiele in der Reihenfolge der Kacheln.</summary>
    public static IReadOnlyList<SampleLabel> All { get; } =
    [
        new("shipping-label-100x150", ""),
        new("product-label-57x32", ""),
        new("shelf-label-100x50", ""),
        new("serial-number-50x25", ""),
        new("asset-tag-50x25", ""),
        // B19: Fachvorlagen für Produktion, Lager, Labor, Rechenzentrum (Kapitel 14 IC-702 … IC-705, IC-718 … IC-725, IC-646, DR-120)
        new("ghs-hazard-100x100", ""),
        new("sscc-pallet-100x150", ""),
        new("shelf-bin-100x40", ""),
        new("cable-patch-panel-50x12", ""),
        new("lab-tube-25x13-600dpi", ""),
        new("rating-plate-100x60", ""),
        new("asset-counter-50x25", ""),
        new("pipe-marker-200x40", ""),
        new("packaging-data-100x50", ""),
        new("batch-header-footer-100x50", ""),
    ];

    /// <summary>Die mitgelieferten Beispieldaten (CSV mit Semikolon) für Datenbank-Beispiele.</summary>
    public const string DataFile = "articles.csv";

    /// <summary>Das Beispiel mit dem Namen (ohne Groß-/Kleinschreibung, mit oder ohne Endung), sonst null.</summary>
    public static SampleLabel? Find(string? name)
    {
        var id = name?.Trim() ?? "";
        if (id.EndsWith(LabelFile.Extension, StringComparison.OrdinalIgnoreCase)) id = id[..^LabelFile.Extension.Length];
        return All.FirstOrDefault(s => s.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Das Beispiel als neues Etikett (normalisiert, ohne Pfad).</summary>
    public static LabelDocument Load(SampleLabel sample)
    {
        ArgumentNullException.ThrowIfNull(sample);
        return LabelFile.Deserialize(ReadText(sample.FileName));
    }

    /// <summary>Inhalt einer eingebetteten Beispieldatei.</summary>
    public static string ReadText(string fileName)
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Plakette.Samples." + fileName)
            ?? throw new FileNotFoundException(fileName);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    /// <summary>
    /// Der Ordner mit den Beispielen zum Ansehen im Dateimanager: neben dem Programm, wenn er dort liegt, sonst eine Kopie
    /// unter den Daten des Benutzers (<c>…/Plakette/Beispiele</c>), die bei Bedarf neu geschrieben wird.
    /// </summary>
    public static string Folder()
    {
        var installed = Path.Combine(AppContext.BaseDirectory, "Samples");
        if (Directory.Exists(installed) && All.All(s => File.Exists(Path.Combine(installed, s.FileName)))) return installed;
        var copy = Path.Combine(Core.Settings.AppPaths.DataDirectory, "Beispiele");
        Directory.CreateDirectory(copy);
        foreach (var name in All.Select(s => s.FileName).Append(DataFile))
        {
            var target = Path.Combine(copy, name);
            if (!File.Exists(target)) File.WriteAllText(target, ReadText(name));
        }
        return copy;
    }
}
