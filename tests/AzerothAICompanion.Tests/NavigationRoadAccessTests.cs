using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class NavigationRoadAccessTests
{
    [Fact]
    public void AnUnboundHearthstoneCannotPreventLocalWalkingAccessToAnInn()
    {
        var state=State(); var graph=state.NavigationNetwork!;
        var stone=new NavigationEdge("old-bind","road-a","npc","Hearthstone",10,0,"Any",
            ["item:6948","ready:item:6948"],[],Source,"A different bind",BindName:"Unobserved inn");
        state=state with {NavigationNetwork=graph with {Edges=[..graph.Edges,stone]}};
        var plan=NavigationPlanner.Build(state,null,null,1001);
        Assert.True(plan.Complete,plan.Route.Status); Assert.NotEmpty(plan.Paths);
        Assert.DoesNotContain(plan.Route.Legs,leg=>leg.Edge.Mode=="Hearthstone");
        Assert.Equal("npc",plan.NextStop!.NodeId); Assert.Empty(state.AutomaticAttempts);
    }

    [Fact]
    public void AnUnmappedManualApproachDoesNotEraseTheSupportedRoadsTowardTheDestination()
    {
        var state=State(.36);
        var plan=NavigationPlanner.Build(state,null,null,1001);
        Assert.NotEmpty(plan.Paths); Assert.False(plan.Complete); Assert.True(plan.NeedsResearch);
        Assert.All(plan.Paths.Where(path=>path.Geometry=="Path"),path=>Assert.All(path.ShapePoints!,point=>Assert.Equal(.3,point.Y,10)));
        Assert.Contains("final approach is not mapped",plan.Text);
        Assert.Equal("npc",plan.NextStop!.NodeId); Assert.Equal("Manual",plan.NextStop.Completion);
        var arrival=state with {NavigationNetwork=state.NavigationNetwork! with {Stops=[new(1,"npc",Completion:"Arrival")]}};
        Assert.Empty(NavigationPlanner.Build(arrival,null,null,1001).Paths);
        Assert.Empty(state.NavigationOptions.CompletedStops??[]); Assert.Empty(state.AutomaticAttempts);
        var current=state with {Advice=new(NextSteps:"1. Visit Current researched destination.")};
        current=current with {NavigationNetwork=current.NavigationNetwork! with {AdviceFingerprint=NavigationNetworks.Fingerprint(current.Advice.NextSteps)}};
        Assert.NotEmpty(NavigationRequests.Coverage(current,1001)!.DisconnectedStops);
        Assert.False(NavigationRequests.NeedsRepair(current,new("Done",current.NavigationNetwork!.Sources,"fake",
            NavigationNetwork:current.NavigationNetwork),1001));
    }

    private const int Map = 90123;
    private const string Source = "https://example.com/sourced-road";
    private static CharacterState State(double destinationY = .309, bool bidirectional = true)
    {
        var a = new NavigationNode("road-a", "Road start", Map, .2, .3, Source);
        var b = new NavigationNode("road-b", "Road end", Map, .8, .3, Source);
        var goal = new NavigationNode("npc", "Current researched destination", Map, .45, destinationY, Source);
        return ContextMerger.Apply(null, ContextTests.Update()) with
        {
            Telemetry = new("available", 1000, new() { ["mapId"] = Map, ["x"] = .25, ["y"] = .3 }),
            NavigationNetwork = new("Forever/1.60.1/71139", 1000, long.MaxValue, [a, b, goal],
                [new("road", a.Id, b.Id, "Walk", 100, 0, "Any", [], [a.Position, new(.5, .3), b.Position],
                    Source, "Sourced centerline", bidirectional, GeometryKind: "Road")], [new(1, goal.Id)], [new("Road", Source)])
        };
    }

    [Fact]
    public void NearbyDestinationUsesTheExistingRoadAndKeepsItsActualMarkerAndCompletionIdentity()
    {
        var state = State(); var saved = state.NavigationNetwork!;
        var plan = NavigationPlanner.Build(state, null, null, 1001);
        Assert.Equal(1, plan.Route.CompletedStops); Assert.Equal(0, plan.Route.CostCopper);
        Assert.Equal("npc", plan.NextStop!.NodeId);
        Assert.All(plan.Paths.Where(pin => pin.Geometry == "Path"), pin =>
            Assert.All(pin.ShapePoints!, point => Assert.Equal(.3, point.Y, 10)));
        var mark = Assert.Single(plan.Paths, pin => pin.RouteDestination);
        Assert.Equal("Point", mark.Geometry); Assert.Equal(.45, mark.X); Assert.Equal(.309, mark.Y);
        Assert.Contains("Leave the marked road near Current researched destination and approach on foot.", plan.Text);
        Assert.DoesNotContain("off-road connector", plan.Text);
        Assert.DoesNotContain("time is not included", plan.Text);
        Assert.DoesNotContain("sourced network", plan.Text);
        Assert.Contains("m; free travel", plan.Text);
        Assert.Equal(3, saved.Nodes.Count); Assert.Single(saved.Edges); // Display projections are never persisted.
    }

    [Fact]
    public void StandingAtTheProjectedAccessDoesNotCreateAnOutAndBackRoadTrip()
    {
        var state=State();
        state=state with{Telemetry=new("available",1000,new(){["mapId"]=Map,["x"]=.45,["y"]=.3})};
        var result=NavigationPlanner.Build(state,null,null,1001);
        Assert.Equal(1,result.Route.CompletedStops);Assert.Empty(result.Route.Legs);
        Assert.Equal(0,result.Route.Seconds);Assert.True(Assert.Single(result.Paths).RouteDestination);
    }

    [Fact]
    public void ADisconnectedDestinationReportsMissingCoverageRatherThanInsufficientMoney()
    {
        var state = State(.5);
        state.Sections["character"].Data!["moneyCopper"] = 7684;
        state = state with { NavigationNetwork = state.NavigationNetwork! with { ReservedCopper = 3100 } };
        var plan = NavigationPlanner.Build(state, null, null, 1001);
        Assert.Equal(0, plan.Route.CompletedStops); Assert.Empty(plan.Paths);
        Assert.Contains("coverage is missing", plan.Route.Status);
        Assert.True(plan.NeedsResearch);
        Assert.Empty(plan.Text);
    }

    [Fact]
    public void ProjectionCannotReverseAOneWayRoadOrPromoteUnknownGeometryToARoad()
    {
        var state = State(bidirectional: false);
        state = state with { Telemetry = new("available", 1000, new() { ["mapId"] = Map, ["x"] = .7, ["y"] = .3 }) };
        Assert.Empty(NavigationPlanner.Build(state, null, null, 1001).Paths);
        state = State();
        state = state with { NavigationNetwork = state.NavigationNetwork! with
            { Edges = [state.NavigationNetwork.Edges[0] with { GeometryKind = "Unknown" }] } };
        Assert.Empty(NavigationPlanner.Build(state, null, null, 1001).Paths);
    }

    [Fact]
    public void SolverDistinguishesMissingRoadsUnknownAccessAndActualBudgetLimits()
    {
        var state = State(); var graph = state.NavigationNetwork!; var a = graph.Nodes[0]; var b = graph.Nodes[1];
        var flight = new NavigationEdge("flight", a.Id, b.Id, "Flight", 10, 110, "Any", ["flight:1", "flight:2"], [], Source, "Sourced flight");
        graph = graph with { Edges = [flight] };
        var missing = NavigationSolver.Find(graph, a.Id, ["npc"], 7684, "Alliance", new HashSet<string>());
        Assert.Contains("coverage is missing", missing.Status);
        var unknown = NavigationSolver.Find(graph, a.Id, [b.Id], 7684, "Alliance", new HashSet<string>());
        Assert.Contains("unconfirmed flight discovery", unknown.Status);
        var access = new HashSet<string> { "flight:1", "flight:2" };
        Assert.Equal(1, NavigationSolver.Find(graph, a.Id, [b.Id], 4584, "Alliance", access).CompletedStops);
        Assert.Contains("fare budget", NavigationSolver.Find(graph, a.Id, [b.Id], 0, "Alliance", access).Status);
    }
}
