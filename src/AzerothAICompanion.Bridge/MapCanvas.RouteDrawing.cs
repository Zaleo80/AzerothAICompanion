using System.Drawing.Drawing2D;

namespace AzerothAICompanion.Bridge;

internal sealed partial class MapCanvas
{
    private static void DrawRouteStart(Graphics graphics, PointF center, float scale)
    {
        RectangleF Circle(float radius) => new(center.X - radius * scale, center.Y - radius * scale,
            radius * 2 * scale, radius * 2 * scale);
        var outer = Circle(13);
        var inner = Circle(8);
        using var ring = new GraphicsPath(FillMode.Alternate);
        ring.AddEllipse(outer); ring.AddEllipse(inner);
        using var paint = new LinearGradientBrush(outer, Color.FromArgb(255, 60, 49), Color.FromArgb(195, 21, 20), 90);
        using var edge = new Pen(Color.FromArgb(105, 30, 18), 1.8f * scale);
        using var bevel = new Pen(Color.FromArgb(255, 103, 78), 1.1f * scale);
        graphics.FillPath(paint, ring);
        graphics.DrawEllipse(edge, outer); graphics.DrawEllipse(edge, inner);
        graphics.DrawEllipse(bevel, Circle(11.5f));
        var dot = Circle(4);
        graphics.FillEllipse(paint, dot); graphics.DrawEllipse(edge, dot);
        using var glint = new SolidBrush(Color.FromArgb(255, 115, 89));
        graphics.FillEllipse(glint, center.X - 1.8f * scale, center.Y - 2.2f * scale, 2.4f * scale, 1.6f * scale);
    }

    private static void DrawRouteDestination(Graphics graphics, PointF center, float scale)
    {
        // A single, square-ended X with an inset red face matches the game's raised map mark.
        PointF[] vertices = [new(-9, -14), new(0, -5), new(9, -14), new(14, -9),
            new(5, 0), new(14, 9), new(9, 14), new(0, 5), new(-9, 14), new(-14, 9), new(-5, 0), new(-14, -9)];
        using var shape = new GraphicsPath();
        shape.AddPolygon(vertices.Select(p => new PointF(center.X + p.X * scale, center.Y + p.Y * scale)).ToArray());
        using var rim = new LinearGradientBrush(shape.GetBounds(), Color.FromArgb(244, 44, 35), Color.FromArgb(168, 18, 17), 90);
        using var edge = new Pen(Color.FromArgb(105, 30, 18), 2 * scale) { LineJoin = LineJoin.Round };
        graphics.FillPath(rim, shape); graphics.DrawPath(edge, shape);
        using var face = new GraphicsPath();
        face.AddPolygon(vertices.Select(p => new PointF(center.X + p.X * scale * .76f, center.Y + p.Y * scale * .76f)).ToArray());
        using var red = new LinearGradientBrush(face.GetBounds(), Color.FromArgb(255, 72, 57), Color.FromArgb(222, 29, 26), 90);
        using var highlight = new Pen(Color.FromArgb(255, 104, 80), .8f * scale) { LineJoin = LineJoin.Round };
        graphics.FillPath(red, face); graphics.DrawPath(highlight, face);
    }

    private readonly System.Windows.Forms.Timer routeTimer = new() { Interval = 180 };
    private int routePhase;
    private Rectangle routeBounds;

    // One paint can contain several connected chunks of the same route.
    internal sealed class RouteTrail(int phase, Rectangle viewport, bool later = false)
    {
        internal bool Later => later;
        internal PointF? End;
        internal double Next;
        internal int Index;
        internal Rectangle Bounds { get; private set; }

        internal bool Advance(float x, float y, float margin)
        {
            // Count clipped dots too, so partial repaints never shift the pattern.
            var lit = Index++ % 3 == phase;
            var bounds = Rectangle.FromLTRB((int)Math.Floor(x - margin), (int)Math.Floor(y - margin),
                (int)Math.Ceiling(x + margin), (int)Math.Ceiling(y + margin));
            if (viewport.IntersectsWith(bounds))
                Bounds = Bounds.IsEmpty ? bounds : Rectangle.Union(Bounds, bounds);
            return lit;
        }
    }

    internal static void DrawRouteDots(Graphics graphics, PointF[] vertices, float scale, RouteTrail? trail = null)
    {
        var radius = (trail is null ? 3.5f : 4.5f) * scale;
        var spacing = (trail is null ? 15d : 19d) * scale;
        var later = trail?.Later == true;
        using var paint = new SolidBrush(later ? Color.FromArgb(244, 151, 19)
            : trail is null ? Color.FromArgb(239, 48, 42) : Color.FromArgb(200, 36, 31));
        using var outline = new Pen(later ? Color.FromArgb(100, 54, 6) : Color.FromArgb(99, 24, 17), 1.5f * scale);
        using var highlight = new SolidBrush(later ? Color.FromArgb(255, 242, 165) : Color.FromArgb(255, 113, 89));
        using var accent = new SolidBrush(later ? Color.FromArgb(255, 211, 50) : Color.FromArgb(255, 59, 50));
        // Carry the spacing across vertices so dense solver geometry does not bunch up dots.
        var next = 0d;
        if (trail is not null)
        {
            if (trail.End == vertices[0]) next = trail.Next;
            else trail.Index = 0;
        }
        var clip = graphics.VisibleClipBounds;
        var margin = radius + outline.Width;
        clip.Inflate(margin, margin);
        for (var index = 1; index < vertices.Length; index++)
        {
            var start = vertices[index - 1];
            var dx = (double)vertices[index].X - start.X;
            var dy = (double)vertices[index].Y - start.Y;
            var length = Math.Sqrt(dx * dx + dy * dy);
            if (length == 0) continue;
            for (; next <= length; next += spacing)
            {
                var x = (float)(start.X + dx * next / length);
                var y = (float)(start.Y + dy * next / length);
                var lit = trail?.Advance(x, y, margin) == true;
                if (!clip.Contains(x, y)) continue;
                var dot = new RectangleF(x - radius, y - radius, radius * 2, radius * 2);
                graphics.FillEllipse(lit ? accent : paint, dot);
                graphics.DrawEllipse(outline, dot);
                graphics.FillEllipse(highlight, x - 1.4f * scale, y - 1.7f * scale, 2 * scale, 2 * scale);
            }
            next -= length;
        }
        if (trail is not null)
        {
            trail.End = vertices[^1];
            trail.Next = next;
        }
    }
}
