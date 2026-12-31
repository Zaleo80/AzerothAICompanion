using System.Drawing.Drawing2D;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Bridge;

internal sealed partial class MapCanvas : Control
{
    internal const string ControlsDescription = "World map. Hover over neighboring land or a map edge and click to open the named zone. Drag to pan, use the mouse wheel to zoom, and right-click for the parent map.";
    internal Dictionary<string,int> StepNumbers = [];
    internal readonly MapViewport View = new();
    internal Bitmap? Art { get; private set; }
    internal List<MapPoi> Points = [];
    private string? focusedPoiId;
    private string? centeredPoiId;
    internal Place? SearchPlace;
    internal MapPoint? Player;

    private void DrawSearch(Graphics g)
    {
        if (SearchPlace is not { } target || Tag is not int id || target.MapId != id) return;
        if (target.TerrainParts.Count>0)
        {
            using var highlight=new SolidBrush(Color.FromArgb(108,Color.Gold));
            using var strips=new System.Drawing.Drawing2D.GraphicsPath(System.Drawing.Drawing2D.FillMode.Winding);
            foreach(var part in target.TerrainParts)
            {
                var nw=Project(new(part.Left,part.Top));
                var se=Project(new(part.Left+part.Width,part.Top+part.Height));
                strips.AddRectangle(RectangleF.FromLTRB(nw.X,nw.Y,se.X,se.Y));
            }
            g.FillPath(highlight,strips);
            return;
        }
        var center = target.Center ?? new MapPoint(.5, .5);
        var point = Project(center);
        float scale = DeviceDpi / 96f;
        using var gold = new Pen(Color.Gold, 2.5f * scale);
        using var shadow = new Pen(Color.FromArgb(48, 26, 10), 6 * scale);
        if (target.SeparateSites)
        {
            using var wash=new SolidBrush(Color.FromArgb(56,Color.Gold));
            foreach (var site in target.Sources)
            {
                if (site.Geometry=="Area")
                {
                    if (site.ShapePoints is {Count:>=3})
                    {
                        using var outline=Shape(site);
                        g.FillPath(wash,outline);
                        g.DrawPath(gold,outline);
                    }
                    else
                    {
                        var bounds=AreaBounds(site);
                        g.FillEllipse(wash,bounds);
                        g.DrawEllipse(gold,bounds);
                    }
                    continue;
                }
                var location=Project(new(site.X,site.Y));
                var radius=8*scale;
                var ring=new RectangleF(location.X-radius,location.Y-radius,2*radius,2*radius);
                g.DrawEllipse(shadow,ring);
                g.DrawEllipse(gold,ring);
            }
            return;
        }
        if (target.Width > .009 || target.Height > .009)
        {
            var a = Project(new(center.X - target.Width / 2, center.Y - target.Height / 2));
            var b = Project(new(center.X + target.Width / 2, center.Y + target.Height / 2));
            var region = RectangleF.FromLTRB(a.X - 8 * scale, a.Y - 8 * scale, b.X + 8 * scale, b.Y + 8 * scale);
            using var tint = new SolidBrush(Color.FromArgb(56, Color.Gold));
            g.FillEllipse(tint, region);
            g.DrawEllipse(gold, region);
        }
        // Whole maps get a badge at the edge, never a fabricated destination.
        if (target.Center is null) point = new(25 * scale, 25 * scale);
        foreach (var pen in new[] { shadow, gold })
        {
            g.DrawEllipse(pen, point.X - 12 * scale, point.Y - 12 * scale, 24 * scale, 24 * scale);
            g.DrawLine(pen, point.X + 9 * scale, point.Y + 9 * scale, point.X + 21 * scale, point.Y + 21 * scale);
        }
    }
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal MapPoint? Corpse
    {
        get;
        set { if (field != value) { field = value; Invalidate(); } }
    }
    internal bool FollowPlayer = true;
    internal int[]? RoomOutline { get; private set; }
    internal void UpdateRoom(int[]? outline)
    {
        if (RoomOutline == outline) return;
        RoomOutline = outline;
        RevealRoom();
        Invalidate();
    }

    private void RevealRoom()
    {
        if (modelDetailsOnly || !FollowPlayer || dragging is not null || RoomOutline is not { } outline ||
            Width <= 0 || Height <= 0) return;
        var frame = View.MapRectangle(Width, Height);
        var xs = outline.Where((_, i) => i % 2 == 0).ToArray();
        var ys = outline.Where((_, i) => i % 2 == 1).ToArray();
        // Pan the viewport just enough to expose the room, without creating a player point.
        static double Shift(double left, double right, double size) => right - left > size
            ? (size - left - right) / 2 : left < 0 ? -left : right > size ? size - right : 0;
        View.Pan(Shift(frame.X + xs.Min() * frame.Width / 420, frame.X + xs.Max() * frame.Width / 420, Width),
            Shift(frame.Y + ys.Min() * frame.Height / 280, frame.Y + ys.Max() * frame.Height / 280, Height), Width, Height);
    }

    private Rectangle roomBounds;

    internal static Rectangle DrawRoom(Graphics graphics, RectangleF frame, int[] outline, float scale, TimeSpan elapsed)
    {
        var polygon = new PointF[outline.Length / 2];
        for (var i = 0; i < polygon.Length; i++)
            polygon[i] = new(frame.Left + frame.Width * outline[2 * i] / 420f,
                frame.Top + frame.Height * outline[2 * i + 1] / 280f);
        // Keep the footprint fixed. Only the luminous rim expands and contracts.
        var bounds = RectangleF.FromLTRB(polygon.Min(p => p.X), polygon.Min(p => p.Y),
            polygon.Max(p => p.X), polygon.Max(p => p.Y));
        var cx = bounds.Left + bounds.Width / 2;
        var cy = bounds.Top + bounds.Height / 2;
        const double cycleSeconds = 2.4;
        var pulse = (float)(.5 - .5 * Math.Cos(Math.Tau * elapsed.TotalSeconds / cycleSeconds));
        var expansion = Math.Min(.22f, 20 * scale / Math.Max(1, Math.Max(bounds.Width, bounds.Height)));
        var zoom = 1 + expansion * pulse;
        var rim = polygon.Select(p => new PointF(cx + (p.X - cx) * zoom, cy + (p.Y - cy) * zoom)).ToArray();
        using var wash = new SolidBrush(Color.FromArgb(64 + (int)(38 * pulse), 255, 195, 18));
        using var halo = new Pen(Color.FromArgb(90, 255, 171, 0), 7 * scale) { LineJoin = LineJoin.Round };
        using var light = new Pen(Color.FromArgb(205, 255, 238, 92), 2 * scale) { LineJoin = LineJoin.Round };
        using var shade = new Pen(Color.FromArgb(195, 87, 43, 5), 4 * scale) { LineJoin = LineJoin.Round };
        using var edge = new Pen(Color.FromArgb(255, 217, 46), 2 * scale) { LineJoin = LineJoin.Round };
        graphics.DrawPolygon(halo, rim);
        graphics.DrawPolygon(light, rim);
        graphics.FillPolygon(wash, polygon);
        graphics.DrawPolygon(shade, polygon);
        graphics.DrawPolygon(edge, polygon);
        bounds.Inflate(15 * scale + 2, 15 * scale + 2);
        return Rectangle.Round(bounds);
    }
    internal MapPoint? RouteJoin;
    internal NavigationAbility? Hearthstone;
    internal double? Facing;
    internal bool Stale;
    private readonly MapMarkerAnimation animation = new();
    private readonly System.Diagnostics.Stopwatch animationClock = System.Diagnostics.Stopwatch.StartNew();
    private readonly System.Windows.Forms.Timer animationTimer = new() { Interval = 33 };
    private MapMarkerFrame lastFrame = new(null, null);
    private MapPoint? trackedPosition;
    internal Func<MapPoi, MapRelevance.GatheringState>? Gathering;
    internal Func<MapPoi, QuestAssessment>? Quest;
    internal Func<MapPoi, string>? PoiTooltip;
    internal event Action<MapPoi>? PoiSelected;
    internal event Action<MapPoint?>? CoordinateHovered;
    internal List<MapLink> MapTargets = [];
    internal MapNeighbors? Neighbors;
    internal event Action<int>? MapSelected;
    internal event Action? ParentMapRequested;
    private readonly ToolTip tooltip = new() { InitialDelay = 250, ReshowDelay = 100, AutoPopDelay = 20000,
        ShowAlways = true, BackColor = Color.FromArgb(233, 218, 180), ForeColor = Color.FromArgb(47, 36, 23) };
    private Point? dragging;
    private Point mouseDown;
    private string? hoverId;
    private int? hoverMapId;
    private readonly Dictionary<(MapPoiSymbol Symbol, int Color, int Size), Bitmap> iconImages = [];
    internal float PoiIconSize => 28 * DeviceDpi / 96f;
    private void DrawPoiIcon(Graphics graphics, MapPoiSymbol symbol, PointF point, Color color)
    {
        var size = (int)Math.Ceiling(PoiIconSize);
        var key = (symbol, color.ToArgb(), size);
        if (!iconImages.TryGetValue(key, out var bitmap))
        {
            bitmap = new(size + 2, size + 2);
            using var imageGraphics = Graphics.FromImage(bitmap);
            MapPoiIcons.Draw(imageGraphics, symbol, new(bitmap.Width / 2f, bitmap.Height / 2f), size, color);
            iconImages.Add(key, bitmap);
        }
        graphics.DrawImageUnscaled(bitmap, (int)Math.Round(point.X - bitmap.Width / 2f), (int)Math.Round(point.Y - bitmap.Height / 2f));
    }
    internal MapCanvas()
    {
        DoubleBuffered = true; ResizeRedraw = true; TabStop = true;
        BackColor = Color.FromArgb(27, 30, 34);
        AccessibleName = NoMapOpen;
        routeTimer.Tick += (_, _) =>
        {
            if (!Visible || FindForm()?.WindowState == FormWindowState.Minimized)
            {
                routeTimer.Stop();
                return;
            }
            routePhase = (routePhase + 1) % 3;
            Invalidate(routeBounds);
        };
        SizeChanged += (_, _) => RevealPlayer(Player);
        AccessibleDescription = "Drag to pan, use mouse wheel to zoom, right-click for the parent map, and click a region or city to open its map. Position uses saved observations or the explicitly enabled visual prototype.";
        animationTimer.Tick += (_, _) =>
        {
            if (!Visible || FindForm()?.WindowState == FormWindowState.Minimized)
            {
                animationTimer.Stop();
                return;
            }
            if (!roomBounds.IsEmpty)
            {
                Invalidate(roomBounds);
                return;
            }
            var frame = animation.Read(animationClock.Elapsed);
            if (frame.Position != trackedPosition) RevealPlayer(frame.Position);
            var dirty = Rectangle.Union(MarkerBounds(lastFrame), MarkerBounds(frame));
            lastFrame = frame;
            if (!dirty.IsEmpty) Invalidate(dirty);
            if (!animation.Active) animationTimer.Stop();
        };
    }
    internal void UpdatePlayer(MapPoint? position, double? facing, int? mapId, bool smooth)
    {
        var moved = Player != position;
        Player = position; Facing = facing;
        if (position is not null) UpdateRoom(null);
        animation.SetTarget(position, facing, mapId, smooth, animationClock.Elapsed);
        if (animation.Active && Visible) animationTimer.Start();
        else
        {
            if (trackedPosition != position) RevealPlayer(position);
            if (roomBounds.IsEmpty) animationTimer.Stop();
            if (moved || lastFrame.Facing != facing) Invalidate();
        }
    }
    private void RevealPlayer(MapPoint? position)
    {
        trackedPosition = position;
        // Never fight an intentional drag or a browsed map.
        if (!modelDetailsOnly && FollowPlayer && dragging is null && position is not null &&
            View.KeepPlayerVisible(position, Width, Height)) Invalidate();
    }
    private Rectangle MarkerBounds(MapMarkerFrame frame)
    {
        if (frame.Position is null) return Rectangle.Empty;
        // Include displaced advice icons, their labels and leaders up to three rings away.
        var radius = (int)Math.Ceiling((StepNumbers.Count == 0 ? 4 : 8) * PoiIconSize);
        var point = Project(frame.Position); return new((int)point.X - radius, (int)point.Y - radius, radius * 2, radius * 2);
    }
    internal (Bitmap Image, string Label)? RegionPreview;
    // Keep the schematic available if this exact map acquires an independently sourced position.
    internal bool ShowingRegionPreview => RegionPreview != null && Player == null && Corpse == null
        && SearchPlace == null && RouteJoin == null && Hearthstone == null && RoomOutline == null
        && !DisplayedPoints.Any() && MapTargets.Count == 0 && !TravelNotes.Any(note => note.Position != null);
    private bool detailArt;
    private bool modelDetailsOnly => detailArt || ShowingRegionPreview;

    private void ClearPreview()
    {
        RegionPreview?.Image.Dispose();
        RegionPreview = null;
    }

    internal void SetArt(Bitmap? image, bool modelDetailsOnly = false, string? artworkName = null, MapBounds? artworkMapFrame = null)
    {
        ClearPreview();
        detailArt = modelDetailsOnly;
        View.ContainArtwork = modelDetailsOnly || artworkMapFrame is not null;
        View.ArtworkMapFrame = artworkMapFrame;
        View.Aspect = (RetailTargets || modelDetailsOnly) && image != null ? (double)image.Width / image.Height : 1.5;
        ClearHover();
        RoomOutline = null;
        Art?.Dispose(); Art = image; centeredPoiId=focusedPoiId=null; trackedPosition = null; View.Fit(); Invalidate();
        AccessibleName = artworkName ?? (modelDetailsOnly ? "Minimap details" : image is not null ? "World map"
            : Tag is int ? MapArtworkUnavailable : NoMapOpen);
    }
    internal void FocusPoi(MapPoi point)
    {
        if (modelDetailsOnly) return;
        centeredPoiId = focusedPoiId = point.Id; View.Center(new(point.X,point.Y)); Invalidate();
    }
    internal void ResetZoom() { View.Fit(); RevealPlayer(Player); RevealRoom(); Invalidate(); }
    internal void ClearCharacter()
    {
        ClearPreview();
        RoomOutline = null;
        hoverId = null; hoverMapId = null; dragging = null; centeredPoiId=focusedPoiId=null;
        tooltip.Hide(this); tooltip.SetToolTip(this, "");
        Approach = null; StopTargets.Clear(); StopButtons.Clear(); pressedStop = null;
        Points = []; TravelNotes = []; StepNumbers = []; Player = null; Corpse = null; Facing = null; RouteJoin = null; Hearthstone = null;
        AccessibleDescription = ControlsDescription;
        UpdatePlayer(null, null, null, smooth: false);
        Invalidate();
    }
    internal void CenterPlayer() { if (!modelDetailsOnly && Player is not null) View.Center(Player); Invalidate(); }
    internal bool RetailTargets;
    internal IReadOnlyDictionary<int,ZoneLevelRange>? RetailBaseLevels;
    private MapSelectionArea? SelectionArea(MapLink target) => RetailTargets ? null : MapSelectionArea.For(target);
    private PointF TargetAnchor(MapLink target) =>
        Project(SelectionArea(target)?.Anchor ?? target.Bounds!.Apply(new(.5, .5)));

    private GraphicsPath TargetShape(MapLink target)
    {
        var path = new GraphicsPath();
        if (SelectionArea(target) is { } area)
        {
            path.AddPolygon(area.Outline.Select(Project).ToArray());
            foreach (var island in area.Islands) path.AddPolygon(island.Select(Project).ToArray());
            return path;
        }
        var bounds = target.Bounds!;
        var first = Project(new(bounds.Left, bounds.Top));
        var last = Project(bounds.Apply(new(1, 1)));
        var rect = RectangleF.FromLTRB(first.X, first.Y, last.X, last.Y);
        if (target.Kind == "City")
        {
            var minimum = 32 * DeviceDpi / 96f;
            rect.Inflate(Math.Max(0, minimum - rect.Width) / 2, Math.Max(0, minimum - rect.Height) / 2);
            path.AddEllipse(rect);
        }
        else path.AddRectangle(rect);
        return path;
    }

    private Dictionary<int, RectangleF> TargetLabels()
    {
        Dictionary<int, RectangleF> labels = [];
        var scale = DeviceDpi / 96f;
        var radius = PoiIconSize / 2 + 2 + 6 * scale;
        var icons = MapTargets.Count == 0 ? [] : DisplayedPoints.Where(p => p.Geometry != "Path")
            .Select(p => Project(new(p.X, p.Y)))
            .Select(p => new RectangleF(p.X - radius, p.Y - radius, radius * 2, radius * 2)).ToArray();
        foreach (var target in MapTargets.Where(t => t.Bounds is { Valid: true }).OrderBy(t => t.Kind == "City" ? 0 : 1))
        {
            var anchor = TargetAnchor(target);
            var text = TextRenderer.MeasureText(target.Name + " ›", Font);
            var size = new SizeF(text.Width, text.Height);
            var candidates = from dy in new[] { 0, -1, 1, -2, 2, -3, 3, -4, 4 }
                             from dx in new[] { 0, -24, 24, -48, 48, -72, 72 }
                             orderby dy * dy * size.Height * size.Height + dx * dx * scale * scale
                             select new RectangleF(anchor.X - size.Width / 2 + dx * scale,
                                 anchor.Y - size.Height / 2 + dy * (size.Height + 2), size.Width, size.Height);
            var available = candidates.Where(candidate => candidate.Left >= 0 && candidate.Right <= Width
                && candidate.Top >= 0 && candidate.Bottom <= Height
                && !labels.Values.Any(used => RectangleF.Inflate(used, 2, 2).IntersectsWith(candidate)));
            var label = available.FirstOrDefault(candidate => !icons.Any(candidate.IntersectsWith));
            if (label.IsEmpty) label = available.FirstOrDefault();
            if (!label.IsEmpty) labels.Add(target.MapId, label);
        }
        return labels;
    }
    internal MapLink? HitTestMap(Point point)
    {
        if (modelDetailsOnly) return null;
        var labels = TargetLabels();
        var label = MapTargets.LastOrDefault(t => labels.TryGetValue(t.MapId, out var bounds) && bounds.Contains(point));
        if (label is not null) return label;
        return HitTestLand(point) ?? Neighbors?.Hit(point, ClientSize, View, DeviceDpi);
    }
    internal MapLink? HitTestLand(Point point)
    {
        if (modelDetailsOnly) return null;
        if (View.Unproject(point.X, point.Y, Width, Height) is not {} location) return null;
        if (RetailTargets && Neighbors?.ContinentLand(location) is {} owner &&
            MapTargets.Any(target=>target.MapId==owner.MapId)) return owner;
        foreach (var target in MapTargets.Where(t => t.Bounds is { Valid: true })
            .OrderByDescending(t => t.Kind == "City").ThenBy(t => t.Bounds!.Width * t.Bounds.Height))
        {
            using var shape = TargetShape(target);
            if (shape.IsVisible(point)) return target;
        }
        return null;
    }
    private PointF Project(MapPoint point)
    {
        var p = View.Project(point, Width, Height); return new((float)p.X, (float)p.Y);
    }
    private IEnumerable<MapPoi> DisplayedPoints => Points.Where(pin => pin.Valid && (Tag is not int mapId || pin.MapId == mapId));
    internal MapPoi? HitTest(Point point)
    {
        if (modelDetailsOnly) return null;
        var points = VisiblePoints();
        var obstacles = new MarkerObstacles(TargetLabels().Values, ProjectedPaths(points), DeviceDpi / 96f);
        var advice = SymbolPositions(points, obstacles);
        // Nearby docks/towers can overlap at region scale. Prefer the actual nearest
        // icon center; drawing order only breaks a tie at the same sourced position.
        var icon=points.AsEnumerable().Reverse().Where(pin=>pin.Geometry!="Path" && !pin.RouteDestination)
            .Select(pin=>(Pin:pin,Point:advice.TryGetValue(pin.Id,out var position)?position:IconPosition(pin,points,obstacles)))
            .Where(item=>Math.Abs(item.Point.X-point.X)<=PoiIconSize/2+2&&Math.Abs(item.Point.Y-point.Y)<=PoiIconSize/2+2)
            .OrderBy(item=>Math.Pow(item.Point.X-point.X,2)+Math.Pow(item.Point.Y-point.Y,2))
            .ThenByDescending(item=>item.Pin.AdviceAvailability.HasValue).FirstOrDefault();
        if(icon.Pin is not null)return icon.Pin;
        return points.AsEnumerable().Reverse().FirstOrDefault(pin =>
    {
        var pixel = Project(new(pin.X, pin.Y));
        if (pin.RouteDestination)
        {
            var destination = pin.Geometry == "Path" ? pin.ShapePoints![^1] : new(pin.X, pin.Y);
            var radius = 16 * DeviceDpi / 96f;
            if (DestinationIconPosition(destination, points, advice, obstacles) is { } end
                && Math.Abs(end.X - point.X) <= radius && Math.Abs(end.Y - point.Y) <= radius) return true;
            if (pin.Geometry == "Point") return false;
        }
        // The visible symbol always wins. The source end of a displaced service leader
        // is also selectable, without giving the whole empty gap a hidden hit target.
        var tolerance = advice.ContainsKey(pin.Id) ? 4 * DeviceDpi / 96f : PoiIconSize / 2 + 2;
        if (!pin.AdviceAvailability.HasValue && pin.Geometry != "Path"
            && Math.Abs(pixel.X - point.X) <= tolerance && Math.Abs(pixel.Y - point.Y) <= tolerance) return true;
        if (pin.Geometry == "Area")
        {
            if (pin.ShapePoints?.Count >= 3) { using var area = Shape(pin); return area.IsVisible(point); }
            var bounds = AreaBounds(pin); var dx = (point.X - (bounds.X + bounds.Width / 2)) / (bounds.Width / 2);
            var dy = (point.Y - (bounds.Y + bounds.Height / 2)) / (bounds.Height / 2); return dx * dx + dy * dy <= 1;
        }
        if (pin.Geometry == "Path" && pin.ShapePoints?.Count >= 2)
        {
            using var route = Shape(pin); using var width = new Pen(Color.White, 12); return route.IsOutlineVisible(point, width);
        }
        return false;
        });
    }
    private GraphicsPath Shape(MapPoi pin)=>Shape(pin,Project);
    internal static GraphicsPath Shape(MapPoi pin,Func<MapPoint,PointF> project)
    {
        var shape = new GraphicsPath(); var vertices = pin.ShapePoints!.Select(project).ToArray();
        if (pin.Geometry == "Area") shape.AddPolygon(vertices); else shape.AddLines(vertices); return shape;
    }
    private RectangleF AreaBounds(MapPoi pin)
    {
        var radius = Place.AreaRadius(pin); // Schematic search halo when no source boundary exists.
        var first = Project(new(pin.X - radius, pin.Y - radius)); var last = Project(new(pin.X + radius, pin.Y + radius));
        return new(first.X, first.Y, last.X - first.X, last.Y - first.Y);
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e); var g = e.Graphics;
        StopButtons.Clear();
        g.SmoothingMode = SmoothingMode.AntiAlias; g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        if (Art is null) DrawPlaceholder(g);
        var r = View.Rectangle(Width, Height);
        var rect = new RectangleF((float)r.X, (float)r.Y, (float)r.Width, (float)r.Height);
        if (ShowingRegionPreview && RegionPreview is {} preview)
        {
            g.DrawImage(preview.Image, rect);
            return;
        }
        if (Art is not null) g.DrawImage(Art, rect);
        // Model crops have independent local frames. No geographic overlay shares their coordinates.
        if (modelDetailsOnly)
        {
            roomBounds = Rectangle.Empty;
            return;
        }
        var mapFrame = View.MapRectangle(Width, Height);
        var mapRect = new RectangleF((float)mapFrame.X, (float)mapFrame.Y, (float)mapFrame.Width, (float)mapFrame.Height);
        DrawRoads(g, mapRect);
        roomBounds = Art is not null && FollowPlayer && Player is null && RoomOutline is { } room
            ? Rectangle.Intersect(ClientRectangle, DrawRoom(g, mapRect, room, DeviceDpi / 96f, animationClock.Elapsed))
            : Rectangle.Empty;
        if (!roomBounds.IsEmpty && Visible && IsHandleCreated && FindForm()?.WindowState != FormWindowState.Minimized)
            animationTimer.Start();
        var targetLabels = TargetLabels();
        foreach (var target in MapTargets)
        {
            if (target.MapId == hoverMapId && target.Bounds is { Valid: true })
            {
                using var shape = TargetShape(target);
                var saved = g.Save(); g.SetClip(rect, CombineMode.Intersect);
                using var wash = new SolidBrush(Color.FromArgb(35, Color.Gold));
                using var edge = new Pen(Color.FromArgb(160, Color.Gold), 2);
                g.FillPath(wash, shape);
                g.DrawPath(edge, shape);
                g.Restore(saved);
            }
            if (targetLabels.TryGetValue(target.MapId, out var bounds))
                DrawTargetArrow(g, bounds, TargetAnchor(target), DeviceDpi / 96f);
        }
        // Keep all labels above the arrows in crowded regions.
        foreach (var target in MapTargets)
        {
            if (!targetLabels.TryGetValue(target.MapId, out var label)) continue;
            TextRenderer.DrawText(g, target.Name + " ›", Font, Rectangle.Round(label),
                target.MapId == hoverMapId ? Color.White : Color.FromArgb(255, 226, 151), Color.FromArgb(54, 41, 25),
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        }
        var marker = animation.Read(animationClock.Elapsed);
        lastFrame = marker;
        var points = VisiblePoints();
        var obstacles = new MarkerObstacles(targetLabels.Values, ProjectedPaths(points), DeviceDpi / 96f);
        var advice = SymbolPositions(points, obstacles);
        var trail = new RouteTrail(routePhase, ClientRectangle);
        var laterTrail = new RouteTrail(routePhase, ClientRectangle, later: true);
        // Current red dots stay on top where an outward and a return walk share the same street.
        var symbols = points.OrderBy(pin => pin.LaterVisit ? -1 : pin.Geometry == "Path" || pin.RouteDestination ? 0 : pin.AdviceAvailability.HasValue ? 2 : 1)
            .Select(pin => (Pin: pin, Point: advice.TryGetValue(pin.Id, out var icon) ? icon : IconPosition(pin, points, obstacles)))
            .ToArray();
        DrawApproach(g, rect, points);
        // Draw paths below the arrows so an animated dot cannot cover an arrowhead.
        var routeLayer = g.Save();
        g.SetClip(rect, CombineMode.Intersect);
        foreach (var (pin, _) in symbols)
        {
            if (pin.Geometry == "Path" && pin.ShapePoints?.Count >= 2)
            {
                DrawRouteDots(g, pin.ShapePoints.Select(Project).ToArray(), DeviceDpi / 96f,
                    pin.LaterVisit ? laterTrail : pin.Category == "Route" ? trail : null);
                if (pin.RouteDestination) DrawDestination(g, pin.ShapePoints[^1], points, advice, obstacles);
            }
            else if (pin.Category == "Route" && pin.RouteDestination && pin.Geometry == "Point")
                DrawDestination(g, new(pin.X, pin.Y), points, advice, obstacles);
        }
        g.Restore(routeLayer);
        // A leader from a later contact must not paint over another contact's icon or step number.
        {
            using var background = new Pen(Color.FromArgb(200, 45, 28, 12), 2 * DeviceDpi / 96f);
            using var fine = new Pen(Color.FromArgb(225, 255, 222, 143), DeviceDpi / 96f);
            foreach (var (pin, point) in symbols)
            {
                var anchor = Project(new(pin.X, pin.Y));
                if (anchor == point) continue;
                if (pin.AdviceAvailability.HasValue || pin.Category == "Flight") DrawPinArrow(g, point, anchor);
                else { g.DrawLine(background, anchor, point); g.DrawLine(fine, anchor, point); }
            }
        }
        foreach (var (pin, point) in symbols)
        {
            if (pin.Geometry == "Path" || pin.Category == "Route" && pin.RouteDestination && pin.Geometry == "Point") continue;
            var quest = pin.Category == "Quest" ? Quest?.Invoke(pin) : null;
            var color = pin.Category == "Quest" ? QuestColor(quest?.Difficulty ?? QuestDifficulty.Band.Unknown)
                : pin.Category is "Mining" or "Herbalism"
                ? Gathering?.Invoke(pin) == MapRelevance.GatheringState.NoSkillUps ? Color.Yellow : Color.DarkOrange
                : PinColor(pin.Category);
            if (pin.Geometry == "Area")
            {
                using var wash = new SolidBrush(Color.FromArgb(55, color));
                using var edge = new Pen(Color.FromArgb(210, color), 2) { DashStyle = DashStyle.Dash };
                if (pin.ShapePoints?.Count >= 3) { using var area = Shape(pin); g.FillPath(wash, area); g.DrawPath(edge, area); }
                else { var bounds = AreaBounds(pin); g.FillEllipse(wash, bounds); g.DrawEllipse(edge, bounds); }
            }
            DrawPoiIcon(g, MapPoiIcons.SymbolFor(pin, quest), point, color);
            var ringRadius = PoiIconSize / 2 + 2;
            if (pin.MapId >= 1_000_000_000 && pin.Category == "Quest" && pin.QuestId > 0)
            {
                var scale = DeviceDpi / 96f;
                using var shadow = new Pen(Color.FromArgb(210, 30, 21, 12), 5 * scale);
                using var highlight = new Pen(Color.Gold, 2 * scale);
                var ring = new RectangleF(point.X - ringRadius, point.Y - ringRadius, ringRadius * 2, ringRadius * 2);
                g.DrawEllipse(shadow, ring);
                g.DrawEllipse(highlight, ring);
            }
            if(pin.Id==focusedPoiId)
            {
                using var selected=new Pen(Color.Gold,2.5f);
                g.DrawEllipse(selected,point.X-ringRadius-2,point.Y-ringRadius-2,ringRadius*2+4,ringRadius*2+4);
            }
            if (pin.Personal) { using var white = new Pen(Color.White, 1); g.DrawEllipse(white,
                point.X - ringRadius, point.Y - ringRadius, ringRadius * 2, ringRadius * 2); }
            if (StepNumbers.TryGetValue(pin.Id,out var number))
            {
                using var ring=new Pen(Color.White,number==1?3:1);
                if (pin.AdviceAvailability is { } availability && availability != AdviceLocationAvailability.Current)
                    ring.DashStyle = DashStyle.Dash;
                g.DrawEllipse(ring,point.X-ringRadius,point.Y-ringRadius,ringRadius*2,ringRadius*2);
                TextRenderer.DrawText(g,number.ToString(),Font,new Point((int)(point.X+ringRadius),(int)(point.Y-ringRadius-8)),Color.White,Color.FromArgb(40,30,15));
            }
        }
        routeBounds = trail.Bounds.IsEmpty ? laterTrail.Bounds : laterTrail.Bounds.IsEmpty
            ? trail.Bounds : Rectangle.Union(trail.Bounds, laterTrail.Bounds);
        routeTimer.Enabled = !routeBounds.IsEmpty && Visible && IsHandleCreated
            && FindForm()?.WindowState != FormWindowState.Minimized;
        // Label instance objectives without covering a quest icon or repeating a co-located boss.
        var objectives = points.Where(p => p.MapId >= 1_000_000_000 && p.Category == "Quest" && p.QuestId > 0).ToList();
        var occupied = objectives.Select(p =>
        {
            var center = Project(new(p.X, p.Y));
            var radius = PoiIconSize / 2 + 5;
            return Rectangle.Ceiling(new RectangleF(center.X - radius, center.Y - radius, radius * 2, radius * 2));
        }).ToList();
        var bosses = points.Where(p => p.Category == "Boss").ToList();
        foreach (var target in bosses.Concat(objectives.Where(p => !bosses.Any(b => b.X == p.X && b.Y == p.Y))))
        {
            var point = Project(new(target.X, target.Y));
            var size = TextRenderer.MeasureText(target.Name, Font);
            size.Width = Math.Min(size.Width, Math.Min((int)rect.Width, 240 * DeviceDpi / 96));
            var offset = (int)Math.Ceiling(PoiIconSize / 2f) + 7;
            var candidates = new[] { new Point((int)point.X + offset, (int)point.Y - size.Height / 2),
                new Point((int)point.X - size.Width / 2, (int)point.Y + offset),
                new Point((int)point.X - size.Width / 2, (int)point.Y - size.Height - offset),
                new Point((int)point.X - size.Width - offset, (int)point.Y - size.Height / 2) };
            var label = candidates.Select(p => new Rectangle(
                (int)Math.Clamp(p.X, rect.Left, Math.Max(rect.Left, rect.Right - size.Width)),
                (int)Math.Clamp(p.Y, rect.Top, Math.Max(rect.Top, rect.Bottom - size.Height)), size.Width, size.Height))
                .FirstOrDefault(candidate => !occupied.Any(used => used.IntersectsWith(candidate)));
            if (label.IsEmpty) continue;
            occupied.Add(label);
            TextRenderer.DrawText(g, target.Name, Font, label, target.Category == "Quest" ? Color.Gold : Color.PaleGoldenrod, Color.FromArgb(54, 41, 25),
                TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
        }
        // Animation is confined to drawing; Player/Facing retain the latest actual observation.
        if(RouteJoin is { } join && !points.Any(pin => pin.Geometry != "Path" && !pin.RouteDestination
            && IconsOverlap(Project(join), Project(new(pin.X, pin.Y)), PoiIconSize)))
        {
            var saved=g.Save();g.SetClip(rect,CombineMode.Intersect);
            DrawRouteStart(g,Project(join),DeviceDpi/96f);g.Restore(saved);
        }
        if (Hearthstone is { } hearth)
        {
            var saved = g.Save(); g.SetClip(rect, CombineMode.Intersect);
            var scale = DeviceDpi / 96f; var start = Project(hearth.Position);
            var icon = HearthstoneIconPosition(start, rect, scale);
            DrawRouteDots(g, [start, icon], scale);
            MapPoiIcons.Draw(g, MapPoiSymbol.Hearthstone, icon, 42 * scale, Color.LightSkyBlue);
            var label = TextRenderer.MeasureText(hearth.Label, Font);
            var left = (int)Math.Clamp(icon.X - label.Width / 2f, rect.Left + 4, Math.Max(rect.Left + 4, rect.Right - label.Width - 4));
            TextRenderer.DrawText(g, hearth.Label, Font, new Point(left, (int)(icon.Y + 25 * scale)),
                Color.White, Color.FromArgb(40, 30, 15));
            g.Restore(saved);
        }
        // Keep the player visible even when standing directly on a transport endpoint.
        var travelLabels = LayoutTravelNotes(advice);
        DrawTravelNotes(g, travelLabels);
        DrawSearch(g);
        DrawStopButtons(g, symbols, travelLabels);
        if (marker.Position?.Valid == true)
        {
            var point = Project(marker.Position);
            var color = Stale ? Color.FromArgb(255, 190, 70) : Color.FromArgb(70, 220, 255);
            using var halo = new SolidBrush(Color.FromArgb(70, color)); g.FillEllipse(halo, point.X - 19, point.Y - 19, 38, 38);
            using var fill = new SolidBrush(color); using var pen = new Pen(Color.Black, 2);
            if (marker.Facing is { } facing)
            {
                var forward = PlayerMapSnapshot.Direction(facing);
                var fx = (float)forward.X; var fy = (float)forward.Y;
                PointF P(float along, float side) => new(point.X + fx * along - fy * side, point.Y + fy * along + fx * side);
                PointF[] arrow = [P(18, 0), P(-11, -10), P(-5, 0), P(-11, 10)];
                g.FillPolygon(fill, arrow); g.DrawPolygon(pen, arrow);
            }
            else { g.FillEllipse(fill, point.X - 8, point.Y - 8, 16, 16); g.DrawEllipse(pen, point.X - 8, point.Y - 8, 16, 16); }
        }
        if (Corpse is { Valid: true } body)
        {
            var anchor = Project(body);
            var saved = g.Save();
            g.TranslateTransform(anchor.X, anchor.Y);
            g.ScaleTransform(DeviceDpi / 96f, DeviceDpi / 96f);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            // Keep the foot of the pin on the body, above a coincident player arrow.
            PointF[] lid = [new(-6,-38),new(6,-38),new(11,-29),new(6,-9),new(-6,-9),new(-11,-29)];
            using var outline = new Pen(Color.Black, 5) { LineJoin = LineJoin.Round };
            using var trim = new Pen(Color.Goldenrod, 2);
            using var cross = new Pen(Color.Ivory, 3);
            g.DrawPolygon(outline, lid);
            g.FillPolygon(Brushes.SaddleBrown, lid);
            g.DrawPolygon(trim, lid);
            g.DrawLine(cross, 0,-32,0,-16);
            g.DrawLine(cross, -5,-27,5,-27);
            g.FillPolygon(Brushes.Gold, new PointF[] {new(-4,-7),new(4,-7),new(0,0)});
            g.Restore(saved);
        }
    }
    internal static PointF HearthstoneIconPosition(PointF start, RectangleF map, float scale)
    {
        var offset = Math.Min(200 * scale, Math.Max(0, map.Width - 56 * scale));
        var x = start.X + offset <= map.Right - 28 * scale ? start.X + offset : start.X - offset;
        return new(Math.Clamp(x, map.Left + 28 * scale, Math.Max(map.Left + 28 * scale, map.Right - 28 * scale)),
            Math.Clamp(start.Y - 35 * scale, map.Top + 28 * scale, Math.Max(map.Top + 28 * scale, map.Bottom - 60 * scale)));
    }
    internal static Color PinColor(string category) => category switch
    {
        "Quest" => Color.Gold, "Mining" => Color.Silver, "Herbalism" => Color.LimeGreen,
        "Flight" => Color.DeepSkyBlue, "Dungeon" or "Portal" => Color.MediumOrchid, "Trainer" => Color.Coral,
        "Vendor" => Color.Orange, "Inn" => Color.LightGreen, "Enemy" or "Boss" => Color.IndianRed,
        "Mailbox" => Color.SkyBlue, "Boat" => Color.DeepSkyBlue, "Zeppelin" => Color.SandyBrown, "Tram" => Color.Gold,
        "Custom" => Color.White, _ => Color.Tan
    };
    internal static Color QuestColor(QuestDifficulty.Band band) => band switch
    { QuestDifficulty.Band.Easy => Color.LightGreen, QuestDifficulty.Band.Suitable => Color.Gold,
        QuestDifficulty.Band.Challenging => Color.DarkOrange, QuestDifficulty.Band.TooHardSolo => Color.Red, _ => Color.SlateGray };
    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e); Focus();
        if (e.Button == MouseButtons.Left)
        {
            pressedStop = HitStopButton(e.Location);
            dragging = mouseDown = e.Location;
            Capture = true;
        }
    }
    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (dragging is { } previous)
        {
            ClearHover();
            if (Math.Abs(e.X - mouseDown.X) + Math.Abs(e.Y - mouseDown.Y) >= 5) pressedStop = null;
            View.Pan(e.X - previous.X, e.Y - previous.Y, Width, Height); dragging = e.Location; Invalidate(); return;
        }
        if (modelDetailsOnly) { Cursor = Cursors.Arrow; return; }
        CoordinateHovered?.Invoke(View.Unproject(e.X, e.Y, Width, Height));
        if (HitStopButton(e.Location) is { } stop)
        {
            if (hoverId != "find:" + stop.Id)
            {
                hoverId = "find:" + stop.Id; hoverMapId = null; Invalidate();
                tooltip.SetToolTip(this, $"Ask AI in Chat for directions to {stop.Name} (step {stop.Step}).");
            }
            Cursor = Cursors.Hand;
            return;
        }
        if (HitTestTravel(e.Location) is { } travel)
        {
            if (hoverId != "travel:" + travel.Note.Key)
            {
                hoverId = "travel:" + travel.Note.Key; hoverMapId = null; Invalidate();
                tooltip.SetToolTip(this, travel.Note.OpenMapId is not null ? travel.Note.ReturnToDeparture ? "Open the departure map" : "Open the arrival map" : "");
            }
            Cursor = travel.Note.OpenMapId is not null ? Cursors.Hand : Cursors.Arrow;
            return;
        }
        var pin = HitTest(e.Location);
        var target = pin is null or { Geometry: "Path" } ? HitTestMap(e.Location) : null;
        if (pin?.Id != hoverId || target?.MapId != hoverMapId)
        {
            hoverId = pin?.Id; hoverMapId = target?.MapId; Invalidate();
            tooltip.SetToolTip(this, target is not null ? MapSelectionArea.Tooltip(target,RetailTargets,RetailBaseLevels)
                : pin is null ? "" : PoiTooltip?.Invoke(pin) ?? MapPoiTooltip.Format(pin, null));
        }
        Cursor = pin is null && target is null ? Cursors.Cross : Cursors.Hand;
    }
    internal void RefreshPoiTooltip()
    {
        if (hoverMapId != null || hoverId is null || hoverId.StartsWith("travel:", StringComparison.Ordinal) || hoverId.StartsWith("find:", StringComparison.Ordinal)) return;
        var pin = Points.FirstOrDefault(point => point.Id == hoverId);
        var text = pin is null ? "" : PoiTooltip?.Invoke(pin) ?? MapPoiTooltip.Format(pin, null);
        if (tooltip.GetToolTip(this) != text) tooltip.SetToolTip(this, text);
    }
    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button == MouseButtons.Right) { ParentMapRequested?.Invoke(); return; }
        if (e.Button != MouseButtons.Left) return;
        var pressed = pressedStop;
        pressedStop = null;
        dragging = null; Capture = false;
        if (modelDetailsOnly) return;
        if (Math.Abs(e.X - mouseDown.X) + Math.Abs(e.Y - mouseDown.Y) >= 5) return;
        if (roads != null && ModifierKeys.HasFlag(Keys.Shift) && View.Unproject(e.X,e.Y,Width,Height) is { } roadPoint)
        {
            SelectRoad(roadPoint);
            return;
        }
        if (HitTestTravel(e.Location) is { } travel)
        {
            if (travel.Note.OpenMapId is { } targetMap) MapSelected?.Invoke(targetMap);
            return;
        }
        if (pressed is not null)
        {
            if (pressed == HitStopButton(e.Location)) StopHelpRequested?.Invoke(pressed);
            return;
        }
        var pin = HitTest(e.Location);
        if (pin is { Geometry: not "Path" }) { focusedPoiId=pin.Id; Invalidate(); PoiSelected?.Invoke(pin); }
        else if (HitTestMap(e.Location) is { } target) MapSelected?.Invoke(target.MapId);
        else if (pin is not null) PoiSelected?.Invoke(pin);
    }
    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e); ClearHover(); CoordinateHovered?.Invoke(null); Invalidate();
    }
    private void ClearHover()
    {
        if (hoverId is null && hoverMapId is null) return;
        hoverId = null; hoverMapId = null;
        tooltip.SetToolTip(this, ""); Cursor = Cursors.Cross;
    }
    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e); ClearHover(); View.ZoomAt(e.Delta > 0 ? 1.2 : 1 / 1.2, e.X, e.Y, Width, Height); Invalidate();
    }
    protected override void OnDpiChangedAfterParent(EventArgs e)
    {
        base.OnDpiChangedAfterParent(e);
        foreach (var bitmap in iconImages.Values) bitmap.Dispose();
        iconImages.Clear(); Invalidate();
    }
    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            ClearRoadLayer();
            ClearPreview(); routeTimer.Dispose(); animationTimer.Dispose(); Art?.Dispose(); tooltip.Dispose();
            foreach (var bitmap in iconImages.Values) bitmap.Dispose();
            iconImages.Clear();
        }
        base.Dispose(disposing);
    }
}
