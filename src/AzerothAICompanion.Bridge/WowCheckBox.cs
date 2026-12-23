namespace AzerothAICompanion.Bridge;

internal sealed class WowCheckBox : CheckBox
{
    private bool hovering;
    internal WowCheckBox()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
        AutoSize = false; Size = new(64, 28); Cursor = Cursors.Hand;
    }
    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hovering = true; Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hovering = false; Invalidate(); }
    protected override void OnCheckedChanged(EventArgs e) { base.OnCheckedChanged(e); Invalidate(); }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; g.Clear(BackColor); g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        var size = LogicalToDeviceUnits(14); var x = LogicalToDeviceUnits(2); var y = (Height - size) / 2;
        using var fill = new SolidBrush(Color.FromArgb(20, 17, 15));
        using var border = new Pen(Enabled ? hovering || Focused ? WowTheme.Gold : Color.FromArgb(132, 98, 50) : Color.DimGray);
        using var inset = new Pen(Color.FromArgb(67, 47, 28));
        g.FillRectangle(fill, x, y, size, size); g.DrawRectangle(border, x, y, size, size); g.DrawRectangle(inset, x + 2, y + 2, size - 4, size - 4);
        if (Checked)
        {
            using var check = new Pen(Enabled ? WowTheme.Gold : Color.Gray, LogicalToDeviceUnits(2)) { StartCap = System.Drawing.Drawing2D.LineCap.Round, EndCap = System.Drawing.Drawing2D.LineCap.Round };
            g.DrawLines(check, [new PointF(x + size * .2f, y + size * .5f), new PointF(x + size * .43f, y + size * .75f), new PointF(x + size * .83f, y + size * .22f)]);
        }
        TextRenderer.DrawText(g, Text, Font, new Rectangle(x + size + LogicalToDeviceUnits(7), 0, Math.Max(0, Width - size - 10), Height),
            Enabled ? ForeColor : Color.Gray, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        if (Focused) { using var focus = new Pen(WowTheme.Gold) { DashStyle = System.Drawing.Drawing2D.DashStyle.Dot }; g.DrawRectangle(focus, 0, 0, Width - 1, Height - 1); }
    }
}
