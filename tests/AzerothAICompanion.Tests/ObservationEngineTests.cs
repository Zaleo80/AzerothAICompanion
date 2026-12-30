using System.Text.Json.Nodes;
using AzerothAICompanion.Core;
namespace AzerothAICompanion.Tests;
public sealed class ObservationEngineTests
{
    private sealed class Store : ICharacterStore
    {
        public Dictionary<string, CharacterState> States { get; } = [];
        public bool FailNextAppliedSave { get; set; }
        public Task<CharacterState?> LoadAsync(string id, CancellationToken token) => Task.FromResult(States.GetValueOrDefault(id));
        public Task SaveAsync(CharacterState state, CancellationToken token)
        {
            if (FailNextAppliedSave && state.Receipts.Count > 0)
            { FailNextAppliedSave = false; throw new IOException("Fake commit failure"); }
            States[state.CharacterId] = state; return Task.CompletedTask;
        }
    }
    private sealed class Clock : TimeProvider
    {
        public long Seconds { get; set; } = 1000;
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.FromUnixTimeSeconds(Seconds);
    }
    private sealed class Advisor : IAdvisor
    {
        public List<ContextUpdate> Requests { get; } = [];
        public TaskCompletionSource? Hold { get; set; }
        public Exception? Failure { get; set; }
        public AdviceSections? Panels { get; set; }
        public bool Unresolved { get; set; }
        public List<MapPoi>? Pins { get; set; }
        public async Task<Recommendation> RecommendAsync(CharacterState state, ContextUpdate update, CancellationToken token)
        {
            Requests.Add(update);
            if (Hold is not null) await Hold.Task.WaitAsync(token);
            if (Failure is not null) throw Failure;
            return new("fake advice", [], "fake", update.Type == "snapshot", Advice: Panels, MapPins: Pins)
                { DestinationUnresolved = Unresolved };
        }
    }
    private static ObservationExport Export(string id = "export-1", double x = .2, List<GameplayEvent>? events = null) =>
        new(2, "character-1", "session-1", id, 1000, ContextTests.Update().Sections,
            events ?? [], new("available", 1000, new JsonObject { ["zone"] = "Test zone", ["mapId"] = 1, ["x"] = x, ["y"] = .5, ["facing"] = 1.2 }), false);

    [Fact]
    public async Task UnverifiedOptionalTravelCannotDisplaceIndependentAdviceOrScheduleARequest()
    {
        var store = new Store();
        var plan = new ProgressionItinerary([
            new("later", 1, "Visit the tower.", [], true, ["missing"], [], "If accessible.", []),
            new("here", 2, "Inspect your spare gear.", [], true, [], [], "", [], false)
        ]);
        var advisor = new Advisor { Panels = new(NextSteps: plan.Text, Itinerary: plan) };
        var engine = new ObservationEngine(store, advisor, new Clock());
        await engine.ImportAsync(Export(), default);
        var receipt = await engine.AskAsync("character-1", ConversationHistory.UpdateAdviceQuestion, null, false, default);
        Assert.True(receipt.Applied);
        var saved = store.States["character-1"];
        Assert.Equal("1. Inspect your spare gear.", saved.Advice.NextSteps);
        Assert.Equal("Visit the tower. If accessible.", Assert.Single(saved.Advice.Itinerary!.DeferredTravel!));
        Assert.Equal("here", Assert.Single(saved.Strategy.Plan!.Steps).Id);
        Assert.Single(NextStepChecklist.Current(saved, 1000));
        Assert.Empty(LocalNavigationPlanner.Destinations(saved, 1000));
        Assert.Null(saved.NavigationRefresh);
        Assert.Single(advisor.Requests);
    }

    [Fact]
    public async Task InconclusiveSearchPreservesDirectionsAndPendingWork()
    {
        var store = new Store(); var clock = new Clock();
        var advisor = new Advisor { Unresolved = true, Panels = new(NextSteps:"[clear]", Navigation:"[clear]") };
        var engine = new ObservationEngine(store,advisor,clock);
        var initial = await engine.ImportAsync(Export(events:[new(1,"quest_accepted","quest",1000)]),default);
        store.States["character-1"] = initial with { Advice = new(NextSteps:"1. Visit camp",Navigation:"Via bridge") };
        clock.Seconds=1015;
        var result=await engine.AskAsync("character-1","ignored",null,true,default);
        var saved=store.States["character-1"];
        Assert.False(result.Applied);
        Assert.True(saved.AdviceAwaitingDestination);
        Assert.Equal("Via bridge",saved.Advice.Navigation);
        Assert.Equal("1. Visit camp",saved.Advice.NextSteps);
        Assert.NotEmpty(saved.PendingEvents);
        Assert.False(ObservationEngine.AutomaticReady(saved,3000));
    }

    [Fact]
    public async Task EightQuestHubInteractionsProduceOneAssessmentAfterTheLastInteractionSettles()
    {
        var store = new Store(); var advisor = new Advisor(); var clock = new Clock();
        var engine = new ObservationEngine(store, advisor, clock); var events = new List<GameplayEvent>();
        for (var index = 0; index < 8; index++)
        {
            clock.Seconds = 1000 + index * 6;
            events.Add(new(index + 1, index < 5 ? "quest_turned_in" : "quest_accepted", "quest-" + index, clock.Seconds));
            var state = await engine.ImportAsync(Export("hub-" + index, events: events.ToList()) with { ObservedAt = clock.Seconds }, default);
            Assert.False(ObservationEngine.AutomaticReady(state, clock.Seconds + 5));
            Assert.Empty(advisor.Requests);
        }
        var ready = store.States["character-1"];
        Assert.False(ObservationEngine.AutomaticReady(ready, 1056));
        clock.Seconds = 1057; Assert.True(ObservationEngine.AutomaticReady(ready, clock.Seconds));
        await engine.AskAsync("character-1", "ignored", null, true, default);
        Assert.Equal(8, Assert.Single(advisor.Requests).Events.Count);
        Assert.Empty(store.States["character-1"].PendingEvents);
        Assert.False(ObservationEngine.AutomaticReady(store.States["character-1"], 2000));
    }

    [Fact]
    public async Task FailedBatchSurvivesRestartWithoutRetriesFromRoutineChangesAndNewMajorEventCanProceed()
    {
        var store = new Store(); var advisor = new Advisor { Failure = new ProviderRejectedException("Fixture rejection") };
        var clock = new Clock(); var engine = new ObservationEngine(store, advisor, clock);
        var events = new List<GameplayEvent> { new(1, "quest_accepted", "quest", 1000) };
        await engine.ImportAsync(Export(events: events), default); clock.Seconds = 1015;
        await Assert.ThrowsAsync<ProviderRejectedException>(() => engine.AskAsync("character-1", "ignored", null, true, default));
        // A serialized restart keeps the suppression marker and every pending event.
        store.States["character-1"] = System.Text.Json.JsonSerializer.Deserialize<CharacterState>(
            System.Text.Json.JsonSerializer.Serialize(store.States["character-1"], Protocol.Json), Protocol.Json)!;
        engine = new ObservationEngine(store, advisor, clock); clock.Seconds = 2000;
        events.Add(new(2, "bag_gear_changed", "bags", 2000));
        var state = await engine.ImportAsync(Export("routine", events: events) with { ObservedAt = 2000 }, default);
        Assert.False(ObservationEngine.AutomaticReady(state, 3000, resumeInterrupted: true));
        Assert.True(PriorityScheduling.FailedBatchUnchanged(state));
        Assert.Empty(PriorityScheduling.Status(state, 3000));
        Assert.Single(advisor.Requests); Assert.NotEmpty(state.PendingEvents);
        events.Add(new(3, "quest_turned_in", "quest", 2001)); clock.Seconds = 2001;
        state = await engine.ImportAsync(Export("major", events: events) with { ObservedAt = 2001 }, default);
        clock.Seconds = 2016; Assert.True(ObservationEngine.AutomaticReady(state, clock.Seconds));
        advisor.Failure = null; await engine.AskAsync("character-1", "ignored", null, true, default);
        Assert.Equal(2, advisor.Requests.Count); Assert.Null(store.States["character-1"].FailedAdviceBatchFingerprint);
        Assert.Empty(store.States["character-1"].PendingEvents);
    }

    [Fact]
    public async Task LegacyAndTalentPointsUsePrioritySettlingAndRetainFailedAssessmentAcrossRestart()
    {
        var store = new Store(); var advisor = new Advisor(); var clock = new Clock();
        var engine = new ObservationEngine(store, advisor, clock);
        var export = Export(events: [new(1, "talent_points_earned", "class", 1000),
            new(2, "legacy_points_earned", "legacy", 1000)]);
        export.Sections["legacy"] = new("partial", 1000, JsonNode.Parse("""
            {"trees":[{"status":"partial","data":{"treeCurrencies":[{"currencies":[{"quantity":1,"spent":0}]}]}}],
             "challenges":[{"id":200,"rewardPoints":1,"completed":false}]}
            """)!.AsObject());
        var imported = await engine.ImportAsync(export, CancellationToken.None);
        Assert.Empty(advisor.Requests);
        Assert.False(ObservationEngine.AutomaticReady(imported, 1002));
        Assert.True(ObservationEngine.AutomaticReady(imported, 1003));
        Assert.True(ObservationEngine.AutomaticReady(imported, 1060));
        clock.Seconds = 1060;
        advisor.Failure = new IOException("Fake provider unavailable");
        await Assert.ThrowsAsync<IOException>(() => engine.AskAsync("character-1", "Assess changes", null, true, CancellationToken.None));
        engine = new ObservationEngine(store, advisor, clock);
        var retained = await engine.ReadAsync("character-1", CancellationToken.None);
        Assert.Equal(2, retained!.PendingEvents.Count);
        Assert.NotNull(retained.UncertainBatchId);
        Assert.Equal(1, retained.Sections["legacy"].Data!["challenges"]![0]!["rewardPoints"]!.GetValue<int>());
        Assert.False(ObservationEngine.AutomaticReady(retained, 2000));
    }

    [Fact]
    public async Task GeneralChatWorksWithoutAnySnapshotAndKeepsConversation()
    {
        var store = new Store(); var advisor = new Advisor();
        var engine = new ObservationEngine(store, advisor, new Clock());
        var receipt = await engine.AskAsync(ObservationEngine.GeneralChat, "Hello", "Prefer relaxed PvE.", false, CancellationToken.None, chat: true);
        Assert.Equal(0, receipt.SnapshotVersion);
        var state = store.States[ObservationEngine.GeneralChat];
        Assert.Single(state.Conversation); Assert.Single(state.PlayerNotes); Assert.Empty(state.Sections);
    }

    [Fact]
    public async Task CoordinateUpdatesNeverTriggerAiOrAdvanceStrategicVersion()
    {
        var store = new Store(); var advisor = new Advisor();
        var engine = new ObservationEngine(store, advisor, new Clock());
        var first = await engine.ImportAsync(Export(), CancellationToken.None);
        var second = await engine.ImportAsync(Export("export-2", .7), CancellationToken.None);
        Assert.Equal(first.Version, second.Version);
        Assert.Empty(advisor.Requests); Assert.Empty(second.PendingEvents);
        Assert.False(ObservationEngine.AutomaticReady(second, 10000));
        Assert.Equal(.7, second.Telemetry!.Data!["x"]!.GetValue<double>());
        Assert.DoesNotContain("location", second.Sections.Keys);
        Assert.Null(second.Sections["zone"].Data!["x"]);
    }

    [Fact]
    public async Task BagGearStaysLocalUntilExplicitAssessmentAndOnlyChangedInventoryIsSent()
    {
        var store = new Store(); var advisor = new Advisor(); var clock = new Clock();
        var engine = new ObservationEngine(store, advisor, clock);
        var initial = Export();
        initial.Sections["equipment"] = new("available", 1000, JsonNode.Parse("""
            {"slots":[{"slot":16,"link":"item:old:enchant","stats":{"ITEM_MOD_STRENGTH_SHORT":2}}]}
            """)!.AsObject());
        initial.Sections["inventory"] = new("available", 1000, new JsonObject { ["items"] = new JsonArray() });
        await engine.ImportAsync(initial, CancellationToken.None);
        await engine.AskAsync("character-1", "Next steps?", null, false, CancellationToken.None);
        clock.Seconds = 1050;
        var changed = Export("new-gear", events: [new(1, "bag_gear_changed", "carried-gear", 1050)]);
        changed.Sections["equipment"] = initial.Sections["equipment"];
        changed.Sections["inventory"] = new("partial", 1050, JsonNode.Parse("""
            {"items":[{"bag":0,"slot":3,"link":"item:new:random-suffix","requiredLevel":16,
            "stats":{"ITEM_MOD_STRENGTH_SHORT":7},"tooltipStatus":"unavailable"}],"pendingItemCount":1}
            """)!.AsObject());
        await engine.ImportAsync(changed, CancellationToken.None);
        Assert.Single(advisor.Requests); // Importing alone never contacts a provider.
        Assert.False(ObservationEngine.AutomaticReady(store.States["character-1"], 1109));
        clock.Seconds = 1110;
        Assert.False(ObservationEngine.AutomaticReady(store.States["character-1"], 10000));
        await engine.AskAsync("character-1", "Assess current gameplay changes", null, false, CancellationToken.None);
        var request = advisor.Requests[1];
        Assert.Equal("delta", request.Type);
        Assert.Equal(new[] { "inventory" }, request.Sections.Keys);
        Assert.Equal("partial", request.Sections["inventory"].Status);
        Assert.Equal("item:new:random-suffix", request.Sections["inventory"].Data!["items"]![0]!["link"]!.GetValue<string>());
        Assert.Equal(7, request.Sections["inventory"].Data!["items"]![0]!["stats"]!["ITEM_MOD_STRENGTH_SHORT"]!.GetValue<int>());
        Assert.Single(request.Events);
        Assert.Empty(store.States["character-1"].PendingEvents);
    }

    [Fact]
    public async Task MapUpdatesStayLocalAndCategorizedAdviceSurvivesGeneralChatAndReload()
    {
        var store = new Store(); var advisor = new Advisor { Panels = new("Quest steps", "Mining plan", "Bag upgrade") };
        var engine = new ObservationEngine(store, advisor, new Clock());
        var first = Export() with { Map = new("available", 1000, new JsonObject { ["mapId"] = 1432, ["points"] = new JsonArray() }) };
        var a = await engine.ImportAsync(first, CancellationToken.None);
        var changed = first with { ExportId = "map-only", Map = new("partial", 1001, JsonNode.Parse("""
            {"mapId":1432,"points":[{"id":"area:1","mapId":1432,"name":"Area","category":"Landmark","x":0.2,"y":0.3,"source":"API"}]}
            """)!.AsObject()) };
        var b = await engine.ImportAsync(changed, CancellationToken.None);
        Assert.Equal(a.Version, b.Version); Assert.Empty(b.PendingEvents); Assert.Empty(advisor.Requests);
        Assert.NotNull(b.MapObservation); Assert.DoesNotContain("map", b.Sections.Keys);
        var receipt = await engine.AskAsync("character-1", "Next steps", null, false, CancellationToken.None);
        Assert.Equal("Bag upgrade", receipt.Advice!.Gear); Assert.DoesNotContain("Bag upgrade", receipt.Text);
        Assert.DoesNotContain("map", advisor.Requests[0].Sections.Keys);
        advisor.Panels = new("", "", "");
        await engine.AskAsync("character-1", "Hello", null, false, CancellationToken.None);
        Assert.Equal("Mining plan", store.States["character-1"].Advice.Professions);
        var root = Path.Combine(Path.GetTempPath(), "AzerothAICompanion-map-state-" + Guid.NewGuid());
        try
        {
            var disk = new SqliteCharacterStore(root);
            await disk.SaveAsync(store.States["character-1"], CancellationToken.None);
            var restored = await new SqliteCharacterStore(root).LoadAsync("character-1", CancellationToken.None);
            Assert.Equal("Quest steps", restored!.Advice.Quests); Assert.NotNull(restored.MapObservation);
        }
        finally { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); Directory.Delete(root, true); }
    }

    [Fact]
    public void PrioritySettlingMaximumBurstCooldownAndDeferralAreWindowsOwned()
    {
        var state = new CharacterState { PendingEvents = [new("s", new(1,"equipment_changed",null,1000))],
            FirstPendingAt = 1000, LastPendingAt = 1050 };
        Assert.False(ObservationEngine.AutomaticReady(state with { LastPendingAt = 1013 },1014));
        Assert.True(ObservationEngine.AutomaticReady(state with { LastPendingAt = 1013 },1015));
        Assert.True(ObservationEngine.AutomaticReady(state with { LastPendingAt=1299 },1300));
        Assert.False(ObservationEngine.AutomaticReady(state with { LastAutomaticAttemptAt=1100 },1110));
        Assert.False(ObservationEngine.AutomaticReady(state with { BlockedAtExport=true },1500));
        Assert.False(ObservationEngine.AutomaticReady(state with { UncertainBatchId="pending" },1500));
    }

    [Fact]
    public async Task RepeatedExportsDeduplicateEventsAndIncrementalAssessmentExcludesCoordinates()
    {
        var store = new Store(); var advisor = new Advisor();
        var engine = new ObservationEngine(store, advisor, new Clock());
        var export = Export(events: [new(1,"quest_accepted","quest:1",1000)]);
        await engine.ImportAsync(export, CancellationToken.None);
        await engine.ImportAsync(export with { ExportId="export-2" }, CancellationToken.None);
        Assert.Single(store.States["character-1"].PendingEvents);
        await engine.AskAsync("character-1","Assess",null,false,CancellationToken.None);
        await engine.ImportAsync(export with { ExportId="export-3", Events=[new(1,"quest_accepted","quest:1",1000),new(2,"quest_turned_in","quest:1",1001)] }, CancellationToken.None);
        await engine.AskAsync("character-1","Next?",null,false,CancellationToken.None);
        Assert.Equal("delta", advisor.Requests[1].Type);
        Assert.Empty(advisor.Requests[1].Sections);
        Assert.Single(advisor.Requests[1].Events);
        Assert.Empty(store.States["character-1"].PendingEvents);
    }

    [Fact]
    public async Task ImportDuringAiRequestPreservesNewEventsAndNewerSnapshot()
    {
        var store = new Store(); var advisor = new Advisor { Hold = new() }; var clock = new Clock();
        var engine = new ObservationEngine(store, advisor, clock);
        await engine.ImportAsync(Export(events:[new(1,"quest_accepted","1",1000)]), CancellationToken.None);
        var request = engine.AskAsync("character-1","Assess",null,false,CancellationToken.None);
        clock.Seconds = 1050;
        var next = Export("export-2", events:[new(1,"quest_accepted","1",1000), new(2,"quest_turned_in","1",1050)]);
        next.Sections["character"] = new("available",1050,new JsonObject { ["level"]=15 });
        await engine.ImportAsync(next, CancellationToken.None);
        advisor.Hold.SetResult(); await request;
        var state = store.States["character-1"];
        Assert.Single(state.PendingEvents); Assert.Equal(2,state.PendingEvents[0].Event.Sequence);
        Assert.Equal(1050,state.FirstPendingAt); Assert.Equal(2,state.Version); Assert.Equal(1,state.AssessedVersion);
        Assert.Equal(15,state.Sections["character"].Data!["level"]!.GetValue<int>());
    }

    [Fact]
    public async Task CompletedCapturedAdviceStaysVisibleWhileNewerEquipmentAwaitsAssessment()
    {
        var store = new Store(); var clock = new Clock();
        var advisor = new Advisor { Hold = new(), Panels = new(Gear: "Equip the girdle from your bags.", NextSteps: "1. Equip the girdle.") };
        var engine = new ObservationEngine(store, advisor, clock);
        var first = Export();
        first.Sections["equipment"] = new("available", 1000, JsonNode.Parse("""{"slots":[{"slot":6,"itemId":2172}]}""")!.AsObject());
        await engine.ImportAsync(first, CancellationToken.None);
        var request = engine.AskAsync("character-1", "Assess", null, false, CancellationToken.None);
        var newer = Export("export-2", events: [new(1, "equipment_changed", "6", 1050)]);
        newer.Sections["equipment"] = new("available", 1050, JsonNode.Parse("""{"slots":[{"slot":6,"itemId":6548}]}""")!.AsObject());
        clock.Seconds = 1050;
        await engine.ImportAsync(newer, CancellationToken.None);
        advisor.Hold.SetResult(); await request;
        var state = store.States["character-1"];
        var shown = BriefingPresentation.From(state.Advice, state);
        Assert.True(shown.AwaitingAssessment); Assert.Equal(state.Advice, shown.Advice);
        Assert.Contains("Equip", state.Advice.Gear); Assert.Single(state.PendingEvents); Assert.Single(advisor.Requests);
    }

    [Fact]
    public async Task FailureRetainsPendingEventsAndAmbiguousOutcomeRequiresRecovery()
    {
        var store = new Store(); var advisor = new Advisor { Failure = new HttpRequestException("disconnected") };
        var engine = new ObservationEngine(store, advisor, new Clock());
        await engine.ImportAsync(Export(events:[new(1,"level_changed","level",1000)]),CancellationToken.None);
        await Assert.ThrowsAsync<HttpRequestException>(() => engine.AskAsync("character-1","Assess",null,false,CancellationToken.None));
        Assert.Single(store.States["character-1"].PendingEvents);
        Assert.NotNull(store.States["character-1"].UncertainBatchId);
        await Assert.ThrowsAsync<ProviderRejectedException>(() => engine.AskAsync("character-1","Again",null,false,CancellationToken.None));
        Assert.Single(advisor.Requests);
        await engine.RecoverAsync("character-1",CancellationToken.None);
        advisor.Failure=null;
        await engine.AskAsync("character-1","Retry",null,false,CancellationToken.None);
        Assert.Empty(store.States["character-1"].PendingEvents);
    }

    [Fact]
    public async Task DefiniteRejectionPreservesGoalsAndDoesNotLeaveUncertainMarker()
    {
        var store = new Store(); var advisor = new Advisor { Failure = new ProviderRejectedException("signed out") };
        var engine = new ObservationEngine(store, advisor, new Clock());
        await Assert.ThrowsAsync<ProviderRejectedException>(() => engine.AskAsync("general-chat","Hello","My goals",false,CancellationToken.None));
        Assert.Null(store.States["general-chat"].UncertainBatchId);
        Assert.Single(store.States["general-chat"].PlayerNotes);
    }

    [Fact]
    public async Task PersistenceFailureAfterACompleteReplyRetainsUncertaintyAndDoesNotAcknowledgeEvents()
    {
        var store = new Store(); var advisor = new Advisor(); var engine = new ObservationEngine(store, advisor, new Clock());
        await engine.ImportAsync(Export(events: [new(1, "level_changed", "level", 1000)]), default);
        store.FailNextAppliedSave = true;
        await Assert.ThrowsAsync<IOException>(() => engine.AskAsync("character-1", "Assess", null, false, default));
        var state = store.States["character-1"];
        Assert.NotNull(state.UncertainBatchId); Assert.Single(state.PendingEvents); Assert.Empty(state.Receipts);
        Assert.Single(advisor.Requests);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("[]")]
    [InlineData("{\"schemaVersion\":\"bad\"}")]
    public void MalformedObservationCannotCrashBackgroundHost(string text)
    {
        Assert.ThrowsAny<Exception>(() => ObservationProtocol.Read(text));
    }

    [Fact]
    public async Task SqliteSurvivesReopeningAndKeepsCharactersSeparate()
    {
        var root=Path.Combine(Path.GetTempPath(),"AzerothAICompanion-sqlite-"+Guid.NewGuid());
        try
        {
            var store=new SqliteCharacterStore(root);
            await store.SaveAsync(new CharacterState { CharacterId="one",PlayerNotes=[new("1",1000,"goal one")] },CancellationToken.None);
            await store.SaveAsync(new CharacterState { CharacterId="two",PlayerNotes=[new("2",1000,"goal two")] },CancellationToken.None);
            var reopened=new SqliteCharacterStore(root);
            Assert.Equal("goal one",(await reopened.LoadAsync("one",CancellationToken.None))!.PlayerNotes[0].Text);
            Assert.Equal(2,(await reopened.CharacterIdsAsync(CancellationToken.None)).Count);
        }
        finally { if(Directory.Exists(root)) Directory.Delete(root,true); }
    }
}
