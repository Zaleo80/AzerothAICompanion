using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows.Forms;
using AzerothAICompanion.Bridge;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class PhaseOneStrategyTests
{
    private static GoalPreferenceProfile Profile(PreferenceAdaptation adaptation = PreferenceAdaptation.Manual) => new()
    {
        Goals = [new("lore", "Enjoy the story", 4000), new("role", "Prepare for my future role", 3500), new("craft", "Professions alongside progression", 2500)], Adaptation = adaptation,
        AdaptationOverride = true, CompanionOverride = true
    };
    private static CharacterState State() => ContextMerger.Apply(null, ContextTests.Update()) with
    {
        Preferences = new() { GoalPreferences = Profile() },
        Sections = new(ContextTests.Update().Sections)
        {
            ["character"] = new("available", 1000, new() { ["moneyCopper"] = 100000, ["level"] = 20 }),
            ["inventory"] = new("available", 1000, new() { ["freeSlots"] = 1, ["items"] = new JsonArray(new JsonObject { ["itemId"] = 77, ["stackCount"] = 20, ["bag"] = 0, ["slot"] = 1 }) })
        }
    };
    private static StrategyProvenance Source(CharacterState state, string origin = "Model", string id = "source") => new(origin, id,
        SqliteKnowledgeStore.ClientKey(state)!, 1000, 100000, new('A', 64));
    private static StrategicOpportunity Opportunity(CharacterState state, string id, string goal = "lore", string domain = "Quests", long? cost = null) => new(id, domain,
        "A generic supported opportunity", [], [], [], [new(goal, 10000)], [], "A useful expected result", 120, cost, 1, 1, [], [], [], Source(state));
    private static RecommendationRecord Recommendation(CharacterState state, string id = "rec:test", int severity = 1) => new(id, "plan:test", "step:test", "Quests",
        "A concrete action", "It advances the selected goals.", [], 10, severity, .9, [], "Expected result", 1000, 100000,
        RecommendationStatus.Queued, 1000, "Validated", RecommendationLifecycle.Baseline(state, 1000), [], []);
    private static HistoricalEvent Event(long sequence, int quest, string kind, long time = 1010) => new("session-1", new(sequence, kind, quest.ToString(), time));

    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(2)] [InlineData(3)] [InlineData(4)]
    public void RandomWeightChangesPreserveExactBudgetAndLocks(int seed)
    {
        var random = new Random(seed); var profile = Profile();
        for (var index = 0; index < 1000; index++)
        {
            var chosen = profile.Goals[random.Next(profile.Goals.Count)];
            if (index % 13 == 0) profile = profile with { Goals = profile.Goals.Select(goal => goal.Id == chosen.Id ? goal with { Locked = !goal.Locked } : goal).ToList() };
            chosen = profile.Goals.Single(goal => goal.Id == chosen.Id);
            var locked = profile.Goals.Where(goal => goal.Locked).ToDictionary(goal => goal.Id, goal => goal.Weight);
            if (!chosen.Locked) profile = profile with { Goals = GoalPreferences.SetWeight(profile.Goals, chosen.Id, random.Next(-10000, 20000)) };
            GoalPreferences.Validate(profile); Assert.Equal(10000, profile.Goals.Sum(goal => goal.Weight));
            Assert.All(profile.Goals, goal => Assert.InRange(goal.Weight, 0, 10000)); Assert.All(locked, pair => Assert.Equal(pair.Value, profile.Goals.Single(goal => goal.Id == pair.Key).Weight));
        }
    }
    [Fact]
    public void ZeroBasesSingleGoalAllLocksAndRoundingHaveDeterministicResults()
    {
        var normalized = GoalPreferences.Normalize([new("c", "C", 0), new("a", "A", 0), new("b", "B", 0)]);
        Assert.Equal(3334, normalized.Single(goal => goal.Id == "a").Weight); Assert.Equal(10000, normalized.Sum(goal => goal.Weight));
        Assert.Equal(10000, Assert.Single(GoalPreferences.SetWeight([new("one", "Only", 10000)], "one", 0)).Weight);
        var locked = Profile() with { Goals = Profile().Goals.Select(goal => goal with { Locked = true }).ToList() };
        Assert.Equal(locked.Goals, GoalPreferences.Normalize(locked.Goals)); Assert.Throws<ProtocolException>(() => GoalPreferences.SetWeight(locked.Goals, "lore", 0));
        Assert.Throws<ProtocolException>(() => GoalPreferences.Normalize([new("a", "A", 9000, true), new("b", "B", 9000, true)]));
    }
    [Fact]
    public void AddRejectAndZeroWeightAreDifferentAndDoNotRelaxLocks()
    {
        var profile = Profile(); profile = GoalPreferences.Apply(profile, new("Add", "explore", 1500, "Explore"), "session-1", 1000);
        Assert.Equal(1500, profile.Goals.Single(goal => goal.Id == "explore").Weight);
        profile = GoalPreferences.Apply(profile, new("Weight", "explore", 0), "session-1", 1001); Assert.False(profile.Goals.Single(goal => goal.Id == "explore").Rejected);
        profile = GoalPreferences.Apply(profile, new("Reject", "explore"), "session-1", 1002); Assert.True(profile.Goals.Single(goal => goal.Id == "explore").Rejected);
        Assert.Equal(10000, profile.Goals.Sum(goal => goal.Weight)); Assert.Equal(3, profile.Version);
    }
    [Fact]
    public void ProfileKeepsCurrentSettingsAndRejectsHistoricalRestore()
    {
        var profile = GoalPreferences.Apply(Profile(), new("Weight", "lore", 5000), "s", 1000);
        profile = GoalPreferences.Apply(profile, new("Companion", Companion: CompanionMode.Proactive), "s", 1001);
        Assert.Throws<ProtocolException>(() => GoalPreferences.Apply(profile, new("Undo"), "s", 1002));
        Assert.Equal(CompanionMode.Proactive, profile.Companion);
        Assert.DoesNotContain("history", JsonSerializer.Serialize(profile, Protocol.Json));
        profile = GoalPreferences.Apply(profile, new("Weight", "lore", 6000), "s", 1002);
        profile = GoalPreferences.Apply(profile, new("Lock", "lore", Flag: true), "s", 1003);
        Assert.Throws<ProtocolException>(() => GoalPreferences.Apply(profile, new("Restore", Weight: 1), "s", 1004));
        Assert.Equal(profile, JsonSerializer.Deserialize<GoalPreferenceProfile>(JsonSerializer.Serialize(profile, Protocol.Json), Protocol.Json));
    }
    [Fact]
    public void ParentAndChildCannotBothConsumeTheImportanceBudget()
    {
        Assert.Throws<ProtocolException>(() => GoalPreferences.Normalize([new("parent", "Parent", 5000), new("child", "Child", 5000, ParentId: "parent")]));
        Assert.Throws<ProtocolException>(() => GoalPreferences.Normalize([new("a", "A", 0, true, true, ParentId: "b"), new("b", "B", 0, true, true, ParentId: "a")]));
    }
    [Theory]
    [InlineData(PreferenceAdaptation.Manual, 4000, 0)]
    [InlineData(PreferenceAdaptation.Suggest, 4000, 1)]
    [InlineData(PreferenceAdaptation.AutomaticUnlocked, 4100, 0)]
    public void SustainedEvidenceObeysEachSelectedAdaptationMode(PreferenceAdaptation mode, int expected, int proposals)
    {
        var profile = Profile(mode); var evidence = Evidence(); var proposal = Proposal(profile);
        var result = GoalPreferences.Propose(profile, proposal, evidence, 2000);
        Assert.Equal(expected, result.Goals[0].Weight); Assert.Equal(proposals, result.Proposals.Count);
        if (mode == PreferenceAdaptation.AutomaticUnlocked) Assert.Equal(profile.Version + 1, result.Version);
    }
    private static List<BehavioralEvidence> Evidence() => Enumerable.Range(1, 3).Select(index => new BehavioralEvidence("e" + index,
        "ExplicitFeedback", "Player's feedback on the shown action", "An available discretionary opportunity; not an unlock or prerequisite.", "source" + index, 1000 + index,
        index == 1 ? "prior-session" : "session-1", true, false)).ToList();
    private static PreferenceProposal Proposal(GoalPreferenceProfile profile) => new("pref:one", profile.Version,
        new() { ["lore"] = 4100, ["role"] = 3450, ["craft"] = 2450 }, "Repeated contextual feedback suggests a small shift; availability alone is not taste.", ["e1", "e2", "e3"], .9, 2000);
    [Theory]
    [InlineData("Prerequisite")] [InlineData("Unavailable")] [InlineData("OneSession")] [InlineData("SessionOnly")] [InlineData("LargeChange")]
    public void ProgressionAvailabilityAndInsufficientEvidenceCannotAutomaticallyRewritePreferences(string scenario)
    {
        var profile = Profile(PreferenceAdaptation.AutomaticUnlocked); var evidence = Evidence(); var proposal = Proposal(profile);
        evidence = scenario switch { "Prerequisite" => evidence.Select(value => value with { PrerequisiteDriven = true }).ToList(),
            "Unavailable" => evidence.Select(value => value with { OpportunityAvailable = false }).ToList(),
            "OneSession" => evidence.Select(value => value with { SessionId = "one" }).ToList(),
            "SessionOnly" => evidence.Select(value => value with { Kind = "SessionSummary" }).ToList(), _ => evidence };
        if (scenario == "LargeChange") proposal = proposal with { Weights = new() { ["lore"] = 6000, ["role"] = 2500, ["craft"] = 1500 } };
        var result = GoalPreferences.Propose(profile, proposal, evidence, 2000); Assert.Equal(profile.Goals, result.Goals); Assert.Single(result.Proposals);
    }
    [Fact]
    public void InvalidEvidenceStaleProfilesAndLockedAdjustmentsAreRejectedAsAWhole()
    {
        var profile = Profile(PreferenceAdaptation.AutomaticUnlocked); var proposal = Proposal(profile);
        Assert.Throws<ProtocolException>(() => GoalPreferences.Propose(profile, proposal with { ProfileVersion = 2 }, Evidence(), 2000));
        Assert.Throws<ProtocolException>(() => GoalPreferences.Propose(profile, proposal with { EvidenceIds = ["invented"] }, Evidence(), 2000));
        profile = profile with { Goals = profile.Goals.Select(goal => goal.Id == "lore" ? goal with { Locked = true } : goal).ToList() };
        Assert.Throws<ProtocolException>(() => GoalPreferences.Propose(profile, proposal, Evidence(), 2000));
    }
    [Fact]
    public void SessionFocusAndMuteExpireWithoutChangingPersistentBalance()
    {
        var state = State(); var profile = GoalPreferences.Apply(Profile(), new("Focus", "craft", Until: 1100), state.SessionId, 1000);
        Assert.True(GoalPreferences.FocusActive(profile, state, 1001)); Assert.False(GoalPreferences.FocusActive(profile, state, 1100));
        Assert.False(GoalPreferences.FocusActive(profile, state with { SessionId = "other" }, 1001)); Assert.Equal(Profile().Goals, profile.Goals);
        profile = GoalPreferences.Apply(profile, new("Mute", Until: 1100), state.SessionId, 1000); Assert.True(GoalPreferences.Muted(profile, state, 1001));
        Assert.False(GoalPreferences.Muted(profile, state with { History = [Event(1, 0, "session_ended", 1001)] }, 1002));
    }
    [Fact]
    public void SharedProfileCharacterOverrideAndSessionFocusHaveExplicitPrecedence()
    {
        var shared = new PlayerStrategyProfile("player:test", 1, "Player", Profile() with { Scope = "player", Companion = CompanionMode.Minimal });
        var state = State() with { SharedStrategy = shared, Preferences = new() };
        Assert.Equal(shared.Preferences.Goals, GoalPreferences.Effective(state).Goals); Assert.Equal(CompanionMode.Minimal, GoalPreferences.Effective(state).Companion);
        state = state with { Preferences = new() { GoalPreferences = Profile() with { Companion = CompanionMode.Detailed } } };
        Assert.Equal(CompanionMode.Detailed, GoalPreferences.Effective(state).Companion); Assert.Equal(CompanionMode.Minimal, shared.Preferences.Companion);
        state = state with { Preferences = state.Preferences with { GoalPreferences = Profile() with { Goals = Profile().Goals.Select(goal => goal with { Rejected = true, Weight = 0 }).ToList() } } };
        Assert.All(GoalPreferences.Effective(state).Goals, goal => Assert.True(goal.Rejected));
        state = state with { Preferences = state.Preferences with { GoalPreferences = new() { StructuredSelectionConfirmed = true } } };
        Assert.Empty(GoalPreferences.Effective(state).Goals);
        state = StrategicOrchestrator.Apply(state, new("UseSharedBalance"), 1000); Assert.Equal(shared.Preferences.Goals, GoalPreferences.Effective(state).Goals);
    }
    [Fact]
    public void ReservationsProtectOnlyAcceptedCarriedResourcesAndNeverInventUnknownFunds()
    {
        var state = State(); state = StrategicResources.Apply(state, new("Reserve", "reserve:mount", "Mount savings", Kind: "Gold", Amount: 80000), 1000);
        state = StrategicResources.Apply(state, new("Reserve", "reserve:ore", "Retain material", Kind: "Item", ItemId: 77, Amount: 12), 1000);
        var availability = StrategicResources.Capture(state, 1000); Assert.Equal(20000, availability.SpendableCopper); Assert.Equal(8, availability.AvailableItems[77]);
        Assert.NotNull(StrategicResources.CheckCost(availability, 20001, new Dictionary<int, long>())); Assert.NotNull(StrategicResources.CheckCost(availability, 0, new Dictionary<int, long> { [77] = 9 }));
        Assert.Null(StrategicResources.CheckCost(availability, 20000, new Dictionary<int, long> { [77] = 8 }));
        state = state with { Sections = [] }; Assert.Null(StrategicResources.Capture(state, 1001).SpendableCopper);
        Assert.NotNull(StrategicResources.CheckCost(StrategicResources.Capture(state, 1001), 1, new Dictionary<int, long>()));
    }
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SelectedInputsOnlyIncludeUnreservedCarriedItems(bool retail)
    {
        var state = RetailTests.State(retail);
        state.Sections["inventory"] = State().Sections["inventory"];
        JsonNode Items()
        {
            var schema = AdviceFormat.Schema(false);
            AdviceFormat.ConstrainAssessment(schema, state, StrategicPlanning.Capture(state, 1000));
            return schema["$defs"]!["selected"]!["properties"]!["requiredItems"]!;
        }
        var allowed = Items();
        Assert.Equal("[77]", allowed["items"]!["properties"]!["itemId"]!["enum"]!.ToJsonString());
        Assert.Contains("Future", allowed["description"]!.ToString());
        state = StrategicResources.Apply(state, new("Reserve", "reserve:item", "Retain material", Kind: "Item", ItemId: 77, Amount: 20), 1000);
        Assert.Equal(0, Items()["maxItems"]!.GetValue<int>());
        state.Sections.Remove("inventory");
        state.Sections.Remove("bags");
        Assert.Equal(0, Items()["maxItems"]!.GetValue<int>());
    }

    [Fact]
    public void UnknownQuotesAreEligibleAndKnownCostsStillRespectTheSharedBudget()
    {
        var state = State();
        var resources = StrategicResources.Capture(state, 1000) with { SpendableCopper = 100 };
        var unknown = Opportunity(state, "unknown-fare") with { AdviceStep = 1, CostCopper = null, RequiredItems = [] };
        var known = Opportunity(state, "known-fare") with { AdviceStep = 2, CostCopper = 100, RequiredItems = [] };
        Assert.Null(StrategicResources.PlanConflict(resources with { SpendableCopper = null }, [unknown]));
        Assert.Null(StrategicResources.PlanConflict(resources, [unknown, known]));
        Assert.Contains("Step 2", StrategicResources.PlanConflict(resources, [unknown, known with { CostCopper = 101 }]));
    }

    [Fact]
    public void CorrectionCanDeferAnUnownedRewardButCannotSpendItOrDoubleCountMaterials()
    {
        var state = State();
        var material = Opportunity(state, "craft") with { AdviceStep = 1, RequiredItems = new() { [77] = 20 } };
        var handIn = Opportunity(state, "turn-in") with { AdviceStep = 2 };
        var future = Opportunity(state, "follow-up") with { AdviceStep = 3, Dependencies = [handIn.Id], RequiredItems = new() { [88] = 1 } };
        var resources = StrategicResources.Capture(state, 1000);
        var conflict = StrategicResources.PlanConflict(resources, [material, handIn, future]);
        Assert.Contains("Step 3", conflict);
        Assert.Contains("88", conflict);
        Assert.NotNull(StrategicResources.PlanConflict(resources, [material, handIn, future with { RequiredItems = new() { [77] = 1 } }]));
        Assert.Null(StrategicResources.PlanConflict(resources, [material, handIn, future with { AdviceStep = 0 }]));
        Assert.Null(StrategicResources.PlanConflict(resources, [material, handIn]));
        Assert.Throws<ProtocolException>(() => StrategicResources.PlanConflict(resources, [material with { RequiredItems = new() { [77] = -1 } }]));
        var step = new ItineraryAction("report", 1, "Report.", [], true, [], [], "", [], false);
        var blocked = new Recommendation("Blocked", [], "first", Advice: new(Itinerary: new([step, step with { Number = 2 }])))
            { SelectionConflict = true, ReviewGaps = [conflict!] };
        var usable = new Recommendation("Report.", [], "second", Advice: new(Itinerary: new([step])));
        Assert.Same(usable, AdviceCoverage.Prefer(state, blocked, usable));
        Assert.Same(usable, AdviceCoverage.Prefer(state, usable, blocked));
        Assert.Same(blocked, AdviceCoverage.Prefer(state, blocked, usable with { UnresolvedBindings = true }));
    }

    [Fact]
    public void PhaseChangeFiltersInactiveOpportunitiesEvenWithSessionFocus()
    {
        var profile = Profile();
        profile.Goals[0] = profile.Goals[0] with { Timing = "Levelling", Locked = true };
        profile.Goals[1] = profile.Goals[1] with { Timing = "EndGame" };
        var state = State() with { Preferences = new() { GoalPreferences = profile with { Focus = new("lore","session-1",1000,1200) } } };
        state.Sections["character"].Data!["maximumLevel"] = 60;
        var options = new[] { Opportunity(state,"story","lore"), Opportunity(state,"future","role") };
        var ranking = StrategicOpportunities.Rank(state,options,1001);
        Assert.Equal("story",Assert.Single(ranking, x => x.Eligible).OpportunityId);
        state.Sections["character"].Data!["level"] = 60;
        ranking = StrategicOpportunities.Rank(state,options,1002);
        Assert.Equal("future",Assert.Single(ranking, x => x.Eligible).OpportunityId);
        Assert.Null(GameplayProgression.Planning(state).Focus);
        Assert.NotNull(state.Preferences.GoalPreferences.Focus);
    }

    [Fact]
    public void IdenticalStateWithDifferentProfilesRanksDifferentValidActionsAndHardConstraintsFilterFirst()
    {
        var state = State(); var options = new[] { Opportunity(state, "story", "lore"), Opportunity(state, "craft", "craft", "Professions") };
        Assert.Equal("story", StrategicOpportunities.Rank(state, options, 1001)[0].OpportunityId);
        state = state with { Preferences = state.Preferences with { GoalPreferences = Profile() with { Goals = GoalPreferences.SetWeight(Profile().Goals, "craft", 8000) } } };
        Assert.Equal("craft", StrategicOpportunities.Rank(state, options, 1001)[0].OpportunityId);
        state = state with { Preferences = state.Preferences with { GoalPreferences = state.Preferences.GoalPreferences with { HardConstraints = ["No PvP"] } } };
        var forbidden = options[1] with { ConstraintTags = ["No PvP"] }; Assert.False(StrategicOpportunities.Rank(state, [forbidden], 1001).Single().Eligible);
    }
    [Fact]
    public void PrerequisitesAreOrderedAndSharedCostsAndConflictsPreventOvercommitment()
    {
        var state = State(); var first = Opportunity(state, "first", cost: 60000); var next = Opportunity(state, "next", cost: 60000) with { Dependencies = ["first"] };
        Assert.Equal("first", Assert.Single(StrategicOpportunities.Select(state, [first, next], 1001)).Id);
        var free = next with { CostCopper = 0 }; Assert.Equal(new[] { "first", "next" }, StrategicOpportunities.Select(state, [first, free], 1001).Select(value => value.Id));
        Assert.Throws<ProtocolException>(() => StrategicOpportunities.Rank(state, [first with { Dependencies = ["next"] }, next], 1001));
    }
    [Theory]
    [InlineData(CompanionMode.OnDemand, "Suppress")] [InlineData(CompanionMode.Minimal, "Suppress")]
    [InlineData(CompanionMode.Balanced, "Present")] [InlineData(CompanionMode.Proactive, "Present")] [InlineData(CompanionMode.Detailed, "Present")]
    public void AllFiveCompanionModesChangePresentationWithoutChangingGoals(CompanionMode mode, string expected)
    {
        var state = State(); state = state with { Preferences = state.Preferences with { GoalPreferences = Profile() with { Companion = mode } },
            Telemetry = new("available", 1000, new() { ["combat"] = false }) };
        var record = Recommendation(state); Assert.Equal(expected, StrategicIntervention.Decide(state, record, 1001).Decision);
        Assert.Equal("Present", StrategicIntervention.Decide(state, record, 1001, true).Decision); Assert.Equal(Profile().Goals, state.Preferences.GoalPreferences.Goals);
    }
    [Fact]
    public void CombatDungeonUnknownAndDirectRequestsHaveConservativeInterventionRules()
    {
        var state = State(); var record = Recommendation(state);
        Assert.Equal("Defer", StrategicIntervention.Decide(state, record, 1001).Decision);
        state = state with { Telemetry = new("available", 1000, new() { ["combat"] = true }) };
        Assert.Equal("Combat", StrategicIntervention.Classify(state, 1001).Kind); Assert.Equal("Defer", StrategicIntervention.Decide(state, record, 1001).Decision);
        Assert.Equal("Present", StrategicIntervention.Decide(state, record, 1001, true).Decision);
        state = state with { Telemetry = null, Sections = new(state.Sections) { ["instance"] = new("available", 1000, new() { ["inInstance"] = true }) } };
        Assert.Equal("Dungeon", StrategicIntervention.Classify(state, 1001).Kind); Assert.Equal("Defer", StrategicIntervention.Decide(state, record, 1001).Decision);
    }
    [Fact]
    public void PresentationBatchesShareOneCooldownAndRepeatedDeferralsDoNotSpamDiagnostics()
    {
        var state = State(); state = state with { Telemetry = new("available", 1000, new() { ["combat"] = false }),
            Strategy = new() { Recommendations = [Recommendation(state, "rec:a"), Recommendation(state, "rec:b")] } };
        state = StrategicIntervention.Present(state, 1001, false); Assert.All(state.Strategy.Recommendations, value => Assert.Equal(RecommendationStatus.Presented, value.Status));
        state = state with { Strategy = state.Strategy with { Recommendations = [.. state.Strategy.Recommendations, Recommendation(state, "rec:c")] } };
        state = StrategicIntervention.Present(state, 1002, false); var count = state.Strategy.Interventions.Count;
        state = StrategicIntervention.Present(state, 1003, false); Assert.Equal(count, state.Strategy.Interventions.Count);
    }
    [Fact]
    public void QuestOutcomesAccumulateAcrossImportsAreIdempotentAndDoNotClaimCausality()
    {
        var state = State(); var record = Recommendation(state) with { SuccessCriteria = [new(10, "Pickup"), new(10, "TurnIn")] };
        state = state with { Strategy = new() { Recommendations = [record] } };
        state = StrategicOutcomes.Observe(state, [Event(1, 10, "quest_accepted")], 1010); Assert.Equal("Partial", Assert.Single(state.Strategy.Outcomes).Result);
        state = StrategicOutcomes.Observe(state, [Event(1, 10, "quest_accepted")], 1011); Assert.Single(state.Strategy.Outcomes);
        state = StrategicOutcomes.Observe(state, [Event(2, 10, "quest_turned_in", 1020)], 1020); Assert.Equal("Successful", state.Strategy.Outcomes.Last().Result);
        Assert.Equal("CausalityUnknown", state.Strategy.Outcomes.Last().Attribution); Assert.Equal(RecommendationStatus.Resolved, state.Strategy.Recommendations.Single().Status);
    }
    [Fact]
    public void MissingEventsOldEventsForeignSessionsAndSilenceNeverMeanFailure()
    {
        var state = State(); state = state with { Strategy = new() { Recommendations = [Recommendation(state) with { SuccessCriteria = [new(10, "TurnIn")] }] } };
        state = StrategicOutcomes.Observe(state, [Event(1, 10, "quest_turned_in", 900), Event(2, 10, "quest_turned_in") with { SessionId = "other" }], 1020);
        Assert.Empty(state.Strategy.Outcomes); state = StrategicOutcomes.Observe(state, [], 1030); Assert.Empty(state.Strategy.Outcomes);
    }
    [Fact]
    public void BagOutcomeCanSucceedWhileReservedMaterialsWereLostWithoutInventingTheCause()
    {
        var state = State(); state = StrategicResources.Apply(state, new("Reserve", "reserve:ore", "Crafting material", ItemId: 77, Amount: 12, Kind: "Item"), 1000);
        var rec = Recommendation(state) with { OutcomeCriteria = [new("space", "Bags", "free", 5, "Free five bag slots")] };
        state = state with { Strategy = state.Strategy with { Recommendations = [rec] }, Sections = new(state.Sections) { ["inventory"] = new("available", 1010, new() { ["freeSlots"] = 6, ["items"] = new JsonArray() }) } };
        state = StrategicOutcomes.Observe(state, [], 1010); var outcome = Assert.Single(state.Strategy.Outcomes);
        Assert.Equal("Successful", outcome.Result); Assert.Contains("cause is unknown", Assert.Single(outcome.UnintendedConsequences));
    }
    [Fact]
    public void ExplicitDismissalIsNotFollowedAndManualCompletionNeverBecomesAGameObservation()
    {
        var state = State(); var rec = Recommendation(state) with { Status = RecommendationStatus.Presented, PresentedAt = 1001 };
        state = state with { Strategy = new() { Recommendations = [rec] } };
        var dismissed = RecommendationLifecycle.Apply(state, new("Dismiss", rec.Id, "Not today"), 1010);
        Assert.Equal("NotFollowed", Assert.Single(dismissed.Strategy.Outcomes).Result); Assert.Equal("PlayerConfirmed", dismissed.Strategy.Outcomes[0].Attribution);
        var done = RecommendationLifecycle.Apply(state, new("Resolve", rec.Id, "I did it"), 1010);
        Assert.Equal("PlayerConfirmed", Assert.Single(done.Strategy.Outcomes).Attribution); Assert.Empty(done.History);
        var failed = RecommendationLifecycle.Apply(state, new("ReportFailure", rec.Id, "I attempted it and failed"), 1010);
        Assert.Equal("Unsuccessful", Assert.Single(failed.Strategy.Outcomes).Result); Assert.Equal("PlayerConfirmed", failed.Strategy.Outcomes[0].Attribution);
        Assert.Empty(failed.History); Assert.Equal(state.Objectives, failed.Objectives); Assert.Equal(state.NextStepChecks, failed.NextStepChecks);
    }
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void NewSourcePlaceholdersGetHostLifetimesWithRequiredSearchEvidence(bool retail)
    {
        var state = RetailTests.State(retail) with { Preferences = State().Preferences };
        var source = Source(state, "Model") with { ContentHash = new string('0', 64), ExpiresAt = 1000 };
        var alternative = Opportunity(state, "later-option") with { AdviceStep = 0, Source = source };
        var response = new StrategicResponse([alternative], [], [], [], [], []);

        var bound = StrategicValidation.BindSources(state, response, [], false, "request", 1001);
        var proof = Assert.Single(bound.Opportunities).Source;
        Assert.Equal("Model", proof.Origin);
        Assert.Equal("request", proof.SourceId);
        Assert.Equal(1001, proof.ObservedAt);
        Assert.Equal(1001 + 86400, proof.ExpiresAt);
        Assert.False(proof.SearchObserved);
        Assert.Empty(proof.Citations!);

        var citation = new Citation("Reference", "https://example.com/current");
        var research = alternative with { Source = source with { Origin = "Research", Citations = [citation] } };
        var researched = response with { Opportunities = [research] };
        var proofFromSearch = Assert.Single(StrategicValidation.BindSources(state, researched, [citation], true,
            "request", 1001).Opportunities).Source;
        Assert.Equal("Research", proofFromSearch.Origin);
        Assert.Equal("request", proofFromSearch.SourceId);
        Assert.Equal(1001, proofFromSearch.ObservedAt);
        Assert.Equal(1001 + 7 * 86400, proofFromSearch.ExpiresAt);
        Assert.True(proofFromSearch.SearchObserved);
        Assert.Equal(citation, Assert.Single(proofFromSearch.Citations!));

        Assert.Throws<ProtocolException>(() => StrategicValidation.BindSources(state,
            researched, [citation], false, "request", 1001));
        Assert.Throws<ProtocolException>(() => StrategicValidation.BindSources(state,
            researched, [], true, "request", 1001));
        var storedProof = research with { Source = research.Source with { ContentHash = proofFromSearch.ContentHash } };
        Assert.Throws<ProtocolException>(() => StrategicValidation.BindSources(state,
            researched with { Opportunities = [storedProof] }, [citation], true, "request", 1001));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void UnverifiedAlternativesDoNotRemoveSelectedOrSourcedWork(bool retail)
    {
        var state = RetailTests.State(retail) with { Preferences = State().Preferences };
        var used = new Citation("Consulted", "https://example.com/consulted");
        var unknown = new Citation("Unverified", "https://example.com/unverified");
        var source = Source(state, "Research");
        var selected = Opportunity(state, "practice") with { AdviceStep = 1 };
        var unsupported = Opportunity(state, "hand-in") with
            { AdviceStep = 0, Source = source with { Citations = [unknown] } };
        var intermediate = Opportunity(state, "subsequent-work") with
            { AdviceStep = 0, Dependencies = [unsupported.Id] };
        var dependent = Opportunity(state, "later-outing") with
            { AdviceStep = 0, Dependencies = [intermediate.Id] };
        var researched = Opportunity(state, "independent-alternative") with
            { AdviceStep = 0, Source = source with { Citations = [used] } };
        var response = new StrategicResponse([dependent, selected, intermediate, unsupported, researched], [], [], [], [], []);

        var bound = StrategicValidation.BindSources(state, response, [used], true, "request", 1001,
            out _, omitUnverifiedAlternatives: true);
        Assert.Equal([selected.Id, researched.Id], bound.Opportunities.Select(candidate => candidate.Id));
        Assert.Equal(selected.Dependencies, bound.Opportunities[0].Dependencies);
        Assert.True(bound.Opportunities[1].Source.SearchObserved);

        var required = response with { Opportunities = [selected with { Dependencies = [dependent.Id] },
            dependent, intermediate, unsupported, researched] };
        var dependency = Assert.Throws<ProtocolException>(() => StrategicValidation.BindSources(state, required,
            [used], true, "request", 1001, out _, omitUnverifiedAlternatives: true));
        Assert.Equal(0, dependency.UnverifiedResearchStep);

        var duplicate = response with { Opportunities = [selected, unsupported with { Id = selected.Id }] };
        Assert.Contains("Duplicate strategic identifiers", Assert.Throws<ProtocolException>(() =>
            StrategicValidation.BindSources(state, duplicate, [used], true, "request", 1001,
                out _, omitUnverifiedAlternatives: true)).Message);
    }

    [Fact]
    public void ResearchFactsCannotLaunderChangedContentThroughCachedSources()
    {
        var state = State(); var citation = new Citation("Reference", "https://example.com/current");
        var opportunity = Opportunity(state, "source-test") with { Source = Source(state, "Research") with { Citations = [citation], SearchObserved = true } };
        var response = new StrategicResponse([opportunity], [], [], [], [], []);
        var bound = StrategicValidation.BindSources(state, response, [citation], true, "request", 1001);
        state = state with { Strategy = state.Strategy with { Opportunities = bound.Opportunities } };
        var cached = StrategicValidation.BindSources(state, bound, [], false, "later", 1010); Assert.Equal(1001, cached.Opportunities[0].Source.ObservedAt);
        Assert.Throws<ProtocolException>(() => StrategicValidation.BindSources(state, bound with { Opportunities = [bound.Opportunities[0] with { Description = "Different unsourced claim" }] }, [], false, "later", 1010));
    }
    [Fact]
    public async Task SharedAndCharacterWritesAreAtomicAndRejectStaleEditorsAcrossRestart()
    {
        var directory = Path.Combine(Path.GetTempPath(), "phase1-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(directory);
        try
        {
            var store = new SqliteCharacterStore(directory); var state = State(); await store.SaveAsync(state, default);
            var shared = await store.LoadPlayerStrategyAsync(default); var next = shared with { Version = shared.Version + 1, Preferences = Profile() with { Scope = "player" } };
            await store.SaveStrategicStateAsync(state, next, shared.Version, default);
            Assert.Equal(next, await store.LoadPlayerStrategyAsync(default)); Assert.Equal(state.Preferences, (await store.LoadAsync(state.CharacterId, default))!.Preferences);
            await Assert.ThrowsAsync<ProtocolException>(() => store.SaveStrategicStateAsync(state with { Version = 99 }, next, shared.Version, default));
            Assert.NotEqual(99, (await store.LoadAsync(state.CharacterId, default))!.Version);
        }
        finally { Directory.Delete(directory, true); }
    }

    [Fact]
    public void ReservedSecondaryRoleGearAndMaterialsCannotBeOfferedForDisposal()
    {
        var state = State(); state = StrategicResources.Apply(state, new("Reserve", "reserve:future-role", "Keep for a future healing role", Kind: "Gear", ItemId: 77, Amount: 1), 1000);
        var keep = new GearRetention(77, "KeepSecondaryRole", "Future healer", "", "Useful to the player's intended future role despite weaker current leveling suitability.", Source(state));
        var bound = StrategicValidation.BindSources(state, new([], [], [], [keep], [], []), [], false, "request", 1001);
        Assert.Equal("KeepSecondaryRole", Assert.Single(bound.Gear).Classification);
        Assert.Throws<ProtocolException>(() => StrategicValidation.BindSources(state, new([], [], [], [keep with { Classification = "SellDisenchant" }], [], []), [], false, "request", 1001));
        var consume = Opportunity(state, "consume", domain: "Inventory") with { RequiredItems = new() { [77] = 20 } };
        Assert.False(StrategicOpportunities.Rank(state, [consume], 1001).Single().Eligible);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void FirstGearActionMustDeclareAnEquipmentOutcomeNotAlreadyMet(bool retail)
    {
        var state = State();
        state.Sections["client"] = RetailTests.State(retail).Sections["client"];
        state.Sections["equipment"] = new("available", 1000, new()
        {
            ["slots"] = new JsonArray(new JsonObject { ["slot"] = 11, ["itemId"] = 77 })
        });
        var equip = Opportunity(state, "upgrade", domain: "Gear") with
        {
            AdviceStep = 1,
            OutcomeCriteria = [new("wear-upgrade", "Equipment", "77", 1, "Equip the upgrade.")]
        };
        OpportunityDecision[] ranking = [new(equip.Id, true, 1, "Fixture.")];
        string? Check(StrategicOpportunity member) =>
            StrategicOrchestrator.SelectionConflict(state, [member], ranking, 1001);

        Assert.Contains("already satisfies", Check(equip));
        Assert.Null(Check(equip with { AdviceStep = 2 }));
        Assert.Null(Check(equip with { OutcomeCriteria = [] }));
        Assert.Null(Check(equip with
        {
            OutcomeCriteria = [.. equip.OutcomeCriteria, new("wear-new-item", "Equipment", "78", 1, "Equip another item.")]
        }));
        state.Sections.Remove("equipment");
        Assert.Null(Check(equip));
    }

    [Fact]
    public void MandatoryObjectiveConstraintsCannotBeTradedForHigherWeightedScore()
    {
        var state = State(); state = PlayerObjectives.Apply(state, new("Create", "objective:mandatory", new("Protect essential training funds") { Mandatory = true }), 1000);
        state = PlayerObjectives.Apply(state, new("Accept", "objective:mandatory"), 1000);
        var expensive = Opportunity(state, "unnecessary-upgrade") with { AdviceStep = 3, ConstraintTags = ["objective:mandatory"] };
        var ranking = StrategicOpportunities.Rank(state, [expensive], 1001);
        Assert.False(ranking.Single().Eligible);
        var conflict = StrategicOrchestrator.SelectionConflict(state, [expensive], ranking, 1001);
        Assert.Contains("Step 3", conflict);
        Assert.Contains("mandatory objective", conflict);
        var compatible = expensive with { ConstraintTags = [] };
        Assert.Null(StrategicOrchestrator.SelectionConflict(state, [compatible],
            StrategicOpportunities.Rank(state, [compatible], 1001), 1001));
    }
}
