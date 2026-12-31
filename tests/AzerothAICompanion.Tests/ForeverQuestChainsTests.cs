using System.Text.Json;
using System.Text.Json.Nodes;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class ForeverQuestChainsTests
{
    const string Fixture = """
          schema = 1,
          faction = "Alliance",
          quests = {
            [1] = {chain=8,classes={8},minLevel=18,preAny={2,3},races={1}},
            [2] = {chain=8,minLevel=15,preAll={4},breadcrumbFor=1},
            [3] = {chain=8,classes={2},minLevel=15},
            [4] = {minLevel=17},
            [5] = {classes={8},minLevel=40},
          },
          zones = {
            [50] = {chains={8},dungeon=true,singles={4}},
          },
        """;

    [Fact]
    public void LeadsStaySeparateFromAcceptedKnowledgeAndRespectFactionRaceClassAndVersion()
    {
        var leads = ForeverQuestChains.Select(Fixture.ReplaceLineEndings("\n"), "Alliance", 8, 1, 15, [2]);
        Assert.Equal(["quest:2", "quest:1", "quest:4"], leads.Select(r => r.Id));
        Assert.Empty(ForeverQuestChains.Select(Fixture, "Horde", 8, 1, 15, []));
        Assert.DoesNotContain(ForeverQuestChains.Select(Fixture.ReplaceLineEndings("\n"), "Alliance", 8, 2, 15, []), r => r.Id == "quest:1");
        var state = RetailTests.State(false) with { WorldFacts = [], QuestLeads = leads };
        var request = new KnowledgeRequest(state, ContextTests.Update() with { CharacterId = state.CharacterId }, 101);
        Assert.All(request.Records, r => Assert.Equal("questLeads", r.Dataset));
        Assert.Empty(new GameDataSnapshot(leads, "Retail/12.1.7/71586", 101).Rows);
        Assert.Empty(new GameDataSnapshot(leads, "Forever/1.61.0/71542", 101).Rows);
        Assert.Empty(new KnowledgeRequest(RetailTests.State() with { WorldFacts = [], QuestLeads = leads }, ContextTests.Update(), 101).Records);
        var tools = new GameDataToolSession(new(request.Records, SqliteKnowledgeStore.ClientKey(state), 101));
        var answer = tools.Invoke("game_data_query", new() { ["dataset"] = "questLeads", ["id"] = "quest:1" });
        var row = JsonNode.Parse(answer["contentItems"]![0]!["text"]!.ToString())!["records"]![0]!;
        Assert.True(row["provenance"]!["requiresCurrentBuildVerification"]!.GetValue<bool>());
        Assert.Equal(2, row["data"]!["preAny"]!.AsArray().Count);
        Assert.Equal("50", row["data"]!["possibleDungeonMaps"]![0]!.ToString());
        Assert.Empty(tools.RetrievedFacts);
    }

    [Fact]
    public void MissingOrChangedLocalArchiveProvidesNoLeads()
    {
        var temp = Directory.CreateTempSubdirectory("quest-leads-");
        try
        {
            var state = RetailTests.State(false);
            state.Sections["character"].Data!["faction"] = "Alliance";
            Assert.Empty(ForeverQuestChains.Read(temp.FullName, state, 101));
            File.WriteAllText(Path.Combine(temp.FullName, ForeverQuestChains.FileName), Fixture);
            Assert.Empty(ForeverQuestChains.Read(temp.FullName, state, 101));
        }
        finally { temp.Delete(true); }
    }

    [Fact]
    public void CheckOptionalPinnedArchiveForBothFactionsWhenSupplied()
    {
        if (Environment.GetEnvironmentVariable("AAC_TEST_FOREVER_CHAINS") is not { Length: > 0 } directory) return;
        foreach (var side in new[] { "Alliance", "Horde" })
        {
            var state = RetailTests.State(false);
            var character = state.Sections["character"].Data!;
            character["faction"] = side;
            character["classId"] = 8;
            character["raceId"] = side == "Alliance" ? 1 : 5;
            var rows = new SqliteKnowledgeStore(directory).ReadQuestLeads(state, 101);
            Assert.InRange(rows.Count, 2, 96);
            Assert.Contains(rows, r => r.Category == "Class");
            Assert.Contains(rows, r => r.Category == "Dungeon");
            Assert.All(rows, r => Assert.Equal(side, JsonSerializer.SerializeToNode(r.Data, Protocol.Json)!["faction"]!.ToString()));
        }
    }
}
