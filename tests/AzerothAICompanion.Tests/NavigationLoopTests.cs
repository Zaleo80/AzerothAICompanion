using System.Text.Json;
using System.Text.Json.Nodes;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class NavigationLoopTests
{
    private static CharacterState State()
    {
        var state=ContextMerger.Apply(null,ContextTests.Update());
        var action=new ItineraryAction("objective",1,"Approach the selected quest area.",[new(901,"Objective")],false,["old-research-key"],[],"",[]);
        state=state with{AssessedAt=1000,Advice=new(NextSteps:"1. "+action.Text,Itinerary:new([action])),
            MapObservation=new("available",1000,new(){["mapId"]=1437,["points"]=JsonSerializer.SerializeToNode(new[]{
                new MapPoi("quest:901",1437,"Selected quest area","Quest",.48904782533646,.77027970552444,
                    "Game quest map API",QuestId:901,QuestPhase:"Objective")},Protocol.Json)})};
        state.Sections["zone"]=new("available",1000,new(){["mapId"]=1437});
        state.Sections["quests"]=new("available",1000,new(){["active"]=new JsonArray(new JsonObject{["id"]=901,["title"]="Fixture quest",["complete"]=false})});
        return state with{AssessedSections=new(state.Sections)};
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ReuseOnlyOwnedUnexpiredQuestStopsForTheSamePhaseWithoutRenewingEvidence(bool retail)
    {
        const string url = "https://example.com/quest";
        var state=RetailTests.State(retail);
        state.Sections["quests"].Data!["active"]![0]!["readyToTurnIn"]=true;
        var step = new ItineraryAction("report",1,"Report to the contact.",[new(7,"TurnIn")],true,[],[],"",[]);
        var trip = new ProgressionItinerary([step]);
        var receipt = new Receipt(1,state.CharacterId,"one","batch",1,100,"Route",[new("Contact",url)],
            true,Purpose:RequestPurpose.Assessment);
        state=state with { Advice=new(NextSteps:trip.Text,Itinerary:trip), WorldFacts=[],
            Receipts=new() { ["batch"]=new("",receipt) } };
        var graph=new NavigationNetwork(SqliteKnowledgeStore.ClientKey(state)!,100,200,
            [new("contact","Contact",42,.3,.2,url)],[],[new(1,"contact",7,"TurnIn")],receipt.Sources)
            { ItineraryFingerprint=ProgressionItineraries.ConfirmationScope(state) };
        state=state with { NavigationNetwork=graph };
        var entry=Assert.Single(ResearchMapPins.JourneyStops(state,101));
        Assert.Equal(100,entry.ResearchedAt);
        Assert.Equal(200,entry.ExpiresAt);
        Assert.False(entry.Location.NextStep);
        Assert.Empty(ResearchMapPins.Evidence(state,101));
        var request=state with { Research=[entry] };
        var update=new ContextUpdate(1,"snapshot",state.CharacterId,"one","batch2",0,1,101,[],[],ConversationHistory.UpdateAdviceQuestion);
        var summary=JsonSerializer.SerializeToNode(new KnowledgeRequest(request,update,101).Summary,Protocol.Json)!;
        var offered=Assert.Single(summary["researchLocationIds"]!.AsArray())!;
        Assert.Equal(entry.Location.Id,offered["id"]!.ToString());
        Assert.Null(offered["x"]); Assert.Null(offered["y"]);
        var selected=step with { DestinationKeys=[entry.Location.Id] };
        Recommendation Plan(ItineraryAction action)=>new("Report",[],"id",Advice:new(Itinerary:new([action])));
        Assert.Empty(ResearchMapPins.SelectedStops(state,Plan(step),101));
        Assert.Empty(ResearchMapPins.SelectedStops(state,Plan(selected with { Requirements=[new(7,"Objective")] }),101));
        Assert.Equal(entry,Assert.Single(ResearchMapPins.SelectedStops(state,Plan(selected),101)));
        ProgressionItineraries.ValidateBindings(request,Plan(selected),101);
        Assert.Empty(ResearchMapPins.JourneyStops(state,200));
        Assert.Empty(ResearchMapPins.JourneyStops(state with { CharacterId="different" },101));
        Assert.Empty(ResearchMapPins.JourneyStops(state with { NavigationNetwork=graph with { ClientKey="other" } },101));
        Assert.Empty(ResearchMapPins.JourneyStops(state with { NavigationNetwork=graph with { Stops=[new(1,"contact",7,"Objective")] } },101));
        Assert.Empty(ResearchMapPins.JourneyStops(state with { Receipts=new() { ["batch"]=new("",receipt with { Purpose=RequestPurpose.Chat }) } },101));
        Assert.Empty(ResearchMapPins.JourneyStops(state with { Receipts=new() { ["batch"]=new("",receipt with { WebResearchPerformed=false }) } },101));
    }

    [Fact]
    public void RemovingOnlyAConfirmedActionDoesNotRenewTransportResearch()
    {
        var next=State();
        var first=next.Advice.Itinerary!.Actions[0];
        var later=new ItineraryAction("return",2,"Return for the conditional hand-in.",[new(901,"TurnIn")],false,["return-key"],[first.Id],"After the objective",[]);
        var trip=new ProgressionItinerary([first,later]);
        var old=State() with {Advice=next.Advice with {Itinerary=trip,NextSteps=trip.Text}};
        Assert.False(LocalNavigationPlanner.OnlyRemovedCompleted(old,next,1001));
        old=NextStepChecklist.Set(old,NextStepChecklist.Current(old,1001)[1].Key,true,1001);
        Assert.True(LocalNavigationPlanner.OnlyRemovedCompleted(old,next,1001));
        Assert.False(LocalNavigationPlanner.OnlyRemovedCompleted(old with {NavigationRefresh=new("pending",1000)},next,1001));
        next.MapObservation!.Data!["points"]![0]!["x"]=.51;
        Assert.False(LocalNavigationPlanner.OnlyRemovedCompleted(old,next,1001));
        Assert.False(LocalNavigationPlanner.OnlyRemovedCompleted(old,next with {MapObservation=null},1001));
    }

    [Fact]
    public void ResearchListsOnlyUnresolvedActionsAndKeepsPrivatePositionsLocal()
    {
        var state=State();var first=state.Advice.Itinerary!.Actions[0];
        var later=new ItineraryAction("return",2,"Return for the conditional hand-in.",[new(901,"TurnIn")],false,["return-key"],[first.Id],"After the objective",[]);
        var trip=new ProgressionItinerary([first,later]);
        state=state with {Advice=state.Advice with {Itinerary=trip,NextSteps=trip.Text}};
        var input=JsonNode.Parse(NavigationRequests.Input(state,1001))!;
        var scope=input["researchScope"]!;
        Assert.Equal(2,Assert.Single(scope["missingSteps"]!.AsArray())!.GetValue<int>());
        Assert.Equal(1,Assert.Single(scope["resolved"]!.AsArray())!["adviceStep"]!.GetValue<int>());
        Assert.DoesNotContain("0.48904782533646",input.ToJsonString());
        Assert.DoesNotContain("Windows manages scoped playerMemory",EngineFixture.Prompt("navigation"));
        Assert.Contains(ChatGptAdvisor.GameBoundaryPolicy,EngineFixture.Prompt("navigation"));
        Assert.Null(input["characterPreferences"]!["goalPreferences"]!["history"]);
    }

    [Fact]
    public void MissingResearchKeyUsesObservedQuestAreaAndDrawsTheNativeWetlandsApproach()
    {
        var state=State();var before=JsonSerializer.Serialize(state,Protocol.Json);
        var plan=LocalNavigationPlanner.Build(state,new(1437,"Wetlands",new(.384,.370),null,1001,[],""),1001);
        Assert.Equal(1,plan.Route.CompletedStops);Assert.Contains(plan.Paths,pin=>pin.Geometry=="Path");
        Assert.Contains(plan.Paths,pin=>pin.Source=="Game quest map · approximate destination");
        Assert.False(plan.NeedsResearch);Assert.Empty(ResearchMapPins.ForPlan(state,1001));
        Assert.Equal(before,JsonSerializer.Serialize(state,Protocol.Json));Assert.Null(AutomaticRefresh.Required(state,1001));
        Assert.Empty(state.AutomaticAttempts);Assert.Empty(state.NextStepChecks);
    }

    [Theory]
    [InlineData("ambiguous")]
    [InlineData("phase")]
    [InlineData("other-character")]
    [InlineData("compound")]
    [InlineData("completed")]
    public void ObservedFallbackRequiresUnambiguousMatchingQuestPhases(string change)
    {
        var state=State();var point=state.MapObservation!.Data!["points"]![0]!;
        if(change=="ambiguous")
        {
            var other=point.DeepClone();other["x"]=.6;state.MapObservation.Data["points"]!.AsArray().Add(other);
        }
        if(change=="phase")point["questPhase"]="TurnIn";
        if(change=="other-character")point["characterId"]="another-character";
        if(change=="compound")state=state with{Advice=state.Advice with{Itinerary=new([state.Advice.Itinerary!.Actions[0] with{Requirements=[new(901,"Objective"),new(902,"Pickup")]}])}};
        if(change=="completed")state.Sections["quests"].Data!["active"]![0]!["complete"]=true;
        if(change=="compound")Assert.True(Assert.Single(LocalNavigationPlanner.Destinations(state,1001)).PartialAction);
        else Assert.Empty(LocalNavigationPlanner.Destinations(state,1001));
        Assert.Equal(change!="completed",LocalNavigationPlanner.NeedsFactResearch(state,1001));
    }

    [Fact]
    public void KnownReturnLegCanBeDrawnBeforeAnUnofferedFollowupWithoutCompletingTheCompoundAction()
    {
        var state=State();
        var action=state.Advice.Itinerary!.Actions[0] with{Text="Return and accept the follow-up if offered.",
            Requirements=[new(901,"TurnIn"),new(902,"Pickup")]};
        state=state with{Advice=state.Advice with{Itinerary=new([action]),NextSteps="1. "+action.Text},
            PendingEvents=[new(state.SessionId,new(1,"level_changed","25",1000),1000)]};
        state.Sections["quests"].Data!["active"]![0]!["complete"]=true;
        var point=state.MapObservation!.Data!["points"]![0]!;
        point["questPhase"]="TurnIn";point["x"]=.10093700885773;point["y"]=.56891918182373;
        var before=JsonSerializer.Serialize(state,Protocol.Json);
        var destinations=LocalNavigationPlanner.Destinations(state,1001);
        Assert.True(Assert.Single(destinations).PartialAction);Assert.Equal("TurnIn",destinations[0].Phase);
        var plan=LocalNavigationPlanner.Build(state,new(1437,"Wetlands",new(.582,.725),null,1001,[],""),1001,allowPrevious:true);
        Assert.Contains(plan.Paths,pin=>pin.Geometry=="Path");Assert.True(plan.Retained);Assert.True(plan.NeedsResearch);Assert.False(plan.Complete);
        Assert.True(plan.UnresolvedApproach);Assert.Equal(0,plan.Route.CompletedStops);
        Assert.Contains("turn-in contact",plan.LocalRouteNotice);
        Assert.True(plan.Route.Conditional);
        Assert.DoesNotContain(plan.Route.Legs,leg=>leg.Edge.LocalJoin&&leg.To.Id=="local:stop:0");
        var progress=new LocalRouteProgress();progress.Reset(plan);
        progress.Apply(state,new(1437,"Wetlands",new(.582,.725),null,1001,[],""),1001,true);
        var last=plan.Route.Legs.Last().To;
        var end=LocalTerrain.Current.OnMap(LocalTerrain.Current.World(last.MapId,last.Position)!,1437)!.Value;
        var reached=progress.Apply(state,new(1437,"Wetlands",end.Point,null,1002,[],""),1002,true);
        Assert.False(reached.TravelProgress!.AtAction);
        Assert.Equal(before,JsonSerializer.Serialize(state,Protocol.Json));
    }

    [Fact]
    public void ApproximateQuestAreasCannotSnapAnUnknownOriginOrBridgeWidelySeparatedFloors()
    {
        using var scope=PublicNavigationData.Use(null);
        var terrain=LocalTerrain.Current;
        var interior=terrain.World(1455,new(.459,.582))!;
        var outdoor=terrain.World(1426,new(.524,.368))!;
        Assert.Null(terrain.FindQuestAreaApproach(interior,outdoor,default));
        Assert.Null(terrain.FindQuestAreaApproach(outdoor,interior,default));
        Assert.Null(terrain.FindOriginApproach(interior,outdoor,default));
    }

    [Fact]
    public void CurrentResearchBindingKeepsItsDestinationAndLocalHintsNeverBecomePublicEvidence()
    {
        var state=State() with{AdviceMapPins=[new("old-research-key",1437,"Researched area","Quest",.4747,.7646,
            "AI research","https://example.com/quest",QuestId:901,Geometry:"Area",NextStep:true)]};
        state=ResearchFixture.Ground(state);
        var destination=Assert.Single(LocalNavigationPlanner.Destinations(state,1001));
        Assert.Equal(.4747,destination.Position.X);Assert.Equal("https://example.com/quest",destination.SourceUrl);
        var pin=Assert.Single(NavigationRequestContext.For(state,1001).Destinations);
        Assert.Equal("Area",pin.Geometry);
        var node=new NavigationNode(pin.Id,pin.Name,pin.MapId,pin.X,pin.Y,pin.SourceUrl!);
        var stop=new NavigationStop(1,pin.Id,901);
        const string transferSource="https://example.com/transfer";
        var arrival=new NavigationNode("arrival","Arrival",1453,.4,.5,transferSource);
        NavigationNetwork? Read(NavigationStop target,params NavigationEdge[] edges)
        {
            var answer=System.Text.Json.JsonSerializer.SerializeToNode(new {navigationNetwork=new
                {nodes=new[]{node,arrival},stops=new[]{target},edges}},Protocol.Json);
            return NavigationNetworks.Read(answer,[new("Transfer",transferSource)],true,state,1001,true,true);
        }
        var accepted=Assert.IsType<NavigationNetwork>(Read(stop));
        Assert.Equal(1000,accepted.ResearchedAt);
        Assert.Equal("Area",Assert.Single(ResearchMapPins.ForPlan(state with{NavigationNetwork=accepted},1001)).Geometry);
        Assert.Null(Read(stop with{Completion="Arrival"}));
        Assert.Null(Read(stop,new NavigationEdge("ride",pin.Id,arrival.Id,"Boat",30,0,"Any",[],[],transferSource,"")));
        var local=Assert.Single(LocalNavigationPlanner.Destinations(State(),1001));
        var network=new NavigationNetwork(LocalTerrain.Client,1000,2000,
            [new("goal","Observed area",local.MapId,local.Position.X,local.Position.Y,local.SourceUrl)],[],[new(1,"goal")],[]);
        Assert.False(NavigationNetworks.Valid(network));
        var input=NavigationRequests.Input(State(),1001);
        Assert.DoesNotContain("0.48904782533646",input);Assert.DoesNotContain("game:quest-map",input);
    }

    [Fact]
    public void LaterMissingFactsDoNotHideTheGroundedFirstApproach()
    {
        var state=State();var first=state.Advice.Itinerary!.Actions[0];
        var later=new ItineraryAction("return",2,"Return for the conditional hand-in.",[new(901,"TurnIn")],false,["return-key"],[first.Id],"After the objective",[]);
        var itinerary=new ProgressionItinerary([first,later]);
        state=state with{Advice=state.Advice with{Itinerary=itinerary,NextSteps=itinerary.Text}};
        var plan=LocalNavigationPlanner.Build(state,new(1437,"Wetlands",new(.384,.370),null,1001,[],""),1001);
        Assert.Equal(1,plan.Route.CompletedStops);Assert.Contains(plan.Paths,pin=>pin.Geometry=="Path");Assert.True(plan.NeedsResearch);
        Assert.Contains("Route shown · later destinations unresolved",GuidanceStatus.For(state,plan,1001));
    }

    [Fact]
    public void NativeFailureAndCalculationStatusDoNotSuggestTheSameRefreshAgain()
    {
        var state=State();
        var calculating=new NavigationPresentation(NavigationRoute.Empty("Calculating route locally…"),[],"",[],LocalDirections:true);
        Assert.Equal("Calculating route locally…",GuidanceStatus.For(state,calculating,1001));
        var failed=calculating with{Route=NavigationRoute.Empty("No connection",1),NeedsResearch=true};
        Assert.Equal("Walking route unavailable locally · destination known",GuidanceStatus.For(state,failed,1001));
    }

    [Fact]
    public void NavigationSchemaUsesTheSameFixedValuesAsValidation()
    {
        var properties=NavigationNetworks.Schema()["properties"]!;
        void Check(string collection,string field,string[] expected)=>Assert.Equal(expected,
            properties[collection]!["items"]!["properties"]![field]!["enum"]!.AsArray().Select(value=>value!.GetValue<string>()));
        Check("stops","completion",NavigationNetworks.Completions);Check("stops","questPhase",NavigationNetworks.Phases);
        Check("edges","mode",NavigationNetworks.Modes);Check("edges","geometryKind",NavigationNetworks.GeometryKinds);
        Check("edges","faction",NavigationNetworks.Factions);Check("opportunities","category",NavigationNetworks.OpportunityCategories);
    }

    [Theory]
    [InlineData("Defeat the required enemies.","https://example.com/quest")]
    [InlineData("Manual","")]
    public async Task InvalidNavigationNetworkCannotBeAcceptedAsSuccessfulResearch(string completion,string source)
    {
        var state=State();var graph=new NavigationNetwork(LocalTerrain.Client,1000,2000,
            [new("goal","Destination",1437,.489,.770,source)],[],[new(1,"goal",901,Completion:completion)],
            [new("Quest reference","https://example.com/quest")]);
        var response=new JsonObject{["text"]="Destinations marked.",["navigationAdvice"]="",
            ["sources"]=JsonSerializer.SerializeToNode(graph.Sources,Protocol.Json),
            ["navigationNetwork"]=JsonSerializer.SerializeToNode(graph,Protocol.Json)};
        var rpc=new ChatGptAdvisorTests.FakeRpc{WebSearch=true,Response=response.ToJsonString()};
        var update=ContextTests.Update() with{Question=NavigationRequests.Question};
        var error=await Assert.ThrowsAsync<RecommendationRejectedException>(()=>new ChatGptAdvisor(rpc,"fixture","fixture").RecommendAsync(state,update,default));
        Assert.Contains("no valid sourced destination network",error.Message);Assert.Single(rpc.Calls,call=>call.Method=="turn/start");
    }
}
