using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

// Only aggregate shapes from historical collectors. All identities, quest rows,
// timestamps and talent choices are synthetic. No player files or provider required.
public sealed class SavedJourneyScenarioTests
{
    private static CharacterState Snapshot(bool retail, int level, string token, int count,
        int dungeons, int elites, int handIns, int failed, int[] balances, int skill, int rank, int cap,
        bool legacy, bool staleRecipes)
    {
        var state = RetailTests.State(retail);
        var sections = state.Sections;
        var character = sections["character"].Data!;
        character["level"] = level;
        character["maximumLevel"] = retail ? 90 : 60;
        character["classToken"] = token;
        sections["client"].Data!["build"] = retail ? "71586" : level == 6 ? "71542" : "71619";
        var quests = new JsonArray();
        // One of the Forever hand-ins is itself a dungeon quest.
        var shared = !retail && dungeons > 0 && handIns > 0;
        for (int i = 0; i < count; i++)
        {
            var tag = i < dungeons ? "Dungeon" : i < dungeons + elites ? "Elite" : null;
            var ready = shared && i == 0 || i >= count - handIns + (shared ? 1 : 0);
            var row = new JsonObject
            {
                ["id"] = 980100 + i, ["title"] = $"Fixture chapter {i + 1}",
                ["requiresGroup"] = tag != null, ["readyToTurnIn"] = ready, ["complete"] = ready,
                ["failed"] = i >= dungeons + elites && i < dungeons + elites + failed
            };
            if (tag != null) row["tag"] = new JsonObject { ["tagName"] = tag };
            quests.Add(row);
        }
        sections["quests"] = new("available", 100, new() { ["active"] = quests });
        var currencies = balances.Select((quantity, i) => new { traitCurrencyID = 800 + i, quantity });
        sections["talents"] = new("partial", 100, JsonSerializer.SerializeToNode(new
        {
            hasStagedChanges = false,
            treeCurrencies = new[] { new { treeId = 700, currencies } },
            purchasableEntries = new[] { new { treeId = 700, nodeId = 701, entryId = 702, canPurchase = true } }
        })!.AsObject());
        var skills = new JsonArray();
        if (skill > 0) skills.Add(new JsonObject { ["skillId"] = skill, ["rank"] = rank, ["maximumRank"] = cap });
        sections["professions"] = new("partial", 100, new() { ["observedSkillLines"] = skills });
        sections["recipes"] = staleRecipes ? new("stale", 90, new() { ["professions"] = new JsonObject() })
            : new("unavailable", 100, null);
        var export = new ObservationExport(2, state.CharacterId, "session", "export", 100, sections, [], null, false);
        var prefix = legacy ? "AIAssistant" : "AzerothAICompanion";
        var json = JsonSerializer.Serialize(export, Protocol.Json);
        var lua = $"{prefix}Export = \"" + json.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
        var parsed = ObservationProtocol.Read(LuaExchange.ReadExport(lua));
        return ContextMerger.Apply(null, ContextTests.Update() with
        {
            CharacterId = parsed.CharacterId, SessionId = parsed.SessionId, Sections = parsed.Sections
        });
    }

    [Theory]
    // Edition, level, class, log size, dungeon, elite, hand-ins, failed, balances, skill line, rank, cap, old format, cached recipes.
    [InlineData(false, 1, "WARLOCK", 0, 0, 0, 0, 0, new int[] { 0 }, 333, 50, 75, true, true)]
    [InlineData(false, 1, "WARLOCK", 0, 0, 0, 0, 0, new int[] { 0 }, 333, 50, 75, false, false)]
    [InlineData(false, 6, "SHAMAN", 3, 0, 0, 0, 0, new int[] { 0 }, 393, 3, 75, true, false)]
    [InlineData(false, 34, "PALADIN", 37, 8, 4, 9, 1, new int[] { 0 }, 186, 148, 225, true, true)]
    [InlineData(false, 35, "PALADIN", 36, 8, 5, 4, 1, new int[] { 1 }, 186, 153, 225, false, true)]
    [InlineData(true, 45, "PRIEST", 20, 0, 0, 0, 0, new int[] { 0, 0, 0, 0, 0 }, 0, 0, 0, true, false)]
    [InlineData(true, 71, "PALADIN", 36, 2, 0, 9, 0, new int[] { 0, 0, 1, 1, 0 }, 2474, 75, 75, true, true)]
    [InlineData(true, 80, "MAGE", 17, 0, 0, 7, 0, new int[] { 0, 0, 10, 0, 10 }, 0, 0, 0, true, false)]
    public void SavedContextReachesAdviceWithoutInventingMissingEvidence(bool retail, int level, string token,
        int count, int dungeons, int elites, int handIns, int failed, int[] balances, int skill, int rank,
        int cap, bool legacy, bool staleRecipes)
    {
        var state = Snapshot(retail, level, token, count, dungeons, elites, handIns, failed,
            balances, skill, rank, cap, legacy, staleRecipes);
        Assert.Equal(retail, GameProduct.Retail(state));
        Assert.NotNull(GameProduct.ResearchContext(state));
        var planning = JsonSerializer.SerializeToNode(QuestDifficulty.PlanningContext(state), Protocol.Json)!;
        var payload = new JsonObject { ["questPlanning"] = planning };
        AdviceCoverage.Project(payload, state, ContextTests.Update() with
        {
            CharacterId = state.CharacterId, Question = ConversationHistory.UpdateAdviceQuestion
        }, 1000);
        var brief = payload["sessionBrief"]!;
        var quests = planning["quests"]!.AsArray();
        Assert.Equal(count, quests.Select(q => q!["id"]!.GetValue<int>()).Distinct().Count());
        Assert.Equal(failed, quests.Count(q => q!["failed"]!.GetValue<bool>()));
        Assert.Equal(handIns, brief["readyToTurnIn"]!.AsArray().Count);
        var groups = brief["groupCandidatesToIdentify"]!.AsArray();
        Assert.Equal(dungeons + elites, groups.Count);
        Assert.Equal(dungeons, groups.Count(q => q!["observedType"]!.ToString() == "Dungeon"));
        Assert.Equal(!retail && dungeons > 0, groups.Any(q => q!["readyToTurnIn"]!.GetValue<bool>()));
        var development = JsonSerializer.SerializeToNode(CompactAdviceContext.Development(state), Protocol.Json)!;
        Assert.Equal(balances, development["balances"]!.AsArray().Select(b => b!["quantity"]!.GetValue<int>()));
        Assert.Equal(balances.Any(n => n > 0), development["choices"]!.AsArray().Count > 0);
        var skills = development["skills"]!.AsArray();
        if (skill == 0) Assert.Empty(skills);
        else
        {
            var observed = Assert.Single(skills)!;
            Assert.Equal(skill, observed["id"]!.GetValue<int>());
            Assert.Equal(rank, observed["rank"]!.GetValue<int>());
            Assert.Equal(cap, observed["cap"]!.GetValue<int>());
        }
        Assert.Equal(staleRecipes ? "stale" : "unavailable", state.Sections["recipes"].Status);
        Assert.Null(state.Sections["character"].Data!["classId"]);
    }

    [Fact]
    public void SupplementedCharacterIdsOnlyUnlockMatchingQuestLeadsInTheCopy()
    {
        var old = Snapshot(false, 6, "SHAMAN", 3, 0, 0, 0, 0, [0], 393, 3, 75, true, false);
        var original = old.Sections["character"].Data!;
        var augmented = original.DeepClone().AsObject();
        // Synthetic IDs exercise the filters without guessing a real race ID.
        augmented["classId"] = 901;
        augmented["raceId"] = 902;
        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
        using (var writer = new StreamWriter(zip.CreateEntry("ForeverQuestChains_Data_Alliance/Data.lua").Open()))
            writer.Write("""
                  schema = 1,
                  faction = "Alliance",
                  quests = {
                    [980100]={classes={901},races={902},minLevel=5},
                    [980101]={classes={901},races={903},minLevel=5},
                    [980102]={classes={904},races={902},minLevel=5},
                  },
                """.ReplaceLineEndings("\n"));
        buffer.Position = 0;
        using var archive = new ZipArchive(buffer, ZipArchiveMode.Read);
        Assert.Empty(ForeverQuestChains.FromArchive(archive, original, "Alliance", 6, []));
        var lead = Assert.Single(ForeverQuestChains.FromArchive(archive, augmented, "Alliance", 6, []));
        Assert.Equal("quest:980100", lead.Id);
        Assert.Null(original["raceId"]);
    }

    [Fact]
    public void FreshSnapshotReplacesPriorQuestLogAndExposesNewPoint()
    {
        var before = Snapshot(false, 34, "PALADIN", 37, 8, 4, 9, 1, [0], 186, 148, 225, true, true);
        var after = Snapshot(false, 35, "PALADIN", 36, 8, 5, 4, 1, [1], 186, 153, 225, false, true);
        var next = ContextMerger.Apply(before, ContextTests.Update(version: 2, batch: "new-level") with
        {
            CharacterId = before.CharacterId, SessionId = before.SessionId, Sections = after.Sections
        });
        var review = JsonSerializer.SerializeToNode(CompactAdviceContext.Development(next), Protocol.Json)!;
        Assert.Single(review["choices"]!.AsArray());
        Assert.Equal(153, review["skills"]![0]!["rank"]!.GetValue<int>());
        Assert.Equal(36, next.Sections["quests"].Data!["active"]!.AsArray().Count);
        Assert.Equal(37, before.Sections["quests"].Data!["active"]!.AsArray().Count);
    }

    [Fact]
    public void LocalChecklistSkipsNonTravelStepThenAdvancesToAnotherMap()
    {
        var state = JourneyAcceptanceTests.State();
        var actions = state.Advice.Itinerary!.Actions;
        var plan = new ProgressionItinerary([
            new("talent", 1, "Spend one point.", [], true, [], [], "", [], false),
            actions[0] with { Number = 2 }, actions[1] with { Number = 3 }, actions[2] with { Number = 4 }
        ]);
        state = state with { Advice = state.Advice with { Itinerary = plan, NextSteps = plan.Text } };
        var checks = NextStepChecklist.Current(state, 1000);
        Assert.Equal(2, LocalNavigationPlanner.Destinations(state, 1000).First().AdviceStep);
        state = NextStepChecklist.Set(state, checks[0].Key, true, 1001);
        Assert.Equal(2, LocalNavigationPlanner.Destinations(state, 1001).First().AdviceStep);
        state = NextStepChecklist.Set(state, checks[1].Key, true, 1002);
        Assert.Equal(3, LocalNavigationPlanner.Destinations(state, 1002).First().AdviceStep);
        Assert.Equal(NavigationMapScope.CrossMap, NavigationScope.For(state, 1002));
        Assert.Empty(state.AutomaticAttempts);
        Assert.Empty(state.History);
    }

    [Fact]
    public void CompletedObjectivesInOlderRetailLogDoNotConfirmTurnIn()
    {
        var state = Snapshot(true, 45, "PRIEST", 20, 0, 0, 0, 0, [0, 0, 0, 0, 0], 0, 0, 0, true, false);
        var active = state.Sections["quests"].Data!["active"]!.AsArray();
        foreach (var row in active.Take(7)) row!["complete"] = true;
        var plan = new ProgressionItinerary([
            new("report", 1, "Report to the contact.", [new(980100, "TurnIn")], false, [], [], "", [])
        ]);
        state = state with { AssessedAt = 100, Advice = new(NextSteps: plan.Text, Itinerary: plan) };
        var check = Assert.Single(NextStepChecklist.Current(state, 101));
        Assert.False(check.ManualOnly);
        Assert.Null(check.CompletedAt);
        Assert.All(active, row => Assert.False(row!["readyToTurnIn"]!.GetValue<bool>()));
        var turnedIn = state with
        {
            History = [new(state.SessionId, new(1, "quest_turned_in", "980100", 102), 102)]
        };
        Assert.Equal("Observed", Assert.Single(NextStepChecklist.Current(turnedIn, 103)).CompletionSource);
    }
}
