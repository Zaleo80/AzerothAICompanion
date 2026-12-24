using AzerothAICompanion.Core;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace AzerothAICompanion.Tests;

public sealed class SubscriptionModelsTests
{
    [Fact]
    public async Task BalancedSelectionFollowsCatalogChangesWithoutFixedNamesOrExtraTurns()
    {
        var rpc = new CatalogRpc("future");
        var update = ContextTests.Update() with { Purpose = RequestPurpose.Chat };
        var catalog = await SubscriptionModels.ReadAsync(rpc, default);
        foreach (var task in new[] { "Advice", "Navigation", "Chat route", "Onboarding", "Bank advice" })
            Assert.Equal("new-family-12.14", catalog.Choose(rpc, "auto", task, "client", update).Name);
        var choice = catalog.Choose(rpc, "auto", "Chat", "client", update);
        Assert.Equal("unversioned", choice.Name);
        Assert.Equal("new-family-12.14", catalog.Choose(rpc, "auto", "Chat", "client",
            update with { ChatImages = [new("fixture", 1, 1)] }).Name);
        choice.Rejected();
        Assert.Equal("new-family-12.14", catalog.Choose(rpc, "auto", "Chat", "client", update).Name);
        Assert.Equal("unversioned", catalog.Choose(rpc, "auto", "Map search", "client", update).Name);
        Assert.Equal("unversioned", catalog.Choose(rpc, "auto", "Chat", "other", update).Name);
        Assert.Equal("unversioned", catalog.Choose(rpc, "unversioned", "Chat", "client", update).Name);
        SubscriptionModels.Reset(rpc);
        choice.Rejected();
        Assert.Equal("unversioned", catalog.Choose(rpc, "auto", "Chat", "client", update).Name);
        rpc.OtherAccount = true;
        var changed = await SubscriptionModels.ReadAsync(rpc, default);
        Assert.Equal(changed.Names[0], changed.Choose(rpc, "auto", "Chat", "client", update).Name);
        Assert.DoesNotContain("turn/start", rpc.Calls);
    }

    [Fact]
    public async Task FiltersAndRanksAcrossPagesWithoutStartingTurns()
    {
        var rpc = new CatalogRpc();
        var catalog = await SubscriptionModels.ReadAsync(rpc, default);
        Assert.Equal(["gpt-6.10-full", "gpt-6.10-small", "gpt-6.9"], catalog.Names);
        Assert.Equal("gpt-6.10-full", catalog.Resolve("auto"));
        Assert.Equal("gpt-6.10-full", catalog.Resolve("old"));
        Assert.Equal("gpt-6.9", catalog.Resolve("gpt-6.9"));
        Assert.Equal(82000, ModelWindows.For(rpc).Read("gpt-6.10-full"));
        Assert.Equal(0, ModelWindows.For(rpc).Read("gpt-6.9"));
        Assert.Equal(["account/read", "modelProvider/capabilities/read", "model/list", "model/list"], rpc.Calls);
    }

    [Fact]
    public async Task RejectionIsScopedToCurrentSessionAndAccountChangesReplaceTheList()
    {
        var rpc = new CatalogRpc();
        SubscriptionModels.Reject(rpc, "gpt-6.10-full");
        Assert.Equal("gpt-6.10-small", (await SubscriptionModels.ReadAsync(rpc, default)).Resolve("gpt-6.10-full"));
        Assert.Equal("gpt-6.10-full", (await SubscriptionModels.ReadAsync(new CatalogRpc(), default)).Names[0]);
        SubscriptionModels.Reset(rpc);
        rpc.OtherAccount = true;
        Assert.Equal(["gpt-6.10-full"], (await SubscriptionModels.ReadAsync(rpc, default)).Names);
    }

    [Theory]
    [InlineData("signedOut")]
    [InlineData("noSearch")]
    [InlineData("empty")]
    [InlineData("cycle")]
    [InlineData("failed")]
    public async Task MissingAccessOrIncompleteDiscoveryBlocksSelection(string mode)
    {
        var rpc = new CatalogRpc(mode);
        await Assert.ThrowsAsync<ProviderRejectedException>(() => SubscriptionModels.ReadAsync(rpc, default));
        Assert.DoesNotContain("turn/start", rpc.Calls);
    }

    [Fact]
    public async Task QuotaOnlyChangesRoutineDefaultsWithFreshMatchingMetadata()
    {
        var rpc = new CatalogRpc("adaptive");
        var list = await SubscriptionModels.ReadAsync(rpc, default);
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var history = SelectionHistory.For(rpc);
        string Pick(string task = "Chat", string preference = "auto") =>
            list.Choose(rpc, preference, task, "Forever/A", ContextTests.Update()).Name;
        Assert.Equal("everyday", Pick());
        var limits = JsonNode.Parse("""{"rateLimits":{"primary":{"usedPercent":90}}}""")!.AsObject();
        history.Observe(limits, now);
        Assert.Equal("efficient", Pick());
        Assert.Equal("efficient", Pick("Map search"));
        Assert.Equal("everyday", Pick("Chat", "everyday"));
        Assert.Equal("reasoner", Pick("Advice"));
        Assert.Equal("reasoner", Pick("Navigation"));
        history.Observe(limits, now - 121);
        Assert.Equal("everyday", Pick());
        history.Observe(JsonNode.Parse("""{"rateLimits":{"limitId":"other","primary":{"usedPercent":99}}}""")!.AsObject(), now);
        Assert.Equal("everyday", Pick());
        history.Observe(limits, now);
        SubscriptionModels.Reset(rpc);
        Assert.Equal("everyday", Pick());
        Assert.DoesNotContain("turn/start", rpc.Calls);
    }

    [Theory]
    [InlineData("Forever/A", "Retail/B")]
    [InlineData("Retail/B", "Forever/A")]
    public async Task AppliedSamplesBalanceSpeedAndVolumeOnlyWithComparableLinks(string client, string other)
    {
        var rpc = new CatalogRpc("adaptive");
        var list = await SubscriptionModels.ReadAsync(rpc, default);
        SubscriptionModels.Choice Pick(string preference = "auto", string? build = null) =>
            list.Choose(rpc, preference, "Advice", build ?? client, ContextTests.Update());
        async Task Record(string model, int ms, int tokens, bool linked = true, bool applied = true)
        {
            using var feedback = new SelectionFeedback();
            feedback.Choice = Pick(model);
            await Task.Yield();
            SelectionFeedback.Current!.Metrics = new(client, "Parsed", new(tokens, 0, tokens), 0, 0, 0, ms, 0, 0, [],
                new() { Reviewed = [.. StrategicOpportunities.Domains], Steps = 1, Accounted = 1,
                    ConcreteResult = true, Secondary = linked ? ["Quests"] : [] });
            feedback.Complete(applied);
        }
        for (var i = 0; i < 3; i++)
        {
            await Record("reasoner", 100, 100);
            await Record("incomplete", 10, 10, false);
            await Record("efficient", 100, 60);
            await Record("everyday", 30, 120, applied: i != 2);
        }
        Assert.Equal("efficient", Pick().Name);
        await Record("everyday", 30, 120);
        Assert.Equal("everyday", Pick().Name);
        Assert.Equal("reasoner", Pick(build: other).Name);
        Assert.Equal("reasoner", Pick("reasoner").Name);
        SelectionHistory.For(rpc).Observe(JsonNode.Parse("""{"rateLimits":{"primary":{"usedPercent":85}}}""")!.AsObject(),
            DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        Assert.Equal("efficient", Pick().Name);
        using (var scope = new SelectionFeedback())
        {
            scope.Choice = Pick();
            scope.Complete(false, rejected: true);
        }
        Assert.Equal("reasoner", Pick().Name);
        Assert.Null(SelectionFeedback.Current);
        Assert.DoesNotContain("turn/start", rpc.Calls);
    }

    [Fact]
    public async Task UnseenFamilyCanEnterAndLeaveTheSameAccountWithoutASettingChange()
    {
        var rpc = new CatalogRpc("adaptive");
        async Task<string> Pick() => (await SubscriptionModels.ReadAsync(rpc, default))
            .Choose(rpc, "auto", "Advice", "Retail/A", ContextTests.Update()).Name;
        Assert.Equal("reasoner", await Pick());
        rpc.OtherAccount = true;
        Assert.Equal("gpt-6.10-full", await Pick());
        rpc.OtherAccount = false;
        Assert.Equal("reasoner", await Pick());
    }

    [Theory]
    [InlineData("Advice")]
    [InlineData("Navigation")]
    [InlineData("Map search")]
    public void EmptyOrIncompleteResultsCannotWinBySpeed(string activity)
    {
        var rpc = new CatalogRpc();
        var list = new SubscriptionModels(["default", "fast"]);
        var update = ContextTests.Update();
        SubscriptionModels.Choice Pick(string preference) => list.Choose(rpc, preference, activity, "Forever/A", update);
        var links = new TurnLinks { Steps = 1, Accounted = 1, TravelSteps = 1, Routed = 1,
            Reviewed = [.. StrategicOpportunities.Domains.Skip(1)], ConcreteResult = activity != "Map search" };
        if (activity == "Navigation") links.TravelSteps = 2;
        for (var i = 0; i < 3; i++)
        {
            foreach (var model in list.Names)
                Pick(model).Applied(new("Forever", "Parsed", null, 0, 0, 0,
                    model == "fast" ? 1 : 100, 0, 0, [], links));
        }
        Assert.Equal("default", Pick("auto").Name);
    }

    private sealed class CatalogRpc(string mode = "") : ICodexRpc
    {
        internal List<string> Calls { get; } = [];
        internal bool OtherAccount { get; set; }
        public Task<JsonObject> RequestAsync(string method, object parameters, CancellationToken token)
        {
            Calls.Add(method);
            var cursor = JsonSerializer.SerializeToNode(parameters)?["cursor"]?.ToString();
            var json = method switch
            {
                "account/read" => mode == "signedOut" ? """{"account":null}""" : """{"account":{"type":"chatgpt"}}""",
                "modelProvider/capabilities/read" => mode == "noSearch" ? """{"webSearch":false}""" : """{"webSearch":true}""",
                "model/list" when mode == "failed" => throw new IOException(),
                "model/list" when mode == "empty" => """{"data":[]}""",
                "model/list" when OtherAccount => """{"data":[{"model":"gpt-6.10-full"}]}""",
                "model/list" when mode == "adaptive" => """
                    {"data":[{"model":"reasoner","isDefault":true},{"model":"everyday","description":"everyday work"},
                    {"model":"efficient","description":"efficient"},{"model":"incomplete"}]}
                    """,
                "model/list" when mode == "future" => """
                    {"data":[{"model":"new-family-12.14","isDefault":true,"description":"Advanced reasoning"},
                    {"model":"new-family-12.9","description":"Legacy fast everyday model"},
                    {"model":"new-family-12.12","description":"Everyday","supportedReasoningEfforts":[{"reasoningEffort":"high"}]},
                    {"model":"unversioned","description":"Model for everyday work","inputModalities":["text"]}]}
                    """,
                "model/list" when cursor == null || mode == "cycle" => """
                    {"data":[{"model":"gpt-6.9"},{"model":"gpt-7","hidden":true},{"model":"gpt-8","supportsWebSearch":false},
                    {"model":"gpt-9","inputModalities":["image"]},{"model":"gpt-6.10-small"}],"nextCursor":"page2"}
                    """,
                "model/list" when cursor == "page2" => """{"data":[{"model":"gpt-6.9"},{"model":"gpt-6.10-full","contextWindow":82000,"isDefault":true}]}""",
                _ => throw new InvalidOperationException(method)
            };
            return Task.FromResult(JsonNode.Parse(json)!.AsObject());
        }
        public IAsyncEnumerable<JsonObject> Notifications(CancellationToken token) => throw new InvalidOperationException();
    }
}
