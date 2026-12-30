using System.Text.Json;
using System.Text.Json.Nodes;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class NavigationSolverTests
{
    private const string Source = "https://example.com/reference-map";
    private static NavigationNode Node(string id, int map = 1, double x = .2, double y = .3) => new(id, id, map, x, y, Source);
    private static NavigationEdge Road(NavigationNode from, NavigationNode to, double seconds = 10, bool reverse = true) =>
        new(from.Id + "-" + to.Id, from.Id, to.Id, "Walk", seconds, 0, "Any", [], [from.Position, to.Position], Source, "Fixture road", reverse, GeometryKind:"Road");
    private static NavigationEdge Transport(string id, NavigationNode from, NavigationNode to, string mode, double seconds, long cost,
        string[]? requirements = null, string faction = "Any", bool reverse = false) =>
        new(id, from.Id, to.Id, mode, seconds, cost, faction, requirements?.ToList() ?? [], [], Source, "Fixture connection", reverse);
    private static NavigationNetwork Network(NavigationNode[] nodes, NavigationEdge[] edges, NavigationStop[]? stops = null, long reserve = 0) =>
        new("Forever/1.60.1/71139", 1000, long.MaxValue, nodes.ToList(), edges.ToList(), stops?.ToList() ?? [], [new("Fixture", Source)], reserve);

    [Fact]
    public void ObjectiveEntranceKeepsItsOwnExitAndOptimizesTheEntireBudgetedJourney()
    {
        var start=Node("start");
        var west=Node("site",x:.4);
        var east=Node("east",x:.6) with{ObjectiveStop=west.Id};
        var end=Node("finish",x:.8);
        var near=Road(start,west,1,false);
        var far=Road(start,east,10,false);
        var longWay=Road(west,end,60,false);
        var ferry=Transport("ride",east,end,"Boat",3,100);
        NavigationRoute Solve(long money,params NavigationEdge[] edges)=>
            NavigationSolver.Find(Network([start,west,east,end],edges,[new(1,west.Id),new(2,end.Id)]) with{NativeRoutes=true},
                start.Id,[west.Id,end.Id],money,"Alliance",new HashSet<string>());
        var fastest=Solve(100,near,far,longWay,ferry);
        Assert.Equal(2,fastest.CompletedStops);
        Assert.Equal(13,fastest.Seconds);
        Assert.Equal(100,fastest.KnownCostCopper);
        Assert.Equal(new[]{far.Id,ferry.Id},fastest.Legs.Select(l=>l.Edge.Id));
        Assert.Equal(61,Solve(99,near,far,longWay,ferry).Seconds);
        Assert.Equal(1,Solve(100,near,ferry).CompletedStops);
        var gap=far with{MissingStart=true};
        Assert.Equal(61,Solve(100,near,gap,longWay,ferry).Seconds);
        Assert.True(Solve(100,gap,ferry).Conditional);
        Assert.Null(JsonSerializer.Deserialize<NavigationNode>(JsonSerializer.Serialize(east))!.ObjectiveStop);
    }

    [Fact]
    public void EveryMapUsesSourcedRoadBendsInsteadOfAnUnverifiedStraightItinerary()
    {
        foreach(var map in new[]{1455,1426,1432,9999})
        {
            var a=Node("origin",map,.2,.3);var bend=Node("junction",map,.2,.6);var b=Node("goal",map,.6,.6);
            var unsafeShortcut=Road(a,b,1) with{GeometryKind="Unknown"};
            var first=Road(a,bend,20) with{ShapePoints=[a.Position,new(.18,.4),bend.Position]};
            var second=Road(bend,b,30) with{ShapePoints=[bend.Position,new(.4,.64),b.Position]};
            var graph=Network([a,bend,b],[unsafeShortcut,first,second],[new(1,b.Id)]);
            var route=NavigationSolver.Find(graph,a.Id,[b.Id],0,"Alliance",new HashSet<string>());
            Assert.Equal(50,route.Seconds);Assert.Equal(new[]{first.Id,second.Id},route.Legs.Select(l=>l.Edge.Id));
            Assert.Contains(new MapPoint(.18,.4),route.Legs[0].Edge.ShapePoints);
            Assert.Contains(new MapPoint(.4,.64),route.Legs[1].Edge.ShapePoints);
            Assert.Equal(0,NavigationSolver.Find(graph with{Edges=[unsafeShortcut]},a.Id,[b.Id],0,"Alliance",new HashSet<string>()).CompletedStops);
        }
    }

    [Fact]
    public void AShortApproachCannotDisplaceAConnectedStopOrUnlockAnotherLeg()
    {
        var a=Node("start");var b=Node("first",x:.3);var c=Node("last",x:.5);
        var near=Node("near",x:.29);var end=Node("end",x:.49);
        var approach=Road(a,near,1,false) with{ApproachTo=b.Id};
        var onward=Transport("ride",near,b,"Boat",1,0);
        var finish=Road(b,end,1,false) with{ApproachTo=c.Id};
        var crossing=Transport("crossing",a,b,"Boat",60,20,["permission"]);
        var graph=Network([a,b,c,near,end],[approach,onward,finish,crossing,Road(a,end,1,false) with{ApproachTo=c.Id}]);
        NavigationRoute Solve(long budget,bool allowed)=>NavigationSolver.Find(graph,a.Id,[b.Id,c.Id],budget,"Alliance",
            allowed?new HashSet<string>{"permission"}:new HashSet<string>());
        foreach(var partial in new[]{Solve(19,true),Solve(20,false)})
        {
            Assert.True(partial.Conditional);
            Assert.Equal(0,partial.CompletedStops);
            Assert.Equal(near.Id,Assert.Single(partial.Legs).To.Id);
            Assert.Equal(0,partial.CostCopper);
        }
        var connected=Solve(20,true);
        Assert.Equal(1,connected.CompletedStops);
        Assert.True(connected.Conditional);
        Assert.Equal(20,connected.CostCopper);
        Assert.Equal(61,connected.Seconds);
        Assert.Equal(new[]{b.Id,end.Id},connected.Legs.Select(l=>l.To.Id));
        Assert.Equal(new[]{1,2},connected.Legs.Select(l=>l.AdviceStep));
        Assert.DoesNotContain("approachTo",JsonSerializer.Serialize(approach,Protocol.Json));
    }

    [Fact]
    public void RepeatedRoadTripsDrawOneDashedGeometryAndKeepTheDestinationEnd()
    {
        var a=Node("origin",1455);var b=Node("goal",1455,.5);
        var graph=Network([a,b],[Road(a,b)],[new(1,b.Id),new(2,a.Id),new(3,b.Id)]);
        var state=ContextMerger.Apply(null,ContextTests.Update()) with{NavigationNetwork=graph,
            Telemetry=new("available",1000,new(){["mapId"]=1455,["x"]=.2,["y"]=.3})};
        var plan=NavigationPlanner.Build(state,null,null,1001);
        Assert.Equal(3,plan.Route.CompletedStops);
        var drawn=Assert.Single(plan.Paths);Assert.True(drawn.RouteDestination);Assert.Equal(b.Position,drawn.ShapePoints![^1]);
    }

    [Fact]
    public void FourStopSearchSavesTheSharedBudgetForTheFlightThatSavesMostTime()
    {
        var a = Node("origin"); var b = Node("quest", x: .3); var c = Node("trainer", x: .4);
        var d = Node("vendor", x: .5); var e = Node("last-quest", x: .6);
        var graph = Network([a,b,c,d,e], [Road(a,b,10), Road(b,c,100), Road(c,d), Road(d,e),
            Transport("early",a,b,"Boat",1,6), Transport("later",b,c,"Boat",1,10)]);
        var route = NavigationSolver.Find(graph,a.Id,[b.Id,c.Id,d.Id,e.Id],10,"Alliance",new HashSet<string>());
        Assert.Equal(4, route.CompletedStops); Assert.Equal(31, route.Seconds); Assert.Equal(10, route.CostCopper);
        Assert.Equal(new[]{"Walk","Boat","Walk","Walk"},route.Legs.Select(l=>l.Edge.Mode));
        Assert.Equal(new[]{b.Id,c.Id,d.Id,e.Id},route.Legs.Select(l=>l.To.Id));
    }

    [Theory]
    [InlineData(0, "Walk")]
    [InlineData(109, "Walk")]
    [InlineData(110, "Flight")]
    public void AffordableConfirmedFlightCompetesWithTheFreeRoad(long budget,string mode)
    {
        var a=Node("flight:1"); var b=Node("flight:2",x:.4);
        var graph=Network([a,b],[Road(a,b,100),Transport("flight",a,b,"Flight",20,110,[a.Id,b.Id])]);
        var route=NavigationSolver.Find(graph,a.Id,[b.Id],budget,"Alliance",new HashSet<string>{a.Id,b.Id});
        Assert.Equal(mode,Assert.Single(route.Legs).Edge.Mode);
        var unknown=NavigationSolver.Find(graph,a.Id,[b.Id],budget,"Alliance",new HashSet<string>{a.Id});
        Assert.Equal("Walk",Assert.Single(unknown.Legs).Edge.Mode);
    }

    [Fact]
    public void FreeTramWorksBothDirectionsAtZeroBalanceAndRespectsFaction()
    {
        var a=Node("station-a"); var b=Node("station-b",2);
        var graph=Network([a,b],[Transport("tram",a,b,"Tram",120,0,faction:"Alliance",reverse:true)]);
        Assert.Equal(1,NavigationSolver.Find(graph,a.Id,[b.Id],0,"Alliance",new HashSet<string>()).CompletedStops);
        Assert.Equal(1,NavigationSolver.Find(graph,b.Id,[a.Id],0,"Alliance",new HashSet<string>()).CompletedStops);
        Assert.Equal(0,NavigationSolver.Find(graph,a.Id,[b.Id],0,"Horde",new HashSet<string>()).CompletedStops);
    }

    [Fact]
    public void UnknownFaresAndUnconfirmedPortalReadinessCannotBecomeFreeTravel()
    {
        var a=Node("start"); var b=Node("finish",x:.6);
        var graph=Network([a,b],[Road(a,b,100),Transport("fare-unknown",a,b,"Boat",1,-1),
            Transport("teleport",a,b,"Portal",2,0,["spell:123","ready:123"])]);
        Assert.Equal("Walk",Assert.Single(NavigationSolver.Find(graph,a.Id,[b.Id],100,"Alliance",new HashSet<string>{"spell:123"}).Legs).Edge.Mode);
        Assert.Equal("Portal",Assert.Single(NavigationSolver.Find(graph,a.Id,[b.Id],100,"Alliance",new HashSet<string>{"spell:123","ready:123"}).Legs).Edge.Mode);
    }

    [Theory]
    [InlineData(false, null)]
    [InlineData(false, 0L)]
    [InlineData(false, 100L)]
    [InlineData(true, null)]
    [InlineData(true, 0L)]
    [InlineData(true, 100L)]
    public void LearnedFlightWithUnknownFareCompetesOnTimeWithoutClaimingToBeFree(bool retail, long? budget)
    {
        var a=Node("flight:1");var b=Node("flight:2",x:.4);
        var graph=Network([a,b],[Road(a,b,100),Transport("flight",a,b,"Flight",20,-1,[a.Id,b.Id])]);
        if (retail) graph = graph with { ClientKey = "Retail/12.1.7/71586" };
        var route=NavigationSolver.Find(graph,a.Id,[b.Id],budget,"Alliance",new HashSet<string>{a.Id,b.Id});
        Assert.Equal("Flight",Assert.Single(route.Legs).Edge.Mode);Assert.Equal(1,route.CompletedStops);
        Assert.True(route.HasUnknownFare);Assert.Equal(-1,route.CostCopper);Assert.Equal(0,route.KnownCostCopper);
        Assert.Contains("fare unknown",route.Status);Assert.DoesNotContain("Fastest affordable",route.Status);
        Assert.Equal(new FlightFareEstimate(100, 500), route.EstimatedFare);
        var notLearned = new HashSet<string> { a.Id };
        var walking = NavigationSolver.Find(graph, a.Id, [b.Id], budget, "Alliance", notLearned);
        Assert.Equal("Walk", Assert.Single(walking.Legs).Edge.Mode);
        Assert.Null(walking.EstimatedFare);
        var hypothetical = NavigationSolver.Find(graph, a.Id, [b.Id], budget, "Alliance", notLearned, conditional: true);
        Assert.Equal("Flight", Assert.Single(hypothetical.Legs).Edge.Mode);
        Assert.Null(hypothetical.EstimatedFare);
    }

    [Fact]
    public void UnknownFlightFareNeverSubsidizesSubsequentKnownFaresAcrossStops()
    {
        var a=Node("start");var b=Node("hub",x:.4);var c=Node("finish",x:.6);
        var access=new HashSet<string>{"flight:1","flight:2"};
        var graph=Network([a,b,c],[Transport("unknown-flight",a,b,"Flight",10,-1,access.ToArray()),
            Transport("paid-boat",b,c,"Boat",10,101),Road(b,c,100)]);
        var route=NavigationSolver.Find(graph,a.Id,[b.Id,c.Id],100,"Alliance",access);
        Assert.Equal(new[]{"Flight","Walk"},route.Legs.Select(leg=>leg.Edge.Mode));
        Assert.Equal(2,route.CompletedStops);Assert.Equal(-1,route.CostCopper);Assert.Equal(0,route.KnownCostCopper);
        graph=graph with{Edges=graph.Edges.Select(edge=>edge.Id=="paid-boat"?edge with{CostCopper=100}:edge).ToList()};
        route=NavigationSolver.Find(graph,a.Id,[b.Id,c.Id],100,"Alliance",access);
        Assert.Equal(new[]{"Flight","Boat"},route.Legs.Select(leg=>leg.Edge.Mode));
        Assert.Equal(-1,route.CostCopper);Assert.Equal(100,route.KnownCostCopper);
        Assert.Equal(new FlightFareEstimate(200, 600), route.EstimatedFare);
        Assert.Contains("2s–6s", route.EstimatedFareText(100));
        Assert.Contains("exceeds the available budget", route.EstimatedFareText(100));
    }

    [Fact]
    public void ACombinedFlightEstimateKeepsKnownFaresAndSumsOnlyTheUnquotedHops()
    {
        var a = Node("flight:1"); var b = Node("flight:2", x: .4); var c = Node("flight:3", x: .5);
        var access = new HashSet<string> { a.Id, b.Id, c.Id };
        var graph = Network([a, b, c], [Transport("unknown", a, b, "Flight", 10, -1, [a.Id, b.Id]),
            Transport("priced", b, c, "Flight", 10, 200, [b.Id, c.Id])]);
        var route = NavigationSolver.Find(graph, a.Id, [c.Id], 200, "Alliance", access);
        var ride = Assert.Single(TransportDirections.Rides(route.Legs));
        Assert.Equal(-1, ride.Edge.CostCopper);
        Assert.Equal(new FlightFareEstimate(300, 700), ride.EstimatedFare);
        Assert.Equal(ride.EstimatedFare, route.EstimatedFare);
    }

    [Fact]
    public void ListedRequirementsCannotReplaceAnExplicitUnlearnedEndpoint()
    {
        var a = Node("start") with { AccessToken = "flight:1" };
        var b = Node("finish", x: .6) with { AccessToken = "flight:2" };
        var graph = Network([a, b], [Road(a, b, 100), Transport("flight", a, b, "Flight", 10, -1, ["flight:3", "flight:4"])]);
        var route = NavigationSolver.Find(graph, a.Id, [b.Id], 0, "Alliance", new HashSet<string> { "flight:3", "flight:4" });
        Assert.Equal("Walk", Assert.Single(route.Legs).Edge.Mode);
        Assert.Null(route.EstimatedFare);
    }

    [Fact]
    public void ReceivingAKnownQuoteReplacesUnknownFlightEligibilityWithTheActualBudgetCheck()
    {
        var a=Node("flight:1");var b=Node("flight:2",x:.4);
        var flight=Transport("flight",a,b,"Flight",20,-1,[a.Id,b.Id]);
        var graph=Network([a,b],[Road(a,b,100),flight]);var access=new HashSet<string>{a.Id,b.Id};
        Assert.Equal("Flight",Assert.Single(NavigationSolver.Find(graph,a.Id,[b.Id],100,"Alliance",access).Legs).Edge.Mode);
        var priced=graph with{Edges=[Road(a,b,100),flight with{CostCopper=110}]};
        var walking=NavigationSolver.Find(priced,a.Id,[b.Id],100,"Alliance",access);
        Assert.Equal("Walk",Assert.Single(walking.Legs).Edge.Mode);Assert.False(walking.HasUnknownFare);
        var flying=NavigationSolver.Find(priced,a.Id,[b.Id],110,"Alliance",access);
        Assert.Equal("Flight",Assert.Single(flying.Legs).Edge.Mode);Assert.Equal(110,flying.CostCopper);
    }

    [Fact]
    public void CooldownReadinessCannotBeSpentTwiceAcrossAdviceStops()
    {
        var a=Node("a"); var b=Node("b",x:.4);
        var graph=Network([a,b],[Road(a,b,100),Transport("hearth",a,b,"Hearthstone",2,0,["item:6948","ready:6948"])]);
        var route=NavigationSolver.Find(graph,a.Id,[b.Id,a.Id,b.Id],0,"Alliance",new HashSet<string>{"item:6948","ready:6948"});
        Assert.Equal(3,route.CompletedStops);
        Assert.Equal(1,route.Legs.Count(l=>l.Edge.Mode=="Hearthstone"));
        Assert.Equal(202,route.Seconds);
    }

    [Fact]
    public void RetiredManualCooldownAndAccessClaimsAreIgnored()
    {
        var state=JsonSerializer.Deserialize<CharacterState>("""
            {"navigationOptions":{"enabled":false,"completedStops":["existing-stop"],"reserveCopper":123,
              "includeOpportunities":false,"maximumDetourSeconds":45,"confirmedAccess":["ready:1"],
              "readyUntil":{"ready:2":9999999999,"ready:3":1,"ready:4":9999999999}}}
            """,Protocol.Json)!;
        var access=NavigationPlanner.Access(state);
        Assert.DoesNotContain("ready:1",access);Assert.DoesNotContain("ready:2",access);
        Assert.DoesNotContain("ready:3",access);Assert.DoesNotContain("ready:4",access);
        var options=JsonSerializer.SerializeToNode(state.NavigationOptions,Protocol.Json)!.AsObject();
        Assert.False(state.NavigationOptions.Enabled);
        Assert.Equal("existing-stop",Assert.Single(state.NavigationOptions.CompletedStops!));
        Assert.Equal(new[]{"completedStops","enabled"},options.Select(pair=>pair.Key).Order().ToArray());
    }

    [Fact]
    public void ResearchGraphsRequireObservedSearchMatchingCitationsBoundsAndMapLocalRoads()
    {
        var a=Node("a"); var b=Node("b",x:.5);
        var graph=Network([a,b],[Road(a,b)],[new(1,b.Id)]);
        var response=JsonSerializer.SerializeToNode(new{nextSteps="1. Visit the fixture.", navigationNetwork=new{
            graph.Nodes,graph.Edges,graph.Stops,graph.ReservedCopper}},Protocol.Json);
        var state=ContextMerger.Apply(null,ContextTests.Update());
        Assert.Null(NavigationNetworks.Read(response,graph.Sources,false,state,1000));
        Assert.Null(NavigationNetworks.Read(response,[],true,state,1000));
        var accepted=NavigationNetworks.Read(response,graph.Sources,true,state,1000);
        Assert.NotNull(accepted); Assert.Equal(NavigationNetworks.Fingerprint("1. Visit the fixture."),accepted.AdviceFingerprint);
        Assert.False(NavigationNetworks.Valid(graph with{Nodes=[a,b with{X=2}]}));
        Assert.False(NavigationNetworks.Valid(graph with{Nodes=[a,b with{MapId=2}]}));
        Assert.False(NavigationNetworks.Valid(graph with{Edges=[Road(a,b) with{Seconds=double.NaN}]}));
    }

    [Theory]
    [InlineData("exact")]
    [InlineData("changed-node")]
    [InlineData("changed-edge")]
    [InlineData("changed-endpoint")]
    [InlineData("expired")]
    [InlineData("wrong-client")]
    public void ReusedFactsKeepTheirCachedCitationsAndExpiryWithoutTrustingChangedFacts(string condition)
    {
        var a = Node("a", 9998); var b = Node("b", 9998, .5);
        var cached = Network([a,b], [Road(a,b)], [new(1,b.Id)]) with { ExpiresAt = 1900 };
        var state = ContextMerger.Apply(null, ContextTests.Update()) with { NavigationNetwork = cached };
        var nodes = cached.Nodes.ToList(); var edges = cached.Edges.ToList();
        if (condition == "changed-node") nodes[1] = b with { Name = "Unsupported replacement" };
        if (condition == "changed-edge") edges[0] = edges[0] with { Seconds = 1 };
        if (condition == "changed-endpoint")
        {
            nodes[1] = b with { X = .6, SourceUrl = "https://example.com/new" };
            edges[0] = edges[0] with { ShapePoints = [a.Position, nodes[1].Position] };
        }
        if (condition == "expired") state = state with { NavigationNetwork = cached with { ExpiresAt = 1100 } };
        if (condition == "wrong-client") state = state with { NavigationNetwork = cached with { ClientKey = "Other/1/1" } };
        var response = JsonSerializer.SerializeToNode(new { navigationNetwork = new { nodes, edges, cached.Stops } }, Protocol.Json);
        var sources = new List<Citation> { new("New", "https://example.com/new") };
        Assert.Null(NavigationNetworks.Read(response, sources, false, state, 1200));
        var reusedWithoutSearch = NavigationNetworks.Read(response, sources, false, state, 1200, true, reuseCachedGraph: true);
        Assert.Equal(condition == "exact", reusedWithoutSearch is not null);
        if (reusedWithoutSearch is not null)
        {
            Assert.Equal(cached.ExpiresAt, reusedWithoutSearch.ExpiresAt);
            Assert.Equal(cached.Sources, reusedWithoutSearch.Sources);
        }
        var accepted = NavigationNetworks.Read(response, sources, true, state, 1200);
        if (condition != "exact") { Assert.Null(accepted); return; }
        Assert.NotNull(accepted); Assert.Contains(cached.Sources[0], accepted.Sources); Assert.Equal(2, accepted.Sources.Count);
        Assert.Equal(cached.ResearchedAt, accepted.ResearchedAt); Assert.Equal(cached.ExpiresAt, accepted.ExpiresAt);
        Assert.Equal(1200, accepted.UpdatedAt); Assert.Single(sources);
    }

    [Fact]
    public void NavigationDeltasReuseCachedEndpointsAndRoadsWithoutCopyingGeometryOrRenewingSources()
    {
        var a=Node("a",9998); var b=Node("b",9998,.5); var c=Node("c",9999,.5);
        var cached=Network([a,b,c],[Road(a,b)],[new(1,b.Id)]) with {ExpiresAt=1900};
        var state=ContextMerger.Apply(null,ContextTests.Update()) with {NavigationNetwork=cached};
        var itinerary=JsonSerializer.SerializeToNode(new {navigationNetwork=new {
            nodes=Array.Empty<NavigationNode>(),edges=Array.Empty<NavigationEdge>(),stops=new[]{new NavigationStop(1,b.Id)} }},Protocol.Json);
        var reused=NavigationNetworks.Read(itinerary,[],false,state,1200,true,reuseCachedGraph:true)!;
        Assert.NotNull(reused); Assert.Equal(cached.Nodes.OrderBy(node=>node.Id),reused.Nodes.OrderBy(node=>node.Id)); Assert.Equal(cached.Edges,reused.Edges);
        Assert.Equal(1900,reused.ExpiresAt); Assert.Equal(cached.Sources,reused.Sources);
        var connection=Transport("cross",b,c,"Transition",10,0);
        var delta=JsonSerializer.SerializeToNode(new {navigationNetwork=new {
            nodes=Array.Empty<NavigationNode>(),edges=new[]{connection},stops=new[]{new NavigationStop(1,c.Id)} }},Protocol.Json);
        Assert.Null(NavigationNetworks.Read(delta,cached.Sources,false,state,1200,true,reuseCachedGraph:true));
        var extended=NavigationNetworks.Read(delta,cached.Sources,true,state,1200,true,reuseCachedGraph:true)!;
        Assert.NotNull(extended); Assert.Equal(2,extended.Edges.Count); Assert.Equal(1900,extended.ExpiresAt);
        Assert.Equal(1,NavigationSolver.Find(extended,a.Id,[c.Id],0,"Any",new HashSet<string>()).CompletedStops);
        delta!["navigationNetwork"]!["stops"]![0]!["nodeId"]="invented";
        Assert.Null(NavigationNetworks.Read(delta,cached.Sources,true,state,1200,true,reuseCachedGraph:true));
    }

    [Fact]
    public void ReusedUncitedInnDoesNotDiscardTheNearbyLearnedFlightOrItsAccessWalks()
    {
        var start=Node("start",9998,.1); var board=Node("board",9998,.2) with{AccessToken="flight:1"};
        var land=Node("land",9999,.2) with{AccessToken="flight:2"}; var goal=Node("goal",9999,.5);
        var inn=Node("inn",9998,.21) with{SourceUrl="https://example.com/cached-inn"};
        var graph=Network([start,board,land,goal,inn],[Road(start,board),Road(land,goal),Road(board,inn),
            Transport("nearby-flight",board,land,"Flight",20,110,["flight:1","flight:2"]),
            Transport("long-free-trip",board,land,"Transition",900,0)], [new(1,goal.Id)])
            with{Sources=[new("Fresh",Source),new("Inn",inn.SourceUrl)],ExpiresAt=1900};
        var state=ContextMerger.Apply(null,ContextTests.Update()) with{Advice=new(NextSteps:"1. Visit Goal."),NavigationNetwork=graph,
            TravelKnowledge=new(graph.ClientKey,[new("flight:1","Departure",9998,false,1000,"TaxiWindow"),
                new("flight:2","Arrival",9999,false,1000,"TaxiWindow")],[]),
            Telemetry=new("available",1200,new(){["mapId"]=9998,["x"]=.1,["y"]=.3})};
        state.Sections["character"].Data!["moneyCopper"]=300;
        state=state with{AssessedSections=state.Sections.ToDictionary(pair=>pair.Key,
            pair=>pair.Value with{Data=(JsonObject?)pair.Value.Data?.DeepClone()})};
        state.Sections["character"].Data!["moneyCopper"]=200;
        state.Sections["equipment"]=new("available",1200,new(){["durability"]=90});
        var response=JsonSerializer.SerializeToNode(new{navigationNetwork=graph},Protocol.Json);
        var accepted=NavigationNetworks.Read(response,[new("Fresh",Source)],true,state,1200,true);
        Assert.NotNull(accepted);
        state=state with{NavigationNetwork=accepted};
        var planned=new NavigationSession().Update(state,PlayerMapSnapshot.From(state),1200);
        Assert.True(planned.Complete,planned.Route.Status); Assert.False(planned.Retained);
        Assert.Equal(110,planned.Route.CostCopper); Assert.Contains(planned.Route.Legs,leg=>leg.Edge.Id=="nearby-flight");
        Assert.DoesNotContain(planned.Route.Legs,leg=>leg.Edge.Id=="long-free-trip");
        Assert.Contains(planned.Paths,path=>path.MapId==9998); Assert.Contains(planned.Paths,path=>path.MapId==9999);
        Assert.Equal("1. Visit Goal.",state.Advice.NextSteps); Assert.Empty(state.AutomaticAttempts);
    }

    [Fact]
    public void ReadyQuestOnTheConnectedPrefixCanBeASelectedBoundedStopWithoutExtraFare()
    {
        var a=Node("start",1455); var b=Node("main",1455,.5); var side=Node("Courier",1455,.35,.33);var later=Node("later",9999);
        var graph=Network([a,b,side,later],[Road(a,b,100),Road(a,side,40),Road(side,b,65)],
            [new(1,b.Id),new(3,later.Id)]) with{MaximumDetourSeconds=10,Opportunities=[new(side.Id,"Quest",0,0,0,"Ready turn-in along the selected road",999,"TurnIn")]};
        var state=ContextMerger.Apply(null,ContextTests.Update()) with{NavigationNetwork=graph,
            Telemetry=new("available",1000,new(){["mapId"]=1455,["x"]=.2,["y"]=.3}),
            AdviceMapPins=[new("courier",1455,side.Name,"Quest",side.X,side.Y,"Research",Source,QuestId:999,QuestPhase:"TurnIn",NextStep:true)]};
        state.Sections["quests"]=new("available",1000,new(){["active"]=new JsonArray(new JsonObject{["id"]=999,["readyToTurnIn"]=true})});
        var planned=NavigationPlanner.Build(state,null,null,1001);
        Assert.Contains("On the way",planned.Text);Assert.DoesNotContain("connected prefix",planned.Text);
        Assert.False(planned.Complete);
        Assert.Equal(999,planned.NextStop!.QuestId);Assert.Equal(0,planned.Route.CostCopper);
        Assert.InRange(planned.Route.Seconds,105,106);
        state.Sections["quests"].Data!["active"]=new JsonArray();
        Assert.DoesNotContain("On the way",NavigationPlanner.Build(state,null,null,1001).Text);
    }

    [Fact]
    public void GenericPlannerRoutesQuestProfessionAndGearStopsAcrossMapsWithoutMutatingObservations()
    {
        var a=Node("origin",1455,.2,.3); var b=Node("exit",1455,.5,.3);
        var c=Node("entry",1432,.2,.3); var d=Node("turn-in",1432,.5,.3);
        var e=Node("training",1432,.6,.3); var f=Node("repair",1432,.7,.3);
        var graph=Network([a,b,c,d,e,f],[Road(a,b),Transport("gate",b,c,"Transition",2,0),Road(c,d),Road(d,e),Road(e,f)],
            [new(1,d.Id),new(2,e.Id),new(3,f.Id)]);
        var state=ContextMerger.Apply(null,ContextTests.Update()) with{NavigationNetwork=graph,
            Telemetry=new("available",1000,new(){["mapId"]=1455,["x"]=.2,["y"]=.3})};
        var before=JsonSerializer.Serialize(state,Protocol.Json);
        var result=NavigationPlanner.Build(state,null,null,1001);
        Assert.Equal(3,result.Route.CompletedStops); Assert.Contains("3 advice actions",result.Text);
        Assert.Contains(result.Paths,p=>p.MapId==1455); Assert.Contains(result.Paths,p=>p.MapId==1432);
        Assert.DoesNotContain(result.Paths.Where(p=>p.MapId==1455),p=>p.RouteDestination);
        Assert.Single(result.Paths,p=>p.RouteDestination);
        Assert.Equal(.5,Assert.Single(result.Paths,p=>p.RouteDestination).ShapePoints![^1].X);
        Assert.All(result.Paths,p=>Assert.Equal("Route",p.Category));
        Assert.Equal(before,JsonSerializer.Serialize(state,Protocol.Json));
        Assert.Empty(NavigationPlanner.Build(state with{NavigationNetwork=graph with{ExpiresAt=1001}},null,null,1002).Paths);
        Assert.Empty(NavigationPlanner.Build(state with{Advice=new(NextSteps:"Changed"),NavigationNetwork=graph with{AdviceFingerprint="old"}},null,null,1002).Paths);
    }

    [Fact]
    public void CumulativeReserveAndManualStopProgressRemainLocalAndPersist()
    {
        var a=Node("origin",1455); var b=Node("first",1455,.4); var c=Node("second",1455,.5);
        var graph=Network([a,b,c],[Road(a,b,100),Transport("fast",a,b,"Boat",1,80),Road(b,c)],[new(1,b.Id),new(2,c.Id)],reserve:30);
        var state=ContextMerger.Apply(null,ContextTests.Update()) with{NavigationNetwork=graph,
            Telemetry=new("available",1000,new(){["mapId"]=1455,["x"]=.2,["y"]=.3})};
        state.Sections["character"].Data!["moneyCopper"]=100;
        var result=NavigationPlanner.Build(state,null,null,1001);
        Assert.Equal(0,result.Route.CostCopper);
        state=state with{NavigationOptions=new(CompletedStops:[NavigationPlanner.CompletionKey(graph,graph.Stops[0])])};
        state=JsonSerializer.Deserialize<CharacterState>(JsonSerializer.Serialize(state,Protocol.Json),Protocol.Json)!;
        Assert.Equal(2,NavigationPlanner.Build(state,null,null,1001).NextStop!.AdviceStep);
    }

    [Fact]
    public void OptionalProfessionStopNeedsEligibleSkillAndASourcedConnectionWithinOneDetourLimit()
    {
        var a=Node("origin",1455); var b=Node("main",1455,.5); var ore=Node("ore-area",1455,.4,.32);
        var graph=Network([a,b,ore],[Road(a,b,100),Road(a,ore,45),Road(ore,b,65)],[new(1,b.Id)]) with
            {MaximumDetourSeconds=60,Opportunities=[new(ore.Id,"Mining",186,1,100,"Gather useful copper on this trip")]};
        var state=ContextMerger.Apply(null,ContextTests.Update()) with{NavigationNetwork=graph,
            Telemetry=new("available",1000,new(){["mapId"]=1455,["x"]=.2,["y"]=.3})};
        Assert.DoesNotContain("On the way",NavigationPlanner.Build(state,null,null,1001).Text);
        state.Sections["professions"]=new("available",1000,JsonNode.Parse("""{"observedSkillLines":[{"skillId":186,"rank":81,"maximumRank":150}]}""")!.AsObject());
        var result=NavigationPlanner.Build(state,null,null,1001);
        Assert.Contains("On the way",result.Text); Assert.Contains("ore-area",result.Text);
        Assert.Equal(b.Position, Assert.Single(result.Paths,p=>p.RouteDestination).ShapePoints![^1]);
        Assert.Equal(0,result.Route.CostCopper); Assert.InRange(result.Route.Seconds,100,160);
        Assert.DoesNotContain("On the way",NavigationPlanner.Build(state with{NavigationNetwork=graph with{MaximumDetourSeconds=0}},null,null,1001).Text);
        Assert.DoesNotContain("On the way",NavigationPlanner.Build(state with{NavigationNetwork=graph with{Opportunities=[new(ore.Id,"Mining",186,0,0,"Unknown skill")]}},null,null,1001).Text);
        Assert.DoesNotContain("On the way",NavigationPlanner.Build(state with{NavigationNetwork=graph with{Edges=[Road(a,b)]}},null,null,1001).Text);
    }

    private sealed class Store(CharacterState state) : ICharacterStore
    {
        public CharacterState State = state;
        public Task<CharacterState?> LoadAsync(string id,CancellationToken token)=>Task.FromResult<CharacterState?>(State);
        public Task SaveAsync(CharacterState value,CancellationToken token){State=value;return Task.CompletedTask;}
    }
    private sealed class SeparateAdvisor(Store store) : IAdvisor
    {
        public Task<Recommendation> RecommendAsync(CharacterState context,ContextUpdate update,CancellationToken token)
        {
            store.State=store.State with{PendingEvents=[..store.State.PendingEvents,new("session",new(2,"level_changed","level",1100),1100)],LastPendingAt=1100};
            return Task.FromResult(new Recommendation("Route researched.",[],"fake",Advice:new("Unrelated quests","Unrelated professions","Spend everything","Different order","Travel details"),
                MapPins:[],PlannedQuestIds:[999],OpportunisticQuestIds:[123],AbandonQuestIds:[456]));
        }
    }

    [Fact]
    public async Task SeparateNavigationResearchCannotRewriteThePlanOrAcknowledgeUnassessedGameplayChanges()
    {
        var state=ContextMerger.Apply(null,ContextTests.Update()) with{AssessedAt=500,AssessedVersion=1,
            Advice=new("Quest priority","Profession goal","Keep repair funds","1. Visit the existing goal."),PreferredObjectiveOrder=[123],OpportunisticQuestIds=[456],SuggestedAbandonQuestIds=[789],
            PendingEvents=[new("session",new(1,"equipment_changed","gear",1000),1000)],FirstPendingAt=1000,LastPendingAt=1000};
        var store=new Store(state);var engine=new ObservationEngine(store,new SeparateAdvisor(store),TimeProvider.System);
        await engine.AskAsync(state.CharacterId,NavigationRequests.Question,null,false,CancellationToken.None);
        Assert.Equal(state.Advice.NextSteps,store.State.Advice.NextSteps);Assert.Equal(state.Advice.Quests,store.State.Advice.Quests);
        Assert.Equal(state.Advice.Professions,store.State.Advice.Professions);Assert.Equal(state.Advice.Gear,store.State.Advice.Gear);
        Assert.Equal("Travel details",store.State.Advice.Navigation);Assert.Equal(new[]{123},store.State.PreferredObjectiveOrder);
        Assert.Equal(new[]{456},store.State.OpportunisticQuestIds);
        Assert.Equal(new[]{789},store.State.SuggestedAbandonQuestIds);
        Assert.Equal(2,store.State.PendingEvents.Count);Assert.Equal(500,store.State.AssessedAt);Assert.Equal(1,store.State.AssessedVersion);
        Assert.Equal(state.FirstPendingAt,store.State.FirstPendingAt);Assert.Equal(1100,store.State.LastPendingAt);
        Assert.Empty(store.State.Conversation);
        Assert.Empty(store.State.BackgroundConversation[^1].Advice!.Quests);
    }
}
