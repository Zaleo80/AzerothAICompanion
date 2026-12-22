using System.Text.Json;
using AIAssistant.Core;

namespace AIAssistant.Tests;

public sealed class TransportMapNotesTests
{
    [Theory]
    [InlineData(-1,null)]
    [InlineData(0,"Fare: free")]
    [InlineData(210,"Fare: 2s 10c")]
    public void FaresAppearOnlyWhenKnownWithoutChangingUnknownCostSemantics(long copper,string? expected)
    {
        var plan=Plan();var leg=plan.Route.Legs[0] with {Edge=plan.Route.Legs[0].Edge with {CostCopper=copper}};
        plan=plan with {Route=plan.Route with {CostCopper=copper,Legs=[leg]}};
        var notice=TransportDirections.For(plan,State(),150,[]);
        if(expected is null)
        {
            Assert.DoesNotContain("Fare:",notice.Text);Assert.DoesNotContain("unknown",notice.Text);Assert.DoesNotContain("free",notice.Text);
        }
        else Assert.Contains(expected,notice.Text);
        Assert.Equal(copper,plan.Route.CostCopper);Assert.Equal(copper<0,plan.Route.HasUnknownFare);
        Assert.Equal(Math.Max(0,copper),plan.Route.KnownCostCopper);
        Assert.Equal(notice.Text,Assert.Single(notice.MapNotes!).Text);
        Assert.DoesNotContain("Fare:",Assert.Single(TransportMapNotes.OnMap(notice,State(),Maps,2)).Text);
    }

    [Fact]
    public void EveryBundledFlightEndpointProjectsInItsGroundedRegion()
    {
        using var stream=typeof(LocalNavigationPlanner).Assembly.GetManifestResourceStream("LocalNavigation.travel.json")!;
        var data=JsonSerializer.Deserialize<LocalTravelData>(stream,Protocol.Json)!;
        var state=State();var maps=AIAssistant.Bridge.MapCatalog.Hierarchy(state);
        foreach(var endpoint in data.Nodes.Where(node=>node.Mode=="Flight"))
        {
            var mapped=LocalTerrain.Bundled.OnMap(endpoint.Position)!.Value;
            var region=LocalTerrain.Bundled.AreaMap(endpoint.Position)??mapped.Map;
            var node=new NavigationNode(endpoint.Id,endpoint.Name,mapped.Map,mapped.Point.X,mapped.Point.Y,LocalTerrain.Source,endpoint.AccessToken)
                {OriginMapId=region};
            var note=Assert.Single(TransportMapNotes.OnMap(new("Fixture",[],[new("Fly to Fixture",node)]),state,maps,region));
            Assert.NotNull(note.Position);Assert.True(note.Position.Valid);
        }
    }
    private static readonly MapHierarchy Maps=new([new(1,null,"Continent",null),
        new(2,1,"Departure Region",new(0,0,.5,1)),new(3,1,"Arrival Region",new(.5,0,.5,1))]);
    private static CharacterState State()=>ContextMerger.Apply(null,ContextTests.Update());
    private static NavigationPresentation Plan()=>new(new([new(new("flight","start","end","Flight",60,-1,"Any",[],[],"https://example.com/flight",""),
        new("start","Departure Hub",2,.8,.4,"https://example.com/flight"),new("end","Arrival Hub",3,.1,.6,"https://example.com/flight"),1)],60,-1,1,1,"Fixture"),
        [new("path",2,"Sourced approach","Route",.8,.4,"Fixture")],"",[new("Fixture","https://example.com/flight")]);

    [Fact]
    public void DepartureMapExplainsFlightSelectionWithoutPlacingTheArrivalOnTheWrongMap()
    {
        var state=State();var before=JsonSerializer.Serialize(state,Protocol.Json);
        var notice=TransportDirections.For(Plan(),state,150,[]);
        var notes=TransportMapNotes.OnMap(notice,state,Maps,2);
        var departure=Assert.Single(notes);
        Assert.Equal(new MapPoint(.8,.4),departure.Position);Assert.Equal(3,departure.OpenMapId);
        Assert.Equal("Fly to Arrival Hub",departure.Text);
        Assert.DoesNotContain("From ",departure.Text);Assert.DoesNotContain("Arrival:",departure.Text);Assert.DoesNotContain("Fare:",departure.Text);
        Assert.Equal(before,JsonSerializer.Serialize(state,Protocol.Json));
        Assert.Empty(TransportMapNotes.OnMap(TransportDirections.For(Plan() with {Paths=[]},state,150,[]),state,Maps,2));
        Assert.Empty(TransportMapNotes.OnMap(notice,state with {NavigationOptions=new(Enabled:false)},Maps,2));
    }

    [Fact]
    public void ArrivalAndParentMapsExposeOnlyCorrectlyProjectedEndpointsAndPreservePreviousLabels()
    {
        var notice=TransportDirections.For(Plan() with {Retained=true},State(),150,[]);
        var arrival=TransportMapNotes.OnMap(notice,State(),Maps,3);
        var back=Assert.Single(arrival);Assert.True(back.Arrival);Assert.True(back.ReturnToDeparture);
        Assert.Equal(2,back.OpenMapId);Assert.Equal(new MapPoint(.1,.6),back.Position);
        Assert.Equal("Previous route · Departure: Departure Hub, Departure Region",back.Text);
        var continent=TransportMapNotes.OnMap(notice,State(),Maps,1);
        Assert.Equal(new MapPoint(.4,.4),continent[0].Position);
        Assert.Equal(new MapPoint(.55,.6),continent[1].Position);
        Assert.All(continent,note=>Assert.NotNull(note.Position));
    }

    [Fact]
    public void OverlappingArtworkNeverPlacesADepartureInItsSiblingRegion()
    {
        var overlap=new MapHierarchy([new(1,null,"Continent",null),new(2,1,"A",new(.2,.2,.4,.4)),new(3,1,"B",new(.2,.2,.4,.4))]);
        var notice=TransportDirections.For(Plan(),State(),150,[]);
        Assert.All(TransportMapNotes.OnMap(notice,State(),overlap,3),note=>Assert.True(note.Arrival));
        var worldNode=notice.MapNotes![0].Anchor with {MapId=1,X=.52,Y=.36,OriginMapId=2};
        notice=notice with {MapNotes=[notice.MapNotes[0] with {Anchor=worldNode}]};
        Assert.All(TransportMapNotes.OnMap(notice,State(),overlap,3),note=>Assert.True(note.Arrival));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void IntermediateQuestStopPrecedesFlightAndConnectingBoat(bool atAction)
    {
        var plan=Plan();
        var flight=plan.Route.Legs[0] with {AdviceStep=3};
        var walk=flight with {AdviceStep=1,Edge=flight.Edge with {Mode="Walk",CostCopper=0},
            To=flight.From with {Name="First task",Id="task"}};
        var turnIn=walk with {AdviceStep=2,From=walk.To,To=walk.To with {Id="return",Name="Quest contact"}};
        var approach=walk with {AdviceStep=3,From=turnIn.To,To=flight.From};
        var dock=walk with {AdviceStep=3,From=flight.To,To=flight.To with {Name="Pier",Id="pier"}};
        var boat=flight with {From=dock.To,To=flight.To with {Name="Far coast",Id="coast",MapId=4},
            Edge=flight.Edge with {Mode="Boat"}};
        var route=plan.Route with {Legs=[turnIn,approach,flight,dock,boat]};
        if (!atAction) route.Legs.Insert(0,walk);
        var notice=TransportDirections.For(plan with {Route=route,
            TravelProgress=atAction?new(AtAction:true,LocationName:"First task",ActionNode:walk.To):null},State(),150,[]);
        Assert.DoesNotContain("Fly to",notice.Text);
        Assert.Null(notice.MapNotes![0].Arrival);
        var maps=new MapHierarchy([new(1,null,"Continent",null),new(2,1,"Departure Region",new(0,0,.3,1)),
            new(3,1,"Arrival Region",new(.3,0,.3,1)),new(4,1,"Far coast",new(.6,0,.3,1))]);
        var departures=TransportMapNotes.OnMap(notice,State(),maps,2);
        Assert.Contains(departures,n=>n.Text=="Later · Flight to Arrival Hub" && n.OpenMapId==3);
        Assert.DoesNotContain(departures,n=>n.Text.StartsWith("Fly to",StringComparison.Ordinal));
        Assert.Contains(TransportMapNotes.OnMap(notice,State(),maps,3),n=>n.Text=="Later · Boat to Far coast" && n.OpenMapId==4);
        var transfer=TransportDirections.For(plan with {Route=route with {Legs=[approach,flight,dock,boat]}},State(),150,[]);
        Assert.StartsWith("Fly to",transfer.Text);
        var hub=TransportMapNotes.OnMap(transfer,State(),maps,3);
        Assert.Equal(2,hub.Count);
        var arrival=Assert.Single(hub,n=>n.Mode=="Flight");
        Assert.True(arrival.ReturnToDeparture);
        Assert.Equal(2,arrival.OpenMapId);
        var departure=Assert.Single(hub,n=>n.Mode=="Boat");
        Assert.Equal("Later · Boat to Far coast",departure.Text);
        Assert.Equal(4,departure.OpenMapId);
        var back=Assert.Single(TransportMapNotes.OnMap(transfer,State(),maps,4));
        Assert.Equal("Departure: Pier, Arrival Region",back.Text);
        Assert.True(back.ReturnToDeparture);
        Assert.Equal(3,back.OpenMapId);
        var later=TransportDirections.For(plan with {Route=route with {Legs=[flight,boat with {AdviceStep=4}]}},State(),150,[]);
        Assert.DoesNotContain("Far coast",later.Text);
    }

    [Fact]
    public void SeparatelyNumberedFlightMasterStopCombinesWalkAndOnwardSelectionAtTheSameAnchor()
    {
        var plan=Plan();var flight=plan.Route.Legs[0];
        plan=plan with {Route=plan.Route with {Legs=[flight with {To=flight.From,Edge=flight.Edge with {Mode="Walk",CostCopper=0}},flight with {AdviceStep=2}]}};
        var notice=TransportDirections.For(plan,State(),150,[]);
        var note=Assert.Single(notice.MapNotes!);
        Assert.Contains("Walk to Departure Hub",note.Text);Assert.Contains("After this action: Fly to Arrival Hub",note.Text);
        Assert.Equal(flight.From,note.Anchor);Assert.Equal(flight.To,note.Arrival);
        Assert.StartsWith("After this action: Fly to Arrival Hub",Assert.Single(TransportMapNotes.OnMap(notice,State(),Maps,2)).Text);
    }

    [Fact]
    public void BrowsingAnUnrelatedMapShowsOnlyASmallReturnLinkAndTransitKeepsTheFlightSelection()
    {
        var maps=new MapHierarchy([new(1,null,"Continent",null),new(2,1,"Departure Region",new(0,0,.4,1)),
            new(3,1,"Arrival Region",new(.4,0,.4,1)),new(4,1,"Other Region",new(.8,0,.2,1))]);
        var notice=TransportDirections.For(Plan(),State(),150,[]);
        var link=Assert.Single(TransportMapNotes.OnMap(notice,State(),maps,4));
        Assert.Equal("Open departure map",link.Text);Assert.True(link.ReturnToDeparture);Assert.Equal(2,link.OpenMapId);Assert.Null(link.Position);
        notice=notice with {MapNotes=[notice.MapNotes![0] with {InTransit=true}]};
        var transit=Assert.Single(TransportMapNotes.OnMap(notice,State(),maps,4));
        Assert.StartsWith("Fly to Arrival Hub",transit.Text);Assert.True(transit.InTransit);Assert.Equal(3,transit.OpenMapId);
    }

    [Theory]
    [InlineData("Departure Region","Departure: Departure Region")]
    [InlineData("Village, Short Region","Departure: Village, Departure Region")]
    public void DepartureLinksKeepTheRegionAndAnyNamedSubplaceWithoutNpcDetails(string name,string expected)
    {
        var plan=Plan();var leg=plan.Route.Legs[0];
        plan=plan with {Route=plan.Route with {Legs=[leg with {From=leg.From with {Name=name}}]}};
        var back=Assert.Single(TransportMapNotes.OnMap(TransportDirections.For(plan,State(),150,[]),State(),Maps,3));
        Assert.Equal(expected,back.Text);Assert.Equal(2,back.OpenMapId);
    }
}
