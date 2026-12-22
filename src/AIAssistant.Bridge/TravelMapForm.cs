using System.Drawing.Drawing2D;
using AIAssistant.Core;

namespace AIAssistant.Bridge;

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
    private readonly Dictionary<TravelMarker, PointF> centers = [];
    private TravelMapPage? Page => regions.SelectedItem as TravelMapPage;
    private TravelMarker? highlighted;

    internal TravelMapForm(MapPoi origin, CharacterState? state, IReadOnlyList<MapPoi> updated,string dataDirectory="")
    {
        var flight = origin.Category == "Flight";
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
        Controls.AddRange([chart, caption, legend, toolbar]);
        WowTheme.Apply(this);
        caption.ForeColor = WowTheme.Gold;
        legend.Text = flight ? "Green · Selected     Ivory · Learned     Red · Unknown or unlearned     Lines · Direct flight links"
            : "Green · Departure     Ivory · Stops in travel order";
        chart.Paint += DrawChart;
        chart.MouseMove += (_, e) =>
        {
            var hit = HitTest(e.Location);
            chart.Cursor = hit == null ? Cursors.Default : Cursors.Hand;
            Highlight(hit ?? SelectedMarker());
        };
        chart.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left && Page is { } page && HitTest(e.Location) is { } hit)
                locations.SelectedIndex = page.Markers.IndexOf(hit);
        };
        chart.MouseLeave += (_, _) => Highlight(SelectedMarker());
        locations.SelectedIndexChanged += (_, _) => Highlight(SelectedMarker());
        regions.SelectedIndexChanged += (_, _) =>
        {
            if (Page is not { } page) return;
            artwork?.Dispose();
            artwork = GameProduct.Retail(state) ? RetailMapImage.Create(page.Map,dataDirectory) : MapCatalog.Image(page.Map);
            centers.Clear();
            locations.Items.Clear();
            foreach (var marker in page.Markers) locations.Items.Add(marker.Label);
            locations.DropDownWidth = Math.Max(locations.Width, page.Markers.Max(m => TextRenderer.MeasureText(m.Label, locations.Font).Width) + 35);
            locations.SelectedIndex = 0;
            chart.Invalidate();
        };
        var pages = TravelMapPage.Create(origin, state, updated);
        regions.Items.AddRange(pages.ToArray());
        if (pages.Count > 0) regions.SelectedIndex = 0;
        else caption.Text = "No mapped locations available for this selection.";
    }

    private TravelMarker? SelectedMarker() => locations.SelectedIndex < 0 ? null : Page?.Markers[locations.SelectedIndex];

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
        g.DrawImage(artwork, left, top, width, height);
        centers.Clear();
        foreach (var marker in page.Markers)
            centers[marker] = new(left + (float)marker.Position.X * width, top + (float)marker.Position.Y * height);
        var unit = DeviceDpi / 96f;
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
            var r = (marker == highlighted ? 14 : 11) * unit;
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
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) artwork?.Dispose();
        base.Dispose(disposing);
    }
}
