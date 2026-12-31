using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class LocalNavigationLifecycleTests
{
    private static readonly PlayerMapSnapshot Position = new(1431,"Duskwood",new(.739389,.446821),null,1000,[],"");
    private static NavigationPresentation Plan(string status,bool retained=false)=>new(NavigationRoute.Empty(status),
        [new("goal",1431,"Fixture destination","Route",.776,.444,"Fixture","https://example.com/fixture")],
        "",[],Retained:retained,LocalDirections:true);
    private static async Task<NavigationPresentation> Published(LocalNavigationSession session,CharacterState state,
        PlayerMapSnapshot snapshot,long now,string status)
    {
        var deadline=DateTime.UtcNow.AddSeconds(5);
        NavigationPresentation shown;
        do { shown=session.Update(state,snapshot,now);if(shown.Route.Status==status)return shown;await Task.Delay(10); }
        while(DateTime.UtcNow<deadline);
        Assert.Equal(status,shown.Route.Status);return shown;
    }

    [Theory]
    [InlineData("advice")]
    [InlineData("checklist")]
    [InlineData("assessment")]
    [InlineData("disabled")]
    public async Task OlderSavedCoordinatesCannotFreezeAChangedItinerary(string change)
    {
        var state=ContextMerger.Apply(null,ContextTests.Update()) with{AssessedAt=100,Advice=new(NextSteps:"1. Visit Fixture destination.")};
        if(change=="assessment")state=state with{PendingEvents=[new(state.SessionId,new(1,"equipment_changed","fixture",100),100)]};
        var calls=0;var snapshots=new System.Collections.Concurrent.ConcurrentQueue<PlayerMapSnapshot>();
        using var session=new LocalNavigationSession((captured,snapshot,now,token)=>
        {
            snapshots.Enqueue(snapshot);
            return Plan(Interlocked.Increment(ref calls)==1?"Original":"Replacement",NavigationPlanner.AwaitingAssessment(captured));
        });
        await Published(session,state,Position,1000,"Original");
        var older=Position with{ObservedAt=900};
        Assert.Equal("Original",session.Update(state,older,1004,false).Route.Status);
        Assert.Equal(1,calls); // Coordinate expiry alone neither replans nor reverses the route.
        state=change switch
        {
            "advice"=>state with{AssessedAt=101,Advice=new(NextSteps:"1. Visit Another destination.")},
            "checklist"=>state with{NextStepChecks=[new("fixture",1,"Fixture destination",100,[],true,1004,"Manual")]},
            "assessment"=>state with{PendingEvents=[]},
            _=>state with{NavigationOptions=state.NavigationOptions with{Enabled=false}}
        };
        if(change=="disabled")
        {
            var hidden=session.Update(state,older,1005,false);
            Assert.Empty(hidden.Paths);Assert.Equal("Pathfinding disabled.",hidden.Route.Status);Assert.Equal(1,calls);
            Assert.Empty(session.Update(state,Position with{ObservedAt=1006},1006).Paths);Assert.Equal(1,calls);
            return;
        }
        var replacement=await Published(session,state,older,1005,"Replacement");
        Assert.Equal(2,calls);Assert.Null(snapshots.Last().Position);
        Assert.False(replacement.Retained);
        // Fresh coordinates allow local solving again without recycling the expired visual origin.
        session.Update(state,Position with{ObservedAt=1006},1006);
        var deadline=DateTime.UtcNow.AddSeconds(5);
        while(Volatile.Read(ref calls)<3&&DateTime.UtcNow<deadline)await Task.Delay(10);
        await Published(session,state,Position with{ObservedAt=1006},1006,"Replacement");
        Assert.Equal(3,calls);Assert.NotNull(snapshots.Last().Position);
    }

    [Fact]
    public async Task BlockedFloorReplansOnlyAfterFreshShortMovementAndSettling()
    {
        var state=ContextMerger.Apply(null,ContextTests.Update()) with { AssessedAt=1000, Advice=new(NextSteps:"1. Visit Fixture destination.") };
        var calls=0;
        using var session=new LocalNavigationSession((_,_,_,_)=>Interlocked.Increment(ref calls)==1
            ?Plan("Blocked") with {Paths=[],BlockedByOriginFloor=true}:Plan("Recovered"));
        await Published(session,state,Position,1000,"Blocked");
        var moved=Position with { Position=new(.744,.446821),ObservedAt=1005 };
        Assert.Equal("Blocked",session.Update(state,moved,1005).Route.Status);
        Assert.Equal("Blocked",session.Update(state,Position with {ObservedAt=1010},1010).Route.Status);
        Assert.Equal("Blocked",session.Update(state,moved,1011,false).Route.Status);
        Assert.Equal("Blocked",session.Update(state,moved with {ObservedAt=1011},1015,true).Route.Status);
        Assert.Equal(1,calls);
        await Published(session,state,moved with {ObservedAt=1016},1016,"Recovered");
        Assert.Equal(2,calls);
        Assert.Empty(state.AutomaticAttempts);
    }

    [Fact]
    public async Task MovementWhileCalculatingDoesNotDiscardFirstPlotOfNewAdvice()
    {
        var state=ContextMerger.Apply(null,ContextTests.Update()) with { AssessedAt=1000, Advice=new(NextSteps:"1. Visit Fixture destination.") };
        var calls=0;
        using var session=new LocalNavigationSession((_,_,_,_)=>Plan(Interlocked.Increment(ref calls)==1?"First":"Moved"));
        var initial=session.Update(state,Position,1000);
        var moved=Position with { Position=new(.82,.446821),ObservedAt=1011 };
        if(initial.Paths.Count==0) await Published(session,state,moved,1011,"First");
        await Published(session,state,moved,1011,"Moved");
        Assert.Equal(2,calls);
    }

    [Fact]
    public async Task FinishedMovementCalculationIsPublishedEvenWhenOnlyOlderCoordinatesRemain()
    {
        var state=ContextMerger.Apply(null,ContextTests.Update());var calls=0;
        var started=new TaskCompletionSource();var finished=new TaskCompletionSource();
        using var release=new ManualResetEventSlim();
        using var session=new LocalNavigationSession((captured,snapshot,now,token)=>
        {
            if(Interlocked.Increment(ref calls)==1)return Plan("Original");
            started.TrySetResult();release.Wait(token);finished.TrySetResult();return Plan("Moved");
        });
        await Published(session,state,Position,1000,"Original");
        session.Update(state,Position with{Position=new(.82,.446821),ObservedAt=1011},1011);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));release.Set();
        await finished.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await Published(session,state,Position with{ObservedAt=900},1015,"Moved");
        Assert.Equal(2,calls);Assert.Empty(state.NextStepChecks);Assert.Empty(state.AutomaticAttempts);
    }
}
