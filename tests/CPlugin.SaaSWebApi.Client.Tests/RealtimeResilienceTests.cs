using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using CPlugin.SaaSWebApi.Client;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.AspNetCore.SignalR.Client;
using Xunit;

namespace CPlugin.SaaSWebApi.Client.Tests;

// * Reconnect, subscription replay, stream continuation and the MT5 record feeds, against a real
//   SignalR hub in this process on a loopback port. The hub answers to the method names of the
//   production MT4 v2 / MT5 v2 hubs, keeps a log of every call per connection, and can drop the
//   connection on request — so a "reconnect" here is a genuine one, not a fake transport.

/// <summary>What the fake hub saw: one line per call, tagged with the connection that made it.</summary>
public sealed class HubLog
{
    public sealed record Entry(string ConnectionId, string Method, string Args);

    private readonly ConcurrentQueue<Entry> _entries = new();
    public IReadOnlyList<Entry> Entries => _entries.ToArray();
    public int Connections;
    public volatile string? RejectSymbol;

    public void Add(string connectionId, string method, string args = "") =>
        _entries.Enqueue(new Entry(connectionId, method, args));
}

public sealed class FakeHub : Hub
{
    private readonly HubLog _log;
    public FakeHub(HubLog log) => _log = log;

    public override Task OnConnectedAsync()
    {
        Interlocked.Increment(ref _log.Connections);
        return base.OnConnectedAsync();
    }

    private Task Record(string method, string args = "")
    {
        if (args.Length > 0 && args == _log.RejectSymbol) throw new HubException("rejected: " + args);
        _log.Add(Context.ConnectionId, method, args);
        return Task.CompletedTask;
    }

    public Task SubscribeToTicks(string symbol) => Record(nameof(SubscribeToTicks), symbol);
    public Task UnsubscribeFromTicks(string symbol) => Record(nameof(UnsubscribeFromTicks), symbol);
    public Task SubscribeToTicksBatch(string symbol, int intervalMs, int maxBatchSize) =>
        Record(nameof(SubscribeToTicksBatch), $"{symbol},{intervalMs},{maxBatchSize}");
    public Task UnsubscribeFromTicksBatch(string symbol) => Record(nameof(UnsubscribeFromTicksBatch), symbol);
    public Task SubscribeToAllTicks() => Record(nameof(SubscribeToAllTicks));
    public Task UnsubscribeFromAllTicks() => Record(nameof(UnsubscribeFromAllTicks));
    public Task SubscribeToTicksOHLC(int periodSeconds) => Record(nameof(SubscribeToTicksOHLC), periodSeconds.ToString());
    public Task UnsubscribeFromTicksOHLC() => Record(nameof(UnsubscribeFromTicksOHLC));
    public Task SubscribeToMarginUpdates() => Record(nameof(SubscribeToMarginUpdates));
    public Task UnsubscribeFromMarginUpdates() => Record(nameof(UnsubscribeFromMarginUpdates));
    public Task SubscribeToOnlineUpdates() => Record(nameof(SubscribeToOnlineUpdates));
    public Task UnsubscribeFromOnlineUpdates() => Record(nameof(UnsubscribeFromOnlineUpdates));
    public Task SubscribeToSymbols() => Record(nameof(SubscribeToSymbols));
    public Task UnsubscribeFromSymbols() => Record(nameof(UnsubscribeFromSymbols));
    public Task SubscribeToUsers() => Record(nameof(SubscribeToUsers));
    public Task UnsubscribeFromUsers() => Record(nameof(UnsubscribeFromUsers));
    public Task SubscribeToDeals() => Record(nameof(SubscribeToDeals));
    public Task UnsubscribeFromDeals() => Record(nameof(UnsubscribeFromDeals));
    public Task SubscribeToOrders() => Record(nameof(SubscribeToOrders));
    public Task UnsubscribeFromOrders() => Record(nameof(UnsubscribeFromOrders));
    public Task SubscribeToPositions() => Record(nameof(SubscribeToPositions));
    public Task UnsubscribeFromPositions() => Record(nameof(UnsubscribeFromPositions));

    /// <summary>Closes this connection from the server side, as a network failure would.</summary>
    public Task Drop()
    {
        Context.Abort();
        return Task.CompletedTask;
    }

    /// <summary>Pushes a raw JSON payload to the caller under the given event name.</summary>
    public Task Emit(string eventName, string json)
    {
        using var doc = JsonDocument.Parse(json);
        return Clients.Caller.SendAsync(eventName, doc.RootElement.Clone());
    }

    public async IAsyncEnumerable<int> StreamTicks(string? symbol, [EnumeratorCancellation] CancellationToken ct)
    {
        _log.Add(Context.ConnectionId, nameof(StreamTicks), symbol ?? "<null>");
        var n = 0;
        while (!ct.IsCancellationRequested)
        {
            yield return ++n;
            try { await Task.Delay(15, ct); } catch (OperationCanceledException) { yield break; }
        }
    }

    public async IAsyncEnumerable<string> StreamBadPayload([EnumeratorCancellation] CancellationToken ct)
    {
        // * Not a number: the client reads it as an int and cannot — a failure that is not a dropped connection.
        yield return "not-a-number";
        await Task.Delay(Timeout.Infinite, ct);
    }
}

/// <summary>A TCP relay between the client and the hub. <see cref="Sever"/> cuts every open connection
/// at once, like a network failure; the relay keeps listening, so the client can connect again.</summary>
public sealed class TcpProxy : IDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly int _targetPort;
    private readonly List<TcpClient> _open = new();
    private readonly CancellationTokenSource _stop = new();

    public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

    public TcpProxy(int targetPort)
    {
        _targetPort = targetPort;
        _listener.Start();
        _ = AcceptLoop();
    }

    private async Task AcceptLoop()
    {
        while (!_stop.IsCancellationRequested)
        {
            try
            {
                var client = await _listener.AcceptTcpClientAsync();
                var upstream = new TcpClient();
                await upstream.ConnectAsync(IPAddress.Loopback, _targetPort);
                lock (_open) { _open.Add(client); _open.Add(upstream); }
                _ = Pump(client, upstream);
                _ = Pump(upstream, client);
            }
            catch { if (_stop.IsCancellationRequested) return; }
        }
    }

    private static async Task Pump(TcpClient from, TcpClient to)
    {
        try { await from.GetStream().CopyToAsync(to.GetStream()); }
        catch { /* cut */ }
        finally { from.Dispose(); to.Dispose(); }
    }

    public void Sever()
    {
        TcpClient[] all;
        lock (_open) { all = _open.ToArray(); _open.Clear(); }
        foreach (var c in all) c.Dispose();
    }

    public void Dispose()
    {
        _stop.Cancel();
        _listener.Stop();
        Sever();
    }
}

public sealed class FakeHubServer : IAsyncDisposable
{
    private readonly WebApplication _app;
    private readonly TcpProxy _proxy;
    public HubLog HubLog { get; }
    public string BaseUrl { get; }

    private FakeHubServer(WebApplication app, HubLog log, TcpProxy proxy)
    {
        _app = app;
        HubLog = log;
        _proxy = proxy;
        BaseUrl = $"http://127.0.0.1:{proxy.Port}";
    }

    /// <summary>Cuts every open connection between the clients and the hub.</summary>
    public void Sever() => _proxy.Sever();

    public static async Task<FakeHubServer> StartAsync()
    {
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        var log = new HubLog();
        builder.Services.AddSingleton(log);
        builder.Services.AddSignalR();
        var app = builder.Build();
        app.MapHub<FakeHub>("/hubs/mt4/v2");
        app.MapHub<FakeHub>("/hubs/mt5/v2");
        await app.StartAsync();
        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        return new FakeHubServer(app, log, new TcpProxy(new Uri(address).Port));
    }

    public async ValueTask DisposeAsync()
    {
        _proxy.Dispose();
        await _app.StopAsync();
        await _app.DisposeAsync();
    }
}

public class RealtimeResilienceTests
{
    private static readonly Guid Platform = new("11111111-2222-3333-4444-555555555555");
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(15);

    // * 0 s first, then short waits: the real 2 s / 10 s / 30 s would only slow the suite down.
    private static readonly TimeSpan[] FastSchedule = { TimeSpan.Zero, TimeSpan.FromMilliseconds(50) };

    private sealed class Tokens
    {
        public int Requests;
        public Task<string> Get(bool force, CancellationToken ct) =>
            Task.FromResult("token-" + Interlocked.Increment(ref Requests));
    }

    private static MT5V2SignalRClient Mt5(FakeHubServer s, Tokens t, bool auto = true) =>
        new(t.Get, s.BaseUrl, Platform, automaticReconnect: auto) { ReconnectSchedule = FastSchedule };

    private static MT4V2SignalRClient Mt4(FakeHubServer s, Tokens t, bool auto = true) =>
        new(t.Get, s.BaseUrl, Platform, automaticReconnect: auto) { ReconnectSchedule = FastSchedule };

    private static async Task Drop(HubConnection c)
    {
        try { await c.InvokeAsync("Drop"); } catch { /* the server closes the connection mid-call */ }
    }

    private static async Task<T> Within<T>(Task<T> task, string what)
    {
        var done = await Task.WhenAny(task, Task.Delay(Wait));
        Assert.True(done == task, "timed out waiting for " + what);
        return await task;
    }

    private static async Task Within(Task task, string what) =>
        await Within(task.ContinueWith(_ => true), what);

    private static TaskCompletionSource<bool> Signal() =>
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    // ===== Retry schedule =====

    [Fact]
    public void RetryPolicy_waits_0_2_10_30_then_keeps_30_for_ever()
    {
        var policy = new RealtimeRetryPolicy();
        var seen = Enumerable.Range(0, 8)
            .Select(i => policy.NextRetryDelay(new RetryContext { PreviousRetryCount = i })!.Value.TotalSeconds)
            .ToArray();
        Assert.Equal(new double[] { 0, 2, 10, 30, 30, 30, 30, 30 }, seen);
        // ! Never null: a null would close the connection for good, which is what the default policy does after 4 tries.
        Assert.NotNull(policy.NextRetryDelay(new RetryContext { PreviousRetryCount = 100_000 }));
    }

    // ===== Replay =====

    [Fact]
    public async Task Subscriptions_are_replayed_on_the_new_connection_before_Reconnected()
    {
        await using var server = await FakeHubServer.StartAsync();
        await using var hub = Mt5(server, new Tokens());
        await hub.StartAsync();
        await hub.SubscribeToTicksAsync("EURUSD");
        await hub.SubscribeToUsersAsync();
        await hub.SubscribeToTicksBatchAsync("GBPUSD", 100, 50);
        await hub.SubscribeToAllTicksAsync();

        var reconnecting = Signal();
        var reconnected = Signal();
        IReadOnlyList<HubLog.Entry>? seenAtReconnected = null;
        hub.Reconnecting += _ => { reconnecting.TrySetResult(true); return Task.CompletedTask; };
        hub.Reconnected += () =>
        {
            seenAtReconnected = server.HubLog.Entries;
            reconnected.TrySetResult(true);
            return Task.CompletedTask;
        };

        server.Sever();
        await Within(reconnecting.Task, "Reconnecting");
        await Within(reconnected.Task, "Reconnected");

        // * All three calls are already on the server, from one new connection, when Reconnected fires.
        var firstConnection = server.HubLog.Entries.First().ConnectionId;
        var replayed = seenAtReconnected!.Where(e => e.ConnectionId != firstConnection).ToList();
        Assert.Equal(
            new[] { "SubscribeToTicks:EURUSD", "SubscribeToUsers:", "SubscribeToTicksBatch:GBPUSD,100,50", "SubscribeToAllTicks:" },
            replayed.Select(e => $"{e.Method}:{e.Args}").ToArray());
        Assert.Single(replayed.Select(e => e.ConnectionId).Distinct());
    }

    [Fact]
    public async Task Unsubscribe_removes_the_record_so_it_is_not_replayed()
    {
        await using var server = await FakeHubServer.StartAsync();
        await using var hub = Mt5(server, new Tokens());
        await hub.StartAsync();
        await hub.SubscribeToTicksAsync("EURUSD");
        await hub.SubscribeToTicksAsync("USDJPY");
        await hub.SubscribeToOrdersAsync();
        await hub.UnsubscribeFromTicksAsync("EURUSD");
        await hub.UnsubscribeFromOrdersAsync();

        var reconnected = Signal();
        hub.Reconnected += () => { reconnected.TrySetResult(true); return Task.CompletedTask; };
        server.Sever();
        await Within(reconnected.Task, "Reconnected");

        var firstConnection = server.HubLog.Entries.First().ConnectionId;
        var replayed = server.HubLog.Entries.Where(e => e.ConnectionId != firstConnection).ToList();
        Assert.Equal(new[] { "SubscribeToTicks:USDJPY" }, replayed.Select(e => $"{e.Method}:{e.Args}").ToArray());
    }

    [Fact]
    public async Task Replay_repeats_after_every_reconnect()
    {
        await using var server = await FakeHubServer.StartAsync();
        await using var hub = Mt5(server, new Tokens());
        await hub.StartAsync();
        await hub.SubscribeToPositionsAsync();

        for (var round = 1; round <= 2; round++)
        {
            var reconnected = Signal();
            Func<Task> handler = () => { reconnected.TrySetResult(true); return Task.CompletedTask; };
            hub.Reconnected += handler;
            server.Sever();
            await Within(reconnected.Task, "Reconnected #" + round);
            hub.Reconnected -= handler;
        }

        Assert.Equal(3, server.HubLog.Entries.Count(e => e.Method == "SubscribeToPositions"));
    }

    [Fact]
    public async Task Handlers_stay_attached_across_a_reconnect()
    {
        await using var server = await FakeHubServer.StartAsync();
        await using var hub = Mt5(server, new Tokens());
        var got = Signal();
        hub.OnUser(u => { if (u.Login == 7) got.TrySetResult(true); });
        await hub.StartAsync();

        var reconnected = Signal();
        hub.Reconnected += () => { reconnected.TrySetResult(true); return Task.CompletedTask; };
        server.Sever();
        await Within(reconnected.Task, "Reconnected");

        await hub.GetConnection().InvokeAsync("Emit", "OnUser", "{\"kind\":0,\"login\":7,\"group\":\"g\",\"leverage\":100}");
        await Within(got.Task, "OnUser after the reconnect");
    }

    [Fact]
    public async Task MT4_batch_subscription_replays_the_latest_arguments()
    {
        await using var server = await FakeHubServer.StartAsync();
        await using var hub = Mt4(server, new Tokens());
        await hub.StartAsync();
        await hub.SubscribeToTicksBatchAsync("EURUSD", 100, 10);
        await hub.SubscribeToTicksBatchAsync("EURUSD", 500, 99); // * the MT4 server replaces the subscription
        await hub.SubscribeToSymbolsAsync();

        var reconnected = Signal();
        hub.Reconnected += () => { reconnected.TrySetResult(true); return Task.CompletedTask; };
        server.Sever();
        await Within(reconnected.Task, "Reconnected");

        var first = server.HubLog.Entries.First().ConnectionId;
        Assert.Equal(
            new[] { "SubscribeToTicksBatch:EURUSD,500,99", "SubscribeToSymbols:" },
            server.HubLog.Entries.Where(e => e.ConnectionId != first).Select(e => $"{e.Method}:{e.Args}").ToArray());
    }

    [Fact]
    public async Task MT4_push_subscriptions_are_replayed_and_an_unsubscribed_one_is_not()
    {
        await using var server = await FakeHubServer.StartAsync();
        await using var hub = Mt4(server, new Tokens());
        await hub.StartAsync();
        await hub.SubscribeToAllTicksAsync();
        await hub.SubscribeToTicksOhlcAsync(10);
        await hub.SubscribeToTicksOhlcAsync(5); // * the server replaces the subscription: the latest period is replayed
        await hub.SubscribeToMarginUpdatesAsync();
        await hub.SubscribeToOnlineUpdatesAsync();
        await hub.SubscribeToMarginUpdatesAsync();
        await hub.UnsubscribeFromMarginUpdatesAsync();

        var reconnected = Signal();
        hub.Reconnected += () => { reconnected.TrySetResult(true); return Task.CompletedTask; };
        server.Sever();
        await Within(reconnected.Task, "Reconnected");

        var first = server.HubLog.Entries.First().ConnectionId;
        Assert.Equal(
            new[] { "SubscribeToAllTicks:", "SubscribeToTicksOHLC:5", "SubscribeToOnlineUpdates:" },
            server.HubLog.Entries.Where(e => e.ConnectionId != first).Select(e => $"{e.Method}:{e.Args}").ToArray());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(61)]
    [InlineData(-1)]
    public async Task MT4_ohlc_period_outside_1_to_60_is_refused_before_any_call(int period)
    {
        await using var server = await FakeHubServer.StartAsync();
        await using var hub = Mt4(server, new Tokens());
        await hub.StartAsync();
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => hub.SubscribeToTicksOhlcAsync(period));
        Assert.DoesNotContain(server.HubLog.Entries, e => e.Method == "SubscribeToTicksOHLC");
    }

    [Fact]
    public async Task MT5_batch_subscription_replays_the_first_arguments()
    {
        await using var server = await FakeHubServer.StartAsync();
        await using var hub = Mt5(server, new Tokens());
        await hub.StartAsync();
        await hub.SubscribeToTicksBatchAsync("EURUSD", 100, 10);
        await hub.SubscribeToTicksBatchAsync("EURUSD", 500, 99); // * the MT5 server keeps the first subscription

        var reconnected = Signal();
        hub.Reconnected += () => { reconnected.TrySetResult(true); return Task.CompletedTask; };
        server.Sever();
        await Within(reconnected.Task, "Reconnected");

        var first = server.HubLog.Entries.First().ConnectionId;
        Assert.Equal(
            new[] { "SubscribeToTicksBatch:EURUSD,100,10" },
            server.HubLog.Entries.Where(e => e.ConnectionId != first).Select(e => $"{e.Method}:{e.Args}").ToArray());
    }

    [Fact]
    public async Task A_subscription_the_server_refuses_is_reported_and_the_rest_are_restored()
    {
        await using var server = await FakeHubServer.StartAsync();
        await using var hub = Mt5(server, new Tokens());
        await hub.StartAsync();
        await hub.SubscribeToTicksAsync("GONE");
        await hub.SubscribeToTicksAsync("EURUSD");
        server.HubLog.RejectSymbol = "GONE";

        var failure = Signal();
        string? failedMethod = null;
        hub.SubscriptionReplayFailed += f => { failedMethod = f.Method; failure.TrySetResult(true); return Task.CompletedTask; };
        var reconnected = Signal();
        hub.Reconnected += () => { reconnected.TrySetResult(true); return Task.CompletedTask; };

        server.Sever();
        await Within(failure.Task, "SubscriptionReplayFailed");
        await Within(reconnected.Task, "Reconnected");

        Assert.Equal("SubscribeToTicks", failedMethod);
        var first = server.HubLog.Entries.First().ConnectionId;
        Assert.Contains(server.HubLog.Entries, e => e.ConnectionId != first && e.Args == "EURUSD");
    }

    [Fact]
    public async Task Every_reconnect_asks_the_token_provider_for_a_token()
    {
        await using var server = await FakeHubServer.StartAsync();
        var tokens = new Tokens();
        await using var hub = Mt5(server, tokens);
        await hub.StartAsync();
        var afterStart = tokens.Requests;
        Assert.True(afterStart >= 1);

        var reconnected = Signal();
        hub.Reconnected += () => { reconnected.TrySetResult(true); return Task.CompletedTask; };
        server.Sever();
        await Within(reconnected.Task, "Reconnected");

        Assert.True(tokens.Requests > afterStart, "the reconnect reused the old token");
    }

    // ===== Streams =====

    [Fact]
    public async Task A_stream_continues_across_a_reconnect()
    {
        await using var server = await FakeHubServer.StartAsync();
        await using var hub = Mt5(server, new Tokens());
        await hub.StartAsync();

        using var cts = new CancellationTokenSource(Wait);
        var values = new List<int>();
        var reconnected = Signal();
        hub.Reconnected += () => { reconnected.TrySetResult(true); return Task.CompletedTask; };

        // * StreamTicksAsync is typed for MT5 ticks; this hub streams ints, so go through the session the clients share.
        var stream = StreamInts(hub, cts.Token);
        await using var e = stream.GetAsyncEnumerator(cts.Token);

        for (var i = 0; i < 3; i++) { Assert.True(await e.MoveNextAsync()); values.Add(e.Current); }
        Assert.Equal(new[] { 1, 2, 3 }, values);

        server.Sever();

        // * The next value comes from a new server-side stream: the counter starts again at 1.
        var resumed = new List<int>();
        for (var i = 0; i < 3; i++) { Assert.True(await e.MoveNextAsync()); resumed.Add(e.Current); }
        await Within(reconnected.Task, "Reconnected");

        Assert.Equal(2, server.HubLog.Entries.Where(x => x.Method == "StreamTicks").Select(x => x.ConnectionId).Distinct().Count());
        Assert.Contains(1, resumed);
    }

    // ! SignalR does not apply C# default parameter values: a hub method must receive every argument.
    //   Streaming all symbols sends one null argument, never an empty argument list.
    [Fact]
    public async Task MT5_StreamTicks_without_a_symbol_sends_one_null_argument()
    {
        await using var server = await FakeHubServer.StartAsync();
        await using var hub = Mt5(server, new Tokens());
        await hub.StartAsync();
        await AssertStreamTicksArgs(server, hub.StreamTicksAsync(null, default), hub.StreamTicksAsync("EURUSD", default));
    }

    [Fact]
    public async Task MT4_StreamTicks_without_a_symbol_sends_one_null_argument()
    {
        await using var server = await FakeHubServer.StartAsync();
        await using var hub = Mt4(server, new Tokens());
        await hub.StartAsync();
        await AssertStreamTicksArgs(server, hub.StreamTicksAsync(null, default), hub.StreamTicksAsync("EURUSD", default));
    }

    private static async Task AssertStreamTicksArgs<T>(
        FakeHubServer server, IAsyncEnumerable<T> all, IAsyncEnumerable<T> one)
    {
        foreach (var stream in new[] { all, one })
        {
            // * The fake hub streams ints, so reading a tick fails and the client may call again; only the arguments matter.
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(1));
            try { await foreach (var _ in stream.WithCancellation(cts.Token)) break; }
            catch (Exception) { }
        }
        Assert.Equal(new[] { "<null>", "EURUSD" },
            server.HubLog.Entries.Where(e => e.Method == "StreamTicks").Select(e => e.Args).Distinct().ToArray());
    }

    [Fact]
    public async Task A_stream_ends_when_the_client_is_stopped()
    {
        await using var server = await FakeHubServer.StartAsync();
        await using var hub = Mt5(server, new Tokens());
        await hub.StartAsync();

        using var cts = new CancellationTokenSource(Wait);
        await using var e = StreamInts(hub, cts.Token).GetAsyncEnumerator(cts.Token);
        Assert.True(await e.MoveNextAsync());

        await hub.StopAsync();

        // * Completes instead of throwing or waiting for a reconnect that will never come.
        var more = true;
        while (more)
            more = await Within(e.MoveNextAsync().AsTask(), "the stream to end after StopAsync");
        Assert.False(more);
    }

    [Fact]
    public async Task A_stream_ends_with_OperationCanceled_when_the_caller_cancels()
    {
        await using var server = await FakeHubServer.StartAsync();
        await using var hub = Mt5(server, new Tokens());
        await hub.StartAsync();

        using var cts = new CancellationTokenSource();
        await using var e = StreamInts(hub, cts.Token).GetAsyncEnumerator(cts.Token);
        Assert.True(await e.MoveNextAsync());
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            while (await e.MoveNextAsync()) { }
        });
    }

    [Fact]
    public async Task A_stream_failure_that_is_not_a_dropped_connection_is_rethrown()
    {
        await using var server = await FakeHubServer.StartAsync();
        await using var hub = Mt5(server, new Tokens());
        await hub.StartAsync();

        using var cts = new CancellationTokenSource(Wait);
        var stream = Session(hub).StreamAsync<int>("StreamBadPayload", Array.Empty<object?>(), cts.Token);
        await Assert.ThrowsAnyAsync<Exception>(async () =>
        {
            await foreach (var _ in stream) { }
        });
    }

    [Fact]
    public async Task Without_automatic_reconnect_a_drop_closes_the_client_and_fails_the_stream()
    {
        await using var server = await FakeHubServer.StartAsync();
        await using var hub = Mt5(server, new Tokens(), auto: false);
        await hub.StartAsync();
        await hub.SubscribeToTicksAsync("EURUSD");

        var closed = Signal();
        hub.Closed += _ => { closed.TrySetResult(true); return Task.CompletedTask; };

        using var cts = new CancellationTokenSource(Wait);
        await using var e = StreamInts(hub, cts.Token).GetAsyncEnumerator(cts.Token);
        Assert.True(await e.MoveNextAsync());

        server.Sever();
        await Within(closed.Task, "Closed");
        await Assert.ThrowsAnyAsync<Exception>(async () => { while (await e.MoveNextAsync()) { } });
        Assert.Equal(1, server.HubLog.Connections);
    }

    [Fact]
    public async Task A_clean_close_by_the_server_is_followed_by_a_reconnect_and_a_replay()
    {
        await using var server = await FakeHubServer.StartAsync();
        await using var hub = Mt5(server, new Tokens());
        await hub.StartAsync();
        await hub.SubscribeToUsersAsync();

        var closed = false;
        hub.Closed += _ => { closed = true; return Task.CompletedTask; };
        var reconnected = Signal();
        hub.Reconnected += () => { reconnected.TrySetResult(true); return Task.CompletedTask; };

        // * Context.Abort() ends the connection without an error, which SignalR itself does not reconnect from.
        await Drop(hub.GetConnection());
        await Within(reconnected.Task, "Reconnected after a clean close");

        Assert.False(closed);
        Assert.Equal(2, server.HubLog.Entries.Count(e => e.Method == "SubscribeToUsers"));
    }

    // ===== Lifecycle =====

    [Fact]
    public async Task StopAsync_raises_Closed_and_forgets_the_subscriptions()
    {
        await using var server = await FakeHubServer.StartAsync();
        await using var hub = Mt5(server, new Tokens());
        await hub.StartAsync();
        await hub.SubscribeToUsersAsync();

        var closed = Signal();
        hub.Closed += _ => { closed.TrySetResult(true); return Task.CompletedTask; };
        await hub.StopAsync();
        await Within(closed.Task, "Closed");

        Assert.Equal(0, Session(hub).SubscriptionCount);

        // * A restart is a clean connection: nothing is replayed.
        await hub.StartAsync();
        await Task.Delay(100);
        Assert.Equal(1, server.HubLog.Entries.Count(e => e.Method == "SubscribeToUsers"));
    }

    [Fact]
    public async Task A_failed_subscribe_call_leaves_no_record()
    {
        await using var server = await FakeHubServer.StartAsync();
        await using var hub = Mt5(server, new Tokens());
        await hub.StartAsync();
        server.HubLog.RejectSymbol = "BAD";

        await Assert.ThrowsAnyAsync<Exception>(() => hub.SubscribeToTicksAsync("BAD"));
        Assert.Equal(0, Session(hub).SubscriptionCount);
    }

    [Fact]
    public async Task A_faulty_event_handler_does_not_stop_the_replay()
    {
        await using var server = await FakeHubServer.StartAsync();
        await using var hub = Mt5(server, new Tokens());
        await hub.StartAsync();
        await hub.SubscribeToDealsAsync();

        var second = Signal();
        hub.Reconnected += () => throw new InvalidOperationException("boom");
        hub.Reconnected += () => { second.TrySetResult(true); return Task.CompletedTask; };
        server.Sever();
        await Within(second.Task, "the second Reconnected handler");
    }

    // ===== MT5 record feeds: event wiring =====

    public static IEnumerable<object[]> Feeds() => new[]
    {
        new object[] { "OnUser",         "{\"kind\":4,\"login\":42,\"group\":\"demo\\\\g\",\"leverage\":100,\"email\":\"a@b.c\"}" },
        new object[] { "OnDeal",         "{\"kind\":1,\"deal\":9001,\"login\":42,\"action\":\"Buy\",\"volumeExt\":150000000}" },
        new object[] { "OnDealClean",    "{\"login\":42}" },
        new object[] { "OnOrder",        "{\"kind\":2,\"order\":77,\"login\":42,\"symbol\":\"EURUSD\",\"state\":\"Placed\"}" },
        new object[] { "OnOrderClean",   "{\"login\":42}" },
        new object[] { "OnOrderSync",    "{}" },
        new object[] { "OnPosition",     "{\"kind\":0,\"position\":5,\"login\":42,\"priceOpen\":1.0841}" },
        new object[] { "OnPositionClean","{\"login\":42}" },
        new object[] { "OnPositionSync", "{}" },
        new object[] { "OnSymbol",       "{\"kind\":1,\"symbol\":\"EURUSD\",\"digits\":5,\"volumeStep\":1000000}" },
        new object[] { "OnSymbolSync",   "{}" },
    };

    [Theory]
    [MemberData(nameof(Feeds))]
    public async Task Each_MT5_feed_event_reaches_its_typed_handler(string eventName, string json)
    {
        await using var server = await FakeHubServer.StartAsync();
        await using var hub = Mt5(server, new Tokens());
        var got = new TaskCompletionSource<object>(TaskCreationOptions.RunContinuationsAsynchronously);

        // ! Handlers go in BEFORE StartAsync, like the other callbacks.
        switch (eventName)
        {
            case "OnUser": hub.OnUser(p => got.TrySetResult(p)); break;
            case "OnDeal": hub.OnDeal(p => got.TrySetResult(p)); break;
            case "OnDealClean": hub.OnDealClean(p => got.TrySetResult(p)); break;
            case "OnOrder": hub.OnOrder(p => got.TrySetResult(p)); break;
            case "OnOrderClean": hub.OnOrderClean(p => got.TrySetResult(p)); break;
            case "OnOrderSync": hub.OnOrderSync(p => got.TrySetResult(p)); break;
            case "OnPosition": hub.OnPosition(p => got.TrySetResult(p)); break;
            case "OnPositionClean": hub.OnPositionClean(p => got.TrySetResult(p)); break;
            case "OnPositionSync": hub.OnPositionSync(p => got.TrySetResult(p)); break;
            case "OnSymbol": hub.OnSymbol(p => got.TrySetResult(p)); break;
            case "OnSymbolSync": hub.OnSymbolSync(p => got.TrySetResult(p)); break;
            default: throw new InvalidOperationException(eventName);
        }

        await hub.StartAsync();
        await hub.GetConnection().InvokeAsync("Emit", eventName, json);
        var payload = await Within(got.Task, eventName);

        switch (payload)
        {
            case MT5UserUpdatePayload u:
                Assert.Equal(MT5UserUpdateKind.Restored, u.Kind);
                Assert.Equal(42UL, u.Login);
                Assert.Equal("demo\\g", u.Group);
                Assert.Equal(100u, u.Leverage);
                Assert.Equal("a@b.c", u.Email);
                Assert.Null(u.Balance);
                break;
            case MT5DealUpdatePayload d:
                Assert.Equal(MT5DealUpdateKind.Updated, d.Kind);
                Assert.Equal(9001UL, d.Deal);
                Assert.Equal("Buy", d.Action);
                Assert.Equal(150000000UL, d.VolumeExt);
                break;
            case MT5OrderUpdatePayload o:
                Assert.Equal(MT5OrderUpdateKind.Deleted, o.Kind);
                Assert.Equal(77UL, o.Order);
                Assert.Equal("EURUSD", o.Symbol);
                Assert.Equal("Placed", o.State);
                break;
            case MT5PositionUpdatePayload p:
                Assert.Equal(MT5PositionUpdateKind.Added, p.Kind);
                Assert.Equal(5UL, p.Position);
                Assert.Equal(1.0841, p.PriceOpen);
                break;
            case MT5SymbolUpdatePayload s:
                Assert.Equal(MT5SymbolUpdateKind.Updated, s.Kind);
                Assert.Equal("EURUSD", s.Symbol);
                Assert.Equal(5u, s.Digits);
                Assert.Equal(1000000UL, s.VolumeStep);
                break;
            case MT5CleanPayload c:
                Assert.Equal(42UL, c.Login);
                break;
            case MT5SyncPayload:
                break;
            default:
                Assert.Fail("unexpected payload " + payload.GetType());
                break;
        }
    }

    [Theory]
    [InlineData(typeof(MT5UserUpdatePayload), typeof(MT5UserUpdateKind), new[] { "Added", "Updated", "Deleted", "Archived", "Restored" })]
    [InlineData(typeof(MT5DealUpdatePayload), typeof(MT5DealUpdateKind), new[] { "Added", "Updated", "Deleted" })]
    [InlineData(typeof(MT5OrderUpdatePayload), typeof(MT5OrderUpdateKind), new[] { "Added", "Updated", "Deleted" })]
    [InlineData(typeof(MT5PositionUpdatePayload), typeof(MT5PositionUpdateKind), new[] { "Added", "Updated", "Deleted" })]
    [InlineData(typeof(MT5SymbolUpdatePayload), typeof(MT5SymbolUpdateKind), new[] { "Added", "Updated", "Deleted" })]
    public void Kind_enums_read_both_the_number_the_server_sends_and_the_name(Type payload, Type kindEnum, string[] names)
    {
        // * The production hub (Newtonsoft, no string-enum converter) sends the number; a later release may send the name.
        var opts = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var kindProperty = payload.GetProperty("Kind")!;
        Assert.Equal(kindEnum, kindProperty.PropertyType);
        for (var i = 0; i < names.Length; i++)
        {
            var expected = Enum.Parse(kindEnum, names[i]);
            Assert.Equal(expected, kindProperty.GetValue(JsonSerializer.Deserialize($"{{\"kind\":{i}}}", payload, opts)));
            Assert.Equal(expected, kindProperty.GetValue(JsonSerializer.Deserialize($"{{\"kind\":\"{names[i]}\"}}", payload, opts)));
        }
    }

    [Fact]
    public async Task Every_MT5_subscribe_method_has_its_unsubscribe_and_is_remembered()
    {
        await using var server = await FakeHubServer.StartAsync();
        await using var hub = Mt5(server, new Tokens());
        await hub.StartAsync();

        await hub.SubscribeToUsersAsync();
        await hub.SubscribeToDealsAsync();
        await hub.SubscribeToOrdersAsync();
        await hub.SubscribeToPositionsAsync();
        await hub.SubscribeToSymbolsAsync();
        await hub.SubscribeToAllTicksAsync();
        Assert.Equal(6, Session(hub).SubscriptionCount);

        await hub.UnsubscribeFromUsersAsync();
        await hub.UnsubscribeFromDealsAsync();
        await hub.UnsubscribeFromOrdersAsync();
        await hub.UnsubscribeFromPositionsAsync();
        await hub.UnsubscribeFromSymbolsAsync();
        await hub.UnsubscribeFromAllTicksAsync();
        Assert.Equal(0, Session(hub).SubscriptionCount);

        Assert.Equal(
            new[]
            {
                "SubscribeToUsers", "SubscribeToDeals", "SubscribeToOrders", "SubscribeToPositions", "SubscribeToSymbols",
                "SubscribeToAllTicks", "UnsubscribeFromUsers", "UnsubscribeFromDeals", "UnsubscribeFromOrders",
                "UnsubscribeFromPositions", "UnsubscribeFromSymbols", "UnsubscribeFromAllTicks",
            },
            server.HubLog.Entries.Select(e => e.Method).ToArray());
    }

    // ===== Helpers =====

    // * The clients keep the session private; the tests need it for the counts and for streams of a test type.
    private static HubSession Session(MT5V2SignalRClient c) =>
        (HubSession)typeof(MT5V2SignalRClient)
            .GetField("_session", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
            .GetValue(c)!;

    private static IAsyncEnumerable<int> StreamInts(MT5V2SignalRClient hub, CancellationToken ct) =>
        Session(hub).StreamAsync<int>("StreamTicks", new object?[] { "EURUSD" }, ct);
}
