using System.Text.Json;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class JourneyAcceptanceTests
{
    private const string Source="https://example.com/journey";
    internal static CharacterState State()
    {
        var state=ContextMerger.Apply(null,ContextTests.Update());
        state.Sections["zone"]=new("available",1000,new(){["mapId"]=1431});
        state.Sections["quests"]=new("available",1000,System.Text.Json.Nodes.JsonNode.Parse("""
            {"active":[{"id":42,"title":"Fixture delivery","complete":false}]}
            """)!.AsObject());
        var actions=new List<ItineraryAction>
        {
            new("prepare",1,"Prepare at the marked stop.",[],true,["preparation"],[],"",[]),
            new("objective",2,"Complete the marked objectives.",[new(42,"Objective")],false,["work"],["prepare"],"After preparation",
                [new("Fish if you see a suitable pool while waiting at the dock.","Only during a safe wait; board when transport arrives.",356)]),
            new("return",3,"Return after every requirement is complete.",[new(42,"TurnIn")],false,["return"],["objective"],"After all objectives",[])
        };
        var itinerary=new ProgressionItinerary(actions);
        state=state with{AssessedAt=1000,Advice=new(NextSteps:itinerary.Text,Itinerary:itinerary),
            AdviceMapPins=[Pin("p","preparation",1431,.739389,.446821),Pin("w","work",1433,.168,.463,42),Pin("r","return",1431,.776,.444,42,"TurnIn")]};
        return ResearchFixture.Ground(state);
    }
    private static MapPoi Pin(string id,string key,int map,double x,double y,int quest=0,string phase="Objective")=>
        new(id,map,"Name deliberately absent from prose: "+id,"Landmark",x,y,"Fixture",Source,
            QuestId:quest==0?null:quest,QuestPhase:phase,NextStep:true){ItineraryKey=key};

    [Fact]
    public void OneItineraryBindsAdviceChecklistAndMapsWithoutMatchingDestinationNames()
    {
        var state=State();var itinerary=ProgressionItineraries.For(state);
        Assert.Equal(state.Advice.NextSteps,itinerary.Text);
        Assert.Equal(new[]{"prepare","objective","return"},itinerary.Actions.Select(action=>action.Id));
        Assert.Equal(new[]{1,2,3},NextStepChecklist.Current(state,1001).Select(check=>check.Number));
        Assert.Equal(new[]{"p","w","r"},MainAdvice.StepNumbers(state).OrderBy(pair=>pair.Value).Select(pair=>pair.Key));
        var destinations=LocalNavigationPlanner.Destinations(state,1001);
        Assert.Equal(new[]{1,2,3},destinations.Select(destination=>destination.AdviceStep));
        Assert.Equal("TurnIn",destinations[2].Phase);
        Assert.Equal(NavigationMapScope.CrossMap,NavigationScope.For(state,1001));
        Assert.Single(itinerary.Actions[1].Opportunities);
        Assert.Single(NextStepChecklist.Current(state,1001)[1].Requirements);
        Assert.Empty(state.History);Assert.Empty(state.AutomaticAttempts);
    }

    [Fact]
    public void RewordingAndRestartPreserveOnlyTheSameStructuredJourneyConfirmations()
    {
        var state=State();var originalKey=MainAdvice.DestinationKey(state);
        state=NextStepChecklist.Set(state,NextStepChecklist.Current(state,1001)[0].Key,true,1001);
        var rewritten=state.Advice.Itinerary! with{Actions=state.Advice.Itinerary.Actions.Select(action=>action with{Text="Reworded: "+action.Text}).ToList()};
        state=state with{Advice=state.Advice with{Itinerary=rewritten,NextSteps=rewritten.Text}};
        state=JsonSerializer.Deserialize<CharacterState>(JsonSerializer.Serialize(state,Protocol.Json),Protocol.Json)!;
        Assert.Equal("Manual",NextStepChecklist.Current(state,1002)[0].CompletionSource);
        Assert.StartsWith("Reworded",NextStepChecklist.Current(state,1002)[0].Text);
        Assert.Equal(originalKey,MainAdvice.DestinationKey(state));
        var changed=rewritten with{Actions=rewritten.Actions.Select(action=>action.Number==1?action with{DestinationKeys=["another"]}:action).ToList()};
        state=state with{Advice=state.Advice with{Itinerary=changed,NextSteps=changed.Text}};
        Assert.Null(NextStepChecklist.Current(state,1003)[0].CompletedAt);
    }

    [Fact]
    public void QuestPhasesAdvanceLocallyAndAnOptionalActivityNeverBlocksOrCompletesTheJourney()
    {
        var state=State();
        state=NextStepChecklist.Set(state,NextStepChecklist.Current(state,1001)[0].Key,true,1001);
        state.Sections["quests"]=new("available",1002,System.Text.Json.Nodes.JsonNode.Parse("""
            {"active":[{"id":42,"title":"Fixture delivery","complete":true}]}
            """)!.AsObject());
        var checks=NextStepChecklist.Current(state,1002);
        Assert.Equal("Observed",checks[1].CompletionSource);Assert.Null(checks[2].CompletedAt);
        Assert.Equal("return",Assert.Single(ProgressionItineraries.For(state).Actions,action=>action.Number==3).Id);
        Assert.Equal("TurnIn",Assert.Single(LocalNavigationPlanner.Destinations(state,1002)).Phase);
        var other=state with{CharacterId="Player-other",NextStepChecks=[]};
        Assert.NotEqual(checks[0].Key,NextStepChecklist.Current(other,1002)[0].Key);
        Assert.Empty(state.History);
    }

    [Fact]
    public void ExpiredEvidenceAndDisabledRoutingLeaveIntentReadableWithoutInventingDestinations()
    {
        var state=State();var intent=state.Advice.NextSteps;
        Assert.Empty(LocalNavigationPlanner.Destinations(state,1000+7*86400));
        Assert.Equal(NavigationMapScope.Unknown,NavigationScope.For(state,1000+7*86400));
        using var display=new NavigationDisplay(useLocal:true);
        var hidden=display.Update(state with{NavigationOptions=new(Enabled:false)},new(null,null,null,null,1001,[],""),1001);
        Assert.Empty(hidden.Progression.Paths);Assert.False(hidden.CanDrawProgression);
        Assert.Equal(intent,ProgressionItineraries.For(state).Text);
        Assert.Empty(state.AutomaticAttempts);
    }
}
