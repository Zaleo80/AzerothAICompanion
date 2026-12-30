using AzerothAICompanion.Core;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace AzerothAICompanion.Tests;

public sealed class WorldTransportTests
{
    private const string Source="https://example.com/selected-route";
    private static CharacterState State()=>ContextMerger.Apply(null,ContextTests.Update());
    private static NavigationNode Node(string id,int map,double x,double y)=>new(id,id,map,x,y,Source,"transport:"+id);
    private static NavigationLeg Leg(string id,NavigationNode a,NavigationNode b,string mode,int step=1)=>new(
        new(id,a.Id,b.Id,mode,60,mode is "Walk"?0:210,"Any",[],mode=="Walk"?[a.Position,b.Position]:[],Source,"",GeometryKind:mode=="Walk"?"Road":"Unknown"),a,b,step);
    private static NavigationPresentation Plan(params NavigationLeg[] legs)
    {
        var route=new NavigationRoute(legs.ToList(),legs.Sum(leg=>leg.Edge.Seconds),0,1,1,"Fixture");
        var paths=LocalNavigationPlanner.GroundPaths(route,"character-1");
        var end=legs[^1].To;paths.Add(new("destination",end.MapId,end.Name,"Route",end.X,end.Y,"Fixture",Source,RouteDestination:true));
        return new(route,paths,"",[new("Fixture",Source)],LocalDirections:true);
    }
    private static PlayerMapSnapshot Position(NavigationNode node,long at)=>new(node.MapId,node.Name,node.Position,null,at,[],"");
    private static CharacterState Carrier(CharacterState state,bool taxi,long at)=>state with{Sections=new(state.Sections){
        ["travel"]=new("available",at,new(){["transport"]=new JsonObject{["onTaxi"]=taxi,["inVehicle"]=false}})}};

    [Theory]
    [InlineData(1453,1431)]
    [InlineData(84,2339)]
    public void LaterVisitPreviewKeepsTransfersSeparateAndWaitsForInteraction(int city, int region)
    {
        var a = Node("a",city,.22,.35);
        var b = Node("b",city,.39,.45);
        var c = Node("c",region,.12,.16);
        var d = Node("d",region,.67,.68);
        var ride = Leg("road",c,d,"Walk",3);
        ride = ride with { Edge = ride.Edge with { Mode = "Mount" } };
        var plan = Plan(Leg("first",a,b,"Walk"),Leg("back",b,a,"Walk",2),Leg("portal",a,c,"Portal",3),ride)
            with { DirectionsCurrent = true };
        var active = Assert.Single(plan.Paths, p => p.Geometry == "Path");
        Assert.False(active.LaterVisit);
        Assert.Equal("first",active.RouteEdgeId);
        var later = LocalNavigationPlanner.LaterGroundPaths(plan,"character-1");
        Assert.Equal(["back","road"],later.Select(p => p.RouteEdgeId));
        Assert.All(later, path => Assert.True(path.LaterVisit && !path.RouteDestination));
        Assert.Equal([b.Position,a.Position],later[0].ShapePoints);
        Assert.Equal([c.Position,d.Position],later[1].ShapePoints);
        var waiting = plan with { Route = plan.Route with { Legs = plan.Route.Legs.Skip(1).ToList() },
            TravelProgress = new(AtAction:true), Paths = plan.Paths.Where(p => p.RouteDestination).ToList() };
        Assert.Equal(later.Select(p => p.RouteEdgeId), LocalNavigationPlanner.LaterGroundPaths(waiting,"character-1").Select(p => p.RouteEdgeId));
        Assert.Equal("road",Assert.Single(LocalNavigationPlanner.LaterGroundPaths(waiting with {TravelProgress=null},"character-1")).RouteEdgeId);
        Assert.Empty(LocalNavigationPlanner.LaterGroundPaths(plan with {Paths=[]},"character-1"));
        Assert.Empty(LocalNavigationPlanner.LaterGroundPaths(plan with {LocalDirections=false},"character-1"));
        Assert.Equal(2,plan.Paths.Count);
    }

    [Theory]
    [InlineData("Flight","Fly to")]
    [InlineData("Boat","Sail to")]
    [InlineData("Zeppelin","Take the zeppelin to")]
    [InlineData("Tram","Take the tram to")]
    [InlineData("Portal","Take the portal to")]
    [InlineData("Hearthstone","Hearthstone to")]
    [InlineData("Transition","Continue to")]
    public void EveryTransportModeUsesArbitraryCurrentOwnedEndpointFacts(string mode,string heading)
    {
        var state=State();var a=Node("Departure",1431,.77,.44);var b=Node("Destination",1411,.5,.5);
        var pin=new MapPoi(b.AccessToken,1411,"A different service keeper",mode=="Hearthstone"?"Inn":mode=="Transition"?"Portal":mode,
            b.X,b.Y,"Research","https://example.com/identity");
        var knowledge=new ResearchKnowledge(LocalTerrain.Client,100,200,pin,OwnerCharacterId:state.CharacterId);
        state=state with{Research=[knowledge]};var before=JsonSerializer.Serialize(state,Protocol.Json);
        var notice=TransportDirections.For(Plan(Leg("transport",a,b,mode)),state,150);
        Assert.StartsWith(heading,notice.Text);Assert.Contains("A different service keeper",notice.Text);Assert.Contains("Durotar",notice.Text);
        Assert.Contains("2s 10c",notice.Text);Assert.Equal(before,JsonSerializer.Serialize(state,Protocol.Json));
        foreach(var rejected in new[]{knowledge with{OwnerCharacterId="another-character"},knowledge with{ClientKey="Forever/1.60.1/71140"},knowledge with{ExpiresAt=150}})
            Assert.DoesNotContain("A different service keeper",TransportDirections.For(Plan(Leg("transport",a,b,mode)),state with{Research=[rejected]},150).Text);
    }
    [Fact]
    public void EveryBundledFlightEndpointHasAVisibleDestinationWithoutASpecialNpcEntry()
    {
        using var stream=GameFiles.Open("LocalNavigation.travel.json")!;
        var data=JsonSerializer.Deserialize<LocalTravelData>(stream,Protocol.Json)!;var state=State();var count=0;
        foreach(var endpoint in data.Nodes.Where(node=>node.Mode=="Flight"))
        {
            var mapped=LocalTerrain.Bundled.OnMap(endpoint.Position)!.Value;
            var b=new NavigationNode(endpoint.Id,endpoint.Name,mapped.Map,mapped.Point.X,mapped.Point.Y,LocalTerrain.Source,endpoint.AccessToken);
            var a=b with{Id="departure",Name="Departure",AccessToken="flight:departure"};
            var notice=TransportDirections.For(Plan(Leg("flight",a,b,"Flight")),state,1796237636);
            Assert.StartsWith("Fly to",notice.Text);Assert.Contains(endpoint.Name,notice.Text);Assert.Contains("Arrival:",notice.Text);count++;
        }
        Assert.Equal(67,count);
    }
    [Fact]
    public void ClassAndFactionFlightPointsRequireBothObservedEligibilityAndLearnedAccess()
    {
        using var stream=GameFiles.Open("LocalNavigation.travel.json")!;
        var data=JsonSerializer.Deserialize<LocalTravelData>(stream,Protocol.Json)!;
        var special=data.Nodes.First(node=>node.ClassToken.Length>0);
        var state=State();state.Sections["character"]=new("available",1000,new(){["classToken"]=special.ClassToken,["faction"]=special.Faction});
        var access=new HashSet<string>{special.AccessToken};
        Assert.Equal(special.Id,Assert.Single(LocalNavigationPlanner.UsableTravelNodes(state,access),node=>node.Mode=="Flight").Id);
        Assert.DoesNotContain(LocalNavigationPlanner.UsableTravelNodes(state,new HashSet<string>()),node=>node.Mode=="Flight");
        state.Sections["character"].Data!["classToken"]="UNCONFIRMED";
        Assert.DoesNotContain(LocalNavigationPlanner.UsableTravelNodes(state,access),node=>node.Mode=="Flight");
        state.Sections["character"].Data!["classToken"]=special.ClassToken;
        state.Sections["character"].Data!["faction"]=special.Faction=="Alliance"?"Horde":"Alliance";
        Assert.DoesNotContain(LocalNavigationPlanner.UsableTravelNodes(state,access),node=>node.Mode=="Flight");
    }
    [Theory]
    [InlineData(120)]
    [InlineData(-1)]
    public void ConnectedFlightsHaveOneDepartureAndAdvanceOnlyAtFinalLanding(long secondFare)
    {
        var state=State();var a=Node("Ironforge",1455,.55,.47);var b=Node("Menethil Harbor",1437,.09,.59);
        var c=Node("Refuge Pointe",1417,.46,.46);
        var first=Leg("first",a,b,"Flight");var last=Leg("last",b,c,"Flight");
        last=last with{Edge=last.Edge with{CostCopper=secondFare}};
        var plan=Plan(first,last);var notice=TransportDirections.For(plan,state,1000,[]);
        Assert.StartsWith("Fly to Refuge Pointe",notice.Text);
        Assert.DoesNotContain("Menethil",notice.Text);
        var note=Assert.Single(notice.MapNotes!);Assert.Equal(a,note.Anchor);Assert.Equal(c,note.Arrival);
        if(secondFare<0)Assert.DoesNotContain("Fare:",notice.Text);
        else Assert.Contains("Fare: 3s 30c",notice.Text);
        Assert.Equal(2,plan.Route.Legs.Count);
        var progress=new LocalRouteProgress();progress.Reset(plan);
        progress.Apply(state,Position(a,1000),1000,true);
        var mid=progress.Apply(Carrier(state,true,1001),Position(b,1001),1001,true);
        Assert.True(mid.TravelProgress!.InTransit);Assert.StartsWith("Fly to Refuge Pointe",mid.Text);
        Assert.False(progress.Apply(Carrier(state,true,1002),Position(c,1002),1002,true).TravelProgress!.AtAction);
        var landed=progress.Apply(Carrier(state,false,1003),Position(c,1003),1003,true);
        Assert.True(landed.TravelProgress!.AtAction);Assert.Equal(c,landed.TravelProgress.ActionNode);
        Assert.Empty(state.NextStepChecks);
        foreach(var separate in new[]{Plan(first,last with{AdviceStep=2}),Plan(first,last with{WaitSeconds=30}),
            Plan(first,Leg("walk",b,b,"Walk"),last)})
        {
            var transfer=TransportDirections.For(separate,state,1000,[]);
            Assert.StartsWith("Fly to Menethil Harbor",transfer.Text);
            Assert.Equal(2,transfer.MapNotes!.Count);
        }
    }

    [Fact]
    public void LandingBeforeAWalkDoesNotPresentTheReturnFlightAsAnInstruction()
    {
        var state=State();
        var origin=Node("Origin",1431,.776,.444);
        var hub=Node("Hub",1433,.253,.59);
        var north=Node("North",1433,.253,.32);
        var progress=new LocalRouteProgress();
        progress.Reset(Plan(Leg("out",origin,hub,"Flight"),Leg("north",hub,north,"Walk"),
            Leg("south",north,hub,"Walk",2),Leg("return",hub,origin,"Flight",2)));
        progress.Apply(Carrier(state,true,1000),Position(origin,1000),1000,true);
        state=Carrier(state,false,1001);
        var landed=progress.Apply(state,Position(hub,1001),1001,true);
        var notice=TransportDirections.For(landed,state,1001);
        Assert.StartsWith("Walk to North",notice.Text);
        var notes=TransportMapNotes.OnMap(notice,state,new MapHierarchy([]),hub.MapId);
        Assert.Contains(notes,n=>n.Text.StartsWith("Walk to North",StringComparison.Ordinal));
        Assert.Contains(notes,n=>n.Text.StartsWith("Later · Flight to Origin",StringComparison.Ordinal));
        Assert.DoesNotContain(notes,n=>n.Text.Contains("Fly to",StringComparison.Ordinal));
    }

    [Fact]
    public void MultiHopJourneyAdvancesOnFreshTravelButWaitsForInteractionConfirmation()
    {
        var state=State();var a=Node("Boarding",1431,.776,.444);var b=Node("Flight arrival",1433,.253,.59);
        var c=Node("Portal arrival",1411,.5,.5);var d=Node("Quest destination",1411,.55,.5);var e=Node("Later boat",1433,.6,.6);
        var plan=Plan(Leg("flight",a,b,"Flight"),Leg("portal",b,c,"Portal"),Leg("walk",c,d,"Walk"),Leg("later",d,e,"Boat",2));
        var progress=new LocalRouteProgress();progress.Reset(plan);
        Assert.StartsWith("Fly to",TransportDirections.For(progress.Apply(state,Position(a,1000),1000,true),state,1000).Text);
        state=Carrier(state,true,1001);
        var mid=Position(a with{X=.3,Y=.3},1001);var aboard=progress.Apply(state,mid,1001,true);
        Assert.True(progress.TransportActive);Assert.True(aboard.TravelProgress!.InTransit);
        Assert.StartsWith("Fly to",TransportDirections.For(progress.Apply(state,Position(b,1002),1002,true),state,1002).Text);
        state=Carrier(state,false,1003);
        var landed=progress.Apply(state,Position(b,1003),1003,true);
        Assert.StartsWith("Take the portal to",TransportDirections.For(landed,state,1003).Text);
        var throughPortal=progress.Apply(state,Position(c,1004),1004,true);
        Assert.StartsWith("Walk to",TransportDirections.For(throughPortal,state,1004).Text);
        var atQuest=progress.Apply(state,Position(d,1005),1005,true);
        Assert.True(atQuest.TravelProgress!.AtAction);Assert.StartsWith("At Quest destination",TransportDirections.For(atQuest,state,1005).Text);
        Assert.Contains("After this action: Sail to",atQuest.Text);Assert.Empty(state.NextStepChecks);Assert.Empty(state.History);Assert.Null(atQuest.CompletionKey);
        Assert.True(progress.Apply(state,Position(a,1004),1005,true).TravelProgress!.AtAction);
        progress.Reset(Plan(Leg("later",d,e,"Boat")));
        Assert.StartsWith("Sail to",TransportDirections.For(progress.Apply(state,Position(d,1006),1006,true),state,1006).Text);
    }
    [Theory]
    [InlineData("Flight")][InlineData("Boat")][InlineData("Zeppelin")][InlineData("Tram")][InlineData("Portal")][InlineData("Hearthstone")][InlineData("Transition")]
    public void SavedExpiredOrUnorderedCoordinatesNeverConfirmTransportArrival(string mode)
    {
        var state=State();var a=Node("Boarding",1431,.776,.444);var b=Node("Arrival",1433,.253,.59);
        var plan=Plan(Leg("travel",a,b,mode));var progress=new LocalRouteProgress();progress.Reset(plan);
        progress.Apply(state,Position(a,1000),1000,true);
        Assert.False(progress.Apply(state,Position(b,1001),1005,true).TravelProgress!.AtAction);
        Assert.False(progress.Apply(state,Position(b,1006),1006,false).TravelProgress!.AtAction);
        Assert.False(progress.Apply(state,Position(b,999),1000,true).TravelProgress!.AtAction);
        Assert.True(progress.Apply(state,Position(b,1007),1007,true).TravelProgress!.AtAction);
        Assert.Empty(state.NextStepChecks);
    }
    [Fact]
    public void WalkingProgressTrimsOnlyVerifiedGeometryAndNeverSkipsToALaterAction()
    {
        var state=State();var a=Node("Start",1431,.70,.4);var b=Node("Waypoint",1431,.72,.4);var c=Node("Waypoint two",1431,.74,.4);var d=Node("Interaction",1431,.76,.4);
        var walk=Leg("walk",a,d,"Walk") with{Edge=Leg("walk",a,d,"Walk").Edge with{ShapePoints=[a.Position,b.Position,c.Position,d.Position]}};
        var progress=new LocalRouteProgress();progress.Reset(Plan(walk));
        progress.Apply(state,Position(a,1000),1000,true);var advanced=progress.Apply(state,Position(c,1001),1001,true);
        Assert.True(advanced.Route.Legs[0].Edge.ShapePoints.Count<4);
        Assert.All(advanced.Paths.Where(pin=>pin.Geometry=="Path").SelectMany(pin=>pin.ShapePoints!),point=>Assert.Contains(point,walk.Edge.ShapePoints));
        Assert.StartsWith("Walk to Interaction",advanced.Text);Assert.False(advanced.TravelProgress!.AtAction);
    }
    [Fact]
    public async Task SessionKeepsFlightAcrossIntermediateMapsAndAutomaticallyChangesToTheOnwardLeg()
    {
        var state=State();var a=Node("Boarding",1431,.776,.444);var b=Node("Arrival",1433,.253,.59);var c=Node("Onward",1411,.5,.5);
        var calls=0;
        using var session=new LocalNavigationSession((captured,snapshot,now,token)=>Interlocked.Increment(ref calls)==1
            ?Plan(Leg("flight",a,b,"Flight"),Leg("portal",b,c,"Portal")):Plan(Leg("portal",b,c,"Portal")));
        var shown=session.Update(state,Position(a,1000),1000);
        var deadline=DateTime.UtcNow.AddSeconds(5);
        while(shown.Paths.Count==0&&DateTime.UtcNow<deadline){await Task.Delay(10);shown=session.Update(state,Position(a,1000),1000);}
        Assert.StartsWith("Fly to",shown.Text);
        state=Carrier(state,true,1001);
        shown=session.Update(state,Position(a with{MapId=1432,X=.5,Y=.5},1001),1001);
        Assert.StartsWith("Fly to",shown.Text);Assert.Equal(1,calls);
        shown=session.Update(state,Position(b,1002),1002);Assert.StartsWith("Fly to",shown.Text);Assert.Equal(1,calls);
        state=Carrier(state,false,1003);shown=session.Update(state,Position(b,1003),1003);
        Assert.StartsWith("Take the portal to",shown.Text);Assert.Empty(state.NextStepChecks);
        var before=calls;shown=session.Update(state,Position(a,900),1020,false);
        Assert.StartsWith("Take the portal to",shown.Text);Assert.Equal(before,calls);
    }
    [Fact]
    public void ConfirmedObjectivePhaseAdvancesACompoundActionToItsTurnInWithoutCompletingTheChecklist()
    {
        var state=State() with{AssessedAt=100,Advice=new(NextSteps:"1. Collect Fixture then return.")};
        var a=Node("Objective area",1433,.5,.5);var b=Node("Turn-in keeper",1433,.6,.6);
        state=state with{NavigationNetwork=new(LocalTerrain.Client,100,1000,[a,b],[],
            [new(1,a.Id,42,"Objective"),new(1,b.Id,42,"TurnIn")],[new("Fixture",Source)],AdviceFingerprint:NavigationNetworks.Fingerprint(state.Advice.NextSteps)),
            Sections=new(state.Sections){["quests"]=new("available",150,JsonNode.Parse("""{"active":[{"id":42,"complete":true}]}""")!.AsObject())}};
        var remaining=LocalNavigationPlanner.Destinations(state,150);Assert.Equal("TurnIn",Assert.Single(remaining).Phase);
        Assert.Null(NextStepChecklist.Current(state,150)[0].CompletedAt);
        state=state with{History=[new(state.SessionId,new(1,"quest_turned_in","42",151),151)]};
        Assert.Empty(LocalNavigationPlanner.Destinations(state,152));
        Assert.Equal("Observed",NextStepChecklist.Current(state,152)[0].CompletionSource);
    }
    [Fact]
    public void NativeContinentProjectionPreservesHearthstoneBindMapApplicability()
    {
        var state=State() with{Sections=new(State().Sections){["travel"]=new("available",1000,new(){["hearthstone"]=new JsonObject{
            ["bindName"]="Fixture Inn",["bindMapId"]=1431,["owned"]=true,["itemId"]=6948,["observedAt"]=1000,["cooldownKnown"]=true,["readyAt"]=1000}})}};
        var a=Node("Source",1415,.5,.5);var b=Node("Fixture Inn",1415,.6,.6) with{OriginMapId=1431};
        var edge=Leg("hearth",a,b,"Hearthstone").Edge with{BindName="Fixture Inn",Requirements=["item:6948"]};
        var graph=new NavigationNetwork(LocalTerrain.Client,1000,2000,[a,b],[edge],[],[new("Fixture",Source)]);
        Assert.True(Assert.Single(TravelEvidence.ApplyHearthstone(graph,state,1000).Edges).FromAnywhere);
        Assert.Empty(TravelEvidence.ApplyHearthstone(graph with{Nodes=[a,b with{OriginMapId=1411}]},state,1000).Edges);
    }
    [Fact]
    public async Task AnInFlightMovementCalculationCannotRestoreTheCompletedFlightAfterLanding()
    {
        var state=State();var a=Node("Origin",1431,.70,.44);var board=Node("Boarding",1431,.776,.444);
        var b=Node("Arrival",1433,.253,.59);var c=Node("Onward",1411,.5,.5);
        var calls=0;var pending=new TaskCompletionSource();var cancelled=new TaskCompletionSource();
        using var session=new LocalNavigationSession((captured,snapshot,now,token)=>
        {
            var call=Interlocked.Increment(ref calls);
            if(call==2)
            {
                pending.TrySetResult();
                try{token.WaitHandle.WaitOne();token.ThrowIfCancellationRequested();}
                catch(OperationCanceledException){cancelled.TrySetResult();throw;}
            }
            return call<=2?Plan(Leg("approach",a,board,"Walk"),Leg("flight",board,b,"Flight"),Leg("portal",b,c,"Portal"))
                :Plan(Leg("portal",b,c,"Portal"));
        });
        var shown=session.Update(state,Position(a,1000),1000);var deadline=DateTime.UtcNow.AddSeconds(5);
        while(shown.Paths.Count==0&&DateTime.UtcNow<deadline){await Task.Delay(10);shown=session.Update(state,Position(a,1000),1000);}
        session.Update(state,Position(a with{X=.74},1011),1011);await pending.Task.WaitAsync(TimeSpan.FromSeconds(5));
        state=Carrier(state,true,1012);shown=session.Update(state,Position(board with{MapId=1432,X=.5,Y=.5},1012),1012);
        await cancelled.Task.WaitAsync(TimeSpan.FromSeconds(5));Assert.StartsWith("Fly to",shown.Text);
        state=Carrier(state,false,1013);shown=session.Update(state,Position(b,1013),1013);
        Assert.StartsWith("Take the portal to",shown.Text);
    }
}
