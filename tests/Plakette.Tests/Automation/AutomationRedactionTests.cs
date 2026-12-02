// SPDX-License-Identifier: MIT
using System.Text;
using System.Text.Json.Nodes;
using Plakette.Core.Automation;
using Plakette.Core.Data;
using Plakette.Core.Model;
using Plakette.Core.Settings;
using Plakette.Tests.TestSupport;

namespace Plakette.Tests.Automation;

/// <summary>C8 Abnahme 5 (SEC-041): Ergebnisse für die KI ohne Bilddaten, geheime Parameter, Prüfwerte des Schutzes und Daten ohne ai.readData.</summary>
public sealed class AutomationRedactionTests
{
    // Eigene Testwerte (keine Werte eines Herstellers)
    private const string AssetSecret = "C8-ASSET-GEHEIM-0001";
    private const string ImageSecret = "C8-BILD-GEHEIM-0002";
    private const string PasswordSecret = "c8-passwort-geheim-0003";
    private const string KeySecret = "c8-schluessel-geheim-0004";
    private const string ConnectionSecret = "c8-verbindung-geheim-0005";
    private const string TokenSecret = "c8-token-geheim-0006";
    private const string RfidSecret = "C8C8C8C8";
    private const string ProtectionSalt = "c2FsdC1jOC1nZWhlaW0=";
    private const string ProtectionHash = "aGFzaC1jOC1nZWhlaW0tMDAwNw==";
    private const string DataSecret = "c8-datensatz-geheim-0008";

    private static LabelDocument WithSecrets()
    {
        var document = C8Documents.Simple();
        LabelAssets.Add(document, Encoding.ASCII.GetBytes(AssetSecret), "image/png", "logo.png");
        document.Items.Add(new ImageItem { Id = "70000009", ImageBase64 = Convert.ToBase64String(Encoding.ASCII.GetBytes(ImageSecret)) });
        document.Items.Add(new RfidTagItem { Id = "7000000a", AccessPassword = RfidSecret, KillPassword = RfidSecret });
        document.PrimaryLabel.Databases.Add(new DatabaseSource
        {
            Name = "Erp",
            Kind = DatabaseKind.SqlServer,
            Connection = new DatabaseConnection
            {
                Server = "db",
                CredentialKey = "erp",
                Parameters = new(StringComparer.Ordinal)
                {
                    ["Password"] = PasswordSecret,
                    ["ApiKey"] = KeySecret,
                    ["ConnectionString"] = "Server=db;Password=" + ConnectionSecret,
                    ["Timeout"] = "30",
                },
            },
        });
        document.Forms.Add(new FormDefinition
        {
            Id = "f1",
            Objects = [new FormObject { Type = "button", Id = "b1", Events = [new FormEventBinding { Event = "click", Actions = [new FormAction { Type = "http", Id = "a1", Parameters = new(StringComparer.Ordinal) { ["token"] = TokenSecret, ["url"] = "https://example.invalid" } }] }] }],
        });
        document.Protection = new DocumentProtection { Salt = ProtectionSalt, Hash = ProtectionHash };
        return document;
    }

    private static readonly string[] Secrets =
    [
        AssetSecret, Convert.ToBase64String(Encoding.ASCII.GetBytes(AssetSecret)), ImageSecret, Convert.ToBase64String(Encoding.ASCII.GetBytes(ImageSecret)),
        PasswordSecret, KeySecret, ConnectionSecret, TokenSecret, RfidSecret, ProtectionSalt, ProtectionHash,
    ];

    [Fact]
    public void Dokument_wird_bereinigt_ausgegeben_ohne_einen_Geheimwert()
    {
        var document = WithSecrets();

        var text = AutomationRedaction.Document(document).ToJsonString();

        foreach (var secret in Secrets) Assert.DoesNotContain(secret, text, StringComparison.Ordinal);
        // Was bleibt: Aufbau, Größe der Daten, unverfängliche Parameter, Verweis in die geschützte Ablage
        var node = AutomationRedaction.Document(document);
        var asset = node["assets"]![0]!.AsObject();
        Assert.Equal(AssetSecret.Length, (long)asset["bytes"]!);
        Assert.False(asset.ContainsKey("data"));
        Assert.Equal("30", (string?)node["labels"]![0]!["databases"]![0]!["connection"]!["parameters"]!["Timeout"]);
        Assert.Equal(3, (int)node["labels"]![0]!["databases"]![0]!["connection"]!["parameters"]!["$redacted"]!);
        Assert.Equal("erp", (string?)node["labels"]![0]!["databases"]![0]!["connection"]!["credentialKey"]);
        Assert.Equal("https://example.invalid", (string?)node["forms"]![0]!["objects"]![0]!["events"]![0]!["actions"]![0]!["parameters"]!["url"]);
        Assert.True((bool)node["protection"]!["enabled"]!);
        // Das Dokument selbst bleibt unverändert
        Assert.Equal(ProtectionHash, document.Protection!.Hash);
        Assert.Contains(document.Assets, a => a.Data.Length > 0);
    }

    [Fact]
    public void Uebersicht_und_Teile_sind_ebenfalls_bereinigt()
    {
        var document = WithSecrets();

        var outline = LabelOutline.Build(document).ToJsonString();
        var item = AutomationRedaction.Node(System.Text.Json.JsonSerializer.SerializeToNode<LabelItem>(document.Items[3], Core.Format.LabelFile.JsonOptions))!.ToJsonString();

        foreach (var secret in Secrets)
        {
            Assert.DoesNotContain(secret, outline, StringComparison.Ordinal);
            Assert.DoesNotContain(secret, item, StringComparison.Ordinal);
        }
        Assert.Contains("imageBase64Bytes", item, StringComparison.Ordinal);
    }

    [Fact]
    public void Datenbankwerte_nur_mit_ai_readData()
    {
        var document = WithSecrets();
        var values = new Dictionary<string, string> { ["Artikel"] = "A-1", ["Erp.Name"] = DataSecret, ["Erp.Dsn"] = "Pwd=" + PasswordSecret };

        var without = AutomationRedaction.Values(document, values, readData: false);
        var with = AutomationRedaction.Values(document, values, readData: true);

        Assert.Equal(["Artikel"], without.Keys);
        Assert.Equal(DataSecret, with["Erp.Name"]);
        Assert.Equal(AutomationRedaction.Removed, with["Erp.Dsn"]);
    }

    [Fact]
    public void Einstellungen_ohne_Druck_API_SNMP_Community_und_Namen_der_geheimen_Werte()
    {
        var settings = new PlaketteSettings
        {
            SecretNames = new Dictionary<string, string> { ["database/erp"] = "SQL Server · Benutzer: " + KeySecret },
            ProxyUser = TokenSecret,
            ProxyAddress = "http://proxy.example:8080",
            SnmpCommunity = "c8-geheime-community",
            Production = new Core.Production.ProductionSettings { Api = new Core.Production.PrintApiSettings { Enabled = true, Port = 9400 } },
        };

        var node = AutomationRedaction.Settings(settings);
        var text = node.ToJsonString();

        Assert.DoesNotContain(KeySecret, text, StringComparison.Ordinal);
        Assert.DoesNotContain(TokenSecret, text, StringComparison.Ordinal);
        Assert.DoesNotContain("c8-geheime-community", text, StringComparison.Ordinal);
        Assert.Null(node["SnmpCommunity"]);
        Assert.DoesNotContain("\"Api\"", text, StringComparison.Ordinal);
        Assert.NotNull(node["Production"]);
        Assert.True((bool)node["AiEnabled"]!);
    }

    [Theory]
    [InlineData("password", true)]
    [InlineData("DbPwd", true)]
    [InlineData("clientSecret", true)]
    [InlineData("accessToken", true)]
    [InlineData("apiKey", true)]
    [InlineData("credential", true)]
    [InlineData("key", true)]
    [InlineData("keepAspectRatio", false)]
    [InlineData("timeout", false)]
    public void Geheime_Namen_werden_erkannt(string name, bool secret) => Assert.Equal(secret, AutomationRedaction.IsSecretName(name));

    [Theory]
    [InlineData("Server=db;Password=x", true)]
    [InlineData("Driver={x};PWD=geheim", true)]
    [InlineData("https://anna:geheim@example.org/x", true)]
    [InlineData("Artikel {Nr}", false)]
    [InlineData("https://example.org/x", false)]
    public void Anmeldungen_in_Werten_werden_erkannt(string value, bool credential) => Assert.Equal(credential, AutomationRedaction.LooksLikeCredential(value));

    [Fact]
    public void Ein_Patch_der_KI_kann_kein_Geheimnis_aus_dem_Ergebnis_lesen()
    {
        // Ergebnis einer Operation nennt nur Kennungen und Befunde
        var workspace = new AutomationWorkspace();
        var document = WithSecrets();
        document.Protection = null;
        var entry = workspace.Open(document, WorkspaceOrigin.New);

        var result = LabelOperations.Apply(entry, JsonNode.Parse("""[{"op":"update","id":"70000001","set":{"x":4}}]"""), new AutomationPolicy(new PlaketteSettings()));

        var text = result.ToJson().ToJsonString();
        foreach (var secret in Secrets) Assert.DoesNotContain(secret, text, StringComparison.Ordinal);
    }
}
