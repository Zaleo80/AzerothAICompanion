using System.Text.Json;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class NavigationScopeTests
{
    private static CharacterState State(int target = 1432)
    {
        var state = ContextMerger.Apply(null, ContextTests.FutureClient()) with
        {
            Advice = new(NextSteps: "1. Visit **Destination**."), AssessedAt = 900,
            AdviceMapPins = [new("goal",target,"Destination","Landmark",.4,.5,"Fixture","https://example.com/destination",NextStep:true)]
        };
        state.Sections["zone"] = new("available", 1000, new() { ["mapId"] = 1432 });
        return ResearchFixture.Ground(state with { AssessedSections = new(state.Sections), NavigationRefresh = new(MainAdvice.DestinationKey(state),1000) });
    }
    private sealed class Store(CharacterState state) : ICharacterStore
    {
        public CharacterState State = state;
        public Task<CharacterState?> LoadAsync(string id,CancellationToken token) => Task.FromResult<CharacterState?>(State);
        public Task SaveAsync(CharacterState next,CancellationToken token) { State=next;return Task.CompletedTask; }
    }
    private sealed class Advisor : IAdvisor
    {
        public int Calls;
        public Recommendation Reply = new("Updated advice.",[],"fake");
        public Task<Recommendation> RecommendAsync(CharacterState state,ContextUpdate update,CancellationToken token)
        { Calls++;return Task.FromResult(Reply); }
    }
    private sealed class Clock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.FromUnixTimeSeconds(1000);
    }

    [Fact]
    public void OnlyGroundedCrossMapStepsAuthorizeAutomaticResearch()
    {
        Assert.Equal(NavigationMapScope.SameMap,NavigationScope.For(State(),1000));
        Assert.Null(AutomaticRefresh.Required(State(),1000));
        Assert.Equal(NavigationMapScope.CrossMap,NavigationScope.For(State(1455),1000));
        Assert.Equal(NavigationRequests.Question,AutomaticRefresh.Required(State(1455),1000)!.Question);
        var unknown=State() with {AdviceMapPins=[],Research=[]};
        Assert.Equal(NavigationMapScope.Unknown,NavigationScope.For(unknown,1000));
        Assert.Null(AutomaticRefresh.Required(unknown,1000));
        var mixed=State() with {Advice=new(NextSteps:"1. Visit Destination.\n2. Visit Onward."),
            AdviceMapPins=[.. State().AdviceMapPins,new("onward",1455,"Onward","Landmark",.2,.3,"Fixture","https://example.com/onward",NextStep:true)]};
        Assert.Equal(NavigationMapScope.CrossMap,NavigationScope.For(ResearchFixture.Ground(mixed),1000));
        var ambiguous=State() with {AdviceMapPins=[.. State().AdviceMapPins,State(1455).AdviceMapPins[0] with {Id="alternative"}]};
        Assert.Equal(NavigationMapScope.Unknown,NavigationScope.For(ResearchFixture.Ground(ambiguous),1000));
    }

    [Fact]
    public async Task LocalNavigationMakesNoProviderCallAndRetiresItsTicketWithoutErasingData()
    {
        var store=new Store(State() with {Advice=State().Advice with {Navigation="Previous journey."}});
        var advisor=new Advisor();var engine=new ObservationEngine(store,advisor,new Clock());
        var before=JsonSerializer.Serialize(store.State,Protocol.Json);
        await Assert.ThrowsAsync<ProviderRejectedException>(()=>engine.AskAsync(store.State.CharacterId,NavigationRequests.Question,null,false,default));
        Assert.Equal(0,advisor.Calls);Assert.Equal(before,JsonSerializer.Serialize(store.State,Protocol.Json));
        var prepared=await engine.PrepareAutomaticRefreshAsync(store.State.CharacterId,default);
        Assert.Null(prepared.NavigationRefresh);Assert.Null(prepared.PendingAutomaticRefresh);
        Assert.Equal("Previous journey.",prepared.Advice.Navigation);Assert.Single(prepared.AdviceMapPins);
        prepared=prepared with {Telemetry=new("available",1001,new(){["mapId"]=1455,["x"]=.2,["y"]=.3})};
        Assert.Null(AutomaticRefresh.Required(prepared,1001));
    }

    [Fact]
    public void MajorEventsStillRequestAdviceForLocalStepsAndCoordinatesNeverChangeTheScope()
    {
        var state=State() with {PendingEvents=[new("session",new(1,"quest_turned_in","123",1000),1000)]};
        Assert.Equal(AutomaticRefresh.AssessmentQuestion,AutomaticRefresh.Required(state,1000)!.Question);
        var moved=State() with {Telemetry=new("available",1001,new(){["mapId"]=1432,["x"]=.99,["y"]=.99})};
        Assert.Equal(NavigationMapScope.SameMap,NavigationScope.For(moved,1001));
        Assert.Null(AutomaticRefresh.Required(moved,1001));
        var plan=NavigationScope.LocalPresentation();Assert.True(plan.LocalOnly);Assert.True(plan.Complete);
        Assert.False(plan.NeedsResearch);Assert.False(plan.Retained);Assert.Empty(plan.Paths);Assert.Null(plan.NextStop);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ChangedLocalOrUnresolvedAdviceCannotCreateATicketForMovementToWake(bool grounded)
    {
        var store=new Store(State() with {NavigationRefresh=null});
        var advisor=new Advisor {Reply=new("Changed local plan.",[],"fake",Advice:new(NextSteps:"1. Visit Another destination."),
            MapPins:grounded ? [new("another",1432,"Another destination","Landmark",.6,.5,"Fixture","https://example.com/another",NextStep:true)] : [])};
        var engine=new ObservationEngine(store,advisor,new Clock());
        await engine.AskAsync(store.State.CharacterId,"Update advice",null,false,default);
        Assert.Null(store.State.NavigationRefresh);Assert.Null((await engine.PrepareAutomaticRefreshAsync(store.State.CharacterId,default)).PendingAutomaticRefresh);
        Assert.Equal(1,advisor.Calls);
        store.State=store.State with {Telemetry=new("available",1001,new(){["mapId"]=1455,["x"]=.2,["y"]=.3})};
        Assert.Null(AutomaticRefresh.Required(store.State,1001));
    }
}
