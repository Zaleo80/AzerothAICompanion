using System.Text.Json;
using System.Text.Json.Nodes;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class JourneyPlanningTests
{
    private static CharacterState State()
    {
        var state = ContextMerger.Apply(null, ContextTests.Update());
        state.Sections["quests"] = new("partial", 900, JsonNode.Parse("""
            {"active":[
              {"id":101,"title":"Quarry supplies","objectives":[{"type":"item","itemId":501,"text":"Work tools","numRequired":6,"numFulfilled":0}]},
              {"id":202,"title":"Camp provisions","objectives":[
                {"type":"item","itemId":503,"text":"Fixture Grain","numRequired":5,"numFulfilled":1},
                {"type":"item","itemId":504,"text":"Fixture Salt","numRequired":2},
                {"type":"item","itemId":502,"text":"Fixture Meat","numRequired":8,"numFulfilled":4}]},
              {"id":303,"title":"Distant story","requiresGroup":true}]}
            """)!.AsObject());
        state.Sections["bags"] = new("available", 950, JsonNode.Parse("""
            {"items":[{"itemId":502,"name":"Fixture Meat","count":4}]}
            """)!.AsObject());
        return state with
        {
            Preferences = new(MaximumNextSteps: 7),
            PlayerNotes = [new("pace", 900, "Relaxed efficient questing, meaningful story and few unnecessary return trips.")],
            Telemetry = new("available", 1000, new() { ["mapId"] = 1433, ["x"] = .123456789, ["y"] = .987654321 }),
            PreferredObjectiveOrder = [101],
            Advice = new(NextSteps: "1. Recover the work tools.")
        };
    }

    private static JsonObject Answer()
    {
        var itinerary = new ProgressionItinerary([
            new("work", 1, "Recover the work tools at the quarry.", [new(101, "Objective")], false, [], [], "", [
                new("Collect the remaining 4 Fixture Meat for Camp provisions on the approach.",
                    "If suitable creatures are encountered along the supported approach; leave unfinished gathering for later.")]),
            new("return", 2, "Return Quarry supplies once its requirements are complete.", [new(101, "TurnIn")], false,
                [], ["work"], "After all Quarry supplies requirements are complete.", [])]);
        var review = new JourneyReview("Relaxed efficient questing with useful story progress and fewer return trips.", [
            new(101, "Primary", "The useful quarry objective drives this journey and its conditional return.", [1, 2]),
            new(202, "Opportunity", "Applicable source areas overlap the approach; short collection fits the player's pace.", [1]),
            new(303, "Deferred", "The remote group stage needs preparation and a suitable party; it does not block this solo trip.", [])],
            "Return the primary delivery after its objectives; no supported useful follow-up is established in this fixture.",
            "The useful return is included; later stages need additional applicable evidence, not filler steps.");
        return new()
        {
            ["text"] = "Journey reviewed.", ["nextSteps"] = itinerary.Text,
            ["questAdvice"] = "The quarry trip advances the primary quest with useful provisions along the approach.",
            ["professionAdvice"] = "", ["gearAdvice"] = "", ["navigationAdvice"] = "", ["sources"] = new JsonArray(),
            ["replaceMapPins"] = false, ["planQuestIds"] = new JsonArray(101),
            ["opportunisticQuestIds"] = new JsonArray(202), ["abandonQuestIds"] = new JsonArray(),
            ["itinerary"] = JsonSerializer.SerializeToNode(itinerary.Actions, Protocol.Json),
            ["journeyReview"] = JsonSerializer.SerializeToNode(review, Protocol.Json)
        };
    }

    private static JsonNode Query(GameDataToolSession tools, string id)
        => JsonNode.Parse(tools.Invoke("game_data_query", new() { ["dataset"] = "observations", ["id"] = id })
            ["contentItems"]![0]!["text"]!.GetValue<string>())!["records"]![0]!;

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WholeQuestReviewAndExactLookupIdsReachSnapshotsAndDeltasWithoutNewRequests(bool pathfinding)
    {
        var state = State() with { NavigationOptions = new(Enabled: pathfinding) };
        var rpc = new ChatGptAdvisorTests.FakeRpc { Response = Answer().ToJsonString() };
        var advisor = new ChatGptAdvisor(rpc, "fixture", "fixture");
        var original = JsonSerializer.Serialize(state, Protocol.Json);
        var answer = await advisor.RecommendAsync(state, ContextTests.Update(), default);
        var delta = ContextTests.Update("delta", 1, 2, "changed-bags") with { Sections = new()
        {
            ["bags"] = new("available", 1001, JsonNode.Parse("""
                {"items":[{"itemId":502,"name":"Fixture Meat","count":5}]}
                """)!.AsObject())
        }};
        var changed = ContextMerger.Apply(state with { ProviderResponseId = answer.ProviderResponseId, RequestsSinceRefresh = 1 }, delta);
        await advisor.RecommendAsync(changed, delta, default);
        var turns = rpc.Calls.Where(call => call.Method == "turn/start").ToList();
        Assert.Equal(2, turns.Count); Assert.Single(rpc.Calls, call => call.Method == "thread/start");
        for (var i = 0; i < turns.Count; i++)
        {
            var input = JsonNode.Parse(turns[i].Parameters["input"]![0]!["text"]!.GetValue<string>())!;
            Assert.Equal(EngineFixture.AdviceJourney, input["journeyPlanningPolicy"]!.GetValue<string>());
            Assert.Equal("partial", input["questPlanning"]!["status"]!.GetValue<string>());
            Assert.Equal(900, input["questPlanning"]!["observedAt"]!.GetValue<long>());
            Assert.Equal(3, input["questPlanning"]!["quests"]!.AsArray().Count);
            var opportunity = input["questPlanning"]!["quests"]![1]!;
            Assert.Equal(202, opportunity["id"]!.GetValue<int>());
            var objectives = opportunity["objectives"]!.AsArray();
            Assert.Equal(3, objectives.Count);
            Assert.Equal("Fixture Meat", objectives[2]!["text"]!.GetValue<string>());
            Assert.Equal(8, objectives[2]!["numRequired"]!.GetValue<int>());
            Assert.Equal(4, objectives[2]!["numFulfilled"]!.GetValue<int>());
            Assert.Null(objectives[1]!["numFulfilled"]); // Missing progress is never invented as zero.
            var row = Query(rpc.ToolSessions[i], opportunity["observationId"]!.GetValue<string>());
            Assert.Equal(202, row["data"]!["value"]!["id"]!.GetValue<int>());
            Assert.Equal(4, row["data"]!["value"]!["objectives"]![2]!["numFulfilled"]!.GetValue<int>());
            Assert.Equal(900, row["provenance"]!["observedAt"]!.GetValue<long>());
            Assert.Equal(4 + i, Query(rpc.ToolSessions[i], "bags/items/0")["data"]!["value"]!["count"]!.GetValue<int>());
            Assert.Contains("Relaxed efficient", input["playerSuppliedNotes"]![0]!["text"]!.GetValue<string>());
            Assert.Contains(turns[i].Parameters["outputSchema"]!["required"]!.AsArray(), value => value!.ToString() == "journeyReview");
            var quests = turns[i].Parameters["outputSchema"]!["properties"]!["journeyReview"]!["properties"]!["quests"]!;
            Assert.Equal(new[] { "101", "202", "303" }, quests["required"]!.AsArray().Select(id => id!.ToString()).Order());
            Assert.Equal(3, quests["properties"]!.AsObject().Count);
            Assert.All(quests["properties"]!.AsObject(), pair => Assert.Equal("#/$defs/quests", pair.Value!["$ref"]!.ToString()));
            Assert.DoesNotContain("0.123456789", input.ToJsonString());
            Assert.DoesNotContain("0.987654321", input.ToJsonString());
        }
        var deltaInput = JsonNode.Parse(turns[1].Parameters["input"]![0]!["text"]!.GetValue<string>())!;
        Assert.Null(deltaInput["sections"]!["quests"]); // Current full objectives remain available on demand.
        Assert.Equal(original, JsonSerializer.Serialize(state, Protocol.Json));
        Assert.False(answer.WebResearchPerformed); Assert.Null(answer.MapPins);
        Assert.Equal(4, Query(rpc.ToolSessions[0], "bags/items/0")["data"]!["value"]!["count"]!.GetValue<int>());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ResearchedCleanupAndRetainedMilestonesReachSnapshotsAndDeltasWithoutChangingTheQuestLog(bool pathfinding)
    {
        var state = State() with { NavigationOptions = new(Enabled: pathfinding) };
        state.Sections["character"].Data!["level"] = 25;
        var active = state.Sections["quests"].Data!["active"]!.AsArray();
        active.Add(new JsonObject { ["id"] = 404, ["title"] = "Earlier class chapter", ["level"] = 8 });
        active.Add(JsonNode.Parse("""
            {"id":505,"title":"Old delivery","level":5,"objectives":[{"type":"item","text":"Tokens","numFulfilled":9,"numRequired":10}]}
            """));
        active.Add(new JsonObject { ["id"] = 707, ["title"] = "Faction errand", ["level"] = 5 });
        state.Sections["reputation"] = new("partial", 920, JsonNode.Parse("""
            {"observedFactions":[{"factionId":88,"name":"Fixture faction","standing":4,"reputation":120}]}
            """)!.AsObject());
        active.Add(new JsonObject { ["id"] = 606, ["title"] = "Unresolved chapter", ["level"] = 7 });
        var originalLog = active.ToJsonString();
        var response = Answer();
        response["questAdvice"] = "Keep Distant story for its dungeon follow-up; prepare a suitable party. "
            + "Keep Earlier class chapter for the next class-lore milestone after this trip. "
            + "Abandon Old delivery: its level value is gone and the researched chain has no further lore, dungeon or useful reward. "
            + "Keep Faction errand for the standing required to unlock the next chapter. "
            + "Retain Unresolved chapter until its follow-up can be established.";
        response["abandonQuestIds"] = new JsonArray(505);
        response["sources"] = new JsonArray(new JsonObject { ["title"] = "Synthetic chain reference", ["url"] = "https://example.com/fixture-chains" });
        var reviews = response["journeyReview"]!["quests"]!.AsArray();
        reviews[2]!["reason"] = "Outgrown immediate XP work, but the researched dungeon follow-up remains useful; prepare a party after this trip.";
        foreach (var review in new QuestJourneyReview[] {
            new(404, "Deferred", "Outgrown XP work retains class-lore value; take its next chapter after the selected trip.", []),
            new(505, "Abandon", "No current-level value or researched remaining lore, dungeon, reward or other goal benefit; removal is manual.", []),
            new(707, "Deferred", "Required faction standing is still unmet. Revisit before the next chapter.", []),
            new(606, "Deferred", "Low-level work with unresolved follow-ups; missing evidence does not establish a dead end.", []) })
            reviews.Add(JsonSerializer.SerializeToNode(review, Protocol.Json));
        var rpc = new ChatGptAdvisorTests.FakeRpc { WebSearch = true, Response = response.ToJsonString() };
        var advisor = new ChatGptAdvisor(rpc, "fixture", "fixture");
        var answer = await advisor.RecommendAsync(state, ContextTests.Update(), default);
        var selected = ObjectivePlanner.ApplySelection(state, answer);
        Assert.Equal(new[] { 505 }, selected.SuggestedAbandonQuestIds);
        Assert.Equal(originalLog, selected.Sections["quests"].Data!["active"]!.ToJsonString());
        Assert.Empty(selected.History); Assert.Null(selected.Sections.GetValueOrDefault("completedQuests"));
        Assert.Equal("Deferred", answer.Advice!.JourneyReview!.Quests.Single(quest => quest.QuestId == 404).Role);
        Assert.Equal("Deferred", answer.Advice.JourneyReview.Quests.Single(quest => quest.QuestId == 606).Role);
        Assert.Equal(response["questAdvice"]!.GetValue<string>(), answer.Advice.Quests);
        var delta = ContextTests.Update("delta", 1, 2, "retention-review") with { Sections = new() };
        selected = ContextMerger.Apply(selected with { Advice = answer.Advice, ProviderResponseId = answer.ProviderResponseId,
            RequestsSinceRefresh = 1 }, delta);
        await advisor.RecommendAsync(selected, delta, default);
        var turns = rpc.Calls.Where(call => call.Method == "turn/start").ToList();
        Assert.Equal(2, turns.Count); Assert.Single(rpc.Calls, call => call.Method == "thread/start");
        foreach (var turn in turns)
        {
            var input = JsonNode.Parse(turn.Parameters["input"]![0]!["text"]!.GetValue<string>())!;
            Assert.Equal(EngineFixture.AdviceJourney, input["journeyPlanningPolicy"]!.GetValue<string>());
            Assert.Equal(7, input["questPlanning"]!["quests"]!.AsArray().Count);
            if (EngineFixture.Official)
            {
                var policy = input["journeyPlanningPolicy"]!.GetValue<string>();
                Assert.Contains("required reputation", policy);
                Assert.Contains("without assuming the next level, reward or chapter", policy);
                Assert.Contains("to completedQuests and active quests", policy);
                Assert.Contains("cross-check another applicable source", policy);
            }
        }
        var instructions = rpc.Calls.Single(call => call.Method == "thread/start").Parameters["baseInstructions"]!.GetValue<string>();
        Assert.Equal("Deferred", answer.Advice.JourneyReview.Quests.Single(q => q.QuestId == 707).Role);
        foreach (var tools in rpc.ToolSessions)
        {
            var lookup=tools.Invoke("game_data_query",new(){["dataset"]="observations",["text"]="reputation/observedFactions"});
            Assert.Contains("Fixture faction",lookup.ToJsonString());
        }
        if (EngineFixture.Official)
        {
            Assert.Contains("Never route to it just because it is close or almost done", instructions);
            Assert.Contains("For every quest, the reason must address whether it still serves the current level", instructions);
            Assert.Contains("Unknown follow-ups are not absent follow-ups", instructions);
            Assert.Contains("Do not indefinitely defer obsolete XP-only work", instructions);
        }
    }

    [Theory]
    [InlineData("omitted")]
    [InlineData("invented")]
    [InlineData("role")]
    [InlineData("hidden-opportunity")]
    [InlineData("action-reference")]
    public async Task IncompleteOrContradictoryJourneyReviewsDoNotAcknowledgePendingGameplay(string problem)
    {
        var response = Answer(); var quests = response["journeyReview"]!["quests"]!.AsArray();
        if (problem == "omitted") quests.RemoveAt(2);
        if (problem == "invented") quests[2]!["questId"] = 999;
        if (problem == "role") response["opportunisticQuestIds"] = new JsonArray();
        if (problem == "hidden-opportunity") response["itinerary"]![0]!["opportunities"] = new JsonArray();
        if (problem == "action-reference") quests[1]!["adviceSteps"] = new JsonArray(7);
        var pending = new HistoricalEvent("session-1", new(1, "quest_accepted", "fixture", 1000));
        var state = State() with { PendingEvents = [pending], FirstPendingAt = 1000, LastPendingAt = 1000 };
        var store = new Store(state);
        var rpc = new ChatGptAdvisorTests.FakeRpc { Response = response.ToJsonString() };
        var engine = new ObservationEngine(store, new ChatGptAdvisor(rpc, "fixture", "fixture"), new Clock());
        await Assert.ThrowsAsync<RecommendationRejectedException>(() => engine.AskAsync(state.CharacterId, "Update advice", null, false, default));
        Assert.Equal(state.Advice, store.State.Advice);
        Assert.Single(store.State.PendingEvents); Assert.Null(store.State.UncertainBatchId);
        Assert.Empty(store.State.Receipts);
        var turns = rpc.Calls.Where(call => call.Method == "turn/start").ToArray();
        Assert.Equal(problem == "hidden-opportunity" ? 2 : 1, turns.Length);
        if (problem == "hidden-opportunity")
        {
            var repairInput = JsonNode.Parse(turns[1].Parameters["input"]![0]!["text"]!.GetValue<string>())!;
            Assert.Contains(repairInput["revisionRequest"]!["gaps"]!.AsArray(),
                gap => gap!.ToString().Contains("no accounted quest work", StringComparison.Ordinal));
        }
    }

    [Fact]
    public async Task ReviewAndOpportunitiesSurvivePersistenceWithoutBecomingCompletionOrSourceEvidence()
    {
        var directory = Path.Combine(Path.GetTempPath(), "AzerothAICompanion-journey-review-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new SqliteCharacterStore(directory);
            var state = ResearchFixture.Ground(State() with { AdviceMapPins = [
                new("work", 1433, "Quarry", "Quest", .4, .5, "Fixture", QuestId: 101, NextStep: true),
                new("return", 1433, "Contact", "Quest", .5, .6, "Fixture", QuestId: 101, QuestPhase: "TurnIn", NextStep: true)
            ] });
            await store.SaveAsync(state, default);
            var answer = Answer();
            foreach (var action in answer["itinerary"]!.AsArray())
                action!["destinationKeys"] = new JsonArray(action["id"]!.GetValue<string>());
            var rpc = new ChatGptAdvisorTests.FakeRpc { Response = answer.ToJsonString() };
            var clock = new Clock();
            var engine = new ObservationEngine(store, new ChatGptAdvisor(rpc, "fixture", "fixture", clock: clock), clock);
            await engine.AskAsync(state.CharacterId, "Update advice", null, false, default);
            var saved = (await new SqliteCharacterStore(directory).LoadAsync(state.CharacterId, default))!;
            Assert.Equal(3, saved.Advice.JourneyReview!.Quests.Count);
            Assert.Equal(new[] { 101 }, saved.PreferredObjectiveOrder); Assert.Equal(new[] { 202 }, saved.OpportunisticQuestIds);
            var first = saved.Advice.Itinerary!.Actions[0];
            Assert.Equal(0, Assert.Single(first.Opportunities).RequiredSkillId);
            Assert.Equal(101, Assert.Single(first.Requirements).QuestId);
            Assert.Equal(new[] { "Objective", "TurnIn" }, NextStepChecklist.Current(saved, 1000)
                .Select(check => Assert.Single(check.Requirements).Phase));
            Assert.All(NextStepChecklist.Current(saved, 1000), check => Assert.Null(check.CompletedAt));
            Assert.Empty(saved.History);
            Assert.Equal(state.AdviceMapPins, saved.AdviceMapPins);
            Assert.Equal(state.Research.Select(p => p.Location.Id), saved.Research.Select(p => p.Location.Id));
            Assert.Equal(state.Sections["quests"].Data!.ToJsonString(), saved.Sections["quests"].Data!.ToJsonString());
            Assert.Equal(saved.Advice.JourneyReview, saved.Advice.Merge(new(Navigation: "Local navigation.")).JourneyReview);
            Assert.Null(saved.Advice.Merge(new(NextSteps: "1. A different journey.")).JourneyReview);
            Assert.Null(ChatFormat.Schema()["properties"]?["journeyReview"]);
            Assert.Null(NavigationRequests.Schema()["properties"]?["journeyReview"]);
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, true); }
    }

    [Theory]
    [InlineData(false, false, "", true)]
    [InlineData(false, false, "After the quest log marks it ready.", false)]
    [InlineData(true, false, "", false)]
    [InlineData(false, true, "", false)]
    public void FullObjectiveCountersCannotAuthorizeAnImmediateTurnIn(bool complete, bool ready, string condition,
        bool conflicted)
    {
        var state = State();
        var quest = state.Sections["quests"].Data!["active"]![0]!;
        quest["complete"] = complete;
        quest["readyToTurnIn"] = ready;
        quest["objectives"]![0]!["numFulfilled"] = 6;
        var action = new ItineraryAction("quarry-return", 1, "Return Quarry supplies.", [new(101, "TurnIn")],
            true, [], [], condition, []);
        Assert.Equal(conflicted, QuestActions.TurnInConflict(state, new([action])) is not null);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void FullUnconfirmedObjectiveCountersRequireAConditionForKnownResources(bool retail)
    {
        var state = State();
        state.Sections["client"] = RetailTests.State(retail).Sections["client"];
        var quest = state.Sections["quests"].Data!["active"]![0]!;
        quest["complete"] = false;
        quest["readyToTurnIn"] = false;
        var counter = quest["objectives"]![0]!;
        counter["finished"] = false;
        counter["numFulfilled"] = 6;
        var action = new ItineraryAction("work", 1, "Use a supply to satisfy the objective.", [new(101, "Objective")],
            true, [], [], "", [], false);
        var spend = new StrategicOpportunity("use-supply", "Quests", "Use a supply.", [], [], [], [], [],
            "Advance the quest objective.", null, null, 1, 0, [], [], new() { [501] = 1 },
            new("Model", "fixture", SqliteKnowledgeStore.ClientKey(state)!, 1000, 0, new('A', 64)))
            { AdviceStep = 1 };
        string? Check(ItineraryAction step, StrategicOpportunity opportunity) =>
            QuestActions.EvidenceConflict(state, new("Advice", [], "fixture", Advice: new(Itinerary: new([step])))
            {
                StrategyResponse = new([opportunity], [], [], [], [], [])
            });
        Assert.Contains("objective counters are full", Check(action, spend));
        Assert.Null(Check(action with { Condition = "Only if the objective still requires this item." }, spend));
        Assert.Null(Check(action, spend with { RequiredItems = [] }));
        Assert.NotNull(Check(action, spend with { RequiredItems = [], CostCopper = 1 }));
        Assert.Null(Check(action with { Requirements = [new(202, "Objective")] }, spend));

        var projected = JsonSerializer.SerializeToNode(QuestDifficulty.PlanningContext(state), Protocol.Json);
        Assert.True(projected!["quests"]![0]!["fullCountersUnconfirmed"]!.GetValue<bool>());
        Assert.False(projected["quests"]![0]!["readyToTurnIn"]!.GetValue<bool>());
        counter["numFulfilled"] = 5;
        Assert.Null(Check(action, spend));
        counter["numFulfilled"] = 6;
        quest["readyToTurnIn"] = true;
        Assert.False(QuestActions.FullCountersUnconfirmed(quest));
    }

    [Theory]
    [InlineData(202, "Objective", 1, false, true)]
    [InlineData(202, "Objective", 1, true, true)]
    [InlineData(303, "Objective", 1, false, false)]
    [InlineData(202, "TurnIn", 1, false, false)]
    [InlineData(202, "Objective", 2, false, false)]
    public void SharedQuestCanBindToAnAccountedActivityForTheSameStepAndPhase(int questId, string phase, int step,
        bool bundleInMain, bool valid)
    {
        var response = Answer();
        var action = response["itinerary"]![0]!;
        action["opportunities"] = new JsonArray();
        action["requirements"]!.AsArray().Add(new JsonObject { ["questId"] = 202, ["phase"] = "Objective" });
        var advice = AdviceFormat.Parse(response).Sections;
        var main = new StrategicOpportunity("main", "Quests", "Recover the tools.", [], [], [], [], [],
            "Tools recovered", 60, 0, 1, 1, [], [new(101, "Objective")], [], new("Model", "fixture", "", 1000, 0, new('A', 64)))
            { AdviceStep = 1 };
        var support = main with { Id = "support", AdviceStep = step, SuccessCriteria = [new(questId, phase)] };
        var answer = new Recommendation("Reviewed", [], "fixture", Advice: advice,
            PlannedQuestIds: [101], OpportunisticQuestIds: [202], AbandonQuestIds: [])
            { StrategyResponse = new(bundleInMain
                ? [main with { SuccessCriteria = [..main.SuccessCriteria, ..support.SuccessCriteria] }]
                : [main, support], [], [], [], [], []) };
        if (valid) JourneyPlanning.Validate(State(), answer);
        else Assert.Throws<ProtocolException>(() => JourneyPlanning.Validate(State(), answer));
    }

    [Fact]
    public void OneUsefulActionRemainsAllowedAndLegacyAdviceNeedsNoFabricatedReview()
    {
        var answer = Answer(); answer["itinerary"]!.AsArray().RemoveAt(1);
        answer["nextSteps"] = "1. Recover the work tools at the quarry.";
        answer["journeyReview"]!["quests"]![0]!["adviceSteps"] = new JsonArray(1);
        answer["journeyReview"]!["lookAhead"] = "The return contact and any useful follow-up need applicable evidence in this fixture.";
        answer["journeyReview"]!["stopReason"] = "The objective is supported; no useful later destination is established yet.";
        var parsed = AdviceFormat.Parse(answer).Sections;
        JourneyPlanning.Validate(State(), new("Reviewed", [], "fake", Advice: parsed,
            PlannedQuestIds: [101], OpportunisticQuestIds: [202], AbandonQuestIds: []));
        Assert.Single(parsed.Itinerary!.Actions);
        answer.Remove("journeyReview"); Assert.Null(AdviceFormat.Parse(answer).Sections.JourneyReview);
    }

    [Theory]
    [InlineData("Included",2,true)]
    [InlineData("Included",3,false)]
    [InlineData("Deferred",2,false)]
    [InlineData("Unresolved",0,true)]
    [InlineData("invented",0,false)]
    public void HorizonBindsSupportedConditionalStagesWithoutARequiredStepCount(string disposition,int step,bool valid)
    {
        var response=Answer();
        response["journeyReview"]!["horizon"]=JsonSerializer.SerializeToNode(new[]{new JourneyHorizonStage(
            "Return the supplies and consider the next chapter",disposition,step==0?[]:[step],
            "After the supplies are recovered and the next offer is available.","The next stage is reviewed independently of acceptance.",[])},Protocol.Json);
        if(!valid){Assert.Throws<ProtocolException>(()=>AdviceFormat.Parse(response));return;}
        var advice=AdviceFormat.Parse(response).Sections;
        JourneyPlanning.Validate(State(),new("Reviewed",[],"fixture",Advice:advice,
            PlannedQuestIds:[101],OpportunisticQuestIds:[202],AbandonQuestIds:[]));
        Assert.Equal(disposition,Assert.Single(advice.JourneyReview!.Horizon).Disposition);
        var roundTrip=JsonSerializer.Deserialize<AdviceSections>(JsonSerializer.Serialize(advice,Protocol.Json),Protocol.Json)!;
        Assert.Equal(disposition,Assert.Single(roundTrip.JourneyReview!.Horizon).Disposition);
    }

    [Fact]
    public void HorizonRequiresCitedEvidenceAndSharesItsExactDispositionContract()
    {
        var schema=JourneyPlanning.Schema();
        Assert.Contains(schema["required"]!.AsArray(),value=>value!.ToString()=="horizon");
        Assert.Equal(JourneyPlanning.HorizonDispositions,schema["properties"]!["horizon"]!["items"]!["properties"]!["disposition"]!["enum"]!
            .AsArray().Select(value=>value!.GetValue<string>()));
        var advice=AdviceFormat.Parse(Answer()).Sections;
        advice=advice with{JourneyReview=advice.JourneyReview! with{Horizon=[new("Conditional return","Included",[2],
            "After recovering the tools","The source establishes the return stage.",["https://example.com/return"])]}};
        var answer=new Recommendation("Reviewed",[],"fixture",Advice:advice,PlannedQuestIds:[101],OpportunisticQuestIds:[202],AbandonQuestIds:[]);
        Assert.Throws<ProtocolException>(()=>JourneyPlanning.Validate(State(),answer));
        JourneyPlanning.Validate(State(),answer with{Sources=[new("Fixture return","https://example.com/return")]});
    }

    private sealed class Clock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.FromUnixTimeSeconds(1000);
    }
    private sealed class Store(CharacterState state) : ICharacterStore
    {
        public CharacterState State = state;
        public Task<CharacterState?> LoadAsync(string id, CancellationToken token) => Task.FromResult<CharacterState?>(State);
        public Task SaveAsync(CharacterState next, CancellationToken token) { State = next; return Task.CompletedTask; }
    }
}
