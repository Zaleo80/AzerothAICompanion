using System.Text.Json.Nodes;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class NavigationRepairTests
{
    private const string Source = "https://example.com/roads";
    private sealed class Clock : TimeProvider
    {
        public long Now = 10000;
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.FromUnixTimeSeconds(Now);
    }
    private sealed class Store(CharacterState state) : ICharacterStore
    {
        public CharacterState State = state;
        public Task<CharacterState?> LoadAsync(string id, CancellationToken token) => Task.FromResult<CharacterState?>(State);
        public Task SaveAsync(CharacterState state, CancellationToken token) { State = state; return Task.CompletedTask; }
    }
    private sealed class Advisor(Clock clock, Func<int, Recommendation> answer) : IAdvisor, INavigationRepairPolicy
    {
        public bool Enabled = true;
        public Action? AfterFirst;
        public List<(CharacterState State, ContextUpdate Update)> Calls = [];
        public bool CanRepairNavigation(bool automatic) => Enabled;
        public Task<Recommendation> RecommendAsync(CharacterState state, ContextUpdate update, CancellationToken token)
        {
            Calls.Add((state, update)); clock.Now += 31;
            if (Calls.Count == 1) AfterFirst?.Invoke();
            return Task.FromResult(answer(Calls.Count));
        }
    }
    private static CharacterState State()
    {
        var state = ContextMerger.Apply(null, ContextTests.Update()) with
        {
            Advice = new(NextSteps: "1. Visit Remote destination.", Navigation: "Previous directions."),
            AssessedAt = 9000, ExportedAt = 10000, LastAdviceBatchId = "previous",
            AdviceMapPins = [new("remote", 9999, "Remote destination", "Landmark", .5, .3, "Fixture", Source, NextStep: true)],
            Telemetry = new("available", 10000, new() { ["mapId"] = 1455, ["x"] = .234567, ["y"] = .345678 })
        };
        state.Sections["client"] = new("available", 10000, new() { ["flavor"] = "Forever", ["version"] = "1", ["build"] = "repair-fixture" });
        state = ResearchFixture.Ground(state with { AssessedSections = new(state.Sections),
            NavigationRefresh = new(MainAdvice.DestinationKey(state), 9990, NavigationNetworks.Goals(state)) },9000);
        return state with { PendingAutomaticRefresh = AutomaticRefresh.Required(state, 9990) };
    }
    [Theory]
    [InlineData(0, false, 2, "Corrected")]
    [InlineData(0, true, 2, "Original")]
    [InlineData(20, false, 1, "Original")]
    public async Task AdviceRepairUsesOnePacedSlotAndKeepsIndependentAdvice(int used, bool rejected, int calls, string expected)
    {
        var captured = State() with { PendingAutomaticRefresh = null, NavigationRefresh = null, AutomaticAttempts = Enumerable.Repeat(9990L, used).ToList() };
        var store = new Store(captured);
        var clock = new Clock();
        var advisor = new Advisor(clock, n => n == 1
            ? new Recommendation("Original", [], "first", Advice: new(NextSteps: "1. Original")) { ReviewGaps = ["Check preparation"] }
            : rejected ? throw new ProviderRejectedException("Fixture rejected")
            : new Recommendation("Corrected", [], "second", Advice: new(NextSteps: "1. Corrected")));
        var receipt = await new ObservationEngine(store, advisor, clock)
            .AskAsync(captured.CharacterId, ConversationHistory.UpdateAdviceQuestion, null, false, default);
        Assert.True(receipt.Applied);
        Assert.Equal(calls, advisor.Calls.Count);
        Assert.Equal(used + calls - 1, store.State.AutomaticAttempts.Count);
        Assert.Contains(expected, store.State.Advice.NextSteps);
        if (calls == 2)
        {
            Assert.Equal(advisor.Calls[0].Update.BatchId, advisor.Calls[1].Update.BatchId);
            Assert.Equal(advisor.Calls[0].Update.SnapshotVersion, advisor.Calls[1].Update.SnapshotVersion);
            Assert.Equal("Check preparation", Assert.Single(advisor.Calls[1].Update.RevisionRequest!.Gaps));
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AppliedAdviceRepairCreditsTheDraftSelectedByTheEngine(bool retainOriginal)
    {
        var captured = State() with { PendingAutomaticRefresh = null, NavigationRefresh = null };
        var store = new Store(captured);
        var clock = new Clock();
        var samples = new List<TurnMetrics>();
        var choice = new SubscriptionModels.Choice("model", "medium", "", () => { }, samples.Add);
        using var feedback = new SelectionFeedback();
        var advisor = new Advisor(clock, n =>
        {
            feedback.Begin(choice);
            feedback.Metrics = new("Forever", "Parsed", new(100, 0, 100), 0, 0, 0, 150, 0, 0, [],
                new() { GroundedDestinations = n }) { Effort = "medium" };
            var label = n == 1 ? "Original" : "Corrected";
            var itinerary = new ProgressionItinerary([
                new(label, 1, label, [], true, [], [], "", [], RequiresDestination: false)
            ]);
            return new Recommendation(label, [], label, Advice: new(NextSteps: itinerary.Text, Itinerary: itinerary))
            {
                ReviewGaps = n == 1 || retainOriginal ? ["Check preparation"] : []
            };
        });

        var receipt = await new ObservationEngine(store, advisor, clock)
            .AskAsync(captured.CharacterId, ConversationHistory.UpdateAdviceQuestion, null, false, default);
        Assert.True(receipt.Applied);
        Assert.Empty(samples);
        feedback.Complete(receipt.Applied);

        Assert.Contains(retainOriginal ? "Original" : "Corrected", store.State.Advice.NextSteps);
        var sample = Assert.Single(samples);
        Assert.Equal(retainOriginal ? 1 : 2, sample.Links!.GroundedDestinations);
        Assert.Equal(0, sample.Links.PublishedLocations);
        Assert.Equal(300, sample.DurationMs);
        Assert.Equal(200, sample.Usage!.TotalTokens);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OnlyConfirmedCorrectionTimeoutRetainsFirstAnswer(bool acknowledged)
    {
        var state = State() with { PendingAutomaticRefresh = null, NavigationRefresh = null };
        var store = new Store(state);
        var clock = new Clock();
        var advisor = new Advisor(clock, n => n == 1
            ? new Recommendation("Original", [], "first", Advice: new(NextSteps: "1. Original")) { ReviewGaps = ["Check preparation"] }
            : acknowledged ? throw new InterruptedCorrectionTimeoutException() : throw new TimeoutException());
        var request = new ObservationEngine(store, advisor, clock)
            .AskAsync(state.CharacterId, ConversationHistory.UpdateAdviceQuestion, null, false, default);
        if (acknowledged)
        {
            Assert.True((await request).Applied);
            Assert.Contains("Original", store.State.Advice.NextSteps);
            Assert.Null(store.State.UncertainBatchId);
        }
        else
        {
            await Assert.ThrowsAsync<TimeoutException>(() => request);
            Assert.Equal(state.Advice, store.State.Advice);
            Assert.NotNull(store.State.UncertainBatchId);
        }
        Assert.Equal(2, advisor.Calls.Count);
        Assert.Single(store.State.AutomaticAttempts);
    }

    private static Recommendation Answer(CharacterState state, bool complete)
    {
        var start = new NavigationNode("start", "Start", 1455, .2, .3, Source);
        var board = new NavigationNode("board", "Exit", 1455, .5, .3, Source);
        var land = new NavigationNode("land", "Arrival", 9999, .2, .3, Source);
        var end = new NavigationNode("remote", "Remote destination", 9999, .5, .3, Source);
        NavigationEdge Road(NavigationNode a, NavigationNode b) => new(a.Id + b.Id, a.Id, b.Id, "Walk", 30, 0, "Any", [],
            [a.Position, b.Position], Source, "Sourced road", true, GeometryKind: "Road");
        var edges = new List<NavigationEdge> { Road(start, board), Road(land, end) };
        if (complete) edges.Add(new("cross", board.Id, land.Id, "Transition", 10, 0, "Any", [], [], Source, "Sourced crossing", true));
        var graph = new NavigationNetwork(SqliteKnowledgeStore.ClientKey(state)!, 9900, 20000, [start, board, land, end], edges,
            [new(1, end.Id)], [new("Roads", Source)], AdviceFingerprint: NavigationNetworks.Fingerprint(state.Advice.NextSteps),
            GoalFingerprint: NavigationNetworks.Goals(state));
        return new("Route reviewed.", graph.Sources, "fake", true, true,
            Advice: new(Navigation: complete ? "Repaired directions." : "Unconnected directions."), NavigationNetwork: graph);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OneRepairUsesTheCapturedPlanAndRetainsNewEventsWhileCountingItsOwnAttempt(bool automatic)
    {
        var captured = State(); var store = new Store(captured); var clock = new Clock();
        var advisor = new Advisor(clock, count => Answer(captured, count == 2));
        advisor.AfterFirst = () => store.State = store.State with { Version = store.State.Version + 1,
            PendingEvents = [new(captured.SessionId, new(5, "quest_accepted", "new", clock.Now), clock.Now)] };
        var engine = new ObservationEngine(store, advisor, clock); var work = new List<AdviceWorkKind>();
        engine.WorkStarted += (_, kind) => work.Add(kind);
        var receipt = await engine.AskAsync(captured.CharacterId, NavigationRequests.Question, null, automatic, default);
        Assert.Equal(2, advisor.Calls.Count); Assert.Equal(new[] { AdviceWorkKind.Navigation }, work);
        Assert.Equal(captured.Version, advisor.Calls[1].State.Version); Assert.Equal(captured.Advice.NextSteps, advisor.Calls[1].State.Advice.NextSteps);
        Assert.NotEqual(advisor.Calls[0].Update.BatchId, advisor.Calls[1].Update.BatchId);
        Assert.Contains("single bounded repair", advisor.Calls[1].Update.Question!);
        Assert.NotNull(advisor.Calls[1].State.NavigationNetwork); Assert.Empty(advisor.Calls[1].Update.Events);
        var input = NavigationRequests.Input(advisor.Calls[1].State, clock.Now);
        Assert.DoesNotContain("0.234567", input); Assert.DoesNotContain("0.345678", input);
        Assert.Equal("Repaired directions.", store.State.Advice.Navigation); Assert.True(receipt.Applied);
        Assert.Single(store.State.PendingEvents); Assert.Equal(5, store.State.PendingEvents[0].Event.Sequence);
        Assert.Equal(captured.AssessedAt, store.State.AssessedAt); Assert.Equal(captured.Advice.NextSteps, store.State.Advice.NextSteps);
        Assert.Equal(automatic ? 2 : 1, store.State.AutomaticAttempts.Count);
        Assert.Null(store.State.NavigationRefresh); Assert.Null(store.State.UncertainBatchId);
        Assert.False(NavigationRequests.NeedsRepair(captured, Answer(captured, true), clock.Now));
    }

    [Fact]
    public void AConnectedFlightWithoutDepartureRoadsStillRequiresTheBoundedRepair()
    {
        var state = State(); var answer = Answer(state, true); var graph = answer.NavigationNetwork!;
        graph = graph with { Edges = graph.Edges.Where(edge => edge.From != "start" || edge.Mode != "Walk").ToList() };
        var departure = graph.Nodes.Single(node => node.Id == "start");
        var landing = graph.Nodes.Single(node => node.Id == "land");
        graph = graph with { Edges = [..graph.Edges, new("flight", departure.Id, landing.Id, "Flight", 30, 100, "Any",
            ["flight:1", "flight:2"], [], Source, "Sourced flight")] };
        var report = NavigationRequests.Coverage(state with { NavigationNetwork = graph }, 10000)!;
        Assert.True(report.DepartureRoadMissing);
        Assert.Contains(report.DisconnectedStops, gap => gap.AdviceStep == 1 && gap.Reason.Contains("departure"));
        Assert.True(NavigationRequests.NeedsRepair(state, answer with { NavigationNetwork = graph }, 10000));
        var before = System.Text.Json.JsonSerializer.Serialize(state, Protocol.Json);
        NavigationRequests.Input(state with { NavigationNetwork = graph }, 10000);
        Assert.Equal(before, System.Text.Json.JsonSerializer.Serialize(state, Protocol.Json));
        Assert.Empty(state.AutomaticAttempts);
    }

    [Fact]
    public async Task ASecondGapDoesNotCreateAnUnboundedRepairOrAnotherAutomaticTicket()
    {
        var captured = State(); var store = new Store(captured); var clock = new Clock();
        var advisor = new Advisor(clock, _ => Answer(captured, false)); var engine = new ObservationEngine(store, advisor, clock);
        await engine.AskAsync(captured.CharacterId, NavigationRequests.Question, null, false, default);
        Assert.Equal(2, advisor.Calls.Count); Assert.True(NavigationRequests.NeedsRepair(store.State, Answer(captured, false), clock.Now));
        Assert.Null(store.State.NavigationRefresh); Assert.Null(AutomaticRefresh.Required(store.State, clock.Now + 600));
        Assert.Single(store.State.AutomaticAttempts);
    }

    [Fact]
    public async Task RepairCannotExceedTheExistingHourlyAutomaticBudget()
    {
        var captured = State() with { AutomaticAttempts = Enumerable.Repeat(9990L, 19).ToList() };
        var store = new Store(captured); var clock = new Clock(); var advisor = new Advisor(clock, _ => Answer(captured, false));
        await new ObservationEngine(store, advisor, clock).AskAsync(captured.CharacterId, NavigationRequests.Question, null, true, default);
        Assert.Single(advisor.Calls); Assert.Equal(20, store.State.AutomaticAttempts.Count);
        Assert.Null(store.State.NavigationRefresh); Assert.Null(AutomaticRefresh.Required(store.State, clock.Now + 600));
    }

    [Fact]
    public async Task SupersededGoalsDoNotSpendARepairAttemptOrReplaceTheCurrentPlan()
    {
        var captured = State(); var store = new Store(captured); var clock = new Clock(); var advisor = new Advisor(clock, _ => Answer(captured, false));
        advisor.AfterFirst = () => store.State = store.State with { PlayerNotes = [new("new-goal", clock.Now, "A newly selected goal")] };
        var receipt = await new ObservationEngine(store, advisor, clock).AskAsync(captured.CharacterId, NavigationRequests.Question, null, false, default);
        Assert.Single(advisor.Calls); Assert.False(receipt.Applied); Assert.Empty(store.State.AutomaticAttempts);
        Assert.Equal("Previous directions.", store.State.Advice.Navigation); Assert.Single(store.State.PlayerNotes);
    }

    [Fact]
    public async Task RepairFailureKeepsTheOriginalRequestUncertainAndPreservesEventsAndPreviousContent()
    {
        var captured = State(); var store = new Store(captured); var clock = new Clock();
        var advisor = new Advisor(clock, count => count == 1 ? Answer(captured, false) : throw new ProtocolException("Repair failed."));
        advisor.AfterFirst = () => store.State = store.State with { PendingEvents = [new(captured.SessionId, new(5, "quest_accepted", "new", clock.Now), clock.Now)] };
        await Assert.ThrowsAsync<ProtocolException>(() => new ObservationEngine(store, advisor, clock)
            .AskAsync(captured.CharacterId, NavigationRequests.Question, null, false, default));
        Assert.Equal(2, advisor.Calls.Count); Assert.Equal(advisor.Calls[0].Update.BatchId, store.State.UncertainBatchId);
        Assert.Equal("Previous directions.", store.State.Advice.Navigation); Assert.Single(store.State.PendingEvents);
        Assert.Single(store.State.AutomaticAttempts); Assert.NotNull(store.State.NavigationRefresh);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DisablingCharacterAfterFirstResponseCancelsTheJobBeforeItsRepair(bool automatic)
    {
        var captured = State(); var store = new Store(captured); var clock = new Clock();
        var advisor = new Advisor(clock, _ => Answer(captured, false)); var engine = new ObservationEngine(store, advisor, clock);
        advisor.AfterFirst = () => engine.SavePreferencesAsync(captured.CharacterId,
            captured.Preferences with { LlmRequestsEnabled = false }, default).GetAwaiter().GetResult();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => engine.AskAsync(captured.CharacterId,
            NavigationRequests.Question, null, automatic, default));
        Assert.Single(advisor.Calls); Assert.Equal(automatic ? 1 : 0, store.State.AutomaticAttempts.Count);
        Assert.False(store.State.Preferences.LlmRequestsEnabled); Assert.NotNull(store.State.UncertainBatchId);
        Assert.Equal(captured.Advice, store.State.Advice); Assert.NotNull(store.State.NavigationRefresh);
        Assert.False(ObservationEngine.AutomaticReady(store.State, clock.Now + 120, resumeInterrupted: true));
    }
}
