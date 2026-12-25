using System.Text.Json;
using System.Text.Json.Nodes;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class NavigationRequestContextTests
{
    private const long Now = 1000;
    private const string Source = "https://example.com/scoped-roads";
    private static readonly List<MapLink> Geography = [
        new(1,null,"World",null,"World"), new(10,1,"First island",null,"Continent"), new(20,1,"Second island",null,"Continent"),
        new(101,10,"Departure",null), new(102,10,"Intermediate region",null), new(103,10,"Destination",null),
        new(104,10,"Unrelated distant region",null), new(201,20,"Transfer island",null), new(202,20,"Other destination",null) ];

    private static CharacterState State()
    {
        var state=ContextMerger.Apply(null,ContextTests.Update()) with {
            Advice=new(NextSteps:"1. Complete [Chosen quest](https://example.com/quest=901), then return it.",
                Quests:"Unrelated quest panel prose",Professions:"Unrelated profession panel prose",Gear:"Unrelated gear panel prose"),
            Telemetry=new("available",Now,new(){["mapId"]=101,["x"]=.123456,["y"]=.654321}),
            Plan=new([new(901,"Chosen quest","Objective",103,null,"Selected objective","Current",[]),
                new(902,"Unrelated quest","Objective",201,null,"Other objective","Later",[])],Now),
            PlayerNotes=[new("preference",Now,"Avoid expensive travel")],
            AdviceMapPins=[new("chosen",103,"Chosen quest","Quest",.4,.3,"Fixture",Source,QuestId:901,NextStep:true)] };
        state.Sections["client"]=new("available",Now,new(){["flavor"]="Forever",["version"]="1",["build"]="scope-fixture"});
        state.Sections["quests"]=new("available",Now,new(){["active"]=new JsonArray(
            new JsonObject{["id"]=901,["title"]="Chosen quest",["readyToTurnIn"]=false},
            new JsonObject{["id"]=902,["title"]="Unrelated quest",["readyToTurnIn"]=true})});
        state.Sections["spells"]=new("partial",Now-10,new(){["known"]=new JsonArray(new JsonObject{["spellId"]=700,["name"]="Portal capability"})});
        state.Sections["inventory"]=new("available",Now-20,new(){["items"]=new JsonArray(new JsonObject{["itemId"]=800,["name"]="Teleport device",["count"]=1})});
        state.Sections["travel"]=new("available",Now,new(){["hearthstone"]=new JsonObject{
            ["bindName"]="Departure inn",["bindMapId"]=101,["owned"]=true,["itemId"]=6948,["cooldownKnown"]=true,["readyAt"]=Now+100,["observedAt"]=Now}});
        NavigationNode Node(string id,int map)=>new(id,id,map,.3,.3,Source);
        var nodes=new List<NavigationNode>{Node("start",101),Node("middle",102),Node("goal",103),Node("return",103),
            Node("remote",104),Node("island",201),Node("other",202)};
        NavigationEdge Link(string id,string a,string b,double seconds=100,string mode="Transition",long cost=0)=>
            new(id,a,b,mode,seconds,cost,"Any",mode=="Flight"?["flight:1","flight:2"]:[],[],Source,"Public connection",true,GeometryKind:"None");
        var edges=new List<NavigationEdge>{Link("walk-one","start","middle"),Link("walk-two","middle","goal"),
            new("local-return","goal","return","Walk",10,0,"Any",[],[nodes[2].Position,nodes[3].Position],Source,"Local street",true,GeometryKind:"Road"),
            Link("flight","start","goal",10,"Flight",50),Link("distant","start","remote",1000,"Flight",50),
            Link("tempting-world-detour","start","island",1,"Boat"),Link("world-return","island","goal",1,"Boat")};
        state=state with {NavigationNetwork=new(SqliteKnowledgeStore.ClientKey(state)!,Now,Now+1000,nodes,edges,
            [new(1,"goal",901,"Objective"),new(1,"return",901,"TurnIn")],[new("Roads",Source)],ReservedCopper:1234,
            AdviceFingerprint:NavigationNetworks.Fingerprint(state.Advice.NextSteps),GoalFingerprint:NavigationNetworks.Goals(state)),
            TravelKnowledge=new(SqliteKnowledgeStore.ClientKey(state)!,[new("flight:1","Departure",10,false,Now,"TaxiWindow"),
                new("flight:2","Arrival",10,false,Now,"TaxiWindow"),new("flight:99","Remote learned node",202,false,Now,"TaxiWindow")],[])};
        return state;
    }

    [Fact]
    public void MapLeadsAreUnambiguousWholeNamesAndDoNotCreateStops()
    {
        var state = State() with { Advice = new(NextSteps: "1. Travel to [Green Valley] near Northport."),
            AdviceMapPins = [], NavigationNetwork = null, Plan = ObjectivePlan.Empty };
        AdvisorMap[] maps = [new(10, "Green Valley"), new(11, "Port"), new(12, "Northport"), new(13, "Northport")];
        Assert.Equal("Green Valley [10]", Assert.Single(NavigationRequestContext.MapLeads(state, maps)));
        Assert.Empty(NavigationRequestContext.For(state, Now, Geography).Destinations);
        Assert.Empty(NavigationRequestContext.MapLeads(state, null));
    }

    [Fact]
    public void NextStepsScopeRetainsSpellsBagsBindBudgetAndFuturePhasesWithoutUnrelatedAdviceOrQuests()
    {
        var state=State(); var before=JsonSerializer.Serialize(state,Protocol.Json);
        var scope=NavigationRequestContext.For(state,Now,Geography);
        var text=NavigationRequests.Input(state,Now,scope:scope);var input=JsonNode.Parse(text)!;
        Assert.Equal(state.Advice.NextSteps,input["nextSteps"]!.GetValue<string>());
        foreach(var prose in new[]{state.Advice.Quests,state.Advice.Professions,state.Advice.Gear,"Unrelated quest","Remote learned node"}) Assert.DoesNotContain(prose,text);
        Assert.Null(input["preparationCommitments"]);Assert.Equal(1234,input["spendingReserve"]!["copper"]!.GetValue<int>());
        Assert.Single(input["sections"]!["quests"]!["data"]!["active"]!.AsArray());
        Assert.Single(input["persistentPlan"]!["steps"]!.AsArray());
        Assert.Contains("Portal capability",text);Assert.Contains("Teleport device",text);Assert.Contains("Departure inn",text);
        Assert.Equal(Now-10,input["sections"]!["spells"]!["observedAt"]!.GetValue<long>());
        Assert.Equal(Now-20,input["sections"]!["inventory"]!["observedAt"]!.GetValue<long>());
        Assert.Equal(Now+100,input["travelPlanning"]!["hearthstone"]!["readyAt"]!.GetValue<long>());
        Assert.Equal(2,scope.Graph!.Stops.Count);Assert.Equal("TurnIn",scope.Graph.Stops[1].QuestPhase);
        Assert.Equal(2,input["travelPlanning"]!["flights"]!.AsArray().Count);
        Assert.DoesNotContain("0.123456",text);Assert.DoesNotContain("0.654321",text);
        Assert.Equal(before,JsonSerializer.Serialize(state,Protocol.Json));
    }

    [Fact]
    public void IslandJourneyKeepsIntermediateWalkingAlternativeAndExcludesDistantAndOffIslandRoads()
    {
        var scope=NavigationRequestContext.For(State(),Now,Geography);
        Assert.False(scope.WorldJourney);Assert.Equal(new[]{101,102,103},scope.MapIds.Order());
        Assert.Contains(scope.Graph!.Edges,edge=>edge.Id=="flight");
        Assert.Contains(scope.Graph.Edges,edge=>edge.Id=="walk-one");Assert.Contains(scope.Graph.Edges,edge=>edge.Id=="walk-two");
        Assert.DoesNotContain(scope.Graph.Nodes,node=>node.MapId is 104 or 201 or 202);
        Assert.True(NavigationNetworks.Valid(scope.Graph));
        var maps=scope.FilterMaps(Geography.Select(link=>new AdvisorMap(link.MapId,link.Name)).ToList())!;
        Assert.DoesNotContain(maps,map=>map.Id is 201 or 202);Assert.Contains(maps,map=>map.Id==103);
        Assert.Equal(Now,scope.Graph.ResearchedAt);Assert.Equal(Now+1000,scope.Graph.ExpiresAt);
    }

    [Fact]
    public void WorldJourneyWidensReferencesButStillSendsOnlyItsSelectedQuest()
    {
        var state=State();
        state=state with {AdviceMapPins=[state.AdviceMapPins[0] with {MapId=202}],
            NavigationNetwork=state.NavigationNetwork! with {Stops=[new(1,"other",901)]}};
        var scope=NavigationRequestContext.For(state,Now,Geography);
        Assert.True(scope.WorldJourney);Assert.Contains(201,scope.MapIds);Assert.Contains(202,scope.MapIds);
        Assert.Equal(state.NavigationNetwork.Nodes.Count,scope.Graph!.Nodes.Count);Assert.Single(scope.QuestIds);
        Assert.Contains(202,scope.MetadataMapIds);
    }

    [Fact]
    public void ARequiredOffIslandTransferIsKeptWithoutIncludingTheRestOfThatIsland()
    {
        var state=State();state=state with {NavigationNetwork=state.NavigationNetwork! with {
            Edges=state.NavigationNetwork.Edges.Where(edge=>edge.Id is not ("walk-one" or "walk-two" or "flight")).ToList()}};
        var scope=NavigationRequestContext.For(state,Now,Geography);
        Assert.Contains(201,scope.MapIds);Assert.DoesNotContain(202,scope.MapIds);
        Assert.Contains(scope.Graph!.Edges,edge=>edge.Id=="tempting-world-detour");
    }

    [Fact]
    public void UnknownGeographyUsesOnlyKnownJourneyConnectionsInsteadOfFallingBackToTheWorldCache()
    {
        var state=State();var scope=NavigationRequestContext.For(state,Now,[]);
        Assert.DoesNotContain(104,scope.MapIds);Assert.DoesNotContain(202,scope.MapIds);
        Assert.Contains(102,scope.MapIds);Assert.True(NavigationNetworks.Valid(scope.Graph));
        state=state with {Advice=new(NextSteps:"1. Visit an unresolved place."),AdviceMapPins=[],Plan=ObjectivePlan.Empty};
        scope=NavigationRequestContext.For(state,Now,[]);
        Assert.Equal(new[]{101,102},scope.MapIds.Order());Assert.Empty(scope.QuestIds);Assert.Empty(scope.Graph!.Stops);
    }
}
