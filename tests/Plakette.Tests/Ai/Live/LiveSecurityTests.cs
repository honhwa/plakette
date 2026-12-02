// SPDX-License-Identifier: MIT
using System.IO.Pipes;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json.Nodes;
using Plakette.Ai;
using Plakette.Core.Automation;
using Plakette.Core.Automation.Live;
using Plakette.Core.Resources;
using Plakette.Tests.Security;
using Plakette.Tests.TestSupport;
using Plakette.UI.Ai;

namespace Plakette.Tests.Ai.Live;

/// <summary>
/// C10 Abnahme 2 (Server-PID) und 6 (SEC-040): ACL der Pipe und der Datei zum Auffinden unter Windows, Client nur mit Pipes,
/// deren Besitzer die SID des Benutzers ist, Prüfung der Server-PID vor dem Senden; unter Linux/macOS Socket nicht unter <c>/tmp</c>, Ordner
/// <c>0700</c>, Datei <c>0600</c>. Dazu die <c>live_*</c>-Werkzeuge ohne App.
/// </summary>
[Collection(PathGuardCollection.Name)]
public sealed class LiveSecurityTests
{
    [WindowsFact]
    [SupportedOSPlatform("windows")]
    public void Pipe_erlaubt_nur_die_SID_des_Benutzers_und_verbietet_NETWORK()
    {
        var user = WindowsIdentity.GetCurrent().User!;
        var network = new SecurityIdentifier(WellKnownSidType.NetworkSid, null);
        Assert.Equal("S-1-5-2", network.Value);
        using var pipe = LiveServer.CreatePipe("plakette-ai-c10acltest-" + Guid.NewGuid().ToString("N"));
        var acl = pipe.GetAccessControl();
        Assert.Equal(user, acl.GetOwner(typeof(SecurityIdentifier)));
        Assert.True(acl.AreAccessRulesProtected);
        var rules = acl.GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<PipeAccessRule>().ToList();
        var allow = rules.Where(r => r.AccessControlType == AccessControlType.Allow).ToList();
        Assert.NotEmpty(allow);
        Assert.All(allow, r => Assert.Equal(user, r.IdentityReference));
        Assert.Contains(rules, r => r.AccessControlType == AccessControlType.Deny && r.IdentityReference.Equals(network)
            && (r.PipeAccessRights & PipeAccessRights.ReadWrite) == PipeAccessRights.ReadWrite);
        Assert.DoesNotContain(rules, r => r.IsInherited);
    }

    /// <summary>
    /// Der Client prüft den Besitzer der Pipe selbst gegen die SID des Benutzers – nicht über <c>CurrentUserOnly</c>, das mit
    /// dem Besitzer des Tokens vergleicht. Der ist bei erhöhten Rechten auf Windows Server (wie auf den GitHub-Runnern) die
    /// Gruppe „Administratoren“; dort lehnte der Client die echte App als fremd ab (<c>ai.live.denied</c>).
    /// </summary>
    [Fact]
    public void Client_verbindet_ohne_CurrentUserOnly_asynchron()
    {
        Assert.False(LiveClient.ClientPipeOptions.HasFlag(PipeOptions.CurrentUserOnly));
        Assert.True(LiveClient.ClientPipeOptions.HasFlag(PipeOptions.Asynchronous));
    }

    [WindowsFact]
    [SupportedOSPlatform("windows")]
    public void Client_verbindet_nur_mit_Pipes_des_eigenen_Benutzers()
    {
        var user = WindowsIdentity.GetCurrent().User!;
        // Die Pipe der App (Besitzer = SID des Benutzers) gilt als eigene
        using (var pipe = LiveServer.CreatePipe("plakette-ai-c10ownertest-" + Guid.NewGuid().ToString("N")))
            Assert.True(LiveClient.IsOwnedByCurrentUser(pipe.GetAccessControl()));
        // Jeder andere Besitzer nicht: Administratoren (Besitzer des Tokens bei erhöhten Rechten), SYSTEM, ohne Besitzer
        foreach (var other in new[] { WellKnownSidType.BuiltinAdministratorsSid, WellKnownSidType.LocalSystemSid, WellKnownSidType.WorldSid })
        {
            var security = new PipeSecurity();
            security.SetOwner(new SecurityIdentifier(other, null));
            Assert.False(LiveClient.IsOwnedByCurrentUser(security), other.ToString());
        }
        Assert.False(LiveClient.IsOwnedByCurrentUser(new PipeSecurity()));
        var own = new PipeSecurity();
        own.SetOwner(user);
        Assert.True(LiveClient.IsOwnedByCurrentUser(own));
    }

    [WindowsFact]
    [SupportedOSPlatform("windows")]
    public async Task Server_mit_anderer_PID_als_in_der_Datei_erhaelt_kein_Token()
    {
        using var temp = new C8TempFolder();
        var location = LiveLocation.For(temp.File("einstellungen.json"), LiveNative.CurrentUser());
        // Ein „anderer“ Prozess laut Datei; der Server dieser Pipe ist aber dieser Prozess
        int other = Environment.ProcessId + 1;
        var endpoint = new LiveEndpoint(other, location.PipeName(other), "0.3.0", DateTimeOffset.UtcNow, "c10-geheimes-token-" + Guid.NewGuid().ToString("N"));
        await using var pipe = LiveServer.CreatePipe(endpoint.Pipe);
        var accepted = pipe.WaitForConnectionAsync();
        var refused = await Assert.ThrowsAsync<AutomationException>(() => LiveClient.ConnectAsync(endpoint, location, "Test", CancellationToken.None));
        Assert.Equal(AutomationCodes.LiveDenied, refused.Code);
        Assert.Equal(LiveStrings.Live_Denied_Server, refused.Message);
        await accepted;
        // Der Client hat geschlossen, ohne ein Byte zu senden
        var buffer = new byte[4096];
        int read;
        using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5)))
            read = await pipe.ReadAsync(buffer, timeout.Token);
        Assert.Equal(0, read);
    }

    [Fact]
    public async Task Pipe_zu_einem_fremden_Namen_wird_nicht_benutzt()
    {
        using var temp = new C8TempFolder();
        var location = LiveLocation.For(temp.File("einstellungen.json"), LiveNative.CurrentUser());
        // Name bzw. Socket außerhalb der Lage der Live-Verbindung: abgelehnt, bevor verbunden wird
        var endpoint = new LiveEndpoint(Environment.ProcessId, OperatingSystem.IsWindows() ? "fremde-pipe" : "/tmp/fremd.sock", "0.3.0", DateTimeOffset.UtcNow, "t");
        var refused = await Assert.ThrowsAsync<AutomationException>(() => LiveClient.ConnectAsync(endpoint, location, "Test", CancellationToken.None));
        Assert.Equal(AutomationCodes.LiveDenied, refused.Code);
    }

    [NotWindowsFact]
    [UnsupportedOSPlatform("windows")]
    public void Ordner_0700_ohne_Verknuepfung_und_nie_unter_tmp()
    {
        using var temp = new C8TempFolder();
        var folder = temp.File("ki");
        LiveServer.PrepareFolder(folder);
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, File.GetUnixFileMode(folder));
        // Ein symbolischer Link als Ordner wird abgelehnt
        var link = temp.File("ki-link");
        Directory.CreateSymbolicLink(link, folder);
        Assert.Throws<InvalidOperationException>(() => LiveServer.PrepareFolder(link));
        // Die Standardlage liegt nie im gemeinsamen /tmp
        var standard = LiveLocation.For(null, LiveNative.CurrentUser());
        Assert.False(standard.Folder.StartsWith("/tmp/", StringComparison.Ordinal));
        Assert.False(standard.SocketPath(1).StartsWith("/tmp/", StringComparison.Ordinal));
    }

    // ================= live_* ohne App =================

    [Fact]
    public async Task Live_Werkzeuge_ohne_ai_live_ohne_ai_enabled_und_ohne_laufende_App()
    {
        using var temp = new C8TempFolder();
        var live = new LiveDocuments(() => LiveLocation.For(temp.File("app", "einstellungen.json"), LiveNative.CurrentUser()));
        await using var host = await McpTestHost.StartAsync(live: live);
        Assert.Equal(AutomationCodes.LiveDisabled, (string?)(await host.FailAsync("live_status"))["code"]);
        host.WriteSettings(host.Default() with { AiLive = true, AiEnabled = false });
        Assert.Equal(AutomationCodes.Disabled, (string?)(await host.FailAsync("live_connect"))["code"]);
        host.WriteSettings(host.Default() with { AiLive = true });
        // Keine App: leere Liste, „nicht verbunden“
        var status = await host.OkAsync("live_status");
        Assert.Empty(status["instances"]!.AsArray());
        Assert.Null(status["connected"]);
        Assert.Equal(AutomationCodes.LiveNotConnected, (string?)(await host.FailAsync("live_connect"))["code"]);
        Assert.Equal(AutomationCodes.LiveNotConnected, (string?)(await host.FailAsync("live_connect", new { instance = "4711" }))["code"]);
        Assert.Equal(AutomationCodes.LiveNotConnected, (string?)(await host.FailAsync("live_show", new { page = "designer" }))["code"]);
        Assert.Equal(AutomationCodes.LiveNotConnected, (string?)(await host.FailAsync("label_get", new { document = "live" }))["code"]);
        Assert.False((bool)(await host.OkAsync("live_disconnect"))["disconnected"]!);
        // Argumente werden geprüft
        Assert.Equal(AutomationCodes.Argument, (string?)(await host.FailAsync("live_show", new { page = "gibt-es-nicht" }))["code"]);
        Assert.Equal(AutomationCodes.Argument, (string?)(await host.FailAsync("live_screenshot", new { target = "screen" }))["code"]);
        // Lesende Pfade nach §6.8 schon im Server, ohne die App zu fragen
        Assert.Equal(AutomationCodes.PathDenied, (string?)(await host.FailAsync("live_open", new { path = temp.File(".env") }))["code"]);
        Assert.Equal(AutomationCodes.PathRemote, (string?)(await host.FailAsync("live_open", new { path = @"\\c10-fremd\x\y.plakette" }))["code"]);
        // Status ohne Live: plakette_status nennt keine Instanzen
        Assert.Empty((await host.OkAsync("plakette_status"))["live"]!.AsArray());
    }

    [Fact]
    public void Verwaiste_und_fremde_Dateien_zum_Auffinden_werden_uebergangen()
    {
        using var temp = new C8TempFolder();
        var location = LiveLocation.For(temp.File("einstellungen.json"), "c10");
        Directory.CreateDirectory(location.Folder);
        var running = new LiveEndpoint(100, location.PipeName(100), "0.3.0", DateTimeOffset.UtcNow, "a");
        File.WriteAllText(location.EndpointFile(100), running.ToJson().ToJsonString());
        // Prozess läuft nicht mehr
        File.WriteAllText(location.EndpointFile(200), (running with { Pid = 200, Pipe = location.PipeName(200) }).ToJson().ToJsonString());
        // Name passt nicht zum Prozess, kaputte Datei
        File.WriteAllText(location.EndpointFile(300), running.ToJson().ToJsonString());
        File.WriteAllText(Path.Combine(location.Folder, "400.json"), "{kaputt");
        var live = new LiveDocuments(() => location, pid => pid is 100 or 300);
        var instances = live.Instances();
        Assert.Equal("100", (string?)Assert.Single(instances)!["instance"]);
        Assert.False((bool)instances[0]!["connected"]!);
    }
}
