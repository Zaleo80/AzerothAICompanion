using System.Text.Json;
using System.Windows.Forms;
using AzerothAICompanion.Bridge;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class NavigationArrivalDisplayTests
{
    [Fact]
    public void NativeMapShowsLocalDestinationsWithoutPlottingAPathOrSavingQuestCompletion()
    {
        Exception? failure=null;var directory=Path.Combine(Path.GetTempPath(),"AzerothAICompanion-arrival-"+Guid.NewGuid());
        var thread=new Thread(()=>
        {
            try
            {
                var now=DateTimeOffset.UtcNow.ToUnixTimeSeconds();const string source="https://example.com/fixture-road";
                var start=new NavigationNode("start","Start",1432,.2,.3,source);var end=new NavigationNode("end","Destination",1432,.5,.3,source);
                var state=ContextMerger.Apply(null,ContextTests.Update()) with{Advice=new(NextSteps:"1. Visit Destination."),
                    AdviceMapPins=[new("goal",1432,"Destination","Landmark",.5,.3,"Fixture",source,NextStep:true)],
                    MapObservation=State().MapObservation,Telemetry=new("available",now,new(){["mapId"]=1432,["x"]=.2,["y"]=.3}),
                    NavigationNetwork=new("Forever/1.60.1/71139",now-10,now+1000,[start,end],
                        [new("road","start","end","Walk",100,0,"Any",[],[start.Position,end.Position],source,"Fixture",true,GeometryKind:"Road")],
                        [new(1,"end")],[new("Fixture",source)])};
                state=ResearchFixture.Ground(state,now);
                var before=JsonSerializer.Serialize(state,Protocol.Json);var saves=0;
                var packet=new VisualLocationPacket(VisualLocationPacket.HashCharacter(state.CharacterId),1432,.2,.3,null,now,1);
                using var map=new MapForm(()=>[state],directory,state.CharacterId,_=>packet,
                    saveNavigationOptions:(_,_)=>{saves++;return Task.CompletedTask;}){Opacity=0,ShowInTaskbar=false};
                map.Show();map.PerformLayout();Application.DoEvents();
                Assert.DoesNotContain(map.Canvas.Points,p=>p.Category=="Route" && p.Geometry=="Path");
                Assert.Contains(map.Canvas.Points,p=>p.Id=="goal");Assert.Equal(start.Position,map.Canvas.Player);
                packet=packet with{X=.4998,Sequence=2};map.SelectCharacter(state.CharacterId);Application.DoEvents();
                Assert.Equal(new MapPoint(.4998,.3),map.Canvas.Player);
                Assert.DoesNotContain(map.Canvas.Points,p=>p.Category=="Route" && p.Geometry=="Path");
                Assert.Equal(0,saves);Assert.Equal(before,JsonSerializer.Serialize(state,Protocol.Json));
            }
            catch(Exception error){failure=error;}
        });
        thread.SetApartmentState(ApartmentState.STA);thread.Start();thread.Join();
        try{Assert.Null(failure);}
        finally{Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();if(Directory.Exists(directory))Directory.Delete(directory,true);}
    }

    private static CharacterState State()=>new(){CharacterId="Player-fixture",Advice=new(NextSteps:"1. Turn in the delivery."),
        MapObservation=new("available",1000,new(){["mapId"]=1432,["worldSize"]=new System.Text.Json.Nodes.JsonObject{["width"]=4000,["height"]=3000}})};
    private static NavigationPresentation Plan()=>new(NavigationRoute.Empty("Fixture"),[
        new("first",1432,"Turn-in", "Route",.2,.3,"Fixture",Geometry:"Path",ShapePoints:[new(.2,.3),new(.5,.3)],RouteDestination:true,NavigationStopKey:"one"),
        new("later",1432,"Later stop","Route",.5,.3,"Fixture",Geometry:"Path",ShapePoints:[new(.5,.3),new(.6,.3)],NavigationStopKey:"two")],
        "Speak to the quest giver.",[],new(1,"npc",123,"TurnIn"),"one",Complete:true);
    private static PlayerMapSnapshot Position(double x=.5,long time=1000,int map=1432)=>new(map,"Fixture",new(x,.3),null,time,[],"");

    [Fact]
    public void ReachingDestinationHidesOnlyItsPathAndNeverCompletesTheInteractionOrChangesCharacterState()
    {
        var state=State();var plan=Plan();var display=new NavigationArrivalDisplay();var before=JsonSerializer.Serialize(state,Protocol.Json);
        Assert.Same(plan,display.Apply(state,plan,Position(.499),1000,true)); // Four yards away.
        var arrived=display.Apply(state,plan,Position(.4996),1000,true);
        Assert.Equal("later",Assert.Single(arrived.Paths).Id);Assert.Equal(plan.NextStop,arrived.NextStop);Assert.Equal("one",arrived.CompletionKey);
        Assert.Equal(before,JsonSerializer.Serialize(state,Protocol.Json));Assert.Null(state.NavigationOptions.CompletedStops);
        Assert.Single(display.Apply(state,plan,Position(.1,1000),1005,false).Paths);
        Assert.Equal(2,display.Apply(state with{Advice=new(NextSteps:"1. Visit another place.")},plan,Position(.1),1005,false).Paths.Count);
    }

    [Fact]
    public void SharedRoadRemainsForALaterStopWithoutShowingTheReachedDestinationCross()
    {
        var plan=Plan();plan=plan with{Paths=[plan.Paths[0] with{NavigationStopKeys=["one","two"]},plan.Paths[1]]};
        var arrived=new NavigationArrivalDisplay().Apply(State(),plan,Position(),1000,true);
        Assert.Equal(2,arrived.Paths.Count);Assert.False(arrived.Paths[0].RouteDestination);
        Assert.Equal("one",arrived.CompletionKey);
    }

    [Fact]
    public void RetainedDirectionsStayHistoricalWhenFreshArrivalHidesTheirGeometry()
    {
        var plan=Plan() with{Retained=true,NextStop=null,CompletionKey=null};
        var arrived=new NavigationArrivalDisplay().Apply(State(),plan,Position(),1000,true);
        Assert.Single(arrived.Paths);Assert.True(arrived.Retained);
        Assert.Null(arrived.NextStop);Assert.Null(arrived.CompletionKey);Assert.Equal(plan.Text,arrived.Text);
    }

    [Fact]
    public void StaleWrongMapMissingScaleAndHistoricalLocationsCannotHideARoute()
    {
        foreach(var (state,plan,position,current) in new[]{
            (State(),Plan(),Position(time:996),true),(State(),Plan(),Position(map:1426),true),
            (State() with{MapObservation=null},Plan(),Position(),true),
            (State(),Plan(),Position(),false)})
        {
            Assert.Same(plan,new NavigationArrivalDisplay().Apply(state,plan,position,1000,current));
        }
    }
}
