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

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AutomaticEffortLearnsFromComparableMeasuredPairs(bool withAdviceRepair)
    {
        var rpc = new CatalogRpc("efforts");
        var models = await SubscriptionModels.ReadAsync(rpc, default);
        SubscriptionModels.Choice Pick(string model = "auto", string effort = "auto", string client = "Forever/A") =>
            models.Choose(rpc, model, "Advice", client, ContextTests.Update(), effort);
        TurnMetrics Sample(string effort, int milliseconds, int locations = 1, int tokens = 100) =>
            new("Forever", "Parsed", new(tokens, 0, tokens), 0, 0, 0, milliseconds, 0, 0, [],
                new() { Reviewed = [.. StrategicOpportunities.Domains], Steps = 1, Accounted = 1,
                    ConcreteResult = true, GroundedDestinations = locations }) { Effort = effort };

        Assert.Null(Pick().Effort);
        for (var i = 0; i < 3; i++)
        {
            Pick("reasoner").Applied(Sample("high", 100));
            var medium = Pick("reasoner", "medium");
            if (withAdviceRepair)
            {
                using var feedback = new SelectionFeedback();
                feedback.Begin(medium);
                feedback.Metrics = Sample("medium", 35, tokens: 50);
                feedback.Begin(medium);
                feedback.Metrics = Sample("medium", 25, locations: 0, tokens: 50);
                feedback.ResolveAdviceRepair(retainedOriginal: true);
                feedback.Complete(applied: true);
            }
            else
                medium.Applied(Sample("medium", 60));
            Pick("reasoner", "low").Applied(Sample("low", 25, locations: 0));
        }
        Assert.Equal("reasoner", Pick().Name);
        Assert.Equal("medium", Pick().Effort);
        Assert.Equal("medium", Pick("reasoner").Effort);
        Assert.Equal("high", Pick(effort: "high").Effort);
        Assert.Null(Pick(client: "Retail/B").Effort);
        Assert.Equal("alternate", Pick(effort: "xhigh").Name);
        Assert.Equal("xhigh", Pick(effort: "xhigh").Effort);

        Pick().Rejected();
        Assert.Null(Pick().Effort);
        Assert.DoesNotContain("turn/start", rpc.Calls);
    }

    [Fact]
    public async Task AutomaticAdviceCanPreferFewerStepsWithTheSameGroundedCoverage()
    {
        var rpc = new CatalogRpc("efforts");
        var models = await SubscriptionModels.ReadAsync(rpc, default);
        SubscriptionModels.Choice Pick(string model = "auto", string effort = "auto") =>
            models.Choose(rpc, model, "Advice", "Forever/A", ContextTests.Update(), effort);
        TurnMetrics Sample(string effort, int milliseconds, int steps, int locations) =>
            new("Forever", "Parsed", new(100, 0, 100), 0, 0, 0, milliseconds, 0, 0, [],
                new() { Reviewed = [.. StrategicOpportunities.Domains], Steps = steps, Accounted = steps,
                    ConcreteResult = true, Selected = ["Quests"], GroundedDestinations = locations }) { Effort = effort };
        for (var i = 0; i < 3; i++)
        {
            Pick("reasoner").Applied(Sample("high", 100, 5, 2));
            Pick("reasoner", "medium").Applied(Sample("medium", 60, 2, 2));
            Pick("reasoner", "low").Applied(Sample("low", 25, 2, 1));
        }
        Assert.Equal("medium", Pick().Effort);
        Assert.Equal("high", Pick(effort: "high").Effort);
        Assert.DoesNotContain("turn/start", rpc.Calls);
    }

    [Theory]
    [InlineData("Retail campaign returner", false)]
    [InlineData("Retail max level group regular", true)]
    [InlineData("Forever pre-talent solo levelling", false)]
    [InlineData("Forever healer with a partial party", true)]
    public async Task AutoLearnsComparableWeightedAdviceInTheSamePlaystyle(string scenario, bool hasAlternateModel)
    {
        var rpc = new CatalogRpc("efforts");
        var models = await SubscriptionModels.ReadAsync(rpc, default);
        if (!hasAlternateModel) models = models with { Names = ["reasoner"] };
        var state = ReleaseAdviceProfileTests.Snapshot(scenario);
        var original = state.Preferences.GoalPreferences;
        var strongest = original.Goals.Max(goal => goal.Weight);
        var weaker = original.Goals.Min(goal => goal.Weight);
        var swapped = state with { Preferences = state.Preferences with
        {
            GoalPreferences = original with
            {
                Goals = original.Goals.Select(goal => goal with { Weight = GoalPreferences.Total - goal.Weight }).ToList()
            }
        } };
        var client = SqliteKnowledgeStore.ClientKey(state)!;

        SubscriptionModels.Choice Pick(CharacterState context, string model = "auto", string effort = "auto") =>
            models.Choose(rpc, model, "Advice", client, ContextTests.Update(), effort, captured: context);

        TurnMetrics Sample(string effort, int milliseconds, int coveredWeight, int priorityGoals, bool gearAdvice = true) =>
            new(client, "Parsed", new(100, 0, 100), 0, 0, 0, milliseconds, 0, 0, [],
                new() { Reviewed = [.. StrategicOpportunities.Domains], Steps = 1, Accounted = 1,
                    ConcreteResult = true, PublishedGoalWeight = coveredWeight, PublishedPriorityGoals = priorityGoals,
                    PublishedGearAdvice = gearAdvice, PublishedInventoryAdvice = !gearAdvice })
                { Effort = effort };

        for (var i = 0; i < 3; i++)
        {
            Pick(state, "reasoner").Applied(Sample("high", 100, strongest, 1));
            Pick(state, "reasoner", "medium").Applied(Sample("medium", 60, strongest, 1));
            Pick(state, "reasoner", "low").Applied(Sample("low", 25, weaker, 0));
            if (hasAlternateModel) Pick(state, "alternate", "xhigh").Applied(Sample("xhigh", 20, weaker, 0));
        }

        Assert.Equal("reasoner", Pick(state).Name);
        Assert.Equal("medium", Pick(state).Effort);
        Assert.Null(Pick(swapped).Effort);

        for (var i = 0; i < 3; i++)
        {
            Pick(swapped, "reasoner").Applied(Sample("high", 100, strongest, 1));
            Pick(swapped, "reasoner", "medium").Applied(Sample("medium", 60, strongest, 1));
            Pick(swapped, "reasoner", "low").Applied(Sample("low", 25, strongest, 1, gearAdvice: false));
            if (hasAlternateModel) Pick(swapped, "alternate", "xhigh").Applied(Sample("xhigh", 30, strongest, 1));
        }

        Assert.Equal(hasAlternateModel ? "alternate" : "reasoner", Pick(swapped).Name);
        Assert.Equal(hasAlternateModel ? "xhigh" : "medium", Pick(swapped).Effort);
        Assert.Equal("medium", Pick(state).Effort);
        Assert.DoesNotContain("turn/start", rpc.Calls);
    }

    [Theory]
    [InlineData("Retail campaign returner")]
    [InlineData("Forever healer with a partial party")]
    public async Task MeasuredQuestUpdatesAndFullReassessmentsChooseIndependently(string scenario)
    {
        var rpc = new CatalogRpc("efforts");
        var models = await SubscriptionModels.ReadAsync(rpc, default);
        var itinerary = new ProgressionItinerary([new("step", 1, "Continue the plan.", [], true, [], [], "", [])]);
        var state = ReleaseAdviceProfileTests.Snapshot(scenario) with
        {
            AssessedAt = 999, Advice = new(NextSteps: itinerary.Text, Itinerary: itinerary)
        };
        var routine = ContextTests.Update() with { Events = [new(1, "quest_accepted", "42", 1000)] };
        var reassessment = routine with { Events = [.. routine.Events, new(2, "level_changed", "35", 1000)] };
        Assert.True(ChatGptAdvisor.RoutineAdvice(state, routine));
        Assert.False(ChatGptAdvisor.RoutineAdvice(state, reassessment));

        var client = SqliteKnowledgeStore.ClientKey(state)!;
        SubscriptionModels.Choice Pick(ContextUpdate update, string model = "auto", string effort = "auto") =>
            models.Choose(rpc, model, "Advice", client, update, effort, captured: state);

        var sample = AdviceTurn(100, 100, 2) with { Effort = "high" };
        for (var i = 0; i < 3; i++)
        {
            Pick(routine, "reasoner").Applied(sample);
            Pick(routine, "reasoner", "medium").Applied(sample with { DurationMs = 55, Effort = "medium" });
        }
        Assert.Equal("medium", Pick(routine).Effort);
        Assert.Null(Pick(reassessment).Effort);

        for (var i = 0; i < 3; i++)
        {
            Pick(reassessment, "reasoner").Applied(sample);
            Pick(reassessment, "alternate", "xhigh").Applied(sample with { DurationMs = 65, Effort = "xhigh" });
        }
        Assert.Equal("alternate", Pick(reassessment).Name);
        Assert.Equal("xhigh", Pick(reassessment).Effort);
        Assert.Equal("reasoner", Pick(routine).Name);
        Assert.Equal("medium", Pick(routine).Effort);
        Assert.DoesNotContain("turn/start", rpc.Calls);
    }

    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 2)]
    public void AppliedAdviceRepairUsesPublishedQualityAndBothTurnCosts(bool retainedOriginal, int destinations)
    {
        TurnMetrics? sample = null;
        var choice = new SubscriptionModels.Choice("model", "medium", "", () => { }, metrics => sample = metrics);
        using var feedback = new SelectionFeedback();
        feedback.Begin(choice);
        feedback.Metrics = AdviceTurn(80, 120, 1);
        feedback.Begin(choice);
        feedback.Metrics = AdviceTurn(130, 180, 2);
        feedback.ResolveAdviceRepair(retainedOriginal);
        Assert.Null(sample);
        feedback.Complete(applied: true);

        Assert.NotNull(sample);
        Assert.Equal(210, sample.DurationMs);
        Assert.Equal(300, sample.Usage!.TotalTokens);
        Assert.Equal(destinations, sample.Links!.GroundedDestinations);
    }

    [Theory]
    [InlineData("different model")]
    [InlineData("different effort")]
    [InlineData("unapplied")]
    [InlineData("unparsed")]
    [InlineData("unattributed")]
    public void AdviceRepairOnlyTeachesAnAppliedComparablePair(string condition)
    {
        var samples = new List<TurnMetrics>();
        var choice = new SubscriptionModels.Choice("model", "medium", "", () => { }, samples.Add);
        using var feedback = new SelectionFeedback();
        feedback.Begin(choice);
        feedback.Metrics = AdviceTurn(80, 120, 1);
        feedback.Begin(condition == "different model" ? choice with { Name = "other" } : choice);
        feedback.Metrics = AdviceTurn(130, 180, 2) with
        {
            Effort = condition == "different effort" ? "high" : "medium",
            Outcome = condition == "unparsed" ? "Rejected" : "Parsed"
        };
        if (condition != "unattributed") feedback.ResolveAdviceRepair(retainedOriginal: true);
        feedback.Complete(applied: condition != "unapplied");
        Assert.Empty(samples);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(0L)]
    public void AdviceRepairWithUnreportedUsageDoesNotUnderstateTokenCost(long? secondTokens)
    {
        var samples = new List<TurnMetrics>();
        var choice = new SubscriptionModels.Choice("model", "medium", "", () => { }, samples.Add);
        using var feedback = new SelectionFeedback();
        feedback.Begin(choice);
        feedback.Metrics = AdviceTurn(80, 120, 1);
        feedback.Begin(choice);
        feedback.Metrics = AdviceTurn(130, 180, 2) with
        {
            Usage = secondTokens is long count ? new(count, 0, count) : null
        };
        feedback.ResolveAdviceRepair(retainedOriginal: true);
        feedback.Complete(applied: true);
        var sample = Assert.Single(samples);
        Assert.Equal(210, sample.DurationMs);
        Assert.Null(sample.Usage);
    }

    private static TurnMetrics AdviceTurn(long milliseconds, long tokens, int destinations) =>
        new("Retail", "Parsed", new(tokens, 0, tokens), 0, 0, 0, milliseconds, 0, 0, [],
            new() { Reviewed = [.. StrategicOpportunities.Domains], Steps = 2, Accounted = 2,
                ConcreteResult = true, GroundedDestinations = destinations }) { Effort = "medium" };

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
                "model/list" when mode == "efforts" => """
                    {"data":[{"model":"reasoner","isDefault":true,"supportedReasoningEfforts":[
                    {"reasoningEffort":"high"},{"reasoningEffort":"medium"},{"reasoningEffort":"low"}]},
                    {"model":"alternate","supportedReasoningEfforts":[{"reasoningEffort":"xhigh"}]}]}
                    """,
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
