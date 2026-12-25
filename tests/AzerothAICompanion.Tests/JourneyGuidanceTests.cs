using System.Text.Json;
using System.Text.Json.Nodes;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class JourneyGuidanceTests
{
    private const string Source = "https://example.com/quest=42";
    private static CharacterState State()
    {
        var state = ContextMerger.Apply(null, ContextTests.Update()) with
        {
            AssessedAt = 900, Preferences = new(MaximumNextSteps: 7),
            Advice = new(NextSteps: "1. Find a party for Fixture Dungeon.")
        };
        state.Sections["zone"] = new("available", 1000, new() { ["mapId"] = 1431 });
        state.Sections["quests"] = new("available", 1000, JsonNode.Parse("""
            {"active":[{"id":42,"title":"Fixture Quest","complete":false,"requiresGroup":true}]}
            """)!.AsObject());
        return state with { AssessedSections = new(state.Sections) };
    }
    private static string Answer()
    {
        var pins = new[]
        {
            new MapPoi("entrance",1433,"Fixture Dungeon entrance","Dungeon",.168,.463,"Fixture",Source,NextStep:true),
            new MapPoi("objective",1433,"Fixture objective","Quest",.18,.463,"Fixture",Source,QuestId:42,NextStep:true),
            new MapPoi("return",1431,"Fixture keeper","Quest",.739389,.446821,"Fixture",Source,QuestId:42,QuestPhase:"TurnIn",NextStep:true)
        };
        return new JsonObject
        {
            ["text"] = "Reviewed.",
            ["nextSteps"] = $"1. Find a party for Fixture Dungeon and meet at **Fixture Dungeon entrance**.\n"
                + $"2. With a suitable party, complete [Fixture Quest]({Source}).\n"
                + $"3. Once all requirements are complete, return [Fixture Quest]({Source}) to Fixture keeper.",
            ["questAdvice"] = "Prepare for the group objective, then return after all its requirements are complete.",
            ["professionAdvice"] = "", ["gearAdvice"] = "", ["navigationAdvice"] = "",
            ["planQuestIds"] = new JsonArray(42),
            ["stepCompletion"] = JsonSerializer.SerializeToNode(new StepCompletionDefinition[]
            {
                new(1,[],true), new(2,[new(42,"Objective")],false), new(3,[new(42,"TurnIn")],false)
            }, Protocol.Json),
            ["replaceMapPins"] = true,
            ["sources"] = new JsonArray(new JsonObject { ["title"] = "Fixture guide", ["url"] = Source }),
            ["mapPins"] = new JsonArray(pins.Select(pin => (JsonNode)new JsonObject
            {
                ["name"] = pin.Name, ["mapId"] = pin.MapId, ["category"] = pin.Category,
                ["x"] = pin.X, ["y"] = pin.Y, ["sourceUrl"] = Source,
                ["questId"] = pin.QuestId ?? 0, ["questPhase"] = pin.QuestPhase, ["nextStep"] = true
            }).ToArray())
        }.ToJsonString();
    }
    private sealed class Store(CharacterState state) : ICharacterStore
    {
        internal CharacterState State = state;
        public Task<CharacterState?> LoadAsync(string id, CancellationToken token) => Task.FromResult<CharacterState?>(State);
        public Task SaveAsync(CharacterState next, CancellationToken token) { State = next; return Task.CompletedTask; }
    }
    private sealed class Clock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.FromUnixTimeSeconds(1000);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AssessmentRetainsDestinationAndWholeJourneyRulesWithTheConfiguredCapacity(bool pathfinding)
    {
        var state = State() with { NavigationOptions = new(Enabled: pathfinding) };
        var rpc = new ChatGptAdvisorTests.FakeRpc { Response = Answer(), WebSearch = true };
        await new ChatGptAdvisor(rpc,"fixture","fixture").RecommendAsync(state,ContextTests.Update(),default);
        if (EngineFixture.Official)
        {
            var instructions = rpc.Calls.Single(call => call.Method == "thread/start").Parameters["baseInstructions"]!.GetValue<string>();
            Assert.Contains("Ground EVERY selected physical stage", instructions);
            Assert.Contains("category Dungeon, geometry Point pin with nextStep true", instructions);
            Assert.Contains("subsequent conditional", instructions);
            Assert.Contains("Check ALL remaining quest requirements", instructions);
            Assert.Contains("maximumNextSteps is 7", instructions);
            Assert.Contains("Do not retain a truncated plan", instructions);
            Assert.DoesNotContain("Plan travel in navigationAdvice", instructions);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SavedGoalAndPlaystyleGuideLookaheadOnSnapshotAndQuestOnlyDelta(bool pathfinding)
    {
        const string goal = "Experience the complete chosen story, including its later chapters.";
        const string pace = "Relaxed progress with meaningful stories and group play when prepared.";
        var state = State() with { NavigationOptions = new(Enabled: pathfinding),
            Preferences = new() { Playstyle = new(PaceAndStory: pace) } };
        state = PlayerMemory.Apply(state, state, new([new("remember", "goal", "story", goal, goal, "", [])]),
            goal, "saved-story-goal", 950).State;
        state.Sections["character"] = new("available", 990, new()
            { ["level"] = 17, ["experience"] = 18600, ["requiredExperience"] = 20000 });
        var before = JsonSerializer.Serialize(state, Protocol.Json);
        var rpc = new ChatGptAdvisorTests.FakeRpc { Response = Answer(), WebSearch = true };
        var advisor = new ChatGptAdvisor(rpc, "fixture", "fixture");
        var response = await advisor.RecommendAsync(state, ContextTests.Update(), default);
        var delta = ContextTests.Update("delta", 1, 2, "quest-progress") with { Sections = new()
            { ["quests"] = state.Sections["quests"] with { ObservedAt = 1001 } } };
        var changed = ContextMerger.Apply(state with { ProviderResponseId = response.ProviderResponseId,
            RequestsSinceRefresh = 1 }, delta);
        await advisor.RecommendAsync(changed, delta, default);

        var start = Assert.Single(rpc.Calls, call => call.Method == "thread/start").Parameters;
        if (EngineFixture.Official)
        {
            var instructions = start["baseInstructions"]!.GetValue<string>();
            Assert.Contains("Complete journeyReview before selecting or retaining the itinerary", instructions);
            Assert.Contains("Reason back from the desired experience/outcome", instructions);
            Assert.Contains("which supported goal stages follow", instructions);
            Assert.Contains("The same timing applies to advance advice for level-earned talent points", instructions);
        }
        var turns = rpc.Calls.Where(call => call.Method == "turn/start").ToList();
        Assert.Equal(2, turns.Count);
        foreach (var turn in turns)
        {
            var input = JsonNode.Parse(turn.Parameters["input"]![0]!["text"]!.GetValue<string>())!;
            Assert.Equal(goal, Assert.Single(input["effectivePlayerMemory"]!["current"]!.AsArray())!["text"]!.GetValue<string>());
            Assert.Equal(pace, input["characterPreferences"]!["playstyle"]!["paceAndStory"]!.GetValue<string>());
            Assert.Equal(EngineFixture.AdviceJourney, input["journeyPlanningPolicy"]!.GetValue<string>());
            var character = input["preparationPlanning"]!["character"]!;
            Assert.Equal(990, character["observedAt"]!.GetValue<long>());
            Assert.Equal(18600, character["data"]!["experience"]!.GetValue<int>());
            Assert.Equal(20000, character["data"]!["requiredExperience"]!.GetValue<int>());
        }
        var deltaInput = JsonNode.Parse(turns[1].Parameters["input"]![0]!["text"]!.GetValue<string>())!;
        Assert.Null(deltaInput["sections"]!["character"]); // Unchanged timing evidence remains available without a new observation.
        Assert.Equal(before, JsonSerializer.Serialize(state, Protocol.Json));
        Assert.Empty(state.AutomaticAttempts); Assert.Empty(state.NextStepChecks);
    }

    [Theory]
    [InlineData("chat")]
    [InlineData("navigation")]
    public async Task ProgressionLookaheadDoesNotChangeManualChatOrNavigationInstructions(string mode)
    {
        var update = ContextTests.Update() with
        {
            Purpose = mode == "chat" ? RequestPurpose.Chat : RequestPurpose.Assessment,
            Question = mode == "navigation" ? NavigationRequests.Question : "Explain this story."
        };
        var rpc = new ChatGptAdvisorTests.FakeRpc();
        await new ChatGptAdvisor(rpc, "fixture", "fixture").RecommendAsync(State(), update, default);
        var instructions = Assert.Single(rpc.Calls, call => call.Method == "thread/start")
            .Parameters["baseInstructions"]!.GetValue<string>();
        Assert.DoesNotContain("Complete journeyReview before selecting or retaining the itinerary", instructions);
        Assert.DoesNotContain("which supported goal stages follow", instructions);
        Assert.DoesNotContain("For dungeonQuests", instructions);
        var turn = Assert.Single(rpc.Calls, call => call.Method == "turn/start").Parameters;
        Assert.Null(turn["outputSchema"]!["properties"]?["journeyReview"]);
        if (mode == "chat")
        {
            if (EngineFixture.Official)
            {
                Assert.Contains("This is manual context-aware Chat", instructions);
            }
            Assert.Null(turn["outputSchema"]!["properties"]?["itinerary"]);
        }
    }

    [Theory]
    [InlineData(true,true)]
    [InlineData(false,true)]
    [InlineData(true,false)]
    public async Task SourcedEntranceAndSeparateQuestPhasesSurviveAssessmentWithoutInventingProgress(bool search, bool cited)
    {
        var answer = JsonNode.Parse(Answer())!;
        if (!cited || !search) answer["sources"] = new JsonArray();
        var store = new Store(State());
        var rpc = new ChatGptAdvisorTests.FakeRpc { Response = answer.ToJsonString(), WebSearch = search };
        var engine = new ObservationEngine(store,new ChatGptAdvisor(rpc,"fixture","fixture"),new Clock());
        await engine.AskAsync(store.State.CharacterId,"Update advice",null,false,default);
        var state = store.State;
        var checks = NextStepChecklist.Current(state,1000);
        Assert.Equal(3,checks.Count); Assert.All(checks,check => Assert.Null(check.CompletedAt));
        Assert.True(checks[0].ManualOnly); Assert.False(checks[1].ManualOnly); Assert.False(checks[2].ManualOnly);
        Assert.Equal("Objective",Assert.Single(checks[1].Requirements).Phase);
        Assert.Equal("TurnIn",Assert.Single(checks[2].Requirements).Phase);
        var destinations = LocalNavigationPlanner.Destinations(state,1000);
        if (!search || !cited)
        {
            Assert.Empty(destinations); Assert.Empty(state.AdviceMapPins); Assert.Null(state.NavigationRefresh);
            return;
        }
        Assert.Collection(destinations,
            stop => { Assert.Equal(1,stop.AdviceStep); Assert.Equal("Fixture Dungeon entrance",stop.Name); },
            stop => { Assert.Equal(2,stop.AdviceStep); Assert.Equal(42,stop.QuestId); Assert.Equal("Objective",stop.Phase); },
            stop => { Assert.Equal(3,stop.AdviceStep); Assert.Equal(42,stop.QuestId); Assert.Equal("TurnIn",stop.Phase); });
        Assert.Equal(NavigationMapScope.CrossMap,NavigationScope.For(state,1000));
        Assert.NotNull(state.NavigationRefresh);
        Assert.False(LocalNavigationPlanner.NeedsFactResearch(state,1000));
        Assert.Equal(3,NavigationRequestContext.For(state,1000).Destinations.Count);
        var numbers = MainAdvice.StepNumbers(state);
        Assert.Equal(1,numbers[state.AdviceMapPins.Single(pin => pin.Category == "Dungeon").Id]);
        Assert.Equal(2,numbers[state.AdviceMapPins.Single(pin => pin.QuestId == 42 && pin.QuestPhase == "Objective").Id]);
        Assert.Equal(3,numbers[state.AdviceMapPins.Single(pin => pin.QuestPhase == "TurnIn").Id]);
        // Future return remains planned; its marker cannot claim the quest is ready to turn in.
        Assert.False(MapRelevance.Includes(state.AdviceMapPins.Single(pin => pin.QuestPhase == "TurnIn"),state));
        Assert.Single(rpc.Calls,call => call.Method == "turn/start");
        state.Sections["quests"] = new("available",1001,JsonNode.Parse("""
            {"active":[{"id":42,"title":"Fixture Quest","complete":true,"requiresGroup":true}]}
            """)!.AsObject());
        checks = NextStepChecklist.Current(state,1001);
        Assert.Null(checks[0].CompletedAt); Assert.NotNull(checks[1].CompletedAt); Assert.Null(checks[2].CompletedAt);
        Assert.DoesNotContain(LocalNavigationPlanner.Destinations(state,1001),stop => stop.AdviceStep == 2);
        Assert.Contains(LocalNavigationPlanner.Destinations(state,1001),stop => stop.AdviceStep == 3 && stop.Phase == "TurnIn");
    }

    [Fact]
    public void NamedStopsDistinguishMultipleRequirementsWithinOneQuestPhase()
    {
        var state = State() with
        {
            Plan = new([new(42,"Fixture Quest","Objective",1431,"workshop","Work on the quest","Fixture",[])],1000),
            Advice = new(NextSteps:$"1. Visit Fixture mine for [Fixture Quest]({Source}).\n"
                + $"2. Visit Fixture workshop for [Fixture Quest]({Source}).",
                StepCompletion:[new(1,[new(42,"Objective")],false),new(2,[new(42,"Objective")],false)]),
            AdviceMapPins =
            [
                new("mine",1433,"Fixture mine","Quest",.168,.463,"Fixture",Source,QuestId:42,NextStep:true),
                new("workshop",1431,"Fixture workshop","Quest",.739389,.446821,"Fixture",Source,QuestId:42,NextStep:true)
            ]
        };
        state=ResearchFixture.Ground(state);
        var destinations = LocalNavigationPlanner.Destinations(state,1000);
        Assert.Collection(destinations,
            stop => { Assert.Equal(1,stop.AdviceStep); Assert.Equal("Fixture mine",stop.Name); },
            stop => { Assert.Equal(2,stop.AdviceStep); Assert.Equal("Fixture workshop",stop.Name); });
        var numbers = MainAdvice.StepNumbers(state);
        Assert.Equal(1,numbers["mine"]); Assert.Equal(2,numbers["workshop"]);
        Assert.Equal(2,NavigationRequestContext.For(state,1000).Destinations.Count);
        Assert.Equal(NavigationMapScope.CrossMap,NavigationScope.For(state,1000));
    }

    [Fact]
    public void GroundedEntranceAloneProducesNativeGeometryWithoutProviderWork()
    {
        var state = State() with { Advice = new(NextSteps:"1. Find a party and meet at Fixture Dungeon entrance."),
            AdviceMapPins = [new("entrance",1433,"Fixture Dungeon entrance","Dungeon",.168,.463,"Fixture",Source,NextStep:true)] };
        state=ResearchFixture.Ground(state);
        var before = JsonSerializer.Serialize(state,Protocol.Json);
        var route = LocalNavigationPlanner.Build(state,new(1431,"Duskwood",new(.739389,.446821),null,1000,[],""),1000);
        Assert.True(route.Complete); Assert.NotEmpty(route.Paths); Assert.Equal(1,route.Route.CompletedStops);
        Assert.Equal(before,JsonSerializer.Serialize(state,Protocol.Json));
    }
}
