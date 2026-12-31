using System.Text.Json;
using System.Text.Json.Nodes;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class JourneyReplayTests
{
    private sealed class Clock:TimeProvider
    {internal long Seconds=1001;public override DateTimeOffset GetUtcNow()=>DateTimeOffset.FromUnixTimeSeconds(Seconds);}
    private sealed class Provider:IAdvisor
    {
        internal int Calls;
        public Task<Recommendation> RecommendAsync(CharacterState state,ContextUpdate update,CancellationToken token)
        {
            Calls++;
            return Task.FromResult(update.Purpose==RequestPurpose.Chat
                ?new Recommendation("A separate conversation.",[],"fake")
                :new Recommendation("Journey assessed.",[new("Journey fixture","https://example.com/journey")],"fake",true,true,Advice:state.Advice,MapPins:state.AdviceMapPins));
        }
    }
    [Fact]
    public async Task PreparationObjectivesChatChangedWishesLogoutLoginAndRestartKeepOneJourneyAndEventOwnership()
    {
        var directory=Path.Combine(Path.GetTempPath(),"journey-replay-"+Guid.NewGuid().ToString("N"));
        try
        {
            var clock=new Clock();var provider=new Provider();var store=new SqliteCharacterStore(directory);var initial=JourneyAcceptanceTests.State();
            await store.SaveAsync(initial,default);var engine=new ObservationEngine(store,provider,clock);
            var assessment=await engine.AskAsync(initial.CharacterId,"Assess this journey.",null,false,default);
            Assert.Equal(JsonSerializer.Serialize(initial.Advice.Itinerary,Protocol.Json),JsonSerializer.Serialize(assessment.Advice!.Itinerary,Protocol.Json));
            var state=(await engine.ReadAsync(initial.CharacterId,default))!;
            var first=NextStepChecklist.Current(state,clock.Seconds)[0];await engine.SetNextStepCompleteAsync(state.CharacterId,first.Key,true,default);
            clock.Seconds=1003;
            var sections=new Dictionary<string,ObservedSection>(state.Sections){["quests"]=new("available",1003,JsonNode.Parse("""{"active":[{"id":42,"title":"Fixture delivery","complete":true}]}""")!.AsObject())};
            var events=new List<GameplayEvent>{new(1,"quest_objectives_completed","42",1003)};
            state=await engine.ImportAsync(new(2,state.CharacterId,state.SessionId,"objective",1003,sections,events,null,false),default);
            Assert.Equal(1,provider.Calls);Assert.Equal("Observed",NextStepChecklist.Current(state,1003)[1].CompletionSource);
            var pending=JsonSerializer.Serialize(state.PendingEvents,Protocol.Json);var advice=JsonSerializer.Serialize(state.Advice,Protocol.Json);
            await engine.AskAsync(state.CharacterId,"Explain my class.",null,false,default,chat:true);
            state=(await engine.ReadAsync(state.CharacterId,default))!;
            Assert.Equal(advice,JsonSerializer.Serialize(state.Advice,Protocol.Json));Assert.Equal(pending,JsonSerializer.Serialize(state.PendingEvents,Protocol.Json));
            const string goal="Explore slowly while still doing useful preparation.";
            state=await engine.SaveMemoryReviewAsync(state.CharacterId,PlayerMemory.Fingerprint(state),new("remember","goal","Journey goal",goal,goal,"",[]),default);
            Assert.Equal(advice,JsonSerializer.Serialize(state.Advice,Protocol.Json));Assert.Equal(pending,JsonSerializer.Serialize(state.PendingEvents,Protocol.Json));
            clock.Seconds=1020;events.Add(new(2,"session_ended","logout_or_reload",1020));
            state=await engine.ImportAsync(new(2,state.CharacterId,state.SessionId,"logout",1020,sections,events,null,false),default);
            Assert.True(PriorityScheduling.IsUnloadedSnapshot(state));Assert.Equal(2,provider.Calls);
            await engine.AskAsync(state.CharacterId,"Assess the saved journey.",null,false,default);
            var restarted=new ObservationEngine(new SqliteCharacterStore(directory),provider,clock);
            state=(await restarted.ReadAsync(state.CharacterId,default))!;Assert.Empty(state.PendingEvents);
            Assert.Equal("Manual",NextStepChecklist.Current(state,1020)[0].CompletionSource);Assert.Equal("TurnIn",Assert.Single(LocalNavigationPlanner.Destinations(state,1020)).Phase);
            clock.Seconds=1022;events.Add(new(3,"session_loaded","login",1022));
            state=await restarted.ImportAsync(new(2,state.CharacterId,state.SessionId,"login",1022,sections,events,null,false),default);
            state=await restarted.PrepareAutomaticRefreshAsync(state.CharacterId,default);
            Assert.False(PriorityScheduling.IsUnloadedSnapshot(state));Assert.Null(state.PendingAutomaticRefresh);Assert.Null(state.NavigationRefresh);Assert.Equal(3,provider.Calls);
            Assert.Equal(goal,Assert.Single(PlayerMemory.Current(state,1022)).Text);
        }
        finally{if(Directory.Exists(directory))Directory.Delete(directory,true);}
    }

    [Fact]
    public void ItinerarySchemaConstrainsActionAndPrerequisiteIds()
    {
        var fields = AdviceFormat.Schema()["properties"]!["itinerary"]!["items"]!["properties"]!;
        var pattern = fields["id"]!["pattern"]!.GetValue<string>();
        Assert.Equal(pattern, fields["dependsOn"]!["items"]!["pattern"]!.GetValue<string>());
        Assert.Matches(pattern, "prepare:next-step");
        Assert.DoesNotMatch(pattern, " prepare:next-step");
    }

    [Fact]
    public void StructuredContractsRejectContradictionsAndNavigationOnlyUpdatesPreserveIntent()
    {
        var state=JourneyAcceptanceTests.State();var actions=state.Advice.Itinerary!.Actions;
        Assert.Throws<ProtocolException>(()=>ProgressionItineraries.Read(JsonSerializer.SerializeToNode(actions,Protocol.Json),"1. Different text."));
        var cycle=actions.Select(action=>action.Number==1?action with{DependsOn=["return"]}:action).ToList();
        Assert.Throws<ProtocolException>(()=>ProgressionItineraries.Read(JsonSerializer.SerializeToNode(cycle,Protocol.Json),state.Advice.NextSteps));
        Assert.Null(ProgressionItineraries.Read(new JsonArray(),""));
        Assert.Same(state.Advice.Itinerary,state.Advice.Merge(new(Navigation:"Updated directions.")).Itinerary);
        Assert.Null(state.Advice.Merge(new(NextSteps:state.Advice.NextSteps)).Itinerary);
        var local=actions.Select(action=>action with{RequiresDestination=false,DestinationKeys=[]}).ToList();
        state=state with{Advice=state.Advice with{Itinerary=new(local)},AdviceMapPins=[]};
        Assert.Empty(LocalNavigationPlanner.Destinations(state,1001));Assert.False(LocalNavigationPlanner.NeedsFactResearch(state,1001));
    }
}
