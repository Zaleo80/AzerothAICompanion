using System.Text.Json;
using System.Text.Json.Nodes;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class RetailQuestChainsTests
{
    const string Fixture = """
        ns.CHAINGUIDE_OVERLAYS[100] = {
            layout = {
                [11] = { x = -0.5, y = 0, breadcrumb = true },
                [12] = { x = 1, y = 0 },
                [13] = { x = 1, y = 1 },
            },
            connections = {
                [13] = { 11, 12, 12, 13, 99 },
            },
        }
        ns.CHAINGUIDE_OVERLAYS[101] = {
            layout = {
                [11] = { x = 0, y = 0, optional = true },
                [17] = { x = 1, y = 1 },
            },
            connections = {
                [17] = { 11 },
            },
        }
        names[11] = "untrusted"
        """;
    static CharacterState Player(string faction = "Alliance")
    {
        var state = RetailTests.State();
        state.Sections["character"].Data!["faction"] = faction;
        return state;
    }

    [Fact]
    public void DiagramLinksRemainSeparateAcrossLinesAndNeverGrantCitationOrCompletion()
    {
        var state = Player();
        var leads = RetailQuestChains.Select([Fixture], [13]);
        Assert.Equal(4, leads.Count);
        Assert.Equal("Active", leads.Single(r => r.Id == "quest:13").Category);
        Assert.Equal("Related", leads.Single(r => r.Id == "quest:11").Category);
        var request = new KnowledgeRequest(state with { WorldFacts = [], QuestLeads = leads },
            ContextTests.Update() with {CharacterId = state.CharacterId}, 101);
        Assert.All(request.Records, r => Assert.Equal("questLeads", r.Dataset));
        var snapshot = new GameDataSnapshot(request.Records, SqliteKnowledgeStore.ClientKey(state), 101);
        Assert.Equal(4, snapshot.Rows.Count);
        Assert.DoesNotContain(snapshot.Rows, r => r.Json.Contains("untrusted"));
        var tools = new GameDataToolSession(snapshot);
        JsonNode Lookup(int id)
        {
            var answer = tools.Invoke("game_data_query", new() { ["dataset"]="questLeads", ["id"]="quest:" + id });
            return JsonNode.Parse(answer["contentItems"]![0]!["text"]!.ToString())!["records"]![0]!;
        }
        var row = Lookup(13);
        Assert.True(row["provenance"]!["requiresCurrentBuildVerification"]!.GetValue<bool>());
        Assert.Equal("[11,12]", row["data"]!["diagrams"]![0]!["incoming"]!.ToJsonString());
        var lines = Lookup(11)["data"]!["diagrams"]!;
        Assert.Equal("breadcrumb", lines[0]!["hint"]!.ToString());
        Assert.Equal("[13]", lines[0]!["outgoing"]!.ToJsonString());
        Assert.Equal("optional", lines[1]!["hint"]!.ToString());
        Assert.Equal("[17]", lines[1]!["outgoing"]!.ToJsonString());
        Assert.Empty(tools.RetrievedFacts);
        foreach (var key in new[] { "Forever/1.60.1/71542", "Retail/12.1.5/69952", "Retail/12.1.7/0", "Retail/12.2.0/71586" })
            Assert.Empty(new GameDataSnapshot(leads, key, 101).Rows);
        Assert.Empty(new KnowledgeRequest(RetailTests.State(false) with { WorldFacts = [], QuestLeads = leads }, ContextTests.Update(), 101).Records);
    }

    [Fact]
    public void MissingAndTamperedArchivesStayUnavailable()
    {
        var temp = Directory.CreateTempSubdirectory("retail-leads-");
        try
        {
            var store = new SqliteKnowledgeStore(temp.FullName);
            Assert.Empty(store.ReadQuestLeads(Player(), 101));
            using (var file = File.Create(Path.Combine(temp.FullName, RetailQuestChains.FileName)))
                file.SetLength(RetailQuestChains.Size);
            Assert.Empty(store.ReadQuestLeads(Player(), 101));
        }
        finally { temp.Delete(true); }
    }

    [Fact]
    public void OptionalPinnedRetailArchivePreservesAllDiagramMembershipsAndLinks()
    {
        if (Environment.GetEnvironmentVariable("AAC_TEST_RETAIL_CHAINS") is not { Length: > 0 } directory) return;
        var store = new SqliteKnowledgeStore(directory);
        foreach (var faction in new[] { "Alliance", "Horde" })
        {
            var player = Player(faction);
            var rows = store.ReadQuestLeads(player, 101);
            Assert.Equal(583, rows.Count);
            var diagrams = rows.SelectMany(r => JsonSerializer.SerializeToNode(r.Data, Protocol.Json)!["diagrams"]!.AsArray()).ToArray();
            Assert.Equal(584, diagrams.Length);
            Assert.Equal(67, diagrams.Select(d => d!["lineId"]!.ToString()).Distinct().Count());
            Assert.Equal(677, diagrams.Sum(d => d!["incoming"]!.AsArray().Count));
            Assert.Equal(677, diagrams.Sum(d => d!["outgoing"]!.AsArray().Count));
            Assert.All(rows, r => Assert.Equal("Retail", r.Provenance.SourceEdition));
            var other = RetailTests.State(false);
            other.Sections["character"].Data!["faction"] = faction;
            Assert.DoesNotContain(store.ReadQuestLeads(other, 101), r => r.Provenance.SourceEdition == "Retail");
        }
    }
}
