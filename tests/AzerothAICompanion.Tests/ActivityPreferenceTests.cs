using System.Text.Json;
using System.Text.Json.Nodes;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class ActivityPreferenceTests
{
    private const long Now = 1800000000;
    private static CharacterState State(bool retail = false) => new()
    {
        CharacterId = retail ? "Retail:Player-1-ABC" : "Player-1-ABC", SessionId = "session", ImportedAt = Now,
        Sections = new()
        {
            ["client"] = new("available", Now, new() { ["flavor"] = retail ? "Retail" : "Forever",
                ["version"] = retail ? GameProduct.RetailVersion : "1.0", ["build"] = "12345",
                ["interface"] = retail ? GameProduct.RetailInterface : 1 }),
            ["character"] = new("available", Now, new() { ["guid"] = "Player-1-ABC" })
        },
        Preferences = new() { GoalPreferences = new() { Adaptation = PreferenceAdaptation.AutomaticUnlocked,
            AdaptationOverride = true, Goals = [new("goal", "Prepare for raids", 10000, true)] } }
    };

    private static CharacterState Memory(CharacterState state, string value, long at, string scope = "durable")
    {
        var parts = value.Split(':', 2);
        var quote = parts[0] + " " + parts[1];
        var change = new PlayerMemoryChange("remember", scope, parts[1], quote, quote, "", [])
            { ActivityPreference = parts[0] };
        return PlayerMemory.Apply(state, state, new([change]), quote, "request" + at, at).State;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ChatIsScopedReversibleAndKeepsTheOptionEligible(bool retail)
    {
        var state = State(retail);
        var saved = Memory(state, "Avoid:PvP", Now);
        Assert.Equal(state.Preferences, saved.Preferences);
        saved = JsonSerializer.Deserialize<CharacterState>(JsonSerializer.Serialize(saved, Protocol.Json), Protocol.Json)!;
        Assert.Equal("PvP", CompactAdviceContext.Strategy(saved, Now)["preferences"]!["preferToAvoid"]![0]!["domain"]!.ToString());
        Assert.False(AdviceCoverage.Excluded(GameplayProgression.Planning(saved), "PvP"));
        StrategicOpportunity Candidate(string domain, int benefit) => new(domain, domain, "Optional", [], [], [],
            [new("goal", benefit)], [], "Benefit", 60, 0, 1, 0, [], [], [], new("Player", "test", "", Now, 0, ""));
        var ranked = StrategicOpportunities.Rank(saved, [Candidate("PvP", 100), Candidate("Gear", 50)], Now);
        Assert.All(ranked, row => Assert.True(row.Eligible));
        Assert.Equal("Gear", ranked[0].OpportunityId);
        var temporary = Memory(saved, "Neutral:PvP", Now + 1, "session");
        Assert.Empty(ActivityPreferences.Resolve(temporary, Now + 1));
        Assert.Single(ActivityPreferences.Resolve(temporary, Now + PlayerMemory.MaximumSessionSeconds + 2));
        var cleared = Memory(saved, "Neutral:PvP", Now + 2);
        Assert.Empty(ActivityPreferences.Resolve(cleared, Now + 2));
        Assert.Equal("superseded", cleared.PlayerMemory[0].Status);
        Assert.Empty(ActivityPreferences.Resolve(state, Now));
        Assert.Same(state, Memory(state, "Unknown:PvP", Now));
        Assert.Same(state, Memory(state, "Avoid:PvP", Now, "goal"));
    }

    [Theory]
    [InlineData(false, "PvP", "Quests")]
    [InlineData(true, "PvP", "Quests")]
    [InlineData(false, "PvP", "Dungeons")]
    [InlineData(true, "PvP", "Dungeons")]
    [InlineData(false, "Raids", "PvP")]
    [InlineData(true, "Raids", "PvP")]
    public void CrossDomainRewardsStayOptionalInEitherDirection(bool retail, string goal, string source)
    {
        var state = State(retail);
        var profile = state.Preferences.GoalPreferences with
        {
            Goals = [new("primary", goal, 10000, Locked: true)],
            Suggestions = [new("soft", source, source, "Avoidance", "character", "Player", source, "", false, "Selected")]
        };
        state = state with { Preferences = state.Preferences with { GoalPreferences = profile } };
        StrategicOpportunity Option(string domain, int benefit) => new(domain, domain, "Equipment for " + goal, [], [], [],
            [new("primary", benefit)], [], "Benefit in " + goal, 60, 0, 1, 0, [], [], [], new("Player", "test", "", Now, 0, ""));
        var options = StrategicOpportunities.Rank(state, [Option(source, 100), Option(goal, 40)], Now);
        Assert.All(options, option => Assert.True(option.Eligible));
        Assert.Equal(goal, options[0].OpportunityId);
        Assert.Equal(source, options[1].OpportunityId);
        Assert.True(options[1].Score > options[0].Score);
        var preferences = CompactAdviceContext.Strategy(state, Now)["preferences"]!;
        Assert.Equal(source, preferences["preferToAvoid"]![0]!["domain"]!.ToString());
        Assert.Equal(goal, preferences["goals"]![0]!["title"]!.ToString());
        Assert.Equal(10000, Assert.Single(GameplayProgression.Planning(state).Goals).Weight);
        Assert.False(AdviceCoverage.Excluded(profile, source));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RepeatedChoicesFadeAndDoNotBecomePositiveGoals(bool retail)
    {
        var state = State(retail);
        const long day = 86400;
        for (var i = 0; i < 10; i++)
            state = PlayTrends.Observe(state, state, [], Now, "Gear", "PvP");
        Assert.Empty(ActivityPreferences.Resolve(state, Now));
        for (var i = 1; i < 3; i++)
            state = PlayTrends.Observe(state, state, [], Now + i * day, "Gear", "PvP");
        var at = Now + 2 * day;
        Assert.Equal(3, Assert.Single(ActivityPreferences.Resolve(state, at)).Days);
        Assert.Equal("Gear", Assert.Single(PlayTrends.Read(state, at).Goals).Domain);
        Assert.Empty(ActivityPreferences.Resolve(state with { Sections = State(!retail).Sections }, at));
        Assert.Empty(ActivityPreferences.Resolve(state, at + 42 * day));
        Assert.Empty(ActivityPreferences.Resolve(Memory(state, "Neutral:PvP", at), at));
        var suggest = state with { Preferences = state.Preferences with
            { GoalPreferences = state.Preferences.GoalPreferences with { Adaptation = PreferenceAdaptation.Suggest } } };
        Assert.Empty(ActivityPreferences.Resolve(suggest, at));
        Assert.Single(ActivityPreferences.Resolve(suggest, at, preview: true));
        Assert.Empty(ActivityPreferences.Resolve(state with { Preferences = new() }, at, preview: true));
    }

    [Fact]
    public void SpecificWordingSurvivesWithoutPenalizingRelatedActivities()
    {
        var state = State();
        const string element = "Long gathering trips when time is short";
        var stated = Memory(state, "Avoid:" + element, Now);
        var soft = Assert.Single(ActivityPreferences.Resolve(stated, Now));
        Assert.Null(soft.Domain);
        Assert.Equal(element, soft.Element);
        var payload = CompactAdviceContext.Strategy(stated, Now);
        Assert.Equal(element, payload["preferences"]!["preferToAvoid"]![0]!["element"]!.ToString());
        Assert.Empty(GoalPreferences.Effective(stated).HardConstraints);
        var preferred = Memory(stated, "Prefer:" + element, Now + 1);
        Assert.Empty(ActivityPreferences.Resolve(preferred, Now + 1));
        Assert.Equal("Prefer", Assert.Single(PlayerMemory.Current(preferred, Now + 1)).ActivityPreference);
        var arbitrary = new GoalSuggestion("less", element, element, "Avoidance", "character", "Player", element, "", false, "Selected");
        var profile = GoalSuggestions.Select(new(), [arbitrary], element);
        Assert.Equal(element, Assert.Single(GoalSuggestions.Avoided(profile)));
        Assert.Empty(profile.Goals);
        Assert.Empty(profile.HardConstraints);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SpecificExamplesRemainContextAndDoNotReweightAnEntireDomain(bool retail)
    {
        var state = State(retail);
        var profile = state.Preferences.GoalPreferences with { Goals = [new("a", "Professions", 5000), new("b", "Exploration", 5000)] };
        state = state with { Preferences = state.Preferences with { GoalPreferences = profile } };
        for (int i = 0; i < 3; i++)
            state = PlayTrends.Observe(state, state, [], Now + i * 86400, "Exploration", "Professions",
                "Fish at the shore", "Find hidden paths");
        var at = Now + 2 * 86400;
        var learned = Assert.Single(ActivityPreferences.Resolve(state, at));
        Assert.Null(learned.Domain);
        Assert.Equal("Fish at the shore", Assert.Single(learned.Examples!));
        Assert.True(learned.Relevance > 0);
        Assert.Equal("Find hidden paths", Assert.Single(PlayTrends.Read(state, at).Goals).Title);
        Assert.Same(state, TrendBalance.Apply(state, at));
        Assert.Empty(ActivityPreferences.Resolve(state, at + 42 * 86400));
    }

    [Fact]
    public void OnlyAvailableDismissalsCountAndContraryChoicesReduceTheEvidence()
    {
        var state = State();
        const long day = 86400;
        var baseline = new RecommendationBaseline(SqliteKnowledgeStore.ClientKey(state)!, state.SessionId,
            Now, null, [], [], "", "", "", "", []);
        for (int i = 0; i < 7; i++)
        {
            var at = Now + i * day;
            var row = new RecommendationRecord("r" + i, "plan", "step", "Social", "Join", "Optional", [],
                1, 1, 1, [], "Meet others", at, at + 100, RecommendationStatus.Presented, at, "Shown",
                baseline, [], []) { PresentedAt = i == 0 ? 0 : at };
            state = state with { Strategy = state.Strategy with { Recommendations = [.. state.Strategy.Recommendations, row] } };
            state = RecommendationLifecycle.Apply(state, new(i == 1 ? "Defer" : i < 5 ? "Dismiss" : "Accept", row.Id, "Feedback"), at);
            if (i < 4 || i == 6) Assert.Empty(ActivityPreferences.Resolve(state, at));
            else Assert.Equal("Social", Assert.Single(ActivityPreferences.Resolve(state, at)).Element);
        }
    }

    [Fact]
    public void SharingWeightsKeepsAvoidanceOnTheCharacterAndExplicitEditsOverrideChat()
    {
        var state = State();
        var item = new GoalSuggestion("avoid", "PvP", "PvP", "Avoidance", "character", "Player", "PvP", "", false, "Selected");
        var shared = new PlayerStrategyProfile("shared", 1, "", state.Preferences.GoalPreferences with { Scope = "player" });
        state = state with { SharedStrategy = shared, Preferences = new() { GoalPreferences = new() { Suggestions = [item] } } };
        Assert.Single(ActivityPreferences.Resolve(state, Now));
        Assert.Empty(ActivityPreferences.Resolve(state with { Preferences = new() }, Now));
        state = Memory(state, "Avoid:PvP", Now);
        var updated = PlayerMemory.ProfileSaved(state, new(), Now + 1);
        Assert.Empty(ActivityPreferences.Resolve(updated, Now + 1));
        Assert.Equal("superseded", Assert.Single(updated.PlayerMemory).Status);
    }

    [Fact]
    public void SetupUsesAnExplicitSeparateKindWithoutWeakeningHardLimits()
    {
        var state = State();
        var draft = new CharacterPreferences { Playstyle = new(Goals: "I would rather skip matches") };
        var setup = new CharacterSetupContext(draft);
        var request = new ContextUpdate(1, "chat", state.CharacterId, "session", "request", 0, 1, Now, [], []) { CharacterSetup = setup };
        var tools = new StrategicToolSession(state, request, Now);
        var row = new JsonObject { ["id"] = "less", ["title"] = "PvP", ["description"] = "Prefer to avoid",
            ["kind"] = "Avoidance", ["scope"] = "character", ["sourceQuote"] = draft.Playstyle.Goals,
            ["reason"] = "Stated preference", ["complementary"] = false, ["equivalentIds"] = new JsonArray() };
        _ = tools.Invoke("strategy_propose_goals", new() { ["goals"] = new JsonArray(row) });
        var profile = GoalSuggestions.Reconcile(draft.GoalPreferences, tools.SetupSuggestions);
        Assert.Empty(profile.HardConstraints);
        Assert.Empty(profile.Goals);
        Assert.Equal("PvP", Assert.Single(GoalSuggestions.Avoided(profile)));
        var item = Assert.Single(profile.Suggestions);
        Assert.Throws<ProtocolException>(() => GoalSuggestions.Validate([item with { Complementary = true }]));
        Assert.Throws<ProtocolException>(() => GoalSuggestions.Validate([item with { Title = "Invalid\nTitle" }]));
        Assert.Throws<ProtocolException>(() => GoalSuggestions.Reconcile(profile, [item with { Kind = "Constraint" }]));
        Assert.True(AdviceCoverage.Excluded(profile with { HardConstraints = ["Avoid PvP."] }, "PvP"));
        Assert.Contains("preferToAvoid", AdventureChoice.ReviewSchema()["description"]!.ToString());
    }
}
