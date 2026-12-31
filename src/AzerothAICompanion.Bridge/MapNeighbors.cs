using AzerothAICompanion.Core;

namespace AzerothAICompanion.Bridge;

// Browsing only. Use projected selection outlines or owned terrain strips.
// The rectangular artwork bounds overlap and by themselves cannot identify land.
internal sealed class MapNeighbors
{
    private readonly List<(MapLink Target, MapPoint[] Polygon)> polygons = [];
    private readonly Dictionary<int,List<(MapLink Target,MapBounds Part)>> land = [];

    internal MapLink? ContinentLand(MapPoint point)
    {
        if (!land.TryGetValue((int)(point.Y*100),out var strips)) return null;
        MapLink? match=null;
        foreach (var (target,part) in strips)
        {
            if (!part.Contains(point)) continue;
            if (match!=null && match.MapId!=target.MapId) return null;
            match=target;
        }
        return match;
    }

    internal MapNeighbors(int? mapId,CharacterState? state=null)
    {
        if (GameProduct.Retail(state))
        {
            if (mapId is not {} id || state==null || SqliteKnowledgeStore.ClientKey(state)!=RetailAtlas.Client) return;
            var atlas=RetailAtlas.For(state);
            foreach (var (target,part) in atlas.ContinentStrips(id))
            {
                for(int row=(int)(part.Top*100);row<=(int)((part.Top+part.Height)*100);row++)
                {
                    if (!land.TryGetValue(row,out var strips)) land[row]=strips=[];
                    strips.Add((target,part));
                }
            }
            foreach (var (target,part) in atlas.NeighborStrips(id,Reach))
            {
                if (part.Left>1+Reach || part.Top>1+Reach || part.Left+part.Width < -Reach || part.Top+part.Height < -Reach)
                    continue;
                polygons.Add((target,[part.Apply(new(0,0)),part.Apply(new(1,0)),part.Apply(new(1,1)),part.Apply(new(0,1))]));
            }
            return;
        }
        var links = MapCatalog.ReferenceHierarchy.Maps;
        if (links.FirstOrDefault(m => m.MapId == mapId) is not
            { Kind: "Region", Bounds: { Valid: true } bounds } source || MapSelectionArea.For(source) is null) return;

        var available = MapCatalog.WorldMaps.Select(m => m.Id).ToHashSet();
        foreach (var target in links)
        {
            if (target.MapId == mapId || target.ParentMapId != source.ParentMapId || target.Kind != "Region"
                || !available.Contains(target.MapId) || MapSelectionArea.For(target) is not { } area) continue;
            Add(target,area.Outline.Select(bounds.Inverse).ToArray());
            foreach (var island in area.Islands) Add(target,island.Select(bounds.Inverse).ToArray());
        }
    }

    private void Add(MapLink target,MapPoint[] polygon)
    {
        if (polygon.All(p => p.X < -Reach) || polygon.All(p => p.X > 1 + Reach)
            || polygon.All(p => p.Y < -Reach) || polygon.All(p => p.Y > 1 + Reach)) return;
        polygons.Add((target, polygon));
    }

    // Limit the search past the artwork to avoid jumping across open water.
    private const double Reach = .3;

    internal MapLink? Hit(Point pixel, Size size, MapViewport view, int dpi)
    {
        if (polygons.Count == 0 || !new Rectangle(Point.Empty, size).Contains(pixel)
            || view.Unproject(pixel.X, pixel.Y, size.Width, size.Height) is not { } point) return null;
        var left = pixel.X;
        var right = size.Width - 1 - pixel.X;
        var top = pixel.Y;
        var bottom = size.Height - 1 - pixel.Y;
        var distance = Math.Min(Math.Min(left, right), Math.Min(top, bottom));
        var edge = distance < Math.Min(18 * dpi / 96, Math.Min(size.Width, size.Height) / 10);
        var vertical = edge && distance == Math.Min(top, bottom);
        var forward = vertical ? bottom < top : right < left;
        var axis = vertical ? point.Y : point.X;
        var cross = vertical ? point.X : point.Y;
        var nearest = Reach + (forward ? 1 - axis : axis);
        MapLink? beyond = null;
        foreach (var (target, polygon) in polygons)
        {
            // Count crossings for containment. At an edge, the nearest outward
            // crossing also finds the first zone beyond a cropped viewport.
            var inside = false;
            var a = polygon[^1];
            foreach (var b in polygon)
            {
                var u = vertical ? a.X : a.Y;
                var v = vertical ? b.X : b.Y;
                if ((u > cross) != (v > cross))
                {
                    var start = vertical ? a.Y : a.X;
                    var end = vertical ? b.Y : b.X;
                    var delta = start + (cross - u) / (v - u) * (end - start) - axis;
                    if (delta > 0) inside = !inside;
                    var outward = forward ? delta : -delta;
                    if (edge && outward >= 0 && outward < nearest)
                    {
                        nearest = outward;
                        beyond = target;
                    }
                }
                a = b;
            }
            if (inside) return target;
        }
        return beyond;
    }
}
