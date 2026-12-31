using System.Text.Json;
using System.Text.Json.Nodes;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class ReleaseAdviceProfileTests
{
    private const long CapturedAt = 1000;

    // Synthetic progression, intent and observations. No saved player profile or subscription call.
    internal static CharacterState Snapshot(string scenario)
    {
        return scenario switch
        {
            "Retail campaign returner" => Adventure(true, "AABCDA01", "PALADIN", 72, 90, 31_000, 95_000, 2_500_000,
                new(MaximumNextSteps: 3, SoloRole: "Damage", GroupMode: "Solo")
                {
                    GoalPreferences = new()
                    {
                        Goals = [new("campaign", "Resume the campaign after a break", 6000),
                            new("gear", "Use carried upgrades for safe solo questing", 4000)],
                        HardConstraints = ["Avoid Dungeons."]
                    }
                },
                [Quest(980201, "Report to the campaign scout", ready: true),
                    Quest(980202, "Clear the supply road", completed: 3, required: 8)]),
            "Retail max level group regular" => Adventure(true, "AABCDA02", "WARRIOR", 90, 90, 0, 0, 9_750_000,
                new(MaximumNextSteps: 5, GroupRole: "Tank", GroupMode: "Observed")
                {
                    GoalPreferences = new()
                    {
                        Goals = [new("group", "Prepare for the weekly dungeon run", 5500),
                            new("gear", "Compare carried gear before spending", 4500)]
                    }
                },
                [Quest(980211, "Recover the expedition records", completed: 1, required: 3, dungeon: true),
                    Quest(980212, "Report the weekly supplies", ready: true)]),
            "Forever pre-talent solo levelling" => Adventure(false, "AABCDA03", "MAGE", 9, 60, 3900, 4200, 820,
                new(MaximumNextSteps: 3, SoloRole: "Damage", GroupMode: "Solo")
                {
                    GoalPreferences = new()
                    {
                        Goals = [new("story", "Finish the local quest hub and reach the next level", 6500),
                            new("save", "Save money for upcoming spell training", 3500)],
                        HardConstraints = ["Avoid PvP."]
                    }
                },
                [Quest(980221, "Return to the village steward", ready: true),
                    Quest(980222, "Collect supplies outside the village", completed: 4, required: 6)]),
            "Forever healer with a partial party" => Adventure(false, "AABCDA04", "PRIEST", 35, 60, 1200, 51_400, 46_500,
                new(MaximumNextSteps: 5, GroupRole: "Healer", GroupMode: "Observed")
                {
                    GoalPreferences = new()
                    {
                        Goals = [new("group", "Heal a relaxed dungeon quest run", 5500),
                            new("practice", "Improve healing and advance an observed gathering skill", 4500)]
                    }
                },
                [Quest(980231, "Recover the missing expedition supplies", completed: 2, required: 4, dungeon: true),
                    Quest(980232, "Deliver the village report", ready: true)]),
            "Forever bank and inventory" => Adventure(false, "AABCDA05", "WARLOCK", 1, 60, 0, 400, 87_850,
                new(MaximumNextSteps: 5) { IsBankAlt = true, GoalPreferences = new()
                {
                    Goals = [new("reserve", "Keep an emergency reserve and sell surplus stock", 10000)]
                } }, []),
            _ => throw new ArgumentOutOfRangeException(nameof(scenario))
        };
    }

    public static TheoryData<string, bool, string, string, int, string, int, bool> ProgressionCases => new()
    {
        // Campaign labels identify test coverage only. The observations carry no invented campaign unlocks.
        { "Retail first quest: Alliance", true, "Alliance", "PALADIN", 1, "Exile's Reach", 1409, false },
        { "Retail first quest: Horde", true, "Horde", "HUNTER", 1, "Durotar", 1, false },
        { "Forever first quest: Alliance", false, "Alliance", "WARRIOR", 1, "Dun Morogh", 1426, false },
        { "Forever first quest: Horde", false, "Horde", "ROGUE", 1, "Tirisfal Glades", 1420, false },
        { "Retail: Burning Crusade", true, "Horde", "SHAMAN", 14, "Hellfire Peninsula", 100, false },
        { "Retail: Wrath of the Lich King", true, "Alliance", "PALADIN", 18, "Howling Fjord", 117, false },
        { "Retail: Cataclysm", true, "Horde", "DRUID", 35, "Mount Hyjal", 198, false },
        { "Retail: Mists of Pandaria", true, "Alliance", "MONK", 24, "The Jade Forest", 371, false },
        { "Retail: Warlords of Draenor", true, "Horde", "WARRIOR", 29, "Frostfire Ridge", 525, false },
        { "Retail: Legion", true, "Alliance", "DEMONHUNTER", 32, "Azsuna", 630, false },
        { "Retail: Battle for Azeroth", true, "Alliance", "ROGUE", 38, "Tiragarde Sound", 895, false },
        { "Retail: Shadowlands", true, "Horde", "PRIEST", 40, "Bastion", 1533, false },
        { "Retail: Dragonflight", true, "Horde", "HUNTER", 11, "The Waking Shores", 2022, false },
        { "Retail: The War Within", true, "Alliance", "MAGE", 73, "Isle of Dorn", 2248, false },
        { "Retail: Midnight", true, "Horde", "PALADIN", 83, "Eversong Woods", 2395, false },
        { "Forever level 10: Alliance", false, "Alliance", "PRIEST", 10, "Dun Morogh", 1426, false },
        { "Forever level 15: Horde", false, "Horde", "HUNTER", 15, "The Barrens", 1413, false },
        { "Forever level 22: Alliance", false, "Alliance", "PALADIN", 22, "Redridge Mountains", 1433, false },
        { "Forever level 31: Horde", false, "Horde", "SHAMAN", 31, "Stonetalon Mountains", 1442, false },
        { "Forever level 39: Alliance", false, "Alliance", "WARRIOR", 39, "Arathi Highlands", 1417, false },
        { "Retail endgame: Alliance", true, "Alliance", "WARRIOR", 90, "Eversong Woods", 2395, true },
        { "Retail endgame: Horde", true, "Horde", "MAGE", 90, "Eversong Woods", 2395, false },
        { "Forever endgame: Alliance", false, "Alliance", "PRIEST", 60, "Stranglethorn Vale", 1434, true },
        { "Forever endgame: Horde", false, "Horde", "SHAMAN", 60, "Arathi Highlands", 1417, false }
    };

    internal static CharacterState ProgressionSnapshot(bool retail, string faction, string classToken, int level,
        string zone, int mapId, bool group)
    {
        var cap = retail ? 90 : 60;
        var endgame = level == cap;
        var preferences = new CharacterPreferences(GroupMode: group ? "Observed" : "Solo", MaximumNextSteps: level < 10 ? 2 : 4)
        {
            Playstyle = new(Goals: group ? "Prepare for relaxed group play and compare carried rewards."
                : "Do useful local work at my level without unnecessary detours or spending."),
            GoalPreferences = new()
            {
                Goals = endgame
                    ? [new("upgrade", "Review carried gear upgrades before spending", 5500),
                        new("session", group ? "Prepare for group content" : "Work on local endgame goals", 4500)]
                    : [new("progress", "Complete the active local objectives and level steadily", 6000),
                        new("save", "Keep enough money for useful upgrades and training", 4000)]
            }
        };
        var guidSuffix = ((retail ? 0xA0100000U : 0xA0200000U) + (uint)(mapId * 1000 + level * 2 +
            (faction == "Horde" ? 1 : 0))).ToString("X8", System.Globalization.CultureInfo.InvariantCulture);
        var questId = 990000 + mapId * 10 + (level == 1 ? 0 : endgame ? 6 : 3);
        var quests = level == 1
            ? new JsonNode[] { Quest(questId, "Speak with the local instructor", type: "event") }
            : [Quest(questId, group ? "Complete the remaining group objective" : "Finish work in the current quest hub",
                completed: 2, required: 6, dungeon: group), Quest(questId + 1, "Return to the local contact", ready: true, type: "event")];
        var state = Adventure(retail, guidSuffix, classToken, level, cap, level == 1 || endgame ? 0 : level * 640,
            endgame ? 0 : level == 1 ? 400 : level * 1000, level == 1 ? 0 : level * level * 235, preferences, quests);
        state.Sections["character"].Data!["faction"] = faction;
        state.Sections["zone"] = new("available", CapturedAt, new() { ["zone"] = zone, ["mapId"] = mapId });
        if (level == 1)
            state.Sections["inventory"] = new("available", CapturedAt, new()
            {
                ["regularTotalSlots"] = 16, ["regularFreeSlots"] = 16, ["occupiedSlots"] = 0,
                ["contents"] = new JsonArray()
            });
        return state;
    }

    [Theory]
    [MemberData(nameof(ProgressionCases))]
    public void StaggeredProgressionPreservesItsOwnObservedContext(string scenario, bool retail, string faction,
        string classToken, int level, string zone, int mapId, bool group)
    {
        var state = ProgressionSnapshot(retail, faction, classToken, level, zone, mapId, group);
        state.Preferences.Validate();
        Assert.Equal(retail, GameProduct.Retail(state));
        Assert.Equal(faction, state.Sections["character"].Data!["faction"]!.ToString());
        Assert.Equal(level, state.Sections["character"].Data!["level"]!.GetValue<int>());
        Assert.Equal(level == (retail ? 90 : 60) ? "EndGame" : "Levelling", GameplayProgression.Context(state).Mode);
        if (retail)
            Assert.Contains(RetailAtlas.For(state).Maps, map => map.Id == mapId && map.Name == zone);
        else
            Assert.Contains(AzerothAICompanion.Bridge.MapCatalog.Maps, map => map.Id == mapId && map.Name == zone);

        var quests = JsonSerializer.SerializeToNode(QuestDifficulty.PlanningContext(state), Protocol.Json)!;
        var payload = new JsonObject { ["questPlanning"] = quests };
        AdviceCoverage.Project(payload, state, ContextTests.Update() with
        {
            CharacterId = state.CharacterId, Question = ConversationHistory.UpdateAdviceQuestion
        }, CapturedAt);
        var brief = payload["sessionBrief"]!;
        Assert.Equal(group ? 1 : 0, brief["groupCandidatesToIdentify"]!.AsArray().Count);
        Assert.Equal(level == 1 ? 0 : 1, brief["readyToTurnIn"]!.AsArray().Count);
        if (level == 1)
        {
            var firstQuest = Assert.Single(quests["quests"]!.AsArray())!;
            var task = Assert.Single(firstQuest["objectives"]!.AsArray())!;
            Assert.Equal("event", task["type"]!.ToString());
            Assert.False(firstQuest["observedObjectiveProgress"]!.GetValue<bool>());
            Assert.Equal(0, task["numFulfilled"]!.GetValue<int>());
            Assert.Empty(state.History);
        }
        Assert.Null(state.Sections.GetValueOrDefault("progression"));
        Assert.False(string.IsNullOrWhiteSpace(scenario));
    }

    [Theory]
    [MemberData(nameof(ProgressionCases))]
    public void ObservedDestinationCountsInWeightedFollowUpReview(string scenario, bool retail, string faction,
        string classToken, int level, string zone, int mapId, bool group)
    {
        var state = ProgressionSnapshot(retail, faction, classToken, level, zone, mapId, group);
        var profile = state.Preferences.GoalPreferences;
        var primary = profile.Goals[0].Id;
        var secondary = profile.Goals[1].Id;
        var questId = JourneyPlanning.ActiveQuestIds(state).Min();
        var marker = new MapPoi("quest:" + questId, mapId, zone, "Quest", .45, .72,
            "Game quest map API", QuestId: questId, QuestPhase: "Objective");
        CharacterState Focus(int primaryWeight, params MapPoi[] markers) => state with
        {
            Preferences = state.Preferences with
            {
                GoalPreferences = profile with
                {
                    Goals = [profile.Goals[0] with { Weight = primaryWeight },
                        profile.Goals[1] with { Weight = GoalPreferences.Total - primaryWeight }]
                }
            },
            MapObservation = new("available", CapturedAt, new()
            {
                ["mapId"] = mapId, ["points"] = JsonSerializer.SerializeToNode(markers, Protocol.Json)
            })
        };
        var answer = JsonNode.Parse("""
            {"sessionReview":{},"independentReview":{"continuation":"Constraint"},
             "itinerary":[
                {"requiresDestination":true,"destinationKeys":[],"requirements":[],
                 "selectedOpportunity":{"source":{"origin":"Observation"},"contributions":[]}},
                {"requiresDestination":false,
                 "selectedOpportunity":{"source":{"origin":"Observation"},"contributions":[]}}
             ],
             "journeyReview":{"quests":{}}}
            """)!.AsObject();
        answer["independentReview"]!["goalCoverage"] = new JsonObject
        {
            [primary] = "Step 1 uses the observed objective.",
            [secondary] = "Step 2 makes practical progress."
        };
        var travelStep = answer["itinerary"]![0]!;
        travelStep["requirements"]!.AsArray().Add(new JsonObject { ["questId"] = questId, ["phase"] = "Objective" });
        travelStep["selectedOpportunity"]!["contributions"]!.AsArray().Add(
            new JsonObject { ["goalId"] = primary, ["value"] = 12 });
        answer["itinerary"]![1]!["selectedOpportunity"]!["contributions"]!.AsArray().Add(
            new JsonObject { ["goalId"] = secondary, ["value"] = 10 });
        answer["journeyReview"]!["quests"]!["999999"] = new JsonObject
        {
            ["role"] = "Deferred", ["timing"] = "PublicGap",
            ["benefits"] = new JsonObject { [primary] = 11, [secondary] = 2 }
        };

        Assert.True(QuestMapLocations.UniqueMarkers(Focus(4000, marker)).ContainsKey(new(questId, "Objective")), scenario);
        Assert.Empty(AdviceCoverage.Inspect(answer, Focus(4000, marker), true));
        Assert.EndsWith("999999", Assert.Single(AdviceCoverage.Inspect(answer, Focus(6000, marker), true)));
        Assert.EndsWith("999999", Assert.Single(AdviceCoverage.Inspect(answer, Focus(4000), true)));
        Assert.EndsWith("999999", Assert.Single(AdviceCoverage.Inspect(answer,
            Focus(4000, marker, marker with { Id = marker.Id + "-alternative", X = .6 }), true)));
        travelStep["requirements"]!.AsArray().Add(new JsonObject { ["questId"] = questId, ["phase"] = "TurnIn" });
        Assert.EndsWith("999999", Assert.Single(AdviceCoverage.Inspect(answer, Focus(4000, marker), true)));
    }

    [Theory]
    [InlineData(true, "Horde", "HUNTER", 11, "The Waking Shores", 2022)]
    [InlineData(true, "Alliance", "WARRIOR", 90, "Eversong Woods", 2395)]
    [InlineData(false, "Alliance", "PALADIN", 22, "Redridge Mountains", 1433)]
    [InlineData(false, "Horde", "SHAMAN", 60, "Arathi Highlands", 1417)]
    public async Task ShortAdviceStillReceivesBothObservedQuestPhases(bool retail, string faction, string classToken,
        int level, string zone, int mapId)
    {
        var state = ProgressionSnapshot(retail, faction, classToken, level, zone, mapId, false);
        var quests = JourneyPlanning.ActiveQuestIds(state).Order().ToArray();
        Assert.Equal(2, quests.Length);
        foreach (var quest in QuestActions.Active(state).OfType<JsonObject>()) quest["level"] = level;
        var objective = new MapPoi("quest:" + quests[0], mapId, "Observed objective", "Quest", .45, .72,
            "Game quest map API", QuestId: quests[0], QuestPhase: "Objective");
        var turnIn = objective with
        {
            Id = "quest:" + quests[1], QuestId = quests[1], QuestPhase = "TurnIn", X = .21, Name = "Observed contact"
        };
        state = state with
        {
            MapObservation = new("available", CapturedAt, new()
            {
                ["mapId"] = mapId, ["points"] = JsonSerializer.SerializeToNode(new[] { objective, turnIn }, Protocol.Json)
            })
        };
        Assert.Equal(2, ObjectivePlanner.Refresh(state, CapturedAt).Plan.Steps.Count);
        state = ObjectivePlanner.Refresh(state with { Preferences = state.Preferences with { MaximumNextSteps = 1 } }, CapturedAt);
        Assert.Single(state.Plan.Steps);

        var rpc = new ChatGptAdvisorTests.FakeRpc();
        var update = ContextTests.Update() with
        {
            CharacterId = state.CharacterId, Question = ConversationHistory.UpdateAdviceQuestion
        };
        await new ChatGptAdvisor(rpc, "test-model", "test-workspace").RecommendAsync(state, update, CancellationToken.None);
        var request = rpc.Calls.Single(call => call.Method == "turn/start").Parameters;
        var input = JsonNode.Parse(request["input"]![0]!["text"]!.GetValue<string>())!;
        Assert.Equal(1, input["sessionBrief"]!["capacity"]!.GetValue<int>());
        var stops = input["questAreas"]!["observedStops"]!.AsArray();
        Assert.Collection(stops,
            stop => AssertStop(stop!, quests[0], "Objective"),
            stop => AssertStop(stop!, quests[1], "TurnIn"));
        Assert.Empty(input["questAreas"]!["handInsWithoutMarker"]!.AsArray());

        void AssertStop(JsonNode stop, int questId, string phase)
        {
            Assert.Equal(questId, stop["questId"]!.GetValue<int>());
            Assert.Equal(phase, stop["phase"]!.GetValue<string>());
            Assert.Equal(mapId, stop["mapId"]!.GetValue<int>());
            Assert.Null(stop["x"]);
            Assert.Null(stop["y"]);
        }
    }

    private static CharacterState Adventure(bool retail, string guidSuffix, string classToken, int level,
        int cap, int experience, int requiredExperience, int money, CharacterPreferences preferences, JsonNode[] quests)
    {
        var state = RetailTests.State(retail);
        var guid = "Player-101-" + guidSuffix;
        state.Sections["character"] = new("available", CapturedAt, new()
        {
            ["guid"] = guid, ["name"] = "Synthetic", ["classToken"] = classToken, ["level"] = level,
            ["maximumLevel"] = cap, ["experience"] = experience, ["requiredExperience"] = requiredExperience,
            ["moneyCopper"] = money
        });
        state.Sections["quests"] = new("available", CapturedAt, new() { ["active"] = new JsonArray(quests) });
        var occupied = preferences.IsBankAlt ? 38 : 17;
        state.Sections["inventory"] = new("partial", CapturedAt, new()
        {
            ["regularTotalSlots"] = 48, ["regularFreeSlots"] = 48 - occupied, ["occupiedSlots"] = occupied,
            ["contents"] = new JsonArray(new JsonObject
            {
                ["bag"] = 0, ["slot"] = 1, ["itemId"] = preferences.IsBankAlt ? 993001 : 993002,
                ["name"] = preferences.IsBankAlt ? "Spare trade goods" : "Carried reward ring",
                ["stackCount"] = preferences.IsBankAlt ? 20 : 1, ["quality"] = preferences.IsBankAlt ? 1 : 2
            })
        });
        if (level > 10 && !preferences.IsBankAlt)
            state.Sections["equipment"] = new("partial", CapturedAt, new()
            {
                ["slots"] = new JsonArray(new JsonObject
                {
                    ["slotId"] = 11, ["itemId"] = 993003, ["name"] = "Equipped comparison ring", ["quality"] = 2
                })
            });
        if (preferences.IsBankAlt)
            state.Sections["bank"] = new("unavailable", CapturedAt, null);
        if (preferences.GroupRole == "Healer")
        {
            state.Sections["party"] = new("partial", CapturedAt,
                JsonNode.Parse("""{"grouped":true,"raid":false,"memberCount":2,"members":[{"classToken":"WARRIOR","level":34,"role":"TANK"},{"classToken":"PRIEST","level":35,"role":"HEALER"}]}""")!.AsObject());
            state.Sections["talents"] = new("partial", CapturedAt, JsonNode.Parse("""
                {"hasStagedChanges":false,"treeCurrencies":[{"treeId":700,"currencies":[{"traitCurrencyID":800,"quantity":1}]}],
                 "purchasableEntries":[{"treeId":700,"nodeId":701,"entryId":702,"canPurchase":true}]}
                """)!.AsObject());
            state.Sections["professions"] = new("partial", CapturedAt, JsonNode.Parse("""
                {"observedSkillLines":[{"skillId":186,"rank":141,"maximumRank":225}]}
                """)!.AsObject());
        }
        return state with { CharacterId = retail ? "Retail:" + guid : guid, Preferences = preferences };
    }

    private static JsonObject Quest(int id, string title, int completed = 0, int required = 1,
        bool ready = false, bool dungeon = false, string type = "monster")
    {
        return new JsonObject
        {
            ["id"] = id, ["title"] = title, ["readyToTurnIn"] = ready, ["complete"] = ready, ["requiresGroup"] = dungeon,
            ["tag"] = dungeon ? new JsonObject { ["tagName"] = "Dungeon" } : null,
            ["objectives"] = new JsonArray(new JsonObject
            {
                ["type"] = type, ["text"] = title, ["numFulfilled"] = ready ? required : completed,
                ["numRequired"] = required, ["finished"] = ready
            })
        };
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void LocalQuestResearchLeadsPreservePhaseAndDoNotPromoteDistantHeadings(bool retail)
    {
        var state = RetailTests.State(retail) with { Preferences = new()
        {
            GoalPreferences = new() { Goals =
                [new("local", "Advance useful nearby quests", 6000), new("reserve", "Save for training", 4000)] }
        } };
        var client = SqliteKnowledgeStore.ClientKey(state)!;
        var other = SqliteKnowledgeStore.ClientKey(RetailTests.State(!retail))!;
        var quests = new JsonArray();
        void Add(int id, string header, bool started = false, bool ready = false, bool failed = false)
        {
            var quest = Quest(id, "Quest " + id, completed: started ? 2 : 0, required: 4, ready: ready);
            quest["logHeader"] = header;
            quest["failed"] = failed;
            quests.Add(quest);
        }
        Add(153, "Nearby area");
        Add(154, "Nearby area", started: true);
        Add(155, "Current area", ready: true);
        Add(156, "Far area", ready: true);
        Add(157, "Wrong edition");
        Add(158, "Nearby area", failed: true);
        Add(159, "Ambiguous name");
        state.Sections["quests"] = new("available", CapturedAt, new() { ["active"] = quests });
        state.Sections["zone"] = new("available", CapturedAt, new() { ["mapId"] = 10, ["zone"] = "Current area" });
        GameDataRecord Map(int id, int continent, string name, double left, string key) =>
            new("mapHierarchy", id.ToString(), name, new MapLink(id, continent, name, new(left, 0, .3, .3)),
                new("Fixture map hierarchy", key, ObservedAt: CapturedAt), id, Category: "Region");
        var snapshot = new GameDataSnapshot(GameDataSnapshot.CharacterRecords(state, CapturedAt).Concat([
            Map(10, 1, "Current area", 0, client), Map(11, 1, "Nearby area", .2, client),
            Map(12, 2, "Far area", .2, client), Map(13, 1, "Wrong edition", .2, other),
            Map(14, 1, "Ambiguous name", .2, client), Map(15, 2, "Ambiguous name", .2, client)
        ]), client, CapturedAt);
        JsonObject Payload() => new()
        {
            ["questPlanning"] = JsonSerializer.SerializeToNode(QuestDifficulty.PlanningContext(state), Protocol.Json)
        };
        var payload = Payload();
        AdviceCoverage.Project(payload, state, ContextTests.Update(), CapturedAt, snapshot);
        var leads = payload["sessionBrief"]!["questResearchLeads"]!.AsArray();
        Assert.Collection(leads,
            same =>
            {
                Assert.Equal("ObservedZoneHeading", same!["locality"]!.ToString());
                Assert.Equal(10, same["mapId"]!.GetValue<int>());
                Assert.Equal("TurnIn", Assert.Single(same["candidates"]!.AsArray())!["phase"]!.ToString());
            },
            nearby =>
            {
                Assert.Equal("OverlappingMapFrames", nearby!["locality"]!.ToString());
                Assert.Equal(11, nearby["mapId"]!.GetValue<int>());
                Assert.Equal(new[] { 154, 153 }, nearby["candidates"]!.AsArray().Select(quest => quest!["id"]!.GetValue<int>()));
            });
        Assert.DoesNotContain("bounds", leads.ToJsonString());

        var edition = retail ? "World of Warcraft Retail" : "WoW Forever";
        var firstLook = payload["sessionBrief"]!["openingDestinationResearch"]!.AsArray();
        Assert.Collection(firstLook,
            turnIn => Assert.Equal($"{edition} quest 155 Quest 155 turn-in NPC coordinates", turnIn!["searchQuery"]!.ToString()),
            objective => Assert.Equal($"{edition} quest 154 Quest 154 objective location coordinates", objective!["searchQuery"]!.ToString()));
        Assert.DoesNotContain("mapId", firstLook.ToJsonString());

        var correction = Payload();
        AdviceCoverage.Project(correction, state, ContextTests.Update() with { RevisionRequest = new([], []) }, CapturedAt, snapshot);
        Assert.Null(correction["sessionBrief"]!["openingDestinationResearch"]);
        var excluded = state with { Preferences = state.Preferences with
        {
            GoalPreferences = state.Preferences.GoalPreferences with { HardConstraints = ["Avoid Quests."] }
        } };
        var excludedPayload = Payload();
        AdviceCoverage.Project(excludedPayload, excluded, ContextTests.Update(), CapturedAt, snapshot);
        Assert.Null(excludedPayload["sessionBrief"]!["openingDestinationResearch"]);

        var tools = new GameDataToolSession(snapshot);
        var result = tools.Invoke("game_data_query", new()
        {
            ["dataset"] = "observations", ["category"] = "Quest",
            ["textAny"] = new JsonArray("quests/active/0", "quests/active/1", "equipment/slots/")
        });
        Assert.True(result["success"]!.GetValue<bool>());
        var records = JsonNode.Parse(result["contentItems"]![0]!["text"]!.ToString())!["records"]!.AsArray();
        Assert.Collection(records,
            first => Assert.Equal(153, first!["data"]!["value"]!["id"]!.GetValue<int>()),
            second => Assert.Equal(154, second!["data"]!["value"]!["id"]!.GetValue<int>()));
    }

    [Theory]
    [InlineData("Retail max level group regular", "gear")]
    [InlineData("Forever healer with a partial party", "practice")]
    public void ReweightingTheSameSnapshotChangesWhichDistinctWorkGetsPriority(string scenario, string preparationGoal)
    {
        var snapshot = Snapshot(scenario);
        var review = JsonNode.Parse("""
            {"sessionReview":{"Dungeons":{"decision":"Preparation"},"Gear":{"decision":"Ready"}},
             "independentReview":{"continuation":"Constraint","goalCoverage":{}},"itinerary":[]}
            """)!.AsObject();
        review["sessionReview"]!["Dungeons"]!["benefits"] = new JsonObject { ["group"] = 2000, [preparationGoal] = 0 };
        review["sessionReview"]!["Gear"]!["benefits"] = new JsonObject { ["group"] = 0, [preparationGoal] = 2000 };
        review["independentReview"]!["goalCoverage"] = new JsonObject
        {
            ["group"] = "Prepare the supported group activity.",
            [preparationGoal] = "Compare the carried equipment."
        };
        var profile = snapshot.Preferences.GoalPreferences;
        var alternate = snapshot with { Preferences = snapshot.Preferences with { GoalPreferences = profile with
        {
            Goals = profile.Goals.Select(goal => goal with { Weight = GoalPreferences.Total - goal.Weight }).ToList()
        } } };
        alternate.Preferences.Validate();

        Assert.Collection(AdviceCoverage.Inspect(review, snapshot, true),
            gap => Assert.Contains("Dungeons for group", gap),
            gap => Assert.Contains($"Gear for {preparationGoal}", gap));
        Assert.Collection(AdviceCoverage.Inspect(review, alternate, true),
            gap => Assert.Contains($"Gear for {preparationGoal}", gap),
            gap => Assert.Contains("Dungeons for group", gap));
    }

    [Theory]
    [InlineData("Retail max level group regular", "gear")]
    [InlineData("Forever healer with a partial party", "practice")]
    public void OptionalPublicQuestResearchUsesIssuedWorkAndPlayerWeights(string scenario, string preparationGoal)
    {
        var captured = Snapshot(scenario);
        var originalProfile = captured.Preferences.GoalPreferences;
        CharacterState Focus(int groupWeight) => captured with { Preferences = captured.Preferences with
        {
            GoalPreferences = originalProfile with
            {
                Goals = originalProfile.Goals.Select(goal => goal with
                {
                    Weight = goal.Id == "group" ? groupWeight : GoalPreferences.Total - groupWeight
                }).ToList()
            }
        } };
        var answer = JsonNode.Parse("""
            {"sessionReview":{},
             "independentReview":{"continuation":"Constraint","reason":"Only one outing fits","goalCoverage":{}},
             "itinerary":[
                {"requiresDestination":false,"selectedOpportunity":{
                    "source":{"origin":"Observation"},"contributions":[{"goalId":"group","value":10}]}},
                {"requiresDestination":false,"selectedOpportunity":{
                    "source":{"origin":"Observation"},"contributions":[{"goalId":"preparation","value":10}]}}
             ],
             "journeyReview":{"quests":{"123":{"role":"Deferred","timing":"PublicGap","benefits":{}}}}}
            """)!.AsObject();
        answer["independentReview"]!["goalCoverage"] = new JsonObject
        {
            ["group"] = "Step 1 prepares the group.",
            [preparationGoal] = "Step 2 makes practical progress."
        };
        answer["itinerary"]![1]!["selectedOpportunity"]!["contributions"]![0]!["goalId"] = preparationGoal;
        var quest = answer["journeyReview"]!["quests"]!["123"]!;
        quest["benefits"] = new JsonObject { ["group"] = 8, [preparationGoal] = 4 };

        Assert.EndsWith("123", Assert.Single(AdviceCoverage.Inspect(answer, Focus(6000), true)));
        Assert.Empty(AdviceCoverage.Inspect(answer, Focus(4000), true));
        Assert.Equal("PublicGap", quest["timing"]!.ToString());
        answer["itinerary"]![1]!["condition"] = "Requires candidate eligibility.";
        Assert.EndsWith("123", Assert.Single(AdviceCoverage.Inspect(answer, Focus(4000), true)));
        answer["itinerary"]![1]!["condition"] = "";
        answer["itinerary"]![1]!["requiresDestination"] = true;
        Assert.EndsWith("123", Assert.Single(AdviceCoverage.Inspect(answer, Focus(4000), true)));
        answer["itinerary"]![1]!["requiresDestination"] = false;
        quest["role"] = "Primary";
        Assert.EndsWith("123", Assert.Single(AdviceCoverage.Inspect(answer, Focus(4000), true)));
        quest["role"] = "Deferred";
        answer["independentReview"]!["continuation"] = "PublicGap";
        Assert.Equal(2, AdviceCoverage.Inspect(answer, Focus(4000), true).Length);
    }

    [Theory]
    [InlineData("Retail campaign returner", "campaign", "gear")]
    [InlineData("Forever pre-talent solo levelling", "story", "save")]
    public void LaterQuestResearchDoesNotSpendTheCorrectionForAPlayableSession(
        string scenario, string progressGoal, string otherGoal)
    {
        var state = Snapshot(scenario);
        var questId = JourneyPlanning.ActiveQuestIds(state).Min();
        var answer = JsonNode.Parse("""
            {"sessionReview":{},"independentReview":{"continuation":"Constraint",
                 "goalCoverage":{},"sessionQuestQuestions":[]},
             "itinerary":[{"text":"Use a carried item.","requiresDestination":false}],
             "journeyReview":{"quests":{}}}
            """)!.AsObject();
        var checks = answer["independentReview"]!;
        checks["goalCoverage"]![progressGoal] = "Review quest work for a later outing.";
        checks["goalCoverage"]![otherGoal] = "Use the carried item.";
        var quest = new JsonObject
        {
            ["role"] = "Deferred", ["timing"] = "PublicGap",
            ["benefits"] = new JsonObject { [progressGoal] = 50, [otherGoal] = 0 }
        };
        answer["journeyReview"]!["quests"]![questId.ToString(System.Globalization.CultureInfo.InvariantCulture)] = quest;

        Assert.Empty(AdviceCoverage.Inspect(answer, state, true));
        checks["sessionQuestQuestions"] = new JsonArray(questId);
        Assert.Contains("Resolve public questions for quests", Assert.Single(AdviceCoverage.Inspect(answer, state, true)));
        checks["sessionQuestQuestions"] = new JsonArray();
        quest["role"] = "Primary";
        Assert.Single(AdviceCoverage.Inspect(answer, state, true));
        quest["role"] = "Deferred";
        answer["itinerary"] = new JsonArray();
        Assert.Single(AdviceCoverage.Inspect(answer, state, true));
    }

    [Theory]
    [InlineData("Retail campaign returner", "campaign", "gear")]
    [InlineData("Forever pre-talent solo levelling", "story", "save")]
    public void CoveredWorkNeedsAnExplicitPositiveClaimAndDistinctWorkRemainsEligible(
        string scenario, string questGoal, string preparationGoal)
    {
        var state = Snapshot(scenario);
        var reply = JsonNode.Parse("""
            {"sessionReview":{"Outdoor":{"decision":"Covered"},"Quests":{"decision":"Ready"},
                              "Gear":{"decision":"Preparation"}},
             "independentReview":{"continuation":"Constraint","goalCoverage":{}},
             "itinerary":[{"number":1,"selectedOpportunity":{"domain":"Quests","contributions":[]},
                            "supportingOpportunities":[],"relatedDomains":[]}]}
            """)!.AsObject();
        var review = reply["sessionReview"]!;
        review["Outdoor"]!["benefits"] = new JsonObject { [questGoal] = 4, [preparationGoal] = 0 };
        review["Gear"]!["benefits"] = new JsonObject { [questGoal] = 4, [preparationGoal] = 0 };
        reply["independentReview"]!["goalCoverage"] = new JsonObject
        {
            [questGoal] = "Finish the current quest objective.",
            [preparationGoal] = "Keep a reserve and compare upgrades."
        };
        var step = reply["itinerary"]![0]!;
        step["selectedOpportunity"]!["contributions"] = new JsonArray(new JsonObject { ["goalId"] = questGoal, ["value"] = 4 });
        var links = step["relatedDomains"]!.AsArray();
        links.Add(new JsonObject { ["domain"] = "Outdoor", ["goalId"] = questGoal });

        Assert.Contains("Gear", Assert.Single(AdviceCoverage.Inspect(reply, state, true)));
        review["Outdoor"]!["decision"] = "Ready";
        Assert.Equal(2, AdviceCoverage.Inspect(reply, state, true).Length);
        review["Outdoor"]!["decision"] = "Covered";
        review["Outdoor"]!["benefits"]![preparationGoal] = 7;
        Assert.Contains("Outdoor", AdviceCoverage.Inspect(reply, state, true)[0]);
        review["Outdoor"]!["benefits"]![preparationGoal] = 0;
        links.Clear();
        Assert.Equal(2, AdviceCoverage.Inspect(reply, state, true).Length);
        links.Add(new JsonObject { ["domain"] = "Outdoor", ["goalId"] = questGoal });
        review["Outdoor"]!["decision"] = "PublicGap";
        Assert.Contains(AdviceCoverage.Inspect(reply, state, true), gap => gap.Contains("Resolve missing public facts for Outdoor"));

        review["Outdoor"]!["decision"] = "Covered";
        links.Clear();
        step["requiresDestination"] = false;
        step["selectedOpportunity"]!["source"] = new JsonObject { ["origin"] = "Observation" };
        step["selectedOpportunity"]!["contributions"]![0]!["value"] = 5;
        Assert.Contains("Gear", Assert.Single(AdviceCoverage.Inspect(reply, state, true)));
        step["selectedOpportunity"]!["contributions"]![0]!["value"] = 4;
        Assert.Equal(2, AdviceCoverage.Inspect(reply, state, true).Length);
        step["selectedOpportunity"]!["contributions"]![0]!["value"] = 5;
        step["condition"] = "Confirm access first.";
        Assert.Equal(2, AdviceCoverage.Inspect(reply, state, true).Length);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void CompletePriorityPlanDefersPassiveReviewsAndWeakerFollowUps(bool retail)
    {
        var state = RetailTests.State(retail) with { Preferences = new() { GoalPreferences = new()
        {
            Goals = [new("journey", "Advance nearby quests", 6000), new("reserve", "Reserve funds for training", 4000)]
        } } };
        state.Sections["quests"] = new("available", CapturedAt,
            JsonNode.Parse("""{"active":[{"id":11},{"id":12},{"id":13}]}""")!.AsObject());
        var reply = JsonNode.Parse("""
            {"sessionReview":{"Gear":{"decision":"Covered","benefits":{"journey":0,"reserve":2}}},
             "independentReview":{"continuation":"Complete","blockedByMissingDestination":false,
                "sessionQuestQuestions":[],"goalCoverage":{"journey":"Step 1","reserve":"Keep the reserve"}},
             "itinerary":[{"requiresDestination":true,"destinationKeys":["current"],"dependsOn":[],
                "requirements":[{"questId":11,"phase":"Objective"}],"condition":"If the area fits this outing.",
                "selectedOpportunity":{"domain":"Quests","source":{"origin":"Research","citations":[{"url":"https://example.test/11"}]},
                   "contributions":[{"goalId":"journey","value":5}]}}],
             "journeyReview":{"quests":{
                "11":{"role":"Primary","timing":"Shared","benefits":{"journey":5,"reserve":0}},
                "12":{"role":"Deferred","timing":"PublicGap","benefits":{"journey":3,"reserve":0}},
                "13":{"role":"Deferred","timing":"Separate","benefits":{"journey":2,"reserve":0}}}}}
            """)!.AsObject();
        string[] Review(JsonObject value, bool compareCompletedSession = true) => AdviceCoverage.Inspect(
            value, state, true, null, null, out _, out _, null, out _, compareCompletedSession);
        Assert.Equal(3, Review(reply, compareCompletedSession: false).Length);
        Assert.Empty(Review(reply));

        var stronger = reply.DeepClone().AsObject();
        stronger["journeyReview"]!["quests"]!["12"]!["benefits"]!["journey"] = 6;
        Assert.Contains("12", Assert.Single(Review(stronger)));
        var distinct = reply.DeepClone().AsObject();
        distinct["journeyReview"]!["quests"]!["13"]!["benefits"]!["reserve"] = 1;
        Assert.Contains("13", Assert.Single(Review(distinct)));
        var ready = reply.DeepClone().AsObject();
        ready["sessionReview"]!["Gear"]!["decision"] = "Preparation";
        Assert.Contains("Gear", Assert.Single(Review(ready)));
        var future = reply.DeepClone().AsObject();
        future["itinerary"]![0]!["requirements"]![0]!["phase"] = "TurnIn";
        Assert.Equal(3, Review(future).Length);
        var unbound = reply.DeepClone().AsObject();
        unbound["itinerary"]![0]!["destinationKeys"] = new JsonArray();
        Assert.Equal(3, Review(unbound).Length);
        var priority = reply.DeepClone().AsObject();
        priority["independentReview"]!["sessionQuestQuestions"] = new JsonArray(12);
        Assert.Equal(3, Review(priority).Length);
    }

    [Theory]
    [InlineData("Retail campaign returner", true, "Levelling", 3, 0, 1, 0, "Avoid Dungeons.")]
    [InlineData("Retail max level group regular", true, "EndGame", 5, 1, 1, 0, null)]
    [InlineData("Forever pre-talent solo levelling", false, "Levelling", 3, 0, 1, 0, "Avoid PvP.")]
    [InlineData("Forever healer with a partial party", false, "Levelling", 5, 1, 1, 1, null)]
    [InlineData("Forever bank and inventory", false, "Levelling", 5, 0, 0, 0, null)]
    public void NamedReleaseProfilesProjectDistinctPlanningEvidence(string scenario, bool retail, string progression,
        int capacity, int groupQuests, int handIns, int pointChoices, string? constraint)
    {
        var state = Snapshot(scenario);
        state.Preferences.Validate();
        Assert.Equal(retail, GameProduct.Retail(state));
        Assert.Equal(progression, GameplayProgression.Context(state).Mode);
        Assert.Equal(constraint, state.Preferences.GoalPreferences.HardConstraints.SingleOrDefault());

        var quests = JsonSerializer.SerializeToNode(QuestDifficulty.PlanningContext(state), Protocol.Json);
        var payload = new JsonObject { ["questPlanning"] = quests };
        AdviceCoverage.Project(payload, state, ContextTests.Update() with
        {
            CharacterId = state.CharacterId, Question = ConversationHistory.UpdateAdviceQuestion
        }, CapturedAt);
        var brief = payload["sessionBrief"]!;
        Assert.Equal(capacity, brief["capacity"]!.GetValue<int>());
        Assert.Equal(scenario == "Forever bank and inventory", state.Preferences.IsBankAlt);
        Assert.Equal(groupQuests, brief["groupCandidatesToIdentify"]!.AsArray().Count);
        Assert.Equal(handIns, brief["readyToTurnIn"]!.AsArray().Count);
        Assert.Equal(state.Preferences.GoalPreferences.Goals.Select(goal => goal.Id).Order(),
            brief["goals"]!.AsObject().Select(pair => pair.Key).Order());
        var development = JsonSerializer.SerializeToNode(CompactAdviceContext.Development(state), Protocol.Json)!;
        Assert.Equal(pointChoices, development["choices"]!.AsArray().Count);
        var preparation = JsonSerializer.SerializeToNode(CompactAdviceContext.Preparation(state), Protocol.Json)!;
        Assert.Equal(progression == "Levelling", preparation["experienceToNextLevel"] is not null);
    }
}
