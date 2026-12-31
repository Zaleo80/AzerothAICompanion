using System.Drawing.Drawing2D;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Bridge;

internal sealed record MapTravelLabel(MapTravelNote Note,Rectangle Bounds,PointF? Anchor,string Text,bool UsesPoi=false);

internal sealed partial class MapCanvas
{
    internal List<MapTravelNote> TravelNotes = [];
    internal IReadOnlyList<MapTravelLabel> TravelLabels => LayoutTravelNotes();
    private List<MapTravelLabel> LayoutTravelNotes(Dictionary<string, PointF>? positions = null)
    {
        var result=new List<MapTravelLabel>();
        var approach = VisibleApproach(DisplayedPoints);
        if ((TravelNotes.Count == 0 && approach == null) || Width < 60 || Height < 60) return result;
        var scale=DeviceDpi/96f;
        var map=View.Rectangle(Width,Height);
        var viewport=Rectangle.Intersect(ClientRectangle,Rectangle.Round(new RectangleF((float)map.X,(float)map.Y,(float)map.Width,(float)map.Height)));
        if(viewport.Width<60||viewport.Height<60)viewport=ClientRectangle;
        viewport.Inflate(-(int)(8*scale),-(int)(8*scale));
        var maxWidth=Math.Max(30,Math.Min((int)(360*scale),viewport.Width));
        var padding=(int)(7*scale);var arrowWidth=(int)(10*scale);
        using var font=new Font("Segoe UI",9.5f,FontStyle.Bold);
        var player=Player is {} position?Project(position):(PointF?)null;
        // Use the same projected geometry as the dotted route, including segments whose
        // vertices are outside the label. A route's bounding box hides too much free space.
        var routes=ProjectedPaths(DisplayedPoints);
        positions ??= SymbolPositions(VisiblePoints());
        var markers=TravelNotes.Where(note=>note.Position is not null).Select(note=>Project(note.Position!)).ToList();
        markers.AddRange(DisplayedPoints.Where(pin=>pin.RouteDestination).Select(pin=>Project(pin.ShapePoints is {Count:>0}
            ?pin.ShapePoints[^1]:new(pin.X,pin.Y))));
        markers.AddRange(positions.Values);
        if(RouteJoin is {} join)markers.Add(Project(join));
        var notes = TravelNotes.AsEnumerable();
        if (approach is { Floor: false })
            notes = notes.Append(new MapTravelNote("approach:" + approach.Id,
                (approach.Later ? "Later · " : "") + "Path ends here · check final access",
                approach.Tail[0], "Approach"));
        foreach(var note in notes)
        {
            var fixedPoi=note.Position is not null&&note.PoiId is {} poiId?DisplayedPoints.FirstOrDefault(pin=>pin.Id==poiId&&pin.Geometry!="Path"):null;
            // Off-map departures keep their clickable caption without inventing a stop at the player.
            PointF? anchor=fixedPoi is {} pin?positions.GetValueOrDefault(pin.Id, Project(new(pin.X,pin.Y))):note.Position is {} point?Project(point):null;
            var text=note.Text;
            var arrow=note.OpenMapId is not null?arrowWidth:0;
            var measured=TextRenderer.MeasureText(text,font,new Size(Math.Max(20,maxWidth-padding*2-arrow),int.MaxValue),
                TextFormatFlags.WordBreak|TextFormatFlags.NoPrefix|TextFormatFlags.NoPadding);
            var size=new Size(Math.Min(maxWidth,measured.Width+padding*2+arrow),measured.Height+padding*2);
            var origin=anchor??new PointF(viewport.Left,viewport.Top);
            var gaps = positions.Count > 8 ? new[]{24, 56, 88, 120, 152, 184, 216} : new[]{24, 56};
            var offsets=from step in gaps
                let gap=step*scale
                from y in new[]{-size.Height-gap,-size.Height/2f,gap}
                from x in new[]{-size.Width-gap,-size.Width/2f,gap}
                where x!=-size.Width/2f||y!=-size.Height/2f
                select new PointF(x,y);
            var candidates=offsets.Select(offset=>new Rectangle((int)(origin.X+offset.X),(int)(origin.Y+offset.Y),size.Width,size.Height))
                .Concat(new[]{new Rectangle(viewport.Left,viewport.Top,size.Width,size.Height),
                    new Rectangle(viewport.Right-size.Width,viewport.Bottom-size.Height,size.Width,size.Height),
                    new Rectangle(viewport.Left,viewport.Bottom-size.Height,size.Width,size.Height),
                    new Rectangle(viewport.Right-size.Width,viewport.Top,size.Width,size.Height)})
                .Select(bounds=>new Rectangle(Math.Clamp(bounds.X,viewport.Left,Math.Max(viewport.Left,viewport.Right-size.Width)),
                    Math.Clamp(bounds.Y,viewport.Top,Math.Max(viewport.Top,viewport.Bottom-size.Height)),size.Width,size.Height)).Distinct();
            (double Obstruction,double Route,double Distance) Score(Rectangle bounds)
            {
                var overlap=result.Sum(label=>Area(Rectangle.Intersect(Rectangle.Inflate(label.Bounds,(int)(5*scale),(int)(5*scale)),bounds)))*10;
                double MarkerOverlap(PointF point,float radius)=>Area(RectangleF.Intersect(bounds,
                    new(point.X-radius,point.Y-radius,radius*2,radius*2)));
                if(player is {} p)overlap+=MarkerOverlap(p,24*scale);
                foreach(var marker in markers)overlap+=MarkerOverlap(marker,20*scale);
                if(anchor is {} a)overlap+=MarkerOverlap(a,20*scale);
                var clearance=RectangleF.Inflate(bounds,8*scale,8*scale);
                var covered=0d;
                foreach(var route in routes)
                    for(var index=1;index<route.Length;index++)covered+=CoveredRouteLength(clearance,route[index-1],route[index]);
                var center=new PointF(bounds.X+bounds.Width/2f,bounds.Y+bounds.Height/2f);
                // Prefer a clear route over proximity; if space is crowded, obscure the least path.
                return (overlap,covered,Math.Pow(center.X-origin.X,2)+Math.Pow(center.Y-origin.Y,2));
            }
            var placed=candidates.OrderBy(Score).First();
            result.Add(new(note,placed,anchor,text,fixedPoi is not null));
        }
        return result;
    }
    private List<PointF[]> ProjectedPaths(IEnumerable<MapPoi> points)
    {
        var routes = points.Where(pin => pin.Geometry == "Path" && pin.ShapePoints?.Count >= 2)
            .Select(pin => pin.ShapePoints!.Select(Project).ToArray()).ToList();
        if (Hearthstone is {} hearth)
        {
            var map = View.Rectangle(Width, Height);
            var start = Project(hearth.Position);
            routes.Add([start, HearthstoneIconPosition(start,
                new((float)map.X, (float)map.Y, (float)map.Width, (float)map.Height), DeviceDpi / 96f)]);
        }
        return routes;
    }
    private static double Area(RectangleF bounds)=>Math.Max(0,bounds.Width)*(double)Math.Max(0,bounds.Height);
    private static double CoveredRouteLength(RectangleF bounds,PointF start,PointF end)
    {
        // Clip the line to the padded caption using its parameter interval, not sampled dots.
        var dx=(double)end.X-start.X;var dy=(double)end.Y-start.Y;
        var first=0d;var last=1d;
        bool Clip(double direction,double distance)
        {
            if(direction==0)return distance>=0;
            var at=distance/direction;
            if(direction<0){if(at>last)return false;first=Math.Max(first,at);}
            else{if(at<first)return false;last=Math.Min(last,at);}
            return true;
        }
        return Clip(-dx,start.X-bounds.Left)&&Clip(dx,bounds.Right-start.X)
            &&Clip(-dy,start.Y-bounds.Top)&&Clip(dy,bounds.Bottom-start.Y)
            ?Math.Sqrt(dx*dx+dy*dy)*(last-first):0;
    }
    private static MapPoiSymbol TravelSymbol(string mode)=>mode switch
    {
        "Flight" or "PersonalFlight"=>MapPoiSymbol.Gryphon,"Boat"=>MapPoiSymbol.Boat,"Zeppelin"=>MapPoiSymbol.Zeppelin,
        "Tram"=>MapPoiSymbol.Tram,"Portal"=>MapPoiSymbol.Portal,"Hearthstone"=>MapPoiSymbol.Hearthstone,_=>MapPoiSymbol.Objective
    };
    private void DrawTravelNotes(Graphics graphics, List<MapTravelLabel> labels)
    {
        var scale=DeviceDpi/96f;
        using var font=new Font("Segoe UI",9.5f,FontStyle.Bold);
        foreach(var label in labels)
        {
            var color=label.Note.Mode=="Approach"?Color.Gold:label.Note.Arrival?Color.FromArgb(110,225,190):Color.FromArgb(105,210,255);
            if(label.Anchor is {} anchor)
            {
                var join=new PointF(Math.Clamp(anchor.X,label.Bounds.Left,label.Bounds.Right),Math.Clamp(anchor.Y,label.Bounds.Top,label.Bounds.Bottom));
                using var shadow=new Pen(Color.FromArgb(220,15,20,25),4*scale);
                using var leader=new Pen(color,2*scale){EndCap=LineCap.Round};
                var start = anchor;
                if (label.Note.Mode == "Approach" || label.UsesPoi || label.Note.Mode == "Walk")
                {
                    var dx = join.X - anchor.X;
                    var dy = join.Y - anchor.Y;
                    var length = MathF.Sqrt(dx * dx + dy * dy);
                    if (length > 0) start = new(anchor.X + dx * Math.Min(1, 21 * scale / length),
                        anchor.Y + dy * Math.Min(1, 21 * scale / length));
                }
                graphics.DrawLine(shadow,start,join);graphics.DrawLine(leader,start,join);
                if(label.Note.Mode != "Approach" && ClientRectangle.Contains(Point.Round(anchor)))
                {
                    using var ring=new Pen(color,2*scale);
                    graphics.DrawEllipse(ring,anchor.X-18*scale,anchor.Y-18*scale,36*scale,36*scale);
                    if(!label.UsesPoi)DrawPoiIcon(graphics,TravelSymbol(label.Note.Mode),anchor,color);
                }
            }
            using var background=new SolidBrush(Color.FromArgb(238,25,30,34));
            using var border=new Pen(color,1.5f*scale);
            graphics.FillRectangle(background,label.Bounds);graphics.DrawRectangle(border,label.Bounds);
            var bounds=Rectangle.FromLTRB(label.Bounds.Left+(int)(7*scale),label.Bounds.Top+(int)(7*scale),
                label.Bounds.Right-(int)((label.Note.OpenMapId is not null?17:7)*scale),label.Bounds.Bottom-(int)(7*scale));
            TextRenderer.DrawText(graphics,label.Text,font,bounds,Color.FromArgb(245,233,202),
                TextFormatFlags.WordBreak|TextFormatFlags.NoPrefix|TextFormatFlags.NoPadding);
            if(label.Note.OpenMapId is not null)
                TextRenderer.DrawText(graphics,"›",font,new Point(label.Bounds.Right-(int)(12*scale),label.Bounds.Top+(int)(7*scale)),color,TextFormatFlags.NoPadding);
        }
    }
    internal MapTravelLabel? HitTestTravel(Point point)=>LayoutTravelNotes().LastOrDefault(label=>label.Bounds.Contains(point));
}
