using System.Text.Json;
using CPlugin.SaaSWebApi.Models;
using Xunit;

namespace CPlugin.SaaSWebApi.Client.Tests;

public class MailBoxContractTests
{
    [Theory]
    [InlineData("Available", Mt4BodyState.Available, 0)]
    [InlineData("NotReported", Mt4BodyState.NotReported, 0)]
    [InlineData("NotIncluded", Mt4BodyState.NotIncluded, 42)]
    public void Body_state_distinguishes_empty_from_unavailable(string wireState, Mt4BodyState state, int length)
    {
        var json = $$"""{"body":"","bodyState":"{{wireState}}","reportedBodyByteLength":{{length}}}""";
        var message = JsonSerializer.Deserialize<MT4MailBox>(json);

        Assert.NotNull(message);
        Assert.Equal("", message.Body);
        Assert.Equal(state, message.BodyState);
        Assert.Equal(length, message.ReportedBodyByteLength);
        Assert.Contains($"\"bodyState\":\"{wireState}\"", JsonSerializer.Serialize(message));
    }
}
