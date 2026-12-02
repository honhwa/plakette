// SPDX-License-Identifier: MIT
using System.Globalization;
using Plakette.Core.Extensibility;
using Plakette.Core.Format;
using Plakette.Import.NiceLabel.Mapping;
using P = Plakette.Core.Model;
using PlaketteOptions = Plakette.Core.Extensibility.ImportOptions;
using PReport = Plakette.Core.Extensibility.ImportReport;
using PResult = Plakette.Core.Extensibility.ImportResult;

namespace Plakette.Import.NiceLabel.Tests;

/// <summary>Hilfen für die Tests der Abbildung auf Plakette 0.2 (über die Import-Schnittstelle <c>ILabelImporter</c>).</summary>
internal static class PlaketteSupport
{
    internal static readonly string[] Cultures = ["en", "de", "es", "fr", "zh-Hans"];

    internal static ModuleCatalog Catalog()
    {
        var catalog = new ModuleCatalog();
        new NiceLabelModule().Register(catalog);
        return catalog;
    }

    /// <summary>Geheime Werte mit dem Passwort der Testcontainer (nie das des Herstellers).</summary>
    internal static MemorySecretStore TestSecrets()
    {
        var store = new MemorySecretStore();
        store.Set(PlaketteConversion.ImporterId, NiceLabelLabelImporter.ZipPasswordKey, TestContainers.TestPassword);
        return store;
    }

    /// <summary>Optionen mit dem Passwort der Testcontainer (Standard der Hilfen, wenn der Test keine Optionen angibt).</summary>
    internal static PlaketteOptions TestOptions() => new() { Secrets = TestSecrets() };

    /// <summary>Temporärer Ordner, der am Ende gelöscht wird.</summary>
    internal sealed class TempDir : IDisposable
    {
        internal string Path { get; } = Directory.CreateTempSubdirectory("nlbl-plakette-").FullName;

        internal string File(string name) => System.IO.Path.Combine(Path, name);

        public void Dispose()
        {
            try { Directory.Delete(Path, recursive: true); }
            catch (IOException) { }
        }
    }

    /// <summary>Ein Beispiel als nachgebauter Container (.nlbl/.nsln) über <see cref="LabelImport.ImportFile"/> (normalisiert).</summary>
    internal static PResult ImportSample(string name, PlaketteOptions? options = null)
    {
        var ext = name.EndsWith("_nsln", StringComparison.Ordinal) ? ".nsln" : ".nlbl";
        using var dir = new TempDir();
        var path = dir.File(name + ext);
        File.WriteAllBytes(path, TestContainers.Zip(Samples.Entries(name)));
        return LabelImport.ImportFile(Catalog(), path, options ?? TestOptions(), CancellationToken.None);
    }

    /// <summary>Container im Speicher → Plakette (normalisiert).</summary>
    internal static PResult ImportEntries(IReadOnlyDictionary<string, byte[]> entries, string fileName = "Test.nlbl", PlaketteOptions? options = null)
    {
        using var dir = new TempDir();
        var path = dir.File(fileName);
        File.WriteAllBytes(path, TestContainers.Zip(entries));
        return LabelImport.ImportFile(Catalog(), path, options ?? TestOptions(), CancellationToken.None);
    }

    /// <summary>Beliebige Bytes als Datei → Plakette (normalisiert).</summary>
    internal static PResult ImportBytes(byte[] data, string fileName, PlaketteOptions? options = null)
    {
        using var dir = new TempDir();
        var path = dir.File(fileName);
        File.WriteAllBytes(path, data);
        return LabelImport.ImportFile(Catalog(), path, options ?? TestOptions(), CancellationToken.None);
    }

    /// <summary>Speichern als .plakette und Laden: gleiche Bytes (ohne Verlust).</summary>
    internal static P.LabelDocument Roundtrip(P.LabelDocument document)
    {
        using var dir = new TempDir();
        var path = dir.File("rundlauf" + LabelFile.Extension);
        var before = LabelFile.Serialize(document);
        LabelFile.Save(document, path);
        var loaded = LabelFile.Load(path);
        Assert.Equal(before, LabelFile.Serialize(loaded));
        Assert.Equal(before, File.ReadAllText(path));
        return loaded;
    }

    /// <summary>
    /// Jeder Fehler der Plakette-Prüfung ist im Bericht als nicht übernommen bzw. angenähert gemeldet („bewusst gemeldet“):
    /// über die Kennung des Objekts oder den Namen der Datenquelle.
    /// </summary>
    internal static void AssertOnlyReportedErrors(P.LabelDocument document, PReport report)
    {
        var issues = LabelValidator.Validate(document).Where(i => i.Severity == IssueSeverity.Error).ToList();
        foreach (var issue in issues)
        {
            var reported = report.Entries.Any(e => e.Outcome != ImportOutcome.Taken &&
                (issue.ItemId is not null && string.Equals(e.ItemId, issue.ItemId, StringComparison.OrdinalIgnoreCase)
                 || issue.DataSource is not null && e.Arguments.Any(a => string.Equals(a, issue.DataSource, StringComparison.OrdinalIgnoreCase))));
            Assert.True(reported, $"Nicht gemeldeter Prüfbefund {issue.Code}: {issue.Message} (Objekt {issue.ItemId}, Datenquelle {issue.DataSource})");
        }
    }

    /// <summary>Jeder Code des Berichts hat einen Text in allen fünf Sprachen, und die Texte nennen alle Werte richtig.</summary>
    internal static void AssertTranslated(PReport report)
    {
        var messages = new NiceLabelLabelImporter().Messages!;
        foreach (var e in report.Entries)
        {
            foreach (var c in Cultures)
            {
                var text = messages.Format(e.Code, e.Arguments, CultureInfo.GetCultureInfo(c));
                Assert.False(string.IsNullOrWhiteSpace(text), $"Kein Text für {e.Code} ({c})");
                Assert.DoesNotMatch(@"\{\d+\}", text!);
            }
        }
    }

    internal static IEnumerable<P.LabelItem> AllItems(P.LabelDocument d) => P.ItemTree.All(d).Select(l => l.Item);
}
