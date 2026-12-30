using AzerothAICompanion.Core;

namespace AzerothAICompanion.Bridge;

internal sealed partial class MapCanvas
{
    internal event Action<MapStopHelp>? StopHelpRequested;
    internal readonly Dictionary<string, MapStopHelp> StopTargets = new(StringComparer.Ordinal);
    internal readonly List<(MapStopHelp Stop, Rectangle Bounds)> StopButtons = [];
    private MapStopHelp? pressedStop;

    private MapStopHelp? HitStopButton(Point point)
    {
        if (modelDetailsOnly) return null;
        foreach (var (stop, bounds) in StopButtons)
            if (bounds.Contains(point) && StopTargets.GetValueOrDefault(stop.Id) == stop &&
                DisplayedPoints.Any(pin => pin.Id == stop.Id && pin.AdviceAvailability == stop.Availability))
                return stop;
        return null;
    }

    private void DrawStopButtons(Graphics g, (MapPoi Pin, PointF Point)[] symbols, List<MapTravelLabel> travel)
    {
        if (StopTargets.Count == 0 || StopHelpRequested is null) return;
        var scale = DeviceDpi / 96f;
        using var font = new Font("Segoe UI", 9.5f, FontStyle.Bold);
        var size = TextRenderer.MeasureText(g, NextStepInformation.AiIcon, font, Size.Empty, TextFormatFlags.NoPadding);
        var width = size.Width + (int)(12 * scale);
        var height = size.Height + (int)(6 * scale);
        var gap = (int)Math.Ceiling(PoiIconSize / 2 + 5 * scale);
        var occupied = travel.Select(label => label.Bounds).ToList();
        void Reserve(PointF p) => occupied.Add(new((int)p.X - gap, (int)p.Y - gap, gap * 2, gap * 2));
        if (lastFrame.Position is { } location) Reserve(Project(location));
        foreach (var (pin, p) in symbols)
        {
            if (pin.Geometry == "Path") continue;
            Reserve(p);
            if (StepNumbers.TryGetValue(pin.Id, out var number))
                occupied.Add(new(new Point((int)(p.X + PoiIconSize / 2 + 2), (int)(p.Y - PoiIconSize / 2 - 10)),
                    TextRenderer.MeasureText(g, number.ToString(), Font)));
        }
        foreach (var (pin, p) in symbols)
        {
            if (!pin.AdviceAvailability.HasValue || !StopTargets.TryGetValue(pin.Id, out var stop)
                || !ClientRectangle.Contains(Point.Round(p))) continue;
            int x = (int)p.X, y = (int)p.Y;
            // Keep the action beside the displayed symbol, even when two contacts share one anchor.
            Rectangle[] candidates = [
                new(x + gap, y, width, height), new(x - gap - width, y - height / 2, width, height),
                new(x - width / 2, y + gap, width, height), new(x - width / 2, y - gap - height - (int)(8 * scale), width, height),
                new(x - gap - width, y + gap, width, height), new(x + gap, y + gap, width, height),
                new(x - gap - width, y - gap - height, width, height), new(x + gap, y - gap - height - (int)(8 * scale), width, height)
            ];
            var path = Approach is {} approach ? ApproachPixels(approach) : [];
            var box = candidates.Where(b => ClientRectangle.Contains(b) && !occupied.Any(b.IntersectsWith))
                .OrderBy(b => path.Zip(path.Skip(1), (a, c) => CoveredRouteLength(b, a, c)).Sum()).FirstOrDefault();
            if (box.IsEmpty) continue;
            occupied.Add(box);
            StopButtons.Add((stop, box));
            var hot = hoverId == "find:" + stop.Id;
            using var fill = new SolidBrush(hot ? Color.FromArgb(78, 51, 24) : Color.FromArgb(242, 38, 27, 19));
            using var edge = new Pen(hot ? Color.LemonChiffon : WowTheme.Gold, scale);
            g.FillRectangle(fill, box);
            g.DrawRectangle(edge, box);
            TextRenderer.DrawText(g, NextStepInformation.AiIcon, font, box, hot ? Color.White : WowTheme.Gold,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }
    }
}
