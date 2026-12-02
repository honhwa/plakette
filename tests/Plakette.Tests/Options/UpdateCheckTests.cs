// SPDX-License-Identifier: MIT
using System.Net;
using System.Text;
using Plakette.Core.Settings.Updates;

namespace Plakette.Tests.Options;

/// <summary>B18: freiwillige Versionsabfrage – nur https, nur ein GET ohne Daten, nie herunterladen (Kapitel 14 SE-143, SE-221).</summary>
public sealed class UpdateCheckTests
{
    private sealed class Handler(HttpStatusCode status, string body, Uri? finalUri = null) : HttpMessageHandler
    {
        public List<HttpRequestMessage> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            var response = new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
            response.RequestMessage = finalUri is null ? request : new HttpRequestMessage(HttpMethod.Get, finalUri);
            return Task.FromResult(response);
        }
    }

    [Fact]
    public async Task Neuere_Version_aus_dem_Release_Feed_wird_erkannt()
    {
        var handler = new Handler(HttpStatusCode.OK, """{ "tag_name": "v0.3.0", "html_url": "https://github.com/ict-baden/plakette/releases/tag/v0.3.0" }""");

        var result = await UpdateCheck.CheckAsync("", "0.2.0", handler);

        Assert.True(result.Success);
        Assert.True(result.NewerAvailable);
        Assert.Equal("0.3.0", result.Latest);
        Assert.Equal("https://github.com/ict-baden/plakette/releases/tag/v0.3.0", result.Url);
        var request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Get, request.Method);
        Assert.Equal(UpdateCheck.DefaultFeed, request.RequestUri!.AbsoluteUri);
        // Keine Daten über Rechner, Benutzer oder Version: nur der Name im User-Agent, kein Inhalt
        Assert.Equal("Plakette", request.Headers.UserAgent.ToString());
        Assert.Null(request.Content);
        Assert.False(request.Headers.Contains("Cookie"));
    }

    [Fact]
    public async Task Eigener_Feed_mit_gleicher_Version_meldet_aktuell()
    {
        var handler = new Handler(HttpStatusCode.OK, """{ "version": "0.2.0", "url": "https://example.org/plakette" }""");

        var result = await UpdateCheck.CheckAsync("https://example.org/version.json", "0.2.0", handler);

        Assert.True(result.Success);
        Assert.False(result.NewerAvailable);
        Assert.Contains("0.2.0", result.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("http://example.org/version.json")]
    [InlineData("file:///etc/passwd")]
    [InlineData("kein link")]
    public async Task Nur_https_ist_erlaubt(string feed)
    {
        var handler = new Handler(HttpStatusCode.OK, "{}");

        var result = await UpdateCheck.CheckAsync(feed, "0.2.0", handler);

        Assert.False(result.Success);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task Weiterleitung_auf_http_wird_abgelehnt()
    {
        var handler = new Handler(HttpStatusCode.OK, """{ "version": "9.9.9" }""", new Uri("http://example.org/x"));

        var result = await UpdateCheck.CheckAsync("https://example.org/version.json", "0.2.0", handler);

        Assert.False(result.Success);
    }

    [Fact]
    public async Task Fehler_des_Servers_und_unbrauchbare_Antworten_werden_gemeldet()
    {
        Assert.False((await UpdateCheck.CheckAsync("", "0.2.0", new Handler(HttpStatusCode.NotFound, ""))).Success);
        Assert.False((await UpdateCheck.CheckAsync("", "0.2.0", new Handler(HttpStatusCode.OK, "kein json"))).Success);
        Assert.False((await UpdateCheck.CheckAsync("", "0.2.0", new Handler(HttpStatusCode.OK, """{ "tag_name": "neu" }"""))).Success);
    }

    [Fact]
    public void Link_ohne_https_wird_nicht_uebernommen()
    {
        var result = UpdateCheck.Evaluate(Encoding.UTF8.GetBytes("""{ "version": "1.0.0", "url": "javascript:alert(1)" }"""), "0.2.0");

        Assert.True(result.NewerAvailable);
        Assert.Null(result.Url);
    }

    [Theory]
    [InlineData("v0.2.0", 0, 2, 0)]
    [InlineData("0.2", 0, 2, 0)]
    [InlineData("1.4.2-beta.1", 1, 4, 2)]
    [InlineData("2", 2, 0, 0)]
    public void Versionsnummern_werden_gelesen(string text, int major, int minor, int build)
    {
        Assert.True(UpdateCheck.TryParseVersion(text, out var version));
        Assert.Equal(new Version(major, minor, build), version);
    }
}
