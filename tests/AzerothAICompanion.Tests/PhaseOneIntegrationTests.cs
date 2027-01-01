using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows.Forms;
using AzerothAICompanion.Bridge;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class PhaseOneIntegrationTests
{
    private sealed class Clock : TimeProvider
    { public long Seconds = 1000; public override DateTimeOffset GetUtcNow() => DateTimeOffset.FromUnixTimeSeconds(Seconds); }
    private sealed class Advisor : IAdvisor
    {
        public int Calls;
        public TaskCompletionSource? Hold;
        public TaskCompletionSource Started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Recommendation? Result;
        public async Task<Recommendation> RecommendAsync(CharacterState state, ContextUpdate update, CancellationToken token)
        {
            Calls++; Started.TrySetResult(); if (Hold is not null) await Hold.Task.WaitAsync(token);
            return Result ?? Answer(state, update.ObservedAt);
        }
    }
    private sealed class Store(CharacterState state) : ICharacterStore
    {
        public CharacterState State = state;
        public Task<CharacterState?> LoadAsync(string id, CancellationToken token) => Task.FromResult<CharacterState?>(State);
        public Task SaveAsync(CharacterState value, CancellationToken token) { State = value; return Task.CompletedTask; }
    }
    private static CharacterState State()
    {
        var state = ContextMerger.Apply(null, ContextTests.Update()) with { Preferences = new() { Playstyle = new(Goals: "Experience class stories and develop professions together.") { SavedAt = 900 } } };
        state = PlayerObjectives.Reconcile(state, 1000);
        var objective = state.Objectives.Items.Single(); return PlayerObjectives.Apply(state, new("Accept", objective.Id), 1000);
    }
    private static Recommendation Answer(CharacterState state, long now)
    {
        var objective = state.Objectives.Items.Single();
        var itinerary = new ProgressionItinerary([new("quest", 1, "Complete the supported story objective.", [new(10, "TurnIn")], false, [], [], "", [], false)]);
        var intent = StrategicPlanning.Capture(state, now);
        var source = new StrategyProvenance("Model", "reasoning", "", 1, 0, new('A', 64));
        var opportunity = new StrategicOpportunity("opportunity:story", "Quests", "Advance the chosen story and retain resources.", [objective.Id], [], [], [], [],
            "The supported quest phase completes.", null, null, .8, 1, [], [new(10, "TurnIn")], [], source) { AdviceStep = 1 };
        return new("The shared journey is ready.", [], "fake", Advice: new(NextSteps: itinerary.Text, Itinerary: itinerary,
            StrategicReview: new(intent.Revision, [new(intent.Intentions.Single().Id, "Advancing", [1], "This advances your stated ambition.", "The next supported story stage.", "")])))
        { StrategyResponse = new([opportunity], [], [], [], [], []) };
    }
    private static ObservationExport Export(CharacterState state, string id, long at, params GameplayEvent[] events) => new(2, state.CharacterId, state.SessionId,
        id, at, state.Sections, events.ToList(), state.Telemetry, false);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RejectedCompletedPlanRetainsPendingChangesAndAllowsAnotherRequestWithoutRecovery(bool rejectDuringCommit)
    {
        var state = State() with { PendingEvents = [new("session-1", new(1, "quest_accepted", "10", 1000))],
            FirstPendingAt = 1000, LastPendingAt = 1000 };
        var valid = Answer(state, 1000);
        var invalid = rejectDuringCommit ? valid with { StrategyResponse = valid.StrategyResponse! with { Opportunities = [] } }
            : valid with { Advice = valid.Advice! with { StrategicReview = valid.Advice.StrategicReview! with { Goals = [] } } };
        var store = new Store(state); var advisor = new Advisor { Result = invalid };
        var clock = new Clock(); var engine = new ObservationEngine(store, advisor, clock);
        var failure = await Assert.ThrowsAsync<RecommendationRejectedException>(() => engine.AskAsync(state.CharacterId, "Review", null, false, default));
        Assert.False(string.IsNullOrEmpty(failure.BatchId));
        Assert.Null(store.State.UncertainBatchId); Assert.Null(store.State.ChatUncertainBatchId);
        Assert.Equal(state.Advice, store.State.Advice); Assert.Single(store.State.PendingEvents);
        Assert.Empty(store.State.Receipts); Assert.Null(store.State.Strategy.Plan);
        Assert.Equal(1120, store.State.RetryAfter); Assert.Equal(1, advisor.Calls);
        advisor.Result = valid;
        await engine.AskAsync(state.CharacterId, "Review again", null, false, default);
        Assert.Equal(2, advisor.Calls); Assert.Empty(store.State.PendingEvents);
        Assert.NotNull(store.State.Strategy.Plan); Assert.Null(store.State.UncertainBatchId);
    }

    [Fact]
    public async Task ConditionalOpportunityMustAgreeWithGoalReviewBeforeEitherStepCanBeAccepted()
    {
        var state=State() with { PendingEvents=[new("session-1",new(1,"quest_accepted","10",1000))],
            FirstPendingAt=1000,LastPendingAt=1000 };
        var answer=Answer(state,1000);var first=answer.Advice!.Itinerary!.Actions[0];
        var second=first with { Id="conditional-return",Number=2,Text="If the remaining item is collected, report to the next contact.",
            Requirements=[new(11,"TurnIn")],DependsOn=[first.Id],Condition="Only after collecting the remaining item." };
        var itinerary=new ProgressionItinerary([first,second]);
        var firstOpportunity=answer.StrategyResponse!.Opportunities[0];
        var secondOpportunity=firstOpportunity with { Id="conditional-opportunity",AdviceStep=2,SuccessCriteria=second.Requirements };
        answer=answer with { Advice=answer.Advice with { Itinerary=itinerary,NextSteps=itinerary.Text },
            StrategyResponse=answer.StrategyResponse with { Opportunities=[firstOpportunity,secondOpportunity] } };
        var store=new Store(state);var advisor=new Advisor { Result=answer };var clock=new Clock();
        var engine=new ObservationEngine(store,advisor,clock);
        var failure=await Assert.ThrowsAsync<RecommendationRejectedException>(()=>engine.AskAsync(state.CharacterId,"Review",null,false,default));
        Assert.Contains("conditional-opportunity",failure.Message);Assert.Contains("adviceStep 2",failure.Message);
        Assert.Contains(state.Objectives.Items.Single().Id,failure.Message);
        Assert.Equal(state.Advice,store.State.Advice);Assert.Null(store.State.Strategy.Plan);
        Assert.Equal(state.PendingEvents,store.State.PendingEvents);Assert.Empty(store.State.Receipts);
        Assert.Null(store.State.UncertainBatchId);Assert.True(PriorityScheduling.FailedBatchUnchanged(store.State));
        clock.Seconds=1300;
        Assert.False(PriorityScheduling.Ready(store.State,clock.Seconds));Assert.Equal(1,advisor.Calls);
        // The provider must supply the complete relationship; the host never invents or repairs it.
        var review=answer.Advice.StrategicReview!;
        advisor.Result=answer with { Advice=answer.Advice with { StrategicReview=review with
            { Goals=[review.Goals.Single() with { AdviceSteps=[1,2] }] } } };
        await engine.AskAsync(state.CharacterId,"Review again",null,false,default);
        Assert.Equal(2,advisor.Calls);Assert.Empty(store.State.PendingEvents);
        Assert.Null(store.State.FailedAdviceBatchFingerprint);Assert.NotNull(store.State.Strategy.Plan);
        Assert.Equal(2,store.State.Strategy.Plan.Steps.Count);
        Assert.All(store.State.Strategy.Plan.Steps,step=>Assert.Equal([state.Objectives.Items.Single().Id],step.ObjectiveIds));
    }

    [Fact]
    public async Task DebugRecordsTheRequestAndLocalRejectionAfterTheProviderReturnedACompleteReply()
    {
        var directory = Path.Combine(Path.GetTempPath(), "AzerothAICompanion-rejected-reply-" + Guid.NewGuid());
        try
        {
            var state = State() with { PendingEvents = [new("session-1", new(1, "level_changed", "level", 1000))] };
            var store = new SqliteCharacterStore(directory); await store.SaveAsync(state, default);
            var advisor = new Advisor { Result = Answer(state, 1000) with { StrategyResponse = new([], [], [], [], [], []) } };
            var engine = new ObservationEngine(store, advisor, new Clock());
            using var worker = new BridgeWorker(new(new BridgeSettings { StateDirectory = directory }), store, engine,
                Microsoft.Extensions.Logging.Abstractions.NullLogger<BridgeWorker>.Instance);
            await Assert.ThrowsAsync<RecommendationRejectedException>(() => worker.AskAsync(state.CharacterId, "Review", null, false, default));
            Assert.Empty(worker.Status);
            var retained = (await store.LoadAsync(state.CharacterId, default))!;
            Assert.Equal("Advice update failed.", GuidanceStatus.For(retained, new(NavigationRoute.Empty("Fixture"), [], "", []), 1000));
            var rejection = Assert.Single(new SqliteLlmDebugStore(directory).Read(), entry => entry.Stage == "Rejected");
            Assert.Equal(state.CharacterId, rejection.CharacterId); Assert.NotEmpty(rejection.RequestId);
            Assert.Contains("Each selected itinerary step", rejection.Detail);
            Assert.Null((await store.LoadAsync(state.CharacterId, default))!.UncertainBatchId);
            Assert.Single((await store.LoadAsync(state.CharacterId, default))!.PendingEvents);
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (Directory.Exists(directory)) Directory.Delete(directory, true);
        }
    }

    [Fact]
    public async Task FullLoopPersistsTheSameObjectivePlanRecommendationAndCausallyUncertainOutcome()
    {
        var state = State(); var objective = state.Objectives.Items.Single();
        state = PlayerObjectives.Apply(state, new("Edit", objective.Id, objective.Definition with
            { Criteria = [new("story", "Complete the chosen quest phase", "QuestPhase", 10, "TurnIn")] }), 1000);
        var store = new Store(state); var advisor = new Advisor(); var clock = new Clock(); var engine = new ObservationEngine(store, advisor, clock);
        await engine.AskAsync(state.CharacterId, "Review my journey", null, false, default);
        var saved = store.State; Assert.Single(saved.Strategy.Plan!.Steps); Assert.Single(saved.Strategy.Recommendations);
        Assert.Equal(saved.Advice.Itinerary!.Actions[0].ObjectiveIds, saved.Strategy.Plan.Steps[0].ObjectiveIds);
        Assert.Equal(RecommendationStatus.Presented, saved.Strategy.Recommendations[0].Status);
        clock.Seconds = 1010; var newer = saved with { Sections = new(saved.Sections) };
        await engine.ImportAsync(Export(newer, "turn-in", 1010, new GameplayEvent(1, "quest_turned_in", "10", 1010)), default);
        Assert.Equal("Successful", Assert.Single(store.State.Strategy.Outcomes).Result); Assert.Equal("CausalityUnknown", store.State.Strategy.Outcomes[0].Attribution);
        Assert.Equal(ObjectiveStatus.Completed, store.State.Objectives.Items.Single().Status); Assert.Equal("Observed", store.State.Objectives.Items[0].CompletionSource);
        await engine.ImportAsync(Export(newer, "duplicate", 1010, new GameplayEvent(1, "quest_turned_in", "10", 1010)), default);
        Assert.Single(store.State.Strategy.Outcomes); Assert.Equal(1, advisor.Calls);
        var restored = JsonSerializer.Deserialize<CharacterState>(JsonSerializer.Serialize(store.State, Protocol.Json), Protocol.Json)!;
        StrategicValidation.State(restored); Assert.Equal(saved.Strategy.Plan.Id, restored.Strategy.Plan!.Id);
    }
    [Fact]
    public async Task SlowAdviceCannotOverwriteAnEditedBalanceAndLocalEditsNeverCallProvider()
    {
        var state = State(); var store = new Store(state); var advisor = new Advisor { Hold = new() }; var engine = new ObservationEngine(store, advisor, new Clock());
        var request = engine.AskAsync(state.CharacterId, "Review", null, false, default); await advisor.Started.Task;
        var changed = await engine.SaveStrategyAsync(state.CharacterId, StrategicOrchestrator.EditToken(store.State), new("Profile", Profile: new()
            { Goals = [new("lore", "Stories", 10000)], StructuredSelectionConfirmed = true }), default);
        await Assert.ThrowsAsync<ProtocolException>(() => engine.SaveStrategyAsync(state.CharacterId, StrategicOrchestrator.EditToken(state), new("Development", Development: new()), default));
        advisor.Hold.TrySetResult(); Assert.False((await request).Applied); Assert.Equal(1, advisor.Calls);
        Assert.Single(store.State.Preferences.GoalPreferences.Goals); Assert.Null(store.State.Strategy.Plan); Assert.Equal(changed.Preferences, store.State.Preferences);
    }
    [Fact]
    public async Task FailedStrategicValidationRetainsEventsAndThePreviousPlanWithoutPartialWrites()
    {
        var state = State() with { PendingEvents = [new("session-1", new(1, "level_changed", "level", 1000))] };
        var store = new Store(state); var advisor = new Advisor { Result = Answer(state, 1000) with { StrategyResponse = new([], [], [], [], [], []) } };
        var engine = new ObservationEngine(store, advisor, new Clock());
        await Assert.ThrowsAsync<RecommendationRejectedException>(() => engine.AskAsync(state.CharacterId, "Review", null, false, default));
        Assert.Equal(state.PendingEvents, store.State.PendingEvents); Assert.Equal(state.Advice, store.State.Advice);
        Assert.Null(store.State.UncertainBatchId); Assert.Equal(1120, store.State.RetryAfter); Assert.Null(store.State.Strategy.Plan);
    }
    [Fact]
    public async Task FreshUnblockedFrameReleasesDeferredPlanWithoutAnotherRequestOrObservation()
    {
        var state = State();
        var answer = StrategicPlanning.Bind(state, Answer(state, 1000), 1000);
        answer = answer with { StrategyResponse = StrategicValidation.BindSources(state, answer.StrategyResponse!, [], false, "request", 1000) };
        var candidate = state with { Advice = answer.Advice!, AssessedAt = 1000, LastAdviceBatchId = "request" };
        var immediate = StrategicOrchestrator.Commit(state, candidate, state, answer, "request", 1000, true, true, 1000);
        Assert.Null(immediate.Strategy.PendingPresentation);
        Assert.Equal(answer.Advice, immediate.Advice);
        var deferred = StrategicOrchestrator.Commit(state, candidate, state, answer, "request", 1000, true, true);
        var clock = new Clock { Seconds = 1005 };
        var store = new Store(deferred);
        var advisor = new Advisor();
        var engine = new ObservationEngine(store, advisor, clock);
        await engine.PrepareAutomaticRefreshAsync(state.CharacterId, default, unblockedAt: 1001);
        Assert.NotNull(store.State.Strategy.PendingPresentation);
        Assert.NotNull(StrategicOrchestrator.Refresh(deferred with { BlockedAtExport = true }, 1005, true, 1005).Strategy.PendingPresentation);
        await engine.PrepareAutomaticRefreshAsync(state.CharacterId, default, unblockedAt: 1005);
        Assert.Null(store.State.Strategy.PendingPresentation);
        Assert.Equal("request", store.State.LastAdviceBatchId);
        Assert.Equal(answer.Advice, store.State.Advice);
        Assert.Equal(state.ExportedAt, store.State.ExportedAt);
        Assert.Equal(state.Telemetry, store.State.Telemetry);
        Assert.Equal(0, advisor.Calls);
    }

    [Fact]
    public void DeferredPresentationKeepsPanelsAndMapTogetherAndPublishesOnlyWhenContextIsSuitable()
    {
        var state = State(); var answer = StrategicPlanning.Bind(state, Answer(state, 1000), 1000);
        answer = answer with { StrategyResponse = StrategicValidation.BindSources(state, answer.StrategyResponse!, [], false, "request", 1000) };
        var candidate = state with { Advice = answer.Advice!, AssessedAt = 1000, AssessedVersion = state.Version, LastAdviceBatchId = "request" };
        var deferred = StrategicOrchestrator.Commit(state, candidate, state, answer, "request", 1000, true, true);
        Assert.Equal(state.Advice, deferred.Advice); Assert.Equal(state.AdviceMapPins, deferred.AdviceMapPins); Assert.Equal(state.AssessedAt, deferred.AssessedAt);
        Assert.NotNull(deferred.Strategy.PendingPresentation); Assert.Null(deferred.Strategy.Plan);
        var shown = StrategicOrchestrator.Refresh(deferred with { Telemetry = new("available", 1001, new() { ["combat"] = false }) }, 1001, true);
        Assert.Null(shown.Strategy.PendingPresentation); Assert.NotNull(shown.Strategy.Plan); Assert.Equal(answer.Advice, shown.Advice);
        var stale = deferred with { Sections = new(deferred.Sections) { ["character"] = new("available", 1001, new() { ["level"] = 50 }) } };
        Assert.Null(StrategicOrchestrator.Refresh(stale, 1001, true).Strategy.PendingPresentation); Assert.Equal(state.Advice, stale.Advice);
    }
    [Fact]
    public void SetupGoalToolsKeepLiteralInterpretationsAndComplementarySuggestionsUnselectedAndPrivate()
    {
        var state = State(); var draft = new CharacterPreferences { Playstyle = new(Goals: "Enjoy the story and prepare to heal later.") };
        var update = ContextTests.Update() with { Purpose = RequestPurpose.Chat, CharacterSetup = new(draft), Question = "Identify my goals" };
        var tools = new StrategicToolSession(state, update, 1000);
        var args = JsonNode.Parse("""{"goals":[{"id":"story","title":"Enjoy the story","description":"Follow meaningful stories at my pace","kind":"Goal","scope":"character","sourceQuote":"Enjoy the story","reason":"Explicitly stated","complementary":false}]}""")!.AsObject();
        args["goals"]![0]!["equivalentIds"] = new JsonArray();
        _ = tools.Invoke("strategy_propose_goals", args); Assert.Equal("Proposed", Assert.Single(tools.SetupSuggestions).Status);
        Assert.Empty(state.Preferences.GoalPreferences.Suggestions); Assert.Empty(draft.GoalPreferences.Suggestions);
        args["goals"]![0]!["sourceQuote"] = "Become a competitive arena player";
        Assert.Throws<ArgumentException>(() => tools.Invoke("strategy_propose_goals", args)); Assert.Single(tools.SetupSuggestions);
        args["goals"]![0]!["id"] = "complement"; args["goals"]![0]!["complementary"] = true;
        _ = tools.Invoke("strategy_propose_goals", args); Assert.Equal("Suggested", tools.SetupSuggestions[1].Origin); Assert.Equal("Proposed", tools.SetupSuggestions[1].Status);
    }
    [Fact]
    public async Task InterestsAloneStayInTheDraftUntilDoneAndRejectAStaleSave()
    {
        var state = State();
        var store = new Store(state);
        var draft = state.Preferences with { Playstyle = new(Goals: "I enjoy exploration") { UnifiedDescription = true } };
        var advisor = new Advisor { Result = new("Done", [], "fake") { SetupInterests = [new("G02", 2, "I enjoy exploration")] } };
        var engine = new ObservationEngine(store, advisor, new Clock());
        var receipt = await engine.AskAsync(state.CharacterId, "Analyse", null, false, default, chat: true, setup: new(draft));
        Assert.Empty(store.State.Preferences.GoalPreferences.Interests);
        var profile = GoalSuggestions.Select(receipt.SetupDraft!.GoalPreferences, [], draft.Playstyle.Goals);
        Assert.Empty(profile.Goals);
        Assert.Equal(2, Assert.Single(profile.Interests).Weight);
        var selected = receipt.SetupDraft with { GoalPreferences = profile };
        await engine.SavePreferencesAsync(state.CharacterId, selected, default);
        Assert.Equal(1, advisor.Calls);
        Assert.Equal(2, GameplayInterests.Fit(store.State, 1000, "G02"));
        await Assert.ThrowsAsync<ProtocolException>(() => engine.SavePreferencesAsync(state.CharacterId, draft, default));
        Assert.Equal(2, GameplayInterests.Fit(store.State, 1000, "G02"));
    }

    [Fact]
    public async Task AutomaticSetupAnalysisCannotRewriteProseOrPersistGoalsBeforeFinalSave()
    {
        var state = State(); var store = new Store(state);
        var draft = state.Preferences with { SoloRole = "Unspecified", GroupRole = "Unspecified",
            Playstyle = new(Goals: "Enjoy the story, deal damage solo and heal groups") { UnifiedDescription = true } };
        var advisor = new Advisor { Result = new("Analysed", [], "fake", Memory: new([
            new("remember", "durable", "goals", "Rewritten words", "Enjoy the story", "goals", [])]))
            { SetupSoloRole = new("Damage", "deal damage solo"), SetupGroupRole = new("Healer", "heal groups"),
              SetupSuggestions = [new("story", "Enjoy the story", "Enjoy the story", "Goal", "character", "ExplicitStatement", "Enjoy the story", "", false)] } };
        var engine = new ObservationEngine(store, advisor, new Clock());
        var result = await engine.AskAsync(state.CharacterId, "Analyse my goals", null, false, default,
            chat: true, setup: new(draft));
        Assert.Equal(draft.Playstyle, result.SetupDraft!.Playstyle);
        Assert.Equal("Damage", result.SetupDraft.SoloRole);
        Assert.Equal("Healer", result.SetupDraft.GroupRole);
        Assert.Single(result.SetupDraft.GoalPreferences.Suggestions);
        Assert.Equal(state.Preferences, store.State.Preferences); Assert.Equal(state.Objectives, store.State.Objectives);
        Assert.Equal(state.Conversation, store.State.Conversation); Assert.Equal(1, advisor.Calls);
    }

    [Fact]
    public async Task ReconciledSetupReplacesBothAppendLayersAndRetiresOnlySourceFollowingAliasObjectivesOnDone()
    {
        const string description = "Enjoy the story and develop a future role";
        var profile = new GoalPreferenceProfile { StructuredSelectionConfirmed = true, InitialGoalsTextHash = NavigationNetworks.Fingerprint(description),
            Goals = [new("story", "Enjoy the story", 2500), new("alias", "The same story intention", 1500), new("role", "A future role", 6000)] };
        var state = State() with { Objectives = new(), Preferences = new() { GoalPreferences = profile,
            Playstyle = new(Goals: description) { UnifiedDescription = true, SavedAt = 900 } } };
        state = PlayerObjectives.Reconcile(state, 1000);
        foreach (var objective in state.Objectives.Items.ToList()) state = PlayerObjectives.Apply(state, new("Accept", objective.Id), 1000);
        var aliasId = state.Objectives.Items.Single(item => PlayerObjectives.SourceReference(item) == "weighted:alias").Id;
        var store = new Store(state); var advisor = new Advisor { Result = new("Reconciled", [], "fake")
        {
            SetupSuggestions =
            [new("story", "One story intention", "Enjoy the story", "Goal", "character", "Suggested", "", "Same desired outcome", true) { EquivalentIds = ["story", "alias"] },
             new("role", "A distinct future role", "Different outcome", "Goal", "character", "Suggested", "", "Separate ambition", true) { EquivalentIds = ["role"] }]
        } };
        var engine = new ObservationEngine(store, advisor, new Clock());
        var receipt = await engine.AskAsync(state.CharacterId, "Reconcile my goals", null, false, default,
            chat: true, setup: new(state.Preferences));
        Assert.Equal(2, receipt.SetupDraft!.GoalPreferences.Suggestions.Count);
        Assert.Equal(new[] { 4000, 6000 }, receipt.SetupDraft.GoalPreferences.Goals.Select(goal => goal.Weight));
        Assert.Equal(3, store.State.Preferences.GoalPreferences.Goals.Count); Assert.Equal(state.Objectives, store.State.Objectives);
        var selected = receipt.SetupDraft with { GoalPreferences = GoalSuggestions.Select(receipt.SetupDraft.GoalPreferences,
            receipt.SetupDraft.GoalPreferences.Suggestions, description) };
        await engine.SavePreferencesAsync(state.CharacterId, selected, default);
        Assert.Equal(2, store.State.Preferences.GoalPreferences.Goals.Count);
        Assert.Equal(ObjectiveStatus.Paused, store.State.Objectives.Items.Single(item => item.Id == aliasId).Status);
        Assert.Equal("Source", store.State.Objectives.Items.Single(item => item.Id == aliasId).BlockKind);
        Assert.Equal(2, StrategicPlanning.Capture(store.State, 1000).Intentions.Count);
        Assert.True(store.State.Preferences.GoalPreferences.Version > 0); Assert.Equal(1, advisor.Calls);
    }

    [Fact]
    public void StrategicLookupsUseAnImmutableCharacterViewAndRejectUnknownDatasetsAndArguments()
    {
        var state = State(); var tools = new StrategicToolSession(state, ContextTests.Update(), 1000);
        state.Objectives.Items.Clear();
        Assert.Contains("Experience class stories", JsonSerializer.Serialize(tools.Invoke("strategy_read", new() { ["dataset"] = "objectives" }), Protocol.Json));
        Assert.Throws<ArgumentException>(() => tools.Invoke("strategy_read", new() { ["dataset"] = "arbitrary-file" }));
        Assert.Throws<ArgumentException>(() => tools.Invoke("strategy_read", new() { ["dataset"] = "objectives", ["path"] = "private-file" }));
    }
    [Fact]
    public async Task ProposalCallsAreTurnOwnedIdempotentAndUnusableAfterCancellation()
    {
        var state = State(); var session = new StrategicToolSession(state, ContextTests.Update(), 1000); using var cancellation = new CancellationTokenSource();
        var router = new CodexToolRouter(); using var scope = router.Register("thread", new(new([], "client", 1000), strategy: session), cancellation.Token); scope.BindTurn("turn");
        var args = new JsonObject { ["action"] = "Create", ["objectiveId"] = "objective:child", ["title"] = "A useful prerequisite",
            ["description"] = "Reviewable preparation", ["parentId"] = state.Objectives.Items[0].Id, ["dependencies"] = new JsonArray(), ["reason"] = "Useful preparation" };
        JsonObject Call(string turn, string callId) => new() { ["id"] = callId, ["method"] = "item/tool/call", ["params"] = new JsonObject
            { ["threadId"] = "thread", ["turnId"] = turn, ["callId"] = callId, ["tool"] = "strategy_propose_objective", ["arguments"] = args.DeepClone() } };
        Assert.False((await router.RespondAsync(Call("wrong", "wrong")))["result"]!["success"]!.GetValue<bool>()); Assert.Empty(session.ObjectiveProposals);
        Assert.True((await router.RespondAsync(Call("turn", "one")))["result"]!["success"]!.GetValue<bool>());
        _ = await router.RespondAsync(Call("turn", "one")); Assert.Single(session.ObjectiveProposals); Assert.Single(state.Objectives.Items);
        cancellation.Cancel(); Assert.False((await router.RespondAsync(Call("turn", "two")))["result"]!["success"]!.GetValue<bool>()); Assert.Single(session.ObjectiveProposals);
    }
    [Fact]
    public void AModelForecastCannotEstablishReadinessAndMissingMilestoneEvidenceStaysUnknown()
    {
        var state = State(); var source = new StrategyProvenance("Model", "forecast", SqliteKnowledgeStore.ClientKey(state)!, 1000, 100000, new('A', 64));
        var milestone = new DevelopmentMilestone("milestone:test", state.Objectives.Items[0].Id, "Future capability", "A sourced prerequisite is needed", "Useful future role", "Unknown", "Proposed", [], source, 1000, 1000)
            { RequirementCriteria = [new("level", "Level", "level", 10, "Required level")] };
        Assert.Equal("Unknown", StrategicDevelopment.Assess(state, milestone, 1001).State);
        milestone = milestone with { Source = source with { Origin = "Observation", SourceId = "character", ExpiresAt = 0, ContentHash = RecommendationLifecycle.SectionHash(state, "character") } };
        Assert.Equal("Ready", StrategicDevelopment.Assess(state, milestone, 1001).State);
        var cycle = milestone with { Dependencies = [milestone.Id] }; Assert.Throws<ProtocolException>(() => StrategicDevelopment.Validate([cycle]));
    }
    [Theory]
    [InlineData("Equipment", "99", 1)] [InlineData("Talent", "12", 2)] [InlineData("Gold", "carried", 500)] [InlineData("Recipe", "123", 1)]
    public void TypedOutcomesNeedNewSupportedFactsRatherThanModelClaims(string kind, string target, long amount)
    {
        var state = State(); var before = state with { Sections = new(state.Sections)
            { ["character"] = new("available", 1000, new() { ["moneyCopper"] = 100 }), ["equipment"] = new("available", 1000, new() { ["slots"] = new JsonArray() }),
                ["talents"] = new("available", 1000, new() { ["allocatedNodes"] = new JsonArray(new JsonObject { ["nodeId"] = 12, ["ranksPurchased"] = 1 }) }) } };
        var record = new RecommendationRecord("rec:typed", "plan:typed", "step", "Journey", "A supported action", "Player's goal", [], 0, 1, 1, [], "Expected improvement", 1000, 100000,
            RecommendationStatus.Presented, 1000, "Valid", RecommendationLifecycle.Baseline(before, 1000), [], []) { OutcomeCriteria = [new("result", kind, target, amount, "A supported result")] };
        state = before with { Strategy = new() { Recommendations = [record] }, Sections = new(before.Sections)
            { ["character"] = new("available", 1010, new() { ["moneyCopper"] = 500 }),
                ["equipment"] = new("available", 1010, new() { ["slots"] = new JsonArray(new JsonObject { ["itemId"] = 99 }) }),
                ["talents"] = new("available", 1010, new() { ["allocatedNodes"] = new JsonArray(new JsonObject { ["nodeId"] = 12, ["ranksPurchased"] = 2 }) }),
                ["recipes"] = new("partial", 1010, new() { ["professions"] = new JsonArray(new JsonObject { ["recipes"] = new JsonArray(new JsonObject { ["recipeId"] = 123 }) }) }) } };
        var events = kind == "Recipe" ? new List<HistoricalEvent> { new("session-1", new(1, "recipe_learned", "123", 1010)) } : [];
        var result = StrategicOutcomes.Observe(state, events, 1010); Assert.Equal("Successful", Assert.Single(result.Strategy.Outcomes).Result);
        Assert.Equal("CausalityUnknown", result.Strategy.Outcomes[0].Attribution);
    }
    [Fact]
    public void NativeGameplayProfileControlsSaveLocallyAndRemainReviewable()
    {
        Exception? failure = null; var thread = new Thread(() =>
        {
            try
            {
                var state = State(); var calls = 0;
                using var form = new GameplayProfileForm(state, (_, expected, command) => { Assert.Equal(StrategicOrchestrator.EditToken(state), expected); calls++;
                    state = StrategicOrchestrator.Apply(state, command, 1000); return Task.FromResult(state); }) { Opacity = 0, ShowInTaskbar = false };
                form.Show(); form.Controls.Find("SaveGameplayProfile", true).OfType<Button>().Single().PerformClick(); Assert.Equal(1, calls);
                Assert.Empty(form.Controls.Find("PreferenceEvolution", true)); Assert.Single(form.Controls.Find("StrategicDiagnostics", true));
                if (Environment.GetEnvironmentVariable("AZEROTHAICOMPANION_ONBOARDING_PREVIEW") is { } directory)
                { Directory.CreateDirectory(directory); using var bitmap = new System.Drawing.Bitmap(form.Width, form.Height); form.DrawToBitmap(bitmap, new(System.Drawing.Point.Empty, form.Size)); bitmap.Save(Path.Combine(directory, "gameplay-profile.png")); }
            }
            catch (Exception error) { failure = error; }
        }); thread.SetApartmentState(ApartmentState.STA); thread.Start(); Assert.True(thread.Join(TimeSpan.FromSeconds(30))); Assert.Null(failure);
    }

    [Fact]
    public async Task SharedOnboardingSavesOneAtomicProfileAndLeavesOtherCharacterOverridesIntact()
    {
        var directory = Path.Combine(Path.GetTempPath(), "phase1-onboarding-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(directory);
        try
        {
            var store = new SqliteCharacterStore(directory); var state = State(); await store.SaveAsync(state, default);
            var shared = await store.LoadPlayerStrategyAsync(default); var advisor = new Advisor(); var engine = new ObservationEngine(store, advisor, new Clock());
            var draft = state.Preferences with { Playstyle = new(Goals: "Stories at my pace."), GoalPreferences = new()
                { Scope = "player", Version = shared.Preferences.Version, Goals = [new("story", "Stories at my pace", 10000)],
                    StructuredSelectionConfirmed = true, InitialGoalsTextHash = NavigationNetworks.Fingerprint("Stories at my pace.") } };
            await engine.SavePreferencesAsync(state.CharacterId, draft, default);
            var after = await store.LoadPlayerStrategyAsync(default); Assert.Equal(1, after.Version); Assert.Equal(10000, Assert.Single(after.Preferences.Goals).Weight);
            var restored = await new ObservationEngine(store, advisor, new Clock()).ReadAsync(state.CharacterId, default);
            Assert.Empty(restored!.Preferences.GoalPreferences.Goals); Assert.Equal("story", GoalPreferences.Effective(restored).Goals.Single().Id);
            await Assert.ThrowsAsync<ProtocolException>(() => engine.SavePreferencesAsync(state.CharacterId, draft, default)); Assert.Equal(0, advisor.Calls);
            var overridden = restored with { Preferences = restored.Preferences with { GoalPreferences = new() { Goals = [new("craft", "My own crafting focus", 10000)] } } };
            Assert.Equal("craft", GoalPreferences.Effective(overridden).Goals.Single().Id); Assert.Equal("story", after.Preferences.Goals.Single().Id);
        }
        finally { Directory.Delete(directory, true); }
    }
}
