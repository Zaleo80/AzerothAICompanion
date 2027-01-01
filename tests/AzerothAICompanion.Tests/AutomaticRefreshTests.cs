using System.Text.Json.Nodes;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class AutomaticRefreshTests
{
    private sealed class Clock : TimeProvider
    {
        public long Seconds { get; set; } = 10000;
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.FromUnixTimeSeconds(Seconds);
    }
    private sealed class Store(CharacterState state) : ICharacterStore
    {
        public CharacterState State { get; set; } = state;
        public Task<CharacterState?> LoadAsync(string id, CancellationToken token) => Task.FromResult<CharacterState?>(State);
        public Task SaveAsync(CharacterState value, CancellationToken token) { State = value; return Task.CompletedTask; }
    }
    private sealed class Advisor : IAdvisor
    {
        public string? Activity { get; private set; }
        public List<ContextUpdate> Calls { get; } = [];
        public Recommendation Reply { get; set; } = new("Fake research could not fill every gap.", [], "fake");
        public Exception? Failure { get; set; }
        public TaskCompletionSource? Hold { get; set; }
        public async Task<Recommendation> RecommendAsync(CharacterState state, ContextUpdate update, CancellationToken token)
        {
            Activity = SessionActivity.Current(state);
            Calls.Add(update);
            if (Hold is not null) await Hold.Task;
            if (Failure is not null) throw Failure;
            return Reply;
        }
    }
    [Fact]
    public async Task CustomFocusDoesNotRequireAlternativesAndStaysWithTheSelectedSession()
    {
        var state = State() with { LastAdviceBatchId = "shown", Advice = new(NextSteps:"1. Explore.", SessionQuestion:"What would you like to do?") };
        var store = new Store(state);
        var advisor = new Advisor();
        var engine = new ObservationEngine(store, advisor, new Clock());
        var request = SessionActivity.Request(state, "Explore together");
        foreach (var stale in new[] { state with { SessionId = "another" }, state with { LastAdviceBatchId = "new" },
            state with { CharacterId = "other" } })
            await Assert.ThrowsAsync<ProviderRejectedException>(() =>
                engine.AskAsync(state.CharacterId, SessionActivity.Request(stale, "Explore together"), null, false, default));
        Assert.Empty(advisor.Calls);
        await engine.AskAsync(state.CharacterId, request, null, false, default);
        Assert.Equal(ConversationHistory.UpdateAdviceQuestion, Assert.Single(advisor.Calls).Question);
        Assert.Equal("Explore together", advisor.Activity);
        Assert.Equal(SessionMenu.Prompt + "\nPlayer answer: Explore together", SessionActivity.Context(store.State));
        Assert.Null(SessionActivity.Context(store.State with { CharacterId = "another" }));
        Assert.Equal(advisor.Activity, SessionActivity.Current(store.State));
        Assert.Equal(state.Preferences, store.State.Preferences);
        Assert.Equal(advisor.Activity, SessionActivity.Current(store.State with { SessionId = "another" }));
    }

    [Fact]
    public async Task ChangingFocusUpdatesNextStepsAndKeepsSavedPreferences()
    {
        var store = new Store(State());
        var preferences = store.State.Preferences;
        var advisor = new Advisor();
        var engine = new ObservationEngine(store, advisor, new Clock());
        foreach (var focus in new[] { "PvE — Dungeons", "Professions & Tradeskills — Gathering" })
        {
            var steps = focus.StartsWith("PvE", StringComparison.Ordinal) ? "1. Join the group." : "1. Gather herbs.";
            advisor.Reply = new("New advice.", [], "fake", Advice: new(NextSteps: steps));
            await engine.AskAsync(store.State.CharacterId, SessionActivity.Request(store.State, focus), null, false, default);
            Assert.Equal(steps, store.State.Advice.NextSteps);
            Assert.Equal(focus, advisor.Activity);
            Assert.Equal(focus, SessionActivity.Current(store.State));
            Assert.Equal(preferences, store.State.Preferences);
            engine.ResetFocus(store.State);
            var reset = (await engine.ReadAsync(store.State.CharacterId, default))!;
            Assert.Null(SessionActivity.Current(reset));
            Assert.Equal(steps, reset.Advice.NextSteps);
        }
        Assert.Equal(2, advisor.Calls.Count);
    }

    [Fact]
    public async Task RecommendationIsLocalAndAppliesToLaterRequestsUntilApplicationRestart()
    {
        var state = State();
        state = state with { Advice = state.Advice with { SessionChoices = [new("Visit town.", "Tower"), new("Explore.", "Boat")] },
            History = [new(state.SessionId, new(1, "session_loaded", "login", 10000))] };
        var store = new Store(state);
        var advisor = new Advisor();
        var engine = new ObservationEngine(store, advisor, new Clock());
        engine.FollowRecommendation(state);
        Assert.Empty(advisor.Calls);
        store.State = state with { SessionId = "next-login" };
        await engine.AskAsync(state.CharacterId, "How do I prepare?", null, false, default, chat:true);
        Assert.Equal("Visit town.", advisor.Activity);
        await engine.AskAsync(state.CharacterId, ConversationHistory.UpdateAdviceQuestion, null, false, default);
        Assert.Equal("Visit town.", advisor.Activity);
        Assert.DoesNotContain("\"activity\":{\"label\"", System.Text.Json.JsonSerializer.Serialize(store.State,Protocol.Json));
        var restarted = new ObservationEngine(store, advisor, new Clock());
        Assert.Null((await restarted.ReadAsync(state.CharacterId, default))!.Activity);
    }

    [Fact]
    public async Task AlternativeKeepsFocusAcrossGameLoginsWithoutPublishingFailedPlans()
    {
        var state = State();
        var alternative = new AdventureChoice("Explore the coast.", "Boat");
        var store = new Store(state with { Advice = state.Advice with
            { SessionChoices = [new("Visit town.", "Tower"), alternative] } });
        var advisor = new Advisor { Failure = new ProviderRejectedException("Unavailable") };
        var engine = new ObservationEngine(store, advisor, new Clock());
        var request = alternative.Request(store.State);
        await Assert.ThrowsAsync<ProviderRejectedException>(() =>
            engine.AskAsync(state.CharacterId, request, null, false, default));
        Assert.Equal(alternative.Label, SessionActivity.Current(store.State));
        Assert.Equal(state.Advice.NextSteps, store.State.Advice.NextSteps);
        advisor.Failure = null;
        advisor.Calls.Clear();
        await engine.AskAsync(state.CharacterId, request, null, false, default);
        Assert.Single(advisor.Calls);
        Assert.Equal(alternative.Label, advisor.Activity);
        Assert.Equal(alternative.Label, SessionActivity.Current(store.State));
        Assert.Equal(alternative.Label, SessionActivity.Current(store.State with { SessionId = "another" }));
        Assert.Equal(alternative.Label, SessionActivity.Current(store.State with
            { History = [new(state.SessionId, new(1, "session_ended", null, 10001))] }));
        Assert.Empty(store.State.Conversation);
    }

    [Fact]
    public async Task BankLoginWaitsForExplicitInventoryReviewWithoutAdventureAdvice()
    {
        var state = State() with { NavigationRefresh = null, ExportedAt = 9990 };
        HistoricalEvent login = new(state.SessionId, new(5,"session_loaded","login",9980),9980);
        state = state with { History=[login], PendingEvents=[login] };
        Assert.False(ObservationEngine.AutomaticReady(state,10000));
        state = state with { Preferences=state.Preferences with { IsBankAlt=true } };
        Assert.False(SessionMenu.IsOpening(state));
        Assert.False(ObservationEngine.AutomaticReady(state,9985));
        Assert.False(ObservationEngine.AutomaticReady(state,10000));
        Assert.Null(AutomaticRefresh.Required(state,10000));
        var store = new Store(state);
        var advisor = new Advisor { Reply = new("Compare prices.",[], "fake", Advice:new(Inventory:"Compare prices."),MapPins:[]) };
        var engine = new ObservationEngine(store,advisor,new Clock());
        await Assert.ThrowsAsync<ProviderRejectedException>(() => engine.AskAsync(state.CharacterId,"ignored",null,true,default));
        Assert.Empty(advisor.Calls);
        await engine.AskAsync(state.CharacterId,ConversationHistory.UpdateAdviceQuestion,null,false,default);
        Assert.Single(advisor.Calls);
        Assert.Equal(new AdviceSections(Inventory:"Compare prices."),store.State.Advice);
        Assert.Empty(store.State.PendingEvents);
        Assert.False(ObservationEngine.AutomaticReady(store.State,10060));
    }

    [Fact]
    public async Task BankNavigationTicketRequiresExplicitResearchAndPreservesStock()
    {
        var state = State();
        state = state with { Preferences = new() { IsBankAlt = true },
            Advice = state.Advice with { Inventory = "Keep cloth." },
            PendingAutomaticRefresh = new("old", NavigationRequests.Question, 9000, 9000) };
        Assert.Null(AutomaticRefresh.Required(state,10000));
        Assert.False(ObservationEngine.AutomaticReady(state,10000,true));
        var store = new Store(state);
        var advisor = new Advisor();
        var engine = new ObservationEngine(store,advisor,new Clock());
        await engine.AskAsync(state.CharacterId,NavigationRequests.Question,null,false,default);
        Assert.Equal(NavigationRequests.Question,Assert.Single(advisor.Calls).Question);
        Assert.Equal("Keep cloth.",store.State.Advice.Inventory);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task BankOnlyStartsOneTurnPerExplicitActionAndKeepsChatSeparate(bool retail)
    {
        var state = RetailTests.State(retail) with
        {
            Preferences = new() { IsBankAlt = true, Playstyle = new(Goals: "Storage and gold") { UnifiedDescription = true },
                GoalPreferences = new() { Goals = [new("store","Storage",5000),new("gold","Make gold",5000)] } },
            Conversation = [new("Earlier question","Earlier reply",Purpose:RequestPurpose.Chat)],
            PendingEvents = [new("one",new(1,"session_loaded","login",9900)),new("one",new(2,"equipment_changed","gear",9910))]
        };
        state.Sections["bank"] = new("stale",9500,new(){["freeSlots"]=3});
        state.Sections["professions"] = new("partial",9900,new());
        var store = new Store(state);
        var rpc = new ChatGptAdvisorTests.FakeRpc { IncludeStrategicReview=false, Response = """
            {"researchCheck":"Local","profit":"Review surplus.","auction":"","scrap":"","vendor":"","disenchant":"","disenchantSpellId":0,"sources":[]}
            """ };
        var clock = new Clock();
        var engine = new ObservationEngine(store,new ChatGptAdvisor(rpc,"fixture","fixture",clock:clock),clock);
        await engine.PrepareAutomaticRefreshAsync(state.CharacterId,default,true);
        Assert.False(ObservationEngine.AutomaticReady(store.State,10000,true));
        Assert.Empty(rpc.Calls);
        await engine.AskAsync(state.CharacterId,"What about cloth?",null,false,default,chat:true);
        Assert.Equal(2,store.State.Conversation.Count);
        Assert.Equal(2,store.State.PendingEvents.Count);
        Assert.Empty(store.State.Advice.Inventory);
        await engine.AskAsync(state.CharacterId,ConversationHistory.UpdateAdviceQuestion,null,false,default);
        Assert.Contains("Review surplus.",store.State.Advice.Inventory);
        Assert.Equal(2,store.State.Conversation.Count);
        Assert.Empty(store.State.PendingEvents);
        var turns = rpc.Calls.Where(c => c.Method == "turn/start")
            .Select(c => JsonNode.Parse(c.Parameters["input"]![0]!["text"]!.ToString())!).ToArray();
        Assert.Equal(2,turns.Length);
        Assert.Equal("What about cloth?",turns[0]["question"]!.ToString());
        Assert.Equal("Earlier reply",turns[0]["recentConversation"]![0]!["answer"]!.ToString());
        Assert.Null(turns[1]["recentConversation"]);
        Assert.All(turns,input =>
        {
            Assert.Equal(retail ? "Retail" : "Forever",input["gameContext"]!["edition"]!.ToString());
            Assert.Equal("Storage and gold",input["description"]!.ToString());
            Assert.Equal(2,input["goals"]!.AsArray().Count);
            Assert.Equal("stale",input["sections"]!["bank"]!["status"]!.ToString());
            Assert.NotNull(input["sections"]!["professions"]);
            Assert.Null(input["sections"]!["quests"]);
            Assert.Null(input["strategicIntent"]);
        });
    }

    [Fact]
    public async Task RejectedBankReviewPreservesPriorAdviceWithoutAutomaticRetry()
    {
        var state = State() with { Preferences = new() { IsBankAlt = true }, Advice = new(Inventory: "Keep cloth."),
            PendingEvents = [new("one",new(1,"session_loaded","login",9900))] };
        var store = new Store(state);
        var rpc = new ChatGptAdvisorTests.FakeRpc { IncludeStrategicReview=false, Response = """
            {"researchCheck":"Local","profit":"","auction":"","scrap":"","vendor":"","disenchant":"Unsupported","disenchantSpellId":0,"sources":[]}
            """ };
        var clock = new Clock();
        var engine = new ObservationEngine(store,new ChatGptAdvisor(rpc,"fixture","fixture",clock:clock),clock);
        await Assert.ThrowsAsync<RecommendationRejectedException>(() =>
            engine.AskAsync(state.CharacterId,ConversationHistory.UpdateAdviceQuestion,null,false,default));
        Assert.Equal("Keep cloth.",store.State.Advice.Inventory);
        Assert.Single(store.State.PendingEvents);
        Assert.Null(store.State.UncertainBatchId);
        Assert.False(ObservationEngine.AutomaticReady(store.State,10500,true));
        Assert.Single(rpc.Calls,call => call.Method == "turn/start");
    }

    [Fact]
    public void MailHintNeedsFreshMatchingLocationAndCurrentInventory()
    {
        var state=State() with { Preferences=new() { BankAlt=new(true,"Quartermaster") },
            Advice=new(NextSteps:"1. Mail surplus.", Inventory:"At the mailbox: Mail 2 cloth to Quartermaster."),
            AdviceMapPins=[new("mail",1432,"Mailbox","Mailbox",.2,.3,"Fixture",NextStep:true)] };
        state=ResearchFixture.Ground(state,9990);
        var position=new VisualLocationPacket(VisualLocationPacket.HashCharacter(state.CharacterId),1432,.2,.3,null,10000,1);
        Assert.Contains("2 cloth",BankAdvice.Nearby(state,position,10000));
        Assert.Empty(BankAdvice.Nearby(state,position,10004));
        Assert.Empty(BankAdvice.Nearby(state,position with { X=.8 },10000));
        state.Sections["inventory"]=new("available",10000,new() { ["freeSlots"]=5 });
        Assert.Empty(BankAdvice.Nearby(state,position,10000));
    }

    [Fact]
    public void MailboxReviewRequiresAConfiguredSender()
    {
        var state = State() with { NavigationRefresh=null, ExportedAt=9990 };
        state = state with { PendingEvents=[new(state.SessionId,new(4,"mailbox_opened","mailbox",9990),9990)] };
        Assert.False(ObservationEngine.AutomaticReady(state,10000));
        state = state with { Preferences = state.Preferences with { BankAlt=new(true,"Quartermaster") } };
        Assert.True(ObservationEngine.AutomaticReady(state,10000));
        Assert.False(ObservationEngine.AutomaticReady(state with { Preferences=state.Preferences with { LlmRequestsEnabled=false } },10000));
        Assert.Throws<ProtocolException>(() => (state.Preferences with { IsBankAlt=true }).Validate());
    }

    private static CharacterState State(bool stale = false)
    {
        var state = ContextMerger.Apply(null, ContextTests.FutureClient()) with
        {
            Advice = new(NextSteps: "1. Visit a researched destination."), AssessedAt = 9000,
            Telemetry = new("available", 10000, new() { ["mapId"] = 1432, ["x"] = .2, ["y"] = .3 }),
            AdviceMapPins = [new("goal", 1455, "researched destination", "Landmark", .5, .3, "Fixture", "https://example.com/fixture-road", NextStep: true)]
        };
        state = state with { AssessedSections = new(state.Sections) };
        if (stale) state.Sections["equipment"] = new("available", 10000, new() { ["slots"] = new JsonArray() });
        return ResearchFixture.Ground(state with { NavigationRefresh = new(MainAdvice.DestinationKey(state), 10000) },9000);
    }

    [Fact]
    public async Task EarlierInterruptedLogoutWithUnchangedPlanWaitsForNewMajorWork()
    {
        var state=ContextMerger.Apply(null,ContextTests.Update());
        var ended=new HistoricalEvent("prior",new(2,"session_ended","logout_or_reload",9200),9200);
        state=state with {AssessedAt=9000,AssessedSections=new(state.Sections),LastAutomaticAttemptAt=9300,
            UncertainBatchId="interrupted",PendingEvents=[ended],Advice=new(NextSteps:"1. Continue."),
            History=[ended,new(state.SessionId,new(3,"session_loaded","login",9500),9500)]};
        Assert.True(PriorityScheduling.SupersededLogout(state));
        var store=new Store(state);
        var engine=new ObservationEngine(store,new Advisor(),new Clock());
        var prepared=await engine.PrepareAutomaticRefreshAsync(state.CharacterId,default,resumeInterrupted:true);
        Assert.False(ObservationEngine.AutomaticReady(prepared,10000,true));
        Assert.NotNull(prepared.DeferredLogoutFingerprint);
        Assert.False(BriefingPresentation.From(prepared.Advice,prepared).AwaitingAssessment);
        Assert.Equal("Following current steps",PriorityScheduling.Status(prepared,10000));
        Assert.Single(prepared.PendingEvents);
        Assert.Equal("interrupted",prepared.UncertainBatchId);
        Assert.False(PriorityScheduling.SupersededLogout(state with { History=[] }));
        var fresh=prepared with { PendingEvents=[ended,new(state.SessionId,new(4,"quest_accepted","1",9600),9600)] };
        Assert.False(PriorityScheduling.SupersededLogout(fresh));
        Assert.True(ObservationEngine.AutomaticReady(fresh,10000,true));
        Assert.Equal("Resuming interrupted work",AdviceWorkStatus.Reason(fresh,AdviceWorkKind.Advice,true));
        state.Sections["equipment"]=new("available",9600,new());
        Assert.False(PriorityScheduling.SupersededLogout(state));
    }

    private static NavigationNetwork Network(CharacterState state)
    {
        const string source = "https://example.com/fixture-road";
        NavigationNode a = new("start", "Road start", 1455, .2, .3, source);
        NavigationNode b = new("destination", "Destination", 1455, .5, .3, source);
        return new(SqliteKnowledgeStore.ClientKey(state)!, 9900, 12000, [a, b],
            [new("road", a.Id, b.Id, "Walk", 100, 0, "Any", [], [a.Position, b.Position], source, "Fixture road", true, GeometryKind: "Road")],
            [new(1, b.Id)], [new("Fixture road", source)], AdviceFingerprint: NavigationNetworks.Fingerprint(state.Advice.NextSteps),
            GoalFingerprint: NavigationNetworks.Goals(state));
    }

    [Fact]
    public void OnlyChangedAdviceAuthorizationAllowsResearchForExpiryOrCoverageGaps()
    {
        var state = State(); state = state with { NavigationNetwork = Network(state), NavigationRefresh = null };
        Assert.Null(AutomaticRefresh.Required(state, 10000));
        var moved = state with { Telemetry = new("available", 10000, new() { ["mapId"] = 1455, ["x"] = .99, ["y"] = .99 }) };
        Assert.Empty(NavigationPlanner.Build(moved, null, null, 10000).Paths);
        Assert.Null(AutomaticRefresh.Required(moved, 10000));
        Assert.Null(AutomaticRefresh.Required(state, 12001));
        Assert.NotNull(AutomaticRefresh.Required(state with { NavigationRefresh = new(MainAdvice.DestinationKey(state), 12001) }, 12001));
        var gap = state with { Advice = new(NextSteps: state.Advice.NextSteps + "\n2. Visit another service.") };
        gap = gap with { NavigationNetwork = gap.NavigationNetwork! with { AdviceFingerprint = NavigationNetworks.Fingerprint(gap.Advice.NextSteps) } };
        Assert.Null(AutomaticRefresh.Required(gap, 10000));
        gap = gap with { NavigationRefresh = new(MainAdvice.DestinationKey(gap), 10000) };
        Assert.NotNull(AutomaticRefresh.Required(gap, 10000));
        var nonTravel = gap with { NavigationNetwork = gap.NavigationNetwork with { NonTravelAdviceSteps = [2] } };
        Assert.Null(AutomaticRefresh.Required(nonTravel, 10000));
        var graph = gap.NavigationNetwork!;
        var c = graph.Nodes[0] with { Id = "isolated-start", X = .7 };
        var d = graph.Nodes[1] with { Id = "isolated-end", X = .8 };
        var disconnected = graph with { Nodes = [.. graph.Nodes, c, d], Stops = [.. graph.Stops, new(2, d.Id)],
            Edges = [.. graph.Edges, graph.Edges[0] with { Id = "isolated-road", From = c.Id, To = d.Id, ShapePoints = [c.Position, d.Position] }] };
        Assert.NotNull(AutomaticRefresh.Required(gap with { NavigationNetwork = disconnected }, 10000));
    }

    [Fact]
    public async Task PartialNewReferenceDoesNotQueueAnotherAttemptBecauseItsResearchTimestampChanged()
    {
        var store = new Store(State()); var clock = new Clock();
        var graph = Network(store.State);
        var advisor = new Advisor { Reply = new("Partial sourced reference.", graph.Sources, "fake", WebResearchPerformed: true,
            NavigationNetwork: graph with { Edges = [], ResearchedAt = 10060 }) };
        var engine = new ObservationEngine(store, advisor, clock);
        await engine.PrepareAutomaticRefreshAsync(store.State.CharacterId, default);
        clock.Seconds += 60;
        await engine.AskAsync(store.State.CharacterId, "ignored", null, true, default);
        Assert.NotNull(store.State.NavigationNetwork);
        Assert.Null((await engine.PrepareAutomaticRefreshAsync(store.State.CharacterId, default)).PendingAutomaticRefresh);
        Assert.Null(AutomaticRefresh.Required(store.State, 12001));
    }

    [Fact]
    public async Task StaleObservationsNeedAMajorEventAndOnlyChangedNewAdviceAuthorizesNavigation()
    {
        var store=new Store(State(true) with {NavigationRefresh=null}); var clock=new Clock();
        var advisor=new Advisor {Reply=new("Updated.",[new("Fixture","https://example.com/fixture-road")],"fake",WebResearchPerformed:true,Advice:new(NextSteps:"1. Visit a different researched destination."),
            MapPins:[new("different-goal",1455,"different researched destination","Landmark",.6,.3,"Fixture","https://example.com/fixture-road",NextStep:true)])};
        var engine=new ObservationEngine(store,advisor,clock);
        var queued=await engine.PrepareAutomaticRefreshAsync(store.State.CharacterId,default);
        Assert.Null(queued.PendingAutomaticRefresh); Assert.False(ObservationEngine.AutomaticReady(queued,11000));
        Assert.Empty(advisor.Calls);
        clock.Seconds=10060; await engine.AskAsync(store.State.CharacterId,"Update advice",null,false,default);
        Assert.False(BriefingPresentation.From(store.State.Advice,store.State).AwaitingAssessment);
        queued=await engine.PrepareAutomaticRefreshAsync(store.State.CharacterId,default);
        Assert.Equal(NavigationRequests.Question,queued.PendingAutomaticRefresh!.Question);
        Assert.False(ObservationEngine.AutomaticReady(queued,10062)); Assert.True(ObservationEngine.AutomaticReady(queued,10063));
        clock.Seconds=10063; await engine.AskAsync(store.State.CharacterId,"ignored",null,true,default);
        Assert.Equal(NavigationRequests.Question,advisor.Calls[1].Question);
        Assert.Equal(10060,store.State.AssessedAt); Assert.Null(store.State.NavigationRefresh);
    }

    [Fact]
    public async Task PartialResearchIsAttemptedOncePerCapturedPlanAndSurvivesSqliteRestart()
    {
        var directory = Path.Combine(Path.GetTempPath(), "AzerothAICompanion-auto-refresh-" + Guid.NewGuid());
        try
        {
            var store = new SqliteCharacterStore(directory); var state = State(); var clock = new Clock(); var advisor = new Advisor();
            await store.SaveAsync(state, default);
            var engine = new ObservationEngine(store, advisor, clock);
            await engine.PrepareAutomaticRefreshAsync(state.CharacterId, default);
            clock.Seconds += 60;
            await engine.AskAsync(state.CharacterId, "ignored", null, true, default);
            var restored = (await new SqliteCharacterStore(directory).LoadAsync(state.CharacterId, default))!;
            Assert.NotNull(restored.CompletedAutomaticRefreshKey);
            Assert.Null(AutomaticRefresh.Required(restored, 20000));
            engine = new ObservationEngine(new SqliteCharacterStore(directory), advisor, clock);
            Assert.Null((await engine.PrepareAutomaticRefreshAsync(state.CharacterId, default)).PendingAutomaticRefresh);
            Assert.Single(advisor.Calls);
            Assert.Null(AutomaticRefresh.Required(restored with { Advice = new(NextSteps: "1. Visit another destination.") }, 20000));
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, true); }
    }

    [Fact]
    public async Task NavigationResearchCannotAcknowledgeChangesArrivingDuringItsRequest()
    {
        var store = new Store(State()); var clock = new Clock(); var advisor = new Advisor { Hold = new() };
        var engine = new ObservationEngine(store, advisor, clock);
        await engine.PrepareAutomaticRefreshAsync(store.State.CharacterId, default);
        clock.Seconds += 60;
        var request = engine.AskAsync(store.State.CharacterId, "ignored", null, true, default);
        store.State = store.State with
        {
            PendingEvents = [new("session", new(1, "equipment_changed", "equipment", clock.Seconds), clock.Seconds)],
            FirstPendingAt = clock.Seconds, LastPendingAt = clock.Seconds,
            Sections = new(store.State.Sections) { ["equipment"] = new("available", clock.Seconds, new() { ["slots"] = new JsonArray() }) }
        };
        advisor.Hold.SetResult(); await request;
        Assert.Single(store.State.PendingEvents); Assert.Equal(9000, store.State.AssessedAt);
        Assert.Equal(AutomaticRefresh.AssessmentQuestion, (await engine.PrepareAutomaticRefreshAsync(store.State.CharacterId, default)).PendingAutomaticRefresh!.Question);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task FailuresRetainQueuedResearchWithoutAutomaticallyRetryingTheSameBatch(bool ambiguous)
    {
        var store = new Store(State()); var clock = new Clock();
        var advisor = new Advisor { Failure = ambiguous ? new IOException("Fake interrupted request") : new ProviderRejectedException("Fake signed out") };
        var engine = new ObservationEngine(store, advisor, clock);
        await engine.PrepareAutomaticRefreshAsync(store.State.CharacterId, default);
        clock.Seconds += 60;
        await Assert.ThrowsAnyAsync<Exception>(() => engine.AskAsync(store.State.CharacterId, "ignored", null, true, default));
        Assert.NotNull(store.State.PendingAutomaticRefresh); Assert.Null(store.State.CompletedAutomaticRefreshKey);
        Assert.Equal(ambiguous, store.State.UncertainBatchId is not null);
        Assert.False(ObservationEngine.AutomaticReady(store.State, clock.Seconds + 119));
        Assert.False(ObservationEngine.AutomaticReady(store.State, clock.Seconds + 120, resumeInterrupted: true));
        Assert.NotNull(store.State.FailedAdviceBatchFingerprint);
    }

    [Fact]
    public async Task AutomaticOptInCannotResumeAnUnchangedFailureWithoutExplicitRecovery()
    {
        var store = new Store(State()); var clock = new Clock();
        var advisor = new Advisor { Failure = new IOException("Fake interrupted request") };
        var engine = new ObservationEngine(store, advisor, clock);
        await engine.PrepareAutomaticRefreshAsync(store.State.CharacterId, default);
        clock.Seconds += 15;
        await Assert.ThrowsAsync<IOException>(() => engine.AskAsync(store.State.CharacterId, "ignored", null, true, default));
        var interrupted = store.State.UncertainBatchId;
        Assert.NotNull(interrupted);
        Assert.False(ObservationEngine.AutomaticReady(store.State, clock.Seconds + 119, resumeInterrupted: true));
        clock.Seconds += 120;
        engine = new ObservationEngine(store, advisor, clock);
        var prepared = await engine.PrepareAutomaticRefreshAsync(store.State.CharacterId, default, resumeInterrupted: true);
        Assert.Equal(interrupted, prepared.UncertainBatchId);
        Assert.False(ObservationEngine.AutomaticReady(prepared, clock.Seconds));
        Assert.False(ObservationEngine.AutomaticReady(prepared, clock.Seconds, resumeInterrupted: true));
        Assert.False(ObservationEngine.AutomaticReady(prepared with { BlockedAtExport = true }, clock.Seconds, resumeInterrupted: true));
        Assert.False(ObservationEngine.AutomaticReady(prepared with { AutomaticAttempts = Enumerable.Repeat(clock.Seconds - 1, 20).ToList() }, clock.Seconds, resumeInterrupted: true));
        advisor.Failure = null;
        await engine.RecoverAsync(store.State.CharacterId, default);
        await engine.AskAsync(store.State.CharacterId, "ignored", null, true, default);
        Assert.Equal(2, advisor.Calls.Count); Assert.Null(store.State.UncertainBatchId);
        Assert.Empty(store.State.InterruptedRequests);
        Assert.Equal(2, store.State.AutomaticAttempts.Count);
    }

    [Fact]
    public async Task CoordinateDisplayAndSubzoneUpdatesDoNotQueueResearchOrSlideItsDeadline()
    {
        var store = new Store(State()); var clock = new Clock(); var advisor = new Advisor();
        var engine = new ObservationEngine(store, advisor, clock);
        var queued = await engine.PrepareAutomaticRefreshAsync(store.State.CharacterId, default);
        store.State = store.State with { Telemetry = new("available", 10050, new() { ["mapId"] = 1432, ["x"] = .9, ["y"] = .9 }),
            MapObservation = new("available", 10050, new() { ["mapId"] = 1432 }) };
        clock.Seconds += 50;
        Assert.Equal(queued.PendingAutomaticRefresh, (await engine.PrepareAutomaticRefreshAsync(store.State.CharacterId, default)).PendingAutomaticRefresh);
        Assert.Empty(advisor.Calls);
        Assert.Null(AutomaticRefresh.Required(State() with { NavigationOptions = new(Enabled: false) }, 10000));
        Assert.Null(AutomaticRefresh.Required(State() with { Advice = new() }, 10000));
        Assert.Null(AutomaticRefresh.Required(State() with { CharacterId = ObservationEngine.GeneralChat }, 10000));
    }

    [Fact]
    public async Task NewGameplayBatchTakesPriorityOverQueuedNavigation()
    {
        var store = new Store(State()); var clock = new Clock(); var advisor = new Advisor();
        var engine = new ObservationEngine(store, advisor, clock);
        await engine.PrepareAutomaticRefreshAsync(store.State.CharacterId, default);
        store.State = store.State with { PendingEvents = [new("s", new(1, "level_changed", "level", 10020))], FirstPendingAt = 10020, LastPendingAt = 10020 };
        Assert.False(ObservationEngine.AutomaticReady(store.State, 10022));
        Assert.True(ObservationEngine.AutomaticReady(store.State, 10023));
        clock.Seconds = 10080;
        await engine.AskAsync(store.State.CharacterId, "ignored", null, true, default);
        Assert.Equal(AutomaticRefresh.AssessmentQuestion, Assert.Single(advisor.Calls).Question);
        Assert.Empty(store.State.PendingEvents); Assert.Null(store.State.CompletedAutomaticRefreshKey);
    }

    [Fact]
    public void RefreshQueueRetainsSlidingAndMaximumDelayAndBlockedStateDeferral()
    {
        var state = State(); state = state with { PendingAutomaticRefresh = AutomaticRefresh.Required(state, 10000) };
        state = state with { Advice = new(NextSteps: "1. Research a different researched destination."),
            AdviceMapPins=state.AdviceMapPins.Select(pin=>pin with {X=.6}).ToList() };
        state = state with { NavigationRefresh = new(MainAdvice.DestinationKey(state), 10014) };
        state = state with { PendingAutomaticRefresh = AutomaticRefresh.Required(state, 10014) };
        Assert.Equal(10000, state.PendingAutomaticRefresh!.FirstPendingAt);
        Assert.Equal(10014, state.PendingAutomaticRefresh.LastPendingAt);
        Assert.False(ObservationEngine.AutomaticReady(state, 10014));
        Assert.True(ObservationEngine.AutomaticReady(state, 10015));
        Assert.False(ObservationEngine.AutomaticReady(state with { BlockedAtExport = true }, 10400));
        Assert.False(ObservationEngine.AutomaticReady(state with { UncertainBatchId = "interrupted" }, 10400));
    }
}
