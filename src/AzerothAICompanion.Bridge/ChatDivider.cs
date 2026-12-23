namespace AzerothAICompanion.Bridge;

internal sealed class ChatDivider : Control
{
    internal event Action<int?>? ResizeRequested;
    private int? grab;
    private bool vertical;

    internal void Orient(bool upright)
    {
        vertical = upright;
        Cursor = vertical ? Cursors.VSplit : Cursors.HSplit;
        AccessibleDescription = "Use arrow keys to resize. Press Home to reset.";
        Invalidate();
    }

    internal ChatDivider()
    {
        Name = "ChatDivider";
        AccessibleName = "Resize Chat";
        AccessibleRole = AccessibleRole.Separator;
        AccessibleDescription = "Use Up or Down to resize. Press Home to reset.";
        Dock = DockStyle.None;
        Height = 10;
        Cursor = Cursors.HSplit;
        DoubleBuffered = ResizeRedraw = true;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        using var pen = new Pen(Focused || Capture ? WowTheme.Gold : Color.FromArgb(156, 125, 76));
        if (vertical)
        {
            e.Graphics.TranslateTransform(Width, 0);
            e.Graphics.RotateTransform(90);
        }
        var mid = (vertical ? Height : Width) / 2;
        var center = (vertical ? Width : Height) / 2;
        var gap = LogicalToDeviceUnits(2);
        var half = LogicalToDeviceUnits(22);
        foreach (var y in new[] { center - gap, center, center + gap })
            e.Graphics.DrawLine(pen, mid - half, y, mid + half, y);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        Focus();
        if (e.Clicks == 2) ResizeRequested?.Invoke(null);
        else { grab = vertical ? e.X : e.Y; Capture = true; }
        Invalidate();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        // The divider moves with the pointer, so the offset is relative to the original grip.
        if (Capture && grab is int origin && e.Button == MouseButtons.Left)
            ResizeRequested?.Invoke((vertical ? e.X : e.Y) - origin);
    }

    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        base.OnMouseCaptureChanged(e);
        if (!Capture) grab = null;
        Invalidate();
    }

    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }

    protected override bool IsInputKey(Keys keyData) =>
        IsResizeKey(keyData) || base.IsInputKey(keyData);

    private bool IsResizeKey(Keys key) => key == Keys.Home ||
        (vertical ? key is Keys.Left or Keys.Right : key is Keys.Up or Keys.Down);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (!IsResizeKey(e.KeyData)) return;
        var step = LogicalToDeviceUnits(12);
        ResizeRequested?.Invoke(e.KeyData == Keys.Home ? null : e.KeyData is Keys.Up or Keys.Left ? -step : step);
        e.Handled = true;
    }
}
