using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class SharedRoutingTests
{
    private const long Now=2000000000;
    private static CharacterState Plan(CharacterState state,int map,MapPoint point,int quest=0,string phase="Objective")
    {
        const string url="https://example.com/retail";
        state=state with { Advice=new(NextSteps:"1. Visit the contact."),AssessedAt=Now };
        return state with {NavigationNetwork=new(RetailAtlas.Client,Now,Now+3600,
            [new("contact","Contact",map,point.X,point.Y,url)],[],[new(1,"contact",quest,phase)],[new("Fixture",url)],
            AdviceFingerprint:NavigationNetworks.Fingerprint(state.Advice.NextSteps))};
    }

    [Fact]
    public void MissingRetailOriginHasNoUnboundedOrCrossWorldFallback()
    {
        var state=RetailTests.State();
        var terrain=RouteSources.Terrain(state);
        var region=Assert.Single(RetailRoads.For(state,37)!.Regions);
        var empty=region.At(3749,6224).Position;
        var far=terrain.World(37,empty)!;
        Assert.Null(region.Nearest(empty,true));
        Assert.Empty(region.NearbyStarts(empty,null,region.At(4167,6214),default));
        var end=terrain.World(37,region.At(4167,6214).Position)!;
        Assert.Null(terrain.FindOriginApproach(far,end,default));
        Assert.Null(terrain.FindOriginApproach(far,end with { Map=1 },default));
        Assert.Throws<OperationCanceledException>(()=>terrain.FindOriginApproach(far,end,new(true)));
        Assert.Null(terrain.FindOriginApproach(end,far,default));
        Assert.True(terrain.MissingOriginSurface(far));
        Assert.False(terrain.MissingOriginSurface(far with {Map=-1}));
        var plan=LocalNavigationPlanner.Build(Plan(state,37,region.At(4167,6214).Position),
            new(37,"Forest",empty,null,Now,[],""),Now);
        Assert.True(plan.BlockedByOriginFloor);
        Assert.Empty(plan.Route.Legs);
        Assert.False(plan.Complete);
    }

    [Fact]
    public async Task RetailMissingSurfaceRecoversOnFreshMovementWithoutCompletingTheStop()
    {
        var state=RetailTests.State();
        var region=Assert.Single(RetailRoads.For(state,37)!.Regions);
        state=Plan(state,37,region.At(3800,6224).Position);
        var initial=new PlayerMapSnapshot(37,"Forest",region.At(3749,6224).Position,null,Now,[],"");
        var moved=initial with {Position=region.At(3765,6224).Position,ObservedAt=Now+5};
        using var session=new LocalNavigationSession();
        async Task<NavigationPresentation> WaitFor(PlayerMapSnapshot point,long now,Func<NavigationPresentation,bool> ready)
        {
            var until=DateTime.UtcNow.AddSeconds(15);
            NavigationPresentation plan;
            do
            {
                plan=session.Update(state,point,now);
                if (ready(plan)) return plan;
                await Task.Delay(20);
            } while(DateTime.UtcNow<until);
            throw new TimeoutException(plan.Route.Status);
        }
        await WaitFor(initial,Now,p=>p.BlockedByOriginFloor);
        Assert.True(session.Update(state,moved,Now+10).BlockedByOriginFloor);
        var recovered=await WaitFor(moved with {ObservedAt=Now+11},Now+11,p=>p.Paths.Any(pin=>pin.Geometry=="Path"));
        Assert.True(recovered.UnresolvedOriginApproach);
        Assert.False(recovered.Complete);
        Assert.Empty(state.AutomaticAttempts);
    }

    // Adjacent coastal and deep squares in ADT 787260 chunk 231 and ADT 776862 chunk 239.
    [Theory]
    [InlineData(76,5566,2806)]
    [InlineData(224,3453,6770)]
    public void CoastalSwimStopsBeforeTheDeepWaterMask(int map,int x,int y)
    {
        var state=RetailTests.State();
        var roads=RetailRoads.For(state,map)!;
        var frame=Assert.Single(roads.Regions);
        var start=frame.At(x-2,y);
        var limit=frame.At(x,y);
        var deep=frame.At(x+1,y);
        Assert.True(deep.Position.Valid);
        Assert.Equal(0,frame.Data.Value.Flags(x+1,y));
        Assert.Equal(0,frame.Data.Value.Flags(x,y)&4);
        Assert.Empty(roads.Route(start,deep,true));
        var path=roads.Route(start,limit,true);
        Assert.Equal(3,path.Count);
        Assert.All(path,cell=>Assert.True(cell.Water && !cell.Painted));
        var terrain=RouteSources.Terrain(state);
        var walk=Assert.IsType<TerrainWalk>(terrain.Find(terrain.World(map,start.Position)!,
            terrain.World(map,limit.Position)!,default));
        Assert.True(walk.Swimming);
        Assert.Equal(25,walk.Yards,6);
        Assert.Null(RetailRoads.For(RetailTests.State(false),map));
    }

    [Fact]
    public void FormerlyMissingCoastalStartHasAnExactSwimmingPath()
    {
        var state=RetailTests.State();
        var terrain=RouteSources.Terrain(state);
        var frame=Assert.Single(RetailRoads.For(state,37)!.Regions);
        var start=frame.At(3749,6061);
        var end=frame.At(3755,6061);
        Assert.Equal(start,frame.Nearest(start.Position,true));
        var walk=Assert.IsType<TerrainWalk>(terrain.Find(terrain.World(37,start.Position)!,
            terrain.World(37,end.Position)!,default));
        Assert.True(walk.Swimming);
        Assert.False(walk.NearbyStart);
        Assert.Equal(7,walk.Points.Count);
        Assert.Equal(75,walk.Yards,6);
    }

    [Fact]
    public void FreshwaterCrossingUsesBothShoresAndTheSharedSwimmingCost()
    {
        var state=RetailTests.State();
        var roads=RetailRoads.For(state,37)!;
        var frame=Assert.Single(roads.Regions);
        var a=frame.At(3966,6471);
        var b=frame.At(3972,6471);
        Assert.False(a.Water);
        Assert.False(b.Water);
        var path=roads.Route(a,b,true);
        Assert.Equal(7,path.Count);
        Assert.All(path.Skip(1).Take(5),cell=>
        {
            Assert.True(cell.Water);
            Assert.False(cell.Painted);
        });
        Assert.Empty(roads.Route(a,b));
        var terrain=RouteSources.Terrain(state);
        var from=terrain.World(37,a.Position)!;
        var to=terrain.World(37,b.Position)!;
        foreach (var walk in new[]{terrain.Find(from,to,default),terrain.Find(to,from,default)})
        {
            Assert.NotNull(walk);
            Assert.True(walk.Swimming);
            Assert.Equal(16*100d/24,walk.Yards,6);
            Assert.False(walk.NearbyStart);
        }
        var plan=LocalNavigationPlanner.Build(Plan(state,37,b.Position),new(37,"Forest",a.Position,null,Now,[],""),Now);
        Assert.Contains("swimming",plan.LocalRouteNotice);
        Assert.Contains(plan.Route.Legs,leg=>leg.Edge.IncludesSwimming && leg.Edge.Mode=="Walk");
        Assert.DoesNotContain(plan.Route.Legs,leg=>leg.Edge.Mode=="Mount");
        Assert.Contains(plan.Paths,p=>p.Geometry=="Path" && p.Notes?.Contains("swimming")==true);
        Assert.Empty(state.AutomaticAttempts);
    }

    [Fact]
    public void MixedShoreChunksRetainDryCellsAcrossTheTileSeam()
    {
        var state=RetailTests.State();
        var roads=Assert.IsType<RetailRoads>(RetailRoads.For(state,37));
        var region=Assert.Single(roads.Regions);
        // Mainline ADTs 778227 and 778427. All four chunks have liquid, but
        // this row is dry. The neighbouring row in chunk 190 is entirely wet.
        Assert.All(Enumerable.Range(4336,8),x=>Assert.Equal(0,region.Data.Value.Flags(x,6233)));
        var start=region.At(4333,6232);
        var end=region.At(4357,6232);
        var path=roads.Route(start,end,true);
        Assert.Equal(25,path.Count);
        Assert.All(path,cell=>Assert.Equal(6232,cell.Y));
        var terrain=RouteSources.Terrain(state);
        var walk=Assert.IsType<TerrainWalk>(terrain.Find(terrain.World(37,start.Position)!,
            terrain.World(37,end.Position)!,default));
        Assert.False(walk.NearbyStart);
        Assert.False(walk.Swimming);
        Assert.Equal(100,walk.Yards,6);
        Assert.Null(RetailRoads.For(RetailTests.State(false),37));
    }

    [Fact]
    public void VisualPropsAllowContinuousRetailWalksWhileOtherModelsRemainBlocked()
    {
        var state=RetailTests.State();
        var roads=RetailRoads.For(state,37)!;
        var region=Assert.Single(roads.Regions);
        Assert.NotEqual(0,region.Data.Value.Flags(4012,6232));
        Assert.Equal(0,region.Data.Value.Flags(4093,6263));
        var start=region.At(4136,6219);
        var end=region.At(4167,6214);
        Assert.Equal(37,roads.Route(start,end,true).Count);
        var terrain=RouteSources.Terrain(state);
        var walk=Assert.IsType<TerrainWalk>(terrain.Find(terrain.World(37,start.Position)!,
            terrain.World(37,end.Position)!,default));
        Assert.False(walk.NearbyStart);
        var plan=LocalNavigationPlanner.Build(Plan(state,37,end.Position),
            new(37,"Forest",start.Position,null,Now,[],""),Now);
        Assert.False(plan.UnresolvedOriginApproach);
        Assert.Contains(plan.Paths,p=>p.Geometry=="Path" && p.MapId==37);
    }

    [Fact]
    public void RetailLongReturnToAnotherHeightShowsOnlyTheConnectedTailForAnUnknownStart()
    {
        var state=RetailTests.State();
        var terrain=RouteSources.Terrain(state);
        var frame=Assert.Single(RetailRoads.For(state,37)!.Regions);
        var start=frame.At(3767,6421).Position;
        var end=frame.At(3772,6424).Position;
        var origin=terrain.World(37,start)!;
        var goal=terrain.World(37,end)!;
        var walk=Assert.IsType<TerrainWalk>(terrain.Find(origin,goal,default));
        Assert.True(walk.Yards>600);
        Assert.Equal(22.25,terrain.SurfaceHeight(walk.Points[0]));
        Assert.Equal(41,terrain.SurfaceHeight(walk.Points[^1]));
        Assert.Null(terrain.OnwardApproach(origin with {Z=22.25},walk,default));
        Assert.Null(terrain.OnwardApproach(origin with {Map=1},walk,default));
        Assert.Throws<OperationCanceledException>(()=>terrain.OnwardApproach(origin,walk,new(true)));
        var tail=Assert.IsType<TerrainWalk>(terrain.OnwardApproach(origin,walk,default));
        Assert.Equal(walk.Points[^1],tail.Points[^1]);
        Assert.NotEqual(walk.Points[0],tail.Points[0]);
        Assert.InRange(tail.Yards,1,walk.Yards/2);
        Assert.Equal(terrain.Find(tail.Points[0],goal,default)!.Points,tail.Points);
        Assert.Null(terrain.OnwardApproach(origin,tail,default));
        var snapshot=new PlayerMapSnapshot(37,"Forest",start,null,Now,[],"");
        state=Plan(state,37,end);
        var plan=LocalNavigationPlanner.Build(state,snapshot,Now);
        Assert.True(plan.UnresolvedOriginApproach,plan.Route.Status);
        Assert.False(plan.Complete);
        Assert.True(plan.Route.Conditional);
        Assert.Contains("uncertain",plan.LocalRouteNotice);
        var actual=Assert.Single(plan.Route.Legs,leg=>leg.Edge.Mode=="Walk");
        Assert.Equal(tail.Yards/7,actual.Edge.Seconds,6);
        Assert.Equal(terrain.OnMap(tail.Points[0],37)!.Value.Point,actual.Edge.ShapePoints[0]);
        var measured=LocalNavigationPlanner.Build(state,snapshot with {WorldHeight=22.25},Now);
        Assert.False(measured.UnresolvedOriginApproach);
        Assert.Equal(walk.Yards/7,Assert.Single(measured.Route.Legs,leg=>leg.Edge.Mode=="Walk").Edge.Seconds,6);
        Assert.Empty(state.AutomaticAttempts);
    }

    [Fact]
    public void MeasuredHeightsConstrainBothRetailEndpointsAndNeverAuthorizeAnotherSurface()
    {
        var state=RetailTests.State();
        var terrain=RouteSources.Terrain(state);
        var frame=Assert.Single(RetailRoads.For(state,37)!.Regions);
        var start=frame.At(4100,6190).Position;
        var end=frame.At(4131,6194).Position;
        var a=terrain.World(37,start)!;
        var b=terrain.World(37,end)!;
        Assert.Equal(94.75,frame.Data.Value.Height(4100,6190));
        Assert.Null(frame.Data.Value.Height(4102,6192));
        var measured=a with {Z=94.8397};
        Assert.NotNull(terrain.Find(measured,b,default));
        Assert.NotNull(terrain.Find(b,measured,default));
        foreach (var height in new[]{-100d,300d,double.NaN,double.PositiveInfinity})
        {
            var otherFloor=a with {Z=height};
            Assert.Null(terrain.Find(otherFloor,b,default));
            Assert.Null(terrain.Find(b,otherFloor,default));
            Assert.Null(terrain.FindOriginApproach(otherFloor,b,default));
            Assert.Null(terrain.FindQuestAreaApproach(otherFloor,b,default));
        }
        var snapshot=new PlayerMapSnapshot(37,"Forest",start,null,Now,[],""){WorldHeight=300};
        var plan=LocalNavigationPlanner.Build(Plan(state,37,end),snapshot,Now);
        Assert.False(plan.Complete);
        Assert.DoesNotContain(plan.Paths,p=>p.Geometry=="Path");
        Assert.NotNull(terrain.Find(a,b,default));
    }

    [Fact]
    public void DirectionalSlopeConnectsTheWestAndSouthWithoutCrossingTheSteepFaces()
    {
        var state=RetailTests.State();
        var roads=RetailRoads.For(state,37)!;
        var frame=Assert.Single(roads.Regions);
        // ADT 778027, chunks 80 and 96. Relief across all corners exceeds
        // 2.5 yards. Only the west and south triangles pass in both cells.
        foreach (var (x,y) in new[]{(4100,6190),(4101,6192)})
        {
            Assert.Equal(9,frame.Data.Value.Flags(x,y));
            Assert.NotEqual(0,frame.Data.Value.Flags(x-1,y)&4);
            Assert.Equal(0,frame.Data.Value.Flags(x,y-1)&8);
            var turn=roads.Route(frame.At(x-1,y),frame.At(x,y+1),true);
            Assert.Equal(3,turn.Count);
            Assert.Equal(frame.At(x,y),turn[1]);
        }
        var terrain=RouteSources.Terrain(state);
        var start=terrain.World(37,frame.At(4098,6190).Position)!;
        var goal=terrain.World(37,frame.At(4131,6194).Position)!;
        var walk=Assert.IsType<TerrainWalk>(terrain.Find(start,goal,default));
        Assert.False(walk.NearbyStart);
        Assert.False(walk.Swimming);
        Assert.Equal(38,walk.Points.Count);
        Assert.Equal(37*100d/24,walk.Yards,6);
    }

    [Theory]
    [InlineData(4253,6229,4293,6224)]
    [InlineData(4100,6209,4132,6211)]
    [InlineData(4090,6207,4123,6211)]
    public void RetailNearbyStartDrawsOnlyConnectedCellsAndPreservesTheDestination(int x,int y,int u,int v)
    {
        var state=RetailTests.State();
        var terrain=RouteSources.Terrain(state);
        var region=Assert.Single(RetailRoads.For(state,37)!.Regions);
        var start=region.At(x,y).Position;
        var end=region.At(u,v).Position;
        var origin=terrain.World(37,start)!;
        var goal=terrain.World(37,end)!;
        Assert.Null(terrain.Find(origin,goal,default));
        Assert.Null(terrain.FindOriginApproach(origin with {Z=50},goal,default));
        Assert.Null(terrain.FindQuestAreaApproach(goal,origin with {Z=50},default));
        var walk=Assert.IsType<TerrainWalk>(terrain.FindOriginApproach(origin,goal,default));
        Assert.True(walk.NearbyStart);
        var first=walk.Points[0];
        Assert.InRange(Math.Sqrt(Math.Pow(first.X-origin.X,2)+Math.Pow(first.Y-origin.Y,2)),1,80);
        Assert.Equal(goal.X,walk.Points[^1].X,6);
        Assert.Equal(goal.Y,walk.Points[^1].Y,6);
        // Several roots change queue order among equally cheap turns.
        // Verify both complete chains against the grid, including every edge.
        int CheckedCost(TerrainWalk candidate)
        {
            Assert.Equal(first,candidate.Points[0]);
            Assert.Equal(walk.Points[^1],candidate.Points[^1]);
            var cells=candidate.Points.Select(point=>
            {
                var location=terrain.OnMap(point,37)!.Value.Point;
                var cell=Assert.IsType<RetailRoads.Cell>(region.Nearest(location,true));
                Assert.Equal(point.X,terrain.World(37,cell.Position)!.X,6);
                Assert.Equal(point.Y,terrain.World(37,cell.Position)!.Y,6);
                return cell;
            }).ToArray();
            Assert.Equal(cells.Length,cells.Distinct().Count());
            foreach(var (a,b) in cells.Zip(cells.Skip(1)))
            {
                Assert.Equal(1,Math.Abs(a.X-b.X)+Math.Abs(a.Y-b.Y));
                int flags=region.Data.Value.Flags(Math.Min(a.X,b.X),Math.Min(a.Y,b.Y));
                Assert.NotEqual(0,flags & (a.Y==b.Y?4:8));
            }
            Assert.Equal(cells.Skip(1).Sum(c=>c.Water?3:1)*100d/24,candidate.Yards,6);
            return cells.Skip(1).Sum(c=>c.Painted?1:c.Water?6:2);
        }
        var direct=Assert.IsType<TerrainWalk>(terrain.Find(first,goal,default));
        Assert.False(terrain.MissingOriginSurface(first));
        var z=Assert.IsType<double>(terrain.SurfaceHeight(first));
        var measured=Assert.IsType<TerrainWalk>(terrain.FindOriginApproach(origin with {Z=z},goal,default));
        Assert.True(measured.NearbyStart);
        Assert.True(IRouteTerrain.MatchesHeight(terrain.SurfaceHeight(measured.Points[0])!.Value,z,terrain.SurfaceUncertainty));
        Assert.Equal(walk.Points[^1],measured.Points[^1]);
        Assert.Equal(CheckedCost(walk),CheckedCost(direct));
        Assert.Equal(walk.Yards,direct.Yards,6);
        state=Plan(state,37,end);
        var plan=LocalNavigationPlanner.Build(state,new(37,"Forest",start,null,Now,[],""),Now);
        Assert.True(plan.UnresolvedOriginApproach,plan.Route.Status);
        Assert.False(plan.Complete);
        Assert.True(plan.Route.Conditional);
        Assert.Contains("nearby",plan.LocalRouteNotice);
        Assert.Contains(plan.Paths,p=>p.Geometry=="Path" && p.MapId==37);
        Assert.Empty(state.AutomaticAttempts);
    }

    [Theory]
    [InlineData(4100,6209,4132,6211)]
    [InlineData(4090,6207,4123,6211)]
    public void RetailObjectiveApproachStopsShortAndPreservesTheOriginalPin(int x,int y,int u,int v)
    {
        var state=RetailTests.State();
        var terrain=RouteSources.Terrain(state);
        var region=Assert.Single(RetailRoads.For(state,37)!.Regions);
        var start=region.At(u,v).Position;
        var end=region.At(x,y).Position;
        var origin=terrain.World(37,start)!;
        var goal=terrain.World(37,end)!;
        Assert.Null(terrain.Find(origin,goal,default));
        Assert.Null(terrain.FindQuestAreaApproach(origin,terrain.World(37,region.At(4253,6229).Position)!,default));
        Assert.Null(terrain.FindQuestAreaApproach(origin,goal with {Map=1},default));
        Assert.Throws<OperationCanceledException>(()=>terrain.FindQuestAreaApproach(origin,goal,new(true)));
        var walk=Assert.IsType<TerrainWalk>(terrain.FindQuestAreaApproach(origin,goal,default));
        Assert.False(walk.NearbyStart);
        Assert.Equal(origin.X,walk.Points[0].X,6);
        Assert.Equal(origin.Y,walk.Points[0].Y,6);
        var last=walk.Points[^1];
        Assert.InRange(Math.Sqrt(Math.Pow(last.X-goal.X,2)+Math.Pow(last.Y-goal.Y,2)),1,40);
        Assert.Equal(walk.Yards,terrain.Find(origin,last,default)!.Yards,6);
        var plan=LocalNavigationPlanner.Build(Plan(state,37,end,901),new(37,"Forest",start,null,Now,[],""),Now);
        Assert.True(plan.UnresolvedApproach,plan.Route.Status);
        Assert.False(plan.UnresolvedOriginApproach);
        Assert.False(plan.Complete);
        Assert.Equal(0,plan.Route.CompletedStops);
        Assert.Contains(plan.Paths,p=>p.RouteDestination && p.X==end.X && p.Y==end.Y);
        Assert.Contains(plan.Paths,p=>p.Geometry=="Path" && p.MapId==37);
        foreach(var exact in new[]{Plan(state,37,end),Plan(state,37,end,901,"TurnIn")})
            Assert.False(LocalNavigationPlanner.Build(exact,new(37,"Forest",start,null,Now,[],""),Now).UnresolvedApproach);
    }

    [Fact]
    public void RetailMiddleWalkRequiresSeparatedPatchesAndLeavesBothEndsOpen()
    {
        var state=RetailTests.State();
        var terrain=RouteSources.Terrain(state);
        var frame=Assert.Single(RetailRoads.For(state,37)!.Regions);
        var start=frame.At(4098,6256).Position;
        var end=frame.At(4100,6209).Position;
        var a=terrain.World(37,start)!;
        var b=terrain.World(37,end)!;
        Assert.Null(terrain.BetweenAreas(a,b with {Z=1},default));
        Assert.Null(terrain.BetweenAreas(a with {Z=1},b,default));
        Assert.Null(terrain.BetweenAreas(a,b with {Map=1},default));
        Assert.Null(terrain.BetweenAreas(a,a with {X=a.X+120},default));
        var walk=Assert.IsType<TerrainWalk>(terrain.BetweenAreas(a,b,default));
        Assert.True(walk.NearbyStart);
        static double Gap(TerrainPoint p,TerrainPoint q)=>Math.Sqrt(Math.Pow(p.X-q.X,2)+Math.Pow(p.Y-q.Y,2));
        Assert.InRange(Gap(a,walk.Points[0]),1,80);
        Assert.InRange(Gap(b,walk.Points[^1]),1,40);
        Assert.Equal(walk.Yards,terrain.Find(walk.Points[0],walk.Points[^1],default)!.Yards,6);
        var plan=LocalNavigationPlanner.Build(Plan(state,37,end,901),new(37,"Forest",start,null,Now,[],""),Now);
        Assert.True(plan.UnresolvedApproach,plan.Route.Status);
        Assert.True(plan.UnresolvedOriginApproach);
        Assert.False(plan.Complete);
        Assert.Equal(0,plan.Route.CompletedStops);
        Assert.Contains("both ends",plan.LocalRouteNotice);
        Assert.Contains(plan.Paths,p=>p.Geometry=="Path" && p.MapId==37);
    }

    [Fact]
    public void AutomaticWalkUsesSameGridAsRetailPreview()
    {
        var state=RetailTests.State();
        Assert.True(RouteSources.Available(state));
        var region=Assert.Single(RetailRoads.For(state,37)!.Regions);
        var a=region.At(4321,6399);
        var b=region.At(4032,6298);
        state=Plan(state,37,b.Position);
        var plan=LocalNavigationPlanner.Build(state,new(37,"Forest",a.Position,null,Now,[],""),Now);
        Assert.True(plan.Route.CompletedStops==1,plan.Route.Status);
        Assert.Contains(plan.Paths,p=>p.Geometry=="Path"&&p.MapId==37);
        Assert.All(plan.Sources,s=>Assert.DoesNotContain("Forever",s.Title,StringComparison.OrdinalIgnoreCase));
        Assert.True(plan.Route.Conditional);
        Assert.Empty(state.AutomaticAttempts);
        state.Sections["client"].Data!["build"]="71587";
        Assert.False(RouteSources.Available(state));
        Assert.Empty(LocalNavigationPlanner.Build(state,new(37,"Forest",a.Position,null,Now,[],""),Now).Paths);
    }

    [Fact]
    public void WalkFlightWalkUsesCharacterEvidenceAndCurrentBudget()
    {
        var state=RetailTests.State();
        var data=RouteSources.Travel(state);
        var terrain=RouteSources.Terrain(state);
        var nodes=data.Nodes.ToDictionary(n=>n.Id);
        // Locate an actual connected sample beside each terminal in the pinned Retail grid.
        (int Map,MapPoint Point)? Approach(LocalTravelNode node)
        {
            if(terrain.OnMap(node.Position) is not {} mapped)return null;
            var map=RetailRoads.For(state,mapped.Map)!;
            var cell=map.Nearest(mapped.Point,true);
            if(cell is null || node.Position.Z is not {} height ||
                cell.Region.Data.Value.Height(cell.X,cell.Y) is not {} surface ||
                !IRouteTerrain.MatchesHeight(surface,height,RetailRoads.Grid.HeightUncertainty))return null;
            var frame=cell.Region;
            foreach(var dx in new[]{-6,6})
            {
                if(!frame.Contains(cell.X+dx,cell.Y))continue;
                int left=Math.Min(cell.X,cell.X+dx);
                if(Enumerable.Range(left,6).All(x=>(frame.Data.Value.Flags(x,cell.Y)&4)!=0))
                    return (mapped.Map,frame.At(cell.X+dx,cell.Y).Position);
            }
            return null;
        }
        foreach(var edge in data.Edges.Where(e=>e.Mode=="Flight"&&!e.RequiresQuote))
        {
            var a=nodes[edge.From];
            var b=nodes[edge.To];
            if(a.Position.Map!=b.Position.Map||Math.Abs(a.Position.X-b.Position.X)<1000||
                Approach(a) is not {} start||Approach(b) is not {} goal)continue;
            state=Plan(state,goal.Map,goal.Point);
            state.Sections["character"].Data!["moneyCopper"]=5000;
            state=state with{TravelKnowledge=new(RetailAtlas.Client,[
                new(a.Id,a.Name,start.Map,false,Now,"TaxiWindow"),new(b.Id,b.Name,goal.Map,false,Now,"TaxiWindow")],
                [new(a.Id,b.Id,123,Now,TravelEvidence.FareContext(state),RetailAtlas.Client)])};
            var origin=new PlayerMapSnapshot(start.Map,"Origin",start.Point,null,Now,[],"");
            var plan=LocalNavigationPlanner.Build(state,origin,Now);
            Assert.Equal(new[]{"Walk","Flight","Walk"},plan.Route.Legs.Where(l=>!l.Edge.LocalJoin).Select(l=>l.Edge.Mode));
            Assert.Equal(123,plan.Route.CostCopper);
            Assert.Contains("Flight",plan.Text);
            Assert.Contains(TransportDirections.For(plan,state,Now).MapNotes!,note=>note.Mode=="Flight");
            state.Sections["character"].Data!["moneyCopper"]=100;
            var poor=LocalNavigationPlanner.Build(state,origin,Now);
            Assert.DoesNotContain(poor.Route.Legs,l=>l.Edge.Mode=="Flight");
            return;
        }
        Assert.Fail("No eligible Retail flight with linked walking approaches.");
    }

    [Fact]
    public void EligibilityDoesNotCrossGamesOrGrantQuestAndFactionAccess()
    {
        var state=RetailTests.State();
        var data=RouteSources.Travel(state);
        Assert.NotSame(data,RouteSources.Travel(RetailTests.State(false)));
        var restricted=data.Edges.First(e=>e.Mode=="Portal"&&e.Quest>0&&e.Faction=="Alliance");
        state.Sections["character"].Data!["level"]=90;
        bool Allowed()=>LocalNavigationPlanner.EligibleEdges(state,Now,NavigationPlanner.Access(state,Now)).Contains(restricted);
        Assert.False(Allowed());
        state.Sections["character"].Data!["faction"]="Alliance";
        Assert.False(Allowed());
        state.Sections["completedQuests"]=new("available",Now,new(){["historicalCompletedIds"]=new System.Text.Json.Nodes.JsonArray(restricted.Quest)});
        Assert.True(Allowed());
        state.Sections["character"].Data!["faction"]="Horde";
        Assert.False(Allowed());
    }

    [Fact]
    public async Task DisplaySelectsLocalRouteAndDiscardsItOnProductSwitch()
    {
        using var display=new NavigationDisplay(useLocal:true);
        var state=RetailTests.State();
        var region=Assert.Single(RetailRoads.For(state,37)!.Regions);
        state=Plan(state,37,region.At(4032,6298).Position);
        var snapshot=new PlayerMapSnapshot(37,"Forest",region.At(4321,6399).Position,null,Now,[],"");
        var result=display.Update(state,snapshot,Now).Active;
        for(int i=0;i<200 && result.Paths.Count==0;i++)
        {
            await Task.Delay(20);
            result=display.Update(state,snapshot,Now).Active;
        }
        Assert.True(result.LocalDirections && result.Paths.Any(p=>p.Geometry=="Path"),result.Route.Status);
        Assert.Contains("Walk",result.Text);
        var switched=display.Update(RetailTests.State(false),snapshot,Now).Active;
        Assert.Empty(switched.Paths);
        Assert.DoesNotContain(switched.Sources,s=>s.Url==RetailTerrain.Source);
    }

    [Fact]
    public void MountedSegmentRequiresKnownAbilityAndMatchingLocalCells()
    {
        var state=RetailTests.State();
        var region=Assert.Single(RetailRoads.For(state,37)!.Regions);
        var start=region.At(4321,6399);
        var end=region.At(4322,6399);
        state=Plan(state,37,end.Position);
        var network=state.NavigationNetwork!;
        var url=network.Sources.Single().Url;
        network.Nodes.Add(new("start","Start",37,start.Position.X,start.Position.Y,url));
        network.Edges.Add(new("ride","start","contact","Mount",.3,0,"Any",["spell:42"],
            [start.Position,end.Position],url,"Sourced ride",GeometryKind:"Road"));
        var origin=new PlayerMapSnapshot(37,"Forest",start.Position,null,Now,[],"");
        Assert.Contains(LocalNavigationPlanner.Build(state,origin,Now).Route.Legs,l=>l.Edge.Mode=="Walk");
        state.Sections["spells"]=new("available",Now,new(){["known"]=System.Text.Json.Nodes.JsonNode.Parse("""[{"spellId":42}]""")});
        Assert.Contains(LocalNavigationPlanner.Build(state,origin,Now).Route.Legs,l=>l.Edge.Mode=="Mount");
    }

    [Fact]
    public void RetailQuestOnlyPortalsRequireCompletionEvenWithDepartureAccess()
    {
        var state=RetailTests.State();
        var edges=RouteSources.Travel(state).Edges.Where(e=>e.Mode=="Portal" && e.Faction=="Any" && e.Quest>0).ToList();
        Assert.NotEmpty(edges);
        var access=edges.SelectMany(e=>e.Requirements).ToHashSet();
        foreach(var edge in edges)
        {
            state.Sections.Remove("completedQuests");
            state.Sections["quests"]=new("available",Now,new()
                {["active"]=new System.Text.Json.Nodes.JsonArray(new System.Text.Json.Nodes.JsonObject {["id"]=edge.Quest})});
            Assert.DoesNotContain(edge,LocalNavigationPlanner.EligibleEdges(state,Now,access));
            state.Sections.Remove("quests");
            state.Sections["completedQuests"]=new("available",Now,new()
                {["historicalCompletedIds"]=new System.Text.Json.Nodes.JsonArray(edge.Quest)});
            Assert.Contains(edge,LocalNavigationPlanner.EligibleEdges(state,Now,NavigationPlanner.Access(state,Now)));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FlightApproachStopsBeforeUnverifiedBoardingAndRequiresAnEligibleRide(bool middle)
    {
        var state=RetailTests.State();
        state.Sections["character"].Data!["faction"]="Alliance";
        var terrain=RouteSources.Terrain(state);
        var data=RouteSources.Travel(state);
        var nodes=data.Nodes.ToDictionary(n=>n.Id);
        var edge=data.Edges.First(e=>e.Mode=="Flight" && !e.RequiresQuote &&
            nodes[e.From].Position is {} a && nodes[e.To].Position is {} b &&
            a.Map==b.Map && Math.Abs(a.X-b.X)>1000 &&
            terrain.MissingFlightApproach(a with {Z=null},a) &&
            terrain.FindFlightApproach(a with {Y=a.Y+100,Z=null},a,default)?.NearbyStart==middle);
        var station=nodes[edge.From].Position;
        var from=terrain.OnMap(station)!.Value;
        var to=terrain.OnMap(nodes[edge.To].Position)!.Value;
        state=Plan(state,to.Map,to.Point);
        var start=station with {Y=station.Y+100,Z=null};
        var origin=terrain.OnMap(start)!.Value;
        var snapshot=new PlayerMapSnapshot(origin.Map,"Origin",origin.Point,null,Now,[],"");
        Assert.Null(terrain.FindFlightApproach(start,station with {Z=null},default));
        Assert.Null(terrain.FindFlightApproach(start,station with {Z=station.Z+10000},default));
        Assert.Null(terrain.FindFlightApproach(start,station with {Map=-1},default));
        Assert.False(LocalNavigationPlanner.Build(state,snapshot,Now).UnresolvedApproach);
        state=state with {TravelKnowledge=new(RetailAtlas.Client,[
            new(edge.From,"Departure",from.Map,false,Now,"TaxiWindow"),
            new(edge.To,"Arrival",to.Map,false,Now,"TaxiWindow")],[])};
        var plan=LocalNavigationPlanner.Build(state,snapshot,Now);
        Assert.True(plan.UnresolvedApproach,plan.Route.Status);
        Assert.False(plan.Complete);
        Assert.True(plan.Route.Conditional);
        Assert.Equal(0,plan.Route.CompletedStops);
        var leg=Assert.Single(plan.Route.Legs);
        Assert.Equal("Walk",leg.Edge.Mode);
        Assert.Contains(plan.Paths,p=>p.Geometry=="Path");
        Assert.Contains("flight master",plan.LocalRouteNotice);
        Assert.Equal(middle,plan.UnresolvedOriginApproach);
        if(middle) Assert.Contains("middle of the walk",plan.LocalRouteNotice);
        var progress=new LocalRouteProgress();
        progress.Reset(plan);
        var reached=progress.Apply(state,snapshot with {MapId=leg.To.MapId,Position=leg.To.Position},Now,true);
        Assert.Empty(reached.Route.Legs);
        Assert.False(reached.TravelProgress!.AtAction);
        Assert.False(reached.Complete);
        Assert.Equal(0,reached.Route.CompletedStops);
    }

    [Fact]
    public void MissingRetailTaxiSurfaceAllowsOnlyConditionalLearnedDeparture()
    {
        var state=RetailTests.State();
        state.Sections["character"].Data!["faction"]="Alliance";
        var terrain=RouteSources.Terrain(state);
        var data=RouteSources.Travel(state);
        var nodes=data.Nodes.ToDictionary(n=>n.Id);
        var edge=data.Edges.First(e=>e.Mode=="Flight" && !e.RequiresQuote &&
            nodes[e.From].Position is {} a && nodes[e.To].Position is {} b &&
            a.Map==b.Map && Math.Abs(a.X-b.X)>1000 &&
            terrain.MissingFlightApproach(a with {Z=null},a) &&
            terrain.OnMap(a with {X=a.X+25},terrain.OnMap(a)!.Value.Map)!=null);
        var station=nodes[edge.From].Position;
        var from=terrain.OnMap(station)!.Value;
        var to=terrain.OnMap(nodes[edge.To].Position)!.Value;
        state=Plan(state,to.Map,to.Point);
        var origin=terrain.OnMap(station with {X=station.X+1},from.Map)!.Value;
        var snapshot=new PlayerMapSnapshot(origin.Map,"Origin",origin.Point,null,Now,[],"");
        Assert.False(terrain.MissingFlightApproach(station,station));
        Assert.False(terrain.MissingFlightApproach(station with {Map=-1,Z=null},station));
        Assert.DoesNotContain(LocalNavigationPlanner.Build(state,snapshot,Now).Route.Legs,l=>l.Edge.Mode=="Flight");
        state=state with {TravelKnowledge=new(RetailAtlas.Client,[
            new(edge.From,"Departure",from.Map,false,Now,"TaxiWindow"),
            new(edge.To,"Arrival",to.Map,false,Now,"TaxiWindow")],[])};
        var plan=LocalNavigationPlanner.Build(state,snapshot,Now);
        Assert.True(plan.UnresolvedOriginApproach,plan.Route.Status);
        Assert.False(plan.Complete);
        Assert.True(plan.Route.Conditional);
        Assert.Equal("Flight",plan.Route.Legs[0].Edge.Mode);
        Assert.Equal(edge.From,plan.Route.Legs[0].From.Id);
        Assert.Empty(plan.Route.Legs[0].Edge.ShapePoints);
        Assert.Equal(-1,plan.Route.CostCopper);
        Assert.Contains("flight master",plan.LocalRouteNotice);
        var outside=terrain.OnMap(station with {X=station.X+25},from.Map)!.Value;
        var distant=LocalNavigationPlanner.Build(state,snapshot with {Position=outside.Point},Now);
        Assert.DoesNotContain("flight master",distant.LocalRouteNotice??"");
        var measured=LocalNavigationPlanner.Build(state,snapshot with {WorldHeight=station.Z+100},Now);
        Assert.DoesNotContain(measured.Route.Legs,l=>l.Edge.Mode=="Flight");
    }

    [Theory]
    [InlineData("Boat")]
    [InlineData("Zeppelin")]
    [InlineData("Tram")]
    [InlineData("Portal")]
    [InlineData("Flight")]
    public void NativeSolverUsesEligibleRetailTransport(string mode)
    {
        var state=RetailTests.State();
        state.Sections["character"].Data!["faction"]="Alliance";
        var data=RouteSources.Travel(state);
        var terrain=RouteSources.Terrain(state);
        var nodes=data.Nodes.ToDictionary(n=>n.Id);
        var edge=data.Edges.First(e=>e.Mode==mode && e.Faction is "Any" or "Alliance" &&
            e.MinimumLevel==0 && e.Quest==0 && !e.RequiresQuote &&
            (mode!="Flight" || nodes[e.From].Position.Map==nodes[e.To].Position.Map
             && Math.Abs(nodes[e.From].Position.X-nodes[e.To].Position.X)>500));
        var from=terrain.OnMap(nodes[edge.From].Position)!.Value;
        var to=terrain.OnMap(nodes[edge.To].Position)!.Value;
        state=Plan(state,to.Map,to.Point);
        if(mode=="Flight")
        {
            Assert.DoesNotContain(edge,LocalNavigationPlanner.EligibleEdges(state,Now,NavigationPlanner.Access(state,Now)));
            state=state with {TravelKnowledge=new(RetailAtlas.Client,[
                new(edge.From,"Departure",from.Map,false,Now,"TaxiWindow"),
                new(edge.To,"Arrival",to.Map,false,Now,"TaxiWindow")],[])};
        }
        Assert.Contains(edge,LocalNavigationPlanner.EligibleEdges(state,Now,NavigationPlanner.Access(state,Now)));
        var plan=LocalNavigationPlanner.Build(state,new(from.Map,"Origin",from.Point,null,Now,[],""),Now);
        Assert.True(plan.Route.Legs.Any(l=>l.Edge.Mode==mode),mode+" / "+plan.Route.Status+" / "+plan.Text);
        Assert.All(plan.Route.Legs.Where(l=>l.Edge.Mode==mode),l=>Assert.Empty(l.Edge.ShapePoints));
        if(mode=="Flight")
        {
            Assert.Equal(-1,plan.Route.CostCopper);
            Assert.Contains("fare unknown",plan.Route.Status);
        }
    }
}
