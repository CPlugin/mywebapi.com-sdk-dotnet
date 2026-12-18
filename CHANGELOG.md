# Changelog

Versions follow [semver](https://semver.org/); while the major version is 0, a minor release may contain breaking changes, listed under **Breaking**.

## 0.12.0 (2026-12-18)

The MT5 exposure and summary calls can now report in a currency of your choice. The service description was brought up to date; 64-bit ids keep the `long` type you already use.

### Breaking

- **A new optional `currency` parameter sits before `CallOptions`** in `ExposureGetAsync(symbol, currency, options)`, `ExposureGetAllAsync(currency, options)`, `SummaryGetAsync(symbol, currency, options)` and `SummaryGetAllAsync(currency, options)` (MT5). Code that passes `CallOptions` by name or does not pass it is unaffected; code that passes it as the second positional argument of the first and third call, or the first of the other two, must name it (`options: opts`). Compiled code must be rebuilt.

### Added

- **Report currency** for the four MT5 calls above: `currency` is the currency code the figures are reported in; `null` (default) keeps the manager's current currency. `MT5Exposure` and `MT5Summary` have a new `Currency` property naming the currency of the figures.

### Changed

- **64-bit ids are still `long`.** The service now declares logins, tickets and deal or order ids as unsigned 64-bit numbers. The SDK keeps `long` (and `List<long>`, `long?`) for all of them: changing the type would break every caller. Values above `long.MaxValue` are not used by the trade platforms in practice. Other languages: a JavaScript reader is exact only up to 2^53 - 1.
- The request timeout default of the MT5 `LicenseCheck` call is 10 seconds (was 15) to follow the service.
- Documentation of the generated methods and types follows the current service wording: at most 1,000 ids per request, paging details always present on paged answers, an MT4 user record update answers `Conflict` when the record changed in the meantime, and others.
- Authentication is unchanged: the SDK obtains a token by client credentials and sends `Authorization: Bearer <token>` as before.

## 0.11.0

You can now choose the text encoding of the 8-bit strings that MT4 v2 calls read and write. No existing signature changed. One default changed: a client configured without an environment now talks to production — see **Breaking**.

### Breaking

- **The default environment is `CPluginEnvironment.Prod`** (`https://cloud.mywebapi.com`, auth `https://auth.cplugin.net`); it was `CPluginEnvironment.Staging` (`https://pre.mywebapi.com`). It now matches the TypeScript and Python SDKs. Only code that builds `CPluginWebApiClientOptions` (or binds it from configuration) without setting `Environment` is affected: it used to reach the sandbox and now reaches production, where sandbox credentials are rejected. To keep the sandbox, set `Environment = CPluginEnvironment.Staging` (configuration: `"Environment": "Staging"`). The constructor `new CPluginWebApiClient(environment, clientId, clientSecret)` always names its environment and is not affected. The examples still choose the sandbox unless `CPLUGIN_WEBAPI_ENV=prod`.

### Added

- **`CPluginWebApiClientOptions.Mt4TextEncoding`** (`string?`, default `null`): the encoding every MT4 v2 call uses, for example `"windows-1251"` or `"utf-8"`. The SDK sends it as the `X-MT4-Text-Encoding` header.
- **`CallOptions.Mt4TextEncoding`** (`string?`): the same for one call; it wins over the client-wide value.
- The header is sent on MT4 v2 calls only (all 175 MT4 methods); MT5 and v1 calls never carry it, even when a value is set. When neither value is set, no header is sent and the trade platform connection's configured codec is used.
- The SDK does not check the name. An empty or unsupported name (UTF-16 and UTF-32 included) is answered by the server with `ApiErrorCodes.Validation`, and there is no fallback. The encoding is part of the `Idempotency-Key` fingerprint: the same key with a different encoding is answered with `Conflict`. See the README section "Text encoding of MT4 strings".

### Changed (documentation)

- The XML documentation of many operations follows the revised server descriptions (wording only; no signature changed).
- The server's OpenAPI document now lists its servers (production `https://cloud.mywebapi.com`, sandbox `https://pre.mywebapi.com`). The SDK's default environment is now production (see **Breaking**).

## 0.10.0

The endpoint surface and the realtime payloads both follow the current server. The REST models and facades are regenerated from the merged v2 document of the target server — 456 operations, the 443 of the x64 document plus the 13 of the MT4 companion host — and the hub payloads now carry the whole record the server sends instead of a subset: accounts with their credentials, records with their reserved blocks and per-application data, and 64-bit identifiers as decimal strings that survive a JavaScript client unchanged. One breaking change: the MT5 margin-call payload's login is unsigned.

### Breaking

- **`MT5MarginCallPayload.Login` is `ulong`** (it was `long`). The hub sends account logins as unsigned 64-bit numbers, and only `ulong` reads the whole range; a `long` field would reject any login above `9,223,372,036,854,775,807`. Recompile code that reads the property into a `long` variable or constructs the payload from a `long` login, and compare against `ulong` literals. There is no compatible spelling that keeps the range: a `long` carrying the same bits turns the largest logins negative, and a wrapper type would be a new public type for one field.

### Added (REST surface)

- **`MT4NewsTopic` carries the record's own body text**: `Body` (the text as the record holds it; empty when none was attached or published), `BodyState` (`Mt4BodyState`: `NotReported`, `NotIncluded`, `Available`, `Malformed`, serialized by name) and `ReportedBodyByteLength`. Together they tell a genuinely empty body from one that was never attached to the record, which is then fetched with `NewsBodyGet`; that call answers `NotFound` when the server holds no cached body.
- **`MT5Endpoints.GroupSymbolsAsync`** returns the symbol settings of one group: `IReadOnlyList<MT5GroupSymbol>`, each entry carrying the value in effect for the group and the platform default the symbol has without that override.
- **Records are returned whole.** Group records now carry the SMTP credentials of the mail reports server (`ReportsSMTPLogin`, `ReportsSMTPPass`) and the floating leverage tiers (`MarginFloatingLeverage`); mailbox listings report the login ranges a message is addressed to (`MT5MailRange`); manager records report their access windows and report permissions (`MT5ManagerAccess`, `MT5ManagerReport`).
- **Platform reserved blocks are returned as stored**: for example `MT4DataServer.Reserved1` (the three reserved bytes, base64 on the wire) and `Reserved2` (the reserved word), reserved word lists on the server, group, manager and live-update records, and the live-info file layout (`MT4LiveInfoFile`).
- **MT5 records carry their per-application ApiData store and external links**: `MT5Deal`, `MT5Order`, `MT5Position` and `MT5User` expose `ApiData` as `List<MT5ApiDataEntry>` (`AppId`, `Id`, `Bits` — the stored 64 bits as exactly 16 lowercase hex digits), and `MT5User` exposes `ExternalAccounts` as `List<MT5ExternalAccount>`, whose `GatewayId` is an unsigned 64-bit decimal string.
- **The MT4 restore request is field-optional.** `MT4UserRestoreInput` and `MT4TradeRestoreInput` carry only what the caller sends: an omitted field keeps the stored value of an existing account or order, and `ApiData` is the platform's 16-byte block (base64 on the wire; sixteen zero bytes zero it explicitly).
- New enumerations `CommissionType` and `EnMarketPermissions`, and the per-symbol margin-rate dictionaries of the group settings.

### Added (realtime payloads)

- **The v2 SignalR payloads carry the whole record the trade server sends.** `MT4V2SignalRClient` and `MT5V2SignalRClient` read every field of the current wire form, so nothing the server pushes is silently dropped:
  - MT4 `TradeUpdatePayload` gains `State`, `Reason`, `ActivationType`, `Magic`, `MarginRate`, `Digits`, `Expiration`, `TimeStamp`, `CommissionAgent`, the five `Gateway*` fields, `ConvRates` (`double[]`), `ConvReserv` (`byte[]`, base64 on the wire) and `ApiData` (`int[]`). `RecordState`, `ReasonKind` and `Activation` expose the enum-valued fields as enums.
  - MT4 `UserUpdatePayload` carries the full account record, credentials included (`Password`, `PasswordInvestor`, `PasswordPhone`, `OtpSecret`, `Mqid`), plus the enable bitfield, address fields, previous-period balances, reserved blocks and `TimeStamp`. `EnableChangePassword`, `EnableOtp` and `SendReports` stay the raw integers the trade server reports (`0` = off, any other value = on), and `Reserved2` is the platform's sixteen raw bytes (base64 on the wire), not a pair of numbers.
  - MT4 `SymbolUpdatePayload` gains the full symbol record: the `Source`/`Type`/counters block, `ProfitCalculationMode`, `SymbolExecMode`, `SwapType`, `GtcMode` and `MarginCalculationMode` (number plus enum accessor `ProfitCalculation`, `SymbolExecution`, `Swap`, `Gtc`, `MarginCalculation`), swap and margin settings, quoting windows and the nested weekday session lists (`Sessions` with `MT4SymbolDaySessionsPayload` / `MT4SymbolSessionPayload`).
  - MT5 `MT5UserUpdatePayload` gains `CertSerialNumber`, `Account`, `Id`, `Color`, the commission and previous-period balances, `LastIp`, `LeadCampaign`, `LeadSource`, `PhonePassword`, `OtpSecret` and `Mqid`.
  - MT5 `MT5DealUpdatePayload` gains `ObsoleteValue`, `PriceGateway`, `ActionGateway`, `VolumeGatewayExt`, `MarketBid`/`MarketAsk`/`MarketLast` and `ModificationFlags`; `MT5OrderUpdatePayload` gains `ActivationMode`, `ActivationTime`, `ActivationPrice`, `ActivationFlags`, `PositionById`, `ModificationFlags`; `MT5PositionUpdatePayload` gains `Digits`, `DigitsCurrency`, `ContractSize`, `ObsoleteValue`, `ActivationFlags`, `ActionGateway`, `PriceGateway`, `VolumeGatewayExt`.
  - MT5 `MT5SymbolUpdatePayload` gains the rest of the symbol record — margin-rate dictionaries keyed by margin type, the session calendars as weekday lists (`MT5SymbolSessionPayload`), every flag set, instant-execution, splice, swap-rate and option settings.
  - **`apiData` on the MT5 user, deal, order and position payloads**: the platform's per-application store as `IReadOnlyList<MT5ApiDataEntry>` (`AppId`, `Id`, `Bits`). `Bits` is the stored 64-bit value as exactly 16 lowercase hexadecimal digits, and the list is null when the record holds none.
  - **Reserved blocks are returned as stored**: `MT5TickPayload.Reserved` (`uint[26]`) and `MT4SymbolSessionPayload.Align` (`short[7]`). Both are null from a server that predates the field.
  - **MT5 user links and per-account limits**: `ExternalAccounts` (`IReadOnlyList<MT5ExternalAccount>` of `GatewayId`/`Account`, the gateway identifier being an unsigned 64-bit decimal string; null when there are none), `VisitorID` (`string?`, an unsigned 64-bit decimal string, null from a server that predates it), `LimitOrders` (`uint`) and `LimitPositionsValue` (`double`).

### Fixed (documentation)

- **The timeout text of `TradesSyncReadAsync` and `UsersSyncReadAsync` no longer calls them safe to repeat.** Both drain a session on the trade server and change server-side state while doing it, so a timeout there is an unknown outcome (`X-Request-Outcome: unknown`): check the result before repeating. The generated documentation now says so; no signature or operation changed.
- **The `422` `Validation` guidance no longer reads as "nothing happened".** The answer refuses the request that carries the key and the transport never repeats it, but the call the key was first used for may already have run, a trade included; the README now says to check the original result and the trade server before repeating, and `IdempotencyRetrySafetyTests` pins that a `422` is sent once.
- The 0.9.0 entry for `MT5Order.ModificationFlags` named a `TradeModifyFlags` type that the SDK does not have. The property is `string?`, and the wire value is the names of the set bits joined by `", "`. The release notes stored inside the 0.9.0 packages on NuGet keep the incorrect wording: a published package cannot be changed.

## 0.9.0

The endpoint surface follows the merged v2 document of 15.12.2026 — 455 operations: the 442 of the x64 document plus the 13 MT4 companion (x86) operations. MT4 row operations address rows by identity; the MT5 surface loses one operation and changes four more.

### Breaking

- **MT4 `Cfg*` row operations take the row's identity, not `pos`.** Deleting, shifting and updating access rules, data servers, feeders, gateway accounts, markup and rules, groups, holidays, live updates, managers, plugins, symbols, symbol groups and sync entries is now addressed by the values the row carries — for example `ipFrom`/`ipTo`/`action`, `server`, `login`, `symbol`, `name`, `group`, or `year`/`month`/`day`/`from` — instead of a zero-based index into the server table. The `{pos}` route segment is gone; calls that passed `pos` must pass the identity fields.
- **`MT5Endpoints.SelectedShiftAsync` is removed.** The v2 document no longer exposes the operation.
- **`MT5TickV2` is replaced by `MT5MarketTickShort`.** The JSON fields and their types are unchanged; recompile code that names the old type.
- **`MT5Order.ModificationFlags` is `string?`** (it was `int?`). The wire value is the names of the set bits joined by `", "` — `"Admin, Manager"`, `"None"` when none is set, `Bit<n>` for a set bit without a name — the same form as every other flag set of the surface.
- **`UsersPasswords.Trader` is removed.** The trade server has three password slots — `Main`, `Investor` and `API` — and never accepted a fourth.
- **`MT5Endpoints.SelectedDeleteAsync`, `SelectedDeleteBatchAsync` and `SelectedDeleteAllAsync` take `confirm`.** The server refuses the call unless it is `true`; the parameter is optional in the signature because the document declares a default, so a call without it answers a `Validation` error. It sits before `options`, so a caller that passed `options` positionally must recompile.
- **`MT4Endpoints.SrvFeedersAsync` returns `Page<MT4ServerFeed>`** (it was `Page<MT4Feeder>`); `MT4Feeder` is still returned by `CfgRequestFeederAsync` and `CfgUpdateFeederAsync`.
- **44 query parameters of 31 operations are required in the signature.** The report reads (`DailyReportsRequest`, `DailyReportsRequestEx`, `PerformanceRequest`, `ReportsRequest`) require `from`/`to`/`logins`; `SymbolInfoGet` and `TradesGetBySymbol` require `symbol`; the gateway, feeder, sync, plugin, group, live-update and data-server delete/shift/update calls require the identity they address; MT5 requires `groups` (`ClientRequestByGroup`), `address`/`addresses` (`GeoResolve*`), the log range (`LoggerServerRequest`), `section`/`key` (`SettingGet`, `SettingDelete`) and `group` (`SymbolExist`). Calls that omitted them no longer compile; the server always answered such a call with `Validation`, so nothing that worked at runtime is lost.
- **The five MT5 colour fields are `long?`, not `int?`**: `MT5Symbol.Color`, `MT5Symbol.ColorBackground`, `MT5User.Color`, `MT5UserAddRequest.Color` and `MT5UserUpdate.Color`. The values are ARGB 32-bit — 4278190080 is opaque black and 4294967295 is the maximum — and did not fit the old type: an answer that carried one failed the whole call. Code that assigned or compared an `int` recompiles with a `long`.

### Added

- **`MT4MailBox.BodyState`** (`Mt4BodyState?`, wire name `bodyState`, serialized by name): what the trade server proved about the message body — `NotReported`, `NotIncluded`, `Available` or `Malformed`. It tells an empty `Body` apart from a body that exists but was not part of the record.
- **`MT4MailBox.ReportedBodyByteLength`** (`int?`, wire name `reportedBodyByteLength`): the raw body length the record declared, kept as a diagnostic value even when the body is unavailable.
- **`MT4ServerFeed`** and its list envelope: the feed description `SrvFeedersAsync` returns.
- **New MT5 fields, additive:** `MT5Confirm.ActionGateway`, `MT5Deal.ActionGateway` and `MT5Deal.VolumeGatewayExt`, `MT5Position.ActionGateway`, `PriceGateway`, `VolumeGatewayExt` and `ObsoleteValue`, `MT5Request.Reason`, `SpreadDiff`, `SpreadDiffBalance` and `SymbolOriginal`, and `MT5UserAddResult.PasswordsAvailable`.
- **New enum members:** `WebApiErrorCode.Conflict`, `ResultCode.OperationPending` and `ResultCode.UnsupportedOperation`.

### Fixed

- **A refused HTTP answer is no longer read as an empty envelope.** A `400`/`422` (model validation), `401`/`403` (authentication), `404` (unknown route) or `500`/`503` (a refused connection or an unhandled exception) carries ProblemDetails, an empty body or the legacy `HTTPError` object — none is a v2 envelope, so the transport deserialized it into a null envelope and a method returned `null`, `false` or an empty list as if the call had succeeded. Such answers now throw `ApiError`, classified by status — `Validation`, `Forbidden`, `NotFound`, `Internal` — with `Description` and `ActivityId` from ProblemDetails (`detail`/`title`, `traceId`) or the legacy object (`errorDescription`, `requestId`). A body that does carry the v2 envelope keeps the server's own code, message, manager code and activity id whatever the status.

### Changed

- Ten MT5 list reads wait 30 s by default on the client (they were 10 s): the `Order*`, `Position*` and `User*` reads by logins, group, symbol or tickets. The document's deadline sizes the wait only; the header is still sent only when the caller sets a deadline.
- **`TickInfoLastAsync` and `TickInfoLastBySymbolAsync` read the platform's stored newest quote per symbol**, not a fresh snapshot of the trade server's latest batch. A live symbol answers the same last bid/ask on every call; the all-symbols call returns one entry per symbol, sorted by name and never repeated; a symbol with no observed quote answers `NotFound` (single) and is absent from the list; a list with no quotes is empty rather than an error, while an unusable platform still answers `NoConnect`. The stored value can lag the trade server by a moment — use the SignalR tick stream for sub-second prices. No signature changed; the generated documentation now states this.
- `spec/v2.json` is refreshed from the merged x64 + x86 document and the DTOs and endpoint facades are regenerated from it. The generated-surface test now compares the facade with the operations of the committed document instead of a hard-coded count.

### Compatibility

The breaking change of the row operations does not fail to compile in every case. A call that passed the row index as the first argument still compiles when the identity is numeric — `ipFrom` of the access and sync calls, `id` of gateway accounts, `login` of managers and holidays' `year`/`month`/`day`/`from` — and now addresses the row by that value instead of by position. Review such call sites before upgrading. Calls whose identity is a string, and every `CfgUpdate*` call (the body moved ahead of the identity), fail to compile and must be rewritten.

## 0.8.0

The MT4 real-time client now covers every feed of the MT4 v2 hub, and an MT5 event that the server never sent is removed. Released 2026-12-02.

### Breaking

- **`MT5V2SignalRClient.OnMarginCall` is removed.** The MT5 v2 hub has no `OnMarginCall` client method, so the handler never fired. Margin-call events of the MT5 hub are served by `StreamMarginCallUpdatesAsync`.
- **Examples read `CPLUGIN_WEBAPI_CLIENT_ID` / `CPLUGIN_WEBAPI_CLIENT_SECRET`** (the names the website and the guide use) instead of `WEBAPI_CLIENT_ID` / `WEBAPI_CLIENT_SECRET`, and `CPLUGIN_WEBAPI_SYMBOL` instead of `WEBAPI_SYMBOL`. The environment is chosen with `CPLUGIN_WEBAPI_ENV` (`prod`, or staging by default). The gated E2E suite keeps its `WEBAPI_*` names.

### Fixed

- **Streaming every symbol failed.** `StreamTicksAsync()` without a symbol (MT4 and MT5) invoked the hub method with no arguments, and SignalR does not apply the C# default value, so the server refused the call. It now sends one `null` argument; the symbol-less stream works.

### Added

- **MT4 push subscriptions** on `MT4V2SignalRClient`, each with its handler: `SubscribeToAllTicksAsync` / `UnsubscribeFromAllTicksAsync` + `OnTicks`; `SubscribeToTicksOhlcAsync(periodSeconds = 60)` / `UnsubscribeFromTicksOhlcAsync` + `OnTicksOhlc` (a period outside 1..60 throws `ArgumentOutOfRangeException`, as the server refuses it); `SubscribeToMarginUpdatesAsync` / `UnsubscribeFromMarginUpdatesAsync` + `OnMarginUpdate`; `SubscribeToOnlineUpdatesAsync` / `UnsubscribeFromOnlineUpdatesAsync` + `OnOnlineUpdate`.
- **`StreamAllTicksAsync`** on the MT4 client: the ticks of every symbol as a stream.
- Payload types `TicksPayload`, `OhlcPayload`, `BidAskPayload`, `TicksOhlcPayload`, `MarginUpdatesPayload`, `OnlineUpdatePayload` and the enum `OnlineTransactionType` (read by name or number, like the other hub enums).
- Example `examples/Mt5DealsPositions`: MT5 deals and positions as they happen, one line per event, stopped cleanly with Ctrl+C.
- README: a table of everything the SDK can stream per platform.

### Compatibility

The new subscriptions are remembered and repeated after an automatic reconnect before `Reconnected` is raised, like the existing ones. Events that happened while the connection was down are not replayed by the server; re-read current state over REST after `Reconnected`. `StreamTicksAsync` and `StreamMarginCallUpdatesAsync` of the MT5 client already existed and are unchanged.

## 0.7.1

The v2 hubs are moving to sending every enum by name, like v2 REST; production still sends numbers. The real-time clients now read both, in any letter case, so this release works before and after the server change.

### Fixed

- Enum fields of the hub payloads — MT4: `TradeUpdatePayload.Kind` and `Cmd`, `UserUpdatePayload.Kind`, `SymbolUpdatePayload.Kind` and `TradeMode`, `MarginCallPayload.ControllingType` and `LevelType`; MT5: the five `Kind` fields — accept the number or the name. A value the SDK does not know no longer ends the stream: a number is kept as received, a name it cannot map reads as `-1`.

### Added

- Enums `TradeCommand`, `TradeMode`, `MarginControllingType`, `MarginLevelType`, and typed accessors `TradeUpdatePayload.Command`, `SymbolUpdatePayload.Mode`, `MarginCallPayload.Controlling`, `MarginCallPayload.MarginLevel`.

### Compatibility

The `int` fields `Cmd`, `TradeMode`, `ControllingType` and `LevelType` keep their type and still hold the number (a name is read as its number), so 0.7.0 code compiles and behaves the same; the accessors above are the additive typed view. The `Kind` enums keep their members.

## 0.7.0

The real-time clients (`client.Realtime.MT4(...)` / `client.Realtime.MT5(...)` and the standalone hub clients) now survive a lost connection, and the MT5 hub client covers every feed the server serves. Additive: nothing that worked in 0.6.1 changed its behavior except the reconnect schedule described below.

### Added

- **Automatic reconnect, by the documented schedule.** A lost connection is restored by itself: waits of 0 s, 2 s, 10 s and 30 s, then every 30 s until `StopAsync` (the previous default gave up after four attempts). Every attempt asks the token provider for a fresh access token. A clean close by the server (a deploy, a drain) is followed by a reconnect too. On by default; pass `automaticReconnect: false` to the hub client constructor or to `Realtime.MT4/MT5(...)` to opt out.
- **Subscriptions survive a reconnect.** The client remembers every active `SubscribeTo*` call with its arguments and repeats them on the new connection before `Reconnected` is raised; `UnsubscribeFrom*` removes the record; handlers stay attached. `StopAsync` forgets the records, so a restart is a clean connection.
- **Streams survive a reconnect.** A stream consumed with `await foreach` (`StreamTicksAsync`, `StreamTradesAsync`, `StreamMarginCallUpdatesAsync`, ...) calls the stream method again on the new connection and keeps yielding into the same enumerator. It ends when the caller cancels, when the client is stopped, or when the server completes it.
- **Events** on both hub clients: `Reconnecting`, `Reconnected`, `Closed` and `SubscriptionReplayFailed` (the server refused to restore one subscription; the others are still restored).
- **MT5 record feeds**, with typed payloads: `SubscribeToUsersAsync` / `UnsubscribeFromUsersAsync` with `OnUser`; `SubscribeToDealsAsync` / `UnsubscribeFromDealsAsync` with `OnDeal`, `OnDealClean`; `SubscribeToOrdersAsync` / `UnsubscribeFromOrdersAsync` with `OnOrder`, `OnOrderClean`, `OnOrderSync`; `SubscribeToPositionsAsync` / `UnsubscribeFromPositionsAsync` with `OnPosition`, `OnPositionClean`, `OnPositionSync`; `SubscribeToSymbolsAsync` / `UnsubscribeFromSymbolsAsync` with `OnSymbol`, `OnSymbolSync`. Payloads: `MT5UserUpdatePayload`, `MT5DealUpdatePayload`, `MT5OrderUpdatePayload`, `MT5PositionUpdatePayload`, `MT5SymbolUpdatePayload`, `MT5CleanPayload`, `MT5SyncPayload` and the `MT5*UpdateKind` enumerations. The server sends `kind` as a number; the client reads the number and the name.
- **`SubscribeToAllTicksAsync` / `UnsubscribeFromAllTicksAsync`** on the MT5 hub client (ticks of every symbol through `OnTick`).

### Honest about gaps

The server does not replay events that happened while a connection was down. After `Reconnected`, read the current state through the REST calls (accounts, positions, orders, symbols) and continue from the live feed.

### Changed

- Public constructors of `MT4V2SignalRClient` / `MT5V2SignalRClient` and `RealtimeAccessor.MT4/MT5` take an optional trailing `automaticReconnect` parameter (source-compatible; recompile callers that bind to the old signature).
- Calls made directly on `GetConnection()` are not remembered and not repeated after a reconnect; use the client's own `SubscribeTo*` methods.

## [0.6.1]

### Fixed

- Release re-cut: `MyWebApi.Sdk` 0.6.0 did not reach nuget.org while `MyWebApi.Sdk.Models` 0.6.0 did, so the four SDKs move to 0.6.1 together. The API surface is identical to 0.6.0.

## 0.6.0

The models follow the refreshed v2 document of the stand: a subscription configuration carries the real cost the client is charged, a subscription history record carries the time of the action, and the raw tick-history description states the one-day window and one-million-tick limit. Additive; the operation surface is unchanged — 456 operations (443 of the live v2 document plus the 13 MT4 x86-sidecar operations it does not compile).

### Added

- **`MT5ConSubscription.PriceCost`** (`double?`, wire name `priceCost`): the real cost of the subscription, the amount the client is actually charged — distinct from `Price` and `PricePro` (the list and the promotional price). Sent and read as a plain number.
- **`MT5SubscriptionHistory.Time`** (`long?`, wire name `time`): the time of the action, in seconds since 1970-01-01, as the trade server reports it.

### Changed

- `spec/v2.json` is refreshed from the stand document (440 operations) with the 13 MT4 x86-sidecar paths and schemas merged in; the DTOs and the endpoint facades are regenerated from it. The raw tick-history description now states the limit the server enforces — one day and one million ticks per request, because the window is materialised before `limit` is applied — and its `limit` parameter reads "no limit within the window".
- The `servers` of the vendored document list only the public hosts (the stand and production); the development host of the capture machine is not part of the committed spec any more.

## 0.5.1

The models follow the v2 document of the stand: subscriptions are described by named enumerations instead of bare numbers, the tick statistics carry the option greeks, and the news time is spelled out as the wall-clock time of the trade server. The operation surface is unchanged — 456 operations (443 of the live v2 document plus the 13 MT4 x86-sidecar operations it does not compile).

### Added

- **`MT5MarketTickStat` grows the option greeks**: `PriceGreeksDelta`, `PriceGreeksTheta`, `PriceGreeksGamma`, `PriceGreeksVega`, `PriceGreeksRho`, `PriceGreeksOmega` and `PriceSensitivity` (`double?` each). The other fields are unchanged.

### Changed

- **Subscription enumerations are named, not numeric** — the new types are `MT5SubscriptionStatus` (`status`), `MT5SubscriptionAction` (`action`, including `Deleted`), `MT5SubscriptionType` (`type`), `MT5SubscriptionControlMode` (`controlMode`), `MT5SubscriptionPeriod` (`periodMode`), `MT5SubscriptionFreePeriod` (`periodFreeMode`), `MT5SubscriptionSymbolLevel` (`level`) and `MT5SubscriptionTickHistory` (`tickHistory`). The properties are typed with them and travel by name on the wire; the server still accepts a numeric value on input, but the SDK now reads and writes names.
- **Subscription flags are one string of names.** `MT5Subscription.Flags` and `MT5ConSubscription.Flags` are `string?` — the names of the set bits joined by `", "` (`"Enable, AutoProlong"`), `"None"` when nothing is set, `"Bit<n>"` for a bit the server has no name for.
- **`MT5News.Time` and `MT5NewsSendRequest.Time`** are documented as the trade-server wall-clock time without a zone, matching the server description; the type stays `DateTimeOffset?`.
- `spec/v2.json` regenerated from the stand document (443 operations) with the 13 MT4 x86-sidecar paths merged in; the DTOs and endpoint facades are regenerated from it. Method documentation and the per-operation default timeouts follow the refreshed document (the online-list reads default to 30 s, the rest as before).

## 0.5.0

The whole expanded v2 surface: the SDK exposes the Manager API back-office areas the server added in this round. MT5 grows from 59 to 281 operations and MT4 from 165 to 175; the v2 document has 456 operations — the 443 of the live x64 v2 document plus the 13 MT4 operations of the x86 sidecar, which that document does not compile. Additive: existing methods, signatures and DTOs are unchanged.

### Added

- **MT5 clients (42 operations)**: clients (`ClientAddAsync`, `ClientRequestAsync`, `ClientRequestByGroupAsync`, `ClientRequestHistoryAsync`, `ClientUpdateAsync`, `ClientDeleteAsync`, `ClientUserAddAsync`, `ClientUserRequestAsync`, plus the batch and batch-array variants), comments (`CommentAddAsync`, `CommentRequestAsync`, `CommentUpdateAsync`, `CommentDeleteAsync` and their batch pairs), documents (`DocumentAddAsync`, `DocumentRequestAsync`, `DocumentUpdateAsync`, `DocumentDeleteAsync` and their batch pairs) and attachments (`AttachmentRequestAsync`, `AttachmentAddAsync`, `AttachmentAddBatchAsync`).
- **MT5 subscriptions (28 operations)**: configuration (`SubscriptionCfgRequestAsync`, `SubscriptionCfgRequestByIDAsync`, `SubscriptionCfgGetAsync`, `SubscriptionCfgGetByIDAsync`), subscriptions (`SubscriptionRequestAsync`, `SubscriptionRequestByIDAsync`, `SubscriptionRequestByIDsAsync`, `SubscriptionRequestByGroupAsync`, `SubscriptionRequestByLoginsAsync`, `SubscriptionJoinAsync`, `SubscriptionJoinBatchAsync`, `SubscriptionUpdateAsync`, `SubscriptionUpdateBatchAsync`, `SubscriptionCancelAsync`, `SubscriptionCancelBatchAsync`, `SubscriptionDeleteAsync`, `SubscriptionDeleteBatchAsync`), and history (`SubscriptionHistoryRequestAsync`, `SubscriptionHistoryRequestByIDAsync`, `SubscriptionHistoryRequestByIDsAsync`, `SubscriptionHistoryRequestByGroupAsync`, `SubscriptionHistoryRequestByLoginsAsync`, `SubscriptionHistoryUpdateAsync`, `SubscriptionHistoryUpdateBatchAsync`, `SubscriptionHistoryDeleteAsync`, `SubscriptionHistoryDeleteBatchAsync`).
- **MT5 trading (41 operations)**: order writes (`OrderAddAsync`, `OrderAddBatchAsync`, `OrderUpdateAsync`, `OrderUpdateBatchAsync`, `OrderCancelAsync`, `OrderCancelBatchAsync`, `OrderDeleteAsync`), position writes (`PositionUpdateAsync`, `PositionUpdateBatchAsync`, `PositionGetByTicketAsync`, `PositionGetByGroupAsync`, `PositionDeleteByTicketAsync`, `PositionSplitAsync`), deal writes (`DealAddAsync`, `DealAddBatchAsync`, `DealPerformAsync`, `DealPerformBatchAsync`, `DealUpdateAsync`, `DealUpdateBatchAsync`, `DealDeleteAsync`, `DealDeleteBatchAsync`), live reads (`OrderRequestAsync`, `OrderRequestOpenAsync`, `OrderGetOpenAsync`, `OrderRequestByLoginsAsync`, `OrderRequestByLoginsSymbolAsync`, `PositionRequestByTicketsAsync`, `DealRequestByLoginsSymbolAsync`) and paged history (`DealRequestPageAsync`, `HistoryRequestPageAsync`, `HistoryRequestByLoginsAsync`, `HistoryRequestByGroupSymbolAsync`).
- **MT5 trade operations (14 operations)**: `TradeProfitAsync`, `TradeProfitExtAsync`, `TradeMarginCheckAsync`, `TradeMarginCheckExtAsync`, `TradeRateBuyAsync`, `TradeRateSellAsync`, `TradeAccountSetAsync`, `RequestGetAsync`, `RequestGetAllAsync`, and the dealer calls `DealerGetAsync`, `DealerStartAsync`, `DealerStopAsync`, `DealerAnswerAsync`, `DealerLockAsync`.
- **MT5 reports (14 operations)**: `DailyRequestAsync`, `DailyRequestLightAsync`, `DailyRequestByGroupAsync`, `DailyRequestLightByGroupAsync`, `DailyRequestByLoginsAsync`, `DailyRequestLightByLoginsAsync`, `SummaryGetAllAsync`, `SummaryGetAsync`, `SummaryCurrencyGetAsync`, `SummaryCurrencyPostAsync`, `ExposureGetAllAsync`, `ExposureGetAsync`, `ExposureCurrencyGetAsync` and `ExposureCurrencyPostAsync`.
- **MT5 communications (26 operations)**: mail (`MailRequestAsync`, `MailBodyRequestAsync`, `MailSendAsync`, `MailDeleteAsync`, `MailDeleteIdAsync`), news (`NewsRequestAsync`, `NewsBodyRequestAsync`, `NewsSendAsync`), logging (`LoggerServerRequestAsync`, `LoggerFlushAsync`, `LoggerOutAsync`, `LoggerOutStringAsync`), network (`NetworkAddressAsync`, `NetworkBytesReadAsync`, `NetworkBytesSentAsync`, `NetworkServerAsync`, `NetworkRescanAsync`), settings (`SettingGetAsync`, `SettingSetAsync`, `SettingDeleteAsync`), and `CustomCommandAsync`, `GeoResolveAsync`, `GeoResolveBatchAsync`, `LicenseCheckAsync`, `PasswordChangeAsync`, `ProxySetAsync`.
- **MT5 market data (13 operations)**: `ChartUpdateAsync`, `ChartDeleteAsync`, `ChartReplaceAsync`, `ChartSplitAsync`, `TickAddAsync`, `TickAddBatchAsync`, `TickAddStatAsync`, `TickHistoryAddAsync`, `TickHistoryReplaceAsync`, `TickHistoryRequestRawAsync`, `TickLastAsync`, `TickLastRawAsync`, `TickStatAsync`.
- **MT5 market insight (13 operations)**: `BookGetAsync`, `OnlineRequestAsync`, `OnlineGetAsync`, `OnlineDisconnectAsync`, `OnlineDisconnectBatchAsync`, `SelectedAddAsync`, `SelectedAddAllAsync`, `SelectedAddBatchAsync`, `SelectedDeleteAsync`, `SelectedDeleteAllAsync`, `SelectedDeleteBatchAsync`, `SelectedNextAsync`, `SelectedShiftAsync`.
- **MT5 users (36 operations)**: accounts (`UserRequestAsync`, `UserRequestArrayAsync`, `UserRequestByLoginsAsync`, `UserGetAsync`, `UserGetByGroupAsync`, `UserGetByLoginsAsync`, `UserRecordAsync`, `UserAccountGetAsync`, `UserAccountGetByGroupAsync`, `UserAccountGetByLoginsAsync`, `UserAccountRequestAsync`, `UserAccountRequestArrayAsync`, `UserAccountRequestByLoginsAsync`), writes (`UserAddAsync`, `UserUpdateAsync`, `UserUpdateBatchAsync`, `UserDeleteAsync`, `UserDeleteBatchAsync`, `UserPasswordChangeAsync`, `UserPasswordCheckAsync`), certificates (`UserCertGetAsync`, `UserCertUpdateAsync`, `UserCertDeleteAsync`, `UserCertConfirmAsync`), maintenance (`UserBalanceCheckAsync`, `UserBalanceCheckBatchAsync`, `UserExternalGetAsync`, `UserExternalRequestAsync`, `UserExternalSyncAsync`, `UserGroupAsync`, `UserLoginsAsync`) and notifications (`EmailSendAsync`, `MessengerSendAsync`, `MessengerVerifyPhoneAsync`, `NotificationsSendAsync`).
- **MT5 configuration, groups and symbols (11 + 3 + 3 operations)**: `GroupUpdateAsync`, `GroupUpdateBatchAsync`, `LeverageRequestAsync`, `LeverageRequestArrayAsync`, `LeverageGetAsync`, `PluginGetAsync`, `PluginUpdateAsync`, `TimeServerRequestAsync`, `SymbolRequestAsync`, `SymbolExistAsync`, `SymbolUpdateBatchAsync`; `GroupGetAsync`, `GroupRequestAsync`, `GroupRecordAsync`; `SymbolGetAsync`, `SymbolUpdateAsync`, `SymbolRecordAsync`; `ManagerCurrentAsync`; `GroupRequestArrayAsync`, `SymbolRequestArrayAsync`.
- **MT4 dealer and reporting operations (10)**: `SummaryGetAllAsync()`, `SummaryGetAsync(symbol)`, `SummaryGetByCountAsync(count)`, `SummaryGetByTypeAsync(secType)` (each `MT4SymbolSummary`), `SummaryCurrencyAsync(maxChars)`, `ExposureGetAsync()` / `ExposureValueGetAsync(currency)` (`MT4ExposureValue`), `TradeCalcProfitAsync(MT4TradeCalcProfitRequest)` (`double`), and the log-level switches `LogsModeAsync(MT4LogsModeRequest)` / `LogsOutAsync(MT4LogsOutRequest)`.

### Changed

- `spec/v2.json` regenerated from the live v2 document (443 operations) with the 13 MT4 x86-sidecar operations carried over from the previous spec, because that build does not compile them — the facade keeps its full surface. The endpoint facades and the DTOs are regenerated from it (456 operations).
- Timeouts of the new operations follow the server's `X-Request-Timeout` defaults (5–60 s), as for the existing ones; the client-side wait is still sized from them.

## 0.4.0

Parity of the v2 surface: the SDK exposes the v2 contract as it stands after the server-side rework — every MT5 back-office area, the MT4 configuration operations that came back, and one naming scheme for both platforms. MT5 grows from 14 to 59 operations, MT4 from 160 to 165; the v2 document has 224 operations.

### Breaking

- **MT5 method names now follow the platform's own names**, as they do on MT4: `ServerTimeAsync` → `TimeServerAsync`, `OrderByGroupAsync` → `OrderGetByGroupAsync`, `DealByGroupAsync` → `DealRequestByGroupAsync`, `PositionByGroupAsync` → `PositionRequestByGroupAsync`. Pages, arguments and return types are unchanged.
- **MT4 `GroupRecordUpdateAsync(group, body)` is gone.** Group configuration is changed with `CfgUpdateGroupAsync(MT4GroupUpdate body)`, which takes the group name in the body (`Group`) and answers `bool`. `UserRecordUpdateAsync` keeps its name but no longer takes a `login` argument — the login is in the body (`MT4UserUpdate.Login`) — and answers `bool`. Both request bodies carry only the fields that are set; an empty body is refused by the server with `ApiError.Code` = `Validation`.
- **MT4 `SymbolsGroupsGetAsync` is gone**: the full symbol list is `SymbolsGetAllAsync()` and one symbol is `SymbolsGetAllBySymbolAsync(symbol)`; both return `MT4SymbolConfig`. The old group records are `CfgRequestSymbolGroupAsync()`.
- **`MT4Endpoints.ManagerCommonAsync()` now returns `MT4CommonShort`** (the compact server description); the full record moved to the new `ManagerCommonExAsync()`. The old full-record behaviour is therefore a rename: call `ManagerCommonExAsync()` where the full `MT4Common` is needed.
- **`MT5Endpoints.TicksHistoryAsync` requires `from`.** The window has no implicit start any more; pass the earliest timestamp of interest.
- **SignalR connection-status handler renamed by platform**: `OnConnectionStatus` → `OnMT4ConnectionStatus` on `MT4V2SignalRClient` and `OnMT5ConnectionStatus` on `MT5V2SignalRClient`. The payloads (`ConnectionStatusPayload`, `MT5ConnectionStatusPayload`) are unchanged; the hubs push `OnMT4ConnectionStatus` / `OnMT5ConnectionStatus`, and there is no shared `OnConnectionStatus` event.

### Added

- **MT5 back-office surface** — 45 new operations, all on `MT5Endpoints`:
  - clients: `ClientAddAsync`, `ClientRequestAsync`, `ClientDeleteAsync`, `ClientUserAddAsync`;
  - deals: `DealRequestAsync(login, from, to)`, `DealRequestByGroupSymbolAsync(mask, symbol)`, `DealRequestByLoginsAsync(logins)`, `DealRequestByTicketsGetAsync(tickets)` (query) and `DealRequestByTicketsPostAsync(tickets)` (body, for long lists), `DealRequestByTicketAsync(ticket)`, `DealUpdateAsync`, `DealDeleteBatchAsync(tickets)`;
  - dealer: `DealerBalanceAsync`, `DealerBalanceRawAsync`, `DealerSendAsync`;
  - orders: `OrderRequestByGroupAsync`, `OrderRequestByGroupSymbolAsync`, `OrderRequestByTicketsAsync`, `OrderGetAsync(ticket)`, `OrderGetByLoginsAsync`, `OrderGetBySymbolAsync`, `OrderGetByTicketsAsync`, `OrderDeleteBatchAsync(tickets)`;
  - positions: `PositionGetAsync(login)`, `PositionGetByLoginsAsync`, `PositionGetBySymbolAsync`, `PositionGetByTicketsAsync`, `PositionDeleteBatchAsync(tickets)`;
  - history: `HistoryRequestAsync(login, from, to)`, `HistoryRequestByGroupAsync(mask)`, `HistoryRequestByTicketsAsync(tickets)`;
  - groups: `GroupRequestAsync(group)` next to `GroupGetAsync(group)` (the cached variant), `GroupRequestArrayAsync(mask)`; `GroupRecordAsync(group, body)` remains the JSON Merge Patch update;
  - users: `UserRequestAsync`, `UserGetByGroupAsync`, `UserGetByLoginsAsync`, `UserUpdateAsync(MT5UserUpdate body, login)`, `UserAddAsync`, `UserDeleteAsync`, `UserAccountGetAsync` / `UserAccountRequestAsync` (cached and live account state), `UserPasswordChangeAsync`, `UserPasswordCheckAsync`;
  - symbols: `SymbolRequestArrayAsync(mask)`, `SymbolUpdateAsync(symbol, MT5SymbolUpdate body)`.
- **MT5 `GroupGetAsync`** answers from the platform cache next to the live `GroupRequestAsync` — the same split as MT4.
- **MT4 configuration operations that came back**: `CfgRequestCommonAsync()`, `CfgRequestGroupAsync()`, `CfgRequestSymbolGroupAsync()`, `CfgUpdateGroupAsync`, `UsersGetAsync()`.
- **MT4 symbol subscription in the callback model**: `MT4V2SignalRClient.OnSymbolUpdate`, `SubscribeToSymbolsAsync()` and `UnsubscribeFromSymbolsAsync()` alongside the existing `StreamSymbolUpdatesAsync`. Subscriptions live until the connection closes.
- Ticket-list request bodies (batch deletes, `HistoryRequestByTickets`, `OrderRequestByTickets`, `DealRequestByTickets` POST) are now typed `IReadOnlyList<long>` instead of an untyped list.

### Changed

- `spec/v2.json` regenerated from the v2 document of the branch that carries the parity work (224 operations); the endpoint facades and the DTOs are regenerated from it. The MT4 operations of the x86 sidecar (plugins, mail, news, binary external commands, snapshots, sync) are still part of the spec, so the facade keeps its full surface.
- Every update body of MT4 (`MT4GroupUpdate`, `MT4UserUpdate`, `MT4CommonUpdate`, `MT4SymbolConfigUpdate`) uses nullable fields: the SDK sends only the fields that are set, so a change touches nothing else.
- The generator names a method after its path as before; when one path serves several HTTP methods, the verb is appended (`DealRequestByTicketsGetAsync` / `DealRequestByTicketsPostAsync`).
- Access rights of the changed MT4 and MT5 operations are checked by effect on the server (balance fix and symbol maintenance require update rights, `TradeTransaction` requires update, `DealRequestByTicket` requires order rights). No SDK change is needed, but a client whose role had only the old narrower right receives `Forbidden`.

## 0.3.4

Market data of MT5 v2 — historical bars and ticks over REST, live ticks over the hub — and batched ticks on both hubs. Additive: existing methods and signatures are unchanged.

### Added

- **MT5 chart history.** `MT5Endpoints.ChartRequestAsync(symbol, period, from, to, limit)` returns `MT5ChartBarPage`: `Bars` ordered by time ascending (each with `Time`, `DateTime`, `Open`, `High`, `Low`, `Close`, `TickVolume`, `Spread`, `Volume`), `Total` and `Truncated`. `period` is `MT5ChartPeriod` — `M1`, `M5`, `M15`, `M30`, `H1`, `H4` or `D1`; the server rejects `W1` and `MN1`. Times are the trading times of the trade server, not UTC. Coarser bars are aggregated by the server from its minute history, on the boundaries of the server's trading time.
- **MT5 tick history.** `MT5Endpoints.TicksHistoryAsync(symbol, from, to, limit)` returns `MT5TickPage`: `Ticks` ordered by time ascending (each with `TimeMsc`, `Time`, `DateTime`, `Bid`, `Ask`, `Last`, `Volume`, `VolumeExt`, `Flags`), `Total` and `Truncated`. Prices are returned as the platform holds them, without rescaling; `flags` names the set tick-kind bits, as in the streaming events. Without `from` the window starts at the beginning of the history, without `to` it ends at the current server time.
- **Live MT5 ticks.** `MT5V2SignalRClient` covers the hub's tick feed: `OnTick` (callback payload `MT5TickPayload` — `Symbol`, `Bid`, `Ask`, `Last`, `LastTime`, `VolumeExt`, `Flags`), `SubscribeToTicksAsync(symbol)` / `UnsubscribeFromTicksAsync(symbol)` for the callback model, and `StreamTicksAsync(symbol?)` for the stream model (`null` = every symbol). The trade platform is bound at connection time through the `tradePlatform` query parameter.
- **Batched ticks, MT5 v2 hub.** `MT5V2SignalRClient.OnTicksBatch` receives `MT5TicksBatchPayload` — `Symbol` plus `Ticks` (`MT5TickPayload`, oldest first, never empty). `SubscribeToTicksBatchAsync(symbol, intervalMs = 200, maxBatchSize = 200)` starts the feed; the server sends a batch when its oldest tick has waited `intervalMs` milliseconds or as soon as `maxBatchSize` ticks are buffered. `UnsubscribeFromTicksBatchAsync(symbol)` stops it.
- **Batched ticks, MT4 v2 hub.** The same three members on `MT4V2SignalRClient` with `TicksBatchPayload` (`Symbol` plus `Ticks` of `TickPayload`). Repeating the subscribe call for a symbol replaces the previous subscription, so a new interval and size take effect.
- `intervalMs` accepts 20..60000 and `maxBatchSize` 1..10000; any other value is refused with a `HubException`. A batched subscription receives no per-tick `OnTick` events, and it lives until the connection closes.

### Changed

- `spec/v2.json` refreshed from the live v2 document; the 13 MT4 operations of the x86 sidecar (plugins, mail, news, binary external commands, snapshots, sync) are carried over from the previous spec because that build does not compile them, so the facade keeps its full surface — 174 operations. The endpoint facade and the DTOs are regenerated from it.

### Dependencies

- `Microsoft.AspNetCore.SignalR.Client` 8.0.33, which clears GHSA-334f-vvp4-7g6p (High) in `Microsoft.AspNetCore.SignalR.Common` 8.0.10; the 8.0 line is patched in 8.0.32.

## 0.3.3

Regenerated from the WebAPI v2 specification of 05.10.2026; no change to the API surface or to the DTO types.

### Changed

- The XML documentation of `MT4Endpoints`, `MT5Endpoints` and the DTOs, and the specification header they come from, no longer name the server's internal library; the texts speak about the trading platform itself. Documentation only; no change in behaviour.

## 0.3.1

Regenerated from the WebAPI v2 specification of 03.10.2026; no change to the API surface or to the DTO types.

### Changed

- The MT4 enum fields of `MT4TradeTransaction` (`TradeTransactionType`, `TradeCommand`, `TradeRequestFlags`, used by `MT4Endpoints.TradeTransactionAsync` and `TradeCheckStopsAsync`) and `MT4UsersGroupOp.Command` now document the values the server accepts; the old XML documentation listed names such as `ModifyTrade` and `BalanceAdd` that the server does not know. Values are case-insensitive, and the numeric value is accepted too.
- An unknown value in `TradeTransactionType`, `TradeCommand` or `MT4UsersGroupOp.Command` is now refused by the server with `ApiError.Code` = `Validation`; until 03.10.2026 it was silently replaced by the enum's default. The behaviour belongs to the server, so it applies to every SDK version; check code that builds these values from user input.

### Documentation

- README: "What brokers do with it" — eight common back-office tasks (open positions of a group, trade stream, account creation, deposits and withdrawals, group and leverage changes, trade history, margin levels, symbol swaps), each with the SDK call that performs it; links to the product site, API reference and pricing.
- Package metadata: `PackageProjectUrl` is now <https://mywebapi.com> (the source stays under `RepositoryUrl`); the descriptions and tags of both packages name the compatible trading platforms (MetaTrader 4 and MetaTrader 5).

## 0.3.0

Made for servers that support request timeouts; an older server does not read the `X-Request-Timeout` header, and the SDK then works as before.

### Added

- **Request timeouts.** `CallOptions.RequestTimeout` (per call) and `CPluginWebApiClientOptions.RequestTimeout` (client-wide default) set the server-side deadline, 1–300 s, sent as the `X-Request-Timeout` header. Without them the server applies its default per operation: trade 5 s, read 10 s, change 15 s, history 30 s, maintenance 60 s; each method's XML documentation names its own.
- The client-side wait is sized from the server-side deadline: deadline + 30 s (the server may extend a deadline by up to 20 s while it connects to the platform), never less than `CPluginWebApiClientOptions.Timeout`, so the server's `Timeout` / `OutcomeUnknown` answer normally arrives before the client gives up. Every one of the 172 operations has a server-side deadline and honours the header, the x86-sidecar ones (plugins, mail, news, snapshots, sync, binary external commands) included. A client-side expiry of a change or a trade is an unknown outcome, like `OutcomeUnknown`.
- New error codes in `ApiError.Code` and `WebApiErrorCode`: `Timeout` (a read did not finish; safe to repeat), `OutcomeUnknown` (a change or trade did not finish and may still be applied; also the answer to a repeat whose `Idempotency-Key` is still running), `Busy` (refused before it was sent to the trading platform; safe to repeat).
- `ApiError.Outcome` (the `X-Request-Outcome` header: `timeout`, `unknown`, `not-started`, `in-progress`), `ApiError.AppliedRequestTimeout` (`X-Request-Timeout-Applied`), and the helpers `IsTimeout`, `IsOutcomeUnknown`, `IsBusy`, `IsInProgress`, `IsSafeToRetry`. Constants in `ApiErrorCodes` and `RequestOutcomes`.
- README section "Timeouts and retries": defaults, options, codes, recovery with `Idempotency-Key`.
- **PATCH methods now take the patch object.** The six JSON Merge Patch operations (`MT4Endpoints.GroupRecordAsync`, `SymbolConfigAsync`, `UserRecordAsync`; `MT5Endpoints.GroupRecordAsync`, `UserRecordAsync`, `SymbolRecordAsync`) accept `object body` — only the fields to change, e.g. `new { Leverage = 100 }`; in 0.2.x they sent no body at all. `ExternalCommandJSONAsync` takes the command as a `JsonNode`.

### Changed

- The SDK's `HttpClient` no longer has a fixed timeout; each request gets its own deadline as described above. `CPluginWebApiClientOptions.Timeout` is now the minimum wait per request, and `ListTradePlatformsAsync` honours it the same way. A client-side deadline still throws `TaskCanceledException` wrapping a `TimeoutException`.
- DI pipeline (`AddCPluginWebApiSdk`): the standard resilience handler's attempt timeout (10 s) and total timeout (30 s) cut deadlines longer than that short; they are now backstops sized to the longest deadline (300 s + 30 s), and the circuit breaker's sampling window follows (twice the attempt timeout). The retry policy additionally never retries a response whose `X-Request-Outcome` is `unknown` or `in-progress`. With `Timeout = Timeout.InfiniteTimeSpan` the DI pipeline still ends an attempt after 1 hour. Writes were, and remain, never retried automatically.
- `ApiConnection` passes the deadline to reading the response stream as well (net8.0).
- Options validation rejects a non-positive `Timeout` (other than `Timeout.InfiniteTimeSpan`) and a `RequestTimeout` outside 1–300 s.

### Breaking

- The PATCH methods listed above and `ExternalCommandJSONAsync` gained a required `body` parameter before `options`.

- **Flag sets are strings.** The API sends flag sets as the names of the set bits joined by `", "` (`"Enabled, Password"`, `"None"` when empty). The former enums (`UsersRights`, `GroupRights`, `TickRequestFlags`, `TradeActivationFlags`, `TradeModifyFlags`, `EnCommReasonFlags`, `EnExpirationFlags`, `EnFillingFlags`, `EnInstantFlags`, `EnMarginCalcFlags`, `EnMarginFlags`, `EnOrderFlags`, `EnPermissionsFlags`, `EnReportsFlags`, `EnRequestFlags`, `EnSwapFlags`, `EnTickFlags`, `EnTradeFlags`, `EnTradeRightsFlags`) numbered their members sequentially rather than by bit, so a combination of flags could not be represented correctly; the properties and the `flags` parameter of `TicksRequestAsync` are now `string?`.
- `WebApiErrorCode` gains `Timeout`, `OutcomeUnknown` and `Busy` before `Internal`, so the numeric value of `Internal` changes from 7 to 10. The wire format uses names and is unaffected; code compiled against 0.2.x must be recompiled.
- Clients of 0.2.x cannot parse an envelope carrying one of the new error codes and throw `JsonException` instead of `ApiError`. The server returns these codes under its default deadlines too, without any opt-in by the client, so upgrade once the server supports request timeouts.

## 0.2.1 and earlier

See the [tags](https://github.com/CPlugin/mywebapi.com-sdk-dotnet/tags) of this repository.
