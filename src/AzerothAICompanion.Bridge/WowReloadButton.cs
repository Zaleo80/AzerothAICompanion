using System.Drawing.Drawing2D;

namespace AzerothAICompanion.Bridge;

internal abstract class WowSquareButton : Button
{
    private bool hovered;
    private bool pressed;

    protected WowSquareButton()
    {
        Size = new(32, 32);
        Cursor = Cursors.Hand;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint
            | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
    }

    protected override void OnMouseEnter(EventArgs e) { hovered = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { hovered = false; pressed = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e)
    { if (e.Button == MouseButtons.Left) { pressed = true; Invalidate(); } base.OnMouseDown(e); }
    protected override void OnMouseUp(MouseEventArgs e) { pressed = false; Invalidate(); base.OnMouseUp(e); }
    protected override void OnKeyDown(KeyEventArgs e)
    { if (e.KeyCode == Keys.Space) { pressed = true; Invalidate(); } base.OnKeyDown(e); }
    protected override void OnKeyUp(KeyEventArgs e) { pressed = false; Invalidate(); base.OnKeyUp(e); }
    protected override void OnLostFocus(EventArgs e) { pressed = false; Invalidate(); base.OnLostFocus(e); }
    protected override void OnEnabledChanged(EventArgs e) { pressed = false; hovered = false; Invalidate(); base.OnEnabledChanged(e); }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        Control? page = Parent;
        while (page is not null && page is not QuestBriefingPage) page = page.Parent;
        if (page is null) { base.OnPaintBackground(e); return; }
        var offset = page.PointToClient(PointToScreen(Point.Empty));
        var state = e.Graphics.Save();
        e.Graphics.TranslateTransform(-offset.X, -offset.Y);
        InvokePaintBackground(page, new PaintEventArgs(e.Graphics, page.ClientRectangle));
        e.Graphics.Restore(state);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var graphics = e.Graphics;
        // Keep the metal-framed icon square at every display scale.
        var side = Math.Min(Width, Height) - 1;
        if (side < 12) return;
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        var bounds = new Rectangle((Width - side) / 2, (Height - side) / 2, side, side);
        var face = DrawFrame(graphics, bounds, Enabled);
        using var edge = new Pen(Color.FromArgb(39, 25, 16));
        using var background = new LinearGradientBrush(face,
            !Enabled ? WowTheme.Surface : pressed ? Color.FromArgb(30, 38, 35)
                : hovered ? Color.FromArgb(65, 89, 82) : Color.FromArgb(43, 61, 58), Color.FromArgb(17, 25, 28), 90f);
        graphics.FillRectangle(background, face); graphics.DrawRectangle(edge, face);

        var shift = pressed ? side * .03f : 0;
        var color = !Enabled ? Color.FromArgb(128, 121, 102) : hovered ? Color.FromArgb(255, 239, 185) : WowTheme.Gold;
        DrawGlyph(graphics, bounds, shift, color);
        if (Focused && ShowFocusCues)
            ControlPaint.DrawFocusRectangle(graphics, Rectangle.Inflate(face, -2, -2), WowTheme.Gold, WowTheme.Surface);
    }

    internal static Rectangle DrawFrame(Graphics graphics, Rectangle bounds, bool enabled)
    {
        using var metal = new LinearGradientBrush(bounds,
            enabled ? Color.FromArgb(233, 203, 137) : Color.FromArgb(117, 105, 82), Color.FromArgb(78, 53, 25), 90f);
        using var edge = new Pen(Color.FromArgb(39, 25, 16));
        graphics.FillRectangle(metal, bounds); graphics.DrawRectangle(edge, bounds);
        var bevel = Math.Max(2, bounds.Height / 10);
        var face = Rectangle.Inflate(bounds, -bevel, -bevel);
        return face;
    }

    protected abstract void DrawGlyph(Graphics graphics, Rectangle bounds, float shift, Color color);
}

internal sealed class WowSpeakerButton : WowSquareButton
{
    [System.ComponentModel.DefaultValue(false)]
    internal bool Muted { get; set; }

    protected override void DrawGlyph(Graphics graphics, Rectangle bounds, float shift, Color color)
    {
        var state = graphics.Save();
        graphics.TranslateTransform(bounds.Left + shift, bounds.Top + shift);
        graphics.ScaleTransform(bounds.Width / 32f, bounds.Height / 32f);
        using var speaker = new SolidBrush(color);
        graphics.FillPolygon(speaker, new Point[] { new(7, 13), new(11, 13), new(16, 8),
            new(16, 24), new(11, 19), new(7, 19) });
        using var wave = new Pen(color, 2) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        graphics.DrawArc(wave, 12, 11, 9, 10, -45, 90);
        graphics.DrawArc(wave, 8, 7, 17, 18, -45, 90);
        if (Muted)
        {
            using var outline = new Pen(WowTheme.Surface, 4.5f);
            graphics.DrawLine(outline, 8, 24, 24, 8);
            wave.Color = Color.Salmon;
            graphics.DrawLine(wave, 8, 24, 24, 8);
        }
        graphics.Restore(state);
    }
}

internal sealed class WowReloadButton : WowSquareButton
{
    internal WowReloadButton()
    {
        AccessibleName = "Update advice";
        AccessibleDescription = "Manually updates Assistant advice using the latest imported character context.";
    }

    protected override void DrawGlyph(Graphics graphics, Rectangle bounds, float shift, Color color)
    {
        var side = bounds.Width;
        var centerX = bounds.Left + side * .5f + shift;
        var centerY = bounds.Top + side * .5f + shift;
        var radius = side * .24f;
        var arc = new RectangleF(centerX - radius, centerY - radius, radius * 2, radius * 2);
        using var arrow = new Pen(color, Math.Max(2, side * .085f)) { StartCap = LineCap.Round };
        using var shadow = new Pen(Color.FromArgb(13, 17, 16), Math.Max(3, side * .13f));
        graphics.DrawArc(shadow, arc.X, arc.Y + 1, arc.Width, arc.Height, 40, 285);
        graphics.DrawArc(arrow, arc, 40, 285);
        using var head = new SolidBrush(color);
        graphics.FillPolygon(head, [
            new PointF(centerX + side * .29f, centerY + side * .015f),
            new PointF(centerX + side * .065f, centerY - side * .04f),
            new PointF(centerX + side * .28f, centerY - side * .22f)]);
    }
}

internal sealed class WowDrawButton : WowSquareButton
{
    internal WowDrawButton()
    {
        AccessibleName = "Draw on map";
        AccessibleDescription = "Draws the progression route shown on the Navigation parchment without requesting AI research.";
    }

    protected override void DrawGlyph(Graphics graphics, Rectangle bounds, float shift, Color color)
    {
        PointF Point(float x, float y) => new(bounds.Left + bounds.Width * x + shift, bounds.Top + bounds.Height * y + shift);
        using var fill = new SolidBrush(color);
        using var edge = new Pen(Color.FromArgb(13, 17, 16), Math.Max(1, bounds.Width * .04f)) { LineJoin = LineJoin.Round };
        PointF[] pencil = [Point(.23f, .78f), Point(.28f, .59f), Point(.65f, .22f), Point(.79f, .36f), Point(.42f, .73f)];
        graphics.FillPolygon(fill, pencil);
        graphics.DrawPolygon(edge, pencil);
        graphics.DrawLine(edge, Point(.28f, .59f), Point(.42f, .73f));
        graphics.DrawLine(edge, Point(.59f, .28f), Point(.73f, .42f));
        graphics.DrawLine(edge, Point(.35f, .63f), Point(.63f, .35f));
    }
}
