using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.SignalR.Client;

namespace CPlugin.SaaSWebApi.Client;

/// <summary>Reconnect schedule of the real-time clients: wait 0 s, 2 s, 10 s and 30 s before the
/// first four attempts, then keep trying every 30 s until the client is stopped. The default
/// <c>WithAutomaticReconnect()</c> gives up after four attempts; this policy never does.</summary>
internal sealed class RealtimeRetryPolicy : IRetryPolicy
{
    internal static readonly TimeSpan[] DefaultSchedule =
    {
        TimeSpan.Zero, TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(30),
    };

    private readonly IReadOnlyList<TimeSpan> _schedule;

    public RealtimeRetryPolicy(IReadOnlyList<TimeSpan>? schedule = null)
    {
        _schedule = schedule is { Count: > 0 } ? schedule : DefaultSchedule;
    }

    public TimeSpan? NextRetryDelay(RetryContext retryContext)
    {
        var i = retryContext.PreviousRetryCount;
        // * The last entry repeats for ever: a null here would close the connection for good.
        return _schedule[i < _schedule.Count ? (int)i : _schedule.Count - 1];
    }
}

/// <summary>Details of a subscription the client could not restore after a reconnect.</summary>
public sealed class SubscriptionReplayFailure
{
    internal SubscriptionReplayFailure(string method, Exception error)
    {
        Method = method;
        Error = error;
    }

    /// <summary>Hub method that was replayed, for example <c>SubscribeToTicks</c>.</summary>
    public string Method { get; }

    /// <summary>Why the server (or the connection) refused the call.</summary>
    public Exception Error { get; }
}

/// <summary>
/// The connection machinery shared by both hub clients: builds the <see cref="HubConnection"/>,
/// keeps a record of every active subscription and replays it after each reconnect, and turns a
/// server stream into one that survives a dropped connection.
/// </summary>
/// <remarks>
/// // * Events that happen while the connection is down are not replayed by the server; the
/// //   Reconnected notification is the caller's cue to reconcile with the REST reads.
/// </remarks>
internal sealed class HubSession : IAsyncDisposable
{
    // * How long a failed stream waits for the reconnect machinery to catch up before the failure
    //   is treated as a genuine one (a payload that cannot be read, say) and rethrown.
    private static readonly TimeSpan DropGrace = TimeSpan.FromSeconds(5);

    private sealed record SubscriptionRecord(string Key, string Method, object?[] Args);

    private readonly string _hubUrl;
    private readonly Func<bool, CancellationToken, Task<string>> _accessTokenFactory;
    private readonly Action<IHubConnectionBuilder>? _configure;
    private readonly Action<HubConnection>? _onBuilt;
    private readonly bool _automaticReconnect;

    private readonly object _gate = new();
    private readonly List<DeferredRegistration> _pending = new();
    private readonly List<SubscriptionRecord> _subscriptions = new();

    // ! Serialises StartAsync: without it two concurrent starts would both build a
    // ! HubConnection, and the loser's connection would leak (started, unreferenced).
    private readonly SemaphoreSlim _startLock = new(1, 1);

    private HubConnection? _connection;
    private CancellationTokenSource _lifetime = new();
    private long _generation;
    private bool _stopRequested;
    private bool _closed;
    private TaskCompletionSource<bool> _signal = NewSignal();

    public HubSession(
        string hubUrl,
        Func<bool, CancellationToken, Task<string>> accessTokenFactory,
        Action<IHubConnectionBuilder>? configure,
        bool automaticReconnect,
        Action<HubConnection>? onBuilt)
    {
        _hubUrl = hubUrl;
        _accessTokenFactory = accessTokenFactory;
        _configure = configure;
        _automaticReconnect = automaticReconnect;
        _onBuilt = onBuilt;
    }

    /// <summary>Waits between reconnect attempts; <c>null</c> means the documented schedule.
    /// Settable so tests need not wait for the real 2 s, 10 s and 30 s.</summary>
    internal IReadOnlyList<TimeSpan>? ReconnectSchedule { get; set; }

    public event Func<Exception?, Task>? Reconnecting;
    public event Func<Task>? Reconnected;
    public event Func<Exception?, Task>? Closed;
    public event Func<SubscriptionReplayFailure, Task>? SubscriptionReplayFailed;

    // ===== Lifecycle =====

    public async Task StartAsync(CancellationToken ct)
    {
        await _startLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await StartCoreAsync(ct).ConfigureAwait(false);
        }
        finally
        {
            _startLock.Release();
        }
    }

    private async Task StartCoreAsync(CancellationToken ct)
    {
        HubConnection conn;
        if (_connection is not null)
        {
            if (_connection.State == HubConnectionState.Connected) return;
            conn = _connection;
        }
        else
        {
            var builder = new HubConnectionBuilder()
                .WithUrl(_hubUrl, opt =>
                {
                    // ! AccessTokenProvider is called on every (re)connect: negotiate and the
                    // ! WebSocket both get a fresh token. The provider memoises through TokenCache,
                    // ! so a reconnect storm does not become a storm against the identity server.
                    opt.AccessTokenProvider = async () =>
                        await _accessTokenFactory(false, default).ConfigureAwait(false);
                });

            if (_automaticReconnect)
                builder.WithAutomaticReconnect(new RealtimeRetryPolicy(ReconnectSchedule));

            _configure?.Invoke(builder);
            conn = builder.Build();

            conn.Reconnecting += OnReconnectingAsync;
            conn.Reconnected += _ => OnReconnectedAsync();
            conn.Closed += OnClosedAsync;

            _onBuilt?.Invoke(conn);

            // ! Drain queued handlers BEFORE conn.StartAsync() so the post-handshake
            // ! push cannot race past them.
            lock (_gate)
            {
                _connection = conn;
                foreach (var d in _pending) d.Materialize(conn);
                _pending.Clear();
            }
        }

        lock (_gate)
        {
            _stopRequested = false;
            _closed = false;
            if (_lifetime.IsCancellationRequested) _lifetime = new CancellationTokenSource();
        }

        await conn.StartAsync(ct).ConfigureAwait(false);
    }

    public async Task StopAsync(CancellationToken ct)
    {
        if (_connection is null) return;
        MarkStopped();
        await _connection.StopAsync(ct).ConfigureAwait(false);
    }

    // * A stop ends everything the caller started: streams complete, and the record of
    //   subscriptions is dropped, so a later StartAsync begins from a clean connection.
    private void MarkStopped()
    {
        CancellationTokenSource lifetime;
        lock (_gate)
        {
            _stopRequested = true;
            _closed = true;
            _subscriptions.Clear();
            lifetime = _lifetime;
        }
        try { lifetime.Cancel(); } catch (ObjectDisposedException) { }
        Signal();
    }

    public HubConnection GetConnection() =>
        _connection ?? throw new InvalidOperationException("SignalR client not started — call StartAsync() first.");

    public async ValueTask DisposeAsync()
    {
        if (_connection is not null)
        {
            MarkStopped();
            await _connection.DisposeAsync().ConfigureAwait(false);
        }
    }

    // ===== Handlers =====

    // * Attach now when the connection exists; otherwise queue for StartAsync to drain.
    public IDisposable Register(Func<HubConnection, IDisposable> attach)
    {
        lock (_gate)
        {
            if (_connection is not null) return attach(_connection);
            var deferred = new DeferredRegistration(attach);
            _pending.Add(deferred);
            return deferred;
        }
    }

    // ===== Subscriptions =====

    /// <summary>Calls a <c>SubscribeTo*</c> hub method and remembers it, so every reconnect repeats it.</summary>
    /// <remarks>The same <c>key</c> means the same server-side subscription. <c>replaceExisting</c> says
    /// whether a repeated call with that key replaces the remembered arguments (the server replaces its
    /// subscription) or keeps the first ones (the server keeps its own).</remarks>
    public async Task SubscribeAsync(string key, string method, object?[] args, bool replaceExisting, CancellationToken ct)
    {
        var conn = GetConnection();

        // * Recorded before the call: a reconnect that lands between the call and the record
        //   would otherwise lose the subscription. Repeating a subscription on the server is harmless.
        var added = _automaticReconnect && Remember(new SubscriptionRecord(key, method, args), replaceExisting);
        try
        {
            await conn.InvokeCoreAsync(method, args, ct).ConfigureAwait(false);
        }
        catch
        {
            if (added) Forget(key);
            throw;
        }
    }

    /// <summary>Calls an <c>UnsubscribeFrom*</c> hub method and removes the record, so a reconnect no longer repeats it.</summary>
    public Task UnsubscribeAsync(string key, string method, object?[] args, CancellationToken ct)
    {
        var conn = GetConnection();
        // * Forgotten first: a connection that is down takes the server-side subscription with it,
        //   so there is nothing left to cancel even if the call below fails.
        Forget(key);
        return conn.InvokeCoreAsync(method, args, ct);
    }

    // Returns true when this call created the record.
    private bool Remember(SubscriptionRecord record, bool replaceExisting)
    {
        lock (_gate)
        {
            var i = _subscriptions.FindIndex(r => r.Key == record.Key);
            if (i < 0)
            {
                _subscriptions.Add(record);
                return true;
            }
            if (replaceExisting) _subscriptions[i] = record;
            return false;
        }
    }

    private void Forget(string key)
    {
        lock (_gate) _subscriptions.RemoveAll(r => r.Key == key);
    }

    internal int SubscriptionCount
    {
        get { lock (_gate) return _subscriptions.Count; }
    }

    // ===== Streams =====

    /// <summary>A server stream. With automatic reconnect on, the stream outlives a dropped connection:
    /// the method is invoked again on the new connection and the same enumerator keeps yielding.
    /// It ends when the caller cancels, when the client is stopped, or when the server completes it.</summary>
    public IAsyncEnumerable<T> StreamAsync<T>(string method, object?[] args, CancellationToken ct)
    {
        var conn = GetConnection(); // * throws here, not on first MoveNext, when the client is not started
        return _automaticReconnect
            ? ContinuousStreamAsync<T>(method, args, ct)
            : conn.StreamAsyncCore<T>(method, args, ct);
    }

    private async IAsyncEnumerable<T> ContinuousStreamAsync<T>(
        string method, object?[] args, [EnumeratorCancellation] CancellationToken ct)
    {
        while (true)
        {
            HubConnection conn;
            long generation;
            lock (_gate)
            {
                conn = _connection!;
                generation = _generation;
            }

            Exception? failure = null;
            var enumerator = conn.StreamAsyncCore<T>(method, args, ct).GetAsyncEnumerator(ct);
            try
            {
                while (true)
                {
                    bool has;
                    try
                    {
                        has = await enumerator.MoveNextAsync().ConfigureAwait(false);
                    }
                    catch (OperationCanceledException) when (ct.IsCancellationRequested)
                    {
                        throw;
                    }
                    catch (Exception ex)
                    {
                        failure = ex;
                        break;
                    }

                    if (!has) yield break; // the server completed the stream
                    yield return enumerator.Current;
                }
            }
            finally
            {
                await enumerator.DisposeAsync().ConfigureAwait(false);
            }

            // * The stream failed. A dropped connection is the expected cause: wait for the
            //   reconnect (or for the end of the client) and start the stream again.
            var reconnected = await WaitForChangeAsync(generation, DropGrace, ct).ConfigureAwait(false);
            lock (_gate)
            {
                if (_stopRequested) yield break;
                if (_closed) throw failure!;
            }
            if (!reconnected) throw failure!;
        }
    }

    // Waits until the generation moves on or the client is closed; false when `grace` ran out first.
    private async Task<bool> WaitForChangeAsync(long generation, TimeSpan grace, CancellationToken ct)
    {
        using var timeout = new CancellationTokenSource(grace);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, timeout.Token);
        while (true)
        {
            Task signalled;
            lock (_gate)
            {
                if (_generation != generation || _closed) return true;
                signalled = _signal.Task;
            }

            var cancelled = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            using (linked.Token.Register(() => cancelled.TrySetResult(true)))
                await Task.WhenAny(signalled, cancelled.Task).ConfigureAwait(false);

            ct.ThrowIfCancellationRequested();
            if (timeout.IsCancellationRequested) return false;
        }
    }

    // ===== Connection events =====

    private async Task OnReconnectingAsync(Exception? error)
    {
        await RaiseAsync(Reconnecting, error).ConfigureAwait(false);
    }

    private async Task OnReconnectedAsync()
    {
        lock (_gate) _generation++;
        Signal();

        // * Subscriptions first, then the notification: when a caller reconciles on Reconnected,
        //   the new events are already flowing again.
        if (!await ReplaySubscriptionsAsync().ConfigureAwait(false)) return;

        await RaiseAsync(Reconnected).ConfigureAwait(false);
    }

    private async Task OnClosedAsync(Exception? error)
    {
        bool restart;
        lock (_gate)
        {
            // * A close the caller did not ask for is not final when automatic reconnect is on. SignalR's own
            //   reconnect covers a transport failure; a clean close from the server (a deploy, a drain) ends the
            //   connection without one, so the session starts it again by the same schedule.
            restart = _automaticReconnect && !_stopRequested;
            if (!restart) _closed = true;
        }

        if (restart)
        {
            _ = Task.Run(() => RestartAfterCloseAsync(error));
            return;
        }

        Signal();
        await RaiseAsync(Closed, error).ConfigureAwait(false);
    }

    private async Task RestartAfterCloseAsync(Exception? error)
    {
        HubConnection conn;
        CancellationToken ct;
        lock (_gate)
        {
            conn = _connection!;
            ct = _lifetime.Token;
        }

        await RaiseAsync(Reconnecting, error).ConfigureAwait(false);

        var policy = new RealtimeRetryPolicy(ReconnectSchedule);
        for (long attempt = 0; ; attempt++)
        {
            try
            {
                await Task.Delay(policy.NextRetryDelay(new RetryContext { PreviousRetryCount = attempt })!.Value, ct)
                          .ConfigureAwait(false);

                await _startLock.WaitAsync(ct).ConfigureAwait(false);
                try
                {
                    if (conn.State == HubConnectionState.Disconnected)
                        await conn.StartAsync(ct).ConfigureAwait(false);
                }
                finally
                {
                    _startLock.Release();
                }

                if (conn.State == HubConnectionState.Connected) break;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return; // the caller stopped the client while it was waiting to reconnect
            }
            catch
            {
                // * Still unreachable: wait for the next slot of the schedule.
            }
        }

        await OnReconnectedAsync().ConfigureAwait(false);
    }

    // Returns false when the connection was lost again mid-way; the next reconnect repeats the replay.
    private async Task<bool> ReplaySubscriptionsAsync()
    {
        SubscriptionRecord[] records;
        HubConnection conn;
        CancellationToken ct;
        lock (_gate)
        {
            records = _subscriptions.ToArray();
            conn = _connection!;
            ct = _lifetime.Token;
        }

        foreach (var r in records)
        {
            try
            {
                await conn.InvokeCoreAsync(r.Method, r.Args, ct).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                if (ct.IsCancellationRequested) return false;
                if (conn.State != HubConnectionState.Connected) return false;
                // * The server refused this one (a symbol that no longer exists, a lost right):
                //   report it and carry on with the others.
                await RaiseAsync(SubscriptionReplayFailed, new SubscriptionReplayFailure(r.Method, ex)).ConfigureAwait(false);
            }
        }
        return true;
    }

    // * One handler's failure must not stop the replay or the other handlers.
    private static async Task RaiseAsync<TArg>(Func<TArg, Task>? handlers, TArg arg)
    {
        if (handlers is null) return;
        foreach (var h in handlers.GetInvocationList())
        {
            try { await ((Func<TArg, Task>)h)(arg).ConfigureAwait(false); }
            catch { /* a faulty handler is the subscriber's problem */ }
        }
    }

    private static async Task RaiseAsync(Func<Task>? handlers)
    {
        if (handlers is null) return;
        foreach (var h in handlers.GetInvocationList())
        {
            try { await ((Func<Task>)h)().ConfigureAwait(false); }
            catch { /* a faulty handler is the subscriber's problem */ }
        }
    }

    private static TaskCompletionSource<bool> NewSignal() =>
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    private void Signal()
    {
        TaskCompletionSource<bool> old;
        lock (_gate)
        {
            old = _signal;
            _signal = NewSignal();
        }
        old.TrySetResult(true);
    }
}
