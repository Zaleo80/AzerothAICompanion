using System.Text.Json;
using System.Text.Json.Nodes;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class GameplayProjectionTests
{
    private static CharacterState State(bool retail)
    {
        var state = RetailTests.State(retail);
        if (!retail) state.Sections["client"].Data!["build"] = "71619";
        var data = JsonNode.Parse("""
            {
              "observedAt":100, "regionId":3, "unused":"PRIVATE", "inGuild":false,
              "zonePvpType":"contested", "pvpFlagged":true, "warModeActive":false,
              "duelRequestedAt":91, "duelFinishedAt":93,
              "appearances":[{"sourceId":17,"visualId":77,"collected":true}],
              "toys":[{"itemId":200,"owned":true}],
              "currencies":[{"currencyId":11,"quantity":0}],
              "match":{"active":true,"soloShuffle":true,"ratedArena":true,"seasonId":4,"bracket":7},
              "ratings":[{"seasonId":4,"bracket":7,"mode":"SoloShuffle","rating":1200}],
              "petBattle":true,
              "achievements":[{"id":85,"completed":true,"earnedByMe":false,"criteria":[{"id":86,"completed":true}]}],
              "orders":[{"orderType":0,"spellId":19,"expiresAt":110,"minQuality":1,"orderState":2,
                "reagents":[{"itemId":400,"quantity":2,"source":0}]}]
            }
            """)!.AsObject();
        data["clientKey"] = SqliteKnowledgeStore.ClientKey(state);
        state.Sections["activities"] = new("partial", 100, new() { ["honor"] = 1, ["gameplay"] = data });
        var end = new JsonObject
        {
            ["sourceEvent"] = "PVP_MATCH_COMPLETE",
            ["client"] = state.Sections["client"].Data!.DeepClone(),
            ["match"] = new JsonObject { ["active"] = false, ["ratedBattleground"] = true, ["soloRbg"] = true,
                ["bracket"] = 9, ["seasonId"] = 4 }
        };
        state.History.Add(new("one", new(4, "match_finished", "pvp", 98, Current: end)));
        return state;
    }

    private static JsonObject Data(CharacterState state) => state.Sections["activities"].Data!["gameplay"]!.AsObject();

    [Theory]
    [InlineData(false, 6)]
    [InlineData(true, 12)]
    public void EveryProbeIsScopedAndExposedThroughImmutableLookups(bool retail, int expected)
    {
        var state = State(retail);
        var client = SqliteKnowledgeStore.ClientKey(state)!;
        var before = JsonSerializer.Serialize(state, Protocol.Json);
        var probes = GameplayProbes.Capture(state, 105).ToList();
        var expectedIds = GameplayCoverage.Register(client, 105).Where(c => c.Route == GameplayRoute.ApiProbe)
            .Select(c => c.ElementId).Order().ToList();
        Assert.Equal(expected, expectedIds.Count);
        Assert.Equal(expectedIds, probes.Select(s => s.ElementId).Distinct().Order());
        Assert.All(probes, s => Assert.Equal("Observation", s.Kind));
        Assert.Equal([91L, 93L], probes.Where(s => s.ElementId == "Duels").Select(s => s.ObservedAt));
        Assert.Contains(probes, s => s.ElementId == "WorldPvP" && s.Target!.EndsWith(retail ? "warModeActive:False" : "flagged:True"));
        Assert.Contains(probes, s => s.ElementId == "Guilds" && s.Target == "member:False");
        if (retail)
        {
            Assert.Contains(probes, s => s.ElementId == "RatedArenas" && s.Target == "active/bracket:7/season:4/soloShuffle");
            Assert.Contains(probes, s => s.ElementId == "RatedBattlegrounds" && s.Target == "event:4/bracket:9/season:4/soloRbg");
            Assert.Contains(probes, s => s.ElementId == "CraftingServices" && s.Target!.EndsWith("/item:400x2@0"));
            Assert.DoesNotContain(GameplayProbes.Capture(state, 110), s => s.ElementId == "CraftingServices");
        }
        else Assert.Contains(probes, s => s.Target == "currency:11/quantity:0");
        var records = GameDataSnapshot.CharacterRecords(state, 105).ToList();
        var projected = records.Where(r => r.Category == "Gameplay").ToList();
        Assert.Equal(probes.Count, projected.Count);
        Assert.All(projected, row => Assert.Equal(client, row.Provenance.SourceClientKey));
        Assert.DoesNotContain("PRIVATE", JsonSerializer.Serialize(records, Protocol.Json));
        var compact = CompactAdviceContext.Sections(state)["activities"].Data!;
        Assert.Null(compact["gameplay"]);
        Assert.Equal(1, compact["honor"]!.GetValue<int>());
        Assert.Equal(before, JsonSerializer.Serialize(state, Protocol.Json));
    }

    [Fact]
    public void AchievementScopeCannotConvertPartialOrContradictoryDataToPersonalCredit()
    {
        var state = State(true);
        var row = Data(state)["achievements"]![0]!;
        Assert.DoesNotContain(GameplayProbes.Capture(state, 105), s => s.Kind == "Completion");
        row["earnedByMe"] = true;
        var personal = Assert.Single(GameplayProbes.Capture(state, 105), s => s.Kind == "Completion");
        Assert.Equal("achievement:85", personal.Target);
        row["completed"] = false;
        Assert.DoesNotContain(GameplayProbes.Capture(state, 105), s => s.ElementId == "Achievements");
        Assert.Empty(state.Objectives.Items);
        Assert.Empty(state.NextStepChecks);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ContradictionsDoNotGrantAccessOrReuseMatchModes(bool retail)
    {
        var state = State(retail);
        var data = Data(state);
        data["match"]!["battleground"] = true;
        state.History.Single().Event.Current!["match"] = null;
        data["ratings"]![0]!["mode"] = "2v2";
        data["inGuild"] = "true";
        data["pvpFlagged"] = data["warModeActive"] = null;
        data["duelRequestedAt"] = 101;
        data["duelFinishedAt"] = 0;
        data["petBattle"] = false;
        data["appearances"]![0]!["visualId"] = 0;
        data["orders"]![0]!["spellId"] = -1;
        data["currencies"]!.AsArray().Add(new JsonObject { ["currencyId"] = 11, ["quantity"] = 100 });
        data["toys"]![0]!["owned"] = false;
        data["achievements"] = null;
        Assert.Empty(GameplayProbes.Capture(state, 105));
    }

    [Fact]
    public void RecheckAcrossSwitchBuildTimestampAndMissingSection()
    {
        foreach (var retail in new[] { true, false, true })
        {
            var state = State(retail);
            var data = Data(state);
            var client = data["clientKey"]!.ToString();
            Assert.NotEmpty(GameplayProbes.Capture(state, 105));
            data["clientKey"] = retail ? GameplayCoverage.Forever : GameplayCoverage.Retail;
            Assert.Empty(GameplayProbes.Capture(state, 105));
            data["clientKey"] = client;
            data["observedAt"] = 99;
            Assert.Empty(GameplayProbes.Capture(state, 105));
            data["observedAt"] = 100;
            Assert.Empty(GameplayProbes.Capture(state, 99));
            state.Sections["client"].Data!["build"] = 79999;
            Assert.Empty(GameplayProbes.Capture(state, 105));
            state.Sections["client"].Data!["build"] = client.Split('/')[2];
            Assert.NotEmpty(GameplayProbes.Capture(state, 105));
            state.Sections["activities"] = state.Sections["activities"] with { Status = "stale" };
            Assert.Empty(GameplayProbes.Capture(state, 105));
            state.Sections.Remove("activities");
            Assert.Empty(GameplayProbes.Capture(state, 105));
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AssessmentBindsCompactEvidenceAndOnlyRelevantPublicLeads(bool retail)
    {
        var state = State(retail) with { Preferences = new() { GoalPreferences = new()
        {
            Interests = [new("G13", 3, "Faire") { ElementId = "DarkmoonFaire" },
                new("G09", 2, "Appearances") { ElementId = "Appearances" }]
        } } };
        var schema = AdviceFormat.Schema(false);
        var payload = new JsonObject();
        AdviceFormat.ConstrainAssessment(schema, state, StrategicPlanning.Capture(state, 105));
        GameplayAssessment.Bind(schema, state, 105, payload);
        var evidence = payload["gameplayEvidence"]!;
        Assert.Equal(3, evidence["regionId"]!.GetValue<int>());
        Assert.Equal(retail ? 8 : 11, evidence["researchElements"]!.AsArray().Count);
        Assert.Equal(retail ? 1 : 2, evidence["onHold"]!.AsArray().Count);
        Assert.Equal(retail ? 0 : 2, evidence["unavailable"]!.AsArray().Count);
        Assert.NotNull(evidence["publicLeads"]!["urls"]![retail ? "R9" : "F11"]);
        Assert.InRange(evidence["signals"]!.AsArray().Count, 1, 12);
        Assert.DoesNotContain("PRIVATE", evidence.ToJsonString());
        Assert.DoesNotContain(retail ? "Forever/" : "Retail/", evidence.ToJsonString());
    }
}
