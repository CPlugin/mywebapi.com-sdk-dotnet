using System;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using CPlugin.SaaSWebApi.Client;
using CPlugin.SaaSWebApi.Client.DependencyInjection;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace CPlugin.SaaSWebApi.Client.Tests;

// * A `422` `Validation` answer is never repeated by the transport: it is not a transient status, and a
//   write is not retried at all. The request that carries the key was not executed, but the one the key
//   was first used for may have been, so a repeat has to be a deliberate decision of the caller.
public class IdempotencyRetrySafetyTests
{
    private sealed class CountingHandler : HttpMessageHandler
    {
        private readonly HttpStatusCode _status;
        private readonly string _body;

        internal CountingHandler(HttpStatusCode status, string body)
        {
            _status = status;
            _body = body;
        }

        internal int Attempts { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Attempts++;
            return Task.FromResult(new HttpResponseMessage(_status)
            {
                RequestMessage = request,
                Content = new StringContent(_body, Encoding.UTF8, "application/json"),
            });
        }
    }

    private const string ValidationEnvelope =
        """{"data":null,"error":{"code":"Validation","message":"Idempotency key is bound to another request"},"meta":{"activityId":"trace-422"}}""";

    private static (HttpClient Client, CountingHandler Handler) Build(HttpStatusCode status, string body)
    {
        var handler = new CountingHandler(status, body);
        var services = new ServiceCollection();
        services.AddCPluginWebApiSdk(_ => new CPluginWebApiClientOptions
        {
            Environment = CPluginEnvironment.Custom,
            ApiBaseUrl = "https://api.local",
            Authority = "https://auth.local",
            Token = "static-token",
        });
        services.AddHttpClient("CPluginWebApi").ConfigurePrimaryHttpMessageHandler(() => handler);
        var provider = services.BuildServiceProvider();
        return (provider.GetRequiredService<System.Net.Http.IHttpClientFactory>().CreateClient("CPluginWebApi"), handler);
    }

    [Theory]
    [InlineData("POST")]
    [InlineData("PUT")]
    [InlineData("DELETE")]
    [InlineData("GET")]
    public async Task Validation_is_attempted_once(string method)
    {
        var (client, handler) = Build(HttpStatusCode.UnprocessableEntity, ValidationEnvelope);
        using (client)
        {
            using var request = new HttpRequestMessage(new HttpMethod(method), "https://api.local/api/v2/MT4/g/UserRecord/42")
            {
                Content = new StringContent("{}", Encoding.UTF8, "application/json"),
            };
            request.Headers.TryAddWithoutValidation("Idempotency-Key", "key-1");

            using var response = await client.SendAsync(request);

            Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        }

        Assert.Equal(1, handler.Attempts);
    }

    [Fact]
    public async Task Transient_write_status_is_attempted_once()
    {
        // * Writes are never retried, not even on a status the pipeline treats as transient for reads.
        var (client, handler) = Build(HttpStatusCode.ServiceUnavailable, ValidationEnvelope);
        using (client)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "https://api.local/api/v2/MT4/g/TradeTransaction")
            {
                Content = new StringContent("{}", Encoding.UTF8, "application/json"),
            };
            request.Headers.TryAddWithoutValidation("Idempotency-Key", "key-2");

            using var response = await client.SendAsync(request);

            Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        }

        Assert.Equal(1, handler.Attempts);
    }
}
