using System.Drawing.Drawing2D;

namespace AzerothAICompanion.Bridge;

/// <summary>Animates beside a native reading-surface title without replacing or relaying out its text.</summary>
internal sealed class TitleUpdateSpinner : Control
{
    private readonly RichTextBox text;
    private readonly Control page;
    private string title;
    private readonly System.Windows.Forms.Timer animation = new() { Interval = 80 };
    private bool updating;
    private int angle;

    internal TitleUpdateSpinner(Control page, RichTextBox text, string title, string name)
    {
        this.page = page; this.text = text; this.title = title;
        Name = name; AccessibleName = "Updating " + title; AccessibleRole = AccessibleRole.Animation;
        TabStop = false; Visible = false;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.SupportsTransparentBackColor
            | ControlStyles.OptimizedDoubleBuffer, true);
        BackColor = Color.Transparent;
        text.Controls.Add(this); BringToFront();
        text.TextChanged += Reposition; text.VScroll += Reposition; text.SizeChanged += Reposition;
        text.HandleCreated += Reposition; text.VisibleChanged += Reposition; page.Layout += PageLayout;
        VisibleChanged += (_, _) => animation.Enabled = updating && Visible;
        animation.Tick += (_, _) => { angle = (angle + 24) % 360; Invalidate(); };
    }

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal string Title
    {
        get => title;
        set { title = value; Reposition(this, EventArgs.Empty); }
    }

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal bool Updating
    {
        get => updating;
        set { updating = value; Reposition(this, EventArgs.Empty); }
    }

    private void PageLayout(object? sender, LayoutEventArgs e) => Reposition(sender, e);
    private void Reposition(object? sender, EventArgs e)
    {
        if (IsDisposed || page.IsDisposed) return;
        if (!updating || !text.IsHandleCreated || !text.Visible || !text.Text.StartsWith(title, StringComparison.Ordinal))
        { Visible = false; animation.Stop(); return; }
        var end = text.GetPositionFromCharIndex(title.Length);
        var start = text.GetPositionFromCharIndex(0);
        var size = LogicalToDeviceUnits(18);
        var position = new Point(end.X + LogicalToDeviceUnits(8), end.Y + LogicalToDeviceUnits(4));
        Bounds = new(position, new Size(size, size));
        Visible = start.Y >= 0 && end.Y >= 0 && Right <= text.ClientSize.Width && Bottom <= text.ClientSize.Height;
        BringToFront(); animation.Enabled = Visible;
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        // Native Rich Edit has no managed parchment painting of its own. Sample the containing
        // reading page at this exact position so the child animation has no solid-color box.
        var offset = page.PointToClient(PointToScreen(Point.Empty));
        var state = e.Graphics.Save();
        e.Graphics.TranslateTransform(-offset.X, -offset.Y);
        InvokePaintBackground(page, new PaintEventArgs(e.Graphics, page.ClientRectangle));
        e.Graphics.Restore(state);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        var bounds = new RectangleF(2, 2, Width - 4, Height - 4);
        using var track = new Pen(Color.FromArgb(95, 106, 65, 20), LogicalToDeviceUnits(2));
        using var arc = new Pen(Color.FromArgb(110, 56, 12), LogicalToDeviceUnits(2)) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        e.Graphics.DrawEllipse(track, bounds); e.Graphics.DrawArc(arc, bounds, angle, 100);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            animation.Dispose();
            text.TextChanged -= Reposition; text.VScroll -= Reposition; text.SizeChanged -= Reposition;
            text.HandleCreated -= Reposition; text.VisibleChanged -= Reposition; page.Layout -= PageLayout;
        }
        base.Dispose(disposing);
    }
}
