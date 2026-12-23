using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace AzerothAICompanion.Bridge;

// Rich Edit owns text layout, selection and scrolling; the adjacent control owns the scrollbar's appearance.
internal sealed class WowTextScrollPanel : Panel
{
    internal WowTextScrollPanel(RichTextBox text)
    {
        Dock = DockStyle.Fill;
        BackColor = Color.Transparent;
        text.Dock = DockStyle.Fill;
        text.ScrollBars = RichTextBoxScrollBars.None;
        var scrollbar = new QuestScrollBar(text) { Dock = DockStyle.Right };
        Controls.Add(text);
        Controls.Add(scrollbar);
        if (text is QuestBriefingText paper) Paint += (_, e) => paper.DrawChoices(e.Graphics);
    }
}

internal sealed class QuestScrollBar : Control
{
    private readonly RichTextBox text;
    private readonly System.Windows.Forms.Timer repeat = new();
    private int dragOffset = -1, repeatAction = -1, hover = -1, wheelRemainder;
    private Point pointer;
    private Rectangle thumb, up, down, track;
    private bool canScroll;
    private int contentHeight;

    private readonly bool chat;
    internal QuestScrollBar(RichTextBox text, bool chat = false)
    {
        this.text = text;
        this.chat = chat;
        if (chat) AccessibleDescription = "Scroll chat or jump to the latest message with the bottom arrow.";
        Name = "QuestScrollBar";
        AccessibleName = "Scroll text";
        AccessibleRole = AccessibleRole.ScrollBar;
        TabStop = false;
        Width = 18;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.SupportsTransparentBackColor
            | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        BackColor = Color.Transparent;
        Visible = false;
        text.VScroll += RefreshScroll;
        text.TextChanged += RefreshScroll;
        text.SizeChanged += RefreshScroll;
        text.VisibleChanged += RefreshScroll;
        text.HandleCreated += RefreshScroll;
        text.ContentsResized += ContentResized;
        text.MouseWheel += TextMouseWheel;
        repeat.Tick += (_, _) => { repeat.Interval = 65; Scroll(repeatAction); };
    }

    private void RefreshScroll(object? sender, EventArgs e)
    {
        // Content notifications may arrive before docking or while the tab is hidden. Reevaluate
        // against the current viewport too, even when the text's measured height has not changed.
        Visible = contentHeight > text.ClientSize.Height && text.ClientSize.Height > 0;
        Invalidate();
    }

    private void ContentResized(object? sender, ContentsResizedEventArgs e)
    {
        contentHeight = e.NewRectangle.Height;
        RefreshScroll(sender, e);
    }

    private NativePoint ReadPosition()
    {
        var point = new NativePoint();
        if (text.IsHandleCreated) SendMessagePoint(text.Handle, 0x4DD, IntPtr.Zero, ref point); // EM_GETSCROLLPOS
        return point;
    }

    private void UpdateGeometry()
    {
        var edge = Math.Max(1, DeviceDpi / 96);
        var button = Math.Min(Width, Height / 2);
        up = new(edge, edge, Math.Max(1, Width - edge * 2), Math.Max(1, button - edge));
        down = new(up.X, Math.Max(button, Height - button * (chat ? 2 : 1)), up.Width, up.Height);
        track = new(edge, up.Bottom, up.Width, Math.Max(0, down.Top - up.Bottom));
        // Measure the content itself rather than relying on an invisible native scrollbar's range.
        var range = Math.Max(0, contentHeight);
        var page = text.ClientSize.Height;
        canScroll = range > page && page > 0;
        var height = canScroll ? Math.Min(track.Height, Math.Max(button, (int)(track.Height * (double)page / range))) : 0;
        if (chat) height = Math.Min(track.Height, LogicalToDeviceUnits(24));
        var travel = track.Height - height;
        var maximum = Math.Max(1, range - page);
        var offset = (int)Math.Round(travel * Math.Clamp(ReadPosition().Y / (double)maximum, 0, 1));
        thumb = new(edge + 1, track.Top + offset, Math.Max(1, up.Width - 2), height);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        UpdateGeometry();
        var g = e.Graphics;
        if (Width < 4 || Height < 4) return;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        if (chat)
        {
            var x = Width / 2;
            var radius = Math.Max(1, Width / 5);
            using var trackPen = new Pen(Color.FromArgb(42, 39, 38));
            g.DrawRectangle(trackPen, x - radius, track.Y, radius * 2, track.Height);
            if (thumb.Height > 0)
            {
                var grip = new Rectangle(x - radius, thumb.Y, radius * 2, thumb.Height);
                using var bronze = new LinearGradientBrush(grip, hover == 2 || dragOffset >= 0 ? WowTheme.Gold : Color.FromArgb(148, 105, 66),
                    Color.FromArgb(62, 41, 25), 0f);
                using var path = Rounded(grip, radius);
                g.FillPath(bronze, path);
            }
            DrawChevron(g, up, 0);
            DrawChevron(g, down, 1);
            DrawChevron(g, new Rectangle(down.X, down.Bottom, down.Width, down.Height), 3);
            return;
        }
        using var well = new LinearGradientBrush(ClientRectangle, Color.FromArgb(14, 13, 12), Color.FromArgb(48, 40, 29), 0f);
        using var outline = Rounded(new Rectangle(1, 1, Width - 3, Height - 3), LogicalToDeviceUnits(5));
        g.FillPath(well, outline);
        using var rim = new Pen(Color.FromArgb(116, 91, 54));
        using var shadow = new Pen(Color.FromArgb(10, 10, 9));
        g.DrawPath(rim, outline);
        DrawButton(g, up, 0, true);
        DrawButton(g, down, 1, false);
        if (thumb.Height > 0)
        {
            DrawMetal(g, thumb, hover == 2 || dragOffset >= 0);
            var middle = thumb.Top + thumb.Height / 2;
            using var light = new Pen(Color.FromArgb(173, 151, 107));
            for (var y = middle - 3; y <= middle + 3; y += 3)
            {
                g.DrawLine(shadow, thumb.Left + 3, y, thumb.Right - 4, y);
                g.DrawLine(light, thumb.Left + 3, y + 1, thumb.Right - 4, y + 1);
            }
        }
    }

    private void DrawChevron(Graphics g, Rectangle bounds, int part)
    {
        var x = Width / 2;
        var y = bounds.Y + bounds.Height / 2;
        var span = Math.Max(2, Width / 3);
        var rise = part == 0 ? -span / 2 : span / 2;
        using var pen = new Pen(hover == part ? WowTheme.Gold : Color.FromArgb(125, 96, 73), LogicalToDeviceUnits(3));
        g.DrawLines(pen, new Point[] { new(x-span, y-rise), new(x, y+rise), new(x+span, y-rise) });
        if (part == 3) g.DrawLine(pen, x-span, y+span, x+span, y+span);
    }

    private void DrawButton(Graphics g, Rectangle bounds, int part, bool upward)
    {
        DrawMetal(g, bounds, canScroll && hover == part);
        var x = bounds.Left + bounds.Width / 2;
        var y = bounds.Top + bounds.Height / 2;
        var radius = Math.Max(2, bounds.Width / 4);
        using var arrow = new SolidBrush(canScroll ? WowTheme.Gold : Color.FromArgb(98, 86, 64));
        Point[] points = upward
            ? [new Point(x, y - radius / 2 - 1), new(x - radius, y + radius / 2), new(x + radius, y + radius / 2)]
            : [new Point(x, y + radius / 2 + 1), new(x - radius, y - radius / 2), new(x + radius, y - radius / 2)];
        g.FillPolygon(arrow, points);
    }

    private static void DrawMetal(Graphics g, Rectangle bounds, bool hot)
    {
        if (bounds.Width < 2 || bounds.Height < 2) return;
        using var metal = new LinearGradientBrush(bounds,
            hot ? Color.FromArgb(134, 120, 88) : Color.FromArgb(96, 91, 77),
            Color.FromArgb(39, 38, 34), 0f);
        using var outline = Rounded(new Rectangle(bounds.X, bounds.Y, bounds.Width - 1, bounds.Height - 1), 3);
        g.FillPath(metal, outline);
        using var dark = new Pen(Color.FromArgb(12, 12, 11));
        using var light = new Pen(hot ? WowTheme.Gold : Color.FromArgb(147, 132, 98));
        g.DrawPath(dark, outline);
        if (bounds.Width > 4 && bounds.Height > 4)
        {
            using var inset = Rounded(Rectangle.Inflate(bounds, -2, -2), 2);
            g.DrawPath(light, inset);
        }
    }

    private static GraphicsPath Rounded(Rectangle bounds, int radius)
    {
        var path = new GraphicsPath();
        var diameter = Math.Min(radius * 2, Math.Min(bounds.Width, bounds.Height));
        if (diameter <= 1) { path.AddRectangle(bounds); return path; }
        path.AddArc(bounds.Left, bounds.Top, diameter, diameter, 180, 90);
        path.AddArc(bounds.Right - diameter, bounds.Top, diameter, diameter, 270, 90);
        path.AddArc(bounds.Right - diameter, bounds.Bottom - diameter, diameter, diameter, 0, 90);
        path.AddArc(bounds.Left, bounds.Bottom - diameter, diameter, diameter, 90, 90);
        path.CloseFigure();
        return path;
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        UpdateGeometry();
        if (e.Button != MouseButtons.Left || !canScroll) return;
        if (chat && e.Y >= down.Bottom)
        {
            text.Select(text.TextLength, 0);
            text.ScrollToCaret();
            return;
        }
        pointer = e.Location;
        Capture = true;
        if (thumb.Contains(e.Location)) dragOffset = e.Y - thumb.Top;
        else
        {
            repeatAction = up.Contains(e.Location) ? 0 : down.Contains(e.Location) ? 1 : e.Y < thumb.Top ? 2 : 3;
            Scroll(repeatAction);
            repeat.Interval = 400;
            repeat.Start();
        }
        Invalidate();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        pointer = e.Location;
        UpdateGeometry();
        hover = up.Contains(e.Location) ? 0 : down.Contains(e.Location) ? 1 : thumb.Contains(e.Location) ? 2 : chat && e.Y >= down.Bottom ? 3 : -1;
        if (dragOffset >= 0 && canScroll)
        {
            var travel = track.Height - thumb.Height;
            if (travel > 0)
            {
                var fraction = Math.Clamp((e.Y - dragOffset - track.Top) / (double)travel, 0, 1);
                var point = ReadPosition();
                point.Y = (int)Math.Round(fraction * Math.Max(0, contentHeight - text.ClientSize.Height));
                SendMessagePoint(text.Handle, 0x4DE, IntPtr.Zero, ref point); // EM_SETSCROLLPOS
                text.Parent?.Invalidate(true);
            }
        }
        Invalidate();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button == MouseButtons.Left) Capture = false;
    }

    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        repeat.Stop();
        dragOffset = repeatAction = -1;
        Invalidate();
        base.OnMouseCaptureChanged(e);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        hover = -1;
        pointer = new(-1, -1);
        Invalidate();
        base.OnMouseLeave(e);
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        HandleWheel(e);
        base.OnMouseWheel(e);
    }

    private void TextMouseWheel(object? sender, MouseEventArgs e) => HandleWheel(e);

    private void HandleWheel(MouseEventArgs e)
    {
        // Suppress native scrolling and bubbling so each wheel message is applied exactly once.
        if (e is HandledMouseEventArgs handled) handled.Handled = true;
        if (text.IsHandleCreated && SystemInformation.MouseWheelScrollLines != 0)
        {
            wheelRemainder += e.Delta;
            var steps = wheelRemainder / SystemInformation.MouseWheelScrollDelta;
            wheelRemainder %= SystemInformation.MouseWheelScrollDelta;
            if (SystemInformation.MouseWheelScrollLines < 0)
                for (var i = 0; i < Math.Abs(steps); i++)
                    SendMessage(text.Handle, 0x115, (IntPtr)(steps > 0 ? 2 : 3), IntPtr.Zero);
            else
                SendMessage(text.Handle, 0xB6, IntPtr.Zero, (IntPtr)(-steps * SystemInformation.MouseWheelScrollLines)); // EM_LINESCROLL
            text.Parent?.Invalidate(true);
            Invalidate();
        }
    }

    private void Scroll(int action)
    {
        if (!text.IsHandleCreated || action < 0) return;
        UpdateGeometry();
        if (!canScroll) return;
        // Stop paging once the moving thumb reaches the held pointer.
        if (action == 0 && !up.Contains(pointer) || action == 1 && !down.Contains(pointer)
            || action == 2 && (!track.Contains(pointer) || pointer.Y >= thumb.Top)
            || action == 3 && (!track.Contains(pointer) || pointer.Y <= thumb.Bottom)) return;
        SendMessage(text.Handle, 0x115, (IntPtr)action, IntPtr.Zero); // WM_VSCROLL
        text.Parent?.Invalidate(true);
        Invalidate();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            repeat.Dispose();
            text.VScroll -= RefreshScroll;
            text.TextChanged -= RefreshScroll;
            text.SizeChanged -= RefreshScroll;
            text.VisibleChanged -= RefreshScroll;
            text.HandleCreated -= RefreshScroll;
            text.ContentsResized -= ContentResized;
            text.MouseWheel -= TextMouseWheel;
        }
        base.Dispose(disposing);
    }

    protected override void OnDpiChangedAfterParent(EventArgs e)
    {
        base.OnDpiChangedAfterParent(e);
        Width = LogicalToDeviceUnits(18);
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint { public int X, Y; }
    [DllImport("user32.dll", EntryPoint = "SendMessageW")]
    private static extern IntPtr SendMessagePoint(IntPtr window, int message, IntPtr wParam, ref NativePoint point);
    [DllImport("user32.dll", EntryPoint = "SendMessageW")]
    private static extern IntPtr SendMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);
}
