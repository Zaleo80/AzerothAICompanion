using System.Drawing;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows.Forms;
using AzerothAICompanion.Bridge;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class RetainedNavigationMapTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ColdMapShellHidesPreviousGeometryUntilDrawPathIsClicked(bool reachedHistoricalEndpoint)
    {
        var directory = Path.Combine(Path.GetTempPath(), "AzerothAICompanion-retained-map-" + Guid.NewGuid());
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                const string source = "https://example.com/fixture-road";
                var a = new NavigationNode("start", "Saved road start", 1432, .2, .3, source);
                var b = new NavigationNode("goal", "Saved destination", 1432, .7, .3, source);
                var state = ContextMerger.Apply(null, ContextTests.Update()) with {
                    Advice = new(NextSteps: "1. Visit Saved destination.\n2. Visit Onward destination.", Navigation: "Keep the previous directions readable."),
                    AdviceMapPins = [new("onward",1455,"Onward destination","Landmark",.5,.3,"Fixture",source,NextStep:true)],
                    AssessedAt = now - 4000, Telemetry = new("available", now - 3600,
                        new() { ["mapId"] = 1432, ["x"] = .2, ["y"] = .3 }),
                    MapObservation = new("available", now, new() { ["mapId"] = 1432,
                        ["worldSize"] = new JsonObject { ["width"] = 4000, ["height"] = 3000 } }),
                    NavigationNetwork = new("Forever/1.60.1/71139", now - 4000, now + 1000, [a, b],
                        [new("road", a.Id, b.Id, "Walk", 100, 0, "Any", [], [a.Position, b.Position], source,
                            "Sourced fixture road", true, GeometryKind: "Road")], [new(1, b.Id)], [new("Fixture road", source)]) };
                state = state with { AssessedSections = new(state.Sections),
                    Sections = new(state.Sections) { ["equipment"] = new("available", now, new() { ["fixture"] = true }) },
                    PendingEvents = [new(state.SessionId, new(1, "equipment_changed", "fixture", now), now)] };
                var before = JsonSerializer.Serialize(state, Protocol.Json);
                var preferences = new SqliteMapPreferencesStore(directory);
                preferences.Save(state.CharacterId, new(new() { ["Route"] = true, ["Landmark"] = false },
                    new() { ["Research pins"] = false, ["Game POIs"] = false, ["Reference POIs"] = false },
                    FollowPlayer: false, MapId: 1432));
                using var view = new AdviceView(() => (null, "Fixture"), states: () => [state], compact: true);
                using var map = new MapForm(() => [state], directory, state.CharacterId,
                    useLocalRouting:false,readVisual: reachedHistoricalEndpoint ? _ => new VisualLocationPacket(VisualLocationPacket.HashCharacter(state.CharacterId),
                        1432, b.X, b.Y, null, now, 1) : null, companion: view)
                    { Opacity = 0, ShowInTaskbar = false, Size = new(1440, 900) };
                map.Show(); map.PerformLayout(); Application.DoEvents();
                var paths = map.Canvas.Points.Where(point => point.Category == "Route" && point.Geometry == "Path").ToList();
                Assert.Empty(paths);
                static IEnumerable<Control> Children(Control parent) => parent.Controls.Cast<Control>()
                    .SelectMany(child => new[] { child }.Concat(Children(child)));
                Assert.DoesNotContain(Children(view).OfType<TabPage>(),tab=>tab.Text=="Navigation");
                var draw=Children(map).OfType<Button>().Single(button=>button.Name=="RefreshRoute");
                Assert.True(draw.Enabled); draw.PerformClick(); Application.DoEvents();
                paths = map.Canvas.Points.Where(point => point.Category == "Route" && point.Geometry == "Path").ToList();
                Assert.NotEmpty(paths); Assert.All(paths, path => Assert.Equal(1432, path.MapId));
                Assert.Contains(paths, path => path.ShapePoints!.Contains(a.Position) && path.ShapePoints.Contains(b.Position));
                Assert.Equal(before, JsonSerializer.Serialize(state, Protocol.Json));
                Assert.False(ObservationEngine.AutomaticReady(state, now));
                Assert.False(preferences.Read(state.CharacterId)!.Categories["Landmark"]);
                if (Environment.GetEnvironmentVariable("AZEROTHAICOMPANION_UI_PREVIEW") is { } preview)
                {
                    Directory.CreateDirectory(preview);
                    using var bitmap = new Bitmap(map.Width, map.Height);
                    map.DrawToBitmap(bitmap, new(Point.Empty, bitmap.Size));
                    bitmap.Save(Path.Combine(preview, "retained-navigation-map.png"));
                }
            }
            catch (Exception error) { failure = error; }
        });
        thread.SetApartmentState(ApartmentState.STA); thread.Start(); thread.Join();
        try { Assert.Null(failure); }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (Directory.Exists(directory)) Directory.Delete(directory, true);
        }
    }
}
