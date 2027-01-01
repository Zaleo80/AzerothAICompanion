using System.Text.Json;
using System.Text.Json.Nodes;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class PlayTrendTests
{
    private sealed class Clock : TimeProvider
    {
        public long At { get; set; }
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.FromUnixTimeSeconds(At);
    }

    private sealed class NoRequests : IAdvisor
    {
        public Task<Recommendation> RecommendAsync(CharacterState state, ContextUpdate update, CancellationToken token)
            => throw new InvalidOperationException("Import cannot request inference.");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ImportsPersistOnceAcrossRestarts(bool retail)
    {
        var path = Directory.CreateTempSubdirectory();
        try
        {
            var store = new SqliteCharacterStore(path.FullName);
            var state = State(retail);
            await store.SaveAsync(state, default);
            var clock = new Clock();
            for (int i = 0; i < 3; i++)
            {
                clock.At = Start + Day * i;
                var engine = new ObservationEngine(store, new NoRequests(), clock);
                var export = new ObservationExport(2, state.CharacterId, state.SessionId, $"event-{i}", clock.At,
                    state.Sections, [new(i + 1, "quest_turned_in", "17", clock.At, null, JsonValue.Create(17))], null, false);
                await engine.ImportAsync(export, default);
                await engine.ImportAsync(export, default);
            }
            var saved = (await store.LoadAsync(state.CharacterId, default))!;
            Assert.Equal(3, saved.PlayHistory!.Signals.Count);
            Assert.Equal(3, saved.PendingEvents.Count);
            Assert.Equal(1, saved.Preferences.GoalPreferences.Version);
            Assert.Equal(3400, saved.Preferences.GoalPreferences.Goals[2].Weight);
        }
        finally { path.Delete(true); }
    }

    [Fact]
    public void NewGoalsAreScopedAndSessionSpansAreOnlyContext()
    {
        var state = State();
        for (int i = 0; i < 3; i++)
        {
            var at = Start + i * Day;
            state = PlayTrends.Observe(state, state, [
                new(state.SessionId, new(1, "session_loaded", "login", at)),
                new(state.SessionId, new(2, "session_ended", "logout_or_reload", at + 1800))
            ], at + 1800, "Exploration");
        }
        var pattern = PlayTrends.Active(state, Start + 3 * Day)!;
        Assert.Equal(30, pattern.TypicalMinutes);
        Assert.Equal("Exploration", Assert.Single(pattern.Goals).Domain);
        var profile = state.Preferences.GoalPreferences with { HardConstraints = ["Avoid Exploration"] };
        state = state with { Preferences = state.Preferences with { GoalPreferences = profile } };
        Assert.Empty(PlayTrends.Read(state, Start + 3 * Day).Goals);
    }

    private const long Start = 1800000000, Day = 86400;
    private static CharacterState State(bool retail = false, PreferenceAdaptation mode = PreferenceAdaptation.AutomaticUnlocked)
        => new()
        {
            CharacterId = retail ? "Retail:Player-1-ABC" : "Player-1-ABC", SessionId = "collector", ExportedAt = Start,
            Sections = new()
            {
                ["client"] = new("available", Start, new() { ["flavor"] = retail ? "Retail" : "Forever",
                    ["version"] = retail ? GameProduct.RetailVersion : "1.0", ["build"] = "12345",
                    ["interface"] = retail ? GameProduct.RetailInterface : 1 }),
                ["character"] = new("available", Start, new() { ["guid"] = "Player-1-ABC" })
            },
            Preferences = new() { GoalPreferences = new() { Adaptation = mode, AdaptationOverride = true,
                RelativeBalance = true, Goals = [new("q","Quest completion",3300), new("p","Professions",3300),
                    new("l","Locked",3400,true), new("x","PvP",0,false,true)] } }
        };

    private static CharacterState Play(CharacterState state, int day, string kind = "quest_turned_in")
    {
        var at = Start + day * Day;
        var rows = Enumerable.Range(1, 20).Select(i => new HistoricalEvent(state.SessionId,
            new(day * 20 + i, kind, i.ToString(), at, null, JsonValue.Create(i)), at)).ToList();
        return PlayTrends.Observe(state, state with { ExportedAt = at }, rows, at);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RepeatedDaysGrowFadeAndRestoreWithoutTouchingLocks(bool retail)
    {
        var state = Play(Play(Play(State(retail), 0), 0), 1);
        Assert.Empty(PlayTrends.Read(state, Start + Day).Goals);
        state = Play(state, 2);
        var now = Start + 2 * Day;
        var first = Assert.Single(PlayTrends.Active(state, now)!.Goals);
        Assert.Equal("Quest completion", first.Title);
        Assert.Equal(3, first.Days);
        Assert.Contains("Quest completion", CompactAdviceContext.Strategy(state, now)["preferences"]!["learned"]!.ToJsonString());
        state = TrendBalance.Apply(state, now);
        Assert.Equal(new[] { 3392, 3208, 3400, 0 }, state.Preferences.GoalPreferences.Goals.Select(g => g.Weight));
        Assert.Same(state, TrendBalance.Apply(state, now + 60));
        state = JsonSerializer.Deserialize<CharacterState>(JsonSerializer.Serialize(state, Protocol.Json), Protocol.Json)!;
        state = TrendBalance.Apply(Play(state, 3), now + Day);
        Assert.True(Assert.Single(PlayTrends.Read(state, now + Day).Goals).Relevance > first.Relevance);
        Assert.True(state.Preferences.GoalPreferences.Goals[0].Weight > 3392);
        Assert.Null(PlayTrends.Active(state, now + 50 * Day));
        state = TrendBalance.Apply(TrendBalance.Apply(state, now + 50 * Day), now + 51 * Day);
        Assert.Equal(new[] { 3300, 3300, 3400, 0 }, state.Preferences.GoalPreferences.Goals.Select(g => g.Weight));
    }

    [Theory]
    [InlineData(PreferenceAdaptation.Manual)]
    [InlineData(PreferenceAdaptation.Suggest)]
    public void NoAutomaticChangeInOtherModes(PreferenceAdaptation mode)
    {
        var state = Play(Play(Play(State(false, mode), 0), 1), 2);
        Assert.Null(PlayTrends.Active(state, Start + 2 * Day));
        Assert.Same(state, TrendBalance.Apply(state, Start + 2 * Day));
        Assert.Equal(mode == PreferenceAdaptation.Suggest ? 1 : 0, PlayTrends.Read(state, Start + 2 * Day).Goals.Count);
    }

    [Fact]
    public void MissingChangedAndMismatchedClientsDoNotReuseEvidence()
    {
        var state = Play(Play(Play(State(), 0), 1), 2);
        var now = Start + 2 * Day;
        Assert.Null(PlayTrends.Active(state with { Sections = [] }, now));
        Assert.Null(PlayTrends.Active(state with { Sections = State(true).Sections }, now));
        Assert.Null(PlayTrends.Active(State(true) with { PlayHistory = state.PlayHistory }, now));
        state.Sections["client"].Data!["build"] = "789";
        Assert.Null(PlayTrends.Active(state, now));
        Assert.Null(PlayTrends.Active(Play(state, 3), now + Day));
    }

    [Fact]
    public void RepeatedTurnInsAddASecondaryGoalWithoutInventingAPlayerStatement()
    {
        var state = State();
        state = state with { Preferences = state.Preferences with
            { GoalPreferences = state.Preferences.GoalPreferences with { Goals = [] } } };
        var now = Start + 2 * Day;
        state = Play(Play(Play(state, 0), 1), 2);
        Assert.Equal("Quest completion", Assert.Single(PlayTrends.Active(state, now)!.Goals).Title);
        Assert.Contains("Quest completion", ProgressionOverview.Trends(state, now));
        Assert.Empty(state.Preferences.GoalPreferences.Goals);
        Assert.Empty(state.Objectives.Items);
        Assert.Null(PlayTrends.Active(state, now + 42 * Day));
    }

    [Fact]
    public void KnownPrerequisitesAndInvalidEventsDoNotTeachPreferences()
    {
        var state = State();
        var first = new StrategicPlanStep("first", 1, [], [], [], [], "Setup",
            Enumerable.Range(1, 20).Select(id => new StepQuestRequirement(id, "TurnedIn")).ToList(), null, [], "Required");
        state = state with { Strategy = state.Strategy with
            { Plan = new("plan", 1, "revision", SqliteKnowledgeStore.ClientKey(state)!, state.SessionId, Start,
                [first, first with { Id = "next", Number = 2, DependsOn = ["first"] }], [], "Test") } };
        for (int i = 0; i < 4; i++)
            state = Play(Play(Play(state, i), i, "quest_accepted"), i, "dungeon_completed");
        Assert.Empty(state.PlayHistory!.Signals);
    }

    [Fact]
    public void ThreePercentagePointsUseObservedPlayDaysAndNeverBankIdleDays()
    {
        var state = State();
        var profile = state.Preferences.GoalPreferences with
        {
            RelativeBalance = false,
            Goals = [new("q", "Quest completion", 2000), new("p", "Professions", 3000), new("l", "Locked", 5000, true)]
        };
        state = state with { Preferences = state.Preferences with { GoalPreferences = profile } };
        for (var i = 0; i < 24; i++) state = Play(state, i);
        var midnight = (Start / Day + 24) * Day;
        state = TrendBalance.Apply(state, midnight - 1, midnight - 1);
        Assert.Equal(new[] { 2300, 2700, 5000 }, state.Preferences.GoalPreferences.Goals.Select(g => g.Weight));
        Assert.Same(state, TrendBalance.Apply(state, midnight + 60, midnight - 1));
        state = TrendBalance.Apply(state, midnight + 60, midnight);
        Assert.Equal(new[] { 2400, 2600, 5000 }, state.Preferences.GoalPreferences.Goals.Select(g => g.Weight));
        Assert.Same(state, TrendBalance.Apply(state, midnight + Day - 1, midnight + Day - 1));
        state = TrendBalance.Apply(state, midnight + 60 * Day, midnight + 60 * Day);
        Assert.Equal(new[] { 2100, 2900, 5000 }, state.Preferences.GoalPreferences.Goals.Select(g => g.Weight));
    }

    [Fact]
    public void MultipleDomainsAndLocksStayInsideRelativeBalance()
    {
        var state = State();
        for (int i = 0; i < 25; i++)
        {
            state = TrendBalance.Apply(Play(state, i, "recipe_learned"), Start + i * Day);
            GoalPreferences.Validate(state.Preferences.GoalPreferences);
            Assert.Equal(3400, state.Preferences.GoalPreferences.Goals[2].Weight);
        }
        Assert.True(state.Preferences.GoalPreferences.Goals[1].Weight > 3300);
        var profile = state.Preferences.GoalPreferences;
        state = state with { Preferences = state.Preferences with { GoalPreferences = profile with
            { Goals = profile.Goals.Select(g => g.Id == "p" ? g with { Locked = true } : g).ToList() } } };
        var after = TrendBalance.Apply(Play(state, 26), Start + 26 * Day);
        Assert.Equal(state.Preferences.GoalPreferences.Goals, after.Preferences.GoalPreferences.Goals);
    }
}
