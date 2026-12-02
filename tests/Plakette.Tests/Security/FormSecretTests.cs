// SPDX-License-Identifier: MIT
using System.Net;
using Plakette.Core.Extensibility;
using Plakette.Core.Forms;
using Plakette.Core.Settings.Secrets;
using static Plakette.Tests.Forms.FormTest;

namespace Plakette.Tests.Security;

/// <summary>SEC-014: Gespeicherte Anmeldungen der Formulare gelten nur für ihren Rechner und Port und nur über https.</summary>
public sealed class FormSecretTests
{
    private sealed class Handler : HttpMessageHandler
    {
        public List<HttpRequestMessage> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("") });
        }
    }

    /// <summary>Ablage mit den Schlüsseln; wie in 0.2 auch unter dem bloßen „erp“ (ein Angreifer kennt den Namen).</summary>
    private sealed class Store(params string[] keys) : ISecretSource
    {
        public List<string> Asked { get; } = [];

        public SecretValue? Get(string moduleId, string k)
        {
            Asked.Add(k);
            return moduleId == FormRun.SecretModule && keys.Contains(k) ? new SecretValue("geheim") : null;
        }
    }

    [Fact]
    public void Name_des_geheimen_Werts_enthaelt_Rechner_und_Port()
    {
        Assert.Equal("erp:erp.firma.de:443", FormRun.SecretKeyFor("erp", new Uri("https://ERP.firma.de/api")));
        Assert.Equal("erp:erp.firma.de:8443", FormRun.SecretKeyFor("erp", new Uri("https://erp.firma.de:8443/")));
        var longHost = FormRun.SecretKeyFor("erp", new Uri("https://" + new string('a', 60) + ".example/"));
        Assert.True(ProtectedSecretStore.IsValidName(longHost), longHost);
        Assert.True(ProtectedSecretStore.IsValidName(FormRun.SecretKeyFor("-x y", new Uri("https://[::1]:9/"))));
    }

    [Theory]
    [InlineData("https://angreifer.example/")]
    [InlineData("https://erp.firma.de:8443/")]
    [InlineData("http://erp.firma.de/")]
    public async Task Fremde_Adresse_mit_bekanntem_Schluessel_bekommt_die_Anmeldung_nicht(string url)
    {
        var handler = new Handler();
        var store = new Store("erp", "erp:erp.firma.de:443");
        var (session, host, _) = Session(services: s => s with { HttpHandler = () => handler, Secrets = store });
        await session.Run(A(FormActionTypes.HttpRequest, ("url", url), ("user", "label"), ("credentialKey", "erp")));
        Assert.Empty(handler.Requests);
        Assert.Single(host.Messages);
        Assert.DoesNotContain("erp", store.Asked);
    }

    [Fact]
    public async Task Eigene_Adresse_bekommt_die_Anmeldung()
    {
        var handler = new Handler();
        var (session, host, _) = Session(services: s => s with { HttpHandler = () => handler, Secrets = new Store("erp:erp.firma.de:443") });
        await session.Run(A(FormActionTypes.HttpRequest, ("url", "https://erp.firma.de/x"), ("user", "label"), ("credentialKey", "erp")));
        NoMessages(host);
        Assert.Equal("Basic", Assert.Single(handler.Requests).Headers.Authorization!.Scheme);
    }
}
