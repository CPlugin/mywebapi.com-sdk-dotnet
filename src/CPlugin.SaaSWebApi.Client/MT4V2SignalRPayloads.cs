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

    /// <summary>State of the order as sent: the number, or the name read as its number (see <see cref="TradeRecordState"/>).</summary>
    [JsonConverter(typeof(TolerantInt32Converter<TradeRecordState>))]
    public int             State       { get; init; }

    /// <summary><see cref="State"/> as an enum; a value the SDK does not know stays as its raw number.</summary>
    [JsonIgnore] public TradeRecordState RecordState => (TradeRecordState)State;

    /// <summary>Why the order was created, as sent: the number, or the name read as its number (see <see cref="TradeRecordReason"/>).</summary>
    [JsonConverter(typeof(TolerantInt32Converter<TradeRecordReason>))]
    public int             Reason      { get; init; }

    /// <summary><see cref="Reason"/> as an enum; a value the SDK does not know stays as its raw number.</summary>
    [JsonIgnore] public TradeRecordReason ReasonKind => (TradeRecordReason)Reason;

    /// <summary>How a pending order was activated, as sent: the number, or the name read as its number (see <see cref="ActivationType"/>).</summary>
    [JsonConverter(typeof(TolerantInt32Converter<ActivationType>))]
    public int             ActivationType { get; init; }

    /// <summary><see cref="ActivationType"/> as an enum; a value the SDK does not know stays as its raw number.</summary>
    [JsonIgnore] public ActivationType Activation => (ActivationType)ActivationType;

    /// <summary>Magic number assigned by the expert advisor; 0 when none is set.</summary>
    public int             Magic       { get; init; }
    /// <summary>Margin rate applied to the order.</summary>
    public double          MarginRate  { get; init; }
    /// <summary>Price precision of the instrument at the time of the event.</summary>
    public int             Digits      { get; init; }
    /// <summary>Expiration time of a pending order; null when the order does not expire.</summary>
    public DateTime?       Expiration  { get; init; }
    /// <summary>When the trade server last changed the record.</summary>
    public DateTime        TimeStamp   { get; init; }
    /// <summary>Agent commission charged.</summary>
    public double          CommissionAgent { get; init; }
    /// <summary>Volume executed at the gateway, in the server's units.</summary>
    public int             GatewayVolume { get; init; }
    /// <summary>Volume executed at the gateway, in lots.</summary>
    public decimal         GatewayVolumeLots { get; init; }
    /// <summary>Order number assigned by the gateway.</summary>
    public int             GatewayOrder { get; init; }
    /// <summary>Open price assigned by the gateway.</summary>
    public short           GatewayOpenPrice { get; init; }
    /// <summary>Close price assigned by the gateway.</summary>
    public short           GatewayClosePrice { get; init; }
    /// <summary>Currency conversion rates recorded with the order.</summary>
    public double[]?       ConvRates   { get; init; }
    /// <summary>Reserved conversion bytes recorded with the order, as the wire's base64 decoded to bytes.</summary>
    public byte[]?         ConvReserv  { get; init; }
    /// <summary>API data blocks recorded with the order.</summary>
    public int[]?          ApiData     { get; init; }
}

[JsonConverter(typeof(TolerantEnumConverter<UserUpdateKind>))]
public enum UserUpdateKind { Added, Updated, Deleted }

/// <summary>Full trading-account record as the trade server reports it, credentials included. Byte fields
/// arrive as base64 on the wire and are read as bytes.</summary>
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

    /// <summary>Raw enable-flags bitfield of the account.</summary>
    public int            EnableFlags { get; init; }
    /// <summary>Raw password-change flag of the account record: 0 disallows, any other value allows; the
    /// trade server also reports values above 1, which are kept as sent.</summary>
    public int            EnableChangePassword { get; init; }
    /// <summary>Raw one-time-password flag of the account record: 0 disabled, any other value enabled; the
    /// trade server also reports values above 1, which are kept as sent.</summary>
    public int            EnableOtp { get; init; }
    /// <summary>Reserved enable-flag words of the account record.</summary>
    public int[]?         EnableReserved { get; init; }
    /// <summary>When the account record was last changed.</summary>
    public DateTime       TimeStamp { get; init; }
    /// <summary>City of residence of the account holder.</summary>
    public string         City     { get; init; } = string.Empty;
    /// <summary>State or region of residence of the account holder.</summary>
    public string         State    { get; init; } = string.Empty;
    /// <summary>Postal code of the account holder.</summary>
    public string         ZipCode  { get; init; } = string.Empty;
    /// <summary>Street address of the account holder.</summary>
    public string         Address  { get; init; } = string.Empty;
    /// <summary>Lead source recorded when the account was registered.</summary>
    public string         LeadSource { get; init; } = string.Empty;
    /// <summary>Additional identifier of the account holder.</summary>
    public string         Id       { get; init; } = string.Empty;
    /// <summary>Free-form account status carried by the server.</summary>
    public string         Status   { get; init; } = string.Empty;
    /// <summary>Login of the agent account; 0 when the account is not an agent's client.</summary>
    public int            AgentAccount { get; init; }
    /// <summary>Last known IPv4 address of the account as the server stores it, in integer form.</summary>
    public int            LastIp   { get; init; }
    /// <summary>Account balance at the end of the previous month.</summary>
    public double         PrevMonthBalance { get; init; }
    /// <summary>Account balance at the end of the previous day.</summary>
    public double         PrevBalance { get; init; }
    /// <summary>Annual interest rate applied to the account balance.</summary>
    public double         InterestRate { get; init; }
    /// <summary>Taxes charged to the account.</summary>
    public double         Taxes    { get; init; }
    /// <summary>Account equity at the end of the previous month.</summary>
    public double         PrevMonthEquity { get; init; }
    /// <summary>Account equity at the end of the previous day.</summary>
    public double         PrevEquity { get; init; }
    /// <summary>Reserved block of the account record: the platform's two 64-bit values as sixteen raw bytes
    /// (base64 on the wire). The bits are not numbers and are published unchanged.</summary>
    public byte[]?        Reserved2 { get; init; }
    /// <summary>Raw report-delivery flag of the account record: 0 off, any other value on; the trade server
    /// also reports values above 1, which are kept as sent.</summary>
    public int            SendReports { get; init; }
    /// <summary>Colour assigned to the account in the manager terminal.</summary>
    public int            UserColor { get; init; }
    /// <summary>Reserved bytes of the account record.</summary>
    public byte[]?        Unused   { get; init; }
    /// <summary>Account password: the platform's fixed 16-byte value.</summary>
    public byte[]?        Password { get; init; }
    /// <summary>Investor (read-only) password: the same fixed 16 bytes.</summary>
    public byte[]?        PasswordInvestor { get; init; }
    /// <summary>Phone password of the account.</summary>
    public string         PasswordPhone { get; init; } = string.Empty;
    /// <summary>One-time-password secret: the platform's fixed 32-byte key.</summary>
    public byte[]?        OtpSecret { get; init; }
    /// <summary>API data bytes of the account record.</summary>
    public byte[]?        ApiData  { get; init; }
    /// <summary>Secure reserved block of the account record.</summary>
    public string         SecureReserved { get; init; } = string.Empty;
    /// <summary>MetaQuotes ID of the terminal last associated with the account.</summary>
    public uint           Mqid     { get; init; }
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

    /// <summary>Data feed the quotes of the symbol come from.</summary>
    public string           Source           { get; init; } = string.Empty;
    /// <summary>Symbol type identifier as reported by the trade server.</summary>
    public int              Type             { get; init; }
    /// <summary>Background colour of the symbol in the terminal, as a BGR integer.</summary>
    public int              BackgroundColor  { get; init; }
    /// <summary>Tick counter of the symbol.</summary>
    public int              Count            { get; init; }
    /// <summary>Tick counter of the symbol as the data feed reports it.</summary>
    public int              CountOriginal    { get; init; }
    /// <summary>Whether quotes of the symbol arrive in real time; 0 when they are delayed.</summary>
    public int              Realtime         { get; init; }
    /// <summary>When quoting of the symbol starts.</summary>
    public DateTime         Starting         { get; init; }
    /// <summary>When quoting of the symbol expires.</summary>
    public DateTime         Expiration       { get; init; }

    /// <summary>How profit and margin are calculated, as sent: the number, or the name read as its number
    /// (see <see cref="CPlugin.SaaSWebApi.Client.ProfitCalculationMode"/>).</summary>
    [JsonConverter(typeof(TolerantInt32Converter<CPlugin.SaaSWebApi.Client.ProfitCalculationMode>))]
    public int              ProfitCalculationMode { get; init; }

    /// <summary><see cref="ProfitCalculationMode"/> as an enum; a value the SDK does not know stays as its raw number.</summary>
    [JsonIgnore] public CPlugin.SaaSWebApi.Client.ProfitCalculationMode ProfitCalculation =>
        (CPlugin.SaaSWebApi.Client.ProfitCalculationMode)ProfitCalculationMode;

    /// <summary>Reserved profit-calculation word of the symbol record.</summary>
    public int              ProfitReserved   { get; init; }
    /// <summary>Tick filter type of the symbol.</summary>
    public int              Filter           { get; init; }
    /// <summary>Tick filter counter of the symbol.</summary>
    public int              FilterCounter    { get; init; }
    /// <summary>Tick filter price-change limit.</summary>
    public double           FilterLimit      { get; init; }
    /// <summary>Tick filter smoothing factor.</summary>
    public int              FilterSmoothing  { get; init; }
    /// <summary>Reserved tick-filter value of the symbol record.</summary>
    public float            FilterReserved   { get; init; }
    /// <summary>Whether the trade server logs events of the symbol.</summary>
    public int              Logging          { get; init; }
    /// <summary>Spread balance in points.</summary>
    public int              SpreadBalance    { get; init; }

    /// <summary>Order execution mode, as sent: the number, or the name read as its number
    /// (see <see cref="CPlugin.SaaSWebApi.Client.SymbolExecMode"/>).</summary>
    [JsonConverter(typeof(TolerantInt32Converter<CPlugin.SaaSWebApi.Client.SymbolExecMode>))]
    public int              SymbolExecMode   { get; init; }

    /// <summary><see cref="SymbolExecMode"/> as an enum; a value the SDK does not know stays as its raw number.</summary>
    [JsonIgnore] public CPlugin.SaaSWebApi.Client.SymbolExecMode SymbolExecution =>
        (CPlugin.SaaSWebApi.Client.SymbolExecMode)SymbolExecMode;

    /// <summary>0 = swaps disabled, non-zero = enabled.</summary>
    public int              SwapEnable       { get; init; }

    /// <summary>How swaps are charged, as sent: the number, or the name read as its number
    /// (see <see cref="CPlugin.SaaSWebApi.Client.SwapType"/>).</summary>
    [JsonConverter(typeof(TolerantInt32Converter<CPlugin.SaaSWebApi.Client.SwapType>))]
    public int              SwapType         { get; init; }

    /// <summary><see cref="SwapType"/> as an enum; a value the SDK does not know stays as its raw number.</summary>
    [JsonIgnore] public CPlugin.SaaSWebApi.Client.SwapType Swap =>
        (CPlugin.SaaSWebApi.Client.SwapType)SwapType;

    /// <summary>Swap value for long positions.</summary>
    public double           SwapLong         { get; init; }
    /// <summary>Swap value for short positions.</summary>
    public double           SwapShort        { get; init; }
    /// <summary>Weekday (1-7) the triple swap is charged on.</summary>
    public int              SwapRollover3Days { get; init; }

    /// <summary>How good-till-cancelled orders are handled, as sent: the number, or the name read as its number
    /// (see <see cref="GTCMode"/>).</summary>
    [JsonConverter(typeof(TolerantInt32Converter<GTCMode>))]
    public int              GtcMode          { get; init; }

    /// <summary><see cref="GtcMode"/> as an enum; a value the SDK does not know stays as its raw number.</summary>
    [JsonIgnore] public GTCMode Gtc => (GTCMode)GtcMode;

    /// <summary>How margin is calculated, as sent: the number, or the name read as its number
    /// (see <see cref="CPlugin.SaaSWebApi.Client.MarginCalculationMode"/>).</summary>
    [JsonConverter(typeof(TolerantInt32Converter<CPlugin.SaaSWebApi.Client.MarginCalculationMode>))]
    public int              MarginCalculationMode { get; init; }

    /// <summary><see cref="MarginCalculationMode"/> as an enum; a value the SDK does not know stays as its raw number.</summary>
    [JsonIgnore] public CPlugin.SaaSWebApi.Client.MarginCalculationMode MarginCalculation =>
        (CPlugin.SaaSWebApi.Client.MarginCalculationMode)MarginCalculationMode;

    /// <summary>Hedged margin per lot.</summary>
    public double           MarginHedged     { get; init; }
    /// <summary>Divider applied when calculating margin.</summary>
    public double           MarginDivider    { get; init; }
    /// <summary>Percentage charged as commission on the symbol.</summary>
    public double           Percentage       { get; init; }
    /// <summary>Size of one point in price units.</summary>
    public double           Point            { get; init; }
    /// <summary>Price multiplier applied to the symbol's quotes.</summary>
    public double           Multiply         { get; init; }
    /// <summary>Value of one tick on the bid side.</summary>
    public double           BidTickValue     { get; init; }
    /// <summary>Value of one tick on the ask side.</summary>
    public double           AskTickValue     { get; init; }
    /// <summary>0 = long and short positions allowed, non-zero = long only.</summary>
    public int              LongOnly         { get; init; }
    /// <summary>Maximum volume of one instant-execution request; 0 = unlimited.</summary>
    public int              InstantMaxVolume { get; init; }
    /// <summary>Currency margin is calculated in, when it differs from the deposit currency.</summary>
    public string           MarginCurrency   { get; init; } = string.Empty;
    /// <summary>Strong hedged margin per lot.</summary>
    public int              MarginHedgedStrong { get; init; }
    /// <summary>Value date of the instrument.</summary>
    public DateTime         ValueDate        { get; init; }
    /// <summary>Quotes delay in seconds; 0 = real time.</summary>
    public int              QuotesDelay      { get; init; }
    /// <summary>0 = standard swap charging, non-zero = use the open price.</summary>
    public int              SwapOpenPrice    { get; init; }
    /// <summary>0 = swap, non-zero = variation margin.</summary>
    public int              SwapVariationMargin { get; init; }
    /// <summary>Quote and trade sessions of the symbol, one entry per weekday, Sunday first.</summary>
    public IReadOnlyList<MT4SymbolDaySessionsPayload>? Sessions { get; init; }
    /// <summary>Reserved words of the symbol record.</summary>
    public int[]?           Unused           { get; init; }
    /// <summary>Reserved words of the symbol record used by external systems.</summary>
    public int[]?           ExternalUnused   { get; init; }
}

/// <summary>Quote and trade sessions of a symbol for one weekday.</summary>
public sealed record MT4SymbolDaySessionsPayload
{
    /// <summary>Weekday: 0 = Sunday, 1 = Monday, …, 6 = Saturday.</summary>
    public int              DayOfWeek      { get; init; }
    /// <summary>Whether quote sessions roll over midnight.</summary>
    public int              QuoteOvernight { get; init; }
    /// <summary>Whether trade sessions roll over midnight.</summary>
    public int              TradeOvernight { get; init; }
    /// <summary>Reserved words of the weekday record.</summary>
    public int[]?           Reserved       { get; init; }
    /// <summary>Quote (price) session windows of the day, in the server's positional order; unused slots
    /// are present as zeroed windows.</summary>
    public IReadOnlyList<MT4SymbolSessionPayload>? Quote { get; init; }
    /// <summary>Trade (order acceptance) session windows of the day, in the server's positional order;
    /// unused slots are present as zeroed windows.</summary>
    public IReadOnlyList<MT4SymbolSessionPayload>? Trade { get; init; }
}

/// <summary>One open/close window of a symbol's quoting or trading session.</summary>
public sealed record MT4SymbolSessionPayload
{
    /// <summary>Session opens at this hour (0-23).</summary>
    public int OpenHour    { get; init; }
    /// <summary>Session opens at this minute (0-59).</summary>
    public int OpenMinute  { get; init; }
    /// <summary>Session closes at this hour (0-23).</summary>
    public int CloseHour   { get; init; }
    /// <summary>Session closes at this minute (0-59).</summary>
    public int CloseMinute { get; init; }
    /// <summary>Alignment block the platform carries with the window, returned exactly as stored: 7 elements
    /// on a server that sends them. Null from a server that predates the field.</summary>
    public short[]? Align  { get; init; }
}

/// <summary>Trade command of an MT4 trade record (<see cref="TradeUpdatePayload.Cmd"/>).</summary>
public enum TradeCommand { Buy, Sell, BuyLimit, SellLimit, BuyStop, SellStop, Balance, Credit }

/// <summary>Trade permission of an MT4 symbol (<see cref="SymbolUpdatePayload.TradeMode"/>).</summary>
public enum TradeMode { No, Close, Full }

/// <summary>How the margin level is measured (<see cref="MarginCallPayload.ControllingType"/>).</summary>
public enum MarginControllingType { Percent, Currency }

/// <summary>Margin level state (<see cref="MarginCallPayload.LevelType"/>).</summary>
public enum MarginLevelType { Ok, MarginCall, StopOut }

/// <summary>State of an order on the trade server (<see cref="TradeUpdatePayload.State"/>).</summary>
public enum TradeRecordState { OpenNormal, OpenRemand, OpenRestored, ClosedNormal, ClosedPart, ClosedBy, Deleted }

/// <summary>Why an order was created (<see cref="TradeUpdatePayload.Reason"/>).</summary>
public enum TradeRecordReason : byte { Client, Expert, Dealer, Signal, Gateway, Mobile, Web, API }

/// <summary>How a pending order was activated (<see cref="TradeUpdatePayload.ActivationType"/>); the
/// rollback values are negative.</summary>
public enum ActivationType
{
    None,
    SL,
    TP,
    Pending,
    Stopout,
    SLRollback = -1,
    TPRollback = -2,
    PendingRollback = -3,
    StopOutRollback = -4,
}

/// <summary>Profit and margin calculation mode of an MT4 symbol (<see cref="SymbolUpdatePayload.ProfitCalculationMode"/>).</summary>
public enum ProfitCalculationMode { Forex, CFD }

/// <summary>Order execution mode of an MT4 symbol (<see cref="SymbolUpdatePayload.SymbolExecMode"/>).</summary>
public enum SymbolExecMode { Request, Instant }

/// <summary>How swaps are charged on an MT4 symbol (<see cref="SymbolUpdatePayload.SwapType"/>).</summary>
public enum SwapType { Points, Dollars, Interest }

/// <summary>How good-till-cancelled orders are handled by an MT4 symbol (<see cref="SymbolUpdatePayload.GtcMode"/>).</summary>
public enum GTCMode { Daily, GTC }

/// <summary>Margin calculation mode of an MT4 symbol (<see cref="SymbolUpdatePayload.MarginCalculationMode"/>).</summary>
public enum MarginCalculationMode { Forex, CFD, Futures, CFDIndex }
