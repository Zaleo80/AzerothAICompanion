using System.Text.Json;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class ProgressionPinEvidenceTests
{
    private const string Source = "https://example.com/destination";
    private static CharacterState State()
    {
        var state=ContextMerger.Apply(null,ContextTests.Update()) with
        {
            Advice=new(NextSteps:"1. Visit Destination."),
            AdviceMapPins=[new("goal",1433,"Destination","Landmark",.168,.463,"AI research · Fixture",Source,NextStep:true)]
        };
        state.Sections["zone"]=new("available",1000,new(){["mapId"]=1431});
        return state;
    }

    [Theory]
    [InlineData("expired")]
    [InlineData("future")]
    [InlineData("other build")]
    [InlineData("other character")]
    [InlineData("excessive lifetime")]
    [InlineData("missing proof")]
    public void UnsupportedRetainedPinsCannotPlotRouteOrAuthorizeNavigationResearch(string condition)
    {
        var state=ResearchFixture.Ground(State());var reference=state.Research[0];
        state=state with{Research=condition=="missing proof"?[]:[condition switch
        {
            "expired"=>reference with{ExpiresAt=1001},
            "future"=>reference with{ResearchedAt=1003},
            "other build"=>reference with{ClientKey="Forever/1.60.1/99999"},
            "other character"=>reference with{OwnerCharacterId="Player-other"},
            _=>reference with{ExpiresAt=reference.ResearchedAt+7*86400+1}
        }]};
        state=state with{NavigationRefresh=new(MainAdvice.DestinationKey(state),1000)};
        var before=JsonSerializer.Serialize(state,Protocol.Json);
        Assert.Empty(ResearchMapPins.Resolve(state,1002));
        Assert.Empty(LocalNavigationPlanner.Destinations(state,1002));
        Assert.Equal(NavigationMapScope.Unknown,NavigationScope.For(state,1002));
        Assert.Null(AutomaticRefresh.Required(state,1002));
        Assert.Equal(before,JsonSerializer.Serialize(state,Protocol.Json));
        Assert.Single(state.AdviceMapPins); // History remains available without becoming fresh evidence.
    }

    [Fact]
    public void ValidOriginalResearchSurvivesPersistenceButAnUnprovenCoordinateEditCannotOverrideIt()
    {
        var state=ResearchFixture.Ground(State());
        state=JsonSerializer.Deserialize<CharacterState>(JsonSerializer.Serialize(state,Protocol.Json),Protocol.Json)!;
        var original=state.AdviceMapPins[0];
        Assert.Equal(original,Assert.Single(ResearchMapPins.ForPlan(state,1001)));
        Assert.Equal(NavigationMapScope.CrossMap,NavigationScope.For(state,1001));
        state=state with{AdviceMapPins=[original with{X=.9}]};
        Assert.Equal(original,Assert.Single(ResearchMapPins.ForPlan(state,1001)));
        Assert.Empty(ResearchMapPins.ForPlan(state,1000+7*86400));
    }

    [Fact]
    public async Task AppliedAdviceDatesItsOwnCitedResearchAndUnrelatedAdviceCannotRenewIt()
    {
        var store=new Store(State() with{AdviceMapPins=[]});var clock=new Clock();
        var advisor=new Advisor{Reply=new("Done",[new("Fixture",Source)],"fake",WebResearchPerformed:true,
            Advice:State().Advice,MapPins:State().AdviceMapPins)};
        var engine=new ObservationEngine(store,advisor,clock);
        await engine.AskAsync(store.State.CharacterId,"Update advice",null,false,default);
        var proof=Assert.Single(store.State.Research);
        Assert.Equal(1000,proof.ResearchedAt);Assert.Equal(store.State.CharacterId,proof.OwnerCharacterId);
        Assert.Single(ResearchMapPins.ForPlan(store.State,1001));
        clock.Now=2000;advisor.Reply=new("Still useful",[],"fake",Advice:store.State.Advice);
        await engine.AskAsync(store.State.CharacterId,"Update advice",null,false,default);
        Assert.Equal(proof,Assert.Single(store.State.Research));
        Assert.Empty(ResearchMapPins.ForPlan(store.State,proof.ExpiresAt));
    }

    private sealed class Clock:TimeProvider
    {
        public long Now=1000;
        public override DateTimeOffset GetUtcNow()=>DateTimeOffset.FromUnixTimeSeconds(Now);
    }
    private sealed class Store(CharacterState state):ICharacterStore
    {
        public CharacterState State=state;
        public Task<CharacterState?> LoadAsync(string id,CancellationToken token)=>Task.FromResult<CharacterState?>(State);
        public Task SaveAsync(CharacterState next,CancellationToken token){State=next;return Task.CompletedTask;}
    }
    private sealed class Advisor:IAdvisor
    {
        public required Recommendation Reply;
        public Task<Recommendation> RecommendAsync(CharacterState state,ContextUpdate update,CancellationToken token)=>Task.FromResult(Reply);
    }
}
