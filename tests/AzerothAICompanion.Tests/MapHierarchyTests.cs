using System.Drawing;
using System.Reflection;
using System.Windows.Forms;
using AzerothAICompanion.Bridge;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class MapHierarchyTests
{
    [Fact]
    public void RealmPathsUseOnlyTheSelectedAtlas()
    {
        using var bar = new MapBreadcrumb();
        var atlas = RetailAtlas.For(RetailTests.State());
        void Check(int id, string expected)
        {
            bar.Display(atlas.Maps.Single(m => m.Id == id), atlas.Maps, atlas.Hierarchy);
            Assert.Equal(expected, bar.AccessibleName);
        }
        Check(84, "Cosmos > Azeroth > Eastern Kingdoms > Elwynn Forest > Stormwind City");
        Check(882, "Cosmos > Argus > Eredath");
        Check(101, "Cosmos > Outland");
        Check(572, "Cosmos > Draenor");
        Check(1550, "Cosmos > Shadowlands");
        Check(2200, "Cosmos > Emerald Dream");
        Check(2371, "Cosmos > Káresh");
        Check(645, "Cosmos > The Twisting Nether");
        Check(2202, "Cosmos > The Great Dark Beyond > Azewrath");
        bar.Display(MapCatalog.Maps.Single(m => m.Id == 1453), MapCatalog.Maps);
        Assert.Equal("Cosmos > Azeroth > Eastern Kingdoms > Elwynn Forest > Stormwind City", bar.AccessibleName);
        var unknown = new MapDefinition(905, "Unknown", "", "", "", []);
        bar.Display(unknown, [unknown], new MapHierarchy([]));
        Assert.Equal("Unknown", bar.AccessibleName);
    }
    [Fact]
    public void OffsetLabelArrowHasARedHeadAtTheLandAndADarkShadow()
    {
        using var bitmap = new Bitmap(64, 48);
        using var graphics = Graphics.FromImage(bitmap);
        graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        var label = new RectangleF(4, 12, 16, 16);
        MapCanvas.DrawTargetArrow(graphics, label, new(12, 20), 1);
        Assert.Equal(0, bitmap.GetPixel(12, 20).A);
        MapCanvas.DrawTargetArrow(graphics, label, new(52, 20), 1);
        Assert.True(bitmap.GetPixel(30, 20).R > 200);
        Assert.True(bitmap.GetPixel(46, 22).R > 180);
        var shadow = bitmap.GetPixel(30, 22);
        Assert.True(shadow.A > 0 && shadow.R < 60);
        Assert.Equal(0, bitmap.GetPixel(55, 20).A);
    }

    [Fact]
    public void NeighborLandAndCroppedEdgesUseTheViewportWithoutAddingLabels()
    {
        using var canvas = new MapCanvas { Size = new Size(1002, 668), Neighbors = new(1426) };
        Assert.Empty(canvas.MapTargets);
        Assert.Equal(1437, canvas.HitTestMap(new(790, 53))?.MapId);
        Assert.Equal(1427, canvas.HitTestMap(new(620, 553))?.MapId);
        Assert.Equal(1432, canvas.HitTestMap(new(962, 334))?.MapId);
        Assert.Null(canvas.HitTestMap(new(500, 334)));
        Assert.Null(canvas.HitTestMap(new(0, 334)));
        canvas.View.ZoomAt(2, 501, 334, 1002, 668);
        Assert.Null(canvas.HitTestMap(new(950, 334)));
        Assert.Equal(1432, canvas.HitTestMap(new(999, 260))?.MapId);
        // Just south of the three-zone junction, the Badlands outline comes first.
        Assert.Equal(1418, canvas.HitTestMap(new(999, 334))?.MapId);
        Assert.Null(canvas.HitTestMap(new(1002, 334)));
        canvas.View.Fit();
        canvas.Neighbors = new(1432);
        Assert.Equal(1426, canvas.HitTestMap(new(10, 334))?.MapId);
        Assert.Equal(1437, canvas.HitTestMap(new(501, 6))?.MapId);
        Assert.Null(canvas.HitTestMap(new(501, 45)));
        canvas.Neighbors = new(1455);
        Assert.Null(canvas.HitTestMap(new(1, 334)));
    }

    [Fact]
    public void ContinentalSelectionFollowsArtworkAndPreservesCityTargets()
    {
        var hierarchy = MapCatalog.Hierarchy(ContextMerger.Apply(null, ContextTests.Update()));
        using var canvas = new MapCanvas { Size = new Size(1002, 668) };
        foreach (var parent in new[] { 947, 1414, 1415 })
        {
            canvas.MapTargets = hierarchy.Targets(parent).ToList();
            foreach (var target in canvas.MapTargets.Where(t => t.Bounds != null))
            {
                var anchor = target.Kind == "City" ? target.Bounds!.Apply(new(.5, .5))
                    : Assert.IsType<MapSelectionArea>(MapSelectionArea.For(target)).Anchor;
                var point = new Point((int)Math.Round(anchor.X * 1002), (int)Math.Round(anchor.Y * 668));
                Assert.Equal(target.MapId, canvas.HitTestLand(point)?.MapId);
            }
        }
        canvas.MapTargets = hierarchy.Targets(1414).ToList();
        Assert.Equal(1456, canvas.HitTestMap(new(465, 381))?.MapId);
        Assert.Equal(1456, canvas.HitTestLand(new(465, 394))?.MapId);
        Assert.Null(canvas.HitTestLand(new(620, 560)));
        Assert.Equal(1449, canvas.HitTestLand(new(508, 566))?.MapId);
        Assert.Equal(1446, canvas.HitTestLand(new(538, 566))?.MapId);
        canvas.View.ZoomAt(3, 510, 566, canvas.Width, canvas.Height);
        Assert.Equal(1449, canvas.HitTestMap(new(504, 566))?.MapId);
        Assert.Equal(1446, canvas.HitTestMap(new(594, 566))?.MapId);
        Assert.Contains("48–55", MapSelectionArea.Tooltip(hierarchy.Find(1449)!));
        Assert.Equal("Open Thunder Bluff", MapSelectionArea.Tooltip(hierarchy.Find(1456)!));
    }

    [Fact]
    public void CurrentClientTablesProvideCityRegionContinentWorldAndAllBundledRegions()
    {
        var state = ContextMerger.Apply(null, ContextTests.Update());
        var hierarchy = MapCatalog.Hierarchy(state);
        foreach (var (city, region, continent) in new[] { (1453, 1429, 1415), (1454, 1411, 1414),
                     (1455, 1426, 1415), (1456, 1412, 1414), (1457, 1438, 1414), (1458, 1420, 1415) })
        {
            Assert.Equal(region, hierarchy.Find(city)!.ParentMapId);
            Assert.Equal(continent, hierarchy.Find(region)!.ParentMapId);
            Assert.Equal(947, hierarchy.Find(continent)!.ParentMapId);
            var origin = new MapPoint(.43, .57);
            var world = hierarchy.Project(origin, city, 947)!;
            var roundTrip = hierarchy.Project(world, 947, city)!;
            Assert.Equal(origin.X, roundTrip.X, 10); Assert.Equal(origin.Y, roundTrip.Y, 10);
            Assert.Contains(hierarchy.Targets(continent), m => m.MapId == city);
        }
        foreach (var map in MapCatalog.Maps.Where(m => m.Id != 947)) Assert.NotNull(hierarchy.Find(map.Id));
        Assert.Null(hierarchy.Project(new(.5, .5), 2521, 947)); // No client world placement for this separate map.
        Assert.Contains(hierarchy.Targets(947), m => m.MapId == 2521 && m.Bounds is null);
        Assert.Null(MapCatalog.Hierarchy(state with { Sections = [] }).Find(1455));
        var otherBuild = ContextMerger.Apply(null, ContextTests.Update());
        otherBuild.Sections["client"].Data!["build"] = "99999";
        Assert.NotNull(MapCatalog.Hierarchy(otherBuild).Find(1455));
    }

    [Fact]
    public void RoutesProjectAcrossAncestorsAndClipWithoutJoiningUnseenExcursions()
    {
        var hierarchy = new MapHierarchy([new(1, null, "World", null),
            new(2, 1, "Region", new(.2, .3, .4, .4)), new(3, 2, "City", new(.25, .25, .5, .5))]);
        var route = new MapPoi("route", 3, "Sourced road", "Route", .2, .4, "Fixture",
            Geometry: "Path", ShapePoints: [new(.2, .4), new(.8, .6)], RouteDestination: true);
        var world = Assert.Single(hierarchy.Routes([route], 1));
        Assert.Equal(1, world.MapId); Assert.False(world.RouteDestination); Assert.True(world.Valid);
        Assert.Equal(.34, world.ShapePoints![0].X, 10); Assert.Equal(.48, world.ShapePoints[0].Y, 10);
        Assert.Equal(route, Assert.Single(hierarchy.Routes([route], 3)));
        var excursion = route with { MapId = 2, ShapePoints = [new(.3, .4), new(.9, .4), new(.9, .6), new(.3, .6)] };
        var fragments = hierarchy.Routes([excursion], 3).ToList();
        Assert.Equal(2, fragments.Count); Assert.All(fragments, p => Assert.True(p.Valid));
        Assert.Equal(1, fragments[0].ShapePoints![^1].X); Assert.Equal(1, fragments[1].ShapePoints![0].X);
        Assert.Empty(hierarchy.Routes([route], 99));
        var overlap = new MapHierarchy([new(1, null, "World", null),
            new(2, 1, "Region", new(.2, .3, .4, .4)), new(3, 1, "Region", new(.2, .3, .4, .4))]);
        Assert.Empty(overlap.Routes([route with { MapId = 2 }], 3));
        Assert.Single(overlap.Routes([route with { MapId = 2 }], 1));
        Assert.Null(hierarchy.VisiblePosition(new(.1, .1), 2, 3));
        Assert.Null(new MapHierarchy([new(1, 2, "A", new(0, 0, 1, 1)), new(2, 1, "B", new(0, 0, 1, 1))])
            .Project(new(.5, .5), 1, 99));
    }

    [Fact]
    public void ActualMouseNavigationAndPlayerButtonKeepBrowsingLocalAndRestorePlayerMap()
    {
        Exception? failure = null;
        var directory = Path.Combine(Path.GetTempPath(), "AzerothAICompanion-map-navigation-" + Guid.NewGuid());
        var thread = new Thread(() =>
        {
            try
            {
                var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                var state = ContextMerger.Apply(null, ContextTests.Update()) with
                { Telemetry = new("available", now, new() { ["mapId"] = 1455, ["x"] = .2, ["y"] = .3 }) };
                using var form = new MapForm(() => [state], directory, state.CharacterId) { Opacity = 0, ShowInTaskbar = false };
                form.Show(); form.PerformLayout();
                var canvas = form.Canvas;
                void Mouse(string method, MouseButtons button, Point point) => typeof(MapCanvas)
                    .GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(canvas,
                        [new MouseEventArgs(button, 1, point.X, point.Y, 0)]);
                void Right() => Mouse("OnMouseUp", MouseButtons.Right, new(400, 300));
                void Open(int id)
                {
                    var target = canvas.MapTargets.Single(t => t.MapId == id);
                    var bounds = target.Bounds!;
                    var pixel = canvas.View.Project(bounds.Apply(new(.5, .5)), canvas.Width, canvas.Height);
                    var point = new Point((int)Math.Round(pixel.X), (int)Math.Round(pixel.Y));
                    Assert.Equal(id, canvas.HitTestMap(point)!.MapId);
                    Mouse("OnMouseDown", MouseButtons.Left, point); Mouse("OnMouseUp", MouseButtons.Left, point);
                    Assert.Equal(id, canvas.Tag);
                }
                Assert.Equal(1455, canvas.Tag);
                Right(); Assert.Equal(1426, canvas.Tag); Assert.NotNull(canvas.Player);
                void Neighbor(int id, int x)
                {
                    // A POI can cover the edge midpoint at smaller viewport sizes and takes click priority.
                    var point = Enumerable.Range(0, canvas.Height)
                        .OrderBy(y => Math.Abs(y - canvas.Height / 2))
                        .Select(y => new Point(x, y))
                        .First(p => canvas.HitTest(p) is null && canvas.HitTestTravel(p) is null
                            && canvas.HitTestMap(p)?.MapId == id);
                    Mouse("OnMouseMove", MouseButtons.None, point);
                    Assert.Equal(Cursors.Hand, canvas.Cursor);
                    Assert.DoesNotContain(canvas.MapTargets, t => t.MapId == id);
                    Mouse("OnMouseDown", MouseButtons.Left, point);
                    Mouse("OnMouseUp", MouseButtons.Left, point);
                    Assert.Equal(id, canvas.Tag);
                    Assert.NotEqual(Cursors.Hand, canvas.Cursor);
                }
                Neighbor(1432, canvas.Width - 3);
                Neighbor(1426, 3);
                Right(); Assert.Equal(1415, canvas.Tag);
                Right(); Assert.Equal(947, canvas.Tag);
                Right(); Assert.Equal(947, canvas.Tag);
                Open(1415); Open(1426); Open(1455);
                Right(); Right();
                Assert.False(new SqliteMapPreferencesStore(directory).Read(state.CharacterId)!.FollowPlayer);
                typeof(MapForm).GetMethod("RefreshMap", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(form, null);
                Assert.Equal(1415, canvas.Tag);
                Open(1455); // A major city can also be opened directly on its continent.
                Right(); Right();
                var button = Descendants(form).OfType<Button>().Single(b => b.Name == "PlayerLocation");
                Assert.True(button.Visible);
                button.PerformClick();
                Assert.False(button.Visible);
                var path = Descendants(form).OfType<MapBreadcrumb>().Single();
                Assert.True(path.Visible);
                Assert.Equal("Cosmos > Azeroth > Eastern Kingdoms > Dun Morogh > Ironforge", path.AccessibleName);
                void Press(Keys key) => typeof(MapBreadcrumb).GetMethod("OnKeyDown", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(path, [new KeyEventArgs(key)]);
                form.Width = 1750;
                form.PerformLayout();
                Press(Keys.Left);
                Press(Keys.Left);
                Press(Keys.Down);
                var menu = (ContextMenuStrip)typeof(MapBreadcrumb).GetField("menu", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(path)!;
                Assert.Equal(new[] { "Eastern Kingdoms", "Kalimdor", "Zephras Isle" },
                    menu.Items.OfType<ToolStripMenuItem>().Select(item => item.Text));
                menu.Close();
                Assert.False(button.Visible);
                Press(Keys.Right);
                Press(Keys.Down);
                menu.Items.OfType<ToolStripMenuItem>().Single(item => item.Text == "Elwynn Forest").PerformClick();
                Assert.Equal(1429, canvas.Tag);
                Assert.EndsWith("Elwynn Forest", path.AccessibleName);
                Press(Keys.Down);
                menu.Items.OfType<ToolStripMenuItem>().Single(item => item.Text == "Stormwind City").PerformClick();
                Assert.Equal(1453, canvas.Tag);
                Assert.Equal("Cosmos > Azeroth > Eastern Kingdoms > Elwynn Forest > Stormwind City", path.AccessibleName);
                Assert.True(button.Visible);
                Press(Keys.Left); Press(Keys.Left); Press(Keys.Left); Press(Keys.Enter);
                Assert.Equal(947, canvas.Tag);
                button.PerformClick();
                Assert.False(button.Visible);
                Assert.Equal(1455, canvas.Tag); Assert.Equal(new MapPoint(.2, .3), canvas.Player);
                // Reset fits the artwork, then pans only as needed to keep the player in view.
                var expected = new MapViewport();
                expected.KeepPlayerVisible(new(.2, .3), canvas.Width, canvas.Height);
                Assert.Equal(expected.Rectangle(canvas.Width, canvas.Height),
                    canvas.View.Rectangle(canvas.Width, canvas.Height));
                Assert.True(new SqliteMapPreferencesStore(directory).Read(state.CharacterId)!.FollowPlayer);
                if (Environment.GetEnvironmentVariable("AZEROTHAICOMPANION_UI_PREVIEW") is { } preview)
                {
                    Directory.CreateDirectory(preview);
                    foreach (var name in new[] { "city", "region", "continent", "world" })
                    {
                        using var bitmap = new Bitmap(form.Width, form.Height);
                        form.DrawToBitmap(bitmap, new(Point.Empty, form.Size));
                        bitmap.Save(Path.Combine(preview, "map-navigation-" + name + ".png"));
                        Right();
                    }
                }
            }
            catch (Exception error) { failure = error; }
        });
        thread.SetApartmentState(ApartmentState.STA); thread.Start(); thread.Join();
        try { Assert.Null(failure); }
        finally { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); if (Directory.Exists(directory)) Directory.Delete(directory, true); }
    }

    [Theory]
    [InlineData("available")]
    [InlineData("unavailable")]
    [InlineData("missing")]
    public void ParentBrowsingWorksWithoutProjectionMetadataAndOverTravelCaptions(string clientStatus)
    {
        Exception? failure = null;
        var directory = Path.Combine(Path.GetTempPath(), "AzerothAICompanion-parent-browsing-" + Guid.NewGuid());
        var thread = new Thread(() =>
        {
            try
            {
                var state = ContextMerger.Apply(null, ContextTests.Update()) with
                { Telemetry = new("available", 1000, new() { ["mapId"] = 1453, ["x"] = .2, ["y"] = .3 }) };
                state.Sections["client"].Data!["build"] = "99999";
                if (clientStatus == "missing") state.Sections.Remove("client");
                else state.Sections["client"] = state.Sections["client"] with { Status = clientStatus };
                using var form = new MapForm(() => [state], directory, state.CharacterId, useLocalRouting: false)
                    { Opacity = 0, ShowInTaskbar = false };
                form.Show(); form.PerformLayout();
                var canvas = form.Canvas;
                var title = (Label)typeof(MapForm).GetField("mapTitle", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(form)!;
                Assert.Equal(1453, canvas.Tag);
                Assert.Empty(title.Text);
                Assert.Contains("Right-click: Elwynn Forest", title.AccessibleName);
                if (clientStatus != "available")
                {
                    Assert.Null(MapCatalog.Hierarchy(state).Find(1453));
                    Assert.Null(MapCatalog.Hierarchy(state).Project(new(.2, .3), 1453, 1429));
                }
                canvas.TravelNotes = [new("fixture", "Sail to arrival", new(.5, .5), "Boat", 1439)];
                var caption = Assert.Single(canvas.TravelLabels).Bounds;
                var click = new Point(caption.Left + 3, caption.Top + 3);
                void Right()
                {
                    foreach (var method in new[] { "OnMouseDown", "OnMouseUp" }) typeof(MapCanvas)
                        .GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(canvas,
                            [new MouseEventArgs(MouseButtons.Right, 1, click.X, click.Y, 0)]);
                }
                Right(); Assert.Equal(1429, canvas.Tag);
                if (clientStatus != "available") Assert.Null(canvas.Player); // Browsing does not authorize cross-map projection.
                typeof(MapForm).GetMethod("RefreshMap", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(form, null);
                Assert.Equal(1429, canvas.Tag);
                var menu = form.ViewItem("Map");
                menu.DropDownItems.OfType<ToolStripMenuItem>().Single(item => item.Text == "Parent map (right-click)").PerformClick();
                Assert.Equal(1415, canvas.Tag);
                Right(); Assert.Equal(947, canvas.Tag);
                Right(); Assert.Equal(947, canvas.Tag);
                Assert.Empty(title.Text);
                Assert.DoesNotContain("Right-click:", title.AccessibleName);
                Assert.False(new SqliteMapPreferencesStore(directory).Read(state.CharacterId)!.FollowPlayer);
            }
            catch (Exception error) { failure = error; }
        });
        thread.SetApartmentState(ApartmentState.STA); thread.Start(); thread.Join();
        try { Assert.Null(failure); }
        finally { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); if (Directory.Exists(directory)) Directory.Delete(directory, true); }
    }

    private static IEnumerable<Control> Descendants(Control root) => root.Controls.Cast<Control>()
        .SelectMany(c => new[] { c }.Concat(Descendants(c)));
}
