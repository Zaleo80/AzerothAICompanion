using System.Text.Json;
using System.Text.Json.Nodes;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

// Reconstructed allocations use invented labels and descriptions. No saved profile
// text, history, account identifiers or shared strategy is required.
public sealed class OnboardingBalanceScenarioTests
{
    private static WeightedGoal Level(string id, int weight) => new(id, id, weight) { Timing = "Levelling" };
    private static WeightedGoal Cap(int weight) => new("raids", "Heal raids", weight) { Timing = "EndGame" };

    internal static CharacterPreferences Profile(string name)
    {
        static CharacterPreferences Make(string description, List<WeightedGoal> goals,
            string[] limits, int steps = 5, bool bank = false) => new(MaximumNextSteps: steps)
        {
            IsBankAlt = bank,
            Playstyle = new(Goals: description) { UnifiedDescription = true, SavedAt = 900 },
            GoalPreferences = new()
            {
                Goals = goals, HardConstraints = [..limits], RelativeBalance = true,
                StructuredSelectionConfirmed = true, Companion = CompanionMode.Proactive,
                Adaptation = PreferenceAdaptation.AutomaticUnlocked,
                CompanionOverride = true, AdaptationOverride = true
            }
        };
        return name switch
        {
            "journey" or "budget" => Make(
                "I like the class story and crafting on the road. I heal parties and want to raid later.",
                name == "journey"
                    ? [Level("levelling",1965), Level("story",1864), Cap(1493), Level("craft",1693),
                        new("party","Dungeon runs",1561), Level("gold",1424)]
                    : [Level("levelling",1637), Level("story",1787), Cap(1685), Level("craft",1526),
                        new("party","Dungeon runs",1595), Level("gold",1770)],
                ["Skip PvP.", "Avoid needless detours."], 7) with { SoloRole = "Damage", GroupRole = "Healer" },
            "frugal" => Make("Save for training. Fit crafting and dungeons into short trips.",
                [Level("levelling",1181), new("story","Class story",1681), Cap(1236),
                 new("craft","Crafting",1608), new("party","Dungeons",1353),
                 new("travel","Short trips",1096), Level("gold",1845)], ["Skip PvP."]),
            "bank" => Make("Manage stock and trade surplus.",
                [new("storage","Storage",5182), new("trade","Trade",4818)], [], bank: true),
            "explore" => Make("Discover the faction zones on this alt.",
                [new("explore","Explore",10000)], ["Only group when required."]),
            "campaign" => Make("Follow the campaign with some crafting and party play.",
                [Level("story",2159), Cap(1977), Level("craft",2037),
                 new("party","Dungeons",1813), Level("gold",2014)], ["Skip PvP.", "Limit travel."]),
            "mobility" => Make("Fit progression and group runs into short travel loops.",
                [Level("levelling",1422), Level("story",1588), Cap(1763), Level("craft",1104),
                 new("party","Dungeons",1213), new("travel","Short trips",1610), Level("gold",1300),
                 new("mount","Mount collection",0,Rejected:true)], ["Skip PvP."]),
            "solo" => Make("Relax on my own for a few minutes.", [], ["No group activities."]),
            "open" => Make("", [], []),
            // Same onboarding text, goals, constraints and snapshot. Only the balance varies.
            "artisan" or "organizer" or "even" => Make("I enjoy crafts, dungeons and exploring.",
                [new("craft","Craft",name == "artisan" ? 4500 : name == "organizer" ? 2500 : 3500),
                 new("party","Dungeons",name == "organizer" ? 4500 : name == "artisan" ? 2500 : 3500),
                 new("explore","Explore",3000,Locked:true)], ["Skip PvP."], 7),
            "pvp" => Make("Prioritize battlegrounds and learning PvP. Explore, craft and run dungeons between matches.",
                [new("pvp","PvP",3500), new("craft","Craft",1750), new("party","Dungeons",1750),
                 new("explore","Explore",3000,Locked:true)], [], 7),
            "sprint" => Make("Reach the cap, then focus on healing raids. Keep crafting throughout.",
                [new("sprint","Reach cap",4000) { Timing = "ReachCap" }, Cap(3500),
                 new("craft","Craft",2500)], [], 7),
            _ => throw new ArgumentOutOfRangeException(nameof(name))
        };
    }

    private static JsonObject Brief(CharacterState state)
    {
        var payload = new JsonObject { ["strategicContext"] = CompactAdviceContext.Strategy(state, 1000) };
        AdviceCoverage.Project(payload, state, ContextTests.Update() with
        {
            CharacterId = state.CharacterId, Question = ConversationHistory.UpdateAdviceQuestion
        }, 1000);
        return payload["sessionBrief"]!.AsObject();
    }

    [Theory]
    [InlineData("journey", false, 5, 2)]
    [InlineData("budget", false, 5, 2)]
    [InlineData("frugal", false, 6, 5)]
    [InlineData("bank", false, 2, 2)]
    [InlineData("explore", false, 1, 1)]
    [InlineData("campaign", true, 4, 2)]
    [InlineData("mobility", true, 6, 3)]
    [InlineData("solo", true, 0, 0)]
    [InlineData("open", true, 0, 0)]
    [InlineData("pvp", true, 4, 4)]
    [InlineData("pvp", false, 4, 4)]
    [InlineData("sprint", true, 2, 2)]
    [InlineData("sprint", false, 2, 2)]
    public void OnboardingSurvivesPhaseChanges(string name, bool retail, int levelling, int atCap)
    {
        var saved = Profile(name);
        saved.Validate();
        var json = JsonSerializer.Serialize(saved, Protocol.Json);
        var state = RetailTests.State(retail) with
        {
            Preferences = JsonSerializer.Deserialize<CharacterPreferences>(json, Protocol.Json)!
        };
        var character = state.Sections["character"].Data!;
        var cap = retail ? 90 : 60;
        character["maximumLevel"] = cap;
        foreach (var level in new[] { cap - 1, cap, cap - 1 })
        {
            character["level"] = level;
            var plan = GameplayProgression.Planning(state);
            Assert.Equal(level == cap ? atCap : levelling, plan.Goals.Count);
            Assert.Equal(plan.Goals.Count == 0 ? 0 : 10000, plan.Goals.Sum(g => g.Weight));
            Assert.DoesNotContain(plan.Goals, g => g.Rejected || g.Weight <= 0);
            Assert.Equal(saved.GoalPreferences.HardConstraints, plan.HardConstraints);
            if (saved.IsBankAlt)
            {
                Assert.False(SessionMenu.IsOpening(state));
                Assert.Equal(new[] { 5182, 4818 }, plan.Goals.Select(g => g.Weight));
                continue;
            }
            var brief = Brief(state);
            var active = brief["goals"]!.AsObject();
            Assert.Equal(plan.Goals.Count, active.Count);
            Assert.Equal(saved.MaximumNextSteps, brief["capacity"]!.GetValue<int>());
            Assert.False(active.ContainsKey("mount"));
            if (saved.GoalPreferences.Goals.Any(g => g.Id == "raids"))
                Assert.Equal(level == cap, active.ContainsKey("raids"));
            if (name == "pvp")
            {
                Assert.Equal("PvP (3500)", active["pvp"]!.ToString());
                Assert.Equal("Explore (3000)", active["explore"]!.ToString());
                Assert.Empty(plan.HardConstraints);
                Assert.Equal("pvp", plan.Goals.MaxBy(g => g.Weight)!.Id);
            }
            if (name == "sprint") Assert.Equal(level < cap, active.ContainsKey("sprint"));
            if (name == "journey" && level < cap)
                Assert.Equal(new[] { 2310, 2191, 1990, 1835, 1674 }, plan.Goals.Select(g => g.Weight));
        }
        Assert.Equal(json, JsonSerializer.Serialize(state.Preferences, Protocol.Json));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SameContextWithDifferentWeightsChangesTheAdviceBrief(bool retail)
    {
        var state = RetailTests.State(retail);
        var original = JsonSerializer.Serialize(state.Sections, Protocol.Json);
        foreach (var name in new[] { "artisan", "organizer", "even", "artisan" })
        {
            var profile = Profile(name);
            profile.Validate();
            var active = Brief(state with { Preferences = profile })["goals"]!.AsObject();
            Assert.Equal("Explore (3000)", active["explore"]!.ToString());
            Assert.Equal(name switch { "artisan" => "Craft (4500)", "organizer" => "Craft (2500)",
                _ => "Craft (3500)" }, active["craft"]!.ToString());
            Assert.Equal(name switch { "artisan" => "Dungeons (2500)", "organizer" => "Dungeons (4500)",
                _ => "Dungeons (3500)" }, active["party"]!.ToString());
        }
        Assert.Equal(original, JsonSerializer.Serialize(state.Sections, Protocol.Json));
    }

    [Theory]
    [InlineData(PreferenceAdaptation.Manual)]
    [InlineData(PreferenceAdaptation.Suggest)]
    [InlineData(PreferenceAdaptation.AutomaticUnlocked)]
    public void FeedbackAdjustsOnlyUnlockedGoalsWhenPermitted(PreferenceAdaptation mode)
    {
        var before = Profile("even").GoalPreferences with { Adaptation = mode };
        var evidence = Enumerable.Range(1, 3).Select(i => new BehavioralEvidence($"e{i}",
            "ExplicitFeedback", "Prefer more party play.", "Optional party activity.",
            $"source{i}", 900 + i, i == 1 ? "prior" : "current", true, false)).ToList();
        var proposal = new PreferenceProposal("shift", before.Version,
            new() { ["craft"] = 3400, ["party"] = 3600, ["explore"] = 3000 },
            "Repeated feedback across sessions.", ["e1", "e2", "e3"], .9, 1000);
        var after = GoalPreferences.Propose(before, proposal, evidence, 1000);
        Assert.Equal(mode == PreferenceAdaptation.AutomaticUnlocked ? 3600 : 3500,
            after.Goals.Single(g => g.Id == "party").Weight);
        if (mode == PreferenceAdaptation.Suggest)
            after = GoalPreferences.ReviewProposal(after, Assert.Single(after.Proposals).Id, true);
        Assert.Empty(after.Proposals);
        Assert.Equal(mode == PreferenceAdaptation.Manual ? 3500 : 3600,
            after.Goals.Single(g => g.Id == "party").Weight);
        Assert.Equal(3000, after.Goals.Single(g => g.Locked).Weight);
        Assert.Equal(3500, before.Goals.Single(g => g.Id == "party").Weight);
        var forbidden = proposal with { Weights = new() { ["craft"] = 3400, ["party"] = 3500, ["explore"] = 3100 } };
        Assert.Throws<ProtocolException>(() => GoalPreferences.Propose(before, forbidden, evidence, 1000));
    }
}
