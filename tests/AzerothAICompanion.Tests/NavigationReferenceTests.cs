using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class NavigationReferenceTests
{
    [Fact]
    public void ReviewedReferencesContainNoObjectivesNeverGrantAccessAndExpireForOtherBuilds()
    {
        var state=ContextMerger.Apply(null,ContextTests.Update());var now=ResearchFixture.NavigationAt;
        var graph=NavigationReferences.For(state,now)!;
        Assert.NotNull(graph);Assert.True(NavigationNetworks.Valid(graph));Assert.Empty(graph.Stops);Assert.Equal(0,graph.ReservedCopper);
        Assert.Empty(NavigationPlanner.Access(state));
        Assert.Null(NavigationReferences.For(state,graph.ExpiresAt));
        Assert.Null(NavigationReferences.For(state with{NavigationOptions=new(Enabled:false)},now));
        state.Sections["client"].Data!["build"]="different";
        Assert.Null(NavigationReferences.For(state,now));
    }

    [Fact]
    public void AnUnlearnedDestinationFlightUsesStormwindAndTheRoadAcrossElwynnInstead()
    {
        var now=ResearchFixture.NavigationAt;var state=ContextMerger.Apply(null,ContextTests.Update());
        var reference=NavigationReferences.For(state,now)!;var goal=reference.Nodes.Single(n=>n.Id=="westfall:tower");
        state=state with{NavigationNetwork=reference with{Nodes=[goal],Edges=[],Stops=[new(1,goal.Id)]},
            Telemetry=new("available",now,new(){["mapId"]=1432,["x"]=.354,["y"]=.485}),
            TravelKnowledge=new(reference.ClientKey,new[]{2,6,8}.Select(id=>new FlightObservation("flight:"+id,"Observed flight",1432,false,now,"TaxiWindow")).ToList(),[])};
        state.Sections["character"].Data!["moneyCopper"]=10000;state.Sections["character"].Data!["faction"]="Alliance";
        var result=NavigationPlanner.Build(state,null,null,now);
        Assert.Equal(1,result.Route.CompletedStops);Assert.Equal(160,result.Route.CostCopper);
        Assert.Contains(result.Route.Legs,l=>l.Edge.Mode=="Flight" && l.To.AccessToken=="flight:2");
        Assert.DoesNotContain(result.Route.Legs,l=>l.Edge.Mode=="Flight" && l.To.AccessToken=="flight:4");
        Assert.Contains(result.Paths,p=>p.MapId==1453);Assert.Contains(result.Paths,p=>p.MapId==1429);
        Assert.Equal(1436,Assert.Single(result.Paths,p=>p.RouteDestination).MapId);
    }

    [Fact]
    public void LearnedAffordableFlightBeatsTheRoadAndAnUnknownDuplicateCannotEraseItsAccessWalk()
    {
        var now=ResearchFixture.NavigationAt;var state=ContextMerger.Apply(null,ContextTests.Update());
        var reference=NavigationReferences.For(state,now)!;
        var destination=reference.Nodes.Single(n=>n.Id=="westfall:tower");
        state=state with{NavigationNetwork=reference with{Nodes=[destination],Edges=[],Stops=[new(1,destination.Id)]},
            Telemetry=new("available",now,new(){["mapId"]=1432,["x"]=.354,["y"]=.485}),
            TravelKnowledge=new(reference.ClientKey,new[]{2,4,6,8}.Select(id=>new FlightObservation("flight:"+id,"Observed flight",1432,false,now,"TaxiWindow")).ToList(),[])};
        state.Sections["character"].Data!["moneyCopper"]=10000;state.Sections["character"].Data!["faction"]="Alliance";
        var result=NavigationPlanner.Build(state,null,null,now);
        var flight=result.Route.Legs.First(l=>l.Edge.Mode=="Flight");
        Assert.Equal("flight:8",flight.From.AccessToken);Assert.Equal("flight:6",flight.To.AccessToken);
        Assert.Equal(270,result.Route.CostCopper);Assert.Equal(1,result.Route.CompletedStops);
        Assert.DoesNotContain(result.Paths,p=>p.MapId==1426);Assert.Single(result.Paths,p=>p.RouteDestination);
        var later = new NavigationNode("later-quest","A later separate turn-in",9999,.2,.3,destination.SourceUrl);
        state = state with { NavigationNetwork=state.NavigationNetwork! with { Nodes=[destination,later],
            Stops=[new(1,destination.Id),new(3,later.Id,999,"TurnIn")] } };
        state.Sections["quests"]=new("available",now,new(){["active"]=new System.Text.Json.Nodes.JsonArray(
            new System.Text.Json.Nodes.JsonObject{["id"]=999,["readyToTurnIn"]=true})});
        var prefix=NavigationPlanner.Build(state,null,null,now);
        Assert.Equal(1,prefix.Route.CompletedStops);
        Assert.Equal(destination.MapId,Assert.Single(prefix.Paths,p=>p.RouteDestination).MapId);
        state.Sections["character"].Data!["moneyCopper"]=0;
        Assert.DoesNotContain(NavigationPlanner.Build(state,null,null,now).Route.Legs,l=>l.Edge.CostCopper>0);
    }
}
