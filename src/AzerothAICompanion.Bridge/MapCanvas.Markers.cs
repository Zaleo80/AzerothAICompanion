using AzerothAICompanion.Core;

namespace AzerothAICompanion.Bridge;

internal sealed partial class MapCanvas
{
    internal static void DrawTargetArrow(Graphics graphics, RectangleF label, PointF anchor, float scale) =>
        DrawArrow(graphics, new(Math.Clamp(anchor.X, label.Left, label.Right),
            Math.Clamp(anchor.Y, label.Top, label.Bottom)), anchor, scale, 0);

    private void DrawPinArrow(Graphics graphics, PointF icon, PointF anchor) =>
        DrawArrow(graphics, icon, anchor, DeviceDpi / 96f, PoiIconSize / 2);

    private static void DrawArrow(Graphics graphics, PointF origin, PointF anchor, float scale, float inset)
    {
        var dx = origin.X - anchor.X;
        var dy = origin.Y - anchor.Y;
        var distance = MathF.Sqrt(dx * dx + dy * dy);
        var length = distance - inset;
        if (length < scale) return;

        // Measure from the true location back to the label or pin edge.
        dx /= distance;
        dy /= distance;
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

    private sealed record MarkerObstacles(IEnumerable<RectangleF> Labels, List<PointF[]> Paths, float Scale)
    {
        public bool Clear(PointF center, Size number, bool checkPath = true)
        {
            var radius = 14 * Scale + 2;
            var icon = new RectangleF(center.X - radius, center.Y - radius, radius * 2, radius * 2);
            if (!ClearBounds(icon)) return false;
            return number.IsEmpty || ClearBounds(new RectangleF(icon.Right, icon.Top - 8, number.Width, number.Height));

            bool ClearBounds(RectangleF bounds)
            {
                bounds.Inflate(6 * Scale, 6 * Scale);
                foreach (var label in Labels)
                    if (bounds.IntersectsWith(label)) return false;
                if (!checkPath) return true;
                bounds.Inflate(5 * Scale, 5 * Scale);
                foreach (var path in Paths)
                    for (var i = 1; i < path.Length; i++)
                        if (CoveredRouteLength(bounds, path[i - 1], path[i]) > 0) return false;
                return true;
            }
        }
    }

    internal Dictionary<string, PointF> AdviceIconPositions(IReadOnlyList<MapPoi> points) =>
        AdviceIconPositions(points, new(TargetLabels().Values, ProjectedPaths(points), DeviceDpi / 96f));

    private Dictionary<string, PointF> AdviceIconPositions(IReadOnlyList<MapPoi> points, MarkerObstacles obstacles)
    {
        var advised = points.Where(pin => pin.AdviceAvailability.HasValue && pin.Geometry is "Point" or "Area" && !pin.RouteDestination)
            .OrderBy(pin => StepNumbers.GetValueOrDefault(pin.Id, int.MaxValue)).ThenBy(pin => pin.Id, StringComparer.Ordinal)
            .Select(pin => (pin.Id, Anchor: IconPosition(pin, points, obstacles))).ToList();
        var positions = new Dictionary<string, PointF>(StringComparer.Ordinal);
        if (advised.Count == 0) return positions;
        var reserved = points.Where(pin => pin.Geometry != "Path" && !pin.RouteDestination)
            .Select(pin => IconPosition(pin, points, obstacles)).ToList();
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
            var number = StepNumbers.TryGetValue(id, out var step) ? TextRenderer.MeasureText(step.ToString(), Font) : Size.Empty;
            if (ClientRectangle.Contains(Point.Round(anchor))
                && (!obstacles.Clear(anchor, number) || priority.Any(other => IconsOverlap(anchor, other, separation))))
                position = NearbyIconPosition(anchor, reserved, separation, obstacles, number, rings: 3, priority: priority) ?? anchor;
            positions.Add(id, position);
            priority.Add(position);
            if (position != anchor) reserved.Add(position);
        }
        return positions;
    }

    // Place visible services after the player and numbered stops. A small screen grid bounds
    // collision checks even when the map contains hundreds of points. Never edit map coordinates.
    internal Dictionary<string, PointF> SymbolPositions(IReadOnlyList<MapPoi> points) =>
        SymbolPositions(points, new(TargetLabels().Values, ProjectedPaths(points), DeviceDpi / 96f));

    private Dictionary<string, PointF> SymbolPositions(IReadOnlyList<MapPoi> points, MarkerObstacles obstacles)
    {
        var positions = AdviceIconPositions(points, obstacles);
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
            var center = IconPosition(pin, points, obstacles);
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
            PointF? fallback = null;
            foreach (var (x, y) in SymbolOffsets)
            {
                var candidate = new PointF(anchor.X + x * spacing / 2, anchor.Y + y * spacing / 2);
                if (!Fits(candidate) || !Clear(candidate)) continue;
                fallback ??= candidate;
                if (!obstacles.Clear(candidate, Size.Empty)) continue;
                center = candidate;
                break;
            }
            if (center == anchor && fallback.HasValue) center = fallback.Value;
            positions[pin.Id] = center;
            Reserve(center);
        }
        return positions;
    }

    private static readonly (int X, int Y)[] SymbolOffsets =
        (from y in Enumerable.Range(-9, 19) from x in Enumerable.Range(-9, 19)
         let distance = x * x + y * y where distance is > 0 and <= 81
         orderby distance select (x, y)).ToArray();

    internal PointF IconPosition(MapPoi pin, IReadOnlyList<MapPoi> points) =>
        IconPosition(pin, points, new(TargetLabels().Values, ProjectedPaths(points), DeviceDpi / 96f));

    private PointF IconPosition(MapPoi pin, IReadOnlyList<MapPoi> points, MarkerObstacles obstacles)
    {
        var anchor = Project(new(pin.X, pin.Y));
        if (pin.Category != "Flight" || pin.Geometry != "Point" || lastFrame.Position is not { } player
            || !ClientRectangle.Contains(Point.Round(anchor))) return anchor;
        var center = Project(player);
        var margin = PoiIconSize / 2 + 3;
        if (!IconsOverlap(anchor, center, margin + 19)) return anchor;
        var distance = margin + 23;
        PointF? fallback = null;
        foreach (var direction in new PointF[] { new(1,0), new(-1,0), new(0,-1), new(0,1) })
        {
            var candidate = new PointF(center.X + direction.X * distance, center.Y + direction.Y * distance);
            if (candidate.X < margin || candidate.X > Width - margin || candidate.Y < margin || candidate.Y > Height - margin
                || IconsOverlap(candidate, anchor, margin)) continue;
            if (points.Any(other => other.Id != pin.Id && other.Geometry != "Path"
                && IconsOverlap(candidate, Project(new(other.X, other.Y)), PoiIconSize))) continue;
            if (obstacles.Clear(candidate, Size.Empty)) return candidate;
            fallback ??= candidate;
        }
        return fallback ?? anchor;
    }

    private PointF? DestinationIconPosition(MapPoint destination, IReadOnlyList<MapPoi> points,
        IReadOnlyDictionary<string, PointF> advice, MarkerObstacles obstacles)
    {
        var anchor = Project(destination);
        var centers = points.Where(pin => pin.Geometry != "Path" && !pin.RouteDestination)
            .Select(pin => advice.TryGetValue(pin.Id, out var icon) ? icon : IconPosition(pin, points, obstacles)).ToList();
        var separation = PoiIconSize / 2 + 17 * DeviceDpi / 96f;
        // The X belongs on its own route endpoint unless another symbol or label occupies it.
        if (!centers.Any(center => IconsOverlap(anchor, center, separation)) &&
            obstacles.Clear(anchor, Size.Empty, checkPath: false)) return anchor;
        // A crowded edge may omit the extra X. Keep the interaction symbols readable.
        return NearbyIconPosition(anchor, centers, separation, obstacles, Size.Empty);
    }

    private PointF? NearbyIconPosition(PointF anchor, IReadOnlyList<PointF> centers, float separation,
        MarkerObstacles obstacles, Size number, int rings = 1,
        IReadOnlyList<PointF>? priority = null)
    {
        var scale = DeviceDpi / 96f;
        var map = View.Rectangle(Width, Height);
        var margin = 16 * scale;
        bool Fits(PointF p) => p.X - margin >= Math.Max(0, map.X) && p.X + margin <= Math.Min(Width, map.X + map.Width)
            && p.Y - margin >= Math.Max(0, map.Y) && p.Y + margin <= Math.Min(Height, map.Y + map.Height);
        PointF[] offsets = [new(36, 24), new(-36, 24), new(36, -36), new(-36, -36), new(48, 0), new(-48, 0),
            new(0, 48), new(0, -48)];
        PointF? fallback = null;
        for (var ring = 1; ring <= rings; ring++)
        {
            foreach (var offset in offsets)
            {
                var candidate = new PointF(anchor.X + offset.X * scale * ring, anchor.Y + offset.Y * scale * ring);
                if (!Fits(candidate) || centers.Any(center => IconsOverlap(candidate, center, separation))) continue;
                if (obstacles.Clear(candidate, number)) return candidate;
                fallback ??= candidate;
            }
        }
        if (priority is null) return fallback;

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
            if (distance >= separation && obstacles.Clear(candidate, number)) return candidate;
            if (distance <= clearance) continue;
            clearance = distance;
            best = candidate;
        }
        return fallback ?? best;
    }

    private void DrawDestination(Graphics graphics, MapPoint destination, IReadOnlyList<MapPoi> points,
        IReadOnlyDictionary<string, PointF> advice, MarkerObstacles obstacles)
    {
        var anchor = Project(destination);
        if (DestinationIconPosition(destination, points, advice, obstacles) is not { } icon) return;
        if (icon != anchor) DrawPinArrow(graphics, icon, anchor);
        DrawRouteDestination(graphics, icon, DeviceDpi / 96f);
    }
}
