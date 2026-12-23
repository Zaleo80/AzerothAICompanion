namespace AzerothAICompanion.Core;

public sealed record MapBounds(double Left, double Top, double Width, double Height)
{
    public bool Valid => double.IsFinite(Left) && double.IsFinite(Top) && double.IsFinite(Width)
        && double.IsFinite(Height) && Width > 0 && Height > 0;
    public MapPoint Apply(MapPoint point) => new(Left + point.X * Width, Top + point.Y * Height);
    public MapPoint Inverse(MapPoint point) => new((point.X - Left) / Width, (point.Y - Top) / Height);
    public bool Contains(MapPoint point) => point.X >= Left && point.X <= Left + Width
        && point.Y >= Top && point.Y <= Top + Height;
}

public sealed record MapLink(int MapId, int? ParentMapId, string Name, MapBounds? Bounds, string Kind = "Region");
public sealed record MapHierarchyReference(string ClientKey, long ObservedAt, List<MapLink> Maps);

/// <summary>Local display transforms only. Missing placements never invent a route or location.</summary>
public sealed class MapHierarchy(IEnumerable<MapLink> maps)
{
    private readonly Dictionary<int, MapLink> links = maps.ToDictionary(m => m.MapId);
    public MapLink? Find(int mapId) => links.GetValueOrDefault(mapId);
    public IEnumerable<MapLink> Children(int mapId) => links.Values.Where(m => m.ParentMapId == mapId);

    public MapPoint? Project(MapPoint point, int sourceMap, int targetMap)
    {
        var source = new Dictionary<int, MapPoint>();
        for (var depth = 0; depth < 16 && source.TryAdd(sourceMap, point); depth++)
        {
            if (Find(sourceMap) is not { ParentMapId: { } parent, Bounds: { Valid: true } bounds }) break;
            point = bounds.Apply(point); sourceMap = parent;
        }
        var steps = new List<MapBounds>();
        var seen = new HashSet<int>();
        for (var depth = 0; depth < 16 && seen.Add(targetMap); depth++)
        {
            if (source.TryGetValue(targetMap, out var common))
            {
                for (var i = steps.Count - 1; i >= 0; i--) common = steps[i].Inverse(common);
                return double.IsFinite(common.X) && double.IsFinite(common.Y) ? common : null;
            }
            if (Find(targetMap) is not { ParentMapId: { } parent, Bounds: { Valid: true } bounds }) break;
            steps.Add(bounds); targetMap = parent;
        }
        return null;
    }

    public IEnumerable<MapLink> Targets(int mapId)
    {
        foreach (var child in Children(mapId)) yield return child;
        // Cities remain directly selectable on a continent as well as on their containing region.
        if (Find(mapId)?.Kind != "Continent") yield break;
        foreach (var city in links.Values.Where(m => m.Kind == "City"
            && m.ParentMapId is { } zone && Find(zone)?.ParentMapId == mapId))
        {
            var first = Project(new(0, 0), city.MapId, mapId);
            var last = Project(new(1, 1), city.MapId, mapId);
            if (first is not null && last is not null)
                yield return city with { Bounds = new(first.X, first.Y, last.X - first.X, last.Y - first.Y) };
        }
    }

    public MapPoint? VisiblePosition(MapPoint? point, int? sourceMap, int targetMap) => point is not null && sourceMap is { } id
        && Project(point, id, targetMap) is { Valid: true } projected ? projected : null;

    public IEnumerable<MapPoi> Routes(IEnumerable<MapPoi> paths, int targetMap)
    {
        bool Ancestor(int source, int target)
        {
            var seen = new HashSet<int>();
            for (var depth = 0; depth < 16 && seen.Add(source); depth++)
            {
                if (source == target) return true;
                if (Find(source)?.ParentMapId is not { } parent) break;
                source = parent;
            }
            return false;
        }
        foreach (var path in paths.Where(p => p.Valid))
        {
            if (path.MapId == targetMap) { yield return path; continue; }
            // Region artwork overlaps neighbouring map bounds. Only project a route along its
            // ancestor chain; overlap is not evidence that a sibling's road belongs on this map.
            if (!Ancestor(path.MapId, targetMap) && !Ancestor(targetMap, path.MapId)) continue;
            if (path.Geometry != "Path" || path.ShapePoints is not { Count: >= 2 } shape) continue;
            var projected = shape.Select(p => Project(p, path.MapId, targetMap)).ToArray();
            // Clip each segment separately: leaving/re-entering a map must not draw an invented connector.
            List<MapPoint> run = [];
            var part = 0;
            MapPoi Pin() => path with { Id = path.Id + ":map:" + targetMap + ":" + part++, MapId = targetMap,
                X = run[0].X, Y = run[0].Y, ShapePoints = run, RouteDestination = false };
            for (var i = 1; i < projected.Length; i++)
            {
                if (projected[i - 1] is { } a && projected[i] is { } b && Clip(a, b) is { } segment)
                {
                    if (run.Count > 0 && run[^1] != segment.Start) { yield return Pin(); run = []; }
                    if (run.Count == 0) run.Add(segment.Start);
                    run.Add(segment.End);
                }
                else if (run.Count > 0) { yield return Pin(); run = []; }
            }
            if (run.Count > 0) yield return Pin();
        }
    }

    private static (MapPoint Start, MapPoint End)? Clip(MapPoint a, MapPoint b)
    {
        var start = 0d; var end = 1d; var dx = b.X - a.X; var dy = b.Y - a.Y;
        bool Edge(double p, double q)
        {
            if (p == 0) return q >= 0;
            var t = q / p;
            if (p < 0) start = Math.Max(start, t); else end = Math.Min(end, t);
            return start <= end;
        }
        if (!Edge(-dx, a.X) || !Edge(dx, 1 - a.X) || !Edge(-dy, a.Y) || !Edge(dy, 1 - a.Y)) return null;
        MapPoint At(double t) => new(Math.Clamp(a.X + t * dx, 0, 1), Math.Clamp(a.Y + t * dy, 0, 1));
        var first = At(start); var last = At(end);
        return first == last ? null : (first, last);
    }
}
