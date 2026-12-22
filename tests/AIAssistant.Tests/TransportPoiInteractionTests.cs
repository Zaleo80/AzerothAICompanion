using System.Drawing;
using System.Reflection;
using System.Text.Json;
using System.Windows.Forms;
using AIAssistant.Bridge;
using AIAssistant.Core;

namespace AIAssistant.Tests;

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
                    if (Environment.GetEnvironmentVariable("AIASSISTANT_UI_PREVIEW") is { } preview)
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
                    if (Environment.GetEnvironmentVariable("AIASSISTANT_UI_PREVIEW") is { } output)
                    {
                        Directory.CreateDirectory(output);
                        image.Save(Path.Combine(output, pin.Category + "-overview.png"));
                    }
                }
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
        Exception? failure=null;var directory=Path.Combine(Path.GetTempPath(),"AIAssistant-transport-links-"+Guid.NewGuid());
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
                if(Environment.GetEnvironmentVariable("AIASSISTANT_UI_PREVIEW") is {} output)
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
        if(Environment.GetEnvironmentVariable("AIASSISTANT_UI_PREVIEW") is {} output){Directory.CreateDirectory(output);bitmap.Save(Path.Combine(output,"portal-and-dungeon-icons.png"));}
    }

    private static void Click(Control control,Point point)
    {
        foreach(var method in new[]{"OnMouseDown","OnMouseUp"})typeof(Control).GetMethod(method,BindingFlags.NonPublic|BindingFlags.Instance)!
            .Invoke(control,[new MouseEventArgs(MouseButtons.Left,1,point.X,point.Y,0)]);
    }
    private static IEnumerable<Control> Descendants(Control root)=>root.Controls.Cast<Control>().SelectMany(child=>new[]{child}.Concat(Descendants(child)));
}
