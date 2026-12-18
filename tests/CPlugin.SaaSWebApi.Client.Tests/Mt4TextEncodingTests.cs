using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using CPlugin.SaaSWebApi.Client;
using Xunit;

namespace CPlugin.SaaSWebApi.Client.Tests;

// * X-MT4-Text-Encoding: a client-wide default (CPluginWebApiClientOptions.Mt4TextEncoding) and a
//   per-call value (CallOptions.Mt4TextEncoding), sent on MT4 v2 operations only. No network.
public class Mt4TextEncodingTests
{
    private const string Header = "X-MT4-Text-Encoding";
    private static readonly Guid Platform = Guid.Parse("11111111-2222-3333-4444-555555555555");

    private sealed class StubHandler : HttpMessageHandler
    {
        public HttpRequestMessage? LastRequest;
        public string Body = """{"data":"2026-09-29T10:00:00Z"}""";

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
        {
            LastRequest = r;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(Body, Encoding.UTF8, "application/json"),
            });
        }
    }

    private static HttpClient Http(StubHandler h) =>
        new(h) { BaseAddress = new Uri("https://x"), Timeout = Timeout.InfiniteTimeSpan };

    private static string? Sent(StubHandler h) =>
        h.LastRequest!.Headers.TryGetValues(Header, out var v) ? v.Single() : null;

    private static CPluginWebApiClient Client(StubHandler h, string? encoding) =>
        new(Http(h), "https://x", "https://auth.x", null, "token", TimeSpan.FromSeconds(30), null, encoding);

    [Fact]
    public async Task Client_default_is_sent_on_an_MT4_v2_call()
    {
        var h = new StubHandler();
        await Client(h, "windows-1251").MT4(Platform).ServerTimeAsync();
        Assert.Equal("windows-1251", Sent(h));
    }

    [Fact]
    public async Task Client_default_is_not_sent_on_an_MT5_call()
    {
        var h = new StubHandler { Body = """{"data":null}""" };
        await Client(h, "windows-1251").MT5(Platform).UserGetAsync(42);
        Assert.Null(Sent(h));
    }

    [Fact]
    public async Task Per_call_value_is_sent_on_an_MT4_call_and_beats_the_client_default()
    {
        var h = new StubHandler();
        await Client(h, "windows-1251").MT4(Platform).ServerTimeAsync(new CallOptions { Mt4TextEncoding = "utf-8" });
        Assert.Equal("utf-8", Sent(h));
    }

    [Fact]
    public async Task Per_call_value_alone_is_sent_without_a_client_default()
    {
        var h = new StubHandler();
        await Client(h, null).MT4(Platform).ServerTimeAsync(new CallOptions { Mt4TextEncoding = "utf-8" });
        Assert.Equal("utf-8", Sent(h));
    }

    [Fact]
    public async Task Per_call_value_is_not_sent_on_an_MT5_call()
    {
        var h = new StubHandler { Body = """{"data":null}""" };
        await Client(h, null).MT5(Platform).UserGetAsync(42, new CallOptions { Mt4TextEncoding = "utf-8" });
        Assert.Null(Sent(h));
    }

    [Fact]
    public async Task Header_is_absent_when_nothing_is_set()
    {
        var h = new StubHandler();
        await Client(h, null).MT4(Platform).ServerTimeAsync();
        Assert.Null(Sent(h));
    }

    [Fact]
    public async Task The_name_is_passed_through_unchecked()
    {
        var h = new StubHandler();
        await Client(h, null).MT4(Platform).ServerTimeAsync(new CallOptions { Mt4TextEncoding = "utf-16" });
        Assert.Equal("utf-16", Sent(h));
    }

    [Fact]
    public void Default_base_url_is_unchanged_by_the_spec_servers_list()
    {
        Assert.Equal(CPluginEnvironment.Staging, new CPluginWebApiClientOptions().Environment);
        Assert.Equal("https://pre.mywebapi.com", CPluginEnvironments.Resolve(CPluginEnvironment.Staging, null, null).ApiBaseUrl);
        Assert.Equal("https://cloud.mywebapi.com", CPluginEnvironments.Resolve(CPluginEnvironment.Prod, null, null).ApiBaseUrl);
    }
}
