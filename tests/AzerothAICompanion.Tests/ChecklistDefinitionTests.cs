using System.Text.Json.Nodes;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class ChecklistDefinitionTests
{
    private static JsonObject Answer() => JsonNode.Parse("""
        {"text":"Reviewed.","nextSteps":"1. Find the quest item and avoid nearby enemies.\n2. Turn in both quests, then accept the follow-up.",
         "questAdvice":"","professionAdvice":"","gearAdvice":"","navigationAdvice":"","sources":[],
         "stepCompletion":[{"adviceStep":1,"requirements":[{"questId":42,"phase":"Objective"}],"manualOnly":false},
            {"adviceStep":2,"requirements":[{"questId":42,"phase":"TurnIn"},{"questId":43,"phase":"TurnIn"},{"questId":44,"phase":"Pickup"}],"manualOnly":false}]}
        """)!.AsObject();

    [Fact]
    public async Task AssessmentCriteriaUseTheSharedProviderSchemaAndPersistWithTheExactAdvice()
    {
        var rpc=new ChatGptAdvisorTests.FakeRpc {Response=Answer().ToJsonString()};
        var update=ContextTests.Update();
        var result=await new ChatGptAdvisor(rpc,"fixture","fixture").RecommendAsync(ContextMerger.Apply(null,update),update,default);
        Assert.Equal(2,result.Advice!.StepCompletion!.Count);
        Assert.Equal(3,result.Advice.StepCompletion[1].Requirements.Count);
        var schema=rpc.Calls.Single(c=>c.Method=="turn/start").Parameters["outputSchema"]!;
        Assert.Null(schema["properties"]!["stepCompletion"]);
        var action = schema["properties"]!["itinerary"]!["items"]!["required"]!.AsArray();
        Assert.Contains(action, node => node!.ToString() == "requirements");
        Assert.Contains(action, node => node!.ToString() == "manualOnly");
        var directory=Path.Combine(Path.GetTempPath(),"checklist-definition-"+Guid.NewGuid());
        try
        {
            var store=new SqliteCharacterStore(directory);
            await store.SaveAsync(new(){CharacterId="fixture",Advice=result.Advice},default);
            var saved=(await new SqliteCharacterStore(directory).LoadAsync("fixture",default))!;
            Assert.Equal(result.Advice.StepCompletion[1].Requirements,saved.Advice.StepCompletion![1].Requirements);
            Assert.NotNull(saved.Advice.Merge(new(Navigation:"Updated route.")).StepCompletion);
            Assert.Null(saved.Advice.Merge(new(NextSteps:"1. A different action.")).StepCompletion);
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if(Directory.Exists(directory))Directory.Delete(directory,true);
        }
    }

    [Theory]
    [InlineData("missing")][InlineData("duplicate")][InlineData("unknown-phase")][InlineData("invalid-id")]
    public async Task MalformedCriteriaCannotMakeAnIncompleteActionAutomaticallyCheckable(string kind)
    {
        var answer=Answer();var definitions=answer["stepCompletion"]!.AsArray();
        if(kind=="missing")definitions.RemoveAt(1);
        if(kind=="duplicate")definitions[1]!["adviceStep"]=1;
        if(kind=="unknown-phase")definitions[1]!["requirements"]![0]!["phase"]="Arrival";
        if(kind=="invalid-id")definitions[1]!["requirements"]![0]!["questId"]=0;
        var rpc=new ChatGptAdvisorTests.FakeRpc {Response=answer.ToJsonString()};var update=ContextTests.Update();
        await Assert.ThrowsAsync<RecommendationRejectedException>(()=>new ChatGptAdvisor(rpc,"fixture","fixture")
            .RecommendAsync(ContextMerger.Apply(null,update),update,default));
    }
}
