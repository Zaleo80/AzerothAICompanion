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
    public void EquivalentCurrentQuestContactsAreAlternativesAndRetainTheChosenPosition()
    {
        var state=RetailTests.State();
        var region=Assert.Single(RetailRoads.For(state,37)!.Regions);
        var start=region.At(4132,6211).Position;
        var blocked=region.At(4100,6209).Position;
        var reachable=region.At(4131,6194).Position;
        MapPoi Pin(string id,MapPoint point)=>new(id,37,"Example","Quest",point.X,point.Y,
            "AI research","https://www.wowhead.com/quest=7",QuestId:7,NextStep:true);
        var a=Pin("first",blocked);
        var b=Pin("second",reachable);
        state=ResearchFixture.Ground(state with{AssessedAt=Now,AdviceMapPins=[a,b],
            Advice=new(NextSteps:"1. Complete [Example](https://www.wowhead.com/quest=7)."),
            Plan=new([new(7,"Example","Objective",1,null,"Example","Current",[])],Now)},Now);
        var stop=Assert.Single(LocalNavigationPlanner.Destinations(state,Now));
        Assert.Equal(blocked,stop.Position);
        Assert.Equal(b,Assert.Single(stop.Alternatives!));
        var plan=LocalNavigationPlanner.Build(state,new(37,"Forest",start,null,Now,[],""),Now);
        Assert.True(plan.Complete,plan.Route.Status);
        Assert.Equal(1,plan.Route.CompletedStops);
        var marker=Assert.Single(plan.Paths,p=>p.RouteDestination);
        Assert.Equal(reachable,new(marker.X,marker.Y));
        Assert.Equal(new[]{a,b},state.AdviceMapPins);
        Assert.Empty(state.AutomaticAttempts);
    }

    [Fact]
    public void UnverifiedIsolatedHillStillHasNoDirectConnection()
    {
        var terrain=RouteSources.Terrain(RetailTests.State());
        var from=terrain.World(10,new(.567,.632))!;
        var to=terrain.World(10,new(.590,.617))!;
        Assert.Null(terrain.Find(from,to,default));
        Assert.Null(terrain.Find(to,from,default));
    }

    [Theory]
    [InlineData(10,.429,.408,.490,.258)]
    [InlineData(10,.810,.451,.200,.587)]
    [InlineData(52,.451,.195,.299,.274)]
    [InlineData(21,.458,.758,.448,.758)]
    public void CardinalCorridorsConnectFixedCellsWithoutMovingEitherEndpoint(int map,double x,double y,double u,double v)
    {
        var state=RetailTests.State();
        var terrain=RouteSources.Terrain(state);
        var from=terrain.World(map,new(x,y))!;
        var to=terrain.World(map,new(u,v))!;
        var path=Assert.IsType<TerrainWalk>(terrain.Find(from,to,default));
        Assert.False(path.NearbyStart || path.NearbyEnd);
        var roads=RetailRoads.For(state,path.PathMapId)!;
        var frame=Assert.Single(roads.Regions,f=>f.World==from.Map && RetailTerrain.Project(f,from)!=null
            && RetailTerrain.Project(f,to)!=null);
        var start=frame.Nearest(RetailTerrain.Project(frame,from)!,true)!;
        var end=frame.Nearest(RetailTerrain.Project(frame,to)!,true)!;
        Assert.Empty(roads.Route(start,end,true));
        Assert.Equal(start.Position.X,RetailTerrain.Project(frame,path.Points[0])!.X,9);
        Assert.Equal(start.Position.Y,RetailTerrain.Project(frame,path.Points[0])!.Y,9);
        Assert.Equal(end.Position.X,RetailTerrain.Project(frame,path.Points[^1])!.X,9);
        Assert.Equal(end.Position.Y,RetailTerrain.Project(frame,path.Points[^1])!.Y,9);
        var grid=frame.Data.Value;
        Assert.True(grid.HasCorridors);
        int extra=0;
        var neighbours=new int[4];
        foreach(var (a,b) in path.Points.Zip(path.Points.Skip(1)))
        {
            const double step=100d/24;
            int Index(double value)=>(int)Math.Round(4095.5-value/step);
            int col=Index(a.Y),row=Index(a.X),next=Index(b.X)*8192+Index(b.Y);
            int count=frame.Neighbours(col,row,neighbours,1,corridors:true);
            Assert.Contains(next,neighbours.Take(count));
            int normal=frame.Neighbours(col,row,neighbours,1);
            if(!neighbours.Take(normal).Contains(next))
            {
                extra++;
                Assert.Equal(0,grid.Flags(col,row)&16);
                Assert.Equal(0,grid.Flags(next%8192,next/8192)&16);
            }
        }
        Assert.True(extra>0);
        int remaining=1;
        Assert.Empty(roads.RouteBetween([start],[end],true,default,ref remaining,useCorridors:true));
        Assert.Equal(0,remaining);
        Assert.Empty(state.AutomaticAttempts);
    }

    [Fact]
    public void FiniteEdgesConnectTheCityWalkAfterAnUnresolvedStart()
    {
        var terrain=RouteSources.Terrain(RetailTests.State());
        var centre=terrain.World(84,new(.5,.5))!;
        var start=centre with {Y=centre.Y+100};
        var end=centre with {Y=centre.Y-100};
        Assert.Null(terrain.Find(start,end,default));
        var walk=Assert.IsType<TerrainWalk>(terrain.FindOriginApproach(start,end,default));
        Assert.True(walk.NearbyStart);
        Assert.False(walk.NearbyEnd);
        Assert.Equal(425,walk.Yards,6);
        Assert.Equal(walk.Yards,terrain.Find(walk.Points[0],walk.Points[^1],default)!.Yards,6);
    }

    [Theory]
    [InlineData(2404,true)]
    [InlineData(85,false)]
    public void SeparateQuestSectionsKeepNearbyEndpointsAndTheMiddleGapOpen(int map,bool nearbyEnd)
    {
        var state=RetailTests.State();
        var terrain=RouteSources.Terrain(state);
        var centre=terrain.World(map,new(.5,.5))!;
        var start=centre with {Y=centre.Y+100};
        var end=centre with {Y=centre.Y-100};
        Assert.Null(terrain.Find(start,end,default));
        Assert.Null(terrain.FindOriginApproach(start,end,default));
        Assert.Null(terrain.FindQuestAreaApproach(start,end,default));
        Assert.Null(terrain.BetweenAreas(start,end,default));
        Assert.Null(terrain.SeparatedWalk(start,end,default));
        Assert.Null(terrain.SeparatedWalk(start with {Z=100000},end,default,allowNearby:true));
        Assert.Null(terrain.SeparatedWalk(start,end with {Z=100000},default,allowNearby:true));
        Assert.Throws<OperationCanceledException>(()=>terrain.SeparatedWalk(start,end,new(true),allowNearby:true));
        var (before,after)=terrain.SeparatedWalk(start,end,default,allowNearby:true)!.Value;
        Assert.True(before.NearbyStart);
        Assert.Equal(nearbyEnd,after.NearbyEnd);
        static double Gap(TerrainPoint a,TerrainPoint b)=>Math.Sqrt(Math.Pow(a.X-b.X,2)+Math.Pow(a.Y-b.Y,2));
        double first=Gap(start,before.Points[0]),last=Gap(end,after.Points[^1]),missing=Gap(before.Points[^1],after.Points[0]);
        Assert.InRange(first,0,IRouteTerrain.OriginApproachYards);
        Assert.InRange(last,0,IRouteTerrain.AreaApproachYards);
        Assert.InRange(missing,1,12);
        Assert.True(first+last+missing<=100);
        Assert.Null(terrain.Find(before.Points[^1],after.Points[0],default));
        foreach (var piece in new[]{before,after})
        foreach (var (a,b) in piece.Points.Zip(piece.Points.Skip(1)))
            Assert.Equal(2,terrain.Find(a,b,default)!.Points.Count);
        var origin=new PlayerMapSnapshot(map,"Origin",terrain.OnMap(start,map)!.Value.Point,null,Now,[],"");
        var target=terrain.OnMap(end,map)!.Value.Point;
        foreach (var phase in new[]{"Pickup","TurnIn"})
            Assert.False(LocalNavigationPlanner.Build(Plan(state,map,target,901,phase),origin,Now).WalkingGap);
        var objective=Plan(state,map,target,901);
        var plan=LocalNavigationPlanner.Build(objective,origin,Now);
        Assert.True(plan.WalkingGap,plan.Route.Status);
        Assert.True(plan.UnresolvedApproach);
        Assert.True(plan.UnresolvedOriginApproach);
        Assert.False(plan.Complete);
        Assert.Equal(0,plan.Route.CompletedStops);
        Assert.Equal(2,plan.Route.Legs.Count);
        Assert.Equal(2,plan.Paths.Count(p=>p.Geometry=="Path"));
        Assert.Contains(plan.Paths,p=>p.RouteDestination && p.X==target.X && p.Y==target.Y);
        Assert.Contains(nearbyEnd?"both ends":"start",plan.LocalRouteNotice);
        Assert.Equal((before.Yards+after.Yards)/7,plan.Route.Seconds,6);
        var progress=new LocalRouteProgress();
        progress.Reset(plan);
        foreach (var leg in plan.Route.Legs)
        {
            var updated=progress.Apply(objective,origin with {MapId=leg.To.MapId,Position=leg.To.Position},Now,true);
            Assert.False(updated.TravelProgress!.AtAction);
            Assert.False(updated.Complete);
        }
        Assert.Empty(objective.AutomaticAttempts);
    }

    [Theory]
    [InlineData(241,100)]
    [InlineData(634,50)]
    public void DisconnectedObjectiveDisplaysTwoWalksWithoutAnAssumedCrossing(int map,int offset)
    {
        var state=RetailTests.State();
        var terrain=RouteSources.Terrain(state);
        var centre=terrain.World(map,new(.5,.5))!;
        var start=centre with {Y=centre.Y+offset};
        var end=centre with {Y=centre.Y-offset};
        Assert.Null(terrain.Find(start,end,default));
        Assert.Null(terrain.SeparatedWalk(start,end with {Map=-1},default));
        Assert.Null(terrain.SeparatedWalk(start,end with {Z=100000},default));
        Assert.Throws<OperationCanceledException>(()=>terrain.SeparatedWalk(start,end,new(true)));
        var (before,after)=terrain.SeparatedWalk(start,end,default)!.Value;
        var left=before.Points[^1];
        var right=after.Points[0];
        Assert.InRange(Math.Sqrt(Math.Pow(left.X-right.X,2)+Math.Pow(left.Y-right.Y,2)),1,12);
        Assert.Null(terrain.Find(left,right,default));
        Assert.NotNull(terrain.Find(before.Points[0],left,default));
        Assert.NotNull(terrain.Find(right,after.Points[^1],default));
        foreach (var piece in new[]{before,after})
        foreach (var (a,b) in piece.Points.Zip(piece.Points.Skip(1)))
            Assert.Equal(2,terrain.Find(a,b,default)!.Points.Count);
        var origin=new PlayerMapSnapshot(map,"Origin",terrain.OnMap(start,map)!.Value.Point,null,Now,[],"");
        var target=terrain.OnMap(end,map)!.Value.Point;
        state=Plan(state,map,target,901);
        var plan=LocalNavigationPlanner.Build(state,origin,Now);
        Assert.True(plan.WalkingGap,plan.Route.Status);
        Assert.True(plan.UnresolvedApproach);
        Assert.False(plan.Complete);
        Assert.Equal(0,plan.Route.CompletedStops);
        Assert.Equal(2,plan.Route.Legs.Count);
        Assert.All(plan.Route.Legs,leg=>Assert.Equal("Walk",leg.Edge.Mode));
        Assert.NotEqual(plan.Route.Legs[0].To.Id,plan.Route.Legs[1].From.Id);
        Assert.Equal((before.Yards+after.Yards)/7,plan.Route.Seconds,6);
        Assert.Equal(2,plan.Paths.Count(p=>p.Geometry=="Path"));
        var progress=new LocalRouteProgress();
        progress.Reset(plan);
        foreach (var leg in plan.Route.Legs)
        {
            var updated=progress.Apply(state,origin with {MapId=leg.To.MapId,Position=leg.To.Position},Now,true);
            Assert.False(updated.TravelProgress!.AtAction);
            Assert.False(updated.Complete);
            Assert.Equal(0,updated.Route.CompletedStops);
        }
        Assert.False(LocalNavigationPlanner.Build(Plan(RetailTests.State(),map,target,901,"TurnIn"),origin,Now).WalkingGap);
    }

    [Theory]
    [InlineData(49,5022,6448,5056,6424)]
    [InlineData(52,3696,6821,3740,6853)]
    public void SlantedStructureClearanceRestoresAConnectedWalk(int map,int x,int y,int u,int v)
    {
        var state=RetailTests.State();
        var roads=RetailRoads.For(state,map)!;
        var frame=Assert.Single(roads.Regions);
        var terrain=RouteSources.Terrain(state);
        var start=frame.At(x,y);
        var end=frame.At(u,v);
        foreach (var (a,b) in new[]{(start,end),(end,start)})
        {
            var cells=roads.Route(a,b,true);
            Assert.NotEmpty(cells);
            var walk=Assert.IsType<TerrainWalk>(terrain.Find(terrain.World(map,a.Position)!,terrain.World(map,b.Position)!,default));
            Assert.False(walk.NearbyStart);
            Assert.Equal(cells.Count,walk.Points.Count);
            Assert.Equal(a,cells[0]);
            Assert.Equal(b,cells[^1]);
            foreach (var (first,last) in cells.Zip(cells.Skip(1)))
            {
                Assert.Equal(1,Math.Abs(first.X-last.X)+Math.Abs(first.Y-last.Y));
                int flags=frame.Data.Value.Flags(Math.Min(first.X,last.X),Math.Min(first.Y,last.Y));
                Assert.True((flags&(first.X==last.X?8:4))!=0);
            }
        }
        var plan=LocalNavigationPlanner.Build(Plan(state,map,end.Position),new(map,"Origin",start.Position,null,Now,[],""),Now);
        Assert.Equal(1,plan.Route.CompletedStops);
        Assert.False(plan.UnresolvedApproach);
        Assert.False(plan.UnresolvedOriginApproach);
        Assert.Contains(plan.Paths,p=>p.Geometry=="Path" && p.MapId==map);
        Assert.Empty(state.AutomaticAttempts);
    }

    [Fact]
    public void RetailStructureAllowsCrossingButStillBlocksTheNorthEdge()
    {
        var state=RetailTests.State();
        var frame=Assert.Single(RetailRoads.For(state,37)!.Regions);
        var terrain=RouteSources.Terrain(state);
        TerrainPoint At(int x,int y)=>terrain.World(37,frame.At(x,y).Position)!;
        var centre=At(3813,6064);
        var north=At(3813,6063);
        var crossing=Assert.IsType<TerrainWalk>(terrain.Find(At(3812,6064),At(3814,6064),default));
        Assert.Equal(3,crossing.Points.Count);
        Assert.Equal(centre.X,crossing.Points[1].X,6);
        Assert.Equal(centre.Y,crossing.Points[1].Y,6);
        Assert.NotNull(terrain.SurfaceHeight(north));
        Assert.False(terrain.Find(centre,north,default) is {Points.Count:2});
        Assert.False(terrain.Find(north,centre,default) is {Points.Count:2});
    }

    [Theory]
    [InlineData(4705,4706)]
    [InlineData(4706,4705)]
    public void OverlappingFrameRecoversDetourOutsideFirstFrame(int start,int end)
    {
        var state=RetailTests.State();
        var terrain=RouteSources.Terrain(state);
        var clipped=Assert.Single(RetailRoads.For(state,2215)!.Regions);
        var full=Assert.Single(RetailRoads.For(state,2214)!.Regions);
        Assert.False(clipped.Contains(start,4239));
        Assert.Empty(clipped.NearbyStarts(clipped.At(start,4238).Position,clipped.At(start,4238),
            clipped.At(end,4238),default));
        var origin=terrain.World(2215,clipped.At(start,4238).Position)!;
        var target=terrain.World(2215,clipped.At(end,4238).Position)!;
        var walk=Assert.IsType<TerrainWalk>(terrain.Find(origin,target,default));
        Assert.Equal(2214,walk.PathMapId);
        Assert.Equal(4,walk.Points.Count);
        Assert.All(walk.Points,p=>Assert.NotNull(terrain.OnMap(p,2214)));
        Assert.Null(terrain.OnMap(walk.Points[1],2215));
        var budget=1;
        Assert.Empty(RetailRoads.For(state,2214)!.RouteBetween([full.At(start,4238)],
            [full.At(end,4238)],true,default,ref budget));
        Assert.Equal(0,budget);
    }

    [Fact]
    public void WalkAcrossOverlappingZonesUsesTheFrameThatContainsEveryCell()
    {
        var state=RetailTests.State();
        var terrain=RouteSources.Terrain(state);
        var frame=Assert.Single(RetailRoads.For(state,2214)!.Regions);
        var start=terrain.World(2214,frame.At(5019,3328).Position)!;
        var end=frame.At(5043,3328).Position;
        var origin=terrain.OnMap(start)!.Value;
        Assert.Equal(2215,origin.Map);
        var target=terrain.World(2214,end)!;
        Assert.Null(terrain.OnMap(target,origin.Map));
        var walk=Assert.IsType<TerrainWalk>(terrain.Find(start,target,default));
        Assert.Equal(25,walk.Points.Count);
        var plan=LocalNavigationPlanner.Build(Plan(state,2214,end),
            new(origin.Map,"Origin",origin.Point,null,Now,[],""),Now);
        var leg=Assert.Single(plan.Route.Legs,l=>l.Edge.Mode=="Walk");
        Assert.Equal(2214,leg.From.MapId);
        Assert.Equal(2214,leg.To.MapId);
        Assert.Equal(walk.Points.Select(p=>terrain.OnMap(p,2214)!.Value.Point),leg.Edge.ShapePoints);
        Assert.Contains(plan.Paths,p=>p.Geometry=="Path" && p.MapId==2214);
        var reverse=LocalNavigationPlanner.Build(Plan(state,origin.Map,origin.Point),
            new(2214,"Return",end,null,Now,[],""),Now);
        var back=Assert.Single(reverse.Route.Legs,l=>l.Edge.Mode=="Walk");
        Assert.Equal(leg.Edge.ShapePoints.AsEnumerable().Reverse(),back.Edge.ShapePoints);
        Assert.Contains(reverse.Paths,p=>p.Geometry=="Path" && p.MapId==2214);
        Assert.False(plan.UnresolvedApproach);
        Assert.False(plan.UnresolvedOriginApproach);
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

    [Theory]
    [InlineData(37,4195,6246,72.25)]   // Placement 0x240, model 195951.
    [InlineData(1525,2167,4518,4040.5)] // Placement 0x240, model 2993383.
    [InlineData(418,3907,4637,14.5)]    // Placement 0x40, model 190739.
    [InlineData(69,3285,5264,20.25)]   // Clear beyond the finite triangle edge.
    public void ReviewedObstacleBoundsLeaveTheUnderlyingTerrainConnected(int map,int x,int y,double elevation)
    {
        var state=RetailTests.State();
        var roads=RetailRoads.For(state,map)!;
        var frame=Assert.Single(roads.Regions,f=>f.Contains(x,y));
        var terrain=RouteSources.Terrain(state);
        var left=frame.At(x-5,y);
        var right=frame.At(x+5,y);
        Assert.Equal(elevation,frame.Data.Value.Height(x,y));
        foreach (var (a,b) in new[]{(left,right),(right,left)})
        {
            var cells=roads.Route(a,b,true);
            Assert.Equal(11,cells.Count);
            Assert.Equal(frame.At(x,y),cells[5]);
            var walk=Assert.IsType<TerrainWalk>(terrain.Find(terrain.World(map,a.Position)!,
                terrain.World(map,b.Position)!,default));
            Assert.False(walk.NearbyStart);
            Assert.False(walk.Swimming);
            Assert.Equal(10*100d/24,walk.Yards,6);
        }
        Assert.Null(RetailRoads.For(RetailTests.State(false),map));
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

    [Fact]
    public void OmittedApproachAffectsStartSelectionWithoutAddingAnEdge()
    {
        var roads=RetailRoads.For(RetailTests.State(),37)!;
        var frame=Assert.Single(roads.Regions);
        var near=frame.At(3812,6064);
        var far=frame.At(3813,6064);
        var goal=frame.At(3814,6064);
        var origin=frame.At(3811,6064);
        var budget=RetailRoads.SearchLimit;
        var ordinary=roads.RouteFrom([far,near],goal,true,default);
        Assert.Equal(far,ordinary[0]);
        var ranked=roads.RouteBetween([far,near],[goal],true,default,ref budget,origin.Position);
        Assert.Equal(new[]{near,far,goal},ranked);
        Assert.DoesNotContain(origin,ranked);
        Assert.Equal(roads.Route(near,goal,true),ranked);
    }

    [Fact]
    public void HeightMismatchInsideAClosedPatchIsNotAnExit()
    {
        var frame=Assert.Single(RetailRoads.For(RetailTests.State(),37)!.Regions);
        var high=frame.At(4090,6204);
        var low=frame.At(4090,6205);
        var grid=frame.Data.Value;
        const double observed=122.5;
        Assert.True(IRouteTerrain.MatchesHeight(grid.Height(high.X,high.Y)!.Value,observed,RetailRoads.Grid.HeightUncertainty));
        Assert.False(IRouteTerrain.MatchesHeight(grid.Height(low.X,low.Y)!.Value,observed,RetailRoads.Grid.HeightUncertainty));
        // These cells link only to each other. A different height does not
        // make the second cell a way out of the search disc.
        Assert.DoesNotContain(high,frame.NearbyStarts(high.Position,null,null,default,40,observed));
        // An actual destination on that second cell is still reachable.
        Assert.Contains(high,frame.NearbyStarts(high.Position,null,low,default,40,observed));
    }

    [Fact]
    public void IsolatedBranchBeyondTheSearchDiscDoesNotHideTheNearbyRoute()
    {
        var state=RetailTests.State();
        var terrain=RouteSources.Terrain(state);
        var roads=RetailRoads.For(state,1533)!;
        var frame=Assert.Single(roads.Regions);
        var middle=terrain.World(1533,new(.5,.5))!;
        var start=middle with {Y=middle.Y+50};
        var end=middle with {Y=middle.Y-50};
        var origin=terrain.OnMap(start,1533)!.Value.Point;
        var anchor=Assert.IsType<RetailRoads.Cell>(frame.Nearest(origin,true));
        var branch=frame.At(5229,4857);
        var tip=terrain.World(1533,branch.Position)!;
        static double Gap(TerrainPoint p,TerrainPoint q)=>Math.Sqrt(Math.Pow(p.X-q.X,2)+Math.Pow(p.Y-q.Y,2));
        Assert.True(Gap(start,tip)>IRouteTerrain.OriginApproachYards);
        Assert.NotEmpty(roads.Route(anchor,branch,true));
        Assert.Empty(frame.NearbyStarts(origin,anchor,branch,default));
        Assert.Throws<OperationCanceledException>(()=>frame.NearbyStarts(origin,anchor,branch,new(true)));
        Assert.Null(terrain.FindOriginApproach(start with {Z=100000},end,default));
        Assert.Null(terrain.Find(start,end,default));
        var walk=Assert.IsType<TerrainWalk>(terrain.FindOriginApproach(start,end,default));
        Assert.True(walk.NearbyStart);
        Assert.InRange(Gap(start,walk.Points[0]),1,IRouteTerrain.OriginApproachYards);
        Assert.Equal(walk.Yards,terrain.Find(walk.Points[0],end,default)!.Yards,6);
        var goal=terrain.OnMap(end,1533)!.Value.Point;
        var plan=LocalNavigationPlanner.Build(Plan(state,1533,goal),new(1533,"Origin",origin,null,Now,[],""),Now);
        Assert.False(plan.Complete);
        Assert.True(plan.UnresolvedOriginApproach);
        Assert.Contains(plan.Paths,p=>p.Geometry=="Path");
    }

    [Fact]
    public void ClosedPatchesDoNotConsumeTheRetailApproachBudget()
    {
        var state=RetailTests.State();
        var terrain=RouteSources.Terrain(state);
        var roads=RetailRoads.For(state,21)!;
        var frame=Assert.Single(roads.Regions,f=>f.World==0 && f.Contains(3679,3981));
        var origin=frame.At(3679,3981).Position;
        var target=frame.At(3727,3981);
        var anchor=Assert.IsType<RetailRoads.Cell>(frame.Nearest(origin,true));
        var starts=frame.NearbyStarts(origin,anchor,target,default);
        Assert.Equal(IRouteTerrain.ApproachCandidates,starts.Count);
        // The first fifteen local components are completely enclosed in the
        // origin disc. The 24th has an exit to the destination.
        Assert.Contains(frame.At(3693,3984),starts);
        var enclosed=frame.At(3681,3982);
        Assert.DoesNotContain(enclosed,starts);
        Assert.Empty(roads.Route(enclosed,target,true));
        // A nearby target inside the same disc still makes its patch useful.
        Assert.Contains(frame.NearbyStarts(origin,anchor,enclosed,default),
            cell=>roads.Route(cell,enclosed,true).Count>1);
        var from=terrain.World(21,origin)!;
        var to=terrain.World(21,target.Position)!;
        Assert.Null(terrain.Find(from,to,default));
        var walk=Assert.IsType<TerrainWalk>(terrain.FindOriginApproach(from,to,default));
        Assert.True(walk.NearbyStart);
        Assert.InRange(Math.Sqrt(Math.Pow(walk.Points[0].X-from.X,2)+Math.Pow(walk.Points[0].Y-from.Y,2)),1,80);
        Assert.Equal(to.X,walk.Points[^1].X,6);
        Assert.Equal(to.Y,walk.Points[^1].Y,6);
        var plan=LocalNavigationPlanner.Build(Plan(state,21,target.Position),new(21,"Origin",origin,null,Now,[],""),Now);
        Assert.True(plan.UnresolvedOriginApproach);
        Assert.False(plan.Complete);
        Assert.Contains(plan.Paths,p=>p.Geometry=="Path");
        Assert.Empty(state.AutomaticAttempts);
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
    [InlineData(2565,.327926,.447190,.359300,.542000,26)]
    [InlineData(2451,.694171,.378535,.686183,.349038,6)]
    public void CloserReachableSurfaceShortensTheUnverifiedRemainderWithoutMovingTheMarker(
        int map,double x,double y,double u,double v,double upper)
    {
        var goal=new MapPoint(u,v);
        var state=Plan(RetailTests.State(),map,goal,901);
        var terrain=RouteSources.Terrain(state);
        var start=new MapPoint(x,y);
        var origin=terrain.World(map,start)!;
        var target=terrain.World(map,goal)!;
        Assert.Null(terrain.Find(origin,target,default));
        var initial=Assert.IsType<TerrainWalk>(terrain.FindQuestAreaApproach(origin,target,default));
        double Gap(TerrainPoint p)=>Math.Sqrt(Math.Pow(p.X-target.X,2)+Math.Pow(p.Y-target.Y,2));
        Assert.True(Gap(initial.Points[^1])>upper);
        var plan=LocalNavigationPlanner.Build(state,new(map,"Area",start,null,Now,[],""),Now);
        var leg=Assert.Single(plan.Route.Legs,l=>l.Edge.HasGroundGeometry);
        var end=terrain.World(leg.To.MapId,leg.To.Position)!;
        Assert.InRange(Gap(end),1,upper);
        Assert.Equal(terrain.Find(origin,end,default)!.Yards,leg.Edge.Seconds*7,6);
        Assert.True(plan.UnresolvedApproach);
        Assert.False(plan.UnresolvedOriginApproach);
        Assert.True(plan.Route.Conditional);
        Assert.False(plan.Complete);
        Assert.Equal(0,plan.Route.CompletedStops);
        Assert.Contains(plan.Paths,p=>p.RouteDestination && p.X==u && p.Y==v);
        Assert.Empty(state.AutomaticAttempts);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ReachableObjectiveContactUsesTheSourcedShapeWithoutChangingQuestEvidence(bool polygon)
    {
        var state=RetailTests.State();
        var terrain=RouteSources.Terrain(state);
        var region=Assert.Single(RetailRoads.For(state,37)!.Regions);
        var start=region.At(4132,6211).Position;
        var end=region.At(4100,6209).Position;
        const double r=.012;
        var area=new MapPoi("objective",37,"Example","Quest",end.X,end.Y,"AI research","https://www.wowhead.com/quest=7",
            QuestId:7,Geometry:"Area",NextStep:true,Radius:polygon?null:r,
            ShapePoints:polygon?[new(end.X-r,end.Y-r),new(end.X+r,end.Y-r),new(end.X+r,end.Y+r),new(end.X-r,end.Y+r)]:null);
        Assert.False(ObjectiveEntrances.Bounded(area with{QuestPhase="TurnIn"}));
        Assert.False(ObjectiveEntrances.Bounded(area with{QuestPhase="Pickup"}));
        Assert.False(ObjectiveEntrances.Bounded(area with{Radius=null,ShapePoints=null}));
        Assert.False(ObjectiveEntrances.Bounded(area with{Geometry="Point"}));
        var origin=terrain.World(37,start)!;
        Assert.Null(terrain.Find(origin,terrain.World(37,end)!,default));
        Assert.Throws<OperationCanceledException>(()=>ObjectiveEntrances.Candidates(terrain,area,origin,null,new(true)).ToList());
        state=ResearchFixture.Ground(state with{AssessedAt=Now,AdviceMapPins=[area],
            Advice=new(NextSteps:"1. Complete [Example](https://www.wowhead.com/quest=7)."),
            Plan=new([new(7,"Example","Objective",1,null,"Example","Current",[])],Now)},Now);
        Assert.Equal(area,Assert.Single(LocalNavigationPlanner.Destinations(state,Now)).Area);
        var plan=LocalNavigationPlanner.Build(state,new(37,"Forest",start,null,Now,[],""),Now);
        Assert.True(plan.Complete,plan.Route.Status);
        Assert.False(plan.UnresolvedApproach);
        var chosen=Assert.Single(plan.Paths,p=>p.RouteDestination);
        var point=new MapPoint(chosen.X,chosen.Y);
        Assert.NotEqual(end,point);
        Assert.True(ObjectiveEntrances.Contains(area,point));
        Assert.NotNull(terrain.Find(origin,terrain.World(37,point)!,default));
        Assert.Equal(area,Assert.Single(state.AdviceMapPins));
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
        {
            var partial=LocalNavigationPlanner.Build(exact,new(37,"Forest",start,null,Now,[],""),Now);
            Assert.True(partial.UnresolvedApproach);
            Assert.False(partial.Complete);
            Assert.Equal(0,partial.Route.CompletedStops);
            Assert.Contains(partial.Paths,p=>p.RouteDestination && p.X==end.X && p.Y==end.Y);
            Assert.Contains(partial.Paths,p=>p.Geometry=="Path");
        }
    }

    [Theory]
    [InlineData(4098,6256,4100,6209,80)]
    [InlineData(3980,6053,4004,6053,40)]
    public void RetailMiddleWalkRequiresSeparatedPatchesAndLeavesBothEndsOpen(int x,int y,int u,int v,int radius)
    {
        var state=RetailTests.State();
        var terrain=RouteSources.Terrain(state);
        var frame=Assert.Single(RetailRoads.For(state,37)!.Regions);
        var start=frame.At(x,y).Position;
        var end=frame.At(u,v).Position;
        var a=terrain.World(37,start)!;
        var b=terrain.World(37,end)!;
        Assert.Null(terrain.BetweenAreas(a,b with {Z=1},default));
        Assert.Null(terrain.BetweenAreas(a with {Z=1},b,default));
        Assert.Null(terrain.BetweenAreas(a,b with {Map=1},default));
        Assert.Null(terrain.BetweenAreas(a,a with {X=a.X+80},default));
        Assert.Null(terrain.Find(a,b,default));
        Assert.Null(terrain.FindOriginApproach(a,b,default));
        Assert.Null(terrain.FindQuestAreaApproach(a,b,default));
        var walk=Assert.IsType<TerrainWalk>(terrain.BetweenAreas(a,b,default));
        Assert.True(walk.NearbyStart);
        static double Gap(TerrainPoint p,TerrainPoint q)=>Math.Sqrt(Math.Pow(p.X-q.X,2)+Math.Pow(p.Y-q.Y,2));
        Assert.InRange(Gap(a,walk.Points[0]),1,radius);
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

    [Theory]
    [InlineData("PORTAL_BORALUS_STORMWIND",84,"Alliance",false)]
    [InlineData("PORTAL_ORGRIMMAR_HYJAL",198,"Horde",false)]
    [InlineData("PORTAL_STORMWIND_HYJAL",198,"Alliance",true)]
    public void UnnamedRetailDepartureRequiresMatchingPublishedDestination(string id,int destination,string faction,bool reverse)
    {
        var state=RetailTests.State();
        var atlas=RetailAtlas.For(state);
        var travel=RouteSources.Travel(state);
        var node=Assert.Single(travel.Nodes,n=>n.MapPoiId=="retail:"+id);
        Assert.Equal("Portal to "+atlas.World.Single(m=>m.Id==destination).Name,node.Name);
        var edge=Assert.Single(travel.Edges,e=>e.From==node.Id);
        Assert.Equal(destination,travel.Nodes.Single(n=>n.Id==edge.To).MapId);
        Assert.Equal(reverse,travel.Edges.Any(e=>e.From==edge.To && e.To==edge.From));
        var character=state.Sections["character"].Data!;
        character["level"]=90;
        character["faction"]=faction;
        Assert.Contains(edge,LocalNavigationPlanner.EligibleEdges(state,Now,NavigationPlanner.Access(state,Now)));
        character["faction"]=faction=="Alliance"?"Horde":"Alliance";
        Assert.DoesNotContain(edge,LocalNavigationPlanner.EligibleEdges(state,Now,NavigationPlanner.Access(state,Now)));
        Assert.DoesNotContain(travel.Nodes,n=>n.MapPoiId=="retail:PORTAL_DAZARALOR_FOUNDERS_POINT");
    }

    [Theory]
    [InlineData(2346,86535)]
    [InlineData(2255,0)]
    [InlineData(2472,84957)]
    public void RetailLevelGatedPortalsWithoutFactionCheckBothDirections(int map,int quest)
    {
        var state=RetailTests.State();
        var data=RouteSources.Travel(state);
        var nodes=data.Nodes.ToDictionary(n=>n.Id);
        var forward=Assert.Single(data.Edges,e=>e.Mode=="Portal" && nodes[e.From].MapId==2339 &&
            nodes[e.To].MapId==map && e.MinimumLevel==68 && e.Quest==quest);
        var reverse=Assert.Single(data.Edges,e=>e.From==forward.To && e.To==forward.From);
        foreach (var edge in new[]{forward,reverse})
        {
            Assert.Equal("Any",edge.Faction);
            Assert.Equal(68,edge.MinimumLevel);
            Assert.Equal(quest,edge.Quest);
            var character=state.Sections["character"].Data!;
            bool Allowed()=>LocalNavigationPlanner.EligibleEdges(state,Now,NavigationPlanner.Access(state,Now)).Contains(edge);
            state.Sections.Remove("completedQuests");
            character.Remove("level");
            Assert.False(Allowed());
            character["level"]=68;
            if (quest>0)
            {
                state.Sections["quests"]=new("available",Now,new()
                    {["active"]=new System.Text.Json.Nodes.JsonArray(new System.Text.Json.Nodes.JsonObject {["id"]=quest})});
                Assert.False(Allowed());
                state.Sections.Remove("quests");
                state.Sections["completedQuests"]=new("available",Now,new()
                    {["historicalCompletedIds"]=new System.Text.Json.Nodes.JsonArray(quest)});
            }
            foreach (var side in new[]{"Alliance","Horde"})
            {
                character["faction"]=side;
                Assert.True(Allowed());
            }
            var terrain=RouteSources.Terrain(state);
            var from=terrain.OnMap(nodes[edge.From].Position,nodes[edge.From].MapId)!.Value;
            var to=terrain.OnMap(nodes[edge.To].Position,nodes[edge.To].MapId)!.Value;
            var route=LocalNavigationPlanner.Build(Plan(state,to.Map,to.Point),
                new(from.Map,"Departure",from.Point,null,Now,[],""),Now);
            var ride=Assert.Single(route.Route.Legs,l=>l.Edge.Mode=="Portal");
            Assert.Equal(edge.Id,ride.Edge.Id);
            Assert.Empty(ride.Edge.ShapePoints);
            Assert.Equal(1,route.Route.CompletedStops);
            character["level"]=67;
            Assert.False(Allowed());
            Assert.DoesNotContain(edge,LocalNavigationPlanner.EligibleEdges(state,Now,edge.Requirements.ToHashSet()));
        }
    }

    [Fact]
    public void RetailQuestOnlyPortalsRequireCompletionEvenWithDepartureAccess()
    {
        var state=RetailTests.State();
        var edges=RouteSources.Travel(state).Edges.Where(e=>e.Mode=="Portal" && e.Faction=="Any" && e.MinimumLevel==0 && e.Quest>0).ToList();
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
    [InlineData(100,false)]
    [InlineData(200,true)]
    public void SplitFlightWalkRequiresAnEligibleOnwardRideAndNeverConfirmsBoarding(int yards,bool openStart)
    {
        var state=RetailTests.State();
        var terrain=RouteSources.Terrain(state);
        var data=RouteSources.Travel(state);
        var nodes=data.Nodes.ToDictionary(n=>n.Id);
        // Candidate positions from the independent westward geometry probe.
        HashSet<string> candidates=openStart
            ? ["flight:251","flight:599","flight:1395","flight:1764","flight:2409","flight:2561","flight:2855","flight:3132","flight:3194"]
            : ["flight:129","flight:2561"];
        foreach (var edge in data.Edges.Where(e=>e.Mode=="Flight" && !e.RequiresQuote && candidates.Contains(e.From)))
        {
            var a=nodes[edge.From];
            var b=nodes[edge.To];
            var start=a.Position with {Y=a.Position.Y+yards,Z=null};
            if (terrain.OnMap(a.Position) is not {} departure || terrain.OnMap(start,departure.Map) is not {} view ||
                terrain.OnMap(b.Position) is not {} arrival || terrain.SeparatedWalk(start,a.Position,default,allowNearby:true) is not {} pieces) continue;
            var target=Plan(state,arrival.Map,arrival.Point);
            target.Sections["character"].Data!["faction"]=edge.Faction=="Horde" || a.Faction=="Horde" ? "Horde" : "Alliance";
            target.Sections["character"].Data!["moneyCopper"]=5000;
            var learned=target with {TravelKnowledge=new(RetailAtlas.Client,[
                new(a.Id,a.Name,departure.Map,false,Now,"TaxiWindow"),new(b.Id,b.Name,arrival.Map,false,Now,"TaxiWindow")],
                [new(a.Id,b.Id,123,Now,TravelEvidence.FareContext(target),RetailAtlas.Client)])};
            var origin=new PlayerMapSnapshot(view.Map,"Origin",view.Point,null,Now,[],"");
            var plan=LocalNavigationPlanner.Build(learned,origin,Now);
            if (!plan.WalkingGap) continue;
            Assert.Contains("flight master",plan.LocalRouteNotice);
            Assert.Equal(openStart,pieces.Before.NearbyStart);
            Assert.Equal(openStart,plan.UnresolvedOriginApproach);
            Assert.False(pieces.After.NearbyEnd);
            Assert.True(IRouteTerrain.MatchesHeight(terrain.SurfaceHeight(pieces.After.Points[^1])!.Value,
                a.Position.Z!.Value,terrain.SurfaceUncertainty));
            Assert.True(plan.UnresolvedApproach);
            Assert.False(plan.Complete);
            Assert.True(plan.Route.Conditional);
            Assert.Equal(0,plan.Route.CompletedStops);
            Assert.Equal(2,plan.Route.Legs.Count);
            Assert.All(plan.Route.Legs,l=>Assert.Equal("Walk",l.Edge.Mode));
            Assert.NotEqual(plan.Route.Legs[0].To.Id,plan.Route.Legs[1].From.Id);
            Assert.Equal((pieces.Before.Yards+pieces.After.Yards)/7,plan.Route.Seconds,6);
            Assert.Equal(2,plan.Paths.Count(p=>p.Geometry=="Path"));
            var progress=new LocalRouteProgress();
            progress.Reset(plan);
            foreach (var leg in plan.Route.Legs)
            {
                var arrived=progress.Apply(learned,origin with {MapId=leg.To.MapId,Position=leg.To.Position},Now,true);
                Assert.False(arrived.TravelProgress!.AtAction);
                Assert.False(arrived.TravelProgress.InTransit);
                Assert.Equal(0,arrived.Route.CompletedStops);
            }
            Assert.False(LocalNavigationPlanner.Build(target,origin,Now).WalkingGap);
            learned.Sections["character"].Data!["moneyCopper"]=100;
            Assert.False(LocalNavigationPlanner.Build(learned,origin,Now).WalkingGap);
            return;
        }
        Assert.Fail("No disconnected flight approach with an eligible onward ride.");
    }

    [Fact]
    public void CloserStationSurfaceAllowsALongerUnresolvedStartWithoutShorteningTheVerifiedSpan()
    {
        var state=RetailTests.State();
        var terrain=RouteSources.Terrain(state);
        var end=RouteSources.Travel(state).Nodes.First(n=>n.Id=="flight:2815").Position;
        var start=end with {Y=end.Y+100,Z=null};
        Assert.Null(terrain.Find(start,end,default));
        Assert.Null(terrain.FindOriginApproach(start,end,default));
        var walk=Assert.IsType<TerrainWalk>(terrain.FindFlightApproach(start,end,default));
        Assert.True(walk.NearbyStart);
        static double Gap(TerrainPoint a,TerrainPoint b)=>Math.Sqrt(Math.Pow(a.X-b.X,2)+Math.Pow(a.Y-b.Y,2));
        Assert.InRange(Gap(start,walk.Points[0]),43,44);
        Assert.InRange(Gap(end,walk.Points[^1]),23,24);
        Assert.True(Gap(walk.Points[0],walk.Points[^1])>=20);
        Assert.True(IRouteTerrain.MatchesHeight(terrain.SurfaceHeight(walk.Points[^1])!.Value,
            end.Z!.Value,terrain.SurfaceUncertainty));
        Assert.Equal(walk.Yards,terrain.Find(walk.Points[0],walk.Points[^1],default)!.Yards,6);
        Assert.Throws<OperationCanceledException>(()=>terrain.FindFlightApproach(start,end,new(true)));
    }

    [Theory]
    [InlineData(false,100)]
    [InlineData(false,70)]
    [InlineData(true,100)]
    public void FlightApproachStopsBeforeUnverifiedBoardingAndRequiresAnEligibleRide(bool middle,int distance)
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
            terrain.FindFlightApproach(a with {Y=a.Y+distance,Z=null},a,default)?.NearbyStart==middle &&
            terrain.Find(a with {Y=a.Y+distance,Z=null},b with {Z=null},default)==null &&
            terrain.FindOriginApproach(a with {Y=a.Y+distance,Z=null},b with {Z=null},default)==null);
        var station=nodes[edge.From].Position;
        var from=terrain.OnMap(station)!.Value;
        var to=terrain.OnMap(nodes[edge.To].Position)!.Value;
        state=Plan(state,to.Map,to.Point);
        var start=station with {Y=station.Y+distance,Z=null};
        var origin=terrain.OnMap(start)!.Value;
        var snapshot=new PlayerMapSnapshot(origin.Map,"Origin",origin.Point,null,Now,[],"");
        Assert.Null(terrain.FindFlightApproach(start with {Y=station.Y+40},station,default));
        if (distance<80)
        {
            var walk=Assert.IsType<TerrainWalk>(terrain.FindFlightApproach(start,station,default));
            static double Gap(TerrainPoint p,TerrainPoint q)=>Math.Sqrt(Math.Pow(p.X-q.X,2)+Math.Pow(p.Y-q.Y,2));
            Assert.False(walk.NearbyStart);
            Assert.True(Gap(walk.Points[0],station)-Gap(walk.Points[^1],station)>=20);
            Assert.InRange(Gap(walk.Points[^1],station),0,40);
        }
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

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MissingRetailTaxiSurfaceAllowsOnlyConditionalLearnedDeparture(bool isolated)
    {
        var state=RetailTests.State();
        state.Sections["character"].Data!["faction"]="Alliance";
        var terrain=RouteSources.Terrain(state);
        var data=RouteSources.Travel(state);
        var nodes=data.Nodes.ToDictionary(n=>n.Id);
        var edge=data.Edges.First(e=>e.Mode=="Flight" && !e.RequiresQuote &&
            nodes[e.From].Position is {} a && nodes[e.To].Position is {} b &&
            a.Map==b.Map && Math.Abs(a.X-b.X)>1000 &&
            // Test the fallback outside city coverage. A city at either end can
            // now provide a walk to a different service, including a tram.
            terrain.Surfaces(a,a)==null && terrain.Surfaces(b,b)==null &&
            terrain.MissingFlightApproach(a with {X=a.X+1,Z=null},a) &&
            terrain.OnMap(a) is {} projected &&
            (RetailRoads.For(state,projected.Map)?.Nearest(projected.Point,true) is {} nearest &&
                nearest.Region.Nearest(projected.Point,true,a.Z) is {} cell && !cell.Region.Linked(cell.X,cell.Y))==isolated &&
            terrain.OnMap(a with {X=a.X+25},projected.Map)!=null &&
            // The flight fallback requires the absence of an ordinary walk to the goal.
            terrain.FindOriginApproach(a with {X=a.X+1,Z=null},b with {Z=null},default)==null);
        var station=nodes[edge.From].Position;
        var from=terrain.OnMap(station)!.Value;
        var to=terrain.OnMap(nodes[edge.To].Position)!.Value;
        state=Plan(state,to.Map,to.Point);
        var origin=terrain.OnMap(station with {X=station.X+1},from.Map)!.Value;
        var snapshot=new PlayerMapSnapshot(origin.Map,"Origin",origin.Point,null,Now,[],"");
        if (isolated)
        {
            Assert.Null(terrain.Find(station with {X=station.X+1,Z=null},station,default));
            Assert.True(terrain.MissingFlightApproach(station with {X=station.X+1,Z=null},station));
        }
        Assert.False(terrain.MissingFlightApproach(station,station));
        Assert.False(terrain.MissingFlightApproach(station with {Map=-1,Z=null},station));
        Assert.DoesNotContain(LocalNavigationPlanner.Build(state,snapshot,Now).Route.Legs,l=>l.Edge.Mode=="Flight");
        state=state with {TravelKnowledge=new(RetailAtlas.Client,[
            new(edge.From,"Departure",from.Map,false,Now,"TaxiWindow"),
            new(edge.To,"Arrival",to.Map,false,Now,"TaxiWindow")],[])};
        var plan=LocalNavigationPlanner.Build(state,snapshot,Now);
        Assert.True(plan.UnresolvedOriginApproach,$"{edge.From} to {edge.To}: {plan.Text}");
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
