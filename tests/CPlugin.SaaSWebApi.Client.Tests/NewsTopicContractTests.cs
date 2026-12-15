using System.Text.Json;
using CPlugin.SaaSWebApi.Models;
using Xunit;

namespace CPlugin.SaaSWebApi.Client.Tests;

// * MT4NewsTopic carries the record's own body text and what the trade server proved about it, so a
//   consumer can tell a genuinely empty body from one that was never attached to the record.
public class NewsTopicContractTests
{
    [Theory]
    [InlineData("NotReported", Mt4BodyState.NotReported)]
    [InlineData("NotIncluded", Mt4BodyState.NotIncluded)]
    [InlineData("Available", Mt4BodyState.Available)]
    [InlineData("Malformed", Mt4BodyState.Malformed)]
    public void Every_declared_body_state_maps_by_name(string wireState, Mt4BodyState state)
    {
        var topic = JsonSerializer.Deserialize<MT4NewsTopic>($$"""{"key":7,"bodyState":"{{wireState}}"}""");

        Assert.NotNull(topic);
        Assert.Equal(7, topic.Key);
        Assert.Equal(state, topic.BodyState);
        Assert.Contains($"\"bodyState\":\"{wireState}\"", JsonSerializer.Serialize(topic));
    }

    [Theory]
    [InlineData(null, null, null)]
    [InlineData("", null, null)]
    [InlineData("", 0, 0)]
    [InlineData("cached text", 11, 11)]
    [InlineData("text without a reported length", null, null)]
    public void Body_and_reported_length_are_independent(string? body, int? declaredLength, int? expectedReported)
    {
        var json = declaredLength is null
            ? $$"""{"key":7,"bodyState":"NotIncluded","body":{{(body is null ? "null" : $"\"{body}\"")}}}"""
            : $$"""{"key":7,"bodyState":"Available","body":"{{body}}","reportedBodyByteLength":{{declaredLength}}}""";

        var topic = JsonSerializer.Deserialize<MT4NewsTopic>(json);

        Assert.NotNull(topic);
        Assert.Equal(body, topic.Body);
        Assert.Equal(expectedReported, topic.ReportedBodyByteLength);
    }

    // * The server always sends bodyState; the OpenAPI document does not mark it required, so the SDK
    //   exposes it as nullable like every other optional property. Absence still reads as null.
    [Fact]
    public void Body_state_fields_are_null_when_the_record_does_not_carry_them()
    {
        var topic = JsonSerializer.Deserialize<MT4NewsTopic>("{\"key\":7}");

        Assert.NotNull(topic);
        Assert.Null(topic.Body);
        Assert.Null(topic.BodyState);
        Assert.Null(topic.ReportedBodyByteLength);

        var explicitNull = JsonSerializer.Deserialize<MT4NewsTopic>(
            "{\"key\":7,\"body\":null,\"bodyState\":null,\"reportedBodyByteLength\":null}");
        Assert.Null(explicitNull!.Body);
        Assert.Null(explicitNull.BodyState);
        Assert.Null(explicitNull.ReportedBodyByteLength);
    }

    // * The generated converter is strict about names, like every other v2 enum of the REST surface: a
    //   name this SDK does not know is a newer contract than the package, and the record is refused
    //   instead of being read with a guessed state.
    [Fact]
    public void Body_state_refuses_a_name_the_sdk_does_not_know()
    {
        Assert.Throws<JsonException>(() =>
            JsonSerializer.Deserialize<MT4NewsTopic>("{\"key\":7,\"bodyState\":\"FutureState\"}"));
    }

    [Fact]
    public void Body_state_accepts_the_number_form_too()
    {
        var topic = JsonSerializer.Deserialize<MT4NewsTopic>("{\"key\":7,\"bodyState\":2}");

        Assert.Equal(Mt4BodyState.Available, topic!.BodyState);
    }
}
