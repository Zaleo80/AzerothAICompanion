using System.Text.Json;
using System.Text.Json.Nodes;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class GameplayProgressionTests
{
    private static CharacterState State(int level = 59, int? cap = 60)
    {
        var state = ContextMerger.Apply(null, ContextTests.Update());
        state.Sections["character"] = new("available", 1001, new() { ["level"] = level, ["maximumLevel"] = cap });
        return state;
    }

    [Fact]
    public void RegionGuideReferencesOnlyAppearInLevellingAdviceContext()
    {
        var guidance = CompactAdviceContext.Strategy(State(), 1001)["gameplay"]!["guidance"]!.GetValue<string>();
        Assert.Contains("Alliance https://classicwowforever.com/leveling-guide/alliance/", guidance);
        Assert.Contains("Horde https://classicwowforever.com/leveling-guide/horde/", guidance);
        foreach (var state in new[] { State(60), State(59, null) })
            Assert.DoesNotContain("classicwowforever.com", CompactAdviceContext.Strategy(state, 1001).ToJsonString());
    }

    private static CharacterState Objective(CharacterState state, ObjectiveDefinition definition)
    {
        state = PlayerObjectives.Apply(state, new("Create", "objective:test", definition), 999);
        return PlayerObjectives.Apply(state, new("Accept", "objective:test"), 1000);
    }

    [Fact]
    public void NormalizationNeverChangesSavedLocksAndCapChangesReactivateWork()
    {
        var profile = new GoalPreferenceProfile { RelativeBalance = true, Goals =
        [
            new("cap","Reach maximum", 2500, true) { Timing = "ReachCap" },
            new("story","Story", 2500), new("craft","Crafting", 2500),
            new("after","Dungeons", 2500) { Timing = "EndGame" }
        ] };
        var state = PlayerObjectives.Reconcile(State() with { Preferences = new() { GoalPreferences = profile } }, 1001);
        var original = JsonSerializer.Serialize(profile, Protocol.Json);
        Assert.Equal("Levelling", GameplayProgression.Context(state).Mode);
        Assert.Equal(new[]{3334,3333,3333,0}, GameplayProgression.Balance(state).Select(r => r.PlanningWeight));
        Assert.DoesNotContain(StrategicPlanning.Capture(state,1001).Intentions, i => i.Id == "weighted:after");
        state.Sections["character"].Data!["level"] = 60;
        Assert.Equal("EndGame", GameplayProgression.Context(state).Mode);
        Assert.Equal("Completed", GameplayProgression.Balance(state)[0].State);
        Assert.DoesNotContain(StrategicPlanning.Capture(state,1001).Intentions, i => i.Id == "weighted:cap");
        Assert.Equal(10000, GameplayProgression.Planning(state).Goals.Sum(g => g.Weight));
        state.Sections["character"].Data!["maximumLevel"] = 70;
        Assert.Equal("Active", GameplayProgression.Balance(state)[0].State);
        Assert.Equal(original, JsonSerializer.Serialize(state.Preferences.GoalPreferences, Protocol.Json));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(0)]
    [InlineData(50)]
    public void NoCapInferenceFromMissingOrContradictoryData(int? cap)
    {
        var state = State(60, cap);
        Assert.Null(GameplayProgression.Context(state).Mode);
    }

    [Fact]
    public void CompletedLinkedGoalLeavesNoArtificialWork()
    {
        var state = State() with { Preferences = new() { GoalPreferences = new() { Goals = [new("story","Story",10000,true)] } } };
        state = PlayerObjectives.Reconcile(state, 1000);
        var id = state.Objectives.Items.Single().Id;
        state = PlayerObjectives.Apply(state, new("Accept", id), 1001);
        state = PlayerObjectives.Apply(state, new("Complete", id), 1002);
        Assert.Empty(GameplayProgression.Planning(state).Goals);
        Assert.Empty(StrategicPlanning.Capture(state,1002).Intentions);
        state = PlayerObjectives.Apply(state, new("Reopen", id), 1003);
        Assert.Single(StrategicPlanning.Capture(state,1003).Intentions);
        Assert.Equal("Manual",state.Objectives.Items.Single().Cycles.Single().Source);
    }

    [Theory]
    [InlineData("Achievement", false)]
    [InlineData("Habit", true)]
    [InlineData("Aspiration", true)]
    public void CompletingOneObjectiveRespectsGoalTypeAndKeepsEvidence(string type, bool continues)
    {
        var goal = new WeightedGoal("aim", "My chosen outcome", 10000, Locked: true) { GoalType = type };
        var state = PlayerObjectives.Reconcile(State() with { Preferences = new() { GoalPreferences = new() { Goals = [goal] } } }, 1000);
        var id = Assert.Single(state.Objectives.Items).Id;
        state = PlayerObjectives.Apply(state, new("Accept", id), 1001);
        state = PlayerObjectives.Apply(state, new("Complete", id), 1002);
        state = JsonSerializer.Deserialize<CharacterState>(JsonSerializer.Serialize(state, Protocol.Json), Protocol.Json)!;
        Assert.Equal(continues ? 1 : 0, GameplayProgression.Planning(state).Goals.Count);
        Assert.Equal(continues ? 1 : 0, StrategicPlanning.Capture(state, 1002).Intentions.Count);
        Assert.Equal(ObjectiveStatus.Completed, Assert.Single(state.Objectives.Items).Status);
        Assert.Equal(goal, Assert.Single(state.Preferences.GoalPreferences.Goals));
        var context = CompactAdviceContext.Strategy(state, 1002)["preferences"]!;
        Assert.Equal(type, context["goals"]![0]!["goalType"]!.ToString());
        if (continues) Assert.Equal("", context["goals"]![0]!["objectiveId"]!.ToString());
        if (type != "Habit") return;
        Assert.Equal(1, Assert.Single(GameplayProgression.Balance(state)).RecordedOccurrences);
        state = PlayerObjectives.Apply(state, new("Reopen", id), 1003);
        Assert.Equal(1, Assert.Single(GameplayProgression.Balance(state)).RecordedOccurrences);
        state = PlayerObjectives.Apply(state, new("Complete", id), 1004);
        var progress = Assert.Single(GameplayProgression.Balance(state));
        Assert.Equal(2, progress.RecordedOccurrences);
        Assert.Equal(1004, progress.LastOccurrenceAt);
    }

    [Fact]
    public void ReconciliationKeepsThePlayersGoalTypeAndSeparateMeanings()
    {
        var profile = new GoalPreferenceProfile { Goals = [
            new("one", "Practice", 5000) { GoalType = "Habit" },
            new("two", "Practice", 5000) { GoalType = "Achievement" }] };
        var current = GoalSuggestions.Current(profile);
        Assert.Throws<ProtocolException>(() => GoalSuggestions.Reconcile(profile, [current[0] with { EquivalentIds = ["one", "two"] }]));
        Assert.Throws<ProtocolException>(() => GoalSuggestions.Validate([current[0] with { GoalType = "Guess" }]));
        var result = GoalSuggestions.Reconcile(profile, current.Select(s => s with { GoalType = null }).ToList());
        Assert.Equal(new[] { "Habit", "Achievement" }, result.Goals.Select(g => g.GoalType));
        Assert.Equal(10000, result.Goals.Sum(g => g.Weight));
    }

    [Theory]
    [InlineData("Level","","character","{\"level\":60}",60)]
    [InlineData("MaximumLevel","","character","{\"level\":60,\"maximumLevel\":60}",1)]
    [InlineData("Gold","","character","{\"moneyCopper\":900}",900)]
    [InlineData("EquippedItem","1","equipment","{\"slots\":[{\"itemId\":1}]}",1)]
    [InlineData("Talent","1","talents","{\"hasStagedChanges\":false,\"allocatedNodes\":[{\"nodeId\":1,\"ranksPurchased\":2}]}",2)]
    [InlineData("Spell","1","spells","{\"known\":[{\"spellId\":1}]}",1)]
    [InlineData("Profession","1","professions","{\"observedSkillLines\":[{\"skillId\":1,\"rank\":55}]}",55)]
    [InlineData("ReputationStanding","1","reputation","{\"observedFactions\":[{\"factionId\":1,\"standing\":5}]}",5)]
    [InlineData("LegacyChallenge","1","legacy","{\"challenges\":[{\"id\":1,\"earnedByMe\":true}]}",1)]
    [InlineData("Recipe","1","recipes","{\"professions\":{\"5\":{\"knownById\":{\"1\":{\"recipeId\":1,\"observedAt\":1001}}}}}",1)]
    public void OnlyCurrentApplicableEvidenceCompletesCriteria(string kind,string target,string section,string json,long amount)
    {
        var state = Objective(State(),new("Target", Criteria:[new("target","Goal",kind){Target=target,Minimum=amount}]));
        foreach (var (status, at) in new[]{("stale",1001),("available",999),("partial",1001)})
        {
            state.Sections[section] = new(status,at,JsonNode.Parse(json)!.AsObject());
            state = PlayerObjectives.Observe(state, [], "export",1001);
            Assert.Equal(status=="partial" ? ObjectiveStatus.Completed : ObjectiveStatus.Active,state.Objectives.Items.Single().Status);
        }
        PlayerObjectives.Validate(JsonSerializer.Deserialize<CharacterState>(JsonSerializer.Serialize(state,Protocol.Json),Protocol.Json)!);
        Assert.Equal(1001,state.Objectives.Items.Single().Evidence.Single().ObservedAt);
    }

    [Fact]
    public void MaintenanceNeedsVerifiedShortageAndKeepsHistoricalCompletion()
    {
        var state = Objective(State(),new("Supplies",Criteria:[new("stock","Stock","CarriedItem"){Target="5",Minimum=4}]){Maintain=true});
        state.Sections["inventory"] = new("available",1002,JsonNode.Parse("""{"contents":[{"itemId":5,"stackCount":4}],"items":[]}""")!.AsObject());
        state = PlayerObjectives.Observe(state,[],"first",1002);
        Assert.Equal(ObjectiveStatus.Completed,state.Objectives.Items.Single().Status);
        state.Sections["inventory"] = new("partial",1003,new(){["contents"]=new JsonArray()});
        state = PlayerObjectives.Observe(state,[],"second",1003);
        Assert.Equal(ObjectiveStatus.Completed,state.Objectives.Items.Single().Status);
        state.Sections["inventory"] = new("available",1004,new(){["contents"]=new JsonArray()});
        state = PlayerObjectives.Observe(state,[],"third",1004);
        Assert.Equal(ObjectiveStatus.Active,state.Objectives.Items.Single().Status);
        Assert.Equal("first",state.Objectives.Items.Single().Cycles.Single().Evidence.Single().SourceId);
    }

    [Fact]
    public void CapIncreasesReopenAcceptedGoalAndRetainOriginalBuild()
    {
        var state = State(60) with { Preferences = new() { GoalPreferences = new()
            { Goals = [new("cap","Reach max",10000,true) { Timing = "ReachCap" }] } } };
        state = PlayerObjectives.Reconcile(state, 999);
        var id = state.Objectives.Items.Single().Id;
        state = PlayerObjectives.Apply(state, new("Accept", id), 1000);
        state = PlayerObjectives.Observe(state, [], "a", 1001);
        Assert.Equal(ObjectiveStatus.Completed,state.Objectives.Items.Single().Status);
        state.Sections["client"].Data!["build"] = "71542";
        state.Sections["character"] = new("available",1002,new(){["level"]=60,["maximumLevel"]=70});
        state = PlayerObjectives.Observe(state, [], "b", 1002);
        Assert.Equal(ObjectiveStatus.Active,state.Objectives.Items.Single().Status);
        Assert.Equal("Forever/1.60.1/71139",state.Objectives.Items.Single().Cycles.Single().Evidence.Single().ClientKey);
        Assert.Equal(10000, GameplayProgression.Planning(state).Goals.Single().Weight);
    }

    [Fact]
    public void PhaseSpecificObjectivesAndSimultaneousConditionsRespectEvidenceBoundaries()
    {
        var state = Objective(State(),new("Prepare",Criteria:[new("money","Save","Gold"){Minimum=5},
            new("bag","Space","FreeSlots")]) {Timing="EndGame"});
        state.Sections["character"].Data!["moneyCopper"] = 5;
        state.Sections["inventory"] = new("available",1001,new(){["freeSlots"]=1});
        state = PlayerObjectives.Observe(state, [], "a",1001);
        Assert.Empty(StrategicPlanning.Capture(state,1001).Intentions);
        Assert.Empty(state.Objectives.Items.Single().Evidence);
        state.Sections["character"].Data!["level"] = 60;
        state.Sections["inventory"].Data!["freeSlots"] = 0;
        state = PlayerObjectives.Observe(state, [], "b",1002);
        Assert.Single(state.Objectives.Items.Single().Evidence);
        state.Sections["character"].Data!["moneyCopper"] = 0;
        state.Sections["inventory"].Data!["freeSlots"] = 2;
        state = PlayerObjectives.Observe(state, [], "c",1003);
        Assert.Equal("bag",state.Objectives.Items.Single().Evidence.Single().CriterionId);
        Assert.Equal(ObjectiveStatus.Active,state.Objectives.Items.Single().Status);
    }

    [Fact]
    public void FlightRequiresConfirmedAccessAndLegacyRequiresPersonalCredit()
    {
        var state = Objective(State(),new("Explore",Criteria:[new("flight","Learn","Flight"){Target="flight:6"},
            new("challenge","Personal","LegacyChallenge"){Target="1"}]));
        state.Sections["travel"] = new("partial",1001,JsonNode.Parse("""
            {"flights":[{"id":"flight:6","name":"A","mapId":1,"undiscovered":false,"observedAt":1001,"evidence":"TaxiWindow"}]}
            """)!.AsObject());
        state.Sections["legacy"] = new("partial",1001,JsonNode.Parse("""
            {"challenges":[{"id":1,"completed":true,"earnedByMe":false}]}
            """)!.AsObject());
        state = PlayerObjectives.Observe(state,[],"a",1001);
        Assert.Equal("flight",state.Objectives.Items.Single().Evidence.Single().CriterionId);
        Assert.Equal(ObjectiveStatus.Active,state.Objectives.Items.Single().Status);
    }

    [Fact]
    public void ReconfirmingPartialProgressDoesNotInvalidatePlanning()
    {
        var state = Objective(State(),new("Composite",Criteria:[new("level","Level","Level"){Minimum=5},new("master","Mastery")]));
        state = PlayerObjectives.Observe(state, [], "a", 1001);
        var revision = StrategicPlanning.Capture(state,1001).Revision;
        state.Sections["character"] = state.Sections["character"] with { ObservedAt=1002 };
        state = PlayerObjectives.Observe(state, [], "b", 1002);
        Assert.Equal(revision,StrategicPlanning.Capture(state,1002).Revision);
        Assert.Equal("a",state.Objectives.Items.Single().Evidence.Single().SourceId);
    }

    [Fact]
    public void OnboardingPreservesTimingThroughReconciliationAndSelection()
    {
        var suggestion = new GoalSuggestion("a","Develop later","Develop later","Goal","character","Player",
            "Develop later","",false,"Selected") { Timing="EndGame" };
        var proposed = GoalSuggestions.Reconcile(new(),[suggestion]);
        var profile = GoalSuggestions.Select(proposed, GoalSuggestions.Current(proposed), "Develop later");
        Assert.Equal("EndGame",profile.Goals.Single().Timing);
        Assert.Throws<ProtocolException>(() => GoalSuggestions.Validate([suggestion with { Timing="unsupported" }]));
        var before = State() with { Preferences=new() {GoalPreferences=profile} };
        Assert.Empty(StrategicPlanning.Capture(before,1001).Intentions);
        before.Sections["character"].Data!["level"]=60;
        Assert.Single(StrategicPlanning.Capture(before,1001).Intentions);
    }

    [Fact]
    public void RecurrenceRequiresElapsedIntervalAndDoesNotRecycleOldProof()
    {
        var state = Objective(State(), new("Repeat",Criteria:[new("a","One","Level")]){RepeatHours=1});
        state = PlayerObjectives.Observe(state,[],"first",1001);
        state = PlayerObjectives.Observe(state,[],"early",4600);
        Assert.Equal(ObjectiveStatus.Completed,state.Objectives.Items.Single().Status);
        state = PlayerObjectives.Observe(state,[],"due",4601);
        Assert.Empty(state.Objectives.Items.Single().Evidence);
        Assert.Equal(ObjectiveStatus.Active,state.Objectives.Items.Single().Status);
    }
}
