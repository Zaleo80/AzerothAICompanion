using AzerothAICompanion.Core;

namespace AzerothAICompanion.Bridge;

// Browsing only. Project the continent's selection outlines into the zone artwork.
// The rectangular artwork bounds overlap and by themselves cannot identify land.
internal sealed class MapNeighbors
{
    private readonly List<(MapLink Target, MapPoint[] Polygon)> polygons = [];

    internal MapNeighbors(int? mapId)
    {
        var links = MapCatalog.ReferenceHierarchy.Maps;
        if (links.FirstOrDefault(m => m.MapId == mapId) is not
            { Kind: "Region", Bounds: { Valid: true } bounds } source || MapSelectionArea.For(source) is null) return;

        var available = MapCatalog.WorldMaps.Select(m => m.Id).ToHashSet();
        foreach (var target in links)
        {
            if (target.MapId == mapId || target.ParentMapId != source.ParentMapId || target.Kind != "Region"
                || !available.Contains(target.MapId) || MapSelectionArea.For(target) is not { } area) continue;
            Add(area.Outline);
            foreach (var island in area.Islands) Add(island);

            void Add(MapPoint[] outline)
            {
                var polygon = outline.Select(bounds.Inverse).ToArray();
                if (polygon.All(p => p.X < -Reach) || polygon.All(p => p.X > 1 + Reach)
                    || polygon.All(p => p.Y < -Reach) || polygon.All(p => p.Y > 1 + Reach)) return;
                polygons.Add((target, polygon));
            }
        }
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
