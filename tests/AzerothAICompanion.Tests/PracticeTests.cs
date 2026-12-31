using System.Text.Json;
using System.Text.Json.Nodes;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class PracticeTests
{
    [Fact]
    public void OnlyUnambiguousSelectedQuestPhasesGainRouteEligibility()
    {
        var pin=new MapPoi("p",1437,"Turn in","Quest",.4,.3,"Reference",QuestId:42,QuestPhase:"TurnIn"){ItineraryKey="key"};
        var action=new ItineraryAction("action",1,"Return.",[new(42,"TurnIn")],false,["key"],[],"",[]);
        var trip=new ProgressionItinerary([action]);
        Assert.True(Assert.Single(ResearchMapPins.Selected([pin],trip)).NextStep);
        Assert.False(pin.NextStep);
        Assert.False(Assert.Single(ResearchMapPins.Selected([pin with {QuestPhase="Objective"}],trip)).NextStep);
        Assert.False(Assert.Single(ResearchMapPins.Selected([pin with {QuestId=43}],trip)).NextStep);
        Assert.All(ResearchMapPins.Selected([pin,pin with {Id="q"}],trip),p=>Assert.False(p.NextStep));
        Assert.False(Assert.Single(ResearchMapPins.Selected([pin],new([action with {DestinationKeys=["key","missing"]}]))).NextStep);
    }

    [Fact]
    public void DependencyRepairRequiresAnExplicitEarlierActionAndOneCandidate()
    {
        var trip=new ProgressionItinerary([
            new("collect",1,"Collect.",[],true,[],[],"",[]),
            new("deliver",2,"Deliver.",[],true,[],["collect"],"",[])]);
        var first=new StrategicOpportunity("one","Quests","Collect.",[],[],[],[],[],"Ready",null,null,1,0,[],[],[],
            new("Model","id","client",1000,1200,"hash")){AdviceStep=1};
        var second=first with {Id="two",AdviceStep=2,Dependencies=["collect"]};
        string Resolve(params StrategicOpportunity[] choices)
        {
            var answer=new Recommendation("Plan",[],"fake",Advice:new(NextSteps:trip.Text,Itinerary:trip))
                {StrategyResponse=new([..choices,second],[],[],[],[],[])};
            var result=ReplyEvidence.Reconcile(new(),answer,null,1001,(_,_)=>{});
            return Assert.Single(result.StrategyResponse!.Opportunities.Last().Dependencies);
        }
        Assert.Equal("one",Resolve(first));
        Assert.Equal("collect",Resolve(first,first with {Id="other"}));
        Assert.Equal("collect",Resolve(first with {AdviceStep=0}));
        Assert.Equal("collect",Assert.Single(second.Dependencies));
    }

    [Theory]
    [InlineData(true, "Mastery", "Quests", true)]
    [InlineData(false, "Gear", "Professions", false)]
    public void IndependentActionsKeepOrderAndOwnConditionsWithoutAnUnaccountedDependency(
        bool retail, string firstDomain, string nextDomain, bool requiresQuestPhase)
    {
        var state = RetailTests.State(retail);
        var preparation = new ItineraryAction("first", 1, "Work on the first activity.", [], false,
            [], [], "", []);
        var followUp = new ItineraryAction("next", 2, "Work on the next activity.",
            requiresQuestPhase ? [new(42, "TurnIn")] : [], true,
            [], ["first"], "Only when available.", []);
        var primary = new StrategicOpportunity("primary", firstDomain, preparation.Text, [], [], [], [], [],
            "Make progress", 30, 0, 1, 0, [], [], [],
            new("Model", "fixture", SqliteKnowledgeStore.ClientKey(state)!, 1000, 1200, new('A', 64)))
            { AdviceStep = 1 };
        var next = primary with { Id = "follow-up", Domain = nextDomain, AdviceStep = 2,
            SuccessCriteria = followUp.Requirements };
        JsonObject Pair(string decision) => new()
            { ["primary"] = firstDomain, ["other"] = nextDomain, ["decision"] = decision };
        var sequence = new JsonArray(Pair("Sequence"));
        Recommendation Reconcile(ItineraryAction earlier, StrategicOpportunity first, StrategicOpportunity second,
            JsonArray? review)
        {
            var trip = new ProgressionItinerary([earlier, followUp]);
            return ReplyEvidence.Reconcile(state, new("Plan", [], "fake", Advice: new(NextSteps: trip.Text, Itinerary: trip))
            {
                StrategyResponse = new([first, second], [], [], [], [], [])
            }, null, 1001, (_, _) => { }, orderedPairs: review);
        }

        var projected = Reconcile(preparation, primary, next, sequence).Advice!.Itinerary!;
        Assert.Equal(new[] { "first", "next" }, projected.Actions.Select(action => action.Id));
        Assert.Equal(followUp.Text, projected.Actions[1].Text);
        Assert.Equal(followUp.Condition, projected.Actions[1].Condition);
        Assert.Equal(followUp.Requirements, projected.Actions[1].Requirements);
        Assert.Empty(projected.Actions[1].DependsOn);
        Assert.Equal("first", Assert.Single(followUp.DependsOn));
        foreach (var guarded in new[]
        {
            Reconcile(preparation, primary, next, null),
            Reconcile(preparation, primary, next, new JsonArray(Pair("Prerequisite"))),
            Reconcile(preparation, primary, next, new JsonArray(Pair("Sequence"), Pair("Prerequisite"))),
            Reconcile(preparation, primary, next with { Dependencies = ["primary"] }, sequence),
            Reconcile(preparation, primary, next with { RequiredItems = new() { [17] = 1 } }, sequence),
            Reconcile(preparation with { Requirements = [new(42, "Objective")] }, primary, next, sequence),
            Reconcile(preparation, primary with { OutcomeCriteria = [new("opened", "Navigation", "gate", 1, "Access opened")] },
                next, sequence)
        })
            Assert.Equal("first", Assert.Single(guarded.Advice!.Itinerary!.Actions[1].DependsOn));
    }

    [Fact]
    public void ResearchDeadlineIsBoundedAndLargeThreadRebuildsBeforeAnotherToolBurst()
    {
        var advisor=new ChatGptAdvisor(new ChatGptAdvisorTests.FakeRpc(),"fixture","fixture");
        Assert.True(ChatGptAdvisor.RefreshThread(74368,475000));
        Assert.Equal(TimeSpan.FromMinutes(10), advisor.TurnLimit);
        Assert.Equal(TimeSpan.FromMinutes(15), advisor.TurnLimit + advisor.AdviceWritingGrace);
        Assert.Equal(TimeSpan.FromMinutes(5),advisor.IdleLimit(true,2,123684,475000));
        Assert.Equal(TimeSpan.FromMinutes(5),advisor.IdleLimit(true,1,78526,258400));
        Assert.Equal(TimeSpan.FromMinutes(2),advisor.IdleLimit(true,1,14999,100000));
        Assert.Equal(TimeSpan.FromMinutes(2),advisor.IdleLimit(true,0,123684,475000));
        Assert.Equal(TimeSpan.FromMinutes(2),advisor.IdleLimit(false,2,123684,475000));
        Assert.Equal(TimeSpan.FromMinutes(2),advisor.IdleLimit(true,2,0,0));
    }

    [Theory]
    [InlineData("Forever/1.60.1/71542")]
    [InlineData(RetailAtlas.Client)]
    public void NumericResearchLookupDoesNotMatchCoordinatesOrOtherQuestIds(string client)
    {
        var proof=new GameDataProvenance("Fixture",client);
        var otherClient = client == RetailAtlas.Client ? "Forever/1.60.1/71542" : RetailAtlas.Client;
        var tools=new GameDataToolSession(new([
            new("research","match","Example",new{questId=42},proof),
            new("research","wrong-edition","Example",new{questId=42},new("Fixture",otherClient)),
            new("research","other","42",new{questId=142,x=.42},proof)],client,1000));
        var result=tools.Invoke("game_data_query",new(){["dataset"]="research",["text"]="42"});
        Assert.True(result["success"]!.GetValue<bool>(), result.ToJsonString());
        var rows=JsonNode.Parse(result["contentItems"]![0]!["text"]!.GetValue<string>())!["records"]!.AsArray();
        Assert.Equal("match",Assert.Single(rows)!["id"]!.ToString());
    }

    [Fact]
    public async Task EstablishedQuestAdviceUsesSmallerEffortAndSummarizesRoutineChanges()
    {
        var update=ContextTests.Update() with {Events=[new(1,"bag_gear_changed","1",1000),new(2,"quest_accepted","42",1000)]};
        var trip=new ProgressionItinerary([new("step",1,"Go.",[],true,[],[],"",[])]);
        var state=ContextMerger.Apply(null,ContextTests.Update()) with {AssessedAt=999,Advice=new(NextSteps:trip.Text,Itinerary:trip)};
        var rpc=new ChatGptAdvisorTests.FakeRpc();
        var advisor=new ChatGptAdvisor(rpc,"fixture","fixture");
        await advisor.RecommendAsync(state,update,default);
        var turn=Assert.Single(rpc.Calls,c=>c.Method=="turn/start").Parameters;
        Assert.Equal("medium",turn["effort"]!.ToString());
        var payload=JsonNode.Parse(turn["input"]![0]!["text"]!.GetValue<string>())!;
        Assert.Equal(1,payload["routineBagChanges"]!.GetValue<int>());
        Assert.Equal("quest_accepted",Assert.Single(payload["observedEvents"]!.AsArray())!["kind"]!.ToString());
        Assert.False(ChatGptAdvisor.RoutineAdvice(state,update with {Events=[..update.Events,new(3,"level_changed","2",1000)]}));
    }

    [Fact]
    public void AdviceContextKeepsCurrentLifecycleMarkersAndIndividualGameplayClues()
    {
        GameplayEvent[] events =
        [
            new(1, "session_started", "reload", 1000),
            new(2, "session_started", "launch", 1001),
            new(3, "quest_accepted", "42", 1002),
            new(4, "session_started", "reload", 1003),
            new(5, "quest_accepted", "42", 1004),
            new(6, "level_changed", "level", 1005),
            new(7, "bag_gear_changed", "1", 1006),
            new(8, "level_changed", "level", 1007),
            new(9, "session_ended", "logout_or_reload", 1008)
        ];

        Assert.Equal([2L, 3L, 4L, 5L, 6L, 8L, 9L], CompactAdviceContext.Events(events).Select(e => e.Sequence));
        Assert.Equal(9, events.Length);
    }

    private sealed class Store(CharacterState state) : ICharacterStore
    {
        public CharacterState State {get;private set;}=state;
        public Task<CharacterState?> LoadAsync(string id,CancellationToken token)=>Task.FromResult<CharacterState?>(State);
        public Task SaveAsync(CharacterState state,CancellationToken token) {State=state;return Task.CompletedTask;}
    }

    [Fact]
    public async Task AppendVerifiedSelectedPinsPreserveChecksAndDeferTheUnresolvedReturn()
    {
        var update=ContextTests.Update();
        var state=ContextMerger.Apply(null,update);
        var old=new MapPoi("old",1437,"Old","Landmark",.1,.2,"Historical");
        var store=new Store(state with {AdviceMapPins=[old]});
        var trip=new ProgressionItinerary([
            new("one",1,"Inspect the clue.",[],true,["clue"],[],"",[]),
            new("two",2,"Return to the contact.",[new(321,"TurnIn")],false,["missing"],["one"],"After inspection",[])]);
        var response=new JsonObject{
            ["text"]="Continue.",["nextSteps"]=trip.Text,["questAdvice"]="Keep the clue.",
            ["gearAdvice"]="",["professionAdvice"]="",["replaceMapPins"]=false,
            ["itinerary"]=JsonSerializer.SerializeToNode(trip.Actions,Protocol.Json),
            ["sources"]=JsonNode.Parse("""[{"title":"Source","url":"https://example.com/fixture"}]"""),
            ["mapPins"]=JsonNode.Parse("""
                [{"key":"clue","mapId":1437,"x":0.4,"y":0.3,"name":"Clue","category":"Landmark","nextStep":true,"sourceUrl":"https://example.com/fixture"},
                 {"key":"missing","mapId":1437,"x":50,"y":30,"name":"Return","category":"Quest","nextStep":true,"sourceUrl":"https://example.com/fixture"}]
                """)};
        var rpc=new ChatGptAdvisorTests.FakeRpc{Response=response.ToJsonString(),WebSearch=true};
        var clock=new ResearchFixture.Clock(1001);
        var engine=new ObservationEngine(store,new ChatGptAdvisor(rpc,"fixture","fixture",clock:clock),clock);
        var result=await engine.AskAsync(state.CharacterId,"Review",null,false,default);
        Assert.True(result.Applied);
        Assert.Equal("1. Inspect the clue.",store.State.Advice.NextSteps);
        Assert.Contains(old,store.State.AdviceMapPins);
        Assert.Single(store.State.Research);
        Assert.Equal("clue",store.State.Research.Single().Location.ItineraryKey);
        Assert.Equal("one",Assert.Single(store.State.Advice.Itinerary!.Actions).Id);
        Assert.Equal("Return to the contact. After inspection",Assert.Single(store.State.Advice.Itinerary.DeferredTravel!));
        Assert.Equal("Inspect the clue.",Assert.Single(NextStepChecklist.Current(store.State,1001)).Text);
        Assert.Null(store.State.NavigationRefresh);
        Assert.Single(rpc.Calls,c=>c.Method=="turn/start");
    }

    [Fact]
    public async Task EmptySearchRetainsDirectionsAndRecordsNavigationWithoutRepair()
    {
        var state=ContextMerger.Apply(null,ContextTests.FutureClient()) with
            {Advice=new(NextSteps:"1. Go to the service.",Navigation:"Previous directions")};
        var store=new Store(state);
        var rpc=new ChatGptAdvisorTests.FakeRpc{WebSearch=true,Response="""
            {"text":"No verified position.","navigationAdvice":"","sources":[{"title":"Area","url":"https://example.com/area"}],
             "navigationNetwork":{"nodes":[],"edges":[],"stops":[],"opportunities":[],"nonTravelAdviceSteps":[],"reservedCopper":0,"maximumDetourSeconds":0}}
            """};
        var clock=new ResearchFixture.Clock(1001);
        var traffic=new List<LlmCommunication>();
        var engine=new ObservationEngine(store,new ChatGptAdvisor(rpc,"fixture","fixture",reportCommunication:traffic.Add,clock:clock),clock);
        var result=await engine.AskAsync(state.CharacterId,NavigationRequests.Question,null,false,default);
        Assert.Equal("Previous directions",store.State.Advice.Navigation);
        Assert.Null(store.State.NavigationNetwork);
        Assert.Equal("No verified position.",result.Text);
        Assert.Single(rpc.Calls,c=>c.Method=="turn/start");
        Assert.Single(traffic,c=>c.Stage=="Navigation measurement");
        Assert.True(JsonNode.Parse(Assert.Single(traffic,c=>c.Stage=="Request outcome").Detail)!["noRouteEvidence"]!.GetValue<bool>());
    }

    [Fact]
    public void MissingCitationDropsOnlyTheAffectedStage()
    {
        var supported=new JourneyHorizonStage("Next","Included",[1],"","Ready",["https://example.com/1"]);
        var review=new JourneyReview("Primary",[],"Continue","Rest"){Horizon=[supported,supported with{SourceUrls=["https://example.com/2"]}]};
        var answer=new Recommendation("Plan",[new("Valid","https://example.com/1")],"fake",
            Advice:new(NextSteps:"1. Continue.",JourneyReview:review));
        var state=ContextMerger.Apply(null,ContextTests.Update());
        var fixedReply=ReplyEvidence.Reconcile(state,answer,null,1001,(_,_)=>{});
        JourneyPlanning.Validate(state,fixedReply);
        Assert.Same(supported,Assert.Single(fixedReply.Advice!.JourneyReview!.Horizon));
        Assert.Equal(2,review.Horizon.Count);
    }

    [Fact]
    public void BoundedChatRetainsLatestExchangeAndLocalHistory()
    {
        var latest=new ConversationTurn("Follow up","Answer",Purpose:RequestPurpose.Chat);
        var state=new CharacterState{Conversation=[new("Old",new string('a',7000),Purpose:RequestPurpose.Chat),latest]};
        Assert.Equal(latest,Assert.Single(ConversationHistory.ManualProviderContext(state)));
        Assert.Equal(2,state.Conversation.Count);
        Assert.True(ChatGptAdvisor.RefreshThread(136162,475000));
        Assert.False(ChatGptAdvisor.RefreshThread(68391,475000));
        Assert.False(ChatGptAdvisor.RefreshThread(136162,0));
    }

    [Fact]
    public void ChatListsCompactItemsAndPreservesExactEvidence()
    {
        var state=ContextMerger.Apply(null,ContextTests.Update());
        state.Sections["inventory"]=new("available",1000,new(){["items"]=new JsonArray(
            new JsonObject{["itemId"]=11,["name"]="Fixture",["link"]="item:11:variant",["stackCount"]=4})});
        var tools=new GameDataToolSession(new(GameDataSnapshot.CharacterRecords(state,1000),SqliteKnowledgeStore.ClientKey(state),1000),compactItems:true);
        JsonNode Query(string field,string value)
        {
            var output=tools.Invoke("game_data_query",new(){["dataset"]="observations",[field]=value});
            return JsonNode.Parse(output["contentItems"]![0]!["text"]!.GetValue<string>())!["records"]![0]!;
        }
        var summary=Query("text","item:11:variant");
        Assert.True(summary["data"]!["detailsById"]!.GetValue<bool>());
        Assert.Null(summary["data"]!["value"]!["link"]);
        var exact=Query("id",summary["id"]!.ToString());
        Assert.Equal("item:11:variant",exact["data"]!["value"]!["link"]!.ToString());
        Assert.True(JsonNode.DeepEquals(summary["provenance"],exact["provenance"]));
    }

    [Theory]
    [InlineData("same",true)]
    [InlineData("known",true)]
    [InlineData("new",false)]
    [InlineData("changed",false)]
    [InlineData("stale",false)]
    [InlineData("quest",false)]
    public void EquipmentOnlyStaysLocalWithPositiveProof(string mode,bool local)
    {
        var state=ContextMerger.Apply(null,ContextTests.Update());
        JsonObject Item(int id)=>new(){["slot"]=5,["itemId"]=id,["link"]="item:"+id};
        ObservedSection Equipment(int id,long at)=>new("available",at,new(){["slots"]=new JsonArray(Item(id))});
        ObservedSection Sets(int id,long at)=>new("partial",at,new(){["sets"]=new JsonArray(new JsonObject{
            ["id"]=0,["isEquipped"]=at>1000,["slots"]=new JsonArray(Item(id))})});
        state.Sections["equipment"]=Equipment(1,1000);
        state.Sections["equipmentSets"]=Sets(mode=="changed"?9:2,1000);
        state=state with{AssessedSections=new(state.Sections),AssessedAt=1000,Advice=new(NextSteps:"1. Continue."),
            PendingEvents=[new(state.SessionId,new(1,"equipment_changed","5",1001),1001),
                new(state.SessionId,new(2,"equipment_changed","5",1002),1002)]};
        state.Sections["equipment"]=Equipment(mode=="same"?1:mode=="new"?3:2,1002);
        state.Sections["equipmentSets"]=Sets(2,mode=="stale"?1001:1002);
        if(mode=="quest")state.PendingEvents.Add(new(state.SessionId,new(3,"quest_accepted","11",1003),1003));
        Assert.False(PriorityScheduling.Ready(state,1008));
        Assert.Equal(local,ChecklistPlanning.LocalProgress(state));
        Assert.Equal(!local,PriorityScheduling.Ready(state,1020));
        Assert.True(state.PendingEvents.Count>=2);
    }
}
