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
        // Co-located interactions share one symbol. Keep the current hand-in readable
        // ahead of a conditional pickup or a generic objective; retain all source pins.
        foreach (var pin in points.Where(pin => pin.Category == "Quest" && pin.Geometry == "Point")
            .OrderBy(pin => MapPoiIcons.SymbolFor(pin, Quest?.Invoke(pin)) switch
                { MapPoiSymbol.TurnIn => 0, MapPoiSymbol.Quest => 1, _ => 2 })
            .ThenBy(pin => StepNumbers.GetValueOrDefault(pin.Id, int.MaxValue)).ThenBy(pin => pin.Id, StringComparer.Ordinal))
        {
            var center = Project(new(pin.X, pin.Y));
            if (!quests.Any(other => other.MapId == pin.MapId && Math.Abs(other.X - pin.X) <= .002
                && Math.Abs(other.Y - pin.Y) <= .002 && IconsOverlap(center, Project(new(other.X, other.Y)), PoiIconSize))) quests.Add(pin);
        }
        var ids = quests.Select(pin => pin.Id).ToHashSet(StringComparer.Ordinal);
        return points.Where(pin => pin.Category != "Quest" || pin.Geometry != "Point" || ids.Contains(pin.Id)).ToList();
    }

    private static bool IconsOverlap(PointF first, PointF second, float separation) =>
        Math.Abs(first.X - second.X) < separation && Math.Abs(first.Y - second.Y) < separation;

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

    private PointF? DestinationIconPosition(MapPoint destination, IReadOnlyList<MapPoi> points)
    {
        var anchor = Project(destination);
        var centers = points.Where(pin => pin.Geometry != "Path" && !pin.RouteDestination)
            .Select(pin => Project(new(pin.X, pin.Y))).ToList();
        var separation = PoiIconSize / 2 + 17 * DeviceDpi / 96f;
        if (!centers.Any(center => IconsOverlap(anchor, center, separation))) return anchor;
        var scale = DeviceDpi / 96f;
        var map = View.Rectangle(Width, Height);
        foreach (var offset in new PointF[] { new(36, 24), new(-36, 24), new(36, -36), new(-36, -36), new(48, 0), new(-48, 0) })
        {
            var candidate = new PointF(anchor.X + offset.X * scale, anchor.Y + offset.Y * scale);
            var margin = 16 * scale;
            if (candidate.X - margin >= Math.Max(0, map.X) && candidate.X + margin <= Math.Min(Width, map.X + map.Width)
                && candidate.Y - margin >= Math.Max(0, map.Y) && candidate.Y + margin <= Math.Min(Height, map.Y + map.Height)
                && !centers.Any(center => IconsOverlap(candidate, center, separation))) return candidate;
        }
        return null; // A crowded edge may omit the extra X; never cover the interaction symbol.
    }

    private void DrawDestination(Graphics graphics, MapPoint destination, IReadOnlyList<MapPoi> points)
    {
        var anchor = Project(destination);
        if (DestinationIconPosition(destination, points) is not { } icon) return;
        if (icon != anchor)
        {
            using var leader = new Pen(Color.FromArgb(190, 160, 30, 22), DeviceDpi / 96f);
            graphics.DrawLine(leader, anchor, icon);
        }
        DrawRouteDestination(graphics, icon, DeviceDpi / 96f);
    }
}
