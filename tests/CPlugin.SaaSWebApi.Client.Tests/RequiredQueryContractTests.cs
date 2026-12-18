using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using CPlugin.SaaSWebApi.Client;
using Xunit;

namespace CPlugin.SaaSWebApi.Client.Tests;

// * The refreshed document marks the identifiers a read cannot work without as required query
// * parameters — a reports range, a symbol, a setting section/key. Their generated signatures no
// * longer allow omitting them, and the call must put them on the wire in the documented form.
public class RequiredQueryContractTests
{
    private static readonly Guid Platform = new("11111111-2222-3333-4444-555555555555");

    private sealed class StubHandler : HttpMessageHandler
    {
        public Uri? LastUri;
        public Func<HttpRequestMessage, HttpResponseMessage> Respond = _ => new(HttpStatusCode.OK)
        {
            Content = new StringContent("""{"data":null}""", Encoding.UTF8, "application/json"),
        };

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            LastUri = request.RequestUri;
            return Task.FromResult(Respond(request));
        }
    }

    private static (MT4Endpoints mt4, MT5Endpoints mt5, StubHandler handler) Endpoints()
    {
        var handler = new StubHandler();
        var http = new HttpClient(handler) { BaseAddress = new Uri("https://x") };
        var connection = new ApiConnection(http);
        return (new MT4Endpoints(connection, Platform), new MT5Endpoints(connection, Platform), handler);
    }

    [Fact]
    public async Task Report_currency_is_sent_on_the_four_mt5_report_calls_and_omitted_by_default()
    {
        var (_, mt5, handler) = Endpoints();

        await mt5.ExposureGetAsync("EURUSD", "EUR");
        Assert.Contains("currency=EUR", handler.LastUri!.Query);
        await mt5.ExposureGetAllAsync("USD");
        Assert.Contains("currency=USD", handler.LastUri!.Query);
        await mt5.SummaryGetAsync("EURUSD", "EUR");
        Assert.Contains("currency=EUR", handler.LastUri!.Query);
        await mt5.SummaryGetAllAsync("USD");
        Assert.Contains("currency=USD", handler.LastUri!.Query);

        await mt5.SummaryGetAllAsync();
        Assert.DoesNotContain("currency", handler.LastUri!.Query);
    }

    [Fact]
    public async Task Required_symbol_is_sent()
    {
        var (mt4, _, handler) = Endpoints();

        await mt4.SymbolInfoGetAsync("EUR USD");

        Assert.Contains("symbol=EUR%20USD", handler.LastUri!.Query);
    }

    [Fact]
    public async Task Required_report_range_and_logins_are_sent()
    {
        var (mt4, _, handler) = Endpoints();
        var from = new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);
        var to = new DateTimeOffset(2026, 12, 14, 0, 0, 0, TimeSpan.Zero);

        await mt4.DailyReportsRequestAsync(from, to, new List<int> { 1, 2 });

        var query = handler.LastUri!.Query;
        Assert.Contains("from=2026-12-01T00%3A00%3A00", query);
        Assert.Contains("to=2026-12-14T00%3A00%3A00", query);
        Assert.Contains("logins=1", query);
        Assert.Contains("logins=2", query);
    }

    [Fact]
    public async Task Required_setting_section_and_key_are_sent()
    {
        var (_, mt5, handler) = Endpoints();

        await mt5.SettingGetAsync("Common", "Proxy");

        var query = handler.LastUri!.Query;
        Assert.Contains("section=Common", query);
        Assert.Contains("key=Proxy", query);
    }
}
