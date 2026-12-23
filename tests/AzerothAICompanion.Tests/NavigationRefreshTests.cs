using System.Text.Json.Nodes;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class NavigationRefreshTests
{
    [Fact]
    public void NavigationPayloadKeepsTravelEvidenceWithoutUnrelatedTooltipsRecipesOrAuctions()
    {
        var state=State();
        state.Sections["inventory"]=new("available",Now-10,new() { ["items"]=new JsonArray(new JsonObject
            { ["itemId"]=123456, ["name"]="Carried travel item", ["count"]=1, ["tooltip"]=new string('x',20000) }) });
        state.Sections["trainer"]=new("available",Now,new() { ["offers"]=new string('y',20000) });
        state.Sections["recipes"]=new("available",Now,new() { ["recipes"]=new string('z',20000) });
        state.Sections["auctions"]=new("available",Now,new() { ["results"]=new string('a',20000) });
        state.Sections["spells"]=new("partial",Now-20,new() { ["known"]=new JsonArray(new JsonObject
            { ["spellId"]=234567, ["name"]="Known travel spell", ["description"]=new string('b',20000) }) });
        var input=JsonNode.Parse(NavigationRequests.Input(state,Now))!; var sections=input["sections"]!;
        Assert.Null(sections["trainer"]); Assert.Null(sections["recipes"]); Assert.Null(sections["auctions"]);
        Assert.Equal(123456,sections["inventory"]!["data"]!["items"]![0]!["itemId"]!.GetValue<int>());
        Assert.Equal(Now-10,sections["inventory"]!["observedAt"]!.GetValue<long>());
        Assert.Null(sections["inventory"]!["data"]!["items"]![0]!["tooltip"]);
        Assert.Equal("partial",sections["spells"]!["status"]!.GetValue<string>());
        Assert.Equal(234567,sections["spells"]!["data"]!["known"]![0]!["spellId"]!.GetValue<int>());
        Assert.NotNull(sections["quests"]!["data"]!["active"]![0]!["readyToTurnIn"]);
        Assert.True(input.ToJsonString().Length<System.Text.Json.JsonSerializer.Serialize(state.Sections,Protocol.Json).Length);
        Assert.Null(input["cachedNavigation"]!["nodes"]![0]!["position"]);
        Assert.NotNull(input["cachedNavigation"]!["edges"]![0]!["shapePoints"]);
        Assert.NotNull(input["cachedNavigation"]!["sources"]);
    }

    private const string Source = "https://example.com/sourced-road";
    private static readonly long Now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    private static CharacterState State()
    {
        var a = new NavigationNode("start", "Road start", 1455, .2, .3, Source);
        var b = new NavigationNode("old-id", "Destination", 1455, .5, .3, Source);
        var road = new NavigationEdge("road", a.Id, b.Id, "Walk", 100, 0, "Any", [], [a.Position, b.Position], Source, "Sourced road", true, GeometryKind: "Road");
        var state = ContextMerger.Apply(null, ContextTests.FutureClient()) with
        {
            Advice = new(NextSteps: "1. Visit the service.\n2. Turn in Fixture Quest."),
            Telemetry = new("available", Now, new() { ["mapId"] = 1455, ["x"] = .2, ["y"] = .3 }),
            AdviceMapPins = [new("quest-pin", 1455, "Destination", "Quest", .5, .3, "Research", Source, QuestId: 123, QuestPhase: "TurnIn", NextStep: true)]
        };
        state.Sections["quests"] = new("available", Now, new() { ["active"] = new JsonArray(new JsonObject { ["id"] = 123, ["title"] = "Fixture Quest", ["readyToTurnIn"] = true }) });
        state = ObjectivePlanner.Refresh(ResearchFixture.Ground(state,Now), Now);
        return state with { NavigationNetwork = new("Forever/fixture/71140", Now - 100, Now + 1000, [a, b], [road],
            [new(1, a.Id), new(2, b.Id, 123, "TurnIn")], [new("Road reference", Source)],
            AdviceFingerprint: NavigationNetworks.Fingerprint(state.Advice.NextSteps), GoalFingerprint: NavigationNetworks.Goals(state)) };
    }
    private sealed class Advisor(Recommendation answer) : IAdvisor
    {
        public Task<Recommendation> RecommendAsync(CharacterState state, ContextUpdate update, CancellationToken token) => Task.FromResult(answer);
    }

    [Fact]
    public void NavigationResearchReceivesDisconnectedStopsWithoutPrivatePositionOrAnAutomaticRetry()
    {
        var state = State(); var graph = state.NavigationNetwork!;
        var remote = new NavigationNode("unconnected", "Remote destination", 9999, .4, .5, Source);
        state = state with { Advice = new(NextSteps: "1. Visit Remote destination."),
            Telemetry = new("available", Now, new() { ["mapId"] = 1455, ["x"] = .123456, ["y"] = .654321 }) };
        state = state with { NavigationNetwork = graph with { Nodes = [.. graph.Nodes, remote], Stops = [new(1, remote.Id)],
            AdviceFingerprint = NavigationNetworks.Fingerprint(state.Advice.NextSteps) } };
        var input = JsonNode.Parse(NavigationRequests.Input(state, Now))!;
        var coverage = input["cachedNavigationCoverage"]!;
        Assert.True(coverage["matchesCurrentAdvice"]!.GetValue<bool>());
        Assert.Equal(1455, coverage["observedStartMapId"]!.GetValue<int>());
        Assert.Equal(remote.Id, coverage["disconnectedStops"]![0]!["toNodeId"]!.GetValue<string>());
        Assert.Contains(remote.Id, coverage["isolatedNodeIds"]!.AsArray().Select(id => id!.GetValue<string>()));
        Assert.DoesNotContain("0.123456", input.ToJsonString()); Assert.DoesNotContain("0.654321", input.ToJsonString());
        Assert.Null(AutomaticRefresh.Required(state, Now)); Assert.Empty(state.AutomaticAttempts);
    }

    [Fact]
    public async Task IncompleteNavigationCannotReplaceSavedDirectionsAndCompleteResearchReplacesThemTogether()
    {
        var directory = Path.Combine(Path.GetTempPath(), "AzerothAICompanion-published-navigation-" + Guid.NewGuid());
        try
        {
            var state = State();
            state = state with { Advice = state.Advice with { NextSteps = state.Advice.NextSteps + "\n3. Visit the onward town." } };
            var graph = state.NavigationNetwork!;
            var onward = new NavigationNode("onward", "Onward town", 1432, .2, .3, Source);
            graph = graph with { Nodes = [.. graph.Nodes, onward], Stops = [.. graph.Stops, new(3, onward.Id)],
                Edges = [.. graph.Edges, new("exit", "old-id", onward.Id, "Transition", 10, 0, "Any", [], [], Source, "Sourced exit")],
                AdviceFingerprint = NavigationNetworks.Fingerprint(state.Advice.NextSteps) };
            state = state with { NavigationNetwork = graph };
            state = state with { Advice = state.Advice with { Navigation = "Previous complete directions." } };
            var store = new SqliteCharacterStore(directory); await store.SaveAsync(state, default);
            var incomplete = graph with { Stops = [graph.Stops[1]], UpdatedAt = Now };
            var engine = new ObservationEngine(store, new Advisor(new("Research returned.", graph.Sources, "fake", true,
                Advice: new(Navigation: "Incomplete replacement directions."), NavigationNetwork: incomplete)), TimeProvider.System);
            var receipt = await engine.AskAsync(state.CharacterId, NavigationRequests.Question, null, false, default);
            var restored = (await new SqliteCharacterStore(directory).LoadAsync(state.CharacterId, default))!;
            Assert.Equal(state.Advice.Navigation, restored.Advice.Navigation);
            Assert.Equal(state.Advice.Navigation, receipt.Advice!.Navigation);
            Assert.Equal("Incomplete replacement directions.", restored.BackgroundConversation[^1].Advice!.Navigation);
            Assert.False(NavigationPlanner.Build(restored, null, null, Now).Complete);
            engine = new ObservationEngine(store, new Advisor(new("Complete route returned.", graph.Sources, "fake", true,
                Advice: new(Navigation: "Complete replacement directions."), NavigationNetwork: graph with { UpdatedAt = Now + 1 })), TimeProvider.System);
            await engine.AskAsync(state.CharacterId, NavigationRequests.Question, null, false, default);
            restored = (await store.LoadAsync(state.CharacterId, default))!;
            Assert.True(NavigationPlanner.Build(restored, null, null, Now).Complete);
            Assert.Equal("Complete replacement directions.", restored.Advice.Navigation);
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, true); }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SuccessfulAdviceRefreshKeepsRoadsBindsCurrentQuestAndSurvivesRestart(bool suppliesSparseNetwork)
    {
        var directory = Path.Combine(Path.GetTempPath(), "AzerothAICompanion-route-refresh-" + Guid.NewGuid());
        try
        {
            var state = State(); var old = state.NavigationNetwork!;
            var advice = new AdviceSections(NextSteps: "1. **Bring the quest item** for [Fixture Quest](https://example.com/quest=123).\n2. Find suitable work in another town.");
            var sparse = new NavigationNetwork(old.ClientKey, Now, Now + 2000, [old.Nodes[1] with { Id = "new-id" }], [],
                [new(1, "new-id", 123, "TurnIn")], old.Sources, ReservedCopper: 50,
                AdviceFingerprint: NavigationNetworks.Fingerprint(advice.NextSteps), GoalFingerprint: NavigationNetworks.Goals(state));
            var store = new SqliteCharacterStore(directory); await store.SaveAsync(state, default);
            var engine = new ObservationEngine(store, new Advisor(new("Updated advice", old.Sources, "fake", Advice: advice,
                NavigationNetwork: suppliesSparseNetwork ? sparse : null)), TimeProvider.System);
            await engine.AskAsync(state.CharacterId, "Update my advice", null, false, default);
            var restored = (await new SqliteCharacterStore(directory).LoadAsync(state.CharacterId, default))!;
            var result = NavigationPlanner.Build(restored, null, null, Now + 1);
            Assert.Equal(1, result.Route.CompletedStops); Assert.NotEmpty(result.Paths);
            Assert.Equal(123, result.NextStop!.QuestId); Assert.Equal(1, result.NextStop.AdviceStep);
            Assert.Single(restored.NavigationNetwork!.Edges);
            Assert.Equal(old.ResearchedAt, restored.NavigationNetwork.ResearchedAt);
            Assert.Equal(old.ExpiresAt, restored.NavigationNetwork.ExpiresAt);
            Assert.Equal(suppliesSparseNetwork ? 50 : old.ReservedCopper, restored.NavigationNetwork.ReservedCopper);
            Assert.Equal(advice.NextSteps, restored.Advice.NextSteps);
            if (suppliesSparseNetwork) Assert.Equal("new-id", restored.NavigationNetwork.Edges[0].To);
            else Assert.False(result.Complete);
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, true); }
    }

    [Fact]
    public void ChangedDestinationInvalidatesOldIncidentRoadsInsteadOfCreatingAShortcut()
    {
        var old = State().NavigationNetwork!;
        var changed = old with { Nodes = [old.Nodes[1] with { X = .7 }], Edges = [], Stops = [new(1, old.Nodes[1].Id)], ResearchedAt = Now };
        var merged = NavigationNetworkUpdates.Apply(old, changed, Now)!;
        Assert.Empty(merged.Edges); Assert.Equal(.7, merged.Nodes.Single(n => n.Id == "old-id").X);
        var alias = changed with { Nodes = [changed.Nodes[0] with { Id = "different-id" }], Stops = [new(1, "different-id")] };
        var renamed = NavigationNetworkUpdates.Apply(old, alias, Now)!;
        Assert.Empty(renamed.Edges); Assert.DoesNotContain(renamed.Nodes, n => n.Id == "old-id");
    }

    [Fact]
    public void ExpiredOrDifferentBuildReferencesAreNotRetainedAndIncomingItineraryOwnsBudgetAndStops()
    {
        var old = State().NavigationNetwork!;
        var next = old with { Nodes = [old.Nodes[1]], Edges = [], Stops = [new(1, old.Nodes[1].Id)], ReservedCopper = 900, ResearchedAt = Now };
        Assert.Same(next, NavigationNetworkUpdates.Apply(old with { ExpiresAt = Now }, next, Now));
        Assert.Same(next, NavigationNetworkUpdates.Apply(old with { ClientKey = "different/build" }, next, Now));
        var merged = NavigationNetworkUpdates.Apply(old, next, Now)!;
        Assert.Equal(next.Stops, merged.Stops); Assert.Equal(900, merged.ReservedCopper);
        Assert.True(NavigationNetworks.Valid(merged));
    }

    [Fact]
    public void FractionalWalkingTimesCannotCreatePhantomTransportCooldownWaits()
    {
        var state = State(); var graph = state.NavigationNetwork!;
        graph = graph with { Edges = [graph.Edges[0] with { Seconds = 17.123456789 },
            new("crossing", "old-id", "start", "Boat", 123.456789, 0, "Any", [], [], Source, "Sourced crossing")] };
        var route = NavigationSolver.Find(graph, "start", ["old-id", "start"], 0, "Any", new HashSet<string>(), now: Now);
        Assert.All(route.Legs, leg => Assert.Equal(0, leg.WaitSeconds));
    }

    [Fact]
    public void PartialRepliesCannotDowngradeAnUnchangedReviewedAccessPathToUnknownGeometry()
    {
        var old = State().NavigationNetwork!;
        var incoming = old with { ResearchedAt = Now, Edges = [old.Edges[0] with { GeometryKind = "Unknown" }] };
        var merged = NavigationNetworkUpdates.Apply(old, incoming, Now)!;
        Assert.True(Assert.Single(merged.Edges).HasGroundGeometry);
        Assert.Equal(1, NavigationSolver.Find(merged, "start", ["old-id"], 0, "Alliance", new HashSet<string>(), now: Now).CompletedStops);
        incoming = incoming with { Nodes = [incoming.Nodes[0], incoming.Nodes[1] with { X = .7 }],
            Edges = [incoming.Edges[0] with { ShapePoints = [incoming.Nodes[0].Position, new(.7,.3)] }] };
        Assert.False(Assert.Single(NavigationNetworkUpdates.Apply(old, incoming, Now)!.Edges).HasGroundGeometry);
    }

    [Fact]
    public void RewordedAdviceBindsAnyCurrentNamedNpcDestinationWithoutRetainingItsOldQuestStop()
    {
        foreach (var category in new[] { "Landmark", "Vendor", "Inn" })
        {
            var state = State() with { Advice = new(NextSteps: "1. Visit Destination for suitable work."),
                AdviceMapPins = [new("npc", 1455, "Destination", category, .5, .3, "Research", Source, NextStep: true)] };
            state=ResearchFixture.Ground(state,Now);
            var result = NavigationPlanner.Build(state, null, null, Now);
            Assert.Equal(1, result.Route.CompletedStops); Assert.Equal(0, result.NextStop!.QuestId);
            Assert.Equal("old-id", result.NextStop.NodeId); Assert.NotEmpty(result.Paths);
            var ambiguous = state with { AdviceMapPins = [..state.AdviceMapPins, state.AdviceMapPins[0] with { Id = "other-place", X = .7 }] };
            Assert.Empty(NavigationPlanner.Build(ResearchFixture.Ground(ambiguous,Now), null, null, Now).Paths);
            Assert.Empty(NavigationPlanner.Build(state with { Advice = new(NextSteps: "1. Visit Destinationville.") }, null, null, Now).Paths);
        }
    }

    [Fact]
    public void RewordedAdviceCannotResurrectRemovedQuestOrItsSupersededLocation()
    {
        var state = State() with { Advice = new(NextSteps: "1. Turn in Fixture Quest.") };
        Assert.NotEmpty(NavigationPlanner.Build(state, null, null, Now).Paths);
        var changed = ResearchFixture.Ground(state with { AdviceMapPins = [state.AdviceMapPins[0] with { X = .7 }] },Now);
        Assert.Empty(NavigationPlanner.Build(changed, null, null, Now).Paths);
        state.Sections["quests"].Data!["active"] = new JsonArray();
        Assert.Empty(NavigationPlanner.Build(state, null, null, Now).Paths);
    }
}
