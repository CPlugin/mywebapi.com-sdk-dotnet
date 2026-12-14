using System;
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

// * MT5 colours are ARGB values of an unsigned 32-bit range: opaque black is 4278190080
// * (0xFF000000) and the maximum is 4294967295 (0xFFFFFFFF). Both exceed int.MaxValue, so the
// * fields are long? and must keep the number through deserialization and serialization.
public class MT5ColorContractTests
{
    private const long OpaqueBlack = 4278190080;
    private const long Maximum = 4294967295;

    private static readonly Guid Platform = new("11111111-2222-3333-4444-555555555555");

    private sealed class StubHandler : HttpMessageHandler
    {
        public Func<HttpRequestMessage, HttpResponseMessage> Respond = _ => new(HttpStatusCode.OK);
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(Respond(request));
    }

    private static HttpResponseMessage Json(string body) =>
        new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    [Theory]
    [InlineData(OpaqueBlack)]
    [InlineData(Maximum)]
    public void Every_mt5_color_field_reads_a_full_argb_value(long value)
    {
        var user = JsonSerializer.Deserialize<MT5User>($$"""{"login":42,"color":{{value}}}""")!;
        Assert.Equal(value, user.Color);

        var symbol = JsonSerializer.Deserialize<MT5Symbol>(
            $$"""{"symbol":"EURUSD","color":{{value}},"colorBackground":{{value}}}""")!;
        Assert.Equal(value, symbol.Color);
        Assert.Equal(value, symbol.ColorBackground);

        var add = JsonSerializer.Deserialize<MT5UserAddRequest>($$"""{"color":{{value}}}""")!;
        Assert.Equal(value, add.Color);

        var update = JsonSerializer.Deserialize<MT5UserUpdate>($$"""{"color":{{value}}}""")!;
        Assert.Equal(value, update.Color);
    }

    [Theory]
    [InlineData(OpaqueBlack)]
    [InlineData(Maximum)]
    public void Color_is_serialized_back_as_a_number(long value)
    {
        var user = new MT5User { Login = 42, Color = value };
        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(user));

        Assert.Equal(JsonValueKind.Number, doc.RootElement.GetProperty("color").ValueKind);
        Assert.Equal(value, doc.RootElement.GetProperty("color").GetInt64());
    }

    [Fact]
    public async Task Transport_reads_the_maximum_colour_of_a_user()
    {
        var handler = new StubHandler
        {
            Respond = _ => Json("{\"data\":{\"login\":42,\"color\":" + Maximum + "},\"meta\":{\"activityId\":\"a\"}}"),
        };
        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://x") };

        var user = await new MT5Endpoints(new ApiConnection(http), Platform).UserGetAsync(42);

        Assert.NotNull(user);
        Assert.Equal(Maximum, user!.Color);
    }
}
