using System.Text.Json;
using System.Text.Json.Nodes;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class NavigationConsistencyTests
{
    private const string Source = "https://example.com/fixture-map";
    private static CharacterState State()
    {
        var state = ContextMerger.Apply(null, ContextTests.Update()) with
        {
            Advice = new(NextSteps: "1. Gather the fixture supplies, then return to the Quest keeper.", Navigation: "Use the provider's proposed route."),
            Telemetry = new("available", 1000, new() { ["mapId"] = 1455, ["x"] = .2, ["y"] = .3 })
        };
        state.Sections["client"] = new("available", 1000, new() { ["flavor"] = "Forever", ["version"] = "1", ["build"] = "directions-fixture" });
        state.Sections["character"].Data!["moneyCopper"] = 200;
        state.Sections["quests"] = new("available", 1000, new() { ["active"] = new JsonArray(new JsonObject
            { ["id"] = 777, ["title"] = "Fixture supplies", ["complete"] = false, ["readyToTurnIn"] = false }) });
        var start = new NavigationNode("start", "Start", 1455, .2, .3, Source, "flight:1");
        var arrival = new NavigationNode("arrival", "Landing", 1426, .2, .3, Source, "flight:2");
        var objective = new NavigationNode("objective", "Supply area", 1426, .4, .3, Source);
        var keeper = new NavigationNode("keeper", "Quest keeper", 1426, .5, .3, Source);
        var approach = new NavigationNode("approach", "Sourced approach", 1455, .21, .3, Source);
        NavigationEdge Road(NavigationNode a, NavigationNode b) => new(a.Id + b.Id, a.Id, b.Id, "Walk", 30, 0, "Any", [],
            [a.Position, b.Position], Source, "Sourced road", true, GeometryKind: "Road");
        var graph = new NavigationNetwork(SqliteKnowledgeStore.ClientKey(state)!, 1000, 10000, [start, arrival, objective, keeper, approach],
            [new("flight", start.Id, arrival.Id, "Flight", 20, 100, "Any", ["flight:1", "flight:2"], [], Source, "Flight"),
             new("tram", start.Id, arrival.Id, "Tram", 200, 0, "Any", [], [], Source, "Free transfer"), Road(approach, start), Road(arrival, objective), Road(objective, keeper)],
            [new(1, objective.Id, 777, "Objective"), new(1, keeper.Id, 777, "TurnIn")], [new("Roads", Source)],
            AdviceFingerprint: NavigationNetworks.Fingerprint(state.Advice.NextSteps), GoalFingerprint: NavigationNetworks.Goals(state));
        state = state with { NavigationNetwork = graph, AssessedSections = new(state.Sections),
            TravelKnowledge = new(graph.ClientKey, [new("flight:1", "Start", 1455, false, 1000, "TaxiWindow"),
                new("flight:2", "Landing", 1426, false, 1000, "TaxiWindow")], []) };
        var context = NavigationDirections.Capture(state, new("Reviewed", graph.Sources, "fake", WebResearchPerformed: true, Advice: state.Advice), "navigation", 1000);
        return state with { NavigationAdviceContext = context };
    }

    [Fact]
    public void NarrativeAndDrawingUseTheSameLocallyAffordableLegsWithoutAnotherLlmCall()
    {
        var state = State(); var session = new NavigationSession();
        var flight = session.Update(state, PlayerMapSnapshot.From(state), 1000);
        Assert.True(flight.Complete, flight.Route.Status); Assert.True(flight.LocalDirections);
        Assert.Contains("Flight:", flight.Text); Assert.DoesNotContain("Tram:", flight.Text);
        Assert.DoesNotContain(state.Advice.Navigation, flight.Text);
        Assert.Contains(flight.Route.Legs, leg => leg.Edge.Mode == "Flight");
        state.Sections["character"].Data!["moneyCopper"] = 0;
        var free = session.Update(state, PlayerMapSnapshot.From(state), 1001);
        Assert.True(free.Complete, free.Route.Status); Assert.Contains("Tram:", free.Text); Assert.DoesNotContain("Flight:", free.Text);
        Assert.Contains(free.Route.Legs, leg => leg.Edge.Mode == "Tram"); Assert.Equal(0, free.Route.CostCopper);
        Assert.Equal("Use the provider's proposed route.", state.Advice.Navigation); Assert.Empty(state.AutomaticAttempts);
    }

    [Fact]
    public void InteractionsSharingOneRoadAccessRemainInTheDirectionsWithoutInventingAWalkingLeg()
    {
        var state = State(); var graph = state.NavigationNetwork!;
        var objective = graph.Nodes.Single(node => node.Id == "objective");
        var keeper = graph.Nodes.Single(node => node.Id == "keeper");
        graph = graph with { Nodes = graph.Nodes.Select(node => node == keeper ? node with { X = objective.X, Y = objective.Y } : node).ToList(),
            Edges = graph.Edges.Where(edge => edge.From != keeper.Id && edge.To != keeper.Id).ToList() };
        var plan = NavigationPlanner.Build(state with { NavigationNetwork = graph }, null, null, 1000);
        Assert.True(plan.Complete, plan.Route.Status); Assert.Equal(2, plan.Route.CompletedStops);
        Assert.Contains("**Supply area**", plan.Text); Assert.Contains("**Quest keeper**", plan.Text);
        Assert.Contains("after completing the preceding objective, use the same marked road access.", plan.Text);
        Assert.DoesNotContain(plan.Route.Legs, leg => leg.AdviceStep == 2);
    }

    [Fact]
    public void APlannedReturnHasGeometryButCannotClaimTheQuestIsReadyOrCompleteIt()
    {
        var state = State(); var before = JsonSerializer.Serialize(state, Protocol.Json);
        var plan = new NavigationSession().Update(state, PlayerMapSnapshot.From(state), 1000);
        Assert.True(plan.Complete, plan.Route.Status); Assert.Equal(2, plan.Route.CompletedStops);
        Assert.Equal("Objective", plan.NextStop!.QuestPhase); Assert.Contains("after completing the preceding objective", plan.Text);
        Assert.Contains(plan.Paths, path => path.ShapePoints?.Contains(new(.5, .3)) == true);
        Assert.Equal(before, JsonSerializer.Serialize(state, Protocol.Json));
        var ungrounded = state with { NavigationNetwork = state.NavigationNetwork! with { Stops = [new(1, "keeper", 777, "TurnIn")] } };
        Assert.Empty(NavigationPlanner.Build(ungrounded, PlayerMapSnapshot.From(ungrounded), null, 1000).Paths);
    }

    [Fact]
    public void ObservedObjectiveCompletionAdvancesOnlyThePhaseAndKeepsTheSourcedReturnRoad()
    {
        var state = State();
        state.Sections["quests"] = new("available", 1001, new() { ["active"] = new JsonArray(new JsonObject
            { ["id"] = 777, ["title"] = "Fixture supplies", ["complete"] = true, ["readyToTurnIn"] = true }) });
        state = state with { AssessedSections = new(state.Sections) };
        var plan = new NavigationSession().Update(state, PlayerMapSnapshot.From(state), 1001);
        Assert.True(plan.Complete, plan.Route.Status); Assert.Equal("TurnIn", plan.NextStop!.QuestPhase);
        Assert.Equal(1, plan.Route.RequestedStops); Assert.NotEmpty(plan.Paths);
        Assert.Empty(state.NavigationOptions.CompletedStops ?? []);
    }

    [Fact]
    public void PendingWorkRetainsThePublishedLocalProseAndPencilRestoresThoseExactPaths()
    {
        var state = State(); var display = new NavigationDisplay(); var position = PlayerMapSnapshot.From(state);
        var original = display.Update(state, position, 1000).Progression;
        Assert.True(original.LocalDirections); Assert.NotEmpty(original.Paths);
        state = state with { PendingEvents = [new(state.SessionId, new(1, "equipment_changed", "gear", 1001), 1001)] };
        var pending = display.Update(state, position, 1001);
        Assert.True(pending.Progression.Retained); Assert.Equal(original.Text, pending.Progression.Text);
        Assert.Equal(original.UpdatedAt, pending.Progression.UpdatedAt); Assert.Empty(pending.Progression.Paths);
        display.Select(state.CharacterId, false);
        var drawn = display.Update(state, position, 1001).Progression;
        Assert.Equal(original.Paths, drawn.Paths); Assert.Equal(original.Text, drawn.Text);
        Assert.Null(drawn.CompletionKey); Assert.Empty(state.AutomaticAttempts);
    }

    [Fact]
    public void CompletionIsScopedToTheQuestPhaseAndPublishedPlanRatherThanAnNpcAlone()
    {
        var graph = State().NavigationNetwork!;
        var objective = graph.Stops[0];
        var key = NavigationPlanner.CompletionKey(graph, objective);
        Assert.NotEqual(key, NavigationPlanner.CompletionKey(graph, objective with { QuestPhase = "TurnIn" }));
        Assert.NotEqual(key, NavigationPlanner.CompletionKey(graph, objective with { QuestId = 778 }));
        Assert.NotEqual(key, NavigationPlanner.CompletionKey(graph with { AdviceFingerprint = "another-plan" }, objective));
        Assert.Equal(key, NavigationPlanner.CompletionKey(graph with { ReservedCopper = 100, UpdatedAt = 1001 }, objective));
        Assert.DoesNotContain("1000:1:objective", key);
    }
}
