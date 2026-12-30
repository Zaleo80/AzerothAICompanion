using System.Drawing.Drawing2D;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Bridge;

internal sealed class MapBreadcrumb : Control
{
    private sealed record Step(int? Id, string Caption, Step[] Choices, bool? RetailClient = null);
    private static readonly Step[] Clients = [new(null, "Forever", [], false), new(null, "Retail", [], true)];
    private readonly List<Step> path = [];
    private readonly List<(int Index, Rectangle Bounds)> visibleSteps = [];
    private readonly ContextMenuStrip menu = new() { ShowImageMargin = false, BackColor = Color.FromArgb(8, 5, 3),
        Opacity = .94, Renderer = new MapMenuRenderer(), Padding = new(3, 5, 3, 5), Font = new Font("Segoe UI", 11) };
    private readonly ToolTip tip = new();
    private int hover = -1, selected;
    private bool retailClient;
    private int? activeMapId;
    private static readonly Color Ink = Color.FromArgb(255, 215, 32);
    internal event Action<int>? Navigate;
    internal event Action<bool>? SelectClient;
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal Func<bool, bool>? CanSelectClient { get; set; }

    internal MapBreadcrumb()
    {
        menu.SizeChanged += (_, _) =>
        {
            using var outline = new GraphicsPath();
            outline.AddPolygon(MapMenuRenderer.Border(menu.Size));
            menu.Region = new Region(outline);
        };
        Name = "MapBreadcrumb";
        Dock = DockStyle.Fill;
        AccessibleRole = AccessibleRole.ToolBar;
        DoubleBuffered = true;
        ResizeRedraw = true;
        Font = new Font("Segoe UI", 9, FontStyle.Bold);
    }

    internal void Display(MapDefinition? current, IEnumerable<MapDefinition> catalogue, MapHierarchy? retail = null,
        Func<int, int>? geographicMap = null)
    {
        menu.Close();
        path.Clear();
        retailClient = retail is not null;
        activeMapId = current?.Id;
        var client = new Step(null, retailClient ? "Retail" : "Forever", Clients);
        if (current != null)
        {
            var maps = catalogue.ToDictionary(m => m.Id);
            int GeographicId(int id) => geographicMap?.Invoke(id) ?? id;
            current = maps.GetValueOrDefault(GeographicId(current.Id)) ?? current;
            var links = retail is null ? MapCatalog.ReferenceHierarchy.Maps.ToDictionary(m => m.MapId)
                : maps.Keys.Select(retail.Find).OfType<MapLink>().ToDictionary(m => m.MapId);
            // Presentation only. Keep the atlas parents for transforms and right-click navigation.
            bool IsRealm(MapDefinition map) => retail is null
                ? links.GetValueOrDefault(map.Id)?.Kind == "World"
                : map.Id is 947 or 101 or 572 or 1550 or 905 or 2200 or 2371 or RetailAtlas.TaleboundHubMapId;
            int? Parent(MapDefinition map)
            {
                if (map.Instance != null) return map.Instance.ParentMapId;
                if (IsRealm(map)) return null;
                if (retail != null && map.Id == 84 && maps.ContainsKey(37)) return 37;
                return links.GetValueOrDefault(map.Id)?.ParentMapId is { } parent ? GeographicId(parent) : null;
            }

            var cosmos = retail is null ? null : maps.GetValueOrDefault(946);
            Step Item(MapDefinition map) => new(map.Id, retail is null ? map.Name : map.Id switch
            {
                1550 => "Shadowlands", 2371 => "Káresh",
                _ => map.Name
            }, []);
            Step[] Items(IEnumerable<MapDefinition> source) =>
                source.Where(m => GeographicId(m.Id) == m.Id).Select(Item).OrderBy(item => item.Caption).ToArray();

            var outdoor = maps.Values.Where(m => m.Instance == null && links.ContainsKey(m.Id)).ToArray();
            var realms = Items(outdoor.Where(IsRealm));
            if (retail is not null)
                realms = realms.Select(item => item.Id == RetailAtlas.TaleboundHubMapId
                    ? item with { Caption = "Talebound" } : item).OrderBy(item => item.Caption).ToArray();
            var beyond = new Step(null, "The Great Dark Beyond",
                cosmos == null ? [] : Items(outdoor.Where(m => Parent(m) == cosmos.Id)));
            if (beyond.Choices.Length > 0) realms = [.. realms, beyond];
            var seen = new HashSet<int>();
            for (var map = current; map != null && seen.Add(map.Id);
                 map = Parent(map) is int id ? maps.GetValueOrDefault(id) : null)
            {
                if (map.Id == cosmos?.Id)
                {
                    if (path.Count == 0) path.Add(beyond with { Id = map.Id, Choices = realms });
                    break;
                }
                if (map.Instance == null && links.ContainsKey(map.Id) && IsRealm(map))
                {
                    var realm = Item(map);
                    if (retail is not null && map.Id == RetailAtlas.TaleboundHubMapId)
                    {
                        if (current.Id == map.Id)
                            path.Insert(0, realm with { Choices = Items(outdoor.Where(m => m.Id == map.Id || Parent(m) == map.Id)) });
                        realm = realm with { Caption = "Talebound" };
                    }
                    path.Insert(0, realm with { Choices = realms.Length > 1 ? realms : [] });
                    break;
                }
                var parent = Parent(map);
                var choices = map.Instance != null ? InstanceMapCatalog.Floors(map).Select(Item).ToArray()
                    : !parent.HasValue ? []
                    : Items(outdoor.Where(m => Parent(m) == parent ||
                        (retail != null && parent == RetailAtlas.TaleboundHubMapId && m.Id == parent) ||
                        (map.Id == current.Id && Parent(m) == map.Id && (retail != null || links[m.Id].Kind == "City"))));
                path.Insert(0, Item(map) with { Choices = choices });
                if (cosmos is not null && parent == cosmos.Id)
                    path.Insert(0, beyond with { Id = cosmos.Id });
            }
        }
        path.Insert(0, client);
        AccessibleName = string.Join(" > ", path.Select(p => p.Caption));
        tip.SetToolTip(this, AccessibleName);
        hover = -1;
        selected = path.Count - 1;
        Arrange();
    }

    protected override void OnResize(EventArgs e) { base.OnResize(e); Arrange(); }
    protected override void OnFontChanged(EventArgs e) { base.OnFontChanged(e); Arrange(); }

    private void Arrange()
    {
        visibleSteps.Clear();
        Invalidate();
        if (path.Count == 0 || Height < 8 || Width < Height) return;
        int SizeOf(Step step) => TextRenderer.MeasureText(step.Caption, Font).Width
            + Height + (step.Choices.Length > 0 ? Height : 0);
        var widths = path.Select(SizeOf).ToArray();
        int total = widths.Sum(), first = 0;
        while (total > Width && first < path.Count - 1) total -= widths[first++];
        int x = 0;
        for (int i = first; i < path.Count; i++)
        {
            var bounds = new Rectangle(x, 0, Math.Min(Width - x, widths[i]), Height);
            visibleSteps.Add((i, bounds));
            x += bounds.Width;
        }
        selected = Math.Max(first, selected);
    }

    private int Hit(Point point) => visibleSteps.FindIndex(s => s.Bounds.Contains(point)) is var n && n >= 0
        ? visibleSteps[n].Index : -1;

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        int hit = Hit(e.Location);
        if (hover == hit) return;
        hover = hit;
        Cursor = hit >= 0 ? Cursors.Hand : Cursors.Default;
        Invalidate();
    }

    protected override void OnMouseLeave(EventArgs e) { hover = -1; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        var index = Hit(e.Location);
        if (e.Button != MouseButtons.Left || index < 0) return;
        selected = index;
        var bounds = visibleSteps.Single(s => s.Index == index).Bounds;
        Activate(index == 0 || index == path.Count - 1 || (path[index].Choices.Length > 0 && e.X >= bounds.Right - Height));
    }

    protected override bool IsInputKey(Keys keyData) => keyData is Keys.Left or Keys.Right or Keys.Down || base.IsInputKey(keyData);
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (visibleSteps.Count == 0) return;
        switch (e.KeyCode)
        {
            case Keys.Left: selected = Math.Max(visibleSteps[0].Index, selected - 1); break;
            case Keys.Right: selected = Math.Min(path.Count - 1, selected + 1); break;
            case Keys.Down: case Keys.Space: case Keys.Enter: Activate(e.KeyCode == Keys.Down || selected == path.Count - 1); break;
            default: return;
        }
        e.Handled = true;
        Invalidate();
    }

    private void Activate(bool dropdown)
    {
        var step = path[selected];
        if (step.Id.HasValue && (!dropdown || step.Choices.Length == 0 && visibleSteps[0].Index == 0))
        {
            if (step.Id != activeMapId) Navigate?.Invoke(step.Id.Value);
            return;
        }
        while (menu.Items.Count > 0) menu.Items[0].Dispose();
        ToolStripMenuItem Entry(Step choice)
        {
            var item = new ToolStripMenuItem(choice.Caption.Replace("&", "&&"))
                { ForeColor = Color.White, Padding = new(7, 3, 9, 3) };
            if (choice.RetailClient is bool edition)
            {
                item.Checked = edition == retailClient;
                item.Enabled = item.Checked || CanSelectClient?.Invoke(edition) == true;
                if (!item.Enabled) item.ToolTipText = "Import a character from this client to select it.";
                item.Click += (_, _) => { if (!item.Checked) SelectClient?.Invoke(edition); };
            }
            else if (choice.Id is int id)
                item.Click += (_, _) => { if (id != activeMapId) Navigate?.Invoke(id); };
            else
                foreach (var child in choice.Choices) item.DropDownItems.Add(Entry(child));
            return item;
        }
        foreach (var hidden in path.Take(visibleSteps[0].Index)) menu.Items.Add(Entry(hidden));
        if (menu.Items.Count > 0 && step.Choices.Length > 0) menu.Items.Add(new ToolStripSeparator());
        foreach (var choice in step.Choices) menu.Items.Add(Entry(choice));
        if (menu.Items.Count > 0) menu.Show(this, visibleSteps.Single(s => s.Index == selected).Bounds.Right - Height, Height + 2);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        int h = Height - 1, mid = h / 2, bevel = h / 3;
        foreach (var (index, rect) in visibleSteps.AsEnumerable().Reverse())
        {
            var step = path[index];
            bool hot = index == hover || (Focused && ShowFocusCues && index == selected);
            int left = rect.Left, right = rect.Right - 1;
            int start = left == 0 ? 0 : left - bevel;
            Point[] frame = [new(start, 0), new(right - bevel, 0), new(right, mid),
                new(right - bevel, h), new(start, h)];
            using var face = new LinearGradientBrush(rect, Color.Black, Color.Black, 90f)
            {
                InterpolationColors = new ColorBlend
                {
                    Positions = [0, .13f, .52f, .86f, 1],
                    Colors = hot || index == 0
                        ? [Color.Black, Color.SaddleBrown, Color.FromArgb(hot ? 158 : 106, 19, 5), Color.Maroon, Color.Black]
                        : [Color.Black, Color.FromArgb(56, 49, 45), Color.FromArgb(22, 21, 22), Color.FromArgb(41, 38, 36), Color.Black]
                }
            };
            using var shadow = new Pen(Color.Black, 5);
            g.DrawPolygon(shadow, frame);
            g.FillPolygon(face, frame);
            using var rim = new Pen(hot || index == 0 ? WowTheme.Gold : Color.FromArgb(145, 123, 108));
            g.DrawPolygon(rim, frame);
            using var edge = new Pen(Color.FromArgb(105, 212, 193, 169), 2);
            g.DrawLines(edge, new Point[] { new(right - bevel - 2, 1), new(right - 2, mid), new(right - bevel - 2, h - 1) });
            g.DrawLine(Pens.Black, start, 1, right - bevel, 1);
            var label = Rectangle.Inflate(rect, -bevel, 0);
            if (step.Choices.Length > 0)
            {
                int x = right - bevel * 2, d = Math.Max(2, h / 5);
                Point[] triangle = [new(x - d, mid - d / 2), new(x + d, mid - d / 2), new(x, mid + d / 2)];
                using var gold = new SolidBrush(Ink);
                g.FillPolygon(gold, triangle);
                label.Width -= Height;
            }
            if (label.Width <= 0) continue;
            const TextFormatFlags flags = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
                TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis;
            label.Offset(1, 1);
            TextRenderer.DrawText(g, step.Caption, Font, label, Color.Black, flags);
            label.Offset(-1, -1);
            TextRenderer.DrawText(g, step.Caption, Font, label, hot ? Color.LemonChiffon : Ink, flags);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { menu.Dispose(); tip.Dispose(); }
        base.Dispose(disposing);
    }
}

internal sealed class MapMenuRenderer : ToolStripRenderer
{
    internal static Point[] Border(Size size)
    {
        int w = size.Width - 1, h = size.Height - 1, cut = Math.Min(8, Math.Min(w, h) / 3);
        return [new(cut, 0), new(w - cut, 0), new(w, cut), new(w, h - cut),
            new(w - cut, h), new(cut, h), new(0, h - cut), new(0, cut)];
    }

    protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
        => e.Graphics.Clear(e.ToolStrip.BackColor);

    protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
    {
        using var pen = new Pen(Color.FromArgb(179, 137, 67));
        e.Graphics.DrawPolygon(pen, Border(e.ToolStrip.Size));
    }

    protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
    {
        if (!e.Item.Selected) return;
        var bounds = new Rectangle(Point.Empty, e.Item.Size);
        using var glow = new LinearGradientBrush(bounds, Color.Transparent, Color.Transparent, 0f)
        {
            InterpolationColors = new ColorBlend
            {
                Positions = [0, .45f, 1],
                Colors = [Color.Transparent, Color.FromArgb(165, 121, 0), Color.Transparent]
            }
        };
        e.Graphics.FillRectangle(glow, bounds);
    }
}
