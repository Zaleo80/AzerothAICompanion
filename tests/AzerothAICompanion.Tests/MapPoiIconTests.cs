using System.Drawing;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows.Forms;
using AzerothAICompanion.Bridge;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class MapPoiIconTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AdviceClearsCrossingRouteAndReturnsWhenMapChanges(bool retail)
    {
        using var canvas = new MapCanvas { Size = new(1002, 668), RetailTargets = retail, Tag = 1432 };
        var pin = new MapPoi("stop", 1432, "Contact", "Quest", .5, .5, "Fixture", NextStep: true)
            { AdviceAvailability = AdviceLocationAvailability.Current };
        var route = new MapPoi("route", 1432, "Road", "Route", .2, .5, "Fixture",
            Geometry: "Path", ShapePoints: [new(.2, .5), new(.8, .5)]);
        canvas.Points = [pin, route];
        canvas.StepNumbers[pin.Id] = 10;
        var anchor = canvas.IconPosition(pin, canvas.Points);
        var moved = canvas.AdviceIconPositions(canvas.Points)[pin.Id];
        Assert.True(Math.Abs(moved.Y - anchor.Y) >= 26 * canvas.DeviceDpi / 96f);
        Assert.Equal(pin, canvas.HitTest(Point.Round(moved)));
        Assert.Equal(route, canvas.HitTest(Point.Round(anchor)));
        using var frame = new Bitmap(canvas.Width, canvas.Height);
        canvas.SetArt(new Bitmap(canvas.Width, canvas.Height));
        canvas.DrawToBitmap(frame, canvas.ClientRectangle);
        var dx = moved.X - anchor.X;
        var dy = moved.Y - anchor.Y;
        var unit = canvas.DeviceDpi / 96f / MathF.Sqrt(dx * dx + dy * dy);
        Color ArrowPixel(float back, float side) => frame.GetPixel(
            (int)Math.Round(anchor.X + (dx * back - dy * side) * unit),
            (int)Math.Round(anchor.Y + (dy * back + dx * side) * unit));
        // A wide red head at the sourced location and a narrow shaft toward the pin.
        Assert.True(ArrowPixel(7, 2) is { R: > 180, G: < 90, B: < 90 });
        Assert.True(ArrowPixel(19, 0) is { R: > 180, G: < 90, B: < 90 });
        Assert.True(ArrowPixel(19, 4).R < 100);
        canvas.Points = [pin, route with { MapId = 1433 }];
        Assert.Equal(pin, canvas.HitTest(Point.Round(anchor)));
        Assert.Null(canvas.HitTest(Point.Round(moved)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DisplacedAdviceSkipsNearbyPlaceName(bool retail)
    {
        using var canvas = new MapCanvas { Size = new(1002, 668), RetailTargets = retail };
        var first = new MapPoi("a", 1432, "Contact", "Quest", .5, .5, "Fixture", NextStep: true)
            { AdviceAvailability = AdviceLocationAvailability.Current };
        var second = first with { Id = "b" };
        canvas.Points = [first, second];
        var initial = canvas.AdviceIconPositions(canvas.Points)[second.Id];
        var location = canvas.View.Unproject(initial.X, initial.Y, canvas.Width, canvas.Height)!;
        canvas.MapTargets = [new(987654, 1432, "Inn", new(location.X - .01, location.Y - .01, .02, .02))];
        var moved = canvas.AdviceIconPositions(canvas.Points)[second.Id];
        Assert.NotEqual(initial, moved);
        Assert.Equal(second, canvas.HitTest(Point.Round(moved)));
        Assert.Equal(987654, canvas.HitTestMap(Point.Round(initial))?.MapId);
    }

    [Fact]
    public void FixedTramEntrancesRemainVisibleWithoutAdviceOrPathfindingAndRespectMapFiltersAndBuild()
    {
        Exception? failure = null;
        var directory = Path.Combine(Path.GetTempPath(), "AzerothAICompanion-tram-landmarks-" + Guid.NewGuid());
        var thread = new Thread(() =>
        {
            try
            {
                var state = ContextMerger.Apply(null, ContextTests.Update()) with
                {
                    NavigationOptions = new() { Enabled = false }, Advice = new(), AdviceMapPins = [], NavigationNetwork = null,
                    Telemetry = new("available", 1000, new() { ["mapId"] = 1455, ["x"] = .55, ["y"] = .4 })
                };
                state.Sections["character"].Data!["faction"]="Alliance";
                using var form = new MapForm(() => [state], directory, state.CharacterId);
                var menu = form.ViewItem().DropDownItems.OfType<ToolStripMenuItem>();
                var mapMenu = menu.Single(item => item.Text == "Map");
                var selector = mapMenu.DropDownItems.OfType<ToolStripControlHost>().Select(host => host.Control).OfType<ComboBox>().Single();
                var layers = menu.Single(item => item.Text == "POI layers");
                var tramFilter = layers.DropDownItems.OfType<ToolStripMenuItem>().Single(item => item.Text == "Categories")
                    .DropDownItems.OfType<ToolStripMenuItem>().Single(item => item.Text == "Tram");
                var referenceFilter = layers.DropDownItems.OfType<ToolStripMenuItem>().Single(item => item.Text == "Sources")
                    .DropDownItems.OfType<ToolStripMenuItem>().Single(item => item.Text == "Reference POIs");
                foreach (var (mapId, x, y) in new[] { (1455, .762, .515), (1453, .696, .303) })
                {
                    selector.SelectedItem = selector.Items.Cast<MapDefinition>().Single(map => map.Id == mapId);
                    var pin = Assert.Single(form.Canvas.Points, pin => pin.Category == "Tram");
                    Assert.Equal(mapId, pin.MapId); Assert.Equal(x, pin.X); Assert.Equal(y, pin.Y);
                    Assert.Equal(MapPoiSymbol.Tram, MapPoiIcons.SymbolFor(pin)); Assert.False(pin.NextStep);
                    Assert.False(MapRelevance.Includes(pin with { X = .1 }, state)); // A research pin cannot impersonate the reference.
                    Assert.DoesNotContain(form.Canvas.Points, pin => pin.Category == "Route");
                    var point = form.Canvas.View.Project(new(pin.X, pin.Y), form.Canvas.Width, form.Canvas.Height);
                    Assert.Equal(pin, form.Canvas.HitTest(new((int)point.X, (int)point.Y)));
                    tramFilter.PerformClick(); Assert.DoesNotContain(form.Canvas.Points, pin => pin.Category == "Tram");
                    tramFilter.PerformClick(); Assert.Contains(pin, form.Canvas.Points);
                    referenceFilter.PerformClick(); Assert.DoesNotContain(form.Canvas.Points, pin => pin.Category == "Tram");
                    referenceFilter.PerformClick(); Assert.Contains(pin, form.Canvas.Points);
                    if (Environment.GetEnvironmentVariable("AZEROTHAICOMPANION_UI_PREVIEW") is { } output)
                    {
                        Directory.CreateDirectory(output);
                        using var bitmap = new Bitmap(1002, 668);
                        using var canvas = new MapCanvas { Size = bitmap.Size, Points = [pin], Tag = mapId };
                        canvas.SetArt(MapCatalog.Image(MapCatalog.Maps.Single(map => map.Id == mapId)));
                        canvas.DrawToBitmap(bitmap, new(Point.Empty, bitmap.Size));
                        bitmap.Save(Path.Combine(output, "tram-" + mapId + ".png"));
                    }
                    var differentBuild = state with { Sections = new(state.Sections)
                        { ["client"] = new("available", 1000, new() { ["flavor"] = "Forever", ["version"] = "1.60.1", ["build"] = "99999" }) } };
                    Assert.NotEmpty(TransportMapReferences.MapPoints(differentBuild, mapId));
                    Assert.True(MapRelevance.Includes(pin, differentBuild));
                }
                Assert.Empty(TransportMapReferences.MapPoints(null, 1455));
            }
            catch (Exception error) { failure = error; }
        });
        thread.SetApartmentState(ApartmentState.STA); thread.Start(); thread.Join();
        try { Assert.Null(failure); }
        finally { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); if (Directory.Exists(directory)) Directory.Delete(directory, true); }
    }

    [Fact]
    public void ObservedCompletionChangesTheSymbolWithoutInventingACombatOrSpecialQuestType()
    {
        var pin = new MapPoi("quest:12", 1432, "Elite daily campaign enemy camp", "Quest", .5, .5, "Fixture", QuestId: 12);
        var state = new CharacterState { Sections = new() { ["quests"] = new("available", 1000,
            JsonNode.Parse("""{"active":[{"id":12,"complete":false}]}""")!.AsObject()) } };
        Assert.Equal(MapPoiSymbol.Objective, MapPoiIcons.SymbolFor(pin, QuestDifficulty.Assess(pin, state)));
        var combat = pin with { ObjectiveKind = "Combat" };
        Assert.Equal(MapPoiSymbol.Skull, MapPoiIcons.SymbolFor(combat, QuestDifficulty.Assess(combat, state)));
        state.Sections["quests"].Data!["active"]![0]!["readyToTurnIn"] = true;
        Assert.Equal(MapPoiSymbol.TurnIn, MapPoiIcons.SymbolFor(combat, QuestDifficulty.Assess(combat, state)));
        Assert.False(MapRelevance.Includes(combat, state)); // Do not move a ? to an old kill location.
        var turnIn = combat with { Id = "return", X = .2, QuestPhase = "TurnIn" };
        Assert.True(MapRelevance.Includes(turnIn, state));
        Assert.Equal(MapPoiSymbol.TurnIn, MapPoiIcons.SymbolFor(turnIn, QuestDifficulty.Assess(turnIn, state)));
        Assert.Equal(MapPoiSymbol.Quest, MapPoiIcons.SymbolFor(pin with { QuestPhase = "Pickup" }));
    }

    [Theory]
    [InlineData("monster", false, "Skull")]
    [InlineData("monster", true, "Objective")]
    [InlineData("item", false, "Objective")]
    [InlineData("event", false, "Objective")]
    public void ObservedKillObjectivesUseSkullsWithoutConflatingMixedOrUnknownObjectivesWithPickups(string type, bool mixed, string expected)
    {
        var objectives = new JsonArray(new JsonObject { ["type"] = type, ["text"] = "Fixture target slain",
            ["numFulfilled"] = 0, ["numRequired"] = 7, ["finished"] = false });
        if (mixed) objectives.Add(new JsonObject { ["type"] = "event", ["text"] = "Inspect the fixture", ["finished"] = false });
        var state = new CharacterState { Sections = new()
        {
            ["character"] = new("available", 1000, new() { ["level"] = 19 }),
            ["quests"] = new("available", 1000, new() { ["active"] = new JsonArray(new JsonObject
                { ["id"] = 12, ["level"] = 18, ["objectives"] = objectives }) })
        } };
        var pin = new MapPoi("quest:12", 1432, "Fixture objective", "Quest", .4, .4, "Game map", QuestId: 12);
        var assessed = QuestDifficulty.Assess(pin, state);
        Assert.Equal(Enum.Parse<MapPoiSymbol>(expected), MapPoiIcons.SymbolFor(pin, assessed));
        Assert.Equal(Color.Gold, MapCanvas.QuestColor(assessed.Difficulty));
        Assert.Equal(MapPoiSymbol.Quest, MapPoiIcons.SymbolFor(pin with { QuestStart = true, QuestPhase = "Pickup" }, assessed));
        Assert.Equal(MapPoiSymbol.TurnIn, MapPoiIcons.SymbolFor(pin with { QuestPhase = "TurnIn" }, assessed));
        Assert.Equal(MapPoiSymbol.Skull, MapPoiIcons.SymbolFor(pin with { ObjectiveKind = "Combat" }, assessed));
    }

    [Fact]
    public void MailboxesRequireACurrentSelectedStopAndDisappearWhenItsAssessedContextChanges()
    {
        var mailbox = new MapPoi("mail", 1432, "Town mailbox", "Mailbox", .3, .4, "Fixture", NextStep: true);
        var inventory = new ObservedSection("available", 1000, new() { ["freeSlots"] = 0 });
        var state = new CharacterState { CharacterId = "player", AdviceMapPins = [mailbox],
            Advice = new(NextSteps: "1. **Mail spare ore** to your confirmed bank alt at the town mailbox."),
            Sections = new() { ["inventory"] = inventory }, AssessedSections = new() { ["inventory"] = inventory } };
        Assert.True(MapRelevance.Includes(mailbox, state));
        Assert.False(MapRelevance.Includes(mailbox, null));
        Assert.False(MapRelevance.Includes(mailbox with { NextStep = false }, state));
        Assert.False(MapRelevance.Includes(mailbox with { Id = "another" }, state));
        Assert.False(MapRelevance.Includes(mailbox, state with { Advice = new(NextSteps: "") }));
        Assert.False(MapRelevance.Includes(mailbox, state with { AdviceMapPins = [], Research = [new("build", 1000, 2000, mailbox)] }));
        Assert.False(MapRelevance.Includes(mailbox with { CharacterId = "another" }, state));
        var changed = state with { Sections = new() { ["inventory"] = new("available", 1001, new() { ["freeSlots"] = 10 }) } };
        Assert.False(MapRelevance.Includes(mailbox, changed));
        // Full bags are also insufficient when the player chose selling instead of mailing.
        Assert.False(MapRelevance.Includes(mailbox with { NextStep = false }, state with { Advice = new(NextSteps: "1. Sell junk at the vendor.") }));
    }

    [Fact]
    public void TrainersRequireAMatchingClassOrLearnedProfessionAndAnUnchangedTrainingNeed()
    {
        var trainer = new MapPoi("trainer", 1432, "Class trainer", "Trainer", .2, .4, "Fixture",
            Faction: "Alliance", ClassToken: "PALADIN", NextStep: true);
        var state = new CharacterState { AdviceMapPins = [trainer], Advice = new(NextSteps: "1. Train at the planned town stop."),
            Sections = new()
            {
                ["character"] = new("available", 1000, new() { ["classToken"] = "PALADIN", ["faction"] = "Alliance", ["level"] = 15 }),
                ["professions"] = new("partial", 1000, JsonNode.Parse("""{"observedSkillLines":[{"skillId":186,"rank":75,"maximumRank":75}]}""")!.AsObject()),
                ["spells"] = new("available", 1000, new() { ["known"] = new JsonArray(1, 2) })
            } };
        state = state with { AssessedSections = new(state.Sections) };
        Assert.True(MapRelevance.Includes(trainer, state));
        Assert.False(MapRelevance.Includes(trainer with { ClassToken = "MAGE" }, state));
        Assert.False(MapRelevance.Includes(trainer with { ClassToken = null }, state));
        Assert.False(MapRelevance.Includes(trainer with { NextStep = false }, state));
        var mining = trainer with { ClassToken = null, RequiredSkillId = 186 };
        Assert.True(MapRelevance.Includes(mining, state with { AdviceMapPins = [mining] }));
        var herbalism = mining with { RequiredSkillId = 182 };
        Assert.False(MapRelevance.Includes(herbalism, state with { AdviceMapPins = [herbalism] }));
        var trained = state with { Sections = new(state.Sections) { ["spells"] = new("available", 1001, new() { ["known"] = new JsonArray(1, 2, 3) }) } };
        Assert.False(MapRelevance.Includes(trainer, trained));
        Assert.False(MapRelevance.Includes(trainer, state with { AdviceMapPins = [], Research = [new("build", 1000, 2000, trainer)] }));
    }

    [Theory]
    [InlineData("Boat")]
    [InlineData("Zeppelin")]
    public void TransportBoardingPinsRequireTheCurrentCrossingAndRespectAccess(string category)
    {
        var pin = new MapPoi("departure", 1432, "Departure to the destination", category, .3, .4, "Fixture", NextStep: true, Faction: "Alliance");
        var state = new CharacterState { AdviceMapPins = [pin], Advice = new(NextSteps: "1. Take the crossing from the marked departure."),
            Sections = new() { ["character"] = new("available", 1000, new() { ["faction"] = "Alliance" }) } };
        Assert.True(MapRelevance.Includes(pin, state));
        Assert.False(MapRelevance.Includes(pin with { Faction = "Horde" }, state));
        Assert.False(MapRelevance.Includes(pin with { NextStep = false }, state));
        Assert.False(MapRelevance.Includes(pin, state with { Advice = new() }));
        Assert.False(MapRelevance.Includes(pin, state with { AdviceMapPins = [], Research = [new("build", 1000, 2000, pin)] }));
    }

    [Fact]
    public void MapShellHidesUnselectedServiceLocationsAndUpdatesLocallyWhenThePlanChanges()
    {
        Exception? failure = null;
        var directory = Path.Combine(Path.GetTempPath(), "AzerothAICompanion-service-stops-" + Guid.NewGuid());
        var thread = new Thread(() =>
        {
            try
            {
                var stops = new[] { "Trainer", "Mailbox", "Boat", "Zeppelin", "Tram", "Portal" }.Select(category =>
                    new MapPoi(category, 1432, category + " fixture", category, .3, .4, "Fixture", ClassToken: "PALADIN")).ToList();
                var state = new CharacterState { CharacterId = "fixture", AdviceMapPins = stops,
                    Advice = new(NextSteps: "1. Take the planned service stops."),
                    Sections = new() { ["character"] = new("available", 1000, new() { ["classToken"] = "PALADIN" }) },
                    Telemetry = new("available", 1000, new() { ["mapId"] = 1432, ["x"] = .5, ["y"] = .5 }) };
                using var form = new MapForm(() => [state], directory, state.CharacterId);
                Assert.DoesNotContain(form.Canvas.Points, pin => stops.Any(stop => stop.Id == pin.Id));
                state = ResearchFixture.Ground(state with { AdviceMapPins = stops.Select(p => p with { NextStep = true }).ToList() },DateTimeOffset.UtcNow.ToUnixTimeSeconds());
                form.SelectCharacter(state.CharacterId);
                Assert.All(stops, stop => Assert.Contains(form.Canvas.Points, p => p.Id == stop.Id));
                state = state with { AdviceMapPins = [], Research = state.AdviceMapPins.Select(p => new ResearchKnowledge("build", 1000, 2000, p)).ToList() };
                form.SelectCharacter(state.CharacterId);
                Assert.DoesNotContain(form.Canvas.Points, pin => stops.Any(stop => stop.Id == pin.Id));
            }
            catch (Exception error) { failure = error; }
        });
        thread.SetApartmentState(ApartmentState.STA); thread.Start(); thread.Join();
        try { Assert.Null(failure); }
        finally { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); if (Directory.Exists(directory)) Directory.Delete(directory, true); }
    }

    [Fact]
    public void OldStoredPinsKeepTheirDefaultsAndUnknownObjectiveKindsAreRejected()
    {
        var old = JsonSerializer.Deserialize<MapPoi>("""{"id":"old","mapId":1432,"name":"Old quest","category":"Quest","x":0.2,"y":0.4,"source":"Fixture"}""", Protocol.Json)!;
        Assert.True(old.Valid); Assert.Equal("Unknown", old.ObjectiveKind); Assert.False(old.NextStep);
        Assert.False((old with { ObjectiveKind = "Guessed" }).Valid);
    }

    [Fact]
    public void NearbyAdvisedContactsHaveSeparateSelectableIconsAtOverviewScale()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                using var canvas = new MapCanvas { Size = new(1002, 668) };
                var first = new MapPoi("first", 1432, "First contact", "Quest", .356, .107,
                    "Fixture", QuestId: 1, QuestPhase: "TurnIn", NextStep: true)
                    { AdviceAvailability = AdviceLocationAvailability.TurnInWhenReady };
                var second = first with { Id = "second", Name = "Second contact", QuestId = 2, X = .357, Y = .108 };
                var third = first with { Id = "third", Name = "Third contact", QuestId = 3 };
                var unrelated = first with { Id = "background", QuestId = 4, AdviceAvailability = null, NextStep = false };
                canvas.Points = [unrelated, first, second, third];
                canvas.StepNumbers = new() { [first.Id] = 7, [second.Id] = 7, [third.Id] = 7 };
                var positions = canvas.AdviceIconPositions(canvas.Points);
                Assert.Equal(3, positions.Values.Distinct().Count());
                foreach (var pin in new[] { first, second, third })
                    Assert.Equal(pin, canvas.HitTest(Point.Round(positions[pin.Id])));
                var sourced = canvas.View.Project(new(second.X, second.Y), canvas.Width, canvas.Height);
                Assert.NotEqual(new PointF((float)sourced.X, (float)sourced.Y), positions[second.Id]);
                Assert.Equal((.357, .108), (canvas.Points[2].X, canvas.Points[2].Y));
            }
            catch (Exception error) { failure = error; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        Assert.Null(failure);
    }

    [Fact]
    public void NativeIconsRenderAtMapSizeAndKeepPointAreaAndRouteSelectionWorking()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                var symbols = Enum.GetValues<MapPoiSymbol>();
                using var atlas = new Bitmap(1070, 40 + (symbols.Length + 7) / 8 * 175);
                using var graphics = Graphics.FromImage(atlas);
                graphics.Clear(Color.FromArgb(69, 61, 42));
                using var label = new Font("Segoe UI", 10);
                for (var i = 0; i < symbols.Length; i++)
                {
                    var x = 72 + i % 8 * 133; var y = 48 + i / 8 * 175;
                    MapPoiIcons.Draw(graphics, symbols[i], new(x, y), 48, Color.Gold);
                    MapPoiIcons.Draw(graphics, symbols[i], new(x, y + 57), 28, Color.Gold);
                    graphics.DrawString(symbols[i].ToString(), label, Brushes.Wheat, x - 46, y + 82);
                    Assert.NotEqual(Color.FromArgb(69, 61, 42).ToArgb(), atlas.GetPixel(x, y + 57).ToArgb());
                }
                using var canvas = new MapCanvas { Size = new(1002, 668) };
                canvas.SetArt(MapCatalog.Image(MapCatalog.Maps.First(m => m.Id == 1432)));
                canvas.Points = AdviceFormat.MapCategories.Select((category, i) =>
                    new MapPoi(category, 1432, category + " fixture", category, .12 + i % 6 * .15, .22 + i / 6 * .28, "Fixture")).ToList();
                var area = new MapPoi("area", 1432, "Combat area fixture", "Quest", .84, .90, "Fixture",
                    Geometry: "Area", Radius: .08, ObjectiveKind: "Combat");
                canvas.Points.Add(area);
                canvas.StepNumbers["Quest"] = 1;
                foreach (var pin in canvas.Points)
                {
                    var pixel = canvas.View.Project(new(pin.X, pin.Y), canvas.Width, canvas.Height);
                    Assert.Equal(pin, canvas.HitTest(new((int)pixel.X + 12, (int)pixel.Y)));
                }
                using var map = new Bitmap(canvas.Width, canvas.Height);
                canvas.DrawToBitmap(map, new(Point.Empty, canvas.Size));
                if (Environment.GetEnvironmentVariable("AZEROTHAICOMPANION_UI_PREVIEW") is { } output)
                {
                    Directory.CreateDirectory(output);
                    atlas.Save(Path.Combine(output, "poi-icons.png"));
                    map.Save(Path.Combine(output, "poi-map.png"));
                    using var difficulty = new Bitmap(500, 140);
                    using var colors = Graphics.FromImage(difficulty);
                    colors.Clear(Color.FromArgb(69, 61, 42));
                    var bands = Enum.GetValues<QuestDifficulty.Band>();
                    for (var index = 0; index < bands.Length; index++)
                    {
                        MapPoiIcons.Draw(colors, MapPoiSymbol.Skull, new(50 + index * 100, 45), 40, MapCanvas.QuestColor(bands[index]));
                        colors.DrawString(bands[index].ToString(), label, Brushes.Wheat, 6 + index * 100, 90);
                    }
                    difficulty.Save(Path.Combine(output, "kill-objective-difficulty.png"));
                }
            }
            catch (Exception error) { failure = error; }
        });
        thread.SetApartmentState(ApartmentState.STA); thread.Start(); thread.Join(); Assert.Null(failure);
    }
}
