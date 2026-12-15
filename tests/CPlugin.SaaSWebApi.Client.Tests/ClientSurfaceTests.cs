using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using CPlugin.SaaSWebApi.Client;
using Xunit;

namespace CPlugin.SaaSWebApi.Client.Tests;

// * Shape assertions over the generated facade: coverage of the spec operations, pagination
//   typing, XML-doc-bearing public surface. Guards against silent generator regressions.
public class ClientSurfaceTests
{
    [Fact]
    public void Generated_surface_matches_spec_operations()
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(
            Path.Combine(AppContext.BaseDirectory, "spec", "v2.json")));
        var paths = doc.RootElement.GetProperty("paths");

        AssertSurfaceMatches(paths, "MT4", typeof(MT4Endpoints));
        AssertSurfaceMatches(paths, "MT5", typeof(MT5Endpoints));
    }

    [Fact]
    public void Committed_spec_includes_companion_operations()
    {
        // * The x86 companion host serves operations the x64 document does not contain, and the
        //   facade covers both. A spec refreshed from one host alone would quietly shrink the
        //   surface, so refuse it here instead of shipping it.
        using var doc = JsonDocument.Parse(File.ReadAllText(
            Path.Combine(AppContext.BaseDirectory, "spec", "v2.json")));
        var paths = doc.RootElement.GetProperty("paths");

        string[] companion =
        {
            "CfgRequestPlugin", "CfgUpdatePlugin", "ExternalCommandBinary", "MailSend", "MailsRequest",
            "NewsSend", "PluginParamGet/{pos}", "PluginUpdate", "PluginsGet", "TradesSnapshot",
            "TradesSyncRead", "UsersSnapshot", "UsersSyncRead",
        };

        foreach (var operation in companion)
            Assert.True(paths.TryGetProperty($"/api/v2/MT4/{{tradePlatform}}/{operation}", out _),
                $"spec/v2.json has no companion operation {operation}; refresh it from the merged x64 + x86 document.");
    }

    [Fact]
    public void Paged_endpoints_return_Page()
    {
        var m = typeof(MT4Endpoints).GetMethod("UsersRequestAsync");
        Assert.NotNull(m);
        var inner = m!.ReturnType.GetGenericArguments().Single(); // Task<T> -> T
        Assert.True(inner.IsGenericType && inner.GetGenericTypeDefinition() == typeof(Page<>));
    }

    [Fact]
    public void MT5_surface_exposes_trade_reads()
    {
        Assert.NotNull(typeof(MT5Endpoints).GetMethod("PositionRequestByGroupAsync"));
        Assert.NotNull(typeof(MT5Endpoints).GetMethod("DealRequestByGroupAsync"));
        Assert.NotNull(typeof(MT5Endpoints).GetMethod("TimeServerAsync"));
        // * GroupGet answers from the cache next to GroupRequest (both are part of the surface).
        Assert.NotNull(typeof(MT5Endpoints).GetMethod("GroupGetAsync"));
        Assert.NotNull(typeof(MT5Endpoints).GetMethod("GroupRequestAsync"));
    }

    [Fact]
    public void MT5_surface_exposes_the_subscription_group()
    {
        Assert.NotNull(typeof(MT5Endpoints).GetMethod("SubscriptionRequestByIDAsync"));
        Assert.NotNull(typeof(MT5Endpoints).GetMethod("SubscriptionHistoryRequestByIDAsync"));
        Assert.NotNull(typeof(MT5Endpoints).GetMethod("SubscriptionJoinAsync"));
        Assert.NotNull(typeof(MT5Endpoints).GetMethod("SubscriptionUpdateAsync"));
        Assert.NotNull(typeof(MT5Endpoints).GetMethod("SubscriptionCancelAsync"));
    }

    [Fact]
    public void MT5_surface_exposes_the_client_group()
    {
        Assert.NotNull(typeof(MT5Endpoints).GetMethod("ClientRequestAsync"));
        Assert.NotNull(typeof(MT5Endpoints).GetMethod("ClientAddAsync"));
        Assert.NotNull(typeof(MT5Endpoints).GetMethod("ClientUpdateAsync"));
        Assert.NotNull(typeof(MT5Endpoints).GetMethod("CommentAddAsync"));
        Assert.NotNull(typeof(MT5Endpoints).GetMethod("DocumentAddAsync"));
        Assert.NotNull(typeof(MT5Endpoints).GetMethod("AttachmentAddAsync"));
    }

    [Fact]
    public void MT5_surface_exposes_reports_and_trade_operations()
    {
        Assert.NotNull(typeof(MT5Endpoints).GetMethod("DailyRequestAsync"));
        Assert.NotNull(typeof(MT5Endpoints).GetMethod("SummaryGetAsync"));
        Assert.NotNull(typeof(MT5Endpoints).GetMethod("ExposureGetAsync"));
        Assert.NotNull(typeof(MT5Endpoints).GetMethod("TradeProfitAsync"));
        Assert.NotNull(typeof(MT5Endpoints).GetMethod("TradeMarginCheckExtAsync"));
        Assert.NotNull(typeof(MT5Endpoints).GetMethod("TradeRateBuyAsync"));
        Assert.NotNull(typeof(MT5Endpoints).GetMethod("TradeAccountSetAsync"));
    }

    [Fact]
    public void MT4_surface_exposes_the_summary_and_exposure_group()
    {
        Assert.NotNull(typeof(MT4Endpoints).GetMethod("SummaryGetAllAsync"));
        Assert.NotNull(typeof(MT4Endpoints).GetMethod("SummaryGetByTypeAsync"));
        Assert.NotNull(typeof(MT4Endpoints).GetMethod("ExposureGetAsync"));
        Assert.NotNull(typeof(MT4Endpoints).GetMethod("ExposureValueGetAsync"));
        Assert.NotNull(typeof(MT4Endpoints).GetMethod("TradeCalcProfitAsync"));
        Assert.NotNull(typeof(MT4Endpoints).GetMethod("LogsModeAsync"));
        Assert.NotNull(typeof(MT4Endpoints).GetMethod("LogsOutAsync"));
    }

    [Fact]
    public void Every_endpoint_method_accepts_CallOptions_last()
    {
        foreach (var t in new[] { typeof(MT4Endpoints), typeof(MT5Endpoints) })
        {
            foreach (var m in t.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                         .Where(m => m.Name.EndsWith("Async", StringComparison.Ordinal)))
            {
                var last = m.GetParameters().LastOrDefault();
                Assert.True(last is not null && last.ParameterType == typeof(CallOptions),
                    $"{t.Name}.{m.Name} must take CallOptions as its last parameter");
            }
        }
    }

    // * Compares the consumer-facing methods with the operations in the committed spec, so a
    //   stale facade fails no matter how many operations the spec currently has.
    private static void AssertSurfaceMatches(JsonElement paths, string platform, Type facade)
    {
        var expected = ExpectedMethodNames(paths, platform);
        var actual = facade.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Where(m => m.Name.EndsWith("Async", StringComparison.Ordinal))
            .Select(m => m.Name)
            .ToHashSet(StringComparer.Ordinal);

        var missing = expected.Except(actual).OrderBy(n => n, StringComparer.Ordinal).ToList();
        var extra = actual.Except(expected).OrderBy(n => n, StringComparer.Ordinal).ToList();

        Assert.True(missing.Count == 0 && extra.Count == 0,
            $"{platform} facade does not match spec/v2.json. Operations without a method: [{string.Join(", ", missing)}]. Methods without an operation: [{string.Join(", ", extra)}].");
    }

    private static HashSet<string> ExpectedMethodNames(JsonElement paths, string platform)
    {
        var operations = new List<(string Path, string Method, string[] PathParams, string Name)>();
        foreach (var pathProperty in paths.EnumerateObject())
        {
            var segments = pathProperty.Name.TrimStart('/').Split('/');
            if (segments.Length < 5 || segments[0] != "api" || segments[1] != "v2"
                || segments[2] != platform || segments[3] != "{tradePlatform}")
                continue;

            var tail = segments[4..];
            foreach (var operation in pathProperty.Value.EnumerateObject())
            {
                if (operation.Name is not ("get" or "post" or "put" or "delete" or "patch")) continue;
                operations.Add((
                    pathProperty.Name,
                    operation.Name,
                    tail.Where(s => s.StartsWith('{')).Select(s => s[1..^1]).ToArray(),
                    string.Concat(tail.Where(s => !s.StartsWith('{'))) + "Async"));
            }
        }

        // * The same collision rules as scripts/GenerateEndpoints: parameterised variants get a
        //   By<param> suffix, then one path served by several verbs gets the verb.
        operations = ResolveCollisions(operations, byPathParams: true);
        operations = ResolveCollisions(operations, byPathParams: false);

        return operations.Select(o => o.Name).ToHashSet(StringComparer.Ordinal);
    }

    private static List<(string Path, string Method, string[] PathParams, string Name)> ResolveCollisions(
        List<(string Path, string Method, string[] PathParams, string Name)> operations, bool byPathParams)
    {
        var collided = operations.GroupBy(o => o.Name)
            .Where(g => g.Count() > 1)
            .Select(g => (Key: g.Key, Paths: g.Select(o => o.Path).Distinct().ToList()))
            .ToList();

        foreach (var (key, paths) in collided)
        {
            if (!byPathParams && paths.Count > 1) continue;
            for (var i = 0; i < operations.Count; i++)
            {
                var op = operations[i];
                if (op.Name != key) continue;
                if (byPathParams && op.PathParams.Length == 0) continue;

                var suffix = byPathParams
                    ? "By" + string.Concat(op.PathParams.Select(p => char.ToUpperInvariant(p[0]) + p[1..]))
                    : char.ToUpperInvariant(op.Method[0]) + op.Method[1..];
                operations[i] = (op.Path, op.Method, op.PathParams, op.Name[..^"Async".Length] + suffix + "Async");
            }
        }

        return operations;
    }
}
