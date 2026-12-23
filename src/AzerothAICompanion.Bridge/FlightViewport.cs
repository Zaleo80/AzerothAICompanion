using AzerothAICompanion.Core;

namespace AzerothAICompanion.Bridge;

// One transform for the entire image, links, markers and hit testing.
internal sealed class FlightViewport
{
    internal float Zoom { get; private set; } = 1;
    internal MapPoint Center { get; set; } = new(.5, .5);

    internal void Reset()
    {
        Zoom = 1;
        Center = new(.5, .5);
    }

    internal RectangleF Frame(Size view, Size image)
    {
        var scale = Math.Min((float)view.Width / image.Width, (float)view.Height / image.Height) * Zoom;
        var width = image.Width * scale;
        var height = image.Height * scale;
        static float Start(int size, float extent, double center) => extent <= size ? (size-extent)/2 :
            Math.Clamp(size/2f - (float)center*extent, size-extent, 0);
        return new(Start(view.Width,width,Center.X), Start(view.Height,height,Center.Y), width, height);
    }

    internal void ZoomAt(Size view, Size image, Point cursor, int delta)
    {
        if (view.Width < 1 || view.Height < 1) return;
        var before = Frame(view, image);
        Zoom = Math.Clamp(Zoom * MathF.Pow(1.25f, delta/120f), 1, 8);
        var after = Frame(view, image);
        Center = new((cursor.X-before.Left)/before.Width + (view.Width/2f-cursor.X)/after.Width,
                     (cursor.Y-before.Top)/before.Height + (view.Height/2f-cursor.Y)/after.Height);
    }

    internal void Pan(Size view, Size image, int dx, int dy)
    {
        if (view.Width < 1 || view.Height < 1) return;
        var frame = Frame(view,image);
        Center = new((view.Width/2f-frame.X-dx)/frame.Width, (view.Height/2f-frame.Y-dy)/frame.Height);
    }
}
