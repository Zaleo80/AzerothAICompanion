using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using AzerothAICompanion.Bridge;

namespace AzerothAICompanion.Tests;

[Collection("Desktop lifecycle")]
public sealed class WowWindowFrameTests
{
    // Windows has moved the HWND, but WinForms has not yet updated Form.Bounds.
    private sealed class DuringMove(Action inspect) : NativeWindow
    {
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x47) inspect(); // WM_WINDOWPOSCHANGED
            base.WndProc(ref m);
        }
    }

    [Fact]
    public void MovingWindowNeverPaintsFrameOverMenuOrRightEdge()
    {
        if (SystemInformation.HighContrast) return;
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                using var form = new Form { Text = "Moving frame", Opacity = 0, ShowInTaskbar = false };
                WowTheme.Apply(form);
                form.Show();
                Application.DoEvents();
                var target = new Point(form.Left - 26, form.Top + 48);
                var client = new Rectangle(form.PointToScreen(Point.Empty) - (Size)form.Location, form.ClientSize);
                using var image = new Bitmap(form.Width, form.Height, System.Drawing.Imaging.PixelFormat.Format24bppRgb);
                using var graphics = Graphics.FromImage(image);
                graphics.Clear(Color.Magenta);
                var sampled = false;
                var probe = new DuringMove(() =>
                {
                    if (sampled) return;
                    sampled = true;
                    var dc = graphics.GetHdc();
                    try { SendMessage(form.Handle, 0x317, dc, 2); } // WM_PRINT, PRF_NONCLIENT only
                    finally { graphics.ReleaseHdc(dc); }
                });
                probe.AssignHandle(form.Handle);
                try { Assert.True(SetWindowPos(form.Handle, 0, target.X, target.Y, 0, 0, 0x15)); }
                finally { probe.ReleaseHandle(); }
                Assert.True(sampled);
                Assert.NotEqual(Color.Magenta.ToArgb(), image.GetPixel(image.Width / 2, 6).ToArgb());
                Assert.Equal(Color.Magenta.ToArgb(), image.GetPixel(image.Width / 2, client.Top + 2).ToArgb());
                Assert.Equal(Color.Magenta.ToArgb(), image.GetPixel(client.Right - 2, client.Bottom - 2).ToArgb());
            }
            catch (Exception ex) { failure = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(30)));
        Assert.Null(failure);
    }

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);

    [Fact]
    public void FrameButtonsUseTheirPaintedBoundsAndRespectCancelledClicks()
    {
        if (SystemInformation.HighContrast) return;
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                using var form = new Form { Text = "Frame check", Opacity = 0, ShowInTaskbar = false };
                WowTheme.Apply(form);
                form.Show();
                Application.DoEvents();
                static nint Pack(Point p) => (p.Y << 16) | (p.X & 65535);
                nint Hit(Point p) => SendMessage(form.Handle, 0x84, 0, Pack(p));
                void Click(int expected, bool cancel = false)
                {
                    var origin = form.PointToScreen(Point.Empty);
                    var top = form.WindowState == FormWindowState.Maximized
                        ? form.Top + origin.X - form.Left : form.Top;
                    var height = origin.Y - top - form.LogicalToDeviceUnits(5);
                    var point = new Point(form.Right - (top - form.Top) - form.LogicalToDeviceUnits(3)
                        - height / 2 - (expected == 9 ? height + form.LogicalToDeviceUnits(2) : 0),
                        top + (origin.Y - top) / 2);
                    Assert.Equal((nint)expected, Hit(point));
                    SendMessage(form.Handle, 0xA1, expected, Pack(point));
                    Assert.True(form.Capture);
                    SendMessage(form.Handle, 0x202, 0, Pack(cancel ? new(30, 30) : form.PointToClient(point)));
                    Application.DoEvents();
                }
                Assert.Equal((nint)2, Hit(new(form.Left + form.Width / 2, form.Top + form.LogicalToDeviceUnits(16))));
                Assert.Equal((nint)17, Hit(new(form.Right - 2, form.Bottom - 2)));
                Click(20, cancel: true);
                Assert.True(form.Visible);
                Click(9);
                Assert.Equal(FormWindowState.Maximized, form.WindowState);
                Click(9);
                Assert.Equal(FormWindowState.Normal, form.WindowState);
                Click(20);
                Assert.True(form.IsDisposed);
            }
            catch (Exception ex) { failure = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(30)));
        Assert.Null(failure);
    }

    [DllImport("user32.dll", EntryPoint = "SendMessageW")]
    private static extern nint SendMessage(nint handle, int message, nint wParam, nint lParam);
}
