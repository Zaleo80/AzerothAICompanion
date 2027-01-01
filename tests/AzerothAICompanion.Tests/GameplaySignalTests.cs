using System.Text.Json;
using System.Text.Json.Nodes;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class GameplaySignalTests
{
    private const long Now = 1798761600;

    private static CharacterState State(bool retail = false) => new()
    {
        CharacterId = retail ? "Retail:Player-1-ABC" : "Player-1-ABC", SessionId = "current",
        Sections = new()
        {
            ["client"] = new("available", Now, new() { ["flavor"] = retail ? "Retail" : "Forever",
                ["version"] = retail ? GameProduct.RetailVersion : "1.60.1", ["build"] = retail ? 71586 : 71619,
                ["interface"] = retail ? GameProduct.RetailInterface : 16001 }),
            ["character"] = new("available", Now, new() { ["guid"] = "Player-1-ABC", ["faction"] = "Alliance" })
        }
    };

    private static ObservedSection Section(string json) => new("partial", Now, JsonNode.Parse(json)!.AsObject());
    private static GameplaySignal[] For(CharacterState state, string id) =>
        GameplaySignals.Capture(state, Now).Where(s => s.ElementId == id).ToArray();

    [Theory]
    [InlineData(true, 12)]
    [InlineData(false, 13)]
    public void PlayerIntentCasesRequireExplicitPositiveScope(bool retail, int expected)
    {
        var state = State(retail);
        state.Sections["party"] = Section("""{"grouped":true,"memberCount":2}""");
        state.History.Add(new("current", new(1, "encounter_result", "11:2", Now)));
        var profile = state.Preferences.GoalPreferences;
        var elements = GameplayCatalog.Elements.Where(e =>
            GameplayCoverage.Route(SqliteKnowledgeStore.ClientKey(state)!, e.Id) == GameplayRoute.PlayerIntent).ToArray();
        Assert.Equal(expected, elements.Length);
        foreach (var e in elements)
        {
            Assert.Empty(For(state, e.Id));
            profile.Interests.Add(new(e.DomainId, 2, "private statement") { ElementId = e.Id, Condition = "private" });
            var interest = Assert.Single(For(state, e.Id));
            Assert.Equal("Intent", interest.Kind);
            Assert.DoesNotContain("private", JsonSerializer.Serialize(interest));
            Assert.DoesNotContain(GameplayCandidates.Capture(state, Now), candidate => candidate.ElementId == e.Id);
            profile.Interests[0] = profile.Interests[0] with { Weight = -1 };
            Assert.Empty(For(state, e.Id));
            profile.Interests.Clear();
        }
        Assert.Empty(profile.Goals);
        Assert.Empty(profile.HardConstraints);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ChatCorrectionExpiresAndManualMilestoneRetainsItsSource(bool retail)
    {
        var state = State(retail);
        state.PlayerMemory.Add(new("m", "Friendship", "private", "session", Now - 10, "request", "private", "private",
            "current", Now + 1, "", 0, []) { ActivityPreference = "Prefer" });
        Assert.Equal("Intent", Assert.Single(For(state, "Friendship")).Kind);
        Assert.Empty(GameplaySignals.Capture(state, Now + 1));
        state.PlayerMemory.Clear();
        var item = new PlayerObjective("objective:mail", state.CharacterId, new("private", Category: "Mail"),
            new("Player", "", "private", Now), ObjectiveStatus.Completed, Now, Now)
            { CompletionSource = "Manual", CompletedAt = Now };
        state.Objectives.Items.Add(item);
        var receipt = Assert.Single(For(state, "Mail"));
        Assert.Equal("Completion", receipt.Kind);
        Assert.Contains("Manual", receipt.Evidence);
        Assert.DoesNotContain("private", JsonSerializer.Serialize(receipt));
        state.Objectives.Items[0] = item with { CharacterId = "other" };
        Assert.Empty(For(state, "Mail"));
        state.Objectives.Items[0] = item with { Status = ObjectiveStatus.Active,
            Definition = new("private", Category: "CommunityEvents") { Activity = new() { EndsAt = Now } } };
        Assert.Empty(For(state, "CommunityEvents"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void OnlyCurrentMatchedOutdoorTargetsProduceConditionalLeads(bool retail)
    {
        var state = State(retail);
        state.Sections["quests"] = Section("""
            {"active":[{"id":7,"objectives":[{"type":"monster","objectID":8,"numRequired":3,"numFulfilled":0}]}]}
            """);
        Assert.Empty(For(state, "Outdoor"));
        var key = SqliteKnowledgeStore.ClientKey(state)!;
        var finding = new WorldFinding("quest:7", "requires", "npc:8", "", "https://example.org/source", key, true);
        var fact = new WorldFact(finding, Now, Now + 180 * 86400);
        state = state with { WorldFacts = [fact] };
        Assert.Equal("Observation", Assert.Single(For(state, "Outdoor")).Kind);
        var lead = Assert.Single(GameplayCandidates.Capture(state, Now), c => c.ElementId == "Outdoor");
        Assert.Equal(CandidateAccess.Conditional, lead.Access);
        Assert.Equal("quest:7/npc:8", lead.Target);
        Assert.Empty(For(state with { WorldFacts = [fact with { ExpiresAt = Now }] }, "Outdoor"));
        Assert.Empty(For(state with { WorldFacts = [fact with { Finding = finding with { Target = "npc:9" } }] }, "Outdoor"));
        Assert.Empty(For(state with { WorldFacts = [fact with { Finding = finding with { Universal = false } }] }, "Outdoor"));
        var objectives = state.Sections["quests"].Data!["active"]![0]!["objectives"]!.AsArray();
        objectives[0]!.AsObject().Remove("objectID");
        Assert.Equal("quest:7/npc:8", Assert.Single(For(state, "Outdoor")).Target);
        Assert.Empty(For(state with { WorldFacts = [fact, fact with { Finding = finding with { Target = "npc:9" } }] }, "Outdoor"));
        objectives.Add(objectives[0]!.DeepClone());
        Assert.Empty(For(state, "Outdoor"));
        state.Sections["quests"].Data!["active"]![0]!["complete"] = true;
        Assert.Empty(For(state, "Outdoor"));
        state.Sections["worldQuests"] = Section("""
            {"offers":[{"questID":7,"inProgress":true,"expiresAt":1798761601}]}
            """);
        Assert.Empty(For(state, "Outdoor"));
        state.Sections.Remove("quests");
        if (retail) Assert.Equal("worldQuest:7/npc:8", Assert.Single(For(state, "Outdoor")).Target);
        else Assert.Empty(For(state, "Outdoor"));
        Assert.Empty(GameplaySignals.Capture(state, Now + 1));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void InventoryAndJournalSignalsNeverImplyUseOrCompleteness(bool retail)
    {
        var state = State(retail);
        state.Sections["titles"] = Section("""{"known":[{"id":9,"name":"private"}]}""");
        state.Sections["mounts"] = Section("""{"collected":[{"id":2,"usable":false}]}""");
        state.Sections["companions"] = Section("""{"known":[{"id":1}]}""");
        state.Sections["inventory"] = Section("""{"contents":[{"itemId":711,"stackCount":1}]}""");
        Assert.Equal(3, For(state, "Collections").Length);
        state.Objectives.Items.Add(new("objective:item", state.CharacterId,
            new("private", Criteria: [new ObjectiveCriterion("item", "private", "CollectedItem") { Target = "711" }]),
            new("Player", "", "private", Now), ObjectiveStatus.Active, Now, Now)
            { CriteriaClientKey = SqliteKnowledgeStore.ClientKey(state)! });
        var observations = For(state, "Collections");
        Assert.Equal(4, observations.Length);
        Assert.All(observations, s => Assert.Equal("Observation", s.Kind));
        Assert.DoesNotContain("private", JsonSerializer.Serialize(observations));
        state.Sections["titles"] = state.Sections["titles"] with { Status = "stale" };
        state.Sections["mounts"].Data!["clientKey"] = "other";
        Assert.Equal(2, For(state, "Collections").Length);
        state.Sections["bags"] = state.Sections["inventory"];
        state.Sections["inventory"] = Section("{}");
        Assert.Single(For(state, "Collections"));
        state.Sections.Remove("client");
        Assert.Empty(GameplaySignals.Capture(state, Now));
    }

    [Fact]
    public void UnstagedConfigurationAndLegacyRewardKeepTheirOwnScope()
    {
        var state = State();
        state.Sections["talents"] = Section("""{"configId":8,"hasStagedChanges":false}""");
        Assert.Equal("config:8", Assert.Single(For(state, "Specializations")).Target);
        state.Sections["talents"].Data!["activeSpecGroup"] = 2;
        Assert.Equal("config:8/group:2", Assert.Single(For(state, "Specializations")).Target);
        state.Sections["talents"].Data!["hasStagedChanges"] = true;
        Assert.Empty(For(state, "Specializations"));
        state.Sections["legacy"] = Section("""
            {"challenges":[{"id":7,"completed":true,"rewardPoints":4,"earnedByMe":false},
                           {"id":8,"completed":true,"rewardPoints":1,"earnedByMe":true},
                           {"id":9,"completed":true,"earnedByMe":true}]}
            """);
        var rows = For(state, "Achievements");
        Assert.Equal(2, rows.Length);
        Assert.Equal("Observation", rows.Single(r => r.Target == "challenge:7").Kind);
        Assert.Equal("Completion", rows.Single(r => r.Target == "challenge:8").Kind);
        Assert.Empty(For(State(true) with { Sections = new(State(true).Sections) { ["legacy"] = state.Sections["legacy"] } }, "Achievements"));
    }

    [Fact]
    public void MatchingRetailParticipationAndRunTimeAreNotOutcomesForOtherModes()
    {
        var state = State(true);
        state.History.Add(new("current", new(1, "match_finished", "pvp", Now, null,
            new JsonObject { ["sourceEvent"] = "PVP_MATCH_COMPLETE", ["client"] = state.Sections["client"].Data!.DeepClone() })));
        Assert.Equal("Observation", Assert.Single(For(state, "PvP")).Kind);
        state.History[0].Event.Current!["client"]!["build"] = 1;
        Assert.Empty(For(state, "PvP"));
        state.Sections["mythicPlus"] = Section("""
            {"season":4,"completedThisWeek":[
                {"completed":true,"thisWeek":true,"mapChallengeModeID":5,"level":11,"season":4,"durationSec":82},
                {"completed":true,"thisWeek":true,"mapChallengeModeID":6,"level":12,"season":3,"durationSec":49},
                {"completed":false,"thisWeek":true,"mapChallengeModeID":5,"level":11,"season":4,"durationSec":77}]}
            """);
        Assert.Equal("season:4/map:5/level:11/seconds:82", Assert.Single(For(state, "Speedruns")).Target);
        Assert.Empty(For(state, "ChallengeRuns"));
        state.Sections["mythicPlus"].Data!["completedThisWeek"]![0]!["level"] = null;
        Assert.Empty(For(state, "Speedruns"));
    }

    [Fact]
    public void ProfessionInputsRequireSpecificCurrentResearchAndServiceIntent()
    {
        var state = State();
        var client = SqliteKnowledgeStore.ClientKey(state)!;
        state.Sections["spells"] = Section("""{"known":[{"spellId":54}]}""");
        state.Sections["inventory"] = Section("""{"contents":[{"itemId":32,"stackCount":1}]}""");
        state.Sections["recipes"] = Section("""
            {"observedClient":{"flavor":"Forever","version":"1.60.1","build":71619},
            "professions":{"11":{"knownById":{"12":{"recipeId":12,"observedAt":1798761600,
            "reagents":[{"required":true,"quantityRequired":1,"reagents":[{"itemID":32}]}]}}}}}
            """);
        Assert.Empty(GameplaySignals.Capture(state, Now));
        var research = new StrategyProvenance("Research", "query", client, Now, Now + 10, new('A', 64),
            [new("Source", "https://example.org/source")], true);
        var crate = new StrategicOpportunity("crate", "Professions", "private", [], [], [], [], [], "private",
            1, 0, 1, 0, [], [], new() { [32] = 1 }, research) { ElementId = "SupplyCrates", ActivityId = "SupplyCrate" };
        state.Strategy.Opportunities.Add(crate);
        state.Objectives.Items.Add(new("objective:branch", state.CharacterId,
            new("private", Criteria: [new ObjectiveCriterion("skill", "private", "Spell") { Target = "54" }]),
            new("Player", "", "private", Now), ObjectiveStatus.Active, Now, Now) { CriteriaClientKey = client });
        state.Strategy.Opportunities.Add(crate with { Id = "skills", ElementId = "ProfessionSpecializations",
            ActivityId = "DevelopTrade", ObjectiveIds = ["objective:branch"] });
        Assert.Equal("Spell:54", Assert.Single(For(state, "ProfessionSpecializations")).Target);
        Assert.Equal("item:32", Assert.Single(For(state, "SupplyCrates")).Target);
        Assert.Empty(GameplaySignals.Capture(state, Now + 10));
        state.Preferences.GoalPreferences.Interests.Add(new("G10", 2, "private") { ElementId = "CraftingServices" });
        Assert.Contains(For(state, "CraftingServices"), s => s.Kind == "Observation" && s.Target == "recipe:12");
        Assert.Contains(GameplayCandidates.Capture(state, Now), c => c.ActivityId == "OfferCraft" && c.Access == CandidateAccess.Conditional);
        state.Sections["inventory"].Data!["contents"]![0]!["stackCount"] = 0;
        Assert.Empty(For(state, "SupplyCrates"));
        Assert.Equal("Intent", Assert.Single(For(state, "CraftingServices")).Kind);
    }
}
