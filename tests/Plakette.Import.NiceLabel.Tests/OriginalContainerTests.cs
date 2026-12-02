// SPDX-License-Identifier: MIT
using System.Text.Json.Nodes;
using Plakette.Core.Extensibility;
using Plakette.Core.Format;
using Plakette.Import.NiceLabel.Mapping;
using Plakette.Import.NiceLabel.Model;
using Plakette.Import.NiceLabel.Reporting;
using Plakette.Import.NiceLabel.Serialization;
using PlaketteOptions = Plakette.Core.Extensibility.ImportOptions;

namespace Plakette.Import.NiceLabel.Tests;

/// <summary>
/// Jeder Original-Container in <see cref="Samples.FolderVariable"/> (optional): das Modul entschlüsselt ihn selbst mit dem
/// Passwort aus <see cref="Samples.PasswordFileVariable"/>, lehnt ihn ohne bzw. mit falschem Passwort mit eigenem Grund ab
/// und nennt das Passwort nie. Liegt daneben der entpackte Ordner, liefern beide dasselbe Ergebnis.
/// </summary>
public sealed class OriginalContainerTests
{
    /// <summary>Alle <c>.nlbl</c>/<c>.nsln</c> im Ordner der Original-Etiketten; ohne Ordner ein Platzhalter, der sich überspringt.</summary>
    public static TheoryData<string> AllContainers
    {
        get
        {
            var data = new TheoryData<string>();
            if (Samples.Root is { } root)
            {
                foreach (var file in Directory.EnumerateFiles(root)
                             .Where(f => Path.GetExtension(f) is ".nlbl" or ".nsln")
                             .Select(Path.GetFileName)
                             .Order(StringComparer.Ordinal))
                    data.Add(file!);
            }
            if (data.Count == 0) data.Add("");
            return data;
        }
    }

    /// <summary>Pfad des Containers und das Passwort; überspringt den Test, wenn eins davon fehlt.</summary>
    private static (string Path, string Password) Require(string file)
    {
        if (file.Length == 0 || Samples.Root is not { } root) Assert.Skip($"Original-Etiketten nicht vorhanden; {Samples.FolderVariable} setzen.");
        var password = Samples.Password;
        if (password is null) Assert.Skip($"Passwort der Container fehlt; {Samples.PasswordFileVariable} setzen.");
        return (System.IO.Path.Combine(Samples.Root!, file), password!);
    }

    [Theory]
    [MemberData(nameof(AllContainers))]
    public void Modul_entschluesselt_den_Original_Container_selbst(string file)
    {
        var (path, password) = Require(file);
        var result = NiceLabelImporter.Import(path, new ImportOptions { ZipPassword = password });
        // Erst auf das Geheimnis prüfen, dann erst Texte des Imports in Fehlermeldungen verwenden
        AssertNoSecret(password, result.Message, ReportText.Format(result), ImportJson.Serialize(result.Report), result.Document is null ? null : ImportJson.Serialize(result.Document, includeBinary: true));
        Assert.True(result.Succeeded, result.Message);
        Assert.NotEmpty(result.Report.Entries);

        var folder = Path.Combine(Path.GetDirectoryName(path)!, Path.GetFileNameWithoutExtension(path));
        if (Directory.Exists(folder))
        {
            var unpacked = NiceLabelImporter.Import(folder);
            Assert.True(unpacked.Succeeded, unpacked.Message);
            Assert.Equal(Normalize(unpacked.Document!), Normalize(result.Document!));
            Assert.Equal(unpacked.Report.Entries.Select(e => (e.Status, e.Subject, e.Reason)), result.Report.Entries.Select(e => (e.Status, e.Subject, e.Reason)));
        }
    }

    [Theory]
    [MemberData(nameof(AllContainers))]
    public void Original_Container_ohne_oder_mit_falschem_Passwort_wird_abgelehnt(string file)
    {
        var (path, password) = Require(file);
        var none = NiceLabelImporter.Import(path, new ImportOptions());
        Assert.False(none.Succeeded);
        Assert.Equal(ImportFailure.ContainerPasswordRequired, none.Failure);
        var wrong = NiceLabelImporter.Import(path, new ImportOptions { ZipPassword = password + "-falsch" });
        Assert.False(wrong.Succeeded);
        Assert.Equal(ImportFailure.WrongContainerPassword, wrong.Failure);
        AssertNoSecret(password, none.Message, wrong.Message, ReportText.Format(none), ReportText.Format(wrong));
    }

    [Theory]
    [MemberData(nameof(AllContainers))]
    public void Plakette_liest_den_Original_Container_mit_dem_Passwort_aus_den_geheimen_Werten(string file)
    {
        var (path, password) = Require(file);
        var catalog = PlaketteSupport.Catalog();

        var missing = Assert.Throws<LabelImportException>(() =>
            LabelImport.ImportFile(catalog, path, new PlaketteOptions { Secrets = new MemorySecretStore() }, CancellationToken.None));
        Assert.Equal((ImportProblem.PasswordRequired, NiceLabelLabelImporter.ZipPasswordKey), (missing.Problem, missing.SecretKey));

        var wrongStore = new MemorySecretStore();
        wrongStore.Set(PlaketteConversion.ImporterId, NiceLabelLabelImporter.ZipPasswordKey, password + "-falsch");
        var wrong = Assert.Throws<LabelImportException>(() =>
            LabelImport.ImportFile(catalog, path, new PlaketteOptions { Secrets = wrongStore }, CancellationToken.None));
        Assert.Equal((ImportProblem.PasswordWrong, NiceLabelLabelImporter.ZipPasswordKey), (wrong.Problem, wrong.SecretKey));

        var store = new MemorySecretStore();
        store.Set(PlaketteConversion.ImporterId, NiceLabelLabelImporter.ZipPasswordKey, password);
        var result = LabelImport.ImportFile(catalog, path, new PlaketteOptions { Secrets = store }, CancellationToken.None);
        Assert.NotEmpty(result.Document.Labels);
        Assert.Equal("nicelabel", result.Report.ImporterId);
        var report = string.Join('\n', result.Report.Entries.SelectMany(e => e.Arguments.Append(e.Location ?? "")));
        AssertNoSecret(password, missing.Message, wrong.Message, missing.ToString(), wrong.ToString(), LabelFile.Serialize(result.Document), report);
    }

    /// <summary>Das Passwort der Original-Etiketten darf in keinem Text stehen; eine Fehlermeldung nennt nie den Wert.</summary>
    private static void AssertNoSecret(string password, params string?[] texts)
        => Samples.AssertNoSecret(password, "Ausgabe des Imports der Original-Etiketten", texts);

    private static string Normalize(ImportedDocument d)
    {
        var node = JsonNode.Parse(ImportJson.Serialize(d))!.AsObject();
        node.Remove("fileName");
        node.Remove("sourceFormat");
        return node.ToJsonString();
    }
}
