using System.Text.Json;
using System.Text.Json.Nodes;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class GameplayCandidateTests(Xunit.Abstractions.ITestOutputHelper output)
{
    private const long Now = 1798761600;

    private static CharacterState State(bool retail = false) => new()
    {
        CharacterId = retail ? "Retail:Player-1-ABC" : "Player-1-ABC", SessionId = "session", Version = 12,
        Sections = new()
        {
            ["client"] = new("available", Now, new() { ["flavor"] = retail ? "Retail" : "Forever",
                ["version"] = retail ? GameProduct.RetailVersion : "1.60.1", ["build"] = retail ? 71586 : 71619,
                ["interface"] = retail ? GameProduct.RetailInterface : 16001 }),
            ["character"] = new("available", Now, new() { ["guid"] = "Player-1-ABC", ["moneyCopper"] = 100 }),
            ["party"] = new("partial", Now, new() { ["grouped"] = true, ["memberCount"] = 4 })
        },
        Preferences = new() { GoalPreferences = new()
        {
            Goals = [new("role", "Practise healing", 6000) { GoalType = "Aspiration" },
                new("collect", "Collect an appearance", 4000) { GoalType = "Achievement" }]
        } }
    };

    private static StrategicOpportunity Work(CharacterState state, string id, string domain) =>
        new(id, domain, "Candidate", [], [], [], [new("role", 500)], [], "Expected outcome", 60, 25, .8, 0,
            [], [], [], new("Model", "source", SqliteKnowledgeStore.ClientKey(state)!, Now, Now + 100, new('A', 64)));

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SeparatePvEActivitiesRetainTheirOwnGoalsExclusionsAndGroupConditions(bool retail)
    {
        var state = State(retail);
        var run = Work(state, "run", "Dungeons") with { ElementId = "Dungeons", ActivityId = "CompleteDungeon" };
        var raid = Work(state, "raid", "Raids");
        var draft = state with { Strategy = new() { Opportunities = [run, raid] } };
        var original = JsonSerializer.Serialize(draft, Protocol.Json);
        var choices = GameplayCandidates.Capture(draft, Now);
        Assert.Equal(2, choices.Count);
        Assert.All(choices, c =>
        {
            Assert.Equal("G04", c.DomainId);
            Assert.Equal(CandidateAccess.Reviewable, c.Access);
            Assert.Equal(state.CharacterId, c.Snapshot.CharacterId);
            Assert.Equal(state.Version, c.Snapshot.Version);
        });
        Assert.Equal(original, JsonSerializer.Serialize(draft, Protocol.Json));
        var restricted = draft with { Preferences = draft.Preferences with
        {
            GoalPreferences = draft.Preferences.GoalPreferences with { HardConstraints = ["Avoid Raids"] }
        } };
        Assert.Equal("Dungeons", Assert.Single(GameplayCandidates.Capture(restricted, Now)).ElementId);
        restricted.Sections.Remove("party");
        var conditional = Assert.Single(GameplayCandidates.Capture(restricted, Now));
        Assert.Equal(CandidateAccess.Conditional, conditional.Access);
        Assert.Contains("group", conditional.Reason);
        Assert.Equal(conditional.Id, Assert.Single(GameplayCandidates.Capture(restricted, Now)).Id);
        Assert.Empty(GameplayCandidates.Capture(restricted, Now + 100));
        Assert.Empty(GameplayCandidates.Capture(State(!retail), Now, [run, raid]));
        restricted.Sections["client"].Data!["build"] = 123456;
        Assert.Empty(GameplayCandidates.Capture(restricted, Now));
        restricted.Sections.Remove("client");
        Assert.Empty(GameplayCandidates.Capture(restricted, Now));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void InterestCanResolveATieWithoutBecomingAGoalOrOverridingHardLimits(bool retail)
    {
        var state = State(retail);
        var choices = new[] { Work(state, "a", "Raids"), Work(state, "b", "Dungeons") };
        var profile = state.Preferences.GoalPreferences with
        {
            Interests = [new("G04", -1, "I usually avoid PvE"), new("G04", 3, "Dungeons are my favourite")
                { ElementId = "Dungeons" }]
        };
        state = state with { Preferences = state.Preferences with { GoalPreferences = profile } };
        var candidates = GameplayCandidates.Capture(state, Now, choices);
        Assert.Equal("b", candidates[0].OpportunityId);
        Assert.Equal(3, candidates[0].Interest);
        Assert.Equal(-1, candidates[1].Interest);
        Assert.Equal(candidates[1].WeightedBenefit, candidates[0].WeightedBenefit);
        state = state with { Preferences = state.Preferences with { GoalPreferences = profile with { HardConstraints = ["Avoid PvE"] } } };
        Assert.Empty(GameplayCandidates.Capture(state, Now, choices));
        state = state with { Preferences = state.Preferences with { GoalPreferences = profile with { Goals = [] } } };
        var option = Assert.Single(GameplayCandidates.Capture(state, Now, [choices[1] with { Contributions = [] }]));
        Assert.Empty(option.Benefits);
        Assert.Equal(0, option.WeightedBenefit);
        Assert.Equal(3, option.Interest);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RepeatedOutcomesAndSharedWorkDoNotInflateBenefitsOrSpend(bool retail)
    {
        var state = State(retail);
        var first = Work(state, "first", "Dungeons") with
        {
            AdviceStep = 1, Contributions = [new("role", 500), new("collect", 300)],
            OutcomeCriteria = [new("reward", "Equipment", "99", 1, "Possible upgrade")]
        };
        var second = first with { AdviceStep = 2, Id = "second", Dependencies = ["first"], CostCopper = null,
            Contributions = [new("collect", 350)], Confidence = .3 };
        var other = Work(state, "alternative", "Mastery");
        state = state with { Strategy = new() { Opportunities = [first, second, other] } };
        var comparison = GameplayCandidates.Compare(state, Now, [first, first, second]);
        Assert.Null(comparison.Conflict);
        Assert.Equal(2, comparison.Steps.Count);
        Assert.Null(comparison.Steps[0].AlternativeId);
        Assert.Equal("alternative", Assert.Single(GameplayCandidates.Compare(state, Now, [first]).Steps).AlternativeId);
        Assert.Equal(25, comparison.KnownCopper);
        Assert.True(comparison.CostUnknown);
        Assert.Equal(120, comparison.KnownSeconds);
        Assert.Equal(50, Assert.Single(comparison.Steps[1].MarginalBenefits).Value);
        Assert.Equal(500 * 6000 + 350 * 4000, comparison.WeightedBenefit);
        Assert.Equal(.3, comparison.Steps[1].Confidence);
        Assert.NotNull(GameplayCandidates.Compare(state, Now, [first, first with { CostCopper = 0 }]).Conflict);
        Assert.NotNull(GameplayCandidates.Compare(state, Now, [first, second with { CostCopper = 80 }]).Conflict);
        Assert.NotNull(GameplayCandidates.Compare(state, Now, [first, second with { RequiredItems = new() { [99] = 1 } }]).Conflict);
        state = state with { Strategy = state.Strategy with { SessionWindow = new(state.SessionId, Now, Now + 75, "") } };
        Assert.NotNull(GameplayCandidates.Compare(state, Now).Conflict);
        Assert.Null(GameplayCandidates.Compare(state, Now, [first]).Conflict);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ObservationsGiveScopedLeadsAndNeverEstablishAvailability(bool retail)
    {
        var state = State(retail);
        state.Sections["legacy"] = new("partial", Now, new() { ["challenges"] = new JsonArray(
            new JsonObject { ["id"] = 65, ["completed"] = true, ["earnedByMe"] = false },
            new JsonObject { ["id"] = 66, ["earnedByMe"] = true }) });
        state.Sections["worldQuests"] = new("partial", Now, new() { ["offers"] = new JsonArray(
            new JsonObject { ["questID"] = 23, ["expiresAt"] = Now + 12 },
            new JsonObject { ["questID"] = 24, ["expiresAt"] = Now }) });
        state.Sections["renown"] = new("stale", Now - 30, new() { ["factions"] = new JsonArray(new JsonObject { ["factionID"] = 1 }) });
        state.Sections["mythicPlus"] = new("partial", Now, new() { ["clientKey"] = "Other",
            ["keystone"] = new JsonObject { ["challengeMapID"] = 22, ["level"] = 3 } });
        var result = Assert.Single(GameplayCandidates.Capture(state, Now));
        Assert.Equal(CandidateAccess.Conditional, result.Access);
        Assert.Equal(retail ? "CompleteWorldQuest" : "CompleteLegacyChallenge", result.ActivityId);
        Assert.Equal(retail ? "quest:23/Offer" : "challenge:65", result.Target);
        if (retail) Assert.Empty(GameplayCandidates.Capture(state, Now + 12));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void EditionAndPlannedContentCannotLeakThroughAnOpportunity(bool retail)
    {
        var state = State(retail);
        var home = Work(state, "home", "Lifestyle") with { ElementId = "Housing" };
        var camp = Work(state, "camp", "Lifestyle") with { ElementId = "Camping" };
        var future = Work(state, "future", "Challenges") with { ElementId = "Hardcore" };
        var result = Assert.Single(GameplayCandidates.Capture(state, Now, [home, camp, future]));
        Assert.Equal(retail ? "Housing" : "Camping", result.ElementId);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void MissingUnlocksAreUnknownAndOnlyObservedFlightLeadsSurvive(bool retail)
    {
        var state = State(retail);
        JsonObject Node(int id, bool? undiscovered) => new()
        {
            ["id"] = $"flight:{id}", ["undiscovered"] = undiscovered, ["mapId"] = 1,
            ["name"] = "Endpoint", ["observedAt"] = Now, ["evidence"] = "Map"
        };
        state.Sections["travel"] = new("partial", Now, new()
        {
            ["flights"] = new JsonArray(Node(1, null), Node(2, false), Node(3, true), Node(3, true))
        });
        var flight = Assert.Single(GameplayCandidates.Capture(state, Now));
        Assert.Equal("flight:3", flight.Target);
        Assert.Equal(CandidateAccess.Conditional, flight.Access);
        Assert.Equal("UnlockFlightPath", flight.ActivityId);
        state.Sections["travel"] = state.Sections["travel"] with { Status = "stale" };
        Assert.Empty(GameplayCandidates.Capture(state, Now));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ReviewSeparatesScheduledActivitiesFromUnknownReadinessAndRepeatingCycles(bool retail)
    {
        var state = State(retail);
        var plan = new ActivityPlan { Kind = "Dungeon", Difficulty = 2, StartsAt = Now + 300 };
        var objective = new PlayerObjective("goal-1", state.CharacterId, new("Group activity") { Activity = plan },
            new("Player", "intent", "Play cooperatively", Now), ObjectiveStatus.Active, Now, Now)
            { CriteriaClientKey = SqliteKnowledgeStore.ClientKey(state)! };
        state = state with { Objectives = new() { Items = [objective] } };
        var future = Assert.Single(GameplayCandidates.Capture(state, Now));
        Assert.Equal(CandidateAccess.Blocked, future.Access);
        Assert.Equal("Scheduled later", future.Reason);
        var later = Assert.Single(GameplayCandidates.Capture(state, Now + 300));
        Assert.Equal(CandidateAccess.Conditional, later.Access);
        Assert.Contains("Access", later.Reason);
        state.Objectives.Items[0] = objective with { Cycles = [new(Now, "Manual", objective.Definition, [], null)] };
        Assert.NotEqual(later.Id, Assert.Single(GameplayCandidates.Capture(state, Now + 300)).Id);
        state.Objectives.Items[0] = objective with { CharacterId = "other" };
        Assert.Empty(GameplayCandidates.Capture(state, Now));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void QualitativeMilestonesCompeteWithMeasurableRewardsWithoutAutoCompletingEither(bool retail)
    {
        var state = State(retail);
        var mastery = Work(state, "practice", "Mastery") with { ElementId = "Mastery", ActivityId = "PracticeRole" };
        var item = Work(state, "item", "Collections") with
        {
            Contributions = [new("collect", 500)], OutcomeCriteria = [new("criteria", "Equipment", "1", 1, "Item")]
        };
        var comparison = GameplayCandidates.Capture(state, Now, [item, mastery]);
        Assert.Equal("practice", comparison[0].OpportunityId);
        Assert.True(comparison[0].WeightedBenefit > comparison[1].WeightedBenefit);
        Assert.Empty(state.Strategy.Outcomes);
        Assert.Empty(state.Objectives.Items);
        Assert.Empty(state.Strategy.Recommendations);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RepeatedTypedTargetsShareEvidenceAndNeverInventARewardSource(bool retail)
    {
        var state = State(retail);
        var target = new ObjectiveCriterion("shared", "Target", "Mount") { Target = "73" };
        var objective = new PlayerObjective("objective:personal", state.CharacterId, new("A mount") { Criteria = [target] },
            new("Player", "intent", "Collect a mount", Now), ObjectiveStatus.Active, Now, Now)
            { CriteriaClientKey = SqliteKnowledgeStore.ClientKey(state)! };
        state = state with { Objectives = new() { Items = [objective, objective with { Id = "objective:collection" }] } };
        Assert.True(ProgressionEvidence.Valid(target));
        var lead = Assert.Single(GameplayCandidates.Capture(state, Now));
        Assert.Equal("AcquireMount", lead.ActivityId);
        Assert.Equal(CandidateAccess.Conditional, lead.Access);
        Assert.Equal(2, lead.Evidence.Count);
        Assert.Empty(lead.Benefits);
        Assert.Null(lead.Interest);
        Assert.Null(lead.OpportunityId);
        Assert.Empty(state.Strategy.Outcomes);
    }

    [Fact]
    public void ProjectionIsBoundedAndRedactsCoordinatesAndRawText()
    {
        var state = State();
        var active = new JsonArray();
        for (var i = 1; i <= 100; i++)
            active.Add(new JsonObject { ["id"] = i, ["complete"] = false, ["title"] = "private", ["x"] = 0.123456 });
        state.Sections["quests"] = new("available", Now, new() { ["active"] = active });
        var view = JsonSerializer.SerializeToNode(GameplayCandidates.Context(state, Now), Protocol.Json)!;
        var count = view["entries"]!.AsArray().Count;
        Assert.InRange(count, 1, 12);
        Assert.Equal(100 - count, view["omitted"]!.GetValue<int>());
        Assert.DoesNotContain("private", view.ToJsonString());
        Assert.DoesNotContain("0.123456", view.ToJsonString());
        Assert.True(JsonSerializer.SerializeToUtf8Bytes(view).Length < 5000);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PilotKeepsOnePricedStepAndASeparateAlternativeThroughMapReviewAndRestart(bool retail)
    {
        var state = State(retail);
        const string description = "Dungeons are my favourite. I usually avoid raids.";
        var interests = GameplayInterests.Parse(JsonNode.Parse("""
            [{"target":"G04/Dungeons","weight":3,"sourceQuote":"Dungeons are my favourite","condition":""},
             {"target":"G04/Raids","weight":-1,"sourceQuote":"I usually avoid raids","condition":""}]
            """)!.AsArray(), description);
        var profile = GameplayInterests.Merge(state.Preferences.GoalPreferences, interests, description);
        var before = JsonSerializer.SerializeToUtf8Bytes(state.Preferences.GoalPreferences, Protocol.Json).Length;
        var after = JsonSerializer.SerializeToUtf8Bytes(profile, Protocol.Json).Length;
        state = state with { Preferences = state.Preferences with { GoalPreferences = profile } };
        var pin = new MapPoi("target", retail ? 84 : 1453, "Contact", "Custom", .45, .52,
            "Fixture", "https://example.com/fixture", NextStep: true);
        var action = new ItineraryAction("handoff", 1, "Turn in the dungeon quest.", [new(42, "TurnIn")],
            false, [pin.Id], [], "", []);
        var first = Work(state, "first", "Dungeons") with
        {
            ElementId = "Dungeons", ActivityId = "CompleteDungeon", AdviceStep = 1,
            DestinationKeys = [pin.Id], SuccessCriteria = action.Requirements,
            Contributions = [new("role", 500), new("collect", 300)]
        };
        var second = Work(state, "second", "Dungeons") with
            { ElementId = "Dungeons", ActivityId = "CompleteDungeon", Contributions = [new("role", 200)] };
        var subjects = GameplayCandidates.Capture(state, Now, [first, second]);
        Assert.Equal(2, subjects.Count);
        Assert.All(subjects, c => Assert.Equal(3, c.Interest));
        var menu = AdventureChoice.Read(JsonNode.Parse("""
            [{"label":"First outing","icon":"Book","workId":"first","domain":"Dungeons","goalIds":["role","collect"],"benefits":[500,300]},
             {"label":"Second outing","icon":"Book","workId":"second","domain":"Dungeons","goalIds":["role"],"benefits":[200]}]
            """))!;
        var ranked = await AdventureChoice.RankAlternativesAsync(state, menu,
            new() { ["Dungeons"] = JsonSerializer.SerializeToNode(first.Contributions, Protocol.Json) });
        var itinerary = new ProgressionItinerary([action]);
        var advice = new AdviceSections(NextSteps: itinerary.Text, Itinerary: itinerary, SessionChoices: ranked);
        var answer = new Recommendation("Reviewed", [new("Fixture", pin.SourceUrl!)], "fixture", Advice: advice,
            MapPins: [pin], WebResearchPerformed: true) { StrategyResponse = new([first, second], [], [], [], [], []) };
        var accepted = StrategicOrchestrator.Commit(state, state with
        {
            Advice = advice, AssessedAt = Now, AdviceMapPins = [pin],
            Research = ResearchMapPins.AppliedResearch(state, state, answer, Now)
        }, state, answer, "fixture", Now, false, true);
        var step = Assert.Single(accepted.Strategy.Plan!.Steps);
        Assert.Equal(25L, step.CostCopper);
        Assert.Equal("first", Assert.Single(step.OpportunityIds));
        var snapshot = JsonSerializer.Serialize(accepted, Protocol.Json);
        Assert.Equal(pin.Id, Assert.Single(ResearchMapPins.ForLocalPlan(accepted, Now + 1)).Id);
        Assert.Empty(ResearchMapPins.ForLocalPlan(accepted with { Research = [] }, Now + 1));
        var alternative = SessionMenu.Options(accepted)[1];
        Assert.Equal("second", alternative.WorkId);
        Assert.EndsWith("/Second outing", alternative.Request(accepted));
        Assert.Null(Assert.Single(NextStepChecklist.Current(accepted, Now + 1)).CompletedAt);
        Assert.Empty(accepted.AutomaticAttempts);
        Assert.Equal(snapshot, JsonSerializer.Serialize(accepted, Protocol.Json));

        var context = CompactAdviceContext.Strategy(accepted, Now + 1);
        var size = JsonSerializer.SerializeToUtf8Bytes(context, Protocol.Json).Length;
        Assert.Equal(2, context["gameplayCandidates"]!["entries"]!.AsArray().Count);
        Assert.Equal(0, context["gameplayCandidates"]!["omitted"]!.GetValue<int>());
        Assert.True(context.Remove("gameplayCandidates"));
        var without = JsonSerializer.SerializeToUtf8Bytes(context, Protocol.Json).Length;
        Assert.InRange(size - without, 1, 5000);
        output.WriteLine($"Retail={retail} strategy bytes without leads={without}, with leads={size}, profile bytes before={before}, after={after}");

        var observed = NextStepChecklist.Refresh(accepted with
            { History = [new(state.SessionId, new(1, "quest_turned_in", "42", Now + 2), Now + 2)] }, Now + 3);
        var folder = Directory.CreateTempSubdirectory("gameplay-pilot-");
        try
        {
            await new SqliteCharacterStore(folder.FullName).SaveAsync(observed, default);
            var reopened = (await new SqliteCharacterStore(folder.FullName).LoadAsync(state.CharacterId, default))!;
            Assert.Equal("Observed", Assert.Single(reopened.NextStepChecks).CompletionSource);
            Assert.Equal(profile, reopened.Preferences.GoalPreferences);
            Assert.Equal("second", SessionMenu.Options(reopened)[1].WorkId);
            Assert.Equal(25L, Assert.Single(reopened.Strategy.Plan!.Steps).CostCopper);
            Assert.Empty(reopened.Strategy.Outcomes);
        }
        finally { folder.Delete(true); }
    }
}
