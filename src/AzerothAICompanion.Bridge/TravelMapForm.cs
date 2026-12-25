using System.Drawing.Drawing2D;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Bridge;

internal sealed class TravelMapForm : Form
{
    private readonly ComboBox regions = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 185, AccessibleName = "Region" };
    private readonly ComboBox locations = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 330, AccessibleName = "Location" };
    private readonly Label caption = new() { Dock = DockStyle.Bottom, Height = 50, TextAlign = ContentAlignment.MiddleCenter };
    private readonly Label legend = new() { Dock = DockStyle.Bottom, Height = 32, TextAlign = ContentAlignment.MiddleCenter };
    private readonly Panel chart = new BufferedChart { Dock = DockStyle.Fill };
    private sealed class BufferedChart : Panel
    {
        internal BufferedChart() { DoubleBuffered = true; ResizeRedraw = true; }
    }
    private Bitmap? artwork;
    private readonly bool retailFlight;
    private readonly FlightViewport viewport = new();
    private Point? drag;
    private bool moved;
    private readonly Dictionary<TravelMarker, PointF> centers = [];
    private TravelMapPage? Page => regions.SelectedItem as TravelMapPage;
    private TravelMarker? highlighted;

    internal TravelMapForm(MapPoi origin, CharacterState? state, IReadOnlyList<MapPoi> updated,string dataDirectory="")
    {
        var flight = origin.Category == "Flight";
        retailFlight = flight && GameProduct.Retail(state);
        Text = (flight ? "Flight Map" : "Travel Map") + " · " + origin.Name;
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        MinimizeBox = false;
        MinimumSize = new(610, 445);
        ClientSize = new(860, 680);
        KeyPreview = true;
        KeyDown += (_, e) => { if (e.KeyCode == Keys.Escape) Close(); };
        var toolbar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new(5) };
        toolbar.Controls.AddRange([regions, locations]);
        var pages = TravelMapPage.Create(origin, state, updated);
        var directOnly = new CheckBox { Text = "Direct links only", AutoSize = true };
        var other = new ListBox { Dock = DockStyle.Fill, Visible = false, AccessibleName = "Other taxi entries" };
        if (retailFlight)
        {
            var fit = new Button { Text = "Fit map", AutoSize = true };
            fit.Click += (_, _) => { viewport.Reset(); chart.Invalidate(); };
            toolbar.Controls.AddRange([directOnly, fit]);
            directOnly.CheckedChanged += (_, _) => LoadPages();
            var mapped = pages.SelectMany(p => p.Markers).Select(m => m.Pin.Id).ToHashSet();
            var atlas=RetailAtlas.For(state);
            foreach (var f in atlas.Flights.Flights.Where(f => !mapped.Contains(f.Id) && pages.Count>0).OrderBy(f => f.Name))
            {
                var location=atlas.FlightMapOnly.TryGetValue(f.Id,out var map)
                    ? atlas.Maps.FirstOrDefault(m=>m.Id==map)?.Name : null;
                other.Items.Add($"{f.Name}   ·   {f.Id}"+(location==null?"":"   ·   "+location+" (map only)"));
            }
            Controls.Add(other);
            chart.MouseWheel += (_, e) =>
            {
                if (artwork == null) return;
                viewport.ZoomAt(chart.ClientSize, artwork.Size, e.Location, e.Delta);
                chart.Invalidate();
            };
            chart.MouseDown += (_, e) =>
            {
                moved = false;
                if (e.Button == MouseButtons.Left && viewport.Zoom > 1) drag = e.Location;
            };
            chart.MouseCaptureChanged += (_, _) => drag = null;
            chart.MouseUp += (_, _) => drag = null;
        }
        Controls.AddRange([chart, caption, legend, toolbar]);
        WowTheme.Apply(this);
        caption.ForeColor = WowTheme.Gold;
        legend.Text = GameProduct.Retail(state)
            ? (flight ? "Wheel to zoom · Drag to pan     Ivory · Learned     Red · Unknown or unlearned     " : "") + "Public links only · Check access and fare in game"
            : flight ? "Green · Selected     Ivory · Learned     Red · Unknown or unlearned     Lines · Direct flight links"
            : "Green · Departure     Ivory · Stops in travel order";
        chart.Paint += DrawChart;
        chart.MouseMove += (_, e) =>
        {
            if (drag is Point last && e.Button == MouseButtons.Left && artwork != null)
            {
                if (!moved && Math.Abs(e.X-last.X) + Math.Abs(e.Y-last.Y) < 4) return;
                moved = true;
                viewport.Pan(chart.ClientSize, artwork.Size, e.X-last.X, e.Y-last.Y);
                drag = e.Location;
                chart.Cursor = Cursors.SizeAll;
                chart.Invalidate();
                return;
            }
            var hit = HitTest(e.Location);
            chart.Cursor = hit == null ? Cursors.Default : Cursors.Hand;
            Highlight(hit ?? SelectedMarker());
        };
        chart.MouseClick += (_, e) =>
        {
            if (!moved && e.Button == MouseButtons.Left && Page is { } page && HitTest(e.Location) is { } hit)
                locations.SelectedIndex = page.Markers.IndexOf(hit);
        };
        chart.MouseLeave += (_, _) => Highlight(SelectedMarker());
        locations.SelectedIndexChanged += (_, _) =>
        {
            if (locations.SelectedItem is TravelMapPage child)
            {
                regions.SelectedItem = child;
                return;
            }
            var marker = SelectedMarker();
            if (retailFlight && marker != null && viewport.Zoom > 1)
            {
                viewport.Center = marker.Position;
                chart.Invalidate();
            }
            Highlight(marker);
        };
        regions.SelectedIndexChanged += (_, _) =>
        {
            if (regions.SelectedIndex < 0) return;
            viewport.Reset();
            other.Visible = Page == null;
            chart.Visible = locations.Enabled = Page != null;
            highlighted = null;
            if (Page is not { } page)
            {
                locations.Items.Clear();
                caption.Text = "Other taxi entries · Scripted travel or no verified outdoor position";
                return;
            }
            artwork?.Dispose();
            artwork = GameProduct.Retail(state) ? RetailMapImage.Create(page.Map,dataDirectory,retailFlight) : MapCatalog.Image(page.Map);
            centers.Clear();
            locations.Items.Clear();
            if (page.Markers.Count == 0)
            {
                var hierarchy = RetailAtlas.For(state).Hierarchy;
                foreach (var child in pages.Where(p => hierarchy.Find(p.Map.Id)?.ParentMapId == page.Map.Id))
                    locations.Items.Add(child);
                locations.Enabled = locations.Items.Count > 0;
                caption.Text = locations.Enabled ? "Choose an island in the location list to view its flight points."
                    : "No outdoor flight points are positioned on this overview.";
                chart.Invalidate();
                return;
            }
            foreach (var marker in page.Markers) locations.Items.Add(marker.Label);
            locations.DropDownWidth = Math.Max(locations.Width, page.Markers.Max(m => TextRenderer.MeasureText(m.Label, locations.Font).Width) + 35);
            locations.SelectedIndex = 0;
            chart.Invalidate();
        };
        LoadPages();
        void LoadPages()
        {
            var previous = SelectedMarker();
            regions.Items.Clear();
            foreach (var page in pages)
            {
                var visible = directOnly.Checked ? page.DirectFlights() : page;
                if (!directOnly.Checked || visible.Markers.Count > 0) regions.Items.Add(visible);
            }
            if (!directOnly.Checked && other.Items.Count > 0) regions.Items.Add("Other taxi entries");
            if (regions.Items.Count == 0) { caption.Text = "No mapped locations available for this selection."; return; }
            var selected = regions.Items.OfType<TravelMapPage>().FirstOrDefault(p => previous != null && p.Markers.Contains(previous));
            regions.SelectedItem = selected ?? regions.Items[0];
            if (selected != null) locations.SelectedIndex = selected.Markers.IndexOf(previous!);
        }
    }

    private TravelMarker? SelectedMarker() => locations.SelectedIndex < 0 ? null : Page?.Markers.ElementAtOrDefault(locations.SelectedIndex);

    private TravelMarker? HitTest(Point point)
    {
        float Distance(PointF p) => (p.X - point.X) * (p.X - point.X) + (p.Y - point.Y) * (p.Y - point.Y);
        var radius = 16f * DeviceDpi / 96;
        return centers.Where(pair => Distance(pair.Value) <= radius * radius)
            .OrderBy(pair => Distance(pair.Value)).Select(pair => pair.Key).FirstOrDefault();
    }

    private void Highlight(TravelMarker? marker)
    {
        if (highlighted == marker) return;
        highlighted = marker;
        chart.Invalidate();
        if (marker == null) return;
        var status = marker.Pin.Category != "Flight" ? marker.Origin ? "Departure" : "Destination"
            : marker.Pin.FlightUndiscovered switch { true => "Unlearned", false => "Learned", _ => "Learning status unknown" };
        if (marker.Pin.Category == "Flight")
            status += marker.Origin ? " · Selected departure" : marker.Direct ? " · Direct link" : " · No direct link shown";
        caption.Text = marker.Label + Environment.NewLine + status;
    }

    private void DrawChart(object? sender, PaintEventArgs e)
    {
        if (Page is not { } page || artwork == null || chart.Width < 2 || chart.Height < 2) return;
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var scale = Math.Min((float)chart.Width / artwork.Width, (float)chart.Height / artwork.Height);
        var width = artwork.Width * scale;
        var height = artwork.Height * scale;
        var left = (chart.Width - width) / 2;
        var top = (chart.Height - height) / 2;
        var unit = DeviceDpi / 96f;
        if (retailFlight)
        {
            var frame = viewport.Frame(chart.ClientSize, artwork.Size);
            (left, top, width, height) = (frame.X, frame.Y, frame.Width, frame.Height);
            g.Clear(Color.FromArgb(18, 30, 38));
        }
        g.DrawImage(artwork, left, top, width, height);
        centers.Clear();
        foreach (var marker in page.Markers)
            centers[marker] = new(left + (float)marker.Position.X * width, top + (float)marker.Position.Y * height);
        using var border = new Pen(Color.FromArgb(230, 35, 18, 8), 4 * unit);
        using var gold = new Pen(Color.Gold, 1.6f * unit);
        using var dashed = new Pen(Color.MistyRose, 1.5f * unit) { DashStyle = DashStyle.Dash };
        foreach (var (from, to) in page.Lines)
        {
            var a = page.Markers.First(m => m.Pin.Id == from);
            var b = page.Markers.First(m => m.Pin.Id == to);
            g.DrawLine(border, centers[a], centers[b]);
            g.DrawLine(b.Color == Color.Red ? dashed : gold, centers[a], centers[b]);
        }
        foreach (var marker in page.Markers.OrderBy(m => m == highlighted ? 2 : m.Origin ? 1 : 0))
        {
            var p = centers[marker];
            if (retailFlight && marker != highlighted && !marker.Origin && !marker.Direct)
            {
                var dot = new RectangleF(p.X - 4 * unit, p.Y - 4 * unit, 8 * unit, 8 * unit);
                g.FillEllipse(marker.Color == Color.Red ? Brushes.IndianRed : Brushes.Ivory, dot);
                g.DrawEllipse(Pens.Black, dot);
                continue;
            }
            var r = (marker == highlighted ? 14 : retailFlight && viewport.Zoom < 2 && !marker.Origin ? 7 : 11) * unit;
            var bounds = new RectangleF(p.X - r, p.Y - r, 2 * r, 2 * r);
            using var brush = new SolidBrush(marker.Color);
            g.FillEllipse(brush, bounds);
            g.DrawEllipse(border, bounds);
            if (marker == highlighted) g.DrawEllipse(gold, bounds);
            MapPoiIcons.Draw(g, marker.Pin.Category == "Flight" ? MapPoiSymbol.Gryphon : MapPoiIcons.SymbolFor(marker.Pin), p, r * 1.45f, marker.Color);
            if (marker.Pin.Category != "Flight" && !marker.Origin)
            {
                var name = $"{page.Markers.IndexOf(marker)}. {marker.Label.Split(" · ")[0]}";
                var size = TextRenderer.MeasureText(name, Font);
                var x = p.X < chart.Width / 2 ? p.X + 17 * unit : p.X - 17 * unit - size.Width;
                var rect = new Rectangle((int)x, (int)p.Y - size.Height / 2, size.Width, size.Height);
                rect.Inflate(4, 3);
                g.FillRectangle(Brushes.Black, rect);
                g.DrawRectangle(gold, rect);
                TextRenderer.DrawText(g, name, Font, rect, WowTheme.Text, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            }
        }
        if (retailFlight) DrawFlightLabels(g, unit);
    }

    private void DrawFlightLabels(Graphics g, float unit)
    {
        var occupied = centers.Select(pair =>
        {
            var r = (pair.Key == highlighted || pair.Key.Origin || pair.Key.Direct ? 17 : 6) * unit;
            return Rectangle.Round(new RectangleF(pair.Value.X-r, pair.Value.Y-r, 2*r, 2*r));
        }).ToList();
        using var fill = new SolidBrush(Color.FromArgb(225, 15, 23, 30));
        var departure = centers.Keys.FirstOrDefault(m => m.Origin);
        var axis = departure == null ? chart.Width / 2f : centers[departure].X;
        foreach (var marker in centers.Keys.Where(m => m.Origin || (m.Direct && viewport.Zoom >= 2) || m == highlighted)
                     .OrderByDescending(m => m == highlighted).ThenByDescending(m => m.Origin))
        {
            var p = Point.Round(centers[marker]);
            if (!chart.ClientRectangle.Contains(p)) continue;
            var size = TextRenderer.MeasureText(marker.Label, Font) + new Size(8, 6);
            var gap = (int)Math.Ceiling(20 * unit);
            var x = p.X - size.Width / 2;
            var y = p.Y - size.Height / 2;
            var placeLeft = marker.Origin ? p.X < chart.Width / 2 : centers[marker].X < axis;
            var near = placeLeft ? p.X - gap - size.Width : p.X + gap;
            var far = placeLeft ? p.X + gap : p.X - gap - size.Width;
            var offset = (int)Math.Ceiling(16 * unit);
            foreach (var start in new Point[] { new(near, y), new(far, y),
                         new(x, p.Y - gap - size.Height), new(x, p.Y + gap),
                         new(near, p.Y - size.Height), new(far, p.Y - size.Height),
                         new(near, p.Y), new(far, p.Y),
                         new(near, p.Y + offset), new(far, p.Y + offset),
                         new(near, p.Y - offset - size.Height), new(far, p.Y - offset - size.Height) })
            {
                var rect = new Rectangle(start, size);
                if (!chart.ClientRectangle.Contains(rect) || occupied.Any(rect.IntersectsWith)) continue;
                g.FillRectangle(fill, rect);
                TextRenderer.DrawText(g, marker.Label, Font, rect, marker.Origin ? WowTheme.Gold : WowTheme.Text,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                occupied.Add(Rectangle.Inflate(rect, 3, 3));
                break;
            }
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) artwork?.Dispose();
        base.Dispose(disposing);
    }
}
