using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using CPlugin.SaaSWebApi.Client.Auth;
using Microsoft.AspNetCore.SignalR.Client;

namespace CPlugin.SaaSWebApi.Client;

/// <summary>
/// Thin SignalR wrapper around <c>/hubs/mt4/v2</c>. REST siblings live on
/// <c>CPluginWebApiClient</c>; obtain instances via <c>client.Realtime.MT4(tradePlatform)</c>
/// to share the REST client's cached OAuth token, or construct standalone from
/// <see cref="MT4V2ClientOptions"/>.
/// </summary>
/// <remarks>
/// <para>Lifecycle:</para>
/// <list type="number">
///   <item><description>Construct — synchronous; resolves the auth path and pre-computes
///   the hub URL but does NOT open the connection.</description></item>
///   <item><description>Attach callback handlers (<see cref="OnTick"/> /
///   <see cref="OnMT4ConnectionStatus"/>) — allowed BEFORE <see cref="StartAsync"/>; queued
///   handlers are drained onto the connection before the handshake, so the server's
///   immediate post-handshake <c>OnMT4ConnectionStatus</c> push is never missed.</description></item>
///   <item><description><see cref="StartAsync"/> — opens the connection. The access token
///   is fetched via the provider on every (re)connect.</description></item>
///   <item><description>Consume streams with <c>await foreach</c>.</description></item>
///   <item><description><see cref="StopAsync"/> / <see cref="DisposeAsync"/>.</description></item>
/// </list>
/// <para>Reconnect: a lost connection is restored by itself (waits of 0 s, 2 s, 10 s and 30 s, then
/// every 30 s until <see cref="StopAsync"/>), each attempt with a fresh access token. Every active
/// <c>SubscribeTo*</c> call is repeated before <see cref="Reconnected"/> is raised, and a server stream
/// consumed with <c>await foreach</c> carries on over the new connection. Events that happened while
/// the connection was down are not replayed by the server — reconcile with the REST reads when
/// <see cref="Reconnected"/> fires. Pass <c>automaticReconnect: false</c> to opt out.</para>
/// <para>For static-token mode the client owns nothing extra. For client_credentials,
/// it owns the dedicated token-endpoint <see cref="HttpClient"/> (created on construction)
/// and disposes it on <see cref="DisposeAsync"/>. When created through the Realtime
/// accessor the token machinery belongs to the parent client and nothing extra is owned.</para>
/// </remarks>
public sealed class MT4V2SignalRClient : IAsyncDisposable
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

    /// <summary>Construct from <see cref="MT4V2ClientOptions"/>. Same discriminator as
    /// the REST client — set <see cref="MT4V2ClientOptions.Token"/> for static-token
    /// mode, or <c>ClientId/ClientSecret/IdentityUrl</c> for OAuth2 client_credentials.</summary>
    /// <param name="opts">Options.</param>
    /// <param name="configureConnection">Optional callback to mutate the
    /// <see cref="IHubConnectionBuilder"/> before <c>Build()</c> — pass a logging
    /// configurator, custom protocol, etc.</param>
    /// <param name="hubUrlOverride">Override the default <c>{BaseUrl}/hubs/mt4/v2</c>.</param>
    /// <param name="automaticReconnect">Restore a lost connection by itself (0 s, 2 s, 10 s, 30 s, then
    /// every 30 s until stopped), repeat the active subscriptions and keep server streams going.
    /// On by default; pass <c>false</c> to opt out.</param>
    public MT4V2SignalRClient(
        MT4V2ClientOptions opts,
        Action<IHubConnectionBuilder>? configureConnection = null,
        string? hubUrlOverride = null,
        bool automaticReconnect = true)
    {
        if (opts is null) throw new ArgumentNullException(nameof(opts));
        opts.Validate();
        TradePlatform = opts.TradePlatform;
        _hubUrl = BuildHubUrl(hubUrlOverride ?? (opts.BaseUrl!.TrimEnd('/') + "/hubs/mt4/v2"), opts.TradePlatform);

        Func<bool, CancellationToken, Task<string>> accessTokenFactory;
        if (opts.UsesStaticToken)
        {
            // ! Token is captured by value at construction. Refresh-on-401 is not
            // ! supported in static-token mode.
            var staticToken = opts.Token!;
            accessTokenFactory = (_, _) => Task.FromResult(staticToken);
            _ownedDisposables = Array.Empty<IDisposable>();
        }
        else
        {
            // * client_credentials path. We compose our own TokenCache + Discovery
            // *   + provider — same machinery the HTTP DelegatingHandler uses,
            // *   but exposed as a Func for SignalR's AccessTokenProvider.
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
    internal MT4V2SignalRClient(
        Func<bool, CancellationToken, Task<string>> accessTokenFactory,
        string baseUrl,
        Guid tradePlatform,
        Action<IHubConnectionBuilder>? configureConnection = null,
        string? hubUrlOverride = null,
        bool automaticReconnect = true)
    {
        TradePlatform = tradePlatform;
        _hubUrl = BuildHubUrl(hubUrlOverride ?? (baseUrl.TrimEnd('/') + "/hubs/mt4/v2"), tradePlatform);
        _ownedDisposables = Array.Empty<IDisposable>(); // parent owns the token machinery
        _session = NewSession(accessTokenFactory, configureConnection, automaticReconnect);
    }

    private HubSession NewSession(
        Func<bool, CancellationToken, Task<string>> accessTokenFactory,
        Action<IHubConnectionBuilder>? configureConnection,
        bool automaticReconnect) =>
        new(_hubUrl, accessTokenFactory, configureConnection, automaticReconnect,
            // * Default sink so stream-only consumers don't trigger the "no handler for
            //   OnMT4ConnectionStatus" warning (the server always pushes one after handshake).
            conn => conn.On("OnMT4ConnectionStatus", (ConnectionStatusPayload _) => { }));

    private static string BuildHubUrl(string baseHub, Guid tradePlatform)
    {
        // * URL: baseUrl/hubs/mt4/v2?tradePlatform={guid}. Append `&tradePlatform=…`
        // *   if the override already has a query string.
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

    /// <summary>Returns the underlying <see cref="HubConnection"/> for advanced use
    /// (manual <c>.On()</c>/<c>.InvokeAsync()</c> calls not covered by the typed
    /// helpers below). Throws if not started yet. Calls made on it directly are not
    /// remembered and are not repeated after a reconnect.</summary>
    public HubConnection GetConnection() => _session.GetConnection();

    private IDisposable Register(Func<HubConnection, IDisposable> attach) => _session.Register(attach);

    // ===== Callback-style handlers (registrable before StartAsync) =====

    /// <summary>Register a handler for server-pushed <c>OnTick</c> callbacks. Pair
    /// with <see cref="SubscribeToTicksAsync"/>. May be called before <see cref="StartAsync"/>.</summary>
    public IDisposable OnTick(Action<TickPayload> handler) =>
        Register(c => c.On("OnTick", handler));

    /// <summary>Register a handler for server-pushed <c>OnTicksBatch</c> callbacks — ticks of
    /// the symbols subscribed with <see cref="SubscribeToTicksBatchAsync"/>, collected into
    /// batches. A batched subscription receives no per-tick <see cref="OnTick"/> events.
    /// May be called before <see cref="StartAsync"/>.</summary>
    public IDisposable OnTicksBatch(Action<TicksBatchPayload> handler) =>
        Register(c => c.On("OnTicksBatch", handler));

    /// <summary>Register a handler for the <c>OnMT4ConnectionStatus</c> callback the server
    /// pushes right after the handshake completes. Attach BEFORE <see cref="StartAsync"/>
    /// to be guaranteed the initial push.</summary>
    public IDisposable OnMT4ConnectionStatus(Action<ConnectionStatusPayload> handler) =>
        Register(c => c.On("OnMT4ConnectionStatus", handler));

    /// <summary>Register a handler for server-pushed <c>OnSymbolUpdate</c> callbacks — symbol
    /// configuration of the bound platform added, changed or removed, for subscriptions made
    /// with <see cref="SubscribeToSymbolsAsync"/>. For the stream model use
    /// <see cref="StreamSymbolUpdatesAsync"/>. May be called before <see cref="StartAsync"/>.</summary>
    public IDisposable OnSymbolUpdate(Action<SymbolUpdatePayload> handler) =>
        Register(c => c.On("OnSymbolUpdate", handler));

    /// <summary>Register a handler for server-pushed <c>OnTicks</c> callbacks — ticks of every
    /// symbol of the platform, collected over 200 ms, for subscriptions made with
    /// <see cref="SubscribeToAllTicksAsync"/>. For the stream model use
    /// <see cref="StreamAllTicksAsync"/>. May be called before <see cref="StartAsync"/>.</summary>
    public IDisposable OnTicks(Action<TicksPayload> handler) =>
        Register(c => c.On("OnTicks", handler));

    /// <summary>Register a handler for server-pushed <c>OnTicksOHLC</c> callbacks — one candle per
    /// symbol that ticked, once per period, for subscriptions made with
    /// <see cref="SubscribeToTicksOhlcAsync"/>. May be called before <see cref="StartAsync"/>.</summary>
    public IDisposable OnTicksOhlc(Action<TicksOhlcPayload> handler) =>
        Register(c => c.On("OnTicksOHLC", handler));

    /// <summary>Register a handler for server-pushed <c>OnMarginUpdate</c> callbacks — margin-level
    /// snapshots of the accounts, once per second, for subscriptions made with
    /// <see cref="SubscribeToMarginUpdatesAsync"/>. May be called before <see cref="StartAsync"/>.</summary>
    public IDisposable OnMarginUpdate(Action<MarginUpdatesPayload> handler) =>
        Register(c => c.On("OnMarginUpdate", handler));

    /// <summary>Register a handler for server-pushed <c>OnOnlineUpdate</c> callbacks — an account
    /// went online or offline, for subscriptions made with <see cref="SubscribeToOnlineUpdatesAsync"/>.
    /// May be called before <see cref="StartAsync"/>.</summary>
    public IDisposable OnOnlineUpdate(Action<OnlineUpdatePayload> handler) =>
        Register(c => c.On("OnOnlineUpdate", handler));

    public Task SubscribeToTicksAsync(string symbol, CancellationToken ct = default) =>
        _session.SubscribeAsync($"Ticks:{symbol}", "SubscribeToTicks", new object?[] { symbol }, true, ct);

    public Task UnsubscribeFromTicksAsync(string symbol, CancellationToken ct = default) =>
        _session.UnsubscribeAsync($"Ticks:{symbol}", "UnsubscribeFromTicks", new object?[] { symbol }, ct);

    /// <summary>Subscribe to ticks of one symbol as batches for the callback model (see
    /// <see cref="OnTicksBatch"/>). The server sends a batch when its oldest tick has waited
    /// <paramref name="intervalMs"/> milliseconds or as soon as <paramref name="maxBatchSize"/>
    /// ticks are buffered. A batched subscription receives no per-tick
    /// <see cref="OnTick"/> events; repeating the call for the same symbol replaces the
    /// previous subscription, so the new interval and size take effect. Subscriptions live
    /// until the connection closes. Requires a started connection.</summary>
    /// <param name="symbol">Symbol to receive ticks for.</param>
    /// <param name="intervalMs">Longest time a tick may wait for its batch, in milliseconds:
    /// 20..60000, default 200. The server rejects any other value.</param>
    /// <param name="maxBatchSize">Maximum ticks per message: 1..10000, default 200.
    /// Reaching it sends the batch at once. The server rejects any other value.</param>
    /// <param name="ct">Cancellation token.</param>
    public Task SubscribeToTicksBatchAsync(
        string symbol,
        int intervalMs = 200,
        int maxBatchSize = 200,
        CancellationToken ct = default) =>
        _session.SubscribeAsync($"TicksBatch:{symbol}", "SubscribeToTicksBatch",
            new object?[] { symbol, intervalMs, maxBatchSize }, true, ct);

    /// <summary>Subscribe to symbol-configuration changes of the bound platform for the
    /// callback model (see <see cref="OnSymbolUpdate"/>); every change arrives as one
    /// <c>OnSymbolUpdate</c> event. Subscriptions live until the connection closes.
    /// Use <see cref="StreamSymbolUpdatesAsync"/> for the stream model. Requires a started
    /// connection.</summary>
    public Task SubscribeToSymbolsAsync(CancellationToken ct = default) =>
        _session.SubscribeAsync("Symbols", "SubscribeToSymbols", Array.Empty<object?>(), true, ct);

    /// <summary>Stop the symbol-configuration subscription made with
    /// <see cref="SubscribeToSymbolsAsync"/>. Tick subscriptions are not affected.
    /// Requires a started connection.</summary>
    public Task UnsubscribeFromSymbolsAsync(CancellationToken ct = default) =>
        _session.UnsubscribeAsync("Symbols", "UnsubscribeFromSymbols", Array.Empty<object?>(), ct);

    /// <summary>Stop the batched subscription of this connection for the given symbol
    /// made with <see cref="SubscribeToTicksBatchAsync"/>. Ticks of other symbols and the
    /// per-tick subscriptions are not affected. Requires a started connection.</summary>
    /// <param name="symbol">Symbol passed to <see cref="SubscribeToTicksBatchAsync"/>.</param>
    /// <param name="ct">Cancellation token.</param>
    public Task UnsubscribeFromTicksBatchAsync(string symbol, CancellationToken ct = default) =>
        _session.UnsubscribeAsync($"TicksBatch:{symbol}", "UnsubscribeFromTicksBatch", new object?[] { symbol }, ct);

    /// <summary>Subscribe to ticks of every symbol of the platform for the callback model (see
    /// <see cref="OnTicks"/>); the server collects them and sends one event every 200 ms. Repeating
    /// the call replaces the previous subscription. Requires a started connection.</summary>
    public Task SubscribeToAllTicksAsync(CancellationToken ct = default) =>
        _session.SubscribeAsync("AllTicks", "SubscribeToAllTicks", Array.Empty<object?>(), true, ct);

    /// <summary>Stop the subscription made with <see cref="SubscribeToAllTicksAsync"/>. Requires a
    /// started connection.</summary>
    public Task UnsubscribeFromAllTicksAsync(CancellationToken ct = default) =>
        _session.UnsubscribeAsync("AllTicks", "UnsubscribeFromAllTicks", Array.Empty<object?>(), ct);

    /// <summary>Subscribe to OHLC candles for the callback model (see <see cref="OnTicksOhlc"/>): one
    /// event per period with a candle for every symbol that ticked. Repeating the call replaces the
    /// previous subscription, so a new period takes effect. Requires a started connection.</summary>
    /// <param name="periodSeconds">Candle length in seconds: 1..60, default 60. Any other value is
    /// refused before a call is made, as the server would refuse it.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="periodSeconds"/> is outside 1..60.</exception>
    public Task SubscribeToTicksOhlcAsync(int periodSeconds = 60, CancellationToken ct = default)
    {
        if (periodSeconds is < 1 or > 60)
            throw new ArgumentOutOfRangeException(nameof(periodSeconds), periodSeconds, "periodSeconds must be 1..60.");
        return _session.SubscribeAsync("TicksOhlc", "SubscribeToTicksOHLC", new object?[] { periodSeconds }, true, ct);
    }

    /// <summary>Stop the subscription made with <see cref="SubscribeToTicksOhlcAsync"/>. Requires a
    /// started connection.</summary>
    public Task UnsubscribeFromTicksOhlcAsync(CancellationToken ct = default) =>
        _session.UnsubscribeAsync("TicksOhlc", "UnsubscribeFromTicksOHLC", Array.Empty<object?>(), ct);

    /// <summary>Subscribe to margin-level snapshots of the accounts of the platform for the callback
    /// model (see <see cref="OnMarginUpdate"/>); one event per second. Repeating the call replaces the
    /// previous subscription. Requires a started connection.</summary>
    public Task SubscribeToMarginUpdatesAsync(CancellationToken ct = default) =>
        _session.SubscribeAsync("MarginUpdates", "SubscribeToMarginUpdates", Array.Empty<object?>(), true, ct);

    /// <summary>Stop the subscription made with <see cref="SubscribeToMarginUpdatesAsync"/>. Requires
    /// a started connection.</summary>
    public Task UnsubscribeFromMarginUpdatesAsync(CancellationToken ct = default) =>
        _session.UnsubscribeAsync("MarginUpdates", "UnsubscribeFromMarginUpdates", Array.Empty<object?>(), ct);

    /// <summary>Subscribe to accounts going online or offline for the callback model (see
    /// <see cref="OnOnlineUpdate"/>). Repeating the call replaces the previous subscription.
    /// Requires a started connection.</summary>
    public Task SubscribeToOnlineUpdatesAsync(CancellationToken ct = default) =>
        _session.SubscribeAsync("OnlineUpdates", "SubscribeToOnlineUpdates", Array.Empty<object?>(), true, ct);

    /// <summary>Stop the subscription made with <see cref="SubscribeToOnlineUpdatesAsync"/>. Requires
    /// a started connection.</summary>
    public Task UnsubscribeFromOnlineUpdatesAsync(CancellationToken ct = default) =>
        _session.UnsubscribeAsync("OnlineUpdates", "UnsubscribeFromOnlineUpdates", Array.Empty<object?>(), ct);

    // ===== Stream-style helpers =====

    /// <summary>Returns an <see cref="IAsyncEnumerable{T}"/> of ticks. When
    /// <paramref name="symbol"/> is <c>null</c>, every symbol's ticks flow through.</summary>
    public IAsyncEnumerable<TickPayload> StreamTicksAsync(string? symbol = null, CancellationToken ct = default) =>
        // ! SignalR does not apply C# default parameter values: the hub method is always invoked with its
        //   one argument, null for "every symbol".
        _session.StreamAsync<TickPayload>("StreamTicks", new object?[] { symbol }, ct);

    /// <summary>Returns an <see cref="IAsyncEnumerable{T}"/> of the ticks of every symbol of the
    /// platform — the stream twin of <see cref="SubscribeToAllTicksAsync"/>. The stream carries on
    /// after a reconnect; ticks of the gap are not replayed.</summary>
    public IAsyncEnumerable<TickPayload> StreamAllTicksAsync(CancellationToken ct = default) =>
        _session.StreamAsync<TickPayload>("StreamAllTicks", Array.Empty<object?>(), ct);

    public IAsyncEnumerable<MarginCallPayload> StreamMarginCallUpdatesAsync(CancellationToken ct = default) =>
        _session.StreamAsync<MarginCallPayload>("StreamMarginCallUpdates", Array.Empty<object?>(), ct);

    public IAsyncEnumerable<TradeUpdatePayload> StreamTradesAsync(CancellationToken ct = default) =>
        _session.StreamAsync<TradeUpdatePayload>("StreamTrades", Array.Empty<object?>(), ct);

    public IAsyncEnumerable<UserUpdatePayload> StreamUserUpdatesAsync(CancellationToken ct = default) =>
        _session.StreamAsync<UserUpdatePayload>("StreamUserUpdates", Array.Empty<object?>(), ct);

    public IAsyncEnumerable<SymbolUpdatePayload> StreamSymbolUpdatesAsync(CancellationToken ct = default) =>
        _session.StreamAsync<SymbolUpdatePayload>("StreamSymbolUpdates", Array.Empty<object?>(), ct);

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
