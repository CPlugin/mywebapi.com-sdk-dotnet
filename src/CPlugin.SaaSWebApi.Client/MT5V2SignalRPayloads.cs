using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace CPlugin.SaaSWebApi.Client;

// * Names and shapes mirror `WebAPI/Hubs/MT5/v2/MT5V2Payloads.cs` exactly
//   (same contract the TypeScript SDK's signalr.mt5.ts binds to).

/// <summary>Pushed by the hub right after the handshake and whenever the
/// platform connection state changes.</summary>
public sealed record MT5ConnectionStatusPayload(bool Connected);

/// <summary>Margin-call event for one account on the bound trade platform.</summary>
public sealed record MT5MarginCallPayload(ulong Login, string Type, string Direction);

/// <summary>Market tick of one symbol on the bound trade platform, pushed by <c>OnTick</c>
/// and by the <c>StreamTicks</c> stream.</summary>
/// <param name="Symbol">Instrument name as reported by the trade server.</param>
/// <param name="Bid">Best bid price of the tick.</param>
/// <param name="Ask">Best ask price of the tick.</param>
/// <param name="Last">Price of the last committed transaction; zero when the price feed carries none.</param>
/// <param name="LastTime">Tick time in the trade server's time zone.</param>
/// <param name="VolumeExt">Tick volume with extended precision, as supplied by the data provider.</param>
/// <param name="Flags">Names of the set tick flags, for example <c>Bid, Ask</c>.</param>
public sealed record MT5TickPayload(
    string    Symbol,
    double    Bid,
    double    Ask,
    double    Last,
    DateTime? LastTime,
    ulong     VolumeExt,
    string    Flags)
{
    /// <summary>Reserved words of the tick record, exactly as the trade server reported them: 26 elements
    /// on a server that sends them. Null from a server that predates the field.</summary>
    public uint[]? Reserved { get; init; }
}

/// <summary>Batch of ticks of one symbol, pushed by <c>OnTicksBatch</c> instead of one
/// <c>OnTick</c> message per tick. The list is ordered oldest first and is never empty.</summary>
/// <param name="Symbol">Instrument name the batch belongs to — the symbol given to
/// <c>SubscribeToTicksBatch</c>.</param>
/// <param name="Ticks">Ticks accumulated since the previous batch, oldest first.</param>
public sealed record MT5TicksBatchPayload(string Symbol, IReadOnlyList<MT5TickPayload> Ticks);

// * --- Record feeds (users, deals, orders, positions, symbols) --------------------------
// *   Field names and types follow MT5V2Payloads.cs of the server exactly; the hub serialises with
// *   camelCase names and numeric enum values, which the client reads back (the enums below also
// *   accept their names). A field the trade server did not report is null.

/// <summary>What happened to an account record.</summary>
[JsonConverter(typeof(TolerantEnumConverter<MT5UserUpdateKind>))]
public enum MT5UserUpdateKind { Added, Updated, Deleted, Archived, Restored }

/// <summary>What happened to a deal record.</summary>
[JsonConverter(typeof(TolerantEnumConverter<MT5DealUpdateKind>))]
public enum MT5DealUpdateKind { Added, Updated, Deleted }

/// <summary>What happened to an order record.</summary>
[JsonConverter(typeof(TolerantEnumConverter<MT5OrderUpdateKind>))]
public enum MT5OrderUpdateKind { Added, Updated, Deleted }

/// <summary>What happened to a position record.</summary>
[JsonConverter(typeof(TolerantEnumConverter<MT5PositionUpdateKind>))]
public enum MT5PositionUpdateKind { Added, Updated, Deleted }

/// <summary>What happened to a symbol configuration.</summary>
[JsonConverter(typeof(TolerantEnumConverter<MT5SymbolUpdateKind>))]
public enum MT5SymbolUpdateKind { Added, Updated, Deleted }

/// <summary>Pushed by <c>OnDealClean</c>, <c>OnOrderClean</c> and <c>OnPositionClean</c>: every cached
/// record of that kind for one account was dropped.</summary>
/// <param name="Login">The account whose cached records were dropped.</param>
public sealed record MT5CleanPayload(ulong Login);

/// <summary>Pushed by <c>OnOrderSync</c>, <c>OnPositionSync</c> and <c>OnSymbolSync</c>: the trade server
/// finished pushing the full snapshot. Carries no data.</summary>
public sealed record MT5SyncPayload();

/// <summary>One parameter of the trade server's per-application ApiData store.</summary>
/// <param name="AppId">Identifier of the application that owns the parameter (1-4095).</param>
/// <param name="Id">Identifier of the parameter inside the application (1-15).</param>
/// <param name="Bits">The stored 64 bits as exactly 16 lowercase hexadecimal digits, for example
/// <c>40934a456d5cfaad</c>. The platform keeps no type tag: the same bits are a signed integer, an
/// unsigned integer or a floating-point value depending on the owning application, so interpret them in
/// that application's convention. The value is carried as text because a JSON number cannot return every
/// 64-bit pattern to a JavaScript client unchanged.</param>
public sealed record MT5ApiDataEntry(ushort AppId, byte Id, string Bits);

/// <summary>One trading account the user holds in an external system, and the gateway that links it to the
/// platform.</summary>
/// <param name="GatewayId">Identifier of the gateway the platform talks to the external system through, as an
/// unsigned 64-bit decimal string, for example <c>18446744073709551615</c>. It is text because a JSON number
/// cannot carry every 64-bit value through a JavaScript client unchanged; parse it as <see cref="ulong"/> to
/// get the identifier back exactly.</param>
/// <param name="Account">The user's account number in that external system, exactly as the trade server stores
/// it. The platform limits it to 32 characters; it is an opaque identifier, not a login on this platform.</param>
public sealed record MT5ExternalAccount(string GatewayId, string Account);

/// <summary>Account record added, changed, deleted, archived or restored (<c>OnUser</c>). Slim by design: no passwords, one-time-password secrets or MQID are ever pushed. <c>Rights</c> holds the names of the set rights.</summary>
public sealed record MT5UserUpdatePayload(
    MT5UserUpdateKind Kind,
    ulong? Login,
    string Group,
    string? Name,
    string? FirstName,
    string? LastName,
    string? MiddleName,
    string? Company,
    string? Country,
    string? City,
    string? State,
    string? ZipCode,
    string? Address,
    string? Phone,
    string? Email,
    string? Status,
    string? Comment,
    string? Rights,
    uint Leverage,
    double? Balance,
    double? Credit,
    ulong? Agent,
    ulong? ClientId,
    uint? Language,
    DateTime? Registration,
    DateTime? LastAccess,
    DateTime? LastPassChange)
{
    /// <summary>Serial number of the client certificate bound to the account, when one is bound.</summary>
    public ulong?    CertSerialNumber       { get; init; }
    /// <summary>Account number in an external system (exchange, ECN) the server keeps for the account.</summary>
    public string?   Account                { get; init; }
    /// <summary>Additional identifier of the account holder.</summary>
    public string?   Id                     { get; init; }
    /// <summary>Colour assigned to the account in the manager terminal, as a BGR integer.</summary>
    public uint?     Color                  { get; init; }
    /// <summary>Annual interest rate applied to the account balance.</summary>
    public double?   InterestRate            { get; init; }
    /// <summary>Commission charged to the account for the current day.</summary>
    public double?   CommissionDaily        { get; init; }
    /// <summary>Commission charged to the account for the current month.</summary>
    public double?   CommissionMonthly      { get; init; }
    /// <summary>Agent commission accrued for the current day.</summary>
    public double?   CommissionAgentDaily   { get; init; }
    /// <summary>Agent commission accrued for the current month.</summary>
    public double?   CommissionAgentMonthly { get; init; }
    /// <summary>Account balance at the end of the previous day.</summary>
    public double?   BalancePrevDay         { get; init; }
    /// <summary>Account balance at the end of the previous month.</summary>
    public double?   BalancePrevMonth       { get; init; }
    /// <summary>Account equity at the end of the previous day.</summary>
    public double?   EquityPrevDay          { get; init; }
    /// <summary>Account equity at the end of the previous month.</summary>
    public double?   EquityPrevMonth        { get; init; }
    /// <summary>Last known IP address the account connected from.</summary>
    public string?   LastIp                 { get; init; }
    /// <summary>Marketing campaign the account came from, as the server records it.</summary>
    public string?   LeadCampaign           { get; init; }
    /// <summary>Lead source recorded when the account was registered.</summary>
    public string?   LeadSource             { get; init; }
    /// <summary>Phone password of the account.</summary>
    public string?   PhonePassword          { get; init; }
    /// <summary>One-time-password secret of the account.</summary>
    public string?   OtpSecret              { get; init; }
    /// <summary>MetaQuotes ID of the terminal last associated with the account.</summary>
    public string?   Mqid                   { get; init; }
    /// <summary>Parameters of the platform's per-application ApiData store; null when the record holds none.</summary>
    public IReadOnlyList<MT5ApiDataEntry>? ApiData { get; init; }
    /// <summary>Accounts the user holds in external trading systems, each with the gateway that links it to
    /// the platform; null when the record has none.</summary>
    public IReadOnlyList<MT5ExternalAccount>? ExternalAccounts { get; init; }
    /// <summary>Platform-assigned visitor identifier of the account, as an unsigned 64-bit decimal string,
    /// for example <c>18446744073709551615</c>; null from a server that predates the field. It is text
    /// because a JSON number cannot carry every 64-bit value through a JavaScript client unchanged; parse it
    /// as <see cref="ulong"/> to get the identifier back exactly.</summary>
    public string? VisitorID { get; init; }
    /// <summary>Maximum number of open orders for the account; zero means no per-account limit.</summary>
    public uint LimitOrders { get; init; }
    /// <summary>Maximum total value of open positions for the account; zero means no per-account limit.</summary>
    public double LimitPositionsValue { get; init; }
}

/// <summary>Deal record added, changed or deleted (<c>OnDeal</c>). <c>Action</c>, <c>Entry</c> and <c>Reason</c> are enumeration names.</summary>
public sealed record MT5DealUpdatePayload(
    MT5DealUpdateKind Kind,
    ulong Deal,
    string? ExternalId,
    ulong? Login,
    ulong? Dealer,
    ulong? PartyId,
    ulong? Order,
    ulong? PositionId,
    string? Action,
    string? Entry,
    string? Reason,
    DateTime? Time,
    DateTime? TimeMsc,
    string? Symbol,
    uint? Digits,
    uint? DigitsCurrency,
    double? ContractSize,
    double? Price,
    double? PriceSl,
    double? PriceTp,
    double? PricePosition,
    ulong? Volume,
    ulong? VolumeExt,
    ulong? VolumeClosed,
    ulong? VolumeClosedExt,
    double? Profit,
    double? ProfitRaw,
    double? Value,
    double? Storage,
    double? Commission,
    double? Fee,
    double? RateProfit,
    double? RateMargin,
    double? TickValue,
    double? TickSize,
    ulong? ExpertId,
    string? Comment,
    string? Gateway,
    ulong? Flags)
{
    /// <summary>Value the trade server marks as obsolete and keeps for compatibility with older records.</summary>
    public double? ObsoleteValue      { get; init; }
    /// <summary>Price at which the gateway executed the deal.</summary>
    public double? PriceGateway       { get; init; }
    /// <summary>Gateway action code of the deal, when it was executed through a gateway.</summary>
    public uint?   ActionGateway      { get; init; }
    /// <summary>Deal volume at the gateway with extended precision.</summary>
    public ulong?  VolumeGatewayExt   { get; init; }
    /// <summary>Market bid price recorded with the deal.</summary>
    public double? MarketBid          { get; init; }
    /// <summary>Market ask price recorded with the deal.</summary>
    public double? MarketAsk          { get; init; }
    /// <summary>Market last price recorded with the deal.</summary>
    public double? MarketLast         { get; init; }
    /// <summary>Names of the set modification flags of the deal, for example <c>Price, Volume</c>.</summary>
    public string? ModificationFlags  { get; init; }
    /// <summary>Parameters of the platform's per-application ApiData store; null when the record holds none.</summary>
    public IReadOnlyList<MT5ApiDataEntry>? ApiData { get; init; }
}

/// <summary>Order record added, changed or deleted (<c>OnOrder</c>). <c>State</c>, <c>Reason</c>, <c>Type</c>, <c>TypeFill</c> and <c>TypeTime</c> are enumeration names.</summary>
public sealed record MT5OrderUpdatePayload(
    MT5OrderUpdateKind Kind,
    ulong? Order,
    string? ExternalId,
    ulong? Login,
    ulong? Dealer,
    ulong? PartyId,
    string? Symbol,
    uint? Digits,
    uint? DigitsCurrency,
    double? ContractSize,
    string? State,
    string? Reason,
    string? Type,
    string? TypeFill,
    string? TypeTime,
    DateTime? TimeSetup,
    DateTime? TimeExpiration,
    DateTime? TimeDone,
    DateTime? TimeSetupMsc,
    DateTime? TimeDoneMsc,
    double? PriceOrder,
    double? PriceTrigger,
    double? PriceCurrent,
    double? PriceSl,
    double? PriceTp,
    ulong? VolumeInitial,
    ulong? VolumeCurrent,
    ulong? VolumeInitialExt,
    ulong? VolumeCurrentExt,
    ulong? ExpertId,
    ulong? PositionId,
    string? Comment,
    double? RateMargin)
{
    /// <summary>Raw activation mode code of the order.</summary>
    public uint?     ActivationMode    { get; init; }
    /// <summary>Activation time, when the order is time-activated.</summary>
    public DateTime? ActivationTime    { get; init; }
    /// <summary>Activation price, when the order is price-activated.</summary>
    public double?   ActivationPrice   { get; init; }
    /// <summary>Names of the set activation flags of the order.</summary>
    public string?   ActivationFlags   { get; init; }
    /// <summary>Position identifier the order was created by, when the server records one.</summary>
    public ulong?    PositionById      { get; init; }
    /// <summary>Names of the set modification flags of the order, for example <c>Price, Volume</c>.</summary>
    public string?   ModificationFlags { get; init; }
    /// <summary>Parameters of the platform's per-application ApiData store; null when the record holds none.</summary>
    public IReadOnlyList<MT5ApiDataEntry>? ApiData { get; init; }
}

/// <summary>Position record opened, changed or closed (<c>OnPosition</c>). A closed position arrives as a delete with zeroed volume and open price. <c>Action</c>, <c>Reason</c> and <c>ActivationMode</c> are enumeration names; <c>ModificationFlags</c> holds the names of the set flags.</summary>
public sealed record MT5PositionUpdatePayload(
    MT5PositionUpdateKind Kind,
    ulong? Position,
    string? ExternalId,
    ulong? Login,
    string? Symbol,
    string? Action,
    string? Reason,
    DateTime? TimeCreate,
    DateTime? TimeUpdate,
    DateTime? TimeCreateMsc,
    DateTime? TimeUpdateMsc,
    double? PriceOpen,
    double? PriceCurrent,
    double? PriceSl,
    double? PriceTp,
    ulong? Volume,
    ulong? VolumeExt,
    double? Profit,
    double? Storage,
    double? RateProfit,
    double? RateMargin,
    ulong? ExpertId,
    ulong? ExpertPositionId,
    string? Comment,
    ulong? Dealer,
    string? ActivationMode,
    DateTime? ActivationTime,
    double? ActivationPrice,
    string? ModificationFlags)
{
    /// <summary>Price precision of the instrument at the time of the event.</summary>
    public uint?   Digits           { get; init; }
    /// <summary>Precision of the deposit currency.</summary>
    public uint?   DigitsCurrency   { get; init; }
    /// <summary>Contract size of the instrument at the time of the event.</summary>
    public double? ContractSize     { get; init; }
    /// <summary>Value the trade server marks as obsolete and keeps for compatibility with older records.</summary>
    public double? ObsoleteValue    { get; init; }
    /// <summary>Names of the set activation flags of the position.</summary>
    public string? ActivationFlags  { get; init; }
    /// <summary>Gateway action code of the position, when it was opened through a gateway.</summary>
    public uint?   ActionGateway    { get; init; }
    /// <summary>Price at which the gateway opened the position.</summary>
    public double? PriceGateway     { get; init; }
    /// <summary>Position volume at the gateway with extended precision.</summary>
    public ulong?  VolumeGatewayExt { get; init; }
    /// <summary>Parameters of the platform's per-application ApiData store; null when the record holds none.</summary>
    public IReadOnlyList<MT5ApiDataEntry>? ApiData { get; init; }
}

/// <summary>Symbol configuration added, changed or deleted (<c>OnSymbol</c>): the whole symbol record, session calendars, tick filters and every flag set included. Flag sets arrive as the names of the set bits joined by <c>", "</c>.</summary>
public sealed record MT5SymbolUpdatePayload(
    MT5SymbolUpdateKind Kind,
    string? Symbol,
    string? Path,
    string? Description,
    string? CurrencyBase,
    string? CurrencyProfit,
    string? CurrencyMargin,
    uint? Digits,
    string? TradeMode,
    string? CalcMode,
    string? ExecMode,
    string? GtcMode,
    uint? Spread,
    int? SpreadBalance,
    int? SpreadDiff,
    int? SpreadDiffBalance,
    double? TickValue,
    double? TickSize,
    double? ContractSize,
    int? StopsLevel,
    int? FreezeLevel,
    ulong? VolumeMin,
    ulong? VolumeMax,
    ulong? VolumeStep,
    ulong? VolumeLimit,
    ulong? VolumeMinExt,
    ulong? VolumeMaxExt,
    ulong? VolumeStepExt,
    ulong? VolumeLimitExt,
    double? MarginInitial,
    double? MarginMaintenance,
    double? MarginLong,
    double? MarginShort,
    double? MarginLimit,
    string? SwapMode,
    double? SwapLong,
    double? SwapShort,
    string? Swap3Day,
    DateTime? TimeStart,
    DateTime? TimeExpiration)
{
    /// <summary>Initial margin rate per margin type, keyed by the type's name.</summary>
    public IReadOnlyDictionary<string, double>? MarginRateInitial { get; init; }
    /// <summary>Maintenance margin rate per margin type, keyed by the type's name.</summary>
    public IReadOnlyDictionary<string, double>? MarginRateMaintenance { get; init; }
    /// <summary>International securities identification number of the instrument.</summary>
    public string?   Isin                  { get; init; }
    /// <summary>International name of the instrument.</summary>
    public string?   International         { get; init; }
    /// <summary>Underlying asset of a derivative instrument.</summary>
    public string?   Basis                 { get; init; }
    /// <summary>Data feed the quotes of the instrument come from.</summary>
    public string?   Source                { get; init; }
    /// <summary>Page address of the instrument in the price data feed.</summary>
    public string?   Page                  { get; init; }
    /// <summary>Digits after the decimal point in the base currency amount.</summary>
    public uint?     CurrencyBaseDigits    { get; init; }
    /// <summary>Digits after the decimal point in the profit currency amount.</summary>
    public uint?     CurrencyProfitDigits  { get; init; }
    /// <summary>Digits after the decimal point in the margin currency amount.</summary>
    public uint?     CurrencyMarginDigits  { get; init; }
    /// <summary>Text colour of the instrument in the terminal, as a BGR integer.</summary>
    public uint?     Color                 { get; init; }
    /// <summary>Background colour of the instrument in the terminal, as a BGR integer.</summary>
    public uint?     ColorBackground       { get; init; }
    /// <summary>Size of one point in price units.</summary>
    public double?   Point                 { get; init; }
    /// <summary>Price multiplier applied to the instrument's quotes.</summary>
    public double?   Multiply              { get; init; }
    /// <summary>Names of the set tick flags of the instrument.</summary>
    public string?   TickFlags             { get; init; }
    /// <summary>Depth of the order book the trade server sends for the instrument.</summary>
    public uint?     TickBookDepth         { get; init; }
    /// <summary>Soft tick filter threshold.</summary>
    public uint?     FilterSoft            { get; init; }
    /// <summary>Number of ticks the soft filter averages over.</summary>
    public uint?     FilterSoftTicks       { get; init; }
    /// <summary>Hard tick filter threshold.</summary>
    public uint?     FilterHard            { get; init; }
    /// <summary>Number of ticks the hard filter averages over.</summary>
    public uint?     FilterHardTicks       { get; init; }
    /// <summary>Share of ticks, in percent, the tick filter may discard.</summary>
    public uint?     FilterDiscard         { get; init; }
    /// <summary>Maximum spread the tick filter accepts.</summary>
    public uint?     FilterSpreadMax       { get; init; }
    /// <summary>Minimum spread the tick filter accepts.</summary>
    public uint?     FilterSpreadMin       { get; init; }
    /// <summary>Names of the set order-filling flags the instrument allows.</summary>
    public string?   FillFlags             { get; init; }
    /// <summary>Names of the set order-expiration flags the instrument allows.</summary>
    public string?   ExpirFlags            { get; init; }
    /// <summary>Quotes timeout of the instrument, in seconds.</summary>
    public uint?     QuotesTimeout         { get; init; }
    /// <summary>Names of the set margin calculation flags.</summary>
    public string?   MarginFlags           { get; init; }
    /// <summary>Margin rate applied when the position reaches the stop-out level.</summary>
    public double?   MarginStop            { get; init; }
    /// <summary>Margin rate applied to stop-limit orders.</summary>
    public double?   MarginStopLimit       { get; init; }
    /// <summary>Quote sessions of the instrument, one list per weekday, Sunday first. Each list keeps the
    /// server's positional layout, so unused slots are present as zeroed sessions.</summary>
    public IReadOnlyList<IReadOnlyList<MT5SymbolSessionPayload>>? SessionQuote { get; init; }
    /// <summary>Trade sessions of the instrument, one list per weekday, Sunday first, in the same positional
    /// layout as <see cref="SessionQuote"/>.</summary>
    public IReadOnlyList<IReadOnlyList<MT5SymbolSessionPayload>>? SessionTrade { get; init; }
    /// <summary>Names of the set request-execution flags.</summary>
    public string?   ReFlags               { get; init; }
    /// <summary>Request execution timeout, in seconds.</summary>
    public uint?     ReTimeout             { get; init; }
    /// <summary>Instant-execution price check mode.</summary>
    public string?   IeCheckMode           { get; init; }
    /// <summary>Instant-execution timeout, in milliseconds.</summary>
    public uint?     IeTimeout             { get; init; }
    /// <summary>Allowed profit-side slippage of instant execution, in points.</summary>
    public uint?     IeSlipProfit          { get; init; }
    /// <summary>Allowed loss-side slippage of instant execution, in points.</summary>
    public uint?     IeSlipLosing          { get; init; }
    /// <summary>Maximum volume of one instant-execution request in the server's units.</summary>
    public ulong?    IeVolumeMax           { get; init; }
    /// <summary>Settlement price of the instrument.</summary>
    public double?   PriceSettle           { get; init; }
    /// <summary>Upper price limit of the trading session.</summary>
    public double?   PriceLimitMax         { get; init; }
    /// <summary>Lower price limit of the trading session.</summary>
    public double?   PriceLimitMin         { get; init; }
    /// <summary>Names of the set trading flags of the instrument.</summary>
    public string?   TradeFlags            { get; init; }
    /// <summary>Names of the set order flags of the instrument.</summary>
    public string?   OrderFlags            { get; init; }
    /// <summary>Option calculation mode.</summary>
    public string?   OptionsMode           { get; init; }
    /// <summary>Strike price of an option instrument.</summary>
    public double?   PriceStrike           { get; init; }
    /// <summary>Margin rate applied by the liquidity provider.</summary>
    public double?   MarginRateLiquidity   { get; init; }
    /// <summary>Face value of a bond instrument.</summary>
    public double?   FaceValue             { get; init; }
    /// <summary>Accrued interest of a bond instrument.</summary>
    public double?   AccruedInterest       { get; init; }
    /// <summary>How futures contracts are spliced into a continuous price series.</summary>
    public string?   SpliceType            { get; init; }
    /// <summary>Time basis used when splicing futures contracts.</summary>
    public string?   SpliceTimeType        { get; init; }
    /// <summary>Number of days in the splice time basis.</summary>
    public uint?     SpliceTimeDays        { get; init; }
    /// <summary>Margin rate applied to the hedged part of a position.</summary>
    public double?   MarginHedged          { get; init; }
    /// <summary>Currency margin rate of the instrument.</summary>
    public double?   MarginRateCurrency    { get; init; }
    /// <summary>Gap filter threshold.</summary>
    public uint?     FilterGap             { get; init; }
    /// <summary>Number of ticks the gap filter averages over.</summary>
    public uint?     FilterGapTicks        { get; init; }
    /// <summary>Chart construction mode of the instrument.</summary>
    public string?   ChartMode             { get; init; }
    /// <summary>Names of the set instant-execution flags.</summary>
    public string?   IeFlags               { get; init; }
    /// <summary>Maximum instant-execution volume with extended precision.</summary>
    public ulong?    IeVolumeMaxExt        { get; init; }
    /// <summary>Category of the instrument in the terminal's symbol tree.</summary>
    public string?   Category              { get; init; }
    /// <summary>Exchange the instrument is traded on.</summary>
    public string?   Exchange              { get; init; }
    /// <summary>Classification of financial instruments code.</summary>
    public string?   Cfi                   { get; init; }
    /// <summary>Economic sector of the instrument.</summary>
    public string?   Sector                { get; init; }
    /// <summary>Industry of the instrument.</summary>
    public string?   Industry              { get; init; }
    /// <summary>Country of the instrument's issuer.</summary>
    public string?   Country               { get; init; }
    /// <summary>Delay, in seconds, before the instrument's quotes are published to subscribers.</summary>
    public uint?     SubscriptionsDelay    { get; init; }
    /// <summary>Number of days in the year used for swap calculation.</summary>
    public uint?     SwapYearDays          { get; init; }
    /// <summary>Names of the set swap flags.</summary>
    public string?   SwapFlags             { get; init; }
    /// <summary>Swap rate applied on Sunday.</summary>
    public double?   SwapRateSunday        { get; init; }
    /// <summary>Swap rate applied on Monday.</summary>
    public double?   SwapRateMonday        { get; init; }
    /// <summary>Swap rate applied on Tuesday.</summary>
    public double?   SwapRateTuesday       { get; init; }
    /// <summary>Swap rate applied on Wednesday.</summary>
    public double?   SwapRateWednesday     { get; init; }
    /// <summary>Swap rate applied on Thursday.</summary>
    public double?   SwapRateThursday      { get; init; }
    /// <summary>Swap rate applied on Friday.</summary>
    public double?   SwapRateFriday        { get; init; }
    /// <summary>Swap rate applied on Saturday.</summary>
    public double?   SwapRateSaturday      { get; init; }
}

/// <summary>One quoting or trading session window of a symbol.</summary>
public sealed record MT5SymbolSessionPayload(
    uint? Open,
    uint? OpenHours,
    uint? OpenMinutes,
    uint? Close,
    uint? CloseHours,
    uint? CloseMinutes);
