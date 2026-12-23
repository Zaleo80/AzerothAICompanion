using System.Text.Json;
using System.Text.Json.Nodes;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class TravelNavigationTests
{
    [Theory]
    [InlineData(0, null)]
    [InlineData(75, null)]
    [InlineData(75, 100L)]
    [InlineData(75, 30L)]
    [InlineData(75, 0L)]
    [InlineData(75, -1L)]
    public void RetiredSpendingLimitsAreIgnoredAndTravelUsesObservedFunds(long money, long? legacyLimit)
    {
        var preferences=JsonSerializer.Deserialize<CharacterPreferences>(JsonSerializer.Serialize(new{spendingLimitCopper=legacyLimit}),Protocol.Json)!;
        preferences.Validate();
        var state = new CharacterState { Preferences = preferences, Sections = new()
        { ["character"] = new("available", 1000, new() { ["moneyCopper"] = money }) } };
        var result = TravelNavigation.PlanningContext(state);
        Assert.Equal(money, result.MoneyCopper);
        var saved=JsonSerializer.SerializeToNode(preferences,Protocol.Json)!;
        Assert.Null(saved["spendingLimitCopper"]);
        Assert.Null(JsonSerializer.SerializeToNode(result,Protocol.Json)!["spendingCeilingCopper"]);
        Assert.Equal("observed", result.MoneyStatus);
        Assert.Equal(1000, result.MoneyObservedAt);
    }

    [Theory]
    [InlineData("stale", 100)]
    [InlineData("unavailable", 100)]
    [InlineData("available", -1)]
    public void UnknownOrStaleFundsNeverBecomeAnAvailableTravelBudget(string status, long money)
    {
        var state = new CharacterState { Sections = new()
        { ["character"] = new(status, 1000, new() { ["moneyCopper"] = money }) } };
        Assert.Null(TravelNavigation.PlanningContext(state).MoneyCopper);
        Assert.Null(TravelNavigation.PlanningContext(new()).MoneyCopper);
    }

    [Fact]
    public void FlightEvidenceKeepsDiscoveryUncertaintyAndNeverExportsPlayerOrPoiCoordinates()
    {
        var state = new CharacterState { MapObservation = new("partial", 1234, JsonNode.Parse("""
            {"mapId":1432,"layers":{"flights":"available"},"points":[
              {"id":"flight:1","mapId":1432,"category":"Flight","name":"Missing node","flightUndiscovered":true,"x":0.123,"y":0.456},
              {"id":"flight:2","mapId":1432,"category":"Flight","name":"Discovered node","flightUndiscovered":false},
              {"id":"flight:3","mapId":1432,"category":"Flight","name":"Unknown node"},
              {"id":"flight:4","mapId":1455,"category":"Flight","name":"Wrong map"},
              {"id":"custom","mapId":1432,"category":"Flight","name":"Unestablished node"},42]}
            """)!.AsObject()), Telemetry = new("available", 1234, new() { ["x"] = .987, ["y"] = .654, ["facing"] = 2 }) };
        var result = TravelNavigation.PlanningContext(state);
        Assert.Equal(3, result.Flights.Count);
        Assert.True(result.Flights[0].Undiscovered);
        Assert.Null(result.Flights[1].Undiscovered);
        Assert.Null(result.Flights[2].Undiscovered);
        Assert.All(result.Flights, flight => Assert.Equal(1234, flight.ObservedAt));
        var json = JsonSerializer.SerializeToNode(result, Protocol.Json)!;
        Assert.All(json["flights"]!.AsArray(), flight =>
        { Assert.Null(flight!["x"]); Assert.Null(flight["y"]); Assert.Null(flight["position"]); });
        Assert.DoesNotContain("0.987", json.ToJsonString());
        state.MapObservation.Data!["layers"]!["flights"] = "unavailable";
        Assert.Empty(TravelNavigation.PlanningContext(state).Flights);
    }

    [Fact]
    public void ChangedFundsKeepPreviousAdviceVisibleForReviewButCoordinateAndXpSamplesDoNotInvalidateIt()
    {
        var character = new ObservedSection("available", 1000, new() { ["moneyCopper"] = 100, ["experience"] = 0 });
        var path = new MapPoi("road", 1432, "Walk to the dock", "Landmark", .4, .4, "AI research · Fixture",
            Geometry: "Path", ShapePoints: [new(.4,.4), new(.5,.5)], NextStep: true);
        var state = new CharacterState { Advice = new(NextSteps: "1. Take the flight.", Navigation: "Fly to the destination."),
            AdviceMapPins = [path], Sections = new() { ["character"] = character }, AssessedSections = new() { ["character"] = character } };
        Assert.True(MapRelevance.Includes(path, state));
        var unchanged = state with { Sections = new() { ["character"] = character with { ObservedAt = 1010, Data = (JsonObject)character.Data!.DeepClone() } },
            Telemetry = new("available", 1010, new() { ["x"] = .8, ["y"] = .4 }) };
        unchanged.Sections["character"].Data!["experience"] = 12;
        Assert.False(TravelNavigation.NeedsReassessment(unchanged));
        Assert.Equal(state.Advice, BriefingPresentation.From(state.Advice, unchanged).Advice);
        unchanged.Sections["character"].Data!["moneyCopper"] = 457;
        Assert.False(TravelNavigation.NeedsReassessment(unchanged));
        Assert.Equal(state.Advice, BriefingPresentation.From(state.Advice, unchanged).Advice);
        Assert.True(MapRelevance.Includes(path, unchanged));
        unchanged.Sections["character"].Data!["moneyCopper"] = 0;
        var shown = BriefingPresentation.From(state.Advice, unchanged);
        Assert.True(shown.AwaitingAssessment);
        Assert.Equal(state.Advice, shown.Advice);
        Assert.True(MapRelevance.Includes(path, unchanged));
        Assert.Equal("Fly to the destination.", state.Advice.Navigation);
    }

    [Fact]
    public void NextAreaPickupIsVisibleBeforeAcceptanceAndFreeTramStopsRemainAvailableAtZeroFunds()
    {
        var pickup = new MapPoi("pickup", 1453, "Next hub quest", "Quest", .3, .4, "AI research · Fixture",
            QuestId: 123, QuestPhase: "Pickup", QuestStart: true, NextStep: true);
        var tram = new MapPoi("tram", 1455, "Free tram", "Tram", .3, .4, "AI research · Fixture", NextStep: true);
        var state = new CharacterState { Advice = new(NextSteps: "1. Walk to the free tram, then visit the quest hub."),
            AdviceMapPins = [pickup, tram], Sections = new()
            {
                ["character"] = new("available", 1000, new() { ["moneyCopper"] = 0 }),
                ["quests"] = new("available", 1000, JsonNode.Parse("""{"active":[]}""")!.AsObject())
            } };
        Assert.True(MapRelevance.Includes(pickup, state));
        Assert.True(MapRelevance.Includes(tram, state));
        Assert.False(MapRelevance.Includes(tram with { NextStep = false }, state));
        Assert.False(MapRelevance.Includes(tram, state with { AdviceMapPins = [] }));
        state.Sections["quests"].Data!["active"]!.AsArray().Add(new JsonObject { ["id"] = 123 });
        Assert.False(MapRelevance.Includes(pickup, state));
    }
}
