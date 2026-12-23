using System.Text.Json;
using System.Text.Json.Nodes;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class DungeonQuestPreparationTests
{
    private const string Response = """
        {"text":"Preparation reviewed.","nextSteps":"1. Prepare for the selected dungeon.",
         "questAdvice":"Review eligible quest pickups before entry.","professionAdvice":"","gearAdvice":"","sources":[],
         "preparationReview":{"classTraining":"Current training reviewed.","talentAllocation":"Current build reviewed.",
          "dungeonQuests":"Review dungeon quest coverage, eligible pickups, prerequisites and conditional later offers.",
          "activityReadiness":"Entry remains conditional on suitable preparation and a party."}}
        """;

    [Fact]
    public void OpportunityWindowsRequireBoundedActionableFieldsAndPreserveOlderAdvice()
    {
        var answer = JsonNode.Parse(Response)!;
        Assert.Empty(AdviceFormat.Parse(answer).Sections.PreparationReview!.OpportunityWindows);
        var windows = new JsonArray();
        answer["preparationReview"]!["opportunityWindows"] = windows;
        var item = new JsonObject { ["target"]="Upcoming run", ["timing"]="Verify level",
            ["preparation"]="Trace prerequisites", ["checkpoint"]="Before leaving town" };
        windows.Add(item);
        Assert.Equal("Trace prerequisites", Assert.Single(AdviceFormat.Parse(answer).Sections.PreparationReview!.OpportunityWindows).Preparation);
        foreach (var invalid in new[] { "", " ", new string('x', 301) })
        {
            item["checkpoint"] = invalid;
            Assert.Throws<ProtocolException>(() => AdviceFormat.Parse(answer));
        }
        item["checkpoint"] = "Before leaving town";
        while (windows.Count < 9) windows.Add(item.DeepClone());
        Assert.Throws<ProtocolException>(() => AdviceFormat.Parse(answer));
    }

    [Theory]
    [InlineData(true,true)]
    [InlineData(false,true)]
    [InlineData(true,false)]
    [InlineData(false,false)]
    public async Task DungeonQuestReviewUsesOriginalCompletionEvidenceOnSnapshotsAndDeltas(bool pathfinding,bool historyKnown)
    {
        var state=ContextMerger.Apply(null,ContextTests.Update()) with
        {
            NavigationOptions=new(Enabled:pathfinding),
            Advice=new(NextSteps:"1. Prepare for the selected dungeon.", PreparationReview:
                new("Reviewed","Reviewed") { OpportunityWindows = [new("Upcoming run","Verify level","Trace prerequisites","Before leaving town")] }),
            PlayerNotes=[new("story",900,"Experience the chosen story with its associated dungeon quests.")]
        };
        state.Sections["quests"]=new("partial",980,JsonNode.Parse("""
            {"active":[{"id":101,"title":"Accepted instance task","complete":false,"requiresGroup":true}]}
            """)!.AsObject());
        state.Sections["completedQuests"]=historyKnown
            ?new("partial",970,new(){["ids"]=new JsonArray(99)})
            :new("unavailable",970,null);
        var original=JsonSerializer.Serialize(state,Protocol.Json);
        var rpc=new ChatGptAdvisorTests.FakeRpc{Response=Response};
        var advisor=new ChatGptAdvisor(rpc,"fixture","fixture");
        var answer=await advisor.RecommendAsync(state,ContextTests.Update(),default);
        var delta=ContextTests.Update("delta",1,2,"preparation-only") with {Sections=new()};
        var changed=ContextMerger.Apply(state with {ProviderResponseId=answer.ProviderResponseId,RequestsSinceRefresh=1},delta);
        await advisor.RecommendAsync(changed,delta,default);

        if (EngineFixture.Official)
        {
            var instructions=Assert.Single(rpc.Calls,call=>call.Method=="thread/start").Parameters["baseInstructions"]!.GetValue<string>();
            Assert.Contains("Research the exact-client dungeon's associated quest listings",instructions);
            Assert.Contains("including instances absent from the log",instructions);
            Assert.Contains("even without a selected run or assembled party",instructions);
            Assert.Contains("Distinguish minimum entry from appropriate level",instructions);
            Assert.Contains("Reassess prior deferrals",instructions);
            Assert.Contains("cannot prove a clear",instructions);
            Assert.Contains("Aim to pick up as many",instructions);
            Assert.Contains("Exclude confirmed completed non-repeatable quests",instructions);
            Assert.Contains("do not route past omitted preparation",instructions);
        }
        var turns=rpc.Calls.Where(call=>call.Method=="turn/start").ToList();Assert.Equal(2,turns.Count);
        for(var i=0;i<turns.Count;i++)
        {
            var input=JsonNode.Parse(turns[i].Parameters["input"]![0]!["text"]!.GetValue<string>())!;
            Assert.Equal("Before leaving town",input["preparationPlanning"]!["previousOpportunityWindows"]![0]!["checkpoint"]!.GetValue<string>());
            Assert.Contains(turns[i].Parameters["outputSchema"]!["properties"]!["preparationReview"]!["required"]!.AsArray(),
                value=>value!.GetValue<string>()=="opportunityWindows");
            Assert.Equal(101,input["questPlanning"]!["quests"]![0]!["id"]!.GetValue<int>());
            Assert.Contains(turns[i].Parameters["outputSchema"]!["properties"]!["preparationReview"]!["required"]!.AsArray(),
                value=>value!.GetValue<string>()=="dungeonQuests");
            var query=rpc.ToolSessions[i].Invoke("game_data_query",new()
                {["dataset"]="observations",["id"]=historyKnown?"completedQuests/ids/0":"completedQuests"});
            var record=Assert.Single(JsonNode.Parse(query["contentItems"]![0]!["text"]!.GetValue<string>())!["records"]!.AsArray())!;
            Assert.Equal(970,record["provenance"]!["observedAt"]!.GetValue<long>());
            Assert.Equal(historyKnown?"partial":"unavailable",record["data"]!["status"]!.GetValue<string>());
            if(historyKnown)Assert.Equal(99,record["data"]!["value"]!.GetValue<int>());
            else Assert.Null(record["data"]!["value"]);
        }
        var deltaInput=JsonNode.Parse(turns[1].Parameters["input"]![0]!["text"]!.GetValue<string>())!;
        Assert.Null(deltaInput["sections"]!["completedQuests"]);
        Assert.Equal(original,JsonSerializer.Serialize(state,Protocol.Json));
        Assert.NotEmpty(answer.Advice!.PreparationReview!.DungeonQuests);
        Assert.False(answer.WebResearchPerformed);Assert.Null(answer.MapPins);Assert.Null(answer.Memory);
        Assert.Empty(state.NextStepChecks);Assert.Empty(state.History);Assert.Empty(state.AutomaticAttempts);
    }
}
