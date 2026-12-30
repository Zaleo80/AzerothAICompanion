using System.Diagnostics;
using System.Drawing;
using System.Text.Json;
using AzerothAICompanion.Bridge;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

// Real edition-specific map frames. The quest, people, travel services, positions
// and access observations are generated fixtures, not a catalogue of playable routes.
public sealed class TravelAdviceScenarioTests(Xunit.Abstractions.ITestOutputHelper output)
{
    private const long Now = 1001;
    private const string Url = "https://example.test/expedition";
    private sealed record Region(int Home, int Nearby, int Overseas);
    private sealed record Service(string Mode, string Faction, string Name);
    private static readonly Service[] Services =
    [
        new("Tram", "Alliance", "Foundry line"), new("Zeppelin", "Horde", "Cloud runner"),
        new("Flight", "Alliance", "West tower"), new("Flight", "Horde", "East tower"),
        new("Flight", "Neutral", "Watch post"), new("Portal", "Neutral", "Relay gate"),
        new("Portal", "Alliance", "Blue gate"), new("Portal", "Horde", "Red gate")
    ];

    private static Region Frames(bool retail, string faction) => (retail, faction) switch
    {
        (true, "Alliance") => new(37, 52, 70),
        (false, "Alliance") => new(1429, 1436, 1445),
        (true, "Horde") => new(1, 10, 21),
        (false, "Horde") => new(1411, 1413, 1421),
        _ => throw new ArgumentOutOfRangeException(nameof(faction))
    };

    internal sealed record Expedition(int Seed, string Edition, string Faction, int Level, int Cap, bool Bonus,
        string Journey, int QuestId, string Quest, int Origin, MapPoint Player, List<MapPoi> Stops);

    internal static IEnumerable<Expedition> Cases(bool retail, string faction)
    {
        var frames = Frames(retail, faction);
        var cap = retail ? 90 : 60;
        var pool = Services.Where(s => s.Faction == faction || s.Faction == "Neutral").ToArray();
        var names = NavigationLocations.ReferenceMaps(RetailTests.State(retail)).ToDictionary(m => m.MapId, m => m.Name);
        string[] field = ["The lost survey", "A beacon in the mist", "The courier's satchel", "Tracks by the river"];
        string[] endGame = ["Vault expedition", "Weekly relief convoy", "The last watch"];
        // Two quests per level. One additional cap-level quest per twenty base cases.
        var count = 2 * cap;
        for (var index = 0; index < count + count / 20; index++)
        {
            var seed = (retail ? 20000 : 10000) + (faction == "Horde" ? 1000 : 0) + index;
            var random = new Random(seed);
            var level = Math.Min(cap, index / 2 + 1);
            var quest = 900000 + seed;
            var title = level == cap ? endGame[index % endGame.Length] : field[index % field.Length];
            var pattern = index % 6;
            var journey = (pattern % 3) switch { 0 => "Local", 1 => "Regional", _ => "Overseas" };
            int origin = pattern >= 3 ? frames.Nearby : frames.Home;
            int destination = journey switch
            {
                "Local" => origin, "Regional" => origin == frames.Home ? frames.Nearby : frames.Home,
                _ => frames.Overseas
            };
            // No local rail or flight links across continents. A homebound
            // journey requires an independently modelled return service.
            var available = journey == "Overseas" ? pool.Where(s => s.Mode is "Portal" or "Zeppelin").ToArray() : pool;
            var service = available[random.Next(available.Length)];
            double Coordinate() => random.Next(150, 851) / 1000d;
            var player = new MapPoint(Coordinate(), Coordinate());
            MapPoi Stop(string phase, int map, string contact, string side, string category = "Quest") =>
                new($"pin-{seed}-{phase}", map, contact, category, Coordinate(), Coordinate(), "AI research · Fixture",
                    Url, Faction: side, MinimumLevel: level, MaximumLevel: cap, QuestId: category == "Quest" ? quest : null,
                    QuestPhase: category == "Quest" ? phase : "Objective", QuestStart: phase == "Pickup", NextStep: true)
                    { SourceMapName = names[map], ItineraryKey = phase };
            var target = Stop("Objective", destination, title, "Neutral");
            if (index % 2 == 0) target = target with { Geometry = "Area", Radius = .015 };
            yield return new(seed, retail ? "Retail" : "Forever", faction, level, cap, index >= count, journey,
                quest, title, origin, player,
                [
                    Stop("Pickup", origin, faction + " scout", faction),
                    Stop("Service", origin, service.Name, service.Faction, service.Mode),
                    target,
                    Stop("TurnIn", pattern >= 3 ? origin : destination, faction + " quartermaster", faction)
                ]);
        }
    }

    private static (CharacterState State, Recommendation Draft) Prepare(Expedition row)
    {
        var state = RetailTests.State(row.Edition == "Retail") with
        {
            Telemetry = new("available", Now, new() { ["mapId"] = row.Origin, ["x"] = row.Player.X, ["y"] = row.Player.Y })
        };
        var data = state.Sections["character"].Data!;
        data["level"] = row.Level;
        data["maximumLevel"] = row.Cap;
        data["faction"] = row.Faction;
        var service = row.Stops[1];
        var offer = row.Stops[0] with { Id = $"quest:{row.QuestId}", NextStep = false, SourceUrl = null,
            Source = "Fixture observation", ItineraryKey = null };
        state = state with { MapObservation = new("available", Now, new()
        {
            ["mapId"] = row.Origin, ["points"] = JsonSerializer.SerializeToNode(new[] { offer }, Protocol.Json)
        }) };
        var plan = new ProgressionItinerary([
            new("pickup", 1, $"Pick up {row.Quest}.", [new(row.QuestId, "Pickup")], false, ["Pickup"], [], "If offered.", []),
            new("service", 2, $"Visit {service.Name}.", [], true, ["Service"], ["pickup"], "If accessible.", []),
            new("site", 3, $"Investigate {row.Quest}.", [new(row.QuestId, "Objective")], false,
                ["Objective"], ["pickup"], "After accepting.", []),
            new("report", 4, $"Turn in {row.Quest}.", [new(row.QuestId, "TurnIn")], false,
                ["TurnIn"], ["site"], "When ready.", [])
        ]);
        return (state, new("Fixture", [new("Fixture", Url)], "offline", WebResearchPerformed: true,
            Advice: new(NextSteps: plan.Text, Itinerary: plan), MapPins: row.Stops));
    }

    // The small synthetic graph isolates service eligibility from coverage of
    // real terrain. A destination pin by itself never opens a flight or portal.
    private static void CheckTransfer(Expedition row, CharacterState state, Stopwatch solver)
    {
        var client = SqliteKnowledgeStore.ClientKey(state)!;
        var service = row.Stops[1];
        var site = row.Stops[2];
        var start = new NavigationNode("player", "Origin", row.Origin, row.Player.X, row.Player.Y, Url);
        NavigationNode At(MapPoi pin) => new(pin.Id, pin.Name, pin.MapId, pin.X, pin.Y, Url);
        var pickup = At(row.Stops[0]);
        var departure = At(service);
        var arrival = new NavigationNode("landing", "Landing", site.MapId, site.X + .01, site.Y, Url);
        var target = At(site);
        var finish = At(row.Stops[3]);
        List<string> access = service.Category switch
        {
            "Flight" => ["flight:990001", "flight:990002"],
            "Portal" => ["portal:fixture"],
            _ => []
        };
        NavigationEdge Walk(NavigationNode from, NavigationNode to) => new(from.Id + "-" + to.Id, from.Id, to.Id,
            "Walk", 30, 0, "Neutral", [], [from.Position, to.Position], Url, "Fixture path", GeometryKind: "Road");
        var outward = new NavigationEdge("out", departure.Id, arrival.Id, service.Category, 40,
            service.Category == "Flight" ? 100 : 0, service.Faction!, access, [], Url, "Fixture connection");
        List<NavigationEdge> edges = [Walk(start, pickup), Walk(pickup, departure), outward, Walk(arrival, target)];
        if (finish.MapId == target.MapId) edges.Add(Walk(target, finish));
        else
        {
            edges.Add(Walk(target, arrival));
            edges.Add(outward with { Id = "return", From = arrival.Id, To = departure.Id });
            edges.Add(Walk(departure, finish));
        }
        var graph = new NavigationNetwork(client, Now, Now + 300, [start, pickup, departure, arrival, target, finish],
            edges, row.Stops.Select((p, i) => new NavigationStop(i + 1, p.Id, p.QuestId ?? 0, p.QuestPhase)).ToList(),
            [new("Synthetic routes", Url)]);
        var destinations = graph.Stops.Select(stop => stop.NodeId).ToArray();
        NavigationRoute Find(string faction, HashSet<string> allowed, long copper = 200, NavigationNetwork? network = null) =>
            NavigationSolver.Find(network ?? graph, start.Id, destinations, copper, faction, allowed);
        var allowed = access.ToHashSet();
        var roundTrip = finish.MapId != target.MapId;
        if (service.Category == "Flight")
        {
            state = state with { TravelKnowledge = new(client,
                [new(access[0], departure.Name, departure.MapId, false, Now, "TaxiWindow"),
                 new(access[1], arrival.Name, arrival.MapId, false, Now, "TaxiWindow")], []) };
            allowed = NavigationPlanner.Access(state, Now);
            Assert.Equal(2, Find(row.Faction, allowed, 99).CompletedStops);
            if (roundTrip)
            {
                var shortByOne = Find(row.Faction, allowed, 199);
                Assert.Equal(3, shortByOne.CompletedStops);
                Assert.Equal(100, shortByOne.KnownCostCopper);
                Assert.Contains("budget", shortByOne.Status);
            }

            // Only the outward fare is missing. A quoted return still consumes the shared budget.
            var unquoted = graph with { Edges = edges.Select(e => e == outward ? e with { CostCopper = -1 } : e).ToList() };
            var quoted = roundTrip ? 100L : 0L;
            var estimate = Find(row.Faction, allowed, quoted, unquoted);
            Assert.Equal(4, estimate.CompletedStops);
            Assert.Equal(-1, estimate.CostCopper);
            Assert.Equal(quoted, estimate.KnownCostCopper);
            Assert.Equal(new FlightFareEstimate(quoted + 100, quoted + 500), estimate.EstimatedFare);
            if (roundTrip) Assert.Equal(3, Find(row.Faction, allowed, quoted - 1, unquoted).CompletedStops);
        }
        solver.Start();
        var route = Find(row.Faction, allowed);
        solver.Stop();
        Assert.True(route.CompletedStops == 4, $"Seed {row.Seed} failed. {route.Status}");
        Assert.Contains(route.Legs, leg => leg.Edge.Mode == service.Category);
        Assert.Equal(outward.CostCopper * (roundTrip ? 2 : 1), route.CostCopper);

        // Remove one directed service at a time, keeping every marker and permission.
        void CheckMissingConnection(string edgeId, int reachable)
        {
            var gap = graph with { Edges = edges.Where(e => e.Id != edgeId).ToList() };
            var partial = Find(row.Faction, allowed, network: gap);
            Assert.Equal(reachable, partial.CompletedStops);
            Assert.Equal(destinations[reachable - 1], partial.Legs[^1].To.Id);
            Assert.Contains("coverage is missing", partial.Status);
        }
        CheckMissingConnection(outward.Id, 2);
        if (roundTrip) CheckMissingConnection("return", 3);
        if (access.Count > 0)
        {
            var unavailable = new HashSet<string>(allowed);
            unavailable.Remove(access[^1]);
            Assert.True(Find(row.Faction, unavailable).CompletedStops < 4);
        }
        var other = row.Faction == "Alliance" ? "Horde" : "Alliance";
        Assert.Equal(service.Faction == "Neutral", Find(other, allowed).CompletedStops == 4);

        if (row.Journey != "Overseas") return;
        // Keep the crossing and the map evidence fixed. The final approach
        // requires a separate, synthetic readiness observation after the intro.
        const string permit = "ready:fixture-approach";
        var approach = edges.Single(e => e.From == arrival.Id && e.To == target.Id);
        var gated = graph with { Edges = edges.Select(e => e == approach ? e with { Requirements = [permit] } : e).ToList() };
        NavigationRoute Approach(NavigationNetwork network, ObservedSection? progress)
        {
            var character = state with { Sections = new(state.Sections) };
            character.Sections.Remove("travel");
            if (progress != null) character.Sections["travel"] = progress;
            var accessNow = NavigationPlanner.Access(character, Now);
            accessNow.UnionWith(allowed);
            return NavigationSolver.Find(network, start.Id, destinations, 200, row.Faction, accessNow);
        }
        var locked = new ObservedSection("available", Now, new() { ["readyAccess"] = new System.Text.Json.Nodes.JsonArray() });
        var unlocked = new ObservedSection("available", Now, new() { ["readyAccess"] = new System.Text.Json.Nodes.JsonArray(permit) });
        Assert.Equal(2, Approach(gated, locked).CompletedStops);
        Assert.Equal(2, Approach(gated, null).CompletedStops);
        Assert.Equal(2, Approach(gated, unlocked with { ObservedAt = Now - 121 }).CompletedStops);
        Assert.Equal(4, Approach(gated, unlocked).CompletedStops);
        var gap = gated with { Edges = gated.Edges.Where(e => e.Id != approach.Id).ToList() };
        Assert.Equal(2, Approach(gap, unlocked).CompletedStops);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void EveryExpeditionContactCanBeSelectedAtItsDisplayedPosition(bool retail)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                using var canvas = new MapCanvas { Size = new(1002, 668) };
                foreach (var row in Cases(retail, "Alliance").Concat(Cases(retail, "Horde")))
                {
                    var (state, draft) = Prepare(row);
                    var published = ResearchFixture.Ground(state with
                    {
                        AssessedAt = Now, Advice = draft.Advice!, AdviceMapPins = draft.MapPins!
                    }, Now);
                    var shown = MainAdvice.StepLocations(published, Now);
                    Assert.Equal(row.Stops.Count, shown.Count);
                    canvas.StepNumbers = shown.ToDictionary(p => Assert.Single(p.Value).Point.Id, p => p.Key);
                    foreach (var map in shown.Values.SelectMany(items => items).GroupBy(p => p.Point.MapId))
                    {
                        canvas.Tag = map.Key;
                        canvas.Points = map.Select(p => p.Point with { AdviceAvailability = p.Availability }).ToList();
                        var positions = canvas.AdviceIconPositions(canvas.Points);
                        foreach (var pin in canvas.Points)
                        {
                            var anchor = canvas.View.Project(new(pin.X, pin.Y), canvas.Width, canvas.Height);
                            var icon = positions.GetValueOrDefault(pin.Id, new((float)anchor.X, (float)anchor.Y));
                            Assert.True(canvas.HitTest(Point.Round(icon))?.Id == pin.Id, $"Cannot select {pin.Id}");
                        }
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

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void PlayerAndOverlappingAdviceIconsKeepSeparateTargetsWithoutMovingTheArea(bool retail)
    {
        var map = Frames(retail, "Alliance").Home;
        var center = new MapPoint(.5, .5);
        var contact = new MapPoi("contact", map, "Fixture contact", "Quest", center.X, center.Y,
            "Fixture", QuestId: 1, NextStep: true) { AdviceAvailability = AdviceLocationAvailability.Current };
        var area = contact with { Id = "area", QuestId = 2, Geometry = "Area", Radius = .1 };
        using var canvas = new MapCanvas
        {
            Size = new(1002, 668), Tag = map, Points = [area, contact], StepNumbers = new() { ["contact"] = 1, ["area"] = 2 }
        };
        using var frame = new Bitmap(canvas.Width, canvas.Height);
        var anchor = canvas.View.Project(center, canvas.Width, canvas.Height);
        var player = new PointF((float)anchor.X, (float)anchor.Y);
        canvas.UpdatePlayer(center, 0, map, false);
        canvas.DrawToBitmap(frame, canvas.ClientRectangle);
        var icons = canvas.AdviceIconPositions(canvas.Points);
        foreach (var pin in canvas.Points)
        {
            Assert.True(icons.TryGetValue(pin.Id, out var icon));
            Assert.True(Math.Max(Math.Abs(icon.X - player.X), Math.Abs(icon.Y - player.Y)) >= canvas.PoiIconSize / 2 + 19);
            Assert.Equal(pin, canvas.HitTest(Point.Round(icon)));
        }
        Assert.Equal(area, canvas.HitTest(Point.Round(player)));
        canvas.UpdatePlayer(new(.8, .8), 0, map, false);
        canvas.DrawToBitmap(frame, canvas.ClientRectangle);
        icons = canvas.AdviceIconPositions(canvas.Points);
        Assert.Equal(player, icons[contact.Id]);
        Assert.Equal(contact, canvas.HitTest(Point.Round(player)));
        Assert.Equal(area, canvas.HitTest(Point.Round(icons[area.Id])));
        Assert.Equal([area, contact], canvas.Points);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void LeaderForAnOffsetContactLeavesTheFirstObjectiveSymbolIntact(bool retail)
    {
        var map = Frames(retail, "Alliance").Home;
        var first = new MapPoi("objective", map, "Objective", "Quest", .5, .5, "Fixture", QuestId: 1)
            { AdviceAvailability = AdviceLocationAvailability.Current };
        var second = first with { Id = "contact", QuestId = 2 };
        using var canvas = new MapCanvas
        {
            Size = new(640, 480), Tag = map, Points = [first], StepNumbers = new() { [first.Id] = 1, [second.Id] = 2 }
        };
        using var before = new Bitmap(canvas.Width, canvas.Height);
        canvas.DrawToBitmap(before, canvas.ClientRectangle);
        canvas.Points.Add(second);
        using var after = new Bitmap(canvas.Width, canvas.Height);
        canvas.DrawToBitmap(after, canvas.ClientRectangle);
        var icons = canvas.AdviceIconPositions(canvas.Points);
        Assert.NotEqual(icons[first.Id], icons[second.Id]);
        var center = Point.Round(icons[first.Id]);
        // Compare the opaque center of the target without depending on theme colors.
        for (var y = center.Y - 2; y <= center.Y + 2; y++)
        for (var x = center.X - 2; x <= center.X + 2; x++)
            Assert.Equal(before.GetPixel(x, y), after.GetPixel(x, y));
    }

    [Theory]
    [InlineData(true, 640, 480, false)]
    [InlineData(false, 640, 480, false)]
    [InlineData(true, 1280, 720, false)]
    [InlineData(false, 1280, 720, false)]
    [InlineData(true, 1280, 720, true)]
    [InlineData(false, 1280, 720, true)]
    public void CrowdedMapEdgeKeepsEveryContactOfOneStepSelectable(bool retail, int width, int height, bool follow)
    {
        var map = Frames(retail, "Alliance").Home;
        using var canvas = new MapCanvas { Size = new(width, height), Tag = map, FollowPlayer = follow };
        var anchor = canvas.View.Unproject(width / 2, 24, width, height)!;
        var contacts = Enumerable.Range(1, 3).Select(i => new MapPoi($"turn-in-{i}", map, $"Contact {i}",
            "Quest", anchor.X, anchor.Y, "Fixture", QuestId: i, NextStep: true)
            { AdviceAvailability = AdviceLocationAvailability.TurnInWhenReady }).ToList();
        canvas.StepNumbers = contacts.ToDictionary(pin => pin.Id, _ => 1);
        canvas.Points = [..contacts];
        // Fill every normal offset with nearby background landmarks.
        for (var y = 16; y < height; y += 40)
        for (var x = 16; x < width; x += 40)
        {
            var spot = canvas.View.Unproject(x, y, width, height)!;
            canvas.Points.Add(new($"landmark-{x}-{y}", map, "Landmark", "Landmark", spot.X, spot.Y, "Fixture"));
        }
        canvas.UpdatePlayer(anchor, 0, map, false);
        using var frame = new Bitmap(width, height);
        canvas.DrawToBitmap(frame, canvas.ClientRectangle);
        var player = canvas.View.Project(anchor, width, height);
        Assert.Equal(follow ? height * .1 : 24, player.Y, 5);
        var icons = canvas.AdviceIconPositions(canvas.Points);
        foreach (var contact in contacts)
        {
            var center = Point.Round(icons[contact.Id]);
            Assert.True(canvas.ClientRectangle.Contains(center));
            Assert.Equal(contact, canvas.HitTest(center));
            Assert.True(Math.Max(Math.Abs(center.X - player.X), Math.Abs(center.Y - player.Y)) >= canvas.PoiIconSize);
            Assert.Equal((anchor.X, anchor.Y), (contact.X, contact.Y));
        }
    }

    [Theory]
    [InlineData(true, "Alliance", 90, 9)]
    [InlineData(true, "Horde", 90, 9)]
    [InlineData(false, "Alliance", 60, 6)]
    [InlineData(false, "Horde", 60, 6)]
    public void EveryLevelHasLocalRegionalOrOverseasQuestEvidence(bool retail, string faction, int cap, int bonus)
    {
        var cases = Cases(retail, faction).ToList();
        var projection = new Stopwatch();
        var solver = new Stopwatch();
        Assert.Equal(2 * cap, cases.Count(row => !row.Bonus));
        Assert.Equal(bonus, cases.Count(row => row.Bonus && row.Level == cap));
        Assert.Equal(Enumerable.Range(1, cap), cases.Where(c => !c.Bonus).Select(c => c.Level).Distinct());
        Assert.Equal(cases.Count, cases.Select(c => c.QuestId).Distinct().Count());
        Assert.Equal(["Local", "Overseas", "Regional"], cases.Select(c => c.Journey).Distinct().Order());
        Assert.Equal(Services.Where(s => s.Faction == faction || s.Faction == "Neutral").Select(s => s.Name).Order(),
            cases.Select(row => row.Stops[1].Name).Distinct().Order());
        foreach (var row in cases)
        {
            var (state, draft) = Prepare(row);
            Assert.Equal(row.Player, PlayerMapSnapshot.From(state, Now).Position);
            CheckTransfer(row, state, solver);
            Assert.Equal(row.Level == cap ? "EndGame" : "Levelling", GameplayProgression.Context(state).Mode);
            Assert.All(row.Stops, p => Assert.True(p.Faction == faction || p.Faction == "Neutral"));
            var answer = ReplyEvidence.Reconcile(state, draft, null, Now, (_, _) => { });
            ProgressionItineraries.ValidateBindings(state, answer, Now);
            Assert.True(ReferenceEquals(answer, TravelAdvice.Select(state, answer, Now)), $"Lost stop in seed {row.Seed}");
            var published = ResearchFixture.Ground(state with
            {
                AssessedAt = Now, Advice = answer.Advice!, AdviceMapPins = answer.MapPins!
            }, Now);
            projection.Start();
            var shown = MainAdvice.StepLocations(published, Now);
            projection.Stop();
            Assert.Equal(4, shown.Count);
            Assert.Equal(AdviceLocationAvailability.Current, Assert.Single(shown[1]).Availability);
            Assert.Equal(AdviceLocationAvailability.ObjectiveAfterPickup, Assert.Single(shown[3]).Availability);
            Assert.Equal(AdviceLocationAvailability.TurnInAfterPickup, Assert.Single(shown[4]).Availability);
            foreach (var (number, locations) in shown)
            {
                var pin = row.Stops[number - 1];
                var (point, approximate, _) = Assert.Single(locations);
                Assert.Equal((pin.Id, pin.MapId, pin.X, pin.Y), (point.Id, point.MapId, point.X, point.Y));
                Assert.Equal(pin.Geometry == "Area", approximate);
                var line = Assert.Single(AdvicePanels.FormatStepLocations(locations, _ => pin.SourceMapName!));
                Assert.Contains(pin.SourceMapName!, line);
                Assert.Equal(approximate, line.Contains("approx."));
            }
            Assert.Equal(row.Stops.Select(p => (p.MapId, p.X, p.Y)),
                LocalNavigationPlanner.Destinations(published, Now).Select(d => (d.MapId, d.Position.X, d.Position.Y)));
            Assert.Empty(published.AutomaticAttempts);
            Assert.Empty(published.Receipts);

            // A service of the other faction is not a usable map contact. The
            // objective depends on the pickup only and survives this loss.
            var wrongSide = row.Stops[1] with { Faction = faction == "Alliance" ? "Horde" : "Alliance" };
            var denied = draft with { MapPins = [row.Stops[0], wrongSide, ..row.Stops.Skip(2)] };
            var limited = TravelAdvice.Select(state, denied, Now).Advice!.Itinerary!;
            Assert.Equal(["pickup", "site", "report"], limited.Actions.Select(a => a.Id));
            Assert.Single(limited.DeferredTravel!);
        }
        output.WriteLine($"{cases[0].Edition} {faction}, {cases.Count} journeys: " +
            $"StepLocations {projection.Elapsed.TotalMilliseconds:F2} ms, allowed solver runs {solver.Elapsed.TotalMilliseconds:F2} ms.");
    }
}
