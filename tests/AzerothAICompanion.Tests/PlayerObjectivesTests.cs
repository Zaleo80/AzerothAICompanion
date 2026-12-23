using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows.Forms;
using AzerothAICompanion.Bridge;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class PlayerObjectivesTests
{
    private const long Now = 1000;
    private static CharacterState State() => ContextMerger.Apply(null, ContextTests.Update()) with
    { Preferences = new() { Playstyle = new(PaceAndStory: "Enjoy the story without rushing.") } };
    private static CharacterState Create(CharacterState state, string id, ObjectiveDefinition? definition = null) =>
        PlayerObjectives.Apply(state, new("Create", "objective:" + id, definition ?? new("A useful " + id + " goal")), Now);
    private static CharacterState Accept(CharacterState state, string id) => PlayerObjectives.Apply(state, new("Accept", "objective:" + id), Now);
    private static PlayerObjective Find(CharacterState state, string id) => state.Objectives.Items.Single(item => item.Id == "objective:" + id);
    private static ObjectiveCriterion Quest(string id = "turn-in", int quest = 42) => new(id, "Turn in the chosen quest.", "QuestPhase", quest, "TurnIn");

    [Fact]
    public void MigrationCreatesStableReviewableProposalsWithOriginalWordingAndDoesNotConvertNotesOrSessionWishes()
    {
        var state = State() with
        {
            Preferences = new() { Playstyle = new(Goals: "Experience the next class story.") { SavedAt = 800 } },
            PlayerNotes = [new("mixed", 700, "A mixed note and an incidental question.")],
            PlayerMemory = [new("memory:goal", "role", "Prepare for group healing.", "goal", 900,
                "chat", "Later I want to heal groups. Where is the inn?", "Later I want to heal groups.", "session-1", 0, "", 800, []),
                new("memory:session", "time", "A short trip tonight.", "session", 950,
                    "chat-2", "A short trip tonight.", "A short trip tonight.", "session-1", 1200, "", 800, [])]
        };
        var before = JsonSerializer.Serialize(state, Protocol.Json);
        var migrated = PlayerObjectives.Reconcile(state, Now);
        Assert.Equal(2, migrated.Objectives.Items.Count);
        Assert.All(migrated.Objectives.Items, objective => Assert.Equal(ObjectiveStatus.Proposed, objective.Status));
        var memory = migrated.Objectives.Items.Single(objective => objective.Source.ReferenceId == "memory:goal");
        Assert.Equal(900, memory.CreatedAt); Assert.Equal(900, memory.Source.RecordedAt);
        Assert.Equal("Later I want to heal groups. Where is the inn?", memory.Source.OriginalText);
        Assert.Equal("Later I want to heal groups.", memory.Source.SourceQuote);
        Assert.Equal("Prepare for group healing.", memory.Definition.Description);
        Assert.Equal(before, JsonSerializer.Serialize(state, Protocol.Json));
        Assert.Equal(JsonSerializer.Serialize(migrated, Protocol.Json), JsonSerializer.Serialize(PlayerObjectives.Reconcile(migrated, 1100), Protocol.Json));
        Assert.Equal(3, StrategicPlanning.Capture(migrated, Now).Intentions.Count);
        Assert.Equal(state.Advice, migrated.Advice); Assert.Empty(migrated.PendingEvents); Assert.Empty(migrated.Objectives.RecentChanges);
    }

    [Fact]
    public void AcceptedSourceObjectiveOwnsPursuitWithoutDuplicatingOrRevivingTheOriginalMemoryGoal()
    {
        var state = PlayerObjectives.Reconcile(State() with { Preferences = new() { Playstyle = new(Goals: "Explore at my own pace.") { SavedAt = 900 } } }, Now);
        var objective = Assert.Single(state.Objectives.Items);
        state = PlayerObjectives.Apply(state, new("Accept", objective.Id), Now);
        var intention = Assert.Single(StrategicPlanning.Capture(state, Now).Intentions);
        Assert.Equal(objective.Id, intention.ObjectiveId);
        Assert.DoesNotContain("profile:", intention.Id);
        state = PlayerObjectives.Apply(state, new("Pause", objective.Id), Now + 1);
        Assert.Empty(StrategicPlanning.Capture(state, Now + 1).Intentions);
        state = PlayerObjectives.Apply(state, new("Resume", objective.Id), Now + 2);
        state = PlayerObjectives.Apply(state, new("Complete", objective.Id), Now + 3);
        Assert.Empty(StrategicPlanning.Capture(state, Now + 3).Intentions);
        Assert.Equal("Explore at my own pace.", state.Preferences.Playstyle!.Goals);
        Assert.Equal("Manual", Assert.Single(state.Objectives.Items).CompletionSource);
        Assert.Empty(state.History); Assert.Empty(state.NextStepChecks);
    }

    [Fact]
    public void SupersedingAStatedGoalPausesItsAcceptedObjectiveAndPreservesTheOriginalDefinitionAndSource()
    {
        var state = State() with { Preferences = new() { Playstyle = new(Goals: "An earlier ambition.") { SavedAt = 900 } } };
        state = PlayerObjectives.Reconcile(state, Now); var old = Assert.Single(state.Objectives.Items);
        state = PlayerObjectives.Apply(state, new("Accept", old.Id), Now);
        state = state with { Preferences = new() { Playstyle = new(Goals: "A different ambition.") { SavedAt = 1001 } } };
        state = PlayerObjectives.Reconcile(state, 1002);
        Assert.Equal(ObjectiveStatus.Paused, state.Objectives.Items.Single(item => item.Id == old.Id).Status);
        Assert.Contains(state.Objectives.Items, item => item.Source.OriginalText == "A different ambition." && item.Status == ObjectiveStatus.Proposed);
        Assert.Equal(old.Source, state.Objectives.Items.Single(item => item.Id == old.Id).Source);
        state = PlayerObjectives.Apply(state, new("Resume", old.Id), 1003);
        var confirmed = state.Objectives.Items.Single(item => item.Id == old.Id);
        Assert.Equal(ObjectiveStatus.Active, confirmed.Status); Assert.False(confirmed.FollowsSource); Assert.Equal(old.Source, confirmed.Source);
        Assert.Equal(ObjectiveStatus.Active, PlayerObjectives.Reconcile(state, 1004).Objectives.Items.Single(item => item.Id == old.Id).Status);
    }

    [Fact]
    public void HierarchiesAndDependenciesRejectCyclesAndUnblockWithoutInventingProgress()
    {
        var state = Create(State(), "parent"); state = Create(state, "prepare");
        state = Create(state, "child", new("Child stage", ParentId: "objective:parent", Dependencies: ["objective:prepare"]));
        state = Accept(Accept(Accept(state, "parent"), "prepare"), "child");
        Assert.Equal(ObjectiveStatus.Blocked, Find(state, "child").Status);
        Assert.Contains("prepare", Find(state, "child").BlockingReason);
        Assert.Throws<ProtocolException>(() => PlayerObjectives.Apply(state, new("Complete", "objective:parent"), Now));
        var original = JsonSerializer.Serialize(state, Protocol.Json);
        Assert.Throws<ProtocolException>(() => PlayerObjectives.Apply(state, new("Edit", "objective:prepare",
            Find(state, "prepare").Definition with { Dependencies = ["objective:child"] }), Now));
        Assert.Throws<ProtocolException>(() => PlayerObjectives.Apply(state, new("Edit", "objective:child",
            Find(state, "child").Definition with { Dependencies = ["objective:parent"] }), Now));
        Assert.Throws<ProtocolException>(() => Create(state, "foreign", new("Invalid reference", Dependencies: ["objective:another-character"])));
        Assert.Equal(original, JsonSerializer.Serialize(state, Protocol.Json));
        state = PlayerObjectives.Apply(state, new("Complete", "objective:prepare"), Now + 1);
        Assert.Equal(ObjectiveStatus.Active, Find(state, "child").Status);
        state = PlayerObjectives.Apply(state, new("Complete", "objective:child"), Now + 2);
        var progress = PlayerObjectives.Progress(state, Find(state, "parent"));
        Assert.Equal(1, progress.CompletedChildren); Assert.Equal(1, progress.Children); Assert.True(progress.Qualitative);
        Assert.Equal(ObjectiveStatus.Active, Find(state, "parent").Status);
    }

    [Fact]
    public async Task UnchangedGoalsKeepTheirObjectiveIdentityWhenOtherOnboardingAnswersAreSaved()
    {
        var state = PlayerObjectives.Reconcile(State() with { Preferences = new()
            { Playstyle = new(Goals: "Experience the chosen story.") { SavedAt = 900 } } }, Now);
        var original = Assert.Single(state.Objectives.Items);
        state = PlayerObjectives.Apply(state, new("Accept", original.Id), Now);
        var ledgerRevision = state.Objectives.Revision;
        var store = new Store(state); var advisor = new Advisor(); var engine = new ObservationEngine(store, advisor, new Clock());
        await engine.SavePreferencesAsync(state.CharacterId, state.Preferences with
            { Playstyle = state.Preferences.Playstyle! with { Experience = "Returning to this class." } }, default);
        var retained = Assert.Single(store.State.Objectives.Items);
        Assert.Equal(original.Id, retained.Id); Assert.Equal(ObjectiveStatus.Active, retained.Status);
        Assert.Equal(original.Source, retained.Source); Assert.Equal(original.CreatedAt, retained.CreatedAt);
        Assert.Equal(ledgerRevision, store.State.Objectives.Revision);
        Assert.NotEqual(retained.Source.ReferenceId, PlayerObjectives.SourceReference(retained));
        Assert.Equal(retained.Id, Assert.Single(StrategicPlanning.Capture(store.State, Now).Intentions).ObjectiveId);
        await engine.SavePreferencesAsync(state.CharacterId, store.State.Preferences with
            { Playstyle = store.State.Preferences.Playstyle! with { Goals = "A different chosen story." } }, default);
        Assert.Equal(ObjectiveStatus.Paused, store.State.Objectives.Items.Single(item => item.Id == original.Id).Status);
        Assert.Contains(store.State.Objectives.Items, item => item.Status == ObjectiveStatus.Proposed && item.Source.OriginalText == "A different chosen story.");
        Assert.Equal(0, advisor.Calls);
    }

    [Theory]
    [InlineData("Complete", false)]
    [InlineData("Pause", false)]
    [InlineData("Resume", false)]
    [InlineData("Accept", true)]
    public void IllegalLifecycleTransitionsAreAtomic(string action, bool accepted)
    {
        var state = Create(State(), "one"); if (accepted) state = Accept(state, "one");
        var before = JsonSerializer.Serialize(state, Protocol.Json);
        Assert.Throws<ProtocolException>(() => PlayerObjectives.Apply(state, new(action, "objective:one"), Now));
        Assert.Equal(before, JsonSerializer.Serialize(state, Protocol.Json));
    }

    [Theory]
    [InlineData("old")]
    [InlineData("removed")]
    [InlineData("location")]
    [InlineData("wrong-client")]
    public void UnrelatedOldOrIncompatibleEvidenceCannotCompleteAnObjective(string problem)
    {
        var state = Accept(Create(State(), "quest", new("Quest milestone", Criteria: [Quest()])), "quest");
        var kind = problem == "removed" ? "quest_removed" : problem == "location" ? "dungeon_completed" : "quest_turned_in";
        if (problem == "wrong-client") state.Sections["client"].Data!["build"] = "99999";
        var after = PlayerObjectives.Observe(state, [new("session-1", new(1, kind, "42", problem == "old" ? 999 : 1001))], "export", 1002);
        Assert.Equal(ObjectiveStatus.Active, Find(after, "quest").Status); Assert.Empty(Find(after, "quest").Evidence);
    }

    [Fact]
    public async Task ImportedQuestEvidenceIsOwnedDatedDeduplicatedAndSurvivesRestartWithoutCausalClaims()
    {
        var directory = Path.Combine(Path.GetTempPath(), "AzerothAICompanion-objectives-" + Guid.NewGuid().ToString("N"));
        try
        {
            var state = Accept(Create(State(), "quest", new("Complete a chosen quest", Criteria: [Quest()])), "quest");
            var store = new SqliteCharacterStore(directory); await store.SaveAsync(state, default);
            var advisor = new Advisor(); var engine = new ObservationEngine(store, advisor, new Clock { Seconds = 1005 });
            var export = new ObservationExport(2, state.CharacterId, state.SessionId, "quest-result", 1002, state.Sections,
                [new(1, "quest_turned_in", "42", 1002)], null, false);
            var observed = await engine.ImportAsync(export, default);
            var done = Find(observed, "quest"); var proof = Assert.Single(done.Evidence);
            Assert.Equal(ObjectiveStatus.Completed, done.Status); Assert.Equal("Observed", done.CompletionSource);
            Assert.Equal(1002, done.CompletedAt); Assert.Equal(1002, proof.ObservedAt);
            Assert.Equal("Forever/1.60.1/71139", proof.ClientKey); Assert.Equal("quest-result", proof.SourceId);
            Assert.Equal(state.SessionId, proof.SessionId); Assert.Equal(64, proof.ContentHash.Length);
            Assert.Equal(0, advisor.Calls); Assert.Single(observed.PendingEvents);
            var replay = await engine.ImportAsync(export, default);
            Assert.Equal(observed.Objectives.Revision, replay.Objectives.Revision);
            var restored = (await new SqliteCharacterStore(directory).LoadAsync(state.CharacterId, default))!;
            Assert.Equal(proof, Assert.Single(Find(restored, "quest").Evidence));
            Assert.Empty(restored.Research); Assert.Empty(restored.PlayerMemory); Assert.DoesNotContain(restored.Objectives.RecentChanges, entry => entry.Action == "AdviceFollowed");
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, true); }
    }

    [Fact]
    public void CriteriaEditsArchiveOriginalProofAndManualChildCompletionCannotBecomeAnObservedParentOutcome()
    {
        var state = Accept(Create(State(), "parent", new("Parent", Criteria: [Quest(), new("review", "Review readiness manually.")])), "parent");
        state = PlayerObjectives.Observe(state, [new(state.SessionId, new(1, "quest_turned_in", "42", 1001))], "export-one", 1002);
        var proof = Assert.Single(Find(state, "parent").Evidence);
        state = PlayerObjectives.Apply(state, new("Edit", "objective:parent", Find(state, "parent").Definition with
        { Criteria = [new("different", "A different manual criterion.")] }), 1003);
        Assert.Empty(Find(state, "parent").Evidence);
        Assert.Equal(proof, Assert.Single(Find(state, "parent").ArchivedEvidence).Evidence);
        state = Create(state, "child", new("Child", ParentId: "objective:parent")); state = Accept(state, "child");
        state = PlayerObjectives.Apply(state, new("Complete", "objective:child"), 1004);
        state = PlayerObjectives.Observe(state, [], "no-new-event", 1005);
        Assert.Equal(ObjectiveStatus.Active, Find(state, "parent").Status);
        Assert.Equal("Manual", Find(state, "child").CompletionSource);
    }

    [Fact]
    public void SameBatchDependencyOutcomesAreResolvedInAnyInsertionOrder()
    {
        var state = Create(State(), "first", new("Preparation", Criteria: [Quest("first", 41)]));
        state = Create(state, "later", new("Later outcome", Dependencies: ["objective:first"], Criteria: [Quest("later", 42)]));
        state = Accept(Accept(state, "later"), "first");
        Assert.Equal(ObjectiveStatus.Blocked, Find(state, "later").Status);
        state = state with { Objectives = state.Objectives with { Items = state.Objectives.Items.AsEnumerable().Reverse().ToList() } };
        var observed = PlayerObjectives.Observe(state, [new(state.SessionId, new(2, "quest_turned_in", "42", 1002)),
            new(state.SessionId, new(1, "quest_turned_in", "41", 1001))], "batch", 1003);
        Assert.All(observed.Objectives.Items, item => Assert.Equal(ObjectiveStatus.Completed, item.Status));
    }

    [Fact]
    public async Task ObjectiveEditsAreLocalWorkWithConcurrencyProtectionAndRejectLateAdvice()
    {
        var state = Accept(Create(State(), "journey"), "journey") with
        { PendingEvents = [new("session-1", new(1, "quest_accepted", "42", Now))] };
        var advisor = new Advisor { Hold = new() }; var store = new Store(state); var engine = new ObservationEngine(store, advisor, new Clock());
        var ask = engine.AskAsync(state.CharacterId, "Assess the journey", null, false, default);
        await advisor.Started.Task;
        var expected = PlayerObjectives.EditToken(store.State);
        var changed = await engine.SaveObjectiveAsync(state.CharacterId, expected, new("Pause", "objective:journey"), default);
        await Assert.ThrowsAsync<ProtocolException>(() => engine.SaveObjectiveAsync(state.CharacterId, expected, new("Resume", "objective:journey"), default));
        Assert.Equal(ObjectiveStatus.Active, Find(advisor.Captured!, "journey").Status);
        advisor.Hold.SetResult(); Assert.False((await ask).Applied);
        Assert.Equal(ObjectiveStatus.Paused, Find(store.State, "journey").Status);
        Assert.Equal(state.PendingEvents, store.State.PendingEvents); Assert.Equal(state.Advice, store.State.Advice);
        Assert.Equal(1, advisor.Calls); Assert.Empty(changed.AutomaticAttempts); Assert.Equal(state.LastAutomaticAttemptAt, changed.LastAutomaticAttemptAt);
    }

    [Fact]
    public void GoalLinksAreDerivedOnceForAdviceChecklistAndMapAndManualChecksDoNotCompleteObjectives()
    {
        var state = JourneyAcceptanceTests.State(); var destinations = LocalNavigationPlanner.Destinations(state, Now);
        state = Accept(Create(state, "story", new("Enjoy this story", Constraints: ["No unnecessary detours."])), "story");
        state = Accept(Create(state, "preparation", new("Prepare for a future group role")), "preparation");
        var snapshot = StrategicPlanning.Capture(state, Now);
        var answer = StrategicPlanning.Bind(state, new("Reviewed", [], "fake", Advice: state.Advice with
        {
            StrategicReview = new(snapshot.Revision, [
                new("objective:story", "Advancing", [1, 2, 3], "This whole journey serves the chosen story.", "Its conditional return.", ""),
                new("objective:preparation", "Advancing", [1], "Share the existing preparation stop.", "Review useful role preparation.", "")])
        }), Now);
        state = state with { Advice = answer.Advice! };
        Assert.Equal(new[] { "objective:story", "objective:preparation" }, state.Advice.Itinerary!.Actions[0].ObjectiveIds);
        Assert.Equal(destinations, LocalNavigationPlanner.Destinations(state, Now));
        var marker = state.AdviceMapPins.Single(pin => pin.ItineraryKey == "preparation");
        var detail = SelectedPoiContext.From(marker, state, Now);
        Assert.Contains("Supports your goal: Enjoy this story", detail.Facts);
        Assert.Contains("Supports your goal: Prepare for a future group role", detail.Facts);
        Assert.Equal(3, NextStepChecklist.Current(state, Now).Count);
        state = NextStepChecklist.Set(state, NextStepChecklist.Current(state, Now)[0].Key, true, Now + 1);
        Assert.All(state.Objectives.Items, item => Assert.Equal(ObjectiveStatus.Active, item.Status));
        state = PlayerObjectives.Apply(state, new("Pause", "objective:story"), Now + 2);
        Assert.True(PlayerObjectives.PlanChanged(state)); Assert.True(NavigationPlanner.AwaitingAssessment(state));
        Assert.True(BriefingPresentation.From(state.Advice, state).AwaitingAssessment);
        Assert.Equal(new[] { "Enjoy this story", "Prepare for a future group role" }, PlayerObjectives.StepGoals(state, 1));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SnapshotAndDeltaPlanningReceiveAcceptedObjectivesAndOriginalPlaystyle(bool pathfinding)
    {
        var state = Accept(Create(State(), "long-term", new("Prepare a later role", Priority: 70, Constraints: ["Stay within carried money."])), "long-term")
            with { NavigationOptions = new(Enabled: pathfinding) };
        var rpc = new ChatGptAdvisorTests.FakeRpc(); var advisor = new ChatGptAdvisor(rpc, "fixture", "fixture");
        var first = await advisor.RecommendAsync(state, ContextTests.Update(), default);
        var delta = ContextTests.Update("delta", 1, 2, "second") with { Sections = new() };
        await advisor.RecommendAsync(ContextMerger.Apply(state with { ProviderResponseId = first.ProviderResponseId, RequestsSinceRefresh = 1 }, delta), delta, default);
        foreach (var call in rpc.Calls.Where(call => call.Method == "turn/start"))
        {
            var input = JsonNode.Parse(call.Parameters["input"]![0]!["text"]!.GetValue<string>())!;
            var objective = Assert.Single(input["playerObjectives"]!["items"]!.AsArray())!;
            Assert.Equal("Active", objective["status"]!.GetValue<string>()); Assert.Equal(70, objective["definition"]!["priority"]!.GetValue<int>());
            Assert.Equal("objective:long-term", Assert.Single(input["strategicIntent"]!["intentions"]!.AsArray())!["objectiveId"]!.GetValue<string>());
            Assert.Equal("Enjoy the story without rushing.", input["characterPreferences"]!["playstyle"]!["paceAndStory"]!.GetValue<string>());
        }
        Assert.Equal(2, rpc.Calls.Count(call => call.Method == "turn/start"));
    }

    [Fact]
    public async Task ChangedObjectivesCannotSpendARequestResearchingTheSupersededPlan()
    {
        var state = Accept(Create(JourneyAcceptanceTests.State(), "story"), "story");
        var snapshot = StrategicPlanning.Capture(state, Now);
        var bound = StrategicPlanning.Bind(state, new("Reviewed", [], "fake", Advice: state.Advice with
        { StrategicReview = new(snapshot.Revision, [new("objective:story", "Advancing", [1, 2, 3], "Follow the chosen story.", "The useful return.", "")]) }), Now);
        state = state with { Advice = bound.Advice! };
        state = PlayerObjectives.Apply(state, new("Pause", "objective:story"), Now + 1);
        var store = new Store(state); var advisor = new Advisor(); var engine = new ObservationEngine(store, advisor, new Clock());
        await Assert.ThrowsAsync<ProviderRejectedException>(() => engine.AskAsync(state.CharacterId, NavigationRequests.Question, null, false, default));
        var prepared = await engine.PrepareAutomaticRefreshAsync(state.CharacterId, default);
        Assert.Null(prepared.PendingAutomaticRefresh); Assert.False(ObservationEngine.AutomaticReady(prepared, Now));
        Assert.Equal(0, advisor.Calls); Assert.Empty(store.State.AutomaticAttempts); Assert.Empty(store.State.PendingEvents);
    }

    [Fact]
    public async Task OriginalChatWordingStaysInLocalProvenanceWithoutReintroducingIncidentalQuestionsIntoAssessments()
    {
        var state = State() with { PlayerMemory = [new("memory:goal", "role", "Prepare for group healing.", "goal", 900,
            "chat", "Later I want to heal groups. Where is the inn?", "Later I want to heal groups.", "session-1", 0, "", 0, [])] };
        state = PlayerObjectives.Reconcile(state, Now); var goal = Assert.Single(state.Objectives.Items);
        state = PlayerObjectives.Apply(state, new("Accept", goal.Id), Now);
        var rpc = new ChatGptAdvisorTests.FakeRpc();
        await new ChatGptAdvisor(rpc, "fixture", "fixture").RecommendAsync(state, ContextTests.Update(), default);
        var input = rpc.Calls.Single(call => call.Method == "turn/start").Parameters["input"]![0]!["text"]!.GetValue<string>();
        Assert.DoesNotContain("Where is the inn?", input); Assert.Contains("Prepare for group healing.", input);
        Assert.Contains("Where is the inn?", Assert.Single(state.Objectives.Items).Source.OriginalText);
        Assert.Contains("textHash", input);
    }

    [Fact]
    public void SessionObjectivesExpireWithoutChangingPersistentGoalsOrAddingRequests()
    {
        var state = Accept(Create(State(), "lasting"), "lasting");
        state = Accept(Create(state, "session", new("A session focus", Scope: "session")), "session");
        var lasting = Find(state, "lasting");
        var ended = PlayerObjectives.Reconcile(state with { History = [new(state.SessionId, new(1, "session_ended", "", 1001))] }, 1002);
        Assert.Equal(ObjectiveStatus.Paused, Find(ended, "session").Status); Assert.Equal(lasting, Find(ended, "lasting"));
        Assert.Single(StrategicPlanning.Capture(ended, 1002).Intentions); Assert.Empty(ended.PendingEvents);
    }

    [Fact]
    public async Task StoresRejectForeignObjectiveOwnershipAndLegacyCharactersKeepTheirSettingsAndMemory()
    {
        var directory = Path.Combine(Path.GetTempPath(), "AzerothAICompanion-objective-store-" + Guid.NewGuid().ToString("N"));
        try
        {
            var state = Accept(Create(State() with { Preferences = new() { LlmRequestsEnabled = false } }, "private"), "private");
            var store = new SqliteCharacterStore(directory); await store.SaveAsync(state, default);
            var other = State() with { CharacterId = "other" }; await store.SaveAsync(other, default);
            Assert.Empty((await store.LoadAsync("other", default))!.Objectives.Items);
            Assert.False((await store.LoadAsync(state.CharacterId, default))!.Preferences.LlmRequestsEnabled);
            await Assert.ThrowsAsync<ProtocolException>(() => store.SaveAsync(other with { Objectives = state.Objectives }, default));
            var legacy = JsonSerializer.SerializeToNode(state, Protocol.Json)!.AsObject(); legacy.Remove("objectives");
            var old = legacy.Deserialize<CharacterState>(Protocol.Json)!;
            Assert.Empty(old.Objectives.Items); Assert.Equal(state.Preferences, old.Preferences);
            Assert.Empty(CharacterGuidance.Reset(state).Objectives.Items);
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, true); }
    }

    [Fact]
    public void NativeObjectiveControlsCreateAcceptAndPauseThroughTheEngineWithoutCallingAProvider()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                var store = new Store(State()); var advisor = new Advisor(); var engine = new ObservationEngine(store, advisor, TimeProvider.System);
                using var form = new PlayerObjectivesForm(store.State, (id, token, command) => engine.SaveObjectiveAsync(id, token, command, default))
                    { Opacity = 0, ShowInTaskbar = false };
                form.Show(); FindControl<TextBox>(form, "ObjectiveTitle").Text = "My chosen journey";
                FindControl<TextBox>(form, "ObjectiveCategory").Text = "Story and preparation";
                FindControl<TextBox>(form, "ObjectiveDescription").Text = "Keep meaningful stories and prepare for groups later.";
                void Click(string name)
                {
                    FindControl<Button>(form, name).PerformClick();
                    var deadline = DateTime.UtcNow.AddSeconds(5);
                    while (!FindControl<Button>(form, "NewObjective").Enabled && DateTime.UtcNow < deadline) { Application.DoEvents(); Thread.Sleep(10); }
                }
                Click("ObjectiveSave"); Assert.Equal(ObjectiveStatus.Proposed, Assert.Single(store.State.Objectives.Items).Status);
                Click("ObjectiveAccept"); Assert.Equal(ObjectiveStatus.Active, Assert.Single(store.State.Objectives.Items).Status);
                Assert.Equal("Story and preparation", Assert.Single(store.State.Objectives.Items).Definition.Category);
                Assert.Contains("My chosen journey\r\nKeep meaningful stories", FindControl<TextBox>(form, "ObjectiveDetails").Text);
                form.PerformLayout();
                var previewDirectory = Path.Combine(Path.GetTempPath(), "AzerothAICompanionTests", "objective-review");
                Directory.CreateDirectory(previewDirectory);
                using (var preview = new System.Drawing.Bitmap(form.Width, form.Height))
                { form.DrawToBitmap(preview, new System.Drawing.Rectangle(System.Drawing.Point.Empty, form.Size)); preview.Save(Path.Combine(previewDirectory, "objectives.png")); }
                Click("ObjectivePause"); Assert.Equal(ObjectiveStatus.Paused, Assert.Single(store.State.Objectives.Items).Status);
                Assert.Equal(0, advisor.Calls); Assert.Empty(store.State.AutomaticAttempts); Assert.Empty(store.State.History);
                Assert.Contains("Original intention", FindControl<TextBox>(form, "ObjectiveDetails").Text);
            }
            catch (Exception error) { failure = error; }
        });
        thread.SetApartmentState(ApartmentState.STA); thread.Start(); thread.Join(); Assert.Null(failure);
    }

    private static T FindControl<T>(Control parent, string name) where T : Control => Children(parent).OfType<T>().Single(control => control.Name == name);
    private static IEnumerable<Control> Children(Control parent) => parent.Controls.Cast<Control>().SelectMany(child => new[] { child }.Concat(Children(child)));
    private sealed class Clock : TimeProvider
    { public long Seconds = Now; public override DateTimeOffset GetUtcNow() => DateTimeOffset.FromUnixTimeSeconds(Seconds); }
    private sealed class Store(CharacterState state) : ICharacterStore
    { public CharacterState State = state; public Task<CharacterState?> LoadAsync(string id, CancellationToken token) => Task.FromResult<CharacterState?>(State);
        public Task SaveAsync(CharacterState next, CancellationToken token) { State = next; return Task.CompletedTask; } }
    private sealed class Advisor : IAdvisor
    {
        internal int Calls; internal TaskCompletionSource? Hold; internal CharacterState? Captured;
        internal readonly TaskCompletionSource Started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public async Task<Recommendation> RecommendAsync(CharacterState state, ContextUpdate update, CancellationToken token)
        {
            Calls++; Captured = state; Started.TrySetResult(); if (Hold is not null) await Hold.Task;
            return new("Reviewed", [], "fake", Advice: new(NextSteps: "1. Review the current plan."));
        }
    }
}
