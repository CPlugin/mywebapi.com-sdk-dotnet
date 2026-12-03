using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace CPlugin.SaaSWebApi.Client;

// * SignalR payload records — mirror the server contract at
// *   WebAPI/Hubs/MT4/v2/MT4V2Payloads.cs exactly. Records with init-only setters,
// *   so SignalR's default JSON deserialiser (Newtonsoft on the server, STJ on
// *   the client) populates them correctly without ceremony.

/// <summary>Pump connection up/down notification — emitted once per status change,
/// plus once on connect.</summary>
public sealed record ConnectionStatusPayload(bool Connected);

/// <summary>Single tick update.</summary>
public sealed record TickPayload
{
    public string  Symbol   { get; init; } = string.Empty;
    public double  Bid      { get; init; }
    public double  Ask      { get; init; }
    public DateTime? LastTime { get; init; }
}

/// <summary>Batch of ticks of one symbol, pushed by <c>OnTicksBatch</c> instead of one
/// <c>OnTick</c> message per tick. The list is ordered oldest first and is never empty.</summary>
/// <param name="Symbol">Instrument name the batch belongs to — the symbol given to
/// <c>SubscribeToTicksBatch</c>.</param>
/// <param name="Ticks">Ticks accumulated since the previous batch, oldest first.</param>
public sealed record TicksBatchPayload(string Symbol, IReadOnlyList<TickPayload> Ticks);

/// <summary>Ticks of every symbol collected over 200 ms, pushed by <c>OnTicks</c>.</summary>
/// <param name="Ticks">Ticks of the window, in arrival order.</param>
public sealed record TicksPayload(IReadOnlyList<TickPayload> Ticks);

/// <summary>A bid and an ask price.</summary>
public sealed record BidAskPayload(double Bid, double Ask);

/// <summary>Candle of one symbol over one period, pushed inside <c>OnTicksOHLC</c>: each of the four
/// prices is a bid and an ask pair.</summary>
public sealed record OhlcPayload(
    string        Symbol,
    BidAskPayload Open,
    BidAskPayload Maximum,
    BidAskPayload Minimum,
    BidAskPayload Close,
    DateTime?     LastTime,
    int           Volume);

/// <summary>Candles of one period, one per symbol that ticked, pushed by <c>OnTicksOHLC</c>.</summary>
public sealed record TicksOhlcPayload(IReadOnlyList<OhlcPayload> Ticks);

/// <summary>Margin-level snapshots of the accounts, pushed by <c>OnMarginUpdate</c>.</summary>
public sealed record MarginUpdatesPayload(IReadOnlyList<MarginCallPayload> Margins);

/// <summary>What happened to an account's online state (<see cref="OnlineUpdatePayload.Type"/>).
/// <c>Add</c>: the account went online; <c>Delete</c>: it went offline.</summary>
[JsonConverter(typeof(TolerantEnumConverter<OnlineTransactionType>))]
public enum OnlineTransactionType { Add, Delete, Update, ChangeGrp }

/// <summary>An account went online or offline, pushed by <c>OnOnlineUpdate</c>.</summary>
public sealed record OnlineUpdatePayload(OnlineTransactionType Type, int Login);

/// <summary>Margin call snapshot for one account.</summary>
public sealed record MarginCallPayload
{
    public int     Login            { get; init; }
    public string? Group            { get; init; }
    public int     Leverage         { get; init; }
    public int     Updated          { get; init; }
    public double  Balance          { get; init; }
    public double  Equity           { get; init; }
    public decimal VolumeLots       { get; init; }
    public double  Margin           { get; init; }
    public double  Free             { get; init; }
    public double  Level            { get; init; }
    /// <summary>Controlling type as sent: the number, or the name read as its number (see <see cref="MarginControllingType"/>).
    /// An unknown number is kept; an unknown name reads as -1.</summary>
    [JsonConverter(typeof(TolerantInt32Converter<MarginControllingType>))]
    public int     ControllingType  { get; init; }

    /// <summary>Level type as sent: the number, or the name read as its number (see <see cref="MarginLevelType"/>).
    /// An unknown number is kept; an unknown name reads as -1.</summary>
    [JsonConverter(typeof(TolerantInt32Converter<MarginLevelType>))]
    public int     LevelType        { get; init; }

    /// <summary><see cref="ControllingType"/> as an enum; a value the SDK does not know stays as its raw number.</summary>
    [JsonIgnore] public MarginControllingType Controlling => (MarginControllingType)ControllingType;

    /// <summary><see cref="LevelType"/> as an enum; a value the SDK does not know stays as its raw number.</summary>
    [JsonIgnore] public MarginLevelType MarginLevel => (MarginLevelType)LevelType;
}

/// <summary>Lifecycle marker for a trade record event.</summary>
[JsonConverter(typeof(TolerantEnumConverter<TradeUpdateKind>))]
public enum TradeUpdateKind { Added, Updated, Deleted }

/// <summary>Order/trade record state transition.</summary>
public sealed record TradeUpdatePayload
{
    public TradeUpdateKind Kind        { get; init; }
    public int             Order       { get; init; }
    public int             Login       { get; init; }
    public string          Symbol      { get; init; } = string.Empty;
    /// <summary>Trade command as sent: the number, or the name read as its number (see <see cref="TradeCommand"/>).
    /// An unknown number is kept; an unknown name reads as -1.</summary>
    [JsonConverter(typeof(TolerantInt32Converter<TradeCommand>))]
    public int             Cmd         { get; init; }

    /// <summary><see cref="Cmd"/> as an enum; a value the SDK does not know stays as its raw number.</summary>
    [JsonIgnore] public TradeCommand Command => (TradeCommand)Cmd;
    public decimal         VolumeLots  { get; init; }
    public double          OpenPrice   { get; init; }
    public DateTime        OpenTime    { get; init; }
    public double          Sl          { get; init; }
    public double          Tp          { get; init; }
    public double          ClosePrice  { get; init; }
    public DateTime        CloseTime   { get; init; }
    public double          Commission  { get; init; }
    public double          Storage     { get; init; }
    public double          Profit      { get; init; }
    public double          Taxes       { get; init; }
    public string          Comment     { get; init; } = string.Empty;
}

[JsonConverter(typeof(TolerantEnumConverter<UserUpdateKind>))]
public enum UserUpdateKind { Added, Updated, Deleted }

/// <summary>Trading account state transition. Slim by design — password / OTP /
/// MQID / reserved blobs are deliberately NOT surfaced.</summary>
public sealed record UserUpdatePayload
{
    public UserUpdateKind Kind     { get; init; }
    public int            Login    { get; init; }
    public string         Group    { get; init; } = string.Empty;
    public string         Name     { get; init; } = string.Empty;
    public string         Country  { get; init; } = string.Empty;
    public int            Leverage { get; init; }
    public double         Balance  { get; init; }
    public double         Credit   { get; init; }
    public bool           Enabled  { get; init; }
    public bool           ReadOnly { get; init; }
    public DateTime       RegDate  { get; init; }
    public DateTime       LastDate { get; init; }
    public string         Email    { get; init; } = string.Empty;
    public string         Phone    { get; init; } = string.Empty;
    public string         Comment  { get; init; } = string.Empty;
}

[JsonConverter(typeof(TolerantEnumConverter<SymbolUpdateKind>))]
public enum SymbolUpdateKind { Added, Updated, Deleted }

/// <summary>Symbol configuration state transition.</summary>
public sealed record SymbolUpdatePayload
{
    public SymbolUpdateKind Kind             { get; init; }
    public string           Symbol           { get; init; } = string.Empty;
    public string           Description      { get; init; } = string.Empty;
    public string           Currency         { get; init; } = string.Empty;
    public int              Digits           { get; init; }
    /// <summary>Trade mode as sent: the number, or the name read as its number (see <see cref="Client.TradeMode"/>).
    /// An unknown number is kept; an unknown name reads as -1.</summary>
    [JsonConverter(typeof(TolerantInt32Converter<CPlugin.SaaSWebApi.Client.TradeMode>))]
    public int              TradeMode        { get; init; }

    /// <summary><see cref="TradeMode"/> as an enum; a value the SDK does not know stays as its raw number.</summary>
    [JsonIgnore] public CPlugin.SaaSWebApi.Client.TradeMode Mode => (CPlugin.SaaSWebApi.Client.TradeMode)TradeMode;
    public int              Spread           { get; init; }
    public int              StopsLevel       { get; init; }
    public int              FreezeLevel      { get; init; }
    public double           ContractSize     { get; init; }
    public double           TickValue        { get; init; }
    public double           TickSize         { get; init; }
    public double           MarginInitial    { get; init; }
    public double           MarginMaintenance { get; init; }
}

/// <summary>Trade command of an MT4 trade record (<see cref="TradeUpdatePayload.Cmd"/>).</summary>
public enum TradeCommand { Buy, Sell, BuyLimit, SellLimit, BuyStop, SellStop, Balance, Credit }

/// <summary>Trade permission of an MT4 symbol (<see cref="SymbolUpdatePayload.TradeMode"/>).</summary>
public enum TradeMode { No, Close, Full }

/// <summary>How the margin level is measured (<see cref="MarginCallPayload.ControllingType"/>).</summary>
public enum MarginControllingType { Percent, Currency }

/// <summary>Margin level state (<see cref="MarginCallPayload.LevelType"/>).</summary>
public enum MarginLevelType { Ok, MarginCall, StopOut }
