using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace AzerothAICompanion.Bridge;

// Skin the native overflow child while retaining its hit testing, scrolling, capture and repeat behavior.
internal sealed class WowTabOverflow(WowTabControl owner) : NativeWindow
{
    private int hoveredButton = -1;
    private int pressedButton = -1;

    internal void Attach()
    {
        if (!owner.IsHandleCreated) return;
        var child = FindWindowEx(owner.Handle, IntPtr.Zero, "msctls_updown32", null);
        if (child == Handle) return;
        ReleaseHandle();
        hoveredButton = pressedButton = -1;
        if (child == IntPtr.Zero) return;
        AssignHandle(child);
        InvalidateRect(Handle, IntPtr.Zero, false);
    }

    protected override void WndProc(ref Message m)
    {
        switch (m.Msg)
        {
            case 0x000F: // WM_PAINT
                var dc = BeginPaint(Handle, out var paint);
                try
                {
                    if (dc != IntPtr.Zero)
                    {
                        using var graphics = Graphics.FromHdc(dc);
                        Paint(graphics);
                    }
                }
                finally { EndPaint(Handle, ref paint); }
                m.Result = IntPtr.Zero;
                return;
            case 0x0318: // WM_PRINTCLIENT (including DrawToBitmap)
                using (var graphics = Graphics.FromHdc(m.WParam)) Paint(graphics);
                m.Result = IntPtr.Zero;
                return;
            case 0x0014: // WM_ERASEBKGND
                m.Result = (IntPtr)1;
                return;
            case 0x0200: // WM_MOUSEMOVE
                var next = HitButton(m.LParam);
                if (next != hoveredButton)
                {
                    hoveredButton = next;
                    InvalidateRect(Handle, IntPtr.Zero, false);
                }
                var tracking = new MouseTracking
                {
                    Size = (uint)Marshal.SizeOf<MouseTracking>(), Flags = 2, Window = Handle
                };
                TrackMouseEvent(ref tracking);
                break;
            case 0x02A3: // WM_MOUSELEAVE
                hoveredButton = -1;
                break;
            case 0x0201: // WM_LBUTTONDOWN
            case 0x0203: // WM_LBUTTONDBLCLK
                pressedButton = HitButton(m.LParam);
                break;
            case 0x0202: // WM_LBUTTONUP
            case 0x0215: // WM_CAPTURECHANGED
                pressedButton = -1;
                break;
        }

        base.WndProc(ref m);
        if (Handle != IntPtr.Zero && m.Msg is 0x000A or 0x0201 or 0x0202 or 0x0203 or 0x0215 or 0x02A3)
            InvalidateRect(Handle, IntPtr.Zero, false);
    }

    private int HitButton(IntPtr coordinates)
    {
        GetClientRect(Handle, out var rect);
        var x = (short)(coordinates.ToInt64() & 0xFFFF);
        var y = (short)((coordinates.ToInt64() >> 16) & 0xFFFF);
        return x < 0 || y < 0 || x >= rect.Right || y >= rect.Bottom ? -1 : x < rect.Right / 2 ? 0 : 1;
    }

    private void Paint(Graphics graphics)
    {
        GetClientRect(Handle, out var rect);
        graphics.Clear(WowTheme.Surface);
        var edge = Math.Max(1, (int)Math.Round(owner.DeviceDpi / 96f));
        var position = (int)SendMessage(Handle, 0x0472, IntPtr.Zero, IntPtr.Zero); // UDM_GETPOS32
        SendMessage(Handle, 0x0470, out var minimum, out var maximum); // UDM_GETRANGE32
        var middle = rect.Right / 2;
        PaintButton(graphics, new Rectangle(0, 0, middle, rect.Bottom), 0,
            owner.Enabled && position > minimum, edge);
        PaintButton(graphics, new Rectangle(middle, 0, rect.Right - middle, rect.Bottom), 1,
            owner.Enabled && position < maximum, edge);
    }

    private void PaintButton(Graphics graphics, Rectangle bounds, int index, bool enabled, int edge)
    {
        bounds.Inflate(-edge, -edge);
        if (bounds.Width <= 4 * edge || bounds.Height <= 4 * edge) return;
        var hot = enabled && hoveredButton == index;
        var pressed = hot && pressedButton == index;
        using var outline = new GraphicsPath();
        var corner = 2 * edge;
        outline.AddPolygon([
            new(bounds.Left, bounds.Top + corner), new(bounds.Left + corner, bounds.Top),
            new(bounds.Right - corner - 1, bounds.Top), new(bounds.Right - 1, bounds.Top + corner),
            new(bounds.Right - 1, bounds.Bottom - corner - 1), new(bounds.Right - corner - 1, bounds.Bottom - 1),
            new(bounds.Left + corner, bounds.Bottom - 1), new(bounds.Left, bounds.Bottom - corner - 1)]);
        using (var metal = new LinearGradientBrush(bounds,
            hot ? WowTheme.Gold : Color.FromArgb(153, 133, 91), Color.FromArgb(65, 48, 28), LinearGradientMode.Vertical))
            graphics.FillPath(metal, outline);
        using (var shadow = new Pen(Color.FromArgb(11, 11, 10), edge)) graphics.DrawPath(shadow, outline);
        var face = Rectangle.Inflate(bounds, -2 * edge, -2 * edge);
        if (face.Width <= 0 || face.Height <= 0) return;
        using (var fill = new LinearGradientBrush(face,
            pressed ? Color.FromArgb(68, 36, 22) : hot ? Color.FromArgb(55, 45, 29) : Color.FromArgb(25, 25, 23),
            Color.FromArgb(9, 10, 9), LinearGradientMode.Vertical)) graphics.FillRectangle(fill, face);

        var centerX = bounds.Left + (bounds.Width - 1) / 2f + (pressed ? edge : 0);
        var centerY = bounds.Top + (bounds.Height - 1) / 2f + (pressed ? edge : 0);
        var direction = index == 0 ? -1 : 1;
        var radius = Math.Max(2 * edge, Math.Min(face.Width / 4f, face.Height / 4f));
        PointF[] chevron = [new(centerX - direction * radius / 2, centerY - radius),
            new(centerX + direction * radius / 2, centerY), new(centerX - direction * radius / 2, centerY + radius)];
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using var arrow = new Pen(!enabled ? Color.FromArgb(105, 92, 63) : hot ? WowTheme.Text : WowTheme.Gold,
            1.5f * edge) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        graphics.DrawLines(arrow, chevron);
        graphics.SmoothingMode = SmoothingMode.None;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)]
    private struct PaintData
    {
        public IntPtr Dc;
        public int Erase;
        public NativeRect Bounds;
        public int Restore, Incremental;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)] public byte[] Reserved;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct MouseTracking { public uint Size, Flags; public IntPtr Window; public uint HoverTime; }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string className, string? title);
    [DllImport("user32.dll")]
    private static extern IntPtr BeginPaint(IntPtr window, out PaintData paint);
    [DllImport("user32.dll")]
    private static extern bool EndPaint(IntPtr window, ref PaintData paint);
    [DllImport("user32.dll")]
    private static extern bool GetClientRect(IntPtr window, out NativeRect rect);
    [DllImport("user32.dll")]
    private static extern bool InvalidateRect(IntPtr window, IntPtr rect, bool erase);
    [DllImport("user32.dll")]
    private static extern bool TrackMouseEvent(ref MouseTracking tracking);
    [DllImport("user32.dll", EntryPoint = "SendMessageW")]
    private static extern IntPtr SendMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll", EntryPoint = "SendMessageW")]
    private static extern IntPtr SendMessage(IntPtr window, int message, out int wParam, out int lParam);
}
