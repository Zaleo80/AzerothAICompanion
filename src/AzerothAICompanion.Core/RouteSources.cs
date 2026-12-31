namespace AzerothAICompanion.Core;

// One solver consumes world positions in yards. Product-specific layers own all transforms.
internal interface IRouteTerrain
{
    const int OriginApproachYards=80;
    const int AreaApproachYards=40;
    static bool StationWalkRange(double squaredYards) =>
        squaredYards>AreaApproachYards*AreaApproachYards && squaredYards<=1200*1200;
    static bool PartialApproachRange(double squaredYards) =>
        squaredYards>4*AreaApproachYards*AreaApproachYards && squaredYards<=1200*1200;
    const int SwimCost=3;
    const int EndpointHeightTolerance=10;
    static bool MatchesHeight(double surface,double observed,double uncertainty=0) =>
        double.IsFinite(observed) && Math.Abs(surface-observed)+uncertainty<=EndpointHeightTolerance;
    bool RequiresQuestForAreaApproach => false;
    const int ApproachCandidates=8;
    string SourceUrl { get; }
    string SourceTitle { get; }
    string AccessNotice => "";
    bool PreferZoneFrame => false;
    bool SupportsEndpointHandoff => false;
    CitySurfaces? Surfaces(TerrainPoint a,TerrainPoint b) => null;
    TerrainPoint? World(int uiMap, MapPoint point);
    (int Map,MapPoint Point)? OnMap(TerrainPoint point,int? prefer=null);
    int? AreaMap(TerrainPoint point);
    double WalkingLowerBound(TerrainPoint a,TerrainPoint b);
    TerrainWalk? Find(TerrainPoint from,TerrainPoint to,CancellationToken token);
    bool HasAmbiguousFloor(TerrainPoint point) => false;
    bool MissingOriginSurface(TerrainPoint point) => false;
    bool MissingFlightApproach(TerrainPoint origin,TerrainPoint station) => HasAmbiguousFloor(origin);
    TerrainWalk? FindFlightApproach(TerrainPoint origin,TerrainPoint station,CancellationToken token) => null;
    TerrainWalk? FindQuestAreaApproach(TerrainPoint from,TerrainPoint area,CancellationToken token) => null;
    TerrainWalk? FindOriginApproach(TerrainPoint origin,TerrainPoint to,CancellationToken token) => null;
    TerrainWalk? BetweenAreas(TerrainPoint from,TerrainPoint to,CancellationToken token) => null;
    TerrainWalk? FindDestinationApproach(TerrainPoint from,TerrainPoint to,CancellationToken token) => null;
    double? SurfaceHeight(TerrainPoint point) => point.Z;
    double SurfaceUncertainty => 0;
    TerrainWalk? OnwardApproach(TerrainPoint origin,TerrainWalk walk,CancellationToken token) =>
        TerrainApproaches.Onward(this,origin,walk,token);
    (TerrainWalk Before,TerrainWalk After)? SeparatedWalk(TerrainPoint from,TerrainPoint to,CancellationToken token,bool allowNearby=false) => null;
    (TerrainWalk Before,TerrainWalk After)? SplitDetour(TerrainWalk walk,CancellationToken token) => null;
}

internal static class TerrainApproaches
{
    // A long excursion can return near the unmeasured origin on a different
    // level. Only the independently connected tail is eligible for display.
    internal static TerrainWalk? Onward(IRouteTerrain terrain,TerrainPoint origin,TerrainWalk walk,CancellationToken token)
    {
        if(origin.Z!=null || walk.Yards<600 || walk.Points.Count<3) return null;
        token.ThrowIfCancellationRequested();
        var start=walk.Points[0];
        var end=walk.Points[^1];
        double DistanceSquared(TerrainPoint p)=>Math.Pow(p.X-origin.X,2)+Math.Pow(p.Y-origin.Y,2);
        if(start.Map!=origin.Map || end.Map!=origin.Map || DistanceSquared(end)*4>walk.Yards*walk.Yards
            || terrain.SurfaceHeight(start) is not {} level || !double.IsFinite(level)) return null;
        var error=2*terrain.SurfaceUncertainty;
        double travelled=0,nearest=40*40;
        TerrainPoint? approach=null;
        for(var i=1;i<walk.Points.Count-1;i++)
        {
            token.ThrowIfCancellationRequested();
            var p=walk.Points[i];
            if(p.Map!=origin.Map)return null;
            var previous=walk.Points[i-1];
            travelled+=Math.Sqrt(Math.Pow(p.X-previous.X,2)+Math.Pow(p.Y-previous.Y,2));
            if(travelled<600)continue;
            var distance=DistanceSquared(p);
            if(distance>=nearest || terrain.SurfaceHeight(p) is not {} height)continue;
            var change=Math.Abs(height-level);
            if(!double.IsFinite(change) || change-error<=IRouteTerrain.EndpointHeightTolerance || change+error>40)continue;
            nearest=distance;
            approach=p;
        }
        if(approach is null || terrain.Find(approach,end,token) is not {} tail || tail.Points.Count<2
            || tail.Points[0]!=approach || tail.Points[^1]!=end || tail.Yards*2>=walk.Yards) return null;
        return tail;
    }
}

internal static class RouteSources
{
    internal static bool Available(CharacterState? state) => GameProduct.Retail(state)
        ? state?.NavigationOptions.Enabled == true && HasFrames(state)
        : LocalTerrain.Available(state);
    internal static bool HasFrames(CharacterState state) => GameProduct.Retail(state)
        ? GameFiles.RetailArtwork &&
          SqliteKnowledgeStore.ClientKey(state) == RetailAtlas.Client &&
          RetailAtlas.For(state).SourceClient == RetailAtlas.Client && RetailRoads.Catalogue.Count != 0
        : GameFiles.Forever && SqliteKnowledgeStore.ClientKey(state) != null;
    internal static IRouteTerrain Terrain(CharacterState state) => GameProduct.Retail(state)
        ? RetailTerrain.Instance.Value : LocalTerrain.Current;
    internal static TerrainWalk? StreetApproach(CharacterState state,IRouteTerrain terrain,TerrainPoint origin,
        TerrainPoint goal,List<Citation> sources,CancellationToken token)
    {
        if(terrain is not LocalTerrain forever || SqliteKnowledgeStore.ClientKey(state)!="Forever/1.60.1/71619")
            return null;
        var walk=ForeverApproaches.Find(forever,origin,goal,token);
        if(walk!=null)sources.Add(new("Mapzeroth Forever · approach candidates",ForeverApproaches.Source));
        return walk;
    }
    internal static LocalTravelData Travel(CharacterState state) => GameProduct.Retail(state)
        ? RetailAtlas.For(state).RoutingData : LocalNavigationPlanner.Travel;
    internal static string Revision(CharacterState state) => GameProduct.Retail(state)
        ? RetailAtlas.For(state).Revision : PublicNavigationData.Revision;
    // A provider callback can run on a different execution context from the request.
    internal static Func<IDisposable> CapturePin(CharacterState state)
    {
        if (GameProduct.Retail(state))
        {
            var atlas = RetailAtlas.For(state);
            return () => RetailAtlas.PinRoutes(state, atlas);
        }
        var generation = PublicNavigationData.Current;
        return () => PublicNavigationData.Use(generation);
    }
    internal static IDisposable Pin(CharacterState state) => GameProduct.Retail(state)
        ? RetailAtlas.PinRoutes(state) : PublicNavigationData.Pin();
}

internal sealed class RetailTerrain : IRouteTerrain
{
    internal const string Source = "https://wago.tools/db2/UiMapAssignment?build=12.1.7.71586";
    public string SourceUrl => Source;
    public string SourceTitle => "Retail terrain · "+RetailAtlas.Client;
    public string AccessNotice => "Retail route estimate · terrain and phase access unverified.";
    public bool PreferZoneFrame => true;
    public bool RequiresQuestForAreaApproach => true;
    public bool SupportsEndpointHandoff => true;
    public CitySurfaces? Surfaces(TerrainPoint a,TerrainPoint b) => CitySurfaces.For(a,b);
    public double SurfaceUncertainty => RetailRoads.Grid.HeightUncertainty;
    public double? SurfaceHeight(TerrainPoint point)
    {
        double x=4095.5-point.Y/Step, y=4095.5-point.X/Step;
        if(!double.IsFinite(x) || !double.IsFinite(y) || Math.Abs(x-Math.Round(x))>.00001 || Math.Abs(y-Math.Round(y))>.00001)
            return null;
        int col=(int)Math.Round(x),row=(int)Math.Round(y);
        var frame=frames[point.Map].FirstOrDefault(f=>f.Contains(col,row));
        return frame?.Data.Value.Height(col,row);
    }
    internal static readonly Lazy<RetailTerrain> Instance = new(() => new());
    private const double Step = 100d/24;
    private readonly ILookup<int,RetailRoads.Frame> frames = RetailRoads.Catalogue.Values
        .SelectMany(map => map.Regions).OrderByDescending(Full).ThenByDescending(f => (f.Bounds[2]-f.Bounds[0])*(f.Bounds[3]-f.Bounds[1]))
        .ToLookup(f => f.World);

    public TerrainPoint? World(int uiMap, MapPoint point)
    {
        if (!point.Valid || !RetailRoads.Catalogue.TryGetValue(uiMap,out var map)) return null;
        RetailRoads.Frame? match = null;
        foreach (var frame in map.Regions)
        {
            var b = frame.Bounds;
            if (point.X < b[4] || point.X > b[6] || point.Y < b[5] || point.Y > b[7]) continue;
            // Prefer a specific inset over the background. Equally specific overlapping insets are ambiguous.
            if (match != null)
            {
                if (Full(frame)) continue;
                if (!Full(match)) return null;
            }
            match = frame;
        }
        if (match == null) return null;
        var r = match.Bounds;
        return new(match.World,r[2]-(point.Y-r[5])*(r[2]-r[0])/(r[7]-r[5]),
            r[3]-(point.X-r[4])*(r[3]-r[1])/(r[6]-r[4]));
    }

    private static bool Full(RetailRoads.Frame f) => f.Bounds is [_,_,_,_,0,0,1,1];
    internal static MapPoint? Project(RetailRoads.Frame f,TerrainPoint p)
    {
        var b = f.Bounds;
        if (p.Map != f.World || p.X < b[0] || p.X > b[2] || p.Y < b[1] || p.Y > b[3]) return null;
        return new(b[4]+(b[3]-p.Y)/(b[3]-b[1])*(b[6]-b[4]),b[5]+(b[2]-p.X)/(b[2]-b[0])*(b[7]-b[5]));
    }

    public (int Map,MapPoint Point)? OnMap(TerrainPoint p,int? prefer=null)
    {
        foreach (var f in frames[p.Map])
        {
            if (prefer.HasValue && f.MapId != prefer || Project(f,p) is not {} point) continue;
            if (World(f.MapId,point) is {} back && back.Map == p.Map &&
                Math.Abs(back.X-p.X)<.001 && Math.Abs(back.Y-p.Y)<.001) return (f.MapId,point);
        }
        return null;
    }

    public int? AreaMap(TerrainPoint point) => frames[point.Map].Where(f=>Project(f,point)!=null)
        .MinBy(f=>(f.Bounds[2]-f.Bounds[0])*(f.Bounds[3]-f.Bounds[1]))?.MapId;
    public bool MissingOriginSurface(TerrainPoint point)
    {
        var mapped=false;
        foreach (var frame in frames[point.Map])
        {
            if (Project(frame,point) is not {} p) continue;
            mapped=true;
            if (frame.Nearest(p,true,point.Z) is {} cell && frame.Linked(cell.X,cell.Y)) return false;
        }
        return mapped;
    }
    public bool MissingFlightApproach(TerrainPoint origin,TerrainPoint station)
    {
        if (origin.Map!=station.Map || station.Z is null || origin.Z!=null) return false;
        if (Surfaces(origin,station)?.Connected(origin,station)==true) return false;
        var mapped=false;
        foreach (var frame in frames[origin.Map])
        {
            if (Project(frame,origin) is not {} a || Project(frame,station) is not {} b) continue;
            mapped=true;
            if (frame.Nearest(a,true) is {} first && frame.Linked(first.X,first.Y)
                && frame.Nearest(b,true,station.Z) is {} last && frame.Linked(last.X,last.Y)) return false;
        }
        return mapped;
    }
    public double WalkingLowerBound(TerrainPoint a,TerrainPoint b) =>
        Math.Max(0, Math.Sqrt(Math.Pow(a.X-b.X,2)+Math.Pow(a.Y-b.Y,2))-10*Step)/7;

    public TerrainWalk? Find(TerrainPoint from,TerrainPoint to,CancellationToken token) =>
        FindPath(from,to,false,token);

    public TerrainWalk? FindOriginApproach(TerrainPoint origin,TerrainPoint to,CancellationToken token) =>
        FindPath(origin,to,true,token);

    public TerrainWalk? FindQuestAreaApproach(TerrainPoint from,TerrainPoint area,CancellationToken token) =>
        area.Z!=null ? null : FindPath(from,area,false,token,nearbyEnd:true);

    public TerrainWalk? FindDestinationApproach(TerrainPoint from,TerrainPoint to,CancellationToken token)
    {
        if(to.Z!=null || from.Map!=to.Map)return null;
        var remaining=RetailRoads.SearchLimit;
        return FindPath(from,to,false,token,true,0,IRouteTerrain.OriginApproachYards,ref remaining);
    }

    public TerrainWalk? FindFlightApproach(TerrainPoint origin,TerrainPoint station,CancellationToken token)
    {
        var distance=Math.Pow(origin.X-station.X,2)+Math.Pow(origin.Y-station.Y,2);
        if (station.Z==null || !IRouteTerrain.StationWalkRange(distance)) return null;
        var walk=FindPath(origin,station,false,token,nearbyEnd:true);
        if (!IRouteTerrain.PartialApproachRange(distance))
        {
            // At short range require a real approach from the snapped origin.
            // Neither snapping toward the station nor an open start counts as progress.
            if (walk is not {Points.Count:>=2}) return null;
            double Gap(TerrainPoint p)=>Math.Sqrt(Math.Pow(p.X-station.X,2)+Math.Pow(p.Y-station.Y,2));
            var progress=Math.Min(Math.Sqrt(distance),Gap(walk.Points[0]))-Gap(walk.Points[^1]);
            return progress>=IRouteTerrain.AreaApproachYards/2d ? walk : null;
        }
        if (walk is {Points.Count:>=2}) return walk;
        return MiddleWalk(origin,station,distance,token);
    }

    public TerrainWalk? BetweenAreas(TerrainPoint from,TerrainPoint to,CancellationToken token)
    {
        var distanceSquared=Math.Pow(from.X-to.X,2)+Math.Pow(from.Y-to.Y,2);
        if (to.Z!=null || !IRouteTerrain.PartialApproachRange(distanceSquared)) return null;
        return MiddleWalk(from,to,distanceSquared,token);
    }

    // Leave at least half an approach radius between the two search discs.
    // The middle section never connects directly to the player or destination.
    private TerrainWalk? MiddleWalk(TerrainPoint origin,TerrainPoint target,double distanceSquared,CancellationToken token)
    {
        var remaining=RetailRoads.SearchLimit;
        var available=(int)Math.Floor(Math.Sqrt(distanceSquared))-IRouteTerrain.AreaApproachYards/2;
        // First keep the full destination radius. When that fails, a patch
        // closer to the target may allow a wider search around the origin
        // without reducing the verified section between the two discs.
        const int area=IRouteTerrain.AreaApproachYards;
        for (int endRadius=area;endRadius>=area/2;endRadius-=area/4)
        {
            var radius=Math.Min(IRouteTerrain.OriginApproachYards,available-endRadius);
            if (radius<=0) continue;
            var middle=FindPath(origin,target,true,token,true,radius,endRadius,ref remaining);
            if (middle is {Points.Count:>=2}) return middle;
            if (radius==IRouteTerrain.OriginApproachYards || remaining==0) break;
        }
        return null;
    }

    private TerrainWalk? FindPath(TerrainPoint from,TerrainPoint to,bool nearby,CancellationToken token,bool nearbyEnd=false)
    {
        var remaining=RetailRoads.SearchLimit;
        return FindPath(from,to,nearby,token,nearbyEnd,IRouteTerrain.OriginApproachYards,
            IRouteTerrain.AreaApproachYards,ref remaining);
    }

    private TerrainWalk? FindPath(TerrainPoint from,TerrainPoint to,bool nearby,CancellationToken token,bool nearbyEnd,
        int startRadius,int endRadius,ref int remaining)
    {
        if (from.Map != to.Map) return null;
        RetailRoads.Frame? previous=null;
        foreach (var frame in frames[from.Map])
        {
            token.ThrowIfCancellationRequested();
            if (Project(frame,from) is not {} a || Project(frame,to) is not {} b) continue;
            if (previous!=null && previous.Contains(frame.Left,frame.Top)
                && previous.Contains(frame.Right,frame.Bottom)) continue;
            previous=frame;
            var map = RetailRoads.Catalogue[frame.MapId];
            var last=frame.Nearest(b,true,to.Z);
            var first=frame.Nearest(a,true,from.Z);
            if (!nearby && first==null || !nearbyEnd && last==null) continue;
            // Snapping two distinct positions to one isolated surface supplies
            // no walk to a measured station. Exact handoffs are handled separately.
            if (!nearbyEnd && to.Z!=null && last!=null && !frame.Linked(last.X,last.Y)
                && (Math.Abs(from.X-to.X)>=.01 || Math.Abs(from.Y-to.Y)>=.01)) continue;
            // A measured floor conflict cannot be resolved by moving the player.
            if (nearby && from.Z!=null && first==null && frame.Nearest(a,true)!=null) return null;
            List<RetailRoads.Cell> starts=nearby ? frame.NearbyStarts(a,first,last,token,startRadius,from.Z) : [first!];
            if (starts.Count==0) continue;
            List<RetailRoads.Cell> goals=nearbyEnd ?
                frame.NearbyStarts(b,last,first,token,endRadius,to.Z) : [last!];
            // A frame boundary can cut a connected patch in two. Try another
            // projection of the same world without renewing the search budget.
            if (remaining<starts.Count) return null;
            var path=map.RouteBetween(starts,goals,true,token,ref remaining,nearby ? a : null);
            if (path.Count==0 && !nearby && !nearbyEnd && remaining>0 && frame.Data.Value.HasCorridors)
            {
                // A long detour can exhaust the continental search. Try the
                // smallest enclosing zone on this grid first. Reuse the two
                // validated cells verbatim, without a second height or snap choice.
                var start=starts[0];
                var goal=goals[0];
                var zone=frames[frame.World].Where(f=>f!=frame && Full(f)
                    && frame.Contains(f.Left,f.Top) && frame.Contains(f.Right,f.Bottom)
                    && f.Contains(start.X,start.Y) && f.Contains(goal.X,goal.Y)
                    && Project(f,from)!=null && Project(f,to)!=null)
                    .MinBy(f=>(f.Right-f.Left+1)*(f.Bottom-f.Top+1));
                if (zone!=null)
                {
                    var local=RetailRoads.Catalogue[zone.MapId].RouteBetween(
                        [zone.At(start.X,start.Y)],[zone.At(goal.X,goal.Y)],true,token,ref remaining,useCorridors:true);
                    if (local.Count is >0 and <=32768) return BuildWalk(zone,local,false);
                }
                // A route may leave the zone. Spend only the remaining budget.
                path=map.RouteBetween(starts,goals,true,token,ref remaining,useCorridors:true);
            }
            if (path.Count==0) continue;
            if (path.Count>32768) return null;
            return BuildWalk(frame,path,nearby);
        }
        return null;
    }

    private static TerrainWalk BuildWalk(RetailRoads.Frame frame,List<RetailRoads.Cell> path,bool nearby)
    {
        int waterSteps=path.Skip(1).Count(cell=>cell.Water);
        return new(path.Select(cell => new TerrainPoint(frame.World,(4095.5-cell.Y)*Step,
            (4095.5-cell.X)*Step)).ToList(),(path.Count-1+waterSteps*(IRouteTerrain.SwimCost-1))*Step,
            waterSteps>0 || path[0].Water) { WaterYards=waterSteps*Step, NearbyStart=nearby, PathMapId=frame.MapId };
    }

    // Display only. The two components never create an edge in the travel graph.
    public (TerrainWalk Before,TerrainWalk After)? SeparatedWalk(TerrainPoint from,TerrainPoint to,CancellationToken token,bool allowNearby=false)
    {
        var span=Math.Sqrt(Math.Pow(from.X-to.X,2)+Math.Pow(from.Y-to.Y,2));
        if (from.Map!=to.Map || !double.IsFinite(span) || span is <80 or >1200) return null;
        foreach (var frame in frames[from.Map])
        {
            token.ThrowIfCancellationRequested();
            if (Project(frame,from) is not {} a || Project(frame,to) is not {} b) continue;
            var start=frame.Nearest(a,true,from.Z);
            var end=frame.Nearest(b,true,to.Z);
            if (start!=null && end!=null && frame.SeparatedPaths([start],[end],span,token) is {} exact)
                return (BuildWalk(frame,exact.Before,false),BuildWalk(frame,exact.After,false));
            // Only a missing walk can use nearby sections. Keep a measured
            // destination on its exact height-compatible cell. The sum of
            // endpoint offsets and the interior gap may not exceed half the span.
            if (!allowNearby || from.Z!=null || to.Z!=null && end==null ||
                !IRouteTerrain.PartialApproachRange(span*span))
            {
                if (start==null || end==null) continue;
                return null;
            }
            int radius=(int)Math.Floor(span/2);
            var starts=frame.NearbyStarts(a,start,end,token,Math.Min(radius,IRouteTerrain.OriginApproachYards));
            List<RetailRoads.Cell> ends=to.Z==null ? frame.NearbyStarts(b,end,start,token,
                Math.Min(radius,IRouteTerrain.AreaApproachYards)) : [];
            if (starts.Count==0 && ends.Count==0) return null;
            if (start!=null) starts.Insert(0,start);
            if (end!=null) ends.Insert(0,end);
            if (frame.SeparatedPaths(starts,ends,span,token,a,b) is not {} paths) return null;
            return (BuildWalk(frame,paths.Before,paths.Before[0]!=start),
                BuildWalk(frame,paths.After,false) with {NearbyEnd=paths.After[^1]!=end});
        }
        return null;
    }
}
