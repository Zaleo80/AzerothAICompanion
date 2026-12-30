using System.Drawing;
using System.Reflection;
using System.Windows.Forms;
using AzerothAICompanion.Bridge;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

[Collection("Desktop lifecycle")]
public sealed class MapTravelCalloutTests
{
    [Fact]
    public void UnassignedRetailFramesOnlyShowRegionalArtworkWithoutPositions()
    {
        RunSta(() =>
        {
            var directory = Directory.CreateTempSubdirectory("region-views-");
            try
            {
                var state = RetailTests.State();
                var atlas = RetailAtlas.For(state);
                using var form = new MapForm(() => [state], directory.FullName, state.CharacterId)
                    { Opacity = 0, ShowInTaskbar = false };
                var show = typeof(MapForm).GetMethod("ShowMap", BindingFlags.Instance | BindingFlags.NonPublic)!;
                var canvas = form.Canvas;
                form.Show();
                foreach (var (id, source) in new[] { (997, 18), (1158, 14), (2252, 2057) })
                {
                    var map = atlas.Maps.Single(m => m.Id == id);
                    Assert.Equal(source, atlas.RegionalPreview(id));
                    Assert.Null(atlas.RegionalPreview(source));
                    Assert.Null(atlas.Hierarchy.Find(id)?.Bounds);
                    Assert.Null(RetailMapImage.RegionalPreview(RetailTests.State(false), map));
                    var wrong = RetailTests.State();
                    wrong.Sections["client"].Data!["build"] = "71585";
                    Assert.Null(RetailMapImage.RegionalPreview(wrong, map));
                    show.Invoke(form, [id]);
                    Assert.Equal(id, canvas.Tag);
                    Assert.True(canvas.ShowingRegionPreview, $"Missing preview for {id}");
                    Assert.Contains($"Map {source}", canvas.AccessibleName);
                    using var frame = new Bitmap(canvas.Width, canvas.Height);
                    canvas.DrawToBitmap(frame, canvas.ClientRectangle);
                    Assert.True((from x in Enumerable.Range(1, 15) from y in Enumerable.Range(1, 15)
                        select frame.GetPixel(x * frame.Width / 16, y * frame.Height / 16).ToArgb()).Distinct().Count() > 16);
                    canvas.UpdatePlayer(new(.55, .4), 0, id, false);
                    Assert.False(canvas.ShowingRegionPreview);
                    canvas.UpdatePlayer(null, null, id, false);
                    canvas.Points = [new("objective", id, "Objective", "Quest", .4, .4, "Fixture")];
                    Assert.False(canvas.ShowingRegionPreview);
                    show.Invoke(form, [source]);
                    Assert.Null(canvas.RegionPreview);
                }
                using var missing = new GameFilesTests.IsolatedCache(keepBaseline: true);
                Assert.Null(RetailMapImage.RegionalPreview(state, atlas.Maps.Single(m => m.Id == 997)));
            }
            finally { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); directory.Delete(true); }
        });
    }

    [Theory]
    [InlineData(1453)]
    [InlineData(84)]
    public void CityServicesKeepSeparateHitTargetsAroundThePlayerAndAdvice(int map)
    {
        RunSta(() =>
        {
            var stop = new MapPoi("stop", map, "Door", "Quest", .5, .5, "Fixture")
                { AdviceAvailability = AdviceLocationAvailability.Current };
            var services = Enumerable.Range(1, 10).Select(i =>
                new MapPoi("service-" + i, map, "Portal " + i, "Landmark", .5, .5, "Fixture")).ToList();
            using var canvas = new MapCanvas { Size = new(800, 540), Tag = map,
                Points = [stop, ..services], StepNumbers = new() { [stop.Id] = 4 },
                TravelNotes = [new("transfer", "Take portal", new(.5, .5), "Portal", PoiId: services[0].Id)] };
            canvas.UpdatePlayer(new(.5, .5), 0, map, false);
            using var frame = new Bitmap(canvas.Width, canvas.Height);
            canvas.DrawToBitmap(frame, canvas.ClientRectangle);
            var positions = canvas.SymbolPositions(canvas.Points);
            var reversed = canvas.SymbolPositions(canvas.Points.AsEnumerable().Reverse().ToList());
            Assert.Equal(positions[services[0].Id], Assert.Single(canvas.TravelLabels).Anchor);
            foreach (var pin in canvas.Points)
            {
                var point = positions[pin.Id];
                Assert.Equal(point, reversed[pin.Id]);
                Assert.Equal(pin, canvas.HitTest(Point.Round(point)));
                Assert.Equal((.5, .5), (pin.X, pin.Y));
                Assert.All(positions.Where(kv => kv.Key != pin.Id), other =>
                    Assert.True(Math.Max(Math.Abs(other.Value.X - point.X), Math.Abs(other.Value.Y - point.Y)) >= canvas.PoiIconSize));
            }
        });
    }

    [Fact]
    public void WindingApproachShowsTheStreetBeyondTightTurnsAndClipsOnTheFinalSegment()
    {
        RunSta(() =>
        {
            using var canvas = new MapCanvas { Size = new(1002, 668) };
            var points = Enumerable.Range(0, 20).Select(i => new MapPoint(.5 + .01 * Math.Sin(i * Math.PI / 2),
                .5 + .015 * Math.Cos(i * Math.PI / 2))).ToList();
            points.Add(new(.5, .515));
            points.Add(new(.95, .515));
            var pixels = canvas.ApproachPixels(new("entry", 84, points, true, true));
            Assert.Equal(points.Count, pixels.Length);
            Assert.Equal(pixels[0].Y, pixels[^1].Y, 2);
            Assert.Equal(130f * canvas.DeviceDpi / 96f, pixels[^1].X - pixels[0].X, 2);
        });
    }

    [Fact]
    public void ApproachStopsAtLastSolvedPointAndNeverCrossesAnUnmappedSection()
    {
        RunSta(() =>
        {
            var pin = new MapPoi("door", 1453, "Door", "Quest", .55, .50, "Fixture")
                { AdviceAvailability = AdviceLocationAvailability.Current };
            var hierarchy = new MapHierarchy([new(1415, null, "Parent", null), new(1453, 1415, "City", new(.25, .25, .5, .5))]);
            NavigationLeg walk = new(new("walk","a","b","Walk",5,0,"Any",[],
                [new(.3,.4),new(.8,.4),new(.6,.5),new(.5,.5)],"fixture","",GeometryKind:"Road"),
                new("a","A",1415,.3,.4,"fixture"),new("b","B",1415,.5,.5,"fixture"),2);
            var preview = MapApproach.Project(pin, walk, hierarchy, true, false);
            Assert.NotNull(preview);
            Assert.Equal(2, preview.Tail.Count);
            Assert.Equal(new MapPoint(.5,.5), preview.Tail[0]);
            Assert.Null(MapApproach.Project(pin, walk, new MapHierarchy([]), true, false));
            Assert.Null(MapApproach.Project(pin, walk with { Edge = walk.Edge with { Mode = "Portal" } }, hierarchy, true, false));
            using var canvas = new MapCanvas { Size = new(800,540), Tag = 1453, Points = [pin], Approach = preview };
            Assert.Equal(preview.Tail[0], Assert.Single(canvas.TravelLabels).Note.Position);
            canvas.Points.Clear();
            Assert.Empty(canvas.TravelLabels);
            canvas.ClearCharacter();
            Assert.Null(canvas.Approach);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FlightCaptionKeepsPlayerArrowVisibleWhileDepartureResolves(bool atDeparture)
    {
        RunSta(() =>
        {
            using var canvas = new MapCanvas { Size = new(1002, 668), Tag = 1433 };
            canvas.SetArt(MapCatalog.Image(MapCatalog.Maps.Single(map => map.Id == 1433)));
            var player = new MapPoint(.5, .5);
            canvas.UpdatePlayer(player, 0, 1433, false);
            canvas.CreateControl();
            var center = canvas.View.Project(player, canvas.Width, canvas.Height);
            Color ArrowPixel()
            {
                using var bitmap = new Bitmap(canvas.Width, canvas.Height);
                canvas.DrawToBitmap(bitmap, canvas.ClientRectangle);
                return bitmap.GetPixel((int)center.X, (int)center.Y);
            }
            var arrow = ArrowPixel();
            Assert.Equal(Color.FromArgb(70, 220, 255), arrow);
            var flight = new MapTravelNote("flight", "Previous route · Fly to destination",
                atDeparture ? player : null, "Flight", 1453, InTransit: true);
            canvas.TravelNotes = [flight];
            Assert.Equal(arrow, ArrowPixel());
            var label = Assert.Single(canvas.TravelLabels);
            Assert.Equal(atDeparture, label.Anchor.HasValue);
            Assert.Equal(1453, canvas.HitTestTravel(new(label.Bounds.Left + 4, label.Bounds.Top + 4))?.Note.OpenMapId);

            var departure = new MapPoint(.46, .6);
            canvas.TravelNotes = [flight with { Position = departure, InTransit = false }];
            var expected = canvas.View.Project(departure, canvas.Width, canvas.Height);
            Assert.Equal(new PointF((float)expected.X, (float)expected.Y), Assert.Single(canvas.TravelLabels).Anchor);
            Assert.Equal(arrow, ArrowPixel());
        });
    }

    [Fact]
    public void RouteCaptionReusesTheExactDockPoiInsteadOfDrawingASecondBoatAtTheWalkingApproach()
    {
        RunSta(()=>
        {
            var state=ContextMerger.Apply(null,ContextTests.Update());state.Sections["character"].Data!["faction"]="Alliance";
            var dock=TransportMapReferences.MapPoints(state,1453).Single(pin=>pin.Id=="spf:dock:25");
            using var canvas=new MapCanvas{Size=new(1002,668),Tag=1453,Points=[dock],TravelNotes=[new("route","Sail to Auberdine",new(dock.X+.02,dock.Y+.01),"Boat",PoiId:dock.Id)]};
            var label=Assert.Single(canvas.TravelLabels);Assert.True(label.UsesPoi);var expected=canvas.View.Project(new(dock.X,dock.Y),canvas.Width,canvas.Height);
            Assert.Equal((float)expected.X,label.Anchor!.Value.X);Assert.Equal((float)expected.Y,label.Anchor.Value.Y);
            Assert.Equal(dock.Id,canvas.HitTest(Point.Round(label.Anchor.Value))!.Id);
            canvas.Points=[];Assert.False(Assert.Single(canvas.TravelLabels).UsesPoi);
        });
    }
    [Fact]
    public void MapStatusAndLocationDetailsShowDaysHoursAndMinutesForOldContext()
    {
        RunSta(()=>
        {
            var directory=Path.Combine(Path.GetTempPath(),"map-duration-"+Guid.NewGuid());
            try
            {
                var observedAt=DateTimeOffset.UtcNow.ToUnixTimeSeconds()-3212*60-10;
                var state=ContextMerger.Apply(null,ContextTests.Update()) with {ExportedAt=observedAt,
                    Telemetry=new("available",observedAt,new(){["mapId"]=1433,["x"]=.22,["y"]=.53})};
                using var form=new MapForm(()=>[state],directory,state.CharacterId){Opacity=0,ShowInTaskbar=false};
                form.Show();
                var status=(Label)typeof(MapForm).GetField("coordinates",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(form)!;
                Assert.Contains("Context 2d 5h 32m old",status.Text);
                Assert.Contains("2d 5h 32m old",form.ConnectionDetails);
            }
            finally{Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();if(Directory.Exists(directory))Directory.Delete(directory,true);}
        });
    }

    [Fact]
    public void ProductionShellPublishesSelectedTransportOnTheMapAndHasNoSeparateTravelStrip()
    {
        RunSta(()=>
        {
            var directory=Path.Combine(Path.GetTempPath(),"map-travel-shell-"+Guid.NewGuid());
            try
            {
                var state=ContextMerger.Apply(null,ContextTests.Update()) with {Telemetry=new("available",1000,new(){["mapId"]=1433,["x"]=.22,["y"]=.53})};
                using var form=new MapForm(()=>[state],directory,state.CharacterId){Opacity=0,ShowInTaskbar=false};
                form.Show();
                const string source="https://example.com/selected-flight";
                var a=new NavigationNode("start","Departure Hub",1433,.253,.59,source);
                var b=new NavigationNode("end","Destination Hub",1436,.565,.525,source);
                var leg=new NavigationLeg(new("flight",a.Id,b.Id,"Flight",60,-1,"Alliance",[],[],source,""),a,b,1);
                var plan=new NavigationPresentation(new([leg],60,-1,1,1,"Fixture"),
                    [new("approach",1433,"Fixture approach","Route",.253,.59,"Fixture")],"",[new("Fixture",source)]);
                typeof(MapForm).GetField("navigation",BindingFlags.Instance|BindingFlags.NonPublic)!.SetValue(form,plan);
                typeof(MapForm).GetMethod("RefreshPoints",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(form,null);
                var note=Assert.Single(form.Canvas.TravelNotes);
                Assert.Contains("Fly to Destination Hub",note.Text);Assert.DoesNotContain("Fare:",note.Text);
                Assert.Equal(new MapPoint(.253,.59),note.Position);
                var filters=(Dictionary<string,ToolStripMenuItem>)typeof(MapForm).GetField("categories",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(form)!;
                filters["Flight"].Checked=false;
                Assert.Equal(note,Assert.Single(form.Canvas.TravelNotes));
                static IEnumerable<Control> Children(Control parent)=>parent.Controls.Cast<Control>().SelectMany(child=>new[]{child}.Concat(Children(child)));
                Assert.DoesNotContain(Children(form),control=>control.Name=="RouteTravelInstructions");
                var label=Assert.Single(form.Canvas.TravelLabels);var point=new Point(label.Bounds.Left+5,label.Bounds.Top+5);
                typeof(MapCanvas).GetMethod("OnMouseDown",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(form.Canvas,[new MouseEventArgs(MouseButtons.Left,1,point.X,point.Y,0)]);
                typeof(MapCanvas).GetMethod("OnMouseUp",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(form.Canvas,[new MouseEventArgs(MouseButtons.Left,1,point.X,point.Y,0)]);
                Assert.Equal(1436,form.Canvas.Tag);
                typeof(MapForm).GetField("navigation",BindingFlags.Instance|BindingFlags.NonPublic)!.SetValue(form,plan);
                typeof(MapForm).GetMethod("RefreshPoints",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(form,null);
                var back=Assert.Single(form.Canvas.TravelNotes);
                Assert.True(back.ReturnToDeparture);Assert.Equal(1433,back.OpenMapId);
                Assert.StartsWith("Departure:",back.Text);Assert.DoesNotContain("Arrival:",back.Text);
                label=Assert.Single(form.Canvas.TravelLabels);point=new Point(label.Bounds.Left+5,label.Bounds.Top+5);
                typeof(MapCanvas).GetMethod("OnMouseDown",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(form.Canvas,[new MouseEventArgs(MouseButtons.Left,1,point.X,point.Y,0)]);
                typeof(MapCanvas).GetMethod("OnMouseUp",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(form.Canvas,[new MouseEventArgs(MouseButtons.Left,1,point.X,point.Y,0)]);
                Assert.Equal(1433,form.Canvas.Tag);
            }
            finally{Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();if(Directory.Exists(directory))Directory.Delete(directory,true);}
        });
    }
    [Theory]
    [InlineData(1002,668)]
    [InlineData(360,250)]
    public void FlightSelectionIsReadableAndClickableOnTheMapWithoutHoverOrPoiLayers(int width,int height)
    {
        RunSta(()=>
        {
            using var canvas=new MapCanvas {Size=new(width,height),Tag=1433};
            canvas.SetArt(MapCatalog.Image(MapCatalog.Maps.Single(map=>map.Id==1433)));
            canvas.UpdatePlayer(new(.22,.53),0,1433,false);
            const string text="Fly to Sentinel Hill, Westfall";
            canvas.TravelNotes=[new("flight",text,new(.253,.59),"Flight",1436)];
            canvas.CreateControl();
            var label=Assert.Single(canvas.TravelLabels);
            Assert.Equal(text,label.Text);Assert.True(canvas.ClientRectangle.Contains(label.Bounds));
            Assert.True(label.Bounds.Height<45*canvas.DeviceDpi/96f);
            Assert.Empty(canvas.Points); // The selected connection does not depend on landmark/reference POI filters.
            var anchor=canvas.View.Project(new(.253,.59),width,height);
            Assert.Equal(anchor.X,label.Anchor!.Value.X,3);Assert.Equal(anchor.Y,label.Anchor.Value.Y,3);
            var selected=0;var poiSelected=false;
            canvas.MapSelected+=map=>selected=map;canvas.PoiSelected+=_=>poiSelected=true;
            var target=new Point(label.Bounds.Left+label.Bounds.Width/2,label.Bounds.Top+label.Bounds.Height/2);
            typeof(MapCanvas).GetMethod("OnMouseDown",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(canvas,[new MouseEventArgs(MouseButtons.Left,1,target.X,target.Y,0)]);
            typeof(MapCanvas).GetMethod("OnMouseUp",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(canvas,[new MouseEventArgs(MouseButtons.Left,1,target.X,target.Y,0)]);
            Assert.Equal(1436,selected);Assert.False(poiSelected);
            if(Environment.GetEnvironmentVariable("AZEROTHAICOMPANION_UI_PREVIEW") is {} output)
            {
                Directory.CreateDirectory(output);using var bitmap=new Bitmap(width,height);
                canvas.DrawToBitmap(bitmap,new(Point.Empty,bitmap.Size));bitmap.Save(Path.Combine(output,$"flight-on-map-{width}.png"));
            }
            canvas.View.ZoomAt(1.5,width/2,height/2,width,height);canvas.View.Pan(25,20,width,height);
            Assert.Contains("Fly to Sentinel Hill",Assert.Single(canvas.TravelLabels).Text);
            canvas.ClearCharacter();Assert.Empty(canvas.TravelNotes);Assert.Empty(canvas.TravelLabels);
        });
    }

    [Fact]
    public void ParentMapKeepsDepartureAndArrivalLabelsSeparateWithoutDrawingAnInventedFlightPath()
    {
        RunSta(()=>
        {
            using var canvas=new MapCanvas {Size=new(1002,668),Tag=1415};
            canvas.SetArt(MapCatalog.Image(MapCatalog.Maps.Single(map=>map.Id==1415)));
            canvas.TravelNotes=[new("depart","Fly to Arrival Hub",new(.45,.5),"Flight",1436),
                new("arrive","Departure: Starting Region",new(.46,.51),"Flight",1433,Arrival:true,ReturnToDeparture:true)];
            canvas.CreateControl();var labels=canvas.TravelLabels;
            Assert.Equal(2,labels.Count);Assert.False(labels[0].Bounds.IntersectsWith(labels[1].Bounds));
            Assert.All(labels,label=>Assert.True(canvas.ClientRectangle.Contains(label.Bounds)));
            Assert.DoesNotContain(canvas.Points,pin=>pin.Geometry=="Path");
        });
    }

    [Fact]
    public void ArrivalMapUsesOneCompactDepartureLinkWithoutAFloatingDepartureBox()
    {
        RunSta(()=>
        {
            using var canvas=new MapCanvas {Size=new(1002,668),Tag=1436};
            canvas.SetArt(MapCatalog.Image(MapCatalog.Maps.Single(map=>map.Id==1436)));
            canvas.TravelNotes=[new("arrival","Departure: Lakeshire, Redridge Mountains",new(.565,.525),"Flight",1433,
                Arrival:true,ReturnToDeparture:true)];
            canvas.CreateControl();var label=Assert.Single(canvas.TravelLabels);
            Assert.StartsWith("Departure:",label.Text);Assert.DoesNotContain("Arrival:",label.Text);Assert.DoesNotContain('\n',label.Text);
            Assert.True(label.Bounds.Height<45);Assert.NotNull(label.Anchor);
            var selected=0;canvas.MapSelected+=map=>selected=map;
            var point=new Point(label.Bounds.Left+5,label.Bounds.Top+5);
            typeof(MapCanvas).GetMethod("OnMouseDown",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(canvas,[new MouseEventArgs(MouseButtons.Left,1,point.X,point.Y,0)]);
            typeof(MapCanvas).GetMethod("OnMouseUp",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(canvas,[new MouseEventArgs(MouseButtons.Left,1,point.X,point.Y,0)]);
            Assert.Equal(1433,selected);
            if(Environment.GetEnvironmentVariable("AZEROTHAICOMPANION_UI_PREVIEW") is {} output)
            {
                Directory.CreateDirectory(output);using var bitmap=new Bitmap(canvas.Width,canvas.Height);
                canvas.DrawToBitmap(bitmap,new(Point.Empty,bitmap.Size));bitmap.Save(Path.Combine(output,"compact-arrival-link.png"));
            }
        });
    }

    [Theory]
    [InlineData(1002,668)]
    [InlineData(360,250)]
    [InlineData(1600,900)]
    public void DestinationCaptionMovesAwayFromRouteSegmentsAndStaysClearAfterPanAndZoom(int width,int height)
    {
        RunSta(()=>
        {
            using var canvas=new MapCanvas {Size=new(width,height),Tag=1433};
            canvas.SetArt(MapCatalog.Image(MapCatalog.Maps.Single(map=>map.Id==1433)));
            var anchor=new MapPoint(.5,.6);
            canvas.UpdatePlayer(new(.7,.3),0,1433,false);
            canvas.TravelNotes=[new("boat","Sail to Auberdine, Darkshore",anchor,"Boat",1439)];
            canvas.CreateControl();
            var old=Assert.Single(canvas.TravelLabels);
            // Both vertices are outside the caption: testing vertices or a few route dots misses it.
            var left=canvas.View.Unproject(old.Bounds.Left-6,old.Bounds.Top+old.Bounds.Height/2,width,height)!;
            var right=canvas.View.Unproject(old.Bounds.Right+6,old.Bounds.Top+old.Bounds.Height/2,width,height)!;
            var route=new MapPoi("approach",1433,"Walk to the dock","Route",left.X,left.Y,"Fixture",
                Geometry:"Path",ShapePoints:[left,right,anchor],RouteDestination:true);
            canvas.Points=[route];
            Assert.True(RouteOverlaps(canvas,route,old.Bounds));
            var moved=Assert.Single(canvas.TravelLabels);
            Assert.NotEqual(old.Bounds,moved.Bounds);
            AssertClear();
            canvas.View.ZoomAt(1.6,width/2d,height/2d,width,height);
            canvas.View.Pan(12,10,width,height);
            AssertClear();
            if(Environment.GetEnvironmentVariable("AZEROTHAICOMPANION_UI_PREVIEW") is {} output)
            {
                Directory.CreateDirectory(output);using var bitmap=new Bitmap(width,height);
                canvas.DrawToBitmap(bitmap,new(Point.Empty,bitmap.Size));bitmap.Save(Path.Combine(output,$"route-clear-caption-{width}.png"));
            }
            void AssertClear()
            {
                var label=Assert.Single(canvas.TravelLabels);
                Assert.True(canvas.ClientRectangle.Contains(label.Bounds));
                Assert.False(RouteOverlaps(canvas,route,label.Bounds));
                var endpoint=canvas.View.Project(anchor,width,height);
                Assert.Equal(endpoint.X,label.Anchor!.Value.X,3);Assert.Equal(endpoint.Y,label.Anchor.Value.Y,3);
                Assert.Equal(label,canvas.HitTestTravel(new(label.Bounds.Left+3,label.Bounds.Top+3)));
                Assert.Equal(label.Bounds,Assert.Single(canvas.TravelLabels).Bounds);
            }
        });
    }

    private static bool RouteOverlaps(MapCanvas canvas,MapPoi route,Rectangle bounds)
    {
        using var shape=new System.Drawing.Drawing2D.GraphicsPath();
        shape.AddLines(route.ShapePoints!.Select(point=>
        {
            var p=canvas.View.Project(point,canvas.Width,canvas.Height);return new PointF((float)p.X,(float)p.Y);
        }).ToArray());
        using var width=new Pen(Color.Red,12*canvas.DeviceDpi/96f);shape.Widen(width);
        using var covered=new Region(shape);covered.Intersect(bounds);
        using var graphics=canvas.CreateGraphics();return !covered.IsEmpty(graphics);
    }

    [Fact]
    public void PlayerTrackingRespectsBrowsingAndAdjustsToDockSize()
    {
        RunSta(() =>
        {
            using var canvas = new MapCanvas { Size = new(1200, 300) };
            double Top() => canvas.View.Rectangle(canvas.Width, canvas.Height).Y;
            canvas.UpdatePlayer(new(.5, .9), 0, 1433, false);
            Assert.Equal(-450, Top(), 6);
            canvas.View.Pan(0, 100, 1200, 300);
            canvas.UpdatePlayer(new(.5, .9), 1, 1433, false);
            Assert.Equal(-350, Top(), 6);
            canvas.FollowPlayer = false;
            canvas.UpdatePlayer(new(.5, .95), 1, 1433, false);
            Assert.Equal(-350, Top(), 6);
            canvas.FollowPlayer = true;
            canvas.Height = 200;
            Assert.Equal(-580, Top(), 6);
        });
    }

    private static void RunSta(Action action)
    {
        Exception? failure=null;var thread=new Thread(()=>{try{action();}catch(Exception error){failure=error;}});
        thread.SetApartmentState(ApartmentState.STA);thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(30)),"Map annotation check did not finish.");Assert.Null(failure);
    }
}
