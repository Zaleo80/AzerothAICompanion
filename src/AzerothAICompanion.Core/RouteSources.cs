namespace AzerothAICompanion.Core;

// One solver consumes world positions in yards. Product-specific layers own all transforms.
internal interface IRouteTerrain
{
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
    TerrainWalk? FindQuestAreaApproach(TerrainPoint from,TerrainPoint area,CancellationToken token) => null;
    TerrainWalk? FindOriginApproach(TerrainPoint origin,TerrainPoint to,CancellationToken token) => null;
    TerrainWalk? BetweenAreas(TerrainPoint from,TerrainPoint to,CancellationToken token) => null;
    TerrainWalk? OnwardApproach(TerrainPoint origin,TerrainWalk walk,CancellationToken token) => null;
    (TerrainWalk Before,TerrainWalk After)? SplitDetour(TerrainWalk walk,CancellationToken token) => null;
}

internal static class RouteSources
{
    internal static bool Available(CharacterState? state) => GameProduct.Retail(state)
        ? state?.NavigationOptions.Enabled == true && GameFiles.RetailArtwork &&
          SqliteKnowledgeStore.ClientKey(state) == RetailAtlas.Client &&
          RetailAtlas.For(state).SourceClient == RetailAtlas.Client && RetailRoads.Catalogue.Count != 0
        : LocalTerrain.Available(state);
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
    public bool SupportsEndpointHandoff => true;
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
    public double WalkingLowerBound(TerrainPoint a,TerrainPoint b) =>
        Math.Max(0, Math.Sqrt(Math.Pow(a.X-b.X,2)+Math.Pow(a.Y-b.Y,2))-10*Step)/7;

    public TerrainWalk? Find(TerrainPoint from,TerrainPoint to,CancellationToken token)
    {
        if (from.Map != to.Map) return null;
        foreach (var frame in frames[from.Map])
        {
            token.ThrowIfCancellationRequested();
            if (Project(frame,from) is not {} a || Project(frame,to) is not {} b) continue;
            var map = RetailRoads.Catalogue[frame.MapId];
            if (frame.Nearest(a,true) is not {} first || frame.Nearest(b,true) is not {} last) continue;
            var path = map.Route(first,last,true,token);
            if (path.Count is 0 or > 32768) return null;
            return new(path.Select(cell => new TerrainPoint(frame.World,(4095.5-cell.Y)*Step,
                (4095.5-cell.X)*Step)).ToList(),(path.Count-1)*Step,false);
        }
        return null;
    }
}
