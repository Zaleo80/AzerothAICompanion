using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using AzerothAICompanion.Bridge;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class ChatGptAdvisorTests
{
    [Fact]
    public async Task OnlyAdvertisedEffortOverridesTheTaskPlan()
    {
        var rpc = new FakeRpc();
        var models = await SubscriptionModels.ReadAsync(rpc, default, signedIn: true);
        var model = models.Resolve("auto");
        Assert.Null(models.EffortOverride(model, "auto"));
        Assert.Null(models.EffortOverride(model, "high"));
        var effort = models.EffortOverride(model, "low");
        Assert.Equal("low", effort);
        var update = ContextTests.Update() with { Purpose = RequestPurpose.Chat, Question = "Where am I?" };
        await new ChatGptAdvisor(rpc, model, "fixture", effortOverride: effort)
            .RecommendAsync(ContextMerger.Apply(null, update), update, default);
        Assert.Equal("low", Assert.Single(rpc.Calls, c => c.Method == "turn/start").Parameters["effort"]!.ToString());
    }

    [Fact]
    public void RetentionNeedsCurrentItemEvidenceAndLeavesAcquisitionAndHistoryIntact()
    {
        var state = new CharacterState { Advice = new(Professions: "Keep the carried [Iron Ore] for smithing.\nGather [Iron Ore] on the way.") };
        var rows = new JsonArray(new JsonObject { ["itemId"] = 3575, ["name"] = "Iron Bar", ["stackCount"] = 13 });
        state.Sections["inventory"] = new("available", 900, new() { ["contents"] = rows });
        state.Sections["bank"] = new("stale", 500, new() { ["contents"] = new JsonArray(
            new JsonObject { ["itemId"] = 2772, ["name"] = "Iron Ore", ["stackCount"] = 2 }) });
        Assert.Equal("Gather [Iron Ore] on the way.", BriefingPresentation.From(state.Advice, state).Advice.Professions);
        rows.Add(new JsonObject { ["itemId"] = 2772, ["name"] = "Iron Ore", ["stackCount"] = 1, ["bag"] = 5 });
        Assert.StartsWith("Keep the carried", BriefingPresentation.From(state.Advice, state).Advice.Professions);
    }

    [Theory]
    [InlineData(RequestPurpose.Chat)]
    [InlineData(RequestPurpose.Assessment)]
    public async Task RequestsReceiveCarriedItemIdentitiesEvenWhenOnlyEquipmentDetailsArePartial(RequestPurpose purpose)
    {
        var update = ContextTests.Update() with { Purpose = purpose, Question = "What do I do next?" };
        var rows = new JsonArray();
        for (var slot = 1; slot <= 2; slot++)
            rows.Add(new JsonObject { ["itemId"] = 123, ["name"] = "Example component", ["bag"] = 0,
                ["slot"] = slot, ["stackCount"] = slot, ["link"] = new string('x', 900) });
        update.Sections["inventory"] = new("partial", 900, new() { ["contents"] = rows, ["occupiedSlots"] = 2,
            ["totalSlots"] = 8, ["freeSlots"] = 6, ["regularTotalSlots"] = 3, ["regularFreeSlots"] = 1 });
        var state = ContextMerger.Apply(null, update) with { Activity = new("Explore", update.CharacterId, 900),
            Advice = new(Professions: "Keep [Missing component] for later.\nKeep [Example component] for later.") };
        var rpc = new FakeRpc();
        await new ChatGptAdvisor(rpc, "fixture", "fixture").RecommendAsync(state, update, default);
        var turn = Assert.Single(rpc.Calls, c => c.Method == "turn/start");
        var bags = JsonNode.Parse(turn.Parameters["input"]![0]!["text"]!.GetValue<string>())!["carriedBags"]!;
        var space = purpose == RequestPurpose.Chat ? bags.Parent!["inventorySpace"] : bags.Parent!["preparationPlanning"]!["inventory"];
        Assert.True(space!["belowThreeFree"]!.GetValue<bool>());
        Assert.Equal("Explore", bags.Parent!["sessionActivity"]!.GetValue<string>());
        Assert.Equal("Keep [Example component] for later.", bags.Parent!["currentAdvice"]!["professions"]!.GetValue<string>());
        Assert.Contains("Missing component", state.Advice.Professions);
        Assert.True(bags["completeIdentities"]!.GetValue<bool>());
        Assert.Equal(900, bags["observedAt"]!.GetValue<long>());
        var item = Assert.Single(bags["items"]!.AsArray())!;
        Assert.Equal("Example component", item["name"]!.GetValue<string>());
        Assert.Equal(3, item["count"]!.GetValue<int>());
        Assert.Null(item["link"]);
        if (EngineFixture.Official)
        {
            Assert.Contains("carriedBags", rpc.Calls.Single(c => c.Method == "thread/start").Parameters["baseInstructions"]!.ToString());
        }
    }

    [Fact]
    public void MissingUnknownOrDuplicateBagSlotsCannotProveAbsence()
    {
        var state = ContextMerger.Apply(null, ContextTests.Update());
        var rows = new JsonArray(new JsonObject { ["bag"] = 0, ["slot"] = 1, ["itemId"] = 5, ["name"] = "Token" });
        state.Sections["inventory"] = new("partial", 900, new() { ["contents"] = rows, ["occupiedSlots"] = 2 });
        bool Complete() => JsonSerializer.SerializeToNode(CompactAdviceContext.ChatBags(state), Protocol.Json)!
            ["completeIdentities"]!.GetValue<bool>();
        Assert.False(Complete());
        rows.Add(rows[0]!.DeepClone());
        Assert.False(Complete());
        rows[1]!["slot"] = 2;
        rows[1]!["itemId"] = 6;
        rows[1]!["name"] = null;
        Assert.False(Complete());
        state.Sections.Remove("inventory");
        Assert.Null(CompactAdviceContext.ChatBags(state));
    }

    [Theory]
    [InlineData("chat")]
    [InlineData("assessment")]
    [InlineData("navigation")]
    public async Task MissingFactResearchPolicyAndLiveSearchSurviveEveryRequestModeWithoutCreatingAnotherTurn(string mode)
    {
        var update = ContextTests.Update() with
        {
            Purpose = mode == "chat" ? RequestPurpose.Chat : RequestPurpose.Assessment,
            Question = mode == "navigation" ? NavigationRequests.Question : "Find the source of a missing reference fact."
        };
        var state = ContextMerger.Apply(null, update) with { Advice = new(NextSteps: "1. Visit the selected destination.") };
        var rpc = new FakeRpc { WebSearch = true };
        var traffic = new List<LlmCommunication>();
        var answer = await new ChatGptAdvisor(rpc, "fixture", "fixture", reportCommunication: traffic.Add)
            .RecommendAsync(state, update, default);
        var started = Assert.Single(rpc.Calls, call => call.Method == "thread/start").Parameters;
        Assert.Equal("live", started["config"]!["web_search"]!.GetValue<string>());
        Assert.Equal(mode == "assessment", started["dynamicTools"]!.AsArray()
            .Any(tool => tool!["name"]!.ToString() == AdviceTravelLookup.Name));
        if (EngineFixture.Official)
        {
            Assert.Contains("Within this request's authorized scope", started["baseInstructions"]!.GetValue<string>());
        }
        Assert.Equal("", started["developerInstructions"]!.GetValue<string>());
        var turn = Assert.Single(rpc.Calls, call => call.Method == "turn/start");
        var payload = JsonNode.Parse(turn.Parameters["input"]![0]!["text"]!.GetValue<string>())!;
        Assert.Equal("Forever/1.60.1/71139",payload["gameContext"]!["observedClientKey"]!.ToString());
        Assert.True(answer.WebResearchPerformed);
        Assert.Contains(traffic, entry => entry.Stage == "Search");
        Assert.Single(answer.Sources);
        Assert.Empty(state.History); Assert.Empty(state.AutomaticAttempts);
    }

    [Fact]
    public async Task MonitoringCapturesActualInferenceInstructionsInputSearchAndResponseWithRequestIdentity()
    {
        var rpc = new FakeRpc { WebSearch = true };
        var traffic = new List<LlmCommunication>();
        var update = ContextTests.Update(); var state = ContextMerger.Apply(null, update);
        await new ChatGptAdvisor(rpc, "fixture-model", "fixture", reportCommunication: traffic.Add).RecommendAsync(state, update, default);
        var outcome=JsonNode.Parse(Assert.Single(traffic,e=>e.Stage=="Request outcome").Detail)!;
        Assert.True(outcome["inputBytes"]!.GetValue<int>()>0);
        Assert.True(outcome["durationMs"]!.GetValue<long>()>=0);
        Assert.True(outcome["research"]!.GetValue<bool>());
        Assert.All(traffic, entry => { Assert.Equal(update.BatchId, entry.RequestId); Assert.Equal("fixture-model", entry.Model); });
        foreach (var pair in new[] { ("Instructions", "thread/start"), ("Request", "turn/start") })
        {
            var entry = Assert.Single(traffic, entry => entry.Stage == pair.Item1);
            Assert.True(JsonNode.DeepEquals(rpc.Calls.Single(call => call.Method == pair.Item2).Parameters, JsonNode.Parse(entry.Detail)!["parameters"]));
        }
        Assert.Contains(traffic, entry => entry.Stage == "Search");
        Assert.Contains(traffic, entry => entry.Stage == "Response" && entry.Detail.Contains("Verified test advice"));
        Assert.DoesNotContain(traffic, entry => entry.Detail.Contains("account/read") || entry.Detail.Contains("authUrl"));
        var instructions = rpc.Calls.Single(call => call.Method == "thread/start").Parameters["baseInstructions"]!.GetValue<string>();
        if (EngineFixture.Official)
        {
            Assert.Contains("Use the supplied character observations and location", instructions);
        }
        Assert.Contains("Bypassing Blizzard's EULA, cheating, botting and exploiting bugs are prohibited", instructions);
        Assert.DoesNotContain("Explicitly prohibit bypassing", instructions);
    }

    [Fact]
    public async Task SnapshotAndLevelDeltaPreserveMilestoneStoryGoalsHistoryAndEachStagesReadiness()
    {
        const string milestone="Prepare the chosen group milestone through its earlier story chapters.";
        var rpc=new FakeRpc{Response="""
            {"text":"Preparation reviewed","nextSteps":"1. Follow [Early Chapter].","questAdvice":"The early chapter prepares the chosen milestone.","professionAdvice":"","gearAdvice":"","planQuestIds":[1,2],"opportunisticQuestIds":[],"sources":[]}
            """};
        var update=ContextTests.Update();
        update.Sections["character"].Data!["level"]=18;
        update.Sections["quests"]=new("available",1000,JsonNode.Parse("""
            {"active":[{"id":1,"title":"Early Chapter","level":5,"requiresGroup":false},
                {"id":2,"title":"Follow-up Chapter","level":8,"requiresGroup":false},
                {"id":3,"title":"Group Finale","level":22,"requiresGroup":true}]}
            """)!.AsObject());
        update.Sections["completedQuests"]=new("available",1000,new(){["ids"]=new JsonArray(99)});
        var state=ContextMerger.Apply(null,update) with {Advice=new(Quests:milestone),
            PlayerNotes=[new("story",1000,"I value the lore and want to prepare this future group activity.")],
            Preferences=new(SoloRole:"Damage",GroupRole:"Healer",GroupMode:"Observed")};
        var advisor=new ChatGptAdvisor(rpc,"fixture","fixture");
        var answer=await advisor.RecommendAsync(state,update,default);
        Assert.Equal(new[]{1,2},answer.PlannedQuestIds);
        var delta=ContextTests.Update("delta",1,2,"milestone-level") with {Sections=new()
            {["character"]=new("available",1001,new(){["level"]=19})}};
        state=ContextMerger.Apply(state with {ProviderResponseId=answer.ProviderResponseId,RequestsSinceRefresh=1},delta);
        await advisor.RecommendAsync(state,delta,default);
        var turns=rpc.Calls.Where(call=>call.Method=="turn/start").ToList();
        Assert.Equal(2,turns.Count);
        foreach(var turn in turns)
        {
            var input=JsonNode.Parse(turn.Parameters["input"]![0]!["text"]!.GetValue<string>())!;
            Assert.Equal(milestone,input["currentAdvice"]!["quests"]!.GetValue<string>());
            Assert.IsType<JsonArray>(input["questAreas"]!["groups"]);
            Assert.Contains("lore",input["playerSuppliedNotes"]![0]!["text"]!.GetValue<string>());
            var stages=input["questPlanning"]!["quests"]!.AsArray();
            Assert.Equal(new[]{1,2,3},stages.Select(stage=>stage!["id"]!.GetValue<int>()));
            Assert.All(stages.Take(2),stage=>
            {
                Assert.Equal("Easy",stage!["difficulty"]!.GetValue<string>());
                Assert.False(stage["requiresGroup"]!.GetValue<bool>());
            });
            Assert.True(stages[2]!["requiresGroup"]!.GetValue<bool>());
            Assert.Equal("TooHardSolo",stages[2]!["difficulty"]!.GetValue<string>());
            Assert.Equal("Healer",input["characterPreferences"]!["groupRole"]!.GetValue<string>());
        }
        var full=JsonNode.Parse(turns[0].Parameters["input"]![0]!["text"]!.GetValue<string>())!;
        Assert.Equal(99,full["sections"]!["completedQuests"]!["data"]!["ids"]![0]!.GetValue<int>());
        Assert.Single(rpc.Calls,call=>call.Method=="thread/start");
    }

    [Fact]
    public async Task SubscriptionSnapshotsAndDeltasRetainOpportunisticRolesAndParseUpdatedSelections()
    {
        var rpc=new FakeRpc{WebSearch=true,Response="""
            {"text":"Reviewed","nextSteps":"1. Pursue the primary objective.","questAdvice":"Consider abandoning the reviewed old quest.","professionAdvice":"","gearAdvice":"","planQuestIds":[1],"opportunisticQuestIds":[2],"abandonQuestIds":[3],"sources":[{"title":"Quest reference","url":"https://example.com/quest-chain"}]}
            """};
        var update=ContextTests.Update();
        var state=ContextMerger.Apply(null,update) with {OpportunisticQuestIds=[2],SuggestedAbandonQuestIds=[3]};
        var advisor=new ChatGptAdvisor(rpc,"fixture","fixture");
        var answer=await advisor.RecommendAsync(state,update,default);
        Assert.Equal(new[]{1},answer.PlannedQuestIds);
        Assert.Equal(new[]{2},answer.OpportunisticQuestIds);
        Assert.Equal(new[]{3},answer.AbandonQuestIds);
        var delta=ContextTests.Update("delta",1,2,"role-delta") with {Sections=new()};
        state=ContextMerger.Apply(state with {ProviderResponseId=answer.ProviderResponseId,RequestsSinceRefresh=1},delta);
        await advisor.RecommendAsync(state,delta,default);
        foreach(var turn in rpc.Calls.Where(call=>call.Method=="turn/start"))
        {
            var input=JsonNode.Parse(turn.Parameters["input"]![0]!["text"]!.GetValue<string>())!;
            Assert.Equal(2,input["opportunisticQuestIds"]![0]!.GetValue<int>());
            Assert.Equal(3,input["abandonQuestIds"]![0]!.GetValue<int>());
            var schema = turn.Parameters["outputSchema"]!;
            Assert.Null(schema["properties"]!["opportunisticQuestIds"]);
            Assert.Null(schema["properties"]!["abandonQuestIds"]);
            Assert.Equal(new[] { "Primary", "Opportunity", "Deferred", "Abandon" },
                schema["$defs"]!["quests"]!["properties"]!["role"]!["enum"]!.AsArray().Select(role => role!.ToString()));
        }
    }

    [Fact]
    public async Task SnapshotAndDeltaShareTheMapPlannersSourcedNetworkWithoutPrivatePosition()
    {
        var rpc=new FakeRpc();var advisor=new ChatGptAdvisor(rpc,"fixture","fixture",clock:new ResearchFixture.Clock(ResearchFixture.NavigationAt));
        var update=ContextTests.Update();var state=ContextMerger.Apply(null,update);
        var now=ResearchFixture.NavigationAt;var reference=NavigationReferences.For(state,now)!;
        var destination=reference.Nodes[^1];
        var sparse=reference with{Nodes=[destination],Edges=[],Stops=[new(1,destination.Id)],ReservedCopper=123};
        state=state with{NavigationNetwork=sparse,Telemetry=new("available",now,new(){["mapId"]=1432,["x"]=.123456789,["y"]=.987654321})};
        var answer=await advisor.RecommendAsync(state,update,default);
        var delta=ContextTests.Update("delta",1,2,"reference-delta") with{Sections=new()};
        state=ContextMerger.Apply(state with{ProviderResponseId=answer.ProviderResponseId,RequestsSinceRefresh=1},delta);
        await advisor.RecommendAsync(state,delta,default);
        var payloads=rpc.Calls.Where(c=>c.Method=="turn/start").Select(c=>JsonNode.Parse(c.Parameters["input"]![0]!["text"]!.ToString())!).ToList();
        Assert.Equal(2,payloads.Count);
        foreach(var payload in payloads)
        {
            Assert.Null(payload["cachedNavigation"]);
            Assert.NotNull(payload["gameData"]);
        }
        Assert.Equal(2,rpc.ToolSessions.Count);
        foreach(var tools in rpc.ToolSessions)
        {
            var result=tools.Invoke("game_data_query",new(){["dataset"]="navigation",["category"]="Itinerary"});
            Assert.True(result["success"]!.GetValue<bool>());
            var row=JsonNode.Parse(result["contentItems"]![0]!["text"]!.GetValue<string>())!["records"]![0]!;
            Assert.Equal(123,row["data"]!["reservedCopper"]!.GetValue<long>());
            Assert.Equal(reference.ExpiresAt,row["provenance"]!["expiresAt"]!.GetValue<long>());
            Assert.Equal(System.Text.Json.JsonSerializer.SerializeToNode(sparse.Stops,Protocol.Json)!.ToJsonString(),row["data"]!["stops"]!.ToJsonString());
            Assert.DoesNotContain("0.123456789",result.ToJsonString());
            Assert.DoesNotContain("0.987654321",result.ToJsonString());
        }
        Assert.Empty(sparse.Edges);Assert.Single(sparse.Nodes);
    }

    [Theory]
    [InlineData(false, "", null, 0)]
    [InlineData(null, "MapHint", null, 0)]
    [InlineData(true, "MapHint", true, 1)]
    [InlineData(false, "TaxiWindow", false, 2)]
    public async Task ProviderSnapshotPreservesFlightDiscoveryAndSpendablePointEvidence(
        bool? undiscovered, string evidence, bool? expected, int points)
    {
        var rpc=new FakeRpc();var update=ContextTests.Update();
        update.Sections["travel"]=new("partial",1000,new JsonObject { ["flights"] =
            System.Text.Json.JsonSerializer.SerializeToNode(new[] {
                new FlightObservation("flight:4","Observed flight",947,undiscovered,1000,evidence) }, Protocol.Json) });
        update.Sections["talents"]=new("partial",1000,JsonNode.Parse("""
            {"allocatedNodes":[{"nodeId":1,"currentRank":2}],
             "purchasableEntries":[{"nodeId":2,"canPurchase":true}],
             "treeCurrencies":[{"treeId":10,"currencies":[{"traitCurrencyID":3,"quantity":0,"spent":2}]}],
             "hasStagedChanges":false}
            """)!.AsObject());
        update.Sections["talents"].Data!["treeCurrencies"]![0]!["currencies"]![0]!["quantity"]=points;
        var state=ContextMerger.Apply(null,update);
        await new ChatGptAdvisor(rpc,"fixture","fixture").RecommendAsync(state,update,default);
        if (EngineFixture.Official)
        {
            var instructions=rpc.Calls.Single(c=>c.Method=="thread/start").Parameters["baseInstructions"]!.GetValue<string>();
            Assert.Contains("undiscovered=true confirms an unlearned node",instructions);
            Assert.Contains("purchasableEntries is not a point balance",instructions);
            Assert.Contains("still consider the next useful talent/Legacy allocation",instructions);
        }
        var payload=JsonNode.Parse(rpc.Calls.Single(c=>c.Method=="turn/start").Parameters["input"]![0]!["text"]!.GetValue<string>())!;
        Assert.Equal(expected,payload["sections"]!["travel"]!["data"]!["flights"]![0]!["undiscovered"]?.GetValue<bool>());
        Assert.Null(payload["travelPlanning"]!["flights"]);
        var lookup = rpc.ToolSessions[0].Invoke("game_data_query", new() { ["dataset"] = "observations", ["id"] = "travel/flights/0" });
        var flight = JsonNode.Parse(lookup["contentItems"]![0]!["text"]!.GetValue<string>())!["records"]![0]!;
        Assert.Equal(expected, flight["data"]!["value"]!["undiscovered"]?.GetValue<bool>());
        Assert.Equal(undiscovered,state.Sections["travel"].Data!["flights"]![0]!["undiscovered"]?.GetValue<bool>());
        Assert.True(JsonNode.DeepEquals(update.Sections["talents"].Data,payload["sections"]!["talents"]!["data"]));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ConstructiveAdvicePreservesObservedInventoryWithoutInventingMissingCapacity(bool hasCapacity)
    {
        var rpc = new FakeRpc();
        var update = ContextTests.Update();
        var inventory = new JsonObject { ["items"] = new JsonArray(), ["pendingItemCount"] = 1 };
        if (hasCapacity) { inventory["totalSlots"] = 20; inventory["freeSlots"] = 7; }
        update.Sections["inventory"] = new("partial", 1000, inventory);
        await new ChatGptAdvisor(rpc, "fixture", "fixture")
            .RecommendAsync(ContextMerger.Apply(null, update), update, CancellationToken.None);

        if (EngineFixture.Official)
        {
            var instructions = rpc.Calls.Single(c => c.Method == "thread/start").Parameters["baseInstructions"]!.ToString();
            Assert.Contains("Give constructive advice from the context available", instructions);
            Assert.Contains("Missing capacity alone is not evidence of full bags", instructions);
            Assert.Contains("inventory/contents/", instructions);
            Assert.Contains("keep, bank, sell, auction or destroy", instructions);
            Assert.Contains("Keep active tools, travel items and useful consumables", instructions);
            Assert.Contains("inventory/bags/", instructions);
            Assert.Contains("crafting (confirmed profession, skill, learned recipe, available materials", instructions);
            Assert.Contains("Weigh carried gold, level", instructions);
            Assert.Contains("Defer unless gains justify cost and detour", instructions);
            Assert.Contains("eligible quest rewards verified for this build", instructions);
            Assert.Contains("net usable slots gained", instructions);
            Assert.Contains("Avoid repeated upgrade reminders", instructions);
            Assert.Contains("Even with free slots", instructions);
            Assert.Contains("next convenient bank if space allows", instructions);
            Assert.Contains("Remove stale deposit advice when no longer carried", instructions);
            Assert.Contains("For recipes and books", instructions);
            Assert.Contains("Never discard for low skill", instructions);
            Assert.Contains("follow-ups, repeat uses and collection value", instructions);
            Assert.Contains("bank mementos", instructions);
            Assert.Contains("Destroy only verified obsolete, unsellable items", instructions);
            Assert.Contains("Inventory actions in nextSteps with manualOnly=true", instructions);
            Assert.Contains("Make room before likely", instructions);
            Assert.DoesNotContain("say so and request missing context", instructions);
        }
        var payload = JsonNode.Parse(rpc.Calls.Single(c => c.Method == "turn/start")
            .Parameters["input"]![0]!["text"]!.GetValue<string>())!["sections"]!["inventory"]!;
        Assert.Equal("partial", payload["status"]!.GetValue<string>());
        Assert.Equal(hasCapacity ? 7 : (int?)null, payload["data"]!["freeSlots"]?.GetValue<int>());
        var planning = JsonNode.Parse(rpc.Calls.Single(c => c.Method == "turn/start")
            .Parameters["input"]![0]!["text"]!.GetValue<string>())!["preparationPlanning"]!["inventory"]!;
        Assert.Equal(hasCapacity ? 7 : (int?)null, planning["freeSlots"]?.GetValue<int>());
        Assert.Equal(1, payload["data"]!["pendingItemCount"]!.GetValue<int>());
    }

    [Fact]
    public async Task DisabledPathfindingOmitsGeometrySchemaMapInstructionsAndReferencePayload()
    {
        var rpc=new FakeRpc();var advisor=new ChatGptAdvisor(rpc,"fixture","fixture");
        var update=ContextTests.Update();var state=ContextMerger.Apply(null,update) with{NavigationOptions=new(Enabled:false)};
        await advisor.RecommendAsync(state,update,CancellationToken.None);
        var start=rpc.Calls.Single(c=>c.Method=="thread/start").Parameters;
        var turn=rpc.Calls.Single(c=>c.Method=="turn/start").Parameters;
        if (EngineFixture.Official)
        {
            Assert.Contains("Pathfinding is disabled",start["baseInstructions"]!.ToString());
            Assert.Contains("undiscovered=true confirms an unlearned node",start["baseInstructions"]!.ToString());
        }
        Assert.DoesNotContain("geometryKind",start["baseInstructions"]!.ToString());
        Assert.Null(turn["outputSchema"]!["properties"]!["navigationNetwork"]);
        var input=JsonNode.Parse(turn["input"]![0]!["text"]!.ToString())!;
        Assert.False(input["pathfindingEnabled"]!.GetValue<bool>());Assert.Null(input["cachedNavigation"]);Assert.Null(input["flightReferences"]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NavigationCarriesBudgetOnSnapshotAndDeltaAndRoutesRequireObservedResearch(bool researched)
    {
        var rpc = new FakeRpc { WebSearch = researched, SearchResultUrl = "https://example.com/route", Response = """
            {"text":"Your journey is planned.","nextSteps":"1. Walk to the free tram.",
             "questAdvice":"Visit the next quest hub after the turn-in.","professionAdvice":"","gearAdvice":"",
             "navigationAdvice":"Walk to the station, take the free tram, then walk to the hub.",
             "replaceMapPins":true,"sources":[{"title":"Route source","url":"https://example.com/route"}],
             "mapPins":[
               {"mapId":1455,"name":"Station walk","category":"Landmark","x":0.2,"y":0.5,
                "sourceUrl":"https://example.com/route","geometry":"Path","shapePoints":[{"x":0.2,"y":0.5},{"x":0.7,"y":0.5}],"nextStep":true,"routeDestination":false},
               {"mapId":1453,"name":"Destination walk","category":"Landmark","x":0.2,"y":0.5,
                "sourceUrl":"https://example.com/route","geometry":"Path","shapePoints":[{"x":0.2,"y":0.5},{"x":0.7,"y":0.5}],"nextStep":true,"routeDestination":true},
               {"mapId":1455,"name":"Tram platform","category":"Tram","x":0.7,"y":0.5,"nextStep":true,"sourceUrl":"https://example.com/route"},
               {"mapId":1453,"name":"Uncited shortcut","category":"Landmark","x":0.2,"y":0.5,
                "sourceUrl":"https://unconsulted.example/route","geometry":"Path","shapePoints":[{"x":0.2,"y":0.5},{"x":0.7,"y":0.5}],"nextStep":true,"routeDestination":true}]}
            """ };
        if (!researched)
        {
            var local = JsonNode.Parse(rpc.Response)!;
            local["sources"] = new JsonArray();
            rpc = new FakeRpc { Response = local.ToJsonString() };
        }
        var update = ContextTests.Update();
        update.Sections["character"].Data!["moneyCopper"] = 80;
        var state = ContextMerger.Apply(null, update) with { Preferences = System.Text.Json.JsonSerializer.Deserialize<CharacterPreferences>(
            "{\"spendingLimitCopper\":50}",Protocol.Json)! };
        var advisor = new ChatGptAdvisor(rpc, "test", "workspace");
        var result = await advisor.RecommendAsync(state, update, CancellationToken.None);
        Assert.Contains("free tram", result.Advice!.Navigation);
        if (researched)
        {
            Assert.Equal(3, result.MapPins!.Count);
            Assert.False(result.MapPins[0].RouteDestination);
            Assert.True(result.MapPins[1].RouteDestination);
            Assert.Equal("Tram", result.MapPins[2].Category);
        }
        else Assert.Empty(result.MapPins!);
        var full = JsonNode.Parse(rpc.Calls.Last(c => c.Method == "turn/start").Parameters["input"]![0]!["text"]!.GetValue<string>())!;
        Assert.Equal(80, full["travelPlanning"]!["moneyCopper"]!.GetValue<long>());
        Assert.Null(full["travelPlanning"]!["spendingCeilingCopper"]);
        Assert.Null(full["characterPreferences"]!["spendingLimitCopper"]);
        var delta = ContextTests.Update("delta", 1, 2, "travel-next") with { Sections = new()
            { ["character"] = new("available", 1010, new() { ["level"] = 14, ["moneyCopper"] = 0 }) } };
        state = ContextMerger.Apply(state with { ProviderResponseId = result.ProviderResponseId, RequestsSinceRefresh = 1 }, delta);
        await advisor.RecommendAsync(state, delta, CancellationToken.None);
        var next = JsonNode.Parse(rpc.Calls.Last(c => c.Method == "turn/start").Parameters["input"]![0]!["text"]!.GetValue<string>())!;
        Assert.Equal("delta", next["type"]!.GetValue<string>());
        Assert.Equal(0, next["travelPlanning"]!["moneyCopper"]!.GetValue<long>());
        Assert.Null(next["travelPlanning"]!["spendingCeilingCopper"]);
    }

    [Fact]
    public async Task UnavailableModelIsExcludedWithoutReplayingTheTurn()
    {
        var rpc = new FakeRpc { Completed = false, ModelNotFound = true };
        var advisor = new ChatGptAdvisor(rpc, "gpt-6.2-sol", Path.GetTempPath());
        var update = ContextTests.Update();
        await Assert.ThrowsAsync<ProviderRejectedException>(() =>
            advisor.RecommendAsync(ContextMerger.Apply(null, update), update, default));
        Assert.Equal("gpt-6.1-terra", Assert.Single((await SubscriptionModels.ReadAsync(rpc, default)).Names));
        Assert.Single(rpc.Calls, call => call.Method == "turn/start");
    }

    [Fact]
    public async Task SelectedSubscriptionProviderWorksWithoutSharingConfiguration()
    {
        var rpc = new FakeRpc();
        var update = ContextTests.Update();
        var directory = Path.Combine(Path.GetTempPath(), "AzerothAICompanion-provider-" + Guid.NewGuid());
        try
        {
            var advisor = new SubscriptionAdvisor(new RuntimeSettings(new BridgeSettings { StateDirectory = directory }), rpc);
            var result = await advisor.RecommendAsync(ContextMerger.Apply(null, update), update, CancellationToken.None);
            Assert.Equal("Verified test advice", result.Text);
            Assert.Contains(rpc.Calls, call => call.Method == "turn/start");
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, true); }
    }

    [Theory]
    [InlineData("apiKey")]
    [InlineData("signedOut")]
    [InlineData("amazonBedrock")]
    public async Task NonChatGptAuthenticationNeverStartsInference(string authentication)
    {
        var rpc = new FakeRpc { Authentication = authentication };
        var update = ContextTests.Update();
        await Assert.ThrowsAsync<ProviderRejectedException>(() => new ChatGptAdvisor(rpc, "test-model", "test-workspace")
            .RecommendAsync(ContextMerger.Apply(null, update), update, CancellationToken.None));
        Assert.Equal(new[] { "account/read" }, rpc.Calls.Select(call => call.Method));
    }

    [Fact]
    public async Task ChatGptSessionUsesWebResearchAndEphemeralReadOnlyConversation()
    {
        var rpc = new FakeRpc();
        var update = ContextTests.Update();
        var state = ContextMerger.Apply(null, update) with { Preferences = new(SoloRole:"Damage",GroupRole:"Healer") };
        var result = await new ChatGptAdvisor(rpc, "test-model", "test-workspace", [new(1432, "Loch Modan", Edition: "Forever"), new(1432, "Wrong edition", Edition: "Retail")])
            .RecommendAsync(state, update, CancellationToken.None);
        Assert.Equal("Verified test advice", result.Text);
        Assert.Empty(result.Sources);
        Assert.False(result.WebResearchPerformed); // A URL in model text is not proof of a search.
        Assert.True(result.ContextRebuilt);
        Assert.Equal("codex:thread-1", result.ProviderResponseId);
        var start = rpc.Calls.Single(call => call.Method == "thread/start").Parameters;
        if (EngineFixture.Official)
        {
            Assert.Contains("game_data_query", start["baseInstructions"]!.GetValue<string>());
        }
        var mapResult=rpc.ToolSessions.Single().Invoke("game_data_query",new(){["dataset"]="maps",["id"]="1432"});
        Assert.True(mapResult["success"]!.GetValue<bool>(), mapResult.ToJsonString());
        var page = JsonNode.Parse(mapResult["contentItems"]![0]!["text"]!.GetValue<string>())!;
        var map = Assert.Single(page["records"]!.AsArray())!;
        Assert.Equal("Loch Modan", map["name"]!.GetValue<string>());
        Assert.Equal("Forever", map["provenance"]!["sourceEdition"]!.GetValue<string>());
        Assert.True(map["provenance"]!["requiresCurrentBuildVerification"]!.GetValue<bool>());
        Assert.True(start["ephemeral"]!.GetValue<bool>());
        Assert.Equal("read-only", start["sandbox"]!.GetValue<string>());
        Assert.Equal("live", start["config"]!["web_search"]!.GetValue<string>());
        var turnInput = rpc.Calls.Single(call => call.Method == "turn/start").Parameters["input"]![0]!["text"]!.GetValue<string>();
        Assert.NotNull(JsonNode.Parse(turnInput)!["questPlanning"]);
        var preferences = JsonNode.Parse(turnInput)!["characterPreferences"]!;
        Assert.Equal("Damage",preferences["soloRole"]!.GetValue<string>());
        Assert.Equal("Healer",preferences["groupRole"]!.GetValue<string>());
        Assert.Null(preferences["role"]);
        if (EngineFixture.Official)
        {
            Assert.Contains("soloRole for",start["baseInstructions"]!.GetValue<string>());
            Assert.Contains("groupRole for group",start["baseInstructions"]!.GetValue<string>());
        }
        Assert.Equal("openai", start["modelProvider"]!.GetValue<string>());
    }

    [Fact]
    public async Task AcknowledgedDeltaReusesTheConversationAndBridgeRestartRebuildsIt()
    {
        var rpc = new FakeRpc();
        var advisor = new ChatGptAdvisor(rpc, "test-model", "workspace");
        var initial = ContextTests.Update();
        var state = ContextMerger.Apply(null, initial);
        var result = await advisor.RecommendAsync(state, initial, CancellationToken.None);
        state = state with { ProviderResponseId = result.ProviderResponseId, RequestsSinceRefresh = 1 };
        var delta = ContextTests.Update("delta", 1, 2, "batch-2") with { Sections = [] };
        var next = ContextMerger.Apply(state, delta);
        var followup = await advisor.RecommendAsync(next, delta, CancellationToken.None);
        Assert.False(followup.ContextRebuilt);
        Assert.Single(rpc.Calls, call => call.Method == "thread/start");
        var turn = rpc.Calls.Last(call => call.Method == "turn/start").Parameters;
        Assert.Equal("delta", JsonNode.Parse(turn["input"]![0]!["text"]!.GetValue<string>())!["type"]!.GetValue<string>());
        var restart = new ChatGptAdvisor(rpc, "test-model", "workspace");
        Assert.True((await restart.RecommendAsync(next, delta, CancellationToken.None)).ContextRebuilt);
    }

    [Fact]
    public async Task FailedTurnNeverBecomesARecommendation()
    {
        var rpc = new FakeRpc { Completed = false };
        var update = ContextTests.Update();
        await Assert.ThrowsAsync<ProtocolException>(() => new ChatGptAdvisor(rpc, "test-model", "workspace")
            .RecommendAsync(ContextMerger.Apply(null, update), update, CancellationToken.None));
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{invalid")]
    public async Task CompletedInvalidReplyIsDefinitelyRejectedWithoutAnotherProviderTurn(string response)
    {
        var rpc = new FakeRpc { Response = response, IncludeStrategicReview = false };
        var update = ContextTests.Update();
        var rejected = await Assert.ThrowsAsync<RecommendationRejectedException>(() => new ChatGptAdvisor(rpc, "fixture", "workspace")
            .RecommendAsync(ContextMerger.Apply(null, update), update, default));
        Assert.Equal(update.BatchId, rejected.BatchId);
        Assert.Single(rpc.Calls, call => call.Method == "turn/start");
        Assert.DoesNotContain(rpc.Calls, call => call.Method == "turn/interrupt");
    }

    [Fact]
    public async Task LoginOnlyRequestsManagedChatGptOAuth()
    {
        var rpc = new FakeRpc();
        var (url, _) = await SubscriptionAccount.BeginLoginAsync(rpc, CancellationToken.None);
        Assert.Equal("auth.openai.com", url.Host);
        Assert.Equal("chatgpt", rpc.Calls.Single().Parameters["type"]!.GetValue<string>());
    }

    [Fact]
    public async Task ResearchIsRecordedOnlyWhenAWebSearchCompletionIsObserved()
    {
        var rpc = new FakeRpc { WebSearch = true };
        var update = ContextTests.Update();
        var result = await new ChatGptAdvisor(rpc, "test-model", "workspace")
            .RecommendAsync(ContextMerger.Apply(null, update), update, CancellationToken.None);
        Assert.True(result.WebResearchPerformed);
        Assert.Single(result.Sources);
    }

    [Fact]
    public async Task StructuredAdviceAndMapPinsRequireActualResearchAndMatchingProvenance()
    {
        var response = """
            {"text":"One shared priority.","questAdvice":"Quest route.","professionAdvice":"Gather along that route.","gearAdvice":"Keep repair money.",
            "sources":[{"title":"Test source","url":"https://example.com"}],"replaceMapPins":true,
            "mapPins":[{"mapId":1432,"name":"Referenced area","category":"Landmark","x":0.3,"y":0.4,"sourceTitle":"Test source","sourceUrl":"https://example.com","notes":"Approximate area","geometry":"Area","shapePoints":[],"radius":0,"questId":255,"questLevel":19,"groupQuest":true},
                       {"mapId":1432,"name":"Uncited","category":"Quest","x":0.5,"y":0.6,"sourceUrl":"https://unconsulted.example"}],
            "diagnosticKind":"map","macroTitle":"Target example","macroText":"/targetexact Example","macroExplanation":"Player operates this manually."}
            """;
        var update = ContextTests.Update(); var state = ContextMerger.Apply(null, update);
        await Assert.ThrowsAsync<RecommendationRejectedException>(() =>
            new ChatGptAdvisor(new FakeRpc { Response = response }, "test", "workspace").RecommendAsync(state, update, CancellationToken.None));
        var researched = await new ChatGptAdvisor(new FakeRpc { Response = response, WebSearch = true }, "test", "workspace").RecommendAsync(state, update, CancellationToken.None);
        Assert.Single(researched.MapPins!); Assert.Equal("Referenced area", researched.MapPins![0].Name);
        Assert.Equal("Area", researched.MapPins[0].Geometry);
        Assert.Equal(255, researched.MapPins[0].QuestId); Assert.Equal(19, researched.MapPins[0].QuestLevel); Assert.True(researched.MapPins[0].GroupQuest);
        Assert.Equal("Quest route.", researched.Advice!.Quests); Assert.DoesNotContain("Quest route", researched.Text);
    }

    [Fact]
    public async Task CombatAndMailStopsRequireObservedResearchAndCurrentStructuredNextSteps()
    {
        var response = JsonNode.Parse(new FakeRpc { WebSearch = true }.Response)!;
        response["replaceMapPins"] = true;
        response["nextSteps"] = "1. Mail spare ore to the confirmed bank alt.";
        response["mapPins"] = JsonNode.Parse("""
            [{"mapId":1432,"name":"Mailbox","category":"Mailbox","x":0.3,"y":0.4,
              "sourceUrl":"https://example.com","nextStep":true},
             {"mapId":1432,"name":"Enemy camp","category":"Quest","x":0.4,"y":0.4,
              "sourceUrl":"https://example.com","objectiveKind":"Combat","questId":12},
             {"mapId":1432,"name":"Uncited mailbox","category":"Mailbox","x":0.5,"y":0.4,
              "sourceUrl":"https://unconsulted.example","nextStep":true}]
            """);
        var update = ContextTests.Update(); var state = ContextMerger.Apply(null, update);
        var rpc = new FakeRpc { Response = response.ToJsonString(), WebSearch = true };
        var answer = await new ChatGptAdvisor(rpc, "test", "workspace").RecommendAsync(state, update, CancellationToken.None);
        Assert.Equal(2, answer.MapPins!.Count); Assert.True(answer.MapPins[0].NextStep);
        Assert.Equal("Combat", answer.MapPins[1].ObjectiveKind);
        Assert.Equal(MapPoiSymbol.Skull, MapPoiIcons.SymbolFor(answer.MapPins[1]));
        var schema = rpc.Calls.Single(c => c.Method == "turn/start").Parameters["outputSchema"]!["properties"]!["mapPins"]!["items"]!;
        Assert.Contains(schema["required"]!.AsArray(), row => row!.GetValue<string>() == "objectiveKind");
        Assert.Contains(schema["required"]!.AsArray(), row => row!.GetValue<string>() == "nextStep");
        var local = response.DeepClone();
        local["sources"] = new JsonArray();
        var unresearched = await new ChatGptAdvisor(new FakeRpc { Response = local.ToJsonString() }, "test", "workspace")
            .RecommendAsync(state, update, CancellationToken.None);
        Assert.Empty(unresearched.MapPins!);
        response["nextSteps"] = "";
        var withoutSteps = await new ChatGptAdvisor(new FakeRpc { Response = response.ToJsonString(), WebSearch = true }, "test", "workspace")
            .RecommendAsync(state, update, CancellationToken.None);
        Assert.False(withoutSteps.MapPins![0].NextStep);
    }

    [Fact]
    public async Task QuestBriefingOpeningIsStructuredAndSentBackAsRetainedAdvice()
    {
        const string opening = "1. **Visit town** to turn in both quests and repair.\n2. **Gather copper** on the researched quest route.\n3. **Collect the idols** in the marked area.";
        var response = JsonNode.Parse(new FakeRpc().Response)!;
        response["nextSteps"] = opening;
        var rpc = new FakeRpc { Response = response.ToJsonString() };
        var advisor = new ChatGptAdvisor(rpc, "test", "workspace");
        var update = ContextTests.Update();
        var state = ContextMerger.Apply(null, update);
        var result = await advisor.RecommendAsync(state, update, CancellationToken.None);
        Assert.Equal(opening, result.Advice!.NextSteps);
        var schema = rpc.Calls.Single(c => c.Method == "turn/start").Parameters["outputSchema"]!;
        Assert.Equal("string", schema["properties"]!["nextSteps"]!["type"]!.GetValue<string>());
        Assert.Contains(schema["required"]!.AsArray(), n => n!.GetValue<string>() == "nextSteps");
        await advisor.RecommendAsync(state with { Advice = result.Advice }, update, CancellationToken.None);
        var input = rpc.Calls.Last(c => c.Method == "turn/start").Parameters["input"]![0]!["text"]!.GetValue<string>();
        Assert.Equal(opening, JsonNode.Parse(input)!["currentAdvice"]!["nextSteps"]!.GetValue<string>());
    }

    [Fact]
    public void SubprocessDoesNotInheritApiKeyRoutingOrEnableLocalActions()
    {
        var info = CodexRpcClient.StartInfo("codex.exe", Path.GetTempPath());
        Assert.False(info.UseShellExecute);
        Assert.True(info.CreateNoWindow);
        Assert.False(info.Environment.ContainsKey("CODEX_API_KEY"));
        Assert.False(info.Environment.ContainsKey("OPENAI_API_KEY"));
        Assert.Contains("features.shell_tool=false", info.ArgumentList);
        Assert.Contains("features.apps=false", info.ArgumentList);
        Assert.Contains("features.computer_use=false", info.ArgumentList);
        Assert.Contains("features.code_mode=true", info.ArgumentList);
        Assert.Contains("features.standalone_web_search=true", info.ArgumentList);
        Assert.Contains("tools.client_search_provider=\"standalone\"", info.ArgumentList);
        Assert.EndsWith("codex-auth", info.Environment["CODEX_HOME"]);
        Assert.DoesNotContain("--dangerously-bypass-approvals-and-sandbox", info.ArgumentList);
    }

    [Fact]
    public async Task TaskModelsUseCompactIsolatedNavigationAndPreserveAdviceContext()
    {
        var directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        try
        {
            var rpc = new FakeRpc { WebSearch = true };
            var advisor = new SubscriptionAdvisor(new(new BridgeSettings { StateDirectory = directory, Model = "gpt-6.1-terra" }), rpc);
            var update = ContextTests.Update();
            var state = ContextMerger.Apply(null, update) with
            {
                Advice = new(NextSteps: "1. Travel to the selected destination.", Gear: "Unrelated panel prose"),
                Activity = new("Explore", update.CharacterId, 900),
                PlayerNotes = [new("goal", 1000, "Stay within my travel budget")],
                BackgroundConversation = [new("Old request", "Old panel prose", Purpose: RequestPurpose.Assessment)]
            };
            await advisor.RecommendAsync(state, update, default);
            var result = await advisor.RecommendAsync(state, update with { Question = NavigationRequests.Question }, default);
            var starts = rpc.Calls.Where(c => c.Method == "thread/start").ToList();
            Assert.Equal("gpt-6.1-terra", starts[0].Parameters["model"]!.GetValue<string>());
            Assert.Equal("high",rpc.Calls.First(c=>c.Method=="turn/start").Parameters["effort"]!.GetValue<string>());
            if (EngineFixture.Official)
            {
                Assert.Contains("Do not research roads", starts[0].Parameters["baseInstructions"]!.GetValue<string>());
            }
            Assert.Null(rpc.Calls.First(c => c.Method == "turn/start").Parameters["outputSchema"]!["properties"]!["navigationNetwork"]);
            Assert.Equal("gpt-6.2-sol", starts[1].Parameters["model"]!.GetValue<string>());
            var instructions = starts[1].Parameters["baseInstructions"]!.GetValue<string>();
            Assert.DoesNotContain("If no position can be verified", instructions);
            if (EngineFixture.Official)
            {
                Assert.Contains("even when the starting position is unknown", instructions);
                Assert.Contains("no requested stop can be grounded after web search", instructions);
                Assert.Contains("cite the pages checked in sources", instructions);
                Assert.True(instructions.Length < starts[0].Parameters["baseInstructions"]!.GetValue<string>().Length);
            }
            Assert.Contains("EULA", instructions);
            if (EngineFixture.Official)
            {
                Assert.Contains("both endpoint", instructions);
                Assert.Contains("cooldown", instructions);
            }
            Assert.Equal("", starts[1].Parameters["developerInstructions"]!.GetValue<string>());
            var turn = rpc.Calls.Last(c => c.Method == "turn/start").Parameters;
            Assert.Equal("low", turn["effort"]!.GetValue<string>());
            var input = JsonNode.Parse(turn["input"]![0]!["text"]!.GetValue<string>())!;
            Assert.Equal(state.Advice.NextSteps, input["nextSteps"]!.GetValue<string>());
            Assert.Equal("Explore", input["sessionActivity"]!.GetValue<string>());
            Assert.Null(input["recentConversation"]);
            Assert.Null(input["cachedItems"]);
            Assert.Null(input["currentAdvice"]);
            Assert.NotNull(input["sections"]!["character"]);
            Assert.Contains("travel budget", input.ToJsonString());
            var properties = turn["outputSchema"]!["properties"]!.AsObject();
            Assert.Equal(4, properties.Count);
            Assert.NotNull(properties["navigationNetwork"]!["properties"]!["edges"]);
            Assert.Null(result.PlannedQuestIds);
            Assert.Null(result.MapPins);
            Assert.Equal("", result.Advice!.Gear);
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, true); }
    }

    // Older fixtures focus on unrelated fields. Supply an explicit neutral decision record like the
    // schema-constrained fake model would, while allowing missing-review regression cases to opt out.
    internal static string CompleteStrategicResponse(string response, JsonNode request)
    {
        if (request["outputSchema"]?["properties"]?["researchCheck"] is not null &&
            JsonNode.Parse(response) is JsonObject fixture && !fixture.ContainsKey("researchCheck"))
        {
            fixture["researchCheck"] = fixture["sources"] is JsonArray { Count: > 0 } ? "Live" : "Local";
            response = fixture.ToJsonString();
        }
        if (request["outputSchema"]?["properties"]?["strategicReview"] is null) return response;
        var answer = JsonNode.Parse(response)!.AsObject();
        if (!answer.ContainsKey("strategy"))
        {
            var opportunities = MainAdvice.Actions(answer["nextSteps"]?.GetValue<string>() ?? "").Select(action => new StrategicOpportunity(
                "fixture:" + action.Number, "Quests", "Synthetic accounting for an unrelated response fixture.", [], [], [], [], [], "Synthetic expected result",
                null, null, .5, 1, [], [], [], new("Model", "fixture", "", 1, 0, new('A', 64))) { AdviceStep = action.Number }).ToList();
            answer["strategy"] = JsonSerializer.SerializeToNode(new StrategicResponse(opportunities, [], [], [], [], []), Protocol.Json);
        }
        if (answer.ContainsKey("strategicReview")) return answer.ToJsonString();
        var input = JsonNode.Parse(request["input"]![0]!["text"]!.GetValue<string>())!;
        var snapshot = input["strategicIntent"]!;
        answer["strategicReview"] = new JsonObject
        {
            ["intentRevision"] = snapshot["revision"]!.DeepClone(),
            ["goals"] = new JsonArray(snapshot["intentions"]!.AsArray().Select(intention => (JsonNode)new JsonObject
            {
                ["intentionId"] = intention!["id"]!.DeepClone(),
                ["disposition"] = intention["scope"]!.GetValue<string>() == "session" ? "Respected" : "Deferred",
                ["adviceSteps"] = new JsonArray(), ["reason"] = "Synthetic decision for an unrelated regression fixture.",
                ["nextMilestone"] = "Review the next supported stage.", ["reconsiderWhen"] = "When the fixture's next stage is established."
            }).ToArray())
        };
        return answer.ToJsonString();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void BankPricesUseObservedResaleValuesWithoutSubstitutingOtherValues(bool retail)
    {
        var state = RetailTests.State(retail);
        state.Sections["inventory"] = new("available", 1000, JsonNode.Parse("""
            {"contents":[{"itemId":71,"vendorPriceCopper":1},{"itemId":72,"vendorPriceCopper":2},
                         {"itemId":72,"vendorPriceCopper":3},{"itemId":73,"buyPriceCopper":90}]}
            """)!.AsObject());
        var reply = JsonNode.Parse("""
            {"profit":"First {{vendorPrice:71}}, second {{vendorPrice:72}}, third {{vendorPrice:73}}.",
             "auction":"","scrap":"","vendor":"","disenchant":"","disenchantSpellId":0,"sources":[]}
            """)!.AsObject();
        Assert.Contains("First 1 copper each, second an unknown vendor price, third an unknown vendor price.",
            BankAdvice.Read(reply, state, false));
    }

    [Theory]
    [InlineData(true, RequestPurpose.Assessment)]
    [InlineData(false, RequestPurpose.Assessment)]
    [InlineData(true, RequestPurpose.Chat)]
    [InlineData(false, RequestPurpose.Chat)]
    public async Task BankAdviceUsesCapturedMoneyAndDirectObservedSkillEvidence(bool retail, RequestPurpose purpose)
    {
        var state = RetailTests.State(retail) with { Preferences = new() { IsBankAlt = true } };
        state.Sections["character"].Data!["moneyCopper"] = 84416;
        state.Sections["professions"] = new("partial", 900, JsonNode.Parse("""
            {"observedSkillLines":[
                {"skillId":333,"name":"Enchanting","rank":50,"maximumRank":75},
                {"skillId":2940,"parentSkillLineId":333,"name":"Enchanting","rank":50,"maximumRank":75},
                {"skillId":171,"name":"Alchemy","rank":0,"maximumRank":75}]}
            """)!.AsObject());
        var update = ContextTests.Update() with { CharacterId = state.CharacterId, SessionId = state.SessionId,
            Purpose = purpose, Question = "Review stock" };
        var reply = JsonNode.Parse("""
            {"researchCheck":"Local","profit":"Keep your carried {{carriedMoney}}.",
             "auction":"","scrap":"","vendor":"","disenchant":"","disenchantSpellId":0,"sources":[]}
            """)!.AsObject();
        if (purpose == RequestPurpose.Chat) reply["text"] = "You are carrying {{carriedMoney}}.";
        var rpc = new FakeRpc { IncludeStrategicReview = false, Response = reply.ToJsonString() };

        var advice = await new ChatGptAdvisor(rpc, "fixture", "fixture").RecommendAsync(state, update, default);
        Assert.Contains("Keep your carried 8g 44s 16c.", advice.Text);
        Assert.DoesNotContain("{{carriedMoney}}", advice.Text);
        if (purpose == RequestPurpose.Chat) Assert.StartsWith("You are carrying 8g 44s 16c.", advice.Text);

        var request = Assert.Single(rpc.Calls, call => call.Method == "turn/start").Parameters;
        var payload = JsonNode.Parse(request["input"]![0]!["text"]!.GetValue<string>())!;
        Assert.Equal("8g 44s 16c", payload["carriedMoney"]!.GetValue<string>());
        var skills = payload["observedSkills"]!.AsArray();
        Assert.Equal(2, skills.Count);
        Assert.Equal(333, skills[1]!["parent"]!.GetValue<int>());
        Assert.All(skills, skill =>
        {
            Assert.Equal("Enchanting", skill!["name"]!.GetValue<string>());
            Assert.Equal(50, skill["rank"]!.GetValue<int>());
            Assert.Equal(75, skill["cap"]!.GetValue<int>());
        });

        reply.Remove("researchCheck");
        state.Sections["character"].Data!["moneyCopper"] = 0;
        Assert.Contains("carried 0c.", BankAdvice.Read(reply, state, purpose == RequestPurpose.Chat));
        state.Sections["character"].Data!.Remove("moneyCopper");
        Assert.Contains("an unknown carried balance", BankAdvice.Read(reply, state, purpose == RequestPurpose.Chat));
    }

    [Fact]
    public async Task BankChatAnswersInventoryQuestionsWithoutDispositionRecommendations()
    {
        var update = ContextTests.Update() with { Purpose = RequestPurpose.Chat, Question = "How many are in my bags?" };
        var state = ContextMerger.Apply(null, update) with { Preferences = new() { IsBankAlt = true } };
        var rpc = new FakeRpc { IncludeStrategicReview=false, Response = """
            {"researchCheck":"Local","text":"You have twelve.","profit":"","auction":"","scrap":"","vendor":"","disenchant":"","disenchantSpellId":0,"sources":[]}
            """ };
        var answer = await new ChatGptAdvisor(rpc,"fixture","fixture").RecommendAsync(state,update,default);
        Assert.Equal("You have twelve.", answer.Text);
        Assert.Null(answer.Advice);
        var turn = Assert.Single(rpc.Calls, c => c.Method == "turn/start");
        Assert.NotNull(turn.Parameters["outputSchema"]!["properties"]!["text"]);
    }

    [Theory]
    [InlineData(RequestPurpose.Chat)]
    [InlineData(RequestPurpose.Assessment)]
    public async Task BankRoleUsesOnlyStockReviewFields(RequestPurpose purpose)
    {
        var update = ContextTests.Update() with { Purpose = purpose, Question = "Review stock" };
        var state = ContextMerger.Apply(null, update) with { Preferences = new() { IsBankAlt = true } };
        var rpc = new FakeRpc { IncludeStrategicReview=false, Response = """
            {"researchCheck":"Local","profit":"","auction":"Price-check spare cloth.","scrap":"","vendor":"","disenchant":"Unsupported choice","disenchantSpellId":72345,"sources":[]}
            """ };
        var answer = await new ChatGptAdvisor(rpc,"fixture","fixture").RecommendAsync(state,update,default);
        Assert.Contains("Price-check spare cloth.",answer.Text);
        Assert.DoesNotContain("Disenchant",answer.Text);
        Assert.DoesNotContain("Unsupported choice",answer.Text);
        if (purpose==RequestPurpose.Assessment) Assert.Equal(new AdviceSections(Inventory:answer.Text),answer.Advice);
        else Assert.Null(answer.Advice);
        var schema=rpc.Calls.Single(c=>c.Method=="turn/start").Parameters["outputSchema"]!;
        Assert.Null(schema["properties"]!["questAdvice"]);
        Assert.Null(schema["properties"]!["strategy"]);
        state.Sections["spells"]=new("partial",900,new() { ["known"]=new JsonArray(
            new JsonObject { ["spellId"]=72345, ["name"]="Disenchant", ["passive"]=false }) });
        var learned=await new ChatGptAdvisor(rpc,"fixture","fixture").RecommendAsync(state,update,default);
        Assert.Contains("**Disenchant**",learned.Text);
    }

    internal sealed class FakeRpc : ICodexRpc
    {
        public long? Window { get; init; }
        public string Authentication { get; init; } = "chatgpt";
        public bool Completed { get; init; } = true;
        public bool ModelNotFound { get; init; }
        public bool WebSearch { get; init; }
        public string? SearchResultUrl { get; init; }
        public bool IncludeStrategicReview { get; init; } = true;
        private string? response;
        public string Response { get => response ?? (WebSearch ? DefaultResponse : LocalResponse); init => response = value; }
        private const string LocalResponse = """
            {"text":"Verified test advice","questAdvice":"Test quest plan","professionAdvice":"Test profession plan","gearAdvice":"Test gear plan","replaceMapPins":false,"mapPins":[],"sources":[]}
            """;
        private const string DefaultResponse = """
            {"text":"Verified test advice","questAdvice":"Test quest plan","professionAdvice":"Test profession plan","gearAdvice":"Test gear plan","replaceMapPins":false,"mapPins":[],"sources":[{"title":"Test source","url":"https://example.com"}]}
            """;
        public List<(string Method, JsonNode Parameters)> Calls { get; } = [];
        public List<GameDataToolSession> ToolSessions {get;}=[];
        public CodexToolScope RegisterTools(string threadId,GameDataToolSession tools,CancellationToken token)
        {ToolSessions.Add(tools);return new(threadId,tools,token);}
        private int threads;
        private int turns;
        private string activeThread = "";
        public Task<JsonObject> RequestAsync(string method, object parameters, CancellationToken cancellationToken)
        {
            var json = System.Text.Json.JsonSerializer.SerializeToNode(parameters, Protocol.Json)!;
            Calls.Add((method, json));
            return Task.FromResult(method switch
            {
                "account/read" => new JsonObject { ["account"] = new JsonObject { ["type"] = Authentication } },
                "modelProvider/capabilities/read" => new JsonObject { ["webSearch"] = true },
                "model/list" => JsonNode.Parse("""{"data":[{"model":"gpt-6.1-terra","supportedReasoningEfforts":[{"reasoningEffort":"high"}]},{"model":"gpt-6.2-sol","supportedReasoningEfforts":[{"reasoningEffort":"low"}]}]}""")!.AsObject(),
                "account/login/start" => new JsonObject { ["type"] = "chatgpt", ["loginId"] = "test", ["authUrl"] = "https://auth.openai.com/authorize?test=1" },
                "thread/start" => Thread(),
                "turn/start" => Turn(json),
                _ => throw new InvalidOperationException(method)
            });
        }
        private JsonObject Thread() => new() { ["thread"] = new JsonObject { ["id"] = "thread-" + ++threads } };
        private JsonObject Turn(JsonNode parameters)
        {
            activeThread = parameters["threadId"]!.GetValue<string>();
            return new() { ["turn"] = new JsonObject { ["id"] = "turn-" + ++turns } };
        }
        public async IAsyncEnumerable<JsonObject> Notifications([EnumeratorCancellation] CancellationToken cancellationToken)
        {
            await Task.Yield();
            if (Window is long window)
                yield return JsonSerializer.SerializeToNode(new { method = "thread/tokenUsage/updated", @params = new
                {
                    threadId = activeThread, turnId = "turn-" + turns,
                    tokenUsage = new { modelContextWindow = window, last = new { inputTokens = 900, outputTokens = 100, totalTokens = 1000 },
                        total = new { inputTokens = 900 * turns, outputTokens = 100 * turns, totalTokens = 1000 * turns } }
                } })!.AsObject();
            if (WebSearch)
                yield return new JsonObject { ["method"] = "item/completed", ["params"] = new JsonObject
                {
                    ["threadId"] = activeThread, ["turnId"] = "turn-" + turns,
                    ["item"] = new JsonObject { ["type"] = "webSearch", ["id"] = "search-test", ["query"] = "test",
                        ["results"] = SearchResultUrl is null
                            ? JsonNode.Parse(Response)?["sources"]?.DeepClone()
                            : new JsonArray(new JsonObject { ["url"] = SearchResultUrl }) }
                } };
            yield return new JsonObject { ["method"] = "item/completed", ["params"] = new JsonObject
            {
                ["threadId"] = activeThread, ["turnId"] = "turn-" + turns,
                ["item"] = new JsonObject { ["type"] = "agentMessage", ["text"] = IncludeStrategicReview
                    ? CompleteStrategicResponse(Response, Calls.Last(call => call.Method == "turn/start").Parameters) : Response }
            } };
            yield return new JsonObject { ["method"] = "turn/completed", ["params"] = new JsonObject
            {
                ["threadId"] = activeThread,
                ["turn"] = new JsonObject { ["id"] = "turn-" + turns, ["status"] = Completed ? "completed" : "failed",
                    ["error"] = ModelNotFound ? new JsonObject { ["codexErrorInfo"] = "modelNotFound" } : null }
            } };
        }
    }
}
