using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows.Forms;
using AzerothAICompanion.Bridge;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class StrategicPlanningTests
{
    private const long Now = 1000;
    private static CharacterState State() => ContextMerger.Apply(null, ContextTests.Update()) with
    {
        Preferences = new(SoloRole: "Damage", GroupRole: "Healer")
        { Playstyle = new(Goals: "Experience meaningful class stories.", PaceAndStory: "Relaxed, without rushing.") { SavedAt = 900 } },
        PlayerMemory = [
            new("memory:future", "future role", "Prepare for a future group healing role.", "goal", 950,
                "explicit-chat", "Prepare for a future group healing role.", "future group healing role", "session-1", 0, "", 900, []),
            new("memory:tonight", "session time", "Only a short trip tonight.", "session", 990,
                "explicit-chat-2", "Only a short trip tonight.", "Only a short trip tonight.", "session-1", 1005, "", 900, [])],
        PlayerNotes = [new("mixed", 800, "An original mixed character note, with no machine-assigned objective type.")]
    };

    private static Recommendation Answer(CharacterState state)
    {
        var snapshot = StrategicPlanning.Capture(state, Now);
        var itinerary = new ProgressionItinerary([
            new("story", 1, "**Prepare for the next story chapter**.", [], true, [], [], "", []),
            new("role", 2, "**Review the carried healing equipment** before a future group.", [], true, [], [], "", [], false)]);
        return new("Reviewed your journey.", [], "fake", Advice: new(NextSteps: itinerary.Text, Itinerary: itinerary,
            StrategicReview: new(snapshot.Revision, [
                new(snapshot.Intentions[0].Id, "Advancing", [1], "Story is valuable in its own right at your relaxed pace.",
                    "Prepare the next supported story stage.", ""),
                new("memory:future", "Advancing", [2], "Retain useful carried equipment for the role you want later.",
                    "Establish readiness from supported equipment and training evidence.", ""),
                new("memory:tonight", "Respected", [], "Keep this trip short instead of adding a distant detour.",
                    "Reconsider the longer trip in a later session.", "")])));
    }

    private static string Response(Recommendation answer) => new JsonObject
    {
        ["text"] = answer.Text, ["nextSteps"] = answer.Advice!.NextSteps, ["questAdvice"] = "", ["professionAdvice"] = "",
        ["gearAdvice"] = "", ["navigationAdvice"] = "", ["sources"] = new JsonArray(), ["replaceMapPins"] = false,
        ["itinerary"] = JsonSerializer.SerializeToNode(answer.Advice.Itinerary!.Actions, Protocol.Json),
        ["strategicReview"] = JsonSerializer.SerializeToNode(answer.Advice.StrategicReview, Protocol.Json)
    }.ToJsonString();

    [Fact]
    public void EffectiveIntentionsRespectCorrectionsScopeAndOriginalProvenanceWithoutClassifyingMixedNotes()
    {
        var state = State();
        const string correction = "Prefer exploration over class stories for this character.";
        var change = new PlayerMemoryChange("remember", "durable", "character goals", correction, correction, "goals", []);
        state = PlayerMemory.Apply(state, state, new([change]), correction, "correction", Now).State;
        var original = JsonSerializer.Serialize(state, Protocol.Json);
        var snapshot = StrategicPlanning.Capture(state, Now);
        var corrected = snapshot.Intentions.Single(intention => intention.Id == "memory:correction:0");
        Assert.Equal(correction, corrected.Text); Assert.Equal(Now, corrected.CreatedAt);
        Assert.DoesNotContain(snapshot.Intentions, intention => intention.Text.Contains("Experience meaningful"));
        Assert.Contains(snapshot.Intentions, intention => intention.Id == "memory:future" && intention.CreatedAt == 950);
        Assert.Contains(snapshot.Intentions, intention => intention.Scope == "session" && intention.ExpiresAt == 1005);
        Assert.DoesNotContain(snapshot.Intentions, intention => intention.Id == "note:mixed");
        Assert.Equal(original, JsonSerializer.Serialize(state, Protocol.Json));
        var frozen = JsonSerializer.Serialize(snapshot, Protocol.Json);
        state.PlayerMemory.Clear(); state.PlayerNotes.Clear();
        Assert.Equal(frozen, JsonSerializer.Serialize(snapshot, Protocol.Json));
    }

    [Fact]
    public void RevisionTracksEffectiveIntentionsAndIdentityWhileMovementAndClockAloneDoNotChangeIt()
    {
        var state = State(); var snapshot = StrategicPlanning.Capture(state, Now);
        Assert.Equal(snapshot.Revision, StrategicPlanning.Capture(state, Now + 1).Revision);
        var moved = state with { Version = 12, Telemetry = new("available", Now + 1, new() { ["x"] = .123456, ["y"] = .654321 }) };
        Assert.Equal(snapshot.Revision, StrategicPlanning.Capture(moved, Now + 1).Revision);
        Assert.DoesNotContain("0.123456", JsonSerializer.Serialize(snapshot, Protocol.Json));
        Assert.NotEqual(snapshot.Revision, StrategicPlanning.Capture(state, 1005).Revision);
        Assert.NotEqual(snapshot.Revision, StrategicPlanning.Capture(state with { CharacterId = "other" }, Now).Revision);
        Assert.NotEqual(snapshot.Revision, StrategicPlanning.Capture(state with { Preferences = state.Preferences with { GroupMode = "Solo" } }, Now).Revision);
        var after = StrategicPlanning.Capture(state, 1005);
        Assert.DoesNotContain(after.Intentions, intention => intention.Scope == "session");
        Assert.Equal(state.Preferences.Playstyle!.Goals, after.Intentions[0].Text);
        var ended = state with { History = [new("session-1", new(1, "session_ended", "", 1001))] };
        Assert.NotEqual(snapshot.Revision, StrategicPlanning.Capture(ended, 1001).Revision);
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("invented")]
    [InlineData("duplicate")]
    [InlineData("revision")]
    [InlineData("action")]
    [InlineData("cleared-itinerary")]
    [InlineData("unlinked")]
    [InlineData("deferred-action")]
    [InlineData("missing-reconsideration")]
    [InlineData("respected-goal")]
    [InlineData("null-goals")]
    public void InvalidGoalCoverageCannotBeBoundToTheSharedPlan(string problem)
    {
        var state = State(); var answer = Answer(state); var review = answer.Advice!.StrategicReview!;
        if (problem == "missing") review.Goals.RemoveAt(0);
        if (problem == "invented") review.Goals[0] = review.Goals[0] with { IntentionId = "other-player-goal" };
        if (problem == "duplicate") review.Goals.Add(review.Goals[0]);
        if (problem == "revision") review = review with { IntentRevision = new('0', 64) };
        if (problem == "action") review.Goals[0] = review.Goals[0] with { AdviceSteps = [3] };
        if (problem == "cleared-itinerary") answer = answer with { Advice = answer.Advice with { NextSteps = "[clear]", Itinerary = new([]) } };
        if (problem == "unlinked") review.Goals[0] = review.Goals[0] with { AdviceSteps = [] };
        if (problem == "deferred-action") review.Goals[0] = review.Goals[0] with { Disposition = "Deferred", ReconsiderWhen = "After this trip." };
        if (problem == "missing-reconsideration") review.Goals[0] = review.Goals[0] with { Disposition = "Blocked", AdviceSteps = [] };
        if (problem == "respected-goal") review.Goals[0] = review.Goals[0] with { Disposition = "Respected", AdviceSteps = [] };
        if (problem == "null-goals") review = review with { Goals = null! };
        Assert.Throws<ProtocolException>(() => StrategicPlanning.Bind(state,
            answer with { Advice = answer.Advice with { StrategicReview = review } }, Now));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AdviceSchemaSharesEvidenceWithoutChangingItsConstraints(bool retail)
    {
        var state = RetailTests.State(retail);
        var schema = AdviceFormat.Schema(false);
        AdviceFormat.ConstrainAssessment(schema, state, StrategicPlanning.Capture(state, Now));
        var definitions = schema["$defs"]!;
        var selected = definitions["selected"]!["properties"]!;
        var strategy = schema["properties"]!["strategy"]!["properties"]!;
        var alternatives = strategy["opportunities"]!["items"]!["properties"]!;
        var originalSource = selected["source"]!.DeepClone();
        var originalCriteria = selected["outcomeCriteria"]!["items"]!.DeepClone();
        var originalLength = schema.ToJsonString().Length;

        StrategicResponseFormat.ShareAdviceEvidenceSchemas(schema, state);

        var fullSource = definitions["strategicSource"]!["anyOf"]![1];
        originalSource["properties"]!["origin"]!["enum"] = new JsonArray("Research", "Model");
        Assert.True(JsonNode.DeepEquals(originalSource, fullSource));
        Assert.Equal(state.Sections.Where(pair => pair.Value.Status is "available" or "partial").Select(pair => pair.Key),
            definitions["observationSource"]!["properties"]!["sourceId"]!["enum"]!.AsArray().Select(value => value!.ToString()));
        foreach (var list in new[] { "opportunities", "milestones", "reservations", "gear", "horizons" })
            Assert.Equal("#/$defs/strategicSource", strategy[list]!["items"]!["properties"]!["source"]!["$ref"]!.ToString());
        Assert.Equal("#/$defs/strategicSource", selected["source"]!["$ref"]!.ToString());
        Assert.True(JsonNode.DeepEquals(originalCriteria, definitions["strategicOutcomeCriterion"]));
        Assert.Equal("#/$defs/strategicOutcomeCriterion", alternatives["outcomeCriteria"]!["items"]!["$ref"]!.ToString());
        Assert.Equal("#/$defs/strategicOutcomeCriterion", selected["outcomeCriteria"]!["items"]!["$ref"]!.ToString());
        Assert.True(schema.ToJsonString().Length < originalLength);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AdviceSchemaUsesTheObservedTalentNodeAsTheOutcomeTarget(bool retail)
    {
        var state = RetailTests.State(retail);
        state.Sections["talents"] = new("available", Now, JsonNode.Parse("""
            {"purchasableEntries":[{"nodeId":4512,"entryId":6142,"spellId":2741,"currentRank":0}]}
            """)!.AsObject());
        var schema = AdviceFormat.Schema(false);
        AdviceFormat.ConstrainAssessment(schema, state, StrategicPlanning.Capture(state, Now));
        var variants = schema["$defs"]!["selected"]!["properties"]!["outcomeCriteria"]!["items"]!["anyOf"]!.AsArray();
        JsonNode For(string kind) => variants.Single(variant =>
            variant!["properties"]!["kind"]!["enum"]!.AsArray().Any(value => value!.ToString() == kind))!["properties"]!;
        var target = For("Talent")["target"]!;
        Assert.Contains("development.choices.node", target["description"]!.ToString());
        var pattern = target["pattern"]!.ToString();
        Assert.Matches(pattern, "4512");
        Assert.DoesNotMatch(pattern, "4512:6142");
        Assert.DoesNotMatch(pattern, "0");
        Assert.Equal("free", Assert.Single(For("Bags")["target"]!["enum"]!.AsArray())!.ToString());
        Assert.Equal("carried", Assert.Single(For("Gold")["target"]!["enum"]!.AsArray())!.ToString());
        Assert.Null(For("Flight")["target"]!["pattern"]);
        Assert.Null(For("Navigation")["target"]!["pattern"]);
        var facts = OutcomeFacts.Capture(state);
        Assert.Equal(0L, Assert.Single(facts, pair => pair.Key.StartsWith("Talent:", StringComparison.Ordinal)).Value);
        Assert.True(facts.ContainsKey("Talent:4512"));
        Assert.False(facts.ContainsKey("Talent:4512:6142"));
    }

    [Fact]
    public void GoalOnlyAssessmentCannotReturnSessionOnlyDecisionsOrEmptyStepText()
    {
        var snapshot = StrategicPlanning.Capture(State(), 1000);
        var goalsOnly = snapshot with { Intentions = snapshot.Intentions.Where(item => item.Scope == "goal").ToList() };
        var schema = AdviceFormat.Schema(false)["properties"]!;
        StrategicPlanning.ConstrainReview(schema["strategicReview"]!, goalsOnly);
        var goals = schema["strategicReview"]!["properties"]!["goals"]!;
        Assert.DoesNotContain("Respected", goals["items"]!["properties"]!["disposition"]!["enum"]!.ToJsonString());
        Assert.Equal(1, schema["nextSteps"]!["minLength"]!.GetValue<int>());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SnapshotsAndDeltasRequireTheSameGoalReviewWithoutChangingChatOrNavigation(bool pathfinding)
    {
        var fixture = State();
        var state = fixture with { NavigationOptions = new(Enabled: pathfinding),
            Preferences = fixture.Preferences with { MaximumNextSteps = 7 } };
        var rpc = new ChatGptAdvisorTests.FakeRpc { Response = Response(Answer(state)) };
        var advisor = new ChatGptAdvisor(rpc, "fixture", "fixture");
        var first = await advisor.RecommendAsync(state, ContextTests.Update(), default);
        var delta = ContextTests.Update("delta", 1, 2, "next") with { Sections = new() };
        var next = ContextMerger.Apply(state with { ProviderResponseId = first.ProviderResponseId, RequestsSinceRefresh = 1,
            Advice = first.Advice! }, delta);
        var second = await advisor.RecommendAsync(next, delta, default);
        var turns = rpc.Calls.Where(call => call.Method == "turn/start").ToList();
        Assert.Equal(2, turns.Count); Assert.Single(rpc.Calls, call => call.Method == "thread/start");
        foreach (var turn in turns)
        {
            var input = JsonNode.Parse(turn.Parameters["input"]![0]!["text"]!.GetValue<string>())!;
            var intent = input["strategicIntent"]!;
            Assert.Equal(3, intent["intentions"]!.AsArray().Count);
            Assert.Equal(state.CharacterId, intent["characterId"]!.GetValue<string>());
            Assert.Equal(first.Advice!.StrategicReview!.IntentRevision, intent["revision"]!.GetValue<string>());
            Assert.Equal("Relaxed, without rushing.", input["characterPreferences"]!["playstyle"]!["paceAndStory"]!.GetValue<string>());
            Assert.Null(input["currentAdvice"]!["strategicReview"]); // Never resend historical goal snapshots as current intent.
            Assert.Equal("sessionReview", turn.Parameters["outputSchema"]!["properties"]!.AsObject().First().Key);
            Assert.Contains(turn.Parameters["outputSchema"]!["required"]!.AsArray(), item => item!.ToString() == "strategicReview");
            var schema=turn.Parameters["outputSchema"]!;
            var fields = schema["properties"]!;
            Assert.Equal(7, fields["itinerary"]!["maxItems"]!.GetValue<int>());
            Assert.Equal(0, fields["strategy"]!["properties"]!["opportunities"]!["items"]!["properties"]!["adviceStep"]!["maximum"]!.GetValue<int>());
            Assert.Equal("#/$defs/selected", fields["itinerary"]!["items"]!["properties"]!["supportingOpportunities"]!["items"]!["$ref"]!.ToString());
            Assert.Null(fields["stepCompletion"]);
            var review = fields["strategicReview"]!["properties"]!;
            var ids = intent["intentions"]!.AsArray().Select(i => i!["id"]!.ToString());
            Assert.Equal(ids, review["goals"]!["required"]!.AsArray().Select(i => i!.ToString()));
            Assert.Equal(ids, review["goals"]!["properties"]!.AsObject().Select(pair => pair.Key));
            var decisions = schema["$defs"]!["goals"]!["anyOf"]!.AsArray()
                .Select(variant => variant!["properties"]!).ToDictionary(fields => fields["disposition"]!["enum"]![0]!.ToString());
            var goal = decisions["Advancing"];
            Assert.Null(goal["intentionId"]);
            Assert.Equal(7, goal["adviceSteps"]!["items"]!["maximum"]!.GetValue<int>());
            Assert.Equal(intent["revision"]!.ToString(), review["intentRevision"]!["enum"]![0]!.ToString());
            Assert.Contains("Respected", decisions.Keys);
            Assert.Equal(1, goal["adviceSteps"]!["minItems"]!.GetValue<int>());
            Assert.Equal(0, decisions["Deferred"]["adviceSteps"]!["maxItems"]!.GetValue<int>());
            Assert.Equal(1, decisions["Deferred"]["reconsiderWhen"]!["minLength"]!.GetValue<int>());
            Assert.Equal(1, decisions["Blocked"]["reconsiderWhen"]!["minLength"]!.GetValue<int>());
            Assert.Contains("conditional later actions", goal["adviceSteps"]!["description"]!.GetValue<string>());
            Assert.Contains("strategicReview",schema["properties"]!["strategy"]!["properties"]!["opportunities"]!["items"]!["properties"]!["objectiveIds"]!["description"]!.GetValue<string>());
            Assert.Contains("identical wording",schema["properties"]!["itinerary"]!["items"]!["properties"]!["text"]!["description"]!.GetValue<string>());
        }
        Assert.Equal(state.CharacterId, second.Advice!.StrategicReview!.IntentSnapshot!.CharacterId);
        Assert.Equal(new[] { 1, 2 }, second.Advice.StrategicReview.Goals.SelectMany(goal => goal.AdviceSteps));
        Assert.Null(ChatFormat.Schema()["properties"]?["strategicReview"]);
        Assert.Null(NavigationRequests.Schema()["properties"]?["strategicReview"]);
        Assert.False(first.WebResearchPerformed); Assert.Null(first.Memory);
    }

    [Fact]
    public async Task NewProviderReplyCannotOmitGoalAccountabilityAndAcknowledgeGameplay()
    {
        var state = State(); var response = JsonNode.Parse(Response(Answer(state)))!;
        response.AsObject().Remove("strategicReview");
        var rpc = new ChatGptAdvisorTests.FakeRpc { Response = response.ToJsonString(), IncludeStrategicReview = false };
        var store = new Store(Pending(state));
        var engine = new ObservationEngine(store, new ChatGptAdvisor(rpc, "fixture", "fixture"), new Clock());
        await Assert.ThrowsAsync<RecommendationRejectedException>(() => engine.AskAsync(state.CharacterId, "Update advice", null, false, default));
        Assert.Equal(state.Advice, store.State.Advice); Assert.Single(store.State.PendingEvents);
        Assert.Empty(store.State.Receipts); Assert.Null(store.State.UncertainBatchId);
        Assert.Single(rpc.Calls, call => call.Method == "turn/start");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExpiryOrSessionEndDuringAnAssessmentPreservesThePlanAndPendingEventsWithoutRetry(bool sessionEnded)
    {
        var state = Pending(State()); var store = new Store(state); var clock = new Clock();
        var advisor = new HeldAdvisor(Answer(state)); var engine = new ObservationEngine(store, advisor, clock);
        var task = engine.AskAsync(state.CharacterId, "Update advice", null, false, default);
        await advisor.Started.Task;
        if (sessionEnded) store.State = store.State with { History = [new("session-1", new(2, "session_ended", "", Now + 1))] };
        else clock.Seconds = 1005;
        advisor.Finish.SetResult();
        var receipt = await task;
        Assert.False(receipt.Applied); Assert.Equal(state.Advice, store.State.Advice);
        Assert.Equal(state.PendingEvents, store.State.PendingEvents); Assert.Equal(state.PlayerMemory, store.State.PlayerMemory);
        Assert.Equal(1, advisor.Calls); Assert.Null(store.State.ProviderResponseId); Assert.Null(store.State.UncertainBatchId);
        Assert.Empty(store.State.Conversation);
    }

    [Fact]
    public async Task ValidatedReasonsAndOriginalGoalsSurviveRestartWithoutBecomingObservationOrCompletionEvidence()
    {
        var directory = Path.Combine(Path.GetTempPath(), "AzerothAICompanion-strategy-" + Guid.NewGuid().ToString("N"));
        try
        {
            var state = Pending(State()); var store = new SqliteCharacterStore(directory);
            await store.SaveAsync(state, default);
            var rpc = new ChatGptAdvisorTests.FakeRpc { Response = Response(Answer(state)) };
            var engine = new ObservationEngine(store, new ChatGptAdvisor(rpc, "fixture", "fixture"), new Clock());
            Assert.True((await engine.AskAsync(state.CharacterId, "Update advice", null, false, default)).Applied);
            var restored = (await new SqliteCharacterStore(directory).LoadAsync(state.CharacterId, default))!;
            Assert.Equal(3, restored.Advice.StrategicReview!.IntentSnapshot!.Intentions.Count);
            Assert.Equal(state.Preferences, restored.Preferences);
            Assert.Equal(JsonSerializer.Serialize(state.PlayerMemory, Protocol.Json), JsonSerializer.Serialize(restored.PlayerMemory, Protocol.Json));
            Assert.Equal(JsonSerializer.Serialize(state.Sections, Protocol.Json), JsonSerializer.Serialize(restored.Sections, Protocol.Json));
            Assert.All(NextStepChecklist.Current(restored, Now), check => Assert.Null(check.CompletedAt));
            Assert.Empty(restored.Research); Assert.Empty(restored.PendingEvents); Assert.Empty(restored.Conversation);
            Assert.Equal(restored.Advice.StrategicReview, restored.Advice.Merge(new(Navigation: "Local travel.")).StrategicReview);
            Assert.Null(restored.Advice.Merge(new(NextSteps: "1. A different plan.")).StrategicReview);
            Assert.Null(JsonSerializer.Deserialize<AdviceSections>("{\"nextSteps\":\"1. Older advice.\"}", Protocol.Json)!.StrategicReview);
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, true); }
    }

    [Fact]
    public void LocalExplanationUsesTheDisplayedPlansOriginalGoalsAndHidesOtherCharacters()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                var state = State(); var bound = StrategicPlanning.Bind(state, Answer(state), Now);
                var current = state with { Preferences = state.Preferences with { Playstyle = new(Goals: "A newer ambition.") } };
                using var form = new Form { Size = new(900, 650), Opacity = 0, ShowInTaskbar = false };
                using var panel = new AdvicePanels { Dock = DockStyle.Fill };
                form.Controls.Add(panel); form.Show();
                panel.Display(bound.Advice, [], state: current);
                var button = Children(panel).OfType<LinkLabel>().Single(control => control.Name == "WhyThisPlan");
                Assert.True(button.Visible);
                using var explanation = panel.CreateStrategyDialog();
                explanation.Show();
                var text = explanation.Controls.OfType<TextBox>().Single();
                Assert.Contains("Experience meaningful class stories.", text.Text);
                Assert.Contains("future group healing role", text.Text); Assert.Contains("Steps 2", text.Text);
                Assert.Contains("original reasons", text.Text); Assert.DoesNotContain("A newer ambition", text.Text);
                Assert.DoesNotContain("memory:future", text.Text); Assert.DoesNotContain(bound.Advice!.StrategicReview!.IntentRevision, text.Text);
                panel.Display(bound.Advice, [], state: current with { CharacterId = "another-character" });
                Assert.False(button.Visible);
            }
            catch (Exception error) { failure = error; }
        });
        thread.SetApartmentState(ApartmentState.STA); thread.Start(); thread.Join();
        Assert.Null(failure);
    }

    private static IEnumerable<Control> Children(Control parent) => parent.Controls.Cast<Control>()
        .SelectMany(child => new[] { child }.Concat(Children(child)));
    private static CharacterState Pending(CharacterState state) => state with
    { PendingEvents = [new("session-1", new(1, "quest_accepted", "fixture", Now))], FirstPendingAt = Now, LastPendingAt = Now };
    private sealed class Clock : TimeProvider
    {
        public long Seconds = Now;
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.FromUnixTimeSeconds(Seconds);
    }
    private sealed class Store(CharacterState state) : ICharacterStore
    {
        public CharacterState State = state;
        public Task<CharacterState?> LoadAsync(string id, CancellationToken token) => Task.FromResult<CharacterState?>(State);
        public Task SaveAsync(CharacterState next, CancellationToken token) { State = next; return Task.CompletedTask; }
    }
    private sealed class HeldAdvisor(Recommendation answer) : IAdvisor
    {
        internal readonly TaskCompletionSource Started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly TaskCompletionSource Finish = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal int Calls;
        public async Task<Recommendation> RecommendAsync(CharacterState state, ContextUpdate update, CancellationToken token)
        { Calls++; Started.SetResult(); await Finish.Task; return answer; }
    }
}
