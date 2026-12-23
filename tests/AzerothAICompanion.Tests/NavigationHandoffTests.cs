using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows.Forms;
using AzerothAICompanion.Bridge;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class NavigationHandoffTests
{
    private const string Source = "https://example.com/fixture-travel";
    private sealed class Clock : TimeProvider
    {
        public long Now = 10000;
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.FromUnixTimeSeconds(Now);
    }
    private sealed class Store(CharacterState state) : ICharacterStore
    {
        public CharacterState State = state;
        public Task<CharacterState?> LoadAsync(string id, CancellationToken token) => Task.FromResult<CharacterState?>(State);
        public Task SaveAsync(CharacterState next, CancellationToken token) { State = next; return Task.CompletedTask; }
    }
    private sealed class Advisor : IAdvisor
    {
        public Recommendation Reply = new("Done.", [], "fake");
        public TaskCompletionSource? Hold;
        public List<ContextUpdate> Calls = [];
        public async Task<Recommendation> RecommendAsync(CharacterState state, ContextUpdate update, CancellationToken token)
        { Calls.Add(update); if (Hold is not null) await Hold.Task.WaitAsync(token); return Reply; }
    }
    private static CharacterState State()
    {
        var state = ContextMerger.Apply(null, ContextTests.FutureClient()) with {
            Advice = new(NextSteps: "1. Visit Old destination.", Navigation: "Previous directions."), AssessedAt = 9000,
            AdviceMapPins = [new("old", 1432, "Old destination", "Landmark", .4, .3, "Fixture", Source, NextStep: true)],
            Telemetry = new("available", 10000, new() { ["mapId"] = 1432, ["x"] = .2, ["y"] = .3 }) };
        state.Sections["zone"] = new("available", 10000, new() { ["mapId"] = 1432 });
        state.Sections["quests"] = new("available", 10000, JsonNode.Parse("""{"active":[{"id":501,"complete":false,"objectives":[{"numFulfilled":0,"numRequired":3}]},{"id":602,"complete":true}]}""")!.AsObject());
        state.Sections["completedQuests"] = new("available", 10000, new() { ["historicalCompletedIds"] = new JsonArray(4, 7) });
        return ResearchFixture.Ground(state with { AssessedSections = state.Sections.ToDictionary(pair => pair.Key,
            pair => pair.Value with { Data = (JsonObject?)pair.Value.Data?.DeepClone() }) },9000);
    }
    private static CharacterState Remote(CharacterState state) => ResearchFixture.Ground(state with {
        Advice = state.Advice with { NextSteps = "1. Visit New destination." },
        AdviceMapPins = [new("new", 1455, "New destination", "Landmark", .6, .3, "Fixture", Source, NextStep: true)] },9000);
    private static CharacterState Reorder(CharacterState state)
    {
        var section = state.Sections["quests"];
        var data = (JsonObject)section.Data!.DeepClone();
        data["active"] = new JsonArray(data["active"]!.AsArray().Reverse().Select(row => row?.DeepClone()).ToArray());
        return state with { Version = state.Version + 1, Sections = new(state.Sections) { ["quests"] = section with { Data = data } } };
    }

    [Fact]
    public void RoutineChangesCannotStrandANavigationTicketFromNewAdvice()
    {
        var state = Remote(State());
        state = state with { NavigationRefresh = new(MainAdvice.DestinationKey(state), 10000, NavigationNetworks.Goals(state)),
            PendingEvents = [new(state.SessionId, new(1, "bag_gear_changed", "routine", 10001), 10001)] };
        state.Sections["equipment"] = new("available", 10001, new() { ["durability"] = 90 });
        state.Sections["character"].Data!["moneyCopper"] = 0;
        Assert.True(BriefingPresentation.From(state.Advice, state).AwaitingAssessment);
        Assert.False(NavigationPlanner.AwaitingAssessment(state));
        Assert.Equal(NavigationRequests.Question, AutomaticRefresh.Required(state, 10002)?.Question);
        var major = state with { PendingEvents = [new(state.SessionId, new(2,"quest_accepted","quest",10002),10002)] };
        Assert.True(NavigationPlanner.AwaitingAssessment(major));
        Assert.Equal(AutomaticRefresh.AssessmentQuestion, AutomaticRefresh.Required(major,10002)?.Question);
    }

    [Fact]
    public async Task ChangedAdviceWithInFlightQuestReorderingAutomaticallyPublishesSourcedDirectionsWithoutACompleteMap()
    {
        var store = new Store(State()); var clock = new Clock(); var advisor = new Advisor { Hold = new() };
        var remote = Remote(store.State);
        advisor.Reply = new("Changed priorities.", [new("Fixture", Source)], "fake", WebResearchPerformed:true, Advice: remote.Advice with { Navigation = "" }, MapPins: remote.AdviceMapPins);
        var engine = new ObservationEngine(store, advisor, clock);
        var request = engine.AskAsync(store.State.CharacterId, "Update advice", null, false, default);
        store.State = Reorder(store.State) with { PendingEvents = [new(store.State.SessionId, new(1, "bag_gear_changed", "carried", clock.Now), clock.Now)] };
        advisor.Hold.SetResult(); await request; advisor.Hold = null;
        Assert.False(BriefingPresentation.From(store.State.Advice, store.State).AwaitingAssessment);
        Assert.NotNull(store.State.NavigationRefresh);
        var prepared = await engine.PrepareAutomaticRefreshAsync(store.State.CharacterId, default);
        Assert.Equal(NavigationRequests.Question, prepared.PendingAutomaticRefresh!.Question);
        clock.Now += 3; Assert.True(ObservationEngine.AutomaticReady(prepared, clock.Now));
        advisor.Reply = new("Directions complete.", [new("Fixture", Source)], "fake", WebResearchPerformed: true,
            Advice: new(Navigation: "Take the sourced crossing to New destination."));
        await engine.AskAsync(store.State.CharacterId, "Automatic work", null, true, default);
        Assert.Equal(NavigationRequests.Question, advisor.Calls[1].Question); Assert.Equal(2, advisor.Calls.Count);
        Assert.Equal(advisor.Reply.Advice!.Navigation, store.State.Advice.Navigation);
        Assert.NotNull(NavigationDirections.Current(store.State, clock.Now));
        Assert.Single(store.State.PendingEvents); Assert.Equal("bag_gear_changed", store.State.PendingEvents[0].Event.Kind);
        Assert.Equal(10000, store.State.AssessedAt); Assert.Null(store.State.NavigationRefresh);
        var restored = JsonSerializer.Deserialize<CharacterState>(JsonSerializer.Serialize(store.State, Protocol.Json), Protocol.Json)!;
        var presentation = NavigationPlanner.Build(restored, null, null, clock.Now);
        Assert.True(presentation.DirectionsCurrent); Assert.False(presentation.Complete); Assert.Empty(presentation.Paths);
        Assert.Equal(advisor.Reply.Advice.Navigation, presentation.Text); Assert.Single(presentation.Sources);
        Assert.Null((await engine.PrepareAutomaticRefreshAsync(store.State.CharacterId, default)).PendingAutomaticRefresh);
        Assert.Null(AutomaticRefresh.Required(store.State, clock.Now + 1000)); Assert.Single(store.State.AutomaticAttempts);
    }

    [Fact]
    public async Task ABlockedAssessmentPreservesItsMatchingNavigationTicketWithoutAllowingInference()
    {
        var state = Remote(State()); state = state with { NavigationRefresh = new(MainAdvice.DestinationKey(state), 10000, NavigationNetworks.Goals(state)) };
        state.Sections["quests"].Data!["active"]![0]!["readyToTurnIn"] = true;
        var store = new Store(state); var advisor = new Advisor(); var engine = new ObservationEngine(store, advisor, new Clock());
        var waiting = await engine.PrepareAutomaticRefreshAsync(state.CharacterId, default);
        Assert.NotNull(waiting.NavigationRefresh); Assert.Null(waiting.PendingAutomaticRefresh);
        Assert.False(ObservationEngine.AutomaticReady(waiting, 11000)); Assert.Empty(advisor.Calls);
        store.State = waiting with { PriorityNotice = new(4, "event", state.CharacterId, state.SessionId, 20, "quest_accepted", 10001, 10001, 5) };
        waiting = await engine.PrepareAutomaticRefreshAsync(state.CharacterId, default);
        Assert.NotNull(waiting.NavigationRefresh); Assert.True(PriorityScheduling.ContextPending(waiting)); Assert.Empty(advisor.Calls);
        store.State = waiting with { PriorityNotice = null, PlayerNotes = [new("changed", 10002, "A different goal.")] };
        Assert.Null((await engine.PrepareAutomaticRefreshAsync(state.CharacterId, default)).NavigationRefresh);
    }

    [Theory]
    [InlineData(false, true, false)]
    [InlineData(true, false, false)]
    [InlineData(true, true, true)]
    public async Task DirectionsWithoutMapCoverageRequireObservedResearchAndCitations(bool searched, bool cited, bool publishes)
    {
        var store = new Store(Remote(State()));
        var advisor = new Advisor { Reply = new("Complete reply.", cited ? [new("Fixture", Source)] : [], "fake",
            WebResearchPerformed: searched, Advice: new(Navigation: "Replacement directions.")) };
        var engine = new ObservationEngine(store, advisor, new Clock());
        await engine.AskAsync(store.State.CharacterId, NavigationRequests.Question, null, false, default);
        Assert.Equal(publishes ? "Replacement directions." : "Previous directions.", store.State.Advice.Navigation);
        Assert.Equal(publishes, NavigationDirections.Current(store.State, 10000) is not null);
        Assert.Single(advisor.Calls);
    }

    [Fact]
    public void ReusedMapEvidenceCannotHaveItsExpiryRenewedByNewDirectionsWithoutResearch()
    {
        var state = Remote(State()); var a = new NavigationNode("start", "Start", 1432, .2, .3, Source);
        var b = new NavigationNode("gate", "Gate", 1432, .6, .3, Source);
        var c = new NavigationNode("goal", "New destination", 1455, .6, .3, Source);
        state = state with { Advice = state.Advice with { Navigation = "Directions using cached roads." },
            NavigationNetwork = new("Forever/fixture/71140", 9900, 10001, [a, b, c],
                [new("road", a.Id, b.Id, "Walk", 30, 0, "Any", [], [a.Position, b.Position], Source, "Fixture road", true, GeometryKind: "Road"),
                    new("crossing", b.Id, c.Id, "Transition", 20, 0, "Any", [], [], Source, "Fixture crossing")],
                [new(1, c.Id)], [new("Fixture", Source)], AdviceFingerprint: NavigationNetworks.Fingerprint(state.Advice.NextSteps)) };
        Assert.True(NavigationPlanner.Build(state, null, null, 10000).Complete);
        var context = NavigationDirections.Capture(state, new("Done.", [], "fake", Advice: state.Advice), "cached", 10000);
        Assert.NotNull(context); Assert.Equal(10001, context.ExpiresAt);
    }

    [Fact]
    public void QuestDisplayOrderIsIgnoredButProgressIdentityStatusAndDuplicateUncertaintyRemainSignificant()
    {
        var state = State(); var reordered = Reorder(state);
        var before = JsonSerializer.Serialize(reordered, Protocol.Json);
        Assert.False(BriefingPresentation.From(reordered.Advice, reordered).AwaitingAssessment);
        Assert.Equal(before, JsonSerializer.Serialize(reordered, Protocol.Json));
        reordered.Sections["quests"].Data!["active"]![1]!["objectives"]![0]!["numFulfilled"] = 1;
        Assert.True(BriefingPresentation.From(reordered.Advice, reordered).AwaitingAssessment);
        var complete = state.Sections["completedQuests"];
        Assert.True(ObservationComparison.Equivalent("completedQuests", complete, complete with { Data = new() { ["historicalCompletedIds"] = new JsonArray(7, 4) } }));
        var duplicates = new ObservedSection("available", 10000, JsonNode.Parse("""{"active":[{"id":1,"complete":true},{"id":1,"complete":false}]}""")!.AsObject());
        var reversed = duplicates with { Data = JsonNode.Parse("""{"active":[{"id":1,"complete":false},{"id":1,"complete":true}]}""")!.AsObject() };
        Assert.False(ObservationComparison.Equivalent("quests", duplicates, reversed));
        Assert.False(ObservationComparison.Equivalent("quests", state.Sections["quests"], state.Sections["quests"] with { Status = "unavailable" }));
    }

    [Theory]
    [InlineData("goals")]
    [InlineData("destination")]
    [InlineData("text")]
    [InlineData("client")]
    [InlineData("expiry")]
    public void PublishedDirectionsCannotBeRelabeledCurrentForUnrelatedOrExpiredInputs(string change)
    {
        var state = Remote(State()); var reply = new Recommendation("Done.", [new("Fixture", Source)], "fake", WebResearchPerformed: true,
            Advice: new(Navigation: "New grounded directions."));
        state = state with { Advice = state.Advice.Merge(reply.Advice) };
        state = state with { NavigationAdviceContext = NavigationDirections.Capture(state, reply, "fixture", 10000) };
        Assert.NotNull(NavigationDirections.Current(state, 10000));
        if (change == "goals") state = state with { PlayerNotes = [new("new", 10001, "Another goal")] };
        if (change == "destination") state = state with { Advice = state.Advice with { NextSteps = "1. Visit a different destination." } };
        if (change == "text") state = state with { Advice = state.Advice with { Navigation = "Different directions." } };
        if (change == "client") state = state with { NavigationAdviceContext = state.NavigationAdviceContext! with { ClientKey = "another-build" } };
        Assert.Null(NavigationDirections.Current(state, change == "expiry" ? 10000 + 7 * 86400 : 10001));
    }

    [Fact]
    public void CurrentDirectionsRemainVisibleWhilePreviousGeometryIsRetained()
    {
        var state = Remote(State());
        var a = new NavigationNode("start", "Start", 1432, .2, .3, Source);
        var b = new NavigationNode("exit", "Exit", 1432, .6, .3, Source);
        var c = new NavigationNode("goal", "New destination", 1455, .6, .3, Source);
        state = state with { NavigationNetwork = new("Forever/fixture/71140", 9900, 12000, [a, b, c],
            [new("road", a.Id, b.Id, "Walk", 30, 0, "Any", [], [a.Position, b.Position], Source, "Fixture road", true, GeometryKind: "Road"),
                new("crossing", b.Id, c.Id, "Transition", 20, 0, "Any", [], [], Source, "Fixture crossing")],
            [new(1, c.Id)], [new("Fixture", Source)], AdviceFingerprint: NavigationNetworks.Fingerprint(state.Advice.NextSteps)) };
        var session = new NavigationSession(); var previous = session.Update(state, PlayerMapSnapshot.From(state), 10000);
        Assert.True(previous.Complete); Assert.NotEmpty(previous.Paths);
        state = state with { Advice = new(NextSteps: "1. Visit Another destination.", Navigation: "New complete researched directions."),
            AdviceMapPins = [new("another", 1455, "Another destination", "Landmark", .8, .4, "Fixture", Source, NextStep: true)] };
        var reply = new Recommendation("Done.", [new("Fixture", Source)], "fake", WebResearchPerformed: true, Advice: state.Advice);
        state = state with { NavigationAdviceContext = NavigationDirections.Capture(state, reply, "new-directions", 10001) };
        var current = session.Update(state, PlayerMapSnapshot.From(state), 10001);
        Assert.False(current.Retained); Assert.True(current.DirectionsCurrent); Assert.False(current.Complete);
        Assert.Empty(current.Paths); Assert.Equal(state.Advice.Navigation, current.Text);
        Assert.Null(current.CompletionKey); Assert.Equal(10001, current.UpdatedAt);
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                using var view = new AdviceView(() => (null, "Fixture"), states: () => [state], compact: true);
                using var host = new Form { Opacity = 0, ShowInTaskbar = false, Size = new(680, 650) };
                host.Controls.Add(view); host.Show(); view.SelectCharacter(state.CharacterId);
                view.SetNavigation(state.CharacterId, current); 
                static IEnumerable<Control> Children(Control parent) => parent.Controls.Cast<Control>()
                    .SelectMany(child => new[] { child }.Concat(Children(child)));
                Assert.DoesNotContain(Children(view).OfType<TabPage>(),tab=>tab.Text=="Navigation");
                view.SetNavigation(state.CharacterId,previous);
                Assert.DoesNotContain(Children(view).OfType<RichTextBox>(),box=>box.Name=="NavigationInstructions");
            }
            catch (Exception error) { failure = error; }
        });
        thread.SetApartmentState(ApartmentState.STA); thread.Start(); thread.Join(); Assert.Null(failure);
    }
}
