using System;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using CPlugin.SaaSWebApi.Client;
using Xunit;

namespace CPlugin.SaaSWebApi.Client.Tests;

// * Consumer-level contract of the transport errors: a call of the generated surface that the
// * pipeline refuses before it reaches an operation answers a non-success status with a body that
// * is not a v2 envelope (ProblemDetails, an empty 401/403/404, or the legacy HTTPError object).
// * Each such answer must surface as ApiError with the documented code — never as a null result.
public class TransportErrorTests
{
    private static readonly Guid Platform = new("11111111-2222-3333-4444-555555555555");

    private sealed class StubHandler : HttpMessageHandler
    {
        public Func<HttpRequestMessage, HttpResponseMessage> Respond = _ => new(HttpStatusCode.OK);
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(Respond(request));
    }

    private static HttpResponseMessage Json(HttpStatusCode status, string body, string mediaType = "application/json") =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, mediaType) };

    private static HttpResponseMessage Empty(HttpStatusCode status) => new(status);

    private static MT4Endpoints Endpoints(StubHandler handler) =>
        new(new ApiConnection(new HttpClient(handler) { BaseAddress = new Uri("https://x") }), Platform);

    private static Task<DateTimeOffset> Call(StubHandler handler) => Endpoints(handler).ServerTimeAsync();

    [Theory]
    [InlineData(HttpStatusCode.BadRequest)]
    [InlineData((HttpStatusCode)422)]
    public async Task Problem_details_is_a_Validation_error(HttpStatusCode status)
    {
        var h = new StubHandler
        {
            Respond = _ => Json(status,
                """{"type":"https://tools.ietf.org/html/rfc9110#section-15.5.1","title":"One or more validation errors occurred.","status":400,"detail":"The login field is required.","traceId":"00-trace-01"}""",
                "application/problem+json"),
        };

        var ex = await Assert.ThrowsAsync<ApiError>(() => Call(h));

        Assert.Equal(ApiErrorCodes.Validation, ex.Code);
        Assert.Equal("The login field is required.", ex.Description);
        Assert.Equal("00-trace-01", ex.ActivityId);
        Assert.Equal((int)status, ex.Status);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden)]
    public async Task Empty_auth_answer_is_Forbidden(HttpStatusCode status)
    {
        var h = new StubHandler { Respond = _ => Empty(status) };

        var ex = await Assert.ThrowsAsync<ApiError>(() => Call(h));

        Assert.Equal(ApiErrorCodes.Forbidden, ex.Code);
        Assert.Equal((int)status, ex.Status);
        Assert.Null(ex.ActivityId);
    }

    [Fact]
    public async Task Empty_route_answer_is_NotFound()
    {
        var h = new StubHandler { Respond = _ => Empty(HttpStatusCode.NotFound) };

        var ex = await Assert.ThrowsAsync<ApiError>(() => Call(h));

        Assert.Equal(ApiErrorCodes.NotFound, ex.Code);
        Assert.Equal(404, ex.Status);
    }

    [Fact]
    public async Task Legacy_http_error_object_maps_to_Internal()
    {
        // * The answer of the v1 pipeline for a refused connection or an unhandled exception.
        var h = new StubHandler
        {
            Respond = _ => Json(HttpStatusCode.ServiceUnavailable,
                """{"errorType":"HTTP","errorCode":503,"errorDescription":"Pumping connection still not in sync, try again later","requestId":"4b1d6f1e-2c9a-4d1e-9a44-1f0f7d5a2e10"}"""),
        };

        var ex = await Assert.ThrowsAsync<ApiError>(() => Call(h));

        Assert.Equal(ApiErrorCodes.Internal, ex.Code);
        Assert.Equal("Pumping connection still not in sync, try again later", ex.Description);
        Assert.Equal("4b1d6f1e-2c9a-4d1e-9a44-1f0f7d5a2e10", ex.ActivityId);
        Assert.Equal(503, ex.Status);
    }

    [Fact]
    public async Task Html_gateway_answer_maps_to_Internal_with_a_preview()
    {
        var h = new StubHandler
        {
            Respond = _ => new HttpResponseMessage(HttpStatusCode.BadGateway)
            { Content = new StringContent("<html><body>bad gateway</body></html>", Encoding.UTF8, "text/html") },
        };

        var ex = await Assert.ThrowsAsync<ApiError>(() => Call(h));

        Assert.Equal(ApiErrorCodes.Internal, ex.Code);
        Assert.Equal(502, ex.Status);
        Assert.Contains("bad gateway", ex.Description);
    }

    [Fact]
    public async Task Envelope_error_keeps_the_server_code_activity_and_outcome()
    {
        // * A non-success status that still carries the v2 envelope keeps every server field: the
        // * status must not reclassify an OutcomeUnknown into Internal.
        var h = new StubHandler
        {
            Respond = _ =>
            {
                var response = Json(HttpStatusCode.ServiceUnavailable,
                    """{"data":null,"error":{"code":"OutcomeUnknown","message":"The trade may still be applied","managerCode":"Timeout"},"meta":{"activityId":"trace-9"}}""");
                response.Headers.TryAddWithoutValidation("X-Request-Outcome", "unknown");
                return response;
            },
        };

        var ex = await Assert.ThrowsAsync<ApiError>(() => Call(h));

        Assert.Equal(ApiErrorCodes.OutcomeUnknown, ex.Code);
        Assert.Equal("The trade may still be applied", ex.Description);
        Assert.Equal("trace-9", ex.ActivityId);
        Assert.Equal("Timeout", ex.ManagerCode);
        Assert.Equal(503, ex.Status);
        Assert.Equal(RequestOutcomes.Unknown, ex.Outcome);
        Assert.True(ex.IsOutcomeUnknown);
    }

    [Fact]
    public async Task Unknown_legacy_error_code_is_kept_as_sent()
    {
        var h = new StubHandler
        {
            Respond = _ => Json(HttpStatusCode.BadRequest,
                """{"error":{"code":"UnsupportedApiVersion","message":"The API version is not supported."}}"""),
        };

        var ex = await Assert.ThrowsAsync<ApiError>(() => Call(h));

        Assert.Equal("UnsupportedApiVersion", ex.Code);
        Assert.Equal("The API version is not supported.", ex.Description);
        Assert.Equal(400, ex.Status);
    }
}
