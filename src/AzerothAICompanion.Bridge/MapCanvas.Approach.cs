using System.Drawing.Drawing2D;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Bridge;

// Display only. The first point is the end of the solved walk, not the NPC or an inferred door.
internal sealed record MapApproach(string Id, int MapId, List<MapPoint> Tail, bool Later, bool Floor)
{
    internal static MapApproach? Project(MapPoi pin, NavigationLeg leg, MapHierarchy hierarchy, bool later, bool floor)
    {
        if (!leg.Edge.HasGroundGeometry || leg.From.MapId != leg.To.MapId) return null;
        var source = leg.From.MapId;
        if (source != pin.MapId && !Ancestor(source, pin.MapId) && !Ancestor(pin.MapId, source)) return null;
        var tail = new List<MapPoint>();
        for (var i = leg.Edge.ShapePoints.Count - 1; i >= 0; i--)
        {
            if (hierarchy.VisiblePosition(leg.Edge.ShapePoints[i], source, pin.MapId) is not {} p) break;
            if (tail.Count == 0 || p != tail[^1]) tail.Add(p);
        }
        return tail.Count < 2 ? null : new(pin.Id, pin.MapId, tail, later, floor);

        bool Ancestor(int id, int child)
        {
            for (var depth = 0; depth < 16 && hierarchy.Find(child)?.ParentMapId is int parent; depth++)
            {
                if (parent == id) return true;
                child = parent;
            }
            return false;
        }
    }
}

internal sealed partial class MapCanvas
{
    internal MapApproach? Approach;
    private MapApproach? VisibleApproach(IEnumerable<MapPoi> points) =>
        Approach is {} approach && points.Any(p => p.MapId == approach.MapId && p.Id == approach.Id
            && p.AdviceAvailability.HasValue) ? approach : null;

    internal PointF[] ApproachPixels(MapApproach approach)
    {
        var tail = new List<PointF> { Project(approach.Tail[0]) };
        // A winding stair can consume an entire preview under a single icon. Measure
        // outward extent as well as distance along the walk, retaining every turn.
        var radius = 130f * DeviceDpi / 96f;
        var remaining = 4 * radius;
        for (var i = 1; i < approach.Tail.Count && remaining > 0; i++)
        {
            var a = tail[^1];
            var b = Project(approach.Tail[i]);
            var dx = b.X - a.X;
            var dy = b.Y - a.Y;
            var length = MathF.Sqrt(dx * dx + dy * dy);
            if (length < .001f) continue;
            var x = a.X - tail[0].X;
            var y = a.Y - tail[0].Y;
            // Clip on the last segment, including a long straight road at high zoom.
            var outward = (x * dx + y * dy) / length;
            var limit = MathF.Sqrt(Math.Max(0, radius * radius - x * x - y * y + outward * outward)) - outward;
            var segmentLimit = Math.Min(limit, remaining);
            if (length >= segmentLimit)
            {
                if (segmentLimit > 0) tail.Add(new(a.X + dx * segmentLimit / length, a.Y + dy * segmentLimit / length));
                break;
            }
            tail.Add(b);
            remaining -= length;
        }
        return tail.ToArray();
    }

    private void DrawApproach(Graphics g, RectangleF map, List<MapPoi> points)
    {
        if (VisibleApproach(points) is not {} approach) return;
        var tail = ApproachPixels(approach);
        if (tail.Length < 2) return;
        var saved = g.Save();
        g.SetClip(map, CombineMode.Intersect);
        var scale = DeviceDpi / 96f;
        using var outline = new Pen(Color.FromArgb(195, 40, 24, 8), 6 * scale) { LineJoin = LineJoin.Round };
        using var gold = new Pen(Color.Gold, 3 * scale) { DashPattern = [3, 2], LineJoin = LineJoin.Round };
        var end = tail[0];
        var ring = new RectangleF(end.X - 21 * scale, end.Y - 21 * scale, 42 * scale, 42 * scale);
        g.DrawEllipse(outline, ring);
        g.DrawEllipse(gold, ring);
        g.Restore(saved);
    }
}
