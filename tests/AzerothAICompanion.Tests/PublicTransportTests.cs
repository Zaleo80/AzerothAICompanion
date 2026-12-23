using System.Drawing;
using System.Text.Json;
using System.Windows.Forms;
using AzerothAICompanion.Bridge;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class PublicTransportTests
{
    private static CharacterState State(string faction="Alliance")
    {
        var state=ContextMerger.Apply(null,ContextTests.Update());
        state.Sections["character"].Data!["faction"]=faction;
        return state;
    }
    private static LocalTravelNode Node(string id)=>LocalNavigationPlanner.Travel.Nodes.Single(node=>node.Id==id);
    private static CharacterState Destination(CharacterState state,LocalTravelNode goal,int map,long now)
    {
        var point=LocalTerrain.Bundled.OnMap(goal.Position,map)!.Value.Point;
        var advice=new AdviceSections(NextSteps:"1. Visit the destination.");
        return state with{Advice=advice,AssessedAt=now,NavigationNetwork=new(LocalTerrain.Client,now,now+3600,
            [new(goal.Id,"Destination",map,point.X,point.Y,goal.SourceUrl)],[],[new(1,goal.Id)],[new("Fixture",goal.SourceUrl)],
            AdviceFingerprint:NavigationNetworks.Fingerprint(advice.NextSteps))};
    }
    private static PlayerMapSnapshot Position(LocalTravelNode node,int map,long now)=>new(map,"Fixture",
        LocalTerrain.Bundled.OnMap(node.Position,map)!.Value.Point,null,now,[],""){WorldHeight=node.Position.Z};

    [Theory]
    [InlineData(.678,.718)]
    [InlineData(.685,.710)]
    [InlineData(.700,.720)]
    public void NearbyFlightDoesNotSendAnUnknownFloorOnACityLoop(double x,double y)
    {
        using var scope=PublicNavigationData.Use(null);
        const long now=2000000000;
        var state=Destination(State(),Node("spf:flight:6"),1455,now);
        state.Sections["travel"]=new("partial",now,new(){["flights"]=JsonSerializer.SerializeToNode(new[]{
            new FlightObservation("flight:2","Stormwind",1453,false,now,"TaxiWindow"),
            new FlightObservation("flight:6","Ironforge",1455,false,now,"TaxiWindow")},Protocol.Json)});
        var snapshot=new PlayerMapSnapshot(1453,"Stormwind City",new(x,y),null,now,[],"");
        var plan=LocalNavigationPlanner.Build(state,snapshot,now);
        Assert.Contains(plan.Route.Legs,l=>l.Edge.Mode=="Flight"&&l.From.Id=="spf:flight:2"&&l.To.Id=="spf:flight:6");
        var approach=plan.Route.Legs.First(l=>l.Edge.HasGroundGeometry);
        var terrain=LocalTerrain.Current;
        Assert.All(approach.Edge.ShapePoints,p=>Assert.True(terrain.OnMap(terrain.World(approach.From.MapId,p)!,1453)!.Value.Point.X>.64));
        Assert.True(approach.Edge.Seconds<30);
        Assert.True(plan.UnresolvedOriginApproach);Assert.False(plan.Complete);Assert.True(plan.Route.Conditional);
        Assert.Contains("Starting floor",GuidanceStatus.For(state,plan,now));
        Assert.Empty(plan.Route.Legs[0].Edge.ShapePoints);
        Assert.Equal(approach.From,plan.Route.Legs[0].To);
        Assert.False(plan.NeedsResearch);Assert.Empty(state.AutomaticAttempts);Assert.Null(plan.NextStop);
    }

    [Fact]
    public void AmbiguousCityFloorCanShowTheOnwardRideFromALearnedFlightMaster()
    {
        using var scope=PublicNavigationData.Use(null);
        const long now=2000000000;
        var state=Destination(State(),Node("spf:flight:16"),1417,now);
        var snapshot=Position(Node("spf:flight:6"),1455,now) with{WorldHeight=null};
        Assert.Empty(LocalNavigationPlanner.Build(state,snapshot,now).Route.Legs);
        state.Sections["travel"]=new("partial",now,new(){["flights"]=JsonSerializer.SerializeToNode(new[]{
            new FlightObservation("flight:6","Ironforge",1455,false,now,"TaxiWindow"),
            new FlightObservation("flight:7","Menethil Harbor",1437,false,now,"TaxiWindow"),
            new FlightObservation("flight:16","Refuge Pointe",1417,false,now,"TaxiWindow")},Protocol.Json)});
        var plan=LocalNavigationPlanner.Build(state,snapshot,now);
        Assert.True(plan.UnresolvedOriginApproach);Assert.False(plan.Complete);Assert.Null(plan.NextStop);
        Assert.Equal("Flight",plan.Route.Legs[0].Edge.Mode);
        var notice=TransportDirections.For(plan,state,now,[]);
        Assert.StartsWith("Fly to Refuge Pointe",notice.Text);
        var note=Assert.Single(notice.MapNotes!);
        Assert.Equal("spf:flight:6",note.Anchor.Id);Assert.Equal("spf:flight:16",note.Arrival!.Id);
        Assert.Empty(state.NextStepChecks);Assert.Empty(state.AutomaticAttempts);
    }

    [Fact]
    public void DestinationHeightRequiresThePublicEndpointIdentityPositionAndOriginalSource()
    {
        using var scope=PublicNavigationData.Use(null);
        var now=DateTimeOffset.UtcNow.ToUnixTimeSeconds();var endpoint=Node("spf:tram:2");
        var state=Destination(State(),endpoint,1455,now);
        Assert.Equal(endpoint.Position.Z,Assert.Single(LocalNavigationPlanner.Destinations(state,now)).WorldHeight);
        var graph=state.NavigationNetwork!;var goal=Assert.Single(graph.Nodes);
        foreach(var changed in new[]{goal with{Id="different"},goal with{X=goal.X+.01},goal with{SourceUrl="https://example.com/other-source"}})
        {
            var other=state with{NavigationNetwork=graph with{Nodes=[changed],Stops=[new(1,changed.Id)],Sources=[new("Fixture",changed.SourceUrl)]}};
            Assert.Null(Assert.Single(LocalNavigationPlanner.Destinations(other,now)).WorldHeight);
        }
    }

    [Fact]
    public void StandingAtPublicEndpointCoordinatesDoesNotEstablishThePlayersFloor()
    {
        using var scope=PublicNavigationData.Use(null);
        var now=DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var state=Destination(State("Horde"),Node("spf:dock:23"),2521,now);
        var snapshot=Position(Node("spf:dock:22"),1412,now) with{WorldHeight=null};
        var plan=LocalNavigationPlanner.Build(state,snapshot,now);
        Assert.False(plan.Complete);Assert.Contains("floor is uncertain",plan.LocalRouteNotice);
        Assert.Empty(plan.Route.Legs);Assert.False(plan.NeedsResearch);Assert.Empty(state.AutomaticAttempts);
    }

    [Fact]
    public void FixedFreeTramRemainsRoutableAfterTheResearchedReferenceExpires()
    {
        var now=DateTimeOffset.UtcNow.ToUnixTimeSeconds()+7*86400;
        var state=Destination(State(),Node("spf:tram:2"),1455,now);
        Assert.Null(NavigationReferences.For(state,now));
        var plan=LocalNavigationPlanner.Build(state,Position(Node("spf:tram:1"),1453,now),now);
        Assert.True(plan.Complete,plan.Route.Status);
        Assert.Single(plan.Route.Legs,leg=>leg.Edge.Mode=="Tram");Assert.Equal(0,plan.Route.CostCopper);
        Assert.Empty(state.AutomaticAttempts);Assert.Empty(state.NextStepChecks);
    }

    [Theory]
    [InlineData("spf:portal:1",1457,"spf:flight:27",1438)]
    [InlineData("spf:portal:2",1438,"spf:portal:2:landing",1457)]
    public void EligibleFixedPortalUsesItsSourcedLandingAndNativeOnwardWalk(string start,int fromMap,string target,int toMap)
    {
        var now=DateTimeOffset.UtcNow.ToUnixTimeSeconds();var state=Destination(State(),Node(target),toMap,now);
        var plan=LocalNavigationPlanner.Build(state,Position(Node(start),fromMap,now),now);
        Assert.True(plan.Complete,plan.Route.Status);
        var portal=Assert.Single(plan.Route.Legs,leg=>leg.Edge.Mode=="Portal");
        Assert.Equal(start,portal.From.Id);Assert.Equal(start+":landing",portal.To.Id);
        Assert.Equal(toMap,portal.To.OriginMapId);Assert.Empty(portal.Edge.ShapePoints);
        Assert.Contains(portal.Edge.Requirements.Single(),NavigationPlanner.Access(state,now));
        Assert.DoesNotContain(plan.Route.Legs,leg=>leg.Edge.Id.StartsWith("bound:"));
        var opponent=state with{Sections=new(state.Sections){["character"]=new("available",now,new(){["faction"]="Horde"})}};
        Assert.DoesNotContain(NavigationPlanner.Access(opponent,now),token=>token.StartsWith("portal:fixed:"));
        Assert.DoesNotContain(LocalNavigationPlanner.UsableTravelNodes(opponent,NavigationPlanner.Access(opponent,now)),node=>node.Mode=="Portal");
        Assert.Empty(state.NextStepChecks);Assert.Empty(state.AutomaticAttempts);
    }

    [Fact]
    public void StormwindToSouthshoreUsesTwoBoatsAndDrawsTheDarkshoreTransferWithoutResearch()
    {
        var now=DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var state=Destination(State(),Node("spf:flight:14"),1424,now);
        state.Sections["travel"]=new("partial",now,new(){["flights"]=JsonSerializer.SerializeToNode(new[]{
            new FlightObservation("flight:2","Stormwind",1453,false,now,"TaxiWindow"),
            new FlightObservation("flight:6","Ironforge",1455,false,now,"TaxiWindow")},Protocol.Json)});
        var before=JsonSerializer.Serialize(state,Protocol.Json);
        var plan=LocalNavigationPlanner.Build(state,Position(Node("spf:dock:25"),1453,now),now);
        Assert.True(plan.Complete,plan.Route.Status);
        var boats=plan.Route.Legs.Where(leg=>leg.Edge.Mode=="Boat").ToList();
        Assert.Equal(2,boats.Count);Assert.Equal("spf:dock:25",boats[0].From.Id);
        Assert.Equal("spf:dock:24",boats[0].To.Id);Assert.Equal("spf:dock:17",boats[1].To.Id);
        Assert.Equal(0,plan.Route.CostCopper);Assert.All(boats,leg=>Assert.Equal(120,leg.WaitSeconds));
        Assert.All(boats,leg=>Assert.Empty(leg.Edge.ShapePoints));
        Assert.DoesNotContain(plan.Route.Legs,leg=>leg.Edge.Id.StartsWith("bound:"));
        Assert.Contains(MapCatalog.Hierarchy(state).Routes(plan.Paths,1439),pin=>pin.Geometry=="Path");
        Assert.False(plan.NeedsResearch);Assert.Equal(before,JsonSerializer.Serialize(state,Protocol.Json));
        Assert.Contains("Estimated boarding wait",TransportDirections.For(plan,state,now).Text);
    }

    [Fact]
    public void HordeCrossContinentJourneyUsesTheSourcedZeppelinAndNativeApproaches()
    {
        var now=DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var state=Destination(State("Horde"),Node("spf:dock:23"),2521,now);
        var snapshot=Position(Node("spf:dock:22"),1412,now);
        var plan=LocalNavigationPlanner.Build(state,snapshot,now);
        Assert.True(plan.Complete,plan.Route.Status);
        var crossing=Assert.Single(plan.Route.Legs,leg=>leg.Edge.Mode=="Zeppelin");
        Assert.Equal("spf:dock:22",crossing.From.Id);Assert.Equal("spf:dock:23",crossing.To.Id);
        Assert.DoesNotContain(plan.Route.Legs,leg=>leg.Edge.Faction=="Alliance"||leg.Edge.Id.StartsWith("bound:"));
        Assert.Contains(plan.Paths,pin=>pin.Geometry=="Path");
        Assert.Empty(state.AutomaticAttempts);Assert.Empty(state.NextStepChecks);
    }

    [Fact]
    public void MissingTowerStairsCannotBecomeAnInventedGroundApproach()
    {
        // The pinned source has no dry boarding surface for this tower. Keep the
        // sourced crossing/landmark, but do not manufacture a descent to the town.
        Assert.Null(LocalTerrain.Bundled.Find(Node("spf:dock:3").Position,Node("spf:flight:20").Position));
        Assert.Contains(LocalNavigationPlanner.Travel.Edges,edge=>edge.Mode=="Zeppelin"&&edge.To=="spf:dock:3");
    }

    [Theory]
    [InlineData("1.60.1","71139")]
    [InlineData("1.60.1","71309")]
    [InlineData("1.60.2","90000")]
    [InlineData("1.61.0","90000")]
    public void DarkshoreOriginCanReachSouthshoreAndBundledCrossingsSatisfyContinentCoverage(string version,string build)
    {
        var now=DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var state=Destination(State(),Node("spf:flight:14"),1424,now);
        state.Sections["client"].Data!["version"]=version;state.Sections["client"].Data!["build"]=build;
        state=state with{NavigationNetwork=state.NavigationNetwork! with{ClientKey=SqliteKnowledgeStore.ClientKey(state)!}};
        state.Sections["zone"]=new("available",now,new(){["mapId"]=1439});
        Assert.False(LocalNavigationPlanner.NeedsFactResearch(state,now));
        var plan=LocalNavigationPlanner.Build(state,Position(Node("spf:flight:26"),1439,now),now);
        Assert.True(plan.Complete,plan.Route.Status);
        Assert.Contains(plan.Route.Legs,leg=>leg.Edge.Mode=="Boat"&&leg.To.Id=="spf:dock:17");
        Assert.Contains(MapCatalog.Hierarchy(state).Routes(plan.Paths,1439),pin=>pin.Geometry=="Path");
        Assert.Empty(state.NextStepChecks);Assert.Empty(state.AutomaticAttempts);
    }

    [Fact]
    public void LandmarksAndUsableConnectionsRespectFactionWhileNeutralDocksRemainShared()
    {
        foreach(var faction in new[]{"Alliance","Horde"})
        {
            var state=State(faction) with{NavigationOptions=new(Enabled:false)};
            var opponent=faction=="Alliance"?"Horde":"Alliance";
            var points=LocalNavigationPlanner.Travel.MapPoints!.Concat(TransportMapReferences.MapPoints(state,1455)).ToList();
            Assert.All(points.Where(pin=>pin.Faction==opponent),pin=>Assert.False(MapRelevance.Includes(pin,state)));
            Assert.All(points.Where(pin=>pin.Faction==faction||pin.Faction=="Any"),pin=>Assert.True(MapRelevance.Includes(pin,state)));
            Assert.Equal(2,points.Count(pin=>(pin.Id is "spf:dock:1" or "spf:dock:2")&&MapRelevance.Includes(pin,state)));
            var usable=LocalNavigationPlanner.UsableTravelNodes(state with{NavigationOptions=new()},new HashSet<string>());
            Assert.DoesNotContain(usable,node=>node.Mode=="Flight"||node.Faction==opponent);
            Assert.Contains(usable,node=>node.Mode=="Boat");
            if(faction=="Horde")Assert.Contains(usable,node=>node.Mode=="Zeppelin");
        }
        var unknown=State() with{Sections=new(State().Sections){["character"]=new("available",1000,new())}};
        Assert.All(LocalNavigationPlanner.Travel.MapPoints!.Where(pin=>pin.Faction is "Alliance" or "Horde"),
            pin=>Assert.False(MapRelevance.Includes(pin,unknown)));
        Assert.Empty(TransportMapReferences.MapPoints(State() with{Sections=[]},1439));
    }

    [Fact]
    public void DockRegionsDestinationsAndDirectionsComeFromTheSameSourcedNetwork()
    {
        var state=State();var data=LocalNavigationPlanner.Travel;
        Assert.All(data.MapPoints!,pin=>Assert.True(pin.Valid));
        foreach(var pin in data.MapPoints!.Where(pin=>pin.Category is "Boat" or "Zeppelin"))
        {
            var outgoing=data.Edges.Where(edge=>edge.From==pin.Id).ToList();Assert.NotEmpty(outgoing);
            foreach(var edge in outgoing)
            {
                Assert.Contains(Node(edge.To).Name,pin.Notes);Assert.Equal(pin.SourceUrl,edge.SourceUrl);
                Assert.Empty(edge.Requirements);Assert.True(edge.Seconds>0);
            }
            Assert.False(pin.NextStep);Assert.False(MapRelevance.Includes(pin with{X=.1},state));
        }
        Assert.All(data.MapPoints!.Where(pin=>pin.Name.StartsWith("Auberdine")),pin=>Assert.Equal(1439,pin.MapId));
        Assert.DoesNotContain(data.Edges,edge=>edge.Id.StartsWith("spf:route:295:"));
        Assert.All(data.MapPoints!.Where(pin=>pin.Category=="Portal"),pin=>
        {
            Assert.Equal("Alliance",pin.Faction);Assert.Contains("Destination:",pin.Notes);
            var portal=Assert.Single(data.Edges,edge=>edge.From==pin.Id);
            Assert.Equal("Portal",portal.Mode);Assert.Contains("portal:fixed:",Assert.Single(portal.Requirements));
        });
        var continent=TransportMapReferences.MapPoints(state,1414);
        Assert.Contains(continent,pin=>pin.Id=="spf:dock:10"&&pin.Valid&&MapRelevance.Includes(pin,state));
        Assert.DoesNotContain(TransportMapReferences.MapPoints(state,1448),pin=>pin.Id=="spf:dock:10");
    }

    [Fact]
    public void SelectedBoatAndZeppelinPoiShowEveryDestinationWithoutAdviceOrInference()
    {
        Exception? failure=null;
        var thread=new Thread(()=>
        {
            try
            {
                using var details=new SelectedPoiView(_=>throw new Exception("Selection must remain local.")){Dock=DockStyle.Fill};
                using var form=new Form{Size=new(510,850),Opacity=0,ShowInTaskbar=false};form.Controls.Add(details);form.Show();
                var text=details.Controls.OfType<QuestBriefingPage>().Single().Controls.OfType<WowTextScrollPanel>()
                    .Single().Controls.OfType<QuestBriefingText>().Single();
                foreach(var (id,faction) in new[]{("spf:dock:10","Alliance"),("spf:dock:12","Horde"),("spf:portal:2","Alliance")})
                {
                    var state=State(faction);var pin=LocalNavigationPlanner.Travel.MapPoints!.Single(pin=>pin.Id==id);
                    details.Display(pin,state);Application.DoEvents();
                    Assert.Contains("Destinations from here:",text.Text);
                    foreach(var edge in LocalNavigationPlanner.Travel.Edges.Where(edge=>edge.From==id))Assert.Contains(Node(edge.To).Name,text.Text);
                    Assert.Single(details.ReferenceLinks);Assert.Empty(state.AutomaticAttempts);
                    if(Environment.GetEnvironmentVariable("AZEROTHAICOMPANION_UI_PREVIEW") is {} output)
                    {
                        Directory.CreateDirectory(output);using var bitmap=new Bitmap(form.Width,form.Height);
                        form.DrawToBitmap(bitmap,new(Point.Empty,bitmap.Size));bitmap.Save(Path.Combine(output,id.Replace(':','-')+"-details.png"));
                    }
                }
            }
            catch(Exception error){failure=error;}
        });
        thread.SetApartmentState(ApartmentState.STA);thread.Start();thread.Join();Assert.Null(failure);
    }
}
