using System.Text.Json;
using System.Text.Json.Nodes;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class HearthstoneNavigationTests
{
    private const string Source="https://example.com/inn";

    internal static CharacterState NativeState(long money=10000,long reserve=0)
    {
        var state=ContextMerger.Apply(null,ContextTests.Update()) with{AssessedAt=1000,Advice=new(NextSteps:"1. Visit Destination.")};
        state.Sections["character"]=new("available",1000,new(){["faction"]="Alliance",["classToken"]="PALADIN",["moneyCopper"]=money});
        state.Sections["zone"]=new("available",1000,new(){["mapId"]=1442});
        var flights=new List<FlightObservation>{new("flight:5","Lakeshire",1433,false,1000,"TaxiWindow"),
            new("flight:12","Darkshire",1431,false,1000,"TaxiWindow")};
        state.Sections["travel"]=new("partial",1000,new(){["flights"]=JsonSerializer.SerializeToNode(flights,Protocol.Json),
            ["hearthstone"]=new JsonObject{["bindName"]="Fixture inn",["bindMapId"]=1433,["owned"]=true,["itemId"]=6948,
                ["observedAt"]=1000,["readyAt"]=0,["cooldownKnown"]=true}});
        state=state with{TravelKnowledge=new(LocalTerrain.Client,flights,
            [new("flight:5","flight:12",100,1000,TravelEvidence.FareContext(state))]),
            NavigationNetwork=new(LocalTerrain.Client,1000,10000,
                [new("goal","Destination",1431,.719,.464,Source),new("inn","Fixture inn arrival",1433,.228,.470,Source)],
                [new("hearth","goal","inn","Hearthstone",10,0,"Any",["item:6948","ready:item:6948"],[],Source,"Sourced arrival",BindName:"Fixture inn")],
                [new(1,"goal")],[new("Fixture reference",Source)],ReservedCopper:reserve,
                AdviceFingerprint:NavigationNetworks.Fingerprint(state.Advice.NextSteps))};
        return state;
    }

    [Theory]
    [InlineData("Portal")]
    [InlineData("Boat")]
    [InlineData("Zeppelin")]
    [InlineData("Tram")]
    public void SourcedTransfersRemainAvailableToTheNativePlanner(string mode)
    {
        var state=NativeState();
        var graph=state.NavigationNetwork!;
        state.Sections["spells"]=new("available",1000,new(){["known"]=new JsonArray(new JsonObject{["spellId"]=123})});
        state.Sections["travel"]=new("available",1000,new(){["readyAccess"]=new JsonArray("ready:spell:123")});
        var departure=new NavigationNode("departure","Departure",1442,.3709,.0784,Source);
        state=state with{NavigationNetwork=graph with{Nodes=[..graph.Nodes,departure],
            Edges=[new("transfer","departure","inn",mode,10,0,"Any",
                mode=="Portal"?["spell:123","ready:spell:123"]:[],[],Source,"Fixture transfer")]}};
        var snapshot=new PlayerMapSnapshot(1442,"Fixture departure",departure.Position,null,1000,[],"");
        var plan=LocalNavigationPlanner.Build(state,snapshot,1000);
        Assert.Contains(plan.Route.Legs,leg=>leg.Edge.Mode==mode);
        Assert.Null(plan.Hearthstone);
        if(mode=="Portal")
        {
            var transfer=Assert.Single(state.NavigationNetwork!.Edges);
            var current=TravelInputs.Capture(state,snapshot,1000,false).Describe(state,snapshot,1000);
            Assert.Equal("spell:123",Assert.Single(current.ReadyPortalAbilities));
            var expired=TravelInputs.Capture(state,snapshot,1121,false).Describe(state,snapshot,1121);
            Assert.Empty(expired.ReadyPortalAbilities);
            Assert.False(NavigationNetworks.Valid(state.NavigationNetwork with
                {Edges=[transfer with {Requirements=["spell:123","ready:spell:456"]}]}));
            Assert.DoesNotContain("ready:spell:123",NavigationPlanner.Access(state,999));
            Assert.DoesNotContain("ready:spell:123",NavigationPlanner.Access(state,1121));
            Assert.DoesNotContain(LocalNavigationPlanner.Build(state,snapshot,1121).Route.Legs,leg=>leg.Edge.Mode=="Portal");
        }
    }
    [Theory]
    [InlineData(10000,0,true)]
    [InlineData(99,0,false)]
    [InlineData(10000,9950,false)]
    public void NativeJourneyUsesHearthstoneThenLearnedFlightUnlessKnownFareExceedsSpendableFunds(long money,long reserve,bool flies)
    {
        var state=NativeState(money,reserve);var before=JsonSerializer.Serialize(state,Protocol.Json);
        var snapshot=new PlayerMapSnapshot(1442,"Fixture departure",new(.3709,.0784),null,1000,[],"");
        var plan=LocalNavigationPlanner.Build(state,snapshot,1000);
        Assert.Equal("Hearthstone",plan.Route.Legs[0].Edge.Mode);
        Assert.NotNull(plan.Hearthstone);
        Assert.Equal(snapshot.MapId,plan.Hearthstone.MapId);
        Assert.Equal(snapshot.Position,plan.Hearthstone.Position);
        Assert.Single(plan.Route.Legs,leg=>leg.Edge.Mode=="Hearthstone");
        Assert.Equal(flies,plan.Route.Legs.Any(leg=>leg.Edge.Mode=="Flight"));
        Assert.Equal(1,plan.Route.CompletedStops);Assert.NotEmpty(plan.Paths);
        Assert.Equal(before,JsonSerializer.Serialize(state,Protocol.Json));
        Assert.Empty(state.AutomaticAttempts);
    }

    [Fact]
    public void MissingBoundInnIsATransportFactWithinExistingWorkAndCannotCreateAnAutomaticTicket()
    {
        var state=NativeState();
        Assert.False(LocalNavigationPlanner.NeedsFactResearch(state,1000));
        state=state with{NavigationNetwork=state.NavigationNetwork! with{Edges=[]}};
        Assert.True(LocalNavigationPlanner.NeedsFactResearch(state,1000));
        var origin=new PlayerMapSnapshot(1431,"Fixture",new(.73,.46),null,1000,[],"");
        var plan=LocalNavigationPlanner.Build(state,origin,1000);
        Assert.True(plan.NeedsResearch);
        Assert.True(plan.OnlyMissingBind);
        Assert.True(plan.Complete,plan.Route.Status);
        Assert.Equal(1,plan.Route.CompletedStops);
        Assert.Contains(plan.Paths,p=>p.Geometry=="Path");
        Assert.DoesNotContain(plan.Route.Legs,leg=>leg.Edge.Mode=="Hearthstone");
        Assert.Null(plan.Hearthstone);
        Assert.Null(AutomaticRefresh.Required(state,1000));Assert.Null(state.NavigationRefresh);
        state=state with{NavigationRefresh=new(MainAdvice.DestinationKey(state),1000,NavigationNetworks.Goals(state))};
        Assert.Equal(NavigationRequests.Question,AutomaticRefresh.Required(state,1000)!.Question);
        if (EngineFixture.Official)
        {
            var instructions=EngineFixture.Prompt("navigation");
            Assert.Contains("Compare the observed Hearthstone bind",instructions);
            Assert.Contains("BOTH item:<observed itemId> and ready:item:<observed itemId>",instructions);
            Assert.Contains("actual bound inn",instructions);
        }
        Assert.Empty(state.AutomaticAttempts);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ResearchedHearthstoneEdgesRequireBothOwnedItemAndReadinessInTheProviderContract(bool includesReadiness)
    {
        var state=State();var graph=state.NavigationNetwork!;
        if(!includesReadiness)graph=graph with{Edges=graph.Edges.Select(edge=>edge.Mode=="Hearthstone"
            ?edge with{Requirements=["item:900001"]}:edge).ToList()};
        var response=new JsonObject{["navigationNetwork"]=JsonSerializer.SerializeToNode(graph,Protocol.Json)};
        var accepted=NavigationNetworks.Read(response,graph.Sources,true,state,1001,navigationOnly:true,reuseCachedGraph:true);
        Assert.Equal(includesReadiness,accepted is not null);
        if(accepted is not null)
            Assert.Contains(TravelEvidence.ApplyHearthstone(accepted,state,1001).Edges,edge=>edge.Mode=="Hearthstone"&&edge.NotBefore==1050);
    }
    private static CharacterState State(long readyAt=1050)
    {
        var a=new NavigationNode("source","Public origin",1455,.2,.3,Source);
        var inn=new NavigationNode("inn","Test Inn",1432,.2,.3,Source);
        var goal=new NavigationNode("goal","Quest destination",1432,.5,.3,Source);
        var network=new NavigationNetwork("Forever/1.60.1/71139",1000,10000,[a,inn,goal],
            [new("hearth",a.Id,inn.Id,"Hearthstone",10,0,"Any",["item:900001","ready:item:900001"],[],Source,"Cast",BindName:"Test Inn"),
             new("inn-road",inn.Id,goal.Id,"Walk",40,0,"Any",[],[inn.Position,goal.Position],Source,"Road",true,GeometryKind:"Road")],
            [new(1,goal.Id)],[new("Inn reference",Source)]);
        var state=ContextMerger.Apply(null,ContextTests.Update()) with{NavigationNetwork=network,
            Telemetry=new("available",1000,new(){["mapId"]=9999,["x"]=.9,["y"]=.9})};
        state.Sections["travel"]=new("partial",1000,new(){["hearthstone"]=new JsonObject{
            ["bindName"]="Test Inn",["bindMapId"]=1432,["owned"]=true,["itemId"]=900001,
            ["observedAt"]=1000,["currentTime"]=1000,["readyAt"]=readyAt,["remainingSeconds"]=50,["cooldownKnown"]=true}});
        return state;
    }

    [Fact]
    public void ReadyTimeAndCurrentTimeProduceRemainingCooldownWithoutMutatingTheCapturedObservation()
    {
        var state=State();var before=JsonSerializer.Serialize(state,Protocol.Json);
        var context=TravelNavigation.HearthstoneContext(state,1010);
        Assert.Equal(1010,context.CurrentTime);Assert.Equal(1000,context.ObservedAt);
        Assert.Equal(40,context.RemainingSeconds);Assert.Equal(1050,context.ReadyAt);Assert.Equal("observed",context.CooldownStatus);
        Assert.Equal("stale",TravelNavigation.HearthstoneContext(state,1300).CooldownStatus);
        Assert.Equal(before,JsonSerializer.Serialize(state,Protocol.Json));
    }

    [Fact]
    public void FinalLogoutRetainsKnownCooldownForSavedPlanningWithoutRenewingItsObservation()
    {
        var state=State();
        state=state with{History=[new(state.SessionId,new(1,"session_ended","lifecycle",1001))]};
        var before=JsonSerializer.Serialize(state,Protocol.Json);
        var retained=TravelNavigation.HearthstoneContext(state,2000);
        Assert.Equal("retained",retained.CooldownStatus);Assert.Equal(1000,retained.ObservedAt);
        Assert.Equal(1050,retained.ReadyAt);Assert.Equal(0,retained.RemainingSeconds);
        var route=new NavigationSession().Update(state,PlayerMapSnapshot.From(state),2000,locationIsCurrent:false);
        Assert.True(route.Complete,route.Route.Status);Assert.Contains(route.Route.Legs,leg=>leg.Edge.Mode=="Hearthstone");
        Assert.Equal(before,JsonSerializer.Serialize(state,Protocol.Json));
        var loaded=state with{History=[..state.History,new(state.SessionId,new(2,"session_started","lifecycle",2000))]};
        Assert.Equal("stale",TravelNavigation.HearthstoneContext(loaded,2000).CooldownStatus);
        Assert.DoesNotContain(TravelEvidence.ApplyHearthstone(loaded.NavigationNetwork!,loaded,2000).Edges,edge=>edge.Mode=="Hearthstone");
    }

    [Fact]
    public void HearthstoneCanStartOffTheRoadAndCountsWaitCastAndDestinationWalkWithoutInventingAnOriginPath()
    {
        var state=State();var result=NavigationPlanner.Build(state,null,null,1000);
        Assert.Equal(1,result.Route.CompletedStops);Assert.Equal(100,result.Route.Seconds);Assert.Equal(0,result.Route.CostCopper);
        Assert.Equal("Hearthstone",result.Route.Legs[0].Edge.Mode);Assert.Equal(50,result.Route.Legs[0].WaitSeconds);
        Assert.All(result.Paths,p=>Assert.Equal(1432,p.MapId));Assert.Single(result.Paths,p=>p.RouteDestination);
        Assert.Equal(9999,result.Join!.MapId);Assert.Equal(new MapPoint(.9,.9),result.Join.Position);
        Assert.Equal(9999,result.Hearthstone!.MapId);Assert.Equal(new MapPoint(.9,.9),result.Hearthstone.Position);
        Assert.Contains("Wait 1m",result.Hearthstone.Label);
        Assert.Contains("Test Inn",result.Hearthstone.Label);
        state.Sections["travel"].Data!["hearthstone"]!["bindName"]="Changed Inn";
        Assert.Empty(NavigationPlanner.Build(state,null,null,1001).Paths);
        Assert.Empty(NavigationPlanner.Build(State(),null,null,1300).Paths);
        var unknown=State();unknown.Sections["travel"].Data!["hearthstone"]!["bindName"]=" ";
        Assert.Null(TravelNavigation.HearthstoneContext(unknown,1000).BindName);
        Assert.Empty(NavigationPlanner.Build(unknown,null,null,1000).Paths);
        Assert.Null(NavigationPlanner.Build(unknown,null,null,1000).Hearthstone);
    }

    [Fact]
    public void AShortCooldownCanWinButTheAbilityCannotBeSpentAgainWithinTheSameJourney()
    {
        var state=State();var graph=TravelEvidence.ApplyHearthstone(state.NavigationNetwork!,state,1000);
        var a=graph.Nodes[0];var inn=graph.Nodes[1];
        graph=graph with{Edges=[..graph.Edges,new("slow-free",a.Id,inn.Id,"Transition",200,0,"Any",[],[],Source,"Fixture free alternative",true)]};
        var access=NavigationPlanner.Access(state,1000);
        Assert.Equal(60,NavigationSolver.Find(graph,a.Id,[inn.Id],0,"Alliance",access,now:1000).Seconds);
        var result=NavigationSolver.Find(graph,a.Id,[inn.Id,a.Id,inn.Id],0,"Alliance",access,now:1000);
        Assert.Equal(3,result.CompletedStops);Assert.Equal(410,result.Seconds);
        Assert.Equal("Hearthstone",result.Legs[^1].Edge.Mode); // Save the one use for the leg that avoids waiting.
        Assert.Single(result.Legs,l=>l.Edge.Mode=="Hearthstone");
        var later=TravelEvidence.ApplyHearthstone(State(1600).NavigationNetwork!,State(1600),1000);
        later=later with{Edges=[..later.Edges,new("slow-free",a.Id,inn.Id,"Transition",200,0,"Any",[],[],Source,"Fixture free alternative")]};
        Assert.Equal("Transition",Assert.Single(NavigationSolver.Find(later,a.Id,[inn.Id],0,"Alliance",access,now:1000).Legs).Edge.Mode);
    }

    [Fact]
    public void ATransportLandingAtTheGoalStillGetsOneDestinationXWithoutAWalkingSegment()
    {
        var state=State(0);state=state with{NavigationNetwork=state.NavigationNetwork! with{Stops=[new(1,"inn")]}};
        var plan=NavigationPlanner.Build(state,null,null,1000);
        var marker=Assert.Single(plan.Paths);Assert.Equal("Point",marker.Geometry);Assert.True(marker.RouteDestination);Assert.Equal(1432,marker.MapId);
    }
}
