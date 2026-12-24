using System.Drawing;
using System.Reflection;
using System.Text.Json;
using System.Windows.Forms;
using AzerothAICompanion.Bridge;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

[Collection("Desktop lifecycle")]
public sealed class TransportPoiInteractionTests
{
    private static CharacterState Alliance()
    {
        var state = ContextMerger.Apply(null, ContextTests.Update());
        state.Sections["character"] = new("available", 1000, new() { ["faction"] = "Alliance", ["classToken"] = "PALADIN" });
        return state;
    }

    [Fact]
    public void FlightViewportFitsTheEntireFrameAndKeepsThePointerAnchored()
    {
        var viewport = new FlightViewport();
        var size = new Size(900,600);
        var image = new Size(3840,2560);
        var cursor = new Point(290,420);
        Assert.Equal(new RectangleF(0,0,900,600), viewport.Frame(size,image));
        viewport.ZoomAt(size,image,cursor,240);
        var zoomed = viewport.Frame(size,image);
        Assert.Equal(cursor.X, zoomed.X + cursor.X / 900f * zoomed.Width, 3);
        Assert.Equal(cursor.Y, zoomed.Y + cursor.Y / 600f * zoomed.Height, 3);
        viewport.Pan(size,image,10000,-10000);
        var edge = viewport.Frame(size,image);
        Assert.Equal(0,edge.Left);
        Assert.Equal(600,edge.Bottom);
        viewport.Reset();
        Assert.Equal(new RectangleF(0,0,900,600), viewport.Frame(size,image));
    }

    [Fact]
    public void RetailFlightsUseTheMatchingOfflineBackgroundForEveryPage()
    {
        var state = RetailTests.State();
        var atlas = RetailAtlas.For(state);
        var origin = atlas.FlightChart["flight:2"];
        var pages = TravelMapPage.Create(origin, state, []);
        Assert.Single(pages, p => p.Map.Name == "Eastern Kingdoms");
        Assert.Equal(13,atlas.FlightChart["flight:67"].MapId);
        Assert.Equal(13,atlas.FlightChart["flight:85"].MapId);
        Assert.Equal(2537,atlas.FlightChart["flight:3126"].MapId);
        Assert.All(atlas.FlightContinents,id => Assert.Contains(pages,p => p.Map.Id == id));
        Assert.All(pages.SelectMany(p => p.Markers), m =>
        {
            Assert.True(m.Position.Valid);
            Assert.Null(m.Pin.FlightUndiscovered);
        });
        var output = Environment.GetEnvironmentVariable("AZEROTHAICOMPANION_UI_PREVIEW");
        using var sheet = output == null ? null : new Bitmap(4*300, ((pages.Count+3)/4)*224);
        using var g = sheet == null ? null : Graphics.FromImage(sheet);
        foreach (var page in pages)
        {
            using var image = RetailMapImage.FlightBackground(atlas,page.Map.Id);
            Assert.True(image != null, $"Missing Retail flight artwork for {page.Map.Id} {page.Map.Name}");
            var x = pages.IndexOf(page)%4*300;
            var y = pages.IndexOf(page)/4*224;
            g?.DrawImage(image,x,y,300,200);
            foreach (var m in page.Markers)
                g?.FillEllipse(Brushes.Cyan,x+(int)(m.Position.X*300)-2,y+(int)(m.Position.Y*200)-2,4,4);
            g?.DrawString(page.Map.Name,SystemFonts.DefaultFont,Brushes.White,x,y+202);
        }
        if (output != null)
        {
            Directory.CreateDirectory(output);
            sheet!.Save(Path.Combine(output,"retail-atlas.png"));
        }
    }

    [Fact]
    public void RetailFlightOverviewIncludesAllMapsAndCanFocusDirectLinks()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                var state = RetailTests.State();
                var flights = RetailAtlas.For(state).Flights.Flights.Where(f => f.MapId != null).ToList();
                var source = flights.Single(f => f.Id == "flight:2");
                var proof = flights.Select(f => new FlightObservation(f.Id, f.Name, f.MapId!.Value, false, 100, "TaxiWindow")).ToList();
                state = state with { TravelKnowledge = new(RetailAtlas.Client, proof, []) };
                var origin = new MapPoi(source.Id, source.MapId!.Value, source.Name, "Flight", source.X!.Value, source.Y!.Value, "Fixture");
                using var form = new TravelMapForm(origin, state, []) { Opacity = 0 };
                form.Show();
                var regions = Descendants(form).OfType<ComboBox>().Single(c => c.AccessibleName == "Region");
                var locations = Descendants(form).OfType<ComboBox>().Single(c => c.AccessibleName == "Location");
                var page = Assert.IsType<TravelMapPage>(regions.SelectedItem);
                Assert.NotEmpty(page.Lines);
                Assert.Contains(page.Markers, m => !m.Origin && !m.Direct && m.Color == Color.Red);
                Assert.Contains(page.Markers, m => !m.Origin && !m.Direct && m.Color == Color.Ivory);
                var pages = regions.Items.OfType<TravelMapPage>().ToArray();
                var mapped = pages.SelectMany(p => p.Markers).Select(m => m.Pin.Id).ToArray();
                Assert.Equal(mapped.Length, mapped.Distinct().Count());
                var unplaced = Descendants(form).OfType<ListBox>().Single();
                Assert.Equal(RetailAtlas.For(state).Flights.Flights.Count, mapped.Length + unplaced.Items.Count);
                foreach (var id in new[] { 12,13,101,113,424,572,619,875,876,905,948,1550,1978,2274,2537,830,882,885 })
                    Assert.Contains(pages, p => p.Map.Id == id);
                Assert.True(mapped.Length > 700);
                var preview = Environment.GetEnvironmentVariable("AZEROTHAICOMPANION_UI_PREVIEW");
                if (preview != null)
                {
                    Directory.CreateDirectory(preview);
                    File.WriteAllLines(Path.Combine(preview, "retail-pages.txt"),
                        pages.Select(p => $"{p.Map.Id} {p.Map.Name} {p.Markers.Count}"));
                }
                using var image = new Bitmap(form.Width, form.Height);
                form.DrawToBitmap(image, new(Point.Empty, image.Size));
                if (Environment.GetEnvironmentVariable("AZEROTHAICOMPANION_UI_PREVIEW") is { } output)
                {
                    Directory.CreateDirectory(output);
                    image.Save(Path.Combine(output, "retail-flight.png"));
                }
                locations.SelectedIndex = page.Markers.FindIndex(m => m.Direct);
                var selected = locations.SelectedItem;
                var toggle = Descendants(form).OfType<CheckBox>().Single();
                toggle.Checked = true;
                Assert.True(locations.Items.Count < page.Markers.Count);
                Assert.All(Assert.IsType<TravelMapPage>(regions.SelectedItem).Markers, m => Assert.True(m.Direct || m.Origin));
                Assert.Equal(selected, locations.SelectedItem);
                toggle.Checked = false;
                Assert.Equal(selected, locations.SelectedItem);
                regions.SelectedItem = pages.Single(p => p.Map.Id == 905);
                Assert.Equal(3,locations.Items.Count);
                locations.SelectedIndex = 0;
                Assert.NotEmpty(Assert.IsType<TravelMapPage>(regions.SelectedItem).Markers);
                regions.SelectedIndex = regions.Items.Count - 1;
                Assert.True(unplaced.Visible);
                regions.SelectedIndex = 0;
                Assert.False(unplaced.Visible);
                Assert.Equal(origin.Name,locations.SelectedItem);
            }
            catch (Exception ex) { failure = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure != null) throw failure;
    }

    [Fact]
    public void TravelLinksOpenLocalMapsFromTheSelectedPoint()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                var state = Alliance();
                using var owner = new Form { Opacity = 0, ShowInTaskbar = false, ClientSize = new(490, 510) };
                using var view = new SelectedPoiView { Dock = DockStyle.Fill };
                owner.Controls.Add(view);
                owner.Show();
                var text = Descendants(view).OfType<RichTextBox>().Single();
                MapPoi? requested = null;
                MapPoi? destination = null;
                view.DestinationRequested += pin => destination = pin;
                view.TravelMapRequested += pin => requested = pin;
                foreach (var pin in new[] { FlightReferences.MapPoints(1453).Single(p => p.Id == "flight:2"),
                    TransportMapReferences.MapPoints(state, 1437).Single(p => p.Id == "spf:dock:9"),
                    TransportMapReferences.MapPoints(state, 1453).Single(p => p.Id == "transport-reference:sw:tram") })
                {
                    view.Display(pin, state);
                    Application.DoEvents();
                    var index = text.Text.IndexOf("Show me where I can " + (pin.Category == "Flight" ? "fly." : "travel."), StringComparison.Ordinal);
                    Assert.True(index >= 0, text.Text);
                    text.Select(index, 1);
                    Assert.False(text.SelectionFont!.Underline);
                    Assert.True(text.SelectionIndent > 0);
                    text.Select(index, 0);
                    var point = new Point(text.ClientSize.Width - 8, text.GetPositionFromCharIndex(index).Y + 6);
                    typeof(Control).GetMethod("OnMouseMove", BindingFlags.NonPublic | BindingFlags.Instance)!
                        .Invoke(text, [new MouseEventArgs(MouseButtons.None, 0, point.X, point.Y, 0)]);
                    Assert.Equal(Cursors.Hand, text.Cursor);
                    view.RefreshContext(state);
                    Application.DoEvents();
                    if (Environment.GetEnvironmentVariable("AZEROTHAICOMPANION_UI_PREVIEW") is { } preview)
                    {
                        Directory.CreateDirectory(preview);
                        using var paper = new Bitmap(view.Width, view.Height);
                        view.DrawToBitmap(paper, new(Point.Empty, paper.Size));
                        paper.Save(Path.Combine(preview, pin.Category + "-choice.png"));
                    }
                    Click(text, point);
                    Assert.Equal(pin, requested);
                    if (pin.Category == "Boat")
                    {
                        var start = text.Text.IndexOf("Auberdine, Darkshore", StringComparison.Ordinal);
                        var end = text.Text.IndexOf(')', start);
                        Assert.True(text.GetLineFromCharIndex(end) > text.GetLineFromCharIndex(start));
                        Click(text, new Point(4, text.GetPositionFromCharIndex(end).Y + 5));
                        Assert.Equal("spf:dock:10", destination?.Id);
                    }
                    Assert.Contains(TravelMapPage.Create(pin, state, []), page => page.Markers.Count > 1);
                    using var map = new TravelMapForm(pin, state, []) { Opacity = 0 };
                    map.Show(owner);
                    Application.DoEvents();
                    using var image = new Bitmap(map.Width, map.Height);
                    map.DrawToBitmap(image, new(Point.Empty, image.Size));
                    if (Environment.GetEnvironmentVariable("AZEROTHAICOMPANION_UI_PREVIEW") is { } output)
                    {
                        Directory.CreateDirectory(output);
                        image.Save(Path.Combine(output, pin.Category + "-overview.png"));
                    }
                }
                destination = null;
                view.Display(new MapPoi("area:5879",84,"Boat to Boralus Harbor, Tiragarde Sound","Landmark",
                    .2,.3,"Exported game map · Game area POI API"), RetailTests.State());
                Application.DoEvents();
                Assert.DoesNotContain("Fare: free", text.Text);
                var link = text.Text.LastIndexOf("Boralus Harbor", StringComparison.Ordinal);
                Assert.True(link > text.Text.IndexOf("Destinations from here:", StringComparison.Ordinal) && link > 0, text.Text);
                var location = text.GetPositionFromCharIndex(link);
                Click(text, new Point(location.X + 4, location.Y + 5));
                Assert.Equal(1161, destination?.MapId);
            }
            catch (Exception error) { failure = error; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        Assert.Null(failure);
    }

    [Fact]
    public void FlightsShowEligibleContinentsAndKeepDiscoverySeparateFromDeparture()
    {
        var state = Alliance();
        state = state with { TravelKnowledge = new(SqliteKnowledgeStore.ClientKey(state)!,
            [new("flight:4", "Learned", 1436, false, 1000, "TaxiWindow"),
             new("flight:5", "Unlearned", 1433, true, 1000, "TaxiWindow")], []) };
        var pin = FlightReferences.MapPoints(1453).Single(p => p.Id == "flight:2");
        var pages = TravelMapPage.Create(pin, state, []);
        Assert.Equal(1415, pages[0].Map.Id);
        Assert.Contains(pages, p => p.Map.Id == 1414);
        var markers = pages.SelectMany(p => p.Markers).ToDictionary(m => m.Pin.Id);
        Assert.Equal(Color.LimeGreen, markers[pin.Id].Color);
        Assert.Null(markers[pin.Id].Pin.FlightUndiscovered);
        Assert.Equal(Color.Ivory, markers["flight:4"].Color);
        Assert.Equal(Color.Red, markers["flight:5"].Color);
        Assert.Equal(Color.Red, markers["flight:6"].Color);
        Assert.Contains((pin.Id, "flight:4"), pages[0].Lines);
        Assert.DoesNotContain(markers.Values, m => m.Pin.Faction == "Horde" || m.Pin.ClassToken == "DRUID");
        Assert.Contains(markers.Values, m => m.Pin.Faction == "Neutral");
    }

    [Fact]
    public void BoatMapIncludesTheIntermediateStopWithoutDrawingAShortcut()
    {
        var state = Alliance();
        var dock = TransportMapReferences.MapPoints(state, 1437).Single(p => p.Id == "spf:dock:9");
        var page = Assert.Single(TravelMapPage.Create(dock, state, []));
        Assert.Equal(947, page.Map.Id);
        Assert.Equal(3, page.Markers.Count);
        Assert.Contains("Stay aboard via Southshore", page.Markers[2].Label);
        Assert.Equal([(dock.Id, "spf:dock:17"), ("spf:dock:17", "spf:dock:10")], page.Lines);
    }

    [Theory]
    [InlineData("spf:dock:25","Auberdine, Darkshore","spf:dock:24",1439,"Alliance","71139")]
    [InlineData("spf:portal:1","Rut'theran Village","spf:portal:2",1438,"Alliance","71139")]
    [InlineData("transport-reference:sw:tram","Deeprun Tram · Ironforge","transport-reference:if:tram",1455,"Alliance","71139")]
    [InlineData("spf:dock:15","Feralas","spf:dock:16",1444,"Alliance","71139")]
    [InlineData("spf:dock:12","Grom'gol, Stranglethorn","spf:dock:11",1434,"Horde","71139")]
    [InlineData("spf:dock:25","Auberdine, Darkshore","spf:dock:24",1439,"Alliance","71309")]
    public void DestinationActivationFocusesTheExactPoiAndReplacesSelectedDetails(string sourceId,string label,string targetId,int targetMap,string faction,string build)
    {
        Exception? failure=null;var directory=Path.Combine(Path.GetTempPath(),"AzerothAICompanion-transport-links-"+Guid.NewGuid());
        var thread=new Thread(()=>
        {
            try
            {
                var now=DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                var state=ContextMerger.Apply(null,ContextTests.Update()) with{NavigationOptions=new(Enabled:false)};
                state.Sections["character"].Data!["faction"]=faction;
                state.Sections["client"].Data!["build"]=build;
                var source=LocalNavigationPlanner.Travel.MapPoints!
                    .Concat(TransportMapReferences.MapPoints(state,1453)).DistinctBy(pin=>pin.Id).Single(pin=>pin.Id==sourceId);
                state=state with{Telemetry=new("available",now,new(){["mapId"]=source.MapId,["x"]=.5,["y"]=.5})};
                var before=JsonSerializer.Serialize(state,Protocol.Json);
                using var view=new AdviceView(()=>(null,"Fixture"),states:()=>[state],compact:true);
                using var form=new MapForm(()=>[state],directory,state.CharacterId,companion:view,useLocalRouting:false)
                    {Opacity=0,ShowInTaskbar=false};
                form.Show();form.PerformLayout();
                var sourcePoint=form.Canvas.Points.Single(pin=>pin.Id==sourceId);
                var position=form.Canvas.View.Project(new(sourcePoint.X,sourcePoint.Y),form.Canvas.Width,form.Canvas.Height);
                Click(form.Canvas,new((int)position.X,(int)position.Y));
                Assert.True(form.PoiWindow().Visible);
                var details=Descendants(form.PoiWindow()).OfType<SelectedPoiView>().Single();
                var text=Descendants(details).OfType<RichTextBox>().Single();
                var heading=text.Text.IndexOf("Destinations from here:",StringComparison.Ordinal);Assert.True(heading>=0,text.Text);
                var at=text.Text.IndexOf(label,heading,StringComparison.Ordinal);Assert.True(at>=0,text.Text);
                text.Select(at,0);text.ScrollToCaret();Application.DoEvents();
                var link=text.GetPositionFromCharIndex(at+Math.Min(3,label.Length-1));link.Offset(2,2);
                Click(text,link);Application.DoEvents();
                Assert.Equal(targetMap,form.Canvas.Tag);
                var target=TransportMapReferences.MapPoints(state,targetMap).Single(pin=>pin.Id==targetId);
                Assert.Contains(target.Name,text.Text);Assert.True(form.PoiWindow().Visible);
                var focused=form.Canvas.View.Project(new(target.X,target.Y),form.Canvas.Width,form.Canvas.Height);
                var art=form.Canvas.View.Rectangle(form.Canvas.Width,form.Canvas.Height);
                // Center the destination as far as the artwork edges allow.
                Assert.Equal(Math.Clamp(form.Canvas.Width/2d,form.Canvas.Width-art.Width+target.X*art.Width,target.X*art.Width),focused.X,5);
                Assert.Equal(Math.Clamp(form.Canvas.Height/2d,form.Canvas.Height-art.Height+target.Y*art.Height,target.Y*art.Height),focused.Y,5);
                Assert.Equal(target.Id,form.Canvas.HitTest(new((int)focused.X,(int)focused.Y))!.Id);
                Assert.Equal(before,JsonSerializer.Serialize(state,Protocol.Json));
                if(Environment.GetEnvironmentVariable("AZEROTHAICOMPANION_UI_PREVIEW") is {} output)
                {
                    Directory.CreateDirectory(output);
                    var dialog = form.PoiWindow();
                    using var paper = new Bitmap(dialog.Width, dialog.Height);
                    dialog.DrawToBitmap(paper, new Rectangle(Point.Empty, paper.Size));
                    paper.Save(Path.Combine(output, "poi-" + targetId.Replace(':','-') + ".png"));
                    using var bitmap=new Bitmap(form.Width,form.Height);
                    form.DrawToBitmap(bitmap,new(Point.Empty,bitmap.Size));bitmap.Save(Path.Combine(output,"destination-"+targetId.Replace(':','-')+".png"));
                }
                var existing = form.PoiWindow();
                var goodbye = Descendants(existing).OfType<Button>().Single(b => b.Name == "PoiGoodbye");
                Assert.Equal("Goodbye", goodbye.Text);
                Assert.True(goodbye.PointToScreen(Point.Empty).Y >= details.PointToScreen(new(0, details.Height)).Y);
                goodbye.PerformClick();
                Assert.False(existing.Visible);
                Click(form.Canvas, new((int)focused.X, (int)focused.Y));
                Assert.True(existing.Visible);
                existing.Close();
                Assert.False(existing.Visible);
                Click(form.Canvas, new((int)focused.X, (int)focused.Y));
                Assert.Same(existing, form.PoiWindow());
                Assert.True(existing.Visible);
            }
            catch(Exception error){failure=error;}
        });
        thread.SetApartmentState(ApartmentState.STA);thread.Start();thread.Join();
        try{Assert.Null(failure);}finally{Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();if(Directory.Exists(directory))Directory.Delete(directory,true);}
    }

    [Theory]
    [InlineData("Portal to the Village", true)]
    [InlineData("City Portal", true)]
    [InlineData("Portal Room", false)]
    [InlineData("Watchtower", false)]
    public void LandmarkPortalArtworkIsSharedAcrossMaps(string name, bool portal)
    {
        var pin = new MapPoi("fixture", 1, name, "Landmark", .3, .4, "Fixture");
        Assert.Equal(portal ? MapPoiSymbol.Portal : MapPoiSymbol.Tower, MapPoiIcons.SymbolFor(pin));
        Assert.Equal(portal ? "Portal" : "Landmark", MapPoiTooltip.Format(pin, null).ReplaceLineEndings("\n").Split('\n')[1]);
        Assert.Equal("Landmark", pin.Category);
        Assert.Equal(MapPoiSymbol.Portal, MapPoiIcons.SymbolFor(pin with { PortalDeparture = true }));
    }

    [Fact]
    public void DungeonEntrancesHaveDistinctNativeArtworkAndLabelsFromTransportPortals()
    {
        var portal=new MapPoi("portal",1457,"Portal to Rut'theran Village","Portal",.3,.4,"Fixture");
        var dungeon=portal with{Name="Blackrock Spire",Category="Dungeon"};
        Assert.Equal(MapPoiSymbol.Portal,MapPoiIcons.SymbolFor(portal));
        Assert.Equal(MapPoiSymbol.DungeonEntrance,MapPoiIcons.SymbolFor(dungeon));
        Assert.Equal(MapPoiSymbol.DungeonEntrance,MapPoiIcons.SymbolFor(dungeon with{Category="Portal"}));
        Assert.DoesNotContain("Dungeon",MapPoiIcons.Label(MapPoiSymbol.Portal));
        using var bitmap=new Bitmap(180,80);using var graphics=Graphics.FromImage(bitmap);graphics.Clear(Color.FromArgb(69,61,42));
        MapPoiIcons.Draw(graphics,MapPoiSymbol.Portal,new(40,40),36,Color.MediumPurple);
        MapPoiIcons.Draw(graphics,MapPoiSymbol.DungeonEntrance,new(130,40),36,Color.MediumPurple);
        var differences=0;for(var x=0;x<36;x++)for(var y=0;y<36;y++)if(bitmap.GetPixel(22+x,22+y)!=bitmap.GetPixel(112+x,22+y))differences++;
        Assert.True(differences>300);
        if(Environment.GetEnvironmentVariable("AZEROTHAICOMPANION_UI_PREVIEW") is {} output){Directory.CreateDirectory(output);bitmap.Save(Path.Combine(output,"portal-and-dungeon-icons.png"));}
    }

    private static void Click(Control control,Point point)
    {
        foreach(var method in new[]{"OnMouseDown","OnMouseUp"})typeof(Control).GetMethod(method,BindingFlags.NonPublic|BindingFlags.Instance)!
            .Invoke(control,[new MouseEventArgs(MouseButtons.Left,1,point.X,point.Y,0)]);
    }
    private static IEnumerable<Control> Descendants(Control root)=>root.Controls.Cast<Control>().SelectMany(child=>new[]{child}.Concat(Descendants(child)));
}
