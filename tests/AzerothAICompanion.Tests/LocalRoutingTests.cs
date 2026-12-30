using AzerothAICompanion.Core;
using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace AzerothAICompanion.Tests;

public sealed class LocalRoutingTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void NarrowOneWayCrossingNeedsCellEvidenceEvenWhenMissingFromEntranceTables(bool connected)
    {
        var stream=new MemoryStream();
        using(var zip=new ZipArchive(stream,ZipArchiveMode.Create,true))
        for(int tile=0;tile<2;tile++)
        {
            using var writer=new BinaryWriter(zip.CreateEntry($"0/{tile}.bin").Open());
            writer.Write(1);writer.Write(4);writer.Write(0);
            writer.Write(new byte[]{1,0,1,0});
            writer.Write(new byte[]{1,0,tile==0&&connected?(byte)1:(byte)0,0});
            writer.Write(new byte[4+4*sizeof(float)]);
            writer.Write(0);writer.Write(0);
        }
        stream.Position=0;
        using var terrain=new LocalTerrain(stream,new(1,LocalTerrain.Client,"fixture",LocalTerrain.Source,
            [new(1,0,0,0,3200d/3,1600d/3)],[new(0,0,0,2,1,2,1)]));
        var start=new TerrainPoint(0,400d/3,400d/3);
        var end=start with{X=start.X+800};
        Assert.Throws<OperationCanceledException>(()=>terrain.Find(start,end,new(true)));
        var walk=terrain.Find(start,end);
        if(connected)Assert.Equal(800,walk!.Yards,6);
        else Assert.Null(walk);
        Assert.Null(terrain.Find(end,start));
    }

    [Fact]
    public void FartherPierCanServeAStopBehindDisconnectedDocks()
    {
        const long now=2000000000;
        const string url="https://example.com/port";
        const int size=64,count=size*size;
        const double cell=1600d/3/size;
        TerrainPoint At(int x)=>new(0,(x+.5)*cell,cell/2);
        var stream=new MemoryStream();
        using(var zip=new ZipArchive(stream,ZipArchiveMode.Create,true))
        using(var writer=new BinaryWriter(zip.CreateEntry("0/0.bin").Open()))
        {
            var surfaces=new byte[count];
            var moves=new byte[count];
            surfaces[9*size]=1;
            surfaces[50*size]=1;
            for(var x=10;x<=26;x++)
            {
                surfaces[x*size]=1;
                if(x<26)moves[x*size]=1;
            }
            writer.Write(1);writer.Write(count);writer.Write(0);
            writer.Write(surfaces);writer.Write(moves);writer.Write(new byte[count]);
            writer.Write(new byte[count*sizeof(float)]);
            writer.Write(0);writer.Write(0);
        }
        stream.Position=0;
        using var terrain=new LocalTerrain(stream,new(1,LocalTerrain.Client,"fixture",LocalTerrain.Source,
            [new(1,0,0,0,1600d/3,1600d/3)],[new(0,0,0,1,1,size,1)]));
        var nodes=new List<LocalTravelNode>{new("arrival","Landing",At(50),Mode:"Boat")};
        var edges=new List<LocalTravelEdge>();
        // Both groups have enough neighbours to exclude a reverse candidate
        // from the initial four closest points. Only the second group connects.
        for(var i=0;i<9;i++)
        {
            var id="pier:"+i;
            nodes.Add(new(id,id,At(i<4?9:26),Mode:"Boat"));
            edges.Add(new("boat:"+i,id,"arrival","Boat",60,0,"Any",[]));
        }
        using var scope=PublicNavigationData.Use(new(terrain,new(LocalTerrain.Client,nodes,edges),
            new(LocalTerrain.Client,now,[],[],[]),new(1,LocalTerrain.Client,"fixture",url,now,[],new(url,"",now),[])));
        var state=ContextMerger.Apply(null,ContextTests.Update()) with
            {Advice=new(NextSteps:"1. Visit the port."),AssessedAt=now};
        var end=terrain.OnMap(At(50))!.Value.Point;
        state=state with {NavigationNetwork=new(LocalTerrain.Client,now,now+3600,
            [new("port","Port",1,end.X,end.Y,url)],[],[new(1,"port")],[new("Fixture",url)],
            AdviceFingerprint:NavigationNetworks.Fingerprint(state.Advice.NextSteps))};
        var plan=LocalNavigationPlanner.Build(state,new(1,"Origin",terrain.OnMap(At(10))!.Value.Point,null,now,[],""),now);
        var ride=Assert.Single(plan.Route.Legs,l=>l.Edge.Mode=="Boat");
        Assert.Equal(terrain.OnMap(At(26))!.Value.Point,ride.From.Position);
        Assert.Equal(1,plan.Route.CompletedStops);
        Assert.Empty(state.AutomaticAttempts);
    }

    [Fact]
    public void CityStreetHintProducesOnlyAnApproachForTheReviewedBuild()
    {
        using var baseline=PublicNavigationData.Use(null);
        const long now=2000000000;
        const string url="https://example.com/fixture";
        var state=ContextMerger.Apply(null,ContextTests.Update()) with
            {Advice=new(NextSteps:"1. Visit the contact."),AssessedAt=now};
        var terrain=LocalTerrain.Bundled;
        var start=new MapPoint(.37026,.26647);
        var end=new MapPoint(.40526,.26647);
        var from=terrain.World(1453,start)!;
        var goal=terrain.World(1453,end)!;
        Assert.Null(RouteSources.StreetApproach(state,terrain,from,goal,[],default));
        state.Sections["client"].Data!["build"]="71619";
        state=state with {NavigationNetwork=new(SqliteKnowledgeStore.ClientKey(state)!,now,now+3600,
            [new("contact","Contact",1453,end.X,end.Y,url)],[],[new(1,"contact")],[new("Fixture",url)],
            AdviceFingerprint:NavigationNetworks.Fingerprint(state.Advice.NextSteps))};
        var plan=LocalNavigationPlanner.Build(state,new(1453,"City",start,null,now,[],""),now);
        Assert.Contains(plan.Sources,c=>c.Url==ForeverApproaches.Source);
        Assert.True(plan.UnresolvedApproach);
        Assert.False(plan.Complete);
        Assert.Equal(0,plan.Route.CompletedStops);
        Assert.Contains(plan.Paths,p=>p.RouteDestination && p.X==end.X && p.Y==end.Y);
        var leg=Assert.Single(plan.Route.Legs);
        var last=terrain.World(leg.To.MapId,leg.To.Position)!;
        Assert.InRange(Math.Sqrt(Math.Pow(last.X-goal.X,2)+Math.Pow(last.Y-goal.Y,2)),1,80);
        Assert.Contains(plan.Paths,p=>p.Geometry=="Path");
        Assert.Empty(state.AutomaticAttempts);
    }

    [Fact]
    public void AssessmentBoundaryUsesOnlyMatchingCitedPinsWithoutChangingResearch()
    {
        const long now=2000000000;
        const string url="https://example.com/fixture";
        var state=ContextMerger.Apply(null,ContextTests.Update());
        var pin=new MapPoi("target",1453,"Contact","Custom",.45,.52,"Fixture",url,NextStep:true);
        var receipt=new Receipt(1,state.CharacterId,state.SessionId,"batch",state.Version,now,"Answer",
            [new("Source",url)],true,MapPins:[pin],Purpose:RequestPurpose.Assessment);
        var entry=new ResearchKnowledge(SqliteKnowledgeStore.ClientKey(state)!,now+1,now+1+604800,pin,
            OwnerCharacterId:state.CharacterId);
        state=state with {AssessedAt=now,AssessedVersion=state.Version,AssessedSections=state.Sections,
            LastAdviceBatchId="batch",Receipts=new(){["batch"]=new("",receipt)},Research=[entry],AdviceMapPins=[pin]};
        Assert.Single(ResearchMapPins.ForLocalPlan(state,now));
        Assert.Equal(now+1,state.Research.Single().ResearchedAt);
        Assert.Empty(ResearchMapPins.ForLocalPlan(state,now-1));
        Assert.Empty(ResearchMapPins.ForLocalPlan(state,entry.ExpiresAt));
        Assert.Empty(ResearchMapPins.ForLocalPlan(state with {Research=[entry with {ClientKey="other"}]},now));
        Assert.Empty(ResearchMapPins.ForLocalPlan(state with {AdviceMapPins=[pin with {X=.46}]},now));
        Assert.Empty(ResearchMapPins.ForLocalPlan(state with {Receipts=new(){["batch"]=new("",receipt with {Sources=[]})}},now));
        Assert.Single(ResearchMapPins.ForLocalPlan(state,now+1));
    }
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void NearbyStartSkipsDisconnectedCellsAndLeavesTheInitialGapOpen(bool isolated)
    {
        const int size=64,count=size*size;
        const double cell=1600d/3/size;
        TerrainPoint At(int x)=>new(0,(x+.5)*cell,cell/2);
        var stream=new MemoryStream();
        using(var zip=new ZipArchive(stream,ZipArchiveMode.Create,true))
        using(var writer=new BinaryWriter(zip.CreateEntry("0/0.bin").Open()))
        {
            var surfaces=new byte[count];var moves=new byte[count];
            if(isolated)surfaces[size]=1;
            surfaces[9*size]=1; // Closer, but disconnected from the one-way path.
            surfaces[17*size]=1; // Equally disconnected at the far end.
            for(var x=10;x<=16;x++)
            {
                surfaces[x*size]=1;
                if(x<16)moves[x*size]=1;
            }
            writer.Write(1);writer.Write(count);writer.Write(0);
            writer.Write(surfaces);writer.Write(moves);writer.Write(new byte[count]);
            writer.Write(new byte[count*sizeof(float)]);
            writer.Write(0);writer.Write(0);
        }
        stream.Position=0;
        using var terrain=new LocalTerrain(stream,new(1,LocalTerrain.Client,"fixture",LocalTerrain.Source,
            [new(1,0,0,0,1600d/3,1600d/3)],[new(0,0,0,1,1,size,1)]));
        Assert.Null(terrain.Find(At(1),At(16)));
        var path=terrain.FindOriginApproach(At(1),At(16),default);
        Assert.NotNull(path);Assert.True(path.NearbyStart);
        Assert.Equal(At(10).X,path.Points[0].X,8);
        Assert.Equal(At(16).X,path.Points[^1].X,8);
        Assert.Equal(6*cell,path.Yards,8);
        Assert.Null(terrain.FindOriginApproach(At(0),At(16),default));
        Assert.Null(terrain.FindOriginApproach(At(1) with{Z=80},At(16),default));
        Assert.Null(terrain.FindQuestAreaApproach(At(16),At(1),default));
        // No incoming path to the exact cell. Stop at the nearest reachable
        // neighbour in the forward direction and never reverse the lane.
        Assert.Null(terrain.Find(At(10),At(18)));
        var approach=terrain.FindDestinationApproach(At(10),At(18),default);
        Assert.NotNull(approach);
        Assert.Equal(At(16).X,approach.Points[^1].X,8);
        Assert.Null(terrain.FindDestinationApproach(At(16),At(10),default));
        Assert.Null(terrain.FindDestinationApproach(At(10),At(22),default));
        Assert.Null(terrain.FindDestinationApproach(At(10),At(18) with{Z=80},default));
    }

    private static LocalTerrain ReleaseTerrain()
    {
        using var input=GameFiles.Open("PublicReferences.bundle.zip")!;
        using var bundle=new ZipArchive(input,ZipArchiveMode.Read);
        var name=bundle.Entries.Single(entry=>entry.FullName.EndsWith("/world-navigation.zip",StringComparison.Ordinal)).FullName;
        using var metadata=bundle.GetEntry(name.Replace("world-navigation.zip","manifest.json",StringComparison.Ordinal))!.Open();
        var manifest=JsonSerializer.Deserialize<TerrainManifest>(metadata,Protocol.Json)!;
        using var source=bundle.GetEntry(name)!.Open();var bytes=new MemoryStream();source.CopyTo(bytes);bytes.Position=0;
        return new(bytes,manifest);
    }

    [Theory]
    [InlineData(.634969294)]
    [InlineData(.625)]
    public void LongWalkFromCity(double x)
    {
        using var scope=PublicNavigationData.Use(null);
        const long now=2000000000;const string url="https://example.com/fixture";
        var state=ContextMerger.Apply(null,ContextTests.Update()) with{
            Advice=new(NextSteps:"1. Visit the contact."),AssessedAt=now};
        state=state with{NavigationNetwork=new(LocalTerrain.Client,now,now+3600,
            [new("contact","Contact",1418,.509,.622,url)],[],[new(1,"contact")],[new("Fixture",url)],
            AdviceFingerprint:NavigationNetworks.Fingerprint(state.Advice.NextSteps))};
        var snapshot=new PlayerMapSnapshot(1453,"City",new(x,.720824718),null,now,[],"");
        var plan=LocalNavigationPlanner.Build(state,snapshot,now);
        Assert.True(plan.UnresolvedOriginApproach,plan.Route.Status);
        Assert.False(plan.Complete);
        Assert.Null(plan.NextStop);
        Assert.Contains(plan.Paths,p=>p.Geometry=="Path");
        Assert.Empty(plan.Route.Legs[0].Edge.ShapePoints);
        Assert.Empty(state.AutomaticAttempts);
        var progress=new LocalRouteProgress();progress.Reset(plan);
        state=state with{MapObservation=new("available",now,new(){["mapId"]=1418,
            ["worldSize"]=new JsonObject{["width"]=4000,["height"]=3000}})};
        var destination=new PlayerMapSnapshot(1418,"Destination",new(.509,.622),null,now,[],"");
        Assert.Contains(progress.Apply(state,destination,now,false).Paths,p=>p.Geometry=="Path");
        var arrived=progress.Apply(state,destination,now,true);
        Assert.DoesNotContain(arrived.Paths,p=>p.Geometry=="Path");
        Assert.Contains(arrived.Paths,p=>p.RouteDestination);
        Assert.False(arrived.TravelProgress!.AtAction);
        Assert.Empty(state.NextStepChecks);
        using var terrain=ReleaseTerrain();
        var origin=terrain.World(snapshot.MapId!.Value,snapshot.Position!)!;
        var target=terrain.World(1418,new(.509,.622))!;
        var path=terrain.FindOriginApproach(origin,target,default);
        Assert.NotNull(path);
        Assert.NotEqual(origin with {Z=null},path.Points[0] with {Z=null});
    }
    [Fact]
    public void CloseStackedStopsUseTheShortDirectedWalkWithoutDetouringThroughALaterContact()
    {
        using var scope=PublicNavigationData.Use(null);
        const long now=2000000000;const string url="https://example.com/fixture";
        var state=ContextMerger.Apply(null,ContextTests.Update()) with{
            Advice=new(NextSteps:"1. Visit the first contact.\n2. Visit the second contact."),AssessedAt=now};
        state=state with{NavigationNetwork=new(LocalTerrain.Client,now,now+3600,
            [new("first","First contact",2521,.430247,.432337,url),new("later","Second contact",2521,.464584,.388652,url)],
            [],[new(1,"first"),new(2,"later")],[new("Fixture",url)],
            AdviceFingerprint:NavigationNetworks.Fingerprint(state.Advice.NextSteps))};
        var snapshot=new PlayerMapSnapshot(2521,"Island",new(.432254,.437187),null,now,[],"");
        var plan=LocalNavigationPlanner.Build(state,snapshot,now);
        Assert.Equal(2,plan.Route.RequestedStops);
        Assert.True(plan.UnresolvedOriginApproach);
        Assert.True(plan.UnresolvedApproach);
        Assert.True(plan.Route.Conditional);
        Assert.False(plan.Complete);
        Assert.Equal(0,plan.Route.CompletedStops);
        var leg=Assert.Single(plan.Route.Legs,l=>l.Edge.HasGroundGeometry);
        Assert.InRange(leg.Edge.Seconds,1,5);
        Assert.DoesNotContain("Second contact",plan.Text);
        Assert.Contains("both ends",plan.LocalRouteNotice);
        Assert.Empty(state.NextStepChecks);
        Assert.Empty(state.AutomaticAttempts);
    }

    [Fact]
    public void TwoUncertainFloorsKeepOnlyTheDirectedMiddleWithoutAServiceDetour()
    {
        using var scope=PublicNavigationData.Use(null);
        const long now=2000000000;const string url="https://example.com/fixture";
        var state=ContextMerger.Apply(null,ContextTests.Update()) with{
            Advice=new(NextSteps:"1. Visit the contact."),AssessedAt=now};
        state=state with{NavigationNetwork=new(LocalTerrain.Client,now,now+3600,
            [new("contact","Contact",1453,.742398,.59151,url)],[],[new(1,"contact")],[new("Fixture",url)],
            AdviceFingerprint:NavigationNetworks.Fingerprint(state.Advice.NextSteps))};
        var snapshot=new PlayerMapSnapshot(1453,"City",new(.659,.710),null,now,[],"");
        var plan=LocalNavigationPlanner.Build(state,snapshot,now);
        Assert.True(plan.UnresolvedOriginApproach);Assert.True(plan.UnresolvedApproach);
        Assert.False(plan.Complete);Assert.Null(plan.NextStop);Assert.Equal(0,plan.Route.CompletedStops);
        var walk=Assert.Single(plan.Route.Legs,l=>l.Edge.HasGroundGeometry);
        Assert.InRange(walk.Edge.Seconds,1,55);
        Assert.Contains("Both floors",plan.LocalRouteNotice);
        Assert.Contains("1. Contact",plan.Text);
        Assert.Contains("final approach",plan.Text);
        Assert.Empty(state.AutomaticAttempts);
    }

    [Theory]
    [InlineData(.659,.710)]
    [InlineData(.660,.713)]
    public void CityRoundTripUsesShortDirectedApproachesAndDrawsOnlyTheOutboundWalk(double x,double y)
    {
        using var scope=PublicNavigationData.Use(null);
        const long now=2000000000;const string url="https://example.com/route";
        var state=ContextMerger.Apply(null,ContextTests.Update()) with{
            Advice=new(NextSteps:"1. Visit the farm.\n2. Return to the city."),AssessedAt=now};
        state=state with{NavigationNetwork=new(LocalTerrain.Client,now,now+3600,
            [new("farm","Farm",1429,.3395,.5716,url),new("shop","Shop",1453,.660096,.74086,url)],
            [],[new(1,"farm"),new(2,"shop")],[new("Fixture",url)],
            AdviceFingerprint:NavigationNetworks.Fingerprint(state.Advice.NextSteps))};
        var snapshot=new PlayerMapSnapshot(1453,"City",new(x,y),null,now,[],"");
        var plan=LocalNavigationPlanner.Build(state,snapshot,now);
        Assert.True(plan.UnresolvedOriginApproach);Assert.True(plan.UnresolvedApproach);
        Assert.False(plan.Complete);Assert.Null(plan.NextStop);
        var walks=plan.Route.Legs.Where(l=>l.Edge.HasGroundGeometry).ToList();
        Assert.Equal(2,walks.Count);
        Assert.Contains("2. Shop",plan.Text);
        Assert.Contains("final approach",plan.Text);
        Assert.All(walks,l=>Assert.InRange(l.Edge.Seconds,1,110));
        Assert.Contains(plan.Paths,p=>p.RouteEdgeId==walks[0].Edge.Id);
        Assert.DoesNotContain(plan.Paths,p=>p.RouteEdgeId==walks[1].Edge.Id);
        var progress=new LocalRouteProgress();progress.Reset(plan);
        var shown=progress.Apply(state,snapshot,now,true);
        Assert.DoesNotContain(shown.Paths,p=>p.RouteEdgeId==walks[1].Edge.Id);
        Assert.Empty(state.NextStepChecks);Assert.Empty(state.AutomaticAttempts);
    }

    [Fact]
    public void MeasuredLowerFloorRetainsItsDirectedWalk()
    {
        using var scope=PublicNavigationData.Use(null);
        var terrain=LocalTerrain.Current;
        var origin=terrain.World(1453,new(.678,.718))! with{Z=60};
        var endpoint=LocalNavigationPlanner.Travel.Nodes.Single(n=>n.Id=="spf:flight:2");
        var walk=terrain.Find(origin,endpoint.Position)!;
        Assert.True(walk.Yards>1000);
        Assert.Null(terrain.OnwardApproach(origin,walk,default));
        Assert.NotNull(terrain.OnwardApproach(origin with{Z=null},walk,default));
    }

    [Fact]
    public void CityWalkToHarbourAvoidsSouthernDetour()
    {
        using var scope=PublicNavigationData.Use(null);
        var terrain=LocalTerrain.Current;
        var dock=LocalNavigationPlanner.Travel.Nodes.Single(node=>node.Id=="spf:dock:25");
        var start=terrain.World(1453,new(.636,.375))!;
        var path=terrain.Find(start,dock.Position)??terrain.FindOriginApproach(start,dock.Position,default);
        Assert.NotNull(path);
        var split=terrain.SplitDetour(path,default);
        Assert.True(split.HasValue);
        var (before,after)=split.Value;
        Assert.Equal(path.Points[0],before.Points[0]);
        Assert.Equal(path.Points[^1],after.Points[^1]);
        Assert.NotEqual(before.Points[^1],after.Points[0]);
        Assert.True(before.Yards+after.Yards<900);
        Assert.All(before.Points.Concat(after.Points),p=>Assert.True(terrain.OnMap(p,1453)!.Value.Point.Y<.65));
        Assert.Null(terrain.SplitDetour(after,default));
    }
    [Fact]
    public void LearnedFlightCanEndWithAnUnresolvedDestinationApproach()
    {
        var now=DateTimeOffset.UtcNow.ToUnixTimeSeconds();const string url="https://example.com/destination";
        var state=ContextMerger.Apply(null,ContextTests.Update()) with{Advice=new(NextSteps:"1. Visit Destination."),AssessedAt=now};
        state=state with{NavigationNetwork=new(LocalTerrain.Client,now,now+3600,
            [new("goal","Destination",1453,.486,.491,url)],[],[new(1,"goal")],[new("Source",url)],
            AdviceFingerprint:NavigationNetworks.Fingerprint(state.Advice.NextSteps))};
        state.Sections["character"]=new("available",now,new(){["faction"]="Alliance",["classToken"]="PALADIN",["moneyCopper"]=10000});
        state.Sections["travel"]=new("partial",now,new(){["flights"]=JsonSerializer.SerializeToNode(new[]{
            new FlightObservation("flight:2","City",1453,false,now,"TaxiWindow"),
            new FlightObservation("flight:12","Darkshire",1431,false,now,"TaxiWindow")},Protocol.Json)});
        var snapshot=new PlayerMapSnapshot(1431,"Area",new(.7404,.4492),null,now,[],"");
        var plan=LocalNavigationPlanner.Build(state,snapshot,now);
        var flight=Assert.Single(plan.Route.Legs,leg=>leg.Edge.Mode=="Flight");
        Assert.Equal("flight:12",flight.From.AccessToken);
        Assert.Equal("flight:2",flight.To.AccessToken);
        Assert.True(plan.UnresolvedApproach);
        Assert.Equal(0,plan.Route.CompletedStops);
        Assert.True(plan.Route.HasUnknownFare);
        Assert.Contains(plan.Route.Legs.SkipWhile(l=>l!=flight),l=>l.Edge.HasGroundGeometry);
        Assert.Null(plan.Hearthstone);
    }
    [Fact]
    public void NativeLakeshireToDarkshireFlightNeedsLearnedAccessButNoFareQuote()
    {
        var now=DateTimeOffset.UtcNow.ToUnixTimeSeconds();const string url="https://example.com/destination";
        var state=ContextMerger.Apply(null,ContextTests.Update()) with{Advice=new(NextSteps:"1. Visit Destination."),AssessedAt=now};
        state=state with{NavigationNetwork=new(LocalTerrain.Client,now,now+3600,
            [new("goal","Destination",1431,.719,.464,url)],[],[new(1,"goal")],[new("Source",url)],
            AdviceFingerprint:NavigationNetworks.Fingerprint(state.Advice.NextSteps))};
        state.Sections["character"]=new("available",now,new(){["faction"]="Alliance",["classToken"]="PALADIN",["moneyCopper"]=10000});
        state.Sections["travel"]=new("partial",now,new(){["flights"]=JsonSerializer.SerializeToNode(new[]{
            new FlightObservation("flight:5","Lakeshire",1433,false,now,"TaxiWindow"),
            new FlightObservation("flight:12","Darkshire",1431,false,now,"TaxiWindow")},Protocol.Json)});
        var before=JsonSerializer.Serialize(state,Protocol.Json);
        var snapshot=new PlayerMapSnapshot(1433,"Redridge Mountains",new(.228,.470),null,now,[],"");
        var plan=LocalNavigationPlanner.Build(state,snapshot,now);
        var flight=Assert.Single(plan.Route.Legs,leg=>leg.Edge.Mode=="Flight");
        Assert.Equal("flight:5",flight.From.AccessToken);Assert.Equal("flight:12",flight.To.AccessToken);
        Assert.Equal(-1,plan.Route.CostCopper);Assert.Equal(-1,flight.Edge.CostCopper);Assert.True(plan.Route.HasUnknownFare);
        Assert.Equal(1,plan.Route.CompletedStops);Assert.NotEmpty(plan.Paths);
        var directions=TransportDirections.For(plan,state,now).Text;
        Assert.Contains("Fly to Darkshire",directions);Assert.DoesNotContain("Fare:",directions);Assert.DoesNotContain("fare unknown",plan.Text);
        Assert.DoesNotContain("-1 copper",plan.Text);Assert.Equal(before,JsonSerializer.Serialize(state,Protocol.Json));
        Assert.Empty(state.AutomaticAttempts);
    }

    private static LocalTerrain Grid(bool ambiguousFloor=false,byte groundLayer=255,bool connectedFloor=false)
    {
        var stream=new MemoryStream();
        using(var zip=new ZipArchive(stream,ZipArchiveMode.Create,true))
        using(var writer=new BinaryWriter(zip.CreateEntry("0/0.bin").Open()))
        {
            writer.Write(1);writer.Write(4);writer.Write(ambiguousFloor?1:0);
            writer.Write(new byte[]{1,1,1,1});writer.Write(new byte[]{1,0,connectedFloor?(byte)6:(byte)4,0});
            writer.Write(new byte[]{ambiguousFloor?groundLayer:(byte)0,0,0,0});
            for(var i=0;i<4;i++)writer.Write(0f);
            if(ambiguousFloor){writer.Write((ushort)0);writer.Write((byte)1);writer.Write(10f);}
            writer.Write(ambiguousFloor?(connectedFloor?2:1):0);
            if(ambiguousFloor){writer.Write(4);writer.Write(128L);}
            if(ambiguousFloor&&connectedFloor){writer.Write(2);writer.Write(1L);}
            writer.Write(0);
        }
        stream.Position=0;
        return new(stream,new(1,LocalTerrain.Client,"fixture",LocalTerrain.Source,
            [new(1,0,0,0,1600d/3,1600d/3)],[new(0,0,0,1,1,2,1)]));
    }
    [Fact]
    public async Task DisabledNativePathfindingReturnsNoRouteAndCancelsAnInFlightSearch()
    {
        var state=ContextMerger.Apply(null,ContextTests.Update());
        var disabled=state with{NavigationOptions=new(Enabled:false)};
        var snapshot=new PlayerMapSnapshot(1431,"Duskwood",new(.739389,.446821),null,1000,[],"");
        var direct=LocalNavigationPlanner.Build(disabled,snapshot,1000);
        Assert.Empty(direct.Paths);Assert.Empty(direct.Route.Legs);Assert.Empty(direct.Text);
        Assert.Equal("Pathfinding disabled.",direct.Route.Status);
        Assert.False(LocalNavigationPlanner.NeedsFactResearch(disabled,1000));
        var started=new TaskCompletionSource();var cancelled=new TaskCompletionSource();var calls=0;
        using var session=new LocalNavigationSession((_,_,_,token)=>
        {
            Interlocked.Increment(ref calls);started.TrySetResult();
            using var registration=token.Register(()=>cancelled.TrySetResult());
            token.WaitHandle.WaitOne(TimeSpan.FromSeconds(5));token.ThrowIfCancellationRequested();
            return new(NavigationRoute.Empty("Unexpected completion"),[],"",[]);
        });
        Assert.Empty(session.Update(disabled,snapshot,1000).Paths);Assert.Equal(0,calls);
        session.Update(state,snapshot,1000);await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var hidden=session.Update(disabled,snapshot,1001);
        await cancelled.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Empty(hidden.Paths);Assert.Empty(hidden.Text);Assert.Equal(1,calls);
    }
    [Fact]
    public void DirectedTerrainFollowsEveryAllowedBendAndCannotReverseOrInventDiagonal()
    {
        using var terrain=Grid();var a=new TerrainPoint(0,400d/3,400d/3);var b=new TerrainPoint(0,400,400);
        var path=terrain.Find(a,b)!;Assert.Equal(3,path.Points.Count);
        Assert.Equal(1600d/3,path.Yards,6);Assert.Null(terrain.Find(b,a));
        Assert.Equal(400,path.Points[1].X);Assert.Equal(400d/3,path.Points[1].Y,6);
    }
    [Fact]
    public void AmbiguousGroundDoesNotGuessAnInteriorFloorWithoutSupportedHeight()
    {
        using var terrain=Grid(true);var a=new TerrainPoint(0,400d/3,400d/3);var b=new TerrainPoint(0,400,400);
        Assert.Null(terrain.Find(a,b));Assert.NotNull(terrain.Find(a with{Z=10},b));
        Assert.Null(terrain.Find(a with{Z=5},b));
    }
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(255)]
    public void OutdoorGroundLabelsCannotChooseAnUnknownFloorOrSnapPastIt(byte groundLayer)
    {
        using var terrain=Grid(true,groundLayer);
        var a=new TerrainPoint(0,400d/3,400d/3);var b=new TerrainPoint(0,400,400);
        Assert.True(terrain.HasAmbiguousFloor(a));Assert.False(terrain.HasAmbiguousFloor(b));
        Assert.Null(terrain.Find(a,b));Assert.Null(terrain.Find(b,a));
        var known=terrain.Find(a with{Z=10},b);
        Assert.NotNull(known);Assert.Equal(10,known.Points[0].Z);
        // A successful height-specific cache entry must not make a later 2D request usable.
        Assert.Null(terrain.Find(a,b));
    }
    [Fact]
    public void LocallyConnectedSlopingSurfacesKeepTheirVerifiedCommonWalkingApproach()
    {
        using var terrain=Grid(true,0,connectedFloor:true);
        var a=new TerrainPoint(0,400d/3,400d/3);var b=new TerrainPoint(0,400,400);
        Assert.False(terrain.HasAmbiguousFloor(a));Assert.NotNull(terrain.Find(a,b));
        Assert.NotNull(terrain.Find(a with{Z=10},a with{Z=0}));
        Assert.NotNull(terrain.Find(a with{Z=0},a with{Z=10}));
    }
    [Fact]
    public void AmbiguousCityStreetKeepsTheVerifiedOnwardPathWithoutChoosingThePlayersFloor()
    {
        using var scope=PublicNavigationData.Use(null);
        const long now=2000000000;
        var endpoint=LocalNavigationPlanner.Travel.Nodes.Single(node=>node.Id=="spf:dock:25");
        var point=LocalTerrain.Current.OnMap(endpoint.Position,1453)!.Value.Point;
        var state=ContextMerger.Apply(null,ContextTests.Update()) with{Advice=new(NextSteps:"1. Visit the harbour."),AssessedAt=now};
        state=state with{NavigationNetwork=new(LocalTerrain.Client,now,now+3600,
            [new(endpoint.Id,endpoint.Name,1453,point.X,point.Y,endpoint.SourceUrl)],[],[new(1,endpoint.Id)],
            [new("Public endpoint",endpoint.SourceUrl)],AdviceFingerprint:NavigationNetworks.Fingerprint(state.Advice.NextSteps))};
        var snapshot=new PlayerMapSnapshot(1453,"Stormwind City",new(.643,.379),null,now,[],"");
        var before=JsonSerializer.Serialize(state,Protocol.Json);
        var plan=LocalNavigationPlanner.Build(state,snapshot,now);
        Assert.Contains(plan.Paths,pin=>pin.Geometry=="Path");Assert.True(plan.UnresolvedOriginApproach);
        Assert.True(plan.WalkingGap);
        Assert.True(plan.Route.Conditional);
        var gap=Assert.Single(plan.Route.Legs,leg=>leg.Edge.Id=="gap");
        Assert.True(gap.Edge.LocalJoin);Assert.Empty(gap.Edge.ShapePoints);
        Assert.DoesNotContain(plan.Paths,p=>p.RouteEdgeId==gap.Edge.Id);
        Assert.False(plan.Complete);Assert.False(plan.NeedsResearch);Assert.Null(plan.NextStop);
        Assert.Contains("gap",GuidanceStatus.For(state,plan,now));
        Assert.Contains("Research navigation",GuidanceStatus.For(state,plan with{WalkingGap=false,NeedsResearch=true},now));
        var join=Assert.Single(plan.Route.Legs,leg=>leg.From.Id=="local:position");
        Assert.Empty(join.Edge.ShapePoints);Assert.True(join.Edge.LocalJoin);
        var actual=plan.Route.Legs.First(leg=>leg.Edge.HasGroundGeometry);
        Assert.NotEqual(snapshot.Position,actual.Edge.ShapePoints[0]);
        Assert.Equal(before,JsonSerializer.Serialize(state,Protocol.Json));
    }
    [Fact]
    public void DistantStackedDestinationKeepsItsMarkerAndEndsTheWalkNearby()
    {
        using var baseline=PublicNavigationData.Use(null);
        const long now=2000000000;
        const string url="https://example.com/fixture";
        var origin=new PlayerMapSnapshot(1431,"Area",new(.7404,.4492),null,now,[],"");
        using var terrain=ReleaseTerrain();
        var client=terrain.ReferenceMetadata.ClientKey;
        using var scope=PublicNavigationData.Use(new(terrain,LocalNavigationPlanner.Travel,
            new(client,now,[],[],[]),new(1,client,"fixture",url,now,[],new(url,"",now),[])));
        var from=terrain.World(1431,origin.Position!)!;
        var to=terrain.World(1453,new(.486,.492))!;
        Assert.True(terrain.HasAmbiguousFloor(from));
        Assert.True(terrain.HasAmbiguousFloor(to));
        Assert.Null(terrain.Find(from,to));
        Assert.Null(terrain.FindDestinationApproach(from,to with{Map=1},default));
        Assert.Null(terrain.FindDestinationApproach(from,to with{Z=500},default));
        Assert.Throws<OperationCanceledException>(()=>terrain.FindDestinationApproach(from,to,new(true)));

        var state=ContextMerger.Apply(null,ContextTests.Update()) with{Advice=new(NextSteps:"1. Visit Destination."),AssessedAt=now};
        state=state with{NavigationNetwork=new(LocalTerrain.Client,now,now+3600,
            [new("goal","Destination",1453,.486,.492,url)],[],[new(1,"goal")],[new("Source",url)],
            AdviceFingerprint:NavigationNetworks.Fingerprint(state.Advice.NextSteps))};
        var before=JsonSerializer.Serialize(state,Protocol.Json);
        var plan=LocalNavigationPlanner.Build(state,origin,now);
        Assert.True(plan.UnresolvedOriginApproach,plan.Route.Status);
        Assert.True(plan.UnresolvedApproach);
        Assert.False(plan.Complete);
        Assert.True(plan.Route.Conditional);
        Assert.Equal(0,plan.Route.CompletedStops);
        Assert.Contains("Walking option",GuidanceStatus.For(state,plan,now));
        var leg=Assert.Single(plan.Route.Legs);
        Assert.Equal("Walk",leg.Edge.Mode);
        Assert.Contains(plan.Paths,p=>p.Geometry=="Path");
        Assert.Equal(1453,Assert.Single(plan.Paths,p=>p.RouteDestination).MapId);
        double Distance(NavigationNode n,TerrainPoint p)
        {
            var point=terrain.World(n.MapId,n.Position)!;
            return Math.Sqrt(Math.Pow(point.X-p.X,2)+Math.Pow(point.Y-p.Y,2));
        }
        Assert.InRange(Distance(leg.From,from),0.01,80);
        Assert.InRange(Distance(leg.To,to),0.01,10);
        var progress=new LocalRouteProgress();
        progress.Reset(plan);
        var atEnd=progress.Apply(state,new(leg.To.MapId,"Area",leg.To.Position,null,now+1,[],""),now+1,true);
        Assert.False(atEnd.TravelProgress!.AtAction);
        Assert.Null(atEnd.NextStop);
        Assert.Empty(state.AutomaticAttempts);
        Assert.Equal(before,JsonSerializer.Serialize(state,Protocol.Json));
    }

    [Fact]
    public void AmbiguousOriginRetainsDestinationEvidenceWithoutResearchOrCompletion()
    {
        using var scope=PublicNavigationData.Use(null);
        const long now=2000000000;const string url="https://example.com/destination";
        var state=ContextMerger.Apply(null,ContextTests.Update()) with{Advice=new(NextSteps:"1. Visit Destination."),AssessedAt=now};
        state=state with{NavigationNetwork=new(LocalTerrain.Client,now,now+3600,
            [new("goal","Destination",1426,.524,.368,url)],[],[new(1,"goal")],[new("Source",url)],
            AdviceFingerprint:NavigationNetworks.Fingerprint(state.Advice.NextSteps))};
        var before=JsonSerializer.Serialize(state,Protocol.Json);
        var plan=LocalNavigationPlanner.Build(state,new(1455,"Ironforge",new(.459,.582),null,now,[],""),now);
        Assert.Empty(plan.Route.Legs);
        var marker=Assert.Single(plan.Paths);
        Assert.True(marker.RouteDestination);
        Assert.Equal(1426,marker.MapId);
        Assert.False(plan.Complete);Assert.False(plan.NeedsResearch);
        Assert.Contains("overlapping floors",plan.Route.Status);Assert.Contains("floor is uncertain",plan.LocalRouteNotice);
        Assert.Single(LocalNavigationPlanner.Destinations(state,now));Assert.Empty(state.NextStepChecks);Assert.Empty(state.AutomaticAttempts);
        Assert.Equal(before,JsonSerializer.Serialize(state,Protocol.Json));
    }
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void IronforgeInteriorCannotBeRoutedOverTheMountainWithoutEndpointHeights(bool release)
    {
        LocalTerrain? imported=null;
        try
        {
            if(release)imported=ReleaseTerrain();
            var terrain=imported??LocalTerrain.Bundled;
            var origin=terrain.World(1455,new(.459,.582))!;
            var destination=terrain.World(1426,new(.524,.368))!;
            Assert.True(terrain.HasAmbiguousFloor(origin));Assert.Null(terrain.Find(origin,destination));
            var grounded=terrain.Find(origin with{Z=503},destination with{Z=496});
            Assert.NotNull(grounded);
            Assert.All(grounded.Points,point=>Assert.InRange(point.Z!.Value,460,550));
            Assert.InRange(grounded.Yards,100,1500);
        }
        finally{imported?.Dispose();}
    }
    [Fact]
    public void ExactBuildRoundTripsRegionAndContinentFramesAndFindsRealDarkshireTerrain()
    {
        var terrain=LocalTerrain.Bundled;var p=new MapPoint(.739389,.446821);var a=terrain.World(1431,p)!;
        var roundTrip=terrain.OnMap(a,1431)!.Value;Assert.Equal(p.X,roundTrip.Point.X,10);Assert.Equal(p.Y,roundTrip.Point.Y,10);
        var continent=terrain.OnMap(a)!.Value;Assert.Equal(1415,continent.Map);
        var path=terrain.Find(a,terrain.World(1431,new(.776,.444))!)!;
        Assert.True(path.Points.Count>2);Assert.InRange(path.Yards,100,300);
        Assert.All(path.Points,point=>Assert.NotNull(terrain.OnMap(point,1431)));
        var state=ContextMerger.Apply(null,ContextTests.Update());Assert.True(LocalTerrain.Available(state));
        state.Sections["client"].Data!["build"]="71140";Assert.True(LocalTerrain.Available(state));
    }
    [Fact]
    public void GroundedCurrentBuildDestinationsNeedNoProviderRoadResearchEvenWhenNoRoadEdgesExist()
    {
        var now=DateTimeOffset.UtcNow.ToUnixTimeSeconds();const string url="https://example.com/destination";
        var state=ContextMerger.Apply(null,ContextTests.Update()) with{Advice=new(NextSteps:"1. Visit Destination."),AssessedAt=now};
        state=state with{NavigationNetwork=new(LocalTerrain.Client,now,now+3600,
            [new("goal","Destination",1433,.168,.463,url)],[],[new(1,"goal")],[new("Source",url)],
            AdviceFingerprint:NavigationNetworks.Fingerprint(state.Advice.NextSteps))};
        state=state with{NavigationRefresh=new(MainAdvice.DestinationKey(state),now)};
        Assert.False(LocalNavigationPlanner.NeedsFactResearch(state,now));Assert.Null(AutomaticRefresh.Required(state,now));
        var route=LocalNavigationPlanner.Build(state,new(1431,"Duskwood",new(.739389,.446821),null,now,[],""),now);
        Assert.True(route.Complete);Assert.NotEmpty(route.Paths);Assert.Single(route.Text.Split('\n'));
        Assert.Contains("Destination",route.Text);Assert.Equal(1,route.Route.CompletedStops);
        var walk=route.Route.Legs.Where(leg=>leg.Edge.HasGroundGeometry).SelectMany(leg=>leg.Edge.ShapePoints).ToList();
        Assert.All(route.Paths.Where(pin=>pin.Geometry=="Path").SelectMany(pin=>pin.ShapePoints!),point=>Assert.Contains(point,walk));
        Assert.Null(route.NextStop); // Planning a route cannot confirm arrival or complete a checklist.
        Assert.Empty(state.NextStepChecks);
        var missing=state with{Advice=new(NextSteps:"1. Visit Unknown."),NavigationNetwork=null};
        Assert.True(LocalNavigationPlanner.NeedsFactResearch(missing,now));
        if (EngineFixture.Official)
        {
            var input=EngineFixture.Prompt("navigation");
            Assert.Contains("Never research, return, approximate or repair walking roads",input);Assert.Contains("EULA",input);
        }
    }
    [Fact]
    public void NativeResearchPayloadOmitsCachedWalkingShapesAndPrivateCoordinates()
    {
        var now=DateTimeOffset.UtcNow.ToUnixTimeSeconds();var state=ContextMerger.Apply(null,ContextTests.Update()) with{
            Advice=new(NextSteps:"1. Visit Destination."),Telemetry=new("available",now,new(){["mapId"]=1431,["x"]=.123456,["y"]=.654321})};
        var input=JsonNode.Parse(NavigationRequests.Input(state,now))!;
        Assert.True(input["nativeRouting"]!.GetValue<bool>());Assert.Null(input["cachedNavigationCoverage"]);
        Assert.DoesNotContain("0.123456",input.ToJsonString());Assert.DoesNotContain("0.654321",input.ToJsonString());
    }
    [Fact]
    public async Task RoutineTimestampsCannotStarveLocalWorkAndRefreshCancelsTheCapturedJob()
    {
        var state=ContextMerger.Apply(null,ContextTests.Update());var started=new TaskCompletionSource();var release=new ManualResetEventSlim();var calls=0;
        var cancelled=new TaskCompletionSource();
        using var session=new LocalNavigationSession((captured,snapshot,now,token)=>
        {
            Interlocked.Increment(ref calls);started.TrySetResult();
            try{release.Wait(token);}catch(OperationCanceledException){cancelled.TrySetResult();throw;}
            return new(NavigationRoute.Empty("Finished"),[],captured.CharacterId,[]);
        });
        var position=new PlayerMapSnapshot(1431,"Duskwood",new(.739389,.446821),null,1000,[],"");
        session.Update(state,position,1000);await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var changed=state with{Sections=new(state.Sections){["character"]=state.Sections["character"] with{ObservedAt=1001}}};
        session.Update(changed,position with{ObservedAt=1001},1001);Assert.Equal(1,Volatile.Read(ref calls));
        session.Refresh();await cancelled.Task.WaitAsync(TimeSpan.FromSeconds(5));release.Set();
        var deadline=DateTime.UtcNow.AddSeconds(5);
        var result=session.Update(changed,position,1002);
        while(result.Route.Status!="Finished"&&DateTime.UtcNow<deadline){await Task.Delay(10);result=session.Update(changed,position,1002);}
        Assert.Equal("Finished",result.Route.Status);Assert.Equal(2,calls);Assert.Equal(state.CharacterId,result.Text);
        session.Dispose();session.Dispose();session.Refresh();
        Assert.Equal("Local routing closed.",session.Update(changed,position,1003).Route.Status);
    }
    [Fact]
    public async Task ExplicitLocalRefreshRestoresThePreviousItineraryDuringAssessmentWithoutCompletingIt()
    {
        var now=DateTimeOffset.UtcNow.ToUnixTimeSeconds();const string url="https://example.com/destination";
        var state=ContextMerger.Apply(null,ContextTests.Update()) with{Advice=new(NextSteps:"1. Visit Destination."),AssessedAt=now,
            PendingEvents=[new("fixture",new(1,"quest_accepted","42",now),now)]};
        state=state with{NavigationNetwork=new(LocalTerrain.Client,now,now+3600,
            [new("goal","Destination",1431,.776,.444,url)],[],[new(1,"goal")],[new("Source",url)],
            AdviceFingerprint:NavigationNetworks.Fingerprint(state.Advice.NextSteps))};
        var snapshot=new PlayerMapSnapshot(1431,"Duskwood",new(.739389,.446821),null,now,[],"");
        using var display=new NavigationDisplay(useLocal:true);Assert.Empty(display.Update(state,snapshot,now,false).Progression.Paths);
        display.RefreshLocal(state.CharacterId);var deadline=DateTime.UtcNow.AddSeconds(10);
        var shown=display.Update(state,snapshot,now,false).Progression;
        while(shown.Paths.Count==0&&DateTime.UtcNow<deadline){await Task.Delay(20);shown=display.Update(state,snapshot,now,false).Progression;}
        Assert.NotEmpty(shown.Paths);Assert.True(shown.Retained);Assert.False(shown.DirectionsCurrent);
        Assert.Contains("Previous itinerary",shown.Route.Status);Assert.Null(shown.NextStop);Assert.Null(shown.CompletionKey);
        Assert.Single(state.PendingEvents);Assert.Empty(state.NextStepChecks);Assert.Empty(state.AutomaticAttempts);
        var disabled=display.Update(state with{NavigationOptions=new(Enabled:false)},snapshot,now,false);
        Assert.Empty(disabled.Progression.Paths);Assert.Empty(disabled.Progression.Text);
        Assert.Null(disabled.Chat);Assert.False(disabled.CanDrawProgression);Assert.False(disabled.CanDrawChat);
        var replacement=state with{Advice=new(NextSteps:"1. Visit another destination.")};
        Assert.Empty(display.Update(replacement,snapshot,now,false).Progression.Paths);
    }
}
