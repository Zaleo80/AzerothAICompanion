using AzerothAICompanion.Core;
using static AzerothAICompanion.Core.WorkspacePane;

namespace AzerothAICompanion.Bridge;

// All panes keep their original native handles, selections, chat drafts and map viewport.
internal sealed class PanelWorkspace
{
    private readonly Control host;
    private readonly Dictionary<WorkspacePane, Control> panes;
    private readonly Dictionary<WorkspacePane, Grip> grips = [];
    private readonly ChatDivider inner = new();
    private readonly ChatDivider outer = new() { Name = "WorkspaceDivider", AccessibleName = "Resize docked panel" };
    private readonly Func<int> chatMinimum;
    private readonly Action changed;
    private readonly ToolTip tip;
    private readonly List<Panel> outline = [];
    private PanelLayout layout = new();
    private PanelLayout? preview;
    private bool arranging;
    private int closeWidth;
    internal PanelLayout Current => layout;
    private int Scale(int value) => (int)Math.Round(value * host.DeviceDpi / 96d);

    internal PanelWorkspace(Control host, Control advice, Control chat, Func<int> chatMinimum, ToolTip tip, Action changed)
    {
        this.host = host;
        this.chatMinimum = chatMinimum;
        this.changed = changed;
        this.tip = tip;
        panes = new() { [Advice] = advice, [Chat] = chat };
        advice.Dock = chat.Dock = DockStyle.None;
        host.Controls.AddRange([advice, chat, inner]);
        inner.ResizeRequested += offset => Resize(false, offset);
        outer.ResizeRequested += offset => Resize(true, offset);
        host.SizeChanged += (_, _) => Arrange();
        host.DpiChangedAfterParent += (_, _) => Arrange();
        host.Disposed += (_, _) => { if (outer.Parent is null) outer.Dispose(); };
        Arrange();
    }

    internal void AttachMap(Control map, Control mapTitle, ToolStripMenuItem view, Control close)
    {
        panes.Add(Map, map);
        close.VisibleChanged += (_, _) => { closeWidth = close.Visible ? close.Width + Scale(6) : 0; Arrange(); };
        host.Controls.AddRange([map, outer]);
        var dock = new ToolStripMenuItem("Dock panel");
        view.DropDownItems.Add(new ToolStripSeparator());
        view.DropDownItems.Add(dock);
        foreach (var pane in panes.Keys)
        {
            var grip = new Grip(this, pane);
            grips.Add(pane, grip);
            var header = pane switch
            {
                Map => mapTitle,
                Chat => panes[Chat].Controls.OfType<ChatHeader>().Single(),
                _ => panes[Advice].Controls.OfType<QuestBriefingPage>().Single()
            };
            if (pane == Map) grip.Dock = DockStyle.Fill;
            header.Controls.Add(grip);
            grip.BringToFront();
            tip.SetToolTip(grip, $"Drag {pane} to an edge to dock, or onto another panel to swap.");
            var submenu = new ToolStripMenuItem(pane.ToString());
            dock.DropDownItems.Add(submenu);
            foreach (var edge in Enum.GetValues<WorkspaceEdge>())
                submenu.DropDownItems.Add(edge.ToString(), null, (_, _) => Apply(Dock(pane, edge)));
        }
        var parallel = new ToolStripMenuItem("Align all panels in one row or column");
        parallel.Click += (_, _) => Apply(layout with { Parallel = !layout.Parallel });
        dock.DropDownItems.Add(parallel);
        dock.DropDownItems.Add("Swap inner panels", null, (_, _) => Apply(Swap(layout.First, Second(layout))));
        dock.DropDownOpening += (_, _) => parallel.Checked = layout.Parallel;
        view.DropDownItems.Add("Reset layout", null, (_, _) => Apply(new()));
        for (int i = 0; i < 4; i++)
        {
            var line = new Panel { Visible = false, Enabled = false };
            outline.Add(line);
            host.Controls.Add(line);
            line.BringToFront();
        }
        Arrange();
    }

    internal void Restore(MapViewSettings settings)
    {
        CancelDrag();
        var saved = settings.Layout ?? new PanelLayout(OuterFraction: settings.MapFraction, SecondFraction: settings.ChatFraction);
        layout = Enum.IsDefined(saved.Outer) && Enum.IsDefined(saved.Edge) && Enum.IsDefined(saved.First)
            && saved.Outer != saved.First && saved.OuterFraction is > 0 and < 1 && saved.SecondFraction is > 0 and < 1
            ? saved : new();
        Arrange();
    }

    private static WorkspacePane Second(PanelLayout value) =>
        Enum.GetValues<WorkspacePane>().Single(p => p != value.Outer && p != value.First);
    private static bool Vertical(PanelLayout value) => value.Edge is WorkspaceEdge.Left or WorkspaceEdge.Right;
    private static bool Leading(PanelLayout value) => value.Edge is WorkspaceEdge.Top or WorkspaceEdge.Left;
    private static double DefaultOuter(WorkspacePane pane) => pane == Map ? .64 : .34;
    private static double DefaultSecond(WorkspacePane pane) => pane == Chat ? MapViewSettings.DefaultChatFraction : .5;

    private PanelLayout Dock(WorkspacePane pane, WorkspaceEdge edge)
    {
        if (pane == layout.Outer) return layout with { Edge = edge };
        var first = pane == Advice ? Map : Advice;
        return new(pane, edge, first, DefaultOuter(pane), DefaultSecond(pane == Chat ? Map : Chat), layout.Parallel);
    }

    private PanelLayout Swap(WorkspacePane a, WorkspacePane b)
    {
        WorkspacePane Exchange(WorkspacePane p) => p == a ? b : p == b ? a : p;
        return layout with { Outer = Exchange(layout.Outer), First = Exchange(layout.First) };
    }

    private void Apply(PanelLayout next)
    {
        if (layout == next) return;
        layout = next;
        Arrange();
        changed();
    }

    private int Minimum(WorkspacePane pane, bool horizontalExtent) => horizontalExtent
        ? Scale(pane switch { Advice => 410, Map => 410, _ => 290 })
        : pane == Chat ? chatMinimum() : Scale(pane == Advice ? 200 : 180);

    private static int Length(Rectangle rect, bool vertical) => vertical ? rect.Width : rect.Height;

    // Reserve room for both sides on small displays without rewriting the saved fractions.
    private (Rectangle Pane, Rectangle Divider, Rectangle Remaining) Divide(Rectangle area, bool vertical,
        bool leading, double fraction, int minimum, int otherMinimum)
    {
        int length = Length(area, vertical);
        int gap = Math.Min(length, Scale(10));
        int available = length - gap;
        int size = available < minimum + otherMinimum
            ? (int)((long)available * minimum / (minimum + otherMinimum))
            : Math.Clamp((int)Math.Round(length * fraction), minimum, available - otherMinimum);
        int start = leading ? size : available - size;
        Rectangle Slice(int offset, int span) => vertical
            ? new(area.X + offset, area.Y, span, area.Height)
            : new(area.X, area.Y + offset, area.Width, span);
        return (Slice(leading ? 0 : start + gap, size), Slice(start, gap),
            Slice(leading ? start + gap : 0, available - size));
    }

    private Dictionary<WorkspacePane, Rectangle> Measure(PanelLayout value, out Rectangle primary, out Rectangle secondary)
    {
        var result = new Dictionary<WorkspacePane, Rectangle>();
        var area = host.ClientRectangle;
        var second = Second(value);
        bool vertical = Vertical(value);
        bool innerVertical = value.Parallel == vertical;
        primary = Rectangle.Empty;
        if (panes.ContainsKey(Map))
        {
            int a = Minimum(value.First, vertical), b = Minimum(second, vertical);
            var part = Divide(area, vertical, Leading(value), value.OuterFraction, Minimum(value.Outer, vertical),
                value.Parallel ? a + b + Scale(10) : Math.Max(a, b));
            result[value.Outer] = part.Pane;
            primary = part.Divider;
            area = part.Remaining;
        }
        var pair = Divide(area, innerVertical, false, value.SecondFraction,
            Minimum(second, innerVertical), Minimum(value.First, innerVertical));
        result[second] = pair.Pane;
        result[value.First] = pair.Remaining;
        secondary = pair.Divider;
        return result;
    }

    internal void Arrange()
    {
        if (arranging || host.IsDisposed || host.Disposing) return;
        arranging = true;
        host.SuspendLayout();
        try
        {
            var bounds = Measure(layout, out var primary, out var secondary);
            outer.Orient(Vertical(layout));
            inner.Orient(layout.Parallel == Vertical(layout));
            outer.Bounds = primary;
            inner.Bounds = secondary;
            inner.AccessibleName = $"Resize {Second(layout)}";
            foreach (var (pane, rect) in bounds)
            {
                panes[pane].Bounds = rect;
                if (pane != Map && grips.TryGetValue(pane, out var grip))
                {
                    int inset = rect.Top == 0 && rect.Right == host.ClientSize.Width ? closeWidth : 0;
                    if (grip.Parent is ChatHeader chat) chat.ReserveCorner(inset);
                    grip.Bounds = new(rect.Width - Scale(28) - inset,
                        Scale(4), Scale(20), Scale(pane == Advice ? 15 : 18));
                }
            }
        }
        finally { host.ResumeLayout(); arranging = false; }
    }

    private void Resize(bool primary, int? offset)
    {
        var pane = primary ? layout.Outer : Second(layout);
        var vertical = primary ? Vertical(layout) : layout.Parallel == Vertical(layout);
        int total = Length(host.ClientRectangle, vertical);
        if (!primary && layout.Parallel) total -= Length(outer.Bounds, vertical) + Length(panes[layout.Outer].Bounds, vertical);
        if (total <= 0) return;
        int size = Length(panes[pane].Bounds, vertical);
        var fraction = offset is int delta
            ? Math.Clamp((size + (primary && Leading(layout) ? delta : -delta)) / (double)total, .01, .99)
            : primary ? DefaultOuter(pane) : DefaultSecond(pane);
        var next = primary ? layout with { OuterFraction = fraction } : layout with { SecondFraction = fraction };
        if (offset is null || Measure(next, out _, out _)[pane] != panes[pane].Bounds) Apply(next);
    }

    private void Preview(WorkspacePane pane, Point point)
    {
        var area = host.ClientRectangle;
        preview = null;
        if (area.Contains(point))
        {
            var nearest = new[] { (point.X, WorkspaceEdge.Left), (point.Y, WorkspaceEdge.Top),
                (area.Width - point.X, WorkspaceEdge.Right), (area.Height - point.Y, WorkspaceEdge.Bottom) }.MinBy(p => p.Item1);
            if (nearest.Item1 < Scale(52)) preview = Dock(pane, nearest.Item2);
            else foreach (var (other, control) in panes)
                if (other != pane && control.Bounds.Contains(point)) preview = Swap(pane, other);
        }
        if (preview is null || preview == layout) { CancelDrag(); return; }
        var rect = Measure(preview, out _, out _)[pane];
        int w = Scale(3);
        outline[0].Bounds = new(rect.Left, rect.Top, rect.Width, w);
        outline[1].Bounds = new(rect.Left, rect.Bottom - w, rect.Width, w);
        outline[2].Bounds = new(rect.Left, rect.Top, w, rect.Height);
        outline[3].Bounds = new(rect.Right - w, rect.Top, w, rect.Height);
        foreach (var line in outline) { line.BackColor = Color.Gold; line.Show(); }
    }

    internal bool CancelDrag()
    {
        var active = preview is not null;
        preview = null;
        foreach (var line in outline) line.Hide();
        return active;
    }

    private sealed class Grip : Control
    {
        private readonly PanelWorkspace workspace;
        private readonly WorkspacePane pane;
        private Point? start;

        internal Grip(PanelWorkspace workspace, WorkspacePane pane)
        {
            this.workspace = workspace;
            this.pane = pane;
            Name = "Dock" + pane;
            SetStyle(ControlStyles.SupportsTransparentBackColor, true);
            AccessibleName = "Move " + pane;
            Cursor = Cursors.SizeAll;
            TabStop = false;
            DoubleBuffered = true;
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            if (pane != Advice || Parent is null) { base.OnPaintBackground(e); return; }
            var state = e.Graphics.Save();
            e.Graphics.TranslateTransform(-Left, -Top);
            InvokePaintBackground(Parent, e);
            e.Graphics.Restore(state);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            using var brush = new SolidBrush(Capture ? Color.Gold : pane == Advice ? Color.FromArgb(90, 45, 10) : WowTheme.Gold);
            int dot = LogicalToDeviceUnits(2);
            for (int x = -1; x <= 1; x++)
                foreach (var y in new[] { -1, 1 })
                    e.Graphics.FillRectangle(brush, Width / 2 + x * 2 * dot - dot / 2, Height / 2 + y * dot - dot / 2, dot, dot);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            start = e.Location;
            Capture = true;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (!Capture || start is not Point origin) return;
            if (Math.Abs(e.X - origin.X) + Math.Abs(e.Y - origin.Y) < SystemInformation.DragSize.Width)
            { workspace.CancelDrag(); return; }
            workspace.Preview(pane, workspace.host.PointToClient(PointToScreen(e.Location)));
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            var next = workspace.preview;
            base.OnMouseUp(e);
            if (e.Button != MouseButtons.Left || start is null) return;
            Capture = false;
            if (next is not null) workspace.Apply(next);
        }

        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            start = null;
            workspace.CancelDrag();
            base.OnMouseCaptureChanged(e);
        }
    }
}
