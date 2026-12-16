using System;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using CPlugin.SaaSWebApi.Client;
using CPlugin.SaaSWebApi.Models;
using Xunit;

namespace CPlugin.SaaSWebApi.Client.Tests;

// * The regenerated v2 models carry the fields the target server added: the per-application ApiData
//   store, external trading-system links, external reserved blocks, and the optional MT4 restore input.
//   These tests read messages shaped like the server's JSON through the generated types and check the
//   values a consumer gets, not the shape of the generated code.
public class RestV2FieldContractTests
{
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private static T Read<T>(string json) => JsonSerializer.Deserialize<T>(json, Web)!;

    private const string Store =
        "\"apiData\":[{\"appId\":1,\"id\":15,\"bits\":\"40934a456d5cfaad\"}," +
        "{\"appId\":4095,\"id\":1,\"bits\":\"ffffffffffffffff\"}]";

    [Fact]
    public void Mt5Records_ReadApiDataStore()
    {
        var deal = Read<MT5Deal>($"{{\"deal\":8001,{Store}}}");
        var order = Read<MT5Order>($"{{\"order\":7001,{Store}}}");
        var position = Read<MT5Position>($"{{\"position\":9001,{Store}}}");
        var user = Read<MT5User>($"{{\"login\":5001,{Store}}}");

        foreach (var entries in new[] { deal.ApiData, order.ApiData, position.ApiData, user.ApiData })
        {
            Assert.NotNull(entries);
            Assert.Equal(2, entries!.Count);
            Assert.Equal(1, entries[0].AppId);
            Assert.Equal(15, entries[0].Id);
            Assert.Equal("40934a456d5cfaad", entries[0].Bits);
            Assert.Equal(0x40934a456d5cfaadUL, ulong.Parse(entries[0].Bits!, NumberStyles.HexNumber));
            Assert.Equal(4095, entries[1].AppId);
            Assert.Equal(ulong.MaxValue, ulong.Parse(entries[1].Bits!, NumberStyles.HexNumber));
        }

        Assert.Null(Read<MT5Deal>("{\"deal\":8001}").ApiData);
    }

    [Fact]
    public void Mt5User_ReadsExternalAccounts()
    {
        var user = Read<MT5User>("""
        {"login":5001,
         "externalAccounts":[
           {"gatewayId":"18446744073709551615","account":"EXT-0001"},
           {"gatewayId":"0","account":"EXT-0002"}]}
        """);

        Assert.Equal(2, user.ExternalAccounts!.Count);
        Assert.Equal(ulong.MaxValue, ulong.Parse(user.ExternalAccounts[0].GatewayId!, CultureInfo.InvariantCulture));
        Assert.Equal("EXT-0001", user.ExternalAccounts[0].Account);
        Assert.Equal(0UL, ulong.Parse(user.ExternalAccounts[1].GatewayId!, CultureInfo.InvariantCulture));

        Assert.Null(Read<MT5User>("{\"login\":5001}").ExternalAccounts);
    }

    [Fact]
    public void Mt4DataServer_ReadsReservedBlockAndWord()
    {
        var server = Read<MT4DataServer>("{\"server\":\"live\",\"reserved1\":\"AQID\",\"reserved2\":-1}");

        Assert.Equal(new byte[] { 1, 2, 3 }, server.Reserved1);
        Assert.Equal(-1, server.Reserved2);
        Assert.Null(Read<MT4DataServer>("{\"server\":\"live\"}").Reserved1);
    }

    // * The restore input is optional field by field: an omitted field keeps the stored value, so a
    //   partial body must round-trip without inventing values, and the 16-byte block is base64 bytes.
    [Fact]
    public void Mt4RestoreInputs_KeepOmittedFieldsUnset()
    {
        var user = Read<MT4UserRestoreInput>("{\"login\":5001,\"apiData\":\"AAAAAAAAAAAAAAAAAAAAAA==\"}");

        Assert.Equal(5001, user.Login);
        Assert.Equal(new byte[16], user.ApiData);
        Assert.Null(user.Balance);
        Assert.Null(user.Country);
        Assert.Null(user.Credit);

        var trade = Read<MT4TradeRestoreInput>("{\"order\":1101}");
        Assert.Equal(1101, trade.Order);
        Assert.Null(trade.Volume);

        var empty = new MT4UserRestoreInput();
        Assert.Null(empty.ApiData);
        Assert.Null(empty.Login);
    }

    [Fact]
    public async Task IdempotencyKeyReuse_AnswersValidationAndIsNotRetryable()
    {
        var handler = new StubHandler(_ => Json(
            """{"data":null,"error":{"code":"Validation","message":"Idempotency key reused with another request"},"meta":{"activityId":"trace-422"}}""",
            HttpStatusCode.UnprocessableEntity));
        var connection = new ApiConnection(new HttpClient(handler) { BaseAddress = new Uri("https://x") });

        var ex = await Assert.ThrowsAsync<ApiError>(() => connection.SendAsync<MT4UserApiResponse>(
            HttpMethod.Get,
            "api/v2/MT4/g/UserRecord/42",
            null,
            new CallOptions { IdempotencyKey = "key-1" },
            default));

        Assert.Equal(ApiErrorCodes.Validation, ex.Code);
        Assert.Equal(422, ex.Status);
        Assert.Equal("trace-422", ex.ActivityId);
        Assert.False(ex.IsSafeToRetry);
        Assert.False(ex.IsOutcomeUnknown);
        Assert.False(ex.IsInProgress);

        // * The key travels as the header the server compares bodies under.
        Assert.True(handler.LastRequest!.Headers.TryGetValues("Idempotency-Key", out var values));
        Assert.Equal("key-1", values!.Single());
    }

    private sealed class StubHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _respond;

        internal StubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) => _respond = respond;

        internal HttpRequestMessage? LastRequest { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            LastRequest = request;
            return Task.FromResult(_respond(request));
        }
    }

    private static HttpResponseMessage Json(string body, HttpStatusCode status) =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
}
