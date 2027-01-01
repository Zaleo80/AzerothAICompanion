using System.Text.Json.Nodes;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public class RequestBudgetTests(Xunit.Abstractions.ITestOutputHelper output)
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void LargeAdviceTablesPreserveEvidenceOrderAndMissingFields(bool delta)
    {
        var state = RetailTests.State(delta);
        var plan = EngineFixture.Reference(EngineFixture.Spec("advice") with { Delta = delta });
        var rows = new JsonArray();
        for (var i = 0; i < 80; i++)
            rows.Add(new JsonObject
            {
                ["observationId"] = $"quests/active/{i}", ["observedAt"] = 1000 + i,
                ["readyToTurnIn"] = false, ["failed"] = null, ["objectives"] = new JsonArray(i, i + 1)
            });
        var sparse = rows.DeepClone();
        sparse[3]!.AsObject().Remove("failed");
        var events = delta ? "events" : "observedEvents";
        var root = new JsonObject
        {
            ["question"] = new string('x', 31000),
            ["questPlanning"] = new JsonObject { ["quests"] = rows },
            [events] = rows.DeepClone(),
            ["development"] = new JsonObject { ["choices"] = sparse, ["allocated"] = rows.DeepClone() }
        };
        var input = root.ToJsonString();
        var result = RequestContextBudget.For("advice").Project(input, state, delta ? state.Sections : null, plan);
        Assert.True(result.Length < input.Length - 8000);
        var packed = JsonNode.Parse(result)!;
        Assert.True(JsonNode.DeepEquals(sparse, packed["development"]!["choices"]));
        foreach (var table in new[] { packed[events]!, packed["development"]!["allocated"]!, packed["questPlanning"]!["quests"]! })
        {
            var columns = table["columns"]!.AsArray();
            var restored = new JsonArray();
            foreach (var values in table["rows"]!.AsArray())
            {
                var row = new JsonObject();
                for (var j = 0; j < columns.Count; j++) row[columns[j]!.ToString()] = values![j]?.DeepClone();
                restored.Add(row);
            }
            Assert.True(JsonNode.DeepEquals(rows, restored));
        }
    }

    [Theory]
    [InlineData("chat", 0)]
    [InlineData("chat", 80)]
    [InlineData("advice", 0)]
    [InlineData("advice", 80)]
    [InlineData("navigation", 80)]
    public async Task RepresentativeRequests(string task, int count)
    {
        var update = ContextTests.Update() with
        {
            Purpose = task == "chat" ? RequestPurpose.Chat : RequestPurpose.Assessment,
            Question = task == "navigation" ? NavigationRequests.Question : "What should I do next?"
        };
        if (count > 0)
        {
            var items = new JsonArray();
            for (int i = 1; i <= count; i++)
                items.Add(new JsonObject { ["itemId"] = 1000+i, ["name"] = $"Test item {i}", ["stackCount"] = i,
                    ["bag"] = i/20, ["slot"] = i%20+1, ["quality"] = 1 });
            update.Sections["inventory"] = new("available", 1000, new() { ["contents"] = items, ["occupiedSlots"] = count });
            update.Sections["quests"] = new("available", 1000, JsonNode.Parse("""
                {"active":[{"id":7,"title":"Test objective","objectives":[{"type":"item","itemId":1001,"numFulfilled":1,"numRequired":3}]}]}
                """)!.AsObject());
        }
        var state = ContextMerger.Apply(null, update) with { Advice = new(NextSteps: "1. Visit the selected destination.") };
        var rpc = new ChatGptAdvisorTests.FakeRpc { WebSearch = true };
        var diagnostics = new List<LlmCommunication>();
        await new ChatGptAdvisor(rpc, "fixture", "fixture", reportCommunication: diagnostics.Add,
            clock: new ResearchFixture.Clock(1001)).RecommendAsync(state, update, default);
        var start = Assert.Single(rpc.Calls, c => c.Method == "thread/start").Parameters;
        var turn = Assert.Single(rpc.Calls, c => c.Method == "turn/start").Parameters;
        var input = turn["input"]![0]!["text"]!.GetValue<string>();
        Assert.Contains("gameContext", input);
        var measurement = JsonNode.Parse(Assert.Single(diagnostics, d => d.Stage == "Context budget").Detail)!;
        Assert.Equal(System.Text.Encoding.UTF8.GetByteCount(input), measurement["inputBytes"]!.GetValue<int>());
        output.WriteLine($"{task}/{count} input={measurement["inputBytes"]} schema={measurement["schemaBytes"]} tools={measurement["toolDefinitionBytes"]} overSoftTarget={measurement["overSoftTarget"]}");
        Assert.True(measurement["schemaBytes"]!.GetValue<int>() > 0);
        Assert.True(measurement["toolDefinitionBytes"]!.GetValue<int>() > 0);
        Assert.DoesNotContain("Test item", measurement.ToJsonString());
        Assert.True(measurement["estimatedTextTokens"]!.GetValue<int>() > measurement["estimatedInputTokens"]!.GetValue<int>());
        if (count > 0 && task != "navigation")
        {
            var root = JsonNode.Parse(input)!;
            var resources = root["strategicContext"]!["resources"]!;
            Assert.Null(resources["carriedItems"]);
            Assert.Null(resources["availableItems"]);
            Assert.Contains("carriedBags", resources["availableItemsFrom"]!.ToString());
            var items = root["carriedBags"]!["items"]!.AsArray();
            Assert.Equal(count, items.Count);
            for (int i = 1; i <= count; i++)
            {
                Assert.Equal(1000+i, items[i-1]!["itemId"]!.GetValue<int>());
                Assert.Equal(i, items[i-1]!["count"]!.GetValue<int>());
            }
            var quest = Assert.Single(root["questPlanning"]!["quests"]!.AsArray())!;
            Assert.Equal("Test objective", quest["title"]!.ToString());
            var objective = Assert.Single(quest["objectives"]!.AsArray())!;
            Assert.Equal(1, objective["numFulfilled"]!.GetValue<int>());
            Assert.Equal(3, objective["numRequired"]!.GetValue<int>());
            Assert.Contains("Visit the selected destination", root["currentAdvice"]!.ToJsonString());
        }
        var instructions = start["baseInstructions"]!.GetValue<string>();
        if (EngineFixture.Official)
        {
            Assert.Contains("patch history", instructions);
            Assert.Contains("Never search private identifiers", instructions);
            if (task == "advice") Assert.DoesNotContain("memory.changes", instructions);
            if (task == "chat") Assert.Contains("memory.changes", instructions);
        }
        if (Environment.GetEnvironmentVariable("AAC_COUNT_TEST_TOKENS") == "1")
        {
            // Developer-only opt-in. Stream synthetic inputs directly into the local tokenizer.
            var options = new System.Diagnostics.ProcessStartInfo("python")
            {
                RedirectStandardInput = true, RedirectStandardOutput = true, UseShellExecute = false,
                CreateNoWindow = true, StandardInputEncoding = new System.Text.UTF8Encoding(false)
            };
            options.ArgumentList.Add("-c");
            options.ArgumentList.Add("""
                import json, sys, tiktoken
                enc = tiktoken.get_encoding('o200k_base')
                parts = json.load(sys.stdin.buffer)
                counts = {k: len(enc.encode_ordinary(v)) for k, v in parts.items()}
                print(json.dumps(dict(counts, total=sum(counts.values()))))
                """);
            using var process = System.Diagnostics.Process.Start(options)!;
            await process.StandardInput.WriteAsync(System.Text.Json.JsonSerializer.Serialize(new
            {
                instructions, tools = start["dynamicTools"]!.ToJsonString(), input, schema = turn["outputSchema"]!.ToJsonString()
            }));
            process.StandardInput.Close();
            var counts = await process.StandardOutput.ReadToEndAsync();
            await process.WaitForExitAsync();
            Assert.Equal(0, process.ExitCode);
            output.WriteLine($"{task}/{count} official={EngineFixture.Official} {counts}");
        }
    }

    [Fact]
    public void BudgetKeepsUnknownCountsReservationsAndExplicitClears()
    {
        var state = ContextMerger.Apply(null, ContextTests.Update());
        var plan = EngineFixture.Reference(EngineFixture.Spec("advice") with { Delta = true });
        var root = JsonNode.Parse("""
            {"sessionActivity":null,"carriedBags":{"items":[{"itemId":17,"count":3}]},
             "strategicContext":{"resources":{"carriedItems":{"17":3},"availableItems":{"17":1},"itemReservations":{"17":2}}}}
            """)!;
        JsonNode Project() => JsonNode.Parse(RequestContextBudget.For("advice").Project(root.ToJsonString(), state, state.Sections, plan))!;
        var result = Project();
        Assert.True(result.AsObject().ContainsKey("sessionActivity"));
        Assert.Equal(1, result["strategicContext"]!["resources"]!["availableItems"]!["17"]!.GetValue<int>());
        Assert.Equal(2, result["strategicContext"]!["resources"]!["itemReservations"]!["17"]!.GetValue<int>());
        root["carriedBags"]!["items"]![0]!["count"] = null;
        Assert.True(JsonNode.DeepEquals(root, Project()));
    }

    [Fact]
    public async Task WindowIsLearnedFromOrdinaryUsageWithoutProbingAndResetWithTheAccount()
    {
        var rpc = new ChatGptAdvisorTests.FakeRpc { Window = 300000 };
        var logs = new List<LlmCommunication>();
        var update = ContextTests.Update() with { Purpose = RequestPurpose.Chat };
        var state = ContextMerger.Apply(null, update);
        async Task<JsonNode> Send(string model)
        {
            await new ChatGptAdvisor(rpc, model, "fixture", reportCommunication: logs.Add).RecommendAsync(state, update, default);
            return JsonNode.Parse(logs.Last(e => e.Stage == "Context budget").Detail)!;
        }
        Assert.Null((await Send("first"))["modelContextWindow"]);
        var second = await Send("first");
        Assert.Equal(300000, second["modelContextWindow"]!.GetValue<long>());
        Assert.True(second["targetInputTokens"]!.GetValue<int>() > 4000);
        Assert.Null((await Send("other"))["modelContextWindow"]);
        var old = ModelWindows.For(rpc);
        SubscriptionModels.Reset(rpc);
        old.Observe("first", JsonValue.Create(10000));
        Assert.Null((await Send("first"))["modelContextWindow"]);
        Assert.Equal(4, rpc.Calls.Count(c => c.Method == "turn/start"));
        Assert.Equal(4, logs.Count(c => c.Stage == "Model metrics"));
    }

    [Fact]
    public void PressureMovesOnlyOptionalDetailToLookups()
    {
        var update = ContextTests.Update();
        var detail = new string('x', 500);
        update.Sections["inventory"] = new("partial", 900, new() { ["contents"] = new JsonArray(detail) });
        var state = ContextMerger.Apply(null, update);
        var plan = EngineFixture.Reference(EngineFixture.Spec("chat"));
        var question = new string('q', 13000);
        var input = System.Text.Json.JsonSerializer.Serialize(new
        {
            question, sections = CompactAdviceContext.Sections(state), questPlanning = new { numRequired = 7 }
        }, Protocol.Json);
        var result = JsonNode.Parse(RequestContextBudget.For("chat").Project(input, state, null, plan))!;
        Assert.Equal(question, result["question"]!.ToString());
        Assert.Equal(7, result["questPlanning"]!["numRequired"]!.GetValue<int>());
        var inventory = result["sections"]!["inventory"]!;
        Assert.Equal("partial", inventory["status"]!.ToString());
        Assert.Equal(900, inventory["observedAt"]!.GetValue<long>());
        Assert.Equal("inventory/contents", inventory["data"]!["contents"]!["observationId"]!.ToString());
        Assert.Equal(detail, state.Sections["inventory"].Data!["contents"]![0]!.ToString());
        var room = RequestContextBudget.For("chat").Fit(200000, 0, 30000);
        var crowded = RequestContextBudget.For("chat").Fit(200000, 185000, 30000);
        Assert.True(room.TargetTokens > crowded.TargetTokens);
        Assert.Contains(detail, room.Project(input, state, null, plan));
        Assert.DoesNotContain(detail, crowded.Project(input, state, null, plan));
    }
}
