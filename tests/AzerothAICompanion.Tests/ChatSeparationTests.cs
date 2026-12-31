using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Windows.Forms;
using AzerothAICompanion.Bridge;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

[Collection("Desktop lifecycle")]
public sealed class ChatSeparationTests
{
    private sealed class Advisor(Func<CharacterState, ContextUpdate, Recommendation> answer) : IAdvisor
    {
        public Task<Recommendation> RecommendAsync(CharacterState state, ContextUpdate update, CancellationToken token) =>
            Task.FromResult(answer(state, update));
    }
    private sealed class Store(CharacterState state) : ICharacterStore
    {
        public CharacterState State { get; private set; } = state;
        public Task<CharacterState?> LoadAsync(string id, CancellationToken token) => Task.FromResult<CharacterState?>(State);
        public Task SaveAsync(CharacterState value, CancellationToken token) { State = value; return Task.CompletedTask; }
    }
    [Theory]
    [InlineData(true, true)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task MapLookupRequiresSearchAndCitationAndLeavesNoChatOverlay(bool searched, bool cited)
    {
        var state = State();
        var store = new Store(state);
        var engine = new ObservationEngine(store, new Advisor((_, update) =>
        {
            Assert.Equal(RequestPurpose.Chat, update.Purpose);
            return Answer(Pin()) with { WebResearchPerformed = searched,
                Sources = cited ? [new("Source", Pin().SourceUrl!)] : [] };
        }), TimeProvider.System);
        var reply = await engine.AskAsync(state.CharacterId, "Fixture trainer", null, false, default,
            chat: true, mapSearch: true);
        Assert.Equal(searched && cited ? 1 : 0, reply.MapPins?.Count ?? 0);
        Assert.Empty(store.State.ChatMapReferences);
        Assert.Empty(store.State.ChatMapPins);
        Assert.Empty(store.State.Conversation);
        Assert.Empty(store.State.Receipts);
        Assert.Null(store.State.ChatUncertainBatchId);
        Assert.Equal(state.Advice, store.State.Advice);
    }

    [Theory]
    [InlineData(false, true, true, true)]
    [InlineData(true, true, true, true)]
    [InlineData(false, false, true, true)]
    [InlineData(true, true, false, true)]
    [InlineData(false, true, false, false)]
    public async Task MapSearchAcceptsPinsWithoutChatTextOnlyWithSearchAndMatchingSource(
        bool retail, bool searched, bool cited, bool hasPin)
    {
        var state = RetailTests.State(retail);
        var pin = Pin() with { MapId = retail ? 84 : 1453, ClassToken = null };
        var store = new Store(state);
        var rpc = new ChatGptAdvisorTests.FakeRpc
        {
            WebSearch = searched,
            Response = JsonSerializer.Serialize(new
            {
                sources = new[] { new { title = "Fixture", url = cited ? pin.SourceUrl : "https://example.com/other" } },
                mapPins = hasPin ? new[] { pin } : Array.Empty<MapPoi>()
            }, Protocol.Json)
        };
        var engine = new ObservationEngine(store, new ChatGptAdvisor(rpc, "fixture", "fixture"), TimeProvider.System);
        if (!searched)
        {
            await Assert.ThrowsAsync<RecommendationRejectedException>(() =>
                engine.AskAsync(state.CharacterId, "Fixture trainer", null, false, default, chat: true, mapSearch: true));
            Assert.Empty(store.State.ChatMapReferences);
            Assert.Empty(store.State.Conversation);
            return;
        }
        var reply = await engine.AskAsync(state.CharacterId, "Fixture trainer", null, false, default,
            chat: true, mapSearch: true);
        var turn = Assert.Single(rpc.Calls, call => call.Method == "turn/start").Parameters;
        var fields = turn["outputSchema"]!["properties"]!.AsObject();
        Assert.Equal(4, fields.Count);
        Assert.True(fields.ContainsKey("locationEvidence"));
        Assert.True(fields.ContainsKey("researchCheck"));
        Assert.True(fields.ContainsKey("sources") && fields.ContainsKey("mapPins"));
        if (hasPin && searched && cited) Assert.Equal(pin.MapId, Assert.Single(reply.MapPins!).MapId);
        else Assert.Empty(reply.MapPins ?? []);
        Assert.Empty(store.State.Conversation);
        Assert.Empty(store.State.ChatMapReferences);
        Assert.Null(store.State.ChatUncertainBatchId);
        Assert.Throws<ProtocolException>(() => ChatFormat.Parse(System.Text.Json.Nodes.JsonNode.Parse(rpc.Response)));
    }

    [Fact]
    public async Task VerifiedMapSearchCoversLocationsAcrossBothEditionsWithoutChatHistory()
    {
        string[] categories = ["NPC", "Place", "Collectible", "Dungeon", "Raid", "POI"];
        foreach (var retail in new[] { false, true })
        {
            var state = RetailTests.State(retail);
            var pins = categories.Select(category => Pin(name: category) with
                { Category = category, MapId = retail ? 84 : 1453, ClassToken = null }).ToList();
            var rpc = new ChatGptAdvisorTests.FakeRpc
            {
                WebSearch = true,
                Response = JsonSerializer.Serialize(new
                {
                    sources = new[] { new { title = "Fixture", url = Pin().SourceUrl } },
                    mapPins = pins
                }, Protocol.Json)
            };
            var engine = new ObservationEngine(new Store(state), new ChatGptAdvisor(rpc, "fixture", "fixture"), TimeProvider.System);
            var result = await engine.AskAsync(state.CharacterId, "Fixture", null, false, default, chat: true, mapSearch: true);
            var turn = Assert.Single(rpc.Calls, c => c.Method == "turn/start").Parameters;
            var input = turn["input"]![0]!["text"]!.ToString();
            Assert.DoesNotContain("recentConversation", input);
            Assert.DoesNotContain("currentAdvice", input);
            var allowed = turn["outputSchema"]!["properties"]!["mapPins"]!["items"]!["properties"]!["category"]!["enum"]!;
            Assert.All(categories, category => Assert.Contains(allowed.AsArray(), item => item!.ToString() == category));
            Assert.Equal(categories, Place.Locations(result.MapPins!, state).Select(place => place.Name));
        }
    }

    [Fact]
    public void PlaceSearchRanksNamesAndGroupsOnlyEligiblePositionsOnOneMap()
    {
        var first = Pin(name: "Fixture Hold") with { Category = "NPC" };
        var places = Place.Locations([first, first with { X = .5 }, first with { MapId = 1432 },
            first with { X = .95, Personal = true }, first with { X = .9, ClassToken = "MAGE" }], State()).ToList();
        Assert.Equal(2, places.Count);
        var target = places.Single(p => p.MapId == 1453);
        Assert.True(target.Reached(1453, new(.4, .4)));
        Assert.False(target.Reached(1432, new(.4, .4)));
        Assert.False(target.Reached(1453, new(.8, .4)));
        Assert.True(Place.Find(places, "Fixure Hold").First().Fuzzy);
        Assert.False(Place.Find(places, "fixTure").First().Fuzzy);
        Assert.Empty(Place.Find(places, "missing"));
    }

    [Fact]
    public void ToolbarFindsLocalMapsAndOnlyExplicitAiSelectionRequestsResearch()
    {
        RunSta(() =>
        {
            var directory = Directory.CreateTempSubdirectory("AzerothAICompanion-place-");
            try
            {
                var state = State();
                var calls = 0;
                VisualLocationPacket? visual = null;
                using var form = new MapForm(() => [state], directory.FullName, state.CharacterId, _ => visual, useLocalRouting: false)
                    { Opacity = 0, ShowInTaskbar = false };
                form.SearchWithAi = (id, name, _) =>
                {
                    calls++;
                    return Task.FromResult(new Receipt(1, id, state.SessionId, "lookup", 1, 1, "Result", [], true, MapPins: [Pin()]));
                };
                form.Show();
                var input = Assert.IsType<MapSearchInput>(Assert.Single(form.Controls.Find("MapSearch", true)));
                var list = Assert.IsType<ListBox>(Assert.Single(form.Controls.Find("MapMatches", true)));
                void Key(Keys key) => typeof(Control).GetMethod("OnKeyDown",
                    System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(input, [new KeyEventArgs(key)]);
                input.Focus();
                var clear = Assert.Single(form.Controls.Find("ClearMapSearch", true));
                Assert.True(clear.Right < clear.Parent!.ClientSize.Width && clear.Top > 0);
                Assert.Equal("Georgia", input.Font.Name);
                Assert.Equal(input.Font, list.Font);
                Assert.True(input.ClientSize.Height >= input.Font.Height);
                Assert.InRange(2 * input.Top + input.Font.Height - input.Parent!.Height, 0, 1);
                input.Text = "Gelihast";
                Key(Keys.Enter);
                Assert.Equal("Gelihast", form.Canvas.SearchPlace?.Name);
                Assert.Contains(InstanceMapCatalog.Maps, m => m.Id == (int)form.Canvas.Tag!);
                Assert.DoesNotContain(form.Dialogs(), f => f.Name == "PoiDialog" && f.Visible);
                Assert.False(list.Visible);
                if (Environment.GetEnvironmentVariable("AZEROTHAICOMPANION_UI_PREVIEW") is { } preview)
                {
                    Directory.CreateDirectory(preview);
                    var bar = input.Parent!.Parent!;
                    using var frame = new System.Drawing.Bitmap(bar.Width, bar.Height);
                    bar.DrawToBitmap(frame, bar.ClientRectangle);
                    frame.Save(Path.Combine(preview, "map-search.png"));
                }
                input.Focus();
                var name = MapCatalog.WorldMaps.First(m => m.Id == 1432).Name;
                input.Text = name[..^1];
                Assert.Null(form.Canvas.SearchPlace);
                input.SelectionStart = input.TextLength;
                typeof(MapForm).GetMethod("Suggest", System.Reflection.BindingFlags.NonPublic |
                    System.Reflection.BindingFlags.Instance)!.Invoke(form, null);
                Assert.Equal(name[^1..], input.Completion);
                Assert.Equal(name[..^1], input.Text);
                Key(Keys.Tab);
                Assert.Equal(name, input.Text);
                Key(Keys.Enter);
                Assert.Equal(1432, form.Canvas.Tag);
                Assert.Equal(name, form.Canvas.SearchPlace?.Name);
                Assert.Equal(0, calls);
                input.Focus();
                input.Text = "zzzzzzzzzzzzzzzzzzzzzzzzzz";
                Key(Keys.Enter);
                Assert.True(list.Visible);
                Assert.Null(form.Canvas.SearchPlace);
                Assert.Equal(0, calls);
                Key(Keys.Down);
                Key(Keys.Enter);
                Assert.Equal(1, calls);
                Assert.Equal(1453, form.Canvas.Tag);
                Assert.Equal(Pin().Name, form.Canvas.SearchPlace?.Name);
                visual = new(VisualLocationPacket.HashCharacter(state.CharacterId), 1453, .3, .4, null,
                    DateTimeOffset.UtcNow.ToUnixTimeSeconds(), 1);
                typeof(MapForm).GetMethod("RefreshMap", System.Reflection.BindingFlags.NonPublic |
                    System.Reflection.BindingFlags.Instance)!.Invoke(form, null);
                Assert.Null(form.Canvas.SearchPlace);

                var pending = new TaskCompletionSource<Receipt>();
                CancellationToken lookup = default;
                form.SearchWithAi = (_, _, token) => { lookup = token; return pending.Task; };
                input.Focus();
                input.Text = "zzzzzzzzzzzzzzzzzzzzzzzzzz";
                Key(Keys.Down);
                Key(Keys.Enter);
                Assert.True(lookup.CanBeCanceled);
                Assert.Contains("Esc to cancel", list.Items[0]!.ToString());
                form.Canvas.Focus();
                Application.DoEvents();
                Assert.True(lookup.IsCancellationRequested);
                Assert.False(list.Visible);
                pending.SetResult(new Receipt(1, state.CharacterId, state.SessionId, "late", 1, 1, "Late", [], true, MapPins: [Pin()]));
                Application.DoEvents();
                Assert.Null(form.Canvas.SearchPlace);
            }
            finally
            {
                Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
                directory.Delete(true);
            }
        });
    }

    private static CharacterState State()
    {
        var update = ContextTests.Update();
        update.Sections["character"].Data!["classToken"] = "PALADIN";
        update.Sections["character"].Data!["faction"] = "Alliance";
        return ContextMerger.Apply(null, update) with
        {
            Advice = new(NextSteps: "1. Follow the existing quest plan.", Navigation: "Use the existing journey."),
            Telemetry = new("available", DateTimeOffset.UtcNow.ToUnixTimeSeconds(), new() { ["mapId"] = 1453, ["x"] = .2, ["y"] = .3 })
        };
    }
    private static MapPoi Pin(string id = "trainer", string name = "Fixture trainer") =>
        new(id, 1453, name, "Trainer", .3, .4, "AI research · Fixture", "https://example.com/" + id, ClassToken: "PALADIN");
    private static Recommendation Answer(MapPoi? pin = null) => new("Manual answer", pin is null ? [] : [new(pin.Name, pin.SourceUrl!)], "fake",
        WebResearchPerformed: pin is not null, MapPins: pin is null ? null : [pin]);

    [Fact]
    public async Task LegacyMixedHistoryMigratesWithoutLosingManualTurnsContextOrRecoveryAndDoesNotDuplicateOnRestart()
    {
        var directory = Path.Combine(Path.GetTempPath(), "AzerothAICompanion-history-" + Guid.NewGuid());
        Directory.CreateDirectory(directory);
        try
        {
            var legacy = State() with
            {
                Conversation = [new(NavigationRequests.Question, "Internal route acknowledgement", new(Navigation: "Existing route")),
                    new("Show a trainer", "A sourced marker was added."),
                    new(AutomaticRefresh.AssessmentQuestion, "Internal assessment acknowledgement"),
                    // An explicitly tagged manual message is manual even if its text equals an internal template.
                    new(AutomaticRefresh.AssessmentQuestion, "The player's manual request", Purpose: RequestPurpose.Chat)],
                PlayerNotes = [new("goal", 1000, "Retain this goal")], UncertainBatchId = "interrupted-work",
                ChatUncertainBatchId = "interrupted-chat", AssessedAt = 1234,
                PendingEvents = [new("session", new(1, "level_changed", "level", 1000))],
                ProviderResponseId = "openai:old-mixed-conversation", RequestsSinceRefresh = 5,
                ChatMapPins = [Pin()], ChatPinsAt = 1000, ChatPinsClientKey = SqliteKnowledgeStore.ClientKey(State())
            };
            var legacyPath = Path.Combine(directory, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(legacy.CharacterId))) + ".json");
            var original = JsonSerializer.Serialize(legacy, Protocol.Json);
            await File.WriteAllTextAsync(legacyPath, original);
            var migrated = (await new SqliteCharacterStore(directory).LoadAsync(legacy.CharacterId, default))!;
            Assert.Equal(2, migrated.Conversation.Count); Assert.Equal(2, migrated.BackgroundConversation.Count);
            Assert.DoesNotContain(migrated.Conversation, turn => turn.Answer.StartsWith("Internal", StringComparison.Ordinal));
            Assert.Contains(migrated.Conversation, turn => turn.Answer == "The player's manual request");
            Assert.Equal(legacy.PlayerNotes, migrated.PlayerNotes); Assert.Equal(legacy.PendingEvents, migrated.PendingEvents);
            Assert.Equal(legacy.Advice, migrated.Advice); Assert.Equal(legacy.AssessedAt, migrated.AssessedAt);
            Assert.Equal(legacy.ChatMapPins, migrated.ChatMapPins);
            Assert.Equal(legacy.UncertainBatchId, migrated.UncertainBatchId); Assert.Equal(legacy.ChatUncertainBatchId, migrated.ChatUncertainBatchId);
            Assert.Null(migrated.ProviderResponseId); Assert.Equal(0, migrated.RequestsSinceRefresh);
            var restarted = (await new SqliteCharacterStore(directory).LoadAsync(legacy.CharacterId, default))!;
            Assert.Equal(JsonSerializer.Serialize(migrated, Protocol.Json), JsonSerializer.Serialize(restarted, Protocol.Json));
            Assert.Equal(original, await File.ReadAllTextAsync(legacyPath));
        }
        finally { Directory.Delete(directory, true); }
    }

    [Fact]
    public async Task RepeatedBackgroundRefreshesCannotEvictManualChatOrInsertTheirPromptsAndAnswers()
    {
        var store = new Store(State());
        var engine = new ObservationEngine(store, new Advisor((_, update) => new(
            update.Purpose == RequestPurpose.Chat ? "Manual reply" : "Background result", [], "fake")), TimeProvider.System);
        await engine.AskAsync(store.State.CharacterId, "My manual question", null, false, default, chat: true);
        for (var index = 0; index < 24; index++)
            await engine.AskAsync(store.State.CharacterId, NavigationRequests.Question, null, false, default);
        Assert.Equal("My manual question", Assert.Single(store.State.Conversation).Question);
        Assert.Equal(16, store.State.BackgroundConversation.Count);
        Assert.All(store.State.BackgroundConversation, turn => Assert.Equal(RequestPurpose.Assessment, turn.Purpose));
        Assert.Equal(RequestPurpose.Chat, store.State.Conversation[0].Purpose);
        Assert.Equal("1. Follow the existing quest plan.", store.State.Advice.NextSteps);
    }

    [Fact]
    public void NativeChatHidesLegacyAndNewBackgroundWorkAndKeepsTheManualConversation()
    {
        RunSta(() =>
        {
            var state = State() with { Conversation = [new("Where is my trainer?", "The manual trainer answer."),
                new(NavigationRequests.Question, "The old internal route acknowledgement."),
                new(AutomaticRefresh.AssessmentQuestion, "The old internal assessment acknowledgement.")] };
            var calls = 0;
            using var view = new AdviceView(() => (null, "Fixture"), (id, question, keep) =>
            {
                calls++;
                state = state with { BackgroundConversation = [.. state.BackgroundConversation,
                    new(question, "The new internal route acknowledgement.", Purpose: RequestPurpose.Assessment)] };
                return Task.FromResult("work");
            }, _ => new(1, "work", new(1, state.CharacterId, state.SessionId, "work", 1, 1000,
                "The new internal route acknowledgement.", [], Purpose: RequestPurpose.Assessment), null), () => [state], compact: true);
            using var form = new Form { Opacity = 0, ShowInTaskbar = false };
            form.Controls.Add(view); form.Show(); view.SelectCharacter(state.CharacterId);
            view.SetNavigation(state.CharacterId, new(NavigationRoute.Empty("Needs research"), [], "Needs research", []));
            NavigationUiTestActions.Research(view).PerformClick();
            Assert.Equal(1, calls);
            var text = Children(view).OfType<RichTextBox>().Single(box => box.Name == "GeneralChat").Text;
            Assert.Contains("Where is my trainer?", text); Assert.Contains("The manual trainer answer.", text);
            Assert.DoesNotContain("Research navigation for", text); Assert.DoesNotContain("internal", text);
            Assert.DoesNotContain("Reassess the pending", text);
            Assert.Equal("1. Follow the existing quest plan.", state.Advice.NextSteps);
        });
    }

    [Fact]
    public void TrainerRemainsVisibleThroughNavigationResearchFurtherChatAndPersistenceWithoutBecomingAPlanStop()
    {
        RunSta(() =>
        {
            var directory = Path.Combine(Path.GetTempPath(), "AzerothAICompanion-chat-map-" + Guid.NewGuid());
            try
            {
                var store = new SqliteCharacterStore(directory);
                var state = State(); store.SaveAsync(state, default).GetAwaiter().GetResult();
                var pin = Pin(); var workContextHadManualPrompt = false;
                var provider = new Advisor((context, update) =>
                {
                    if (update.Purpose == RequestPurpose.Chat) return update.Question == "Show a trainer" ? Answer(pin) : Answer();
                    workContextHadManualPrompt = ConversationHistory.Background(context).Any(turn => turn.Question == "Show a trainer");
                    return new("Internal navigation result", [], "work", Advice: new(Navigation: "Existing journey remains."), MapPins: []);
                });
                var cache = new SqliteKnowledgeStore(directory);
                var engine = new ObservationEngine(store, new ResearchCachingAdvisor(provider, cache, TimeProvider.System), TimeProvider.System);
                engine.AskAsync(state.CharacterId, "Show a trainer", null, false, default, chat: true).GetAwaiter().GetResult();
                state = store.LoadAsync(state.CharacterId, default).GetAwaiter().GetResult()!;
                using var shell = new MapForm(() => [state], directory, state.CharacterId) { Opacity = 0, ShowInTaskbar = false };
                void Refresh() => typeof(MapForm).GetMethod("RefreshMap", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(shell, null);
                shell.Show(); Refresh();
                Assert.Contains(shell.Canvas.Points, marker => marker.Id == pin.Id);
                Assert.False(MapRelevance.Includes(pin with { ClassToken = "MAGE" }, state));
                Assert.False(MapRelevance.Includes(pin with { Faction = "Horde" }, state));
                Assert.False(MapRelevance.Includes(pin with { RequiredSkillId = 182 }, state));
                engine.AskAsync(state.CharacterId, NavigationRequests.Question, null, false, default).GetAwaiter().GetResult();
                state = store.LoadAsync(state.CharacterId, default).GetAwaiter().GetResult()!;
                Refresh();
                Assert.Contains(shell.Canvas.Points, marker => marker.Id == pin.Id);
                engine.AskAsync(state.CharacterId, "Tell me more", null, false, default, chat: true).GetAwaiter().GetResult();
                state = new SqliteCharacterStore(directory).LoadAsync(state.CharacterId, default).GetAwaiter().GetResult()!;
                Refresh();
                Assert.Contains(shell.Canvas.Points, marker => marker.Id == pin.Id);
                Assert.DoesNotContain(ResearchMapPins.ForPlan(state), marker => marker.Id == pin.Id);
                Assert.Empty(cache.Read(state, DateTimeOffset.UtcNow.ToUnixTimeSeconds()));
                Assert.False(workContextHadManualPrompt);
                Assert.Equal("1. Follow the existing quest plan.", state.Advice.NextSteps);
                Assert.Null(state.NavigationNetwork); Assert.Empty(state.Plan.Steps);
                Assert.Equal(2, state.Conversation.Count); Assert.Single(state.BackgroundConversation);
                Assert.Contains(DestinationCatalog.From(state).Destinations, destination => destination.Name == pin.Name);
            }
            finally
            {
                Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
                if (Directory.Exists(directory)) Directory.Delete(directory, true);
            }
        });
    }

    [Fact]
    public void AddingAnotherChatMarkerPreservesTheFirstWithoutRenewingItsExpiry()
    {
        const long now = 1000000;
        var state = State(); var first = Pin(); var second = Pin("vendor", "Fixture vendor");
        var entries = ChatMapAnnotations.Merge(state, [first], now);
        state = state with { ChatMapReferences = entries };
        var merged = ChatMapAnnotations.Merge(state, [second], now + 86400);
        state = state with { ChatMapReferences = merged };
        Assert.Equal(2, ChatMapAnnotations.Read(state, now + 86400).Count);
        Assert.Equal(now + 7 * 86400, merged.Single(entry => entry.Location.Id == first.Id).ExpiresAt);
        Assert.Equal(second.Id, Assert.Single(ChatMapAnnotations.Read(state, now + 7 * 86400)).Location.Id);
        Assert.Empty(ChatMapAnnotations.Read(state with { ChatPinsClientKey = "another-build",
            Sections = [] }, now + 86400));
    }

    [Fact]
    public async Task LegacyDisappearedMarkerIsRecoveredOnlyFromMatchingExactBuildSearchAndCitationProvenance()
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds(); var pin = Pin() with { NextStep = true, RouteDestination = true };
        var state = State(); var key = SqliteKnowledgeStore.ClientKey(state)!;
        var receipt = new Receipt(1, state.CharacterId, state.SessionId, "old-chat", state.Version, now - 10,
            "The trainer was marked.", [new(pin.Name, pin.SourceUrl!)], true, MapPins: [pin]);
        state = state with { Conversation = [new("Show my trainer", receipt.Text), new(NavigationRequests.Question, "Internal route acknowledgement")],
            Receipts = new() { [receipt.BatchId] = new("", receipt) },
            Research = [new(key, now - 20, now + 86400, pin)] };
        var recovered = Assert.Single(ChatMapAnnotations.Read(state, now));
        Assert.False(recovered.Location.NextStep); Assert.False(recovered.Location.RouteDestination);
        Assert.Equal(now - 20, recovered.ResearchedAt); Assert.Equal(now + 86400, recovered.ExpiresAt);
        Assert.Contains(ResearchMapPins.Resolve(state), marker => marker.Id == pin.Id);
        Assert.DoesNotContain(ResearchMapPins.ForPlan(state), marker => marker.Id == pin.Id);
        Assert.Empty(ChatMapAnnotations.Read(state with { Research = [] }, now));
        Assert.Empty(ChatMapAnnotations.Read(state with { Research = [state.Research[0] with { ClientKey = "another-build" }] }, now));
        Assert.Empty(ChatMapAnnotations.Read(state with { Receipts = new() { [receipt.BatchId] = new("", receipt with { WebResearchPerformed = false }) } }, now));
        var store = new Store(state);
        var engine = new ObservationEngine(store, new Advisor((_, _) => throw new InvalidOperationException("Migration/import must not request AI")), TimeProvider.System);
        await engine.ImportAsync(new(2, state.CharacterId, state.SessionId, "local-refresh", now, state.Sections, [], state.Telemetry, false), default);
        Assert.Single(store.State.ChatMapReferences);
        Assert.Equal(pin.Id, Assert.Single(ChatMapAnnotations.Read(store.State with { Conversation = [], Receipts = [] }, now)).Location.Id);
    }

    private static IEnumerable<Control> Children(Control root) => root.Controls.Cast<Control>()
        .SelectMany(child => new[] { child }.Concat(Children(child)));
    private static void RunSta(Action action)
    {
        Exception? failure = null;
        var thread = new Thread(() => { try { action(); } catch (Exception error) { failure = error; } });
        thread.SetApartmentState(ApartmentState.STA); thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(30)), "Native Chat/map test did not complete.");
        Assert.Null(failure);
    }
}
