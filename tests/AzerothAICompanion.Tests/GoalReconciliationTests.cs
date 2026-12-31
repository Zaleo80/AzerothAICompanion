using System.Text.Json;
using System.Text.Json.Nodes;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class GoalReconciliationTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ConfirmedQualificationsReachAcceptedIntentUnlessIndependentlyEdited(bool edited)
    {
        var profile = Original();
        var state = ContextMerger.Apply(null, ContextTests.Update()) with { Preferences = new() { GoalPreferences = profile } };
        state = PlayerObjectives.Reconcile(state, 1000);
        var goal = state.Objectives.Items.Single(x => x.Source.ReferenceId == "weighted:role");
        state = PlayerObjectives.Apply(state, new("Accept", goal.Id), 1001);
        if (edited) state = PlayerObjectives.Apply(state, new("Edit", goal.Id,
            Definition: goal.Definition with { Description = "Independent wording" }), 1002);
        const string qualification = "Practise once before each new challenge, without repeated farming.";
        var revised = profile with { Suggestions = profile.Suggestions.Select(s => s.Id == "role"
            ? s with { Description = qualification } : s).ToList() };
        var saved = PlayerMemory.ProfileSaved(state, state.Preferences with { GoalPreferences = revised }, 1003);
        var intent = StrategicPlanning.Capture(saved, 1004).Intentions.Single(i => i.ObjectiveId == goal.Id);
        Assert.Contains(edited ? "Independent wording" : qualification, intent.Text);
        Assert.Equal(goal.Source, saved.Objectives.Items.Single(x => x.Id == goal.Id).Source);
    }

    private static GoalSuggestion Goal(string id, string title, string kind = "Goal", string status = "Selected") =>
        new(id, title, title, kind, "character", "Player", title, "Original player wording", false, status);
    private static GoalSuggestion Canonical(string id, string title, params string[] aliases) => Goal(id, title) with { EquivalentIds = aliases.ToList() };
    private static GoalPreferenceProfile Original() => new()
    {
        Goals = [new("story", "Experience the class storyline", 2500, OriginalText: "Experience the class storyline"),
            new("story-again", "Explore my class story", 1500, OriginalText: "Explore my class story"),
            new("role", "Become a raid healer", 6000, OriginalText: "Become a raid healer")],
        Suggestions = [Goal("story", "Experience the class storyline"), Goal("story-again", "Explore my class story"), Goal("role", "Become a raid healer")],
        StructuredSelectionConfirmed = true
    };

    [Fact]
    public void SemanticIdentityClaimsMergeRephrasedOutcomesButPreserveDistinctAmbitionsSharesAndOriginalSources()
    {
        var before = Original();
        var result = GoalSuggestions.Reconcile(before, [Canonical("story", "Enjoy my class story", "story", "story-again"), Canonical("role", "Prepare for raid healing", "role")]);
        Assert.Equal(2, result.Suggestions.Count); Assert.Equal(2, result.Goals.Count);
        Assert.Equal(4000, result.Goals.Single(goal => goal.Id == "story").Weight); Assert.Equal(6000, result.Goals.Single(goal => goal.Id == "role").Weight);
        Assert.Equal(GoalSuggestions.ReviewVersion, result.GoalReviewVersion);
        Assert.All(result.Suggestions, item => Assert.Empty(item.EquivalentIds));
        Assert.Equal(new[] { "Experience the class storyline", "Explore my class story" }, result.Suggestions[0].ReconciledFrom.Select(item => item.SourceQuote));
        Assert.Equal(3, before.Goals.Count); Assert.Equal(3, before.Suggestions.Count);
        Assert.Equal(result, JsonSerializer.Deserialize<GoalPreferenceProfile>(JsonSerializer.Serialize(result, Protocol.Json), Protocol.Json));
        GoalPreferences.Validate(result);
        // Reopening/repeating an unchanged canonical review does not accumulate duplicate rows or source records.
        var again = GoalSuggestions.Reconcile(result, [Canonical("story", "Enjoy my class story", "story"), Canonical("role", "Prepare for raid healing", "role")]);
        Assert.Equal(result.Goals.Select(goal => goal.Weight), again.Goals.Select(goal => goal.Weight));
        Assert.Equal(2, again.Suggestions[0].ReconciledFrom.Count);
    }

    [Fact]
    public void LegacyLocalEditorsCannotDiscardTheOriginalReconciledSourceWording()
    {
        var profile = GoalSuggestions.Reconcile(Original(), [Canonical("story", "Story", "story", "story-again"), Canonical("role", "Healing", "role")]);
        var plainRows = profile.Suggestions.Select(item => Goal(item.Id, item.Title)).ToList();
        var edited = GoalSuggestions.Select(profile, plainRows, "Description");
        Assert.Equal(2, edited.Suggestions[0].ReconciledFrom.Count);
        Assert.Contains(edited.Suggestions[0].ReconciledFrom, source => source.SourceQuote == "Explore my class story");
    }

    [Fact]
    public void CompletenessUnknownIdentityAndOverlappingGroupsAreValidatedBeforeAnythingChanges()
    {
        var before = Original();
        Assert.Throws<ProtocolException>(() => GoalSuggestions.Reconcile(before, [Canonical("story", "Story", "story")]));
        Assert.Throws<ProtocolException>(() => GoalSuggestions.Reconcile(before, [Canonical("story", "Story", "unknown")]));
        Assert.Throws<ProtocolException>(() => GoalSuggestions.Reconcile(before, [Canonical("story", "Story", "story-again"), Canonical("other", "Other", "story-again", "role")]));
        Assert.Equal(10000, before.Goals.Sum(goal => goal.Weight));
    }

    [Fact]
    public void RemovedGoalsFirmExclusionsAndTemporaryWishesCannotBecomeIncludedLastingAmbitions()
    {
        var before = new GoalPreferenceProfile
        {
            Suggestions = [Goal("excluded", "Excluded activity", "Constraint"), Goal("removed", "Removed ambition", status: "Rejected"),
                Goal("temporary", "Only this session", "Session") with { Scope = "session" }],
            HardConstraints = ["Excluded activity", "Separate hard limit"]
        };
        Assert.Throws<ProtocolException>(() => GoalSuggestions.Reconcile(before, [Canonical("excluded", "A weighted interest", "excluded"),
            Canonical("removed", "Removed ambition", "removed"), Goal("temporary", "Only this session", "Session") with { Scope = "session" }]));
        var result = GoalSuggestions.Reconcile(before, [Goal("excluded", "Excluded activity", "Constraint"),
            Canonical("removed", "Removed ambition rephrased", "removed"), Goal("temporary", "Only this session", "Session") with { Scope = "session" }]);
        Assert.Equal("Rejected", result.Suggestions.Single(item => item.Id == "removed").Status);
        Assert.All(result.Goals, goal => Assert.True(goal.Rejected)); Assert.Contains("Separate hard limit", result.HardConstraints);
        Assert.Equal("session", result.Suggestions.Single(item => item.Id == "temporary").Scope);
    }

    [Fact]
    public void ExactLockedSharesAreCombinedOnlyWhenTheirLockStateIsCompatible()
    {
        var before = Original(); before = before with { Goals = before.Goals.Select(goal => goal.Id.StartsWith("story", StringComparison.Ordinal) ? goal with { Locked = true } : goal).ToList() };
        GoalSuggestion[] groups = [Canonical("story", "Story", "story", "story-again"), Canonical("role", "Healing", "role")];
        var result = GoalSuggestions.Reconcile(before, groups);
        Assert.True(result.Goals[0].Locked); Assert.Equal(4000, result.Goals[0].Weight);
        var mixed = before with { Goals = before.Goals.Select(goal => goal.Id == "story-again" ? goal with { Locked = false } : goal).ToList() };
        Assert.Throws<ProtocolException>(() => GoalSuggestions.Reconcile(mixed, groups));
        Assert.Equal(2500, mixed.Goals[0].Weight); Assert.True(mixed.Goals[0].Locked);
    }

    [Fact]
    public void ManualGoalsMissingFromSuggestionRowsAndSessionFocusKeepTheirExistingIdentity()
    {
        var before = Original() with { Suggestions = [], Focus = new("story-again", "session", 100, 200) };
        var result = GoalSuggestions.Reconcile(before, [Canonical("fresh-id", "The same story intention", "story", "story-again"), Canonical("role", "Healing", "role")]);
        Assert.Equal("story", result.Goals[0].Id); Assert.Equal("story", result.Focus!.GoalId);
        Assert.Equal(4000, result.Goals[0].Weight); Assert.Equal("Experience the class storyline", result.Goals[0].OriginalText);
    }

    [Fact]
    public void AutomaticToolsRequireExplicitIdentityClaimsAndRetainTheImmutableReviewModeAcrossCalls()
    {
        var required = StrategicToolSession.Definitions().OfType<JsonObject>()
            .Single(tool => tool["name"]?.GetValue<string>() == "strategy_propose_goals")
            ["inputSchema"]!["properties"]!["goals"]!["items"]!["required"]!.AsArray();
        Assert.Contains(required, key => key!.GetValue<string>() == "equivalentIds");
        var preferences = new CharacterPreferences { GoalPreferences = Original(), Playstyle = new(Goals: "Experience the class storyline; become a raid healer") };
        var state = new CharacterState { CharacterId = "one" };
        var setup = new CharacterSetupContext(preferences);
        var goalRows = StrategicToolSession.Definitions(setup).OfType<JsonObject>()
            .Single(tool => tool["name"]!.ToString() == "strategy_propose_goals")["inputSchema"]!["properties"]!["goals"]!;
        Assert.Equal(1, goalRows["minItems"]!.GetValue<int>());
        Assert.Equal(GoalSuggestions.Current(preferences.GoalPreferences).Select(item => item.Id),
            goalRows["items"]!["properties"]!["equivalentIds"]!["items"]!["enum"]!.AsArray().Select(id => id!.ToString()));
        var request = new ContextUpdate(1, "chat", "one", "session", "request", 0, 1, 1000, [], []) { CharacterSetup = setup };
        var tools = new StrategicToolSession(state, request, 1000);
        JsonObject Args(string id, string title, params string[] aliases) => new() { ["goals"] = new JsonArray(new JsonObject
        {
            ["id"] = id, ["title"] = title, ["description"] = title, ["kind"] = "Goal", ["scope"] = "character",
            ["sourceQuote"] = title, ["reason"] = "One intended outcome", ["complementary"] = false,
            ["equivalentIds"] = new JsonArray(aliases.Select(alias => (JsonNode?)JsonValue.Create(alias)).ToArray())
        }) };
        var missing = Args("story", "Experience the class storyline"); missing["goals"]![0]!.AsObject().Remove("equivalentIds");
        Assert.Throws<ArgumentException>(() => tools.Invoke("strategy_propose_goals", missing));
        _ = tools.Invoke("strategy_propose_goals", Args("story", "Experience the class storyline", "story", "story-again"));
        Assert.Throws<ProtocolException>(() => tools.Invoke("strategy_propose_goals", Args("overlap", "Explore my class story", "story-again")));
        _ = tools.Invoke("strategy_propose_goals", Args("role", "Become a raid healer", "role"));
        var result = GoalSuggestions.Reconcile(preferences.GoalPreferences, tools.SetupSuggestions);
        Assert.Equal(2, result.Goals.Count); Assert.Equal(3, preferences.GoalPreferences.Goals.Count);
    }
}
