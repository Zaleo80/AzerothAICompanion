using System.Drawing.Drawing2D;
namespace AzerothAICompanion.Bridge;

internal sealed class GoalImportanceSlider : Control
{
    private double value = 1;
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal double Value { get => value; set { this.value = Math.Clamp(value, 1, 2); Invalidate(); } }
    internal event Action? Changed;
    internal GoalImportanceSlider()
    {
        Height = 28; TabStop = true; AccessibleRole = AccessibleRole.Slider;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.Selectable, true);
    }
    private void SetFromMouse(int x)
    {
        Value = 1 + Math.Clamp((x - 12d) / Math.Max(1, Width - 24), 0, 1); Changed?.Invoke();
    }
    protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); if (e.Button != MouseButtons.Left || !Enabled) return; Focus(); Capture = true; SetFromMouse(e.X); }
    protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); if (Capture && Enabled) SetFromMouse(e.X); }
    protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); if (e.Button == MouseButtons.Left) Capture = false; }
    protected override bool IsInputKey(Keys keyData) => (keyData & Keys.KeyCode) is Keys.Left or Keys.Right or Keys.Home or Keys.End || base.IsInputKey(keyData);
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode is not (Keys.Left or Keys.Right or Keys.Home or Keys.End)) return;
        Value = e.KeyCode switch { Keys.Home => 1, Keys.End => 2, Keys.Left => Value - .025, _ => Value + .025 };
        Changed?.Invoke(); e.Handled = true; e.SuppressKeyPress = true;
    }
    // Wheel input belongs to the scrolling list, not the importance value.
    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e); var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
        var y = Height / 2f; var x = 12 + (float)(Value - 1) * Math.Max(1, Width - 24);
        using var edge = new Pen(Color.FromArgb(118, 86, 42), 6); using var groove = new Pen(Color.FromArgb(20, 17, 15), 3);
        g.DrawLine(edge, 12, y, Width - 12, y); g.DrawLine(groove, 12, y, Width - 12, y);
        using var gold = new Pen(Enabled ? WowTheme.Gold : Color.DimGray, 1);
        for (var i = 0; i < 5; i++) { var mark = 12 + i * (Width - 24) / 4f; g.DrawLine(gold, mark, y - 4, mark, y + 4); }
        using var shadow = new SolidBrush(Color.FromArgb(100, 0, 0, 0)); g.FillEllipse(shadow, x - 8, y - 6, 18, 18);
        using var ruby = new LinearGradientBrush(new RectangleF(x - 8, y - 8, 16, 16), Enabled ? Color.FromArgb(242, 94, 70) : Color.Gray,
            Enabled ? Color.FromArgb(112, 12, 12) : Color.DimGray, 65);
        g.FillEllipse(ruby, x - 8, y - 8, 16, 16); g.DrawEllipse(gold, x - 8, y - 8, 16, 16);
        if (Focused) { using var focus = new Pen(WowTheme.Gold) { DashStyle = DashStyle.Dot }; g.DrawRectangle(focus, 2, 2, Width - 5, Height - 5); }
    }
}
