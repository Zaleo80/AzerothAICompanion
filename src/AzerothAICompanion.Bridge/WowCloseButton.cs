using System.Drawing.Drawing2D;

namespace AzerothAICompanion.Bridge;

internal sealed class WowCloseButton : Button
{
    private bool hovered;
    private bool pressed;

    internal WowCloseButton()
    {
        Size = new(26, 26);
        Text = "×";
        AccessibleName = "Close application";
        AccessibleDescription = "Closes AzerothAICompanion and shuts down its background workers.";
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

    protected override void OnPaint(PaintEventArgs e)
    {
        var graphics = e.Graphics;
        var bounds = new Rectangle(0, 0, Width - 1, Height - 1);
        using var metal = new LinearGradientBrush(bounds, Color.FromArgb(233, 203, 137), Color.FromArgb(78, 53, 25), 90f);
        graphics.FillRectangle(metal, bounds);
        using var edge = new Pen(Color.FromArgb(39, 25, 16));
        graphics.DrawRectangle(edge, bounds);
        var face = Rectangle.Inflate(bounds, -3, -3);
        using var red = new LinearGradientBrush(face,
            pressed ? Color.FromArgb(76, 10, 12) : hovered ? Color.FromArgb(184, 43, 32) : Color.FromArgb(132, 28, 25),
            Color.FromArgb(57, 9, 13), 90f);
        graphics.FillRectangle(red, face);
        graphics.DrawRectangle(edge, face);
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        var inset = Width * .32f;
        var shift = pressed ? 1f : 0f;
        var left = inset + shift; var right = Width - inset - 1 + shift;
        var top = Height * .32f + shift; var bottom = Height * .68f - 1 + shift;
        using var shadow = new Pen(Color.FromArgb(35, 15, 9), Math.Max(3, Width * .13f));
        using var cross = new Pen(hovered ? Color.FromArgb(255, 239, 185) : WowTheme.Gold, Math.Max(2, Width * .08f));
        graphics.DrawLine(shadow, left, top + 1, right, bottom + 1);
        graphics.DrawLine(shadow, right, top + 1, left, bottom + 1);
        graphics.DrawLine(cross, left, top, right, bottom);
        graphics.DrawLine(cross, right, top, left, bottom);
        if (Focused && ShowFocusCues)
            ControlPaint.DrawFocusRectangle(graphics, Rectangle.Inflate(face, -2, -2), WowTheme.Gold, Color.Maroon);
    }
}
