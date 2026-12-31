using System.Text.Json;
using System.Text.Json.Nodes;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class QuestPlanningTests
{
    const string Forever = "Forever/1.60.1/71139";
    const string Retail = "Retail/12.1.7/71586";
    static WorldFact Fact(int quest, string relation, string target, string client = Forever, WorldRequirements? restrictions = null)
    {
        var finding = new WorldFinding("quest:" + quest, relation, target, "", "https://example.com/quest/" + quest,
            client, restrictions == null) { Requirements = restrictions };
        var fact = new WorldFact(finding, 990, 0);
        return fact with { ExpiresAt = 990 + fact.Lifetime };
    }

    static CharacterState State(string key, params WorldFact[] facts)
    {
        var fixture = RetailTests.State(key == Retail);
        var update = ContextTests.Update() with { CharacterId = fixture.CharacterId, Sections = fixture.Sections };
        update.Sections["client"].Data!["build"] = key.Split('/')[2];
        var character = update.Sections["character"].Data!;
        character["level"] = 14;
        character["classToken"] = "MAGE";
        character["raceToken"] = "Human";
        character["faction"] = "Alliance";
        update.Sections["quests"] = new("partial", 1000, new() { ["active"] = new JsonArray(new JsonObject { ["id"] = 1 }) });
        return ContextMerger.Apply(null, update) with { WorldFacts = facts.ToList() };
    }

    static JsonNode Data(GameDataRecord row) => JsonSerializer.SerializeToNode(row.Data, Protocol.Json)!;

    [Theory]
    [InlineData(Forever, Retail)]
    [InlineData(Retail, Forever)]
    public void FutureClassMilestonesAreScopedToTheRequest(string key, string other)
    {
        var gate = new WorldRequirements("Alliance", "MAGE", 20, 0, 0) { RaceToken = "Human" };
        WorldFact[] facts = [Fact(1,"unlocks","spell:2",key,gate), Fact(1,"unlocks","spell:3",other,gate),
            Fact(2,"unlocks","spell:4",key,gate with { RaceToken = "Dwarf" }),
            Fact(3,"unlocks","spell:5",key,gate with { ClassToken = "PRIEST" }),
            Fact(4,"unlocks","spell:6",key + "0",gate), Fact(5,"unlocks","spell:7",key,gate) with { SupersededAt = 1000 }];
        var state = State(key, facts);
        var request = new KnowledgeRequest(state, ContextTests.Update() with { CharacterId = state.CharacterId }, 1001);
        var summary = JsonSerializer.SerializeToNode(request.Summary, Protocol.Json)!["questPlanning"]!;
        Assert.Equal("20", summary["classMilestones"]![0]!["minimumLevel"]!.ToString());
        var row = Assert.Single(request.Records, r => r.Dataset == "questPlanning");
        Assert.Equal("Class", row.Category);
        Assert.Equal("spell:2", Assert.Single(Data(row)["unlocks"]!.AsArray())!.ToString());
        Assert.Empty(new GameDataSnapshot([row], key + "0", 1001).Rows);
        Assert.Empty(new GameDataSnapshot([row], key, facts[0].ExpiresAt).Rows);
        Assert.Empty(new QuestPlanning(state, facts, facts[0].ExpiresAt, []).Rows);
        Assert.Empty(new QuestPlanning(state, [], 1001, []).Rows);
        var switched = new QuestPlanning(State(other, facts), facts, 1001, []);
        Assert.Equal("spell:3", Data(Assert.Single(switched.Rows))["unlocks"]![0]!.ToString());
    }

    [Fact]
    public void DungeonLookupSeparatesReturnsAndKeepsOptionalBranchesOutOfMandatoryOrder()
    {
        var state = State(Forever, Fact(1,"dungeonObjective","zone:42"), Fact(1,"turnInOutside","zone:42"),
            Fact(2,"requires","quest:1"), Fact(2,"pickupZone","zone:7"), Fact(3,"requires","quest:2"),
            Fact(3,"requiresOneOf","quest:5"), Fact(3,"requiresOneOf","quest:6"), Fact(4,"breadcrumbFor","quest:3"),
            Fact(3,"dungeonObjective","zone:42"), Fact(7,"dungeonObjective","zone:42"));
        var request = new KnowledgeRequest(state, ContextTests.Update(), 1001);
        var summary = JsonSerializer.SerializeToNode(request.Summary, Protocol.Json)!["questPlanning"]!;
        var region = Assert.Single(summary["regionalPickupsToVerify"]!.AsArray())!;
        Assert.Equal("zone:7", region["region"]!.ToString());
        Assert.Equal("quest:3", region["links"]![0]!["goal"]!.ToString());
        var tools = new GameDataToolSession(new(request.Records, Forever, 1001));
        var answer = tools.Invoke("game_data_query", new() { ["dataset"] = "questPlanning", ["instance"] = "zone:42" });
        var rows = JsonNode.Parse(answer["contentItems"]![0]!["text"]!.ToString())!["records"]!.AsArray();
        Assert.Equal(3, rows.Count);
        Assert.Equal(2, rows.Count(r => r!["data"]!["earliestChainVisit"]!.ToString() == "1"));
        var second = rows.Single(r => r!["data"]!["earliestChainVisit"]!.ToString() == "2")!["data"]!["chain"]!;
        Assert.Equal(2, second["requiresOneOf"]!.AsArray().Count);
        var order = second["mandatoryOrder"]!.AsArray();
        Assert.Equal(["quest:1","quest:2"], order.Select(o => o!["quest"]!.ToString()));
        Assert.Equal("1000", order[0]!["observedActiveAt"]!.ToString());
        Assert.Null(order[1]!["historicalTurnInAt"]);
    }

    [Fact]
    public void OnlyCitedSearchResultsSurviveStorageAndPlanningDoesNotGrantCitationCredit()
    {
        var state = State(Forever);
        var turn = new KnowledgeRequest(state, ContextTests.Update(), 1001);
        var link = Fact(3, "requires", "quest:2").Finding with { SourceUrl = "https://bindonforever.com/quest/3" };
        var answer = JsonSerializer.SerializeToNode(new { newFindings = new[] { link } }, Protocol.Json);
        List<Citation> citations = [new("Quest", link.SourceUrl)];
        List<WorldFact> Read(List<Citation> sources) => turn.Collect(answer, sources, 1002, (_, _) => { }, new HashSet<string>(), null);
        Assert.Empty(Read(citations));
        turn.ObserveSearch(new JsonObject { ["results"] = new JsonArray(new JsonObject { ["url"] = link.SourceUrl }) });
        Assert.Empty(Read([]));
        var collected = Read(citations);
        var fact = Assert.Single(collected);
        var directory = Directory.CreateTempSubdirectory("quest-planning-");
        try
        {
            var store = new SqliteKnowledgeStore(directory.FullName);
            store.SaveFacts(state, new("Test", citations, "fixture", WebResearchPerformed: true) { Findings = collected }, 1002);
            var restored = state with { WorldFacts = store.ReadFacts(state, 1003) };
            var request = new KnowledgeRequest(restored, ContextTests.Update(), 1003);
            var tools = new GameDataToolSession(new(request.Records, Forever, 1003));
            var graph = tools.Invoke("game_data_query", new() { ["dataset"] = "questPlanning", ["id"] = "quest:3" });
            Assert.Contains(fact.Id, graph.ToJsonString());
            Assert.Empty(tools.RetrievedFacts);
            tools.Invoke("game_data_query", new() { ["dataset"] = "knowledge", ["id"] = fact.Id });
            Assert.Contains(fact.Id, tools.RetrievedFacts);
            Assert.True(request.Supports(link.SourceUrl, tools.RetrievedFacts, 1004));
            Assert.False(request.Supports(link.SourceUrl, tools.RetrievedFacts, fact.ExpiresAt));
        }
        finally { directory.Delete(true); }
    }

    [Fact]
    public void ExclusionsAndUnavailablePickupsPropagateToDungeonGoals()
    {
        WorldFact[] facts = [Fact(1, "exclusiveWith", "quest:2"), Fact(3, "requires", "quest:2"),
            Fact(3, "dungeonObjective", "zone:4"), Fact(5, "startsAt", "npc:8", Forever, new("", "ROGUE", 10, 0, 0)),
            Fact(6, "requires", "quest:5"), Fact(6, "dungeonObjective", "zone:4")];
        var plan = new QuestPlanning(State(Forever), facts, 1001, []);
        Assert.Empty(JsonSerializer.SerializeToNode(plan.Summary, Protocol.Json)!["dungeonGroups"]!.AsArray());
        Assert.True(Data(plan.Rows.Single(r => r.Id == "quest:3"))["verifyExclusion"]!.GetValue<bool>());
        Assert.Equal("quest:5", Data(plan.Rows.Single(r => r.Id == "quest:6"))["verifyPickup"]![0]!.ToString());
        Assert.All(plan.Rows.Where(r => r.Category == "Dungeon"), r => Assert.Null(Data(r)["earliestChainVisit"]));
    }

    [Fact]
    public void ParallelPrerequisitesShareOneVisitAndHistoricalFlagsNeverProveTurnIn()
    {
        WorldFact[] facts = [Fact(1, "dungeonObjective", "zone:7"), Fact(1, "turnInOutside", "zone:7"),
            Fact(2, "dungeonObjective", "zone:7"), Fact(2, "turnInOutside", "zone:7"),
            Fact(3, "requires", "quest:1"), Fact(3, "requires", "quest:2"), Fact(3, "dungeonObjective", "zone:7")];
        var state = State(Forever);
        state.Sections["completedQuests"] = new("available", 999, new() { ["historicalCompletedIds"] = new JsonArray(2) });
        var plan = new QuestPlanning(state, facts, 1001, []);
        var result = Data(plan.Rows.Single(r => r.Id == "zone:7/quest:3"));
        Assert.Equal("2", result["earliestChainVisit"]!.ToString());
        Assert.Null(result["chain"]!["mandatoryOrder"]![1]!["historicalTurnInAt"]);
    }

    [Fact]
    public void CyclesAndMalformedEdgesDoNotProduceVisitClaims()
    {
        WorldFact[] facts = [Fact(1,"requires","quest:2"), Fact(2,"requires","quest:1"), Fact(1,"dungeonObjective","zone:9")];
        var plan = new QuestPlanning(State(Forever), facts, 1001, []);
        var row = Data(plan.Rows.Single(r => r.Category == "Dungeon"));
        Assert.Null(row["earliestChainVisit"]);
        Assert.True(row["chain"]!["cycleOrLimit"]!.GetValue<bool>());
        Assert.False(Fact(1,"dungeonObjective","item:4").Current(Forever,1001));
        Assert.False(Fact(1,"requiresOneOf","zone:4").Current(Forever,1001));
    }
}
