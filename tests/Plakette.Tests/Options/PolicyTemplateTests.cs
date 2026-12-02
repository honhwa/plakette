// SPDX-License-Identifier: MIT
using System.Reflection;
using System.Text.Json.Nodes;
using System.Xml.Linq;
using Plakette.Core.Settings;
using Plakette.Core.Settings.Policies;

namespace Plakette.Tests.Options;

/// <summary>B18: Richtlinienvorlagen (ADMX/ADML, defaults.json, policies.json) passen zu den Einstellungen (Kapitel 14 IC-588 … IC-591).</summary>
public sealed class PolicyTemplateTests
{
    private static readonly XNamespace Ns = "http://schemas.microsoft.com/GroupPolicy/2006/07/PolicyDefinitions";
    private static string Folder => Path.Combine(AppContext.BaseDirectory, "Policies");

    private static readonly HashSet<string> Settings = typeof(PlaketteSettings).GetProperties(BindingFlags.Public | BindingFlags.Instance)
        .Select(p => p.Name).ToHashSet(StringComparer.Ordinal);

    [Fact]
    public void Jede_Richtlinie_der_ADMX_trifft_eine_Einstellung_unter_Policies()
    {
        var admx = XDocument.Load(Path.Combine(Folder, "windows", "Plakette.admx"));
        var policies = admx.Descendants(Ns + "policy").ToList();

        Assert.NotEmpty(policies);
        foreach (var policy in policies)
        {
            Assert.Equal(@"Software\Policies\ICT-Baden\Plakette", (string?)policy.Attribute("key"));
            var names = policy.Descendants().Select(e => (string?)e.Attribute("valueName")).Append((string?)policy.Attribute("valueName")).OfType<string>().ToList();
            Assert.NotEmpty(names);
            foreach (var name in names)
            {
                var property = name.Split('.')[0];
                Assert.True(Settings.Contains(name) || (name.StartsWith("Links.", StringComparison.Ordinal) && SettingsStore.LinkKeys.Contains(name[6..])),
                    $"{name} ist keine Einstellung");
                Assert.Contains(property, Settings);
            }
        }
        Assert.Contains(policies, p => (string?)p.Attribute("valueName") == nameof(PlaketteSettings.CheckForUpdates));
        // fix-sec: die vier Richtlinien der Sicherheit
        foreach (var name in new[] { nameof(PlaketteSettings.RemoteFiles), nameof(PlaketteSettings.TrustedFileHosts), nameof(PlaketteSettings.AllowUnencryptedDatabases), nameof(PlaketteSettings.ApproverKeys) })
            Assert.Contains(policies, p => (string?)p.Attribute("name") == name);
    }

    [Fact]
    public void Jede_Sprache_hat_alle_Texte_und_Darstellungen_der_ADMX()
    {
        var admx = File.ReadAllText(Path.Combine(Folder, "windows", "Plakette.admx"));
        var strings = System.Text.RegularExpressions.Regex.Matches(admx, @"\$\(string\.([^)]+)\)").Select(m => m.Groups[1].Value).ToHashSet();
        var presentations = System.Text.RegularExpressions.Regex.Matches(admx, @"\$\(presentation\.([^)]+)\)").Select(m => m.Groups[1].Value).ToHashSet();
        foreach (var language in new[] { "en-US", "de-DE", "es-ES", "fr-FR", "zh-CN" })
        {
            var adml = XDocument.Load(Path.Combine(Folder, "windows", language, "Plakette.adml"));
            var ids = adml.Descendants(Ns + "string").Select(e => (string)e.Attribute("id")!).ToHashSet();
            var shown = adml.Descendants(Ns + "presentation").Select(e => (string)e.Attribute("id")!).ToHashSet();
            Assert.Empty(strings.Except(ids));
            Assert.Empty(presentations.Except(shown));
            Assert.All(adml.Descendants(Ns + "string"), s => Assert.False(string.IsNullOrWhiteSpace(s.Value), $"{language}: {s.Attribute("id")}"));
        }
    }

    [Fact]
    public void Beispiele_fuer_Vorgaben_und_Richtlinien_werden_ohne_Problem_gelesen()
    {
        var layers = SettingsLayers.Load(
            [new JsonFileSettingsSource(Path.Combine(Folder, "defaults.example.json"))],
            [new JsonFileSettingsSource(Path.Combine(Folder, "policies.example.json"))]);

        Assert.Empty(layers.Problems);
        Assert.Equal("de", layers.Defaults.Language);
        Assert.Equal("lager", layers.Defaults.DefaultPrinterId);
        var effective = layers.ApplyPolicies(layers.Defaults);
        Assert.False(effective.CheckForUpdates);
        Assert.False(effective.AllowStoreInPrinter);
        Assert.Equal(["object.rfid", "print.file"], effective.DisabledFeatures);
        Assert.Equal("https://intranet.example/plakette", effective.Links["Support"]);
        // Die vier Richtlinien der Sicherheitsprüfung (fix-sec)
        Assert.Equal(Core.Security.RemoteFileAccess.Ask, effective.RemoteFiles);
        Assert.Equal(["fileserver"], effective.TrustedFileHosts);
        Assert.False(effective.AllowUnencryptedDatabases);
        Assert.True(layers.IsLocked(nameof(PlaketteSettings.ApproverKeys)));
        Assert.NotNull(JsonNode.Parse(File.ReadAllText(Path.Combine(Folder, "policies.example.json"))));
    }
}
