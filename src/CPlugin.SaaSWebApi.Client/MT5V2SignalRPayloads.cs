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
public sealed record MT5MarginCallPayload(long Login, string Type, string Direction);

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
    string    Flags);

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
    DateTime? LastPassChange);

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
    ulong? Flags);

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
    double? RateMargin);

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
    string? ModificationFlags);

/// <summary>Symbol configuration added, changed or deleted (<c>OnSymbol</c>). Only the trading-relevant fields are pushed; session calendars and tick filters stay on the REST surface.</summary>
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
    DateTime? TimeExpiration);
