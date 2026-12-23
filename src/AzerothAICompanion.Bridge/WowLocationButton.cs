using System.Drawing.Drawing2D;

namespace AzerothAICompanion.Bridge;

internal sealed class WowLocationButton : WowSquareButton
{
    internal WowLocationButton()
    {
        AccessibleName = "Follow player";
        AccessibleDescription = "Opens the player's observed map and fits the full map in the viewport.";
    }

    protected override void DrawGlyph(Graphics g, Rectangle bounds, float shift, Color color)
    {
        var state = g.Save();
        g.TranslateTransform(bounds.Left + shift, bounds.Top + shift);
        g.ScaleTransform(bounds.Width / 40f, bounds.Height / 40f);
        g.TranslateTransform(4, 5);
        using var ring = new Pen(color, 2);
        g.DrawEllipse(ring, 6, 25, 20, 5);
        using var pin = new GraphicsPath();
        pin.AddArc(6, 0, 20, 20, 145, 250);
        pin.AddLine(pin.GetLastPoint(), new PointF(16, 25));
        pin.CloseFigure();
        pin.AddEllipse(11, 5, 10, 10);
        using var fill = new SolidBrush(color);
        g.FillPath(fill, pin);
        g.Restore(state);
    }
}
