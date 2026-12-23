using System.Text.Json;
using System.Text.Json.Nodes;
using AzerothAICompanion.Bridge;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class FlightReferenceTests
{
    [Theory]
    [InlineData("Alliance", "flight:67", .717, .496)]
    [InlineData("Horde", "flight:68", .704, .476)]
    public void EasternPlaguelandsShowsOnlyTheCharactersChapelFlightMaster(string faction, string id, double x, double y)
    {
        var state = ContextMerger.Apply(null, ContextTests.Update());
        state.Sections["character"].Data!["faction"] = faction;
        var map = MapCatalog.Maps.Single(m => m.Id == 1423);
        Assert.Equal(2, map.Points.Count(p => p.Category == "Flight"));
        var visible = Assert.Single(map.Points, p => p.Category == "Flight" && MapRelevance.Includes(p, state));
        Assert.Equal(id, visible.Id);
        Assert.Equal(x, visible.X, 6);
        Assert.Equal(y, visible.Y, 6);
        Assert.Contains("Light's Hope Chapel", visible.Notes);
    }

    [Fact]
    public void UnreviewedTaxiRowsNeverReturnAsFallbackFlightMarkers()
    {
        const int mapId = int.MaxValue;
        var taxi = new MapPoi("raw-taxi", mapId, "Unverified taxi", "Flight", .2, .3, "Client table", Faction: "Neutral");
        var landmark = taxi with { Id = "landmark", Category = "Landmark" };
        var map = new MapDefinition(mapId, "No reviewed flights", "", "", "", [taxi, landmark]);
        var reviewed = MapCatalog.WithFlightReferences(map);
        Assert.Equal(landmark, Assert.Single(reviewed.Points));
        Assert.Equal(2, map.Points.Count);
    }

    [Fact]
    public void PlanningReferencesAlsoExcludeUnverifiedTowerTaxiNodes()
    {
        var state = ContextMerger.Apply(null, ContextTests.Update());
        state.Sections["zone"] = new("available", 1000, new JsonObject { ["mapId"] = 1423 });
        var context = JsonSerializer.SerializeToNode(FlightReferences.PlanningContext(state, 1000), Protocol.Json)!;
        var flights = context["flights"]!.AsArray();
        Assert.Equal(2, flights.Count);
        Assert.All(flights, flight => Assert.Equal("Light's Hope Chapel", flight!["name"]!.GetValue<string>()));
        string[] unverified = ["flight:84", "flight:85", "flight:86", "flight:87"];
        Assert.DoesNotContain(FlightReferences.Catalogue.Flights, flight => unverified.Contains(flight.Id)
            || flight.Connections.Any(connection => unverified.Contains(connection.To)));
    }
}
