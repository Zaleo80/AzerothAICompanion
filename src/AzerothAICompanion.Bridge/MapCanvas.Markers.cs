using AzerothAICompanion.Core;

namespace AzerothAICompanion.Bridge;

internal sealed partial class MapCanvas
{
    internal static void DrawTargetArrow(Graphics graphics, RectangleF label, PointF anchor, float scale)
    {
        var dx = Math.Clamp(anchor.X, label.Left, label.Right) - anchor.X;
        var dy = Math.Clamp(anchor.Y, label.Top, label.Bottom) - anchor.Y;
        var length = MathF.Sqrt(dx * dx + dy * dy);
        if (length < scale) return;

        // Measure from the tip back to the closest label edge. Short gaps get a compact head.
        dx /= length;
        dy /= length;
        PointF At(float back, float side) =>
            new(anchor.X + dx * back - dy * side, anchor.Y + dy * back + dx * side);
        var head = Math.Min(8 * scale, length * .8f);
        var wing = Math.Min(4.5f * scale, head * .7f);
        var shaft = Math.Min(1.25f * scale, wing / 2);
        PointF[] arrow = [anchor, At(head, wing), At(head, shaft), At(length, shaft),
            At(length, -shaft), At(head, -shaft), At(head, -wing)];
        using var shadow = new SolidBrush(Color.FromArgb(165, Color.Black));
        using var edge = new Pen(Color.Black, 1.6f * scale) { LineJoin = System.Drawing.Drawing2D.LineJoin.Round };
        using var red = new SolidBrush(Color.FromArgb(239, 48, 42));
        var saved = graphics.Save();
        graphics.TranslateTransform(scale, 1.5f * scale);
        graphics.FillPolygon(shadow, arrow);
        graphics.Restore(saved);
        graphics.DrawPolygon(edge, arrow);
        graphics.FillPolygon(red, arrow);
    }

    private List<MapPoi> VisiblePoints()
    {
        var points = DisplayedPoints.ToList();
        var quests = new List<MapPoi>();
        // Nearby background interactions can share one symbol. Keep each explicitly
        // assigned destination so a player can select every contact in a plan.
        foreach (var pin in points.Where(pin => pin.Category == "Quest" && pin.Geometry == "Point")
            .OrderByDescending(pin => StepNumbers.ContainsKey(pin.Id))
            .ThenBy(pin => MapPoiIcons.SymbolFor(pin, Quest?.Invoke(pin)) switch
                { MapPoiSymbol.TurnIn => 0, MapPoiSymbol.Quest => 1, _ => 2 })
            .ThenBy(pin => StepNumbers.GetValueOrDefault(pin.Id, int.MaxValue)).ThenBy(pin => pin.Id, StringComparer.Ordinal))
        {
            var center = Project(new(pin.X, pin.Y));
            if (pin.AdviceAvailability.HasValue || !quests.Any(other => other.MapId == pin.MapId && Math.Abs(other.X - pin.X) <= .002
                && Math.Abs(other.Y - pin.Y) <= .002 && IconsOverlap(center, Project(new(other.X, other.Y)), PoiIconSize))) quests.Add(pin);
        }
        var ids = quests.Select(pin => pin.Id).ToHashSet(StringComparer.Ordinal);
        return points.Where(pin => pin.Category != "Quest" || pin.Geometry != "Point" || ids.Contains(pin.Id)).ToList();
    }

    private static bool IconsOverlap(PointF first, PointF second, float separation) =>
        Math.Abs(first.X - second.X) < separation && Math.Abs(first.Y - second.Y) < separation;

    internal Dictionary<string, PointF> AdviceIconPositions(IReadOnlyList<MapPoi> points)
    {
        var advised = points.Where(pin => pin.AdviceAvailability.HasValue && pin.Geometry is "Point" or "Area" && !pin.RouteDestination)
            .OrderBy(pin => StepNumbers.GetValueOrDefault(pin.Id, int.MaxValue)).ThenBy(pin => pin.Id, StringComparer.Ordinal)
            .Select(pin => (pin.Id, Anchor: IconPosition(pin, points))).ToList();
        var positions = new Dictionary<string, PointF>(StringComparer.Ordinal);
        if (advised.Count == 0) return positions;
        var reserved = points.Where(pin => pin.Geometry != "Path" && !pin.RouteDestination)
            .Select(pin => IconPosition(pin, points)).ToList();
        var separation = PoiIconSize + 6 * DeviceDpi / 96f;
        // Move only the symbol. The area outline and the leader stay anchored to the evidence.
        var priority = new List<PointF>(advised.Count + 1);
        if (lastFrame.Position is { } location)
        {
            var player = Project(location);
            reserved.Add(player);
            priority.Add(player);
        }
        foreach (var (id, anchor) in advised)
        {
            var position = anchor;
            if (ClientRectangle.Contains(Point.Round(anchor))
                && priority.Any(other => IconsOverlap(anchor, other, separation)))
                position = NearbyIconPosition(anchor, reserved, separation, rings: 3, priority: priority) ?? anchor;
            positions.Add(id, position);
            priority.Add(position);
            if (position != anchor) reserved.Add(position);
        }
        return positions;
    }

    // Place visible services after the player and numbered stops. A small screen grid bounds
    // collision checks even when the map contains hundreds of points. Never edit map coordinates.
    internal Dictionary<string, PointF> SymbolPositions(IReadOnlyList<MapPoi> points)
    {
        var positions = AdviceIconPositions(points);
        var scale = DeviceDpi / 96f;
        var spacing = PoiIconSize + 4 * scale;
        var margin = spacing / 2;
        var map = View.Rectangle(Width, Height);
        var grid = new Dictionary<(int, int), List<PointF>>();
        (int X, int Y) Cell(PointF p) => ((int)Math.Floor(p.X / spacing), (int)Math.Floor(p.Y / spacing));
        void Reserve(PointF p)
        {
            var cell = Cell(p);
            if (!grid.TryGetValue(cell, out var group)) grid[cell] = group = [];
            group.Add(p);
        }
        bool Clear(PointF p)
        {
            var (cx, cy) = Cell(p);
            for (int y = cy - 1; y <= cy + 1; y++)
            for (int x = cx - 1; x <= cx + 1; x++)
                if (grid.TryGetValue((x, y), out var group))
                    foreach (var other in group)
                        if (IconsOverlap(p, other, spacing)) return false;
            return true;
        }
        bool Fits(PointF p) => p.X >= Math.Max(0, map.X) + margin && p.X <= Math.Min(Width, map.X + map.Width) - margin
            && p.Y >= Math.Max(0, map.Y) + margin && p.Y <= Math.Min(Height, map.Y + map.Height) - margin;
        if (lastFrame.Position is {} player) Reserve(Project(player));
        foreach (var (id, p) in positions)
        {
            Reserve(p);
            Reserve(new(p.X + 11 * scale, p.Y - 10 * scale));
            if (StopTargets.ContainsKey(id)) Reserve(new(p.X + 38 * scale, p.Y + 10 * scale));
        }
        foreach (var note in TravelNotes)
            if (note.Position is {} target && note.PoiId == null) Reserve(Project(target));
        if (VisibleApproach(points) is { Later: true } approach)
        {
            var tail = ApproachPixels(approach);
            var last = tail[0];
            for (int i = 1; i < tail.Length; i++)
            {
                var a = tail[i - 1];
                var b = tail[i];
                var count = Math.Max(1, (int)Math.Ceiling(Math.Max(Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y)) / margin));
                for (int j = 1; j <= count; j++)
                {
                    var p = new PointF(a.X + (b.X - a.X) * j / count, a.Y + (b.Y - a.Y) * j / count);
                    if (IconsOverlap(p, last, margin / 2)) continue;
                    Reserve(p);
                    last = p;
                }
            }
        }
        var services = TravelNotes.Select(note => note.PoiId).OfType<string>().ToHashSet(StringComparer.Ordinal);
        var movable = new List<(MapPoi Pin, PointF Point)>();
        foreach (var pin in points)
        {
            if (pin.RouteDestination || pin.Geometry == "Path" || positions.ContainsKey(pin.Id)) continue;
            var center = IconPosition(pin, points);
            if (!ClientRectangle.Contains(Point.Round(center))) continue;
            if (pin.MapId >= 1_000_000_000 || pin.Category is "Mining" or "Herbalism" || pin.Geometry != "Point")
                Reserve(center);
            else movable.Add((pin, center));
        }
        // Keep isolated icons in place before looking for space for their neighbours.
        var crowded = new List<(MapPoi Pin, PointF Point)>();
        foreach (var item in movable.OrderByDescending(item => item.Pin.Id == centeredPoiId)
            .ThenByDescending(item => services.Contains(item.Pin.Id))
            .ThenByDescending(item => item.Pin.Category == "Flight")
            .ThenBy(item => item.Pin.Id, StringComparer.Ordinal))
        {
            if (!Clear(item.Point)) { crowded.Add(item); continue; }
            positions[item.Pin.Id] = item.Point;
            Reserve(item.Point);
        }
        foreach (var (pin, anchor) in crowded)
        {
            var center = anchor;
            foreach (var (x, y) in SymbolOffsets)
            {
                var candidate = new PointF(anchor.X + x * spacing / 2, anchor.Y + y * spacing / 2);
                if (!Fits(candidate) || !Clear(candidate)) continue;
                center = candidate;
                break;
            }
            positions[pin.Id] = center;
            Reserve(center);
        }
        return positions;
    }

    private static readonly (int X, int Y)[] SymbolOffsets =
        (from y in Enumerable.Range(-9, 19) from x in Enumerable.Range(-9, 19)
         let distance = x * x + y * y where distance is > 0 and <= 81
         orderby distance select (x, y)).ToArray();

    internal PointF IconPosition(MapPoi pin, IReadOnlyList<MapPoi> points)
    {
        var anchor = Project(new(pin.X, pin.Y));
        if (pin.Category != "Flight" || pin.Geometry != "Point" || lastFrame.Position is not { } player
            || !ClientRectangle.Contains(Point.Round(anchor))) return anchor;
        var center = Project(player);
        var margin = PoiIconSize / 2 + 3;
        if (!IconsOverlap(anchor, center, margin + 19)) return anchor;
        var distance = margin + 23;
        foreach (var direction in new PointF[] { new(1,0), new(-1,0), new(0,-1), new(0,1) })
        {
            var candidate = new PointF(center.X + direction.X * distance, center.Y + direction.Y * distance);
            if (candidate.X < margin || candidate.X > Width - margin || candidate.Y < margin || candidate.Y > Height - margin
                || IconsOverlap(candidate, anchor, margin)) continue;
            if (!points.Any(other => other.Id != pin.Id && other.Geometry != "Path"
                && IconsOverlap(candidate, Project(new(other.X, other.Y)), PoiIconSize))) return candidate;
        }
        return anchor;
    }

    private PointF? DestinationIconPosition(MapPoint destination, IReadOnlyList<MapPoi> points,
        IReadOnlyDictionary<string, PointF> advice)
    {
        var anchor = Project(destination);
        var centers = points.Where(pin => pin.Geometry != "Path" && !pin.RouteDestination)
            .Select(pin => advice.TryGetValue(pin.Id, out var icon) ? icon : Project(new(pin.X, pin.Y))).ToList();
        var separation = PoiIconSize / 2 + 17 * DeviceDpi / 96f;
        if (!centers.Any(center => IconsOverlap(anchor, center, separation))) return anchor;
        // A crowded edge may omit the extra X. Keep the interaction symbols readable.
        return NearbyIconPosition(anchor, centers, separation);
    }

    private PointF? NearbyIconPosition(PointF anchor, IReadOnlyList<PointF> centers, float separation, int rings = 1,
        IReadOnlyList<PointF>? priority = null)
    {
        var scale = DeviceDpi / 96f;
        var map = View.Rectangle(Width, Height);
        var margin = 16 * scale;
        bool Fits(PointF p) => p.X - margin >= Math.Max(0, map.X) && p.X + margin <= Math.Min(Width, map.X + map.Width)
            && p.Y - margin >= Math.Max(0, map.Y) && p.Y + margin <= Math.Min(Height, map.Y + map.Height);
        PointF[] offsets = [new(36, 24), new(-36, 24), new(36, -36), new(-36, -36), new(48, 0), new(-48, 0)];
        for (var ring = 1; ring <= rings; ring++)
        {
            foreach (var offset in offsets)
            {
                var candidate = new PointF(anchor.X + offset.X * scale * ring, anchor.Y + offset.Y * scale * ring);
                if (Fits(candidate) && !centers.Any(center => IconsOverlap(candidate, center, separation))) return candidate;
            }
        }
        if (priority is null) return null;

        // At a crowded map edge, search the gaps between the usual offsets. Keep the
        // player and earlier advice clear even if background icons must overlap a little.
        PointF? best = null;
        var clearance = 1f;
        for (var ring = 1; ring <= rings; ring++)
        for (var y = -ring; y <= ring; y++)
        for (var x = -ring; x <= ring; x++)
        {
            if (Math.Max(Math.Abs(x), Math.Abs(y)) != ring) continue;
            var candidate = new PointF(anchor.X + x * 36 * scale, anchor.Y + y * 36 * scale);
            if (!Fits(candidate) || priority.Any(center => IconsOverlap(candidate, center, separation))) continue;
            var distance = centers.Min(center => Math.Max(Math.Abs(center.X - candidate.X), Math.Abs(center.Y - candidate.Y)));
            if (distance >= separation) return candidate;
            if (distance <= clearance) continue;
            clearance = distance;
            best = candidate;
        }
        return best;
    }

    private void DrawDestination(Graphics graphics, MapPoint destination, IReadOnlyList<MapPoi> points,
        IReadOnlyDictionary<string, PointF> advice)
    {
        var anchor = Project(destination);
        if (DestinationIconPosition(destination, points, advice) is not { } icon) return;
        if (icon != anchor)
        {
            using var leader = new Pen(Color.FromArgb(190, 160, 30, 22), DeviceDpi / 96f);
            graphics.DrawLine(leader, anchor, icon);
        }
        DrawRouteDestination(graphics, icon, DeviceDpi / 96f);
    }
}
