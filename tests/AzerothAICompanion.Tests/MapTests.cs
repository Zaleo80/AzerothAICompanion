using System.Drawing;
using System.Windows.Forms;
using System.Text.Json.Nodes;
using AzerothAICompanion.Bridge;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class MapTests
{
    [Fact]
    public void HearthstoneCalloutUsesScreenOffsetAndStaysInsideTheActiveMap()
    {
        var map=new RectangleF(0,0,1000,660);
        var ordinary=MapCanvas.HearthstoneIconPosition(new(300,300),map,1);
        Assert.Equal(500,ordinary.X);Assert.Equal(265,ordinary.Y);
        var edge=MapCanvas.HearthstoneIconPosition(new(950,640),map,1);
        Assert.Equal(750,edge.X);Assert.True(map.Contains(edge));
        var zoomed=MapCanvas.HearthstoneIconPosition(new(300,300),new(0,0,2000,1320),1);
        Assert.Equal(ordinary,zoomed); // The callout is a schematic action, not a map coordinate or walkable road.
    }

    [Fact]
    public void SinglePathfindingToggleKeepsNavigationOffTheTabBar()
    {
        Exception? failure=null;var directory=Path.Combine(Path.GetTempPath(),"AzerothAICompanion-nav-toggle-"+Guid.NewGuid());
        var thread=new Thread(()=>
        {
            try
            {
                var state=ContextMerger.Apply(null,ContextTests.Update());var saves=0;
                using var view=new AdviceView(()=>(null,"Offline fixture"),states:()=>[state],compact:true);
                using var form=new MapForm(()=>[state],directory,state.CharacterId,companion:view,
                    saveNavigationOptions:(id,options)=>{saves++;state=state with{NavigationOptions=options};return Task.CompletedTask;});
                Assert.Empty(view.Controls.OfType<TabControl>());
                Assert.Single(view.Controls.OfType<AdvicePanels>());
                var menu=form.ViewItem("Map");
                Assert.DoesNotContain(menu.DropDownItems.OfType<ToolStripMenuItem>(),m=>m.Text!.Contains("Travel options",StringComparison.Ordinal));
                var toggle=menu.DropDownItems.OfType<ToolStripMenuItem>().Single(m=>m.Text=="Enable pathfinding");
                toggle.PerformClick();Assert.False(state.NavigationOptions.Enabled);Assert.Equal(1,saves);
                Assert.Single(view.Controls.OfType<AdvicePanels>());
                Assert.DoesNotContain(form.Canvas.Points,p=>p.Category=="Route");
                toggle.PerformClick();Assert.True(state.NavigationOptions.Enabled);Assert.Equal(2,saves);
                Assert.Single(view.Controls.OfType<AdvicePanels>());
            }
            catch(Exception error){failure=error;}
        });
        thread.SetApartmentState(ApartmentState.STA);thread.Start();thread.Join();
        try{Assert.Null(failure);}finally{Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();if(Directory.Exists(directory))Directory.Delete(directory,true);}
    }

    [Fact]
    public void CalculatedRoutesStayVisibleWithLandmarksAndReferencePoiLayersOffAndSwitchMapLocally()
    {
        Exception? failure=null;var directory=Path.Combine(Path.GetTempPath(),"AzerothAICompanion-route-layers-"+Guid.NewGuid());
        var thread=new Thread(()=>
        {
            try
            {
                const string url="https://example.com/map";var now=DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                var a=new NavigationNode("a","Start",1455,.2,.3,url);var b=new NavigationNode("b","Exit",1455,.4,.3,url);
                var c=new NavigationNode("c","Entry",1432,.2,.3,url);var d=new NavigationNode("d","Goal",1432,.5,.3,url);
                var graph=new NavigationNetwork("Forever/1.60.1/71139",now,now+3600,[a,b,c,d],
                    [new("ab","a","b","Walk",10,0,"Any",[],[a.Position,b.Position],url,"Road",true,GeometryKind:"Road"),
                     new("bc","b","c","Transition",2,0,"Any",[],[],url,"Gate",true),
                     new("cd","c","d","Walk",10,0,"Any",[],[c.Position,d.Position],url,"Road",true,GeometryKind:"Road")],
                    [new(1,"d")],[new("Source",url)]);
                var state=ContextMerger.Apply(null,ContextTests.Update()) with{NavigationNetwork=graph,
                    Telemetry=new("available",now,new(){["mapId"]=1455,["x"]=.2,["y"]=.3})};
                new SqliteMapPreferencesStore(directory).Save(state.CharacterId,new(new(){["Landmark"]=false,["Route"]=true},
                    new(){["Reference POIs"]=false,["Research pins"]=false,["Game POIs"]=false},FollowPlayer:false,MapId:1455));
                using var form=new MapForm(()=>[state],directory,state.CharacterId,useLocalRouting:false);
                if(Environment.GetEnvironmentVariable("AZEROTHAICOMPANION_UI_PREVIEW") is not null)
                { form.Opacity=0; form.ShowInTaskbar=false; form.Show(); form.PerformLayout(); }
                Assert.Contains(form.Canvas.Points,p=>p.Category=="Route"&&p.MapId==1455);
                Assert.DoesNotContain(form.Canvas.Points,p=>p.Category=="Route"&&p.RouteDestination);
                var mapMenu=form.ViewItem("Map");
                var selector=mapMenu.DropDownItems.OfType<ToolStripControlHost>().Select(h=>h.Control).OfType<ComboBox>().Single();
                foreach (var parent in new[] { 1426, 1415, 947 })
                {
                    typeof(MapCanvas).GetMethod("OnMouseUp",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!
                        .Invoke(form.Canvas,[new MouseEventArgs(MouseButtons.Right,1,400,300,0)]);
                    Assert.Equal(parent,form.Canvas.Tag);
                    Assert.Contains(form.Canvas.Points,p=>p.Category=="Route" && p.MapId==parent && p.Geometry=="Path");
                    Assert.DoesNotContain(form.Canvas.Points,p=>p.RouteDestination);
                    Assert.All(form.Canvas.Points.Where(p=>p.Category=="Route"),p=>Assert.True(p.Valid));
                    if(Environment.GetEnvironmentVariable("AZEROTHAICOMPANION_UI_PREVIEW") is { } preview)
                    {
                        Directory.CreateDirectory(preview);
                        using var bitmap=new Bitmap(form.Width,form.Height);
                        form.DrawToBitmap(bitmap,new(Point.Empty,form.Size));
                        bitmap.Save(Path.Combine(preview,"map-route-"+parent+".png"));
                    }
                }
                selector.SelectedItem=selector.Items.Cast<MapDefinition>().Single(m=>m.Id==1432);
                Assert.Contains(form.Canvas.Points,p=>p.Category=="Route"&&p.MapId==1432&&p.RouteDestination);
                Assert.DoesNotContain(form.Canvas.Points,p=>p.Category=="Route"&&p.MapId!=1432);
                state=state with{NavigationNetwork=null,AdviceMapPins=[new("legacy-direct",1455,"Old itinerary","Landmark",.2,.3,
                    "AI research",url,Geometry:"Path",ShapePoints:[a.Position,b.Position],NextStep:true)]};
                new SqliteMapPreferencesStore(directory).Save(state.CharacterId,new(new(){["Landmark"]=true},
                    new(){["Research pins"]=true},FollowPlayer:false,MapId:1455));
                using var legacy=new MapForm(()=>[state],directory,state.CharacterId,useLocalRouting:false);
                Assert.DoesNotContain(legacy.Canvas.Points,p=>p.Geometry=="Path");
            }
            catch(Exception error){failure=error;}
        });
        thread.SetApartmentState(ApartmentState.STA);thread.Start();thread.Join();
        try{Assert.Null(failure);}finally{Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();if(Directory.Exists(directory))Directory.Delete(directory,true);}
    }

    [Fact]
    public void NavigationIsRedAndDottedWithABeveledXOnlyForTheDestinationOnTheDisplayedMap()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                using var canvas = new MapCanvas { Size = new(1002, 668), Tag = 1432 };
                var transfer = new MapPoi("transfer", 1432, "Walk to crossing", "Landmark", .2, .5, "Fixture",
                    Geometry: "Path", ShapePoints: [new(.2,.5), new(.7,.5)]);
                var destination = transfer with { Id = "arrival", MapId = 1455, RouteDestination = true };
                canvas.Points = [transfer, destination];
                bool Red(Color color) => color.R > 170 && color.G < 100 && color.B < 100;
                using var first = new Bitmap(canvas.Width, canvas.Height);
                canvas.DrawToBitmap(first, new(Point.Empty, canvas.Size));
                var end = canvas.View.Project(new(.7,.5), canvas.Width, canvas.Height);
                Assert.False(Red(first.GetPixel((int)end.X - 5, (int)end.Y - 5))); // Transfer has no X.
                var samples = Enumerable.Range(220, 440).Select(x => Red(first.GetPixel(x, (int)end.Y))).ToArray();
                Assert.InRange(samples.Count(value => value), 80, 320);
                Assert.True(samples.Zip(samples.Skip(1)).Count(pair => pair.First != pair.Second) > 30);
                Assert.Equal(transfer, canvas.HitTest(new(500, (int)end.Y)));
                canvas.Tag = 1455;
                using var second = new Bitmap(canvas.Width, canvas.Height);
                canvas.DrawToBitmap(second, new(Point.Empty, canvas.Size));
                Assert.True(Red(second.GetPixel((int)end.X - 5, (int)end.Y - 5)));
                Assert.True(Red(second.GetPixel((int)end.X - 5, (int)end.Y + 5)));
                Assert.Equal(destination, canvas.HitTest(new((int)end.X - 5, (int)end.Y + 5)));
                canvas.Tag = 9999;
                Assert.Null(canvas.HitTest(new(500, (int)end.Y)));
                using var other = new Bitmap(canvas.Width, canvas.Height);
                canvas.DrawToBitmap(other, new(Point.Empty, canvas.Size));
                Assert.False(Red(other.GetPixel(500, (int)end.Y)));
                if (Environment.GetEnvironmentVariable("AZEROTHAICOMPANION_UI_PREVIEW") is { } output)
                {
                    Directory.CreateDirectory(output);
                    second.Save(Path.Combine(output, "navigation-destination.png"));
                    first.Save(Path.Combine(output, "navigation-transfer.png"));
                }
            }
            catch (Exception error) { failure = error; }
        });
        thread.SetApartmentState(ApartmentState.STA); thread.Start(); thread.Join(); Assert.Null(failure);
    }

    [Fact]
    public void AreaAndRoutePinsRenderAndHitTestTheirGeometry()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                using var canvas = new MapCanvas { Size = new(1002, 668) };
                var area = new MapPoi("area", 1432, "Search area", "Quest", .25, .25, "Fixture", Geometry: "Area",
                    ShapePoints: [new(.2,.2),new(.3,.2),new(.3,.3),new(.2,.3)]);
                var path = new MapPoi("path", 1432, "Road segment", "Quest", .4, .4, "Fixture", Geometry: "Path",
                    ShapePoints: [new(.4,.4),new(.6,.4)]);
                var halo = new MapPoi("halo", 1432, "Approximate search area", "Quest", .75, .75, "Fixture", Geometry: "Area");
                canvas.Points = [area, path, halo];
                Assert.Equal(area, canvas.HitTest(new(250, 167)));
                Assert.Equal(path, canvas.HitTest(new(500, 267)));
                Assert.Equal(halo, canvas.HitTest(new(751, 501)));
                Assert.Null(canvas.HitTest(new(900, 100)));
                using var bitmap = new Bitmap(canvas.Width, canvas.Height);
                canvas.DrawToBitmap(bitmap, new Rectangle(Point.Empty, canvas.Size));
            }
            catch (Exception error) { failure = error; }
        });
        thread.SetApartmentState(ApartmentState.STA); thread.Start(); thread.Join(); Assert.Null(failure);
    }
    [Fact]
    public void ShapePinsRequireValidBounds()
    {
        var pin = new MapPoi("path",1432,"Route","Quest",.4,.4,"Fixture",Geometry:"Path",ShapePoints:[new(.4,.4)]);
        Assert.False(pin.Valid);
        Assert.False((pin with { ShapePoints = [new(.4,.4), new(2,.5)] }).Valid);
        Assert.False((pin with { Geometry = "Area", ShapePoints = [new(.4,.4),new(.5,.5)] }).Valid);
    }
    [Fact]
    public void DisplayKeepsItemNamesWithoutGameHyperlinkAndColorCodes()
    {
        Assert.Equal("Use [Test Maul] and [Test Belt].", AdviceFormat.DisplayText(
            "Use |cnIQ2:|Hitem:1:0:0|h[Test Maul]|h|r and |cff00ff00|Hitem:2|h[Test Belt]|h|r."));
    }
    [Fact]
    public void ProjectionFillsWithoutDistortionAndKeepsCursorStableDuringZoom()
    {
        var view = new MapViewport();
        var rect = view.Rectangle(700, 700);
        Assert.Equal((-175d, 0d, 1050d, 700d), rect);
        Assert.NotNull(view.Unproject(10, 10, 700, 700));
        var point = new MapPoint(.32, .67); var pixel = view.Project(point, 700, 700);
        Assert.Equal(point.X, view.Unproject(pixel.X, pixel.Y, 700, 700)!.X, 6);
        view.ZoomAt(2, pixel.X, pixel.Y, 700, 700);
        var after = view.Project(point, 700, 700);
        Assert.Equal(pixel.X, after.X, 6); Assert.Equal(pixel.Y, after.Y, 6);
        view.Pan(20, 15, 700, 700); var pan = view.Project(point, 700, 700);
        Assert.Equal(after.X + 20, pan.X, 6); Assert.Equal(after.Y + 15, pan.Y, 6);
        view.Fit(); Assert.Equal(1, view.Zoom);
    }

    [Fact]
    public void ExpandedArtworkKeepsMapCoordinatesStableWhileZoomingAndCentering()
    {
        var view = new MapViewport { ContainArtwork = true, ArtworkMapFrame = new(.15, .12, .7, .8) };
        var position = new MapPoint(.3, .64);
        var artworkPixel = view.Project(position, 900, 600);
        Assert.Equal(324, artworkPixel.X, 8);
        Assert.Equal(379.2, artworkPixel.Y, 8);
        Assert.Null(view.Unproject(30, 30, 900, 600));
        view.ZoomAt(3, artworkPixel.X, artworkPixel.Y, 900, 600);
        var zoomed = view.Project(position, 900, 600);
        Assert.Equal(artworkPixel.X, zoomed.X, 8);
        Assert.Equal(artworkPixel.Y, zoomed.Y, 8);
        view.Center(position);
        var centered = view.Project(position, 900, 600);
        Assert.Equal(450, centered.X, 8);
        Assert.Equal(300, centered.Y, 8);
    }

    [Theory]
    [InlineData(1200, 300)]
    [InlineData(300, 1200)]
    [InlineData(1002, 668)]
    [InlineData(17, 12)]
    public void ArtworkCoversViewportAtEveryPanLimitAndAfterResize(int width, int height)
    {
        var view = new MapViewport();
        void Check(int w, int h)
        {
            var r = view.Rectangle(w, h);
            Assert.Equal(1.5, r.Width / r.Height, 6);
            Assert.InRange(r.X, w - r.Width, 0);
            Assert.InRange(r.Y, h - r.Height, 0);
        }
        view.Center(new(0, 1));
        Check(width, height);
        view.ZoomAt(8, 0, height, width, height);
        foreach (var direction in new[] { -1, 1 })
        {
            view.Pan(direction * 50000, direction * 50000, width, height);
            Check(width, height);
            Check(height, width);
        }
        view.ZoomAt(.01, 0, 0, width, height);
        Assert.Equal(1, view.Zoom);
        view.KeepPlayerVisible(new(1, 0), width, height);
        Check(width, height);
    }

    [Fact]
    public void PlayerPansOnlyAtTheMarginAndNeverPastArtwork()
    {
        var view = new MapViewport();
        bool Move(double x) => view.KeepPlayerVisible(new(x, .5), 600, 600);
        Assert.False(Move(.5));
        Assert.True(Move(.9));
        Assert.Equal(-270, view.Rectangle(600, 600).X, 6);
        Assert.False(Move(.85));
        Assert.True(Move(.999));
        Assert.Equal(-300, view.Rectangle(600, 600).X, 6);
        Assert.False(Move(1));
        Assert.True(Move(0));
        Assert.Equal(0, view.Rectangle(600, 600).X, 6);
        view.Pan(-1, 0, 600, 600);
        Assert.Equal(-1, view.Rectangle(600, 600).X, 6);
    }

    [Fact]
    public void CornerTrackingUsesTenPercentOfEachDimensionAndStopsEachAxisIndependently()
    {
        var view = new MapViewport();
        view.ZoomAt(2, 450, 300, 900, 600);
        Assert.False(view.KeepPlayerVisible(new(.7, .7), 900, 600));
        var corner = new MapPoint(.71, .71);
        Assert.True(view.KeepPlayerVisible(corner, 900, 600));
        var pixel = view.Project(corner, 900, 600);
        Assert.Equal(810, pixel.X, 6);
        Assert.Equal(540, pixel.Y, 6);

        var edge = new MapPoint(1, .8);
        Assert.True(view.KeepPlayerVisible(edge, 900, 600));
        pixel = view.Project(edge, 900, 600);
        Assert.Equal(900, pixel.X, 6);
        Assert.Equal(540, pixel.Y, 6);
        Assert.False(view.KeepPlayerVisible(edge, 900, 600));
    }

    [Theory]
    [InlineData(0, 0, -1)]
    [InlineData(Math.PI / 2, -1, 0)]
    [InlineData(Math.PI, 0, 1)]
    [InlineData(3 * Math.PI / 2, 1, 0)]
    public void FacingMatchesWowCounterclockwiseRadians(double angle, double x, double y)
    {
        var forward = PlayerMapSnapshot.Direction(angle); Assert.Equal(x, forward.X, 6); Assert.Equal(y, forward.Y, 6);
    }

    [Fact]
    public void InvalidPositionsAndPinsFromOtherMapsNeverAppearAsPlayerObservations()
    {
        var state = new CharacterState { Telemetry = new("available", 1000, JsonNode.Parse("""
            {"mapId":1432,"zone":"Loch Modan","x":0.35,"y":0.47,"facing":1.2}
            """)!.AsObject()), MapObservation = new("partial", 1000, JsonNode.Parse("""
            {"mapId":1432,"points":[
              {"id":"ok","mapId":1432,"name":"Quest","category":"Quest","x":0.3,"y":0.5,"source":"API"},
              {"id":"other","mapId":1455,"name":"Other","category":"Quest","x":0.3,"y":0.5,"source":"API"},
              {"id":"bad","mapId":1432,"name":"Bad","category":"Quest","x":35,"y":47,"source":"API"}]}
            """)!.AsObject()) };
        var good = PlayerMapSnapshot.From(state);
        Assert.Equal(new MapPoint(.35, .47), good.Position); Assert.Single(good.Points);
        Assert.Null(PlayerMapSnapshot.From(state with { Telemetry = new("unavailable", 1000, null) }).Position);
        var bad = state.Telemetry.Data!.DeepClone().AsObject(); bad["x"] = 35;
        Assert.Null(PlayerMapSnapshot.From(state with { Telemetry = new("available", 1000, bad) }).Position);
        bad["x"] = .35; bad.Remove("mapId");
        Assert.Null(PlayerMapSnapshot.From(state with { Telemetry = new("available", 1000, bad) }).Position);
    }

    [Fact]
    public void RetiredPersonalPinsAreRemovedWithoutRecreatingTheTable()
    {
        var root = Path.Combine(Path.GetTempPath(), "AzerothAICompanion-pins-" + Guid.NewGuid());
        try
        {
            RetiredMapPins.Clear(root);
            Assert.False(Directory.Exists(root));
            LegacyMapPinFixture.Seed(root);
            RetiredMapPins.Clear(root);
            Assert.False(LegacyMapPinFixture.TableExists(root));
            RetiredMapPins.Clear(root);
            Assert.False(LegacyMapPinFixture.TableExists(root));
        }
        finally { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); Directory.Delete(root, true); }
    }

    [Fact]
    public void EveryBundledMapHasValidArtAndReferencePins()
    {
        Assert.True(MapCatalog.Maps.Count >= 48);
        Assert.Contains(MapCatalog.Maps, m => m.Id == 1432);
        Assert.Contains(MapCatalog.Maps, m => m.Id == 1455);
        foreach (var map in MapCatalog.Maps)
        {
            using var art = MapCatalog.Image(map);
            Assert.NotNull(art); Assert.Equal(1002, art.Width); Assert.Equal(668, art.Height);
            Assert.All(map.Points, p => { Assert.True(p.Valid); Assert.Equal(map.Id, p.MapId); Assert.False(p.Personal); });
        }
    }

    [Fact]
    public void MapAndAdviceRenderOfflineWithTestFixtureWithoutProviderRequests()
    {
        Exception? failure = null;
        var root = Path.Combine(Path.GetTempPath(), "AzerothAICompanion-map-ui-" + Guid.NewGuid());
        var thread = new Thread(() =>
        {
            try
            {
                var sections = new AdviceSections("Test fixture: finish nearby objectives together.", "Test fixture: mining opportunities are references, not live nodes.", "Test fixture: compare bag gear before spending money.");
                var state = new CharacterState { CharacterId = "fixture", Advice = sections,
                    Sections = new() { ["character"] = new("available", 1000, new JsonObject { ["fullName"] = "Map preview (test fixture)" }) },
                    Telemetry = new("available", 1000, JsonNode.Parse("""{"mapId":1432,"zone":"Loch Modan","x":0.35,"y":0.47,"facing":1.2}""")!.AsObject()) };
                using var form = new MapForm(() => [state], root, state.CharacterId);
                form.ShowInTaskbar = false; form.Opacity = 0; form.Show(); form.PerformLayout();
                Assert.Equal(new MapPoint(.35, .47), form.Canvas.Player);
                Assert.NotEmpty(form.Canvas.Points);
                using var bitmap = new Bitmap(form.Width, form.Height); form.DrawToBitmap(bitmap, new Rectangle(Point.Empty, form.Size));
                if (Environment.GetEnvironmentVariable("AZEROTHAICOMPANION_UI_PREVIEW") is { } output)
                { Directory.CreateDirectory(output); bitmap.Save(Path.Combine(output, "map-preview.png")); }
                var receipt = new Receipt(1, "fixture", "session", "batch", 1, 1000, "Test fixture: your detailed plans are in their panels.", [], Advice: sections);
                using var chat = new AdviceForm(() => (receipt, "Test fixture — no provider call."));
                chat.ShowRecommendation(receipt); chat.ShowInTaskbar = false; chat.Opacity = 0; chat.Show(); chat.PerformLayout();
                var boxes = Descendants(chat).OfType<RichTextBox>().ToList();
                var briefing = boxes.Single(b => b.Name == "QuestBriefing").Text;
                Assert.Contains(sections.Quests, briefing);
                Assert.Contains(sections.Professions, briefing);
                Assert.Contains(sections.Gear, briefing);
                Assert.DoesNotContain(sections.Gear, boxes.Single(b => b.Name == "GeneralChat").Text);
                using var chatBitmap = new Bitmap(chat.Width, chat.Height); chat.DrawToBitmap(chatBitmap, new Rectangle(Point.Empty, chat.Size));
                if (Environment.GetEnvironmentVariable("AZEROTHAICOMPANION_UI_PREVIEW") is { } chatOutput) chatBitmap.Save(Path.Combine(chatOutput, "categorized-chat-preview.png"));
            }
            catch (Exception error) { failure = error; }
        });
        thread.SetApartmentState(ApartmentState.STA); thread.Start(); thread.Join();
        try { Assert.Null(failure); }
        finally { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); if (Directory.Exists(root)) Directory.Delete(root, true); }
    }
    private static IEnumerable<Control> Descendants(Control root) => root.Controls.Cast<Control>().SelectMany(c => new[] { c }.Concat(Descendants(c)));
}
