using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using CPlugin.SaaSWebApi.Client.Auth;
using Microsoft.AspNetCore.SignalR.Client;

namespace CPlugin.SaaSWebApi.Client;

/// <summary>
/// Thin SignalR wrapper around <c>/hubs/mt5/v2</c> (hub <c>MT5V2</c>). Obtain instances via
/// <c>client.Realtime.MT5(tradePlatform)</c> to share the REST client's cached OAuth token,
/// or construct standalone from <see cref="MT4V2ClientOptions"/> (same credential shapes).
/// </summary>
/// <remarks>
/// <para>Same lifecycle as <see cref="MT4V2SignalRClient"/>: construct → attach handlers
/// (allowed before <see cref="StartAsync"/>; queued handlers are drained onto the connection
/// before the handshake) → <see cref="StartAsync"/> → consume → <see cref="StopAsync"/> /
/// <see cref="DisposeAsync"/>.</para>
/// <para>Server contract (<c>MT5V2</c> hub): callbacks <c>OnMT5ConnectionStatus</c>, <c>OnTick</c>,
/// <c>OnTicksBatch</c> and the record feeds — users (<c>OnUser</c>), deals (<c>OnDeal</c>,
/// <c>OnDealClean</c>), orders (<c>OnOrder</c>, <c>OnOrderClean</c>, <c>OnOrderSync</c>), positions
/// (<c>OnPosition</c>, <c>OnPositionClean</c>, <c>OnPositionSync</c>) and symbols (<c>OnSymbol</c>,
/// <c>OnSymbolSync</c>); streams <c>StreamTicks</c> and <c>StreamMarginCallUpdates</c>; the matching
/// <c>SubscribeTo*</c> / <c>UnsubscribeFrom*</c> hub methods. The trade platform is bound by the
/// connection's <c>tradePlatform</c> query parameter.</para>
/// <para>Reconnect: a lost connection is restored by itself (waits of 0 s, 2 s, 10 s and 30 s, then
/// every 30 s until <see cref="StopAsync"/>), each attempt with a fresh access token. Every active
/// <c>SubscribeTo*</c> call is repeated before <see cref="Reconnected"/> is raised, and a server stream
/// consumed with <c>await foreach</c> carries on over the new connection. Events that happened while
/// the connection was down are not replayed by the server — reconcile with the REST reads when
/// <see cref="Reconnected"/> fires. Pass <c>automaticReconnect: false</c> to opt out.</para>
/// </remarks>
public sealed class MT5V2SignalRClient : IAsyncDisposable
{
    private readonly string _hubUrl;
    private readonly IDisposable[] _ownedDisposables;

    // * Connection, handler queue, subscription record and stream continuation live in the session.
    private readonly HubSession _session;

    /// <summary>The trade platform GUID bound to this client.</summary>
    public Guid TradePlatform { get; }

    /// <summary>Fully-qualified hub URL, including the <c>tradePlatform</c> query parameter.</summary>
    internal string HubUrl => _hubUrl;

    /// <summary>Raised when the connection is lost and the client starts trying to restore it.
    /// The argument is the error that dropped the connection, if any.</summary>
    public event Func<Exception?, Task>? Reconnecting
    {
        add => _session.Reconnecting += value;
        remove => _session.Reconnecting -= value;
    }

    /// <summary>Raised after the connection is restored and every active subscription has been
    /// repeated. Events that happened while the connection was down are NOT replayed by the
    /// server: use this notification to reconcile with the REST reads.</summary>
    public event Func<Task>? Reconnected
    {
        add => _session.Reconnected += value;
        remove => _session.Reconnected -= value;
    }

    /// <summary>Raised when the connection is closed for good: after <see cref="StopAsync"/>,
    /// or after a lost connection when automatic reconnect is switched off.</summary>
    public event Func<Exception?, Task>? Closed
    {
        add => _session.Closed += value;
        remove => _session.Closed -= value;
    }

    /// <summary>Raised when the server refuses to restore one subscription after a reconnect
    /// (for example a symbol that no longer exists). The other subscriptions are still restored.</summary>
    public event Func<SubscriptionReplayFailure, Task>? SubscriptionReplayFailed
    {
        add => _session.SubscriptionReplayFailed += value;
        remove => _session.SubscriptionReplayFailed -= value;
    }

    /// <summary>Waits between reconnect attempts; <c>null</c> means 0 s, 2 s, 10 s, 30 s and then
    /// every 30 s. Settable so tests need not wait for the real delays.</summary>
    internal IReadOnlyList<TimeSpan>? ReconnectSchedule
    {
        get => _session.ReconnectSchedule;
        set => _session.ReconnectSchedule = value;
    }

    /// <summary>Construct from <see cref="MT4V2ClientOptions"/> (same credential shapes as
    /// the sibling hub client — static token or client_credentials).</summary>
    /// <param name="opts">Options.</param>
    /// <param name="configureConnection">Optional callback to mutate the
    /// <see cref="IHubConnectionBuilder"/> before <c>Build()</c>.</param>
    /// <param name="hubUrlOverride">Override the default <c>{BaseUrl}/hubs/mt5/v2</c>.</param>
    /// <param name="automaticReconnect">Restore a lost connection by itself (0 s, 2 s, 10 s, 30 s, then
    /// every 30 s until stopped), repeat the active subscriptions and keep server streams going.
    /// On by default; pass <c>false</c> to opt out.</param>
    public MT5V2SignalRClient(
        MT4V2ClientOptions opts,
        Action<IHubConnectionBuilder>? configureConnection = null,
        string? hubUrlOverride = null,
        bool automaticReconnect = true)
    {
        if (opts is null) throw new ArgumentNullException(nameof(opts));
        opts.Validate();
        TradePlatform = opts.TradePlatform;
        _hubUrl = BuildHubUrl(hubUrlOverride ?? (opts.BaseUrl!.TrimEnd('/') + "/hubs/mt5/v2"), opts.TradePlatform);

        Func<bool, CancellationToken, Task<string>> accessTokenFactory;
        if (opts.UsesStaticToken)
        {
            // ! Token captured by value; no refresh in static-token mode.
            var staticToken = opts.Token!;
            accessTokenFactory = (_, _) => Task.FromResult(staticToken);
            _ownedDisposables = Array.Empty<IDisposable>();
        }
        else
        {
            var tokenHttp = new HttpClient();
            var discovery = new OidcDiscoveryClient(tokenHttp, opts.IdentityUrl!);
            var tokenCache = new TokenCache(skew: TimeSpan.FromSeconds(60));
            var provider = new ClientAccessTokenProvider(
                tokenCache, discovery, tokenHttp,
                opts.ClientId!, opts.ClientSecret!, opts.Scopes);
            accessTokenFactory = provider.GetAccessTokenAsync;
            _ownedDisposables = new IDisposable[] { tokenHttp };
        }

        _session = NewSession(accessTokenFactory, configureConnection, automaticReconnect);
    }

    /// <summary>Injected-provider constructor used by <c>CPluginWebApiClient.Realtime</c> —
    /// shares the parent client's token cache, so REST and SignalR use one bearer.</summary>
    internal MT5V2SignalRClient(
        Func<bool, CancellationToken, Task<string>> accessTokenFactory,
        string baseUrl,
        Guid tradePlatform,
        Action<IHubConnectionBuilder>? configureConnection = null,
        string? hubUrlOverride = null,
        bool automaticReconnect = true)
    {
        TradePlatform = tradePlatform;
        _hubUrl = BuildHubUrl(hubUrlOverride ?? (baseUrl.TrimEnd('/') + "/hubs/mt5/v2"), tradePlatform);
        _ownedDisposables = Array.Empty<IDisposable>(); // parent owns the token machinery
        _session = NewSession(accessTokenFactory, configureConnection, automaticReconnect);
    }

    private HubSession NewSession(
        Func<bool, CancellationToken, Task<string>> accessTokenFactory,
        Action<IHubConnectionBuilder>? configureConnection,
        bool automaticReconnect) =>
        new(_hubUrl, accessTokenFactory, configureConnection, automaticReconnect,
            // * Default sink so stream-only consumers don't trigger the "no handler for
            //   OnMT5ConnectionStatus" warning (the server always pushes one after handshake).
            conn => conn.On("OnMT5ConnectionStatus", (MT5ConnectionStatusPayload _) => { }));

    private static string BuildHubUrl(string baseHub, Guid tradePlatform)
    {
        var sep = baseHub.Contains("?") ? '&' : '?';
        return $"{baseHub}{sep}tradePlatform={Uri.EscapeDataString(tradePlatform.ToString())}";
    }

    /// <summary>Open the SignalR connection. Idempotent — returns immediately if
    /// already connected; restarts the existing connection if it was stopped.
    /// Safe to call concurrently — starts are serialised internally.</summary>
    public Task StartAsync(CancellationToken ct = default) => _session.StartAsync(ct);

    /// <summary>Close the SignalR connection. Safe to call on a connection that was
    /// never started or has already been closed. Ends every stream and forgets the active
    /// subscriptions, so a later <see cref="StartAsync"/> begins from a clean connection.</summary>
    public Task StopAsync(CancellationToken ct = default) => _session.StopAsync(ct);

    /// <summary>Returns the underlying <see cref="HubConnection"/> for advanced use.
    /// Throws if not started yet. Calls made on it directly are not remembered and are not
    /// repeated after a reconnect.</summary>
    public HubConnection GetConnection() => _session.GetConnection();

    private IDisposable Register(Func<HubConnection, IDisposable> attach) => _session.Register(attach);

    // ===== Callback-style handlers (registrable before StartAsync) =====

    /// <summary>Register a handler for the <c>OnMT5ConnectionStatus</c> callback — the server
    /// pushes one right after the handshake and on every platform connection state change.
    /// Attach BEFORE <see cref="StartAsync"/> to be guaranteed the initial push.</summary>
    public IDisposable OnMT5ConnectionStatus(Action<MT5ConnectionStatusPayload> handler) =>
        Register(c => c.On("OnMT5ConnectionStatus", handler));

    /// <summary>Register a handler for server-pushed <c>OnMarginCall</c> callbacks.</summary>
    public IDisposable OnMarginCall(Action<MT5MarginCallPayload> handler) =>
        Register(c => c.On("OnMarginCall", handler));

    /// <summary>Register a handler for server-pushed <c>OnTick</c> callbacks — ticks of the
    /// symbols subscribed with <see cref="SubscribeToTicksAsync"/> and, for every symbol of the
    /// platform, with <see cref="SubscribeToAllTicksAsync"/>. The server pushes them
    /// only for the callback model; use <see cref="StreamTicksAsync"/> for the stream model.
    /// May be called before <see cref="StartAsync"/>, like the other handlers.</summary>
    public IDisposable OnTick(Action<MT5TickPayload> handler) =>
        Register(c => c.On("OnTick", handler));

    /// <summary>Register a handler for server-pushed <c>OnTicksBatch</c> callbacks — ticks of
    /// the symbols subscribed with <see cref="SubscribeToTicksBatchAsync"/>, collected into
    /// batches. A batched subscription receives no per-tick <see cref="OnTick"/> events.
    /// May be called before <see cref="StartAsync"/>, like the other handlers.</summary>
    public IDisposable OnTicksBatch(Action<MT5TicksBatchPayload> handler) =>
        Register(c => c.On("OnTicksBatch", handler));

    /// <summary>Register a handler for <c>OnUser</c> — an account record added, changed, deleted,
    /// archived or restored, for subscriptions made with <see cref="SubscribeToUsersAsync"/>.
    /// The payload carries no passwords, one-time-password secrets or MQID.</summary>
    public IDisposable OnUser(Action<MT5UserUpdatePayload> handler) =>
        Register(c => c.On("OnUser", handler));

    /// <summary>Register a handler for <c>OnDeal</c> — a deal added, changed or deleted, for
    /// subscriptions made with <see cref="SubscribeToDealsAsync"/>.</summary>
    public IDisposable OnDeal(Action<MT5DealUpdatePayload> handler) =>
        Register(c => c.On("OnDeal", handler));

    /// <summary>Register a handler for <c>OnDealClean</c> — all cached deals of one account were
    /// dropped; forget what you hold for that login until fresh <see cref="OnDeal"/> events arrive.</summary>
    public IDisposable OnDealClean(Action<MT5CleanPayload> handler) =>
        Register(c => c.On("OnDealClean", handler));

    /// <summary>Register a handler for <c>OnOrder</c> — an order added, changed or deleted, for
    /// subscriptions made with <see cref="SubscribeToOrdersAsync"/>.</summary>
    public IDisposable OnOrder(Action<MT5OrderUpdatePayload> handler) =>
        Register(c => c.On("OnOrder", handler));

    /// <summary>Register a handler for <c>OnOrderClean</c> — all cached orders of one account were
    /// dropped; forget what you hold for that login until fresh <see cref="OnOrder"/> events arrive.</summary>
    public IDisposable OnOrderClean(Action<MT5CleanPayload> handler) =>
        Register(c => c.On("OnOrderClean", handler));

    /// <summary>Register a handler for <c>OnOrderSync</c> — the trade server finished pushing the
    /// full order snapshot; your view of the orders is complete from this point on.</summary>
    public IDisposable OnOrderSync(Action<MT5SyncPayload> handler) =>
        Register(c => c.On("OnOrderSync", handler));

    /// <summary>Register a handler for <c>OnPosition</c> — a position opened, changed or closed, for
    /// subscriptions made with <see cref="SubscribeToPositionsAsync"/>. A closed position arrives as
    /// a delete with zeroed volume and open price.</summary>
    public IDisposable OnPosition(Action<MT5PositionUpdatePayload> handler) =>
        Register(c => c.On("OnPosition", handler));

    /// <summary>Register a handler for <c>OnPositionClean</c> — all cached positions of one account
    /// were dropped; forget what you hold for that login until fresh <see cref="OnPosition"/> events arrive.</summary>
    public IDisposable OnPositionClean(Action<MT5CleanPayload> handler) =>
        Register(c => c.On("OnPositionClean", handler));

    /// <summary>Register a handler for <c>OnPositionSync</c> — the trade server finished pushing the
    /// full position snapshot; your view of the positions is complete from this point on.</summary>
    public IDisposable OnPositionSync(Action<MT5SyncPayload> handler) =>
        Register(c => c.On("OnPositionSync", handler));

    /// <summary>Register a handler for <c>OnSymbol</c> — a symbol configuration added, changed or
    /// deleted, for subscriptions made with <see cref="SubscribeToSymbolsAsync"/>. Only the
    /// trading-relevant fields are pushed.</summary>
    public IDisposable OnSymbol(Action<MT5SymbolUpdatePayload> handler) =>
        Register(c => c.On("OnSymbol", handler));

    /// <summary>Register a handler for <c>OnSymbolSync</c> — the trade server finished pushing the
    /// full symbol snapshot; your view of the symbol list is complete from this point on.</summary>
    public IDisposable OnSymbolSync(Action<MT5SyncPayload> handler) =>
        Register(c => c.On("OnSymbolSync", handler));

    // ===== Hub methods =====
    // * Every SubscribeTo* is remembered and repeated after a reconnect; UnsubscribeFrom* removes the record.

    /// <summary>Subscribe to ticks of one symbol for the callback model (see
    /// <see cref="OnTick"/>). Requires a started connection.</summary>
    public Task SubscribeToTicksAsync(string symbol, CancellationToken ct = default) =>
        _session.SubscribeAsync($"Ticks:{symbol}", "SubscribeToTicks", new object?[] { symbol }, true, ct);

    /// <summary>Cancel a subscription made with <see cref="SubscribeToTicksAsync"/>.
    /// Requires a started connection.</summary>
    public Task UnsubscribeFromTicksAsync(string symbol, CancellationToken ct = default) =>
        _session.UnsubscribeAsync($"Ticks:{symbol}", "UnsubscribeFromTicks", new object?[] { symbol }, ct);

    /// <summary>Subscribe to ticks of every symbol of the platform for the callback model (see
    /// <see cref="OnTick"/>). Repeating the call replaces the previous all-symbol subscription;
    /// per-symbol subscriptions stay in place, and a symbol subscribed both ways is pushed once
    /// per subscription. Requires a started connection.</summary>
    public Task SubscribeToAllTicksAsync(CancellationToken ct = default) =>
        _session.SubscribeAsync("AllTicks", "SubscribeToAllTicks", Array.Empty<object?>(), true, ct);

    /// <summary>Cancel the subscription made with <see cref="SubscribeToAllTicksAsync"/>.
    /// Per-symbol subscriptions stay in place. Requires a started connection.</summary>
    public Task UnsubscribeFromAllTicksAsync(CancellationToken ct = default) =>
        _session.UnsubscribeAsync("AllTicks", "UnsubscribeFromAllTicks", Array.Empty<object?>(), ct);

    /// <summary>Subscribe to ticks of one symbol as batches for the callback model (see
    /// <see cref="OnTicksBatch"/>). The server sends a batch when its oldest tick has waited
    /// <paramref name="intervalMs"/> milliseconds or as soon as <paramref name="maxBatchSize"/>
    /// ticks are buffered. A batched subscription receives no per-tick
    /// <see cref="OnTick"/> events; subscribing twice to the same symbol keeps the first
    /// subscription and its policy. Requires a started connection.</summary>
    /// <param name="symbol">Instrument name as reported by the trade server.</param>
    /// <param name="intervalMs">Upper bound on how long a tick waits for its batch, in
    /// milliseconds: 20..60000, default 200. The server rejects any other value.</param>
    /// <param name="maxBatchSize">Upper bound on ticks per event: 1..10000, default 200.
    /// Reaching it sends the batch at once. The server rejects any other value.</param>
    /// <param name="ct">Cancellation token.</param>
    public Task SubscribeToTicksBatchAsync(
        string symbol,
        int intervalMs = 200,
        int maxBatchSize = 200,
        CancellationToken ct = default) =>
        // * replaceExisting is false: the server keeps the first subscription and its policy.
        _session.SubscribeAsync($"TicksBatch:{symbol}", "SubscribeToTicksBatch",
            new object?[] { symbol, intervalMs, maxBatchSize }, false, ct);

    /// <summary>Cancel a batched subscription made with
    /// <see cref="SubscribeToTicksBatchAsync"/>. Unsubscribing a symbol that is not
    /// subscribed does nothing. Requires a started connection.</summary>
    /// <param name="symbol">Symbol passed to <see cref="SubscribeToTicksBatchAsync"/>.</param>
    /// <param name="ct">Cancellation token.</param>
    public Task UnsubscribeFromTicksBatchAsync(string symbol, CancellationToken ct = default) =>
        _session.UnsubscribeAsync($"TicksBatch:{symbol}", "UnsubscribeFromTicksBatch", new object?[] { symbol }, ct);

    /// <summary>Subscribe to account changes of the platform (see <see cref="OnUser"/>).
    /// Requires a started connection.</summary>
    public Task SubscribeToUsersAsync(CancellationToken ct = default) =>
        _session.SubscribeAsync("Users", "SubscribeToUsers", Array.Empty<object?>(), true, ct);

    /// <summary>Cancel the subscription made with <see cref="SubscribeToUsersAsync"/>.</summary>
    public Task UnsubscribeFromUsersAsync(CancellationToken ct = default) =>
        _session.UnsubscribeAsync("Users", "UnsubscribeFromUsers", Array.Empty<object?>(), ct);

    /// <summary>Subscribe to deal changes of the platform (see <see cref="OnDeal"/> and
    /// <see cref="OnDealClean"/>). Requires a started connection.</summary>
    public Task SubscribeToDealsAsync(CancellationToken ct = default) =>
        _session.SubscribeAsync("Deals", "SubscribeToDeals", Array.Empty<object?>(), true, ct);

    /// <summary>Cancel the subscription made with <see cref="SubscribeToDealsAsync"/>.</summary>
    public Task UnsubscribeFromDealsAsync(CancellationToken ct = default) =>
        _session.UnsubscribeAsync("Deals", "UnsubscribeFromDeals", Array.Empty<object?>(), ct);

    /// <summary>Subscribe to order changes of the platform (see <see cref="OnOrder"/>,
    /// <see cref="OnOrderClean"/> and <see cref="OnOrderSync"/>). Requires a started connection.</summary>
    public Task SubscribeToOrdersAsync(CancellationToken ct = default) =>
        _session.SubscribeAsync("Orders", "SubscribeToOrders", Array.Empty<object?>(), true, ct);

    /// <summary>Cancel the subscription made with <see cref="SubscribeToOrdersAsync"/>.</summary>
    public Task UnsubscribeFromOrdersAsync(CancellationToken ct = default) =>
        _session.UnsubscribeAsync("Orders", "UnsubscribeFromOrders", Array.Empty<object?>(), ct);

    /// <summary>Subscribe to position changes of the platform (see <see cref="OnPosition"/>,
    /// <see cref="OnPositionClean"/> and <see cref="OnPositionSync"/>). Requires a started connection.</summary>
    public Task SubscribeToPositionsAsync(CancellationToken ct = default) =>
        _session.SubscribeAsync("Positions", "SubscribeToPositions", Array.Empty<object?>(), true, ct);

    /// <summary>Cancel the subscription made with <see cref="SubscribeToPositionsAsync"/>.</summary>
    public Task UnsubscribeFromPositionsAsync(CancellationToken ct = default) =>
        _session.UnsubscribeAsync("Positions", "UnsubscribeFromPositions", Array.Empty<object?>(), ct);

    /// <summary>Subscribe to symbol-configuration changes of the platform (see <see cref="OnSymbol"/>
    /// and <see cref="OnSymbolSync"/>). Requires a started connection.</summary>
    public Task SubscribeToSymbolsAsync(CancellationToken ct = default) =>
        _session.SubscribeAsync("Symbols", "SubscribeToSymbols", Array.Empty<object?>(), true, ct);

    /// <summary>Cancel the subscription made with <see cref="SubscribeToSymbolsAsync"/>.</summary>
    public Task UnsubscribeFromSymbolsAsync(CancellationToken ct = default) =>
        _session.UnsubscribeAsync("Symbols", "UnsubscribeFromSymbols", Array.Empty<object?>(), ct);

    // ===== Stream-style helpers =====

    /// <summary>Ticks of the bound trade platform as an <see cref="IAsyncEnumerable{T}"/>.
    /// When <paramref name="symbol"/> is <c>null</c>, every symbol's ticks flow through.
    /// The stream carries on after a reconnect; ticks of the gap are not replayed.</summary>
    public IAsyncEnumerable<MT5TickPayload> StreamTicksAsync(string? symbol = null, CancellationToken ct = default) =>
        symbol is null
            ? _session.StreamAsync<MT5TickPayload>("StreamTicks", Array.Empty<object?>(), ct)
            : _session.StreamAsync<MT5TickPayload>("StreamTicks", new object?[] { symbol }, ct);

    /// <summary>Margin-call updates for the bound trade platform as an
    /// <see cref="IAsyncEnumerable{T}"/>. The stream carries on after a reconnect.</summary>
    public IAsyncEnumerable<MT5MarginCallPayload> StreamMarginCallUpdatesAsync(CancellationToken ct = default) =>
        _session.StreamAsync<MT5MarginCallPayload>("StreamMarginCallUpdates", Array.Empty<object?>(), ct);

    // ===== Disposal =====

    public async ValueTask DisposeAsync()
    {
        await _session.DisposeAsync().ConfigureAwait(false);
        foreach (var d in _ownedDisposables)
        {
            try { d.Dispose(); } catch { /* best-effort */ }
        }
    }
}
