// SPDX-License-Identifier: MIT
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Plakette.Core.Data;
using Plakette.Core.Extensibility;
using Plakette.Core.Format;
using Plakette.Core.Model;
using Plakette.Core.Printing;
using Plakette.Core.Production;
using Plakette.Core.Settings.Policies;
using Plakette.Tests.Production;
using Plakette.Tests.TestSupport;

namespace Plakette.Tests.Security;

/// <summary>SEC-008 (Freigabeliste signiert, nur lesend geprüft) und SEC-020 (Druckprotokoll mit HMAC-Schlüssel).</summary>
public sealed class ProductionIntegrityTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 11, 28, 10, 0, 0, TimeSpan.FromHours(1));
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        foreach (var file in Directory.EnumerateFiles(_temp.Path, "*", SearchOption.AllDirectories))
            File.SetAttributes(file, FileAttributes.Normal);
        _temp.Dispose();
    }

    private static ProductionEvent Entry(string template) => new()
    {
        Time = Now,
        Kind = ProductionEventKind.Printed,
        User = "ICT\\anna",
        Machine = "PC1",
        Template = template,
        Quantity = 1,
        Copies = 1,
        Labels = 1,
        Success = true,
    };

    // ================= SEC-020 =================

    [Fact]
    public void Protokoll_traegt_HMAC_und_der_Schluessel_steht_nicht_in_der_Datei()
    {
        var secrets = new MemorySecretStore();
        var log = new ProductionLog(_temp.File("protokoll"), secrets);
        log.Append(Entry("a.plakette"));
        log.Append(Entry("b.plakette"));
        var lines = File.ReadAllLines(log.Files().Single());
        Assert.All(lines, l => Assert.Contains("\"mac\":\"", l, StringComparison.Ordinal));
        Assert.All(lines, l => Assert.DoesNotContain("\"hash\":", l, StringComparison.Ordinal));
        var stored = secrets.Get(ProductionLog.SecretModule, log.KeyName)!.Use(v => v.ToString());
        var keyPart = stored.Split(':')[1];
        Assert.DoesNotContain(keyPart, File.ReadAllText(log.Files().Single()), StringComparison.Ordinal);
        var verification = log.Verify();
        Assert.True(verification.Valid, verification.Problem);
        Assert.True(verification.FullyVerified);
    }

    [Fact]
    public void Neu_berechnete_Kette_ohne_Schluessel_faellt_auf()
    {
        var secrets = new MemorySecretStore();
        var log = new ProductionLog(_temp.File("protokoll"), secrets);
        for (int i = 1; i <= 3; i++) log.Append(Entry(i + ".plakette"));
        var file = log.Files().Single();

        // Der „Zehnzeiler“: Eintrag 2 löschen, Rest neu nummerieren und mit SHA-256 neu verketten
        var entries = File.ReadAllLines(file).Select(l => JsonNode.Parse(l)!["entry"]!.ToJsonString()).ToList();
        entries.RemoveAt(1);
        Rewrite(file, entries, (prev, entry) => ("hash", ProductionLog.Hash(prev, entry), null));
        var recomputed = log.Verify();
        Assert.False(recomputed.Valid);

        // Mit dem Feld „mac“, aber ohne Schlüssel berechnet
        Rewrite(file, entries, (prev, entry) => ("mac", ProductionLog.Hash(prev, entry), "0123456789abcdef"));
        Assert.False(log.Verify(expectedHash: null).FullyVerified);
        var stored = secrets.Get(ProductionLog.SecretModule, log.KeyName)!.Use(v => v.ToString());
        var kid = File.ReadAllLines(file).Length > 0 ? KeyIdOfStored(stored) : "";
        Rewrite(file, entries, (prev, entry) => ("mac", ProductionLog.Hash(prev, entry), kid));
        Assert.False(log.Verify().Valid);
    }

    private static string KeyIdOfStored(string stored) =>
        Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(Convert.FromBase64String(stored.Split(':')[1])), 0, 8);

    private static void Rewrite(string file, List<string> entries, Func<string, string, (string Field, string Value, string? Kid)> line)
    {
        var output = new StringBuilder();
        string prev = ProductionLog.Genesis;
        for (int i = 0; i < entries.Count; i++)
        {
            var node = JsonNode.Parse(entries[i])!.AsObject();
            node["sequence"] = i + 1;
            var entry = node.ToJsonString();
            var (field, value, kid) = line(prev, entry);
            output.Append("{\"prev\":\"").Append(prev).Append('"');
            if (kid is not null) output.Append(",\"kid\":\"").Append(kid).Append('"');
            output.Append(",\"").Append(field).Append("\":\"").Append(value).Append("\",\"entry\":").Append(entry).Append("}\n");
            prev = value;
        }
        File.WriteAllText(file, output.ToString());
    }

    [Fact]
    public void Altes_Protokoll_ohne_Schluessel_bleibt_lesbar_und_wird_danach_mit_Schluessel_fortgesetzt()
    {
        var folder = Directory.CreateDirectory(_temp.File("protokoll")).FullName;
        var file = Path.Combine(folder, "druckprotokoll-2026-11.jsonl");
        var old = new[] { Entry("alt1.plakette") with { Sequence = 1, Id = "a1" }, Entry("alt2.plakette") with { Sequence = 2, Id = "a2" } }
            .Select(e => JsonSerializer.Serialize(e, ProductionLog.JsonOptions)).ToList();
        Rewrite(file, old, (prev, entry) => ("hash", ProductionLog.Hash(prev, entry), null));

        var log = new ProductionLog(folder, new MemorySecretStore());
        var before = log.Verify();
        Assert.True(before.Valid, before.Problem);
        Assert.Equal(2, before.UnkeyedEntries);
        Assert.False(before.FullyVerified);

        log.Append(Entry("neu.plakette"));
        var after = log.Verify();
        Assert.True(after.Valid, after.Problem);
        Assert.Equal(3, after.Entries);
        Assert.Equal(2, after.UnkeyedEntries);
        Assert.Contains("\"mac\":", File.ReadAllLines(file)[2], StringComparison.Ordinal);

        // Den neuen Eintrag in einen ohne Schlüssel umwandeln (Rückstufung) fällt auf
        var entries = File.ReadAllLines(file).Select(l => JsonNode.Parse(l)!["entry"]!.ToJsonString()).ToList();
        Rewrite(file, entries, (prev, entry) => ("hash", ProductionLog.Hash(prev, entry), null));
        Assert.False(log.Verify().Valid);
    }

    [Fact]
    public void Fremdes_Konto_prueft_nur_die_Verkettung_und_meldet_das()
    {
        var folder = _temp.File("protokoll");
        new ProductionLog(folder, new MemorySecretStore()).Append(Entry("a.plakette"));
        var other = new ProductionLog(folder, new MemorySecretStore()).Verify();
        Assert.True(other.Valid, other.Problem);
        Assert.Equal(1, other.UnverifiedEntries);
        Assert.False(other.FullyVerified);
    }

    [Fact]
    public void Kontrollwert_von_aussen_erkennt_ein_gekuerztes_Protokoll()
    {
        var log = new ProductionLog(_temp.File("protokoll"), new MemorySecretStore());
        log.Append(Entry("a.plakette"));
        log.Append(Entry("b.plakette"));
        var anchor = log.Verify().LastHash;
        Assert.True(log.Verify(anchor).Valid);
        var file = log.Files().Single();
        File.WriteAllLines(file, File.ReadAllLines(file).Take(1));
        Assert.True(log.Verify().Valid);
        var truncated = log.Verify(anchor);
        Assert.False(truncated.Valid);
        Assert.Contains(anchor, truncated.Problem, StringComparison.Ordinal);
    }

    // ================= SEC-008 =================

    private (string Path, LabelDocument Document) Template(string name, string text)
    {
        var path = _temp.File(name);
        LabelFile.Save(ProductionMonitorTests.Document(text), path);
        return (path, LabelFile.Load(path));
    }

    private ProductionMonitor Monitor(IModuleSecretStore secrets, IReadOnlyList<string> anchors, string user = "ICT\\qs") =>
        new(new ProductionSettings { LogFolder = _temp.File("protokoll"), ApprovalLock = true, ApproverKeys = anchors }, new FixedClock(Now), user, "PC1", secrets);

    private static PrintJob Job(LabelDocument document, string path) =>
        new(document, 1, 1, new Dictionary<string, string>(), new Dictionary<string, long>()) { Data = DataContext.Empty with { LabelFilePath = path } };

    private PrinterDefinition Printer() => new("datei", "Datei", PrinterKind.File, _temp.File("aus.zpl"));

    [Fact]
    public void Pruefen_braucht_nur_Leserecht()
    {
        var monitor = Monitor(new MemorySecretStore(), []);
        var (path, document) = Template("a.plakette", "A");
        monitor.Approve(path, document, "qs", "ok");
        var list = monitor.Settings.ResolvedApprovalListPath;
        File.SetAttributes(list, FileAttributes.ReadOnly);
        Assert.Null(monitor.Check(Job(document, path), Printer()));
        // Auch während ein anderer Prozess nur liest
        using var reader = new FileStream(list, FileMode.Open, FileAccess.Read, FileShare.Read);
        Assert.True(monitor.Approvals.IsApproved(TemplateHash.Of(document)));
    }

    [Fact]
    public void Selbst_eingetragene_Freigabe_gibt_mit_Ankern_nichts_frei()
    {
        var approver = new MemorySecretStore();
        var publicKey = ApprovalSigning.CreateKey(approver);
        var qs = Monitor(approver, [publicKey]);
        var (pathA, documentA) = Template("a.plakette", "A");
        var (pathB, documentB) = Template("b.plakette", "B");
        var approved = qs.Approve(pathA, documentA, "qs", "Freigegeben");
        Assert.NotNull(approved.Signature);

        var operatorMonitor = Monitor(new MemorySecretStore(), [publicKey], "ICT\\bediener");
        Assert.Null(operatorMonitor.Check(Job(documentA, pathA), Printer()));

        // Bediener ergänzt mit dem Texteditor eine Freigabe seiner Fassung B – ohne bzw. mit kopierter Signatur
        var listPath = qs.Settings.ResolvedApprovalListPath;
        var file = JsonNode.Parse(File.ReadAllText(listPath))!.AsObject();
        var forged = JsonSerializer.SerializeToNode(approved with { Hash = TemplateHash.Of(documentB), Name = "b.plakette", Path = pathB }, ProductionLog.JsonOptions)!;
        file["approvals"]!.AsArray().Add(forged);
        var unsigned = JsonSerializer.SerializeToNode(approved with { Hash = TemplateHash.Of(documentB), KeyId = null, Signature = null }, ProductionLog.JsonOptions)!;
        file["approvals"]!.AsArray().Add(unsigned);
        File.WriteAllText(listPath, file.ToJsonString());

        var refused = operatorMonitor.Check(Job(documentB, pathB), Printer());
        Assert.NotNull(refused);
        Assert.Contains("Signatur", refused, StringComparison.Ordinal);
        Assert.Null(operatorMonitor.Check(Job(documentA, pathA), Printer()));
        var states = operatorMonitor.Approvals.Load().Select(operatorMonitor.Approvals.Trust.Check).ToList();
        Assert.Equal([ApprovalState.Trusted, ApprovalState.BadSignature, ApprovalState.Unsigned], states);
    }

    [Fact]
    public void Ohne_Anker_zaehlt_die_Liste_wie_bisher_mit_Ankern_nur_eigener_bekannter_Schluessel()
    {
        var (path, document) = Template("a.plakette", "A");
        var noKey = Monitor(new MemorySecretStore(), [ApprovalSigning.CreateKey(new MemorySecretStore())]);
        Assert.Throws<ProductionException>(() => noKey.Approve(path, document, "qs", "ok"));

        var own = new MemorySecretStore();
        ApprovalSigning.CreateKey(own);
        var foreignAnchor = Monitor(own, [ApprovalSigning.CreateKey(new MemorySecretStore())]);
        var error = Assert.Throws<ProductionException>(() => foreignAnchor.Approve(path, document, "qs", "ok"));
        Assert.Contains(ApprovalSigning.KeyId(ApprovalSigning.PublicKey(own)!)!, error.Message, StringComparison.Ordinal);

        var legacy = Monitor(new MemorySecretStore(), []);
        var approval = legacy.Approve(path, document, "qs", "ok");
        Assert.Null(approval.Signature);
        Assert.Null(legacy.Check(Job(document, path), Printer()));
    }

    [Fact]
    public void Anker_kommen_nur_aus_der_Richtlinie_nie_aus_der_Datei_des_Benutzers()
    {
        var key = ApprovalSigning.CreateKey(new MemorySecretStore());
        var fromUser = new ProductionSettings { ApproverKeys = [key] };
        Assert.DoesNotContain("approverKeys", JsonSerializer.Serialize(fromUser, ProductionLog.JsonOptions), StringComparison.OrdinalIgnoreCase);
        Assert.Empty(fromUser.WithPolicyKeys(SettingsLayers.Empty).ApproverKeys);

        var policy = SettingsLayers.Load([], [new FixedSettingsSource("richtlinie", new JsonObject { ["production.approverKeys"] = new JsonArray(key) })]);
        Assert.Equal([key], new ProductionSettings().WithPolicyKeys(policy).ApproverKeys);
    }
}
