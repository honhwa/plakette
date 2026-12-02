// SPDX-License-Identifier: MIT
using System.Text;
using ICSharpCode.SharpZipLib.Zip;
using Plakette.Core.Extensibility;
using Plakette.Import.NiceLabel.Mapping;

namespace Plakette.Tests.Import.NiceLabel;

/// <summary>
/// Selbst gebaute Dateien im Format von ZebraDesigner 3/NiceLabel für die Tests der App (Oberfläche, Befehlszeile): ein
/// Container mit einem Etikett, verschlüsselt mit einem eigenen Testpasswort – nie mit dem Passwort des Herstellers.
/// </summary>
internal static class NiceLabelTestFiles
{
    /// <summary>Passwort der Testcontainer (frei gewählt).</summary>
    public const string TestPassword = "Plakette-App-Testpasswort-77";

    /// <summary>Name des Etiketts in den Testcontainern.</summary>
    public const string LabelName = "Versand";

    /// <summary>Kleinste Lösung mit einem Etikett und einem Text.</summary>
    public static Dictionary<string, byte[]> Entries() => new()
    {
        ["Formats/Versand"] = Utf8Bom($"""
            <?xml version="1.0" encoding="utf-8"?>
            <EuroPlus.NiceLabel Type="Format">
              <Id>11111111-1111-1111-1111-111111111111</Id>
              <Name>{LabelName}</Name>
            </EuroPlus.NiceLabel>
            """),
        ["Versand.slnx"] = Utf8Bom($"""
            <?xml version="1.0" encoding="utf-8"?>
            <EuroPlus.NiceLabel>
              <FileVersion>50</FileVersion>
              <Id>22222222-2222-2222-2222-222222222222</Id>
              <Name>{LabelName}</Name>
              <SolutionType>1</SolutionType>
            </EuroPlus.NiceLabel>
            """),
    };

    /// <summary>Schreibt einen Container (<c>.nlbl</c>) nach <paramref name="path"/>; ohne Passwort unverschlüsselt.</summary>
    public static string Container(string path, string? password = TestPassword)
    {
        using (var file = File.Create(path))
        using (var zip = new ZipOutputStream(file))
        {
            if (password is not null) zip.Password = password;
            foreach (var (name, data) in Entries())
            {
                var entry = new ZipEntry(name) { DateTime = new DateTime(2026, 1, 1) };
                if (password is not null) entry.AESKeySize = 256;
                zip.PutNextEntry(entry);
                zip.Write(data, 0, data.Length);
                zip.CloseEntry();
            }
        }
        return path;
    }

    /// <summary>Katalog mit dem eingebauten Import (wie die App beim Start).</summary>
    public static ModuleCatalog Catalog()
    {
        var catalog = new ModuleCatalog();
        Core.Import.Zpl.ZplImporter.Register(catalog);
        // C18a/C18b: Druckdaten der übrigen Sprachen; C18c: Brother-Rasterdaten und Bilddateien (Reihenfolge wie in Program.cs)
        Core.Import.Epl2.Epl2Importer.Register(catalog);
        Core.Import.Cpcl.CpclImporter.Register(catalog);
        Core.Import.Tspl.TsplImporter.Register(catalog);
        Core.Import.Dpl.DplImporter.Register(catalog);
        Core.Import.Sbpl.SbplImporter.Register(catalog);
        Core.Import.Jscript.JscriptImporter.Register(catalog);
        Core.Import.Raster.BrotherRasterImporter.Register(catalog);
        Core.Import.Raster.ImageFileImporter.Register(catalog);
        NiceLabelModule.RegisterBuiltIn(catalog);
        Core.Export.LabelExport.Register(catalog);
        return catalog;
    }

    /// <summary>Geheime Werte mit dem Testpasswort.</summary>
    public static MemorySecretStore SecretsWithPassword(string password = TestPassword)
    {
        var store = new MemorySecretStore();
        store.Set(PlaketteConversion.ImporterId, NiceLabelLabelImporter.ZipPasswordKey, password.AsSpan());
        return store;
    }

    /// <summary>Ist im Speicher das Containerpasswort <paramref name="expected"/> abgelegt?</summary>
    public static bool HasPassword(ISecretSource store, string expected)
    {
        using var value = store.Get(PlaketteConversion.ImporterId, NiceLabelLabelImporter.ZipPasswordKey);
        return value is not null && value.Use(span => span.SequenceEqual(expected));
    }

    private static byte[] Utf8Bom(string xml) => [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(xml)];
}
