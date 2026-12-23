using System.Text.Json;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class LocalRouteRetentionTests
{
    private static readonly PlayerMapSnapshot Position=new(1431,"Duskwood",new(.739389,.446821),null,1000,[],"");
    private static CharacterState State()
    {
        var state=ContextMerger.Apply(null,ContextTests.Update()) with{AssessedAt=900,Advice=new(NextSteps:"1. Visit Fixture destination.")};
        state.Sections["character"].Data!["moneyCopper"]=10000;
        return state with{AssessedSections=new(state.Sections)};
    }
    private static NavigationPresentation Route(string name)
    {
        const string url="https://example.com/fixture";
        var from=new NavigationNode("start","Origin",1431,.739389,.446821,url);
        var to=new NavigationNode("end","Fixture destination",1431,.776,.444,url);
        var edge=new NavigationEdge("walk",from.Id,to.Id,"Walk",30,0,"Any",[],[from.Position,to.Position],url,"Fixture",GeometryKind:"Access");
        var route=new NavigationRoute([new(edge,from,to,1)],30,0,1,1,name);
        return new(route,LocalNavigationPlanner.GroundPaths(route,"character-1"),name,[],Complete:true,LocalDirections:true);
    }
    private static async Task<NavigationPresentation> WaitFor(LocalNavigationSession session,CharacterState state,string status,long now)
    {
        var deadline=DateTime.UtcNow.AddSeconds(5);NavigationPresentation shown;
        do{shown=session.Update(state,Position with{ObservedAt=now},now);if(shown.Route.Status==status)return shown;await Task.Delay(10);}
        while(DateTime.UtcNow<deadline);
        Assert.Equal(status,shown.Route.Status);return shown;
    }

    [Theory]
    [InlineData("advice")]
    [InlineData("loot")]
    [InlineData("unchanged-assessment")]
    public async Task PublishedPathNeverBlinksWhileAReplacementIsPending(string change)
    {
        var state=State();var started=new TaskCompletionSource();using var release=new ManualResetEventSlim();var calls=0;
        using var session=new LocalNavigationSession((_,_,_,token)=>
        {
            if(Interlocked.Increment(ref calls)==1)return Route("Original");
            started.TrySetResult();release.Wait(token);return Route("Replacement");
        });
        var original=await WaitFor(session,state,"Original",1000);Assert.Contains(original.Paths,pin=>pin.Geometry=="Path");
        state=change switch
        {
            "advice"=>state with{UncertainBatchId="active",UncertainWorkKind=AdviceWorkKind.Advice},
            "unchanged-assessment"=>state with{AssessedAt=1001},
            _=>state with{Sections=new(state.Sections){["character"]=new("available",1001,new(){["level"]=14,["moneyCopper"]=10001})}}
        };
        var before=JsonSerializer.Serialize(state,Protocol.Json);
        var pending=session.Update(state,Position with{ObservedAt=1001},1001);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Contains(pending.Paths,pin=>pin.Geometry=="Path");Assert.True(pending.Retained);Assert.False(pending.DirectionsCurrent);
        Assert.Null(pending.CompletionKey);Assert.Null(pending.NextStop);Assert.Null(pending.Hearthstone);
        release.Set();var replaced=await WaitFor(session,state,"Replacement",1002);
        Assert.Contains(replaced.Paths,pin=>pin.Geometry=="Path");Assert.Equal(change=="advice",replaced.Retained);
        Assert.Equal(before,JsonSerializer.Serialize(state,Protocol.Json));Assert.Empty(state.AutomaticAttempts);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EmptyOrFailedReplacementCannotEraseThePublishedPath(bool fail)
    {
        var state=State();var finished=new TaskCompletionSource();var calls=0;
        using var session=new LocalNavigationSession((_,_,_,_)=>
        {
            if(Interlocked.Increment(ref calls)==1)return Route("Original");
            finished.TrySetResult();
            if(fail)throw new IOException("Fixture local failure");
            return new(NavigationRoute.Empty("Waiting for assessment"),[],"",[],LocalDirections:true);
        });
        await WaitFor(session,state,"Original",1000);
        state=state with{UncertainBatchId="active",UncertainWorkKind=AdviceWorkKind.Advice};
        session.Update(state,Position with{ObservedAt=1001},1001);await finished.Task.WaitAsync(TimeSpan.FromSeconds(5));
        for(var i=0;i<5;i++)
        {
            var shown=session.Update(state,Position with{ObservedAt=1002},1002);
            Assert.Contains(shown.Paths,pin=>pin.Geometry=="Path");Assert.True(shown.Retained);Assert.False(shown.Complete);
            await Task.Delay(10);
        }
        Assert.Equal(2,calls);
    }

    [Fact]
    public async Task DeathSuspendsProgressUntilFreshResurrectionThenRestoresNextStepLocally()
    {
        var state=State();
        const string url="https://example.com/fixture";
        state=state with{NavigationNetwork=new(LocalTerrain.Client,900,3000,[new("goal","Fixture destination",1431,.776,.444,url)],[],
            [new(1,"goal")],[new("Fixture",url)],AdviceFingerprint:NavigationNetworks.Fingerprint(state.Advice.NextSteps))};
        using var display=new NavigationDisplay(useLocal:true);
        var before=JsonSerializer.Serialize(state,Protocol.Json);
        var dead=new VisualLocationPacket(VisualLocationPacket.HashCharacter(state.CharacterId),1431,.739389,.446821,
            null,1001,1,Dead:true,Corpse:new(1431,new(.776,.444)));
        async Task<NavigationPresentation> Path(long now,VisualLocationPacket? visual)
        {
            var deadline=DateTime.UtcNow.AddSeconds(15);
            NavigationPresentation plan;
            do
            {
                plan=display.Update(state,Position with {ObservedAt=now},now,visual:visual).Active;
                if(plan.Paths.Count>0)return plan;
                await Task.Delay(20);
            }while(DateTime.UtcNow<deadline);
            Assert.Fail(plan.Route.Status);
            return plan;
        }
        var initial=await Path(1000,null);
        var recovery=await Path(1001,dead);
        Assert.True(recovery.LocalOnly);
        Assert.False(recovery.NeedsResearch);
        Assert.Null(recovery.CompletionKey);
        Assert.Null(recovery.NextStop);
        Assert.Equal("corpse",Assert.Single(recovery.Route.Legs).To.Id);
        Assert.All(recovery.Paths,p=>Assert.Equal("corpse:walk",p.RouteEdgeId));
        Assert.Empty(display.Update(state,Position,1002,visual:dead with {Corpse=null}).Active.Paths);
        Assert.Empty(display.Update(state,Position,1005,visual:dead).Active.Paths);
        Assert.True(display.Update(state,Position,1005,visual:dead with {CharacterHash=0,Dead=false,Corpse=null,ObservedAt=1005}).Active.LocalOnly);
        Assert.True(display.Update(state,Position,1005).Active.LocalOnly);
        var restored=await Path(1006,dead with {ObservedAt=1006,Dead=false,Corpse=null});
        Assert.Equal(initial.Text,restored.Text);
        Assert.DoesNotContain(restored.Paths,p=>p.RouteEdgeId=="corpse:walk");
        Assert.Equal(before,JsonSerializer.Serialize(state,Protocol.Json));
    }

    [Fact]
    public async Task RealNativeDisplayKeepsItsWarmRouteWhenAdviceStartsWithoutNeedingManualRefresh()
    {
        var state=State();const string url="https://example.com/fixture";
        state=state with{NavigationNetwork=new(LocalTerrain.Client,900,3000,[new("goal","Fixture destination",1431,.776,.444,url)],[],
            [new(1,"goal")],[new("Fixture",url)],AdviceFingerprint:NavigationNetworks.Fingerprint(state.Advice.NextSteps))};
        using var display=new NavigationDisplay(useLocal:true);var deadline=DateTime.UtcNow.AddSeconds(10);
        var shown=display.Update(state,Position,1000).Progression;
        while(!shown.Paths.Any(pin=>pin.Geometry=="Path")&&DateTime.UtcNow<deadline)
        {await Task.Delay(10);shown=display.Update(state,Position,1000).Progression;}
        Assert.Contains(shown.Paths,pin=>pin.Geometry=="Path");
        state=state with{UncertainBatchId="active",UncertainWorkKind=AdviceWorkKind.Advice};
        for(var i=0;i<8;i++)
        {
            shown=display.Update(state,Position with{ObservedAt=1001},1001).Progression;
            Assert.Contains(shown.Paths,pin=>pin.Geometry=="Path");Assert.True(shown.Retained);
            await Task.Delay(10);
        }
        Assert.Empty(state.AutomaticAttempts);Assert.Empty(state.NextStepChecks);
    }
}
