// MT5 deals and positions as they happen: one line per event, no polling.
//
//     export CPLUGIN_WEBAPI_CLIENT_ID=your-client-id
//     export CPLUGIN_WEBAPI_CLIENT_SECRET=your-client-secret
//     export CPLUGIN_WEBAPI_ENV=prod              # optional: prod, or staging (default)
//     export CPLUGIN_WEBAPI_PLATFORM=<guid>       # optional: default is the first MT5 platform
//     dotnet run --project examples/Mt5DealsPositions
//
// Press Ctrl+C to stop.

using CPlugin.SaaSWebApi.Client;

var env = Environment.GetEnvironmentVariable("CPLUGIN_WEBAPI_ENV")?.ToLowerInvariant() == "prod"
    ? CPluginEnvironment.Prod : CPluginEnvironment.Staging;
using var client = new CPluginWebApiClient(env,
    Require("CPLUGIN_WEBAPI_CLIENT_ID"), Require("CPLUGIN_WEBAPI_CLIENT_SECRET"));

var platformId = Environment.GetEnvironmentVariable("CPLUGIN_WEBAPI_PLATFORM")
    ?? (await client.ListTradePlatformsAsync())
        .FirstOrDefault(p => p?["type"]?.ToString().Contains('5') == true)?["id"]?.GetValue<string>()
    ?? throw new InvalidOperationException("No MT5 platform found - set CPLUGIN_WEBAPI_PLATFORM.");

using var cts = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; cts.Cancel(); };

await using var hub = client.Realtime.MT5(Guid.Parse(platformId));

// * Handlers first: the server pushes events right after the handshake.
hub.OnMT5ConnectionStatus(s => Console.WriteLine($"[status] platform connected: {s.Connected}"));
hub.OnDeal(d => Console.WriteLine($"deal     {d.Kind,-8} #{d.Deal} login={d.Login} {d.Symbol} {d.Action} vol={d.Volume} price={d.Price}"));
hub.OnPosition(p => Console.WriteLine($"position {p.Kind,-8} #{p.Position} login={p.Login} {p.Symbol} {p.Action} vol={p.Volume} profit={p.Profit}"));

// * The SDK reconnects and re-subscribes by itself; events of the gap are not replayed,
//   so re-read current state over REST here if you keep a local copy.
hub.Reconnected += () => { Console.WriteLine("[reconnected] re-read positions over REST"); return Task.CompletedTask; };

await hub.StartAsync(cts.Token);
await hub.SubscribeToDealsAsync(cts.Token);
await hub.SubscribeToPositionsAsync(cts.Token);
Console.WriteLine("Waiting for deals and positions - Ctrl+C to stop.");

try { await Task.Delay(Timeout.Infinite, cts.Token); }
catch (OperationCanceledException) { /* Ctrl+C */ }

await hub.StopAsync();
Console.WriteLine("Stopped.");

static string Require(string name) =>
    Environment.GetEnvironmentVariable(name)
    ?? throw new InvalidOperationException($"Set the {name} environment variable first.");
