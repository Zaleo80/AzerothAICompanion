using System.Text.Json;
using System.Text.Json.Nodes;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class PlayerMemoryTests
{
    private const long Now = 1800000000;
    private sealed class Clock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.FromUnixTimeSeconds(Now);
    }
    private sealed class Store(CharacterState state) : ICharacterStore
    {
        public CharacterState State { get; set; } = state;
        public Task<CharacterState?> LoadAsync(string id, CancellationToken token) => Task.FromResult<CharacterState?>(State);
        public Task SaveAsync(CharacterState value, CancellationToken token) { State = value; return Task.CompletedTask; }
    }
    private sealed class Advisor(Func<CharacterState, ContextUpdate, Task<Recommendation>> answer) : IAdvisor
    {
        public Task<Recommendation> RecommendAsync(CharacterState state, ContextUpdate update, CancellationToken token) => answer(state, update);
    }
    private static CharacterState State() => ContextMerger.Apply(null, ContextTests.Update()) with
    {
        Preferences = new(GroupMode: "Solo") { Playstyle = new(GroupPlay: "Solo only", Goals: "Enjoy the story") { SavedAt = 100 } },
        Advice = new(NextSteps: "1. Follow the existing plan."),
        PendingEvents = [new("session-1", new(1, "level_changed", "level", 1000))]
    };
    private static PlayerMemoryChange Remember(string text, string scope = "durable", string field = "", List<string>? replaces = null) =>
        new("remember", scope, "Player intention", text, text, field, replaces ?? []);
    private static Recommendation Answer(params PlayerMemoryChange[] changes) => new("Understood.", [], "fake", Memory: new([.. changes]));
    private static CharacterState Save(CharacterState state, PlayerMemoryChange change, string request = "request") =>
        PlayerMemory.Apply(state, state, new([change]), change.SourceQuote, request, Now).State;

    [Fact]
    public void AdditiveChatPreferenceKeepsTheJourneyAndCostsNoExtraAssessment()
    {
        var state = State() with { PendingEvents = [] };
        var plan = new StrategicPlan("plan", 1, StrategicOrchestrator.PlanningRevision(state, Now-60), "",
            state.SessionId, Now-60, [], [], "Test");
        state = state with { Strategy = state.Strategy with { Plan = plan } };
        const string note = "Consider both of my equipment sets.";
        state = Save(state with { PlayerNotes = [new("note", Now-1, note)] }, Remember(note));
        Assert.False(PlayerObjectives.PlanChanged(state));
        Assert.Null(AutomaticRefresh.Required(state, Now));
        Assert.False(ObservationEngine.AutomaticReady(state, Now));
        Assert.Contains(note, JsonSerializer.Serialize(PlayerMemory.Context(state, Now), Protocol.Json));
        var changed = Save(state, Remember("Explore another region", "goal"), "new-goal");
        Assert.True(PlayerObjectives.PlanChanged(changed));
        var status = GuidanceStatus.For(changed, new(NavigationRoute.Empty(""), [], "", []), Now, automaticRecovery: true);
        Assert.DoesNotContain("Update advice", status);
    }

    [Fact]
    public void UnifiedDescriptionIncludesLaterScopedCorrectionsWithoutRestoringOldWizardFields()
    {
        var state = State() with { Preferences = new() { Playstyle = new(Goals: "Enjoy the journey") { UnifiedDescription = true, SavedAt = 100 } } };
        var corrected = Save(state, Remember("Occasional groups later", field: "groupPlay"));
        var profile = PlayerMemory.Project(corrected, Now).Preferences.Playstyle!;
        profile.Validate(); Assert.Contains("Enjoy the journey", profile.Describe()); Assert.Contains("Occasional groups later", profile.Describe());
        Assert.Equal("Enjoy the journey", corrected.Preferences.Playstyle!.Goals); Assert.Single(corrected.PlayerMemory);
    }

    [Fact]
    public async Task LastingCorrectionSurvivesRestartPreservesOriginalWordsAndNeverChangesGameEvidenceOrThePlan()
    {
        var directory = Path.Combine(Path.GetTempPath(), "ai-memory-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new SqliteCharacterStore(directory); var initial = State();
            initial = initial with { PlayerNotes = [new("old", 90, "Solo only")] };
            await store.SaveAsync(initial, default);
            const string correction = "I now want occasional dungeons as a healer.";
            var engine = new ObservationEngine(store, new Advisor((_, _) => Task.FromResult(Answer(
                Remember(correction, field: "groupPlay", replaces: ["note:old"])))), new Clock());
            var receipt = await engine.AskAsync(initial.CharacterId, correction, null, false, default, chat: true);
            var restored = (await new SqliteCharacterStore(directory).LoadAsync(initial.CharacterId, default))!;
            var effective = PlayerMemory.Project(restored, Now);
            Assert.Equal(correction, effective.Preferences.Playstyle!.GroupPlay); Assert.Empty(effective.PlayerNotes);
            Assert.Equal("Solo only", restored.Preferences.Playstyle!.GroupPlay);
            Assert.Equal("Solo only", Assert.Single(restored.PlayerNotes).Text);
            var entry = Assert.Single(restored.PlayerMemory);
            Assert.Equal(correction, entry.SourceText); Assert.Equal(correction, entry.SourceQuote);
            Assert.Equal(receipt.BatchId, entry.SourceRequestId); Assert.Contains("Remembered:", receipt.Text);
            Assert.Equal("Solo", effective.Preferences.GroupMode); // A prose correction cannot enable group execution.
            Assert.Equal(initial.Advice, restored.Advice);
            Assert.Equal(JsonSerializer.Serialize(initial.Sections, Protocol.Json), JsonSerializer.Serialize(restored.Sections, Protocol.Json));
            Assert.Equal(initial.PendingEvents, restored.PendingEvents);
            Assert.Equal(JsonSerializer.Serialize(initial.Plan, Protocol.Json), JsonSerializer.Serialize(restored.Plan, Protocol.Json));
            Assert.Equal(initial.AssessedAt, restored.AssessedAt); Assert.Null(restored.UncertainBatchId);
            Assert.Empty(restored.BackgroundConversation); Assert.Single(restored.Conversation);
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, true); }
    }

    [Fact]
    public void SessionConstraintsExpireAtDeadlineLogoutOrSessionChangeAndCannotOverwriteLastingPreferences()
    {
        var initial = State();
        var temporary = Save(initial, Remember("I only have thirty minutes tonight.", "session") with { ExpiresAt = Now + 1800 });
        var entry = Assert.Single(PlayerMemory.Current(temporary, Now));
        Assert.Equal(Now + 1800, entry.ExpiresAt); Assert.Equal(initial.Preferences, PlayerMemory.Project(temporary, Now).Preferences);
        Assert.Empty(PlayerMemory.Current(temporary, Now + 1800));
        Assert.Empty(PlayerMemory.Current(temporary with { SessionId = "next-session" }, Now + 1));
        var logout = temporary with { History = [new("session-1", new(2, "session_ended", null, Now + 1))] };
        Assert.Empty(PlayerMemory.Current(logout, Now + 2));
        Assert.Single(temporary.PlayerMemory); // Expiry removes influence, not provenance.
        var capped = Save(initial, Remember("For this session, keep explanations brief.", "session") with { ExpiresAt = Now + 999999 });
        Assert.Equal(Now + PlayerMemory.MaximumSessionSeconds, Assert.Single(capped.PlayerMemory).ExpiresAt);
        var rejected = PlayerMemory.Apply(initial, initial, new([Remember("Only tonight", "session", "groupPlay")]), "Only tonight", "bad", Now);
        Assert.Empty(rejected.State.PlayerMemory); Assert.Contains("not saved", rejected.Notice);
    }

    [Fact]
    public void ActiveGoalCanBeExplicitlyRetiredWithoutResurrectingSupersededContext()
    {
        var state = Save(State(), Remember("Prepare for a group milestone.", "goal"));
        var goal = Assert.Single(state.PlayerMemory);
        var retirement = new PlayerMemoryChange("retire", "goal", "Milestone", "", "I am dropping that goal.", "", [goal.Id]);
        state = Save(state, retirement, "retirement");
        Assert.Empty(PlayerMemory.Current(state, Now));
        Assert.Equal("superseded", state.PlayerMemory[0].Status); Assert.Equal(2, state.PlayerMemory.Count);
        Assert.Equal("Prepare for a group milestone.", state.PlayerMemory[0].SourceText);
    }

    [Fact]
    public void AllMemoryEditsAreValidatedBeforeMutationAndNewerPlayerChangesWin()
    {
        var state = State(); var valid = Remember("I value exploration.");
        var forged = Remember("Invented preference") with { SourceQuote = "Not in the message" };
        var rejected = PlayerMemory.Apply(state, state, new([valid, forged]), valid.Text, "bad", Now);
        Assert.Empty(rejected.State.PlayerMemory);
        foreach (var bad in new[]
        {
            valid with { Replaces = ["note:another-character"] }, valid with { ProfileField = "groupMode" },
            valid with { Scope = "session", Replaces = ["profile:100:groupPlay"] },
            valid with { ExpiresAt = Now + 1 }, valid with { Action = "writeObservation" }
        }) Assert.Empty(PlayerMemory.Apply(state, state, new([bad]), valid.Text, "bad", Now).State.PlayerMemory);
        var changed = state with { Preferences = state.Preferences with { GroupMode = "Group" } };
        rejected = PlayerMemory.Apply(changed, state, new([valid]), valid.Text, "stale", Now);
        Assert.Equal(changed, rejected.State); Assert.Contains("context changed", rejected.Notice);
        Assert.Empty(PlayerMemory.Apply(state with { CharacterId = ObservationEngine.GeneralChat }, state,
            new([valid]), valid.Text, "general", Now).State.PlayerMemory);
    }

    [Fact]
    public async Task IncidentalQuestionsAndClarificationsDoNotAcquireMemoryAndBackgroundCannotWriteIt()
    {
        var store = new Store(State()); var calls = 0;
        var engine = new ObservationEngine(store, new Advisor((_, update) =>
        {
            calls++;
            return Task.FromResult(update.Purpose == RequestPurpose.Chat
                ? new Recommendation("Is that only for tonight?", [], "fake", Memory: new([], "Is that only for tonight?"))
                : Answer(Remember("Invented lasting preference")));
        }), new Clock());
        await engine.AskAsync(store.State.CharacterId, "Where is the mailbox?", null, false, default, chat: true);
        Assert.Empty(store.State.PlayerMemory);
        await engine.AskAsync(store.State.CharacterId, "Review the changes.", null, false, default);
        Assert.Empty(store.State.PlayerMemory); Assert.Equal(2, calls);
        Assert.Single(store.State.Conversation); Assert.Single(store.State.BackgroundConversation);
    }

    [Fact]
    public async Task ConcurrentPreferenceEditRejectsStaleMemoryButKeepsTheChatReply()
    {
        var store = new Store(State()); var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finish = new TaskCompletionSource<Recommendation>(TaskCreationOptions.RunContinuationsAsynchronously);
        var engine = new ObservationEngine(store, new Advisor((_, _) => { started.SetResult(); return finish.Task; }), new Clock());
        const string text = "I now prefer groups.";
        var request = engine.AskAsync(store.State.CharacterId, text, null, false, default, chat: true);
        await started.Task;
        await engine.SavePreferencesAsync(store.State.CharacterId, store.State.Preferences with { GroupMode = "Group" }, default);
        finish.SetResult(Answer(Remember(text, field: "groupPlay")));
        var receipt = await request;
        Assert.Empty(store.State.PlayerMemory); Assert.Equal("Group", store.State.Preferences.GroupMode);
        Assert.Contains("not saved", receipt.Text); Assert.Single(store.State.Conversation);
    }

    [Fact]
    public async Task ManualProfileSaveSupersedesCorrectionsWithoutLosingTheirAuditOrAnUnrelatedMemory()
    {
        var state = Save(State(), Remember("Open to groups.", field: "groupPlay"));
        state = Save(state, Remember("Avoid story spoilers."), "story");
        var store = new Store(state); var engine = new ObservationEngine(store,
            new Advisor((_, _) => throw new InvalidOperationException("Saving preferences must stay local")), new Clock());
        await engine.SavePreferencesAsync(state.CharacterId, state.Preferences with
            { Playstyle = state.Preferences.Playstyle! with { GroupPlay = "I prefer solo again." } }, default);
        Assert.Equal("I prefer solo again.", PlayerMemory.Project(store.State, Now).Preferences.Playstyle!.GroupPlay);
        Assert.Equal(2, store.State.PlayerMemory.Count); Assert.Single(PlayerMemory.Current(store.State, Now));
        var json = JsonSerializer.Serialize(store.State, Protocol.Json);
        Assert.DoesNotContain("profileHistory", json);
        Assert.DoesNotContain("Solo only", json);
        Assert.Empty(CharacterGuidance.Reset(store.State).PlayerMemory);
    }

    [Fact]
    public void LegacyProfileSnapshotsAreDroppedOnRoundTrip()
    {
        var old = JsonSerializer.SerializeToNode(State(), Protocol.Json)!;
        old["profileHistory"] = JsonNode.Parse("""[{"profile":{"goals":"Archived words"}}]""");
        old["preferences"]!["goalPreferences"]!["history"] = JsonNode.Parse("""[{"reason":"Archived balance"}]""");
        var current = old.Deserialize<CharacterState>(Protocol.Json)!;
        Assert.Equal("Enjoy the story", current.Preferences.Playstyle!.Goals);
        Assert.DoesNotContain("Archived", JsonSerializer.Serialize(current, Protocol.Json));
    }

    [Fact]
    public async Task GoalAnalysisRequiresGoalsAndCannotApplyChatMemoryInstead()
    {
        var store = new Store(State()); var before = store.State;
        var draft = before.Preferences with { Playstyle = new(GroupPlay: "Clarify my group intentions") };
        const string correction = "Occasional groups later, mostly solo now.";
        var engine = new ObservationEngine(store, new Advisor((_, update) =>
        {
            Assert.NotNull(update.CharacterSetup); Assert.Equal(draft, update.CharacterSetup.Draft);
            Assert.Null(update.ChatLocation);
            return Task.FromResult(Answer(Remember(correction, field: "groupPlay")));
        }), new Clock());
        await Assert.ThrowsAsync<RecommendationRejectedException>(() => engine.AskAsync(before.CharacterId, correction, null, false, default,
            chat: true, setup: new(draft)));
        Assert.Equal(before.Preferences, store.State.Preferences);
        Assert.Empty(store.State.PlayerMemory); Assert.Empty(store.State.Conversation); Assert.Empty(store.State.Receipts);
        Assert.Null(store.State.ChatUncertainBatchId); Assert.Equal(before.Advice, store.State.Advice);
        Assert.Equal(before.PendingEvents, store.State.PendingEvents); Assert.Equal(before.Sections, store.State.Sections);
        Assert.DoesNotContain("Occasional groups", JsonSerializer.Serialize(store.State, Protocol.Json));
    }

    [Fact]
    public void MalformedMemoryIsIsolatedFromTheChatReply()
    {
        Assert.True(PlayerMemory.Read(JsonNode.Parse("""{"memory":{"changes":"bad","clarification":""}}"""))!.Invalid);
    }

    [Fact]
    public async Task GoalAnalysisSendsOnlyCurrentIntentAndOffersNoChatEdits()
    {
        var rpc = new ChatGptAdvisorTests.FakeRpc { Response = """
            {"text":"Goals analysed.","soloRole":{"role":"Damage","sourceQuote":"deal damage alone"},
             "groupRole":{"role":"Healer","sourceQuote":"heal friends"}}
            """ };
        var state = State();
        const string description = "I deal damage alone and heal friends";
        var draft = state.Preferences with { Playstyle = new(Goals: description) { UnifiedDescription = true } };
        var update = ContextTests.Update() with { Purpose = RequestPurpose.Chat, CharacterSetup = new(draft) };
        var answer = await new ChatGptAdvisor(rpc, "fixture", "fixture").RecommendAsync(state, update, default);
        Assert.Equal(new SetupRole("Damage", "deal damage alone"), answer.SetupSoloRole);
        Assert.Equal(new SetupRole("Healer", "heal friends"), answer.SetupGroupRole);
        var thread = rpc.Calls.Single(call => call.Method == "thread/start").Parameters;
        Assert.Equal("strategy_propose_goals", Assert.Single(thread["dynamicTools"]!.AsArray())!["name"]!.GetValue<string>());
        Assert.DoesNotContain("Windows manages scoped playerMemory", thread["baseInstructions"]!.GetValue<string>());
        var turn = rpc.Calls.Single(call => call.Method == "turn/start").Parameters;
        var input = JsonNode.Parse(turn["input"]![0]!["text"]!.GetValue<string>())!.AsObject();
        Assert.Equal("characterSetup", Assert.Single(input).Key);
        Assert.Equal(description, input["characterSetup"]!["description"]!.GetValue<string>());
        Assert.DoesNotContain("Solo only", input.ToJsonString());
        var fields = turn["outputSchema"]!["properties"]!.AsObject();
        Assert.Equal(new[] { "text", "soloRole", "groupRole" }, fields.Select(pair => pair.Key));
        foreach (var key in new[] { "soloRole", "groupRole" })
            Assert.Equal(CharacterPreferences.Roles, fields[key]!["properties"]!["role"]!["enum"]!.Deserialize<string[]>());
    }

    [Theory]
    [InlineData("Unspecified", "Tank", "tank", "Tank")]
    [InlineData("Damage", "Tank", "tank", "Damage")]
    [InlineData("Unspecified", "Tank", "missing", "Unspecified")]
    [InlineData("Unspecified", "Tank", " ", "Unspecified")]
    [InlineData("Unspecified", "Other", "tank", "Unspecified")]
    public void SetupRolesRequireSupportedWordingAndRespectExistingChoices(string current, string role, string quote, string expected)
        => Assert.Equal(expected, new SetupRole(role, quote).Resolve(current, "I tank for friends"));

    [Fact]
    public void CompactIntentKeepsExplicitLegacyAnswersButOmitsBlankAnswersAndWizardState()
    {
        var state = State();
        var input = CompactAdviceContext.Preferences(state.Preferences);
        Assert.Equal("Solo only", input["playstyle"]!["groupPlay"]!.GetValue<string>());
        Assert.Null(input["playstyle"]!["soloPlay"]);
        Assert.Null(input["needsOnboarding"]);
        Assert.Null(input["goalPreferences"]!["initialGoalsTextHash"]);
        var memory = JsonSerializer.SerializeToNode(PlayerMemory.Context(state, Now), Protocol.Json);
        Assert.Equal(2, memory!["references"]!.AsArray().Count);
    }

    [Fact]
    public async Task SubscriptionUsesEffectivePreferencesScopedMemoryAndAdditiveChatSchema()
    {
        var rpc = new ChatGptAdvisorTests.FakeRpc { Response = """
            {"text":"Understood","sources":[],"memory":{"changes":[{"action":"remember","scope":"session","topic":"Time",
            "text":"Thirty minutes tonight","sourceQuote":"Thirty minutes tonight","profileField":"","replaces":[],"expiresAt":0}],"clarification":""}}
            """ };
        var state = Save(State(), Remember("Groups later.", field: "groupPlay"));
        state = state with { Preferences = state.Preferences with { BankAlt = new(true, "Vault Keeper") } };
        var update = ContextTests.Update() with { ObservedAt = Now, Purpose = RequestPurpose.Chat, Question = "Thirty minutes tonight" };
        var answer = await new ChatGptAdvisor(rpc, "fixture", "fixture").RecommendAsync(state, update, default);
        Assert.Equal("session", Assert.Single(answer.Memory!.Changes).Scope);
        var turn = rpc.Calls.Single(call => call.Method == "turn/start").Parameters;
        var input = JsonNode.Parse(turn["input"]![0]!["text"]!.GetValue<string>())!;
        Assert.Equal("Groups later.", input["characterPreferences"]!["playstyle"]!["groupPlay"]!.GetValue<string>());
        Assert.Equal("Vault Keeper", input["characterPreferences"]!["bankAlt"]!["name"]!.GetValue<string>());
        Assert.Single(input["effectivePlayerMemory"]!["current"]!.AsArray());
        Assert.NotNull(turn["outputSchema"]!["properties"]!["memory"]);
        Assert.Null(turn["outputSchema"]!["properties"]!["nextSteps"]);
        if (EngineFixture.Official)
        {
            Assert.Contains("Windows manages scoped playerMemory", rpc.Calls.Single(call => call.Method == "thread/start").Parameters["baseInstructions"]!.GetValue<string>());
        }
    }

    [Fact]
    public async Task ScopedMemoryReachesAssessmentDeltasAndNavigationWithoutLeakingArchivedMessageText()
    {
        var state = State(); const string correction = "Groups later.";
        state = state with { Preferences = state.Preferences with { BankAlt = new(true, "Vault Keeper") } };
        var change = Remember(correction, field: "groupPlay");
        state = PlayerMemory.Apply(state, state, new([change]), correction + " Incidental private question.", "source", Now).State;
        var rpc = new ChatGptAdvisorTests.FakeRpc(); var advisor = new ChatGptAdvisor(rpc, "fixture", "fixture");
        var update = ContextTests.Update() with { ObservedAt = Now };
        var response = await advisor.RecommendAsync(state, update, default);
        var delta = ContextTests.Update("delta", 1, 2, "delta") with { ObservedAt = Now + 1, Sections = [] };
        state = ContextMerger.Apply(state with { ProviderResponseId = response.ProviderResponseId, RequestsSinceRefresh = 1 }, delta);
        await advisor.RecommendAsync(state, delta, default);
        foreach (var turn in rpc.Calls.Where(call => call.Method == "turn/start"))
        {
            var inputText = turn.Parameters["input"]![0]!["text"]!.GetValue<string>();
            var input = JsonNode.Parse(inputText)!;
            Assert.Equal(correction, input["characterPreferences"]!["playstyle"]!["groupPlay"]!.GetValue<string>());
            Assert.Equal("Vault Keeper", input["characterPreferences"]!["bankAlt"]!["name"]!.GetValue<string>());
            Assert.NotNull(input["effectivePlayerMemory"]); Assert.DoesNotContain("Incidental private question", inputText);
            Assert.Equal(100, input["characterPreferences"]!["playstyle"]!["savedAt"]!.GetValue<long>());
        }
        var navigation = JsonNode.Parse(NavigationRequests.Input(state, Now + 1))!;
        Assert.Equal(correction, navigation["characterPreferences"]!["playstyle"]!["groupPlay"]!.GetValue<string>());
        Assert.Equal("Vault Keeper", navigation["characterPreferences"]!["bankAlt"]!["name"]!.GetValue<string>());
        Assert.NotNull(navigation["effectivePlayerMemory"]);
        Assert.Equal("Enjoy the story", state.Preferences.Playstyle!.Goals);
    }

    [Fact]
    public async Task MemoryCorrectionDuringAssessmentPreservesPreviousAdviceAndPendingEvents()
    {
        var store = new Store(State()); var original = store.State;
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finish = new TaskCompletionSource<Recommendation>(TaskCreationOptions.RunContinuationsAsynchronously);
        const string text = "I value exploration.";
        var engine = new ObservationEngine(store, new Advisor((_, update) =>
        {
            if (update.Purpose == RequestPurpose.Chat) return Task.FromResult(Answer(Remember(text)));
            started.SetResult(); return finish.Task;
        }), new Clock());
        var assessment = engine.AskAsync(store.State.CharacterId, "Review the changes.", null, false, default);
        await started.Task;
        await engine.AskAsync(store.State.CharacterId, text, null, false, default, chat: true);
        finish.SetResult(new("An old recommendation", [], "old", Advice: new(NextSteps: "1. Outdated route.")));
        Assert.False((await assessment).Applied);
        Assert.Equal(original.Advice, store.State.Advice); Assert.Equal(original.PendingEvents, store.State.PendingEvents);
        Assert.Single(store.State.PlayerMemory); Assert.Null(store.State.UncertainBatchId);
    }

    [Fact]
    public async Task StructuredClarificationIsVisibleWithoutSavingAnUnresolvedPreference()
    {
        var store = new Store(State());
        var engine = new ObservationEngine(store, new Advisor((_, _) => Task.FromResult(new Recommendation(
            "Understood.", [], "fake", Memory: new([], "Only tonight, or as your ongoing preference?")))), new Clock());
        var receipt = await engine.AskAsync(store.State.CharacterId, "Maybe do more groups.", null, false, default, chat: true);
        Assert.Contains("Only tonight", receipt.Text); Assert.Empty(store.State.PlayerMemory);
        Assert.Equal(receipt.Text, Assert.Single(store.State.Conversation).Answer);
    }

    [Fact]
    public void CorrectedProfilesRespectTheCombinedWritingLimit()
    {
        var text = new string('x', 4000);
        var state = State() with { Preferences = new() { Playstyle = new(text, text, text, text, text) } };
        var result = PlayerMemory.Apply(state, state, new([Remember("An extra goal", field: "goals")]), "An extra goal", "oversized", Now);
        Assert.Empty(result.State.PlayerMemory); Assert.Contains("limits", result.Notice);
    }

}
