using System.Drawing;
using System.Text.Json.Nodes;
using AzerothAICompanion.Bridge;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class NavigationOverlayTests
{
    [Fact]
    public void RewordedFlightPointRetainsItsSourcedAccessRoadByExactLocationAndPermanentIdentity()
    {
        const string source = "https://example.com/current-map";
        var street = new NavigationNode("street", "Street", 90001, .2, .3, source);
        var original = new NavigationNode("old-flight", "Flight master", 90001, .3, .3, source, "flight:90001");
        var renamed = original with { Id = "new-flight", Name = "Flight master — settlement" };
        var previous = new NavigationNetwork("Forever/1.60.1/71139", 1000, 2000, [street, original],
            [new("access", street.Id, original.Id, "Walk", 20, 0, "Any", [], [street.Position, original.Position],
                source, "Sourced access", true, GeometryKind: "Access")], [], [new("Map", source)]);
        var incoming = previous with { Nodes = [renamed], Edges = [], Stops = [new(1, renamed.Id)], ResearchedAt = 1100 };
        var merged = NavigationNetworkUpdates.Apply(previous, incoming, 1100)!;
        Assert.True(NavigationNetworks.Valid(merged));
        Assert.DoesNotContain(merged.Nodes, node => node.Id == original.Id);
        Assert.Equal(renamed.Id, Assert.Single(merged.Edges).To);
        Assert.Equal(1, NavigationSolver.Find(merged, street.Id, [renamed.Id], 0, "Alliance", new HashSet<string>()).CompletedStops);
        Assert.Equal(previous.ExpiresAt, merged.ExpiresAt);
        var changed = NavigationNetworkUpdates.Apply(previous, incoming with { Nodes = [renamed with { AccessToken = "flight:90002" }] }, 1100)!;
        Assert.Contains(changed.Nodes, node => node.Id == original.Id);
        Assert.Equal(original.Id, Assert.Single(changed.Edges).To);
    }

    [Fact]
    public void SharedReferencesPlotTheEntireCrossMapJourneyAndHearthstoneWithoutAnotherProviderRequest()
    {
        var now = ResearchFixture.NavigationAt;
        var state = ContextMerger.Apply(null, ContextTests.Update());
        var reference = NavigationReferences.For(state, now)!;
        var destinations = new[] { "redridge:inn-access", "redridge:smithy-access", "redridge:flight" }
            .Select(id => reference.Nodes.Single(node => node.Id == id)).ToList();
        state.Sections["character"].Data!["moneyCopper"] = 10000;
        state.Sections["character"].Data!["faction"] = "Alliance";
        state.Sections["travel"] = new("available", now, new()
        {
            ["hearthstone"] = new JsonObject
            {
                ["bindName"] = "Sentinel Hill", ["bindMapId"] = 1436, ["owned"] = true, ["itemId"] = 6948,
                ["observedAt"] = now, ["currentTime"] = now, ["readyAt"] = 0, ["cooldownKnown"] = true
            }
        });
        state = state with
        {
            Advice = new(NextSteps: string.Join("\n", destinations.Select((node, index) => $"{index + 1}. Visit {node.Name}."))),
            AdviceMapPins = destinations.Select(node => new MapPoi(node.Id, node.MapId, node.Name, "Landmark", node.X, node.Y,
                "Sourced fixture destinations", node.SourceUrl, NextStep: true)).ToList(),
            AssessedAt = now, AssessedSections = new(state.Sections),
            // A partial navigation reply must still reuse the shared road network and grounded current pins.
            NavigationNetwork = reference with { Nodes = destinations, Edges = [], Stops = [], AdviceFingerprint = "earlier wording" },
            TravelKnowledge = new(reference.ClientKey, new[] { 2, 4, 6 }.Select(id =>
                new FlightObservation("flight:" + id, "Observed flight", 1455, false, now, "TaxiWindow")).ToList(), [])
        };
        state=ResearchFixture.Ground(state,now);
        var snapshot = new PlayerMapSnapshot(1455, "Ironforge", new(.5, .55), null, now, [], "Fixture position");
        var plan = new NavigationSession().Update(state, snapshot, now);
        Assert.True(plan.Complete, plan.Route.Status);
        Assert.Equal(3, plan.Route.CompletedStops);
        Assert.Equal("Hearthstone", plan.Route.Legs[0].Edge.Mode);
        Assert.NotNull(plan.Hearthstone);
        Assert.Equal(snapshot.Position, plan.Hearthstone.Position);
        Assert.Equal(snapshot.Position, plan.Join!.Position);
        Assert.Contains(plan.Paths, path => path.MapId == 1436 && path.Geometry == "Path");
        Assert.Contains(plan.Paths, path => path.MapId == 1453 && path.Geometry == "Path");
        Assert.Contains(plan.Paths, path => path.MapId == 1429 && path.Geometry == "Path");
        Assert.Contains(plan.Paths, path => path.MapId == 1433 && path.Geometry == "Path");
        Assert.DoesNotContain(plan.Paths, path => path.MapId == 1455);
        var hierarchy = MapCatalog.Hierarchy(state);
        Assert.NotEmpty(hierarchy.Routes(plan.Paths, 1415));
        var review = Environment.GetEnvironmentVariable("AzerothAICompanionOverlayReviewDirectory");
        foreach (var mapId in new[] { 1455, 1436, 1453, 1429, 1433, 1415 })
        {
            using var canvas = new MapCanvas { Size = new(1002, 668), Tag = mapId, Points = hierarchy.Routes(plan.Paths, mapId).ToList() };
            canvas.SetArt(MapCatalog.Image(MapCatalog.Maps.Single(map => map.Id == mapId)));
            canvas.RouteJoin = plan.Join is { } join ? hierarchy.VisiblePosition(join.Position, join.MapId, mapId) : null;
            canvas.Hearthstone = hierarchy.VisiblePosition(plan.Hearthstone.Position, plan.Hearthstone.MapId, mapId) is { } cast
                ? plan.Hearthstone with { MapId = mapId, Position = cast } : null;
            using var bitmap = new Bitmap(1002, 668);
            canvas.DrawToBitmap(bitmap, new(Point.Empty, bitmap.Size));
            if (review is not null)
            {
                Directory.CreateDirectory(review);
                bitmap.Save(Path.Combine(review, "route-" + mapId + ".png"));
            }
        }
        Assert.Null(state.NavigationRefresh);
        Assert.Empty(state.AutomaticAttempts);

        // A newly selected observed zone must not wait for an assessment that movement never schedules.
        var departure = new ObservedSection("available", now, new() { ["mapId"] = 1455, ["zone"] = "Ironforge" });
        state = state with { Sections = new(state.Sections) { ["zone"] = departure } };
        state = state with { AssessedSections = new(state.Sections) };
        var moved = state with
        {
            Sections = new(state.Sections) { ["zone"] = new("available", now + 1, new() { ["mapId"] = 1453, ["zone"] = "Stormwind City" }) },
            Telemetry = new("available", now + 1, new() { ["mapId"] = 1453 }),
            PendingEvents = [new(state.SessionId, new(1, "zone_changed", "zone", now + 1), now + 1)]
        };
        Assert.False(TravelNavigation.NeedsReassessment(moved));
        Assert.False(BriefingPresentation.From(moved.Advice, moved).AwaitingAssessment);
        Assert.Null(AutomaticRefresh.Required(moved, now + 1));
        Assert.Null(PlayerMapSnapshot.From(moved).Position);
        var arrivalSession = new NavigationSession();
        var arrival = snapshot with { MapId = 1453, Zone = "Stormwind City", Position = new(.710, .726), ObservedAt = now + 1 };
        var onward = arrivalSession.Update(moved, arrival, now + 1);
        Assert.True(onward.Complete, onward.Route.Status);
        Assert.NotEmpty(onward.Paths);
        Assert.Null(onward.Hearthstone);
        Assert.Equal(state.Advice.NextSteps, moved.Advice.NextSteps);
        var major = moved with { PendingEvents = [.. moved.PendingEvents, new(state.SessionId, new(2, "quest_turned_in", "quest", now + 2), now + 2)] };
        Assert.True(BriefingPresentation.From(major.Advice, major).AwaitingAssessment);
        var retained = arrivalSession.Update(major, arrival, now + 2);
        Assert.True(retained.Retained);
        Assert.Equal(onward.Paths, retained.Paths);
    }
}
