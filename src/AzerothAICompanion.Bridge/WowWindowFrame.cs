using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace AzerothAICompanion.Bridge;

// Keep the native client bounds, resize handles, system menu and window placement.
internal sealed class WowWindowFrame(Form form) : NativeWindow
{
    private const int Minimize = 8, Maximize = 9, Close = 20;
    private int pressed, hot;

    internal void Attach()
    {
        if (SystemInformation.HighContrast || Handle == form.Handle) return;
        pressed = hot = 0;
        AssignHandle(form.Handle);
        var disabled = 1; // DWMNCRP_DISABLED lets the window paint its own non-client area.
        DwmSetWindowAttribute(Handle, 2, ref disabled, sizeof(int));
    }

    // WM_NCPAINT can precede WinForms updating its cached Bounds during a move or resize.
    // Read every coordinate from the HWND, including the origin used for hit testing.
    private bool TryGeometry(out Rectangle window, out Rectangle client)
    {
        window = client = Rectangle.Empty;
        var origin = Point.Empty;
        if (Handle == 0 || !GetWindowRect(Handle, out var bounds) ||
            !GetClientRect(Handle, out var content) || !ClientToScreen(Handle, ref origin)) return false;
        window = Rectangle.FromLTRB(bounds.Left, bounds.Top, bounds.Right, bounds.Bottom);
        client = new(origin.X - window.X, origin.Y - window.Y, content.Right, content.Bottom);
        return client.Width > 0 && client.Height > 0 && new Rectangle(Point.Empty, window.Size).Contains(client);
    }

    private int Px(int n) => form.LogicalToDeviceUnits(n);
    private Rectangle Caption(Rectangle window, Rectangle client)
    {
        var top = IsZoomed(Handle) ? client.Left : 0;
        var side = top + Px(3);
        return new(side, top + Px(3), window.Width - 2 * side, client.Top - top - Px(5));
    }

    private IEnumerable<(int Id, Rectangle Bounds)> Buttons(Rectangle bar)
    {
        if (!form.ControlBox) yield break;
        var size = bar.Height;
        var right = bar.Right;
        foreach (var id in new[] { Close, Maximize, Minimize })
        {
            if (id == Maximize && !form.MaximizeBox || id == Minimize && !form.MinimizeBox) continue;
            right -= size;
            yield return (id, new(right, bar.Top, size, size));
            right -= Px(2);
        }
    }

    private int ButtonAt(Point screen)
    {
        if (!TryGeometry(out var window, out var client)) return 0;
        var point = screen - (Size)window.Location;
        if (point.Y >= client.Top) return 0;
        return Buttons(Caption(window, client)).FirstOrDefault(b => b.Bounds.Contains(point)).Id;
    }

    private static Point Coordinates(nint data) => new(unchecked((short)data), unchecked((short)(data >> 16)));

    protected override void WndProc(ref Message m)
    {
        if (form.FormBorderStyle == FormBorderStyle.None || form.WindowState == FormWindowState.Minimized)
        {
            base.WndProc(ref m);
            return;
        }
        switch (m.Msg)
        {
            case 0x0085: // WM_NCPAINT
                Redraw();
                return;
            case 0x0086: // WM_NCACTIVATE
                m.LParam = -1;
                base.WndProc(ref m);
                Redraw();
                return;
            case 0x0317: // WM_PRINT
                base.WndProc(ref m);
                if ((m.LParam & 2) != 0) Draw(m.WParam);
                return;
            case 0x0084: // WM_NCHITTEST
                base.WndProc(ref m);
                var button = ButtonAt(Coordinates(m.LParam));
                if (button != 0) m.Result = button;
                else if (m.Result is Minimize or Maximize or Close or 3) m.Result = 2; // HTCAPTION
                return;
            case 0x00A0: // WM_NCMOUSEMOVE
                if (m.WParam is Minimize or Maximize or Close)
                {
                    if (hot != (int)m.WParam)
                    {
                        hot = (int)m.WParam;
                        var track = new Tracking { Size = Marshal.SizeOf<Tracking>(), Flags = 0x12, Window = Handle };
                        TrackMouseEvent(ref track);
                        Redraw();
                    }
                    return;
                }
                goto case 0x02A2;
            case 0x02A2: // WM_NCMOUSELEAVE
                if (hot != 0) { hot = 0; Redraw(); }
                break;
            case 0x00A1: // WM_NCLBUTTONDOWN
            case 0x00A3: // WM_NCLBUTTONDBLCLK
                if (m.WParam is not (Minimize or Maximize or Close)) break;
                pressed = hot = (int)m.WParam;
                form.Capture = true;
                Redraw();
                return;
            case 0x0200 when pressed != 0: // WM_MOUSEMOVE during capture
                var next = ButtonAt(form.PointToScreen(Coordinates(m.LParam)));
                if (hot != next) { hot = next; Redraw(); }
                return;
            case 0x0202 when pressed != 0: // WM_LBUTTONUP
                var action = pressed;
                form.Capture = false;
                if (ButtonAt(form.PointToScreen(Coordinates(m.LParam))) == action)
                {
                    if (action == Close) form.Close();
                    else if (action == Minimize) form.WindowState = FormWindowState.Minimized;
                    else form.WindowState = form.WindowState == FormWindowState.Maximized
                        ? FormWindowState.Normal : FormWindowState.Maximized;
                }
                return;
            case 0x0215 when pressed != 0: // WM_CAPTURECHANGED
                pressed = hot = 0;
                Redraw();
                break;
            case 0x000C: // WM_SETTEXT
            case 0x0080: // WM_SETICON
            case 0x0005: // WM_SIZE
                base.WndProc(ref m);
                Redraw();
                return;
        }
        base.WndProc(ref m);
    }

    private void Redraw()
    {
        if (Handle == 0 || !form.IsHandleCreated || form.IsDisposed) return;
        var dc = GetWindowDC(Handle);
        try { if (dc != 0) Draw(dc); }
        finally { ReleaseDC(Handle, dc); }
    }

    private void Draw(nint dc)
    {
        if (!TryGeometry(out var window, out var client)) return;
        var bar = Caption(window, client);
        if (bar.Height < 4 || bar.Width < 4) return;
        using var g = Graphics.FromHdc(dc);
        g.ExcludeClip(client);
        var outer = new Rectangle(Point.Empty, window.Size);
        FillMetal(g, outer);
        Rim(g, outer);
        Rim(g, Rectangle.Inflate(client, 2, 2));
        FillMetal(g, bar);
        Rim(g, bar);
        var room = Px(8);
        foreach (var (id, bounds) in Buttons(bar))
        {
            room = bar.Right - bounds.Left + Px(6);
            ButtonFace(g, bounds, hot == id, pressed == id, id == Close);
            var inset = (int)Math.Round(bounds.Height * .29);
            var icon = Rectangle.Inflate(bounds, -inset, -inset);
            using var gold = new Pen(Color.FromArgb(255, 211, 69), Px(2));
            g.SmoothingMode = SmoothingMode.AntiAlias;
            if (id == Close)
            {
                g.DrawLine(gold, icon.Left, icon.Top, icon.Right, icon.Bottom);
                g.DrawLine(gold, icon.Left, icon.Bottom, icon.Right, icon.Top);
            }
            else if (id == Minimize) g.DrawLine(gold, icon.Left, icon.Bottom, icon.Right, icon.Bottom);
            else
            {
                if (form.WindowState == FormWindowState.Maximized)
                {
                    icon.Width -= Px(3); icon.Height -= Px(3);
                    g.DrawRectangle(gold, icon.X + Px(3), icon.Y, icon.Width, icon.Height);
                    icon.Offset(0, Px(3));
                    g.FillRectangle(Brushes.Black, icon);
                }
                g.DrawRectangle(gold, icon);
            }
            g.SmoothingMode = SmoothingMode.None;
        }
        var title = Rectangle.Inflate(bar, -Math.Min(room, bar.Width / 4), 0);
        title.Width = bar.Right - room - title.Left;
        if (title.Width <= 0) return;
        using var font = new Font("Georgia", Px(14), FontStyle.Regular, GraphicsUnit.Pixel);
        using var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center,
            Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };
        title.Offset(1, 1);
        g.DrawString(form.Text, font, Brushes.Black, title, format);
        title.Offset(-1, -1);
        g.DrawString(form.Text, font, Brushes.AntiqueWhite, title, format);
    }

    internal static void FillMetal(Graphics g, Rectangle r)
    {
        if (r.Width <= 0 || r.Height <= 0) return;
        using var metal = new LinearGradientBrush(r, Color.FromArgb(54, 49, 47), Color.FromArgb(18, 16, 16), 90f);
        g.FillRectangle(metal, r);
        using var grain = new HatchBrush(HatchStyle.SmallConfetti, Color.FromArgb(12, Color.White), Color.Transparent);
        g.FillRectangle(grain, r);
    }

    private static void Rim(Graphics g, Rectangle r)
    {
        if (r.Width < 5 || r.Height < 5) return;
        static Point[] Corners(Rectangle b)
        {
            int x = b.Left, y = b.Top, w = b.Right, h = b.Bottom;
            var d = Math.Min(4, Math.Min(b.Width, b.Height) / 4);
            return [new(x+d,y), new(w-d,y), new(w,y+d), new(w,h-d),
                new(w-d,h), new(x+d,h), new(x,h-d), new(x,y+d)];
        }
        r.Width--; r.Height--;
        g.DrawPolygon(Pens.Black, Corners(r));
        r.Inflate(-1, -1);
        using var steel = new LinearGradientBrush(r, Color.FromArgb(190, 182, 170), Color.FromArgb(102, 98, 91), 75f);
        using var edge = new Pen(steel);
        g.DrawPolygon(edge, Corners(r));
        r.Inflate(-1, -1);
        g.DrawPolygon(Pens.Black, Corners(r));
    }

    internal static void ButtonFace(Graphics g, Rectangle r, bool hover, bool down, bool red)
    {
        if (r.Width < 6 || r.Height < 6) return;
        var light = red ? Color.FromArgb(174, 42, 24) : Color.FromArgb(87, 77, 67);
        var dark = red ? Color.FromArgb(62, 4, 3) : Color.FromArgb(20, 18, 19);
        if (hover) light = ControlPaint.Light(light, .24f);
        using var surface = new LinearGradientBrush(r, light, dark, down ? 270f : 90f);
        g.FillRectangle(Brushes.Black, r);
        g.FillRectangle(surface, Rectangle.Inflate(r, -2, -2));
        Rim(g, r);
        r.Inflate(-3, -3);
        g.DrawLine(hover ? Pens.Gold : Pens.Peru, r.Left + 2, r.Top, r.Right - 3, r.Top);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint window, out Rect bounds);
    [DllImport("user32.dll")] private static extern bool GetClientRect(nint window, out Rect bounds);
    [DllImport("user32.dll")] private static extern bool ClientToScreen(nint window, ref Point point);
    [DllImport("user32.dll")] private static extern bool IsZoomed(nint window);
    [StructLayout(LayoutKind.Sequential)]
    private struct Tracking { public int Size, Flags; public nint Window; public int Time; }
    [DllImport("user32.dll")] private static extern bool TrackMouseEvent(ref Tracking tracking);
    [DllImport("user32.dll")] private static extern nint GetWindowDC(nint window);
    [DllImport("user32.dll")] private static extern int ReleaseDC(nint window, nint dc);
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(nint window, int attribute, ref int value, int size);
}

internal sealed class WowDismissButton : Button
{
    protected override void OnPaint(PaintEventArgs e)
    {
        var hover = ClientRectangle.Contains(PointToClient(MousePosition));
        WowWindowFrame.ButtonFace(e.Graphics, ClientRectangle, hover, Capture && hover, true);
        TextRenderer.DrawText(e.Graphics, Text, Font, ClientRectangle, Color.Gold,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(e.Graphics, Rectangle.Inflate(ClientRectangle, -4, -4));
    }
}

