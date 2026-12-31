using System.Text.Json.Nodes;
using AzerothAICompanion.Bridge;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class PlanUsageTests
{
    [Theory]
    [InlineData(89, "1h 29m")]
    [InlineData(3212, "2d 5h 32m")]
    [InlineData(1440, "Daily")]
    [InlineData(10080, "Weekly")]
    public void WindowLabelsDecomposeDurationsAndKeepNamedPeriods(long minutes, string expected)
        => Assert.Equal(expected, new PlanUsageWindow("fixture", 0, minutes, null).DurationLabel);

    [Theory]
    [InlineData(84, 45, "5h", 84)]
    [InlineData(20, 92, "Weekly", 92)]
    [InlineData(0, 0, "5h", 0)]
    public void ChoosesMostDepletedReportedWindowInsteadOfAssumingDailyOrWeekly(int shortUsed, int weeklyUsed, string label, int used)
    {
        var response = JsonNode.Parse("""
            {"rateLimits":{"limitId":"codex","primary":{"usedPercent":0,"windowDurationMins":300,"resetsAt":2000},
            "secondary":{"usedPercent":0,"windowDurationMins":10080,"resetsAt":3000}}}
            """)!.AsObject();
        response["rateLimits"]!["primary"]!["usedPercent"] = shortUsed;
        response["rateLimits"]!["secondary"]!["usedPercent"] = weeklyUsed;
        var usage = PlanUsage.Read(response, "fixture");
        Assert.Equal(2, usage.Windows.Count);
        Assert.Equal(label, usage.MostUsed!.DurationLabel);
        Assert.Equal(used, usage.MostUsed.UsedPercent);
    }

    [Fact]
    public void IncludesMatchingModelAndSharedQuotaWithoutDuplicatingLegacyOrUsingOtherModels()
    {
        var response = JsonNode.Parse("""
            {"rateLimits":{"limitId":"codex","primary":{"usedPercent":10,"windowDurationMins":300}},
             "rateLimitsByLimitId":{
               "codex":{"primary":{"usedPercent":20,"windowDurationMins":300}},
               "model_alias":{"normalModelSlug":"fixture","primary":{"usedPercent":77.5,"windowDurationMins":1440}},
               "other_model":{"normalModelSlug":"different","primary":{"usedPercent":99,"windowDurationMins":10080}},
               "code_review":{"primary":{"usedPercent":100,"windowDurationMins":10080}}}}
            """)!.AsObject();
        var usage = PlanUsage.Read(response, "fixture");
        Assert.Equal(2, usage.Windows.Count);
        Assert.Equal("Daily", usage.MostUsed!.DurationLabel);
        Assert.Equal(77.5, usage.MostUsed.UsedPercent);
        Assert.Equal("model_alias", usage.MostUsed.Bucket);
        Assert.Null(usage.MostUsed.ResetsAt);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"rateLimits":{"primary":{"windowDurationMins":10080},"secondary":null}}""")]
    [InlineData("""{"rateLimits":{"primary":{"usedPercent":-1}}}""")]
    [InlineData("""{"rateLimits":{"primary":{"usedPercent":"unknown"}}}""")]
    public void UnavailableOrInvalidPercentagesDoNotBecomeZero(string json) =>
        Assert.Null(PlanUsage.Read(JsonNode.Parse(json)!.AsObject(), "fixture").MostUsed);

    [Fact]
    public void PreservesReportedOverageAndUnknownWindowDuration()
    {
        var usage = PlanUsage.Read(JsonNode.Parse("""{"rateLimits":{"primary":{"usedPercent":101.5}}}""")!.AsObject(), "fixture");
        Assert.Equal(101.5, usage.MostUsed!.UsedPercent);
        Assert.Equal("Window", usage.MostUsed.DurationLabel);
    }

    [Fact]
    public async Task MetadataRefreshNeverStartsInferenceAndHidesQuotaForAnotherModel()
    {
        var settings = new RuntimeSettings(new BridgeSettings { Model = "fixture" });
        var rpc = new UsageRpc();
        using var monitor = new SubscriptionUsageMonitor(settings, rpc, new Clock());
        await monitor.RefreshAsync(default);
        Assert.Equal(new[] { "account/read", "modelProvider/capabilities/read", "model/list", "account/rateLimits/read" }, rpc.Calls);
        Assert.Equal(85, monitor.Current!.Usage!.MostUsed!.UsedPercent);
        Assert.Equal(1000, monitor.Current.ObservedAt);
        settings.Current = settings.Current with { Model = "another-model" };
        Assert.Null(monitor.Current.Usage);
        await monitor.RefreshAsync(default);
        Assert.Equal(8, rpc.Calls.Count);
        Assert.Equal("another-model", monitor.Current.Model);
        Assert.NotNull(monitor.Current.Usage);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SignOutOrFailedMetadataReadClearsPreviouslyReportedQuota(bool signedOut)
    {
        var rpc = new UsageRpc();
        using var monitor = new SubscriptionUsageMonitor(new(new BridgeSettings { Model = "fixture" }), rpc, new Clock());
        await monitor.RefreshAsync(default);
        Assert.NotNull(monitor.Current!.Usage);
        rpc.SignedOut = signedOut;
        rpc.Fail = !signedOut;
        await monitor.RefreshAsync(default);
        Assert.Null(monitor.Current!.Usage);
        Assert.Contains(signedOut ? "Sign in" : "unavailable", monitor.Current.Message);
        Assert.DoesNotContain("turn/start", rpc.Calls);
    }

    private sealed class Clock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.FromUnixTimeSeconds(1000);
    }
    private sealed class UsageRpc : ICodexRpc
    {
        public List<string> Calls { get; } = [];
        public bool SignedOut { get; set; }
        public bool Fail { get; set; }
        public Task<JsonObject> RequestAsync(string method, object parameters, CancellationToken token)
        {
            Calls.Add(method);
            if (method == "account/read") return Task.FromResult(JsonNode.Parse(SignedOut
                ? """{"account":null}""" : """{"account":{"type":"chatgpt"}}""")!.AsObject());
            if (method == "modelProvider/capabilities/read") return Task.FromResult(new JsonObject { ["webSearch"] = true });
            if (method == "model/list") return Task.FromResult(JsonNode.Parse("""{"data":[{"model":"fixture"},{"model":"another-model"}]}""")!.AsObject());
            if (method != "account/rateLimits/read") throw new InvalidOperationException("Unexpected request: " + method);
            if (Fail) throw new ProtocolException("Fixture failure");
            return Task.FromResult(JsonNode.Parse("""{"rateLimits":{"primary":{"usedPercent":85,"windowDurationMins":300}}}""")!.AsObject());
        }
        public IAsyncEnumerable<JsonObject> Notifications(CancellationToken token) =>
            throw new InvalidOperationException("Metadata must not consume advisor notifications.");
    }
}
