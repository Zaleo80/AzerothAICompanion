namespace AzerothAICompanion.Core;

// One solver consumes world positions in yards. Product-specific layers own all transforms.
internal interface IRouteTerrain
{
    const int OriginApproachYards=80;
    const int AreaApproachYards=40;
    static bool FlightApproachRange(double squaredYards) =>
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
    internal static LocalTravelData Travel(CharacterState state) => GameProduct.Retail(state)
        ? RetailAtlas.For(state).RoutingData : LocalNavigationPlanner.Travel;
    internal static string Revision(CharacterState state) => GameProduct.Retail(state)
        ? RetailAtlas.For(state).Revision : PublicNavigationData.Revision;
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
    private static MapPoint? Project(RetailRoads.Frame f,TerrainPoint p)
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
        foreach (var frame in frames[origin.Map])
        {
            if (Project(frame,origin) is not {} a || Project(frame,station) is not {} b) continue;
            return frame.Nearest(a,true)==null || frame.Nearest(b,true,station.Z)==null;
        }
        return false;
    }
    public double WalkingLowerBound(TerrainPoint a,TerrainPoint b) =>
        Math.Max(0, Math.Sqrt(Math.Pow(a.X-b.X,2)+Math.Pow(a.Y-b.Y,2))-10*Step)/7;

    public TerrainWalk? Find(TerrainPoint from,TerrainPoint to,CancellationToken token) =>
        FindPath(from,to,false,token);

    public TerrainWalk? FindOriginApproach(TerrainPoint origin,TerrainPoint to,CancellationToken token) =>
        FindPath(origin,to,true,token);

    public TerrainWalk? FindQuestAreaApproach(TerrainPoint from,TerrainPoint area,CancellationToken token) =>
        area.Z!=null ? null : FindPath(from,area,false,token,nearbyEnd:true);

    public TerrainWalk? FindFlightApproach(TerrainPoint origin,TerrainPoint station,CancellationToken token)
    {
        var distance=Math.Pow(origin.X-station.X,2)+Math.Pow(origin.Y-station.Y,2);
        if (station.Z==null || !IRouteTerrain.FlightApproachRange(distance)) return null;
        var walk=FindPath(origin,station,false,token,nearbyEnd:true);
        if (walk is {Points.Count:>=2}) return walk;
        // Leave at least half an approach radius between the two search discs.
        // Never join this middle section to a ride or to the player's position.
        var radius=Math.Min(IRouteTerrain.OriginApproachYards,
            (int)Math.Floor(Math.Sqrt(distance))-IRouteTerrain.AreaApproachYards*3/2);
        if (radius<=0) return null;
        var middle=FindPath(origin,station,true,token,nearbyEnd:true,startRadius:radius);
        return middle is {Points.Count:>=2} ? middle : null;
    }

    public TerrainWalk? BetweenAreas(TerrainPoint from,TerrainPoint to,CancellationToken token)
    {
        const int span=IRouteTerrain.OriginApproachYards+IRouteTerrain.AreaApproachYards;
        var distanceSquared=Math.Pow(from.X-to.X,2)+Math.Pow(from.Y-to.Y,2);
        if (to.Z!=null || distanceSquared<=span*span || distanceSquared>1200*1200)
            return null;
        return FindPath(from,to,true,token,nearbyEnd:true);
    }

    private TerrainWalk? FindPath(TerrainPoint from,TerrainPoint to,bool nearby,CancellationToken token,bool nearbyEnd=false,
        int startRadius=IRouteTerrain.OriginApproachYards)
    {
        if (from.Map != to.Map) return null;
        foreach (var frame in frames[from.Map])
        {
            token.ThrowIfCancellationRequested();
            if (Project(frame,from) is not {} a || Project(frame,to) is not {} b) continue;
            var map = RetailRoads.Catalogue[frame.MapId];
            var last=frame.Nearest(b,true,to.Z);
            var first=frame.Nearest(a,true,from.Z);
            if (!nearby && first==null || !nearbyEnd && last==null) continue;
            // A measured floor conflict cannot be resolved by moving the player.
            if (nearby && from.Z!=null && first==null && frame.Nearest(a,true)!=null) return null;
            List<RetailRoads.Cell> starts=nearby ? frame.NearbyStarts(a,first,last,token,startRadius,from.Z) : [first!];
            if (starts.Count==0) return null;
            List<RetailRoads.Cell> goals=nearbyEnd ?
                frame.NearbyStarts(b,last,first,token,IRouteTerrain.AreaApproachYards,to.Z) : [last!];
            var path=map.RouteBetween(starts,goals,true,token);
            if (path.Count is 0 or > 32768) return null;
            int waterSteps=path.Skip(1).Count(cell=>cell.Water);
            return new(path.Select(cell => new TerrainPoint(frame.World,(4095.5-cell.Y)*Step,
                (4095.5-cell.X)*Step)).ToList(),(path.Count-1+waterSteps*(IRouteTerrain.SwimCost-1))*Step,
                waterSteps>0 || path[0].Water) { NearbyStart=nearby };
        }
        return null;
    }
}
