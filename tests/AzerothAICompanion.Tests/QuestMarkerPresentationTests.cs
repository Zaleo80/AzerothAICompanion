using System.Drawing;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Reflection;
using System.Windows.Forms;
using AzerothAICompanion.Bridge;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class QuestMarkerPresentationTests
{
    private static MapPoi Pin(string id, string phase, int quest = 900001) => new(id, 1432, "Fixture keeper", "Quest",
        .5, .5, "Fixture", QuestId: quest, QuestPhase: phase, QuestStart: phase == "Pickup");

    private static CharacterState State() => new()
    {
        Sections = new() { ["quests"] = new("available", 1000, new() { ["active"] = new JsonArray() }) }
    };

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CompletedFollowupNeverReappearsAsAPickupOrNavigationStop(bool historicalFlag)
    {
        var state = State();
        if (historicalFlag) state.Sections["completedQuests"] = new("available", 1001,
            new() { ["historicalCompletedIds"] = new JsonArray(900001) });
        else state = state with { History = [new("fixture", new(1, "quest_turned_in", "900001", 1001), 1001)] };
        var before = JsonSerializer.Serialize(state, Protocol.Json);
        Assert.False(MapRelevance.Includes(Pin("pickup", "Pickup"), state));
        Assert.False(PickupEligible(state));
        Assert.Equal(before, JsonSerializer.Serialize(state, Protocol.Json));
        Assert.Empty(state.NextStepChecks);
        Assert.Empty(state.AutomaticAttempts);
        Assert.True(MapRelevance.Includes(Pin("other", "Pickup", 900002), state));
    }

    [Fact]
    public void AbandonmentAndUnknownCompletionDoNotBecomeCompletedQuestsAndANewerOfferCanReappear()
    {
        var state = State() with { History = [new("fixture", new(1, "quest_removed", "900001", 1001), 1001)] };
        var pickup = Pin("pickup", "Pickup");
        Assert.True(MapRelevance.Includes(pickup, state));
        state.Sections["completedQuests"] = new("unavailable", 1002, new() { ["historicalCompletedIds"] = new JsonArray(900001) });
        Assert.True(MapRelevance.Includes(pickup, state));
        state.Sections["completedQuests"] = state.Sections["completedQuests"] with { Status = "available" };
        Assert.False(MapRelevance.Includes(pickup, state));
        state = state with { MapObservation = new("available", 1003, new() { ["mapId"] = 1432,
            ["points"] = JsonSerializer.SerializeToNode(new[] { pickup }, Protocol.Json) }) };
        Assert.True(MapRelevance.Includes(pickup, state));
        Assert.True(PickupEligible(state));
        state = state with { MapObservation = state.MapObservation! with { ObservedAt = 999 } };
        Assert.False(MapRelevance.Includes(pickup, state));
    }

    [Fact]
    public void ExplicitTurnInPhaseOverridesAnOldQuestStartFlag()
    {
        var pin = Pin("hand-in", "TurnIn") with { QuestStart = true };
        var state = State();
        state.Sections["quests"].Data!["active"] = new JsonArray(new JsonObject { ["id"] = 900001, ["readyToTurnIn"] = true });
        Assert.True(MapRelevance.Includes(pin, state));
        Assert.Equal(MapPoiSymbol.TurnIn, MapPoiIcons.SymbolFor(pin));
    }

    [Fact]
    public void MapRefreshRemovesTheFinishedChainWhileKeepingAnUnrelatedPickup()
    {
        Exception? failure = null;
        var directory = Path.Combine(Path.GetTempPath(), "AzerothAICompanion-quest-markers-" + Guid.NewGuid());
        var thread = new Thread(() =>
        {
            try
            {
                var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                var handIn = Pin("hand-in", "TurnIn") with { Source = "AI research · Fixture", SourceUrl = "https://example.com/quest/900001" };
                var followup = Pin("follow-up", "Pickup", 900002) with { Source = "AI research · Fixture", SourceUrl = "https://example.com/quest/900002" };
                var unrelated = followup with { Id = "unrelated", QuestId = 900003, X = .75 };
                var state = ResearchFixture.Ground(ContextMerger.Apply(null, ContextTests.Update()) with
                {
                    Advice = new(NextSteps: "1. Visit Fixture keeper."), AssessedAt = now,
                    AdviceMapPins = [handIn, followup, unrelated],
                    Telemetry = new("available", now, new() { ["mapId"] = 1432, ["x"] = .4, ["y"] = .5 })
                }, now);
                state.Sections["quests"] = new("available", now, new() { ["active"] = new JsonArray(
                    new JsonObject { ["id"] = 900001, ["readyToTurnIn"] = true }) });
                using var form = new MapForm(() => [state], directory, state.CharacterId, useLocalRouting: false);
                Assert.Contains(form.Canvas.Points, pin => pin.Id == handIn.Id);
                Assert.Contains(form.Canvas.Points, pin => pin.Id == followup.Id);
                state.Sections["quests"] = new("available", now + 1, new() { ["active"] = new JsonArray() });
                state.Sections["completedQuests"] = new("available", now + 1,
                    new() { ["historicalCompletedIds"] = new JsonArray(900001, 900002) });
                typeof(MapForm).GetMethod("RefreshMap", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(form, null);
                var remaining = Assert.Single(form.Canvas.Points, pin => pin.Category == "Quest");
                Assert.Equal(unrelated.Id, remaining.Id);
                Assert.Equal(3, state.AdviceMapPins.Count);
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

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OverlappingQuestSymbolsShowOneHandInWithASeparateAnchoredDestination(bool pathDestination)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                var handIn = Pin("hand-in", "TurnIn");
                var pickup = Pin("follow-up", "Pickup", 900002);
                var objective = Pin("objective", "Objective", 900003);
                var otherPickup = pickup with { Id = "other", X = .75 };
                var destination = new MapPoi("destination", 1432, "Path destination", "Route", .5, .5, "Fixture",
                    Geometry: pathDestination ? "Path" : "Point", ShapePoints: pathDestination ? [new(.2, .5), new(.5, .5)] : null,
                    RouteDestination: true);
                using var canvas = new MapCanvas { Size = new(1002, 668), Tag = 1432,
                    Points = [handIn, pickup, objective, otherPickup, destination], RouteJoin = new(.5, .5) };
                var center = canvas.View.Project(new(.5, .5), canvas.Width, canvas.Height);
                var hit = new Point((int)center.X, (int)center.Y);
                Assert.Equal(handIn, canvas.HitTest(hit));
                Assert.Equal(otherPickup, canvas.HitTest(new(751, 334)));
                using var first = new Bitmap(canvas.Width, canvas.Height);
                canvas.DrawToBitmap(first, new(Point.Empty, canvas.Size));
                Assert.Equal(5, canvas.Points.Count);
                var x = new Point(hit.X + 36, hit.Y + 24);
                Assert.Equal(destination, canvas.HitTest(x));
                Assert.True(Red(first.GetPixel(x.X - 5, x.Y - 5)));
                // Removing suppressed pins and the colliding route-start ring changes no pixels.
                canvas.Points = [destination, otherPickup, handIn]; canvas.RouteJoin = null;
                using var expected = new Bitmap(canvas.Width, canvas.Height);
                canvas.DrawToBitmap(expected, new(Point.Empty, canvas.Size));
                for (var y = hit.Y - 18; y <= hit.Y + 18; y++)
                    for (var column = hit.X - 18; column <= hit.X + 18; column++)
                        Assert.Equal(expected.GetPixel(column, y), first.GetPixel(column, y));
                if (Environment.GetEnvironmentVariable("AZEROTHAICOMPANION_UI_PREVIEW") is { } output)
                {
                    Directory.CreateDirectory(output);
                    first.Save(Path.Combine(output, "quest-hand-in-" + pathDestination + ".png"));
                }
                // Nearby distinct interactions remain selectable even when their icon edges overlap.
                var nearby = pickup with { Id = "nearby", Name = "Other fixture keeper", X = .52 };
                canvas.Points = [handIn, nearby];
                var shifted = canvas.SymbolPositions(canvas.Points)[nearby.Id];
                Assert.NotEqual(new Point(hit.X + 20, hit.Y), Point.Round(shifted));
                Assert.Equal(nearby, canvas.HitTest(Point.Round(shifted)));
                Assert.Equal(nearby, canvas.HitTest(new(hit.X + 20, hit.Y)));
                Assert.Equal(handIn, canvas.HitTest(hit));
            }
            catch (Exception error) { failure = error; }
        });
        thread.SetApartmentState(ApartmentState.STA); thread.Start(); thread.Join();
        Assert.Null(failure);
    }

    private static bool Red(Color color) => color.R > 170 && color.G < 100 && color.B < 100;

    [Fact]
    public void HoverUsesSelectedCharacterObjectivesAndRefreshesProgressWithoutMovingTheMouse()
    {
        Exception? failure = null;
        var directory = Path.Combine(Path.GetTempPath(), "AzerothAICompanion-quest-hover-" + Guid.NewGuid());
        var thread = new Thread(() =>
        {
            try
            {
                var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                var pin = Pin("quest:900001", "Objective") with { Name = "Fixture Retrieval", Source = "Game quest map API" };
                var state = ContextMerger.Apply(null, ContextTests.Update()) with
                {
                    Telemetry = new("available", now, new() { ["mapId"] = 1432, ["x"] = .4, ["y"] = .5 }),
                    MapObservation = new("available", now, new() { ["mapId"] = 1432,
                        ["points"] = JsonSerializer.SerializeToNode(new[] { pin }, Protocol.Json) })
                };
                var objective = new JsonObject { ["text"] = "Fixture supplies: 0/9", ["type"] = "item",
                    ["numFulfilled"] = 0, ["numRequired"] = 9 };
                state.Sections["quests"] = new("available", now, new() { ["active"] = new JsonArray(
                    new JsonObject { ["id"] = 900001, ["title"] = "Fixture Retrieval", ["objectives"] = new JsonArray(objective) }) });
                using var form = new MapForm(() => [state], directory, state.CharacterId, useLocalRouting: false);
                var canvas = form.Canvas; canvas.Size = new(1002, 668);
                Assert.Contains(canvas.Points, point => point.Id == pin.Id);
                var center = canvas.View.Project(new(.5, .5), canvas.Width, canvas.Height);
                typeof(MapCanvas).GetMethod("OnMouseMove", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(canvas,
                    [new MouseEventArgs(MouseButtons.None, 0, (int)center.X, (int)center.Y, 0)]);
                var tooltip = (ToolTip)typeof(MapCanvas).GetField("tooltip", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(canvas)!;
                Assert.Contains("Collect: Fixture supplies: 0/9", tooltip.GetToolTip(canvas));
                objective["numFulfilled"] = 4;
                typeof(MapForm).GetMethod("RefreshMap", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(form, null);
                Assert.Contains("Collect: Fixture supplies: 4/9", tooltip.GetToolTip(canvas));
                Assert.DoesNotContain("0/9", tooltip.GetToolTip(canvas));
                Assert.DoesNotContain("API", tooltip.GetToolTip(canvas));
                canvas.ClearCharacter();
                Assert.True(string.IsNullOrEmpty(tooltip.GetToolTip(canvas)));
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

    private static bool PickupEligible(CharacterState state) => (bool)typeof(NavigationPlanner)
        .GetMethod("Eligible", BindingFlags.NonPublic | BindingFlags.Static)!
        .Invoke(null, [new NavigationStop(1, "keeper", 900001, "Pickup"), state])!;
}
