using AzerothAICompanion.Core;
using System.Diagnostics;
using static AzerothAICompanion.Tests.TravelAdviceScenarioTests;

namespace AzerothAICompanion.Tests;

public sealed class TravelTerrainTests(Xunit.Abstractions.ITestOutputHelper output)
{
    private const string Source="https://example.test/expedition";
    private sealed record Trip(Expedition Row, TerrainPoint[] Sites)
    {
        internal bool Return=>Row.Stops[2].MapId!=Row.Stops[3].MapId;
        internal List<TerrainPoint> Contacts {get;}=[];
        internal List<TerrainPoint> Witnesses {get;}=[];
        internal (int From,int To)[] Legs=>Return?[(0,1),(1,2),(3,4),(4,3),(2,5)]:[(0,1),(1,2),(3,4),(4,5)];
    }

    private static Trip Locate(IRouteTerrain terrain,Expedition row)
    {
        TerrainPoint At(MapPoi pin,double offset=0)=>terrain.World(pin.MapId,new(pin.X+offset,pin.Y))!;
        var p=row.Stops;
        var trip=new Trip(row,[terrain.World(row.Origin,row.Player)!,At(p[0]),At(p[1]),At(p[2],.01),At(p[2]),At(p[3])]);
        var pin=p[2];
        if(pin.Geometry!="Area")return trip;
        var radius=pin.Radius!.Value;
        if(terrain.Find(trip.Sites[4],trip.Sites[4],default) is {} anchor
            && terrain.OnMap(anchor.Points[0],pin.MapId) is {} projected
            && Math.Pow(projected.Point.X-pin.X,2)+Math.Pow(projected.Point.Y-pin.Y,2)<=radius*radius)
            trip.Contacts.Add(trip.Sites[4]);
        foreach(var point in ObjectiveEntrances.Candidates(terrain,pin,trip.Sites[2],trip.Sites[5],default,
            trip.Return?[trip.Sites[3],trip.Sites[2]]:[trip.Sites[3]]))
        {
            Assert.True(Math.Pow(point.X-pin.X,2)+Math.Pow(point.Y-pin.Y,2)<=radius*radius);
            trip.Contacts.Add(terrain.World(pin.MapId,point)!);
        }
        // Check a separate grid too. This denominator includes witnessed
        // contacts even if the bounded production shortlist missed them.
        for(int x=-5;x<=5;x++)
        for(int y=-5;y<=5;y++)
        {
            if(x*x+y*y>25)continue;
            var sample=new MapPoint(pin.X+x*radius/5,pin.Y+y*radius/5);
            if(terrain.World(pin.MapId,sample) is not {} w || terrain.Find(w,w,default) is not {} local)continue;
            var cell=local.Points[0] with{Z=null};
            if(terrain.OnMap(cell,pin.MapId) is {} view &&
                Math.Pow(view.Point.X-pin.X,2)+Math.Pow(view.Point.Y-pin.Y,2)<=radius*radius)
                trip.Witnesses.Add(cell);
        }
        return trip;
    }

    [Theory]
    [InlineData(true,378)]
    [InlineData(false,252)]
    public void OriginalPositionsOnNativeTerrain(bool retail,int count)
    {
        using var baseline=PublicNavigationData.Use(null);
        var state=RetailTests.State(retail);
        var terrain=RouteSources.Terrain(state);
        var trips=new[]{"Alliance","Horde"}.SelectMany(side=>Cases(retail,side)).Select(r=>Locate(terrain,r)).ToList();
        Assert.Equal(count,trips.Count);
        var points=trips.SelectMany(t=>t.Sites.Concat(t.Contacts).Concat(t.Witnesses)).ToList();
        Assert.DoesNotContain(points,p=>p is null);
        var reachable=retail?TravelTerrainReference.Retail(points):TravelTerrainReference.Forever((LocalTerrain)terrain,points);
        var timer=new Stopwatch();
        int expected=0,complete=0,reachableAreas=0,withAreas=0;
        foreach(var trip in trips)
        {
            var row=trip.Row;
            var legs=trip.Legs;
            var possible=legs.Select(l=>reachable(trip.Sites[l.From],trip.Sites[l.To])).ToList();
            var certified=possible.All(p=>p);
            if(certified)expected++;
            timer.Start();
            var walks=legs.Select(l=>terrain.Find(trip.Sites[l.From],trip.Sites[l.To],default)).ToList();
            var plan=Route(terrain,trip,walks);
            timer.Stop();
            var success=plan.CompletedStops==4;
            if(success)complete++;
            Assert.Equal(legs.Length,walks.Count);
            for(int i=0;i<legs.Length;i++)
                Assert.True(walks[i]==null||possible[i],$"Unsupported movement in {row.Seed}, leg {i}");
            Assert.Equal(walks.All(w=>w!=null),success);
            if(success)
            {
                Assert.False(plan.Conditional);
                Assert.Equal(trip.Return?2:1,plan.Legs.Count(l=>l.Edge.Mode==row.Stops[1].Category));
                Assert.Equal(row.Stops[1].Category=="Flight"?(trip.Return?200:100):0,plan.KnownCostCopper);
            }
            var areaCertified=certified;
            var solved=success;
            if(row.Stops[2].Geometry=="Area")
            {
                var landing=trip.Sites[3];
                var next=trip.Sites[trip.Return?3:5];
                var fixedLegs=possible[0]&&possible[1]&&(!trip.Return||possible[4]);
                areaCertified=fixedLegs && trip.Witnesses.Concat(trip.Contacts)
                    .Any(cell=>reachable(landing,cell)&&reachable(cell,next));
                solved=false;
                if(walks[0]!=null && walks[1]!=null && (!trip.Return||walks[4]!=null))
                {
                    var entries=new List<Contact>();
                    foreach(var cell in trip.Contacts.Distinct())
                    {
                        var inbound=terrain.Find(landing,cell,default);
                        if(inbound==null || terrain.Find(cell,next,default) is not {} outbound)continue;
                        Assert.True(reachable(landing,cell)&&reachable(cell,next));
                        Assert.Equal(inbound.Points[^1],outbound.Points[0]);
                        entries.Add(new(cell,inbound,outbound));
                    }
                    var variant=Route(terrain,trip,walks,entries);
                    solved=variant.CompletedStops==4;
                    if(solved)
                    {
                        Assert.False(variant.Conditional);
                        Assert.Equal(trip.Return?2:1,variant.Legs.Count(l=>l.Edge.Mode==row.Stops[1].Category));
                        Assert.Equal(row.Stops[1].Category=="Flight"?(trip.Return?200:100):0,variant.KnownCostCopper);
                        var contact=Assert.Single(variant.Legs,l=>l.To.ObjectiveStop=="site");
                        Assert.Contains(variant.Legs,l=>l.From.Id==contact.To.Id&&l.AdviceStep==4);
                        static double Seconds(TerrainWalk w)=>Math.Max(.01,w.Yards/7);
                        var viaSite=variant.Legs.Where(l=>l.Edge.Mode=="Walk"&&l.Edge.Id.StartsWith("walk:site:",StringComparison.Ordinal));
                        Assert.Equal(entries.Min(e=>Seconds(e.Inbound)+Seconds(e.Outbound)),viaSite.Sum(l=>l.Edge.Seconds),6);
                    }
                }
            }
            Assert.False(solved&&!areaCertified);
            if(areaCertified)reachableAreas++;
            if(solved)withAreas++;
            output.WriteLine($"{row.Seed} {row.Faction} {row.Journey} reference={string.Concat(possible.Select(v=>v?'1':'0'))} native={string.Concat(walks.Select(w=>w!=null?'1':'0'))} complete={success} areaReference={areaCertified} areaComplete={solved} seconds={plan.Seconds:F2} copper={plan.KnownCostCopper}");
        }
        output.WriteLine($"{trips[0].Row.Edition} cases={trips.Count} reachable={expected} complete={complete} solverMs={timer.ElapsedMilliseconds}");
        Assert.True(expected>0 && complete*100>=95*expected,$"{complete}/{expected} certified trips");
        output.WriteLine($"With bounded objectives: reachable={reachableAreas} complete={withAreas}");
        Assert.True(reachableAreas>0 && withAreas*100>=95*reachableAreas,$"{withAreas}/{reachableAreas} trips with bounded objectives");
    }

    private sealed record Contact(TerrainPoint Cell,TerrainWalk Inbound,TerrainWalk Outbound);

    // Locations and services are synthetic. Each native walk must be
    // directed and project in full onto a single reversible game frame.
    private static NavigationRoute Route(IRouteTerrain terrain,Trip trip,List<TerrainWalk?> walks,List<Contact>? contacts=null)
    {
        var row=trip.Row;
        var service=row.Stops[1];
        var nodes=new List<NavigationNode>();
        var edges=new List<NavigationEdge>();
        string[] ids=["start","pickup","departure","arrival","site","finish"];
        for(int i=0;i<ids.Length;i++)
        {
            var m=terrain.OnMap(trip.Sites[i])!.Value;
            nodes.Add(new(ids[i],ids[i],m.Map,m.Point.X,m.Point.Y,Source));
        }
        void Walk(string id,string from,string to,TerrainWalk walk,int fromMap)
        {
            var map=walk.PathMapId??fromMap;
            var shape=walk.Points.Select(p=>terrain.OnMap(p,map)!.Value.Point).ToList();
            if(shape.Count==1)shape.Add(shape[0]);
            NavigationNode Surface(string id,MapPoint p)=>new(id,id,map,p.X,p.Y,Source);
            var a=Surface("from"+id,shape[0]);var b=Surface("to"+id,shape[^1]);
            nodes.Add(a);nodes.Add(b);
            NavigationEdge Join(string x,string y)=>new(x+"-"+y,x,y,"Transition",.01,0,"Any",[],[],Source,"Cell boundary"){LocalJoin=true};
            edges.Add(Join(from,a.Id));
            edges.Add(new("walk:"+id,a.Id,b.Id,"Walk",Math.Max(.01,walk.Yards/7),0,"Any",[],shape,
                terrain.SourceUrl,"Native terrain",GeometryKind:"Access"){IncludesSwimming=walk.Swimming});
            edges.Add(Join(b.Id,to));
        }
        for(int i=0;i<walks.Count;i++)
        {
            if(contacts!=null && i is 2 or 3 || walks[i] is not {} walk)continue;
            var (from,to)=trip.Legs[i];
            Walk(i.ToString(),ids[from],ids[to],walk,nodes[from].MapId);
        }
        foreach(var entry in contacts??[])
        {
            var id="site:"+nodes.Count;
            var cell=terrain.OnMap(entry.Cell)!.Value;
            nodes.Add(new(id,id,cell.Map,cell.Point.X,cell.Point.Y,Source){ObjectiveStop="site"});
            Walk(id+":in","arrival",id,entry.Inbound,nodes[3].MapId);
            Walk(id+":out",id,trip.Return?"arrival":"finish",entry.Outbound,cell.Map);
        }
        List<string> access=service.Category switch
        {
            "Flight"=>["flight:990001","flight:990002"],"Portal"=>["portal:fixture"],_=>[]
        };
        var ride=new NavigationEdge("out","departure","arrival",service.Category,40,service.Category=="Flight"?100:0,
            service.Faction!,access,[],Source,"Fixture service");
        edges.Add(ride);
        if(trip.Return)edges.Add(ride with{Id="return",From="arrival",To="departure"});
        var stops=new List<NavigationStop>{new(1,"pickup"),new(2,"departure"),new(3,"site"),new(4,"finish")};
        var graph=new NavigationNetwork(row.Edition=="Retail"?RetailAtlas.Client:LocalTerrain.Client,1000,1300,nodes,edges,
            stops,[new("Fixture",Source),new(terrain.SourceTitle,terrain.SourceUrl)]){NativeRoutes=true};
        // Returning home must pass the site first, even if a ground route
        // from the departure directly to the hand-in also exists.
        return NavigationSolver.Find(graph,"start",stops.Select(s=>s.NodeId).ToArray(),200,row.Faction,access.ToHashSet());
    }
}
