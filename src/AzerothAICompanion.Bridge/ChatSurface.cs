using AzerothAICompanion.Core;
namespace AzerothAICompanion.Bridge;

// Opaque charcoal keeps the in-game chat layout readable without tinting the window.
internal sealed class ChatSurface : Panel
{
    internal static readonly Color Background = Color.FromArgb(6, 7, 9);
    internal static readonly Color Foreground = Color.FromArgb(238, 232, 214);
    internal static readonly Color Muted = Color.FromArgb(165, 158, 141);
    internal static readonly Color PlayerMessage = Color.FromArgb(255, 128, 255);
    internal static readonly Color Note = Color.FromArgb(255, 64, 64);
    internal static readonly Color ModelMessage = Color.FromArgb(128, 255, 128);
    internal bool Framed;

    internal ChatSurface() { DoubleBuffered = true; ResizeRedraw = true; }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (!Framed || Width < 20 || Height < 20) return;
        if (Name == "ChatEntry")
        {
            var w = Width - 2;
            var h = Height - 2;
            Point[] frame = [new(6, 1), new(w-5, 1), new(w, 6), new(w, h-5),
                new(w-5, h), new(6, h), new(1, h-5), new(1, 6)];
            using var metal = new System.Drawing.Drawing2D.LinearGradientBrush(ClientRectangle,
                Color.FromArgb(120, 115, 104), Color.FromArgb(49, 48, 47), 90f);
            using var bevel = new Pen(metal, 3);
            using var groove = new Pen(Color.FromArgb(28, 27, 26));
            e.Graphics.DrawPolygon(bevel, frame);
            e.Graphics.DrawPolygon(groove, frame);
            foreach (var x in new[] { 4, w-3 })
                foreach (var y in new[] { 4, h-3 })
                    e.Graphics.FillPolygon(metal, new Point[] { new(x-3,y), new(x,y-3), new(x+3,y), new(x,y+3) });
            if (ContainsFocus)
            {
                using var accent = new Pen(Controls["ChatInput"]!.ForeColor);
                e.Graphics.DrawRectangle(accent, 5, 4, Width - 11, Height - 9);
            }
            return;
        }
        using var rim = new Pen(Color.FromArgb(104, 92, 67));
        using var inset = new Pen(Color.FromArgb(10, 10, 9));
        e.Graphics.DrawRectangle(rim, 0, 0, Width - 1, Height - 1);
        e.Graphics.DrawRectangle(inset, 1, 1, Width - 3, Height - 3);
    }

    internal static bool IsChatControl(Control control)
    {
        for (Control? parent = control; parent is not null; parent = parent.Parent)
            if (parent is ChatSurface) return true;
        return false;
    }
}

internal sealed class ChatHeader : Panel
{
    private ChatWindow[] tabs = [ChatWindow.Default];
    private string active = ChatWindow.Default.Id;
    private readonly ContextMenuStrip menu = new() { ShowImageMargin = false };
    internal event Action<ChatWindowCommand>? Requested;

    internal ChatHeader()
    {
        DoubleBuffered = ResizeRedraw = true;
        Name = "ChatHeader";
        Text = "ChatGPT";
        menu.Renderer = new ChatMenuRenderer();
        Disposed += (_, _) => menu.Dispose();
    }

    internal void Display(CharacterState? state)
    {
        var next = state?.ChatWindows ?? [ChatWindow.Default];
        var selected = state?.ActiveChatWindow ?? ChatWindow.Default.Id;
        if (selected == active && tabs.Select(w => (w.Id, w.Name)).SequenceEqual(next.Select(w => (w.Id, w.Name)))) return;
        tabs = next.Select(w => w with { History = null }).ToArray();
        active = selected;
        menu.Close();
        Invalidate();
    }

    private int corner;
    internal void ReserveCorner(int width)
    {
        if (corner == width) return;
        corner = width;
        Invalidate();
    }

    private int TabWidth => Math.Max(1, Math.Min((Width - corner - LogicalToDeviceUnits(30)) / tabs.Length,
        Math.Max(LogicalToDeviceUnits(84), tabs.Max(t => TextRenderer.MeasureText(t.Name, Font).Width) + LogicalToDeviceUnits(16))));

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        int index = e.X / TabWidth;
        if (index < 0 || index >= tabs.Length) return;
        var tab = tabs[index];
        if (e.Button == MouseButtons.Left && active != tab.Id)
            Requested?.Invoke(new(ChatWindowAction.Select, tab.Id));
        if (e.Button != MouseButtons.Right) return;
        while (menu.Items.Count > 0) menu.Items[0].Dispose();
        void Add(string label, Action click, bool enabled = true)
        {
            var item = menu.Items.Add(label, null, (_, _) => click());
            item.Enabled = enabled;
            item.ForeColor = Color.White;
        }
        Add("Rename Window", () => Rename(tab));
        Add("Create New Window", () => Requested?.Invoke(new(ChatWindowAction.Create, tab.Id)), tabs.Length < ChatWindow.Limit);
        if (tabs.Length > 1) Add("Close Window", () => Requested?.Invoke(new(ChatWindowAction.Close, tab.Id)));
        menu.Show(this, e.Location);
    }

    private async void Rename(ChatWindow tab)
    {
        using var dialog = new Form { Text = "Rename Window", FormBorderStyle = FormBorderStyle.FixedDialog,
            StartPosition = FormStartPosition.CenterParent, MinimizeBox = false, MaximizeBox = false,
            ClientSize = new(320, 86), ShowInTaskbar = false, AutoScaleMode = AutoScaleMode.Dpi };
        var name = new TextBox { Text = tab.Name, Left = 10, Top = 10, Width = 300, MaxLength = 40 };
        var save = new Button { Text = "Rename", Left = 136, Top = 44, Size = new(84, 32), DialogResult = DialogResult.OK };
        var cancel = new Button { Text = "Cancel", Left = 226, Top = 44, Size = new(84, 32), DialogResult = DialogResult.Cancel };
        name.TextChanged += (_, _) => save.Enabled = !string.IsNullOrWhiteSpace(name.Text);
        dialog.Controls.AddRange([name, save, cancel]);
        dialog.AcceptButton = save;
        dialog.CancelButton = cancel;
        WowTheme.Apply(dialog);
        name.SelectAll();
        if (await dialog.ShowInsideAsync(this) == DialogResult.OK)
            Requested?.Invoke(new(ChatWindowAction.Rename, tab.Id, name.Text));
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (Height < 10 || TabWidth < 16) return;
        var width = TabWidth;
        for (int i = 0; i < tabs.Length; i++)
        {
            var left = i * width + 2;
            var right = left + width - 5;
            var bottom = Height - 1;
            var selected = active == tabs[i].Id;
            Point[] outline = [new(left,bottom), new(left,6), new(left+4,2), new(right-4,2), new(right,6), new(right,bottom)];
            using var face = new System.Drawing.Drawing2D.LinearGradientBrush(ClientRectangle,
                selected ? Color.FromArgb(146, 77, 32) : Color.FromArgb(24, 24, 25), Color.Black, 90f);
            using var edge = new Pen(selected ? Color.FromArgb(201, 168, 121) : Color.FromArgb(75, 74, 73), 2);
            e.Graphics.FillPolygon(face, outline);
            e.Graphics.DrawLines(edge, outline);
            TextRenderer.DrawText(e.Graphics, tabs[i].Name, Font, new Rectangle(left+2, 2, right-left-4, bottom-2),
                selected ? Color.Yellow : Color.FromArgb(207, 189, 43), TextFormatFlags.HorizontalCenter |
                TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }
    }

    private sealed class ChatMenuRenderer : ToolStripProfessionalRenderer
    {
        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e) => e.Graphics.Clear(Color.Black);
        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e) =>
            e.Graphics.DrawRectangle(Pens.DarkGoldenrod, 0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1);
        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            if (e.Item.Selected && e.Item.Enabled)
                e.Graphics.FillRectangle(Brushes.DarkGoldenrod, new Rectangle(Point.Empty, e.Item.Size));
        }
    }
}

internal sealed partial class ChatLogText : RichTextBox
{
    internal const string DrawTag = "[✏️\u00a0Draw\u00a0on\u00a0map]";
    private readonly List<(int Anchor, int Length, string Title, bool Enabled, Action Apply)> mapActions = [];

    internal void SetMapActions(IEnumerable<(int Anchor, int Length, string Title, bool Enabled, Action Apply)> actions)
    {
        mapActions.Clear();
        mapActions.AddRange(actions);
        ApplyActionLinks(mapActions.Concat(codeActions));
    }

    private void ApplyActionLinks(IEnumerable<(int Anchor, int Length, string Title, bool Enabled, Action Apply)> actions)
    {
        foreach (var action in actions)
        {
            Select(action.Anchor, action.Length);
            using var font = new Font(Font.FontFamily, Font.Size, FontStyle.Underline);
            SelectionFont = font;
            SelectionColor = action.Enabled ? WowTheme.Gold : ChatSurface.Muted;
            var format = new LinkFormat { Size = (uint)System.Runtime.InteropServices.Marshal.SizeOf<LinkFormat>(),
                Mask = 0x20, Effects = action.Enabled ? 0x20u : 0 }; // CFM_LINK / CFE_LINK
            SetLink(Handle, 0x444, (IntPtr)1, ref format); // EM_SETCHARFORMAT / SCF_SELECTION
        }
        Select(TextLength, 0);
        var plain = new LinkFormat { Size = (uint)System.Runtime.InteropServices.Marshal.SizeOf<LinkFormat>(), Mask = 0x20 };
        SetLink(Handle, 0x444, (IntPtr)1, ref plain);
    }

    protected override void OnLinkClicked(LinkClickedEventArgs e)
    {
        var action = mapActions.Concat(codeActions).FirstOrDefault(action => e.LinkStart >= action.Anchor && e.LinkStart < action.Anchor + action.Length);
        if (action.Enabled) action.Apply();
        base.OnLinkClicked(e);
    }

    protected override bool ProcessCmdKey(ref Message message, Keys keys)
    {
        if (keys is Keys.Enter or Keys.Space)
        {
            var action = mapActions.Concat(codeActions).FirstOrDefault(action => action.Enabled && SelectionStart >= action.Anchor
                && SelectionStart < action.Anchor + action.Length);
            if (action.Apply is not null) { action.Apply(); return true; }
        }
        return base.ProcessCmdKey(ref message, keys);
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential, CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private struct LinkFormat
    {
        internal uint Size, Mask, Effects;
        internal int Height, Offset, Color;
        internal byte CharSet, PitchAndFamily;
        [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.ByValTStr, SizeConst = 32)]
        internal string? FaceName;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "SendMessageW")]
    private static extern IntPtr SetLink(IntPtr window, int message, IntPtr selection, ref LinkFormat format);
}

internal sealed class ChatProcessingSpinner : Control
{
    private readonly System.Windows.Forms.Timer animation = new() { Interval = 80 };
    private int angle;

    internal ChatProcessingSpinner()
    {
        Name = "ChatProcessingSpinner";
        AccessibleName = "Waiting for model response"; AccessibleRole = AccessibleRole.Animation;
        TabStop = false; Visible = false; BackColor = ChatSurface.Background;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
        VisibleChanged += (_, _) => animation.Enabled = Visible;
        animation.Tick += (_, _) => { angle = (angle + 24) % 360; Invalidate(); };
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        var inset = LogicalToDeviceUnits(4);
        var bounds = new Rectangle(inset, inset, Width - 2 * inset, Height - 2 * inset);
        if (bounds.Width <= 0 || bounds.Height <= 0) return;
        using var track = new Pen(Color.FromArgb(52, 72, 52), LogicalToDeviceUnits(3));
        using var arc = new Pen(ChatSurface.ModelMessage, LogicalToDeviceUnits(3))
        {
            StartCap = System.Drawing.Drawing2D.LineCap.Round,
            EndCap = System.Drawing.Drawing2D.LineCap.Round
        };
        e.Graphics.DrawEllipse(track, bounds); e.Graphics.DrawArc(arc, bounds, angle, 100);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) animation.Dispose();
        base.Dispose(disposing);
    }
}
