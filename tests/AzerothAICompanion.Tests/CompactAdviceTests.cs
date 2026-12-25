using System.Text.Json;
using System.Text.Json.Nodes;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class CompactAdviceTests
{
    [Fact]
    public void CraftMatchesSumSharedSlotsAndSkipUnresolvedChoices()
    {
        var recipe = JsonNode.Parse("""
            {"reagents":[{"required":true,"quantityRequired":2,"reagents":[{"itemID":17}]},
                         {"required":true,"quantityRequired":4,"reagents":[{"itemID":17}]}]}
            """)!.AsObject();
        var available = new Dictionary<int,long> { [17] = 5 };
        Assert.Null(CraftPlanning.CarriedInputs(recipe, available));
        available[17] = 6;
        Assert.Equal(6L, CraftPlanning.CarriedInputs(recipe, available)![17]);
        recipe["reagents"]![0]!["reagents"]!.AsArray().Add(new JsonObject { ["itemID"] = 18 });
        Assert.Null(CraftPlanning.CarriedInputs(recipe, available));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void DevelopmentUsesObservedBalanceAndEligibleEntries(bool retail)
    {
        var state=RetailTests.State(retail);
        var data=JsonNode.Parse("""
            {"hasStagedChanges":false,"treeCurrencies":[{"treeId":3,"currencies":[{"traitCurrencyID":4,"quantity":1}]}],
             "purchasableEntries":[{"entryId":7,"treeId":3,"spellId":42,"nameOverride":"","spellName":"Example","costs":[{"ID":4,"amount":1}],"spellDescription":"Observed effect","canPurchase":true},{"entryId":8,"canPurchase":false}]}
            """)!.AsObject();
        state.Sections["talents"]=new("partial",1000,data);
        state.Sections["professions"]=new("partial",1000,JsonNode.Parse("""
            {"observedSkillLines":[{"skillId":12,"rank":75,"maximumRank":75}]}
            """)!.AsObject());
        JsonNode View()=>JsonSerializer.SerializeToNode(CompactAdviceContext.Development(state),Protocol.Json)!;
        Assert.Equal(42,Assert.Single(View()["choices"]!.AsArray())!["spell"]!.GetValue<int>());
        Assert.Equal("Example", View()["choices"]![0]!["name"]!.ToString());
        var cost=Assert.Single(View()["choices"]![0]!["costs"]!.AsArray());
        Assert.Equal(4,cost!["currencyId"]!.GetValue<int>());
        Assert.Equal(1,cost["amount"]!.GetValue<int>());
        Assert.Equal("Observed effect", View()["choices"]![0]!["observedSpellText"]!.ToString());
        Assert.Equal(75,Assert.Single(View()["skills"]!.AsArray())!["cap"]!.GetValue<int>());
        data["hasStagedChanges"]=true;
        Assert.Empty(View()["choices"]!.AsArray());
        data["hasStagedChanges"]=false;
        data["treeCurrencies"]![0]!["currencies"]![0]!["quantity"]=0;
        Assert.Empty(View()["choices"]!.AsArray());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ClosedRecipeBooksKeepPositiveEvidenceIndependentlyOfTrainerOffers(bool retail)
    {
        var state = RetailTests.State(retail);
        var data = JsonNode.Parse("""
            {"professions":{"42":{"name":"Sample craft","knownById":{
                "12":{"recipeId":12,"name":"Fixture recipe","observedAt":90,"x":55},
                "13":{"recipeId":13,"name":"Future recipe","observedAt":101}}}}}
            """)!.AsObject();
        data["observedClient"] = state.Sections["client"].Data!.DeepClone();
        state.Sections["recipes"] = new("stale", 100, data);
        state.Sections["trainer"] = new("stale", 100, new() { ["totalRows"] = 0 });
        JsonArray Books() => CompactAdviceContext.Sections(state)["recipes"].Data!["books"]!.AsArray();
        var book = Assert.Single(Books())!;
        Assert.Equal(1, book["learnedCount"]!.GetValue<int>());
        Assert.Equal(90L, book["lastObservedAt"]!.GetValue<long>());
        var path = book["observationId"]!.GetValue<string>();
        var row = Assert.Single(GameDataSnapshot.CharacterRecords(state, 110), r => r.Id.StartsWith(path + "/"));
        Assert.Equal(path + "/12", row.Id);
        Assert.Equal(90L, row.Provenance.ObservedAt);
        var recipe = Assert.IsType<JsonObject>(row.Data);
        Assert.Equal("Fixture recipe", recipe["name"]!.ToString());
        Assert.Null(recipe["x"]);
        Assert.NotNull(data["professions"]!["42"]!["knownById"]!["12"]!["x"]);
        data["professions"]!["43"] = data["professions"]!["42"]!.DeepClone();
        var summary = CompactAdviceContext.Sections(state)["recipes"].Data!;
        Assert.Equal("12", Assert.Single(summary["conflictingBookRecipeIds"]!.AsArray())!.ToString());
        var confirmed = data["professions"]!["42"]!["knownById"]!["12"]!.AsObject();
        confirmed["parentProfessionID"] = 42;
        confirmed["professionID"] = 144;
        confirmed["canSkillUp"] = false;
        confirmed["outputItemId"] = 18;
        confirmed["reagents"] = JsonNode.Parse("""[{"required":true,"quantityRequired":2,"reagents":[{"itemID":17}]}]""");
        state.Sections["inventory"] = new("available",100,JsonNode.Parse("""
            {"contents":[{"itemId":17,"stackCount":2}]}
            """)!.AsObject());
        summary = CompactAdviceContext.Sections(state)["recipes"].Data!;
        Assert.Empty(summary["conflictingBookRecipeIds"]!.AsArray());
        var match = Assert.Single(summary["independentCarriedInputMatches"]!.AsArray())!;
        Assert.Equal("42",match["book"]!.ToString());
        Assert.False(match["canSkillUpAtObservation"]!.GetValue<bool>());
        Assert.Equal(18,match["outputItemId"]!.GetValue<int>());
        data["professions"]!["43"]!["knownById"]!["12"]!["professionID"] = 43;
        Assert.Single(CompactAdviceContext.Sections(state)["recipes"].Data!["conflictingBookRecipeIds"]!.AsArray());
        data["observedClient"]!["build"] = "99999";
        Assert.Empty(Books());
        Assert.DoesNotContain(GameDataSnapshot.CharacterRecords(state, 110), r => r.Id.StartsWith("recipes/"));
    }

    [Theory]
    [InlineData(20, 4, 5, true, false, false)]
    [InlineData(10, 2, 2, false, true, false)]
    [InlineData(40, 4, 4, false, false, true)]
    [InlineData(29, 3, 3, false, false, false)]
    [InlineData(60, 1, 2, true, true, true)]
    public void RemainingItemsAndBothOrdinaryCapacityLimitsAreIndependent(
        int total, int free, int remaining, bool shortage, bool belowThree, bool ninetyPercent)
    {
        var state = ContextMerger.Apply(null, ContextTests.Update());
        state.Sections["inventory"] = new("available", 900, new()
        {
            ["totalSlots"] = total + 8, ["freeSlots"] = free + 8,
            ["regularTotalSlots"] = total, ["regularFreeSlots"] = free,
            ["contents"] = JsonNode.Parse("""
                [{"itemId":101,"maximumStackCount":1,"stackCount":1},
                 {"itemId":102,"maximumStackCount":20,"stackCount":1}]
                """)
        });
        state.Sections["quests"] = new("available", 900, JsonNode.Parse("""
            {"active":[{"id":7,"objectives":[
                {"type":"item","itemId":101,"numFulfilled":1},
                {"type":"item","itemId":102,"numFulfilled":1,"numRequired":8},
                {"type":"item","itemId":103,"numFulfilled":0,"numRequired":7}]},
                {"id":8,"failed":true,"objectives":[{"type":"item","itemId":101,"numFulfilled":1,"numRequired":8}]}]}
            """)!.AsObject());
        state.Sections["quests"].Data!["active"]![0]!["objectives"]![0]!["numRequired"] = remaining + 1;
        var bags = JsonSerializer.SerializeToNode(CompactAdviceContext.Preparation(state), Protocol.Json)!["inventory"]!;
        var need = Assert.Single(bags["nonStackableNeeds"]!.AsArray())!;
        Assert.Equal(remaining, need["slotsNeeded"]!.GetValue<int>());
        Assert.Equal(shortage, need["exceedsRegularSpace"]!.GetValue<bool>());
        Assert.Equal(belowThree, bags["belowThreeFree"]!.GetValue<bool>());
        Assert.Equal(ninetyPercent, bags["atLeast90PercentFull"]!.GetValue<bool>());
        var navigation = JsonNode.Parse(NavigationRequests.Input(state, 1000))!["inventorySpace"]!;
        Assert.Equal(free, navigation["regularFreeSlots"]!.GetValue<int>());
        Assert.Empty(navigation["nonStackableNeeds"]!.AsArray());
        Assert.Null(navigation["contents"]);
    }

    [Fact]
    public async Task FullOrdinaryBagsWithoutGreySalesStayVisibleAcrossQuestUpdates()
    {
        var update = ContextTests.Update();
        update.Sections["inventory"] = new("partial", 900, JsonNode.Parse("""
            {"totalSlots":6,"freeSlots":4,"regularTotalSlots":2,"regularFreeSlots":0,
             "contents":[{"itemId":101,"quality":1,"vendorPriceCopper":20},
                         {"itemId":102,"quality":0,"informationPending":true}]}
            """)!.AsObject());
        var state = ContextMerger.Apply(null, update);
        var rpc = new ChatGptAdvisorTests.FakeRpc();
        var advisor = new ChatGptAdvisor(rpc, "fixture", "fixture");
        var result = await advisor.RecommendAsync(state, update, default);
        var delta = ContextTests.Update("delta", 1, 2, "bag-delta") with { Sections = new() };
        await advisor.RecommendAsync(ContextMerger.Apply(state with { ProviderResponseId = result.ProviderResponseId }, delta), delta, default);
        var turns = rpc.Calls.Where(call => call.Method == "turn/start").ToArray();
        Assert.Equal(2, turns.Length);
        foreach (var turn in turns)
        {
            var input = JsonNode.Parse(turn.Parameters["input"]![0]!["text"]!.GetValue<string>())!;
            var bags = input["preparationPlanning"]!["inventory"]!;
            Assert.Equal(4, bags["freeSlots"]!.GetValue<int>());
            Assert.Equal(0, bags["regularFreeSlots"]!.GetValue<int>());
            Assert.Equal(0, bags["observedSellableGreyStacks"]!.GetValue<int>());
            if (EngineFixture.Official)
                Assert.Contains("storage and quest turn-in", input["journeyPlanningPolicy"]!.GetValue<string>());
        }
    }

    [Fact]
    public void HistoricalEvidenceIsSummarizedButRemainsExactlyReadable()
    {
        var update=ContextTests.Update();
        var state=ContextMerger.Apply(null,update);
        var rows=Enumerable.Range(0,64).Select(n=>new BehavioralEvidence("e"+n,"OutcomeReview","subject",
            new string('x',300),"original",900+n,state.SessionId,true,false)).ToList();
        state=state with{Strategy=state.Strategy with{Evidence=rows}};
        var view=CompactAdviceContext.Strategy(state,1000);
        Assert.Null(view["evidence"]);
        Assert.Equal(64,view["historyCounts"]!["evidence"]![0]!["count"]!.GetValue<int>());
        Assert.True(view.ToJsonString().Length<JsonSerializer.Serialize(StrategicOrchestrator.Context(state,1000),Protocol.Json).Length/2);
        var tools=new StrategicToolSession(state,update,1000);
        var result=tools.Invoke("strategy_read",new(){["dataset"]="evidence",["offset"]=63});
        Assert.Contains(new string('x',300),JsonSerializer.Serialize(result,Protocol.Json));
        var schema=StrategicToolSession.Definitions().OfType<JsonObject>().Single(t=>t["name"]!.ToString()=="strategy_propose_development")["inputSchema"]!;
        Assert.Equal(3,schema["properties"]!.AsObject().Count);
        Assert.Null(schema["properties"]!["opportunities"]);
        _=tools.Invoke("strategy_propose_development",new(){["milestones"]=new JsonArray(),["gear"]=new JsonArray(),["reservations"]=new JsonArray()});
    }
    [Theory]
    [InlineData(1,1,false)]
    [InlineData(1,0,true)]
    public void CurrentPointBalancesAreExplicitSeparateAndNeverSummedAcrossSharedTrees(int first,int second,bool conflicting)
    {
        var state=ContextMerger.Apply(null,ContextTests.Update());
        JsonObject Tree(int id,int quantity)=>new(){["treeId"]=id,["currencies"]=new JsonArray(new JsonObject
            {["traitCurrencyID"]=42,["quantity"]=quantity,["spent"]=10,["maxQuantity"]=99})};
        state.Sections["talents"]=new("partial",999,new(){["hasStagedChanges"]=false,["treeCurrencies"]=new JsonArray(Tree(1,0))});
        state.Sections["legacy"]=new("partial",998,new(){["trees"]=new JsonArray(
            new JsonObject{["status"]="partial",["data"]=new JsonObject{["hasStagedChanges"]=false,["treeCurrencies"]=new JsonArray(Tree(2,first))}},
            new JsonObject{["status"]="partial",["data"]=new JsonObject{["hasStagedChanges"]=true,["treeCurrencies"]=new JsonArray(Tree(3,second))}})});
        var before=JsonSerializer.Serialize(state,Protocol.Json);
        var preparation=JsonSerializer.SerializeToNode(CompactAdviceContext.Preparation(state),Protocol.Json)!;
        var balances=preparation["pointCurrencies"]!;
        Assert.Equal(0,Assert.Single(balances["talents"]!.AsArray())!["quantity"]!.GetValue<int>());
        var legacy=Assert.Single(balances["legacy"]!.AsArray())!;
        Assert.Equal(conflicting,legacy["conflicting"]!.GetValue<bool>());
        if(conflicting)Assert.Null(legacy["quantity"]);else Assert.Equal(1,legacy["quantity"]!.GetValue<int>());
        Assert.Equal(2,legacy["treeIds"]!.AsArray().Count);Assert.True(legacy["hasStagedChanges"]!.GetValue<bool>());
        Assert.Equal(998,preparation["legacy"]!["observedAt"]!.GetValue<long>());
        Assert.Equal(before,JsonSerializer.Serialize(state,Protocol.Json));
    }

    [Fact]
    public void UnknownPointEvidenceNeverBecomesZero()
    {
        var state=ContextMerger.Apply(null,ContextTests.Update());
        var preparation=JsonSerializer.SerializeToNode(CompactAdviceContext.Preparation(state),Protocol.Json)!;
        Assert.Empty(preparation["pointCurrencies"]!["talents"]!.AsArray());
        Assert.Empty(preparation["pointCurrencies"]!["legacy"]!.AsArray());
    }
    [Fact]
    public async Task LargeEvidenceStaysQueryableWithoutRepeatingHistoryOrPreparationInSnapshotAndDelta()
    {
        var update = ContextTests.Update();
        var rows = new JsonArray(Enumerable.Range(1, 200).Select(id => (JsonNode)new JsonObject
        { ["itemId"] = id, ["name"] = "Specific evidence " + id, ["description"] = new string('x', 100) }).ToArray());
        update.Sections["inventory"] = new("partial", 900, new()
        {
            ["items"] = rows, ["freeSlots"] = 4, ["pendingItemCount"] = 1,
            ["bags"] = new JsonArray(new JsonObject { ["bag"] = 1, ["totalSlots"] = 6, ["freeSlots"] = 2 }),
            ["contents"] = new JsonArray(new JsonObject { ["itemId"] = 201, ["name"] = "Specific evidence 201",
                ["stackCount"] = 3, ["isBound"] = true, ["vendorPriceCopper"] = 0 })
        });
        update.Sections["trainer"] = new("stale", 800, new() { ["services"] = rows.DeepClone() });
        var state = ContextMerger.Apply(null, update) with
        {
            BackgroundConversation = Enumerable.Range(0, 16).Select(_ => new ConversationTurn("Internal review", "Earlier result",
                new(Quests: new string('z', 10000)))).ToList()
        };
        var baseline = RecommendationLifecycle.Baseline(state, 1000) with
        { Items = Enumerable.Range(1, 2000).ToDictionary(id => id, _ => 999L) };
        state = state with { Strategy = state.Strategy with { Recommendations =
            [new("rec:current", "plan:current", "step:current", "Quests", "Retained useful action", "It advances the goals.",
                [], 10, 0, 1, [], "Expected result", 1000, 100000, RecommendationStatus.Presented, 1000, "Validated",
                baseline, [], [])] } };
        var original = JsonSerializer.Serialize(state, Protocol.Json);
        var rpc = new ChatGptAdvisorTests.FakeRpc(); var advisor = new ChatGptAdvisor(rpc, "fixture", "fixture");
        var result = await advisor.RecommendAsync(state, update, default);
        var delta = ContextTests.Update("delta", 1, 2, "compact-delta") with { Sections = new() };
        await advisor.RecommendAsync(ContextMerger.Apply(state with { ProviderResponseId = result.ProviderResponseId }, delta), delta, default);
        var inputs = rpc.Calls.Where(call => call.Method == "turn/start").Select(call =>
            JsonNode.Parse(call.Parameters["input"]![0]!["text"]!.GetValue<string>())!).ToArray();
        Assert.All(inputs, input =>
        {
            var carriedItem = Assert.Single(input["carriedBags"]!["items"]!.AsArray())!;
            Assert.Equal("Specific evidence 201", carriedItem["name"]!.GetValue<string>());
            Assert.Equal(3, carriedItem["count"]!.GetValue<int>());
            Assert.Null(carriedItem["vendorPriceCopper"]);
            Assert.False(input["carriedBags"]!["completeIdentities"]!.GetValue<bool>());
            Assert.DoesNotContain("Specific evidence", input.ToJsonString().Replace("Specific evidence 201", ""));
            Assert.DoesNotContain(new string('z', 100), input.ToJsonString());
            Assert.Null(input["preparationPlanning"]!["trainer"]!["data"]);
            var bags = input["preparationPlanning"]!["inventory"]!;
            Assert.Equal(4, bags["freeSlots"]!.GetValue<int>());
            Assert.Equal(900, bags["observedAt"]!.GetValue<long>());
            Assert.Null(bags["regularFreeSlots"]);
            Assert.Equal("partial", bags["status"]!.GetValue<string>());
            Assert.Equal(1, bags["pendingItemCount"]!.GetValue<int>());
            Assert.Null(bags["totalSlots"]);
            Assert.Null(input["strategicContext"]!["objectives"]);
            Assert.Null(input["strategicContext"]!["recommendations"]![0]!["baseline"]);
            Assert.Equal("Retained useful action", input["strategicContext"]!["recommendations"]![0]!["action"]!.GetValue<string>());
            Assert.Null(input["characterPreferences"]!["goalPreferences"]!["history"]);
            Assert.Empty(input["characterPreferences"]!["goalPreferences"]!["suggestions"]!.AsArray());
            Assert.True(input.ToJsonString().Length < original.Length / 4);
        });
        Assert.Equal(4, inputs[0]["sections"]!["inventory"]!["data"]!["freeSlots"]!.GetValue<int>());
        foreach (var tools in rpc.ToolSessions)
        {
            var sizes = tools.Invoke("game_data_query", new() { ["dataset"] = "observations", ["text"] = "inventory/bags/" });
            var bag = JsonNode.Parse(sizes["contentItems"]![0]!["text"]!.GetValue<string>())!["records"]![0]!;
            Assert.True(JsonNode.DeepEquals(update.Sections["inventory"].Data!["bags"]![0], bag["data"]!["value"]));
            var carried = tools.Invoke("game_data_query", new() { ["dataset"] = "observations", ["text"] = "inventory/contents/" });
            var stack = JsonNode.Parse(carried["contentItems"]![0]!["text"]!.GetValue<string>())!["records"]![0]!;
            Assert.True(JsonNode.DeepEquals(update.Sections["inventory"].Data!["contents"]![0], stack["data"]!["value"]));
            var answer = tools.Invoke("game_data_query", new() { ["dataset"] = "observations", ["id"] = "inventory/items/199" });
            var record = JsonNode.Parse(answer["contentItems"]![0]!["text"]!.GetValue<string>())!["records"]![0]!;
            Assert.Equal(200, record["data"]!["value"]!["itemId"]!.GetValue<int>());
            Assert.Equal(900, record["provenance"]!["observedAt"]!.GetValue<long>());
        }
        Assert.Equal(original, JsonSerializer.Serialize(state, Protocol.Json));
        var instructions = rpc.Calls.Single(call => call.Method == "thread/start").Parameters;
        Assert.Equal("", instructions["developerInstructions"]!.GetValue<string>());
        Assert.True(instructions["baseInstructions"]!.GetValue<string>().Length < 65000,
            "Assessment instruction length: "+instructions["baseInstructions"]!.GetValue<string>().Length);
    }

    [Theory]
    [InlineData("CharacterDevelopment")] [InlineData("Exploration")] [InlineData("Economy")] [InlineData("Reputation")] [InlineData("Legacy")] [InlineData("Collections")]
    [InlineData("Raids")] [InlineData("Outdoor")] [InlineData("PvP")] [InlineData("Mastery")] [InlineData("Social")] [InlineData("Maintenance")]
    [InlineData("Quests")] [InlineData("Gear")] [InlineData("Dungeons")] [InlineData("Travel")]
    [InlineData("Talents")] [InlineData("Inventory")] [InlineData("Professions")]
    public void EveryDomainUsesTheSameExactContract(string domain)
    {
        var schema = StrategicResponseFormat.Schema()["properties"]!["opportunities"]!["items"]!["properties"]!;
        Assert.Equal(StrategicOpportunities.Domains, schema["domain"]!["enum"]!.AsArray().Select(value => value!.GetValue<string>()));
        var source = new StrategyProvenance("Model", "fixture", "Forever/1.60.1/71309", 1000, 2000, new('0', 64));
        var opportunity = new StrategicOpportunity("candidate", domain, "Supported action", [], [], [], [], [], "Result", null, null, 1, 1, [], [], [], source);
        StrategicValidation.Opportunity(opportunity);
        var error = Assert.Throws<ProtocolException>(() => StrategicValidation.Opportunity(opportunity with { Domain = domain.ToLowerInvariant() }));
        Assert.Contains("domain", error.Message); Assert.Contains(domain, error.Message);
        if (domain.EndsWith('s')) Assert.Throws<ProtocolException>(() => StrategicValidation.Opportunity(opportunity with { Domain = domain[..^1] }));
        Assert.Equal(64, schema["source"]!["properties"]!["contentHash"]!["minLength"]!.GetValue<int>());
    }

    [Theory]
    [InlineData("Model")] [InlineData("Research")]
    public void HostBindsEmptyNewFactHashesWithoutInventingResearchEvidence(string origin)
    {
        var state = ContextMerger.Apply(null, ContextTests.Update());
        var citation = new Citation("Consulted reference", "https://example.com/reference");
        var source = new StrategyProvenance(origin, "new", "", 1000, 2000, "", [citation]);
        var opportunity = new StrategicOpportunity("candidate", "Quests", "Supported action", [], [], [], [], [], "Result", null, null, 1, 1, [], [], [], source);
        var response = new StrategicResponse([opportunity], [], [], [], [], []);
        var bound = StrategicValidation.BindSources(state, response, [citation], origin == "Research", "request", 1001);
        Assert.Equal(64, bound.Opportunities[0].Source.ContentHash.Length);
        Assert.Equal("request", bound.Opportunities[0].Source.SourceId);
        if (origin == "Research") Assert.Throws<ProtocolException>(() => StrategicValidation.BindSources(state, response, [], false, "request", 1001));
        Assert.Throws<ProtocolException>(() => StrategicValidation.BindSources(state, response with
        { Opportunities = [opportunity with { Source = source with { Origin = "Observation", SourceId = "character" } }] }, [], false, "request", 1001));
    }
}
