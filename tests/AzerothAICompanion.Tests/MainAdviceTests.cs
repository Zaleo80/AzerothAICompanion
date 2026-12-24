using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class MainAdviceTests
{
    [Fact]
    public void SevenMainActionsAreAcceptedAndExtraOrNonconsecutiveActionsAreRejected()
    {
        MainAdvice.Validate(string.Join("\n",Enumerable.Range(1,7).Select(i=>$"{i}. Visit stop {i}.")));
        Assert.Throws<ProtocolException>(()=>MainAdvice.Validate(string.Join("\n",Enumerable.Range(1,8).Select(i=>$"{i}. Visit stop {i}."))));
        Assert.Throws<ProtocolException>(()=>MainAdvice.Validate("1. First.\n3. Skipped action."));
    }

    private static CharacterState State()
    {
        const string source="https://example.com/fixture-road";
        // Legacy sourced-road behavior remains covered for an unbundled future client.
        var state=ContextMerger.Apply(null,ContextTests.FutureClient());
        var nodes=Enumerable.Range(0,6).Select(i=>new NavigationNode("stop-"+i,"Stop "+i,9999,.1+i*.1,.3,source)).ToList();
        var roads=Enumerable.Range(0,5).Select(i=>new NavigationEdge("road-"+i,nodes[i].Id,nodes[i+1].Id,"Walk",10,0,"Any",[],
            [nodes[i].Position,nodes[i+1].Position],source,"Fixture road",true,GeometryKind:"Road")).ToList();
        var advice=string.Join("\n",Enumerable.Range(1,5).Select(i=>$"{i}. Visit **Stop {i}**."));
        var graph=new NavigationNetwork(SqliteKnowledgeStore.ClientKey(state)!,1000,10000,nodes,roads,
            Enumerable.Range(1,5).Select(i=>new NavigationStop(i,nodes[i].Id)).ToList(),[new("Fixture",source)],
            AdviceFingerprint:NavigationNetworks.Fingerprint(advice));
        return ResearchFixture.Ground(state with{Advice=new(NextSteps:advice),NavigationNetwork=graph,
            AdviceMapPins=nodes.Skip(1).Select(node=>new MapPoi(node.Id,node.MapId,node.Name,"Landmark",node.X,node.Y,"Fixture",source,NextStep:true)).ToList(),
            Telemetry=new("available",1000,new(){["mapId"]=9999,["x"]=.1,["y"]=.3})});
    }

    [Fact]
    public void AllFiveActionsUseExistingSourcedRoadsWithoutAnotherResearchRequest()
    {
        var state=State(); Assert.True(NavigationNetworks.Valid(state.NavigationNetwork));
        var route=NavigationPlanner.Build(state,null,null,1002);
        Assert.Equal(5,route.Route.CompletedStops); Assert.False(route.NeedsResearch);
        Assert.Null(AutomaticRefresh.Required(state,1002));
        state=state with{Advice=new(NextSteps:string.Join("\n",Enumerable.Range(1,5).Reverse().Select((i,index)=>$"{index+1}. Visit **Stop {i}**.")))};
        route=NavigationPlanner.Build(state,null,null,1002);
        Assert.Equal(5,route.Route.CompletedStops); Assert.False(route.NeedsResearch);
        Assert.Null(AutomaticRefresh.Required(state,1002));
    }

    [Fact]
    public void PartialCoverageDeduplicatesProseChangesButNewDestinationsInvalidateItsKey()
    {
        var state=State(); state=state with{NavigationNetwork=state.NavigationNetwork! with{
            Nodes=state.NavigationNetwork.Nodes.Select(node=>node.Id=="stop-5" ? node with{MapId=10000} : node).ToList(),
            Edges=state.NavigationNetwork.Edges.Take(4).ToList()},
            AdviceMapPins=state.AdviceMapPins.Select(pin=>pin.Id=="stop-5" ? pin with{MapId=10000} : pin).ToList()};
        state=ResearchFixture.Ground(state with{NavigationRefresh=new(MainAdvice.DestinationKey(state),1000)});
        var queued=AutomaticRefresh.Required(state,1002); Assert.NotNull(queued);
        var key=MainAdvice.DestinationKey(state);
        state=state with{CompletedAutomaticRefreshKey=queued.Key,AssessedAt=1003,
            Advice=new(NextSteps:string.Join("\n",Enumerable.Range(1,5).Select(i=>$"{i}. Travel to **Stop {i}** now.")))};
        Assert.Equal(key,MainAdvice.DestinationKey(state));
        Assert.Null(AutomaticRefresh.Required(state,1004));
        state=state with{AdviceMapPins=state.AdviceMapPins.Select(pin=>pin.Id=="stop-5" ? pin with{X=.7} : pin).ToList()};
        Assert.NotEqual(key,MainAdvice.DestinationKey(state));
        Assert.Null(AutomaticRefresh.Required(state,1004));
        state=ResearchFixture.Ground(state with{NavigationRefresh=new(MainAdvice.DestinationKey(state),1004)});
        Assert.NotNull(AutomaticRefresh.Required(state,1004));
    }
}
