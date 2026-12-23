using System.Drawing.Drawing2D;

namespace AzerothAICompanion.Bridge;

// Keep native selection, accessibility and keyboard navigation; paint the frame without themed white edges.
internal sealed class WowTabControl : TabControl
{
    private int hoveredIndex = -1;
    private readonly WowTabOverflow overflow;

    internal WowTabControl()
    {
        overflow = new WowTabOverflow(this);
        DrawMode = TabDrawMode.OwnerDrawFixed;
        ItemSize = new Size(0, 30);
        Padding = new Point(10, 5);
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint
            | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
    }

    protected override void WndProc(ref Message m)
    {
        base.WndProc(ref m);
        // The native tab creates its overflow child lazily as tabs or the available width change.
        if (m.Msg is 0x0005 or 0x0210) overflow.Attach(); // WM_SIZE / WM_PARENTNOTIFY
    }

    protected override void OnHandleDestroyed(EventArgs e)
    {
        overflow.ReleaseHandle();
        base.OnHandleDestroyed(e);
    }

    protected override void OnPaintBackground(PaintEventArgs e) => e.Graphics.Clear(WowTheme.Surface);

    protected override void OnPaint(PaintEventArgs e)
    {
        var graphics = e.Graphics;
        var scale = DeviceDpi / 96f;
        var edge = Math.Max(1, (int)Math.Round(scale));
        var frame = Rectangle.Inflate(DisplayRectangle, edge, edge);
        using (var shadow = new Pen(Color.FromArgb(12, 12, 11), edge))
            graphics.DrawRectangle(shadow, frame);
        using (var rim = new Pen(Color.FromArgb(115, 107, 87), edge))
            graphics.DrawLine(rim, frame.Left, frame.Top, frame.Right, frame.Top);

        // Draw the selected tab last because the native control slightly expands its hit rectangle.
        for (var index = 0; index < TabCount; index++)
            if (index != SelectedIndex) PaintTab(graphics, index, edge);
        if (SelectedIndex >= 0) PaintTab(graphics, SelectedIndex, edge);
        base.OnPaint(e);
    }

    private void PaintTab(Graphics graphics, int index, int edge)
    {
        var selected = index == SelectedIndex;
        var hot = index == hoveredIndex && Enabled && TabPages[index].Enabled;
        var bounds = GetTabRect(index);
        bounds.Inflate(-edge, 0);
        bounds.Y += selected ? edge : 3 * edge;
        bounds.Height -= selected ? edge : 3 * edge;
        if (bounds.Width <= 6 * edge || bounds.Height <= 6 * edge) return;

        // A clipped metal rim and a second inset edge give each tab the game's framed, recessed shape.
        using var outline = TabOutline(bounds, 3 * edge);
        using (var metal = new LinearGradientBrush(bounds,
            selected ? Color.FromArgb(172, 151, 106) : Color.FromArgb(132, 130, 117),
            selected ? Color.FromArgb(89, 70, 39) : Color.FromArgb(57, 55, 47), LinearGradientMode.Vertical))
            graphics.FillPath(metal, outline);
        using (var shadow = new Pen(Color.FromArgb(11, 11, 10), edge))
            graphics.DrawPath(shadow, outline);

        var inset = Rectangle.Inflate(bounds, -2 * edge, -2 * edge);
        using var face = TabOutline(inset, edge);
        using (var fill = new LinearGradientBrush(inset,
            selected ? Color.FromArgb(55, 45, 29) : hot ? Color.FromArgb(42, 38, 29) : Color.FromArgb(25, 25, 23),
            Color.FromArgb(9, 10, 9), LinearGradientMode.Vertical))
            graphics.FillPath(fill, face);
        using (var recess = new Pen(Color.FromArgb(7, 8, 7), edge))
            graphics.DrawPath(recess, face);
        using (var highlight = new Pen(selected ? WowTheme.Gold : Color.FromArgb(153, 145, 119), edge))
            graphics.DrawLine(highlight, bounds.Left + 4 * edge, bounds.Top + edge,
                bounds.Right - 4 * edge, bounds.Top + edge);

        var textBounds = Rectangle.Inflate(inset, -3 * edge, 0);
        var color = !Enabled || !TabPages[index].Enabled ? SystemColors.GrayText
            : selected ? WowTheme.Text : hot ? Color.FromArgb(246, 214, 143) : WowTheme.Gold;
        const TextFormatFlags flags = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter
            | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis;
        var shadowBounds = textBounds;
        shadowBounds.Offset(0, edge);
        TextRenderer.DrawText(graphics, TabPages[index].Text, Font,
            shadowBounds, Color.Black, flags);
        TextRenderer.DrawText(graphics, TabPages[index].Text, Font, textBounds, color, flags);
        if (selected && Focused && ShowFocusCues)
            ControlPaint.DrawFocusRectangle(graphics, Rectangle.Inflate(inset, -2 * edge, -2 * edge),
                WowTheme.Gold, Color.FromArgb(20, 20, 17));
    }

    private static GraphicsPath TabOutline(Rectangle bounds, int corner)
    {
        var path = new GraphicsPath();
        path.AddPolygon([
            new(bounds.Left, bounds.Bottom - 1), new(bounds.Left, bounds.Top + corner),
            new(bounds.Left + corner, bounds.Top), new(bounds.Right - corner - 1, bounds.Top),
            new(bounds.Right - 1, bounds.Top + corner), new(bounds.Right - 1, bounds.Bottom - 1)]);
        return path;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var next = -1;
        for (var index = 0; index < TabCount; index++)
            if (GetTabRect(index).Contains(e.Location)) { next = index; break; }
        if (next == hoveredIndex) return;
        hoveredIndex = next;
        Invalidate();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        hoveredIndex = -1;
        Invalidate();
    }

    protected override void OnSelectedIndexChanged(EventArgs e)
    {
        hoveredIndex = -1;
        base.OnSelectedIndexChanged(e);
        Invalidate();
    }

    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
}
