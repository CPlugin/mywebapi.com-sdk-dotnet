using System;
using System.Text.Json;
using CPlugin.SaaSWebApi.Client;
using Xunit;

namespace CPlugin.SaaSWebApi.Client.Tests;

// * The v2 hubs send enums by name; older servers sent numbers. Every field reads both (any case),
//   and an unknown value never throws.
public class HubEnumNameTests
{
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private static T Read<T>(string json) => JsonSerializer.Deserialize<T>(json, Web)!;

    [Theory]
    [InlineData("1", TradeUpdateKind.Updated)]
    [InlineData("\"Updated\"", TradeUpdateKind.Updated)]
    [InlineData("\"updated\"", TradeUpdateKind.Updated)]
    [InlineData("\"DELETED\"", TradeUpdateKind.Deleted)]
    [InlineData("9", (TradeUpdateKind)9)]
    [InlineData("\"Weird\"", (TradeUpdateKind)(-1))]
    public void TradeKind(string raw, TradeUpdateKind expected) =>
        Assert.Equal(expected, Read<TradeUpdatePayload>($"{{\"kind\":{raw}}}").Kind);

    [Theory]
    [InlineData("2", UserUpdateKind.Deleted)]
    [InlineData("\"Deleted\"", UserUpdateKind.Deleted)]
    [InlineData("\"added\"", UserUpdateKind.Added)]
    [InlineData("7", (UserUpdateKind)7)]
    [InlineData("\"nope\"", (UserUpdateKind)(-1))]
    public void UserKind(string raw, UserUpdateKind expected) =>
        Assert.Equal(expected, Read<UserUpdatePayload>($"{{\"kind\":{raw}}}").Kind);

    [Theory]
    [InlineData("0", SymbolUpdateKind.Added)]
    [InlineData("\"Updated\"", SymbolUpdateKind.Updated)]
    [InlineData("\"deleted\"", SymbolUpdateKind.Deleted)]
    [InlineData("5", (SymbolUpdateKind)5)]
    [InlineData("\"nope\"", (SymbolUpdateKind)(-1))]
    public void SymbolKind(string raw, SymbolUpdateKind expected) =>
        Assert.Equal(expected, Read<SymbolUpdatePayload>($"{{\"kind\":{raw}}}").Kind);

    [Theory]
    [InlineData("4", 4, TradeCommand.BuyStop)]
    [InlineData("\"BuyStop\"", 4, TradeCommand.BuyStop)]
    [InlineData("\"sellLimit\"", 3, TradeCommand.SellLimit)]
    [InlineData("77", 77, (TradeCommand)77)]
    [InlineData("\"Mystery\"", -1, (TradeCommand)(-1))]
    public void Cmd(string raw, int number, TradeCommand typed)
    {
        var p = Read<TradeUpdatePayload>($"{{\"cmd\":{raw}}}");
        Assert.Equal(number, p.Cmd);
        Assert.Equal(typed, p.Command);
    }

    [Theory]
    [InlineData("2", 2, TradeMode.Full)]
    [InlineData("\"Full\"", 2, TradeMode.Full)]
    [InlineData("\"close\"", 1, TradeMode.Close)]
    [InlineData("42", 42, (TradeMode)42)]
    [InlineData("\"Mystery\"", -1, (TradeMode)(-1))]
    public void TradeModeField(string raw, int number, TradeMode typed)
    {
        var p = Read<SymbolUpdatePayload>($"{{\"tradeMode\":{raw}}}");
        Assert.Equal(number, p.TradeMode);
        Assert.Equal(typed, p.Mode);
    }

    [Theory]
    [InlineData("1", 1, MarginControllingType.Currency)]
    [InlineData("\"Currency\"", 1, MarginControllingType.Currency)]
    [InlineData("\"percent\"", 0, MarginControllingType.Percent)]
    [InlineData("8", 8, (MarginControllingType)8)]
    [InlineData("\"Mystery\"", -1, (MarginControllingType)(-1))]
    public void ControllingType(string raw, int number, MarginControllingType typed)
    {
        var p = Read<MarginCallPayload>($"{{\"controllingType\":{raw}}}");
        Assert.Equal(number, p.ControllingType);
        Assert.Equal(typed, p.Controlling);
    }

    [Theory]
    [InlineData("2", 2, MarginLevelType.StopOut)]
    [InlineData("\"StopOut\"", 2, MarginLevelType.StopOut)]
    [InlineData("\"marginCall\"", 1, MarginLevelType.MarginCall)]
    [InlineData("8", 8, (MarginLevelType)8)]
    [InlineData("\"Mystery\"", -1, (MarginLevelType)(-1))]
    public void LevelType(string raw, int number, MarginLevelType typed)
    {
        var p = Read<MarginCallPayload>($"{{\"levelType\":{raw}}}");
        Assert.Equal(number, p.LevelType);
        Assert.Equal(typed, p.MarginLevel);
    }

    [Theory]
    [InlineData("1", MT5UserUpdateKind.Updated)]
    [InlineData("\"Restored\"", MT5UserUpdateKind.Restored)]
    [InlineData("\"archived\"", MT5UserUpdateKind.Archived)]
    [InlineData("12", (MT5UserUpdateKind)12)]
    [InlineData("\"nope\"", (MT5UserUpdateKind)(-1))]
    public void MT5UserKind(string raw, MT5UserUpdateKind expected) =>
        Assert.Equal(expected, Read<MT5UserUpdatePayload>($"{{\"kind\":{raw}}}").Kind);

    [Theory]
    [InlineData("1", "Updated")]
    [InlineData("\"Updated\"", "Updated")]
    [InlineData("\"updated\"", "Updated")]
    [InlineData("\"nope\"", "-1")]
    public void MT5OtherKinds(string raw, string expected)
    {
        var want = expected == "-1" ? -1 : (int)Enum.Parse<MT5DealUpdateKind>(expected);
        Assert.Equal(want, (int)Read<MT5DealUpdatePayload>($"{{\"kind\":{raw}}}").Kind);
        Assert.Equal(want, (int)Read<MT5OrderUpdatePayload>($"{{\"kind\":{raw}}}").Kind);
        Assert.Equal(want, (int)Read<MT5PositionUpdatePayload>($"{{\"kind\":{raw}}}").Kind);
        Assert.Equal(want, (int)Read<MT5SymbolUpdatePayload>($"{{\"kind\":{raw}}}").Kind);
    }

    [Fact]
    public void Null_reads_as_zero_and_never_throws()
    {
        Assert.Equal(0, Read<TradeUpdatePayload>("{\"cmd\":null,\"kind\":null}").Cmd);
    }

    [Theory]
    [InlineData("\"Delete\"", OnlineTransactionType.Delete)]
    [InlineData("\"add\"", OnlineTransactionType.Add)]
    [InlineData("3", OnlineTransactionType.ChangeGrp)]
    [InlineData("\"nope\"", (OnlineTransactionType)(-1))]
    public void OnlineUpdateType(string raw, OnlineTransactionType expected)
    {
        var p = Read<OnlineUpdatePayload>($"{{\"type\":{raw},\"login\":42}}");
        Assert.Equal(expected, p.Type);
        Assert.Equal(42, p.Login);
    }

    [Fact]
    public void Ohlc_and_margin_batches_read_as_the_server_sends_them()
    {
        var ohlc = Read<TicksOhlcPayload>(
            """{"ticks":[{"symbol":"EURUSD","open":{"bid":1.1,"ask":1.2},"maximum":{"bid":1.3,"ask":1.4},"minimum":{"bid":1.0,"ask":1.1},"close":{"bid":1.2,"ask":1.3},"lastTime":"2026-12-02T10:00:00","volume":7}]}""");
        var c = Assert.Single(ohlc.Ticks);
        Assert.Equal("EURUSD", c.Symbol);
        Assert.Equal(1.4, c.Maximum.Ask);
        Assert.Equal(7, c.Volume);

        var margins = Read<MarginUpdatesPayload>(
            """{"margins":[{"login":5,"controllingType":"Percent","levelType":"StopOut","equity":10.5}]}""");
        var m = Assert.Single(margins.Margins);
        Assert.Equal(MarginLevelType.StopOut, m.MarginLevel);

        var ticks = Read<TicksPayload>("""{"ticks":[{"symbol":"GBPUSD","bid":1.5,"ask":1.6}]}""");
        Assert.Equal("GBPUSD", Assert.Single(ticks.Ticks).Symbol);
    }
}
