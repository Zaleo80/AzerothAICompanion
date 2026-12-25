using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Channels;
using AzerothAICompanion.Core;
using AzerothAICompanion.Bridge;
using Microsoft.Extensions.Logging.Abstractions;

namespace AzerothAICompanion.Tests;

public sealed class ParallelRequestTests
{
    private sealed class Clock : TimeProvider
    {
        public long Seconds { get; set; } = 10000;
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.FromUnixTimeSeconds(Seconds);
    }
    private sealed class Store(CharacterState state) : ICharacterStore
    {
        public CharacterState State { get; private set; } = state;
        public Task<CharacterState?> LoadAsync(string id, CancellationToken token) => Task.FromResult<CharacterState?>(State);
        public Task SaveAsync(CharacterState next, CancellationToken token) { State = next; return Task.CompletedTask; }
    }
    private sealed record Call(CharacterState State, ContextUpdate Update, TaskCompletionSource<Recommendation> Completion);
    private sealed class Advisor : IAdvisor
    {
        private readonly Channel<Call> calls = Channel.CreateUnbounded<Call>();
        public async Task<Recommendation> RecommendAsync(CharacterState state, ContextUpdate update, CancellationToken token)
        {
            var call = new Call(state, update, new(TaskCreationOptions.RunContinuationsAsynchronously));
            calls.Writer.TryWrite(call);
            return await call.Completion.Task.WaitAsync(token);
        }
        public Task<Call> NextAsync() => calls.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5));
    }
    private static CharacterState Initial() => new()
    {
        CharacterId = "fixture", SessionId = "session", Version = 2, AssessedVersion = 1,
        ConversationSchemaVersion = 1,
        Sections = ContextTests.Update().Sections,
        AssessedSections = ContextTests.Update().Sections,
        Telemetry = new("available", 9990, new() { ["mapId"] = 1453, ["zone"] = "Stormwind", ["x"] = .2, ["y"] = .4 }),
        PendingEvents = [new("session", new(1, "equipment_changed", "belt", 9900), 9900)],
        FirstPendingAt = 9900, LastPendingAt = 9900, AssessedAt = 9800,
        Advice = new(NextSteps: "Keep the active plan.", Navigation: "Keep this route."),
        Plan = new([new(1, "Active objective", "Objective", 1453, null, "Act", "Observed", [])], 9800),
        ProviderResponseId = "work-baseline", RequestsSinceRefresh = 2
    };

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task EachWindowOwnsItsPendingReplyAndRecovery(bool failFirst)
    {
        var store = new Store(Initial());
        var advisor = new Advisor();
        var engine = new ObservationEngine(store, advisor, new Clock());
        var first = engine.AskAsync("fixture", "First", null, false, default, chat: true);
        var one = await advisor.NextAsync();
        var secondId = (await engine.ChangeChatWindowAsync("fixture", new(ChatWindowAction.Create, "main"), default)).ActiveChatWindow;
        Assert.Null(store.State.ChatUncertainBatchId);
        await engine.ChangeChatWindowAsync("fixture", new(ChatWindowAction.Rename, "main", "Renamed"), default);
        await Assert.ThrowsAsync<ProtocolException>(() => engine.ChangeChatWindowAsync("fixture", new(ChatWindowAction.Close, "main"), default));
        var second = engine.AskAsync("fixture", "Second", null, false, default, chat: true);
        var two = await advisor.NextAsync();
        Assert.Equal("Chat", Assert.Single(two.Update.ConcurrentActivities!));
        Assert.Empty(two.State.Conversation);
        Assert.Single(two.State.ChatWindows);
        if (failFirst)
        {
            one.Completion.SetException(new TimeoutException());
            await Assert.ThrowsAsync<TimeoutException>(() => first);
        }
        else
        {
            one.Completion.SetResult(new("First result", [], "a"));
            await first;
        }
        Assert.Equal(secondId, store.State.ActiveChatWindow);
        Assert.Equal(two.Update.BatchId, store.State.ChatUncertainBatchId);
        Assert.Empty(store.State.Conversation);
        await engine.ChangeChatWindowAsync("fixture", new(ChatWindowAction.Select, "main"), default);
        two.Completion.SetResult(new("Second result", [], "b"));
        await second;
        Assert.Equal("main", store.State.ActiveChatWindow);
        Assert.Equal("Renamed", store.State.ChatWindows.First().Name);
        Assert.Equal(failFirst ? one.Update.BatchId : null, store.State.ChatUncertainBatchId);
        if (!failFirst) Assert.Equal("First result", Assert.Single(store.State.Conversation).Answer);
        var restored = await engine.ChangeChatWindowAsync("fixture", new(ChatWindowAction.Select, secondId), default);
        Assert.Null(restored.ChatUncertainBatchId);
        Assert.Equal("Second result", Assert.Single(restored.Conversation).Answer);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NavigationAndAdviceCanOverlapWithoutApplyingObsoleteDirections(bool navigationFirst)
    {
        var store = new Store(Initial());
        var advisor = new Advisor();
        var engine = new ObservationEngine(store, advisor, new Clock());
        Task<Receipt> Start(bool navigation) => engine.AskAsync("fixture", navigation ? NavigationRequests.Question
            : ConversationHistory.UpdateAdviceQuestion, null, false, default);
        var first = Start(navigationFirst);
        var one = await advisor.NextAsync();
        var second = Start(!navigationFirst);
        var two = await advisor.NextAsync();
        Assert.Equal(navigationFirst ? "Navigation" : "Advice", Assert.Single(two.Update.ConcurrentActivities!));
        var (advice, nav) = navigationFirst ? (two, one) : (one, two);
        Assert.Equal(advice.Update.BatchId, store.State.UncertainBatchId);
        Assert.Equal(nav.Update.BatchId, store.State.ConcurrentNavigationBatchId);
        advice.Completion.SetResult(new("New advice", [], "a", Advice: new(NextSteps: "Follow a new plan.")));
        await (navigationFirst ? second : first);
        Assert.Equal(nav.Update.BatchId, store.State.UncertainBatchId);
        nav.Completion.SetResult(new("Old directions", [], "n", Advice: new(Navigation: "Obsolete.")));
        Assert.False((await (navigationFirst ? first : second)).Applied);
        Assert.Equal("Follow a new plan.", store.State.Advice.NextSteps);
        Assert.NotEqual("Obsolete.", store.State.Advice.Navigation);
        Assert.Null(store.State.UncertainBatchId);
        Assert.Null(store.State.ConcurrentNavigationBatchId);
    }

    [Fact]
    public async Task NavigationCompletingFirstLeavesAdviceAndItsEventsPending()
    {
        var store = new Store(Initial());
        var advisor = new Advisor();
        var engine = new ObservationEngine(store, advisor, new Clock());
        var navigation = engine.AskAsync("fixture", NavigationRequests.Question, null, false, default);
        var nav = await advisor.NextAsync();
        var advice = engine.AskAsync("fixture", ConversationHistory.UpdateAdviceQuestion, null, false, default);
        var work = await advisor.NextAsync();
        nav.Completion.SetResult(new("Directions", [], "n", Advice: new(Navigation: "Travel")));
        Assert.True((await navigation).Applied);
        Assert.Equal(work.Update.BatchId, store.State.UncertainBatchId);
        Assert.Null(store.State.ConcurrentNavigationBatchId);
        Assert.Single(store.State.PendingEvents);
        work.Completion.SetResult(new("Advice", [], "a", Advice: new(NextSteps: "New plan")));
        Assert.True((await advice).Applied);
        Assert.Empty(store.State.PendingEvents);
        Assert.Null(store.State.UncertainBatchId);
    }

    [Fact]
    public async Task AcceptedOfferUsesDisplayedGapAndPreservesSuggestionIdentities()
    {
        var state = Initial() with { Advice = new(NextSteps: "1. Prepare\n2. Depart\n3. Return") };
        var baseline = NextStepChecklist.Current(state, 10000);
        var store = new Store(state);
        var advisor = new Advisor();
        var engine = new ObservationEngine(store, advisor, new Clock());
        const string offer = "Would you like me to add it to your next steps?";
        if (EngineFixture.Official)
        {
            Assert.Contains(offer, EngineFixture.Prompt("chat"));
        }
        var question = engine.AskAsync("fixture", "Can I visit after departure?", null, false, default, chat: true);
        (await advisor.NextAsync()).Completion.SetResult(new("Yes. " + offer, [], "offer"));
        Assert.Contains(offer, (await question).Text);
        Assert.Empty(store.State.RequestedSteps);
        var acceptance = engine.AskAsync("fixture", "Yes", null, false, default, chat: true);
        var call = await advisor.NextAsync();
        Assert.Contains(offer, ConversationHistory.ManualProviderContext(call.State).Last().Answer);
        var edit = new StepEdit("Add", "", "Visit", "Yes", false, "", 0, "Objective", 2);
        call.Completion.SetResult(new("Visit after departure.", [], "accepted") { StepEdits = [edit] });
        Assert.Contains("3. Visit", (await acceptance).Text);
        var added = store.State;
        Assert.Equal(state.Advice, added.Advice);
        Assert.Single(added.PendingEvents);
        var again = JsonSerializer.Deserialize<CharacterState>(JsonSerializer.Serialize(added, Protocol.Json), Protocol.Json)!;
        Assert.Equal("1. Prepare\n2. Depart\n3. Visit\n4. Return", RequestedSteps.Text(again));
        var second = RequestedSteps.Apply(again, again, "Yes", [edit with { Text = "Buy supplies", AfterStep = 1 },
            edit with { Text = "Rest", AfterStep = 3 }], null, 10002).State;
        Assert.Equal("1. Prepare\n2. Buy supplies\n3. Depart\n4. Visit\n5. Rest\n6. Return", RequestedSteps.Text(second));
        var checks = NextStepChecklist.Current(second, 10002);
        Assert.Equal(baseline.Select(c => c.Key), new[] { checks[0].Key, checks[2].Key, checks[5].Key });
        var completed = NextStepChecklist.Set(second, checks[3].Key, true, 10003);
        Assert.Equal("1. Prepare\n2. Buy supplies\n3. Depart\n4. Rest\n5. Return", RequestedSteps.Text(completed));
        Assert.Same(state, RequestedSteps.Apply(state, state, "Yes", [edit with { AfterStep = 4 }], null, 10001).State);
        Assert.Same(added, RequestedSteps.Apply(added, state, "Yes", [edit], null, 10002).State);
    }

    [Fact]
    public async Task RequestedStepSurvivesConcurrentAdviceAndReloadAndRoutesBeforeSuggestions()
    {
        var initial = Initial() with { Preferences = new() { MaximumNextSteps = 1 } };
        var store = new Store(initial);
        var advisor = new Advisor();
        var clock = new Clock();
        var engine = new ObservationEngine(store, advisor, clock);
        var work = engine.AskAsync("fixture", "Assess", null, false, default);
        var assessment = await advisor.NextAsync();
        const string question = "Mark it and put that on my next steps";
        var chat = engine.AskAsync("fixture", question, null, false, default, chat: true);
        var call = await advisor.NextAsync();
        var pin = new MapPoi("merchant", 1453, "Merchant", "Vendor", .3, .5, "Research",
            "https://example.com/merchant") { ItineraryKey = "stop" };
        call.Completion.SetResult(new("Here.", [new("Source", pin.SourceUrl!)], "chat", WebResearchPerformed: true,
            MapPins: [pin]) { StepEdits = [new("Add", "", "Visit [Merchant]", question, true, "stop", 0, "Objective")] });
        Assert.Contains("Added to Next steps", (await chat).Text);
        var request = Assert.Single(store.State.RequestedSteps);
        Assert.Single(store.State.PendingEvents);
        Assert.Equal(1, Assert.Single(LocalNavigationPlanner.Destinations(store.State, clock.Seconds)).AdviceStep);
        assessment.Completion.SetResult(new("Advice", [], "work", Advice: new(NextSteps: "1. Check equipment")));
        await work;
        var saved = JsonSerializer.Deserialize<CharacterState>(JsonSerializer.Serialize(store.State, Protocol.Json), Protocol.Json)!;
        var checks = NextStepChecklist.Current(saved, clock.Seconds);
        Assert.Equal(new[] { "Visit [Merchant]", "Check equipment" }, checks.Select(c => c.Text));
        Assert.Equal(request.Id, checks[0].Key);
        Assert.Equal("Merchant", Assert.Single(LocalNavigationPlanner.Destinations(saved, clock.Seconds)).Name);
        var between = saved with { Advice = new(NextSteps: "1. Prepare\n2. Return"),
            RequestedSteps = [request with { AfterSuggested = 1 }] };
        // An unresolved earlier travel step must still block the route to a requested stop.
        Assert.Empty(LocalNavigationPlanner.Destinations(between, clock.Seconds));
        var first = NextStepChecklist.Current(between, clock.Seconds)[0];
        between = NextStepChecklist.Set(between, first.Key, true, clock.Seconds);
        Assert.Equal(2, Assert.Single(LocalNavigationPlanner.Destinations(between, clock.Seconds)).AdviceStep);
        Assert.Equal(2, MainAdvice.StepNumbers(between)[request.Destination!.Location.Id]);
        Assert.Empty(LocalNavigationPlanner.Destinations(saved, clock.Seconds + 8 * 86400));
        Assert.Single(saved.RequestedSteps);
        await engine.SetNextStepCompleteAsync("fixture", request.Id, true, default);
        Assert.Empty(store.State.RequestedSteps);
        Assert.Empty(LocalNavigationPlanner.Destinations(store.State, clock.Seconds));
        Assert.Equal(checks[1].Key, Assert.Single(NextStepChecklist.Current(store.State, clock.Seconds)).Key);
        Assert.Single(store.State.ChatMapReferences);
    }

    [Fact]
    public async Task ChatProviderUsesNarrowStepEditsAndAssessmentCanGroundAnUnresolvedRequest()
    {
        var state = Initial();
        const string question = "Add that errand to my next steps";
        var rpc = new ChatGptAdvisorTests.FakeRpc { Response = """
            {"text":"I can help.","sources":[],"stepEdits":[{"action":"Add","id":"","text":"Visit the market",
            "sourceQuote":"Add that errand to my next steps","requiresDestination":true,"pinKey":"","questId":0,"phase":"Objective"}]}
            """ };
        var answer = await new ChatGptAdvisor(rpc,"fixture","fixture").RecommendAsync(state,
            ContextTests.Update() with { CharacterId = state.CharacterId, Purpose = RequestPurpose.Chat, Question = question }, default);
        Assert.Single(answer.StepEdits);
        var added = RequestedSteps.Apply(state, state, question, answer.StepEdits, null, 10000).State;
        var step = Assert.Single(added.RequestedSteps);
        Assert.Null(step.Destination);
        var pin = new MapPoi("market", 1455, "Market", "Vendor", .45, .55, "Research",
            "https://example.com/market") { ItineraryKey = step.Id };
        var sourced = new Recommendation("Assessment", [new("Market",pin.SourceUrl!)], "work",
            WebResearchPerformed:true, MapPins:[pin]);
        Assert.Null(RequestedSteps.BindMissing(added, added, sourced with { WebResearchPerformed = false }, 10002).Single().Destination);
        Assert.Null(RequestedSteps.BindMissing(added, added, sourced with { Sources = [] }, 10002).Single().Destination);
        Assert.Null(RequestedSteps.BindMissing(added, added, sourced with { MapPins = [pin with { MapId = 1_000_000_001 }] }, 10002).Single().Destination);
        var grounded = added with { RequestedSteps = RequestedSteps.BindMissing(added, added, sourced, 10002) };
        Assert.Equal(NavigationMapScope.CrossMap, NavigationScope.For(grounded, 10002));
        Assert.Equal("Market", Assert.Single(LocalNavigationPlanner.Destinations(grounded, 10002)).Name);
        var store = new Store(grounded);
        var engine = new ObservationEngine(store, new Advisor(), new Clock { Seconds = 10003 });
        await engine.CancelRequestedStepAsync("fixture", step.Id, default);
        Assert.Empty(store.State.RequestedSteps);
        Assert.Empty(LocalNavigationPlanner.Destinations(store.State, 10003));
        Assert.Single(store.State.PendingEvents);
    }

    [Fact]
    public void RequestedQuestRequiresPostRequestPhaseProof()
    {
        var state = Initial();
        const string question = "Add the hand-in";
        var edit = new StepEdit("Add", "", "Deliver the parcel", question, true, "", 42, "TurnIn");
        var added = RequestedSteps.Apply(state, state, question, [edit], null, 10000).State;
        var before = added with { History = [new("session", new(1, "quest_turned_in", "42", 9999))] };
        Assert.Single(NextStepChecklist.Refresh(before, 10001).RequestedSteps);
        var after = before with { History = [new("session", new(2, "quest_turned_in", "42", 10002))] };
        var refreshed = NextStepChecklist.Refresh(after, 10003);
        Assert.Empty(refreshed.RequestedSteps);
        Assert.Contains(refreshed.NextStepChecks, check => check.CompletionSource == "Observed");
    }

    [Fact]
    public void RequestedStepsRequireCurrentQuoteAndOwnedIdentityAndCanBeCancelled()
    {
        var state = Initial() with { Advice = new(NextSteps: "1. Existing task") };
        var original = Assert.Single(NextStepChecklist.Current(state, 10000));
        state = NextStepChecklist.Set(state, original.Key, true, 10000);
        const string question = "Add this task";
        var edit = new StepEdit("Add", "", "Do a task", question, false, "", 0, "Objective");
        Assert.Empty(RequestedSteps.Apply(state, state, "Just a question", [edit], [], 10000).State.RequestedSteps);
        var added = RequestedSteps.Apply(state, state, question, [edit, edit], [], 10000).State;
        var step = Assert.Single(added.RequestedSteps);
        Assert.Equal(10000, NextStepChecklist.Current(added, 10000)[1].CompletedAt);
        var cancel = edit with { Action = "Cancel", Id = step.Id, Text = "", SourceQuote = "Cancel it" };
        Assert.Single(RequestedSteps.Apply(added, state, "Cancel it", [cancel], [], 10001).State.RequestedSteps);
        var removed = RequestedSteps.Apply(added, added, "Cancel it", [cancel], [], 10001).State;
        Assert.Empty(removed.RequestedSteps);
        Assert.Equal(original.Key, Assert.Single(NextStepChecklist.Current(removed, 10001)).Key);
        Assert.Same(state.Preferences, removed.Preferences);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task ChatAndWorkCompleteInEitherOrderWithoutReplacingEachOthersState(bool navigation, bool chatFirst)
    {
        var store = new Store(Initial()); var advisor = new Advisor(); var clock = new Clock();
        var engine = new ObservationEngine(store, advisor, clock);
        var work = engine.AskAsync("fixture", navigation ? NavigationRequests.Question : "Assess", null, false, default);
        var workCall = await advisor.NextAsync();
        // A later import must be visible to Chat and remain pending after the older assessment.
        await store.SaveAsync(store.State with { Version = 3, PendingEvents = [.. store.State.PendingEvents,
            new("session", new(2, "level_changed", "level", 9999), 9999)], LastPendingAt = 9999 }, default);
        var chat = engine.AskAsync("fixture", "Show the trainer on the map", null, false, default, chat: true,
            location: new(VisualLocationPacket.HashCharacter("fixture"), 1453, .61, .72, null, 10000, 1));
        var chatCall = await advisor.NextAsync();
        Assert.Equal(3, chatCall.State.Version);
        Assert.Equal(RequestPurpose.Chat, chatCall.Update.Purpose);
        Assert.Equal(.61, chatCall.Update.ChatLocation!.X);
        Assert.Equal(1453, chatCall.Update.ChatLocation.MapId);
        Assert.Null(workCall.Update.ChatLocation);
        await Assert.ThrowsAsync<ProviderRejectedException>(() => engine.AskAsync("fixture", "Duplicate", null, false, default, chat: true));
        await Assert.ThrowsAsync<ProviderRejectedException>(() => engine.AskAsync("fixture", navigation ? NavigationRequests.Question : "Duplicate", null, false, default));
        await Assert.ThrowsAsync<ProviderRejectedException>(() => engine.RecoverAsync("fixture", default));

        var pin = new MapPoi("trainer", 1453, "Sourced trainer", "Trainer", .3, .5, "Research", "https://example.com/trainer", NextStep: true);
        void CompleteChat() => chatCall.Completion.SetResult(new("Chat's own answer", [new("Trainer", pin.SourceUrl!)], "chat-response", true, true,
            new(NextSteps: "Must never replace the plan", Navigation: "Must never replace the route"), [pin], PlannedQuestIds: [999]));
        void CompleteWork() => workCall.Completion.SetResult(new("Work's own answer", [], "work-response", true,
            Advice: new(NextSteps: "Updated plan", Navigation: "Updated route"), MapPins: [], PlannedQuestIds: [2]));
        if (chatFirst)
        {
            var retainedPlan = store.State.Plan;
            CompleteChat(); await chat;
            Assert.Equal("Keep the active plan.", store.State.Advice.NextSteps);
            Assert.Same(retainedPlan, store.State.Plan);
            Assert.Equal(2, store.State.PendingEvents.Count);
            Assert.Equal(workCall.Update.BatchId, store.State.UncertainBatchId);
            Assert.Equal("work-baseline", store.State.ProviderResponseId);
            CompleteWork(); await work;
        }
        else
        {
            CompleteWork(); await work;
            Assert.Equal(chatCall.Update.BatchId, store.State.ChatUncertainBatchId);
            CompleteChat(); await chat;
        }
        Assert.Equal("Chat's own answer", (await chat).Text);
        Assert.Equal("Work's own answer", (await work).Text);
        Assert.Equal(navigation ? "Keep the active plan." : "Updated plan", store.State.Advice.NextSteps);
        Assert.Equal("Keep this route.", store.State.Advice.Navigation);
        Assert.Equal("Updated route", Assert.Single(store.State.BackgroundConversation).Advice!.Navigation);
        Assert.Equal("work-response", store.State.ProviderResponseId);
        Assert.Equal(navigation ? 9800 : 10000, store.State.AssessedAt);
        Assert.Equal(navigation ? 2 : 1, store.State.PendingEvents.Count);
        Assert.Contains(store.State.PendingEvents, entry => entry.Event.Sequence == 2);
        Assert.Null(store.State.UncertainBatchId); Assert.Null(store.State.ChatUncertainBatchId);
        Assert.Equal("Show the trainer on the map", Assert.Single(store.State.Conversation).Question);
        Assert.Single(store.State.BackgroundConversation); Assert.Equal(2, store.State.Receipts.Count);
        Assert.False(Assert.Single(store.State.ChatMapPins).NextStep);
        Assert.Contains(ResearchMapPins.Resolve(store.State, clock.Seconds), point => point.Id == "trainer");
        Assert.Empty(store.State.AdviceMapPins);
        Assert.DoesNotContain(999, store.State.PreferredObjectiveOrder);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task FailureUncertaintyIsRetainedAcrossRestartAndIsNotClearedByTheOtherLane(bool failChat)
    {
        var store = new Store(Initial()); var advisor = new Advisor();
        var engine = new ObservationEngine(store, advisor, new Clock());
        var work = engine.AskAsync("fixture", "Assess", null, false, default);
        var workCall = await advisor.NextAsync();
        var chat = engine.AskAsync("fixture", "Question", null, false, default, chat: true);
        var chatCall = await advisor.NextAsync();
        var failed = failChat ? chatCall : workCall;
        failed.Completion.SetException(new IOException("Test interruption"));
        await Assert.ThrowsAsync<IOException>(() => failChat ? chat : work);
        await Assert.ThrowsAsync<ProviderRejectedException>(() => engine.RecoverAsync("fixture", default));
        (failChat ? workCall : chatCall).Completion.SetResult(new("Other lane succeeded", [], "other", Advice: new(NextSteps: "Updated")));
        await (failChat ? work : chat);
        var restarted = new ObservationEngine(store, advisor, new Clock());
        Assert.Equal(failed.Update.BatchId, failChat ? store.State.ChatUncertainBatchId : store.State.UncertainBatchId);
        await Assert.ThrowsAsync<ProviderRejectedException>(() => restarted.AskAsync("fixture", "Retry", null, false, default, chat: failChat));
        await restarted.RecoverAsync("fixture", default);
        Assert.Null(store.State.ChatUncertainBatchId); Assert.Null(store.State.UncertainBatchId);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GoalsSavedInChatInvalidateOlderAdviceOrNavigationWithoutLosingPendingEvents(bool navigation)
    {
        var store = new Store(Initial()); var advisor = new Advisor();
        var engine = new ObservationEngine(store, advisor, new Clock());
        var work = engine.AskAsync("fixture", navigation ? NavigationRequests.Question : "Assess", null, false, default);
        var workCall = await advisor.NextAsync();
        var chat = engine.AskAsync("fixture", "Save this goal", "A newer player goal", false, default, chat: true);
        var chatCall = await advisor.NextAsync();
        chatCall.Completion.SetResult(new("Goal saved", [], "chat")); await chat;
        workCall.Completion.SetResult(new("Older work", [], "stale", Advice: new(NextSteps: "Stale plan", Navigation: "Stale route")));
        Assert.False((await work).Applied);
        Assert.Equal("Keep the active plan.", store.State.Advice.NextSteps);
        Assert.Equal("Keep this route.", store.State.Advice.Navigation);
        Assert.Equal(9800, store.State.AssessedAt);
        Assert.Single(store.State.PendingEvents);
        Assert.Equal("A newer player goal", Assert.Single(store.State.PlayerNotes).Text);
        Assert.Null(store.State.ProviderResponseId);
        Assert.Null(store.State.UncertainBatchId);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LocationFallsBackToSavedDataForExpiredOrOtherCharacterPackets(bool wrongCharacter)
    {
        var state = Initial();
        var packet = new VisualLocationPacket(VisualLocationPacket.HashCharacter(wrongCharacter ? "other" : "fixture"),
            1455, .99, .88, null, wrongCharacter ? 10000 : 9990, 1);
        var location = ChatLocationContext.From(state, packet, 10000);
        Assert.Equal(1453, location.MapId); Assert.Equal(.2, location.X); Assert.Equal(9990, location.ObservedAt);
        Assert.Contains("Saved", location.Source);
        var newer = state with { Sections = new(state.Sections) { ["zone"] = new("available", 9999,
            new() { ["mapId"] = 1455, ["zone"] = "Ironforge" }) } };
        var moved = ChatLocationContext.From(newer, null, 10000);
        Assert.Equal(1455, moved.MapId); Assert.Null(moved.X); Assert.Null(moved.Y);
    }

    [Fact]
    public async Task DesktopWorkerRunsAndDrainsBothLanesAndPublishesTheLatestPersistentState()
    {
        var directory = Path.Combine(Path.GetTempPath(), "AzerothAICompanion-parallel-" + Guid.NewGuid());
        try
        {
            var store = new SqliteCharacterStore(directory); await store.SaveAsync(Initial(), default);
            var advisor = new Advisor(); var engine = new ObservationEngine(store, advisor, new Clock());
            using var worker = new BridgeWorker(new(new BridgeSettings { StateDirectory = directory }), store, engine, NullLogger<BridgeWorker>.Instance);
            var work = worker.AskAsync("fixture", "Assess", null, false, default);
            var workCall = await advisor.NextAsync();
            var chat = worker.AskAsync("fixture", "Trainer?", null, false, default, chat: true);
            var chatCall = await advisor.NextAsync();
            Assert.True(worker.WorkBusy); Assert.True(worker.ChatBusy); Assert.True(worker.Busy);
            Assert.Equal(workCall.Update.BatchId, worker.Characters["fixture"].UncertainBatchId);
            Assert.Equal(chatCall.Update.BatchId, worker.Characters["fixture"].ChatUncertainBatchId);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await worker.StopAsync(timeout.Token);
            await Assert.ThrowsAsync<ProviderRejectedException>(() => work);
            await Assert.ThrowsAsync<ProviderRejectedException>(() => chat);
            Assert.False(worker.Busy);
            var restarted = await new SqliteCharacterStore(directory).LoadAsync("fixture", default);
            Assert.Equal(workCall.Update.BatchId, restarted!.UncertainBatchId);
            Assert.Equal(chatCall.Update.BatchId, restarted.ChatUncertainBatchId);
            Assert.Equal(JsonSerializer.Serialize(restarted, Protocol.Json), JsonSerializer.Serialize(worker.Characters["fixture"], Protocol.Json));
            Assert.Single(restarted.PendingEvents); Assert.Empty(restarted.Conversation);
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, true); }
    }

    private sealed class Rpc : ICodexRpc
    {
        public readonly CodexNotifications Router = new();
        public ConcurrentQueue<(string Method, JsonNode Input)> Calls { get; } = new();
        public Channel<(string Thread, string Turn)> Turns { get; } = Channel.CreateUnbounded<(string, string)>();
        public bool Immediate { get; init; }
        private int threads, turns;
        private readonly ConcurrentDictionary<string, JsonNode> turnRequests = new();
        public Task<JsonObject> RequestAsync(string method, object parameters, CancellationToken token)
        {
            var input = JsonSerializer.SerializeToNode(parameters, Protocol.Json)!;
            Calls.Enqueue((method, input));
            if (method == "account/read") return Task.FromResult(new JsonObject { ["account"] = new JsonObject { ["type"] = "chatgpt" } });
            if (method == "thread/start") return Task.FromResult(new JsonObject { ["thread"] = new JsonObject { ["id"] = "thread-" + Interlocked.Increment(ref threads) } });
            var thread = input["threadId"]!.GetValue<string>(); var turn = "turn-" + Interlocked.Increment(ref turns);
            turnRequests[turn] = input;
            Turns.Writer.TryWrite((thread, turn));
            if (Immediate) Complete(thread, turn, "Immediate answer", false);
            return Task.FromResult(new JsonObject { ["turn"] = new JsonObject { ["id"] = turn } });
        }
        public CodexNotificationSubscription SubscribeNotifications(string threadId) => Router.Subscribe(threadId);
        public IAsyncEnumerable<JsonObject> Notifications(CancellationToken token) => throw new InvalidOperationException("Shared stream must not be used.");
        public void Complete(string thread, string turn, string text, bool search, bool pin = false, bool manual = false)
        {
            void Item(string type, string? content = null) => Router.Publish(new() { ["method"] = "item/completed", ["params"] = new JsonObject
            { ["threadId"] = thread, ["turnId"] = turn, ["item"] = new JsonObject { ["type"] = type, ["text"] = content,
                ["results"] = type == "webSearch" ? new JsonArray(new JsonObject { ["url"] = "https://example.com" }) : null } } });
            if (search) Item("webSearch");
            var answer = JsonSerializer.SerializeToNode(new { text, replaceMapPins = pin,
                mapPins = pin ? new[] { new { mapId = 1453, name = "Trainer", category = "Trainer", x = .3, y = .4, sourceUrl = "https://example.com" } } : [],
                sources = search ? new[] { new { title = "Source", url = "https://example.com" } } : [] })!.AsObject();
            if (!manual) { answer["questAdvice"] = ""; answer["professionAdvice"] = ""; answer["gearAdvice"] = ""; }
            Item("agentMessage", ChatGptAdvisorTests.CompleteStrategicResponse(answer.ToJsonString(), turnRequests[turn]));
            Router.Publish(new() { ["method"] = "turn/completed", ["params"] = new JsonObject
            { ["threadId"] = thread, ["turn"] = new JsonObject { ["id"] = turn, ["status"] = "completed" } } });
        }
    }

    [Fact]
    public async Task ConcurrentProviderRepliesSearchEvidenceAndLocationAreRoutedToTheCorrectRequest()
    {
        var rpc = new Rpc(); var advisor = new ChatGptAdvisor(rpc, "fixture", "fixture");
        var state = Initial() with { Conversation = [new("Manual question", "Manual answer", Purpose: RequestPurpose.Chat)],
            BackgroundConversation = [new("Internal work", "Internal result", Purpose: RequestPurpose.Assessment)] };
        var workUpdate = ContextTests.Update() with { CharacterId = "fixture" };
        var work = advisor.RecommendAsync(state, workUpdate, default);
        var workTurn = await rpc.Turns.Reader.ReadAsync();
        var chat = advisor.RecommendAsync(state, workUpdate with { Purpose = RequestPurpose.Chat,
            ConcurrentActivities = ["Advice"], ChatLocation = ChatLocationContext.From(state, null, 10000), Question = "Trainer?" }, default);
        var chatTurn = await rpc.Turns.Reader.ReadAsync();
        Assert.NotEqual(workTurn.Thread, chatTurn.Thread);
        rpc.Complete(chatTurn.Thread, chatTurn.Turn, "Chat answer", true, pin: true, manual: true);
        Assert.True((await chat.WaitAsync(TimeSpan.FromSeconds(5))).WebResearchPerformed);
        Assert.Equal("Trainer", Assert.Single((await chat).MapPins!).Name);
        Assert.Null((await chat).Advice); Assert.Null((await chat).NavigationNetwork);
        Assert.False(work.IsCompleted);
        rpc.Complete(workTurn.Thread, workTurn.Turn, "Work answer", false);
        Assert.False((await work.WaitAsync(TimeSpan.FromSeconds(5))).WebResearchPerformed);
        Assert.Equal("Work answer", (await work).Text); Assert.Equal("Chat answer", (await chat).Text);
        var payloads = rpc.Calls.Where(call => call.Method == "turn/start").Select(call =>
            JsonNode.Parse(call.Input["input"]![0]!["text"]!.GetValue<string>())!).ToList();
        Assert.Null(payloads[0]["currentLocation"]);
        Assert.Equal("Advice", payloads[1]["otherRequestsInProgressAtCapture"]![0]!.GetValue<string>());
        Assert.Equal(.2, payloads[1]["currentLocation"]!["x"]!.GetValue<double>());
        Assert.Equal(1453, payloads[1]["currentLocation"]!["mapId"]!.GetValue<int>());
        Assert.NotNull(payloads[1]["sections"]!["character"]);
        Assert.Equal("Manual question", payloads[1]["recentConversation"]![0]!["question"]!.GetValue<string>());
        Assert.DoesNotContain("Internal work", payloads[1]["recentConversation"]!.ToJsonString());
        Assert.Equal("Internal work", payloads[0]["recentConversation"]![0]!["question"]!.GetValue<string>());
        Assert.DoesNotContain("Manual question", payloads[0]["recentConversation"]!.ToJsonString());
        Assert.Equal(state.Advice.NextSteps, payloads[1]["currentAdvice"]!["nextSteps"]!.GetValue<string>());
        Assert.Equal(state.Advice.Navigation, payloads[1]["currentAdvice"]!["navigation"]!.GetValue<string>());
        var chatSchema = rpc.Calls.Where(call => call.Method == "turn/start").Skip(1).First().Input["outputSchema"]!["properties"]!;
        Assert.NotNull(chatSchema["stepEdits"]); Assert.NotNull(chatSchema["mapPins"]); Assert.NotNull(chatSchema["text"]);
        Assert.NotNull(chatSchema["stepEdits"]!["items"]!["properties"]!["afterStep"]);
        Assert.Null(chatSchema["nextSteps"]); Assert.Null(chatSchema["navigationNetwork"]); Assert.Null(chatSchema["planQuestIds"]);
        var continued = advisor.RecommendAsync(state with { ProviderResponseId = (await work).ProviderResponseId },
            workUpdate with { Type = "delta", BaseVersion = workUpdate.SnapshotVersion }, default);
        var continuedTurn = await rpc.Turns.Reader.ReadAsync();
        Assert.Equal(workTurn.Thread, continuedTurn.Thread);
        rpc.Complete(continuedTurn.Thread, continuedTurn.Turn, "Continued", false); await continued;
    }

    [Fact]
    public async Task ChatMapAnnotationsRemainAvailableWhenPathfindingIsDisabled()
    {
        var rpc = new Rpc();
        var advisor = new ChatGptAdvisor(rpc, "fixture", "fixture", [new(1453, "Fixture map", Edition: "Forever")]);
        var state = Initial() with { NavigationOptions = new(Enabled: false) };
        var task = advisor.RecommendAsync(state, ContextTests.Update() with { CharacterId = state.CharacterId, Purpose = RequestPurpose.Chat }, default);
        var turn = await rpc.Turns.Reader.ReadAsync();
        rpc.Complete(turn.Thread, turn.Turn, "Map marker answer", true, pin: true, manual: true);
        Assert.Single((await task.WaitAsync(TimeSpan.FromSeconds(5))).MapPins!);
        var instructions = rpc.Calls.Single(call => call.Method == "thread/start").Input["baseInstructions"]!.GetValue<string>();
        if (EngineFixture.Official)
        {
            Assert.Contains("game_data_query", instructions);
        }
        Assert.DoesNotContain("Begin nextSteps with THREE", instructions);
        var properties = rpc.Calls.Single(call => call.Method == "turn/start").Input["outputSchema"]!["properties"]!;
        Assert.NotNull(properties["mapPins"]); Assert.Null(properties["navigationNetwork"]); Assert.Null(properties["questAdvice"]);
    }

    [Fact]
    public async Task ProviderSubscriptionReceivesCompletionBeforeTurnStartReturns()
    {
        var rpc = new Rpc { Immediate = true };
        var answer = await new ChatGptAdvisor(rpc, "fixture", "fixture").RecommendAsync(Initial(), ContextTests.Update() with { CharacterId = "fixture" }, default)
            .WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("Immediate answer", answer.Text);
    }

    [Fact]
    public async Task OnlyNonemptyOutputForItsOwnThreadSignalsProgressWithoutPartialContent()
    {
        var router = new CodexNotifications();
        using var sub = router.Subscribe("first");
        void Send(string thread, string? turn, string text) => router.PublishTurnEvent(new()
        {
            ["method"] = "item/agentMessage/delta",
            ["params"] = new JsonObject { ["threadId"] = thread, ["turnId"] = turn, ["delta"] = text }
        });
        Send("other", "active", "other output");
        Send("first", null, "unowned");
        Send("first", "active", "");
        Send("first", "active", "unfinished");
        router.Complete();
        var notices = new List<JsonObject>();
        await foreach (var notice in sub.ReadAllAsync(default)) notices.Add(notice);
        var only = Assert.Single(notices);
        Assert.Equal(CodexNotifications.OutputProgress, only["method"]!.ToString());
        Assert.Equal("active", only["params"]!["turnId"]!.ToString());
        Assert.DoesNotContain("unfinished", only.ToJsonString());
        Assert.Null(only["params"]!["delta"]);
    }

    [Fact]
    public async Task StreamedProgressKeepsOnlyTheOwningTurnAliveUntilTheCompleteAnswerArrives()
    {
        var rpc = new Rpc();
        var traffic = new List<LlmCommunication>();
        var advisor = new ChatGptAdvisor(rpc, "fixture", "fixture", reportCommunication: traffic.Add)
            { NotificationIdleTimeout = TimeSpan.FromSeconds(1), TurnLimit = TimeSpan.FromSeconds(1),
                AdviceWritingGrace = TimeSpan.FromSeconds(1) };
        var task = advisor.RecommendAsync(Initial(), ContextTests.Update() with { CharacterId = "fixture" }, default);
        var (thread, turn) = await rpc.Turns.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5));
        for (var i = 0; i < 6; i++)
        {
            await Task.Delay(225);
            foreach (var id in new[] { "other", turn })
                rpc.Router.PublishTurnEvent(new() { ["method"] = "item/agentMessage/delta", ["params"] = new JsonObject
                    { ["threadId"] = thread, ["turnId"] = id, ["delta"] = "unfinished draft" } });
        }
        Assert.False(task.IsCompleted);
        rpc.Complete(thread, turn, "Finished answer", false);
        Assert.Equal("Finished answer", (await task.WaitAsync(TimeSpan.FromSeconds(5))).Text);
        Assert.DoesNotContain(traffic, e => e.Detail.Contains("unfinished draft", StringComparison.Ordinal));
        var outcome = JsonNode.Parse(Assert.Single(traffic, e => e.Stage == "Request outcome").Detail)!;
        Assert.Equal(6, outcome["outputUpdates"]!.GetValue<int>());
    }

    [Theory]
    [InlineData(false, false, 1.5)]
    [InlineData(true, false, 1)]
    [InlineData(false, true, 1)]
    public async Task WritingGraceHasAFixedDeadlineAndNeverExtendsChatOrResearch(bool chat, bool resumeSearch, double seconds)
    {
        var rpc = new Rpc();
        var traffic = new List<LlmCommunication>();
        var advisor = new ChatGptAdvisor(rpc, "fixture", "fixture", reportCommunication: traffic.Add)
            { TurnLimit = TimeSpan.FromSeconds(1), AdviceWritingGrace = TimeSpan.FromMilliseconds(500) };
        var task = advisor.RecommendAsync(Initial(), ContextTests.Update() with
        {
            CharacterId = "fixture", Purpose = chat ? RequestPurpose.Chat : RequestPurpose.Assessment,
            Question = chat ? "Fixture question" : ConversationHistory.UpdateAdviceQuestion
        }, default);
        var (thread, turn) = await rpc.Turns.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5));
        for (var i = 0; i < 25 && !task.IsCompleted; i++)
        {
            rpc.Router.PublishTurnEvent(new() { ["method"] = "item/agentMessage/delta", ["params"] = new JsonObject
                { ["threadId"] = thread, ["turnId"] = turn, ["delta"] = "unfinished" } });
            if (resumeSearch)
            {
                rpc.Router.PublishTurnEvent(new() { ["method"] = "item/completed", ["params"] = new JsonObject
                    { ["threadId"] = thread, ["turnId"] = turn, ["item"] = new JsonObject { ["type"] = "webSearch" } } });
                break;
            }
            await Task.Delay(100);
        }
        if (!resumeSearch) Assert.True(task.IsCompleted);
        await Assert.ThrowsAsync<TimeoutException>(() => task.WaitAsync(TimeSpan.FromSeconds(3)));
        var limit = JsonNode.Parse(Assert.Single(traffic, e => e.Stage == "Timeout").Detail)!;
        Assert.Equal(seconds, limit["deadlineSeconds"]!.GetValue<double>());
        Assert.False(limit["responseReceived"]!.GetValue<bool>());
        Assert.Single(rpc.Calls, c => c.Method == "turn/interrupt");
    }

    [Fact]
    public async Task DisconnectCompletesEverySubscribedReaderAndDisposedSubscriptionsReceiveNothing()
    {
        var router = new CodexNotifications();
        using var first = router.Subscribe("first"); using var second = router.Subscribe("second");
        using var disposed = router.Subscribe("disposed"); disposed.Dispose();
        router.Complete(new IOException("Fake disconnect"));
        await Assert.ThrowsAsync<IOException>(async () => { await foreach (var _ in first.ReadAllAsync(default)) { } });
        await Assert.ThrowsAsync<IOException>(async () => { await foreach (var _ in second.ReadAllAsync(default)) { } });
        await foreach (var _ in disposed.ReadAllAsync(default)) Assert.Fail("Disposed reader received a notification.");
    }
}
